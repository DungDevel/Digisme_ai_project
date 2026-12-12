# DigiSME AI Copilot API Reference

Tài liệu hướng dẫn tích hợp **AI Business Copilot** cho Frontend và các bên liên quan.

## 1. Tổng quan
- **Endpoint (Pos-API)**: `POST /api/v1/copilot/ask`
- **Authentication**: Bắt buộc đính kèm JWT Token của người dùng có quyền Quản lý (`Manager`) hoặc Kế toán (`Accountant`) qua Header `Authorization: Bearer <JWT_TOKEN>`.
- **Phân quyền**: Admin và Thu ngân (`Cashier`) không có quyền truy cập, sẽ nhận mã lỗi `403 Forbidden`.
- **Timeout**: 15 giây.
- **Định dạng hiển thị**: 
  - `answer` là văn bản thuần (plain text), Frontend hiển thị trực tiếp với các ký tự xuống dòng (`\n`).
  - `data` chứa các bản ghi số liệu thô dùng để vẽ bảng hoặc biểu đồ (`chartType`).

---

## 2. Request mẫu
```json
{
  "question": "Doanh thu hôm nay thế nào?"
}
```

---

## 3. Response mẫu cho 8 Intents & Trường hợp từ chối (Refused)

### 3.1. Doanh thu theo kỳ (`revenue_by_period`)
- **Request**: `{"question": "Doanh thu tuần này thế nào?"}`
- **Response**:
```json
{
  "answer": "Tổng doanh thu trong kỳ (07/12/2026 - 13/12/2026) là 15.250.000 đ với 45 đơn hàng hoàn thành (Status = 1).\nTrung bình mỗi đơn hàng đạt 338.889 đ.",
  "data": [
    {"period": "2026-12-07", "total_orders": 10, "total_revenue": 3500000, "subtotal": 3200000, "discount": 0, "vat": 300000}
  ],
  "chartType": "bar",
  "function": "revenue_by_period",
  "engine": "rules",
  "intent": "revenue_by_period",
  "params": {"startDate": "2026-12-07", "endDate": "2026-12-13"},
  "refused": false,
  "reason": null
}
```

### 3.2. Sản phẩm bán chạy (`top_products`)
### 3.3. Doanh thu & Biên lợi nhuận danh mục (`category_revenue_margin`)
### 3.4. Tồn kho thấp (`low_stock`)
### 3.5. Công nợ nhà cung cấp (`supplier_debt`)
### 3.6. Thống kê đơn hàng theo giờ & thứ (`orders_by_hour_dow`)
### 3.7. Tra cứu tồn kho & giá sản phẩm (`product_stock_lookup`)
### 3.8. Gợi ý nhập hàng (`restock_suggestion`)

### 3.9. Từ chối hành động ghi/sửa/xóa (`write_action`)
- **Request**: `{"question": "Xóa đơn hàng này giúp mình"}`
- **Response**:
```json
{
  "answer": "Copilot chỉ hỗ trợ tra cứu thông tin và báo cáo (read-only). Không thực hiện các hành động ghi, sửa, xóa, hủy hoặc thanh toán.",
  "data": [],
  "chartType": null,
  "function": null,
  "engine": "rules",
  "intent": "write_action",
  "params": {},
  "refused": true,
  "reason": "write_action"
}
```

---

## 4. Ví dụ cURL
```bash
curl -X POST "http://localhost:8000/api/v1/copilot/ask" \
     -H "Authorization: Bearer YOUR_JWT_TOKEN" \
     -H "Content-Type: application/json" \
     -d '{"question": "Doanh thu hôm nay thế nào?"}'
```

---

## 5. Danh sách câu hỏi mẫu cho người dùng
1. "Doanh thu hôm nay thế nào?"
2. "Tuần này bán được mấy tiền?"
3. "Mặt hàng nào bán chạy nhất?"
4. "Nhóm hàng nào lợi nhuận cao nhất?"
5. "Kho còn món nào sắp hết không?"
6. "Công nợ nhà cung cấp hiện ra sao?"
7. "Quán đông khách vào khung giờ nào?"
8. "Còn tồn kho Coca-Cola không?"
9. "Gợi ý nhập hàng cho tuần này?"
