import csv
import unicodedata
from pathlib import Path
import joblib
from sklearn.metrics import accuracy_score, f1_score

def main():
    model_path = Path("ai-service/models/intent_tfidf.joblib")
    blind_path = Path("E:/DigiSME_gui/copilot_train/human/blind.csv")

    if not model_path.exists() or not blind_path.exists():
        print("Model or blind.csv not found.")
        return

    model = joblib.load(model_path)
    vectorizer = model["vectorizer"]
    clf = model["classifier"]

    rows = []
    with open(blind_path, encoding="utf-8-sig", newline="") as f:
        rows = list(csv.DictReader(f))

    texts = [unicodedata.normalize("NFC", r["text"].lower().strip()) for r in rows]
    truth = [r["label"] for r in rows]

    X = vectorizer.transform(texts)
    prob = clf.predict_proba(X)
    pred = [clf.classes_[i] for i in prob.argmax(1)]
    conf = prob.max(1)

    t = 0.4
    p = [y if c >= t else "out_of_scope" for y, c in zip(pred, conf)]
    oos = [b for a, b in zip(truth, p) if a == "out_of_scope"]
    biz = [(a, b) for a, b in zip(truth, p) if a != "out_of_scope"]

    print(f"Accuracy: {accuracy_score(truth, p):.4f}")
    print(f"Macro-F1: {f1_score(truth, p, average='macro'):.4f}")
    print(f"Correct refusals: {sum(b == 'out_of_scope' for b in oos)}/{len(oos)}")
    print(f"False refusals: {sum(b == 'out_of_scope' for _, b in biz)}/{len(biz)}")

if __name__ == "__main__":
    main()
