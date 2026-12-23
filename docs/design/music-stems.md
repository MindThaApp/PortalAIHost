# Music creation and stems on the Host (design)

Status: design, 2026-12-06. Routes and a stand-in worker are on main; the real engine is still to do (OWNER-DECISIONS, "Music creation" and "Stems").
Client: Music Portal, whose frozen v1 contract is `MusicPortal/docs/HOST-MUSIC-CONTRACT.md` with the wire DTOs in
`MusicPortal.Core/Host/HostContract.cs`. The Host matches that contract exactly; every place where the Host adds
something is marked **additive** below, and nothing in this document changes a field the client already reads.

## 1. Scope and non-goals

**In scope (v1):**
- `POST /host/music/jobs` with kind `generate`, `extend` or `loop`, `POST /host/music/jobs/estimate`, and
  `POST /host/stems/jobs`, with list, get, cancel and result routes for both.
- Audio uploads through the existing `POST /host/uploads`.
- `generation.music` and `generation.stems` in `GET /host/capabilities`, and `GET /host/music/models` (section 3).
- A personal-build Python add-on that runs ACE-Step (generate, extend, loop) and Demucs (stems), loaded only from an
  owner-only local folder.
- An extension of the Store licence gate to music and stems weights.

**Non-goals (v1):**
- Apps on other devices. Over the LAN or the relay every music and stems route answers `404 feature_disabled`, like
  uploads and faces today. Same-PC only.
- Streaming results or progress (polling only), lyrics alignment, MIDI output, mastering, training or fine-tuning.
- Any music model in the Store package before the owner clears its licence (section 4). Until then the Store build
  reports `available: false, detail: "no_model"`, which is a calm empty state, not an error.
- A Host-side music library. The Host makes files and hands them over; the library belongs to Music Portal.
- Downloading anything without the owner's or user's explicit step.

## 2. Endpoint mapping to the Music Portal contract

All routes need a token. A job belongs to the app (and token) that made it; any other caller gets `404 not_found`.
Error bodies use the Host's usual shape `{ "error": { message, type, code, param, retry_after_ms?, details? } }`; a
failed job carries `error: { code, message }` plus the same optional extras (the client reads `code` and `message`).

| Contract | Host behaviour | Notes |
|---|---|---|
| `POST /host/music/jobs` | Checks, queues, answers `202` with the job (`state: "queued"`) and `Location: /host/music/jobs/{id}`. | Id `mus_<32 hex>`, `object: "generation.music"`. |
| `POST /host/music/jobs/estimate` | Same checks as create, queues nothing, `200`. | Response shape not fixed by the contract: proposal below. |
| `POST /host/stems/jobs` | As create. | Id `stm_<32 hex>`, `object: "generation.stems"`. |
| `GET /host/{music,stems}/jobs` | `{ "object": "list", "data": [...] }`, newest first, this app's jobs only. | Same as image and video. |
| `GET .../jobs/{id}` | The job. | Poll every 1-2 s while running, less often while queued. |
| `DELETE .../jobs/{id}` | Cancels a queued or running job and answers once it has ended; a finished job is returned unchanged. | See section 6. |
| `GET .../jobs/{id}/result/{output_id}` | The file of one output, with its `content_type`. `404 not_found` until `succeeded`. | Stems urls are `/host/stems/jobs/{id}/result/out_N`. |
| `GET .../jobs/{id}/result` | **Defined by the Host:** the first output (`out_1`). | The contract leaves it open. |
| `POST /host/uploads` | Gains the audio types (section 7). `201` with `{ id, object: "upload", content_type, bytes, expires_at }`. | `201` and `object` are what uploads already answer. |

**Request validation** (all `400 unsupported_parameter` with `param`, unless named otherwise):
- `kind` other than the three: `invalid_request`, `param: "kind"`.
- `duration_s` outside 5..240, `bpm` outside 40..220, `count` outside 1..4: `invalid_request` with the field.
- `extend` without `source`: `invalid_request`, `param: "source"`. `extend_s` on any kind but extend, `bars` on any kind
  but loop: `unsupported_parameter`.
