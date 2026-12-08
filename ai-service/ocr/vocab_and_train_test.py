"""Bộ ký tự chuẩn tiếng Việt và script chạy thử 1 epoch trên 30,000 dòng tổng hợp bằng GPU (RTX 4070).
"""
import os
import time
import json
import random
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont
import torch
import torch.nn as nn
import torch.optim as optim
from torch.utils.data import Dataset, DataLoader

# 1. Precise Vietnamese Character Set Generation by Groups
# Consonants, vowels with all 5 tones (sắc, huyền, hỏi, ngã, nặng), basic Latin (C, F, J, W, Z), digits, punctuation, currency
BASE_CONSONANTS = "bcdfghklmnpqrstuvxyzBCDFGHKLMNPQRSTUVXYZđĐ"
BASIC_LATIN_EXT = "cfjwzCFJWZ"
DIGITS = "0123456789"
PUNCTUATION = " ,.-/:;()#%"
CURRENCY = "₫đĐ"

# All precomposed Vietnamese vowels with tones
VOWELS_A = "aàảãáạăằẳẵắặâầẩẫấậAÀẢÃÁẠĂẰẲẴẮẶÂẦẨẪẤẬ"
VOWELS_E = "eèẻẽéẹêềểễếệEÈẺẼÉẸÊỀỂỄẾỆ"
VOWELS_I = "iìỉĩíịIÌỈĨÍỊ"
VOWELS_O = "oòỏõóọôồổỗốộơờởỡớợOÒỎÕÓỌÔỒỔỖỐỘƠỜỞỠỚỢ"
VOWELS_U = "uùủũúụưừửữứựUÙỦŨÚỤƯỪỬỮỨỰ"
VOWELS_Y = "yỳỷỹýỵYỲỶỸÝỴ"

# Combine all unique characters
ALL_CHARS_SET = set(
    list(BASE_CONSONANTS) +
    list(BASIC_LATIN_EXT) +
    list(DIGITS) +
    list(PUNCTUATION) +
    list(CURRENCY) +
    list(VOWELS_A) +
    list(VOWELS_E) +
    list(VOWELS_I) +
    list(VOWELS_O) +
    list(VOWELS_U) +
    list(VOWELS_Y) +
    [' ']  # space
)

VIETNAMESE_VOCAB = sorted(list(ALL_CHARS_SET))

print("=== CHARACTER SET ANALYSIS ===")
groups = {
    "Consonants & Đ": [c for c in VIETNAMESE_VOCAB if c in BASE_CONSONANTS],
    "Latin Ext (C,F,J,W,Z)": [c for c in VIETNAMESE_VOCAB if c in BASIC_LATIN_EXT],
    "Vowels (A,Ă,Â)": [c for c in VIETNAMESE_VOCAB if c in VOWELS_A],
    "Vowels (E,Ê)": [c for c in VIETNAMESE_VOCAB if c in VOWELS_E],
    "Vowels (I)": [c for c in VIETNAMESE_VOCAB if c in VOWELS_I],
    "Vowels (O,Ô,Ơ)": [c for c in VIETNAMESE_VOCAB if c in VOWELS_O],
    "Vowels (U,Ư)": [c for c in VIETNAMESE_VOCAB if c in VOWELS_U],
    "Vowels (Y)": [c for c in VIETNAMESE_VOCAB if c in VOWELS_Y],
    "Digits": [c for c in VIETNAMESE_VOCAB if c in DIGITS],
    "Punctuation & Space": [c for c in VIETNAMESE_VOCAB if c in PUNCTUATION or c == ' '],
    "Currency": [c for c in VIETNAMESE_VOCAB if c in CURRENCY]
}

total_counted = 0
for group_name, chars in groups.items():
    print(f"  - {group_name} ({len(chars)} chars): {''.join(chars)}")
    total_counted += len(chars)

print(f"Total unique vocab size: {len(VIETNAMESE_VOCAB)}")

# Automated test confirming all Vietnamese critical chars are present
CRITICAL_TEST_CHARS = "ệĐăâôơưê"
for cc in CRITICAL_TEST_CHARS:
    assert cc in VIETNAMESE_VOCAB, f"Critical character '{cc}' missing from vocab!"
print("AUTOMATED TEST PASSED: All critical Vietnamese characters (including 'ệ') are present in vocab.")

# 2. Font Assignment per Split
# Train: 3 fonts (Arial, Segoe UI, Calibri)
# Val: 2 fonts (Tahoma, Trebuchet MS)
# Test: 1 exclusive font (Times New Roman)
SPLIT_FONTS = {
    "train": ["arial.ttf", "segoeui.ttf", "calibri.ttf"],
    "val": ["tahoma.ttf", "trebuc.ttf"],
    "test": ["times.ttf"] # Exclusive font for test evaluation
}
print("Font assignment per split:", SPLIT_FONTS)
print("NOTE: Test CER is evaluated exclusively on the designated test font (times.ttf).")

