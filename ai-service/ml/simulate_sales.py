"""Sinh du lieu ban hang mo phong cho A1-2 (seed co dinh, tai lap duoc).

Tac dong thoi tiet la ham lien tuc, KHONG phai he so bac thang cua A1-1.
Du lieu mo phong chi chung minh quy trinh chay duoc.
"""
import argparse
from pathlib import Path

import numpy as np
import pandas as pd

NAMES = [
    "Coca-Cola 330ml", "Pepsi 330ml", "Nước suối Lavie 500ml", "Nước mía 450ml", "Red Bull 250ml",
    "Sữa tươi Vinamilk 1L", "Sữa chua TH true", "Bánh Kinh Đô Socola", "Bánh quy Oreo", "Socola Nutella",
    "Nước mắm Nam Ngư 500ml", "Dầu ăn Neptune 1L", "Muối hạt 250g", "Đường cát 1kg", "Bánh tráng rế 300g",
    "Xà phòng Lifebuoy", "Nước rửa chén Sunlight", "Bao nilon 40x50", "Kem đánh răng P/S", "Chai nước 2L",
]
CATEGORY = {
    "Coca-Cola 330ml": "Nước giải khát", "Pepsi 330ml": "Nước giải khát",
    "Nước suối Lavie 500ml": "Nước giải khát", "Nước mía 450ml": "Nước giải khát",
    "Red Bull 250ml": "Nước giải khát", "Chai nước 2L": "Nước giải khát",
    "Sữa tươi Vinamilk 1L": "Sữa & Đồ uống dinh dưỡng", "Sữa chua TH true": "Sữa & Đồ uống dinh dưỡng",
    "Bánh Kinh Đô Socola": "Bánh kẹo", "Bánh quy Oreo": "Bánh kẹo", "Socola Nutella": "Gói bánh ăn sáng",
    "Nước mắm Nam Ngư 500ml": "Gia vị", "Dầu ăn Neptune 1L": "Gia vị", "Muối hạt 250g": "Gia vị",
    "Đường cát 1kg": "Thực phẩm khô", "Bánh tráng rế 300g": "Thực phẩm khô",
    "Xà phòng Lifebuoy": "Hóa mỹ phẩm", "Nước rửa chén Sunlight": "Hóa mỹ phẩm",
    "Bao nilon 40x50": "Hóa mỹ phẩm", "Kem đánh răng P/S": "Hóa mỹ phẩm",
}
# Nhu cau nen trung binh/ngay cua mot san pham
BASE = {
    "Nước giải khát": 6.0, "Sữa & Đồ uống dinh dưỡng": 4.0, "Bánh kẹo": 3.0, "Gói bánh ăn sáng": 2.5,
    "Gia vị": 2.0, "Thực phẩm khô": 2.5, "Hóa mỹ phẩm": 1.5,
}
# He so mu theo nhiet do (moi do C tren 31) va mua (moi 10 mm)
TEMP_BETA = {"Nước giải khát": 0.045, "Sữa & Đồ uống dinh dưỡng": 0.01, "Bánh kẹo": -0.005,
             "Gói bánh ăn sáng": 0.0, "Gia vị": 0.0, "Thực phẩm khô": -0.005, "Hóa mỹ phẩm": 0.0}
RAIN_BETA = {"Nước giải khát": -0.04, "Sữa & Đồ uống dinh dưỡng": 0.0, "Bánh kẹo": 0.01,
             "Gói bánh ăn sáng": 0.01, "Gia vị": 0.0, "Thực phẩm khô": 0.03, "Hóa mỹ phẩm": 0.0}
WEEKDAY = np.array([0.90, 0.90, 0.95, 1.00, 1.10, 1.25, 1.20])  # T2..CN
TET = ["2024-02-10", "2025-01-29", "2026-02-17"]


def make_weather(dates, rng):
    doy = dates.day_of_year.to_numpy()
    month = dates.month.to_numpy()
    tmax = 31.5 + 2.0 * np.sin(2 * np.pi * (doy - 60) / 365) + rng.normal(0, 1.2, len(dates))
    rainy = (month >= 5) & (month <= 10)
    wet = rng.random(len(dates)) < np.where(rainy, 0.6, 0.1)
    rain = np.where(wet, rng.exponential(12.0, len(dates)), 0.0).clip(0, 80)
    tmax = tmax - 0.05 * rain
    tmin = tmax - rng.uniform(5, 8, len(dates))
    gust = 15 + rng.exponential(8.0, len(dates)) + 0.15 * rain
    return pd.DataFrame({"date": dates, "tmax": tmax.round(1), "tmin": tmin.round(1),
                         "precip": rain.round(1), "gust": gust.round(1)})


def tet_factor(dates):
    f = np.ones(len(dates))
    for t in pd.to_datetime(TET):
        delta = (dates - t).days.to_numpy()
        f = np.where((delta >= -7) & (delta < 0), f * 1.5, f)   # mua sam truoc Tet
        f = np.where((delta >= 0) & (delta <= 2), f * 0.2, f)   # nghi Tet
    return f

import sys
sys.stdout.reconfigure(encoding="utf-8")
def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--start", default="2024-01-01")
    ap.add_argument("--end", default="2026-11-30")
    ap.add_argument("--seed", type=int, default=20261204)
    ap.add_argument("--out", default="ai-service/ml/data/sales_sim.csv")
    a = ap.parse_args()

    rng = np.random.default_rng(a.seed)
    dates = pd.date_range(a.start, a.end, freq="D")
    w = make_weather(dates, rng)
    t = np.arange(len(dates)) / len(dates)
    day_f = WEEKDAY[dates.day_of_week.to_numpy()] * (1 + 0.15 * t) * tet_factor(dates)

    frames = []
    for i in range(1, 201):
        base = NAMES[(i - 1) % len(NAMES)]
        name = base if i <= len(NAMES) else f"{base} - SP{i}"
        cat = CATEGORY[base]
        scale = rng.lognormal(0, 0.4)
        lam = (BASE[cat] * scale * day_f
               * np.exp(TEMP_BETA[cat] * (w["tmax"].to_numpy() - 31))
               * np.exp(RAIN_BETA[cat] * w["precip"].to_numpy() / 10))
        df = w.copy()
        df["product_id"], df["name"], df["category"] = i, name, cat
        df["qty"] = rng.poisson(lam)
        frames.append(df)
    out = pd.concat(frames, ignore_index=True)
    Path(a.out).parent.mkdir(parents=True, exist_ok=True)
    out.to_csv(a.out, index=False, encoding="utf-8")

    print(f"Rows: {len(out)}  Days: {len(dates)}  Products: 200  Seed: {a.seed}")
    daily = out.groupby(["category", "date"]).agg(qty=("qty", "sum"), tmax=("tmax", "first"),
                                                    precip=("precip", "first")).reset_index()
    for cat, g in daily.groupby("category"):
        print(f"{cat:28s} mean/day={g.qty.mean():8.1f}  corr(tmax)={g.qty.corr(g.tmax):6.2f}  corr(mua)={g.qty.corr(g.precip):6.2f}")


if __name__ == "__main__":
    main()