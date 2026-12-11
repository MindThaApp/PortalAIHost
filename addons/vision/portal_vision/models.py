"""Reads and verifies a model folder. model.json: { id, version, task, licence_class, engine, sha256, files[], languages? }."""
from __future__ import annotations

import hashlib
import json
import os
import re

from .protocol import WorkerError

ID_PATTERN = re.compile(r"^[a-z0-9][a-z0-9._-]{0,63}$")
SHA_PATTERN = re.compile(r"^[0-9a-f]{64}$")
TASKS = ("caption", "ocr")
ENGINES = ("transformers", "rapidocr", "selftest")
_verified: dict[str, str] = {}


def plain_relative(name) -> bool:
    if not isinstance(name, str) or not name or os.path.isabs(name) or ":" in name:
        return False
    return all(p not in ("", ".", "..") for p in name.replace("\\", "/").split("/"))


def load_model_json(folder: str) -> dict:
    with open(os.path.join(folder, "model.json"), "rb") as f:
        meta = json.loads(f.read().decode("utf-8"))
    if not isinstance(meta, dict) or not isinstance(meta.get("id"), str) or not ID_PATTERN.match(meta["id"]):
        raise ValueError("bad id")
    if meta.get("task") not in TASKS or meta.get("engine") not in ENGINES:
        raise ValueError("bad task or engine")
    files = meta.get("files", [])
    if not isinstance(files, list) or not all(plain_relative(n) for n in files):
        raise ValueError("bad files")
    if meta["engine"] == "transformers" and not files:
        raise ValueError("a transformers model lists its files")
    return meta


def digest_files(folder: str, files: list, on_bytes=None) -> str:
    h = hashlib.sha256()
    for name in files:
        with open(os.path.join(folder, *name.replace("\\", "/").split("/")), "rb") as f:
            while True:
                block = f.read(8 * 1024 * 1024)
                if not block:
                    break
                h.update(block)
                if on_bytes:
                    on_bytes(len(block))
    return h.hexdigest()


def verify(folder: str, meta: dict) -> None:
    """Hashes the listed weight files once per run. Models that ship inside their pip package list no files and need no hash."""
    files = meta.get("files", [])
    if not files:
        return
    key = os.path.abspath(folder)
    want = str(meta.get("sha256", "")).lower()
    if not SHA_PATTERN.match(want):
        raise WorkerError("engine_error", "model.json has no valid sha256")
    if _verified.get(key) == want:
        return
    if digest_files(folder, files) != want:
        raise WorkerError("engine_error", "the model files do not match their sha256")
    _verified[key] = want


def write_model_json(folder: str, model_id: str, task: str, engine: str, licence_class: str, version: str = "1") -> str:
    """Hashes every file in the folder (except model.json) and writes a new model.json. Never overwrites one."""
    names = sorted(os.path.relpath(os.path.join(r, n), folder).replace("\\", "/")
                   for r, _, ns in os.walk(folder) for n in ns if n != "model.json")
    meta = {"id": model_id, "version": version, "task": task, "engine": engine, "licence_class": licence_class,
            "sha256": digest_files(folder, names) if names else "", "files": names}
    path = os.path.join(folder, "model.json")
    with open(path, "x", encoding="utf-8") as f:
        json.dump(meta, f, indent=2)
    return path