- `lyrics` with `instrumental: true`, or with a model whose `supports.lyrics` is false: `param: "lyrics"`.
- `format: "mp3"` while the Host's `formats` list has no mp3, `format: "mp3"` on a stems job: `param: "format"`.
- `stems` naming `piano` or `guitar` without a 6-stem model: `param: "stems"`.
- A `model` that is installed but cannot do the kind: `param: "model"`. A `model` that is not installed:
  `404 model_not_installed`, `param: "model"`, `details.kind: "music" | "stems"`.
- A source that is too long: `400 audio_too_long`, `param: "source"`, `details: { max_s, source_s }`. Limits: extend
  source 600 s, stems source 1200 s.
- `key` is accepted as `"<note> major|minor"` (the form `HostMapping.KeyText` sends); anything else is
  `invalid_request`, `param: "key"`.

**Job fields** follow the contract exactly: `id, object, state, queue_position?, stage, progress, model, created_at,
plan?, error?, result?`. Stages are `loading | preparing | generating | separating | encoding | saving`; generation
jobs never report `separating`, stems jobs never report `generating`. **Additive fields:** `started_at`,
`finished_at`, `estimated_seconds` (while queued or running, like speech jobs), `seed` (the seed used, so a variation can
be repeated), and on each output `file_name` and, for apps on this PC, `path` (the Host's file). `plan` has the image job
shape `{ backend, gpu_bytes, cpu_bytes, on_cpu }`.

**Output roles:** generate and loop give `mix` for the first output and `variation_2` ... `variation_4` for the rest;
extend gives `mix` (the source plus its continuation as one file); stems give one output per requested stem, in the
order asked. `duration_s` and `bytes` are measured from the written file.

**Estimate (proposal):**
```json
{ "object": "generation.music.estimate", "model": "ace-step-v1", "estimated_seconds": 95,
  "estimate_source": "hardware", "fits_this_pc": true,
  "plan": { "backend": "cuda", "gpu_bytes": 7516192768, "cpu_bytes": 2147483648, "on_cpu": [] },
  "output_bytes": 42336000 }
```
`estimate_source` is `hardware` until five jobs of that model have finished, then `measured` (median seconds per
output second of the last 20, kept across restarts), as speech already does. An estimate never loads a model.

**Capabilities.** The existing `generation` object gains two objects in the contract's shape (additive; older Hosts
leave them out):
```json
"generation": { "image": true, "video": false, "queued": 0, "running": 0,
  "detail": { "image": "ready", "video": "no_model", "music": "no_model", "stems": "no_model" },
  "music": { "available": false, "detail": "no_model", "models": [], "max_duration_s": 240, "formats": [] },
  "stems": { "available": false, "detail": "no_model", "models": [], "max_duration_s": 1200, "formats": [] } }
```
- `detail` values: `ready`, `busy` (a job runs; new ones still queue; `available` stays true), `no_model`,
  `no_engine` (no add-on, no ffmpeg, or an Arm64 PC) and later `needs_download` (the Store pack exists in the signed
  catalogue but is not installed).
- **Open-valued enums (pinned):** `detail`, `licence_class`, `kind`, `stage` and output `role` are open sets on the
  wire. The Host may add values later (for example a new licence class or `insufficient_memory` as a detail); clients
  keep unknown values as strings and treat an unknown `detail` as "not available, show the Host's Models page". The
  Host never renames or removes a value it has sent.
- `formats` is computed at start: `wav` and `flac` always when ffmpeg is present, `mp3` only when the pinned ffmpeg has
  the MP3 encoder (section 7). Stems never list `mp3`.
- `endpoints` lists `music.jobs` and `stems.jobs` while each is available.

