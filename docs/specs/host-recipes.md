# Portal AI Host — Wave G Spec: One-Click Recipes (`host-recipes`)

Status: **Draft for Coordinator Review** (Wave G, SPEC FIRST — no implementation code until approved).
Target implementation branch (after review): `fleet/host-recipes`.
Scope: Local-first, non-destructive multi-step AI pipelines ("Recipes") inside Portal AI Host, with one-click execution, overnight queue & gaming ease-off integration, and export to Automation Portal (`.autoportal`).

---

## 1. Goals & Non-Goals

### Goals
1. **One-click chained recipes:** Let users run multi-step local AI pipelines in one click (for example: `photo -> upscale -> face restore -> caption`, `audio -> transcribe -> summarise -> TTS`, `prompt -> image -> upscale`).
2. **Strict Copies-Only / Non-Destructive Rule:** User input files are opened **strictly read-only** (`FileAccess.Read`, `FileShare.Read`). Every output is written as a **new uniquely named copy** in Host-owned output storage (`GenerationOutputFolder.Publish` / `AtomicFile.UniquePath`). Originals are **never** modified, overwritten, moved, or deleted.
3. **Typed step chaining:** Every step declares typed input and output ports (`Image`, `Video`, `Audio`, `Text`, `Json`). Invalid connections are blocked before execution.
4. **Resilient execution:** Per-step progress, responsive Cancel, deterministic intermediate work-folder cleanup, gaming ease-off pause between steps, and Wave B (`host-overnight-queue`) batch scheduling.
5. **Automation Portal export:** Export any recipe as a valid `.autoportal` shortcut package (`ShortcutPackage` v1 schema) via `automationportal://import?file=...` or Save-As `.autoportal`.
6. **Accessible, localized, calm UI:** Recipe gallery (built-in presets + user recipes) and step builder following the labels-and-tooltips-only rule across all 20 shipped locales.
7. **Feedback & learning:** Local-first per-run feedback and opt-in developer reporting per the fleet-wide standing rule.

### Non-Goals (v1)
- Branching DAGs, conditional loops, or general-purpose OS/window automation (that belongs in **Automation Portal**; Host Recipes are linear pipelines of Host AI capabilities).
- Cloud execution or uploading user files to remote APIs.
- Auto-modifying signed catalogue files (`catalogue/catalogue-gen.json*` is NEVER touched; any newly proposed model entries go exclusively into `docs/*.proposed.json`).
- Overwriting or "in-place editing" of user files.

---

## 2. Hard Safety & Non-Destructive Invariants (COPIES ONLY)

These invariants are mandatory and verified by automated tests:

