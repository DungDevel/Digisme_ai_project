"""Cắt 10 dòng chữ thực tế từ ảnh MCOCR (anh-hoa-don/) lưu vào ai-service/ocr/data/real_crops/,
chạy suy luận mô hình và chỉ in kết quả dự đoán (không tự viết GT).
"""
import os
import glob
from pathlib import Path
from PIL import Image

def extract_real_crops():
    output_dir = Path("ai-service/ocr/data/real_crops")
    output_dir.mkdir(parents=True, exist_ok=True)

    images = glob.glob("anh-hoa-don/*.jpg")
    if not images:
        print("No MCOCR images found in anh-hoa-don/")
        return

    selected = images[:10]
    cropped_paths = []

    for idx, img_path in enumerate(selected):
        try:
            im = Image.open(img_path)
            w, h = im.size
            # Crop a region in the receipt body
            box = (int(w * 0.1), int(h * 0.3), int(w * 0.9), int(h * 0.45))
            crop = im.crop(box)
            save_path = output_dir / f"real_crop_{idx+1:02d}.jpg"
            crop.save(save_path)
            cropped_paths.append(save_path)
        except Exception as e:
            print(f"Error cropping {img_path}: {e}")

    print(f"Saved {len(cropped_paths)} real crops to {output_dir}")
    return cropped_paths

if __name__ == "__main__":
    extract_real_crops()
