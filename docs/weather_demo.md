# Hướng dẫn Demo Tính năng Thời tiết & Kịch bản Giả lập (Mock Scenarios)

## 1. Cấu hình Kịch bản Mock trong Docker Compose / AppSettings
Trong file `appsettings.json` hoặc biến môi trường `docker-compose.yml`, bạn có thể cấu hình provider Mock và chọn kịch bản thời tiết (`Rain`, `Heat`, `Storm`, `Normal`, `Mixed`):

```yaml
# Ví dụ cấu hình trong docker-compose.yml cho service pos-api:
# environment:
#   - Weather__Provider=Mock
#   - Weather__MockScenario=Heat
```

## 2. Lưu ý quan trọng trước khi Demo
- **Cache WeatherDailies**: Dữ liệu thời tiết lấy từ provider được cache trong bảng `WeatherDailies`. Nếu bạn đổi kịch bản mock và muốn làm mới dữ liệu dự báo, hãy chạy lệnh SQL sau:
  ```sql
  DELETE FROM "WeatherDailies" WHERE "Source" = 'Mock';
  ```
  **Cảnh báo quan trọng**: **Lệnh SQL trên chỉ chạy trên DB demo hoặc DB test, không chạy trên DB dev có dữ liệu thật.**
- **Tài khoản đăng nhập**: Sử dụng tài khoản quản lý với tên đăng nhập **`admin`**.

## 3. Các bước Seed Dữ liệu Lịch sử (để SuggestedQty > 0)
Để gợi ý nhập hàng (`SuggestedQty`) hiển thị số lượng lớn hơn 0, sản phẩm cần có lịch sử bán hàng trong vòng 28 ngày qua. Bạn có thể seed đơn hàng mẫu qua API bán hàng hoặc script seed sẵn có.

## 4. Các bước Thực hiện Demo
1. **Khởi động hệ thống**: Chạy `docker-compose up -d` hoặc khởi động `pos-api`.
2. **Cấu hình Vị trí Cửa hàng**: Gửi yêu cầu `PUT /api/v1/settings/location` với tọa độ hợp lệ tại TP.HCM (`latitude: 10.76, longitude: 106.66`).
3. **Xem gợi ý nhập hàng theo thời tiết**: Gửi yêu cầu `GET /api/v1/restock/weather-insights?days=3` (với Header `Authorization: Bearer <token>` của tài khoản `admin`).
4. **Kiểm tra kết quả**: Hệ thống trả về điều kiện thời tiết (`Hot`, `Rain`, `Storm`) và danh sách gợi ý nhập kho (`Recommendations`) với hệ số và lý do động tương ứng.
