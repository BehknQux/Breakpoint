"""Yalnız bilinen komut şablonlarını arka planda çalıştırır. Kabuk yok, serbest komut yok."""

import os
import re
import signal
import subprocess
import sys
import threading
import time
from collections import deque
from pathlib import Path

LOG_LINES = 300
WORLD_ID = re.compile(r"[A-Za-z0-9_][A-Za-z0-9_\-]{0,39}")


class JobError(ValueError):
    """Geçersiz iş isteği."""


class JobBusy(JobError):
    """Zaten çalışan bir iş var."""


def _int(params, name, low, high, default=None):
    value = params.get(name)
    if value is None or value == "":
        return default
    if isinstance(value, bool) or not re.fullmatch(r"-?\d{1,10}", str(value)):
        raise JobError(f"{name} tam sayı olmalı")
    value = int(value)
    if not low <= value <= high:
        raise JobError(f"{name} {low}..{high} aralığında olmalı")
    return value


def _flag(params, name):
    value = params.get(name, False)
    if not isinstance(value, bool):
        raise JobError(f"{name} true/false olmalı")
    return value


def _choice(params, name, choices, default):
    value = params.get(name) or default
    if value not in choices:
        raise JobError(f"{name} şunlardan biri olmalı: {', '.join(choices)}")
    return value


def _world_id(value):
    if not isinstance(value, str) or not WORLD_ID.fullmatch(value):
        raise JobError("world_id yalnız harf, rakam, _ ve - içerebilir (en fazla 40)")
    return value


def _run_world(params, root):
    world_id = _world_id(params.get("world_id"))
    if (root / "worlds" / world_id).exists() and not _flag(params, "overwrite"):
        raise JobError(f"{world_id} zaten var; üzerine yazmak için onay gerekli")
    args = ["--world-id", world_id,
            "--preset", _choice(params, "preset", ("dengeli", "sert_ortam"), "dengeli"),
            "--split", _choice(params, "split", ("train", "val", "test"), "train"),
            "--seed", str(_int(params, "seed", 0, 2**31 - 1, 42))]
    for name, low, high in (("days", 1, 365), ("players", 12, 1000), ("workers", 1, 16)):
        value = _int(params, name, low, high)
        if value is not None:
            args += [f"--{name}", str(value)]
    for name, option in (("dry_run", "--dry-run"), ("no_kafka", "--no-kafka")):
        if _flag(params, name):
            args.append(option)
    return args


def _benchmark(params, root):
    args = []
    for name, option in (("quick", "--quick"), ("no_kafka", "--no-kafka")):
        if _flag(params, name):
            args.append(option)
    minutes = _int(params, "target_minutes", 1, 1440)
    if minutes is not None:
        args += ["--target-minutes", str(minutes)]
    return args


def _kafka_extract(params, root):
    worlds = params.get("worlds")
    if not worlds:
        return []
    if isinstance(worlds, str):
        worlds = [w.strip() for w in worlds.split(",") if w.strip()]
    if not isinstance(worlds, list):
        raise JobError("worlds bir liste olmalı")
    return ["--worlds", ",".join(_world_id(w) for w in worlds)] if worlds else []


def _no_args(params, root):
    return []


# tür -> (modül, izinli parametreler, argüman üretici)
TEMPLATES = {
    "run_world": ("manager.run_world", {"world_id", "preset", "days", "players", "seed", "split", "workers",
                                        "dry_run", "no_kafka", "overwrite"}, _run_world),
    "benchmark": ("manager.benchmark", {"quick", "target_minutes", "no_kafka"}, _benchmark),
    "kafka_extract": ("pipeline.kafka_extract", {"worlds"}, _kafka_extract),
    "spark_job": ("pipeline.spark_job", set(), _no_args),
    "validate": ("pipeline.validate", set(), _no_args),
    "train_eval": ("model.train_eval", set(), _no_args),
    "report": ("model.report", set(), _no_args),
}


