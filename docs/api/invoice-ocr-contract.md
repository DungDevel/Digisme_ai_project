# Hợp đồng API: Trích xuất Hóa đơn OCR (`POST /api/v1/ai/invoices/extract`)

> **Lưu ý quan trọng:** Tài liệu này định nghĩa API contract cho phân hệ OCR hóa đơn nhà cung cấp. Khi chưa cấu hình mô hình OCR thật (hoặc bật chế độ mock), endpoint trả về dữ liệu mẫu (`engine: "mock"`) phục vụ việc thiết kế giao diện (UI) side-by-side trên Frontend (ảnh gốc bên trái, bảng items bên phải).

---

## 1. Thông tin Endpoint
- **URL:** `/api/v1/ai/invoices/extract`
- **Method:** `POST`
- **Content-Type:** `multipart/form-data`
- **Authentication:** `Authorization: Bearer <INTERNAL_TOKEN>`

## 2. Request Parameters
- `file` (FormFile, bắt buộc): File ảnh hóa đơn định dạng `.jpg`, `.jpeg`, `.png` hoặc `.pdf` (dung lượng tối đa 15MB).

## 3. Response Schema (JSON)
```json
{
  "invoiceId": "string (UUID)",
  "overallConfidence": "number (0.0 - 1.0)",
  "items": [
    {
      "name": "string (Tên hàng hóa)",
      "unit": "string (Đơn vị tính)",
      "qty": "number (Số lượng)",
      "unitPrice": "number (Đơn giá)",
      "lineTotal": "number (Thành tiền)",
      "confidence": "number (0.0 - 1.0, độ tin cậy của dòng)"
    }
  ],
  "total": "number | null (Tổng tiền hóa đơn)",
  "supplierName": "string | null (Tên nhà cung cấp)",
  "engine": "string ('mock' | 'crnn-ctc' | 'tesseract' | 'llm-vision')",
  "reviewRequired": "boolean (Yêu cầu nhân viên kiểm duyệt lại khi confidence thấp hoặc lệch tổng tiền)",
  "note": "string (Thông tin chú thích tùy chọn)"
}
```

## 4. Ví dụ Phản hồi (Mock Response cho Frontend UI Scaffolding)
```json
{
  "invoiceId": "d3b07384-d113-4ec6-a544-7708c9096232",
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
  "reviewRequired": true,
  "note": "Dữ liệu MẪU phục vụ dựng UI Frontend. Engine OCR tự huấn luyện sẽ thay thế khi cấu hình hoàn tất."
}
```
