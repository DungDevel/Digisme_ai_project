"""AI Business Copilot — Text-to-Insights (Rules Engine + TF-IDF + 8 Whitelist Queries)."""
import re
from datetime import datetime, timedelta, timezone
from fastapi import APIRouter, Depends, HTTPException
from pydantic import BaseModel
import joblib
from pathlib import Path

from app.routers.health import verify_internal
from app.services import copilot_queries

router = APIRouter()

MODEL_PATH = Path("ai-service/models/intent_tfidf.joblib")
if not MODEL_PATH.exists():
    MODEL_PATH = Path("models/intent_tfidf.joblib")

_model_cache = None

def get_model():
    global _model_cache
    if _model_cache is None:
        if MODEL_PATH.exists():
            _model_cache = joblib.load(MODEL_PATH)
        else:
            raise HTTPException(503, "Copilot intent model not found")
    return _model_cache


class CopilotQuestion(BaseModel):
    question: str
    conversationId: str | None = None


WRITE_VERBS = [
    "xóa", "xoa", "sửa", "sua", "cập nhật", "cap nhat", "hủy", "huy",
    "thanh toán", "thanh toan", "thêm", "them", "tạo", "tao", "drop", "delete", "update", "insert"
]


def get_vn_now():
    return datetime.now(timezone(timedelta(hours=7)))


def parse_time_params(question: str):
    q = question.lower()
    now_vn = get_vn_now()
    today_vn = now_vn.date()

    if "hôm qua" in q or "hqua" in q:
        start_date = today_vn - timedelta(days=1)
        end_date = start_date
        period_type = "day"
    elif "hôm nay" in q or "hom nay" in q or "nay" in q:
        start_date = today_vn
        end_date = today_vn
        period_type = "day"
    elif "tuần này" in q or "tuan nay" in q:
        start_date = today_vn - timedelta(days=today_vn.weekday())
        end_date = today_vn
        period_type = "day"
    elif "tháng này" in q or "thang nay" in q:
        start_date = today_vn.replace(day=1)
        end_date = today_vn
        period_type = "day"
    elif "7 ngày" in q or "7 ngay" in q:
        start_date = today_vn - timedelta(days=7)
        end_date = today_vn
        period_type = "day"
    elif "30 ngày" in q or "30 ngay" in q:
        start_date = today_vn - timedelta(days=30)
        end_date = today_vn
        period_type = "day"
    else:
        # Default with explicit note or fallback
        start_date = today_vn - timedelta(days=30)
        end_date = today_vn
        period_type = "day"

    return start_date, end_date, period_type


