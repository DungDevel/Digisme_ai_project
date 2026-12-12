import os
os.environ["INTERNAL_TOKEN"] = "test-token"
import datetime as dt
import json
from pathlib import Path

import pytest
from fastapi.testclient import TestClient

from app.main import app

client = TestClient(app)
AUTH = {"Authorization": "Bearer test-token"}
MODELS = Path(__file__).resolve().parents[1] / "ml" / "models"


def body(dates):
    return {
        "days": [{"date": d, "tmax": 33.0, "tmin": 26.0, "precip": 0.0, "gust": 15.0} for d in dates],
        "products": [{"productId": 5, "category": "Nước giải khát",
                      "sales": [{"date": "2026-11-20", "qty": 6}, {"date": "2026-11-25", "qty": 8}]}],
    }


def test_wrong_token_is_401():
    r = client.post("/api/v1/ai/forecast/demand", json=body(["2026-12-05"]),
                    headers={"Authorization": "Bearer sai"})
    assert r.status_code == 401


def test_missing_header_is_rejected():
    r = client.post("/api/v1/ai/forecast/demand", json=body(["2026-12-05"]))
    assert r.status_code in (401, 403)


def test_missing_model_is_503(monkeypatch, tmp_path):
    monkeypatch.setenv("MODEL_DIR", str(tmp_path))
    r = client.post("/api/v1/ai/forecast/demand", json=body(["2026-12-05"]), headers=AUTH)
    assert r.status_code == 503


def test_model_not_beating_baseline_is_503(monkeypatch, tmp_path):
    (tmp_path / "a1_2_lgbm.txt").write_text("x")
    (tmp_path / "a1_2_meta.json").write_text(json.dumps({"model_beats_baselines": False}))
    monkeypatch.setenv("MODEL_DIR", str(tmp_path))
    r = client.post("/api/v1/ai/forecast/demand", json=body(["2026-12-05"]), headers=AUTH)
    assert r.status_code == 503


def test_non_consecutive_days_is_422_or_503(monkeypatch):
    # Neu thieu mo hinh thi 503 den truoc; chi khang dinh khi co mo hinh that
    if not (MODELS / "a1_2_lgbm.txt").exists():
        pytest.skip("Chua huan luyen mo hinh (ai-service/ml/models bi gitignore)")
    monkeypatch.setenv("MODEL_DIR", str(MODELS))
    r = client.post("/api/v1/ai/forecast/demand", json=body(["2026-12-05", "2026-12-07"]), headers=AUTH)
    assert r.status_code == 422


def test_more_than_3_days_is_422():
    r = client.post("/api/v1/ai/forecast/demand",
                    json=body(["2026-12-05", "2026-12-06", "2026-12-07", "2026-12-08"]), headers=AUTH)
    assert r.status_code == 422


def test_forecast_200_with_real_model(monkeypatch):
    if not (MODELS / "a1_2_lgbm.txt").exists():
        pytest.skip("Chua huan luyen mo hinh (ai-service/ml/models bi gitignore)")
    monkeypatch.setenv("MODEL_DIR", str(MODELS))
    r = client.post("/api/v1/ai/forecast/demand", json=body(["2026-12-05", "2026-12-06"]), headers=AUTH)
    assert r.status_code == 200
    j = r.json()
    assert j["source"] == "lightgbm-a1-2" and j["horizonDays"] == 2
    f = j["forecasts"][0]
    assert f["productId"] == 5 and len(f["daily"]) == 2
    assert all(x["qty"] >= 0 for x in f["daily"])
    assert abs(f["total"] - sum(x["qty"] for x in f["daily"])) < 0.05

def test_corrupt_model_file_is_503(monkeypatch, tmp_path):
    (tmp_path / "a1_2_lgbm.txt").write_text("x")
    (tmp_path / "a1_2_meta.json").write_text(json.dumps({"model_beats_baselines": True, "features": [], "categories": []}))
    monkeypatch.setenv("MODEL_DIR", str(tmp_path))
    r = client.post("/api/v1/ai/forecast/demand", json=body(["2026-12-05"]), headers=AUTH)
    assert r.status_code == 503