def kill_tree(process):
    """Unity/Spark alt süreçleri de kapansın diye tüm süreç ağacını sonlandırır."""
    try:
        if os.name == "nt":
            subprocess.run(["taskkill", "/PID", str(process.pid), "/T", "/F"],
                           capture_output=True, check=False, timeout=15)
        else:
            os.killpg(process.pid, signal.SIGTERM)
    except (OSError, subprocess.SubprocessError):
        pass
    if process.poll() is None:
        process.kill()


class JobRunner:
    def __init__(self, root=".", popen=subprocess.Popen, killer=kill_tree):
        self.root = Path(root).resolve()
        self._popen = popen
        self._killer = killer
        self._lock = threading.RLock()
        self._jobs = {}
        self._next_id = 1

    def build_command(self, kind, params=None):
        if not isinstance(kind, str) or kind not in TEMPLATES:
            raise JobError(f"Bilinmeyen iş türü: {kind}")
        params = {} if params is None else params
        if not isinstance(params, dict):
            raise JobError("params bir nesne olmalı")
        module, allowed, build = TEMPLATES[kind]
        unknown = sorted(set(params) - allowed)
        if unknown:
            raise JobError(f"Bilinmeyen parametre: {', '.join(unknown)}")
        return [sys.executable, "-u", "-m", module, *build(params, self.root)]

    def start(self, kind, params=None):
        command = self.build_command(kind, params)
        with self._lock:
            if any(job["status"] == "running" for job in self._jobs.values()):
                raise JobBusy("Zaten çalışan bir iş var; bitmesini bekleyin veya durdurun.")
            options = {
                "cwd": str(self.root), "stdout": subprocess.PIPE, "stderr": subprocess.STDOUT,
                "stdin": subprocess.DEVNULL, "text": True, "encoding": "utf-8", "errors": "replace",
                "env": {**os.environ, "PYTHONIOENCODING": "utf-8", "PYTHONUNBUFFERED": "1"},
            }
            if os.name != "nt":
                options["start_new_session"] = True
            try:
                process = self._popen(command, **options)
            except OSError as exc:
                raise JobError(f"Süreç başlatılamadı: {exc}") from exc
            job = {
                "id": self._next_id, "kind": kind, "command": " ".join(["python", *command[1:]]),
                "status": "running", "returncode": None, "started_at": time.time(), "ended_at": None,
                "log": deque(maxlen=LOG_LINES), "process": process, "stop_requested": False,
            }
            self._jobs[self._next_id] = job
            self._next_id += 1
            job["thread"] = threading.Thread(target=self._pump, args=(job,), daemon=True)
            job["thread"].start()
            return self._public(job)

    def _pump(self, job):
        process = job["process"]
        try:
            for line in process.stdout:
                with self._lock:
                    job["log"].append(line.rstrip("\r\n"))
            code = process.wait()
        except Exception as exc:
            with self._lock:
                job["log"].append(f"Log okunamadı: {exc}")
            code = -1
        with self._lock:
            job["returncode"] = code
            job["ended_at"] = time.time()
            job["status"] = "stopped" if job["stop_requested"] else "succeeded" if code == 0 else "failed"

    @staticmethod
    def _public(job, with_log=True):
        out = {k: job[k] for k in ("id", "kind", "command", "status", "returncode", "started_at", "ended_at")}
        if with_log:
            out["log"] = list(job["log"])
        return out

    def get(self, job_id):
        with self._lock:
            job = self._jobs.get(job_id)
            return self._public(job) if job else None

    def list(self):
        with self._lock:
            return [self._public(job, with_log=False) for job in reversed(list(self._jobs.values()))]

    def active(self):
        return next((job for job in self.list() if job["status"] == "running"), None)

    def stop(self, job_id):
        with self._lock:
            job = self._jobs.get(job_id)
            if not job:
                return None
            if job["status"] != "running":
                return self._public(job)
            job["stop_requested"] = True
        self._killer(job["process"])
        job["thread"].join(timeout=5)
        return self.get(job_id)

    def wait(self, job_id, timeout=10):
        self._jobs[job_id]["thread"].join(timeout=timeout)
        return self.get(job_id)

    def shutdown(self):
        for job in self.list():
            if job["status"] == "running":
                self.stop(job["id"])
