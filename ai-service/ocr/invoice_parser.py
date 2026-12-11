"""
invoice_parser.py: chuyen words (text + box) cua OCR thanh hoa don co cau truc.
Chi dung thu vien chuan.
"""
import re
import uuid
import difflib
import unicodedata
from statistics import median


def normalize_text(text):
    if not text:
        return ""
    s = "".join(c for c in unicodedata.normalize("NFD", text) if unicodedata.category(c) != "Mn")
    return s.replace("đ", "d").replace("Đ", "D").lower().strip()


# So tien: co dau ngan cach (25.600), tu 4 chu so tro len, hoac co hau to d/₫.
# parse_money nhan ca chuoi nguoi go ("30000 VND").
MONEY_RE = re.compile(r"^-?(\d{1,3}([.,]\d{3})+|\d{4,9}|\d{1,3}(?=[đd₫]))\s*(đ|d|₫|vnd)?$", re.I)
GROUP_RE = re.compile(r"^\d{3}([.,]\d{3})*[đd₫]?$", re.I)


def parse_money(text):
    if not text:
        return None
    t = text.strip().rstrip(".,-:")
    if not MONEY_RE.match(t):
        return None
    value = int(re.sub(r"\D", "", t))
    if value >= 1_000_000_000:
        return None
    return -value if t.startswith("-") else value


def validate_ean13(barcode):
    if len(barcode) != 13 or not barcode.isdigit():
        return False
    digits = [int(c) for c in barcode]
    checksum = sum(d * (3 if i % 2 else 1) for i, d in enumerate(digits[:12]))
    return (10 - checksum % 10) % 10 == digits[12]


def barcode_of(text):
    t = text.strip().rstrip(".,-:")
    return t if t.isdigit() and 11 <= len(t) <= 14 else None


def _cx(w):
    return (w["box"][0] + w["box"][2]) / 2


def _cy(w):
    return (w["box"][1] + w["box"][3]) / 2


def estimate_slope(words, h):
    """Do nghieng cua dong chu, uoc luong tu cac cap tu dung canh nhau."""
    slopes = []
    for a in words:
        near = [b for b in words
                if -0.3 * h < b["box"][0] - a["box"][2] < 1.5 * h and _cx(b) > _cx(a)
                and abs(_cy(b) - _cy(a)) < 0.5 * h]
        if near:
            b = min(near, key=lambda w: w["box"][0])
            slopes.append((_cy(b) - _cy(a)) / (_cx(b) - _cx(a)))
    return median(slopes) if len(slopes) >= 5 else 0.0


def sort_words_to_lines(words):
    if not words:
        return []
    h = median(w["box"][3] - w["box"][1] for w in words)
    slope = estimate_slope(words, h)
    keyed = sorted(((_cy(w) - slope * _cx(w), w) for w in words), key=lambda p: p[0])
    groups = []
    for y, w in keyed:
        # So voi tam trung binh cua dong, khong cho dong "no" dan ra
        if groups and y - sum(groups[-1][0]) / len(groups[-1][0]) <= 0.45 * h:
            groups[-1][0].append(y)
            groups[-1][1].append(w)
        else:
            groups.append(([y], [w]))
    return [sorted(g[1], key=lambda w: w["box"][0]) for g in groups]


def merge_number_groups(line):
    """Ghep '25' + '600' thanh '25600' khi OCR tach tai dau cham ngan."""
    out = []
    for w in line:
        text = w["text"].strip()
        if out:
            prev = out[-1]
            h = w["box"][3] - w["box"][1]
            head, tail = prev["text"].rstrip(".,"), text.lstrip("-.,").rstrip(".,")
            if (re.match(r"^-?\d{1,3}([.,]\d{3})*$", head) and GROUP_RE.match(tail)
                    and w["box"][0] - prev["box"][2] < 0.8 * h):
                prev["text"] = head + "." + tail
                prev["box"] = prev["box"][:2] + w["box"][2:]
                prev["confidence"] = min(prev["confidence"], w["confidence"])
                continue
        out.append({"text": text, "box": list(w["box"]), "confidence": w["confidence"]})
    return out


def line_text(line):
    return normalize_text(" ".join(w["text"] for w in line))


HEADER_WORDS = ["mat", "hang", "tenhang", "don", "gia", "sl", "tien", "t.tien", "thanh", "thnh"]


def is_header_line(line):
    tokens = line_text(line).split()
    hits = sum(1 for t in tokens if t in HEADER_WORDS)
    return hits >= 3 or "tenhang" in tokens or "mat hang" in " ".join(tokens)


def total_priority(line):
    """0: khong phai dong tong; 1: dong 'tong...'; 2: dong tong phai thanh toan."""
    t = line_text(line)
    if "phai" in t and "toan" in t:
        return 2
    if "thanh toan" in t or "phai t.toan" in t:
        return 2
    if t.startswith("tong"):
        return 1
    return 0


