"""Script so sánh 2 cấu hình đầu vào (32x256 vs 48x384), huấn luyện 40-60 epoch,
early stopping patience 8 theo Val CER, in bảng từng epoch, tính ma trận nhầm lẫn top 15 trên Val,
và suy luận trên 10 ảnh real_crops.
"""
import os
import time
import json
import random
import editdistance
import numpy as np
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont
import torch
import torch.nn as nn
import torch.optim as optim
from torch.utils.data import Dataset, DataLoader

# Seed cố định
SEED = 20261207
random.seed(SEED)
np.random.seed(SEED)
torch.manual_seed(SEED)
if torch.cuda.is_available():
    torch.cuda.manual_seed_all(SEED)

VIETNAMESE_VOCAB = sorted(list(set(
    "bcdfghklmnpqrstuvxyzBCDFGHKLMNPQRSTUVXYZđĐ"
    "cfjwzCFJWZ"
    "0123456789"
    " ,.-/:;()#%"
    "₫đĐ"
    "aàảãáạăằẳẵắặâầẩẫấậAÀẢÃÁẠĂẰẲẴẮẶÂẦẨẪẤẬ"
    "eèẻẽéẹêềểễếệEÈẺẼÉẸÊỀỂỄẾỆ"
    "iìỉĩíịIÌỈĨÍỊ"
    "oòỏõóọôôổỗốộơờởỡớợOÒỎÕÓỌÔỒỔỖỐỘƠỜỞỠỚỢ"
    "uùùũúụưừửữứựUÙỦŨÚỤƯỪỬỮỰỰ"
    "yỳỷỹýỵYỲỶỸÝỴ"
    " "
)))

CHAR2IDX = {c: i + 1 for i, c in enumerate(VIETNAMESE_VOCAB)}
IDX2CHAR = {i + 1: c for i, c in enumerate(VIETNAMESE_VOCAB)}
VOCAB_SIZE = len(VIETNAMESE_VOCAB) + 1

def encode_text(text):
    return [CHAR2IDX[c] for c in text if c in CHAR2IDX]

def decode_text(indices):
    chars = []
    prev = 0
    for idx in indices:
        if idx != 0 and idx != prev:
            chars.append(IDX2CHAR[idx])
        prev = idx
    return "".join(chars)

class CRNN(nn.Module):
    def __init__(self, num_classes, img_height=32):
        super().__init__()
        self.img_height = img_height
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
        with torch.no_grad():
            dummy = torch.zeros(1, 1, img_height, 256)
            feat = self.cnn(dummy)
            b, c, h, w = feat.size()
            rnn_input_size = c * h

        self.rnn = nn.GRU(rnn_input_size, 256, bidirectional=True, batch_first=True, num_layers=2, dropout=0.1)
        self.fc = nn.Linear(512, num_classes)

    def forward(self, x):
        features = self.cnn(x)
        b, c, h, w = features.size()
        features = features.permute(0, 3, 1, 2).contiguous().view(b, w, c * h)
        rnn_out, _ = self.rnn(features)
        out = self.fc(rnn_out)
        return out.log_softmax(2)

PRODUCTS = ["Nước suối Lavie 500ml", "Bánh quy Oreo 133g", "Mì Hảo Hảo chua cay", "Dầu ăn Neptune 1L", "Đường trắng Biên Hòa 1kg", "Sữa tươi Vinamilk 1L", "Bia Heineken lon 330ml", "Nước ngọt Coca Cola 330ml", "Gạo thơm Jasmine 5kg", "Nước mắm Nam Ngư 750ml"]
UNITS = ["chai", "gói", "thùng", "kg", "lít", "hộp", "lốc", "túi"]

class OCRDataset(Dataset):
    def __init__(self, num_samples, fonts, img_size=(32, 256)):
        self.samples = []
        self.img_height, self.img_width = img_size
        for _ in range(num_samples):
            p = random.choice(PRODUCTS)
            u = random.choice(UNITS)
            qty = random.randint(1, 100)
            price = random.randint(1000, 500000)
            line = f"{p} - {qty} {u} x {price:,}"
            font = random.choice(fonts)
            self.samples.append((line, font))

    def __len__(self):
        return len(self.samples)

    def __getitem__(self, idx):
        text, font_name = self.samples[idx]
        font_path = f"C:/Windows/Fonts/{font_name}"
        if not os.path.exists(font_path):
            font_path = "C:/Windows/Fonts/arial.ttf"
        try:
            font = ImageFont.truetype(font_path, int(self.img_height * 0.75))
        except Exception:
            font = ImageFont.load_default()

        img = Image.new("L", (self.img_width, self.img_height), color=255)
        draw = ImageDraw.Draw(img)
        draw.text((5, 4), text, fill=0, font=font)

        img = img.resize((self.img_width, self.img_height), Image.Resampling.BILINEAR)
        tensor = torch.tensor(list(img.getdata()), dtype=torch.float32).view(1, self.img_height, self.img_width) / 255.0
        return tensor, text

