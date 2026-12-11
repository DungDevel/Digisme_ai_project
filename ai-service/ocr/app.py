import os
import sys
import json
import time
import logging
from pathlib import Path
from typing import List, Dict, Any

import numpy as np
from PIL import Image, ImageOps
import cv2
import torch
import torch.nn as nn

from fastapi import FastAPI, File, UploadFile, HTTPException
from fastapi.middleware.cors import CORSMiddleware
from pydantic import BaseModel

try:
    from ocr.invoice_parser import parse_invoice
except ImportError:
    from invoice_parser import parse_invoice

logging.basicConfig(level=logging.INFO)
logger = logging.getLogger("ocr-api")

# Environment variables
OCR_MODE = os.getenv("OCR_MODE", "real").lower()
MODEL_DIR = Path(os.getenv("MODEL_DIR", "ai-service/ocr/models"))
CORS_ORIGINS = os.getenv("CORS_ORIGINS", "*").split(",")
OCR_DETECTOR = os.getenv("OCR_DETECTOR", "craft").lower()
OCR_PAD_Y = float(os.getenv("OCR_PAD_Y", "0.15"))
OCR_SPLIT_GAP = float(os.getenv("OCR_SPLIT_GAP", "0.22"))  # 0 = tat
CRAFT_MODEL_DIR = Path(os.getenv("CRAFT_MODEL_DIR", "ai-service/ocr/models/craft"))

# Global model & config state
MODEL_CONFIG = {}
VOCAB = []
CHAR2IDX = {}
IDX2CHAR = {}
CRNN_MODEL = None
CRAFT_READER = None
DEVICE = torch.device("cuda" if torch.cuda.is_available() else "cpu")


class CRNN(nn.Module):
    def __init__(self, num_classes):
        super().__init__()
        self.cnn = nn.Sequential(
            nn.Conv2d(1, 32, 3, 1, 1),
            nn.BatchNorm2d(32),
            nn.ReLU(),
            nn.MaxPool2d(2, 2),
            nn.Conv2d(32, 64, 3, 1, 1),
            nn.BatchNorm2d(64),
            nn.ReLU(),
            nn.MaxPool2d(2, 2),
            nn.Conv2d(64, 128, 3, 1, 1),
            nn.BatchNorm2d(128),
            nn.ReLU(),
            nn.MaxPool2d((2, 1), (2, 1)),
            nn.Conv2d(128, 256, 3, 1, 1),
            nn.BatchNorm2d(256),
            nn.ReLU(),
            nn.MaxPool2d((2, 1), (2, 1)),
            nn.Conv2d(256, 256, 2, 1, 0),
            nn.ReLU()
        )
        self.rnn = nn.GRU(256 * 1, 256, bidirectional=True, batch_first=True, num_layers=2, dropout=0.1)
        self.fc = nn.Linear(512, num_classes)

    def forward(self, x):
        features = self.cnn(x)
        b, c, h, w = features.size()
        features = features.permute(0, 3, 1, 2).contiguous().view(b, w, c * h)
        rnn_out, _ = self.rnn(features)
        out = self.fc(rnn_out)
        return out.log_softmax(2)


def sort_boxes_to_lines(boxes):
    if not boxes:
        return []
    sorted_by_y = sorted(boxes, key=lambda b: b[1])
    lines = []
    for box in sorted_by_y:
        x0, y0, x1, y1 = box
        h = y1 - y0
        placed = False
        for line in lines:
            ly0 = line['min_y']
            ly1 = line['max_y']
            overlap = min(y1, ly1) - max(y0, ly0)
            if overlap > 0.3 * min(h, ly1 - ly0):
                line['boxes'].append(box)
                line['min_y'] = min(ly0, y0)
                line['max_y'] = max(ly1, y1)
                placed = True
                break
        if not placed:
            lines.append({
                'min_y': y0,
                'max_y': y1,
                'boxes': [box]
            })
    lines.sort(key=lambda l: l['min_y'])
    final_sorted = []
    for line in lines:
        line['boxes'].sort(key=lambda b: b[0])
        final_sorted.extend(line['boxes'])
    return final_sorted


