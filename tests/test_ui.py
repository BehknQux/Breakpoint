"""Arayüz testleri. `httpx` gerektirmesin diye uygulama doğrudan ASGI üzerinden çağrılır."""

import asyncio
import json
import math
import threading
from pathlib import Path

import pytest

from ui.data_loader import DataStore
from ui.job_runner import JobBusy, JobError, JobRunner
from ui.server import clean, create_app

ROOT = Path(__file__).resolve().parent.parent


def call(app, path, method="GET", body=b"", headers=None):
    headers = {"host": "127.0.0.1:8000", **(headers or {})}
    scope = {
        "type": "http", "asgi": {"version": "3.0"}, "http_version": "1.1", "method": method,
        "scheme": "http", "path": path, "raw_path": path.encode(), "query_string": b"", "root_path": "",
        "headers": [(k.lower().encode(), v.encode()) for k, v in headers.items()],
        "client": ("127.0.0.1", 50000), "server": ("127.0.0.1", 8000),
    }
    sent, status = [], {}

    async def run():
        inbox = [{"type": "http.request", "body": body, "more_body": False}]

        async def receive():
            if inbox:
                return inbox.pop()
            await asyncio.sleep(3600)

        async def send(message):
            if message["type"] == "http.response.start":
                status["code"] = message["status"]
            elif message["type"] == "http.response.body":
                sent.append(message.get("body", b""))

        await app(scope, receive, send)

    asyncio.run(run())
    return status["code"], b"".join(sent)


def reject_constant(name):
    raise AssertionError(f"JSON içinde {name} var")


def get_json(app, path, expected=200):
    code, body = call(app, path)
    assert code == expected, body[:500]
    return json.loads(body, parse_constant=reject_constant)


def post(app, path, payload, headers=None):
    return call(app, path, "POST", json.dumps(payload).encode(),
                {"content-type": "application/json", **(headers or {})})


@pytest.fixture(scope="module")
def app():
    return create_app(ROOT)


@pytest.fixture(scope="module")
def store():
    return DataStore(ROOT)


def test_clean_removes_non_finite():
    import numpy as np
    import pandas as pd

    value = {"a": math.nan, "b": [np.inf, np.float32("nan"), pd.NA, pd.NaT], "c": np.int64(3),
             "d": np.bool_(True), "e": np.array([1.0, -np.inf])}
    assert clean(value) == {"a": None, "b": [None, None, None, None], "c": 3, "d": True, "e": [1.0, None]}


def test_all_get_endpoints(app):
    health = get_json(app, "/api/health")
    assert set(health["parquet_rows"]) == {"match_player_card", "daily_player_summary", "labeled_dataset"}
    assert health["load_errors"] == {}
    assert {"ok", "forbidden_column_count", "mismatch_count", "players_checked",
            "labels_checked"} <= set(health["validation"])

    overview = get_json(app, "/api/overview")
    assert overview["kpis"]["worlds"] > 0
    assert overview["alerts"]
    assert all(a["level"] in ("ok", "warn", "issue") and a["target_tab"] for a in overview["alerts"])

    worlds = get_json(app, "/api/worlds")
    world_id = worlds[0]["world_id"]
    detail = get_json(app, f"/api/worlds/{world_id}")
    assert detail["daily"] and detail["players"]
    churned = [day["cumulative_churned"] for day in detail["daily"]]
    assert churned == sorted(churned)

    player_id = detail["players"][0]["player_id"]
    player = get_json(app, f"/api/worlds/{world_id}/players/{player_id}")
    assert player["daily"] and player["matches"]
    assert "skill" in player["ground_truth_profile"]
    assert "skill" not in player["profile"]
    order = [(m["sim_day"], m["match_id"]) for m in player["matches"]]
    assert order == sorted(order)

    diagnostics = get_json(app, "/api/diagnostics")
    assert len(diagnostics["by_skill_tier"]) == 6
    assert len(diagnostics["by_personality"]) == 9
    assert len(diagnostics["motivation_vs_gameplay"]) == 4
    assert len(diagnostics["match_balance"]["team_win_rates"]) == 4
    assert diagnostics["life_busy_analysis"]["busy_player_days"] >= 0

    models = get_json(app, "/api/models")
    assert models["best_model"] in models["models"]
    assert all(p["days_since_last_login"] <= 2 for p in models["early_warning_players"])
    groups = models["disagreements"]
    assert all(len(g["items"]) <= 25 for g in groups.values())
    assert all(i["will_churn_7d"] == 1 and i["ml_prediction"] == 1 and i["rule_prediction"] == 0
               for i in groups["ml_only_hits"]["items"])
    assert all(i["will_churn_7d"] == 0 and i["ml_prediction"] == 0 and i["rule_prediction"] == 1
               for i in groups["rule_false_alarms_spared"]["items"])

    assert isinstance(get_json(app, "/api/config"), dict)
    assert get_json(app, "/api/jobs") == []


