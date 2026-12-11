"""Backends: one class per engine. A backend maps a request to float samples; the server writes the files."""
from __future__ import annotations

import os

from ..protocol import WorkerError


class Result:
    def __init__(self, role: str, samples, rate: int, channels: int):
        self.role, self.samples, self.rate, self.channels = role, samples, rate, channels


def create(meta: dict):
    """Picks the backend for a model. The model's id decides; unknown ids are refused."""
    mid = meta["id"]
    if mid.startswith("selftest"):
        if os.environ.get("PORTAL_MUSIC_SELFTEST") != "1":
            raise WorkerError("engine_error", "the self-test model needs PORTAL_MUSIC_SELFTEST=1")
        from .selftest import SelfTest
        return SelfTest()
    if meta["kind"] == "stems":
        from .demucs_backend import DemucsBackend
        return DemucsBackend()
    if mid.startswith("ace-step"):
        from .acestep_backend import AceStepBackend
        return AceStepBackend()
    raise WorkerError("engine_error", "no backend for model " + mid)
