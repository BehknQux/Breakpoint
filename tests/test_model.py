"""Sentetik dünyalarla model ve sunumun uçtan uca denetimi."""

import json

import pandas as pd
import pytest

from model import report, train_eval


def write_fixture(root):
    parquet = root / "parquet"
    parquet.mkdir()
    worlds = root / "worlds"
    labeled, daily = [], []
    for index, split in enumerate(("train", "train", "val", "test")):
        world = f"world_{index}"
        directory = worlds / world
        directory.mkdir(parents=True)
        records = []
        for number in range(12):
            player = f"player_{number:02}"
            churn_day = 21 if number < 4 else None
            last_login = 1
            records.append({
                "record_type": "profile", "world_id": world, "player_id": player, "joined_day": 1,
                "normal_daily_matches": 4, "skill": .5, "goal": "objective", "method": "balanced",
                "patience": .2 if number == 0 else .7, "focus": .5, "competitiveness": .5,
            })
            match_history = []
            for day in range(1, 31):
                busy = number == 4 and 14 <= day <= 17
                declining = churn_day is not None and day >= 14
                matches = 4
                if churn_day is not None and 8 <= day <= 13:
                    matches = 2
                if declining or busy:
                    matches = int(declining and day == 14)
                if matches:
                    last_login = day
                match_history.append(matches)
                event = index > 0 and day == 16
                row = {
                    "world_id": world, "player_id": player, "sim_day": day, "joined_day": 1,
                    "world_max_day": 30, "player_age_days": day, "matches_played": matches,
                    "baseline_matches_7d": sum(match_history[:7]),
                    "days_since_last_login": day - last_login, "logged_in": int(matches > 0),
                    "activity_ratio_7d_vs_base": sum(match_history[-7:]) / 28,
                    # Sentetik performans düşüşü devamsızlıktan önce başlar.
                    "accuracy_ratio_vs_base": .15 if declining else 1.0,
                    "kd_ratio_vs_base": .2 if declining else 1.0,
                    "losing_streak_recent": 3 if declining and number == 0 else 0,
                    "world_event_active": int(event), "world_event_severity": .6 if event else 0,
                }
                daily.append(row)
                if 8 <= day <= 23 and (churn_day is None or day < churn_day):
                    labeled.append({**row, "world_split": split,
                                    "will_churn_7d": int(churn_day is not None and 1 <= churn_day - day <= 7)})
                records.append({
                    "record_type": "daily_state", "world_id": world, "player_id": player,
                    "sim_day": day, "joined_day": 1, "life_busy": busy, "matches_played": matches,
                    "motivation": max(.1, .8 - .09 * (day - 13)) if declining else .8,
                    "churned": churn_day is not None and day >= churn_day,
                    "churned_day": churn_day if churn_day is not None and day >= churn_day else None,
                })
        (directory / "ground_truth.jsonl").write_text(
            "\n".join(json.dumps(record, ensure_ascii=False) for record in records) + "\n", encoding="utf-8")
        meta = {
            "world_id": world, "split": split, "preset": "sert_ortam" if index % 2 else "dengeli",
            "seed": index, "days": 30, "players_per_world": 12, "total_matches": 0,
            "total_players_ever": 12, "total_churned": 4, "churn_rate": 4 / 12,
            "world_events": [{"sim_day": 16, "kind": "server_bug", "severity": .6}] if index > 0 else [],
        }
        (directory / "world_meta.json").write_text(json.dumps(meta, ensure_ascii=False), encoding="utf-8")
    frame = pd.DataFrame(labeled)
    frame.to_parquet(parquet / "labeled_dataset", index=False)
    pd.DataFrame(daily).to_parquet(parquet / "daily_player_summary", index=False)
    return parquet, worlds, frame


def test_train_and_report_end_to_end(tmp_path):
    parquet, worlds, frame = write_fixture(tmp_path)
    out = tmp_path / "reports"
    train_args = ["--parquet-dir", str(parquet), "--out-dir", str(out)]
    frame.assign(motivation=.6).to_parquet(parquet / "labeled_dataset", index=False)
    with pytest.raises(ValueError, match="motivation"):
        train_eval.main(train_args)
    frame.to_parquet(parquet / "labeled_dataset", index=False)
    train_eval.main(train_args)

    results_path = out / "model_results.json"
    preds_path = out / "test_predictions.parquet"
    results = json.loads(results_path.read_text(encoding="utf-8"))
    assert set(results["models"]) == set(report.MODEL_LABELS)
    for model in results["models"].values():
        for split in ("val", "test"):
            metrics = model[split]
            assert {"recall", "precision", "f1", "roc_auc", "pr_auc", "alert_rate",
                    "threshold", "tp", "fp", "tn", "fn"} <= metrics.keys()
            assert 0 < len(metrics["pr_curve"]) <= 80
            assert 0 < len(metrics["roc_curve"]) <= 80
    rule = results["models"][train_eval.RULE]["test"]
    best = results["models"][results["best_model"]]["test"]
    assert best["pr_auc"] > rule["pr_auc"]
    assert best["f1"] > rule["f1"]
    assert not {"sim_day", "joined_day", "world_max_day"}.intersection(results["features"])
    assert all(len(player["reasons"]) == 3 for player in results["top_risk_players"])
    preds = pd.read_parquet(preds_path)
    assert set(preds["world_id"]) == {"world_3"}
    assert not train_eval.FORBIDDEN.intersection(preds.columns)

    report.main(["--parquet-dir", str(parquet), "--worlds-dir", str(worlds),
                 "--results", str(results_path), "--preds", str(preds_path), "--out-dir", str(out)])
    markdown = (out / "churn_presentation.md").read_text(encoding="utf-8")
    for name in ("world_trajectories", "model_vs_rule", "feature_importance", "player_stories"):
        relative = f"figures/{name}.png"
        assert (out / relative).read_bytes().startswith(b"\x89PNG\r\n\x1a\n")
        assert f"]({relative})" in markdown
    assert markdown.count("**Gerçekte ne oldu?**") == 4


def test_world_split_isolation_and_validation_fallback():
    frame = pd.DataFrame({
        "world_id": ["a", "a", "b", "b", "c"],
        "world_split": ["train", "train", "train", "train", "test"],
        "will_churn_7d": [0, 1, 0, 1, 0],
    })
    _, worlds = train_eval.split_worlds(frame)
    assert worlds == {"train": ["b"], "val": ["a"], "test": ["c"]}
    frame.loc[1, "world_split"] = "test"
    with pytest.raises(AssertionError, match="Dünya sızıntısı"):
        train_eval.split_worlds(frame)
