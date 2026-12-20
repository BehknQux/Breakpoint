"""Dünya bazında model seçimi ve test değerlendirmesi."""

import argparse
import json
from pathlib import Path

import numpy as np
import pandas as pd
from sklearn.base import clone
from sklearn.ensemble import HistGradientBoostingClassifier, RandomForestClassifier
from sklearn.impute import SimpleImputer
from sklearn.inspection import permutation_importance
from sklearn.linear_model import LogisticRegression
from sklearn.metrics import (
    average_precision_score, confusion_matrix, precision_recall_curve, roc_auc_score, roc_curve,
)
from sklearn.model_selection import ParameterGrid
from sklearn.pipeline import make_pipeline
from sklearn.preprocessing import StandardScaler

TARGET = "will_churn_7d"
DAY_KEY = ["world_id", "player_id", "sim_day"]
ABSENCE = "days_since_last_login"
RULE = "rule_3d_absent"
SPLITS = ("train", "val", "test")
FORBIDDEN = {
    "skill", "motivation", "patience", "focus", "competitiveness", "life_busy",
    "normal_daily_matches", "churned", "churned_day",
}
FEATURE_LABELS = {
    "matches_played": "Günlük maç sayısı",
    "results": "Sonucu bilinen günlük maç sayısı",
    "wins": "Günlük galibiyet sayısı",
    "blowouts": "Günlük ezilerek yenilgi sayısı",
    "kills": "Günlük öldürme sayısı",
    "deaths": "Günlük ölüm sayısı",
    "shots_fired": "Günlük atış sayısı",
    "shots_hit": "Günlük isabet sayısı",
    "damage_dealt": "Günlük verilen hasar",
    "cores_deposited": "Günlük teslim edilen çekirdek sayısı",
    "sessions_count": "Günlük oturum sayısı",
    "early_exits_count": "Günlük erken çıkış sayısı",
    "world_event_active": "Aktif dünya olayı",
    "world_event_severity": "Dünya olayının şiddeti",
    "logged_in": "Günlük giriş durumu",
    "player_age_days": "Katılımdan bu yana geçen gün",
    ABSENCE: "Son girişten bu yana geçen gün",
    "matches_last_3d": "Son 3 gündeki maç sayısı",
    "matches_last_7d": "Son 7 gündeki maç sayısı",
    "matches_last_14d": "Son 14 gündeki maç sayısı",
    "avg_matches_7d": "Son 7 gündeki günlük maç ortalaması",
    "avg_matches_14d": "Son 14 gündeki günlük maç ortalaması",
    "login_days_7d": "Son 7 gündeki giriş günü sayısı",
    "login_days_14d": "Son 14 gündeki giriş günü sayısı",
    "baseline_matches_7d": "İlk haftadaki maç sayısı",
    "baseline_avg_daily": "İlk haftadaki günlük maç ortalaması",
    "win_rate_7d": "Son 7 gündeki galibiyet oranı",
    "kd_7d": "Son 7 gündeki öldürme/ölüm oranı",
    "accuracy_7d": "Son 7 gündeki isabet oranı",
    "damage_per_match_7d": "Son 7 günde maç başına hasar",
    "cores_per_match_7d": "Son 7 günde maç başına çekirdek",
    "blowout_rate_7d": "Son 7 gündeki ezilerek yenilgi oranı",
    "early_exit_rate_7d": "Son 7 gündeki erken çıkış oranı",
    "kd_ratio_vs_base": "İlk haftaya göre öldürme/ölüm oranı",
    "accuracy_ratio_vs_base": "İlk haftaya göre isabet oranı",
    "damage_ratio_vs_base": "İlk haftaya göre maç başına hasar",
    "cores_ratio_vs_base": "İlk haftaya göre maç başına çekirdek",
    "losing_streak_recent": "Yakın dönemdeki yenilgi serisi",
    "world_events_7d": "Son 7 gündeki dünya olayı günü sayısı",
    "activity_ratio_7d_vs_base": "İlk haftaya göre 7 günlük maç hacmi",
    "activity_ratio_14d_vs_base": "İlk haftaya göre 14 günlük maç hacmi",
    "activity_trend_7d_vs_14d": "7 günlük maç hacminin 14 güne oranı",
}
RISK_DIRECTIONS = {
    ABSENCE: 1, "activity_ratio_7d_vs_base": -1, "activity_ratio_14d_vs_base": -1,
    "activity_trend_7d_vs_14d": -1, "matches_last_7d": -1, "matches_played": -1,
    "login_days_7d": -1, "win_rate_7d": -1, "accuracy_ratio_vs_base": -1,
    "kd_ratio_vs_base": -1, "accuracy_7d": -1, "kd_7d": -1,
    "damage_ratio_vs_base": -1, "cores_ratio_vs_base": -1, "early_exit_rate_7d": 1,
    "losing_streak_recent": 1, "blowout_rate_7d": 1, "world_events_7d": 1,
    "world_event_severity": 1,
}


