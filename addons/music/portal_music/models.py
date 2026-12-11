"""Reads and verifies a model folder. model.json holds { id, version, kind, licence_class, sha256, files[], supports }."""
from __future__ import annotations

import hashlib
import json
import os
import re

from .protocol import WorkerError

ID_PATTERN = re.compile(r"^[a-z0-9][a-z0-9._-]{0,63}$")
SHA_PATTERN = re.compile(r"^[0-9a-f]{64}$")
KINDS = ("music", "stems")
_verified: dict[str, str] = {}


def load_model_json(folder: str) -> dict:
    with open(os.path.join(folder, "model.json"), "rb") as f:
        meta = json.loads(f.read().decode("utf-8"))
    if not isinstance(meta, dict):
        raise ValueError("model.json is not an object")
    if not isinstance(meta.get("id"), str) or not ID_PATTERN.match(meta["id"]):
        raise ValueError("bad id")
    if meta.get("kind") not in KINDS:
        raise ValueError("bad kind")
    files = meta.get("files")
    if not isinstance(files, list) or not files or not all(isinstance(n, str) and _plain_relative(n) for n in files):
        raise ValueError("bad files")
    return meta


def _plain_relative(name: str) -> bool:
    if not name or os.path.isabs(name) or ":" in name:
        return False
    parts = name.replace("\\", "/").split("/")
    return all(p not in ("", ".", "..") for p in parts)


def digest_files(folder: str, files: list[str], on_bytes=None) -> str:
    """SHA-256 over the listed files, read in the listed order."""
    h = hashlib.sha256()
    for name in files:
        path = os.path.join(folder, *name.replace("\\", "/").split("/"))
        with open(path, "rb") as f:
            while True:
                block = f.read(8 * 1024 * 1024)
                if not block:
                    break
                h.update(block)
                if on_bytes:
                    on_bytes(len(block))
    return h.hexdigest()


def verify(folder: str, meta: dict, on_bytes=None) -> None:
    """Hashes the weight files once per run of the worker. A mismatch refuses the model."""
    key = os.path.abspath(folder)
    want = str(meta.get("sha256", "")).lower()
    if not SHA_PATTERN.match(want):
        raise WorkerError("engine_error", "model.json has no valid sha256")
    if _verified.get(key) == want:
        return
    got = digest_files(folder, meta["files"], on_bytes)
    if got != want:
        raise WorkerError("engine_error", "the model files do not match their sha256")
    _verified[key] = want


def write_model_json(folder: str, model_id: str, kind: str, licence_class: str, supports: dict, version: str = "1") -> str:
    """Hashes every file in the folder (except model.json) and writes a new model.json. Never overwrites one."""
    names = sorted(
        os.path.relpath(os.path.join(root, n), folder).replace("\\", "/")
        for root, _, ns in os.walk(folder) for n in ns if n != "model.json")
    if not names:
        raise ValueError("the folder has no files")
    meta = {"id": model_id, "version": version, "kind": kind, "licence_class": licence_class,
            "sha256": digest_files(folder, names), "files": names, "supports": supports}
    path = os.path.join(folder, "model.json")
    with open(path, "x", encoding="utf-8") as f:
        json.dump(meta, f, indent=2)
    return path
