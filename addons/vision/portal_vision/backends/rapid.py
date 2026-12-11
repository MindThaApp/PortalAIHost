"""OCR with RapidOCR (PP-OCR models through onnxruntime; Apache-2.0). Gives lines with boxes in reading order."""
from __future__ import annotations

from ..protocol import WorkerError
from . import open_image


class RapidOcr:
    def __init__(self):
        self._engine = None

    def load(self, meta, folder, job):
        if self._engine is not None:
            return
        try:
            from rapidocr_onnxruntime import RapidOCR  # noqa: PLC0415
        except Exception as exc:
            raise WorkerError("engine_missing", "rapidocr is not installed: " + type(exc).__name__)
        try:
            self._engine = RapidOCR()
        except Exception as exc:
            raise WorkerError("engine_error", "the OCR engine did not load: " + type(exc).__name__)

    def unload(self):
        self._engine = None

    def run(self, req: dict, job) -> dict:
        import numpy as np  # noqa: PLC0415

        image = open_image(req["image"])
        job.check()
        try:
            result, _ = self._engine(np.asarray(image)[:, :, ::-1])  # RapidOCR takes BGR
        except MemoryError:
            raise WorkerError("insufficient_memory", "out of memory")
        except Exception as exc:
            raise WorkerError("engine_error", "OCR failed: " + type(exc).__name__)
        lines = []
        for box, text, _score in result or []:
            xs, ys = [p[0] for p in box], [p[1] for p in box]
            x, y = min(xs), min(ys)
            lines.append({"text": str(text), "box": [float(x), float(y), float(max(xs) - x), float(max(ys) - y)]})
        lines.sort(key=lambda l: (round(l["box"][1] / max(8.0, l["box"][3])), l["box"][0]))  # rows, then left to right
        return {"lines": lines}
