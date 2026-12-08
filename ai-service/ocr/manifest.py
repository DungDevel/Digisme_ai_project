"""Tạo manifest chia tập dữ liệu theo từng hóa đơn, khóa bằng mã băm SHA-256.
Đảm bảo không rò rỉ dữ liệu giữa train, val và test (đặc biệt khóa ít nhất 20 mẫu cho tập test).
"""
import os
import json
import hashlib
import random
from pathlib import Path

def compute_sha256(file_path):
    sha256_hash = hashlib.sha256()
    with open(file_path, "rb") as f:
        for byte_block in iter(lambda: f.read(4096), b""):
            sha256_hash.update(byte_block)
    return sha256_hash.hexdigest()

def create_manifest():
    data_dir = Path("ai-service/ocr/data/synthetic")
    images_dir = data_dir / "images"
    labels_dir = data_dir / "labels"

    if not images_dir.exists():
        print("Images directory not found. Run data_generator.py first.")
        return

    label_files = sorted(list(labels_dir.glob("*.json")))
    random.seed(20261207)
    random.shuffle(label_files)

    records = []
    for lf in label_files:
        with open(lf, "r", encoding="utf-8") as f:
            meta = json.load(f)
        img_name = lf.stem + ".jpg"
        img_path = images_dir / img_name
        img_hash = compute_sha256(img_path) if img_path.exists() else ""

        records.append({
            "invoiceId": meta["invoiceId"],
            "style": meta["style"],
            "imagePath": str(img_path.relative_to(Path("ai-service/ocr"))),
            "sha256": img_hash,
            "labelPath": str(lf.relative_to(Path("ai-service/ocr")))
        })

    # Split: 20% test (at least 20 locked), 20% val, 60% train
    test_size = max(20, int(len(records) * 0.2))
    val_size = int(len(records) * 0.2)

    test_set = records[:test_size]
    val_set = records[test_size:test_size+val_size]
    train_set = records[test_size+val_size:]

    manifest = {
        "train": train_set,
        "val": val_set,
        "test": test_set
    }

    manifest_path = data_dir / "manifest.json"
    with open(manifest_path, "w", encoding="utf-8") as f:
        json.dump(manifest, f, ensure_ascii=False, indent=2)

    print(f"Manifest created at {manifest_path}:")
    print(f"  - Train: {len(train_set)}")
    print(f"  - Val:   {len(val_set)}")
    print(f"  - Test:  {len(test_set)} (Locked)")

if __name__ == "__main__":
    create_manifest()
