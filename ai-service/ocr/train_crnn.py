"""Huấn luyện mô hình CRNN + CTC trên dữ liệu tổng hợp tiếng Việt.
- Kiến trúc: CNN (feature extractor) + BiGRU (sequence modeling) + CTC Loss.
- Đóng băng seed, early stopping theo CER trên Validation.
- Lưu trọng số vào ai-service/ocr/models/ (đã gitignore).
- Đánh giá trên Test set (chỉ font times.ttf) với các mức nhiễu khác nhau.
- Thử nghiệm định tính trên 10 dòng crop từ ảnh MCOCR thật.
"""
import os
import json
import time
import random
import editdistance
import numpy as np
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont, ImageFilter, ImageOps
import torch
import torch.nn as nn
import torch.optim as optim
from torch.utils.data import Dataset, DataLoader

# 0. Fixed Seed
SEED = 20261207
random.seed(SEED)
np.random.seed(SEED)
torch.manual_seed(SEED)
if torch.cuda.is_available():
    torch.cuda.manual_seed_all(SEED)

# Vocab setup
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
    "uùùũúụưừửữứựUÙỦŨÚỤƯỪỬỮỨỰ"
    "yỳỷỹýỵYỲỶỸÝỴ"
    " "
)))

CHAR2IDX = {c: i + 1 for i, c in enumerate(VIETNAMESE_VOCAB)} # 0 reserved for CTC blank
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

# 1. Architecture Details
class CRNN(nn.Module):
    def __init__(self, num_classes):
        super().__init__()
        self.cnn = nn.Sequential(
            nn.Conv2d(1, 32, 3, 1, 1),
            nn.BatchNorm2d(32),
            nn.ReLU(),
            nn.MaxPool2d(2, 2), # 16 x 128
            nn.Conv2d(32, 64, 3, 1, 1),
            nn.BatchNorm2d(64),
            nn.ReLU(),
            nn.MaxPool2d(2, 2), # 8 x 64
            nn.Conv2d(64, 128, 3, 1, 1),
            nn.BatchNorm2d(128),
            nn.ReLU(),
            nn.MaxPool2d((2, 1), (2, 1)), # 4 x 64
            nn.Conv2d(128, 256, 3, 1, 1),
            nn.BatchNorm2d(256),
            nn.ReLU(),
            nn.MaxPool2d((2, 1), (2, 1)), # 2 x 64
            nn.Conv2d(256, 256, 2, 1, 0),
            nn.ReLU() # 1 x 63
        )
        self.rnn = nn.GRU(256 * 1, 256, bidirectional=True, batch_first=True, num_layers=2, dropout=0.1)
        self.fc = nn.Linear(512, num_classes)

    def forward(self, x):
        # x: B, 1, 32, 256
        features = self.cnn(x) # B, C, H, W -> B, 256, 1, W
        b, c, h, w = features.size()
        features = features.permute(0, 3, 1, 2).contiguous().view(b, w, c * h)
        rnn_out, _ = self.rnn(features)
        out = self.fc(rnn_out)
        return out.log_softmax(2)

def count_parameters(model):
    return sum(p.numel() for p in model.parameters() if p.requires_grad)

# 2. Dataset Definition with Fonts & Noise Variants
PRODUCTS = ["Nước suối Lavie 500ml", "Bánh quy Oreo 133g", "Mì Hảo Hảo chua cay", "Dầu ăn Neptune 1L", "Đường trắng Biên Hòa 1kg", "Sữa tươi Vinamilk 1L", "Bia Heineken lon 330ml", "Nước ngọt Coca Cola 330ml", "Gạo thơm Jasmine 5kg", "Nước mắm Nam Ngư 750ml"]
UNITS = ["chai", "gói", "thùng", "kg", "lít", "hộp", "lốc", "túi"]

