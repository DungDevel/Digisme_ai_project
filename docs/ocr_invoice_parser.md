# `/ocr/invoice`: đọc hóa đơn bán lẻ

Gửi ảnh dạng `multipart/form-data`, field `file`, tới `http://localhost:8002/ocr/invoice`.

## Dữ liệu trả về

| Field | Ý nghĩa |
|---|---|
| `items[].name` | Tên đọc từ OCR, có thể sai dấu hoặc sai chữ |
| `items[].sku` | Mã hàng in trên hóa đơn (ví dụ `SP168`), hoặc `null` |
| `items[].unit` | Đơn vị tính từ cột ĐVT, rỗng nếu không có |
| `items[].tax` | Tiền thuế của dòng, `0` nếu không có |
| `items[].qty`, `unitPrice` | Có thể là `null` |
| `items[].lineTotal` | Tiền in trên dòng, trước giảm (đã gồm thuế nếu hóa đơn in như vậy). Bằng `0` kèm cờ `line_total_missing` nếu không đọc được |
| `items[].discount` | Số dương, lấy từ dòng KM / Coupon |
| `items[].flags` | `qty_missing`, `line_total_missing`, `price_mismatch`, `barcode_invalid`, `name_missing`, `line_total_corrected` |
| `total` | Lấy từ dòng tổng thanh toán. Bằng `0` nếu không đọc được |
| `warnings` | `total_missing`, `total_mismatch`, `header_not_found`, `empty_words` |
| `reviewRequired` | `true` khi có cờ, cảnh báo hoặc độ tin cậy dưới 0.85 |

Giao diện cần cho người dùng sửa tay khi `reviewRequired` là `true`.

## Cách xử lý

1. Gom chữ thành dòng, có bù độ nghiêng của ảnh.
2. Ghép số bị tách ở dấu chấm ngàn (`25` + `600`).
3. Chỉ lấy mặt hàng giữa dòng tiêu đề bảng và dòng tổng.
4. Không tự đoán số bị thiếu. `qty` chỉ được suy ra khi thành tiền chia hết cho đơn giá.
5. Dòng VAT được cộng vào `tax` của mặt hàng ngay trên.
6. Thành tiền bị mất chữ số đầu chỉ được sửa khi khớp `qty × unitPrice + tax`, và gắn cờ `line_total_corrected`.

## Giới hạn đã biết

- Mới chỉnh trên 3 hóa đơn, chưa đánh giá trên ảnh khác.
- OCR có thể đọc sai hoặc mất chữ số. Mã vạch sai checksum được gắn cờ, không tự sửa.
- Số lượng từ 100 trở lên chỉ đọc được khi bảng có tiêu đề cột `SL`.
- Mã nội bộ của cửa hàng không theo chuẩn EAN sẽ bị gắn `barcode_invalid`.

## Chạy test

```powershell
ai-service\.venv\Scripts\python.exe -m unittest discover -s ai-service\ocr\tests
```
