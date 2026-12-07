"""OCR hóa đơn nhà cung cấp.

Phase 0: endpoint mẫu trả mock — contract đã chốt để Frontend/pos-api build tiếp.
Sprint 3: thay _extract_mock bằng pipeline thật (LLM Vision structured output,
fallback Tesseract), giữ nguyên shape response.
"""
import uuid
from fastapi import APIRouter, UploadFile, File, HTTPException

from app.config import settings

router = APIRouter()


@router.post("/extract")
async def extract_invoice(file: UploadFile = File(...)):
    """Nhận ảnh hóa đơn giấy từ nhà cung cấp, trả JSON dữ liệu đã trích xuất.

    Response shape (chốt phase 0, không đổi ở Sprint 3):
    {
      "invoiceId": "uuid",
      "overallConfidence": 0.0-1.0,
      "items": [{"name","unit","qty","unitPrice","confidence"}],
      "total": số | null,
      "supplierName": str | null,
      "engine": "llm-vision" | "tesseract" | "mock",
      "reviewRequired": true/false
    }
    Frontend hiển thị side-by-side: ảnh gốc (bên trái) + bảng items (bên phải).
    """
    data = await file.read()
    if len(data) < 10:
        raise HTTPException(400, "File ảnh rỗng")
    if len(data) > 15 * 1024 * 1024:
        raise HTTPException(413, "Ảnh tối đa 15MB")

    if not settings.llm_api_key:
        if settings.ai_mock_enabled:
            # Phase 0 / Mock: trả dữ liệu mẫu phục vụ dựng UI Frontend
            return {
                "invoiceId": str(uuid.uuid4()),
                "overallConfidence": 0.72,
                "items": [
                    {
                        "name": "(Mẫu) Nước suối Lavie 500ml",
                        "unit": "chai",
                        "qty": 24,
                        "unitPrice": 3500,
                        "lineTotal": 84000,
                        "confidence": 0.95
                    },
                    {
                        "name": "(Mẫu) Bánh quy Oreo",
                        "unit": "gói",
                        "qty": 48,
                        "unitPrice": 12000,
                        "lineTotal": 576000,
                        "confidence": 0.45
                    }
                ],
                "total": 660000,
                "supplierName": "(Mẫu) Công ty TNHH Phân Phối ABC",
                "engine": "mock",
                "reviewRequired": True,
                "note": "Dữ liệu MẪU phục vụ dựng UI Frontend. Engine OCR tự huấn luyện sẽ thay thế khi cấu hình hoàn tất."
            }
        raise HTTPException(503, "LLM chua duoc cau hinh")

    # Sprint 3: pipeline thật
    raise HTTPException(501, "OCR pipeline sẽ được implement ở Sprint 3")