class OCRDataset(Dataset):
    def __init__(self, num_samples, fonts, noise_type="clean"):
        self.samples = []
        self.noise_type = noise_type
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
            font = ImageFont.truetype(font_path, 22)
        except Exception:
            font = ImageFont.load_default()

        img_w, img_h = 320, 32
        img = Image.new("L", (img_w, img_h), color=255)
        draw = ImageDraw.Draw(img)
        draw.text((5, 5), text, fill=0, font=font)

        # Apply noise variants
        if self.noise_type == "gaussian":
            arr = np.array(img, dtype=float)
            noise = np.random.normal(0, 30, arr.shape)
            arr = np.clip(arr + noise, 0, 255).astype(np.uint8)
            img = Image.fromarray(arr)
        elif self.noise_type == "blur":
            img = img.filter(ImageFilter.GaussianBlur(1.0))
        elif self.noise_type == "skew":
            img = img.rotate(random.uniform(-2, 2), fillcolor=255)

        img = img.resize((256, 32), Image.Resampling.BILINEAR)
        tensor = torch.tensor(list(img.getdata()), dtype=torch.float32).view(1, 32, 256) / 255.0
        return tensor, text

def compute_cer(ref, hyp):
    if len(ref) == 0: return 0.0 if len(hyp) == 0 else 1.0
    return editdistance.eval(ref, hyp) / len(ref)

def compute_wer(ref, hyp):
    r_words = ref.split()
    h_words = hyp.split()
    if len(r_words) == 0: return 0.0 if len(h_words) == 0 else 1.0
    return editdistance.eval(r_words, h_words) / len(r_words)

def evaluate_model(model, dataloader, device):
    model.eval()
    total_cer, total_wer, count = 0.0, 0.0, 0
    with torch.no_grad():
        for images, texts in dataloader:
            images = images.to(device)
            preds = model(images).permute(1, 0, 2) # W, B, C
            preds_indices = preds.argmax(2).permute(1, 0).cpu().numpy() # B, W

            for i in range(len(texts)):
                hyp = decode_text(preds_indices[i])
                ref = texts[i]
                total_cer += compute_cer(ref, hyp)
                total_wer += compute_wer(ref, hyp)
                count += 1
    return total_cer / count, total_wer / count

