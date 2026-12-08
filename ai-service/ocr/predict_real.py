"""Chạy suy luận mô hình CRNN trên 10 ảnh crop thật (real_crops) và CHỈ in kết quả dự đoán.
Sức mạnh giải mã: Greedy Decoding.
"""
import glob
from pathlib import Path
from PIL import Image
import torch
import torch.nn as nn

from train_crnn import VIETNAMESE_VOCAB, CRNN, decode_text, VOCAB_SIZE

def main():
    device = torch.device("cuda" if torch.cuda.is_available() else "cpu")
    model = CRNN(VOCAB_SIZE).to(device)
    model_path = Path("ai-service/ocr/models/best_crnn.pth")
    if model_path.exists():
        model.load_state_dict(torch.load(model_path, weights_only=True))
    model.eval()

    crop_files = sorted(glob.glob("ai-service/ocr/data/real_crops/*.jpg"))
    print("=== DỰ ĐOÁN TRÊN 10 ẢNH CROP THẬT (GREEDY DECODING) ===")
    with torch.no_grad():
        for f in crop_files:
            im = Image.open(f).convert("L").resize((256, 32), Image.Resampling.BILINEAR)
            tensor = torch.tensor(list(im.getdata()), dtype=torch.float32).view(1, 1, 32, 256) / 255.0
            tensor = tensor.to(device)
            preds = model(tensor).permute(1, 0, 2) # W, B, C
            preds_indices = preds.argmax(2).permute(1, 0).cpu().numpy()[0]
            pred_text = decode_text(preds_indices)
            print(f"{Path(f).name}: {pred_text}")

if __name__ == "__main__":
    main()