def is_discount_label(word):
    t = normalize_text(word).strip(":.-")
    return t == "km" or difflib.SequenceMatcher(None, t, "coupon").ratio() >= 0.8 or t == "giam"


FOOTER_PHRASES = ["cam on", "hotline", "website", "tax invoice", "tien mat", "tra lai",
                  "tien khach", "so tham chieu", "id the", "diem tich"]


def split_tokens(line):
    """Tach mot dong thanh barcode, cac so tien (trai sang phai), so luong, chu."""
    barcode, moneys, small, words = None, [], [], []
    for w in line:
        t = w["text"]
        if barcode is None and barcode_of(t):
            barcode = barcode_of(t)
            continue
        value = parse_money(t)
        if value is not None:
            moneys.append((value, w))
        elif re.match(r"^[1-9]\d?$", t):
            small.append((int(t), w))
        elif re.match(r"^\d{3}[đd]?[.,]?$", t):
            continue  # manh so tien bi mat phan dau
        else:
            words.append(w)
    return barcode, moneys, small, words


def is_summary(line):
    """Dong cong tien truoc thue / tien thue o cuoi bang."""
    t = line_text(line)
    return "truoc thue" in t or "tien thue" in t or t.startswith("cong tien")


def is_tax_line(line):
    t = line_text(line)
    return t.startswith("vat") or t.startswith("thue")


UNITS = {"cai", "hop", "chai", "goi", "thung", "lon", "kg", "bich", "loc", "cuon", "bo", "bao", "vi"}
SKU_RE = re.compile(r"^[A-Z]{2,4}\d{2,6}$")


def columns_of(header_line):
    """Vi tri x cua cot DVT va SL, neu bang co."""
    columns = {}
    for w in header_line:
        t = normalize_text(w["text"]).strip(".:")
        if t in ("dvt", "sl"):
            columns[t] = _cx(w)
    return columns


def take_columns(line, columns):
    """Rut don vi tinh va so luong theo cot; tra ve (con lai, unit, qty)."""
    rest, unit, qty = [], None, None
    for w in line:
        reach = 2.5 * (w["box"][3] - w["box"][1])
        near = lambda key: key in columns and abs(_cx(w) - columns[key]) <= reach
        if unit is None and near("dvt") and normalize_text(w["text"]) in UNITS:
            unit = w["text"]
        elif qty is None and near("sl") and re.match(r"^[1-9]\d{0,3}$", w["text"]):
            qty = int(w["text"])
        else:
            rest.append(w)
    return rest, unit, qty


def new_item(name_words):
    return {"name_words": list(name_words), "barcode": None, "qty": None, "unitPrice": None,
            "lineTotal": None, "discount": 0, "unit": "", "tax": 0, "conf": [w["confidence"] for w in name_words]}


def fill_numbers(item, barcode, moneys, qty, line):
    item["barcode"] = barcode or item["barcode"]
    values = [abs(v) for v, _ in moneys]
    if values:
        item["lineTotal"] = values[-1]
        if len(values) >= 2:
            item["unitPrice"] = values[-2]
    item["qty"] = qty
    if len(values) == 1 and any(re.match(r"^\d{3}[đd]?[.,]?$", w["text"])
                                and w["box"][0] > moneys[-1][1]["box"][2] for w in line):
        item["unitPrice"], item["lineTotal"] = values[0], None
    item["conf"] += [w["confidence"] for w in line]


