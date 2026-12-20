"""Uçtan uca gerçek PySpark testi: sentetik 2 dünya, 45 gün, şema v2 olayları."""

import json
import shutil

import pyarrow.parquet as pq
import pytest

from pipeline import FORBIDDEN_COLUMNS
from pipeline.spark_job import get_spark, run_pipeline
from pipeline.validate import validate_pipeline

DAYS = 45
WORLDS = {"w-a": "train", "w-b": "test"}


def _regular(day):
    return 2


def _unretained(day):
    return 1 if day in (1, 3) else 0  # ilk 7 günde 2 maç < 3


def _churner(day):
    return 2 if day <= 20 else 0


def _on_break(day):
    return 0 if 15 <= day <= 24 else 2  # ara verip döner; 14 günlük toplam en az 8 (eşik 7)


def _late(day):
    return 1


# oyuncu: (katılım günü, günlük maç, elle hesaplanmış bırakma günü)
# churner: taban 14 => 14 günlük toplam < 7 olmalı; toplam 2*(34-d) => ilk gün 31.
PLAYERS = {
    "regular": (1, _regular, None),
    "unretained": (1, _unretained, None),
    "churner": (1, _churner, 31),
    "on_break": (1, _on_break, None),
    "late": (12, _late, None),
}


def _matches(player, day):
    joined, plan, _ = PLAYERS[player]
    return plan(day) if day >= joined else 0


def _world_events(world_id):
    events = []

    def emit(event_type, day, match_id="", session_id="", player_id="", team_id=-1, **fields):
        events.append({"event_id": f"{world_id}-{len(events)}", "event_type": event_type, "schema_version": 2,
                       "world_id": world_id, "sim_day": day, "match_id": match_id, "session_id": session_id,
                       "player_id": player_id, "team_id": team_id, "sim_time": 0.0, **fields})

    teams = {name: i % 4 for i, name in enumerate(PLAYERS)}
    emit("world_event", 10, kind="server_bug", severity=0.5, description="test")
    for day in range(1, DAYS + 1):
        for name in PLAYERS:
            if _matches(name, day):
                sid = f"s-{name}-{day}"
                emit("session_start", day, session_id=sid, player_id=name, session_index=1)
                emit("session_end", day, session_id=sid, player_id=name,
                     matches_in_session=_matches(name, day), early_exit=False)
        for slot in (1, 2):
            roster = [name for name in PLAYERS if _matches(name, day) >= slot]
            if not roster:
                continue
            mid = f"m-{day}-{slot}"

            def as_player(event_type, name, **fields):
                emit(event_type, day, match_id=mid, session_id=f"s-{name}-{day}", player_id=name,
                     team_id=teams[name], **fields)

            emit("match_start", day, match_id=mid, map="arena", teams=4, players=roster,
                 loadouts=["rifle"] * len(roster), ab_group="")
            for name in roster:
                as_player("respawn", name, x=0.0, y=0.0)
                as_player("position", name, x=0.0, y=0.0, yaw=0.0, speed=4.0, health=80.0)
            if "regular" in roster and "churner" in roster:
                as_player("shot", "regular", weapon="rifle", target_id="churner", distance=5.0, hit=True)
                as_player("shot", "regular", weapon="rifle", target_id="churner", distance=5.0, hit=False)
                as_player("damage", "churner", attacker_id="regular", target_id="churner", amount=100.0,
                          weapon="rifle")
                as_player("death", "churner", killer_id="regular", victim_id="churner", weapon="rifle")
                as_player("target_spotted", "regular", target_id="churner", distance=5.0)
                as_player("core_event", "regular", action="picked", core_id="core-1")
                as_player("core_event", "regular", action="deposited", core_id="core-1")
                emit("tower_event", day, match_id=mid, team_id=teams["regular"], action="cashed_out",
                     tower_id="tower-1", points=50.0)
            emit("match_end", day, match_id=mid, winner_team=teams["regular"], scores=[1200, 300, 100, 0],
                 duration=300.0)
    # "late" (takım 0) "regular"ı (takım 0) vurur: takım arkadaşı, kill sayılmaz.
    emit("death", 12, match_id="m-12-1", player_id="regular", team_id=teams["regular"],
         killer_id="late", victim_id="regular", weapon="rifle")
    return events


def _ground_truth(world_id):
    rows = []
    for name, (joined, _, churned_day) in PLAYERS.items():
        rows.append({"record_type": "profile", "world_id": world_id, "player_id": name, "joined_day": joined,
                     "normal_daily_matches": 2.0, "skill": 0.5, "goal": "g", "method": "m",
                     "patience": 0.5, "focus": 0.5, "competitiveness": 0.5})
        for day in range(joined, DAYS + 1):
            churned = churned_day is not None and day >= churned_day
            rows.append({"record_type": "daily_state", "world_id": world_id, "sim_day": day, "player_id": name,
                         "joined_day": joined, "motivation": 0.5, "life_busy": False,
                         "matches_played": _matches(name, day), "churned": churned,
                         "churned_day": churned_day if churned else None})
    return rows