**Packs and `GET /host/models` (differs from the contract).** The contract expects "Music creation" and "Stems" pack
entries in `GET /host/models`. That route is reserved for paired devices with Model control and is never reachable by
apps (client-mode-v1, section 4.7), so the Host does not put packs there. Instead:
- `GET /host/music/models` (token, apps on this PC) lists the music and stems models, mirroring `/host/vision/models`
  and `/host/image/models`:
  `[{ "id", "name", "kind": "music" | "stems", "licence_class", "source": "catalogue" | "custom", "max_duration_s",
  "supports": { ... }, "size_bytes", "fits_this_pc", "default" }]`. The same entries (without `source`, `size_bytes`,
  `fits_this_pc`, `default`) fill `generation.music.models` and `generation.stems.models`.
- To send the user to install a pack, open `portal-ai-host:models?category=music` (or `stems`), the same deep link
  image and video use. In v1 that page shows the calm "not available in this version" state.
- `licence_class` is `commercial_ok` or `non_commercial` today (open set). Music Portal may show a quiet "personal use"
  note on `non_commercial` models; the Host never refuses a job because of it, since such models only exist in the
  owner's personal build.

## 3. Model catalogue entries

A new lock file `engine/music.lock.json`, in the shape of `vision.lock.json` (`id, version, kind, file, sha256, size,
parts[], licence, licence_class, licence_review, max_duration_s, supports`). It is the list the Store build may ever
ship and what the Store gate reads. Its first entry is ACE-Step, with `licence_class: "non_commercial"` and
`licence_review: "pending"` until the owner clears both the weight licence and the training-data terms. Only then does
it change to `commercial_ok` with `licence_review: "cleared"`, recorded in OWNER-DECISIONS with the date.

ACE-Step's own separation path is listed as a second `kind: "stems"` entry pointing at the same weights, so the Store
build gets stems from the same cleared model. Demucs is **not** in the lock file or the signed catalogue: its
weights are trained on MUSDB18-HQ, whose terms are non-commercial, so it exists only as a `custom` model in the owner's
folder.

`supports` per kind (dictionary of booleans, open set):
- music: `generate`, `extend`, `loop`, `vocals`, `lyrics`.
- stems (additive keys): `vocals`, `drums`, `bass`, `other`, `piano`, `guitar`. `htdemucs` lists the first four,
  `htdemucs_6s` all six.

## 4. Builds: Store safe, personal capable

| | Store (packaged) | Personal (portable, owner only) |
|---|---|---|
| Music add-on | Never staged. The packaged Host ignores `PORTAL_MUSIC_ADDON` and custom music or stems models. | Read from the owner's folder. |
| ACE-Step | Only after the licence is cleared, as a native port (OWNER-DECISIONS 2026-12-06). | Through the Python add-on. |
| Demucs (MUSDB) | Never. | Custom model from the owner's folder. |
| Capabilities | `no_model` until a cleared model is installed. | `ready` once the add-on and weights check out. |

The packaged check uses the existing `IsPackaged` test, so a Store install on the owner's PC cannot pick up the personal
weights by accident.

**Licence gate extension** (`scripts/check-vision-licences.ps1`, kept under its name and called by
`build-msix.ps1 -Store`):
- New parameter `-MusicLockFile` (default `engine/music.lock.json`); its models join the allowed list under the same
  `Test-Cleared` rule.
- Scan the whole layout for weight files by extension: `.onnx`, `.safetensors`, `.ckpt`, `.pt`, `.pth`, `.th`, `.bin`,
  `.gguf`, `.npz`, `.pkl`, `.h5`, `.pb`, `.ort`, `.tflite`, `.msgpack`. Each must match a lock entry by name and SHA-256
  and be cleared. The voice exemption stays for the speech model folders of `voice.lock.json` (licensed by their
  archive's SHA-256), but only for `.onnx` and `.bin` (or the entry's own `weight_extensions`); any other weight type
  there needs its own lock entry. Before each rule change, `-ListWeights` runs against the current Store layouts
  (1.0.9 and 1.0.10: 14 weight files each, all passing), so no shipped file is refused by surprise.
