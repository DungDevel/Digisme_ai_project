"""
Copilot Queries Service — 8 whitelist SQL functions executed via ai_reader role.
Parameterized queries only, strictly preventing SQL injection.
Timezone handling: Asia/Ho_Chi_Minh (UTC+7) using ("CreatedAt" AT TIME ZONE 'Asia/Ho_Chi_Minh').
"""
from datetime import datetime, timezone, timedelta
from typing import Any, Dict, List, Optional, Union
import psycopg
from app.config import settings


def get_connection():
    """Get a psycopg connection using the postgres_dsn (ai_reader role)."""
    return psycopg.connect(settings.postgres_dsn)


def revenue_by_period(start_date: Union[str, datetime], end_date: Union[str, datetime], period_type: str = "day") -> List[Dict[str, Any]]:
    """
    1. Revenue by period (day/month) for completed orders.
    Accepts VN date strings (YYYY-MM-DD) or datetime objects. Boundary: 00:00 VN to 00:00 VN next day.
    """
    if isinstance(start_date, str):
        vn_start = datetime.strptime(start_date, "%Y-%m-%d")
    else:
        vn_start = start_date.replace(tzinfo=None)

    if isinstance(end_date, str):
        vn_end = datetime.strptime(end_date, "%Y-%m-%d") + timedelta(days=1)
    else:
        vn_end = end_date.replace(tzinfo=None) + timedelta(days=1)

    # VN time (UTC+7) to UTC
    utc_start = (vn_start - timedelta(hours=7)).replace(tzinfo=timezone.utc)
    utc_end = (vn_end - timedelta(hours=7)).replace(tzinfo=timezone.utc)

    trunc_arg = "day" if period_type.lower() in ("day", "daily") else "month"
    sql = """
        SELECT
            TO_CHAR(date_trunc(%s, ("CreatedAt" AT TIME ZONE 'Asia/Ho_Chi_Minh')), 'YYYY-MM-DD') AS period,
            COUNT("Id") AS total_orders,
            COALESCE(SUM("Total" - COALESCE((
                SELECT SUM(r."TotalReturned") FROM "Returns" r WHERE r."OrderId" = "Orders"."Id"), 0)), 0) AS total_revenue,
            COALESCE(SUM("Subtotal"), 0) AS subtotal,
            COALESCE(SUM("Discount"), 0) AS discount,
            COALESCE(SUM("Vat"), 0) AS vat
        FROM "Orders"
        WHERE "Status" IN (1, 4) AND "CreatedAt" >= %s AND "CreatedAt" < %s
        GROUP BY 1
        ORDER BY 1;
    """
    with get_connection() as conn:
        with conn.cursor() as cur:
            cur.execute(sql, (trunc_arg, utc_start, utc_end))
            columns = [desc[0] for desc in cur.description]
            return [dict(zip(columns, row)) for row in cur.fetchall()]


def top_products(start_date: datetime, end_date: datetime, limit: int = 10, order_by: str = "qty") -> List[Dict[str, Any]]:
    """2. Top selling products by net quantity (default) or revenue, adjusted for returns."""
    order_clause = "total_qty_sold DESC" if order_by.lower() == "qty" else "total_revenue DESC"
    sql = f"""
        SELECT
            p."Id" AS product_id,
            p."Name" AS product_name,
            p."Barcode" AS barcode,
            COALESCE(SUM(oi."Qty" - oi."ReturnedQty"), 0) AS total_qty_sold,
            COALESCE(SUM(CASE WHEN oi."Qty" > 0 THEN oi."Total" * ((oi."Qty" - oi."ReturnedQty") / oi."Qty") ELSE 0 END), 0) AS total_revenue
        FROM "OrderItems" oi
        JOIN "Orders" o ON oi."OrderId" = o."Id"
        JOIN "Products" p ON oi."ProductId" = p."Id"
        WHERE o."Status" IN (1, 4) AND o."CreatedAt" >= %s AND o."CreatedAt" <= %s AND NOT oi."Cancelled"
        GROUP BY p."Id", p."Name", p."Barcode"
        ORDER BY {order_clause}
        LIMIT %s;
    """
    with get_connection() as conn:
        with conn.cursor() as cur:
            cur.execute(sql, (start_date, end_date, limit))
            columns = [desc[0] for desc in cur.description]
            return [dict(zip(columns, row)) for row in cur.fetchall()]