def split_box(gray, box, gap_ratio):
    """Tach o tai cac khoang trang doc rong >= gap_ratio * chieu cao o."""
    x0, y0, x1, y1 = box
    x0, y0 = max(0, x0), max(0, y0)
    crop = gray[y0:y1, x0:x1]
    if crop.size == 0:
        return [box]
    _, ink = cv2.threshold(crop, 0, 1, cv2.THRESH_BINARY_INV + cv2.THRESH_OTSU)
    if ink.mean() > 0.5:
        ink = 1 - ink
    cols = np.flatnonzero(ink.sum(axis=0))
    if cols.size == 0:
        return [box]
    min_gap = max(3, gap_ratio * (y1 - y0))
    parts, start = [], cols[0]
    for a, b in zip(cols[:-1], cols[1:]):
        if b - a - 1 >= min_gap:
            parts.append((start, a + 1))
            start = b
    parts.append((start, cols[-1] + 1))
    if len(parts) == 1:
        return [box]
    return [[int(x0 + s), y0, int(x0 + e), y1] for s, e in parts]


def is_word(text):
    """Chi chap nhan manh tach neu la tu >= 2 chu cai (khong cat so, ma hang)."""
    core = text.strip(".,:;!?()")
    return len(core) >= 2 and core.isalpha()


def load_ocr_engine():
    global MODEL_CONFIG, VOCAB, CHAR2IDX, IDX2CHAR, CRNN_MODEL, CRAFT_READER

    config_path = MODEL_DIR / "model_config.json"
    if not config_path.exists():
        raise RuntimeError(f"Model config not found at {config_path}")

    with open(config_path, "r", encoding="utf-8") as f:
        MODEL_CONFIG = json.load(f)

    vocab_file_name = MODEL_CONFIG.get("vocab_file", "vocab.txt")
    vocab_path = MODEL_DIR / vocab_file_name
    if not vocab_path.exists():
        raise RuntimeError(f"Vocab file not found at {vocab_path}")

    with open(vocab_path, "r", encoding="utf-8") as f:
        VOCAB = [line.rstrip("\r\n") for line in f.readlines()]

    num_classes = MODEL_CONFIG.get("num_classes", len(VOCAB) + 1)
    expected_classes = len(VOCAB) + 1
    if num_classes != expected_classes:
        raise RuntimeError(f"Configuration error: num_classes ({num_classes}) != len(vocab) + 1 ({expected_classes})")

    CHAR2IDX = {c: i + 1 for i, c in enumerate(VOCAB)}
    IDX2CHAR = {i + 1: c for i, c in enumerate(VOCAB)}

    checkpoint_name = MODEL_CONFIG.get("checkpoint", "best_crnn.pth")
    checkpoint_path = MODEL_DIR / checkpoint_name
    if not checkpoint_path.exists():
        raise RuntimeError(f"Model checkpoint not found at {checkpoint_path}")

    logger.info(f"Loading CRNN model from {checkpoint_path} on {DEVICE}...")
    model = CRNN(num_classes).to(DEVICE)
    checkpoint = torch.load(checkpoint_path, map_location=DEVICE)

    if isinstance(checkpoint, dict) and 'model_state_dict' in checkpoint:
        state_dict = checkpoint['model_state_dict']
    elif isinstance(checkpoint, dict):
        state_dict = checkpoint
    else:
        state_dict = checkpoint.state_dict()

    # Validate output classes matching fc.weight
    fc_weight = state_dict.get('fc.weight', None)
    if fc_weight is not None:
        actual_out_features = fc_weight.shape[0]
        if actual_out_features != num_classes:
            raise RuntimeError(
                f"FATAL: Checkpoint output classes ({actual_out_features}) "
                f"does not match num_classes in config ({num_classes})"
            )

    model.load_state_dict(state_dict)
    model.eval()
    CRNN_MODEL = model

    if OCR_DETECTOR == "craft":
        weight_path = CRAFT_MODEL_DIR / "craft_mlt_25k.pth"
        if not weight_path.exists():
            raise RuntimeError(f"FATAL: CRAFT weights not found at {weight_path} (download_enabled=False)")
        logger.info(f"Initializing CRAFT detector from {CRAFT_MODEL_DIR}...")
        import easyocr
        CRAFT_READER = easyocr.Reader(['vi', 'en'], gpu=False, model_storage_directory=str(CRAFT_MODEL_DIR), download_enabled=False)

    logger.info(f"OCR Engine successfully initialized. Version: {MODEL_CONFIG.get('model_version')}, Mode: {OCR_MODE}, Detector: {OCR_DETECTOR}")


def decode_with_confidence(preds_tensor):
    """
    preds_tensor shape: W, C (log_softmax)
    Returns (text, confidence)
    """
    probs = torch.exp(preds_tensor) # W, C
    max_probs, preds_indices = torch.max(probs, dim=1) # W

    indices_np = preds_indices.cpu().numpy()
    probs_np = max_probs.cpu().numpy()

    chars = []
    step_probs = []
    prev = 0

    for idx, p in zip(indices_np, probs_np):
        if idx != 0 and idx != prev:
            chars.append(IDX2CHAR.get(idx, ""))
            step_probs.append(float(p))
        prev = idx

    text = "".join(chars)
    conf = float(np.mean(step_probs)) if step_probs else 0.0
    return text, conf