- Fail when the layout holds Python runtime, code or packages: `python*.exe`, `pythonw.exe`, `python3*.dll`,
  `pythonXY.dll`, `python3*.zip`, `*._pth`, `libpython*`, `*.py`, `*.pyc`, `*.pyd`, a `site-packages` or `__pycache__`
  folder, or an `install.json` add-on marker. A speech model's own `.py` file passes only when its voice lock entry
  lists it in `allowed_scripts` (Kokoro's `dict/generate_user_dict.py`).
- Fail on any archive (`.zip`, `.7z`, `.rar`, `.tar`, `.tgz` and the other `.tar.*` compressions) that is not on the
  `allowed_archives` list (path and SHA-256) of the vision or music lock file. The list is empty today.
- Fail when the layout holds any file whose name contains `demucs`, `htdemucs` or `musdb`.

## 5. The Python add-on (personal build)

It reuses the pattern of the Best quality upscale add-on (`BestTierInstall`, `BestTierUpscaleEngine`): one long-lived
Python worker, JSON lines on stdin and stdout, put in a Job Object so it cannot outlive the Host.

**Where it lives.** A folder the owner chooses outside the Host's data folder, named by the environment variable
`PORTAL_MUSIC_ADDON` (for example `D:\PortalPrivate\music-addon`). It holds `install.json`
(`{ "python": "venv\\Scripts\\python.exe", "args": ["-m", "portal_music"], "worker_dir": "worker", "device": "cuda" }`),
the `venv`, the `worker` package and a `models` folder. It is never in git, never in the package, never in the signed
catalogue. Demucs weights may live there or in `PORTAL_CUSTOM_MODELS\<id>\model.json` with `task: "stems"`.

**How the owner installs it.** A script kept in the owner's private tools (not in this repo's build) creates the venv
from a requirements file pinned with `--require-hashes`, then the owner copies the weights in by hand. The Host never
downloads, installs or updates the add-on. At start it reads `install.json` (read only, like `BestTierInstall.Check`)
and each model's `model.json` (`{ id, version, kind, licence_class, sha256, files[], supports }`, no other keys),
checks sizes, and hashes each weight file on first use. Anything that fails a check is skipped with a line in the
Host log; capabilities then show `no_engine` or `no_model`.

**Protocol.** Requests (one at a time): `{"op":"probe"}`, `{"op":"load","model":...}`,
`{"op":"generate"|"extend"|"loop"|"remake"|"separate", "job": "...", "work_dir": "...", ...params}`, `{"op":"cancel"}`,
`{"op":"unload"}`, `{"op":"quit"}`. Events: `ready` (`version`, `ops`), `probe` (torch and device info, free VRAM), `progress`
(`stage`, `fraction`), `output` (`role`, a file name inside `work_dir`), `done`, `error` (`code`, `message`). Lines that
are not JSON are ignored and never logged in full. The worker reads sources only from the copies the Host puts in
`work_dir`, and writes only 32-bit float WAV files into `work_dir`; the Host decodes non-WAV uploads to WAV in `work_dir`
before queuing and does all output encoding.

**Limits and timeouts.**
- Ready 180 s (first torch import is slow), load 300 s, ping 10 s.
- A running job must send a `progress` event at least every 120 s; a hard cap of `3 x estimate + 10 min` applies.
  On either timeout the Host kills the worker (its own child only, by process handle) and fails the job with
  `engine_restarting` (retryable); the next job starts a new worker.
- Cancel: send `cancel`, wait 5 s for `done`/`error`, then kill. Host shutdown kills at once (`host_stopping`).
- Resources: the worker gets `BELOW_NORMAL` priority, the PC owner's processor-thread setting as
  `OMP_NUM_THREADS`/`torch.set_num_threads`, and `CUDA_VISIBLE_DEVICES` from the backend setting. It unloads after the
  Host's idle time (default 10 min) and quits after 30 min idle, freeing all memory.
- Hardware: CUDA on NVIDIA. Stems may run on the processor (slower, still practical); generation on the processor is
  allowed only when the owner picked processor-only, and the estimate says how slow it is. AMD and Arm64 PCs report
  `no_engine` in v1.
- Smart App Control or WDAC blocking the venv's Python gives `engine_blocked_by_windows`, as for other helpers.

## 6. Job engine

