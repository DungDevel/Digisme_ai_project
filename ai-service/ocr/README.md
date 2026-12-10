# DigiSME Receipt OCR API (Docker)

API OCR hóa đơn cho team Frontend dựng giao diện demo.

## 1. Hướng dẫn chạy nhanh (Docker Compose)
1. Đảm bảo file model (`best_crnn.pth`, `vocab.txt`, `model_config.json`) nằm trong thư mục `ai-service/ocr/models/`.
2. Khởi động dịch vụ OCR:
   ```bash
   docker compose up -d ocr-api
   ```
3. Truy cập Swagger UI tại: `http://localhost:8002/docs`

## 2. Các Endpoint API

### `GET /health`
Kiểm tra trạng thái hệ thống và phiên bản model.
- **Curl mẫu**:
  ```bash
  curl http://localhost:8002/health
  ```
- **JSON trả về**:
  ```json
  {"status": "ok", "model_version": "crnn-v1-20261207", "mode": "real"}
  ```

### `POST /ocr/receipt`
Nhận ảnh hóa đơn (multipart/form-data, field `file`, giới hạn 5 MB), trích xuất các vùng chữ và trả về `full_text`.
- **Curl mẫu**:
  ```bash
  curl -X POST http://localhost:8002/ocr/receipt -F "file=@path/to/receipt.jpg"
  ```
- **JSON trả về**:
  ```json
  {
    "words": [
      {"text": "Nước suối Lavie", "confidence": 0.95, "box": [30, 120, 250, 145]}
    ],
    "full_text": "Nước suối Lavie",
    "image_size": [768, 1024],
    "model_version": "crnn-v1-20261207",
    "processing_ms": 235
  }
  ```

### `POST /ocr/word`
Nhận 1 ảnh crop từng từ, trả về kết quả nhận diện từ đó.
- **Curl mẫu**:
  ```bash
  curl -X POST http://localhost:8002/ocr/word -F "file=@path/to/word.jpg"
  ```
- **JSON trả về**:
  ```json
  {
    "text": "Lavie",
    "confidence": 0.96,
    "model_version": "crnn-v1-20261207"
  }
  ```

## 3. Cấu hình & Thay Model Mới (Không sửa code)
- **Nơi đặt file model**: `ai-service/ocr/models/` (được mount làm volume trong Docker).
- **Cách thay model mới**:
  1. Thay thế các file checkpoint (`.pth`), vocab (`vocab.txt`), và `model_config.json` trong thư mục `ai-service/ocr/models/`.
  2. Khởi động lại container:
     ```bash
     docker compose restart ocr-api
     ```
  3. Kiểm tra lại `model_version` qua `GET /health`. Hợp đồng API giữ nguyên không đổi.

### Cấu hình Preprocessing trong `model_config.json`
API hỗ trợ hai chế độ tiền xử lý (định nghĩa trong `model_config.json` dưới khóa `"preprocess"`):
- `"mode": "fixed"` (mặc định cho model cũ): Resize trực tiếp ảnh crop về kích thước cố định (`width` x `height`, ví dụ 256x32) bằng nội suy bilinear.
- `"mode": "keep_aspect"` (dành cho model mới từ `train_crnn_v2.py`): Giữ nguyên tỷ lệ khung hình của crop (chiều cao chuẩn 32, chiều rộng $\text{round}(32 \times w/h)$ kẹp trong $[8, \text{width}]$), sau đó pad bên phải bằng giá trị `pad_value` (mặc định `255`) tới chiều rộng tối đa (`width`). Đảm bảo model mới nạp vào hoạt động chính xác 100% như lúc huấn luyện.

## 4. Thông số kỹ thuật & Đo lường thực tế
- **Dung lượng Docker Image**: ~500 MB (`python:3.11-slim` + PyTorch CPU + OpenCV).
- **Thời gian Build**: ~49 giây.
- **Thời gian xử lý trung bình mỗi ảnh hóa đơn**: ~200 - 300 ms (chạy CPU).
- **CORS**: Đọc từ biến môi trường `CORS_ORIGINS` (mặc định `*` cho môi trường phát triển).
- **Xác suất (Confidence)**: Trung bình xác suất tối đa các bước CTC không phải blank (chỉ mang tính tham khảo).

## 5. Giới hạn đã biết & Lưu ý
- Model hiện tại là model CRNN cũ, có thể chưa tối ưu hoàn toàn cho một số ký tự tiếng Việt có dấu (`ồ/ủ/Ồ/Ủ`).
- Detector dựa trên xử lý hình ảnh (OpenCV projection/contours) có thể cắt bounding box chưa hoàn hảo ở các hóa đơn phức tạp; kết quả demo sẽ được thay thế bằng model mới khi train xong.
- **Lưu ý bản quyền**: Nhãn huấn luyện được sinh từ Google Cloud Vision (nhãn máy); dữ liệu ReceiptVQA tuân thủ giấy phép CC BY-NC-SA, tuyệt đối không dùng cho mục đích thương mại.