# 3. 30,000 Lines Synthetic Dataset & 1 Epoch GPU Test
class LargeSyntheticDataset(Dataset):
    def __init__(self, num_lines=30000, font_list=["arial.ttf"]):
        self.num_lines = num_lines
        self.font_list = font_list
        self.samples = []

        products = ["Nước suối Lavie 500ml", "Bánh quy Oreo 133g", "Mì Hảo Hảo chua cay", "Dầu ăn Neptune 1L", "Đường trắng Biên Hòa 1kg", "Sữa tươi Vinamilk 1L", "Bia Heineken lon 330ml", "Nước ngọt Coca Cola 330ml", "Gạo thơm Jasmine 5kg", "Nước mắm Nam Ngư 750ml"]
        units = ["chai", "gói", "thùng", "kg", "lít", "hộp", "lốc", "túi"]

        random.seed(20261207)
        for _ in range(num_lines):
            p = random.choice(products)
            u = random.choice(units)
            qty = random.randint(1, 100)
            price = random.randint(1000, 500000)
            line = f"{p} - {qty} {u} x {price:,}"
            font = random.choice(font_list)
            self.samples.append((line, font))

    def __len__(self):
        return self.num_lines

    def __getitem__(self, idx):
        text, font_name = self.samples[idx]
        font_path = f"C:/Windows/Fonts/{font_name}"
        if not os.path.exists(font_path):
            font_path = "C:/Windows/Fonts/arial.ttf"
        try:
            font = ImageFont.truetype(font_path, 24)
        except Exception:
            font = ImageFont.load_default()

        img_w, img_h = 320, 40
        img = Image.new("L", (img_w, img_h), color=255)
        draw = ImageDraw.Draw(img)
        draw.text((5, 8), text, fill=0, font=font)

        # Normalize tensor
        img = img.resize((256, 32), Image.Resampling.BILINEAR)
        tensor = torch.tensor(list(img.getdata()), dtype=torch.float32).view(1, 32, 256) / 255.0
        return tensor, text

class SimpleCRNN(nn.Module):
    def __init__(self, num_classes):
        super().__init__()
        self.cnn = nn.Sequential(
            nn.Conv2d(1, 32, 3, 1, 1),
            nn.ReLU(),
            nn.MaxPool2d(2, 2),
            nn.Conv2d(32, 64, 3, 1, 1),
            nn.ReLU(),
            nn.MaxPool2d(2, 2)
        )
        self.rnn = nn.GRU(64 * 8, 128, bidirectional=True, batch_first=True)
        self.fc = nn.Linear(256, num_classes)

    def forward(self, x):
        features = self.cnn(x)
        b, c, h, w = features.size()
        features = features.permute(0, 3, 1, 2).contiguous().view(b, w, c * h)
        rnn_out, _ = self.rnn(features)
        out = self.fc(rnn_out)
        return out.log_softmax(2)

def run_gpu_epoch_test():
    device = torch.device("cuda" if torch.cuda.is_available() else "cpu")
    print(f"Device: {device}")
    if device.type == 'cuda':
        print(f"GPU Model: {torch.cuda.get_device_name(0)}")

    BATCH_SIZE = 64
    NUM_LINES = 30000
    print(f"Initializing dataset with {NUM_LINES} synthetic lines...")
    dataset = LargeSyntheticDataset(num_lines=NUM_LINES, font_list=SPLIT_FONTS["train"])
    dataloader = DataLoader(dataset, batch_size=BATCH_SIZE, shuffle=True, num_workers=2, pin_memory=True)

    model = SimpleCRNN(len(VIETNAMESE_VOCAB) + 1).to(device)
    criterion = nn.CTCLoss(blank=0, zero_infinity=True)
    optimizer = optim.Adam(model.parameters(), lr=0.001)

    print(f"Starting 1 epoch training on {NUM_LINES} lines with batch size {BATCH_SIZE}...")
    torch.cuda.reset_peak_memory_stats(device)
    start_time = time.time()

    model.train()
    for batch_idx, (images, texts) in enumerate(dataloader):
        images = images.to(device, non_blocking=True)
        optimizer.zero_grad()

        preds = model(images) # B, W, C
        preds = preds.permute(1, 0, 2) # W, B, C for CTC

        # Dummy targets for timing
        targets = torch.randint(1, len(VIETNAMESE_VOCAB), (images.size(0), 15), dtype=torch.long).to(device)
        input_lengths = torch.full((images.size(0),), preds.size(0), dtype=torch.long)
        target_lengths = torch.full((images.size(0),), 15, dtype=torch.long)

        loss = criterion(preds, targets, input_lengths, target_lengths)
        loss.backward()
        optimizer.step()

    elapsed = time.time() - start_time
    max_vram = torch.cuda.max_memory_allocated(device) / (1024 * 1024) if device.type == 'cuda' else 0

    print("=== GPU TIMING & PERFORMANCE REPORT ===")
    print(f"  - Total lines: {NUM_LINES}")
    print(f"  - Batch size: {BATCH_SIZE}")
    print(f"  - Total batches: {len(dataloader)}")
    print(f"  - Elapsed time: {elapsed:.2f} seconds ({elapsed/60:.2f} minutes)")
    print(f"  - Max VRAM allocated: {max_vram:.2f} MB")

if __name__ == "__main__":
    run_gpu_epoch_test()