- **Queue.** Music and stems jobs join the image and video lane: one heavy GPU job at a time on the fair scheduler's
  batch class, a 12-hour wait limit, and at most 8 open jobs per app across music and stems (`429 queue_full` with
  `retry_after_ms` and `Retry-After`). Voice and chat keep their own lanes.
- **Memory.** At `POST`, a job that cannot fit this PC even with nothing else running is refused with
  `503 insufficient_memory` (`details.needed_bytes`). At start the plan is made again against what is left, chat and
  embeddings included, and reserved until the job ends, exactly like image jobs. Model sizes come from `model.json`
  and the worker's `probe`.
- **Progress.** The Host owns `progress`: fixed shares per stage (loading 0-0.10, preparing 0.10-0.15,
  generating/separating 0.15-0.85, encoding 0.85-0.97, saving 0.97-1). Worker fractions are mapped into their share,
  and with `count > 1` each output gets an equal slice. The value is clamped so it never goes back.
- **Cancellation.** `DELETE` marks the job, sends `cancel`, and removes the job's work folder once the worker has let go.
  Encoded files are moved into the results folder only in the `saving` stage, after every output is complete, so a
  cancelled or failed job leaves no result file and no partial output. A job cancelled during `saving` removes the
  files it already moved (only those, by exact name). The job then reads `cancelled` with no `result`.