def parse_table(rows, columns):
    items, pending, discount_mode = [], None, False
    for line in rows:
        if is_tax_line(line):
            # Thue cua mat hang ngay tren; so cuoi cung la tien thue
            moneys = split_tokens(line)[1]
            if items and moneys:
                items[-1]["tax"] += abs(moneys[-1][0])
            continue
        line, unit, column_qty = take_columns(line, columns)
        barcode, moneys, small, words = split_tokens(line)
        if column_qty is not None:
            small = [(column_qty, None)]
        text = line_text(line)
        if any(p in text for p in FOOTER_PHRASES):
            continue
        has_text = any(re.search(r"[^\W\d_]{2,}", w["text"]) for w in words)

        if line and (is_discount_label(line[0]["text"]) or any(v < 0 for v, _ in moneys)):
            if pending:
                items.append(pending)
                pending = None
            if moneys and items:
                items[-1]["discount"] += abs(moneys[-1][0])
                discount_mode = False
            else:
                discount_mode = True
            continue
        if discount_mode:
            if moneys and items:
                items[-1]["discount"] += abs(moneys[-1][0])
                discount_mode = False
                continue
            if barcode or not has_text:
                continue
            discount_mode = False

        if barcode or (moneys and not has_text):
            # Dong so lieu: thuoc ve ten hang ngay tren
            item = pending
            if item is None:
                if items and not barcode:
                    continue
                item = new_item([])
            qty = small[-1][0] if small else None
            fill_numbers(item, barcode, moneys, qty, line)
            # Ten nam cung dong voi barcode
            item["name_words"] += [w for w in words if re.search(r"[^\W\d_]{3,}", w["text"])]
            items.append(item)
            pending = None
        elif moneys and has_text and any(w["box"][0] < moneys[0][1]["box"][0] for w in words):
            # Ten va so lieu cung mot dong
            item = pending or new_item([])
            pending = None
            first_x = moneys[0][1]["box"][0]
            qty = column_qty
            if qty is None and small and small[-1][1]["box"][0] > min(w["box"][0] for w in words):
                qty = small[-1][0]
            item["name_words"] += [w for w in words if w["box"][0] < first_x
                                   and not re.match(r"^0+[đd]?$", w["text"])]
            fill_numbers(item, None, moneys, qty, line)
            item["unit"] = unit or item["unit"]
            items.append(item)
        elif has_text:
            if pending is None:
                pending = new_item(line)
            else:
                pending["name_words"] += line
                pending["conf"] += [w["confidence"] for w in line]
    return items


def finish_item(raw):
    flags = []
    qty, price, total = raw["qty"], raw["unitPrice"], raw["lineTotal"]
    if qty is None and price and total and total % price == 0:
        qty = total // price
    if qty is None:
        flags.append("qty_missing")
    if total is None:
        total = 0
        flags.append("line_total_missing")
    elif qty and price and total not in (qty * price, qty * price + raw["tax"]):
        # OCR mat chu so dau: chi sua khi phan doc duoc trung duoi cua gia tri tinh ra
        expected = qty * price + raw["tax"]
        if total >= 1000 and str(expected).endswith(str(total)):
            total = expected
            flags.append("line_total_corrected")
        else:
            flags.append("price_mismatch")
    code = raw["barcode"]
    if code and not (len(code) in (12, 13) and validate_ean13(code.zfill(13))):
        flags.append("barcode_invalid")
    words = [w["text"] for w in raw["name_words"] if w["text"] != "-"]
    sku = next((t for t in words if SKU_RE.match(t)), None)
    name = " ".join(t for t in words if t != sku)
    if not name:
        flags.append("name_missing")
    conf = raw["conf"]
    return {"name": name or "Sản phẩm", "sku": sku, "unit": raw["unit"], "tax": raw["tax"], "qty": qty, "unitPrice": price,
            "lineTotal": total, "discount": raw["discount"],
            "confidence": round(sum(conf) / len(conf), 4) if conf else 0.0,
            "barcode": code, "flags": flags}


def find_supplier(lines):
    for line in lines:
        # Bo logo chuoi cua hang
        words = [w["text"] for w in line
                 if difflib.SequenceMatcher(None, normalize_text(w["text"]), "vincommerce").ratio() < 0.7]
        if len(words) >= 2 and sum(c.isalpha() for c in "".join(words)) >= 4:
            return " ".join(words)
    return None


def parse_invoice(words, image_size):
    warnings = []
    lines = [merge_number_groups(l) for l in sort_words_to_lines(words)]

    header = next((i for i, l in enumerate(lines) if is_header_line(l)), None)
    start = 0 if header is None else header + 1
    end = next((i for i in range(start, len(lines))
                if total_priority(lines[i]) or is_summary(lines[i])), None)

    total, best = 0, 0
    for i in range(start, len(lines)):
        priority = total_priority(lines[i])
        if not priority or "giam" in line_text(lines[i]).split():
            continue
        values = [v for v, _ in split_tokens(lines[i])[1] if v > 0]
        if values and priority > best:
            total, best = values[-1], priority

    raw_items = parse_table(lines[start:end], columns_of(lines[header]) if header is not None else {}) if lines else []
    items = [finish_item(r) for r in raw_items]

    if not words:
        warnings.append("empty_words")
    if header is None and words:
        warnings.append("header_not_found")
    if not total:
        warnings.append("total_missing")
    elif sum(i["lineTotal"] - i["discount"] for i in items) != total:
        warnings.append("total_mismatch")

    overall = sum(i["confidence"] for i in items) / len(items) if items else 0.0
    return {
        "invoiceId": str(uuid.uuid4()),
        "overallConfidence": round(overall, 4),
        "items": items,
        "total": total,
        "supplierName": find_supplier(lines[:header] if header is not None else lines[:5]),
        "engine": "crnn-ctc",
        "reviewRequired": bool(warnings) or any(i["flags"] for i in items) or overall < 0.85,
        "note": "Parsed by invoice_parser",
        "warnings": warnings,
    }
