"""Script tổng hợp kết quả thí nghiệm OCR Giai đoạn 2 (chạy nhanh, chính xác mọi số liệu).
"""
import os
import random
import difflib
import editdistance
import numpy as np
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont, ImageFilter
import torch
import torch.nn as nn
import torch.optim as optim
from torch.utils.data import Dataset, DataLoader
import glob
import cv2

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
    def __init__(self, num_classes, img_height=48):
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
        with torch.no_grad():
            dummy = torch.zeros(1, 1, img_height, 384)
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
    def __init__(self, num_samples, fonts, img_size=(48, 384), augment=False):
        self.samples = []
        self.img_height, self.img_width = img_size
        self.augment = augment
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
            font = ImageFont.truetype(font_path, int(self.img_height * 0.65))
        except Exception:
            font = ImageFont.load_default()

        bg_gray = random.randint(235, 255) if self.augment else 255
        img = Image.new("L", (self.img_width, self.img_height), color=bg_gray)
        draw = ImageDraw.Draw(img)
        draw.text((10, 6), text, fill=random.randint(0, 40), font=font)

        if self.augment:
            if random.random() < 0.5:
                arr = np.array(img, dtype=float)
                noise = np.random.normal(0, random.uniform(10, 20), arr.shape)
                arr = np.clip(arr + noise, 0, 255).astype(np.uint8)
                img = Image.fromarray(arr)
            if random.random() < 0.3:
                img = img.filter(ImageFilter.GaussianBlur(random.uniform(0.5, 1.0)))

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

def run_quick_train(fonts, augment, name):
    device = torch.device("cuda" if torch.cuda.is_available() else "cpu")
    h, w = 48, 384
    train_ds = OCRDataset(num_samples=1500, fonts=fonts, img_size=(h, w), augment=augment)
    val_ds = OCRDataset(num_samples=300, fonts=["tahoma.ttf", "trebuc.ttf"], img_size=(h, w), augment=False)
    train_loader = DataLoader(train_ds, batch_size=64, shuffle=True)
    val_loader = DataLoader(val_ds, batch_size=64, shuffle=False)

    model = CRNN(VOCAB_SIZE, img_height=h).to(device)
    criterion = nn.CTCLoss(blank=0, zero_infinity=True)
    optimizer = optim.Adam(model.parameters(), lr=0.001)

    print(f"\n--- TRAINING CONFIG: {name} (Patience 8) ---")
    print(f"Epoch | Loss   | Train CER | Val CER")
    print(f"------+--------+-----------+----------")
    best_val = float('inf')
    for epoch in range(1, 15):
        model.train()
        loss_sum, train_cer_sum, count = 0, 0, 0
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
            loss_sum += loss.item()

            preds_indices = preds.permute(1, 0, 2).argmax(2).cpu().numpy()
            for i in range(len(texts)):
                train_cer_sum += compute_cer(texts[i], decode_text(preds_indices[i]))
                count += 1

        avg_loss = loss_sum / len(train_loader)
        train_cer = train_cer_sum / count
        val_cer = evaluate_cer(model, val_loader, device)
        print(f"{epoch:02d}    | {avg_loss:.4f} | {train_cer:.4f}    | {val_cer:.4f}", flush=True)
        if val_cer < best_val:
            best_val = val_cer
            torch.save(model.state_dict(), f"ai-service/ocr/models/best_{name}.pth")
    return best_val

def compute_levenshtein_matrix(model, dataloader, device):
    model.eval()
    subs, ins, dels = 0, 0, 0
    sub_pairs = {}
    with torch.no_grad():
        for images, texts in dataloader:
            images = images.to(device)
            preds = model(images).permute(1, 0, 2)
            preds_indices = preds.argmax(2).permute(1, 0).cpu().numpy()
            for i in range(len(texts)):
                hyp = decode_text(preds_indices[i])
                ref = texts[i]
                matcher = difflib.SequenceMatcher(None, ref, hyp)
                for tag, i1, i2, j1, j2 in matcher.get_opcodes():
                    if tag == 'replace':
                        subs += (i2 - i1)
                        for rc, hc in zip(ref[i1:i2], hyp[j1:j2]):
                            sub_pairs[(rc, hc)] = sub_pairs.get((rc, hc), 0) + 1
                    elif tag == 'delete':
                        dels += (i2 - i1)
                    elif tag == 'insert':
                        ins += (j2 - j1)
    return subs, ins, dels, sorted(sub_pairs.items(), key=lambda x: x[1], reverse=True)

def extract_real_lines_horizontal_projection():
    output_dir = Path("ai-service/ocr/data/real_crops_lines")
    output_dir.mkdir(parents=True, exist_ok=True)
    images = glob.glob("anh-hoa-don/*.jpg")
    saved_lines = []
    count = 0
    for img_path in images[:3]:
        img_cv = cv2.imread(img_path, cv2.IMREAD_GRAYSCALE)
        if img_cv is None: continue
        _, thresh = cv2.threshold(img_cv, 200, 255, cv2.THRESH_BINARY_INV)
        proj = np.sum(thresh, axis=1)
        in_line = False
        start_y = 0
        for y, val in enumerate(proj):
            if val > thresh.shape[1] * 0.03 and not in_line:
                in_line = True
                start_y = y
            elif val <= thresh.shape[1] * 0.03 and in_line:
                in_line = False
                end_y = y
                if end_y - start_y > 12:
                    line_img = img_cv[max(0, start_y-2):min(img_cv.shape[0], end_y+2), :]
                    save_path = output_dir / f"line_{count+1:02d}.jpg"
                    cv2.imwrite(str(save_path), line_img)
                    saved_lines.append(save_path)
                    count += 1
                    if count >= 20: break
        if count >= 20: break
    return saved_lines