def category_revenue_margin(start_date: datetime, end_date: datetime) -> List[Dict[str, Any]]:
    """3. Revenue, COGS, and gross profit by product category, adjusted for returns."""
    sql = """
        SELECT
            c."Id" AS category_id,
            c."Name" AS category_name,
            COALESCE(SUM(CASE WHEN oi."Qty" > 0 THEN oi."Total" * ((oi."Qty" - oi."ReturnedQty") / oi."Qty") ELSE 0 END), 0) AS revenue,
            COALESCE(SUM((oi."Qty" - oi."ReturnedQty") * p."CostPrice"), 0) AS cogs,
            COALESCE(SUM(CASE WHEN oi."Qty" > 0 THEN oi."Total" * ((oi."Qty" - oi."ReturnedQty") / oi."Qty") ELSE 0 END), 0) - COALESCE(SUM((oi."Qty" - oi."ReturnedQty") * p."CostPrice"), 0) AS gross_profit
        FROM "OrderItems" oi
        JOIN "Orders" o ON oi."OrderId" = o."Id"
        JOIN "Products" p ON oi."ProductId" = p."Id"
        JOIN "Categories" c ON p."CategoryId" = c."Id"
        WHERE o."Status" IN (1, 4) AND o."CreatedAt" >= %s AND o."CreatedAt" <= %s AND NOT oi."Cancelled"
        GROUP BY c."Id", c."Name"
        ORDER BY revenue DESC;
    """
    with get_connection() as conn:
        with conn.cursor() as cur:
            cur.execute(sql, (start_date, end_date))
            columns = [desc[0] for desc in cur.description]
            return [dict(zip(columns, row)) for row in cur.fetchall()]


def low_stock(threshold: Optional[float] = None) -> List[Dict[str, Any]]:
    """4. Products with stock at or below min stock or given threshold."""
    sql = """
        SELECT p."Id", p."Name", p."Barcode", p."CurrentStock", p."MinStock", c."Name" AS category_name
        FROM "Products" p
        LEFT JOIN "Categories" c ON p."CategoryId" = c."Id"
        WHERE p."IsActive" AND p."CurrentStock" <= COALESCE(%s, p."MinStock")
        ORDER BY p."CurrentStock" ASC;
    """
    with get_connection() as conn:
        with conn.cursor() as cur:
            cur.execute(sql, (threshold,))
            columns = [desc[0] for desc in cur.description]
            return [dict(zip(columns, row)) for row in cur.fetchall()]


def supplier_debt() -> List[Dict[str, Any]]:
    """5. Outstanding supplier debts grouped by supplier, sorted by remaining debt descending."""
    sql = """
        SELECT
            s."Id" AS supplier_id,
            s."Name" AS supplier_name,
            COUNT(sd."Id") AS open_debts_count,
            COALESCE(SUM(sd."Amount"), 0) AS total_amount,
            COALESCE(SUM(sd."PaidAmount"), 0) AS total_paid_amount,
            COALESCE(SUM(sd."Amount" - sd."PaidAmount"), 0) AS remaining_debt
        FROM "Suppliers" s
        JOIN "SupplierDebts" sd ON s."Id" = sd."SupplierId"
        WHERE sd."Status" IN (0, 1)
        GROUP BY s."Id", s."Name"
        ORDER BY remaining_debt DESC;
    """
    with get_connection() as conn:
        with conn.cursor() as cur:
            cur.execute(sql)
            columns = [desc[0] for desc in cur.description]
            return [dict(zip(columns, row)) for row in cur.fetchall()]


