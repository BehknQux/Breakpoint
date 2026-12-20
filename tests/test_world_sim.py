"""Dünya yöneticisinin dry-run testleri (Unity ve Kafka gerekmez)."""

import json
import random
from collections import defaultdict

import pytest

from manager.matchmaking import SemiSkillMatchmaker
from manager.presets import PRESETS, build_pool, load_custom_pool
from manager.run_world import batch_plan
from manager.world_sim import WorldConfig, WorldSimulator, synthetic_match

FORBIDDEN = {
    "skill", "motivation", "patience", "focus", "competitiveness", "life_busy",
    "normal_daily_matches", "churned", "churned_day",
}
DAYS = 45


class MockProducer:
    def __init__(self):
        self.events = []
        self.flushed = False

    def send(self, topic, value):
        assert topic == "game-events"
        self.events.append(json.loads(json.dumps(value)))

    def flush(self):
        self.flushed = True


class RecordingSimulator(WorldSimulator):
    """Oynatılan maç tanımlarını saklar."""

    def _play(self, specs):
        self.specs.extend(specs)
        return [synthetic_match(spec) for spec in specs]


def run_world(tmp_path, preset, seed=42):
    config = WorldConfig(
        world_id=f"w_{preset}_{seed}", preset=preset, days=DAYS, players=48, seed=seed,
        worlds_dir=str(tmp_path), dry_run=True, no_kafka=True,
    )
    producer = MockProducer()
    simulator = RecordingSimulator(config, producer=producer)
    simulator.specs = []
    meta = simulator.run()
    path = tmp_path / config.world_id / "ground_truth.jsonl"
    rows = [json.loads(line) for line in path.read_text(encoding="utf-8").splitlines()]
    return meta, rows, producer, simulator.specs


@pytest.fixture(scope="module", params=["dengeli", "sert_ortam"])
def world(request, tmp_path_factory):
    return run_world(tmp_path_factory.mktemp(request.param), request.param)


def test_churn_rate_in_range(world):
    meta = world[0]
    print(meta["preset"], meta["churn_rate"])
    assert 0.12 <= meta["churn_rate"] <= 0.45


def test_harsh_world_loses_at_least_as_many(tmp_path):
    # Tek tohum şansa bağlıdır; birkaç dünyanın ortalaması karşılaştırılır.
    rates = {
        preset: sum(run_world(tmp_path, preset, seed)[0]["churn_rate"] for seed in (1, 2, 3, 4, 42)) / 5
        for preset in ("dengeli", "sert_ortam")
    }
    print(rates)
    assert rates["sert_ortam"] >= rates["dengeli"]


def test_matches_have_twelve_distinct_players(world):
    meta, _, _, specs = world
    assert len(specs) == meta["total_matches"] > 0
    assert len({spec["match_id"] for spec in specs}) == len(specs)
    for spec in specs:
        assert len({p["player_id"] for p in spec["players"]}) == 12
        teams = [p["team_id"] for p in spec["players"]]
        assert [teams.count(team) for team in range(4)] == [3, 3, 3, 3]


def test_every_player_plays_on_join_day(world):
    meta, rows, producer, _ = world
    profiles = {r["player_id"]: r for r in rows if r["record_type"] == "profile"}
    assert len(profiles) == meta["total_players_ever"]
    daily = {(r["player_id"], r["sim_day"]): r for r in rows if r["record_type"] == "daily_state"}
    first_seen = {}
    for event in producer.events:
        if event["player_id"]:
            first_seen.setdefault(event["player_id"], event["sim_day"])
    for player_id, profile in profiles.items():
        joined = profile["joined_day"]
        assert daily[player_id, joined]["matches_played"] >= 1
        assert not daily[player_id, joined]["life_busy"]
        assert first_seen[player_id] == joined


