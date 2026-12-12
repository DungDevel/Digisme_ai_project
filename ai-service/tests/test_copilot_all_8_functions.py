import sys
import os
sys.path.insert(0, os.path.abspath(os.path.dirname(__file__) + "/.."))

from datetime import datetime, timedelta, timezone
import pytest
from app.config import settings
from app.services import copilot_queries


def test_1_revenue_by_period():
    start = datetime.now(timezone.utc) - timedelta(days=30)
    end = datetime.now(timezone.utc)
    res = copilot_queries.revenue_by_period(start, end, "day")
    assert isinstance(res, list)


def test_2_top_products():
    start = datetime.now(timezone.utc) - timedelta(days=30)
    end = datetime.now(timezone.utc)
    res_qty = copilot_queries.top_products(start, end, limit=5, order_by="qty")
    res_rev = copilot_queries.top_products(start, end, limit=5, order_by="revenue")
    assert isinstance(res_qty, list)
    assert isinstance(res_rev, list)


def test_3_category_revenue_margin():
    start = datetime.now(timezone.utc) - timedelta(days=30)
    end = datetime.now(timezone.utc)
    res = copilot_queries.category_revenue_margin(start, end)
    assert isinstance(res, list)


def test_4_low_stock():
    res = copilot_queries.low_stock(threshold=10.0)
    assert isinstance(res, list)


def test_5_supplier_debt():
    res = copilot_queries.supplier_debt()
    assert isinstance(res, list)
    # Verify sorted by remaining debt descending
    if len(res) > 1:
        for i in range(len(res) - 1):
            assert res[i]["remaining_debt"] >= res[i+1]["remaining_debt"]


def test_6_orders_by_hour_dow():
    start = datetime.now(timezone.utc) - timedelta(days=30)
    end = datetime.now(timezone.utc)
    res = copilot_queries.orders_by_hour_dow(start, end)
    assert isinstance(res, list)


def test_7_product_stock_lookup():
    res = copilot_queries.product_stock_lookup("Coca")
    assert isinstance(res, list)


def test_8_restock_suggestion():
    res = copilot_queries.restock_suggestion()
    assert isinstance(res, list)
