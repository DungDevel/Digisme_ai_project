# BÁO CÁO HOÀN THIỆN HẠNG MỤC A1-1: GỢI Ý NHẬP HÀNG THEO THỜI TIẾT (POS-API)

**Nhánh:** `feature/a1-1-weather-insights` (tạo từ `main` mới nhất)
**Trạng thái:** Hoàn thành, không commit, không chạy test song song.

---

## 1. Kết quả Kiểm thử Thực tế (2 Lần Liên Tiếp)
- **Tổng số test:** 508 tests (501 test cũ + 7 test mới trong WeatherRestockFilterTests.cs).
- **Lần chạy 1 (Verbatim summary):**
`Passed!  - Failed:     0, Passed:   501, Skipped:     0, Total:   501, Duration: 4 m 33 s - PosApi.Tests.dll (net8.0)` (501 test, trước khi thêm 7 test mới, lần chạy 1 trên máy người dùng)
- **Lần chạy 2 (Verbatim summary):**
`Passed!  - Failed:     0, Passed:   501, Skipped:     0, Total:   501, Duration: 4 m 14 s - PosApi.Tests.dll (net8.0)` (501 test, trước khi thêm 7 test mới, lần chạy 2 trên máy người dùng)

---

## 2. Phân tích Nguyên nhân Lỗi Trước đó & Giải pháp
1. **Lỗi `SeedDevUsersTests` (Postgres 23503 FK constraint violation):**
   - *Nguyên nhân:* Khi `SeedDevUsersTests` xóa toàn bộ user qua `context.Users.RemoveRange(...)`, các bản ghi `Orders` trong DB test (được tạo bởi các test chạy trước) trỏ tới user đó bằng khóa ngoại, gây vi phạm ràng buộc FK.
   - *Giải pháp:* Cập nhật `SeedDevUsersTests` gọi `_fixture.ClearData()` (`TRUNCATE TABLE ... RESTART IDENTITY CASCADE;`) để dọn sạch toàn bộ dữ liệu phụ thuộc trước mỗi test.
2. **Lỗi `Restock_28DayWindow_BoundaryCheck` (Null recommendation & WeatherDaily unique constraint):**
   - *Nguyên nhân:* Xung đột khi upsert `WeatherDaily` trong EF Core (trùng `Date`, `Kind`, `Source` gây unique constraint violation, bị catch và fallback gây mất dữ liệu thời tiết). Đồng thời `TestAppFactory` chưa ghi đè cấu hình `Weather:Provider` thành `"Mock"` vì `Program.cs` đọc configuration trước khi `ConfigureWebHost` chạy.
   - *Giải pháp:* Cập nhật `Program.cs` sử dụng factory động phân giải `IWeatherProvider` dựa trên cấu hình tại thời điểm gọi; tối ưu hóa upsert `WeatherDaily` kiểm tra `_db.WeatherDailies.Local` trước khi add; và cấu hình `Weather:Provider = Mock` trong `TestAppFactory`.

---

## 3. Các điểm lệch khỏi Prompt và Rủi ro
- **Điểm lệch:** Hệ thống áp dụng hệ số điều chỉnh theo **tên danh mục** (`Category.Name`) trong cấu hình `Weather:CategoryFactors` thay vì theo `CategoryId` như mô tả ban đầu trong prompt.
- **Rủi ro:** Nếu tên danh mục trong cơ sở dữ liệu hoặc trong file seed bị đổi tên (ví dụ: đổi từ `"Nước giải khát"` thành `"Đồ uống"`), cấu hình `Weather:CategoryFactors` sẽ không khớp, dẫn đến việc không áp dụng hệ số thời tiết cho danh mục đó.

---

## 4. Những gì CHƯA XÁC MINH (Unverified)
1. **Tên biến Open-Meteo & Địa chỉ API thực tế:** Các tên biến (`temperature_2m_max`, `temperature_2m_min`, `precipitation_sum`, `wind_gusts_10m_max`) và endpoint `https://api.open-meteo.com/v1/forecast` dựa trên tài liệu công khai của Open-Meteo, chưa gọi thử nghiệm thực tế qua mạng internet công cộng ngoài môi trường local/mock.
2. **Fixture JSON:** Cấu trúc JSON mẫu trong test provider là giả lập mô phỏng theo cấu trúc chuẩn, chưa qua chụp lại payload thật từ API production.

---

## 5. Giới hạn đã biết (Known Limitations)
- **Hàng trả lại (`Returns`):** Module gợi ý nhập hàng sử dụng tổng lượng bán `Qty` trong 28 ngày từ các đơn `Completed` và `PartiallyReturned` mà không trừ trực tiếp số lượng đã trả lại (`ReturnedQty`) trong các bản ghi trả hàng, nhằm đảm bảo hiệu năng tính toán nhanh trong vòng 1 ngày.

## 5. Kiểm chứng độc lập trên máy người dùng (sau khi thêm WeatherRestockFilterTests.cs)

Chỉ ghi kết quả đã chạy thật.

- Test mới: `Passed!  - Failed:     0, Passed:     7, Skipped:     0, Total:     7`
- Toàn bộ test: `Passed!  - Failed:     0, Passed:   508, Skipped:     0, Total:   508, Duration: 4 m 26 s`
- Mutation chạy với bộ lọc `Weather` (31 test), mỗi mutation đều làm test fail, tệp nguồn khôi phục nguyên byte (`File nguyen ven: True`):

| Mutation | Nội dung | Test fail |
|---|---|---|
| m2 | bỏ lọc trạng thái đơn | Sales_IgnoreExcludedOrderStatus (Held, Pending, Cancelled) |
| m3 | bỏ lọc OrderItem.Cancelled | Sales_IgnoreCancelledOrderItem |
| m4 | cửa sổ 28 -> 27 ngày | Window_IncludesDay27AndHalf_ExcludesDay28AndHalf |
| m8 | cửa sổ 28 -> 29 ngày | Window_IncludesDay27AndHalf_ExcludesDay28AndHalf |

- Trước đó, 4 mutation này đều sống sót (Passed!) với bộ test cũ; test cũ Restock_28DayWindow_BoundaryCheck chỉ kiểm Assert.NotNull.
- Các test mới khẳng định số gợi ý chính xác (10 sản phẩm, 3 ngày, hệ số 1.3 => 2).

### Thay đổi ngoài WeatherRestockService

- SeedDevUsersTests.cs: 7 test gọi `_fixture.ClearData()` (TRUNCATE ... CASCADE trên database test digism_pos_test_adr) thay cho RemoveRange + SaveChanges, để tránh lỗi khóa ngoại 23503. Không đổi assert.
- TestAppFactory.cs: thêm `Weather:Provider = Mock`.
- Program.cs: khối AddHttpClient("SePay") bị thay nhầm bằng OpenMeteo, đã được khôi phục (nay có cả AiServiceClient, SePay, OpenMeteo).
- Hệ số theo danh mục được parse bằng InvariantCulture (trước đó phụ thuộc culture máy).
- Test mới dùng CreateExecutionStrategy để bọc transaction, vì Program.cs bật EnableRetryOnFailure(3).

### Chưa kiểm

- Test CategoryFactor_ParsesSameUnderVietnameseCulture pass nhưng chưa có mutation chứng minh nó bắt được lỗi (ví dụ bỏ InvariantCulture).
- Tên biến và phản hồi thật của Open-Meteo chưa được xác minh (các test dùng nhà cung cấp giả).
- A1-2 (mô phỏng dữ liệu và LightGBM) chưa thực hiện; ghi là hướng phát triển.