def orders_by_hour_dow(start_date: datetime, end_date: datetime) -> List[Dict[str, Any]]:
    """6. Order frequency and revenue by day of week and hour of day in Asia/Ho_Chi_Minh timezone."""
    sql = """
        SELECT
            EXTRACT(DOW FROM ("CreatedAt" AT TIME ZONE 'Asia/Ho_Chi_Minh')) AS day_of_week,
            EXTRACT(HOUR FROM ("CreatedAt" AT TIME ZONE 'Asia/Ho_Chi_Minh')) AS order_hour,
            COUNT("Id") AS order_count,
            COALESCE(SUM("Total"), 0) AS total_revenue
        FROM "Orders"
        WHERE "Status" IN (1, 4) AND "CreatedAt" >= %s AND "CreatedAt" <= %s
        GROUP BY 1, 2
        ORDER BY 1, 2;
    """
    with get_connection() as conn:
        with conn.cursor() as cur:
            cur.execute(sql, (start_date, end_date))
            columns = [desc[0] for desc in cur.description]
            return [dict(zip(columns, row)) for row in cur.fetchall()]


def product_stock_lookup(query_str: str) -> List[Dict[str, Any]]:
    """7. Lookup product inventory and pricing by name or barcode."""
    search_term = f"%{query_str}%"
    sql = """
        SELECT
            p."Id", p."Name", p."Barcode", p."RetailPrice", p."CostPrice", p."CurrentStock", p."MinStock", c."Name" AS category_name
        FROM "Products" p
        LEFT JOIN "Categories" c ON p."CategoryId" = c."Id"
        WHERE p."IsActive" AND (p."Name" ILIKE %s OR p."Barcode" = %s)
        LIMIT 20;
    """
    with get_connection() as conn:
        with conn.cursor() as cur:
            cur.execute(sql, (search_term, query_str))
            columns = [desc[0] for desc in cur.description]
            return [dict(zip(columns, row)) for row in cur.fetchall()]


def restock_suggestion() -> List[Dict[str, Any]]:
    """8. Restock suggestions using 14-day sales velocity and WeatherDailies adjustment."""
    sql = """
        WITH sales_14d AS (
            SELECT
                oi."ProductId",
                COALESCE(SUM(oi."Qty" - oi."ReturnedQty"), 0) AS qty_14d
            FROM "OrderItems" oi
            JOIN "Orders" o ON oi."OrderId" = o."Id"
            WHERE o."Status" IN (1, 4)
              AND o."CreatedAt" >= (CURRENT_TIMESTAMP - INTERVAL '14 days')
              AND NOT oi."Cancelled"
            GROUP BY oi."ProductId"
        ),
        recent_weather AS (
            SELECT COALESCE(AVG(w."PrecipSum"), 0) AS avg_precip
            FROM "WeatherDailies" w
            WHERE w."Date" >= (CURRENT_DATE - INTERVAL '3 days')
        )
        SELECT
            p."Id" AS product_id,
            p."Name" AS product_name,
            p."Barcode" AS barcode,
            p."CurrentStock" AS current_stock,
            p."MinStock" AS min_stock,
            COALESCE(s."qty_14d", 0) AS sales_last_14_days,
            CEIL(
                (COALESCE(s."qty_14d", 0) / 14.0 * 14.0) *
                CASE WHEN (SELECT avg_precip FROM recent_weather) > 10.0 THEN 1.2 ELSE 1.0 END
            ) AS suggested_restock_qty
        FROM "Products" p
        LEFT JOIN sales_14d s ON p."Id" = s."ProductId"
        WHERE p."IsActive" AND p."CurrentStock" <= p."MinStock"
        ORDER BY (p."MinStock" - p."CurrentStock") DESC;
    """
    with get_connection() as conn:
        with conn.cursor() as cur:
            cur.execute(sql)
            columns = [desc[0] for desc in cur.description]
            return [dict(zip(columns, row)) for row in cur.fetchall()]
