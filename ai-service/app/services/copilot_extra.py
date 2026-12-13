"""Câu hỏi bổ sung cho Copilot: nhận diện bằng từ khóa, chạy trước model TF-IDF.
Chỉ đọc các bảng mà Copilot đang dùng (Orders, OrderItems, Products)."""
import re
import unicodedata
from datetime import datetime, time, timedelta, timezone

from app.services import copilot_queries
from app.services.copilot_answers import format_date, format_money, format_num

VN = timezone(timedelta(hours=7))

# Cụm danh từ có chứa động từ ghi nhưng thực chất là câu hỏi tra cứu
READ_PHRASES = ["đơn bị hủy", "đơn đã hủy", "đơn hủy",
                "phương thức thanh toán", "hình thức thanh toán"]


def no_mark(s: str) -> str:
    s = unicodedata.normalize("NFD", s.lower())
    return "".join(c for c in s if unicodedata.category(c) != "Mn").replace("đ", "d")


def detect(question: str):
    q = unicodedata.normalize("NFC", question.lower())
    n = no_mark(q)

    if re.search(r"ban lam duoc gi|giup duoc gi|hoi duoc gi|huong dan su dung|^(xin )?chao\b|^hello\b", n):
        return "help"
    supplier = re.search(r"nha cung cap|\bncc\b", n)
    by_time = re.search(r"\bgio\b|khung|ngay nao|thu may", n)
    if not supplier:
        if re.search(r"(khach|\bai\b).*\bno\b|\bno\b.*khach|cong no khach", n):
            return "customer_debt"
        if re.search(r"tra hang|hang (bi )?tra|hoan tra|doi tra", n):
            return "returns_summary"
        if not by_time and re.search(r"khach.*(mua nhieu|chi nhieu|\bvip\b|than thiet)|top khach|khach (hang )?vip", n):
            return "top_customers"
    if re.search(r"bao nhieu khach|so (luong )?khach|khach (hang )?moi", n):
        return "customer_count"
    if re.search(r"thu ngan|nhan vien.*(ban|doanh thu)|ai ban (duoc )?nhieu", n):
        return "sales_by_cashier"
    if re.search(r"\bca (làm|trực|hiện tại|đang|nào)\b", q) or re.search(r"ca (lam viec|truc|dang mo)", n):
        return "current_shift"
    if re.search(r"thu chi|tong chi\b|chi phi|phieu (thu|chi)", n):
        return "cash_flow"
    if re.search(r"tien mat|chuyen khoan|vietqr|phuong thuc thanh toan|hinh thuc thanh toan", n):
        return "payment_methods"
    if re.search(r"bao nhieu (san pham|mat hang)|so (luong )?(san pham|mat hang) (dang ban|trong kho|hien co)", n) and not re.search(r"ban duoc|het|sap", n):
        return "product_count"
    if re.search(r"don (bi |da )?huy", n):
        return "cancelled_orders"
    if re.search(r"ban cham|ban e\b|e hang|ton dong|khong ban duoc|it ban", n):
        return "slow_products"
    if re.search(r"so sanh|tang hay giam|so voi", n):
        return "compare_revenue"
    if (re.search(r"\blãi\b|lợi nhuận", q) or "loi nhuan" in n) and not re.search(r"danh muc|nhom|loai", n):
        return "profit_summary"
    if re.search(r"gia tri (hang )?(ton|kho)|von (hang )?ton|tong ton kho", n):
        return "inventory_value"
    if re.search(r"het hang|het sach", n) and "sap" not in n:
        return "out_of_stock"
    return None


def period(start_date, end_date):
    """Khoảng [00:00 ngày đầu, 00:00 sau ngày cuối) theo giờ Việt Nam."""
    return (datetime.combine(start_date, time.min, tzinfo=VN),
            datetime.combine(end_date + timedelta(days=1), time.min, tzinfo=VN))


def fetch(sql: str, args=()):
    with copilot_queries.get_connection() as conn:
        with conn.cursor() as cur:
            cur.execute(sql, args)
            columns = [d[0] for d in cur.description]
            return [dict(zip(columns, row)) for row in cur.fetchall()]


def sales_summary(start_date, end_date):
    return fetch('''
        SELECT COUNT("Id") AS total_orders, COALESCE(SUM("Total" - COALESCE((
            SELECT SUM(r."TotalReturned") FROM "Returns" r WHERE r."OrderId" = "Orders"."Id"), 0)), 0) AS total_revenue
        FROM "Orders"
        WHERE "Status" IN (1, 4) AND "CreatedAt" >= %s AND "CreatedAt" < %s;
    ''', period(start_date, end_date))[0]


