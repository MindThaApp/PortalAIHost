"""Self-test backend: writes seeded tones, no model and no torch. Used by tests only (PORTAL_MUSIC_SELFTEST=1)."""
from __future__ import annotations

import math
import time
from array import array

from .. import wavio
from ..protocol import WorkerError
from . import Result

RATE = 8000


def _tone(seconds: float, seed: int, shift: int = 0):
    freq = 220.0 + ((seed + shift) % 12) * 20.0
    n = int(RATE * seconds)
    out = array("f")
    for i in range(n):
        v = 0.4 * math.sin(2 * math.pi * freq * i / RATE)
        out.append(v)
        out.append(v)
    return out


class SelfTest:
    def load(self, meta, folder, job):
        job.progress("loading", 1.0)

    def unload(self):
        pass

    def run(self, req: dict, job) -> list:
        prompt = req.get("prompt") or ""
        if "__fail__" in prompt:
            raise WorkerError("engine_error", "self-test failure")
        if "__oom__" in prompt:
            raise WorkerError("insufficient_memory", "self-test out of memory")
        if "__hang__" in prompt:
            time.sleep(60)
        op = req["op"]
        job.progress("preparing", 1.0)
        if op == "separate":
            src_rate, ch, data = wavio.read_wav(req["source"])
            data = wavio.to_stereo(data, ch)
            results = []
            stems = req["stems"]
            for i, name in enumerate(stems):
                job.progress("separating", i / len(stems), i)
                part = array("f", (v * (0.5 if j % 2 == 0 else 0.25) for j, v in enumerate(data)))
                results.append(Result(name, part, src_rate, 2))
            job.progress("separating", 1.0)
            return results
        stage = "generating"
        seconds = float(req["duration_s"])
        remake_src = None
        remake_strength = 0.5
        if op == "loop":
            bars, bpm = int(req.get("bars") or 4), float(req.get("bpm") or 120)
            seconds = bars * 4 * 60.0 / bpm
        elif op == "remake":
            src_rate, ch, src = wavio.read_wav(req["source"])
            seconds = wavio.duration_s(src, src_rate, ch)
            remake_src = (src_rate, wavio.to_stereo(src, ch))
            remake_strength = min(0.95, 0.5 if req.get("strength") is None else float(req["strength"]))
        results = []
        roles = req["roles"]
        for i, role in enumerate(roles):
            steps = 4
            for s in range(steps):
                if "__slow__" in prompt:
                    time.sleep(0.2)
                job.progress(stage, (s + 1) / steps, i)
            samples = _tone(seconds, int(req.get("seed") or 0), i)
            if op == "remake" and remake_src is not None:
                src_rate, src_stereo = remake_src
                src_frames = len(src_stereo) // 2
                frames = len(samples) // 2
                if src_frames > 0:
                    for f in range(frames):
                        sf = min(src_frames - 1, int(f * src_rate / RATE))
                        samples[f * 2] = remake_strength * src_stereo[sf * 2] + (1.0 - remake_strength) * samples[f * 2]
                        samples[f * 2 + 1] = remake_strength * src_stereo[sf * 2 + 1] + (1.0 - remake_strength) * samples[f * 2 + 1]
            if op == "extend":
                rate, ch, src = wavio.read_wav(req["source"])
                src = wavio.to_stereo(src, ch)
                samples = array("f", src) + samples
            if op == "loop":
                samples = wavio.make_loop(samples, RATE, 2)
            results.append(Result(role, samples, RATE, 2))
        return results
