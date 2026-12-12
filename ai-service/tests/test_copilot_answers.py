import pytest
from app.services import copilot_answers

def test_revenue_by_period_formatting():
    # Has data
    rows = [{"total_revenue": 29350240, "total_orders": 12}]
    params = {"startDate": "2026-10-01", "endDate": "2026-10-01"}
    ans = copilot_answers.format_revenue_by_period(rows, params)
    assert "29.350.240 đ" in ans
    assert "12 đơn hàng" in ans
    assert "01/10/2026" in ans

    # Empty
    ans_empty = copilot_answers.format_revenue_by_period([], params)
    assert "Không có dữ liệu doanh thu" in ans_empty


def test_top_products_formatting():
    # Empty
    assert "Không có dữ liệu sản phẩm" in copilot_answers.format_top_products([], {})

    # 1 item
    rows_1 = [{"product_name": "Coca", "total_qty_sold": 10, "total_revenue": 100000}]
    ans_1 = copilot_answers.format_top_products(rows_1, {"startDate": "2026-10-01", "endDate": "2026-10-01"})
    assert "Coca" in ans_1
    assert "100.000 đ" in ans_1

    # > 5 items
    rows_6 = [{"product_name": f"P{i}", "total_qty_sold": i, "total_revenue": i * 1000} for i in range(7)]
    ans_6 = copilot_answers.format_top_products(rows_6, {"startDate": "2026-10-01", "endDate": "2026-10-01"})
    assert "Và 2 mục khác" in ans_6


def test_low_stock_formatting():
    # Empty
    assert "Không có sản phẩm nào tồn kho thấp" in copilot_answers.format_low_stock([], {})

    # 1 item (stock = 0)
    rows_0 = [{"Name": "Pepsi", "CurrentStock": 0, "MinStock": 5}]
    ans_0 = copilot_answers.format_low_stock(rows_0, {})
    assert "Pepsi" in ans_0
    assert "đã hết hàng" in ans_0

    # 1 item (stock > 0)
    rows_pos = [{"Name": "Lavie", "CurrentStock": 3, "MinStock": 10}]
    ans_pos = copilot_answers.format_low_stock(rows_pos, {})
    assert "tồn 3" in ans_pos
    assert "tối thiểu 10" in ans_pos


def test_supplier_debt_formatting_and_sums():
    # Empty
    assert "Không có công nợ nhà cung cấp" in copilot_answers.format_supplier_debt([], {})

    rows = [
        {"supplier_name": "NCC A", "remaining_debt": 5000000},
        {"supplier_name": "NCC B", "remaining_debt": 3000000},
        {"supplier_name": "NCC C", "remaining_debt": 2000000},
        {"supplier_name": "NCC D", "remaining_debt": 1000000},
    ]
    ans = copilot_answers.format_supplier_debt(rows, {})
    # Total debt = 11,000,000 -> 11.000.000 đ
    assert "11.000.000 đ" in ans
    assert "NCC A" in ans
    assert "NCC B" in ans
    assert "NCC C" in ans
    assert "Và 1 nhà cung cấp khác" in ans
    # Check that monetary amounts in answer appear in rows or are sum
    assert "5.000.000 đ" in ans
    assert "3.000.000 đ" in ans
    assert "2.000.000 đ" in ans


def test_product_stock_lookup_formatting():
    assert "Không tìm thấy" in copilot_answers.format_product_stock_lookup([], {"query": "XYZ"})

    rows = [{"Name": "Bia Tiger", "RetailPrice": 22000, "CurrentStock": 50}]
    ans = copilot_answers.format_product_stock_lookup(rows, {})
    assert "Bia Tiger" in ans
    assert "22.000 đ" in ans
    assert "50" in ans
