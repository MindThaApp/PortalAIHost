from __future__ import annotations

import os

from ..protocol import WorkerError


def create(meta: dict):
    engine = meta["engine"]
    if engine == "selftest":
        if os.environ.get("PORTAL_VISION_SELFTEST") != "1":
            raise WorkerError("engine_error", "the self-test model needs PORTAL_VISION_SELFTEST=1")
        from .selftest import SelfTest
        return SelfTest()
    if engine == "transformers":
        from .vlm import VlmCaption
        return VlmCaption()
    if engine == "rapidocr":
        from .rapid import RapidOcr
        return RapidOcr()
    raise WorkerError("engine_error", "no backend for " + engine)


def open_image(path: str):
    """Opens a picture read-only and returns an RGB PIL image with its orientation applied."""
    try:
        from PIL import Image, ImageOps  # noqa: PLC0415
    except Exception:
        raise WorkerError("engine_missing", "Pillow is not installed")
    try:
        with Image.open(path) as im:
            im.load()
            return ImageOps.exif_transpose(im).convert("RGB")
    except Exception:
        raise WorkerError("decode_failed", "the picture could not be read")
