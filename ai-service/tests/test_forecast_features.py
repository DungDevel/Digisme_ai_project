import datetime as dt

from app.routers.forecast import Day, build_features, tet_delta

D = dt.date(2026, 12, 4)
W = Day(date=D, tmax=33.0, tmin=26.0)


def feats(sales):
    return build_features(sales, D, 0, W)


def test_recent_two_days_not_used():
    f = feats({D - dt.timedelta(days=1): 100.0, D - dt.timedelta(days=2): 100.0})
    assert f["roll7"] == 0 and f["roll28"] == 0 and f["lag7"] == 0 and f["lag14"] == 0


def test_roll7_window_edges():
    assert feats({D - dt.timedelta(days=3): 7.0})["roll7"] == 1.0
    assert feats({D - dt.timedelta(days=9): 7.0})["roll7"] == 1.0
    assert feats({D - dt.timedelta(days=10): 7.0})["roll7"] == 0.0


def test_roll28_window_edges():
    assert feats({D - dt.timedelta(days=30): 28.0})["roll28"] == 1.0
    assert feats({D - dt.timedelta(days=31): 28.0})["roll28"] == 0.0


def test_lags_follow_target_day():
    f = feats({D - dt.timedelta(days=7): 5.0, D - dt.timedelta(days=14): 9.0})
    assert f["lag7"] == 5.0 and f["lag14"] == 9.0


def test_weekday_matches_pandas_convention():
    assert feats({})["dow"] == 4  # 2026-12-04 la thu Sau (Monday=0)


def test_tet_delta_nearest_and_clipped():
    assert tet_delta(dt.date(2026, 2, 10)) == -7
    assert tet_delta(dt.date(2026, 2, 17)) == 0
    assert tet_delta(dt.date(2026, 7, 1)) == 30