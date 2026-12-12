# DigiSME AI Copilot API Reference

Tài liệu hướng dẫn tích hợp **AI Business Copilot** cho Frontend và các bên liên quan.

## 1. Tổng quan
- **Endpoint (Pos-API)**: `POST /api/v1/copilot/ask`
- **Authentication**: Bắt buộc đính kèm JWT Token của người dùng có quyền Quản lý (`Manager`) hoặc Kế toán (`Accountant`) qua Header `Authorization: Bearer <JWT_TOKEN>`.
- **Phân quyền**: Admin và Thu ngân (`Cashier`) không có quyền truy cập, sẽ nhận mã lỗi `403 Forbidden`.
- **Timeout**: 15 giây.
- **Mã lỗi**:
  - `401 Unauthorized`: Chưa đăng nhập hoặc Token không hợp lệ/hết hạn.
  - `403 Forbidden`: Không đủ quyền (yêu cầu role Manager hoặc Accountant).
  - `502 Bad Gateway`: Lỗi kết nối hoặc `ai-service` gặp sự cố.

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
  "answer": "Tổng doanh thu trong kỳ là 15,250,000đ với 45 đơn hàng hoàn thành (Status = 1).",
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
- **Request**: `{"question": "Sản phẩm nào bán chạy nhất tháng này?"}`

### 3.3. Doanh thu & Biên lợi nhuận danh mục (`category_revenue_margin`)
- **Request**: `{"question": "Doanh thu nhóm Nước giải khát ra sao?"}`

### 3.4. Tồn kho thấp (`low_stock`)
- **Request**: `{"question": "Mặt hàng nào sắp hết kho?"}`

### 3.5. Công nợ nhà cung cấp (`supplier_debt`)
- **Request**: `{"question": "Tổng nợ nhà cung cấp hiện tại là bao nhiêu?"}`

### 3.6. Thống kê đơn hàng theo giờ & thứ (`orders_by_hour_dow`)
- **Request**: `{"question": "Khung giờ nào khách mua nhiều nhất?"}`

### 3.7. Tra cứu tồn kho & giá sản phẩm (`product_stock_lookup`)
- **Request**: `{"question": "Giá bán và tồn kho của Coca-Cola lon 330ml là bao nhiêu?"}`

### 3.8. Gợi ý nhập hàng (`restock_suggestion`)
- **Request**: `{"question": "Trời nóng thế này nên nhập thêm hàng gì?"}`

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