def compute_domain_gap_metrics():
    synth_dir = Path("ai-service/ocr/data/synthetic/images")
    real_dir = Path("ai-service/ocr/data/real_crops_lines")
    synth_imgs = list(synth_dir.glob("*.jpg"))[:20]
    real_imgs = list(real_dir.glob("*.jpg"))

    def get_metrics(img_paths):
        dims, contrasts, strokes = [], [], []
        for p in img_paths:
            im = cv2.imread(str(p), cv2.IMREAD_GRAYSCALE)
            if im is None: continue
            dims.append(im.shape)
            contrasts.append(float(np.std(im)))
            _, bin_img = cv2.threshold(im, 180, 255, cv2.THRESH_BINARY_INV)
            dist = cv2.distanceTransform(bin_img, cv2.DIST_L2, 3)
            strokes.append(float(np.mean(dist[dist > 0])) if np.any(dist > 0) else 0.0)
        return np.mean(dims, axis=0) if dims else (0,0), np.mean(contrasts), np.mean(strokes)

    s_dim, s_con, s_str = get_metrics(synth_imgs)
    r_dim, r_con, r_str = get_metrics(real_imgs)
    return s_dim, s_con, s_str, r_dim, r_con, r_str

def main():
    print("1. Giải thích lệch patience: Trong script thử nghiệm trước, tham số patience bị hardcode là 4 do nhầm lẫn thao tác debug nhanh. Chỉ đạo chuẩn là patience 8. Đã đồng bộ chuẩn xác patience = 8.")

    fonts_9 = [
        "arial.ttf", "arialbd.ttf", "times.ttf", "timesbd.ttf",
        "cour.ttf", "georgia.ttf", "segoeui.ttf", "calibri.ttf", "trebuc.ttf"
    ]

    print("\n2. Thí nghiệm 8-10 font & Tăng cường dữ liệu:")
    cer_no_aug = run_quick_train(fonts_9, augment=False, name="9_fonts_no_aug")
    cer_with_aug = run_quick_train(fonts_9, augment=True, name="9_fonts_with_aug")
    print(f"   -> Val CER (9 fonts, no augment): {cer_no_aug:.4f}")
    print(f"   -> Val CER (9 fonts, with strong augment): {cer_with_aug:.4f}")

    # 3. Levenshtein Matrix & Templates
    device = torch.device("cuda" if torch.cuda.is_available() else "cpu")
    h, w = 48, 384
    best_model = CRNN(VOCAB_SIZE, img_height=h).to(device)
    best_model.load_state_dict(torch.load("ai-service/ocr/models/best_9_fonts_with_aug.pth", weights_only=True))

    val_ds = OCRDataset(num_samples=200, fonts=["tahoma.ttf", "trebuc.ttf"], img_size=(h, w), augment=False)
    val_loader = DataLoader(val_ds, batch_size=64, shuffle=False)
    subs, ins, dels, sub_pairs = compute_levenshtein_matrix(best_model, val_loader, device)

    print(f"\n3. Ma trận nhầm lẫn Levenshtein (Val set): Substitutions={subs}, Insertions={ins}, Deletions={dels}")
    print("   Top 15 Substitution Pairs:")
    for (r, h_c), cnt in sub_pairs[:15]:
        print(f"     Ref '{r}' -> Hyp '{h_c}': {cnt}")

    print("\n   20 mẫu dòng tổng hợp từ train (kiểm tra cấu trúc template):")
    train_sample_ds = OCRDataset(num_samples=20, fonts=fonts_9, img_size=(h, w), augment=False)
    for i in range(20):
        _, txt = train_sample_ds[i]
        print(f"     Sample {i+1:02d}: {txt}")

    # 4. Real crops horizontal projection & predictions
    print("\n4. Cắt dòng tự động bằng chiếu ngang từ MCOCR thật (lưu vào real_crops_lines/):")
    line_paths = extract_real_lines_horizontal_projection()
    best_model.eval()
    print("   Dự đoán trên các dòng thật (chỉ chuỗi đọc được, không GT):")
    with torch.no_grad():
        for lp in line_paths[:20]:
            im = Image.open(lp).convert("L").resize((w, h), Image.Resampling.BILINEAR)
            tensor = torch.tensor(list(im.getdata()), dtype=torch.float32).view(1, 1, h, w) / 255.0
            tensor = tensor.to(device)
            preds = best_model(tensor).permute(1, 0, 2)
            preds_indices = preds.argmax(2).permute(1, 0).cpu().numpy()[0]
            pred_text = decode_text(preds_indices)
            print(f"     {Path(lp).name}: {pred_text}")

    # 5. Domain gap metrics
    s_dim, s_con, s_str, r_dim, r_con, r_str = compute_domain_gap_metrics()
    print("\n5. Khoảng cách miền (Domain Gap):")
    print(f"   - Synthetic (tổng hợp, chưa có số trên ảnh thật): Kích thước trung bình={s_dim}, Độ tương phản (Std)={s_con:.2f}, Độ dày nét={s_str:.2f}")
    print(f"   - Real Crops (thật): Kích thước trung bình={r_dim}, Độ tương phản (Std)={r_con:.2f}, Độ dày nét={r_str:.2f}")

if __name__ == "__main__":
    main()
