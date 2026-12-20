"""`python -m ui.server [--host 127.0.0.1] [--port 8000]`"""

import argparse
import json
import math
from contextlib import asynccontextmanager
from pathlib import Path
from urllib.parse import urlsplit

import numpy as np
import pandas as pd
from fastapi import FastAPI, HTTPException, Request
from fastapi.responses import FileResponse, JSONResponse
from fastapi.staticfiles import StaticFiles
from starlette.middleware.trustedhost import TrustedHostMiddleware

from .data_loader import DataStore
from .job_runner import JobBusy, JobError, JobRunner

ROOT = Path(__file__).resolve().parent.parent
STATIC = Path(__file__).resolve().parent / "static"
LOCAL_HOSTS = ["127.0.0.1", "localhost"]


def clean(value):
    """NaN/Infinity/NA -> None, numpy türleri -> Python türleri."""
    if value is None or isinstance(value, (str, bool, int)):
        return value
    if isinstance(value, float):
        return float(value) if math.isfinite(value) else None
    if isinstance(value, dict):
        return {str(k): clean(v) for k, v in value.items()}
    if isinstance(value, (list, tuple, set, np.ndarray)):
        return [clean(v) for v in value]
    if isinstance(value, np.generic):
        return clean(value.item())
    if value is pd.NA or value is pd.NaT:
        return None
    return str(value)


class CleanJSONResponse(JSONResponse):
    def render(self, content):
        return json.dumps(clean(content), ensure_ascii=False, allow_nan=False,
                          separators=(",", ":")).encode("utf-8")


def create_app(root=ROOT, runner=None, allowed_hosts=None):
    root = Path(root).resolve()
    store = DataStore(root)
    runner = runner or JobRunner(root)

    @asynccontextmanager
    async def lifespan(app):
        yield
        runner.shutdown()

    app = FastAPI(title="Breakpoint Kontrol Odası", lifespan=lifespan, docs_url=None, redoc_url=None,
                  openapi_url=None)
    app.state.store, app.state.runner = store, runner
    # DNS rebinding'e karşı: yerelde çalışırken yalnız yerel Host başlıkları kabul edilir.
    app.add_middleware(TrustedHostMiddleware, allowed_hosts=allowed_hosts or LOCAL_HOSTS)

    def reply(content, status=200):
        return CleanJSONResponse(content, status_code=status)

    def found(content, what):
        if content is None:
            raise HTTPException(404, f"{what} bulunamadı")
        return reply(content)

    def check_origin(request):
        """Başka bir web sayfasının iş başlatmasını/durdurmasını engeller."""
        origin = request.headers.get("origin")
        if origin and urlsplit(origin).netloc != request.headers.get("host"):
            raise HTTPException(403, "Farklı kaynaktan istek reddedildi")
        if not request.headers.get("content-type", "").startswith("application/json"):
            raise HTTPException(415, "Content-Type application/json olmalı")

    @app.get("/api/health")
    def health():
        return reply({**store.health(), "active_job": runner.active()})

    @app.get("/api/overview")
    def overview():
        return reply(store.overview())

    @app.get("/api/worlds")
    def worlds():
        return reply(store.list_worlds())

    @app.get("/api/worlds/{world_id}")
    def world(world_id: str):
        return found(store.world_detail(world_id), "Dünya")

    @app.get("/api/worlds/{world_id}/players/{player_id}")
    def player(world_id: str, player_id: str):
        return found(store.player_detail(world_id, player_id), "Oyuncu")

    @app.get("/api/diagnostics")
    def diagnostics():
        return reply(store.diagnostics())

    @app.get("/api/models")
    def models():
        return reply(store.models_view())

    @app.get("/api/config")
    def config():
        return reply(store.config_view())

    @app.post("/api/refresh")
    def refresh(request: Request):
        check_origin(request)
        store.clear()
        return reply({"ok": True})

    @app.get("/api/jobs")
    def jobs():
        return reply(runner.list())

    @app.get("/api/jobs/{job_id}")
    def job(job_id: int):
        return found(runner.get(job_id), "İş")

    @app.post("/api/jobs")
    async def start_job(request: Request):
        check_origin(request)
        try:
            body = await request.json()
            if not isinstance(body, dict):
                raise JobError("İstek gövdesi bir nesne olmalı")
            return reply(runner.start(body.get("kind"), body.get("params")), 201)
        except JobBusy as exc:
            raise HTTPException(409, str(exc)) from exc
        except ValueError as exc:
            raise HTTPException(400, str(exc)) from exc

    @app.post("/api/jobs/{job_id}/stop")
    def stop_job(job_id: int, request: Request):
        check_origin(request)
        return found(runner.stop(job_id), "İş")

    @app.get("/")
    def index():
        return FileResponse(STATIC / "index.html")

    app.mount("/static", StaticFiles(directory=STATIC), name="static")
    app.mount("/report-files", StaticFiles(directory=root / "reports", check_dir=False), name="reports")
    return app


def main(argv=None):
    import uvicorn

    parser = argparse.ArgumentParser(description="Breakpoint yerel web arayüzü")
    parser.add_argument("--host", default="127.0.0.1")
    parser.add_argument("--port", type=int, default=8000)
    args = parser.parse_args(argv)
    local = args.host in LOCAL_HOSTS
    if not local:
        print("UYARI: sunucu ağa açık ve kimlik doğrulaması yok; erişen herkes iş başlatabilir.")
    print(f"Breakpoint Kontrol Odası: http://{args.host}:{args.port}")
    uvicorn.run(create_app(allowed_hosts=None if local else ["*"]), host=args.host, port=args.port)


if __name__ == "__main__":
    main()
