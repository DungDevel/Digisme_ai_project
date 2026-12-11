# Hướng dẫn Tích hợp Gợi ý Nhập hàng theo Thời tiết cho Sản phẩm (Frontend Weather Hint Guide)

## 1. Tổng quan
Tính năng **Gợi ý AI / Gợi ý Nhập hàng theo Thời tiết cho từng sản phẩm** giúp chủ cửa hàng hoặc quản lý khi chọn một sản phẩm tại màn hình nhập hàng có thể xem ngay số lượng đề xuất nhập kho dựa trên dự báo thời tiết và lịch sử bán hàng 28 ngày qua.

## 2. Thông tin API Endpoint
- **Đường dẫn**: `GET /api/v1/restock/weather-insights/products/{productId}`
- **Query Parameters**:
  - `days` (tùy chọn, kiểu số nguyên từ 1 đến 7, mặc định: `3`). Nếu ngoài khoảng hoặc không hợp lệ, hệ thống trả về `400 Bad Request`.
- **Phân quyền (RBAC)**: Chỉ tài khoản có vai trò **Manager** hoặc **Owner** mới được phép truy cập (`ManagerOnly`). Cashier và Accountant sẽ nhận `403 Forbidden`. Chưa đăng nhập nhận `401 Unauthorized`.
- **Mã phản hồi**:
  - `200 OK`: Trả về dữ liệu gợi ý chi tiết.
  - `400 Bad Request`: Tham số `days` không hợp lệ.
  - `401 Unauthorized`: Chưa xác thực Token.
  - `403 Forbidden`: Không đủ quyền hạn.
  - `404 Not Found`: Không tìm thấy sản phẩm với `productId` tương ứng.

## 3. Cấu trúc JSON Phản hồi (`ProductWeatherHintResponseDto`)

### Mẫu 1: Gợi ý thành công bằng AI (`source = "ai"`, days 1-3)
```json
{
  "productId": 12,
  "productName": "Coca-Cola 330ml",
  "unit": "lon",
  "available": true,
  "unavailableReason": "None",
  "days": 3,
  "currentStock": 5.0,
  "suggestedQty": 15.0,
  "source": "ai",
  "sourceNote": "Sử dụng dự báo AI LightGBM (ai-service)",
  "weatherSummary": [
    {
      "date": "2026-12-11",
      "tempMax": 36.0,
      "tempMin": 25.0,
      "precipSum": 0.0,
      "gustMax": 10.0
    }
  ],
  "conditions": [
    {
      "condition": "Hot",
      "startDate": "2026-12-11",
      "reason": "Nhiệt độ cao nhất 36°C (>= 35°C)"
    }
  ],
  "reason": "Nhiệt độ cao nhất 36°C (>= 35°C), nhóm Nước giải khát có hệ số Hot (x1.3), doanh số trung bình ngày 6.0, đề xuất nhập thêm 15 lon.",
  "attribution": "Weather data by Open-Meteo.com (CC BY 4.0)"
}
```

### Mẫu 2: Gợi ý bằng Công thức (`source = "formula"`, days 4-7 hoặc AI lỗi)
```json
{
  "productId": 12,
  "productName": "Coca-Cola 330ml",
  "unit": "lon",
  "available": true,
  "unavailableReason": "None",
  "days": 5,
  "currentStock": 5.0,
  "suggestedQty": 25.0,
  "source": "formula",
  "sourceNote": "Sử dụng công thức hệ số quy tắc (days > 3 hoặc AI-service không khả dụng)",
  "weatherSummary": [...],
  "conditions": [...],
  "reason": "Nhiệt độ cao nhất 36°C (>= 35°C), hệ số kết hợp x1.3, đề xuất nhập thêm 25 lon.",
  "attribution": "Weather data by Open-Meteo.com (CC BY 4.0)"
}
```

### Mẫu 3: Không khả dụng do chưa cấu hình vị trí (`available = false`)
```json
{
  "productId": 12,
  "productName": "Coca-Cola 330ml",
  "unit": "lon",
  "available": false,
  "unavailableReason": "LocationMissing",
  "days": 3,
  "currentStock": 5.0,
  "suggestedQty": 0.0,
  "source": "formula",
  "sourceNote": "Chưa cấu hình vị trí cửa hàng",
  "weatherSummary": [],
  "conditions": [],
  "reason": "Cửa hàng chưa cấu hình tọa độ vĩ độ/kinh độ.",
  "attribution": "Weather data by Open-Meteo.com (CC BY 4.0)"
}
```

## 4. Hướng dẫn Xử lý trên Frontend
1. **Hiển thị giao diện**: Chỉ hiển thị widget "Gợi ý AI" khi user có vai trò `Manager` hoặc `Owner`.
2. **Trạng thái Loading**: Hiển thị spinner nhẹ khi gọi API.
3. **Trạng thái Không khả dụng (`available: false`)**: 
   - Nếu `unavailableReason` là `LocationMissing`, nhắc nhở quản lý cập nhật tọa độ cửa hàng trong phần Cài đặt.
   - Nếu `unavailableReason` là `WeatherUnavailable`, thông báo thời tiết tạm thời không khả dụng.
4. **Bắt buộc hiển thị nguồn**: Luôn hiển thị dòng ghi nguồn nhỏ ở chân widget: *`Weather data by Open-Meteo.com (CC BY 4.0)`*.
