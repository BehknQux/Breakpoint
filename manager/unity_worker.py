"""Persistent headless Unity workers using the match JSON-lines protocol."""

import json
import socket
import subprocess
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from queue import SimpleQueue
from threading import Lock
from time import monotonic
from uuid import uuid4


class UnityWorkerError(RuntimeError):
    """Unity failed to start, respond, or run a match."""


class UnityWorker:
    def __init__(
        self,
        exe="Builds/Headless/Breakpoint.exe",
        *,
        time_scale=1.0,
        capture_dt=None,
        kafka="localhost:9092",
        topic="game-events",
        no_kafka=False,
        log_path=None,
        startup_timeout=60.0,
        match_timeout=900.0,
        command_timeout=25.0,
    ):
        exe = Path(exe).resolve()
        if not exe.is_file():
            raise UnityWorkerError(f"Unity executable not found: {exe}")
        self.log_path = Path(log_path or f"Logs/unity-worker-{uuid4().hex}.log").resolve()
        self.log_path.parent.mkdir(parents=True, exist_ok=True)
        self._match_timeout = match_timeout
        self._command_timeout = command_timeout
        self._lock = Lock()
        self._process = None
        self._socket = None
        self._reader = None

        try:
            with socket.socket() as listener:
                listener.bind(("127.0.0.1", 0))
                listener.listen(1)
                port = listener.getsockname()[1]
                args = [
                    str(exe), "-batchmode", "-nographics",
                    "-logFile", str(self.log_path), "--worker-port", str(port),
                    "--time-scale", str(time_scale),
                ]
                if capture_dt is not None:
                    args.extend(["--capture-dt", str(capture_dt)])
                args.extend(["--no-kafka"] if no_kafka else ["--kafka", kafka, "--topic", topic])
                self._process = subprocess.Popen(
                    args, stdin=subprocess.DEVNULL,
                    stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                )
                deadline = monotonic() + startup_timeout
                while self._socket is None:
                    remaining = deadline - monotonic()
                    if remaining <= 0:
                        raise TimeoutError(f"no connection within {startup_timeout:g} seconds")
                    self._check_process()
                    listener.settimeout(min(remaining, 0.2))
                    try:
                        self._socket, _ = listener.accept()
                    except TimeoutError:
                        continue
            self._reader = self._socket.makefile("r", encoding="utf-8")
        except BaseException as exc:
            self._shutdown()
            if isinstance(exc, OSError):
                raise self._error("startup", exc) from exc
            raise

    def _error(self, action, reason):
        return UnityWorkerError(f"Unity worker {action}: {reason} (log: {self.log_path})")

    def _check_process(self):
        exit_code = self._process.poll()
        if exit_code is not None:
            raise OSError(f"Unity exited with code {exit_code}")

    def _exchange(self, payload, action, timeout, *, command=None, match_id=None):
        if self._socket is None:
            raise self._error(action, "worker is closed")
        message = json.dumps(payload, ensure_ascii=False, allow_nan=False) + "\n"
        try:
            self._check_process()
            self._socket.settimeout(timeout)
            self._socket.sendall(message.encode("utf-8"))
            line = self._reader.readline()
            if not line.endswith("\n"):
                self._check_process()
                raise OSError("connection closed before a complete response")
            response = json.loads(line)
            if not isinstance(response, dict):
                raise ValueError("response must be a JSON object")
            if response.get("ok") is False:
                raise self._error(action, response.get("error", "request rejected"))
            if command and (response.get("cmd") != command or response.get("ok") is not True):
                raise ValueError(f"expected acknowledgment for {command}")
            if not command and response.get("match_id") != match_id:
                raise ValueError(f"unexpected match_id {response.get('match_id')!r}")
            return response
        except TimeoutError as exc:
            self._shutdown()
            raise self._error(action, f"timed out after {timeout:g} seconds") from exc
        except (OSError, ValueError) as exc:
            self._shutdown()
            raise self._error(action, exc) from exc

    def run_match(self, spec: dict) -> dict:
        match_id = spec["match_id"]
        with self._lock:
            return self._exchange(spec, f"match {match_id}", self._match_timeout, match_id=match_id)

    def flush(self) -> dict:
        with self._lock:
            return self._exchange({"cmd": "flush"}, "flush", self._command_timeout, command="flush")

    def _shutdown(self, *, graceful=False):
        if self._reader is not None:
            self._reader.close()
            self._reader = None
        if self._socket is not None:
            self._socket.close()
            self._socket = None
        if self._process is not None:
            if self._process.poll() is None:
                if not graceful:
                    self._process.terminate()
                try:
                    self._process.wait(timeout=5)
                except subprocess.TimeoutExpired:
                    self._process.kill()
                    self._process.wait()
            self._process = None

    def close(self):
        with self._lock:
            graceful = False
            try:
                if self._socket is not None:
                    self._exchange({"cmd": "quit"}, "quit", self._command_timeout, command="quit")
                    graceful = True
            except UnityWorkerError:
                pass
            finally:
                self._shutdown(graceful=graceful)

    def __enter__(self):
        return self

    def __exit__(self, *_):
        self.close()


class UnityWorkerPool:
    def __init__(self, n_workers: int, exe="Builds/Headless/Breakpoint.exe", **worker_options):
        if n_workers < 1:
            raise ValueError("n_workers must be at least 1")
        self._lock = Lock()
        self._executor = ThreadPoolExecutor(max_workers=n_workers)
        self._available = SimpleQueue()
        self._closed = False
        starts = []
        try:
            for _ in range(n_workers):
                starts.append(self._executor.submit(UnityWorker, exe, **worker_options))
            self._workers = [start.result() for start in starts]
        except BaseException:
            self._executor.shutdown(wait=True, cancel_futures=True)
            for start in starts:
                if not start.cancelled() and start.exception() is None:
                    start.result().close()
            raise
        for worker in self._workers:
            self._available.put(worker)

    def _run_match(self, spec):
        worker = self._available.get()
        try:
            return worker.run_match(spec)
        finally:
            self._available.put(worker)

    def _collect(self, futures):
        try:
            return [future.result() for future in futures]
        except BaseException:
            for future in futures:
                future.cancel()
            self._close_all()
            raise

    def _check_open(self):
        if self._closed:
            raise UnityWorkerError("Unity worker pool is closed")

    def run_matches(self, specs: list[dict]) -> list[dict]:
        with self._lock:
            self._check_open()
            return self._collect([self._executor.submit(self._run_match, spec) for spec in specs])

    def flush_all(self) -> list[dict]:
        with self._lock:
            self._check_open()
            return self._collect([self._executor.submit(worker.flush) for worker in self._workers])

    def _close_all(self):
        if not self._closed:
            self._closed = True
            closes = [self._executor.submit(worker.close) for worker in self._workers]
            self._executor.shutdown(wait=True)
            for close in closes:
                close.result()

    def close_all(self):
        with self._lock:
            self._close_all()

    def __enter__(self):
        return self

    def __exit__(self, *_):
        self.close_all()
