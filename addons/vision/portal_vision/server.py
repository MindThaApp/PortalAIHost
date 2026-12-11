"""stdio JSON-lines server. Opens pictures read-only; writes no files at all."""
from __future__ import annotations

import json
import os
import queue
import sys
import threading
import traceback

from . import models, runtime
from .backends import create
from .protocol import Cancelled, Job, WorkerError, emit

OPS = ("caption", "ocr")
KNOWN_CODES = ("engine_error", "engine_missing", "insufficient_memory", "decode_failed", "unsupported_media", "request_too_large", "model_not_installed")

_cancel = threading.Event()
_backend = None
_backend_key = None


def run_request(cmd: dict) -> dict:
    global _backend, _backend_key
    job = Job(_cancel)
    image = cmd.get("image")
    if not isinstance(image, str) or not os.path.isfile(image):
        raise WorkerError("decode_failed", "the picture is missing")
    folder = cmd.get("model_dir")
    if not isinstance(folder, str) or not os.path.isdir(folder):
        raise WorkerError("model_not_installed", "the model folder is missing")
    meta = models.load_model_json(folder)
    if meta["id"] != cmd.get("model") or meta["task"] != cmd["op"]:
        raise WorkerError("model_not_installed", "the model folder does not match the request")
    models.verify(folder, meta)
    key = (folder, meta["id"])
    if _backend is None or _backend_key != key:
        if _backend is not None:
            _backend.unload()
        _backend = create(meta)
        _backend_key = key
    _backend.load(meta, folder, job)
    job.check()
    return _backend.run(cmd, job)


def handle(cmd: dict) -> None:
    try:
        emit({"event": "result", **run_request(cmd)})
    except Cancelled:
        emit({"event": "cancelled"})
    except WorkerError as exc:
        print(f"request failed: {exc.code}: {exc}", file=sys.stderr)
        emit({"event": "error", "code": exc.code if exc.code in KNOWN_CODES else "engine_error", "message": "failed"})
    except MemoryError:
        emit({"event": "error", "code": "insufficient_memory", "message": "out of memory"})
    except Exception:
        traceback.print_exc(file=sys.stderr)
        emit({"event": "error", "code": "engine_error", "message": "failed"})


def serve() -> int:
    global _backend, _backend_key
    emit({"event": "ready", "version": 1})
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
                handle(cmd)
            finally:
                busy.clear()

    threading.Thread(target=worker, daemon=True).start()
    for line in sys.stdin:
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
                if _backend is not None:
                    _backend.unload()
                _backend, _backend_key = None, None
                runtime.release_memory()
                emit({"event": "unloaded"})
        elif op in OPS:
            jobs.put(cmd)
        else:
            emit({"event": "error", "code": "engine_error", "message": "unknown op"})
    _cancel.set()
    jobs.put(None)
    return 0


def main() -> int:
    argv = sys.argv[1:]
    if argv and argv[0] == "describe":
        # python -m portal_vision describe <folder> <id> <caption|ocr> <transformers|rapidocr> <licence_class>
        folder, mid, task, engine, licence = argv[1:6]
        print(models.write_model_json(folder, mid, task, engine, licence))
        return 0
    sys.stdout.reconfigure(encoding="utf-8", newline="\n")
    return serve()