def split_worlds(data):
    leaked = FORBIDDEN.intersection(data.columns)
    if leaked:
        raise ValueError(f"Gizli sütun sızıntısı: {sorted(leaked)}")
    assert data["world_id"].notna().all(), "Dünya kimliği eksik."
    assert data["world_split"].isin(SPLITS).all(), "Geçersiz dünya ayrımı."
    worlds = {split: sorted(data.loc[data["world_split"] == split, "world_id"].unique())
              for split in SPLITS}
    assert sum(map(len, worlds.values())) == data["world_id"].nunique(), (
        "Dünya sızıntısı: eğitim, doğrulama ve test dünyaları ayrık olmalı."
    )
    if not worlds["val"]:
        if len(worlds["train"]) < 2:
            raise ValueError("Doğrulama boşken en az iki eğitim dünyası gerekli.")
        # Uygunsa iki sınıfı da eğitimde bırakan ilk dünyayı seç.
        training = data[data["world_split"] == "train"]
        holdout = next((world for world in worlds["train"]
                        if training.loc[training["world_id"] != world, TARGET].nunique() == 2),
                       worlds["train"][0])
        worlds["train"].remove(holdout)
        worlds["val"].append(holdout)
    if not all(worlds.values()):
        raise ValueError("Eğitim, doğrulama ve test için en az birer dünya gerekli.")
    partitions = {split: data[data["world_id"].isin(ids)].reset_index(drop=True)
                  for split, ids in worlds.items()}
    return partitions, worlds


def model_grids():
    return {
        "logistic_regression": (
            make_pipeline(SimpleImputer(strategy="median", keep_empty_features=True),
                          StandardScaler(),
                          LogisticRegression(class_weight="balanced", max_iter=1000, random_state=42)),
            {"logisticregression__C": [0.05, 0.2, 1.0, 5.0]},
        ),
        "random_forest": (
            make_pipeline(SimpleImputer(strategy="median", keep_empty_features=True),
                          RandomForestClassifier(class_weight="balanced_subsample", n_estimators=300,
                                                 random_state=42, n_jobs=-1)),
            {"randomforestclassifier__max_depth": [6, 10, None],
             "randomforestclassifier__min_samples_leaf": [5, 15]},
        ),
        "gradient_boosting": (
            make_pipeline(SimpleImputer(strategy="median", keep_empty_features=True),
                          HistGradientBoostingClassifier(class_weight="balanced", max_iter=300,
                                                         random_state=42)),
            {"histgradientboostingclassifier__max_depth": [4, 6],
             "histgradientboostingclassifier__learning_rate": [0.03, 0.08],
             "histgradientboostingclassifier__min_samples_leaf": [15, 30]},
        ),
    }


def best_threshold(y, scores):
    precision, recall, thresholds = precision_recall_curve(y, scores)
    precision, recall = precision[:-1], recall[:-1]
    total = precision + recall
    f1 = np.divide(2 * precision * recall, total, out=np.zeros_like(total), where=total > 0)
    return float(thresholds[np.flatnonzero(f1 == f1.max())[-1]])


def sampled_points(x, y):
    indices = np.linspace(0, len(x) - 1, min(len(x), 80), dtype=int)
    return np.column_stack((x[indices], y[indices])).tolist()


def average_precision(y, scores):
    return float(average_precision_score(y, scores)) if y.any() else 0.0


def evaluate(y, scores, threshold):
    alerts = scores >= threshold
    tn, fp, fn, tp = map(int, confusion_matrix(y, alerts, labels=[0, 1]).ravel())
    pr_curve = []
    if y.any():
        precision, recall, _ = precision_recall_curve(y, scores)
        pr_curve = sampled_points(recall, precision)
    roc_curve_points = []
    roc_auc = None
    if y.nunique() == 2:
        fpr, tpr, _ = roc_curve(y, scores)
        roc_curve_points = sampled_points(fpr, tpr)
        roc_auc = float(roc_auc_score(y, scores))
    return {
        "recall": tp / (tp + fn) if tp + fn else 0.0,
        "precision": tp / (tp + fp) if tp + fp else 0.0,
        "f1": 2 * tp / (2 * tp + fp + fn) if tp + fp + fn else 0.0,
        "roc_auc": roc_auc, "pr_auc": average_precision(y, scores),
        "alert_rate": float(alerts.mean()), "threshold": threshold,
        "tp": tp, "fp": fp, "tn": tn, "fn": fn,
        "pr_curve": pr_curve, "roc_curve": roc_curve_points,
    }


