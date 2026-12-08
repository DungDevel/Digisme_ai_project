"""Sinh dữ liệu tổng hợp (hóa đơn in và viết tay) cho OCR tiếng Việt.
Sử dụng tên sản phẩm, nhà cung cấp, đơn vị, số lượng, đơn giá có dấu. Seed cố định tái lập.
"""
import os
import json
import random
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont, ImageFilter, ImageOps
import numpy as np

OUTPUT_DIR = Path(__file__).resolve().parent / "data" / "synthetic"
IMAGES_DIR = OUTPUT_DIR / "images"
LABELS_DIR = OUTPUT_DIR / "labels"

SUPPLIERS = [
    "Công ty TNHH Phân Phối Thực Phẩm ABC",
    "CÔNG TY CP NƯỚC GIẢI KHÁT SÀI GÒN",
    "Tổng kho tiêu dùng Miền Nam",
    "Nhà phân phối Bánh kẹo Hùng Phát",
    "Công ty TNHH TMDV Thủy Hải Sản Minh Quân"
]

PRODUCTS = [
    ("Nước suối Lavie 500ml", "chai", 3500),
    ("Bánh quy Oreo 133g", "gói", 12000),
    ("Mì Hảo Hảo chua cay", "thùng", 110000),
    ("Dầu ăn Neptune 1L", "chai", 48000),
    ("Đường trắng Biên Hòa 1kg", "kg", 28000),
    ("Sữa tươi Vinamilk 1L", "lốc", 32000),
    ("Bia Heineken lon 330ml", "thùng", 410000),
    ("Nước ngọt Coca Cola 330ml", "thùng", 195000),
    ("Gạo thơm Jasmine 5kg", "túi", 85000),
    ("Nước mắm Nam Ngư 750ml", "chai", 34000)
]

def get_font(size=16, handwritten=False):
    # Try loading common Windows fonts or fallback to default
    font_paths = [
        "C:/Windows/Fonts/arial.ttf",
        "C:/Windows/Fonts/segoeui.ttf",
        "C:/Windows/Fonts/times.ttf"
    ]
    for path in font_paths:
        if os.path.exists(path):
            try:
                return ImageFont.truetype(path, size)
            except Exception:
                continue
    return ImageFont.load_default()

def generate_invoice(invoice_id, is_handwritten=False):
    width, height = 600, 800
    bg_color = (255, 255, 255) if not is_handwritten else (245, 243, 235)
    img = Image.new("RGB", (width, height), color=bg_color)
    draw = ImageDraw.Draw(img)

    font_title = get_font(20, is_handwritten)
    font_body = get_font(14, is_handwritten)

    # Header
    supplier = random.choice(SUPPLIERS)
    draw.text((30, 30), supplier, fill=(0, 0, 0), font=font_title)
    draw.text((30, 60), f"HÓA ĐƠN BÁN HÀNG #{invoice_id:04d}", fill=(0, 0, 0), font=font_body)
    draw.text((30, 85), "Ngày: 2026-12-07 10:30:00", fill=(50, 50, 50), font=font_body)
    draw.line([(30, 110), (570, 110)], fill=(0, 0, 0), width=2)

    # Table Header
    draw.text((40, 125), "Tên hàng", fill=(0, 0, 0), font=font_body)
    draw.text((320, 125), "SL", fill=(0, 0, 0), font=font_body)
    draw.text((380, 125), "Đơn giá", fill=(0, 0, 0), font=font_body)
    draw.text((480, 125), "Thành tiền", fill=(0, 0, 0), font=font_body)
    draw.line([(30, 150), (570, 150)], fill=(100, 100, 100), width=1)

    num_items = random.randint(3, 7)
    selected_products = random.sample(PRODUCTS, min(num_items, len(PRODUCTS)))

    items = []
    y = 165
    subtotal = 0
    for prod_name, unit, unit_price in selected_products:
        qty = random.randint(2, 50)
        line_total = qty * unit_price
        subtotal += line_total

        draw.text((40, y), f"{prod_name} ({unit})", fill=(0, 0, 0), font=font_body)
        draw.text((320, y), str(qty), fill=(0, 0, 0), font=font_body)
        draw.text((380, y), f"{unit_price:,}", fill=(0, 0, 0), font=font_body)
        draw.text((480, y), f"{line_total:,}", fill=(0, 0, 0), font=font_body)

        items.append({
            "name": prod_name,
            "unit": unit,
            "qty": qty,
            "unitPrice": unit_price,
            "lineTotal": line_total,
            "confidence": 1.0
        })
        y += 35

    draw.line([(30, y + 10), (570, y + 10)], fill=(100, 100, 100), width=1)
    draw.text((350, y + 25), f"TỔNG CỘNG: {subtotal:,} đ", fill=(0, 0, 0), font=font_title)

    # Apply noise / transform if handwritten or simulated distortion
    if is_handwritten:
        # Add slight rotation or noise
        img = img.rotate(random.uniform(-1.5, 1.5), fillcolor=(255, 255, 255))
        img = img.filter(ImageFilter.GaussianBlur(0.5))

    IMAGES_DIR.mkdir(parents=True, exist_ok=True)
    LABELS_DIR.mkdir(parents=True, exist_ok=True)

    img_filename = f"synth_{'hw' if is_handwritten else 'pr'}_{invoice_id:04d}.jpg"
    label_filename = f"synth_{'hw' if is_handwritten else 'pr'}_{invoice_id:04d}.json"

    img.save(IMAGES_DIR / img_filename, quality=90)

    record = {
        "invoiceId": f"synth-{invoice_id:04d}",
        "style": "handwritten" if is_handwritten else "printed",
        "supplierName": supplier,
        "total": subtotal,
        "items": items
    }
    with open(LABELS_DIR / label_filename, "w", encoding="utf-8") as f:
        json.dump(record, f, ensure_ascii=False, indent=2)

    return img_filename

def main():
    random.seed(20261207)
    print("Generating synthetic invoices...")
    # Generate 50 printed and 50 handwritten synthetic invoices
    for i in range(1, 51):
        generate_invoice(i, is_handwritten=False)
    for i in range(51, 101):
        generate_invoice(i, is_handwritten=True)
    print(f"Generated 100 synthetic invoices at {OUTPUT_DIR}")

if __name__ == "__main__":
    main()
