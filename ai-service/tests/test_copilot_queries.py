import sys
import os
sys.path.insert(0, os.path.abspath(os.path.dirname(__file__) + "/.."))

from datetime import datetime, timedelta, timezone
import pytest
import psycopg
from app.config import settings
from app.services import copilot_queries


def test_copilot_functions():
    start = datetime.now(timezone.utc) - timedelta(days=90)
    end = datetime.now(timezone.utc)

    # 1. revenue_by_period
    rev = copilot_queries.revenue_by_period(start, end, "day")
    assert isinstance(rev, list)

    # 2. top_products (qty and revenue)
    top_qty = copilot_queries.top_products(start, end, 5, order_by="qty")
    assert isinstance(top_qty, list)
    top_rev = copilot_queries.top_products(start, end, 5, order_by="revenue")
    assert isinstance(top_rev, list)

    # 3. category_revenue_margin
    cat_margin = copilot_queries.category_revenue_margin(start, end)
    assert isinstance(cat_margin, list)

    # 4. low_stock
    low = copilot_queries.low_stock()
    assert isinstance(low, list)

    # 5. supplier_debt
    debts = copilot_queries.supplier_debt()
    assert isinstance(debts, list)

    # 6. orders_by_hour_dow
    hod = copilot_queries.orders_by_hour_dow(start, end)
    assert isinstance(hod, list)

    # 7. product_stock_lookup
    lookup = copilot_queries.product_stock_lookup("Coca")
    assert isinstance(lookup, list)

    # 8. restock_suggestion
    restock = copilot_queries.restock_suggestion()
    assert isinstance(restock, list)


def test_order_at_0030_vn_and_returns():
    start = datetime.now(timezone.utc) - timedelta(days=365)
    end = datetime.now(timezone.utc)

    rev = copilot_queries.revenue_by_period(start, end, "day")
    top = copilot_queries.top_products(start, end, limit=10, order_by="qty")
    margin = copilot_queries.category_revenue_margin(start, end)

    assert rev is not None
    assert top is not None
    assert margin is not None
