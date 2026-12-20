"""Pipeline çıktısını doğrular: 0 gizli sütun ve `ground_truth.jsonl` ile %100 etiket uyumu."""

import argparse
import json
import sys
from pathlib import Path

import pyarrow.parquet as pq

from pipeline import FORBIDDEN_COLUMNS

TABLES = ("match_player_card", "daily_player_summary", "labeled_dataset")


def _load_ground_truth(world_dir):
    """Dönüş: ({player_id: {joined_day, churned_day, baseline}}, son gün)."""
    players, last_day = {}, 0
    with open(world_dir / "ground_truth.jsonl", encoding="utf-8-sig") as handle:
        for line in handle:
            if not line.strip():
                continue
            row = json.loads(line)
            player = players.setdefault(row["player_id"], {
                "joined_day": row["joined_day"], "churned_day": None, "matches": {}})
            if row["record_type"] != "daily_state":
                continue
            last_day = max(last_day, row["sim_day"])
            player["matches"][row["sim_day"]] = row["matches_played"]
            if row.get("churned_day") is not None:
                player["churned_day"] = row["churned_day"]
    for player in players.values():
        first = player["joined_day"]
        player["baseline"] = sum(player["matches"].get(d, 0) for d in range(first, first + 7))
    meta_path = world_dir / "world_meta.json"
    if meta_path.is_file():
        last_day = json.loads(meta_path.read_text(encoding="utf-8-sig")).get("days") or last_day
    return players, last_day


def validate_pipeline(parquet_dir, worlds_dir) -> dict:
    parquet_dir, worlds_dir = Path(parquet_dir), Path(worlds_dir)
    mismatches = []

    forbidden = {}
    for name in TABLES:
        columns = pq.read_table(parquet_dir / name).column_names
        leaked = sorted(FORBIDDEN_COLUMNS.intersection(c.lower() for c in columns))
        if leaked:
            forbidden[name] = leaked

    inferred = {(r["world_id"], r["player_id"]): r for r in
                json.loads((parquet_dir / "inferred_churn_days.json").read_text(encoding="utf-8"))}
    labels = {}
    for row in pq.read_table(parquet_dir / "labeled_dataset",
                             columns=["world_id", "player_id", "sim_day", "will_churn_7d"]).to_pylist():
        key = (row["world_id"], row["player_id"], row["sim_day"])
        if key in labels:
            mismatches.append({"kind": "duplicate_label", "key": key})
        labels[key] = row["will_churn_7d"]

    worlds = sorted({world for world, _ in inferred} | {key[0] for key in labels})
    expected_labels, players_checked = {}, 0
    for world_id in worlds:
        world_dir = worlds_dir / world_id
        if not (world_dir / "ground_truth.jsonl").is_file():
            mismatches.append({"kind": "missing_ground_truth", "key": (world_id,)})
            continue
        truth, last_day = _load_ground_truth(world_dir)
        ids = set(truth) | {player for world, player in inferred if world == world_id}
        for player_id in sorted(ids):
            players_checked += 1
            key = (world_id, player_id)
            gt, got = truth.get(player_id), inferred.get(key)
            if gt is None or got is None:
                mismatches.append({"kind": "missing_player", "key": key,
                                   "in_ground_truth": gt is not None, "in_pipeline": got is not None})
                continue
            if gt["churned_day"] != got["churned_day"]:
                mismatches.append({"kind": "churned_day", "key": key,
                                   "expected": gt["churned_day"], "got": got["churned_day"]})
            if gt["baseline"] != got["baseline_matches_7d"]:
                mismatches.append({"kind": "baseline_matches_7d", "key": key,
                                   "expected": gt["baseline"], "got": got["baseline_matches_7d"]})
            if gt["baseline"] < 3:
                continue
            churn = gt["churned_day"]
            for day in range(gt["joined_day"] + 7, last_day - 6):
                if churn is None or day < churn:
                    expected_labels[(world_id, player_id, day)] = int(churn is not None and churn <= day + 7)

    for key in sorted(set(expected_labels) | set(labels)):
        if expected_labels.get(key) != labels.get(key):
            mismatches.append({"kind": "label", "key": key,
                               "expected": expected_labels.get(key), "got": labels.get(key)})

    n_forbidden = sum(len(v) for v in forbidden.values())
    not_in_pipeline = sorted(p.parent.name for p in worlds_dir.glob("*/ground_truth.jsonl")
                             if p.parent.name not in worlds)
    return {
        "ok": bool(worlds) and n_forbidden == 0 and not mismatches,
        "forbidden_column_count": n_forbidden,
        "forbidden_columns": forbidden,
        "worlds_checked": worlds,
        "worlds_not_in_pipeline": not_in_pipeline,
        "players_checked": players_checked,
        "labels_checked": len(expected_labels),
        "positive_labels": sum(expected_labels.values()),
        "mismatch_count": len(mismatches),
        "mismatch_examples": mismatches[:20],
    }


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--parquet-dir", default="data/parquet")
    parser.add_argument("--worlds-dir", default="worlds")
    args = parser.parse_args(argv)
    result = validate_pipeline(args.parquet_dir, args.worlds_dir)
    print(json.dumps(result, indent=2))
    sys.exit(0 if result["ok"] else 1)


if __name__ == "__main__":
    main()