def segment_receipt_words(pil_img):
    """
    OpenCV-based text detector for receipts:
    1. Binarize image (Otsu).
    2. Horizontal projection to segment text lines.
    3. Vertical projection / contours within each line to segment word boxes [x0, y0, x1, y1].
    4. Apply padding: vertical 15% height, horizontal max 6px.
    """
    gray = np.array(pil_img.convert("L"))
    h_im, w_im = gray.shape

    # Otsu thresholding (invert so text is white on black)
    _, binary = cv2.threshold(gray, 0, 255, cv2.THRESH_BINARY_INV + cv2.THRESH_OTSU)

    # Horizontal projection for lines
    row_sums = np.sum(binary, axis=1) / 255.0
    line_thresh = max(1.0, np.max(row_sums) * 0.05)

    in_line = False
    lines = []
    start_y = 0

    for y, val in enumerate(row_sums):
        if val > line_thresh and not in_line:
            in_line = True
            start_y = max(0, y - 3)
        elif val <= line_thresh and in_line:
            in_line = False
            end_y = min(h_im, y + 3)
            if (end_y - start_y) >= 10:
                lines.append((start_y, end_y))

    if in_line:
        end_y = h_im
        if (end_y - start_y) >= 10:
            lines.append((start_y, end_y))

    raw_word_boxes = []

    for sy, ey in lines:
        line_strip = binary[sy:ey, :]
        # Find contours or vertical projection on line strip
        col_sums = np.sum(line_strip, axis=0) / 255.0
        word_thresh = max(0.5, np.max(col_sums) * 0.03)

        in_word = False
        start_x = 0
        for x, val in enumerate(col_sums):
            if val > word_thresh and not in_word:
                in_word = True
                start_x = max(0, x - 2)
            elif val <= word_thresh and in_word:
                in_word = False
                end_x = min(w_im, x + 2)
                if (end_x - start_x) >= 5:
                    raw_word_boxes.append([start_x, sy, end_x, ey])

        if in_word:
            end_x = w_im
            if (end_x - start_x) >= 5:
                raw_word_boxes.append([start_x, sy, end_x, ey])

    # If line strip vertical projection didn't split well or found few words, fall back to contours on the whole strip
    if len(raw_word_boxes) == 0 and lines:
        for sy, ey in lines:
            raw_word_boxes.append([0, sy, w_im, ey])

    # Sort lines by top-to-bottom, then left-to-right
    # Group boxes into lines based on vertical overlap
    final_boxes = []
    for box in raw_word_boxes:
        x0, y0, x1, y1 = box
        box_h = y1 - y0
        # Padding: vertical 15% height, horizontal max 6px
        pad_v = int(0.15 * box_h)
        pad_h = min(6, int(0.05 * (x1 - x0)))

        nx0 = max(0, x0 - pad_h)
        ny0 = max(0, y0 - pad_v)
        nx1 = min(w_im, x1 + pad_h)
        ny1 = min(h_im, y1 + pad_v)
        final_boxes.append([nx0, ny0, nx1, ny1])

    # Sort boxes: sort by y0 primarily (with tolerance ~10px for same line), then x0
    final_boxes.sort(key=lambda b: (b[1] // 15, b[0]))
    return final_boxes


app = FastAPI(title="DigiSME Receipt OCR API", version="1.0.0")

app.add_middleware(
    CORSMiddleware,
    allow_origins=CORS_ORIGINS,
    allow_credentials=True,
    allow_methods=["*"],
    allow_headers=["*"],
)


@app.on_event("startup")
def startup_event():
    try:
        load_ocr_engine()
    except Exception as e:
        logger.error(f"Failed to load OCR engine at startup: {e}")
        if OCR_MODE == "real":
            raise e


@app.get("/health")
def health_check():
    return {
        "status": "ok",
        "model_version": MODEL_CONFIG.get("model_version", "unknown"),
        "mode": OCR_MODE
    }


def run_inference_on_crop(pil_crop):
    prep_cfg = MODEL_CONFIG.get("preprocess", {"mode": "fixed", "height": 32, "width": 256})
    mode = prep_cfg.get("mode", "fixed").lower()
    target_h = prep_cfg.get("height", 32)
    target_w_max = prep_cfg.get("width", 256)
    pad_val = prep_cfg.get("pad_value", 255)

    gray = pil_crop.convert("L")

    if mode == "keep_aspect":
        orig_w, orig_h = gray.size
        if orig_h <= 0:
            orig_h = 32
        target_w = int(round(target_h * (orig_w / orig_h)))
        if target_w > target_w_max:
            target_w = target_w_max
        target_w = max(8, target_w)

        resized = gray.resize((target_w, target_h), Image.Resampling.BILINEAR)
        arr_uint8 = np.array(resized, dtype=np.uint8)

        padded_uint8 = np.full((target_h, target_w_max), pad_val, dtype=np.uint8)
        padded_uint8[:, :target_w] = arr_uint8

        tensor = torch.tensor(padded_uint8, dtype=torch.float32).unsqueeze(0).unsqueeze(0) / 255.0
    else:
        resized = gray.resize((target_w_max, target_h), Image.Resampling.BILINEAR)
        tensor = torch.tensor(list(resized.getdata()), dtype=torch.float32).view(1, 1, target_h, target_w_max) / 255.0

    tensor = tensor.to(DEVICE)

    with torch.no_grad():
        preds = CRNN_MODEL(tensor).permute(1, 0, 2) # W, B, C
        text, conf = decode_with_confidence(preds[:, 0, :])
    return text, conf


@app.post("/ocr/word")
async def ocr_word(file: UploadFile = File(...)):
    contents = await file.read()
    if len(contents) > 5 * 1024 * 1024:
        raise HTTPException(status_code=400, detail={"error": "File size exceeds 5MB limit"})

    try:
        image = Image.open(io_bytes := io_stream(contents))
        image = ImageOps.exif_transpose(image)
    except Exception:
        raise HTTPException(status_code=400, detail={"error": "Invalid image file"})

    if OCR_MODE == "mock":
        time.sleep(0.2)
        return {
            "text": "Lavie",
            "confidence": 0.96,
            "model_version": MODEL_CONFIG.get("model_version", "mock-v1")
        }

    if CRNN_MODEL is None:
        raise HTTPException(status_code=500, detail={"error": "OCR model not loaded"})

    try:
        text, conf = run_inference_on_crop(image)
        return {
            "text": text,
            "confidence": round(conf, 4),
            "model_version": MODEL_CONFIG.get("model_version", "unknown")
        }
    except Exception as e:
        logger.error(f"Error during word OCR: {e}")
        raise HTTPException(status_code=500, detail={"error": str(e)})


import io

def io_stream(data: bytes):
    return io.BytesIO(data)


def extract_words_from_image(image):
    w, h = image.size
    if OCR_DETECTOR == "craft":
        if CRAFT_READER is None:
            raise RuntimeError("CRAFT reader not loaded")
        img_np = np.array(image.convert("RGB"))
        h_list, f_list = CRAFT_READER.detect(
            img_np,
            text_threshold=0.7,
            link_threshold=0.4,
            low_text=0.4,
            canvas_size=2560,
            mag_ratio=1.0,
            width_ths=0,
            min_size=5,
            add_margin=0
        )
        h_boxes = h_list[0] if len(h_list) > 0 else []
        f_boxes = f_list[0] if len(f_list) > 0 else []

        boxes = []
        for b in h_boxes:
            xmin, xmax, ymin, ymax = b
            boxes.append([int(xmin), int(ymin), int(xmax), int(ymax)])
        for poly in f_boxes:
            xs = [pt[0] for pt in poly]
            ys = [pt[1] for pt in poly]
            boxes.append([int(min(xs)), int(min(ys)), int(max(xs)), int(max(ys))])

        boxes = sort_boxes_to_lines(boxes)
    else:
        boxes = segment_receipt_words(image)

    def read_box(box):
        x0, y0, x1, y1 = box
        pad_v = int(OCR_PAD_Y * (y1 - y0))
        pad_h = min(6, int(0.05 * (x1 - x0)))
        padded = [max(0, x0 - pad_h), max(0, y0 - pad_v),
                  min(w, x1 + pad_h), min(h, y1 + pad_v)]
        crop = image.crop(tuple(padded))
        if crop.width < 3 or crop.height < 3:
            return None
        text, conf = run_inference_on_crop(crop)
        if not text.strip():
            return None
        return {"text": text, "confidence": round(conf, 4), "box": padded}

    gray = np.array(image.convert("L"))
    words_result = []

    for box in boxes:
        word = read_box(box)
        if word is None:
            continue
        found = [word]
        if OCR_SPLIT_GAP > 0:
            parts = split_box(gray, box, OCR_SPLIT_GAP)
            if len(parts) > 1:
                reads = [read_box(p) for p in parts]
                if all(r and is_word(r["text"]) for r in reads):
                    logger.info(f"split: {word['text']!r} -> {[r['text'] for r in reads]}")
                    found = reads
        words_result.extend(r for r in found if r["text"].strip())
    return words_result


@app.post("/ocr/invoice")
async def ocr_invoice(file: UploadFile = File(...)):
    contents = await file.read()
    if len(contents) > 5 * 1024 * 1024:
        raise HTTPException(status_code=400, detail={"error": "File size exceeds 5MB limit"})

    try:
        image = Image.open(io.BytesIO(contents))
        image = ImageOps.exif_transpose(image)
    except Exception:
        raise HTTPException(status_code=400, detail={"error": "Invalid image file"})

    w, h = image.size

    if OCR_MODE == "mock":
        return {
            "invoiceId": "d3b07384-d113-4ec6-a544-7708c9096232",
            "overallConfidence": 0.72,
            "items": [
                {
                    "name": "(Mẫu) Nước suối Lavie 500ml",
                    "unit": "chai",
                    "qty": 24,
                    "unitPrice": 3500,
                    "lineTotal": 84000,
                    "confidence": 0.95,
                    "barcode": "000000003",
                    "flags": []
                }
            ],
            "total": 84000,
            "supplierName": "(Mẫu) Công ty TNHH Phân Phối ABC",
            "engine": "mock",
            "reviewRequired": False,
            "note": "Mock invoice extraction",
            "warnings": []
        }

    if CRNN_MODEL is None:
        raise HTTPException(status_code=500, detail={"error": "OCR model not loaded"})

    try:
        words_result = extract_words_from_image(image)
        invoice_result = parse_invoice(words_result, [w, h])
        return invoice_result
    except Exception as e:
        logger.error(f"Error during structured invoice OCR: {e}")
        raise HTTPException(status_code=500, detail={"error": str(e)})


@app.post("/ocr/receipt")
async def ocr_receipt(file: UploadFile = File(...)):
    contents = await file.read()
    if len(contents) > 5 * 1024 * 1024:
        raise HTTPException(status_code=400, detail={"error": "File size exceeds 5MB limit"})

    try:
        image = Image.open(io.BytesIO(contents))
        image = ImageOps.exif_transpose(image)
    except Exception:
        raise HTTPException(status_code=400, detail={"error": "Invalid image file"})

    w, h = image.size
    start_time = time.time()

    if OCR_MODE == "mock":
        time.sleep(0.2)
        elapsed_ms = int((time.time() - start_time) * 1000)
        sample_words = [
            {"text": "CÔNG TY TNHH BÁN LẺ DIGISME", "confidence": 0.98, "box": [40, 30, 320, 55]},
            {"text": "HÓA ĐƠN THANH TOÁN", "confidence": 0.97, "box": [80, 65, 280, 90]},
            {"text": "Nước suối Lavie 500ml - 2 x 5,000", "confidence": 0.95, "box": [30, 120, 350, 145]},
            {"text": "Bánh quy Oreo 133g - 1 x 18,000", "confidence": 0.94, "box": [30, 155, 340, 180]},
            {"text": "Tổng cộng: 28,000 ₫", "confidence": 0.99, "box": [50, 200, 290, 225]}
        ]
        full_text = "\n".join([w["text"] for w in sample_words])
        return {
            "words": sample_words,
            "full_text": full_text,
            "image_size": [w, h],
            "model_version": MODEL_CONFIG.get("model_version", "mock-v1"),
            "processing_ms": elapsed_ms
        }

    if CRNN_MODEL is None:
        raise HTTPException(status_code=500, detail={"error": "OCR model not loaded"})

    try:
        words_result = extract_words_from_image(image)

        # Group lines or construct full text
        # Simple grouping by line y-center
        full_text_lines = []
        if words_result:
            current_line_y = words_result[0]["box"][1]
            current_line_words = []
            for wrd in words_result:
                if abs(wrd["box"][1] - current_line_y) > 15:
                    full_text_lines.append(" ".join([w["text"] for w in current_line_words]))
                    current_line_words = [wrd]
                    current_line_y = wrd["box"][1]
                else:
                    current_line_words.append(wrd)
            if current_line_words:
                full_text_lines.append(" ".join([w["text"] for w in current_line_words]))

        full_text = "\n".join(full_text_lines)
        elapsed_ms = int((time.time() - start_time) * 1000)

        return {
            "words": words_result,
            "full_text": full_text,
            "image_size": [w, h],
            "model_version": MODEL_CONFIG.get("model_version", "unknown"),
            "processing_ms": elapsed_ms
        }
    except Exception as e:
        logger.error(f"Error during receipt OCR processing: {e}")
        raise HTTPException(status_code=500, detail={"error": str(e)})
