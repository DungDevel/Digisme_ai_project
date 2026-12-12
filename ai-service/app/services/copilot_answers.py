"""Copilot Answers Service — Pure functions to format query rows into natural Vietnamese text."""
from typing import Any, Dict, List, Optional


def format_money(val: Any) -> str:
    try:
        num = int(round(float(val)))
        return f"{num:,.0f}".replace(",", ".") + " đ"
    except Exception:
        return "0 đ"


def format_num(val: Any) -> str:
    try:
        num = int(round(float(val)))
        return f"{num:,.0f}".replace(",", ".")
    except Exception:
        return "0"


def format_date(date_str: Any) -> str:
    if not date_str:
        return ""
    s = str(date_str)
    # If YYYY-MM-DD, convert to DD/MM/YYYY
    if len(s) >= 10 and s[4] == '-' and s[7] == '-':
        parts = s[:10].split('-')
        return f"{parts[2]}/{parts[1]}/{parts[0]}"
    return s


def format_revenue_by_period(rows: List[Dict[str, Any]], params: Dict[str, Any]) -> str:
    start = format_date(params.get("startDate", ""))
    end = format_date(params.get("endDate", ""))
    date_range = f"từ {start} đến {end}" if start and end else "trong kỳ"

    if not rows:
        return f"Không có dữ liệu doanh thu trong kỳ {date_range} (Status = 1)."

    total_rev = sum(float(x.get("total_revenue", 0)) for x in rows)
    total_ord = sum(int(x.get("total_orders", 0)) for x in rows)
    avg_per_ord = total_rev / total_ord if total_ord > 0 else 0.0

    lines = [
        f"Tổng doanh thu trong kỳ {date_range} là {format_money(total_rev)} với {format_num(total_ord)} đơn hàng hoàn thành (Status = 1).",
        f"Trung bình mỗi đơn hàng đạt {format_money(avg_per_ord)}."
    ]
    return "\n".join(lines)


def format_top_products(rows: List[Dict[str, Any]], params: Dict[str, Any]) -> str:
    start = format_date(params.get("startDate", ""))
    end = format_date(params.get("endDate", ""))
    date_range = f"từ {start} đến {end}" if start and end else "trong kỳ"

    if not rows:
        return f"Không có dữ liệu sản phẩm bán chạy trong kỳ {date_range}."

    if len(rows) == 1:
        r = rows[0]
        name = r.get("product_name", "Sản phẩm")
        qty = r.get("total_qty_sold", 0)
        rev = format_money(r.get("total_revenue", 0))
        return f"Sản phẩm bán chạy nhất trong kỳ {date_range} là {name} với số lượng bán {format_num(qty)} và doanh thu {rev}."

    limit = 5
    top_items = rows[:limit]
    remaining = len(rows) - limit

    lines = [f"Top sản phẩm bán chạy nhất trong kỳ {date_range}:"]
    for idx, r in enumerate(top_items, 1):
        name = r.get("product_name", "Sản phẩm")
        qty = r.get("total_qty_sold", 0)
        rev = format_money(r.get("total_revenue", 0))
        lines.append(f"{idx}. {name}: bán {format_num(qty)}, doanh thu {rev}")

    if remaining > 0:
        lines.append(f"Và {remaining} mục khác (xem bảng).")

    return "\n".join(lines)


def format_category_revenue_margin(rows: List[Dict[str, Any]], params: Dict[str, Any]) -> str:
    start = format_date(params.get("startDate", ""))
    end = format_date(params.get("endDate", ""))
    date_range = f"từ {start} đến {end}" if start and end else "trong kỳ"

    if not rows:
        return f"Không có dữ liệu doanh thu danh mục trong kỳ {date_range}."

    if len(rows) == 1:
        r = rows[0]
        cat = r.get("category_name", "Danh mục")
        rev = format_money(r.get("revenue", 0))
        profit = format_money(r.get("gross_profit", 0))
        return f"Danh mục {cat} trong kỳ {date_range} đạt doanh thu {rev} và lợi nhuận gộp {profit}."

    lines = [f"Doanh thu và lợi nhuận theo danh mục trong kỳ {date_range}:"]
    for r in rows:
        cat = r.get("category_name", "Danh mục")
        rev = format_money(r.get("revenue", 0))
        profit = format_money(r.get("gross_profit", 0))
        lines.append(f"- {cat}: doanh thu {rev}, lợi nhuận gộp {profit}")

    return "\n".join(lines)


