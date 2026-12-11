"""Torch and device facts. Torch is imported lazily so the self-test backend and the protocol work without it."""
from __future__ import annotations

import os


def device_name() -> str:
    return os.environ.get("PORTAL_VISION_DEVICE", "cuda").strip().lower() or "cuda"


def probe() -> dict:
    try:
        import torch  # noqa: PLC0415
    except Exception as exc:  # torch missing or broken
        return {"ok": False, "reason": "torch_missing", "detail": type(exc).__name__}
    want = device_name()
    info = {"torch": getattr(torch, "__version__", "?"), "device": want}
    if want == "cuda":
        if not torch.cuda.is_available():
            return {"ok": False, "reason": "no_cuda", **info}
        free, total = torch.cuda.mem_get_info()
        return {"ok": True, "free_vram_bytes": int(free), "total_vram_bytes": int(total), **info}
    return {"ok": True, **info}


def free_vram_bytes():
    try:
        import torch  # noqa: PLC0415
        if device_name() == "cuda" and torch.cuda.is_available():
            return int(torch.cuda.mem_get_info()[0])
    except Exception:
        pass
    return None


def release_memory() -> None:
    try:
        import gc
        gc.collect()
        import torch  # noqa: PLC0415
        if torch.cuda.is_available():
            torch.cuda.empty_cache()
    except Exception:
        pass