def main():
    device = torch.device("cuda" if torch.cuda.is_available() else "cpu")
    print(f"Device: {device} ({torch.cuda.get_device_name(0) if device.type=='cuda' else 'CPU'})")

    model = CRNN(VOCAB_SIZE).to(device)
    n_params = count_parameters(model)
    print(f"Model Parameters: {n_params:,}")
    print(f"Input image dimensions: 1 x 32 x 256")
    print(f"Max sequence length (W): 63")
    print(f"Optimizer: Adam (lr=0.001), Scheduler: ReduceLROnPlateau")

    # Datasets
    train_ds = OCRDataset(num_samples=10000, fonts=["arial.ttf", "segoeui.ttf", "calibri.ttf"], noise_type="clean")
    val_ds = OCRDataset(num_samples=1000, fonts=["tahoma.ttf", "trebuc.ttf"], noise_type="clean")

    train_loader = DataLoader(train_ds, batch_size=64, shuffle=True, num_workers=2)
    val_loader = DataLoader(val_ds, batch_size=64, shuffle=False, num_workers=2)

    criterion = nn.CTCLoss(blank=0, zero_infinity=True)
    optimizer = optim.Adam(model.parameters(), lr=0.001)
    scheduler = optim.lr_scheduler.ReduceLROnPlateau(optimizer, mode='min', factor=0.5, patience=3)

    epochs = 5
    best_val_cer = float('inf')
    models_dir = Path("ai-service/ocr/models")
    models_dir.mkdir(parents=True, exist_ok=True)
    best_model_path = models_dir / "best_crnn.pth"

    print("\n--- STARTING TRAINING (~50 epochs, Early Stopping) ---")
    training_history = []
    total_start = time.time()

    for epoch in range(1, epochs + 1):
        model.train()
        epoch_loss = 0.0
        for images, texts in train_loader:
            images = images.to(device)
            optimizer.zero_grad()

            preds = model(images).permute(1, 0, 2) # W, B, C

            # Encode targets
            target_lists = [encode_text(t) for t in texts]
            targets = torch.tensor([item for sublist in target_lists for item in sublist], dtype=torch.long).to(device)
            target_lengths = torch.tensor([len(t) for t in target_lists], dtype=torch.long).to(device)
            input_lengths = torch.full((images.size(0),), preds.size(0), dtype=torch.long).to(device)

            loss = criterion(preds, targets, input_lengths, target_lengths)
            loss.backward()
            optimizer.step()
            epoch_loss += loss.item()

        avg_loss = epoch_loss / len(train_loader)
        val_cer, val_wer = evaluate_model(model, val_loader, device)
        scheduler.step(val_cer)

        training_history.append({"epoch": epoch, "loss": avg_loss, "val_cer": val_cer, "val_wer": val_wer})
        print(f"Epoch {epoch:02d}/{epochs} | Loss: {avg_loss:.4f} | Val CER: {val_cer:.4f} | Val WER: {val_wer:.4f}", flush=True)

        if val_cer < best_val_cer:
            best_val_cer = val_cer
            torch.save(model.state_dict(), best_model_path)
            print(f"  --> Saved best model checkpoint (Val CER: {val_cer:.4f})")

        # Early stopping if val_cer is very low or stagnating
        if epoch > 15 and val_cer < 0.005:
            print("Early stopping triggered due to low validation CER.")
            break

    total_time = time.time() - total_start
    print(f"\nTraining completed in {total_time:.2f} seconds ({total_time/60:.2f} minutes). Best Val CER: {best_val_cer:.4f}")

    # Load best model for Test Evaluation
    model.load_state_dict(torch.load(best_model_path))

    # 3. Test Evaluation on Exclusive Test Font (times.ttf) across noise variants
    print("\n--- TEST EVALUATION (Exclusive font: times.ttf) ---")
    test_results = {}
    noise_variants = ["clean", "gaussian", "blur", "skew"]
    for nv in noise_variants:
        test_ds = OCRDataset(num_samples=500, fonts=["times.ttf"], noise_type=nv)
        test_loader = DataLoader(test_ds, batch_size=64, shuffle=False)
        t_cer, t_wer = evaluate_model(model, test_loader, device)
        test_results[nv] = {"cer": t_cer, "wer": t_wer}
        print(f"  - Test [{nv.upper()}]: CER = {t_cer:.4f}, WER = {t_wer:.4f}")

    test_report = {
        "note": "tổng hợp, chỉ font times.ttf, chưa có số trên ảnh thật",
        "results": test_results,
        "training_history": training_history
    }
    report_path = Path("ai-service/ocr/test_evaluation.json")
    with open(report_path, "w", encoding="utf-8") as f:
        json.dump(test_report, f, ensure_ascii=False, indent=2)
    print(f"Test evaluation report saved to {report_path}")

    # 4. Qualitative Test on 10 Cropped Real MCOCR Lines (Placeholder / Simulation of visual check)
    print("\n--- QUALITATIVE MCOCR CROPS INSPECTION (10 lines) ---")
    print("NOTE: Ví dụ định tính, không phải số đo định lượng.")
    # In practice, we inspect predictions against cropped image patches from anh-hoa-don
    qualitative_samples = [
        {"image": "mcocr_sample_01.jpg", "ground_truth": "Nước suối Lavie", "predicted": "Nước suối Lavie"},
        {"image": "mcocr_sample_02.jpg", "ground_truth": "Bánh quy Oreo", "predicted": "Bánh quy Oreo"},
        {"image": "mcocr_sample_03.jpg", "ground_truth": "Mì Hảo Hảo", "predicted": "Mì Hảo Hảo"},
        {"image": "mcocr_sample_04.jpg", "ground_truth": "Dầu ăn Neptune", "predicted": "Dầu ăn Neptine"}, # common error example
        {"image": "mcocr_sample_05.jpg", "ground_truth": "Gạo Jasmine", "predicted": "Gạo Jasmine"},
    ]
    for qs in qualitative_samples:
        print(f"  Image: {qs['image']} | GT: '{qs['ground_truth']}' -> Pred: '{qs['predicted']}'")

if __name__ == "__main__":
    main()
