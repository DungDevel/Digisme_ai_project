import os
os.environ.setdefault("INTERNAL_TOKEN", "test-token")

from unittest.mock import patch
import pytest
from fastapi.testclient import TestClient
from app.main import app
from app.config import settings

client = TestClient(app)


def test_health_no_token():
    with patch("app.routers.health.psycopg.connect") as mock_connect:
        response = client.get("/health")
        assert response.status_code == 200
        data = response.json()
        assert data["service"] == "ai-service"
        assert data["database"] is True


def test_jobs_ping_unauthorized():
    response = client.post(
        "/api/v1/ai/jobs/ping",
        headers={"Authorization": "Bearer wrong-token"}
    )
    assert response.status_code == 401


def test_jobs_ping_authorized():
    token = settings.internal_token
    response = client.post(
        "/api/v1/ai/jobs/ping",
        headers={"Authorization": f"Bearer {token}"}
    )
    assert response.status_code == 200
    assert response.json() == {"pong": True}


def test_invoices_extract_no_llm_no_mock():
    settings.ai_mock_enabled = False
    settings.llm_api_key = ""
    response = client.post(
        "/api/v1/ai/invoices/extract",
        files={"file": ("invoice.jpg", b"fake-image-content-long-enough", "image/jpeg")}
    )
    assert response.status_code == 503
    assert "LLM chua duoc cau hinh" in response.json().get("detail", "")


def test_invoices_extract_mock_enabled():
    settings.ai_mock_enabled = True
    settings.llm_api_key = ""
    response = client.post(
        "/api/v1/ai/invoices/extract",
        files={"file": ("invoice.jpg", b"fake-image-content-long-enough", "image/jpeg")}
    )
    assert response.status_code == 200
    data = response.json()
    assert data["engine"] == "mock"
    assert "items" in data
    settings.ai_mock_enabled = False


def test_copilot_ask_no_llm_no_mock():
    settings.ai_mock_enabled = False
    settings.llm_api_key = ""
    response = client.post(
        "/api/v1/ai/copilot/ask",
        json={"question": "Doanh thu hôm nay bao nhiêu?"}
    )
    assert response.status_code == 503
    assert "LLM chua duoc cau hinh" in response.json().get("detail", "")


def test_copilot_ask_mock_enabled():
    settings.ai_mock_enabled = True
    settings.llm_api_key = ""
    response = client.post(
        "/api/v1/ai/copilot/ask",
        json={"question": "Doanh thu hôm nay bao nhiêu?"}
    )
    assert response.status_code == 200
    data = response.json()
    assert data["engine"] == "mock"
    assert "answer" in data
    settings.ai_mock_enabled = False