1. **Read-only source access:**
   - User-selected input files (photos, audio, video, text) are opened exclusively with `FileMode.Open, FileAccess.Read, FileShare.Read` (or streamed via `POST /host/uploads` into Host's `uploads\upl_...` folder).
   - Host never writes sidecar files, temp files, or outputs into the user's input folder unless the user explicitly chooses a separate destination folder via Save-As — and even then, **never** overwrites an existing file (`AtomicFile.UniquePath` + `File.Move(..., overwrite: false)`).
   - Input files' last-write timestamp, attributes, and SHA-256 hash MUST be identical before and after any recipe run (including on failure or cancellation).
2. **Unique copy publishing:**
   - Final recipe outputs are published via `GenerationOutputFolder.Publish(...)` (for images and videos) or an equivalent `RecipeOutputFolder.Publish(...)` built on `AtomicFile.UniquePath(folder, fileName)` + `File.Move(partialPath, target, overwrite: false)` (for audio, text, and multi-artifact recipe bundles).
   - Naming format: `<yyyyMMdd-HHmmss>-<runId>-<slug>.<ext>`, with ` (2)`, ` (3)` collision suffixes on race (`AtomicFile.UniquePath`), mirroring `GenerationOutputFolder.Publish` (`src/Portal.AiHost.Core/Generation/GenerationOutputFolder.cs:156-176`).
   - Output roots (all inside Host's own data root):
     - Single image output -> `<generatedRoot>\images\`
     - Single video output -> `<generatedRoot>\videos\`
     - Single audio output -> `<generatedRoot>\audio\` (`ASSUMPTION`: speech outputs currently live in Host's speech output folder as `speech-<time>-<job id>.wav`; recipes either publish there or copy/move into `<generatedRoot>\recipes\<yyyyMMdd-HHmmss>-<runId>\` so multi-output recipes stay grouped — recommended: grouped subfolder `<generatedRoot>\recipes\<yyyyMMdd-HHmmss>-<runId>\` for multi-output recipes, or per-kind folder when single-output).
     - Single text/caption/summary output -> `<generatedRoot>\recipes\<yyyyMMdd-HHmmss>-<runId>\<slug>.txt` (UTF-8, no BOM).
3. **Scoped intermediate work folder & crash recovery:**
   - Each recipe run creates a dedicated work directory `<generatedRoot>\.work\rcp_<32hex>\` (strict regex `^rcp_[0-9a-f]{16,64}$`, mirroring `GenerationOutputFolder.JobIdPattern`).
   - Intermediate step artifacts live exclusively inside `rcp_<32hex>\step_<nn>\` and are referenced by opaque step-artifact IDs, never arbitrary paths.
   - `job.state` marker (`running` | `paused` | `finished` | `cancelled` | `failed`) is updated atomically via `AtomicFile.WriteAllBytes`.
   - On completion, cancellation, or unrecoverable failure, `CleanWorkFolder` deletes **only** Host-owned files inside `rcp_<32hex>\` (and any Host-created `upl_...` uploads belonging to the run) and removes the folder only when empty.
   - On Host startup, `SweepStaleWork()` checks leftover `rcp_*` folders: `running`/`cancelled` partials are cleaned; `finished` un-published outputs are published under unique names; unknown/unreadable leftovers move to `<generatedRoot>\recovered\` under unique names.
4. **Destructive-code gate:**
   - Delete paths ONLY target Host-owned `.work\rcp_<hex>\` files, Host-owned `uploads\upl_<hex>` copies created by the run, and user-created recipe definition JSON files inside `<hostDataRoot>\recipes\` (never built-in presets, never user source files, never model files).

---

## 3. Data Model & Typed Step System

### 3.1 Port Types (`RecipePortKind`)
Every step declares one `InputKind` (`None`, `Text`, `Image`, `Video`, `Audio`, `Json`) and one `OutputKind` (`Text`, `Image`, `Video`, `Audio`, `Json`).
- A recipe's overall input type is the `InputKind` of Step 1 (`None` means prompt-only / no file input, e.g. `prompt -> image -> upscale`).
- Step $k$ (`k >= 2`) may connect to Step $k-1$ only when `Step[k].InputKind == Step[k-1].OutputKind` (or via an explicit adapter, e.g. `Json -> Text` field extraction).
- Recipes may also mark any step's output as `KeepCopy = true` (default `false` for intermediates, always `true` for the final step) so users can optionally retain an intermediate copy (for example, keeping both the upscaled photo AND the caption text from `photo -> upscale -> face restore -> caption`).

### 3.2 Recipe Definition Schema (`RecipeDefinition`)
Stored as UTF-8 JSON (no BOM) in `<hostDataRoot>\recipes\<id>.json` (atomic writes via `AtomicFile.Write`):

```json
{
  "schemaVersion": 1,
  "id": "rcp_def_photo_restore_caption",
  "name": "Restore & caption photo",
  "description": "Upscale a photo, restore faces, and write a caption.",
  "iconGlyph": "\uE91B",
  "builtIn": true,
  "inputKind": "image",
  "steps": [
    {
      "id": "step_1",
      "kind": "image.upscale",
      "parameters": { "tier": "balanced", "scale": 2, "device": "auto" },
      "keepCopy": false
    },
    {
      "id": "step_2",
      "kind": "image.face_restore",
      "parameters": { "fidelity": 0.7 },
      "keepCopy": true
    },
    {
      "id": "step_3",
      "kind": "vision.caption",
      "parameters": { "style": "detailed", "language": "en" },
      "keepCopy": true
    }
  ],
  "defaultSchedule": "now",
  "createdAt": "2026-12-07T00:00:00Z",
  "modifiedAt": "2026-12-07T00:00:00Z"
}
```

### 3.3 Step Catalog Grounded in Real `PortalAIHost` Endpoints (`docs/api-v1.md`)

| Step `kind` | Input | Output | Underlying Host Endpoint / Service | Availability Gate & Notes |
|---|---|---|---|---|
| `image.generate` | `None` or `Image` (i2i) | `Image` | `POST /host/image/jobs` | Requires `generation.image == true`. Supports `prompt`, `negative_prompt`, `model`, `width`, `height`, `steps`, `cfg_scale`, `seed`, `strength` (i2i), `loras`, `speed_preset`. |
| `image.upscale` | `Image` | `Image` | `POST /host/image/upscales` | Requires `generation.upscale.image == true`. Params: `tier` (`fast`\|`balanced`\|`best`), `scale` (`2`\|`4`), `device` (`auto`\|`gpu`\|`cpu`). |
| `image.face_restore` | `Image` | `Image` | **Gap — see ASSUMPTION below** | **ASSUMPTION (verified gap):** `PortalAIHost` currently ships `POST /host/faces/analyse` and `POST /host/faces/embed` (biometric detection/embeddings via `portal-vision.exe`), NOT a face-restoration model or endpoint. See §3.4 for the exact rollout contract. |
| `vision.caption` | `Image` | `Text` | `POST /host/vision/caption` | Requires `vision.caption.available == true` (contract exists in `api-v1.md:1069-1132`; returns `404 model_not_installed` until a caption model is installed). Params: `style` (`short`\|`detailed`), `language`, `model`. |
| `vision.ocr` | `Image` | `Text` | `POST /host/vision/ocr` | Requires `vision.ocr.available == true` (`api-v1.md:1084-1132`). Params: `languages`, `model`. |
| `video.generate` | `None` or `Image` (i2v) | `Video` | `POST /host/video/jobs` | Requires `generation.video == true`. Supports `prompt`, `model`, `width`, `height`, `frames`, `fps`, `container` (`avi`\|`mp4`). |
| `video.upscale` | `Video` | `Video` | `POST /host/video/upscales` | Requires `generation.upscale.video == true`. Params: `tier` (`fast`\|`balanced`), `scale` or `target_height`, `steady`, `audio`. |
| `audio.transcribe` | `Audio` | `Text` | `POST /v1/audio/transcriptions` | Requires `voice.transcription == true` (`api-v1.md:1438-1454`). Current single-call limit is `voice.max_transcribe_seconds` (120 s) and `max_request_bytes`. **ASSUMPTION:** For audio > 120 s, the recipe runner splits the read-only input into <=115 s mono 16 kHz WAV chunks in the run's `.work` folder via bundled `ffmpeg` and concatenates the transcripts in order. |
| `chat.complete` | `Text` | `Text` | `POST /v1/chat/completions` | Requires `chat.available == true`. Params: `system_prompt`, `user_prompt_template` (with `{{input}}`), `model`, `temperature`, `max_tokens`. Used for **Summarise**, **Rewrite**, **Translate**, **Extract**. |
| `speech.tts` | `Text` | `Audio` | `POST /host/speech/jobs` | Requires `voice.speech == true` (`api-v1.md:1405-1436`). Params: `builtin_voice` or `voice_id`, `speed` (`0.5..2.0`), `format` (`wav`). Output retains WAV `LIST/INFO` `Made with Portal` metadata. Note: chunks text automatically if length exceeds `voice.max_text_chars` (`ASSUMPTION`: stitch chunk WAVs via ffmpeg or PCM concat in `.work`). |
| `audio.stems` | `Audio` | `Audio` (multi) | `POST /host/stems/jobs` | Requires `generation.stems.available == true` (`api-v1.md:1321-1365`). Params: `stems`, `format` (`wav`\|`flac`). |

### 3.4 `image.face_restore` Capability Contract (`ASSUMPTION`)
Because `PortalAIHost` does not currently have a face-restoration model or endpoint:
- **Capability flag:** `GET /host/capabilities` adds an optional additive field `generation.face_restore: { "available": false, "detail": "no_model" }` (or `"ready"`).
- **Implementation paths (decided in a separate model/licence review):**
  1. Native Host ONNX/helper route `POST /host/image/face-restore` using a licence-cleared model proposed in `docs/catalogue-gen-face-restore.proposed.json` (Commercial-OK for Store; non-commercial models Personal-build only).
  2. Optional ComfyUI connector workflow (when the user has enabled ComfyUI in Settings and installed a face-restore node/model).
- **Graceful UX while unavailable:** Built-in presets containing `image.face_restore` remain visible in the Recipe Gallery, show a clear localized badge/tooltip ("Face restore model not installed — step will be skipped or install a model"), and allow either **Run without Face restore** (explicit user toggle) or opening `portal-ai-host:models?category=image`. The runner NEVER silently fakes or drops a step without user consent.

---

## 4. Built-In One-Click Presets

Built-in presets are read-only templates shipped with the Host (users can **Run**, **Duplicate & Edit**, or **Export to Automation Portal**):

1. **Photo: Upscale -> Face Restore -> Caption** (`input: Image`, `outputs: Image + Text`)
   - Step 1: `image.upscale` (`tier: balanced`, `scale: 2`)
   - Step 2: `image.face_restore` (`fidelity: 0.7`, `keepCopy: true`) — capability-gated per §3.4
   - Step 3: `vision.caption` (`style: detailed`, `keepCopy: true`)
2. **Audio: Transcribe -> Summarise -> Read Aloud (TTS)** (`input: Audio`, `outputs: Text + Audio`)
   - Step 1: `audio.transcribe` (`language: auto/en`)
   - Step 2: `chat.complete` (preset: Summarise into concise spoken bullets, `keepCopy: true`)
   - Step 3: `speech.tts` (`builtin_voice: default`, `speed: 1.0`, `keepCopy: true`)
3. **Prompt: Generate Image -> Upscale 2x** (`input: None` + prompt, `outputs: Image`)
   - Step 1: `image.generate` (user's default image model, prompt asked at run time)
   - Step 2: `image.upscale` (`tier: balanced`, `scale: 2`, `keepCopy: true`)
4. **Scan: Read Text (OCR) -> Summarise** (`input: Image`, `outputs: Text`)
   - Step 1: `vision.ocr`
   - Step 2: `chat.complete` (preset: Summarise key points, `keepCopy: true`)
5. **Clip: Upscale Video (Overnight-Friendly)** (`input: Video`, `outputs: Video`, `defaultSchedule: overnight`)
   - Step 1: `video.upscale` (`tier: balanced`, `scale: 2`, `steady: true`, `keepCopy: true`)

---

## 5. Execution Engine, Progress, Cancel, Ease-Off & Overnight Queue

### 5.1 Run Lifecycle & State Machine
States: `queued` -> `running` -> (`paused` <-> `running`) -> `succeeded` | `failed` | `cancelled`.

Each `RecipeRun` tracks:
- `runId`: `rcp_<32hex>`
- `recipeId`, `recipeName` (title only — never logs prompt/file content, preserving `api-v1.md` privacy guarantee and `UnattendedBatchScheduler` titles-only feed)
- `currentStepIndex` (0-based), `totalSteps`
- `overallProgress` (`0.0..1.0` = `(completedSteps + currentStepProgress) / totalSteps`, monotonic)
- `steps[]`: `{ stepId, kind, state, progress, stage, startedAt, finishedAt, error? }`
- `pausedReason`: `null` | `"paused_for_game"` | `"paused_ease_off"` | `"waiting_overnight_window"` | `"paused_by_user"`
- `publishedOutputs[]`: `{ stepId, kind, fileName, path, bytes, contentType }` (populated only after atomic `Publish`)

### 5.2 Intermediate Handoff & Cleanup
- Step 1 reads the user's source file strictly read-only (`FileAccess.Read, FileShare.Read`) and copies/uploads it into `.work\rcp_<hex>\input\` (or `POST /host/uploads` for steps requiring an `upl_...` ID).
- Each step writes its output into `.work\rcp_<hex>\step_<nn>\output.<ext>`.
- When Step $k$ finishes:
  - If `KeepCopy == true` (or $k$ is the final step), Host stages the file for final publish.
  - Once Step $k+1$ has consumed Step $k$'s output (or at run completion), intermediate `.work\rcp_<hex>\step_<nn>\` files and temporary `upl_...` uploads are deleted.
- **Error rollback policy:**
  - If Step $k$ fails:
    - Any remaining steps (`k+1..N`) are marked `skipped`.
    - All temporary `.work` files and run-owned uploads are cleaned up.
    - **Partial outputs:** By default, outputs from earlier steps that had `KeepCopy == true` are NOT silently discarded if already published, OR (cleaner atomic default) final publishing happens at the end of the run so a failed run produces zero partial clutter unless the user clicks **"Save completed step outputs"** before dismissing the error (`ASSUMPTION`: atomic publish at run end is the safer default; completed step artifacts remain in `.work\rcp_<hex>\` only if `state == failed` until the user dismisses or chooses "Save partial copy", then `CleanWorkFolder` removes them).
- **Cancel:**
  - Cancelling a `queued` or `paused` run immediately marks it `cancelled` and cleans `.work\rcp_<hex>\`.
  - Cancelling a `running` run forwards cancellation to the active child job (`DELETE /host/image/jobs/{id}`, `DELETE /host/image/upscales/{id}`, `DELETE /host/speech/jobs/{id}`, or `CancellationToken` for chat/vision/transcribe), awaits child termination, deletes partial `.work` files, and leaves zero published outputs and zero changes to the source file.

### 5.3 Gaming Ease-Off & Overnight Queue Integration
- **Gaming ease-off (`pause_media_jobs_while_gaming`, `UnattendedBatchScheduler`, `AiHostRuntime.EaseOff`):**
  - Before starting each step $k$, the recipe runner checks `UnattendedBatchScheduler.CanRunNextBatchJob()` and `BatchSchedulePolicy` (`HostShell.cs:1595`).
  - If a full-screen game or active `EaseOff` lease is detected:
    - A currently running non-resumable step (e.g. single image job, chat completion) finishes cleanly (matching `api-v1.md:820`), while a resumable step (`video.upscale`) pauses at its next segment boundary (`api-v1.md:1255`).
    - The recipe enters `state: "paused"`, `pausedReason: "paused_for_game"` (or `"paused_ease_off"`), keeping completed intermediate artifacts safely inside `.work\rcp_<hex>\`.
    - Once the game has been gone for 10 seconds (or ease-off ends), the recipe automatically resumes at Step $k$ without redoing Steps $1..k-1$.
- **Overnight Queue (Wave B `host-overnight-queue`):**
  - Users can click **Run now** or **Queue for tonight** (`schedule: "overnight"`).
  - Overnight recipes enter `UnattendedBatchScheduler` with `X-Portal-Priority: batch`, record titles-only events via `UnattendedBatchScheduler.RecordJobEvent(runId, recipeName, status)` (visible in `GET /v1/events/feed` and Home > Live card), surface in the Wave B morning report notification, and allow the PC to sleep once the queue drains.

### 5.4 Host HTTP API & Admin Control Pipe (Additive v1)
- Exposed on loopback (same-PC apps & Admin Control Pipe; `404 feature_disabled` over LAN/relay in v1 unless explicitly enabled later):
  - `GET /host/recipes` — list built-in and user recipes (`{ "object": "list", "data": [...] }`).
  - `POST /host/recipes` / `PUT /host/recipes/{id}` / `DELETE /host/recipes/{id}` — manage user recipes (built-in presets return `403 read_only`).
  - `POST /host/recipes/{id}/runs` — start or queue a run (`202 Accepted` + `Location: /host/recipes/runs/{runId}`). Inputs are passed as `upload_id` (`upl_...`) or text prompt, never raw arbitrary filesystem paths over HTTP (the Host's own UI uses the Admin Control Pipe and uploads/copies read-only from the user's picked file).
  - `GET /host/recipes/runs/{runId}` — poll per-step state, progress, `paused_reason`, and `published_outputs`.
  - `DELETE /host/recipes/runs/{runId}` — cancel a run.
  - `GET /host/recipes/{id}/export/autoportal` — returns the exported `.autoportal` JSON document (`application/json`).
- `GET /host/capabilities` adds `"recipes": { "available": true, "version": 1 }` and lists `"recipes"` in `endpoints`.

---

## 6. Export Recipes as Automation Portal Flows

Grounded in real `AutomationPortal` code (`AutomationPortal.Core\Storage\ShortcutLibraryBase.cs`, `AutomationPortal.Core\Model\Shortcut.cs`, `AutomationPortal.Core\Values\ParamValue.cs`, `AutomationPortal.Core\Values\VarRef.cs`, `AutomationPortal.Core\Integration\LaunchArguments.cs`, `AutomationPortal.App\AppHost.Launch.cs`, `AutomationPortal.Actions.Documents\Ai\AiActions.cs`, `AiProviders.cs`).

### 6.1 Exact `.autoportal` Package Format (`ShortcutPackage` v1)
- **File extension:** `.autoportal`
- **Encoding:** UTF-8 without BOM, indented JSON (`AutomationPortalJson.Indented`: `camelCase` property names, `camelCase` string enums, `null` properties omitted).
- **Top-level envelope** (`ShortcutPackage.Serialize`):
  ```json
  {
    "format": "autoportal.shortcut",
    "version": 1,
    "shortcut": {
      "id": "<new Guid>",
      "name": "<recipe.name>",
      "description": "<recipe.description>",
      "icon": "Sparkle24",
      "color": "indigo",
      "showInQuickRun": true,
      "showInSendTo": false,
      "acceptsInput": ["image"],
      "whenNoInput": "askForFiles",
      "actions": [ ... ],
      "importQuestions": [ ... ],
      "createdAt": "2026-12-07T15:30:00Z",
      "modifiedAt": "2026-12-07T15:30:00Z",
      "schemaVersion": 1
    }
  }
  ```
- **Parameter encoding** (`ParamValue` tagged union discriminated by `"t"`):
  - Text with inline variable: `{"t":"text","parts":["Summarise this transcript:\n",{"var":{"kind":"output","uid":"s1a2b3c4d5"}}]}`
  - Variable reference: `{"t":"var","ref":{"kind":"output","uid":"s1a2b3c4d5"}}` or `{"t":"var","ref":{"kind":"input"}}`
  - Choice: `{"t":"choice","v":"portal-ai-host"}`
  - Number: `{"t":"num","v":2}`
  - Boolean: `{"t":"bool","v":true}`
  - Ask each time: `{"t":"ask"}`
- **Input mapping (`acceptsInput` & `whenNoInput`):**
  - `Image` -> `acceptsInput: ["image"]`, `whenNoInput: "askForFiles"`
  - `Audio` / `Video` -> `acceptsInput: ["file"]`, `whenNoInput: "askForFiles"`
  - `Text` -> `acceptsInput: ["text", "file"]`, `whenNoInput: "useClipboard"`
  - `None` (prompt-only) -> `acceptsInput: []`, `whenNoInput: "continueWithNothing"` (first step's `prompt` uses `{"t":"ask"}`)

### 6.2 Step-to-Action Mapping Table

| Host Recipe Step | Exported `actionId` | Exists in Automation Portal today? | Exact Parameters & Chaining |
|---|---|---|---|
| `chat.complete` (summarise) | `ai.summarize` | **Yes** (`AiActions.cs:114`) | `text`: `Var(prevUid)`, `length`: `Choice("medium")`, `provider`: `Choice("portal-ai-host")` (`AiProviderIds.PortalAiHost`) |
| `chat.complete` (rewrite) | `ai.rewrite` | **Yes** (`AiActions.cs:141`) | `text`: `Var(prevUid)`, `style`: `Choice(...)`, `provider`: `Choice("portal-ai-host")` |
| `chat.complete` (translate) | `ai.translate` | **Yes** (`AiActions.cs:169`) | `text`: `Var(prevUid)`, `language`: `Choice(...)`, `provider`: `Choice("portal-ai-host")` |
| `chat.complete` (custom prompt) | `ai.ask` | **Yes** (`AiActions.cs:63`) | `prompt`: `Text(...)`, `input`: `Var(prevUid)`, `answerAs`: `Choice("text")`, `provider`: `Choice("portal-ai-host")` |
| `vision.caption` | `host.captionImage` (or `ai.describeImage`) | `ai.describeImage` exists (`AiActions.cs:223`), **but verified gap:** `PortalAiHostProvider.Info.SupportsImages` is currently `false` (`PortalAiHostProvider.cs:14`). | Companion Automation Portal PR adds `host.captionImage` calling `POST /host/vision/caption` (and/or enables `SupportsImages` on `PortalAiHostProvider`). |
| `vision.ocr` | `img.readText` (or `host.ocrImage`) | `img.readText` **Yes** (`OnDeviceImagingActions.cs`) | `images`: `Var(prevUid)`. Optional `host.ocrImage` for Host OCR models. |
| `image.generate` | `host.generateImage` | **New** (companion PR in `AutomationPortal`) | `prompt`: `Text`/`Ask`, `model`, `width`, `height`, `steps`, `cfgScale`. Calls `POST /host/image/jobs`. |
| `image.upscale` | `host.upscaleImage` | **New** (companion PR) | `image`: `Var(prevUid\|input)`, `tier`: `Choice("balanced")`, `scale`: `Num(2)`, `device`: `Choice("auto")`. Calls `POST /host/image/upscales`. |
| `image.face_restore` | `host.faceRestore` | **New** (companion PR, gated on §3.4) | `image`: `Var(prevUid)`, `fidelity`: `Num(0.7)`. |
| `video.upscale` | `host.upscaleVideo` | **New** (companion PR) | `video`: `Var(prevUid\|input)`, `tier`: `Choice("balanced")`, `scale`: `Num(2)`, `steady`: `Bool(true)`. |
| `audio.transcribe` | `host.transcribeAudio` | **New** (companion PR) | `audio`: `Var(prevUid\|input)`, `language`: `Text("en")`. Calls `POST /v1/audio/transcriptions`. |
| `speech.tts` | `host.synthesizeSpeech` | **New** (companion PR) | `text`: `Var(prevUid)`, `voice`: `Text(...)`, `speed`: `Num(1.0)`. Calls `POST /host/speech/jobs`. |
| Final copy save | `file.save` | **Yes** (`ChangeActions.cs`) | `content`: `Var(lastUid)`, `askWhere`: `Bool(false)` / `ImportQuestion` for output folder, `overwrite`: `Bool(false)` (always unique copy!). |
| Whole-recipe wrapper | `host.runRecipe` | **New** (companion PR) | `recipeId`: `Text(recipe.id)`, `input`: `Var(input)`. Runs the recipe inside Host with full gaming ease-off, intermediate cleanup, and overnight queue support. |

> **Compatibility note (verified in `ShortcutLibraryBase.cs:100`):** If the user imports a `.autoportal` file containing a `host.*` action into an older Automation Portal build that has not yet shipped the companion `host.*` actions, `ShortcutPackage.Inspect` safely flags those steps as `ImportWarningKind.Unknown` in the import review dialog. Before exporting, Host displays a concise tooltip/warning when the recipe uses `host.*` actions that require Automation Portal vNext (`ASSUMPTION`: minimum version string checked via `PackageCapabilities` or manifest once companion PR lands).

### 6.3 Example Exported `.autoportal` (`audio -> transcribe -> summarise -> TTS`)

```json
{
  "format": "autoportal.shortcut",
  "version": 1,
  "shortcut": {
    "id": "a1b2c3d4-e5f6-4a7b-8c9d-0e1f2a3b4c5d",
    "name": "Transcribe, summarise & read aloud",
    "description": "Exported from Portal AI Host recipe: Audio -> Transcribe -> Summarise -> TTS (copies only).",
    "icon": "Sparkle24",
    "color": "teal",
    "showInQuickRun": true,
    "showInSendTo": false,
    "acceptsInput": ["file"],
    "whenNoInput": "askForFiles",
    "actions": [
      {
        "uid": "rcpstep001",
        "actionId": "host.transcribeAudio",
        "outputName": "Transcript",
        "parameters": {
          "audio": { "t": "var", "ref": { "kind": "input" } },
          "language": { "t": "text", "parts": ["en"] }
        },
        "onError": { "mode": "stop", "retries": 0, "retryDelaySeconds": 1 }
      },
      {
        "uid": "rcpstep002",
        "actionId": "ai.summarize",
        "outputName": "Summary",
        "parameters": {
          "text": { "t": "var", "ref": { "kind": "output", "uid": "rcpstep001" } },
          "length": { "t": "choice", "v": "short" },
          "provider": { "t": "choice", "v": "portal-ai-host" }
        },
        "onError": { "mode": "stop", "retries": 0, "retryDelaySeconds": 1 }
      },
      {
        "uid": "rcpstep003",
        "actionId": "host.synthesizeSpeech",
        "outputName": "Spoken summary",
        "parameters": {
          "text": { "t": "var", "ref": { "kind": "output", "uid": "rcpstep002" } },
          "speed": { "t": "num", "v": 1 }
        },
        "onError": { "mode": "stop", "retries": 0, "retryDelaySeconds": 1 }
      },
      {
        "uid": "rcpstep004",
        "actionId": "file.save",
        "outputName": "Saved copy",
        "parameters": {
          "content": { "t": "var", "ref": { "kind": "output", "uid": "rcpstep003" } },
          "overwrite": { "t": "bool", "v": false }
        },
        "onError": { "mode": "stop", "retries": 0, "retryDelaySeconds": 1 }
      }
    ],
    "importQuestions": [],
    "schemaVersion": 1
  }
}
```

### 6.4 Import Handoff (`automationportal://import` & Save-As)
1. **Open in Automation Portal (1-click):**
   - Host writes the `.autoportal` file (UTF-8, no BOM) to a **local non-network drive path** under Host's export staging folder: `%LOCALAPPDATA%\Packages\<HostPFN>\LocalState\exports\<unique-slug>.autoportal` (strictly satisfying `LaunchArguments.LinkImportProblem` in `AutomationPortal.Core\Integration\LaunchArguments.cs:202-213`, which rejects UNC paths, mapped network drives, and non-`.autoportal` extensions).
   - Host launches `automationportal://import?file=<Uri.EscapeDataString(localPath)>` via `Windows.System.Launcher.LaunchUriAsync`.
   - Automation Portal opens `ReviewImportAsync` (`AppHost.Launch.cs:490-505`), shows the step count and any `ShortcutPackage.Inspect` warnings, asks the user to confirm before adding, never overwrites an existing shortcut, and strips hotkeys/aliases/SendTo on import.
   - If Automation Portal is not installed (`QueryUriSupportAsync` returns unavailable), Host gracefully falls back to **Save `.autoportal` file...** and offers a link to install Automation Portal.
2. **Save-As `.autoportal` file:**
   - Standard `FileSavePicker` with `.autoportal` filter; uses `AtomicFile.Write` so a partial write never occurs.
   - Users can double-click the saved file later or run `AutomationPortal.exe --import <path>`.
3. **Export mode toggle:**
   - **Editable steps** (default — expands each Host step into an `ActionInstance`).
   - **Single Host recipe step** (`host.runRecipe` — keeps execution inside Host with full gaming ease-off & overnight queue).

---

## 7. UI, Discoverability, Accessibility & Localization

### 7.1 Navigation & Entry Points
- **`MainWindow.xaml` `NavigationView.MenuItems`:** Add `NavRecipes` (`Tag="recipes"`, icon glyph `&#xE9F5;` / `Repair` or `Play`) between `NavTryIt` and footer items.
- **Command Palette (`Ctrl+K`):** Register `Recipes`, `New recipe`, and each pinned/built-in recipe for instant keyboard launch.
- **Labels and tooltips only:** Every card, button, chip, and step row uses concise labels; explanations, parameter hints, and copies-only notices live in `ToolTipService.ToolTip` and `AutomationProperties.HelpText` — no multi-sentence inline prose blocks.

### 7.2 Recipes Page Layout
1. **Header bar:**
   - Page title (`Recipes`), `+ New recipe` button, filter chips (`All`, `Built-in`, `My recipes`).
2. **Recipe Gallery (left / top grid):**
   - Compact cards showing: icon, recipe name, step pipeline badges (e.g. `Image -> Upscale -> Caption`), availability dot (green = ready, amber = missing model with tooltip), primary **Run** button, and overflow `...` menu (`Queue for tonight`, `Duplicate & edit`, `Export to Automation Portal`, `Save .autoportal...`, `Delete` for user recipes only).
   - Built-in presets cannot be deleted (only duplicated).
3. **Step Builder (flyout / editor pane):**
   - Recipe name input, input-type badge (derived from Step 1).
   - Ordered step list with **Move Up**, **Move Down**, **Remove**, **Keep copy** toggle, and compact parameter controls (tier, scale, voice, prompt template, model).
   - **Add step** button shows **only** steps whose `InputKind` matches the previous step's `OutputKind` (preventing invalid chains by construction).
   - Footer: **Save**, **Run test**, **Export to Automation Portal**.
4. **Active Run Strip / Drawer:**
   - Shows recipe name, step progress list (`Step 2 of 3: Upscaling — 45%`), `Paused for gaming` / `Queued for tonight` chip when applicable, **Cancel** button, and on completion: **Open copy**, **Show in folder**, and per-run feedback controls (§8).

### 7.3 Accessibility
- Every interactive control sets `AutomationProperties.Name` and `AutomationProperties.HelpText` via `x:Uid`.
- Keyboard navigation: full `Tab` / arrow-key traversal in gallery and step list; `Ctrl+N` (New recipe), `Ctrl+Enter` (Run selected recipe), `Escape` (Cancel/close editor).
- Screen-reader live announcements (`AutomationPeer.RaiseNotificationEvent`) on step transition, pause for gaming, completion, and error.
- High-contrast theme tokens (`ThemeResource`) and minimum 44x44 px hit targets on icon buttons.

### 7.4 Localization (All 20 Locales, `.resw` Middle-Block Rule)
- All new UI strings, tooltips, `AutomationProperties.Name`, step titles, and built-in preset names/descriptions MUST be added to all 20 shipped locales under `src/PortalAIHost.App/Strings/<locale>/Resources.resw`:
  `ar-SA`, `de-DE`, `en-US`, `es-ES`, `fr-FR`, `hi-IN`, `id-ID`, `it-IT`, `ja-JP`, `ko-KR`, `nl-NL`, `pl-PL`, `pt-BR`, `ru-RU`, `sv-SE`, `th-TH`, `tr-TR`, `vi-VN`, `zh-Hans`, `zh-Hant`.
- **`.resw` middle-block rule:** Insert new `<data>` entries into the middle section of each `.resw` file (never appended at the bottom), preserving valid XML, UTF-8 encoding, and `{0}`/`{1}` format placeholders across all 20 locales, including RTL layout mirroring for `ar-SA`.

---

## 8. Feedback & Learning

Per the fleet-wide standing rule (`inbox.md` lines 302–317):

1. **Global entry:** Uses Portal AI Host's existing "Send feedback" menu entry (`MenuFeedback` in `MainWindow.xaml` + Help/About page) with types `idea` / `problem` / `praise`, optional window-only screenshot (`PrintWindow` on Host's own `HWND`, never full screen), preview of exactly what will be sent, routed via existing Sentry user-feedback channel respecting opt-out settings.
2. **Per-recipe-run AI result feedback:**
   - On every completed recipe run card, show compact **Thumbs up** / **Thumbs down** buttons with an optional short reason picker (e.g. `Quality`, `Too slow`, `Wrong model`, `Step order`) and optional note.
   - Where a step produced text (caption, OCR, transcript, summary), offer **"Correct this"** to edit the copied output file (creating/updating only the Host copy, never the original input).
3. **Self-improvement loop (local first):**
   - Local feedback records (recipe ID, step kinds, model IDs, timing, thumbs up/down, user's preferred tier/model adjustments) are stored strictly in `<hostDataRoot>\feedback\recipes-feedback.json` (never storing user prompts, images, audio, or file paths).
   - Used locally to suggest better default step parameters (e.g. preferring `fast` vs `balanced` upscale tier when the user repeatedly marks `Too slow`, or remembering preferred TTS voice/summary length) — always as a user-confirmable suggestion.
   - Viewable and one-click clearable in **Settings > Feedback & learning**.
4. **Developer loop (opt-in only):**
   - Only when the user opts in, aggregated/anonymised recipe feedback (preset ID, step sequence kinds, thumbs rating, optional reason text) may be sent via the Sentry user-feedback channel.
   - **Hard privacy rule:** Never send user photos, audio, video, transcripts, prompts, or file paths unless the user explicitly ticks **"Include this example"** on that single feedback item and reviews the preview before sending.

---

## 9. Test Plan (for `fleet/host-recipes`)

1. **Copies-Only / Non-Destructive Verification (`RecipeNonDestructiveTests`):**
   - Run recipes against read-only input files (including files with `FileAttributes.ReadOnly` set and open read handles); assert source file SHA-256, length, and `LastWriteTimeUtc` are bit-for-bit unchanged on success, failure, and cancellation.
   - Assert no files are created in the source file's directory.
   - Assert concurrent/repeated runs of the same recipe on the same input produce uniquely named copies (`AtomicFile.UniquePath` / ` (2)`, ` (3)`) and never overwrite an existing output.
2. **Typed Step Chaining & Validation (`RecipeValidationTests`):**
   - Valid chains (`Image -> Image -> Text`, `Audio -> Text -> Text -> Audio`, `None -> Image -> Image`) pass validation.
   - Mismatched port types (`Audio -> image.upscale`, `Text -> vision.caption`), empty step lists, unknown step kinds, and out-of-range parameters are rejected with clear field-level errors.
   - Missing capability / uninstalled model (`image.face_restore`, `vision.caption` without model) reports exact missing requirement without crashing.
3. **Execution, Error Rollback & Work-Folder Cleanup (`RecipeRunnerTests`):**
   - Step 2 failure stops Step 3 (`skipped`), cleans up `.work\rcp_<hex>\` and run-owned uploads, leaves zero partial clutter in final output folders, and leaves input untouched.
   - Mid-step cancellation cancels the active child job, cleans up partial outputs and `.work\rcp_<hex>\`, and transitions run state to `cancelled`.
   - Crash-recovery `SweepStaleWork()` handles `running`, `cancelled`, `finished`, and corrupt `rcp_*` folders without touching non-`rcp_*` directories.
   - Long audio (>120 s) chunking splits read-only input into `.work` chunks, transcribes in order, and cleans chunks afterward.
4. **Gaming Ease-Off & Overnight Queue (`RecipeSchedulingTests`):**
   - Active gaming/ease-off pauses the recipe cleanly between steps (`paused_for_game`) while preserving completed step intermediates, and resumes from the paused step once clear.
   - Overnight-scheduled recipes record titles-only events in `UnattendedBatchScheduler` (assert no prompt text or file paths appear in `GetReadOnlyFeed()`).
5. **Automation Portal `.autoportal` Export Validation (`RecipeAutomationPortalExportTests`):**
   - Exported JSON validates against `ShortcutPackage` v1 envelope (`format == "autoportal.shortcut"`, `version == 1`, UTF-8 no BOM, camelCase keys, valid `ParamValue` `"t"` tags, valid `VarRef` `output` UIDs referencing strictly earlier actions).
   - Cross-repo schema test (fixture JSON deserialized by `AutomationPortal.Core.ShortcutPackage.Parse` or equivalent contract test) confirms zero `JsonException` / `LibraryException`.
   - Every exported `file.save` action has `overwrite: false`.
   - Exported `automationportal://import?file=...` URI uses a local non-network drive path ending in `.autoportal` (passing `LinkImportProblem` rules).
6. **Localization & Accessibility (`LocalizationTests`):**
   - All 20 `.resw` files parse as valid XML, contain every new `Recipes*` key, and preserve `{0}`/`{1}` placeholder parity.
   - XAML controls have `AutomationProperties.Name` and tooltips.

---

## 10. Open Assumptions & Decisions for Coordinator Review

1. **`ASSUMPTION` — `image.face_restore` rollout:** Confirm whether Wave G v1 ships `image.face_restore` as capability-gated (waiting for a separate licence-cleared face-restore model PR / ComfyUI workflow) while `photo -> upscale -> caption` works immediately once a caption model is installed.
2. **`ASSUMPTION` — Multi-output recipe folder layout:** Confirm whether multi-output recipes (e.g. restored image + caption `.txt`) publish together into `<generatedRoot>\recipes\<yyyyMMdd-HHmmss>-<runId>\` while single-output recipes publish directly into `<generatedRoot>\images\` / `videos\` / `audio\`.
3. **`ASSUMPTION` — Audio > 120 s chunking:** Confirm using bundled `ffmpeg` in `.work\rcp_<hex>\` to split >120 s audio into 115 s mono 16 kHz WAV chunks for `POST /v1/audio/transcriptions` (which currently caps at `voice.max_transcribe_seconds = 120`).
4. **`ASSUMPTION` — Companion `AutomationPortal` PR:** Confirm scheduling a small follow-up branch in `AutomationPortal` to register `host.generateImage`, `host.upscaleImage`, `host.upscaleVideo`, `host.captionImage`, `host.ocrImage`, `host.transcribeAudio`, `host.synthesizeSpeech`, and `host.runRecipe` (plus enabling `SupportsImages` on `PortalAiHostProvider` when a vision model is installed) so exported `.autoportal` flows run end-to-end without `Unknown` step warnings.
