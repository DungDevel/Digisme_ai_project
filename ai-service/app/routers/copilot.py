"""AI Business Copilot — Text-to-Insights (Rules Engine + TF-IDF + 8 Whitelist Queries + Natural Answers)."""
import re
from datetime import datetime, timedelta, timezone
from fastapi import APIRouter, Depends, HTTPException
from pydantic import BaseModel
import joblib
from pathlib import Path

from app.routers.health import verify_internal
from app.services import copilot_queries, copilot_answers, copilot_extra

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
    q = copilot_extra.no_mark(question)
    today = get_vn_now().date()
    monday = today - timedelta(days=today.weekday())
    first = today.replace(day=1)

    days = re.search(r"(\d{1,3}) ngay", q)
    if days and int(days.group(1)) > 0:
        start_date, end_date = today - timedelta(days=int(days.group(1)) - 1), today
    elif "hom qua" in q or "hqua" in q:
        start_date = end_date = today - timedelta(days=1)
    elif "tuan truoc" in q:
        start_date, end_date = monday - timedelta(days=7), monday - timedelta(days=1)
    elif "tuan nay" in q:
        start_date, end_date = monday, today
    elif "thang truoc" in q:
        end_date = first - timedelta(days=1)
        start_date = end_date.replace(day=1)
    elif "thang nay" in q:
        start_date, end_date = first, today
    elif re.search(r"\bnay\b", q):
        start_date = end_date = today
    else:
        start_date, end_date = today - timedelta(days=29), today

    return start_date, end_date, "day"


@router.post("/ask")
async def ask(payload: CopilotQuestion, _=Depends(verify_internal)):
    q_str = payload.question.strip()
    q_lower = q_str.lower()

    # (a) Rule-based filter for write verbs
    q_check = q_lower
    for phrase in copilot_extra.READ_PHRASES:
        q_check = q_check.replace(phrase, " ")
    for verb in WRITE_VERBS:
        if re.search(r'\b' + re.escape(verb) + r'\b', q_check):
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

    # (a2) Câu hỏi bổ sung nhận diện bằng từ khóa
    extra = copilot_extra.detect(q_str)
    if extra:
        start_date, end_date, _unused = parse_time_params(q_str)
        try:
            data, chart_type, answer, params = copilot_extra.run(extra, start_date, end_date)
        except Exception as e:
            raise HTTPException(500, f"Lỗi thực thi truy vấn Copilot: {str(e)}")
        return {
            "answer": answer,
            "data": data,
            "chartType": chart_type,
            "function": extra,
            "engine": "rules",
            "intent": extra,
            "params": params,
            "refused": False,
            "reason": None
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

    # Gắn múi giờ Việt Nam để các truy vấn không bị lệch 7 tiếng
    start_dt = datetime.combine(start_date, datetime.min.time(), tzinfo=copilot_extra.VN)
    end_dt = datetime.combine(end_date, datetime.max.time(), tzinfo=copilot_extra.VN)

    data = []
    function_name = pred_label
    chart_type = "table"
    answer = ""

    time_independent = pred_label in ["supplier_debt", "low_stock", "product_stock_lookup"]
    params = {}
    if not time_independent:
        params = {"startDate": str(start_date), "endDate": str(end_date)}

    try:
        if pred_label == "revenue_by_period":
            data = copilot_queries.revenue_by_period(str(start_date), str(end_date), period_type)
            chart_type = "bar"
            answer = copilot_answers.format_revenue_by_period(data, params)

        elif pred_label == "top_products":
            data = copilot_queries.top_products(start_dt, end_dt, limit=10, order_by="qty")
            chart_type = "bar"
            answer = copilot_answers.format_top_products(data, params)

        elif pred_label == "category_revenue_margin":
            data = copilot_queries.category_revenue_margin(start_dt, end_dt)
            chart_type = "bar"
            answer = copilot_answers.format_category_revenue_margin(data, params)

        elif pred_label == "low_stock":
            data = copilot_queries.low_stock()
            chart_type = "table"
            answer = copilot_answers.format_low_stock(data, params)

        elif pred_label == "supplier_debt":
            data = copilot_queries.supplier_debt()
            chart_type = "table"
            answer = copilot_answers.format_supplier_debt(data, params)

        elif pred_label == "orders_by_hour_dow":
            data = copilot_queries.orders_by_hour_dow(start_dt, end_dt)
            chart_type = "line"
            answer = copilot_extra.format_peak(data, params)

        elif pred_label == "product_stock_lookup":
            query_str = q_str
            for w in ["tồn kho", "giá bán", "bao nhiêu", "thế nào", "là gì", "sản phẩm",
                      "còn", "không", "giá", "tồn", "bán", "kho", "hỏi", "của", "và", "tiền"]:
                query_str = re.sub(rf"(?<!\w){w}(?!\w)", " ", query_str, flags=re.IGNORECASE)
            query_str = " ".join(query_str.split()).strip(" ?.!,")
            if not query_str:
                query_str = q_str
            params["query"] = query_str
            data = copilot_queries.product_stock_lookup(query_str)
            chart_type = "table"
            answer = copilot_answers.format_product_stock_lookup(data, params)

        elif pred_label == "restock_suggestion":
            data = copilot_queries.restock_suggestion()
            chart_type = "table"
            answer = copilot_answers.format_restock_suggestion(data, params)

        else:
            data = []
            answer = "Đã thực hiện truy vấn thành công."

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
