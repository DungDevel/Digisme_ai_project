FROM python:3.11-slim

WORKDIR /app

RUN apt-get update && apt-get install -y --no-install-recommends \
    libgl1 \
    libglib2.0-0 \
    libgomp1 \
    && rm -rf /var/lib/apt/lists/*

RUN pip install --no-cache-dir torch torchvision --index-url https://download.pytorch.org/whl/cpu

COPY ocr/requirements.txt ./requirements.txt
RUN pip install --no-cache-dir -r requirements.txt

COPY ocr/ ./ocr/

EXPOSE 8000

ENV MODEL_DIR=/app/ocr/models
ENV OCR_MODE=real
ENV CORS_ORIGINS=*

CMD ["uvicorn", "ocr.app:app", "--host", "0.0.0.0", "--port", "8000"]
