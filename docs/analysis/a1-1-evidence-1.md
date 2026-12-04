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
1. **Tên biến Open-Meteo & địa chỉ API thực tế:** ĐÃ XÁC MINH ngày 03/12/2026 bằng một lần gọi thật (xem mục 6). Các tên biến `temperature_2m_max`, `temperature_2m_min`, `precipitation_sum`, `wind_gusts_10m_max` khớp với phản hồi thật; endpoint `https://api.open-meteo.com/v1/forecast` và múi giờ `Asia/Ho_Chi_Minh` được chấp nhận.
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
- A1-2 (mô phỏng dữ liệu và LightGBM) chưa thực hiện; ghi là hướng phát triển.

## 6. Cập nhật sau commit đầu (03/12/2026)

### Đã xác minh Open-Meteo bằng một lần gọi thật

- URL gọi: `https://api.open-meteo.com/v1/forecast?latitude=10.76&longitude=106.66&daily=temperature_2m_max,temperature_2m_min,precipitation_sum,wind_gusts_10m_max&timezone=Asia/Ho_Chi_Minh&forecast_days=3`
- Phản hồi trả đủ 3 ngày (2026-12-03 đến 2026-12-05), bốn khóa daily khớp tên trong `OpenMeteoDaily`.
- Đơn vị: nhiệt độ °C, lượng mưa mm, gió giật km/h. Ngưỡng bão trong `WeatherConditionEvaluator` và `appsettings.json` là 60 km/h và 30 mm, cùng đơn vị.
- Phạm vi: chỉ một lần gọi, một tọa độ (TP.HCM), một thời điểm. Chưa kiểm hành vi khi API lỗi hoặc giới hạn tần suất ngoài các test dùng nhà cung cấp giả.

### Lỗi culture khi dựng URL (đã sửa, PR #48)

- Lỗi: tọa độ `double` nối thẳng vào URL; dưới culture vi-VN, `10.76` thành `10,76`. Mã nuốt lỗi và trả danh sách rỗng nên không có gợi ý mà không báo gì.
- Sửa: dùng `ToString(CultureInfo.InvariantCulture)` cho latitude và longitude.
- Test: `Url_UsesInvariantCulture_UnderVietnameseCulture`. Mutation bỏ `InvariantCulture` ở latitude làm test này fail; tệp nguồn khôi phục nguyên vẹn.
- Mutation chỉ thử ở latitude; longitude dùng cùng cách sửa nhưng chưa được mutation riêng.
- Tổng số test sau PR #48: 509, 0 fail.

### Kiểm mutation A4 (CrossSellService)

Chạy với bộ lọc `CrossSell` (31 test), mỗi lần đổi một chỗ:

| Mutation | Nội dung | Test fail |
|---|---|---|
| iii-a | bỏ lọc trạng thái đơn (dòng 41) | GetCrossSell_NonCompletedOrder_DoesNotGenerateCoPurchase |
| iii-b1 | bỏ lọc dòng đã hủy, co-purchase (dòng 47) | GetCrossSell_CancelledItemInCompletedOrder_DoesNotGenerateCoPurchase |
| iii-b2 | bỏ lọc dòng đã hủy, fallback (dòng 99) | Fallback_CancelledItemOfCompletedOrder_IgnoredInSalesRanking |

Chỉ ba dòng lọc này được kiểm; chưa thử các mutation khác (thứ tự sắp xếp, giới hạn limit).

## 7. Kiểm tra demo trên Swagger và Docker sạch (03/12 đến 04/12/2026)

### Đã kiểm, có output

- Docker sạch (`down -v` rồi `up -d --build`): API tự migrate và seed ("Database migrated & seeded"), không có exception khi khởi động. Gọi Open-Meteo từ container trả 200, URL dùng dấu chấm (`latitude=10.76&longitude=106.66`).
- Endpoint `GET /api/v1/restock/weather-insights`:

| Ca | Kỳ vọng | Kết quả |
|---|---|---|
| Không token | 401 | 401 |
| `days=0` | 400 | 400, "Số ngày dự báo (days) phải từ 1 đến 7" |
| `days=100` | 400 | 400, cùng thông báo |
| Cashier (token role Cashier) | 403 | 403 |

- Khi chưa đặt tọa độ, hệ thống không lỗi; sau khi đặt qua `PUT /api/v1/settings/location` thì `locationMissing: false`, `source: OpenMeteo`.
- Ngưỡng đọc từ cấu hình: đặt `Weather__Thresholds__HotTempMax=33` thì điều kiện `Hot` kích hoạt. Với ngưỡng mặc định 35, dự báo thật ngày 05/12 (35°C) cũng kích hoạt `Hot` (so sánh `>=`).
- Công thức `suggestedQty = max(0, ceil(needed - currentStock))` đã đối chiếu thủ công với 3 sản phẩm (Red Bull, Nước suối Lavie, Nước mía): API trả 8, 7, 6, khớp tính tay. Chỉ 3 điểm dữ liệu.

### Lỗi seed danh mục (đã sửa, PR #50)

- Lỗi: seed gán `CategoryId` ngẫu nhiên (`rng.Next`), nên Pepsi và Kem đánh răng cùng danh mục, Red Bull ở "Thực phẩm khô". Hệ số thời tiết gắn theo tên danh mục nên gợi ý trên dữ liệu seed sai nghiệp vụ.
- Sửa: gán danh mục theo tên sản phẩm; giữ nguyên chuỗi số ngẫu nhiên của các trường khác (giá, tồn kho không đổi).
- Test: `SeedProducts_AssignsSemanticCategories`. Mutation đổi Red Bull sang danh mục khác làm test fail; tệp nguồn khôi phục nguyên vẹn. Mutation chỉ thử với Red Bull; ba khẳng định còn lại (Pepsi, Kem đánh răng, Muối hạt) chưa có mutation riêng.
- Tổng số test sau PR #50: 510, 0 fail.
- Hạn chế: danh mục "Bia & Rượu" không có sản phẩm nào (danh sách 20 tên gốc không có bia, rượu), nên hệ số Hot 1.20 không áp cho sản phẩm nào.

### Chưa kiểm hoặc hạn chế đã biết

- Đơn demo được chèn bằng SQL (60 đơn `DEMO-`, đã xóa sau khi nạp), không có thanh toán và sổ kho. Chưa lưu response API sau khi nạp đơn, nên chưa đối chiếu công thức trên dữ liệu đó.
- Database sau Docker sạch có 0 đơn, nên `recommendations` rỗng cho đến khi có đơn hoàn tất trong 28 ngày gần nhất.
- Chỉ ngày đầu tiên của mỗi điều kiện được báo (`startDate`); chưa xác nhận đó là thiết kế.
- Biên `days=1`, `days=7`, `days=8`, `days=-1` chưa thử.
- Điều kiện Storm, Rain, ProlongedRain, Cold chưa thấy kích hoạt trên Swagger; chỉ có test bảo vệ.
- Test hệ số `CategoryFactor_ParsesSameUnderVietnameseCulture` chưa kiểm bằng mutation.
- Hệ số theo tên danh mục (không theo CategoryId) vẫn là rủi ro: đổi tên danh mục là mất hệ số.