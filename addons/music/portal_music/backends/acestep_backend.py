"""ACE-Step (text to music) through its Python pipeline. Personal build only: the weights are non-commercial.

UNVERIFIED against a real checkpoint on this repository's test PC: the call below follows the pipeline's public
arguments. First real run is the owner's smoke test (docs/design/music-stems.md section 10).
"""
from __future__ import annotations

import os
import tempfile

from .. import runtime, wavio
from ..protocol import WorkerError
from . import Result

RATE = 44100
MAX_REMAKE_STRENGTH = 0.95  # At 60 infer_step, 0.95 leaves 3 refinement steps so the prompt is never skipped.


class AceStepBackend:
    def __init__(self):
        self._pipe = None
        self._folder = None

    def load(self, meta, folder, job):
        if self._pipe is not None and self._folder == folder:
            return
        self.unload()
        job.progress("loading", 0.1)
        try:
            from acestep.pipeline_ace_step import ACEStepPipeline  # noqa: PLC0415
        except Exception as exc:
            raise WorkerError("engine_missing", "ace-step is not installed: " + type(exc).__name__)
        free = runtime.free_vram_bytes()
        offload = free is not None and free < 8 * 1024**3  # tight on memory: keep weights on the processor between steps
        try:
            self._pipe = ACEStepPipeline(checkpoint_dir=folder, dtype="bfloat16", torch_compile=False,
                                         cpu_offload=offload, overlapped_decode=offload)
        except MemoryError:
            raise WorkerError("insufficient_memory", "out of memory while loading")
        except Exception as exc:
            if "out of memory" in str(exc).lower():
                runtime.release_memory()
                raise WorkerError("insufficient_memory", "out of memory while loading")
            raise WorkerError("engine_error", "the pipeline did not load: " + type(exc).__name__)
        self._folder = folder
        job.progress("loading", 1.0)

    def unload(self):
        self._pipe = None
        self._folder = None
        runtime.release_memory()

    @staticmethod
    def _prompt(req: dict) -> str:
        parts = [(req.get("prompt") or "").strip()]
        if req.get("bpm"):
            parts.append(f"{int(round(float(req['bpm'])))} BPM")
        if req.get("key"):
            parts.append(str(req["key"]))
        return ", ".join(p for p in parts if p)

    def run(self, req: dict, job) -> list:
        op = req["op"]
        pipe = self._pipe
        lyrics = "[instrumental]" if req.get("instrumental", True) or not req.get("lyrics") else req["lyrics"]
        seconds = float(req["duration_s"])
        kwargs = {}
        if op == "loop":
            bars, bpm = int(req.get("bars") or 4), float(req.get("bpm") or 120)
            seconds = bars * 4 * 60.0 / bpm
        elif op == "extend":
            src_s = wavio.wav_duration_s(req["source"])
            kwargs = {"task": "extend", "src_audio_path": req["source"], "repaint_start": src_s, "repaint_end": src_s + seconds}
            seconds = src_s + seconds
        elif op == "remake":
            seconds = float(req["duration_s"]) if req.get("duration_s") else wavio.wav_duration_s(req["source"])
            strength = 0.5 if req.get("strength") is None else float(req["strength"])
            kwargs = {
                "task": "audio2audio",
                "audio2audio_enable": True,
                "ref_audio_input": req["source"],
                "ref_audio_strength": min(strength, MAX_REMAKE_STRENGTH),
            }
        job.progress("preparing", 1.0)
        results = []
        roles = req["roles"]
        for i, role in enumerate(roles):
            job.progress("generating", 0.0, i)
            seed = int(req.get("seed") or 0) + i
            with tempfile.TemporaryDirectory(dir=req["work_dir"], prefix="ace_") as tmp:
                target = os.path.join(tmp, "out.wav")
                try:
                    out = pipe(audio_duration=seconds, prompt=self._prompt(req), lyrics=lyrics, infer_step=60, guidance_scale=15.0,
                               scheduler_type="euler", cfg_type="apg", omega_scale=10.0, manual_seeds=str(seed), batch_size=1,
                               save_path=target, format="wav", **kwargs)
                except MemoryError:
                    raise WorkerError("insufficient_memory", "out of memory")
                except Exception as exc:
                    if "out of memory" in str(exc).lower():
                        runtime.release_memory()
                        raise WorkerError("insufficient_memory", "out of memory")
                    raise WorkerError("engine_error", "generation failed: " + type(exc).__name__)
                path = out[0] if isinstance(out, (list, tuple)) and out and isinstance(out[0], str) else target
                if not os.path.exists(path):
                    raise WorkerError("engine_error", "the pipeline wrote no file")
                rate, ch, samples = wavio.read_wav(path)
            samples = wavio.to_stereo(samples, ch)
            if op == "loop":
                samples = wavio.make_loop(samples, rate, 2)
            results.append(Result(role, samples, rate, 2))
            job.progress("generating", 1.0, i)
        return results