def _write_jsonl(path, rows):
    path.write_text("".join(json.dumps(row) + "\n" for row in rows), encoding="utf-8")


@pytest.fixture(scope="module")
def built(tmp_path_factory):
    root = tmp_path_factory.mktemp("pipeline")
    raw, worlds, out = root / "raw", root / "worlds", root / "parquet"
    raw.mkdir()
    for world_id, split in WORLDS.items():
        events = _world_events(world_id)
        _write_jsonl(raw / f"{world_id}.jsonl", events + events[:25])  # yinelenen satırlar
        (worlds / world_id).mkdir(parents=True)
        _write_jsonl(worlds / world_id / "ground_truth.jsonl", _ground_truth(world_id))
        (worlds / world_id / "world_meta.json").write_text(
            json.dumps({"world_id": world_id, "split": split, "days": DAYS}), encoding="utf-8")
    spark = get_spark("breakpoint-churn-test")
    try:
        report = run_pipeline(raw, worlds, out, spark)
    finally:
        spark.stop()
    return {"worlds": worlds, "out": out, "report": report}


def _rows(built, table, **where):
    rows = pq.read_table(built["out"] / table).to_pylist()
    return [r for r in rows if all(r[k] == v for k, v in where.items())]


def test_validate_passes(built):
    result = validate_pipeline(built["out"], built["worlds"])
    assert result["ok"], result
    assert result["forbidden_column_count"] == 0
    assert result["mismatch_count"] == 0
    assert result["players_checked"] == len(PLAYERS) * len(WORLDS)
    assert result["positive_labels"] == 7 * len(WORLDS)


def test_no_hidden_columns(built):
    for table in ("match_player_card", "daily_player_summary", "labeled_dataset"):
        columns = pq.read_table(built["out"] / table).column_names
        assert not FORBIDDEN_COLUMNS.intersection(columns)


def test_labels(built):
    labeled = _rows(built, "labeled_dataset", world_id="w-a")
    assert not [r for r in labeled if r["player_id"] == "unretained"]
    assert sorted(r["sim_day"] for r in labeled if r["player_id"] == "churner" and r["will_churn_7d"]) \
        == list(range(24, 31))
    assert not [r for r in labeled if r["player_id"] == "on_break" and r["will_churn_7d"]]
    assert min(r["sim_day"] for r in labeled if r["player_id"] == "late") == 19
    assert {r["world_split"] for r in labeled} == {"train"}


def test_match_player_card(built):
    card = {r["player_id"]: r for r in _rows(built, "match_player_card", world_id="w-a", match_id="m-12-1")}
    assert set(card) == set(PLAYERS) - {"unretained"}  # 12. gün oynamıyor
    regular, churner = card["regular"], card["churner"]
    assert (regular["shots_fired"], regular["shots_hit"], regular["accuracy"]) == (2, 1, 0.5)
    assert (regular["kills"], regular["deaths"], regular["damage_dealt"]) == (1, 1, 100.0)
    assert card["late"]["kills"] == 0
    assert (churner["damage_taken"], churner["deaths"]) == (100.0, 1)
    assert (regular["won"], regular["score_diff"], regular["team_towers_cashed_out"]) == (1, 900.0, 1)
    assert (churner["won"], churner["blowout_loss"]) == (0, 1)


def test_daily_grid(built):
    rows = {r["sim_day"]: r for r in
            _rows(built, "daily_player_summary", world_id="w-a", player_id="churner")}
    assert sorted(rows) == list(range(1, DAYS + 1))
    assert (rows[25]["matches_played"], rows[25]["logged_in"], rows[25]["days_since_last_login"]) == (0, 0, 5)
    assert rows[20]["matches_last_14d"] == 28
    assert rows[3]["baseline_matches_7d"] == 6  # nedensel: yalnız o güne kadarki maçlar
    assert rows[10]["world_event_active"] == 1
    assert rows[16]["world_events_7d"] == 1 and rows[17]["world_events_7d"] == 0


def test_validate_detects_wrong_label(built, tmp_path):
    worlds = tmp_path / "worlds"
    shutil.copytree(built["worlds"], worlds)
    path = worlds / "w-a" / "ground_truth.jsonl"
    path.write_text(path.read_text(encoding="utf-8").replace('"churned_day": 31', '"churned_day": 32'),
                    encoding="utf-8")
    result = validate_pipeline(built["out"], worlds)
    assert not result["ok"]
    assert result["mismatch_count"] > 0