def test_ground_truth_follows_contract(world):
    meta, rows, _, _ = world
    profiles = {r["player_id"]: r for r in rows if r["record_type"] == "profile"}
    history = defaultdict(dict)
    for row in rows:
        if row["record_type"] == "daily_state":
            assert row["sim_day"] not in history[row["player_id"]]
            history[row["player_id"]][row["sim_day"]] = row
    assert set(history) == set(profiles)

    churned = 0
    for player_id, days in history.items():
        joined = profiles[player_id]["joined_day"]
        baseline = sum(days[d]["matches_played"] for d in range(joined, joined + 7) if d in days)
        expected = None
        for day in range(joined + 20, DAYS + 1):
            recent = sum(days[t]["matches_played"] for t in range(day - 13, day + 1) if t in days) / 14.0
            if baseline >= 3 and recent < 0.25 * (baseline / 7.0):
                expected = day
                break
        last = expected or DAYS
        assert sorted(days) == list(range(joined, last + 1))
        for day, row in days.items():
            assert row["churned"] == (day == expected)
            assert row["churned_day"] == (expected if day == expected else None)
        churned += expected is not None
    assert churned == meta["total_churned"]

    replacements = sorted(p["joined_day"] for p in profiles.values() if p["joined_day"] > 1)
    assert replacements == sorted(
        row["sim_day"] + 1 for days in history.values() for row in days.values()
        if row["churned"] and row["sim_day"] < DAYS)


def test_kafka_events_are_clean(world):
    meta, rows, producer, _ = world
    assert producer.flushed
    assert len({e["event_id"] for e in producer.events}) == len(producer.events)
    for event in producer.events:
        assert not FORBIDDEN & set(event)
        assert event["schema_version"] == 2
        assert event["world_id"] == meta["world_id"]
        assert 1 <= event["sim_day"] <= DAYS
        assert event["team_id"] == -1 and event["match_id"] == ""
    ends = {(e["player_id"], e["sim_day"]): e["matches_in_session"]
            for e in producer.events if e["event_type"] == "session_end"}
    played = {(r["player_id"], r["sim_day"]): r["matches_played"]
              for r in rows if r["record_type"] == "daily_state" and r["matches_played"]}
    assert ends == played
    assert sum(e["event_type"] == "session_start" for e in producer.events) == len(ends)
    assert sum(e["event_type"] == "world_event" for e in producer.events) == sum(
        e["duration_days"] for e in meta["world_events"])


def test_matchmaker_keeps_leftovers_out():
    pool = build_pool(PRESETS["dengeli"], random.Random(1), 29, "w")
    lobbies = SemiSkillMatchmaker().form_matches(pool, random.Random(2), 0.5)
    assert [len(lobby) for lobby in lobbies] == [12, 12]
    assert len({p.player_id for lobby in lobbies for p in lobby}) == 24


def test_batch_plan_mixes_presets():
    plan = batch_plan({"world": {"train_worlds": 3, "val_worlds": 2, "test_worlds": 2}}, 10)
    assert len({w["world_id"] for w in plan}) == 7
    assert [w["seed"] for w in plan] == list(range(10, 17))
    for split in ("train", "val", "test"):
        assert {w["preset"] for w in plan if w["split"] == split} == {"dengeli", "sert_ortam"}


def test_load_custom_pool(tmp_path):
    path = tmp_path / "pool.json"
    path.write_text(json.dumps({"players": [{"player_id": f"c{i}", "skill": 0.5} for i in range(12)]}),
                    encoding="utf-8")
    players = load_custom_pool(path)
    assert [p.player_id for p in players] == [f"c{i}" for i in range(12)]
    meta = WorldSimulator(WorldConfig(
        world_id="w_custom", preset="custom", custom_pool=str(path), days=3,
        worlds_dir=str(tmp_path), dry_run=True, no_kafka=True,
    )).run()
    assert meta["players_per_world"] == 12 and meta["total_matches"] > 0

    path.write_text(json.dumps([{"player_id": "a", "skill": 2.0}]), encoding="utf-8")
    with pytest.raises(ValueError):
        load_custom_pool(path)
