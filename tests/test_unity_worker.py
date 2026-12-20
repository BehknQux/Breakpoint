import json
from threading import Barrier
from unittest.mock import MagicMock, Mock

import pytest

from manager import benchmark
from manager import unity_worker
from manager.unity_worker import UnityWorker, UnityWorkerError, UnityWorkerPool


@pytest.fixture
def mock_unity(monkeypatch, tmp_path):
    exe = tmp_path / "Breakpoint.exe"
    exe.touch()
    process = Mock()
    process.poll.return_value = None
    popen = Mock(return_value=process)
    monkeypatch.setattr(unity_worker.subprocess, "Popen", popen)

    listener = Mock()
    listener.getsockname.return_value = ("127.0.0.1", 12345)
    connection = Mock()
    reader = connection.makefile.return_value
    listener.accept.return_value = (connection, ("127.0.0.1", 12346))
    socket = MagicMock()
    socket.__enter__.return_value = listener
    monkeypatch.setattr(unity_worker.socket, "socket", Mock(return_value=socket))
    options = {"exe": exe, "log_path": tmp_path / "worker.log", "no_kafka": True}
    return options, process, popen, listener, connection, reader


def test_worker_reuses_connection_and_quits(mock_unity):
    options, process, popen, listener, connection, reader = mock_unity
    replies = [
        {"match_id": "maç-1", "scores": [1, 0, 0, 0]},
        {"match_id": "maç-2", "scores": [0, 1, 0, 0]},
        {"ok": True, "cmd": "flush", "emitted": 0},
        {"ok": True, "cmd": "quit"},
    ]
    reader.readline.side_effect = [json.dumps(reply) + "\n" for reply in replies]

    with UnityWorker(**options, capture_dt=0.05) as worker:
        assert worker.run_match({"match_id": "maç-1"}) == replies[0]
        assert worker.run_match({"match_id": "maç-2"}) == replies[1]
        assert worker.flush() == replies[2]
    worker.close()

    listener.bind.assert_called_once_with(("127.0.0.1", 0))
    popen.assert_called_once()
    args = popen.call_args.args[0]
    assert args[args.index("--worker-port") + 1] == "12345"
    assert args[args.index("--capture-dt") + 1] == "0.05"
    assert "--no-kafka" in args
    assert [json.loads(call.args[0].decode("utf-8")) for call in connection.sendall.call_args_list] == [
        {"match_id": "maç-1"}, {"match_id": "maç-2"}, {"cmd": "flush"}, {"cmd": "quit"},
    ]
    reader.close.assert_called_once()
    connection.close.assert_called_once()
    process.wait.assert_called_once()
    process.terminate.assert_not_called()


def test_worker_timeout_terminates_process(mock_unity):
    options, process, _, _, connection, reader = mock_unity
    reader.readline.side_effect = TimeoutError
    with UnityWorker(**options, match_timeout=0.25) as worker:
        with pytest.raises(UnityWorkerError, match=r"match m1: timed out after 0\.25 seconds"):
            worker.run_match({"match_id": "m1"})
    process.terminate.assert_called_once()
    process.wait.assert_called_once()
    connection.close.assert_called_once()


def test_worker_detects_startup_crash(mock_unity):
    options, process, _, listener, _, _ = mock_unity
    process.poll.return_value = 23
    with pytest.raises(UnityWorkerError, match="startup: Unity exited with code 23"):
        UnityWorker(**options)
    listener.accept.assert_not_called()


def test_pool_runs_in_parallel_and_returns_input_order(monkeypatch):
    barrier = Barrier(2, timeout=5)
    workers = []

    def make_worker(*args, **options):
        worker = Mock()
        worker.flush.return_value = {"ok": True}

        def run_match(spec):
            barrier.wait()
            return {"match_id": spec["match_id"]}

        worker.run_match.side_effect = run_match
        workers.append(worker)
        return worker

    monkeypatch.setattr(unity_worker, "UnityWorker", make_worker)
    specs = [{"match_id": str(index)} for index in range(4)]
    with UnityWorkerPool(2) as pool:
        assert pool.run_matches(specs) == specs
        assert pool.flush_all() == [{"ok": True}, {"ok": True}]
    assert len(workers) == 2
    for worker in workers:
        assert worker.run_match.call_count == 2
        worker.close.assert_called_once()


