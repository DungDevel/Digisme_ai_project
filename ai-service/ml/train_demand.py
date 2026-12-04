"""A1-2: huan luyen LightGBM du bao nhu cau, so voi baseline. Chay: python ai-service/ml/train_demand.py"""
import json
from pathlib import Path

import lightgbm as lgb
import numpy as np
import pandas as pd

H = 3  # chan troi du bao (ngay); moi dac trung doanh so lui it nhat H ngay
TET = ["2024-02-10", "2025-01-29", "2026-02-17"]
VAL_START, TEST_START = "2026-06-01", "2026-09-01"
DATA = "ai-service/ml/data/sales_sim.csv"
OUT = Path("ai-service/ml/models")
FEATS = ["cat", "dow", "month", "doy", "tet_delta", "tmax", "tmin", "precip", "gust",
         "lag7", "lag14", "roll7", "roll28"]
import sys
NO_WEATHER = "--no-weather" in sys.argv
if NO_WEATHER:
    FEATS = [f for f in FEATS if f not in ("tmax", "tmin", "precip", "gust")]


def tet_delta(dates):
    d = np.stack([(dates - t).dt.days.to_numpy() for t in pd.to_datetime(TET)])
    idx = np.abs(d).argmin(axis=0)
    return np.clip(d[idx, np.arange(d.shape[1])], -30, 30)


def build(df, cats):
    df = df.sort_values(["product_id", "date"]).reset_index(drop=True)
    pid = df["product_id"]
    g = df.groupby("product_id")["qty"]
    for k in (7, 14, 21, 28):
        df[f"lag{k}"] = g.shift(k)
    sh = g.shift(H)
    df["roll7"] = sh.groupby(pid).transform(lambda s: s.rolling(7, min_periods=7).mean())
    df["roll28"] = sh.groupby(pid).transform(lambda s: s.rolling(28, min_periods=28).mean())
    df["dow"] = df["date"].dt.day_of_week
    df["month"] = df["date"].dt.month
    df["doy"] = df["date"].dt.day_of_year
    df["tet_delta"] = tet_delta(df["date"])
    df["cat"] = pd.Categorical(df["category"], categories=cats).codes
    df["b_dow"] = df[["lag7", "lag14", "lag21", "lag28"]].mean(axis=1)
    return df.dropna(subset=FEATS + ["b_dow"]).reset_index(drop=True)


def rule_baseline(d):
    """Xap xi luat A1-1 (chi Hot va Rain cua 2 danh muc, he so tu appsettings da thay)."""
    f = np.ones(len(d))
    nuoc, kho = d["category"] == "Nước giải khát", d["category"] == "Thực phẩm khô"
    hot, rain = d["tmax"] >= 35, d["precip"] >= 10
    f = np.where(nuoc & hot, f * 1.30, f)
    f = np.where(nuoc & rain, f * 0.90, f)
    f = np.where(kho & rain, f * 1.10, f)
    return d["roll28"].to_numpy() * f


def wape(y, p):
    return float(np.abs(y - p).sum() / y.sum())


def evaluate(te, preds):
    base = te[["product_id", "date", "category", "qty"]].copy()
    base["blk"] = (base["date"] - base["date"].min()).dt.days // 3
    res = {}
    for name, p in preds.items():
        d = base.assign(p=p)
        agg = d.groupby(["category", "product_id", "blk"])[["qty", "p"]].sum().reset_index()
        r = {"mae_day": float(np.abs(d.qty - d.p).mean()), "wape_day": wape(d.qty, d.p),
             "wape_3day": wape(agg.qty, agg.p)}
        for c in ("Nước giải khát", "Thực phẩm khô"):
            a = agg[agg.category == c]
            r[f"wape_3day[{c}]"] = wape(a.qty, a.p)
        res[name] = r
    return res


def main():
    raw = pd.read_csv(DATA, parse_dates=["date"])
    cats = sorted(raw["category"].unique())
    df = build(raw, cats)
    tr = df[df.date < VAL_START]
    va = df[(df.date >= VAL_START) & (df.date < TEST_START)]
    te = df[df.date >= TEST_START]
    print(f"train={len(tr)} val={len(va)} test={len(te)} (test tu {TEST_START})")

    params = dict(objective="poisson", learning_rate=0.05, num_leaves=63, min_data_in_leaf=100,
                  feature_fraction=0.9, bagging_fraction=0.8, bagging_freq=1, seed=42, verbose=-1)
    dtr = lgb.Dataset(tr[FEATS], tr["qty"], categorical_feature=["cat"])
    dva = lgb.Dataset(va[FEATS], va["qty"], categorical_feature=["cat"], reference=dtr)
    model = lgb.train(params, dtr, num_boost_round=3000, valid_sets=[dva],
                      callbacks=[lgb.early_stopping(100, verbose=False)])
    print(f"best_iteration={model.best_iteration}")

    preds = {
        "lightgbm": model.predict(te[FEATS], num_iteration=model.best_iteration),
        "baseline_mean28": te["roll28"].to_numpy(),
        "baseline_same_weekday": te["b_dow"].to_numpy(),
        "baseline_rule_A1-1": rule_baseline(te),
    }
    res = evaluate(te, preds)
    cols = ["mae_day", "wape_day", "wape_3day", "wape_3day[Nước giải khát]", "wape_3day[Thực phẩm khô]"]
    print(f"{'model':24s}" + "".join(f"{c[:22]:>24s}" for c in cols))
    for n, r in res.items():
        print(f"{n:24s}" + "".join(f"{r[c]:24.4f}" for c in cols))

    best_base = min(v["wape_3day"] for k, v in res.items() if k != "lightgbm")
    win = res["lightgbm"]["wape_3day"] < best_base
    print(f"VERDICT: lightgbm {'THANG' if win else 'KHONG THANG'} baseline tot nhat tren wape_3day "
          f"({res['lightgbm']['wape_3day']:.4f} vs {best_base:.4f})")

    imp = sorted(zip(FEATS, model.feature_importance("gain")), key=lambda x: -x[1])
    print("importance (gain):", ", ".join(f"{n}={v / sum(x[1] for x in imp):.2%}" for n, v in imp[:8]))

    if NO_WEATHER:
        print("(ablation --no-weather: khong luu mo hinh)")
        return
    OUT.mkdir(parents=True, exist_ok=True)
    model.save_model(str(OUT / "a1_2_lgbm.txt"), num_iteration=model.best_iteration)
    (OUT / "a1_2_meta.json").write_text(json.dumps(
        {"features": FEATS, "categories": cats, "horizon_days": H, "test_start": TEST_START,
         "metrics": res, "model_beats_baselines": bool(win),
         "note": "Du lieu mo phong; ket qua chi chung minh quy trinh."},
        ensure_ascii=False, indent=2), encoding="utf-8")
    print("Da luu mo hinh va metadata vao", OUT)


if __name__ == "__main__":
    main()