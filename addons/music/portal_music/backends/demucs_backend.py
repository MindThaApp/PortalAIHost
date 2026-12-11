"""Demucs 4 and 6 stems (htdemucs, htdemucs_6s). The weights are non-commercial: personal build only.

The model folder holds the demucs repository layout (a <name>.yaml and the .th files) named by model.json.
UNVERIFIED against real weights here; the first real run is the owner's smoke test.
"""
from __future__ import annotations

from pathlib import Path

from .. import runtime, wavio
from ..protocol import Cancelled, WorkerError
from . import Result


class DemucsBackend:
    def __init__(self):
        self._model = None
        self._folder = None

    def load(self, meta, folder, job):
        if self._model is not None and self._folder == folder:
            return
        self.unload()
        job.progress("loading", 0.1)
        try:
            import torch  # noqa: PLC0415
            from demucs.pretrained import get_model  # noqa: PLC0415
        except Exception as exc:
            raise WorkerError("engine_missing", "demucs is not installed: " + type(exc).__name__)
        try:
            model = get_model(meta["id"], repo=Path(folder))
            device = runtime.device_name()
            model.to(device if device != "cuda" or torch.cuda.is_available() else "cpu")
            model.eval()
        except MemoryError:
            raise WorkerError("insufficient_memory", "out of memory while loading")
        except Exception as exc:
            raise WorkerError("engine_error", "the model did not load: " + type(exc).__name__)
        self._model, self._folder = model, folder
        job.progress("loading", 1.0)

    def unload(self):
        self._model = None
        self._folder = None
        runtime.release_memory()

    def run(self, req: dict, job) -> list:
        import numpy as np  # noqa: PLC0415
        import torch  # noqa: PLC0415
        from demucs.apply import apply_model  # noqa: PLC0415

        model = self._model
        job.progress("preparing", 0.0)
        rate, ch, samples = wavio.read_wav(req["source"])
        samples = wavio.to_stereo(samples, ch)
        if rate != model.samplerate:
            raise WorkerError("engine_error", "the source is not at the model's sample rate")
        wav = torch.from_numpy(np.frombuffer(samples, dtype=np.float32).copy()).reshape(-1, 2).t().contiguous()
        ref = wav.mean(0)
        mean, std = ref.mean(), ref.std() + 1e-8
        wav = (wav - mean) / std
        job.progress("preparing", 1.0)
        device = next(model.parameters()).device
        state = {"n": 0}

        def callback(info):  # newer demucs releases only
            job.check()
            if info.get("state") == "end":
                state["n"] += 1
            job.progress("separating", min(0.95, 0.05 + 0.1 * state["n"]))

        try:
            try:
                with torch.no_grad():
                    out = apply_model(model, wav[None], device=device, shifts=1, split=True, overlap=0.25,
                                      progress=False, callback=callback)[0]
            except TypeError:  # this demucs has no callback: one coarse step
                job.progress("separating", 0.05)
                with torch.no_grad():
                    out = apply_model(model, wav[None], device=device, shifts=1, split=True, overlap=0.25, progress=False)[0]
        except Cancelled:
            raise
        except torch.cuda.OutOfMemoryError:
            runtime.release_memory()
            raise WorkerError("insufficient_memory", "out of memory")
        except MemoryError:
            raise WorkerError("insufficient_memory", "out of memory")
        except Exception as exc:
            raise WorkerError("engine_error", "separation failed: " + type(exc).__name__)
        out = out * std + mean
        names = list(model.sources)
        results = []
        for stem in req["stems"]:
            if stem not in names:
                raise WorkerError("engine_error", "the model has no stem " + stem)
            data = out[names.index(stem)].t().contiguous().cpu().numpy().astype(np.float32)
            arr = wavio.array("f")
            arr.frombytes(data.tobytes())
            results.append(Result(stem, arr, rate, 2))
        job.progress("separating", 1.0)
        return results
