"""stdio JSON-lines server. Reads sources only from the copy the Host put in work_dir; writes only new float WAV files there."""
from __future__ import annotations

import json
import math
import os
import queue
import sys
import threading
import traceback

from . import models, runtime, wavio
from .backends import create
from .protocol import Cancelled, Job, WorkerError, emit

JOB_OPS = ("generate", "extend", "loop", "remake", "separate")
KNOWN_CODES = ("engine_error", "engine_missing", "insufficient_memory")

_cancel = threading.Event()
_backend = None
_backend_key = None


def _plain_file_name(name: str) -> bool:
    return bool(name) and name == os.path.basename(name) and name not in (".", "..")


def _in_work_dir(work_dir: str, path: str) -> bool:
    root = os.path.realpath(work_dir)
    p = os.path.realpath(path)
    return p == root or p.startswith(root + os.sep)


def _check_request(cmd: dict) -> None:
    work = cmd.get("work_dir")
    if not isinstance(work, str) or not os.path.isdir(work):
        raise WorkerError("engine_error", "work_dir is missing")
    src = cmd.get("source")
    if src is not None and (not isinstance(src, str) or not _in_work_dir(work, src)):
        raise WorkerError("engine_error", "the source is outside the work folder")
    if cmd.get("op") == "remake" and src is None:
        raise WorkerError("engine_error", "source is missing")
    strength = cmd.get("strength")
    if strength is not None and (
        isinstance(strength, bool)
        or not isinstance(strength, (int, float))
        or not math.isfinite(float(strength))
        or not (0.0 <= float(strength) <= 1.0)
    ):
        raise WorkerError("engine_error", "bad strength")
    if cmd.get("op") == "separate" and not cmd.get("stems"):
        raise WorkerError("engine_error", "no stems asked for")
    if not isinstance(cmd.get("roles"), list) or not cmd["roles"]:
        raise WorkerError("engine_error", "no roles")


def run_job(cmd: dict) -> None:
    global _backend, _backend_key
    job = Job(_cancel)
    _check_request(cmd)
    folder = cmd.get("model_dir")
    if not isinstance(folder, str) or not os.path.isdir(folder):
        raise WorkerError("engine_missing", "the model folder is missing")
    meta = models.load_model_json(folder)
    if meta["id"] != cmd.get("model"):
        raise WorkerError("engine_error", "the model folder does not match the model")
    job.progress("loading", 0.0)
    free = runtime.free_vram_bytes()
    need = int(cmd.get("need_vram_bytes") or 0)
    if free is not None and need and free < need:
        raise WorkerError("insufficient_memory", f"{free} bytes of VRAM free")
    total = sum(os.path.getsize(os.path.join(folder, *n.replace("\\", "/").split("/"))) for n in meta["files"])
    done = {"n": 0}

    def hashed(n):
        done["n"] += n
        job.progress("loading", 0.1 * done["n"] / max(1, total))

    models.verify(folder, meta, hashed)
    key = (folder, meta["id"])
    if _backend is None or _backend_key != key:
        if _backend is not None:
            _backend.unload()
        _backend = create(meta)
        _backend_key = key
    _backend.load(meta, folder, job)
    results = _backend.run({**cmd, "model_dir": folder}, job)
    job.progress("saving", 0.0)
    work = cmd["work_dir"]
    for i, r in enumerate(results):
        job.check()
        name = f"w_{cmd['job']}_{i + 1}.wav"
        if not _plain_file_name(name):
            raise WorkerError("engine_error", "bad job id")
        path = os.path.join(work, name)
        wavio.limit_peak(r.samples, 0.98)
        wavio.write_wav(path, r.samples, r.rate, r.channels)
        emit({"event": "output", "role": r.role, "file": name})
    emit({"event": "done"})


def handle_job(cmd: dict) -> None:
    try:
        run_job(cmd)
    except Cancelled:
        emit({"event": "cancelled"})
    except WorkerError as exc:
        print(f"job failed: {exc.code}: {exc}", file=sys.stderr)
        emit({"event": "error", "code": exc.code if exc.code in KNOWN_CODES else "engine_error", "message": "failed"})
    except MemoryError:
        emit({"event": "error", "code": "insufficient_memory", "message": "out of memory"})
    except Exception:
        traceback.print_exc(file=sys.stderr)  # stack only; request fields (prompts, lyrics) are never printed
        emit({"event": "error", "code": "engine_error", "message": "failed"})


def unload() -> None:
    global _backend, _backend_key
    if _backend is not None:
        _backend.unload()
    _backend, _backend_key = None, None
    runtime.release_memory()
    emit({"event": "unloaded"})


def serve() -> int:
    emit({"event": "ready", "version": 2, "ops": list(JOB_OPS)})
    jobs: "queue.Queue" = queue.Queue()
    busy = threading.Event()

    def worker():
        while True:
            cmd = jobs.get()
            if cmd is None:
                return
            busy.set()
            _cancel.clear()
            try:
                handle_job(cmd)
            finally:
                busy.clear()

    t = threading.Thread(target=worker, daemon=True)
    t.start()
    for line in sys.stdin:
        line = line.strip()
        if not line:
            continue
        try:
            cmd = json.loads(line)
        except ValueError:
            continue
        if not isinstance(cmd, dict):
            continue
        op = cmd.get("op")
        if op == "quit":
            break
        if op == "cancel":
            _cancel.set()
        elif op == "probe":
            emit({"event": "probe", **runtime.probe()})
        elif op == "unload":
            if busy.is_set():
                emit({"event": "error", "code": "engine_error", "message": "busy"})
            else:
                unload()
        elif op in JOB_OPS:
            jobs.put(cmd)
        else:
            emit({"event": "error", "code": "engine_error", "message": "unknown op"})
    _cancel.set()
    jobs.put(None)
    return 0


def main() -> int:
    argv = sys.argv[1:]
    if argv and argv[0] == "describe":
        # python -m portal_music describe <folder> <id> <music|stems> <licence_class> [supports json]
        folder, mid, kind, licence = argv[1:5]
        supports = json.loads(argv[5]) if len(argv) > 5 else {}
        print(models.write_model_json(folder, mid, kind, licence, supports))
        return 0
    sys.stdout.reconfigure(encoding="utf-8", newline="\n")
    return serve()
