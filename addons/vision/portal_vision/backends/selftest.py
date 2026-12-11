"""Self-test backend (no model, no torch): fixed answers. Tests only (PORTAL_VISION_SELFTEST=1)."""
from __future__ import annotations

import os
import time

from ..protocol import WorkerError


class SelfTest:
    def load(self, meta, folder, job):
        pass

    def unload(self):
        pass

    def run(self, req: dict, job) -> dict:
        path = req["image"]
        if not os.path.isfile(path):
            raise WorkerError("decode_failed", "no such picture")
        name = os.path.basename(path)
        if "hang" in name:
            time.sleep(60)
        if "slow" in name:
            for _ in range(50):
                time.sleep(0.1)
                job.check()
        if "fail" in name:
            raise WorkerError("engine_error", "self-test failure")
        if req["op"] == "caption":
            return {"text": ("A detailed test picture. " if req.get("style") == "detailed" else "") + "A test picture."
                    + (" lang=" + req["language"] if req.get("language") else "")}
        return {"lines": [{"text": "HELLO", "box": [1.0, 2.0, 30.0, 10.0]}, {"text": "WORLD", "box": [1.0, 20.0, 31.0, 10.0]}]}
