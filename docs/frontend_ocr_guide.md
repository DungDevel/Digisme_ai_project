# Hướng dẫn Frontend: từ ảnh hóa đơn đến phiếu nhập kho

## 1. API nào dùng, API nào không

| API | Tình trạng | Dùng? |
|---|---|---|
| `ocr-api` `POST :8002/ocr/invoice` | Đọc ảnh thật, trả dữ liệu có cấu trúc | **Dùng** |
| `ocr-api` `POST :8002/ocr/receipt` | Trả từng chữ và vị trí | Chỉ để kiểm tra |
| `ai-service` `POST /api/v1/ai/invoices/extract` | Trả dữ liệu mẫu hoặc lỗi 501/503, chưa đọc ảnh | Không |
| `pos-api` `POST /api/v1/stock-ins` (upload ảnh) | Luôn trả 501 | Không |
| `pos-api` `POST /api/v1/stock-ins/manual` | Tạo phiếu nhập nháp | **Dùng** |
| `pos-api` `POST /api/v1/stock-ins/{id}/confirm` | Xác nhận nhập kho | **Dùng** |

## 2. Luồng

Chụp/tải ảnh → đọc → sửa và chọn sản phẩm → lưu nháp → xác nhận.

### Bước 1: đọc ảnh

```js
const form = new FormData();
form.append("file", file); // JPG hoặc PNG, nên dưới 5MB
const res = await fetch(`${OCR_URL}/ocr/invoice`, { method: "POST", body: form });
if (!res.ok) throw new Error("Không đọc được ảnh");
const invoice = await res.json();
```

### Bước 2: hiển thị và sửa

- Ảnh gốc bên trái, bảng mặt hàng bên phải.
- Cho sửa mọi ô, thêm và xóa dòng.
- Mỗi dòng có thêm `sku` (mã hàng trên hóa đơn), `unit` (đơn vị tính) và `tax` (thuế của dòng).
- Dòng có `line_total_corrected` cần được người dùng soát lại.
- `null` hoặc `0` ở `qty`, `unitPrice`, `lineTotal`, `total` nghĩa là chưa đọc được: để ô trống và tô vàng.
- Có `total_mismatch` thì người dùng phải soát **toàn bộ** các dòng. Một số bị đọc sai có thể không có cờ riêng.
- So `tổng (lineTotal − discount)` với `total` mỗi khi người dùng sửa.
- Mỗi dòng phải chọn được một sản phẩm trong kho (`productId`). Gợi ý theo `barcode` hoặc `sku`, không khớp thì để người dùng tìm. Dòng có `barcode_invalid` không nên tự chọn.

### Bước 3: lưu phiếu nháp

Quyền: quản lý hoặc kế toán.

Mỗi dòng gửi đi gồm đúng 3 field: `productId`, `qty`, `unitCost`. Không có field giảm giá, nên `unitCost = (lineTotal − discount) / qty`. Công thức này gồm cả thuế; nếu kế toán cần giá chưa thuế thì dùng `(lineTotal − tax − discount) / qty`.

```js
const body = {
  supplierName: invoice.supplierName,
  note: "Nhập từ ảnh hóa đơn",
  items: rows.map(r => ({
    productId: r.productId,
    qty: r.qty,
    unitCost: (r.lineTotal - r.discount) / r.qty
  }))
};
const draft = await fetch(`${POS_URL}/api/v1/stock-ins/manual`, {
  method: "POST",
  headers: { "Content-Type": "application/json", Authorization: `Bearer ${token}` },
  body: JSON.stringify(body)
}).then(r => { if (!r.ok) throw new Error("Không lưu được phiếu"); return r.json(); });
```

Chỉ gửi khi mọi dòng có `productId`, `qty > 0` và đã điền thành tiền.

`warehouseId`, `supplierId`, `paidAmount`, `dueDate`, `paymentMethod` là tùy chọn. `paidAmount` mặc định là 0: cần kiểm tra việc này có ghi công nợ nhà cung cấp không.

### Bước 4: xác nhận

Quyền: **chỉ quản lý**. `draft.id` là id phiếu nháp ở bước 3.

```js
await fetch(`${POS_URL}/api/v1/stock-ins/${draft.id}/confirm`, {
  method: "POST",
  headers: {
    "Content-Type": "application/json",
    Authorization: `Bearer ${token}`,
    "X-Idempotency-Key": crypto.randomUUID()
  },
  body: "{}"
});
```

Nếu người dùng bấm lại, gửi lại **cùng** một `X-Idempotency-Key`.

## 3. Ví dụ với ảnh 00000006

| Mặt hàng | qty | lineTotal | discount | unitCost |
|---|---|---|---|---|
| Trứng gà Dabaco | 1 | 25600 | 0 | 25600 |
| Probi VNM | 2 | 68600 | 8800 | 29900 |
| Bánh xếp | 1 | 27000 | 6500 | 20500 |
| Sữa Dalat Milk | 2 | 23000 | 0 | 11500 |

Tổng `qty × unitCost` = 128900, khớp hóa đơn.

## 4. Chuẩn bị demo

- Tạo trước trong danh mục 4 sản phẩm với barcode `8936057560032`, `8934673304528`, `8934717401305`, `8938503131780`.
- OCR hiện đọc sai 2 trong 4 barcode này, nên sẽ phải chọn tay 2 dòng.
- `localhost` chỉ chạy trên chính máy đang bật Docker. Điện thoại gọi được `ocr-api` qua IP mạng LAN, nhưng `pos-api` đang chỉ mở cho máy đó.

## 5. Chưa kiểm chứng

- Chưa chạy thử bước 3 và 4.
- Chưa kiểm tra CORS khi Frontend chạy ở địa chỉ khác.
- Chưa xác định API tìm sản phẩm theo barcode, xem Swagger của `pos-api`.
