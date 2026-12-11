"""Caption with an image-text-to-text model through transformers (Qwen-VL style chat template).

The personal build can run any such model, including ones that are not licence-clean for the Store (the model.json
licence_class says which). UNVERIFIED against a real checkpoint here: the first real run is the owner's smoke test.
"""
from __future__ import annotations

from .. import runtime
from ..protocol import Cancelled, WorkerError
from . import open_image

PROMPTS = {
    "short": "Describe this picture in one short sentence.",
    "detailed": "Describe this picture in a few sentences: the main subjects, what they are doing, the setting and any visible text.",
}
MAX_NEW = {"short": 60, "detailed": 220}


class VlmCaption:
    def __init__(self):
        self._model = None
        self._proc = None
        self._folder = None

    def load(self, meta, folder, job):
        if self._model is not None and self._folder == folder:
            return
        self.unload()
        try:
            import torch  # noqa: PLC0415
            from transformers import AutoModelForImageTextToText, AutoProcessor  # noqa: PLC0415
        except Exception as exc:
            raise WorkerError("engine_missing", "transformers is not installed: " + type(exc).__name__)
        try:
            device = runtime.device_name()
            self._proc = AutoProcessor.from_pretrained(folder, local_files_only=True)
            self._model = AutoModelForImageTextToText.from_pretrained(
                folder, local_files_only=True, torch_dtype=torch.bfloat16 if device == "cuda" else torch.float32)
            self._model.to("cuda" if device == "cuda" and torch.cuda.is_available() else "cpu").eval()
        except MemoryError:
            raise WorkerError("insufficient_memory", "out of memory while loading")
        except Exception as exc:
            if "out of memory" in str(exc).lower():
                self.unload()
                raise WorkerError("insufficient_memory", "out of memory while loading")
            raise WorkerError("engine_error", "the model did not load: " + type(exc).__name__)
        self._folder = folder

    def unload(self):
        self._model = self._proc = self._folder = None
        runtime.release_memory()

    def run(self, req: dict, job) -> dict:
        import torch  # noqa: PLC0415
        from transformers import StoppingCriteria, StoppingCriteriaList  # noqa: PLC0415

        image = open_image(req["image"])
        style = req.get("style") if req.get("style") in PROMPTS else "short"
        prompt = PROMPTS[style]
        if req.get("language"):
            prompt += f" Answer in the language with tag {req['language']}."

        class Stop(StoppingCriteria):
            def __call__(self, input_ids, scores, **kw):
                return job._cancel.is_set()

        messages = [{"role": "user", "content": [{"type": "image"}, {"type": "text", "text": prompt}]}]
        try:
            text = self._proc.apply_chat_template(messages, add_generation_prompt=True)
            inputs = self._proc(text=[text], images=[image], return_tensors="pt").to(self._model.device)
            with torch.no_grad():
                out = self._model.generate(**inputs, max_new_tokens=MAX_NEW[style], do_sample=False,
                                           stopping_criteria=StoppingCriteriaList([Stop()]))
            job.check()
            new = out[:, inputs["input_ids"].shape[1]:]
            answer = self._proc.batch_decode(new, skip_special_tokens=True)[0]
        except Cancelled:
            raise
        except MemoryError:
            raise WorkerError("insufficient_memory", "out of memory")
        except Exception as exc:
            if "out of memory" in str(exc).lower():
                runtime.release_memory()
                raise WorkerError("insufficient_memory", "out of memory")
            raise WorkerError("engine_error", "captioning failed: " + type(exc).__name__)
        return {"text": answer.strip()}
