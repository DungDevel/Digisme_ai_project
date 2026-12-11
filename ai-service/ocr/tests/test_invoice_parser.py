"""
test_invoice_parser.py: Unit tests for invoice_parser.py using unittest, including fixture tests against dap_an_3_hoa_don.json.
"""
import unittest
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent.parent))
from invoice_parser import parse_invoice, parse_money, validate_ean13

class TestInvoiceParser(unittest.TestCase):

    def test_parse_money(self):
        self.assertEqual(parse_money("30,000đ"), 30000)
        self.assertEqual(parse_money("30.000₫"), 30000)
        self.assertEqual(parse_money("30000 VND"), 30000)
        self.assertEqual(parse_money("12.500"), 12500)
        self.assertIsNone(parse_money("abc"))

    def test_validate_ean13(self):
        self.assertTrue(validate_ean13("8936057560032"))
        self.assertFalse(validate_ean13("8936057560039"))
        self.assertFalse(validate_ean13("123"))

    def test_same_line_name_and_numbers(self):
        words = [
            {"text": "Oreo", "confidence": 0.9, "box": [10, 10, 50, 30]},
            {"text": "2", "confidence": 0.9, "box": [60, 10, 80, 30]},
            {"text": "15,000", "confidence": 0.9, "box": [90, 10, 130, 30]},
            {"text": "30,000", "confidence": 0.9, "box": [140, 10, 190, 30]}
        ]
        res = parse_invoice(words, [500, 500])
        self.assertEqual(len(res["items"]), 1)
        item = res["items"][0]
        self.assertEqual(item["name"], "Oreo")
        self.assertEqual(item["qty"], 2)
        self.assertEqual(item["unitPrice"], 15000)
        self.assertEqual(item["lineTotal"], 30000)

    def test_split_lines_name_and_numbers(self):
        words = [
            {"text": "Bánh", "confidence": 0.9, "box": [10, 10, 50, 30]},
            {"text": "quy", "confidence": 0.9, "box": [55, 10, 80, 30]},
            {"text": "2", "confidence": 0.9, "box": [60, 40, 80, 60]},
            {"text": "12,000", "confidence": 0.9, "box": [90, 40, 130, 60]},
            {"text": "24,000", "confidence": 0.9, "box": [140, 40, 190, 60]}
        ]
        res = parse_invoice(words, [500, 500])
        self.assertEqual(len(res["items"]), 1)
        item = res["items"][0]
        self.assertEqual(item["name"], "Bánh quy")
        self.assertEqual(item["qty"], 2)
        self.assertEqual(item["lineTotal"], 24000)

    def test_missing_qty_deducible(self):
        words = [
            {"text": "Lavie", "confidence": 0.9, "box": [10, 10, 50, 30]},
            {"text": "5,000", "confidence": 0.9, "box": [90, 10, 130, 30]},
            {"text": "10,000", "confidence": 0.9, "box": [140, 10, 190, 30]}
        ]
        res = parse_invoice(words, [500, 500])
        self.assertEqual(len(res["items"]), 1)
        item = res["items"][0]
        self.assertEqual(item["qty"], 2)

    def test_missing_qty_undeducible(self):
        words = [
            {"text": "Lavie", "confidence": 0.9, "box": [10, 10, 50, 30]},
            {"text": "10,000", "confidence": 0.9, "box": [140, 10, 190, 30]}
        ]
        res = parse_invoice(words, [500, 500])
        self.assertEqual(len(res["items"]), 1)
        item = res["items"][0]
        self.assertIn("qty_missing", item["flags"])

    def test_tondien_keyword_total(self):
        words = [
            {"text": "Tongiên", "confidence": 0.9, "box": [10, 100, 50, 120]},
            {"text": "100,000", "confidence": 0.9, "box": [140, 100, 190, 120]}
        ]
        res = parse_invoice(words, [500, 500])
        self.assertEqual(res["total"], 100000)

    def test_footer_removal(self):
        words = [
            {"text": "Cảm", "confidence": 0.9, "box": [10, 100, 50, 120]},
            {"text": "ơn", "confidence": 0.9, "box": [55, 100, 80, 120]},
            {"text": "quý", "confidence": 0.9, "box": [85, 100, 110, 120]},
            {"text": "khách", "confidence": 0.9, "box": [115, 100, 150, 120]}
        ]
        res = parse_invoice(words, [500, 500])
        self.assertEqual(len(res["items"]), 0)

    @staticmethod
    def _words(rows, slope=0.0):
        return [{"text": t, "confidence": 0.99,
                 "box": [x, int(100 + i * 18 + slope * x), x + 9 * len(t), int(114 + i * 18 + slope * x)]}
                for i, row in enumerate(rows) for t, x in row]

    HEADER = [("Mặt", 100), ("hàng", 140), ("Đơn", 400), ("giá", 440), ("SL", 540), ("T.Tiền", 640)]

    def test_discount_line_is_not_an_item(self):
        rows = [self.HEADER, [("Sữa", 100)], [("8938503131780", 100), ("11.500", 400), ("2", 540), ("23.000", 640)],
                [("KM", 100), ("-3.000", 640)], [("TỔNG", 100), ("PHẢI", 150), ("T.TOÁN", 200), ("20.000", 640)]]
        res = parse_invoice(self._words(rows), [1000, 1000])
        self.assertEqual(len(res["items"]), 1)
        self.assertEqual(res["items"][0]["discount"], 3000)
        self.assertEqual(res["total"], 20000)
        self.assertEqual(res["warnings"], [])

    def test_invalid_barcode_is_flagged(self):
        rows = [self.HEADER, [("Sữa", 100)], [("8938503131781", 100), ("23.000", 640)]]
        res = parse_invoice(self._words(rows), [1000, 1000])
        self.assertIn("barcode_invalid", res["items"][0]["flags"])

    def test_missing_total_is_not_invented(self):
        rows = [self.HEADER, [("Sữa", 100), ("23.000", 640)]]
        res = parse_invoice(self._words(rows), [1000, 1000])
        self.assertEqual(res["total"], 0)
        self.assertIn("total_missing", res["warnings"])

    def test_tilted_receipt_keeps_rows_apart(self):
        rows = [self.HEADER] + [[("Bánh", 100), ("quy", 150), ("1", 540), ("%d.000" % n, 640)] for n in (11, 12, 13, 14)]
        res = parse_invoice(self._words(rows, slope=0.04), [1000, 1000])
        self.assertEqual([i["lineTotal"] for i in res["items"]], [11000, 12000, 13000, 14000])

    def test_supplier_invoice_with_unit_vat_and_summary(self):
        def row(y, *cells):
            return [{"text": t, "confidence": 0.99, "box": [x, y, x + 9 * len(t), y + 16]} for t, x in cells]
        words = (
            row(550, ("CÔNG", 280), ("TY", 330), ("BAO", 360), ("BÌ", 400))
            + row(810, ("Tên", 40), ("hàng", 75), ("ĐVT", 334), ("SL", 418), ("Đơn", 556), ("giá", 595), ("T.Tiền", 790))
            + row(860, ("Bánh", 40), ("Socola", 90), ("-", 190), ("SP168", 227), ("cái", 340), ("120", 414),
                  ("55.000", 568), ("128.000", 778))
            + row(880, ("VAT", 40), ("8%:", 75), ("528.000đ", 110))
            + row(1010, ("Tiền", 40), ("hàng", 85), ("trước", 130), ("thuế:", 180), ("6.600.000", 745))
            + row(1036, ("Tiền", 40), ("thuế", 85), ("GTGT:", 130), ("528.000", 760))
            + row(1083, ("TỔNG", 40), ("THANH", 95), ("TOÁN:", 160), ("7.128.000", 725))
        )
        res = parse_invoice(words, [870, 1883])
        self.assertEqual(res["supplierName"], "CÔNG TY BAO BÌ")
        self.assertEqual(len(res["items"]), 1)
        item = res["items"][0]
        self.assertEqual((item["name"], item["sku"], item["unit"], item["qty"]), ("Bánh Socola", "SP168", "cái", 120))
        self.assertEqual((item["unitPrice"], item["tax"], item["lineTotal"]), (55000, 528000, 7128000))
        self.assertIn("line_total_corrected", item["flags"])
        self.assertEqual(res["total"], 7128000)
        self.assertEqual(res["warnings"], [])

    def test_fixtures_against_ground_truth(self):
        fix_path = Path(__file__).parent / "fixtures_3_receipts.json"
        ans_path = Path(__file__).parent / "dap_an_3_hoa_don.json"
        if not fix_path.exists() or not ans_path.exists():
            return

        with open(fix_path, 'r', encoding='utf-8') as f:
            fixtures = json.load(f)
        with open(ans_path, 'r', encoding='utf-8') as f:
            ground_truth = json.load(f)

        for img_name, data in fixtures.items():
            gt = ground_truth.get(img_name)
            if not gt: continue
            res = parse_invoice(data["words"], data["image_size"])
            # Compare total
            self.assertEqual(res["total"], gt["total"], f"Total mismatch for {img_name}")
            # Compare item count
            self.assertEqual(len(res["items"]), len(gt["items"]), f"Item count mismatch for {img_name}")
            for key in ("discount", "barcode"):
                self.assertEqual([i[key] for i in res["items"]], [i[key] for i in gt["items"]],
                                 f"{key} mismatch for {img_name}")

if __name__ == '__main__':
    unittest.main()
