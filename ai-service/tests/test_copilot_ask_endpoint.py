import pytest
from unittest.mock import patch
from fastapi.testclient import TestClient
from app.main import app

client = TestClient(app)
AUTH = {"Authorization": "Bearer test-token"}

def test_copilot_ask_missing_token():
    response = client.post("/api/v1/ai/copilot/ask", json={"question": "doanh thu hôm nay"})
    assert response.status_code in (401, 403)

def test_copilot_ask_wrong_token():
    response = client.post("/api/v1/ai/copilot/ask", json={"question": "doanh thu hôm nay"}, headers={"Authorization": "Bearer wrong"})
    assert response.status_code in (401, 403)

def test_copilot_ask_write_action_refused_no_sql_called():
    with patch("app.services.copilot_queries.revenue_by_period") as mock_rev:
        response = client.post("/api/v1/ai/copilot/ask", json={"question": "xóa đơn hàng này đi và thanh toán tiền"}, headers=AUTH)
        assert response.status_code == 200
        data = response.json()
        assert data["refused"] is True
        assert data["reason"] == "write_action"
        mock_rev.assert_not_called()

def test_copilot_ask_out_of_scope():
    response = client.post("/api/v1/ai/copilot/ask", json={"question": "thời tiết hôm nay có đẹp không"}, headers=AUTH)
    assert response.status_code == 200
    data = response.json()
    assert data["refused"] is True
    assert data["reason"] == "out_of_scope"

def test_copilot_ask_empty_question():
    response = client.post("/api/v1/ai/copilot/ask", json={"question": "   "}, headers=AUTH)
    assert response.status_code in (200, 422)

def test_copilot_ask_very_long_question():
    long_q = "doanh thu " + "rất " * 100 + "nhiều"
    response = client.post("/api/v1/ai/copilot/ask", json={"question": long_q}, headers=AUTH)
    assert response.status_code == 200

def test_copilot_ask_sql_injection_and_quotes():
    sql_q = "doanh thu hôm nay '; DROP TABLE \"Orders\"; --"
    response = client.post("/api/v1/ai/copilot/ask", json={"question": sql_q}, headers=AUTH)
    assert response.status_code == 200

@pytest.mark.parametrize("intent_question,expected_intent", [
    ("doanh thu hôm nay thế nào", "revenue_by_period"),
    ("sản phẩm nào bán chạy nhất", "top_products"),
    ("doanh thu nhóm nước giải khát", "category_revenue_margin"),
    ("mặt hàng nào sắp hết kho", "low_stock"),
    ("tổng nợ nhà cung cấp hiện tại", "supplier_debt"),
    ("khung giờ nào khách mua nhiều", "orders_by_hour_dow"),
    ("giá bán và tồn kho của Coca-Cola", "product_stock_lookup"),
    ("trời nóng thế này nên nhập hàng gì", "restock_suggestion"),
])
def test_copilot_ask_8_intents(intent_question, expected_intent):
    response = client.post("/api/v1/ai/copilot/ask", json={"question": intent_question}, headers=AUTH)
    assert response.status_code == 200
    data = response.json()
    assert data["intent"] == expected_intent
    assert data["refused"] is False