def run(intent, start_date, end_date):
    """Trả về (data, chart_type, answer, params)."""
    params = {"startDate": str(start_date), "endDate": str(end_date)}
    span = f"từ {format_date(start_date)} đến {format_date(end_date)}"

    if intent == "help":
        return [], None, (
            "Bạn có thể hỏi tôi về: doanh thu, lợi nhuận, so sánh doanh thu với kỳ trước, "
            "sản phẩm bán chạy hoặc bán chậm, hàng sắp hết hoặc đã hết, giá trị tồn kho, "
            "giá và tồn của một sản phẩm, công nợ nhà cung cấp và khách hàng, khách mua nhiều, "
            "số khách, doanh số theo thu ngân, ca đang mở, thu chi, tiền mặt và chuyển khoản, "
            "trả hàng, giờ đông khách, đơn bị hủy, đề xuất nhập hàng."), {}

    if intent == "slow_products":
        rows = fetch('''
            SELECT p."Name" AS product_name, p."CurrentStock" AS current_stock,
                   COALESCE(s.qty, 0) AS total_qty_sold
            FROM "Products" p
            LEFT JOIN (
                SELECT oi."ProductId", SUM(oi."Qty" - oi."ReturnedQty") AS qty
                FROM "OrderItems" oi JOIN "Orders" o ON oi."OrderId" = o."Id"
                WHERE o."Status" IN (1, 4) AND NOT oi."Cancelled"
                  AND o."CreatedAt" >= %s AND o."CreatedAt" < %s
                GROUP BY oi."ProductId"
            ) s ON s."ProductId" = p."Id"
            WHERE p."IsActive" AND p."CurrentStock" > 0
            ORDER BY COALESCE(s.qty, 0) ASC, p."CurrentStock" DESC
            LIMIT 10;
        ''', period(start_date, end_date))
        if not rows:
            return rows, "table", "Không có sản phẩm nào còn tồn kho.", params
        lines = [f"Sản phẩm bán chậm nhất {span} (còn hàng):"]
        lines += [f"{i}. {r['product_name']}: bán {format_num(r['total_qty_sold'])}, "
                  f"còn tồn {format_num(r['current_stock'])}" for i, r in enumerate(rows[:5], 1)]
        if len(rows) > 5:
            lines.append(f"Và {len(rows) - 5} mục khác (xem bảng).")
        return rows, "table", "\n".join(lines), params

    if intent == "compare_revenue":
        length = (end_date - start_date).days + 1
        prev_start = start_date - timedelta(days=length)
        prev_end = start_date - timedelta(days=1)
        cur, prev = sales_summary(start_date, end_date), sales_summary(prev_start, prev_end)
        a, b = float(cur["total_revenue"]), float(prev["total_revenue"])
        prev_span = f"từ {format_date(prev_start)} đến {format_date(prev_end)}"
        data = [{"period": "kỳ trước", **prev}, {"period": "kỳ này", **cur}]
        answer = (f"Doanh thu {span} là {format_money(a)} ({cur['total_orders']} đơn), "
                  f"kỳ trước {prev_span} là {format_money(b)} ({prev['total_orders']} đơn). ")
        if b > 0:
            pct = (a - b) / b * 100
            answer += f"{'Tăng' if pct >= 0 else 'Giảm'} {abs(pct):.1f}%."
        else:
            answer += "Kỳ trước không có doanh thu nên không tính được tỉ lệ."
        return data, "bar", answer, params

    if intent == "profit_summary":
        rows = copilot_queries.category_revenue_margin(*period(start_date, end_date))
        if not rows:
            return rows, "bar", f"Không có dữ liệu bán hàng {span}.", params
        revenue = sum(float(r["revenue"]) for r in rows)
        cogs = sum(float(r["cogs"]) for r in rows)
        answer = (f"Lợi nhuận gộp {span} là {format_money(revenue - cogs)} "
                  f"(doanh thu {format_money(revenue)}, giá vốn {format_money(cogs)}). "
                  "Giá vốn tính theo giá hiện tại của sản phẩm, chưa trừ chi phí vận hành.")
        return rows, "bar", answer, params

    if intent == "inventory_value":
        rows = fetch('''
            SELECT COUNT(*) AS product_count,
                   COALESCE(SUM("CurrentStock" * "CostPrice"), 0) AS cost_value,
                   COALESCE(SUM("CurrentStock" * "RetailPrice"), 0) AS retail_value
            FROM "Products" WHERE "IsActive" AND "CurrentStock" > 0;
        ''')
        r = rows[0]
        answer = (f"Vốn hàng tồn kho hiện tại là {format_money(r['cost_value'])}, "
                  f"tính theo giá bán lẻ là {format_money(r['retail_value'])}, "
                  f"gồm {format_num(r['product_count'])} mặt hàng còn tồn.")
        return rows, "table", answer, {}

    if intent == "out_of_stock":
        rows = copilot_queries.low_stock(threshold=0)
        if not rows:
            return rows, "table", "Hiện không có sản phẩm nào hết hàng.", {}
        lines = [f"Có {len(rows)} sản phẩm đã hết hàng:"]
        lines += [f"- {r['Name']}" for r in rows[:5]]
        if len(rows) > 5:
            lines.append(f"Và {len(rows) - 5} mục khác (xem bảng).")
        return rows, "table", "\n".join(lines), {}

    if intent == "cancelled_orders":
        # Đếm theo dòng hàng bị hủy
        rows = fetch('''
            SELECT COUNT(DISTINCT oi."OrderId") AS order_count, COUNT(*) AS line_count,
                   COALESCE(SUM(oi."Total"), 0) AS total_value
            FROM "OrderItems" oi JOIN "Orders" o ON oi."OrderId" = o."Id"
            WHERE oi."Cancelled" AND o."CreatedAt" >= %s AND o."CreatedAt" < %s;
        ''', period(start_date, end_date))
        r = rows[0]
        answer = (f"{span.capitalize()} có {format_num(r['line_count'])} dòng hàng bị hủy "
                  f"trong {format_num(r['order_count'])} đơn, giá trị {format_money(r['total_value'])}.")
        return rows, "table", answer, params

    if intent == "customer_debt":
        rows = fetch('''
            SELECT c."Name" AS customer_name, SUM(d."Amount" - d."PaidAmount") AS remaining_debt
            FROM "Debts" d JOIN "Customers" c ON c."Id" = d."CustomerId"
            WHERE d."Status" IN (0, 1)
            GROUP BY c."Id", c."Name"
            HAVING SUM(d."Amount" - d."PaidAmount") > 0
            ORDER BY remaining_debt DESC;
        ''')
        if not rows:
            return rows, "table", "Hiện không có khách hàng nào đang nợ.", {}
        total = sum(float(r["remaining_debt"]) for r in rows)
        lines = [f"Có {len(rows)} khách đang nợ, tổng {format_money(total)}."]
        lines += [f"{i}. {r['customer_name']}: {format_money(r['remaining_debt'])}" for i, r in enumerate(rows[:5], 1)]
        return rows, "table", "\n".join(lines), {}

    if intent == "top_customers":
        rows = fetch('''
            SELECT c."Name" AS customer_name, COUNT(o."Id") AS total_orders, SUM(o."Total") AS total_spent
            FROM "Orders" o JOIN "Customers" c ON c."Id" = o."CustomerId"
            WHERE o."Status" IN (1, 4) AND o."CreatedAt" >= %s AND o."CreatedAt" < %s
            GROUP BY c."Id", c."Name" ORDER BY total_spent DESC LIMIT 10;
        ''', period(start_date, end_date))
        if not rows:
            return rows, "bar", f"Không có đơn hàng gắn với khách hàng {span}.", params
        lines = [f"Khách mua nhiều nhất {span}:"]
        lines += [f"{i}. {r['customer_name']}: {format_money(r['total_spent'])} ({r['total_orders']} đơn)"
                  for i, r in enumerate(rows[:5], 1)]
        return rows, "bar", "\n".join(lines), params

    if intent == "customer_count":
        rows = fetch('''
            SELECT COUNT(*) AS total_customers,
                   COUNT(*) FILTER (WHERE "CreatedAt" >= %s AND "CreatedAt" < %s) AS new_customers,
                   COUNT(*) FILTER (WHERE "IsVip") AS vip_customers
            FROM "Customers" WHERE "IsActive";
        ''', period(start_date, end_date))
        r = rows[0]
        answer = (f"Cửa hàng có {format_num(r['total_customers'])} khách hàng, trong đó "
                  f"{format_num(r['vip_customers'])} khách VIP. Khách mới {span}: {format_num(r['new_customers'])}.")
        return rows, "table", answer, params

    if intent == "sales_by_cashier":
        rows = fetch('''
            SELECT u."FullName" AS cashier_name, COUNT(o."Id") AS total_orders, SUM(o."Total") AS total_revenue
            FROM "Orders" o JOIN "Users" u ON u."Id" = o."CashierId"
            WHERE o."Status" IN (1, 4) AND o."CreatedAt" >= %s AND o."CreatedAt" < %s
            GROUP BY u."Id", u."FullName" ORDER BY total_revenue DESC;
        ''', period(start_date, end_date))
        if not rows:
            return rows, "bar", f"Không có đơn hàng {span}.", params
        lines = [f"Doanh số theo người bán {span} (chưa trừ hàng trả):"]
        lines += [f"{i}. {r['cashier_name']}: {format_money(r['total_revenue'])} ({r['total_orders']} đơn)"
                  for i, r in enumerate(rows[:5], 1)]
        return rows, "bar", "\n".join(lines), params

    if intent == "current_shift":
        rows = fetch('''
            SELECT s."Id" AS shift_id, u."FullName" AS cashier_name, s."OpeningCash" AS opening_cash,
                   TO_CHAR(s."StartedAt" AT TIME ZONE 'Asia/Ho_Chi_Minh', 'HH24:MI DD/MM/YYYY') AS started_at
            FROM "Shifts" s JOIN "Users" u ON u."Id" = s."UserId"
            WHERE s."Status" = 0 ORDER BY s."StartedAt" DESC;
        ''')
        if not rows:
            return rows, "table", "Hiện không có ca nào đang mở.", {}
        lines = [f"Có {len(rows)} ca đang mở:"]
        lines += [f"- Ca #{r['shift_id']}: {r['cashier_name']}, mở lúc {r['started_at']}, "
                  f"tiền đầu ca {format_money(r['opening_cash'])}" for r in rows[:5]]
        return rows, "table", "\n".join(lines), {}

    if intent == "cash_flow":
        rows = fetch('''
            SELECT COALESCE(SUM("Amount") FILTER (WHERE "Type" = 0), 0) AS total_receipt,
                   COALESCE(SUM("Amount") FILTER (WHERE "Type" = 1), 0) AS total_payment
            FROM "CashVouchers"
            WHERE "Status" = 1 AND "CreatedAt" >= %s AND "CreatedAt" < %s;
        ''', period(start_date, end_date))
        r = rows[0]
        answer = (f"Theo phiếu thu chi đã xác nhận {span}: thu {format_money(r['total_receipt'])}, "
                  f"chi {format_money(r['total_payment'])}. Không gồm tiền bán hàng tại quầy không lập phiếu.")
        return rows, "bar", answer, params

    if intent == "payment_methods":
        rows = fetch('''
            SELECT "PaymentMethod" AS method, COUNT("Id") AS total_orders, SUM("Total") AS total_amount
            FROM "Orders"
            WHERE "Status" IN (1, 4) AND "CreatedAt" >= %s AND "CreatedAt" < %s
            GROUP BY "PaymentMethod" ORDER BY total_amount DESC;
        ''', period(start_date, end_date))
        names = {0: "Tiền mặt", 1: "Ghi nợ", 2: "VietQR", 3: "Chuyển khoản"}
        for r in rows:
            r["method"] = names.get(r["method"], "Khác")
        if not rows:
            return rows, "bar", f"Không có đơn hàng {span}.", params
        lines = [f"Doanh số theo hình thức thanh toán {span} (chưa trừ hàng trả):"]
        lines += [f"- {r['method']}: {format_money(r['total_amount'])} ({r['total_orders']} đơn)" for r in rows]
        return rows, "bar", "\n".join(lines), params

    if intent == "returns_summary":
        rows = fetch('''
            SELECT COUNT(*) AS return_count, COALESCE(SUM("TotalReturned"), 0) AS total_returned
            FROM "Returns" WHERE "CreatedAt" >= %s AND "CreatedAt" < %s;
        ''', period(start_date, end_date))
        r = rows[0]
        answer = (f"{span.capitalize()} có {format_num(r['return_count'])} phiếu trả hàng, "
                  f"tổng tiền hoàn {format_money(r['total_returned'])}.")
        return rows, "table", answer, params

    if intent == "product_count":
        rows = fetch('''
            SELECT COUNT(*) AS product_count, COUNT(DISTINCT "CategoryId") AS category_count,
                   COUNT(*) FILTER (WHERE "CurrentStock" <= 0) AS out_of_stock
            FROM "Products" WHERE "IsActive";
        ''')
        r = rows[0]
        answer = (f"Đang kinh doanh {format_num(r['product_count'])} sản phẩm thuộc "
                  f"{format_num(r['category_count'])} danh mục, {format_num(r['out_of_stock'])} sản phẩm đã hết hàng.")
        return rows, "table", answer, {}

    raise ValueError(intent)


def format_peak(rows, params):
    start, end = format_date(params.get("startDate")), format_date(params.get("endDate"))
    if not rows:
        return f"Không có đơn hàng từ {start} đến {end}."
    hours, days = {}, {}
    for r in rows:
        h, d, c = int(r["order_hour"]), int(r["day_of_week"]), int(r["order_count"])
        hours[h] = hours.get(h, 0) + c
        days[d] = days.get(d, 0) + c
    names = ["Chủ nhật", "thứ Hai", "thứ Ba", "thứ Tư", "thứ Năm", "thứ Sáu", "thứ Bảy"]
    h, d = max(hours, key=hours.get), max(days, key=days.get)
    return (f"Từ {start} đến {end}, khung giờ đông nhất là {h}h đến {h + 1}h ({hours[h]} đơn), "
            f"ngày đông nhất là {names[d]} ({days[d]} đơn).")