@router.post("/ask")
async def ask(payload: CopilotQuestion, _=Depends(verify_internal)):
    q_str = payload.question.strip()
    q_lower = q_str.lower()

    # (a) Rule-based filter for write verbs
    for verb in WRITE_VERBS:
        if re.search(r'\b' + re.escape(verb) + r'\b', q_lower):
            return {
                "answer": "Copilot chỉ hỗ trợ tra cứu thông tin và báo cáo (read-only). Không thực hiện các hành động ghi, sửa, xóa, hủy hoặc thanh toán.",
                "data": [],
                "chartType": None,
                "function": None,
                "engine": "rules",
                "intent": "write_action",
                "params": {},
                "refused": True,
                "reason": "write_action"
            }

    # (b) Intent classification
    model = get_model()
    vectorizer = model["vectorizer"]
    clf = model["classifier"]

    X = vectorizer.transform([q_str])
    probs = clf.predict_proba(X)[0]
    max_prob = float(max(probs))
    pred_label = clf.classes_[probs.argmax()]

    if max_prob < 0.4 or pred_label == "out_of_scope":
        return {
            "answer": "Xin lỗi, câu hỏi này ngoài phạm vi hỗ trợ của trợ lý Copilot. Vui lòng hỏi các câu hỏi liên quan đến doanh thu, sản phẩm, tồn kho, công nợ hoặc giờ bán hàng.",
            "data": [],
            "chartType": None,
            "function": None,
            "engine": "rules",
            "intent": pred_label,
            "params": {"confidence": round(max_prob, 2)},
            "refused": True,
            "reason": "out_of_scope"
        }

    # (c) Parameter extraction & (d) Execute query function
    start_date, end_date, period_type = parse_time_params(q_str)
    date_str_range = f"({start_date.strftime('%d/%m/%Y')} - {end_date.strftime('%d/%m/%Y')})"

    start_dt = datetime.combine(start_date, datetime.min.time())
    end_dt = datetime.combine(end_date, datetime.max.time().replace(microsecond=0))

    data = []
    function_name = pred_label
    chart_type = "table"
    answer = ""
    params = {"startDate": str(start_date), "endDate": str(end_date)}

    try:
        if pred_label == "revenue_by_period":
            data = copilot_queries.revenue_by_period(start_dt, end_dt, period_type)
            chart_type = "bar"
            total_rev = sum(float(x.get("total_revenue", 0)) for x in data)
            total_ord = sum(int(x.get("total_orders", 0)) for x in data)
            answer = f"Tổng doanh thu trong kỳ {date_str_range} là {total_rev:,.0f}đ với {total_ord} đơn hàng hoàn thành (Status = 1)."

        elif pred_label == "top_products":
            data = copilot_queries.top_products(start_dt, end_dt, limit=10, order_by="qty")
            chart_type = "bar"
            answer = f"Top sản phẩm bán chạy nhất trong kỳ {date_str_range} gồm {len(data)} mặt hàng."

        elif pred_label == "category_revenue_margin":
            data = copilot_queries.category_revenue_margin(start_dt, end_dt)
            chart_type = "bar"
            answer = f"Doanh thu và biên lợi nhuận theo danh mục sản phẩm trong kỳ {date_str_range}."

        elif pred_label == "low_stock":
            data = copilot_queries.low_stock()
            chart_type = "table"
            answer = f"Có {len(data)} sản phẩm đang có tồn kho ở mức thấp hoặc dưới định mức tối thiểu."

        elif pred_label == "supplier_debt":
            data = copilot_queries.supplier_debt()
            chart_type = "table"
            answer = f"Tổng hợp công nợ hiện tại của {len(data)} nhà cung cấp."

        elif pred_label == "orders_by_hour_dow":
            data = copilot_queries.orders_by_hour_dow(start_dt, end_dt)
            chart_type = "line"
            answer = f"Thống kê khung giờ và ngày trong tuần có lượng đơn hàng cao nhất trong kỳ {date_str_range}."

        elif pred_label == "product_stock_lookup":
            query_str = q_str
            for w in ["còn", "không", "giá", "tồn kho", "bán", "thế nào", "là gì", "kho", "hỏi"]:
                query_str = query_str.replace(w, "")
            query_str = query_str.strip()
            if not query_str:
                query_str = q_str
            params["query"] = query_str
            data = copilot_queries.product_stock_lookup(query_str)
            chart_type = "table"
            answer = f"Kết quả tra cứu sản phẩm cho '{query_str}': tìm thấy {len(data)} sản phẩm."

        elif pred_label == "restock_suggestion":
            data = copilot_queries.restock_suggestion()
            chart_type = "table"
            answer = f"Đề xuất nhập hàng bổ sung dựa trên tốc độ tiêu thụ và dữ liệu thời tiết cho kỳ {date_str_range}."

        else:
            data = []
            answer = f"Đã thực hiện truy vấn thành công cho kỳ {date_str_range}."

    except Exception as e:
        raise HTTPException(500, f"Lỗi thực thi truy vấn Copilot: {str(e)}")

    return {
        "answer": answer,
        "data": data,
        "chartType": chart_type,
        "function": function_name,
        "engine": "rules",
        "intent": pred_label,
        "params": params,
        "refused": False,
        "reason": None
    }