def format_low_stock(rows: List[Dict[str, Any]], params: Dict[str, Any]) -> str:
    if not rows:
        return "Không có sản phẩm nào tồn kho thấp."

    if len(rows) == 1:
        r = rows[0]
        name = r.get("Name", r.get("name", "Sản phẩm"))
        stock = float(r.get("CurrentStock", r.get("current_stock", 0)))
        min_stock = float(r.get("MinStock", r.get("min_stock", 0)))
        if stock <= 0:
            return f"Sản phẩm {name} đã hết hàng."
        return f"Sản phẩm {name} tồn {format_num(stock)}, tối thiểu {format_num(min_stock)}."

    lines = ["Danh sách sản phẩm tồn kho thấp hoặc hết hàng:"]
    for r in rows[:5]:
        name = r.get("Name", r.get("name", "Sản phẩm"))
        stock = float(r.get("CurrentStock", r.get("current_stock", 0)))
        min_stock = float(r.get("MinStock", r.get("min_stock", 0)))
        if stock <= 0:
            lines.append(f"- {name}: đã hết hàng")
        else:
            lines.append(f"- {name}: tồn {format_num(stock)}, tối thiểu {format_num(min_stock)}")

    if len(rows) > 5:
        lines.append(f"Và {len(rows) - 5} mục khác (xem bảng).")

    return "\n".join(lines)


def format_supplier_debt(rows: List[Dict[str, Any]], params: Dict[str, Any]) -> str:
    if not rows:
        return "Không có công nợ nhà cung cấp nào."

    total_debt = sum(float(x.get("remaining_debt", 0)) for x in rows)
    sorted_suppliers = sorted(rows, key=lambda x: float(x.get("remaining_debt", 0)), reverse=True)
    top_suppliers = sorted_suppliers[:3]

    lines = [
        f"Tổng công nợ hiện tại là {format_money(total_debt)}.",
        "Ba nhà cung cấp nợ nhiều nhất:"
    ]
    for idx, s in enumerate(top_suppliers, 1):
        name = s.get("supplier_name", "Nhà cung cấp")
        debt = format_money(s.get("remaining_debt", 0))
        lines.append(f"{idx}. {name}: {debt}")

    if len(rows) > 3:
        lines.append(f"Và {len(rows) - 3} nhà cung cấp khác (xem bảng).")

    return "\n".join(lines)


def format_orders_by_hour_dow(rows: List[Dict[str, Any]], params: Dict[str, Any]) -> str:
    start = format_date(params.get("startDate", ""))
    end = format_date(params.get("endDate", ""))
    date_range = f"từ {start} đến {end}" if start and end else "trong kỳ"

    if not rows:
        return f"Không có dữ liệu đơn hàng theo giờ trong kỳ {date_range}."

    total_ord = sum(int(x.get("order_count", 0)) for x in rows)
    total_rev = sum(float(x.get("total_revenue", 0)) for x in rows)

    return f"Thống kê đơn hàng theo khung giờ trong kỳ {date_range} ghi nhận tổng cộng {format_num(total_ord)} đơn hàng với tổng doanh thu {format_money(total_rev)}."


def format_product_stock_lookup(rows: List[Dict[str, Any]], params: Dict[str, Any]) -> str:
    if not rows:
        query = params.get("query", "")
        return f"Không tìm thấy sản phẩm nào phù hợp với từ khóa '{query}'."

    if len(rows) == 1:
        r = rows[0]
        name = r.get("Name", r.get("name", "Sản phẩm"))
        price = format_money(r.get("RetailPrice", r.get("retail_price", 0)))
        stock = format_num(r.get("CurrentStock", r.get("current_stock", 0)))
        return f"Sản phẩm {name} có giá bán {price} và tồn kho {stock}."

    lines = [f"Tìm thấy {len(rows)} sản phẩm phù hợp:"]
    for r in rows[:5]:
        name = r.get("Name", r.get("name", "Sản phẩm"))
        price = format_money(r.get("RetailPrice", r.get("retail_price", 0)))
        stock = format_num(r.get("CurrentStock", r.get("current_stock", 0)))
        lines.append(f"- {name}: giá {price}, tồn {stock}")

    if len(rows) > 5:
        lines.append(f"Và {len(rows) - 5} sản phẩm khác (xem bảng).")

    return "\n".join(lines)


def format_restock_suggestion(rows: List[Dict[str, Any]], params: Dict[str, Any]) -> str:
    start = format_date(params.get("startDate", ""))
    end = format_date(params.get("endDate", ""))
    date_range = f"từ {start} đến {end}" if start and end else "trong kỳ"

    if not rows:
        return f"Không có đề xuất nhập hàng trong kỳ {date_range}."

    return f"Đã tổng hợp {len(rows)} đề xuất nhập hàng bổ sung dựa trên tốc độ tiêu thụ và yếu tố thời tiết cho kỳ {date_range}."