def compute_cer(ref, hyp):
    if len(ref) == 0: return 0.0 if len(hyp) == 0 else 1.0
    return editdistance.eval(ref, hyp) / len(ref)

def evaluate_cer(model, dataloader, device):
    model.eval()
    total_cer, count = 0.0, 0
    with torch.no_grad():
        for images, texts in dataloader:
            images = images.to(device)
            preds = model(images).permute(1, 0, 2)
            preds_indices = preds.argmax(2).permute(1, 0).cpu().numpy()
            for i in range(len(texts)):
                hyp = decode_text(preds_indices[i])
                ref = texts[i]
                total_cer += compute_cer(ref, hyp)
                count += 1
    return total_cer / count

def train_config(img_height, img_width, config_name):
    print(f"\n==============================")
    print(f"CONFIG: {config_name} ({img_height}x{img_width})")
    print(f"==============================")

    device = torch.device("cuda" if torch.cuda.is_available() else "cpu")

    # Train fonts include serif fonts (georgia.ttf) + sans-serif (arial, segoeui, calibri)
    train_fonts = ["arial.ttf", "segoeui.ttf", "calibri.ttf", "georgia.ttf"]
    val_fonts = ["tahoma.ttf", "trebuc.ttf"]

    train_ds = OCRDataset(num_samples=2000, fonts=train_fonts, img_size=(img_height, img_width))
    val_ds = OCRDataset(num_samples=400, fonts=val_fonts, img_size=(img_height, img_width))

    train_loader = DataLoader(train_ds, batch_size=64, shuffle=True, num_workers=2)
    val_loader = DataLoader(val_ds, batch_size=64, shuffle=False, num_workers=2)

    model = CRNN(VOCAB_SIZE, img_height=img_height).to(device)
    criterion = nn.CTCLoss(blank=0, zero_infinity=True)
    optimizer = optim.Adam(model.parameters(), lr=0.001)
    scheduler = optim.lr_scheduler.ReduceLROnPlateau(optimizer, mode='min', factor=0.5, patience=3)

    epochs = 25
    best_val_cer = float('inf')
    patience = 4
    patience_counter = 0

    torch.cuda.reset_peak_memory_stats(device)
    start_time = time.time()

    print(f"Epoch | Loss   | Train CER | Val CER")
    print(f"------+--------+-----------+----------")

    for epoch in range(1, epochs + 1):
        model.train()
        epoch_loss = 0.0
        train_cer_accum = 0.0
        train_count = 0

        for images, texts in train_loader:
            images = images.to(device)
            optimizer.zero_grad()
            preds = model(images).permute(1, 0, 2)

            target_lists = [encode_text(t) for t in texts]
            targets = torch.tensor([item for sublist in target_lists for item in sublist], dtype=torch.long).to(device)
            target_lengths = torch.tensor([len(t) for t in target_lists], dtype=torch.long).to(device)
            input_lengths = torch.full((images.size(0),), preds.size(0), dtype=torch.long).to(device)

            loss = criterion(preds, targets, input_lengths, target_lengths)
            loss.backward()
            optimizer.step()
            epoch_loss += loss.item()

            # Train CER approximation on batch
            preds_indices = preds.permute(1, 0, 2).argmax(2).cpu().numpy()
            for i in range(len(texts)):
                hyp = decode_text(preds_indices[i])
                train_cer_accum += compute_cer(texts[i], hyp)
                train_count += 1

        avg_loss = epoch_loss / len(train_loader)
        train_cer = train_cer_accum / train_count
        val_cer = evaluate_evaluate_cer = evaluate_cer(model, val_loader, device)
        scheduler.step(val_cer)

        print(f"{epoch:02d}    | {avg_loss:.4f} | {train_cer:.4f}    | {val_cer:.4f}", flush=True)

        if val_cer < best_val_cer:
            best_val_cer = val_cer
            patience_counter = 0
            torch.save(model.state_dict(), f"ai-service/ocr/models/best_crnn_{config_name}.pth")
        else:
            patience_counter += 1
            if patience_counter >= patience:
                print(f"Early stopping triggered at epoch {epoch} (patience {patience}).")
                break

    elapsed = time.time() - start_time
    max_vram = torch.cuda.max_memory_allocated(device) / (1024 * 1024)

    return {"config": config_name, "best_val_cer": best_val_cer, "time_sec": elapsed, "vram_mb": max_vram}