def test_pool_cleans_up_after_partial_start_failure(monkeypatch):
    worker = Mock()
    factory = Mock(side_effect=[worker, UnityWorkerError("startup failure")])
    monkeypatch.setattr(unity_worker, "UnityWorker", factory)
    with pytest.raises(UnityWorkerError, match="startup failure"):
        UnityWorkerPool(2)
    worker.close.assert_called_once()


def test_pool_closes_workers_after_match_failure(monkeypatch):
    workers = [Mock(), Mock()]
    for worker in workers:
        worker.run_match.side_effect = UnityWorkerError("match failure")
    monkeypatch.setattr(unity_worker, "UnityWorker", Mock(side_effect=workers))
    with UnityWorkerPool(2) as pool:
        with pytest.raises(UnityWorkerError, match="match failure"):
            pool.run_matches([{"match_id": "m1"}])
        with pytest.raises(UnityWorkerError, match="pool is closed"):
            pool.flush_all()
    for worker in workers:
        worker.close.assert_called_once()


def test_match_metrics_use_match_totals():
    player = {"kills": 2, "deaths": 1, "damage_dealt": 30, "cores_deposited": 1}
    results = [
        {"scores": [60, 40, 0, 0], "wall_seconds": 6, "events_emitted": 2000, "players": [player, player]},
        {"scores": [0, 0, 0, 0], "wall_seconds": 4, "events_emitted": 0, "players": [player]},
    ]
    assert benchmark.summarize_matches(results) == {
        "wall_seconds": 5, "avg_total_score": 50, "non_zero_score_rate": 0.5,
        "avg_events_emitted": 1000, "est_mb_per_match": 0.23, "avg_kills": 3,
        "avg_deaths": 1.5, "avg_damage": 45, "avg_cores_deposited": 1.5,
    }


def test_timing_applies_fidelity_threshold_and_fallback():
    baseline = {
        "speedup": 1, "avg_kills": 100, "avg_deaths": 100,
        "avg_damage": 1000, "avg_events_emitted": 1000,
    }
    passing = {**baseline, "speedup": 10, "avg_kills": 85}
    failing = {**baseline, "speedup": 20, "avg_events_emitted": 0}
    rows = [baseline, passing, failing]
    chosen, warning = benchmark.select_timing(rows, no_kafka=False)
    assert chosen is passing
    assert warning is None
    assert passing["fidelity_ok"]
    assert not failing["fidelity_ok"]

    passing["avg_kills"] = 84
    chosen, warning = benchmark.select_timing(rows, no_kafka=False)
    assert chosen is passing
    assert warning

    failing["avg_deaths"] = 50
    chosen, _ = benchmark.select_timing(rows, no_kafka=True)
    assert chosen is passing
    assert failing["relative_differences"]["avg_deaths"] == 0.5
    assert "avg_events_emitted" not in failing["relative_differences"]


@pytest.mark.parametrize(
    "quick, score, cores, volume, expected_duration, expected_hz",
    [
        (False, 1000, 2, 0.399, 180, 2.0),
        (False, 1000, 2, 0.4, 180, 1.0),
        (False, 999, 2, 0.2, 300, 2.0),
        (True, 1000, 1, 0.2, 120, 2.0),
    ],
)
def test_match_selection(quick, score, cores, volume, expected_duration, expected_hz):
    durations = [(120, 30), (180, 45)] if quick else [(180, 45), (300, 45)]
    rows = [
        {"match_duration_s": duration, "tower_countdown_s": countdown, "position_hz": hz,
         "avg_total_score": score, "avg_cores_deposited": cores, "est_mb_per_match": volume}
        for duration, countdown in durations for hz in (1.0, 2.0)
    ]
    assert benchmark.select_match(rows, quick=quick) == {
        "match_duration_s": expected_duration,
        "tower_countdown_s": dict(durations)[expected_duration],
        "position_hz": expected_hz, "enable_objective": True,
    }


@pytest.mark.parametrize(
    "budget, splits, players, total",
    [
        (6750, (5, 2, 2), 60, 6750),
        (6000, (4, 2, 2), 60, 6000),
        (5250, (4, 1, 2), 60, 5250),
        (1020, (3, 1, 1), 12, 750),
        (100, (3, 1, 1), 12, 750),
    ],
)
def test_world_sizing(budget, splits, players, total):
    world = benchmark.size_worlds(budget / 12, 12)
    assert world["players_per_world"] == players
    assert world["days_per_world"] == 60
    assert (world["train_worlds"], world["val_worlds"], world["test_worlds"]) == splits
    assert world["estimated_total_matches"] == total
    assert world["estimated_total_minutes"] == pytest.approx(total / (budget / 12))
