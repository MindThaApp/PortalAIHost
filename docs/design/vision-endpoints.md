# Vision endpoints on the Host (design)

Status: 2026-12-06. Contract and route stubs for captions and text recognition; no model yet.
Client: the media-library hub in AI Portal (its request, section 5.1). The wire contract is in `docs/api-v1.md`
("Faces", "Embeddings of pictures and texts", "Picture captions and text recognition").

## 1. Inventory

| Route | State | Capability | Notes |
|---|---|---|---|
| `GET /host/vision/models` | ships (1.0.9) | none | Lists installed vision models with `task`, `licence_class`, `source`. |
| `POST /host/faces/analyse` | ships (1.0.9) | `faces.analyse` | YuNet detect and SFace recognise. Personal and portable builds only. |
| `POST /host/vision/embed` | ships (1.0.9) | `vision.embed` | SigLIP 2 base, `commercial_ok`, picture and text vectors of one space. |
| `POST /host/vision/caption` | **new, stub** | `vision.caption` | Contract and fake-worker tests; no model, answers `404 model_not_installed`. |
| `POST /host/vision/ocr` | **new, stub** | `vision.ocr` | Same. |

All five are for apps on this PC only (`404 feature_disabled` for paired devices, `403 tool_scope_denied` for tool
tokens), take only the caller's own picture upload handles (`upl_...`), and share one line: one request runs, two wait,
the next gets `429 queue_full` with a retry time. Pause, ease-off and app grants come from the pipeline, as for every route.

Error names: the media-library request uses `model_missing`, `unsupported_format`, `too_large`, `busy`, `unavailable`.
The Host keeps the codes its other vision routes already use, so one client handles all of them:
`model_not_installed`, `unsupported_media`, `request_too_large`, `queue_full`, `engine_missing`. `decode_failed` is
the same in both. The mapping is in `docs/api-v1.md`.

## 2. Shape of the stub

- `ICaptionWorker` and `IOcrWorker` (`Portal.AiHost.Core.Vision`) take a host-owned picture file and return the response
  DTO. `UnavailableCaptionWorker` and `UnavailableOcrWorker` are the defaults: they list no model, report `no_model` and
  throw `model_not_installed` with a fixed text.
- `VisionService` checks the request, resolves the upload to the host's own copy, waits in the shared line, runs the
  worker, then cleans and caps whatever came back (`VisionText`): control characters, direction marks, zero-width
  characters and broken surrogates are removed or replaced; caption at most 4000 characters, OCR text at most 100000,
  at most 2000 lines of at most 2000 characters, boxes of four finite numbers. A worker can therefore not push a wall
  of text or terminal escapes onto the wire.
- Capabilities gain an additive `vision` object (`caption` and `ocr`, each `available`, `detail`, `models`) and the
  endpoint names `vision.caption` and `vision.ocr` while available. Paired devices never see them.
- Tests use `FakeCaptionWorker` and `FakeOcrWorker` (`tests/Portal.AiHost.FakeEngine`) with canned text and lines, so
  the media-library client and the host tests exercise the whole contract without a model.

## 3. Two-track model policy

**Store package: licence-clean models only.** The catalogue may list a caption or OCR model only when its
`licence_class` is `commercial_ok` (weights and code, including the terms on the training data where they bind).
- Qwen2.5-VL-3B is research-licensed and is not allowed in the Store catalogue. Check the Apache-2.0 Qwen3-VL sizes
  (and the 7B class) when the real worker is built; take the smallest that reads receipts and screenshots well on CPU.
- Face models: YuNet (detect, permissive) is fine. SFace (recognise) stays blocked in the Store until the owner clears
  the training-data chain of SFace (see `docs/OWNER-DECISIONS.md`, "SFace in the Store build"). Until then the Store
  `GET /host/vision/models` shows no `face` model and `faces.analyse` is not listed.
- The Store gate wiring for caption and OCR weights is not part of this change: it extends the existing licence gate
  the same way music and stems did, and must run before any caption or OCR weight is added to the catalogue.

**Personal and portable builds: custom folder.** The PC's owner may point `PORTAL_CUSTOM_MODELS` at a folder and put a
caption or OCR model there (`model.json` with `task` `caption` or `ocr`, `licence_class`, one weights file). Such a
model is listed with `source: "custom"`, is never copied, never goes into git, the package or the catalogue, and is only
read by a personal build.

## 4. What the real workers need

- A helper process (like `portal-vision.exe`, ONNX Runtime with DirectML or CPU, or a llama.cpp based multimodal runner
  for the Qwen3-VL class) started on demand, freed after idle minutes, below-normal priority, same memory-planner slot
  rules as other engines; the first call after idle loads the model (seconds).
- Picture decode through ffmpeg as for embeddings (EXIF applied, at most about 1024 pixels on the longer side for
  captions; OCR needs the full resolution or tiling for small print, so it sets its own cap and reports
  `413 request_too_large` above it).
- `style` maps to two prompts; `language` is passed to the prompt; `languages` is an OCR hint. `lines` and boxes only
  when the OCR model gives them (a detector plus recogniser pair does; a general vision-language model does not).
- Models listed with `licence_class` always; `capabilities.vision.*.models` and `/host/vision/models` come from the
  worker's list. `detail` becomes `ready` once a model file passes its checks.
- The helper never logs paths or texts, opens files read-only, writes nothing outside its own temp folder, and treats a
  hostile model output as untrusted (the host cleans it again, section 2).
- Speed and memory numbers to be measured and added to `docs/api-v1.md` when the first model ships.