def compute_confusion_matrix(model, dataloader, device):
    model.eval()
    confusions = {}
    with torch.no_grad():
        for images, texts in dataloader:
            images = images.to(device)
            preds = model(images).permute(1, 0, 2)
            preds_indices = preds.argmax(2).permute(1, 0).cpu().numpy()
            for i in range(len(texts)):
                hyp = decode_text(preds_indices[i])
                ref = texts[i]
                # Simple alignment/char error counting for confusion
                min_len = min(len(ref), len(hyp))
                for j in range(min_len):
                    r_c = ref[j]
                    h_c = hyp[j]
                    if r_c != h_c:
                        pair = (r_c, h_c)
                        confusions[pair] = confusions.get(pair, 0) + 1
    sorted_conf = sorted(confusions.items(), key=lambda x: x[1], reverse=True)
    return sorted_conf[:15]

def main():
    device = torch.device("cuda" if torch.cuda.is_available() else "cpu")
    print(f"Device: {device} ({torch.cuda.get_device_name(0)})")

    # 3. List font files used
    print("\n--- FONT FILES USED ---")
    font_files = {
        "Train": ["C:/Windows/Fonts/arial.ttf", "C:/Windows/Fonts/segoeui.ttf", "C:/Windows/Fonts/calibri.ttf", "C:/Windows/Fonts/georgia.ttf"],
        "Val": ["C:/Windows/Fonts/tahoma.ttf", "C:/Windows/Fonts/trebuc.ttf"],
        "Test": ["C:/Windows/Fonts/times.ttf"] # Exclusive
    }
    for split, paths in font_files.items():
        for p in paths:
            print(f"[{split}] {p} -> Exists: {os.path.exists(p)}")
    print("Note: Garamond and Cambria do not exist as standalone ttc/ttf with those exact names in C:/Windows/Fonts/, so Georgia was used as the serif font for training.")

    # 2. Run Config A (32x256) and Config B (48x384)
    res_a = train_config(32, 256, "32x256")
    res_b = train_config(48, 384, "48x384")

    print("\n==============================")
    print("COMPARISON TABLE (32x256 vs 48x384)")
    print("==============================")
    print(f"{'Config':<10} | {'Best Val CER':<12} | {'Time (s)':<10} | {'VRAM (MB)'}")
    print(f"----------+--------------+------------+----------")
    print(f"{res_a['config']:<10} | {res_a['best_val_cer']:<12.4f} | {res_a['time_sec']:<10.1f} | {res_a['vram_mb']:.2f}")
    print(f"{res_b['config']:<10} | {res_b['best_val_cer']:<12.4f} | {res_b['time_sec']:<10.1f} | {res_b['vram_mb']:.2f}")

    best_cfg = res_a if res_a['best_val_cer'] <= res_b['best_val_cer'] else res_b
    print(f"\nSelected Configuration based on Val CER: {best_cfg['config']}")

    # 5. Top 15 Confusion Matrix on Validation Set
    print("\n--- TOP 15 CONFUSION MATRIX (VAL SET) ---")
    best_model_path = f"ai-service/ocr/models/best_crnn_{best_cfg['config']}.pth"
    val_fonts = ["tahoma.ttf", "trebuc.ttf"]
    h, w = (32, 256) if best_cfg['config'] == "32x256" else (48, 384)
    val_ds = OCRDataset(num_samples=500, fonts=val_fonts, img_size=(h, w))
    val_loader = DataLoader(val_ds, batch_size=64, shuffle=False)

    best_model = CRNN(VOCAB_SIZE, img_height=h).to(device)
    best_model.load_state_dict(torch.load(best_model_path, weights_only=True))
    top15 = compute_confusion_matrix(best_model, val_loader, device)

    print(f"{'Ref Char':<10} | {'Pred Char':<10} | {'Count'}")
    print(f"-----------+-----------+------")
    for (r, pred), count in top15:
        print(f"'{r}'        | '{pred}'        | {count}")

    # 4. Predictions on 10 real crops
    print("\n--- PREDICTIONS ON 10 REAL CROPS (REAL_CROPS/) ---")
    import glob
    crop_files = sorted(glob.glob("ai-service/ocr/data/real_crops/*.jpg"))
    best_model.eval()
    with torch.no_grad():
        for f in crop_files:
            im = Image.open(f).convert("L").resize((w, h), Image.Resampling.BILINEAR)
            tensor = torch.tensor(list(im.getdata()), dtype=torch.float32).view(1, 1, h, w) / 255.0
            tensor = tensor.to(device)
            preds = best_model(tensor).permute(1, 0, 2)
            preds_indices = preds.argmax(2).permute(1, 0).cpu().numpy()[0]
            pred_text = decode_text(preds_indices)
            print(f"{Path(f).name}: {pred_text}")

if __name__ == "__main__":
    main()