- **Results.** Files go to `generated\music\` (stems in `generated\stems\`) in the Host's data folder under unique names
  `<yyyyMMdd-HHmmss>-<job id>-<role>.<ext>`; nothing is ever overwritten. The Host remembers the last 200 finished
  jobs until it quits, like image jobs.
- **Retention.** Stems of a 20-minute song are about 1 GB in WAV, so results may need a sweep. Until the owner decides
  (OWNER-DECISIONS, Open), the Host keeps every result like image results and offers a manual "Clear music results"
  action in Settings > Models and storage. The proposed default is: delete results 7 days after the job finished,
  only files in those two folders that match the Host's own name pattern, never anything else. Apps on this PC copy
  the file into their own library before relying on it; `path` is for reading, not for keeping.
- **Disk.** Each job claims its peak use of the data drive: the source copy, the worker's 32-bit float WAV files (4/3 of
  the 24-bit outputs) and the outputs, times a 1.25 safety factor. At `POST` free space must cover this job's claim, the
  claims of every other open (queued or running) job and 1 GB, else `507 insufficient_storage` (additive code). The
  claim is released when the job ends in any state; claims live in memory only, so a restarted Host starts with none
  (and sweeps its work folders). When the job gets the lane the Host checks again, then copies the source into the
  work folder as part of the job (async and cancellable, never during the `POST`).
- **Work folders.** `work\<job id>\` under the Host's data folder, removed when the job ends in any state and swept at
  start for leftovers of the Host's own `mus_`/`stm_` names only.

## 7. Audio handling

- **Uploads.** `POST /host/uploads` accepts `audio/wav` (and `audio/x-wav`, `audio/wave`), `audio/mpeg`, `audio/flac`,
  `audio/ogg`, `audio/mp4` and `audio/aac`. Each is checked with ffprobe in a child process before it is kept
  (`400 unsupported_media` when unreadable, `503 engine_missing` without ffmpeg); the upload record gains
  `duration_s` (additive). The 4-uploads-per-app and 24-hour expiry rules are unchanged. Length limits are checked
  when a job uses the upload, since an upload does not know its purpose.
- **Decode.** The pinned ffmpeg (LGPL shared build) decodes every source into a float WAV copy in the job's work
  folder, at the model's rate, stereo. AAC and MP4 sources use ffmpeg's built-in decoder; the decision about the
  Windows Media Foundation encoder concerns encoding only.
- **Encode.** `wav`: 24-bit PCM. `flac`: ffmpeg's built-in encoder, 24-bit, level 5. `mp3`: 320 kbps CBR through
  libmp3lame (LGPL; the MP3 patents have expired) only when the pinned build lists that encoder; the fetch script
  records the answer of `ffmpeg -encoders` in `ffmpeg.lock.json` and the Host reads it at start. If it is missing,
  `formats` leaves mp3 out and an mp3 request gets `400 unsupported_parameter`. AAC or M4A output is not offered in v1;
  if it is added later it uses the Windows encoder as already decided, with `audio_encoder_missing` on N editions.
- **Peaks.** Outputs are limited to -1 dBFS true peak to avoid clipping. No loudness normalisation.

**The "Made with Portal" tag.** Recommendation: **no audible watermark, and no required tag.** A short metadata comment
is optional and off by default; it is turned on only if the owner wants it (OWNER-DECISIONS, Open). If it is ever on, it
is short and generic (`Made with Portal`, software `Portal AI Host`) and carries no PC name, user name, path, prompt or
job id. Speech files keep their existing tag, which serves a different purpose (telling listeners a voice is
generated). One point for the owner before the Store phase: the EU AI Act's transparency article (in force from
August 2026) asks providers of systems that generate synthetic audio to mark the output in a machine-readable way.
Whether that applies to a locally run Store app is a legal question; if it does, a metadata marker (not an audible
one) would be the way to meet it. It does not affect the personal build.

## 8. Error codes

| HTTP | `code` | When |
|---|---|---|
| 400 | `invalid_request` | Malformed body or a value out of range; `param` names it. |
| 400 | `unsupported_parameter` | A valid field this kind or model cannot do; `param` names it. |
| 400 | `unsupported_media` | Upload type not accepted or unreadable; a picture or video upload used as a source. |
| 400 | `audio_too_long` | Source over 600 s (extend) or 1200 s (stems); `details.max_s`. |
| 404 | `model_not_installed` | No model of the kind, or the named `model` is missing; `param: "model"`. |
| 404 | `not_found` / `feature_disabled` | Unknown or foreign id / any music route over the LAN or relay. |
| 413 | `request_too_large` | Body or upload over its limit. |
| 429 | `queue_full` | 8 open jobs or 4 open uploads; `retry_after_ms`. |
| 503 | `engine_missing` | No add-on (personal) or no ffmpeg; `details.kind`. |
| 503 | `host_stopping` | The Host is quitting; a running job ends `cancelled` with this code. |
| 503 | `insufficient_memory` | Additive for this client: the job cannot fit this PC. |
| 503 | `engine_restarting` / `engine_blocked_by_windows` | Additive: worker timed out / was blocked by Windows policy. |
| 403 | `app_paused` | Additive: the user paused the app in the Host. |
| 500 | `engine_error` | Additive: the worker failed; retry once. |
| 507 | `insufficient_storage` | Additive: not enough free disk for the outputs. |

The seven contract codes keep exactly their meaning. The additive codes already exist for other Host routes, except
`insufficient_storage`; Music Portal shows a generic message for any code it does not know.

## 9. Safety

- The caller's files are never read in place: an upload is the Host's own copy, and every job works on a further copy
  in its work folder. The Host never writes to an upload or to any file outside its own `uploads`, `work` and
  `generated\{music,stems}` folders. Model and add-on folders are opened read only.
- Sources are passed by upload id only (`{"upload":"upl_..."}`); no field takes a path.
- Every output is a new file under a unique name; nothing is overwritten. Deletes touch only the Host's own work files
  and results by exact name or by the Host's own name pattern.
- Prompts, lyrics and paths are never logged or sent in crash reports; job logs hold ids, sizes and timings only.
- **Store gate tests** (Pester, run by `build-msix.ps1 -Store` and in CI):
  1. A layout with a pending ACE-Step weight file fails.
  2. The same file with a cleared lock entry and the right hash passes; a wrong hash fails.
  3. Any `.safetensors`, `.pt`, `.th` or `.ckpt` not in a lock file fails, wherever it sits.
  4. A `python.exe`, `site-packages`, `.pyd` or `install.json` anywhere in the layout fails.
  5. A file named like `htdemucs*` or containing `musdb` fails.
  6. The packaged Host with `PORTAL_MUSIC_ADDON` and `PORTAL_CUSTOM_MODELS` set still reports `no_model` (service test
     with the packaged flag forced).

## 10. Test plan

- **Fake engine.** `FakeMusicWorker` in `tests/Portal.AiHost.FakeEngine`, beside `FakeGenerationEngine` and
  `FakeUpscaleHelper`: it speaks the add-on protocol over in-memory pipes, writes short sine-wave float WAVs, and can be
  told to stall, crash, send fractions backwards, ignore `cancel` or emit junk lines. All headless.
- **Contract tests** in `Portal.AiHost.Server.Tests`: serialise every response and compare it with Music Portal's
  `HostContract.cs` records (a copied, pinned test fixture), so a renamed field fails the build. Cover each validation
  rule of section 2, 202 plus `Location`, list order and ownership, `result` with and without an output id.
- **Engine tests:** monotonic progress under backward fractions and `count = 4`; cancel while queued, while loading,
  while generating and while saving leaves no file in `generated` and an empty work folder; timeout kills only the
  fake child; `queue_full` at the ninth job; `insufficient_storage` with a fake free-space reader; sweep removes only
  pattern-matched files (seed a look-alike file and check it stays).
- **Audio tests:** decode and encode round trips for each upload type and output format with the pinned ffmpeg (skipped
  where ffmpeg is absent); `audio_too_long` at 600.1 s and 1200.1 s; mp3 hidden when the encoder flag is false.
- **Personal smoke test** (owner's NVIDIA PC, its own data root): one 30 s generate, one extend, one loop, stems of a
  3-minute file, a cancel mid-run, then a 20-minute stems job as the long case.

## 11. Phases and effort

| Phase | What | Effort |
|---|---|---|
| 1 | Routes, job store, validation, capabilities (`no_model`), `GET /host/music/models`, audio uploads, fake worker, contract and engine tests. | 3-4 days |
| 2 | Store gate extension and its tests; `music.lock.json` with ACE-Step `pending`. Can ship in a normal release (it only refuses). | 1 day |
| 3 | Personal add-on: worker package (ACE-Step generate, extend, loop; Demucs 4 and 6 stems), adapter, install checks, owner install script. | 4-5 days |
| 4 | Audio pipeline (formats, peaks, mp3 detection), estimates, retention action, personal smoke test with Music Portal. | 2 days |
| 5 | Store: only after the owner clears ACE-Step. Native port of the cleared model (ONNX through a helper like the vision one), catalogue pack, `needs_download` flow, Store soak. | 3-5 weeks, sized again then |

Phases 1-2 do not need any model and can start at once after 1.0.9.

## 12. Open items for the owner

1. **ACE-Step licence clearance:** the weight licence and the training-data terms. Blocks phase 5 only.
2. **Metadata tag default:** proposed off, no audible watermark; plus the EU machine-readable marking question for the
   Store phase.
3. **Result retention:** proposed 7 days for Host-made music and stems results; until decided, nothing is deleted
   automatically.
4. **Source length trust (phase 4):** the length of a non-WAV upload is the container duration ffprobe reports. A
   crafted file can claim a short duration and decode to far more audio, so the length limits and the disk claim
   could be passed. Phase 4, when ffmpeg decodes every source, must measure the decoded length (stop decoding at the
   limit) and fail the job with `audio_too_long` when it runs over.

## 13. Questions for Music Portal

1. `GET /host/models` is not reachable by apps. Is `GET /host/music/models` plus the capabilities `models` lists and the
   `portal-ai-host:models?category=music` deep link enough in place of `pack.*` entries?
2. Is the estimate response in section 2 acceptable?
3. The contract lists `DELETE` on `.../jobs`. The Host plans `DELETE .../jobs/{id}` only; is a collection delete
   (for example "clear my finished jobs") wanted?
4. Please confirm stems result urls are `/host/stems/jobs/{id}/result/out_N` (the contract example shows the music path).
5. `loop`: the Host proposes `bars` 1..32, `bpm` required or taken from the source, and the length derived from both;
   with a `source`, the loop continues that audio's style. Does that match the app?
6. Will the app copy each output into its library before relying on it (needed if retention is turned on), and does it
   want the additive `path` for same-PC reads?
