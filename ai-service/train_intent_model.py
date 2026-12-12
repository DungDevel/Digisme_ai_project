import os
import csv
import re
import sys
import unicodedata
from pathlib import Path
import joblib
from sklearn.feature_extraction.text import TfidfVectorizer
from sklearn.linear_model import LogisticRegression
from sklearn.pipeline import make_pipeline

ROOT = Path(os.environ.get("COPILOT_TRAIN_ROOT", r"E:\DigiSME_gui\copilot_train"))
for arg in sys.argv:
    if arg.startswith("--root="):
        ROOT = Path(arg.split("=")[1])

WITH_HUMAN = "--with-human" in sys.argv or os.environ.get("COPILOT_WITH_HUMAN", "1") == "1"

PRE = r"^(ad ơi|ad oi|xem giúp|xem giup|cho hỏi|cho hoi|check giúp|check giup)\s+"
SUF = r"\s+(shop ơi|shop oi|nha|nhé|nhe|ạ|a)$"

def load(p):
    if p.exists():
        with open(p, encoding="utf-8-sig", newline="") as f:
            return list(csv.DictReader(f))
    return []

def no_mark(s):
    s = unicodedata.normalize("NFD", s.lower())
    return "".join(c for c in s if unicodedata.category(c) != "Mn").replace("đ", "d")

def core(s):
    s = unicodedata.normalize("NFC", s.lower().strip())
    for _ in range(3):
        s = re.sub(SUF, "", re.sub(PRE, "", s))
    return s

def main():
    raw_data = load(ROOT / "data_v4" / "train.csv") + load(ROOT / "data_v4" / "test.csv") + load(ROOT / "extra_cores.csv")

    seen = {}
    for r in raw_data:
        if "text" not in r or "label" not in r:
            continue
        text = core(r["text"])
        key = no_mark(text)
        if key not in seen or seen[key][0] == key:
            seen[key] = (text, r["label"])

    data = list(seen.values())

    if WITH_HUMAN:
        human = ROOT / "human" / "test_human.csv"
        if human.exists():
            data += [(unicodedata.normalize("NFC", r["text"].lower().strip()), r["label"]) for r in load(human)]

    data += [(no_mark(t), y) for t, y in data if no_mark(t) != t]

    print(f"Total training samples: {len(data)}")

    X_train = [t for t, _ in data]
    y_train = [l for _, l in data]

    pipeline = make_pipeline(
        TfidfVectorizer(analyzer="char_wb", ngram_range=(2, 5), sublinear_tf=True),
        LogisticRegression(max_iter=3000, C=5, class_weight="balanced")
    )
    pipeline.fit(X_train, y_train)

    vectorizer = pipeline.named_steps["tfidfvectorizer"]
    classifier = pipeline.named_steps["logisticregression"]
    labels = sorted(list(set(y_train)))

    model_payload = {
        "vectorizer": vectorizer,
        "classifier": classifier,
        "labels": labels,
        "version": "v2.3"
    }

    model_dir = Path("ai-service/models")
    model_dir.mkdir(parents=True, exist_ok=True)
    model_path = model_dir / "intent_tfidf.joblib"
    joblib.dump(model_payload, model_path)

    file_size = model_path.stat().st_size
    print(f"Model saved to {model_path}. Size: {file_size} bytes ({file_size / 1024:.2f} KB).")
    import sklearn
    print(f"scikit-learn version: {sklearn.__version__}")
    print(f"Labels: {labels}")

if __name__ == "__main__":
    main()