def test_test_world_player_has_risk(app):
    models = get_json(app, "/api/models")
    top = models["top_risk_players"][0]
    player = get_json(app, f"/api/worlds/{top['world_id']}/players/{top['player_id']}")
    assert any(day.get("risk") is not None for day in player["daily"])


def test_unknown_resources_are_404(app):
    get_json(app, "/api/worlds/yok", expected=404)
    get_json(app, "/api/worlds/w_test_01/players/yok", expected=404)
    get_json(app, "/api/jobs/999", expected=404)


def test_static_files_and_host_check(app):
    for path in ("/", "/static/app.js", "/static/styles.css", "/report-files/model_results.json"):
        assert call(app, path)[0] == 200, path
    assert call(app, "/api/config", headers={"host": "evil.example"})[0] == 400


def test_static_assets_are_offline():
    for path in (ROOT / "ui" / "static").iterdir():
        text = path.read_text(encoding="utf-8")
        assert "https://" not in text and "http://" not in text, path.name


def test_store_caches_until_cleared(store):
    first = store.list_worlds()
    assert store.list_worlds() is first
    store.clear()
    assert store.list_worlds() is not first


def test_empty_install(tmp_path):
    app = create_app(tmp_path)
    assert get_json(app, "/api/health")["validation"]["ok"] is None
    assert get_json(app, "/api/overview")["kpis"]["worlds"] == 0
    assert get_json(app, "/api/worlds") == []
    assert get_json(app, "/api/diagnostics")["match_balance"]["matches"] == 0
    assert get_json(app, "/api/models")["early_warning_players"] == []
    assert get_json(app, "/api/config") == {}


class FakeProcess:
    def __init__(self, lines, code=0, block=False):
        self.release = threading.Event()
        if not block:
            self.release.set()
        self.code = code
        self.pid = 0
        self.stdout = self._read(lines)

    def _read(self, lines):
        yield from (line + "\n" for line in lines)
        self.release.wait(5)

    def wait(self):
        return self.code


def fake_runner(tmp_path, **process_options):
    calls = []

    def popen(command, **options):
        calls.append((command, options))
        return FakeProcess(**process_options)

    return JobRunner(tmp_path, popen=popen, killer=lambda process: process.release.set()), calls


def test_job_runs_and_keeps_last_300_lines(tmp_path):
    runner, calls = fake_runner(tmp_path, lines=[str(i) for i in range(400)])
    job = runner.wait(runner.start("validate")["id"])
    assert job["status"] == "succeeded"
    assert len(job["log"]) == 300 and job["log"][-1] == "399"
    command, options = calls[0]
    assert command[1:] == ["-u", "-m", "pipeline.validate"]
    assert not options.get("shell")


def test_job_single_slot_and_stop(tmp_path):
    runner, _ = fake_runner(tmp_path, lines=["başladı"], block=True)
    job = runner.start("spark_job")
    with pytest.raises(JobBusy):
        runner.start("validate")
    assert runner.stop(job["id"])["status"] == "stopped"
    assert runner.active() is None


@pytest.mark.parametrize("kind,params", [
    ("rm -rf", {}),
    ("validate", {"cmd": "whoami"}),
    ("run_world", {"world_id": "../x"}),
    ("run_world", {"world_id": "a b & calc"}),
    ("run_world", {"world_id": "ok", "days": "5; calc"}),
    ("run_world", {"world_id": "ok", "preset": "custom"}),
    ("kafka_extract", {"worlds": "a,..\\b"}),
    ("benchmark", {"quick": "yes"}),
])
def test_job_rejects_unsafe_requests(tmp_path, kind, params):
    runner, calls = fake_runner(tmp_path, lines=[])
    with pytest.raises(JobError):
        runner.start(kind, params)
    assert calls == []


def test_job_protects_existing_world(tmp_path):
    (tmp_path / "worlds" / "w1").mkdir(parents=True)
    runner, _ = fake_runner(tmp_path, lines=[])
    with pytest.raises(JobError):
        runner.build_command("run_world", {"world_id": "w1"})
    command = runner.build_command("run_world", {"world_id": "w1", "overwrite": True, "dry_run": True})
    assert "--dry-run" in command and "--overwrite" not in command


def test_job_endpoints(tmp_path):
    runner, calls = fake_runner(tmp_path, lines=["tamam"])
    app = create_app(tmp_path, runner=runner)
    assert post(app, "/api/jobs", {"kind": "nope"})[0] == 400
    assert post(app, "/api/jobs", {"kind": "validate"}, {"origin": "http://evil.example"})[0] == 403
    assert call(app, "/api/jobs", "POST", b'{"kind":"validate"}', {"content-type": "text/plain"})[0] == 415
    assert calls == []
    code, body = post(app, "/api/jobs", {"kind": "validate"})
    assert code == 201
    job_id = json.loads(body)["id"]
    runner.wait(job_id)
    assert get_json(app, f"/api/jobs/{job_id}")["log"] == ["tamam"]
    assert post(app, f"/api/jobs/{job_id}/stop", {})[0] == 200
