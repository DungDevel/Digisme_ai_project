"""Kiem tra dac trung luc suy luan (forecast.py) khop luc huan luyen (train_demand.py).
Chay tu thu muc goc: ai-service/.venv/Scripts/python.exe ai-service/ml/check_feature_parity.py"""
import datetime as dt
import os
import sys

os.environ.setdefault("INTERNAL_TOKEN", "parity-check")
sys.path[:0] = ["ai-service", "ai-service/ml"]

import pandas as pd
import train_demand as td
from app.routers import forecast as fc

fc.TET = [dt.date.fromisoformat(x) for x in td.TET]  # train khong co Tet 2027

raw = pd.read_csv(td.DATA, parse_dates=["date"])
cats = sorted(raw["category"].unique())
df = td.build(raw, cats)
hist = {pid: {r.date.date(): float(r.qty) for r in g.itertuples()} for pid, g in raw.groupby("product_id")}
sample = df.sample(3000, random_state=1)

bad = {n: 0 for n in td.FEATS}
mx = {n: 0.0 for n in td.FEATS}
for r in sample.itertuples():
    d = r.date.date()
    w = fc.Day(date=d, tmax=r.tmax, tmin=r.tmin, precip=r.precip, gust=r.gust)
    f = fc.build_features(hist[r.product_id], d, r.cat, w)
    for n in td.FEATS:
        diff = abs(f[n] - getattr(r, n))
        mx[n] = max(mx[n], diff)
        if diff > 1e-6:
            bad[n] += 1

print(f"{'feature':12s}{'lech':>8s}{'max_diff':>14s}")
for n in td.FEATS:
    print(f"{n:12s}{bad[n]:8d}{mx[n]:14.6f}")
print("PARITY:", "DAT" if sum(bad.values()) == 0 else "LECH")