def risk_reasons(row, medians, deviations):
    signals = []
    for feature, direction in RISK_DIRECTIONS.items():
        if feature not in medians or pd.isna(row[feature]) or pd.isna(medians[feature]):
            continue
        value, median = row[feature], medians[feature]
        std = deviations[feature]
        offset = (value - median) / std if std > 0 else 0.0
        relation = "altında" if value < median else "üstünde" if value > median else "düzeyinde"
        signals.append((offset * direction,
                        f"{FEATURE_LABELS[feature]} eğitim medyanının {relation}. "
                        f"Oyuncu değeri {value:.2f}, medyan {median:.2f}, sapma {offset:+.2f} SS."))
    signals.sort(key=lambda item: item[0], reverse=True)
    reasons = [sentence for _, sentence in signals[:3]]
    if len(reasons) < 3:
        reasons.append("Karşılaştırılabilir eğitim ve oyuncu verisi bazı sinyallerde eksik.")
    return reasons


def train_eval(parquet_dir, out_dir):
    data = pd.read_parquet(Path(parquet_dir) / "labeled_dataset")
    partitions, worlds = split_worlds(data)
    features = [column for column in FEATURE_LABELS if column in data
                and pd.api.types.is_numeric_dtype(data[column])]
    if ABSENCE not in features:
        raise ValueError(f"Sayısal {ABSENCE} sütunu gerekli.")
    x = {split: frame[features].astype(float) for split, frame in partitions.items()}
    if not data[TARGET].isin([0, 1]).all():
        raise ValueError("Hedef sütunu yalnızca 0 ve 1 içermeli.")
    y = {split: frame[TARGET].astype(int) for split, frame in partitions.items()}
    if y["train"].nunique() != 2:
        raise ValueError("Eğitim verisinde iki hedef sınıfı da gerekli.")

    predictions = partitions["test"][[*DAY_KEY, TARGET, ABSENCE]].copy()
    models, fitted = {}, {}

    def record(name, scores, threshold, params):
        models[name] = {split: evaluate(y[split], scores[split], threshold)
                        for split in ("val", "test")}
        models[name]["parameters"] = params
        suffix = "score" if name == RULE else "probability"
        predictions[f"{name}_{suffix}"] = scores["test"]
        predictions[f"{name}_prediction"] = (scores["test"] >= threshold).astype(int)

    rule_scores = {split: x[split][ABSENCE].fillna(0).to_numpy() for split in ("val", "test")}
    record(RULE, rule_scores, 3, {})
    for name, (pipeline, grid) in model_grids().items():
        top_ap = -1
        for params in ParameterGrid(grid):
            candidate = clone(pipeline).set_params(**params).fit(x["train"], y["train"])
            scores = candidate.predict_proba(x["val"])[:, 1]
            ap = average_precision(y["val"], scores)
            if ap > top_ap:
                top_ap, model, val_scores, selected_params = ap, candidate, scores, params
        fitted[name] = model
        threshold = (best_threshold(y["val"], val_scores) if y["val"].any()
                     else float(np.nextafter(1.0, np.inf)))
        record(name, {"val": val_scores, "test": model.predict_proba(x["test"])[:, 1]},
               threshold, {key.split("__")[1]: value for key, value in selected_params.items()})

    best = max(fitted, key=lambda name: (models[name]["val"]["pr_auc"], models[name]["val"]["f1"]))
    importance = permutation_importance(fitted[best], x["val"], y["val"],
                                        scoring="average_precision", n_repeats=5, random_state=42)
    importances = [{"feature": feature, "mean": float(mean), "std": float(std)}
                   for feature, mean, std in zip(features, importance.importances_mean,
                                                  importance.importances_std)]
    importances.sort(key=lambda item: item["mean"], reverse=True)
    logistic = fitted["logistic_regression"].named_steps["logisticregression"]
    coefficients = dict(zip(features, logistic.coef_[0].tolist()))

    score_column = f"{best}_probability"
    top_rows = (predictions.sort_values([score_column, "sim_day", "world_id", "player_id"],
                                        ascending=[False, False, True, True])
                .drop_duplicates(DAY_KEY[:2]).head(15))
    medians, deviations = x["train"].median(), x["train"].std(ddof=0)
    top_players = []
    for row in top_rows.itertuples():
        top_players.append({
            "world_id": row.world_id, "player_id": row.player_id, "sim_day": int(row.sim_day),
            "risk": float(predictions.at[row.Index, score_column]),
            "reasons": risk_reasons(x["test"].loc[row.Index], medians, deviations),
        })
    results = {
        "best_model": best, "features": features, "world_splits": worlds, "models": models,
        "permutation_importance": importances, "logistic_coefficients": coefficients,
        "top_risk_players": top_players,
    }
    output = Path(out_dir)
    output.mkdir(parents=True, exist_ok=True)
    (output / "model_results.json").write_text(
        json.dumps(results, ensure_ascii=False, indent=2, allow_nan=False), encoding="utf-8")
    predictions.to_parquet(output / "test_predictions.parquet", index=False)
    return results


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--parquet-dir", type=Path, default=Path("data/parquet"))
    parser.add_argument("--out-dir", type=Path, default=Path("reports"))
    args = parser.parse_args(argv)
    train_eval(args.parquet_dir, args.out_dir)


if __name__ == "__main__":
    main()
