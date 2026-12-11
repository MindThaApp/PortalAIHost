"""Shared bits of the worker protocol: events on stdout (one JSON object per line), commands on stdin."""
from __future__ import annotations

import json
import sys
import threading

_out_lock = threading.Lock()


def emit(event: dict) -> None:
    with _out_lock:
        sys.stdout.write(json.dumps(event, separators=(",", ":")) + "\n")
        sys.stdout.flush()


class Cancelled(Exception):
    pass


class WorkerError(Exception):
    """A failure with a stable code (engine_error, insufficient_memory, ...). The message stays in the add-on's own log."""

    def __init__(self, code: str, message: str):
        super().__init__(message)
        self.code = code


class Job:
    """One running job: reports progress as (stage, fraction) and raises Cancelled once cancel was asked."""

    def __init__(self, cancel: threading.Event):
        self._cancel = cancel

    def check(self) -> None:
        if self._cancel.is_set():
            raise Cancelled()

    def progress(self, stage: str, fraction: float, output: int = 0) -> None:
        self.check()
        emit({"event": "progress", "stage": stage, "fraction": max(0.0, min(1.0, float(fraction))), "output": int(output)})
