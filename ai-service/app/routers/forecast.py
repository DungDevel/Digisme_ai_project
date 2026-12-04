"""A1-2: du bao nhu cau 1-3 ngay bang LightGBM. Mo hinh doc tu MODEL_DIR (mac dinh /models).

Dac trung phai khop train_demand.py: roll7/roll28 lui H=3 ngay, lag7/lag14 tinh theo ngay muc tieu.
Ngay khong co doanh so duoc coi la 0.
"""
import datetime as dt
import json
import os
from functools import lru_cache
from pathlib import Path

import lightgbm as lgb
import numpy as np
from fastapi import APIRouter, Depends, HTTPException
from pydantic import BaseModel, Field

from app.routers.health import verify_internal

router = APIRouter()

H = 3
TET = [dt.date(2024, 2, 10), dt.date(2025, 1, 29), dt.date(2026, 2, 17), dt.date(2027, 2, 6)]


class Day(BaseModel):
    date: dt.date
    tmax: float
    tmin: float
    precip: float = 0.0
    gust: float = 0.0


class Sale(BaseModel):
    date: dt.date
    qty: float


class ProductHistory(BaseModel):
    productId: int
    category: str
    sales: list[Sale] = []


class DemandRequest(BaseModel):
    days: list[Day] = Field(min_length=1, max_length=H)
    products: list[ProductHistory] = Field(max_length=2000)


def tet_delta(d: dt.date) -> int:
    best = min(((d - t).days for t in TET), key=abs)
    return max(-30, min(30, best))


def build_features(sales: dict, d: dt.date, cat_idx: int, w: Day) -> dict:
    def q(k: int) -> float:
        return sales.get(d - dt.timedelta(days=k), 0.0)

    return {
        "cat": cat_idx,
        "dow": d.weekday(),
        "month": d.month,
        "doy": d.timetuple().tm_yday,
        "tet_delta": tet_delta(d),
        "tmax": w.tmax, "tmin": w.tmin, "precip": w.precip, "gust": w.gust,
        "lag7": q(7),
        "lag14": q(14),
        "roll7": sum(q(k) for k in range(H, H + 7)) / 7,
        "roll28": sum(q(k) for k in range(H, H + 28)) / 28,
    }


@lru_cache(maxsize=2)
def _load(model_path: str, mtime: float):
    meta_path = Path(model_path).with_name("a1_2_meta.json")
    meta = json.loads(meta_path.read_text(encoding="utf-8"))
    return lgb.Booster(model_file=model_path), meta


def load_model():
    path = Path(os.getenv("MODEL_DIR", "/models")) / "a1_2_lgbm.txt"
    meta_path = path.with_name("a1_2_meta.json")
    if not path.exists() or not meta_path.exists():
        raise HTTPException(503, "Chua co mo hinh A1-2")
    try:
        meta = json.loads(meta_path.read_text(encoding="utf-8"))
    except (OSError, ValueError):
        raise HTTPException(503, "Metadata mo hinh A1-2 khong doc duoc")
    if not meta.get("model_beats_baselines"):
        raise HTTPException(503, "Mo hinh A1-2 khong thang baseline, khong duoc dung")
    try:
        booster, meta = _load(str(path), path.stat().st_mtime)
    except Exception:
        raise HTTPException(503, "Khong nap duoc mo hinh A1-2")
    return booster, meta


@router.post("/demand")
def forecast_demand(req: DemandRequest, _=Depends(verify_internal)):
    booster, meta = load_model()
    feats, cats = meta["features"], meta["categories"]
    ds = [x.date for x in req.days]
    if any((b - a).days != 1 for a, b in zip(ds, ds[1:])):
        raise HTTPException(422, "days phai la cac ngay lien tiep, tang dan")

    rows, owners, skipped = [], [], []
    for p in req.products:
        if p.category not in cats:
            skipped.append(p.productId)
            continue
        sales: dict = {}
        for s in p.sales:
            sales[s.date] = sales.get(s.date, 0.0) + s.qty
        for w in req.days:
            f = build_features(sales, w.date, cats.index(p.category), w)
            try:
                rows.append([f[n] for n in feats])
            except KeyError:
                raise HTTPException(503, "Mo hinh dung dac trung ma dich vu chua ho tro")
            owners.append((p.productId, w.date))

    result: dict = {}
    if rows:
        pred = booster.predict(np.array(rows, dtype=float))
        for (pid, d), y in zip(owners, pred):
            result.setdefault(pid, []).append({"date": d.isoformat(), "qty": round(float(y), 2)})
    return {
        "source": "lightgbm-a1-2",
        "horizonDays": len(req.days),
        "skippedProductIds": skipped,
        "note": "Mo hinh huan luyen tren du lieu mo phong",
        "forecasts": [{"productId": pid, "daily": v, "total": round(sum(x["qty"] for x in v), 2)}
                      for pid, v in result.items()],
    }