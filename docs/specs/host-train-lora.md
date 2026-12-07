# PortalAIHost Roadmap Wave C Spec: `host-train-lora` ("Train your own style")

- **Status:** Draft — Spec First (awaiting coordinator review before implementation)
- **Branch:** `fleet/host-spec-train-lora`
- **Target Repo:** `PortalAIHost`
- **Build Target (v1 is Personal-only):** **`v1` is strictly Personal-only** (`!BuildFlavour.IsStoreBuild`). Store builds (`-p:StoreBuild=true` / `STORE_BUILD`) completely exclude LoRA training UI, routes, and trainer downloads until a future wave clears all trainer licence and MSIX packaging gates.
- **Related Features:** `fleet/host-lora` (`LoraBaseFamilies`, `LoraFolderScanner`, `Models > LoRAs`), `FairScheduler` + `BatchSchedulePolicy` (gaming/GPU ease-off & overnight batch window), `AiHostRuntime` memory budget, `VisionService` (optional local auto-captioning).

---

## 1. Goal & Scope

Let Portal AI Host users train a personal LoRA adapter (`.safetensors`) locally on their own GPU from **10–50 images** to capture a visual **Style**, **Object**, or **Character**, and immediately use it in `Models > LoRAs` across Portal apps — with **zero cloud uploads**, **strict read-only handling of source images**, and a **mandatory non-skippable consent and privacy confirmation**.

### Out of Scope for Wave C v1
- Cloud/remote GPU training or uploading datasets to any server.
- Full model fine-tuning (DreamBooth full weights) or LLM/audio LoRA training.
- CPU-only or Vulkan training backends (see Section 5.3).
- Automatic shipping of a Python/PyTorch trainer inside the Microsoft Store MSIX package (see Section 5.4).

### Store vs Personal (`v1`)
- **Personal builds (`!BuildFlavour.IsStoreBuild`):** **`v1` is Personal-only.** Enables the full LoRA training wizard, trainer download/verification, local auto-captioning, and `Models > LoRAs` export.
- **Microsoft Store builds (`STORE_BUILD` / `BuildFlavour.IsStoreBuild == true`):** **Excluded in `v1`.** The entry button is hidden, routes are disabled, and the Host IPC/service layer rejects training requests with `store_build_unsupported`.

---

## 2. User Workflow & Functional Requirements

### 2.1 Dataset Folder Picker (Strict Read-Only Source Guarantee)
- Users pick a single local folder containing **10 to 50 images** (`.png`, `.jpg`, `.jpeg`, `.webp`).
  - `< 10` valid images: blocked with a clear inline count message ("Select a folder with at least 10 images").
  - `> 50` valid images: blocked or truncated only after explicit user choice; v1 hard-caps a training job at 50 images to bound disk, VRAM, and runtime.
  - Reparse points / symlinks pointing outside the selected folder are skipped (matching `LoraFolderScanner`'s reparse-point guard).
- **Read-Only Source Guarantee:**
  - Portal AI Host **NEVER** writes, renames, crops in-place, deletes, or adds `.txt` caption files inside the user's selected source folder.
  - On job start (only *after* consent is confirmed), Host copies the validated images into its isolated private training workspace:
    - Standard install: `%LOCALAPPDATA%\PortalAIHost\training\workspaces\<job-id>\dataset\`
    - Portable mode: `<portable-data-dir>\training\workspaces\<job-id>\dataset\`
  - All EXIF orientation fixes, aspect-ratio bucketing/resizing, and `.txt` caption files are written exclusively inside `<workspace>\dataset\`.

### 2.2 Captions & Trigger Word
Users choose one of two local captioning modes:
1. **Trigger word only (default / fastest):** User enters a short unique trigger token (e.g., `sks_watercolor`, validated as ASCII alphanumeric + `_`/`-`, 3–32 chars). Host writes `<image-stem>.txt` containing the trigger word (plus optional preset class token) into `<workspace>\dataset\`.
2. **Optional local auto-captioning:** Uses the Host's already-installed local vision/chat model (`VisionService` caption endpoint or local VLM) to generate a concise description per copied image, prepended with the trigger word.
   - Runs 100% locally; never calls external APIs.
   - If no local vision model is installed, the toggle is disabled with a tooltip pointing to `Models` to install one.
   - Users can inspect or edit generated captions in-place inside `<workspace>\dataset\` before training starts.

### 2.3 Training Presets
Three presets hide raw optimizer/scheduler complexity while staying predictable across base-model families:

| Preset | Intended Use | Trigger Word | Default Recommended Strength | Default Steps (`ASSUMPTION`) | Default Rank / Alpha (`ASSUMPTION`) | Notes |
|---|---|---|---|---|---|---|
| **Style** | Artistic brushwork, lighting, palette, illustration style | Optional (recommended) | `0.80` | 800–1200 | Rank 16 / Alpha 16 | Higher caption diversity helps isolate style from subject. |
| **Object** | Product, prop, vehicle, pet | Recommended | `0.80` | 800–1000 | Rank 16 / Alpha 16 | Benefits from varied backgrounds/angles in the 10–50 images. |
| **Character** | Person, avatar, mascot | Required | `0.85` | 1000–1500 | Rank 16 / Alpha 16 | Conservative learning rate to reduce overfitting; enforces `"no minors, no real person without their consent, no explicit likeness"` consent gate. |

> `ASSUMPTION`: Exact per-family default learning rates, resolutions (e.g., 1024 for SDXL/FLUX, 480p/720p keyframes for Wan 2.2), gradient accumulation, and `bf16`/`fp8` quantization profiles will be validated empirically against the chosen Wave C trainer adapter before enabling each base-model family in the UI.

### 2.4 Progress, Preview Samples, Cancel & Resource Controls
- **Live Progress:**
  - Job phases: `Queued` → `PreparingWorkspace` → `Captioning` → `Training` → `Exporting` → `Completed` | `Paused` | `Cancelled` | `Failed`.
  - Displays step `current / total`, current epoch, latest training loss, elapsed time, estimated time remaining (ETA), and GPU VRAM usage.
- **Preview Samples:**
  - Every `N` steps (e.g., every 200 steps, configurable in preset) the trainer emits a preview PNG into `<workspace>\previews\step-NNNN.png` using the trigger word + a safe preset-specific sample prompt.
  - The Training panel renders a live thumbnail strip so users can spot underfitting/overfitting early and cancel if desired.
- **Cancel:**
  - Cancelling terminates the entire trainer subprocess tree via a Windows Job Object (`JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`) so no orphaned `python.exe` process remains holding VRAM.
  - Partial weights are never moved into `<hostModelsFolder>/loras/`.
- **Gaming & GPU Ease-Off Integration:**
  - Integrates directly with `BatchSchedulePolicy` (`src/Portal.AiHost.Core/Scheduling/BatchSchedulePolicy.cs`): `PauseOnBattery`, `PauseDuringHighGpuLoad` (`HighGpuLoadThresholdPercent`, default 70%), and the existing gaming pause gate.
  - When gaming or GPU ease-off triggers, Host signals the trainer to save a resumable checkpoint at the next step boundary, terminates the trainer process to release 100% of VRAM, sets status to `Paused`, and automatically resumes from the latest checkpoint once the condition clears.
- **Overnight Queue Integration:**
  - Integrates with `BatchSchedulePolicy.OvernightOnly` (`DefaultOvernightStart = 22:00`, `DefaultOvernightEnd = 07:00`) and `FairScheduler` (`src/Portal.AiHost.Core/Scheduling/FairScheduler.cs`).
  - Adds a `"Queue for overnight"` button alongside `"Train now"`.
  - Uses a dedicated scheduler kind (`training`, 1 slot) coordinated with `AiHostRuntime` memory budget: before launching training, Host unloads idle inference engines to free VRAM; if an interactive inference request arrives while training is running, Host either queues or pauses training at the next checkpoint based on user priority settings (`ASSUMPTION`: default behavior is to pause training only on gaming/ease-off or explicit user pause, and warn interactive callers if VRAM is tight).

---

## 3. Direct Integration with `fleet/host-lora` (`Models > LoRAs`)

Wave C outputs drop directly into the discovery pipeline introduced by `fleet/host-lora`:

1. **Output Location:**
   - Written under `<hostModelsFolder>\loras\<base-family>\`, where `<base-family>` is a canonical `LoraBaseFamilies` constant (`sdxl`, `flux`, `wan2.2`, `wan2.1`, `sd1.5`, `qwen-image`).
   - Because `LoraFolderScanner.DefaultCandidateFolders(hostModelsFolder)` already scans `<hostModelsFolder>\loras` and infers `BaseModelFamily` from the relative path, existing discovery works immediately even before sidecar enrichment.
2. **Unique Filenames (Never Overwrite):**
   - Trainer writes to `<workspace>\output\model.safetensors` first.
   - On successful completion, Host atomically moves the verified `.safetensors` file to:
     `<hostModelsFolder>\loras\<base-family>\<safe-slug>-<YYYYMMDD>-<short8>.safetensors`
   - If a file with that name already exists, Host appends `-2`, `-3`, etc. Existing LoRA files are **never** overwritten.
3. **Metadata Sidecar (`<filename>.lora.json`):**
   - Written atomically alongside the `.safetensors` file:
   ```json
   {
     "schemaVersion": 1,
     "name": "Watercolor Sketch",
     "baseModelFamily": "sdxl",
     "baseModelId": "sdxl-base-1.0",
     "licence": "User-trained",
     "triggerWord": "sks_watercolor",
     "recommendedStrength": 0.8,
     "preset": "style",
     "createdUtc": "2026-12-07T15:30:00Z",
     "steps": 1000,
     "rank": 16,
     "trainerId": "ai-toolkit"
   }
   ```
   - **Privacy note:** The sidecar intentionally omits the user's original source folder path, filenames, and dataset captions.
   - **Base-model licence note:** `licence: "User-trained"` marks ownership of the adapter weights; the UI tooltip clarifies that generated outputs remain subject to the underlying base model's licence.
4. **Additive `LoraFolderScanner` Extension:**
   - Extend `DiscoveredLoraFile` / `LoraFolderScanner` (additive, backward-compatible) to read `<stem>.lora.json` when present and populate `DisplayName`, `BaseModelFamily`, `Licence`, `TriggerWord`, and `RecommendedStrength` in `Models > LoRAs` immediately upon job completion (triggering a `ModelCenter` refresh event).

---

## 4. Mandatory Consent & Privacy Screen

### 4.1 Non-Skippable Consent Gate
Before any source images are copied into the training workspace or any training process starts, the user **must** complete a dedicated, non-skippable Consent & Privacy confirmation step with two explicit unchecked-by-default checkboxes:

1. **Rights & Consent:** *"These images are my own, or I have explicit permission from every person shown in them."*
   - **Character preset mandatory addition (`preset == "character"`):** Must also explicitly confirm: **"no minors, no real person without their consent, no explicit likeness"** (enforced in both the UI copy and a dedicated `CharacterConsentConfirmed == true` flag on `ConsentConfirmation`).
2. **100% Local Processing:** *"I understand training runs completely locally on this PC. My images, personal faces, and training datasets are never uploaded."*

- The **"Start training"** / **"Queue for overnight"** button remains disabled until all required boxes are checked (2 boxes for `Style`/`Object`; including the Character-preset attestation for `Character`).
- There is **no** "Don't ask again" option for the rights & consent checkbox; each new training job requires explicit confirmation.
- The backend service (`TrainingService`) enforces the gate independently of the UI: starting a job without a signed-in-memory `ConsentConfirmation` record (`RightsConfirmed == true && LocalOnlyAcknowledged == true`, plus `CharacterRulesConfirmed == true` when `Preset == Character`) is rejected with error code `consent_required`.

### 4.2 100% Local & Offline Execution Guardrails
- Trainer subprocess launches with offline & zero-telemetry environment variables forced by Host:
  - `HF_HUB_OFFLINE=1`
  - `TRANSFORMERS_OFFLINE=1`
  - `DIFFUSERS_OFFLINE=1`
  - `WANDB_MODE=disabled`
  - `DO_NOT_TRACK=1`
- Training uses only base models already downloaded in Portal AI Host's local model store.
- `Portal.AiHost.CrashReports` must scrub training workspace paths, source folder paths, and caption text from any crash log or diagnostic bundle.

### 4.3 Local-Only Consent Audit Record
- Append-only local JSONL file at `%LOCALAPPDATA%\PortalAIHost\training\consent-audit.jsonl` (or portable equivalent).
- Stores **only** minimal non-PII fields:
  ```json
  {"jobId":"trn_01j...","timestampUtc":"2026-12-07T15:30:00Z","consentVersion":1,"preset":"character","imageCount":20,"accepted":true}
  ```
- Never stores source folder paths, image filenames, image hashes, faces, or captions. Never uploaded or synced.

### 4.4 Easy Deletion of Workspace & Dataset Copies
- Every finished, cancelled, or failed job exposes a prominent **"Delete training workspace"** button that removes `<workspace>\dataset\`, `<workspace>\checkpoints\`, and `<workspace>\previews\` while leaving:
  - The user's original source folder completely untouched.
  - The exported `.safetensors` + `.lora.json` in `Models > LoRAs` intact.
- An opt-in toggle **"Auto-delete copied dataset when training finishes"** (checked by default) cleans up `<workspace>\dataset\` immediately after successful export.
- Settings also provides **"Delete all training workspaces"** for one-click cleanup.

---

## 5. Personal-Only `v1` & Store Build Licence / Packaging Gate

### 5.1 Build Gating (`BuildFlavour.IsStoreBuild`) — `v1` is Personal-Only
- **`v1` is Personal-only:** Wave C ships exclusively in Personal builds (`!BuildFlavour.IsStoreBuild`).
- In `PortalAIHost.App.csproj`, Store builds define `STORE_BUILD` via `-p:StoreBuild=true`, exposed through `BuildFlavour.IsStoreBuild` (`src/PortalAIHost.App/Services/BuildFlavour.cs`).
- When `BuildFlavour.IsStoreBuild == true`:
  - The **"Train your own style"** button in `Models > LoRAs` is hidden.
  - The training page/wizard route is disabled.
  - The Host service / IPC handler rejects training requests with `store_build_unsupported`.
  - No trainer runtime or Python environment is downloaded or invoked.

### 5.2 Candidate Local LoRA Trainers — Verified Licence & Footprint Matrix

Verified against upstream GitHub repositories on 2026-12-07:

| Trainer | Verified GitHub URL | SPDX Licence | Supported Base Families | Runtime Footprint | Store / Commercial Packaging Risk | Recommendation |
|---|---|---|---|---|---|---|
| **`ostris/ai-toolkit`** | `https://github.com/ostris/ai-toolkit` | **MIT** | FLUX, SDXL, SD 3.5, Wan 2.1/2.2, Qwen-Image | Python 3.10–3.12 + PyTorch + Diffusers/PEFT (~4–8 GB with CUDA wheels) | **Low licence risk** (permissive MIT). Base-model licences still apply per model. MSIX size & Python runtime download policy remain Store blockers. | **Primary Wave C adapter** (unified image + video families, MIT). |
| **`kohya-ss/sd-scripts`** | `https://github.com/kohya-ss/sd-scripts` | **Apache-2.0** (core; MIT/BSD-3-Clause third-party deps e.g. `bitsandbytes`, `BLIP`) | SD 1.5, SD 2, SDXL, SD 3, FLUX | Python 3.10–3.12 + PyTorch + Accelerate (~4–7 GB with CUDA wheels) | **Low licence risk** (permissive Apache-2.0; requires NOTICE attribution). Same MSIX size/runtime blockers as above. | **Secondary / fallback adapter** for SDXL/SD1.5 if needed. |
| **`kohya-ss/musubi-tuner`** | `https://github.com/kohya-ss/musubi-tuner` | **Apache-2.0** (core; check upstream licences on ported model code dirs) | Wan 2.1, Wan 2.2, Qwen-Image, HunyuanVideo | Python 3.10+ + PyTorch (~4–7 GB with CUDA wheels) | **Low–Moderate licence risk** (verify ported model code subdirectories before Store). | **Specialized video/Wan 2.2 adapter** if `ai-toolkit` Wan 2.2 memory usage is too high. |
| **`bghira/SimpleTuner`** | `https://github.com/bghira/SimpleTuner` | **AGPL-3.0-or-later** | SDXL, SD 3, FLUX, PixArt, etc. | Python + PyTorch | **HIGH / DISQUALIFIED** — strong copyleft (AGPL-3.0) incompatible with closed-source Store distribution and creates network/coupling obligations. | **Do not use.** |
| **`Nerogar/OneTrainer`** | `https://github.com/Nerogar/OneTrainer` | **AGPL-3.0** | SD 1.5, SDXL, FLUX, etc. | Python + PyTorch | **HIGH / DISQUALIFIED** — strong copyleft (AGPL-3.0). | **Do not use.** |

### 5.3 Hardware Compute Requirements (NVIDIA CUDA vs AMD ROCm vs Vulkan)

| Backend | Windows Support | Minimum Hardware & VRAM | Python / PyTorch Packaging | Wave C Status |
|---|---|---|---|---|
| **NVIDIA CUDA** | Native Windows 10/11 | RTX 20-series+ (Compute Capability ≥ 7.5). 8 GB min (SD1.5/SDXL with grad checkpointing + 8-bit Adam), **12–16 GB+ recommended**, 16–24 GB for FLUX / Wan 2.2. | Official `pytorch.org` CUDA 12.x wheels (`pip`), native `bitsandbytes` & Flash/SDPA kernels. | **Tier 1 — Supported at launch.** |
| **AMD ROCm (Windows)** | Windows 11 only (Radeon Adrenalin + ROCm SDK) | Officially RDNA 3+ (RX 7000/9000, modern Ryzen AI APUs); **16 GB+ VRAM recommended**. RDNA 2 requires unsupported overrides. | Official `pytorch.org` does **not** host Windows ROCm wheels; requires AMD `rocm-rel` wheel index. Standard `bitsandbytes` fails on Windows ROCm (must disable 8-bit Adam / QLoRA or use fp16/bf16 AdamW). | **Tier 2 — Experimental / Opt-in** (clearly flagged; Personal build only). |
| **Vulkan (`torchvulkan`)** | Windows 10/11 | Any Vulkan GPU | Community-maintained experimental backend; not supported by upstream PyTorch; missing PEFT/diffusers ops and severe training slowdown. | **Unsupported in v1.** Show clear hardware notice before setup. |
| **CPU** | Any | N/A | Standard PyTorch CPU | **Unsupported in v1** (impractically slow). |

### 5.4 Store Build Gate Exit Criteria (Future Release)
Before removing the `STORE_BUILD` guard in a future wave, all four gates must pass:
1. **Licence & Notice Audit:** Full transitive dependency audit of the pinned trainer + Python wheel lockfile added to `docs/THIRD-PARTY-NOTICES.md` (zero GPL/AGPL packages).
2. **Microsoft Store Policy Review:** Confirm compliance with Microsoft Store Policy 10.2 (no unreviewed runtime code downloads in MSIX, or approved optional add-on / signed companion package).
3. **Base-Model Licence Guard:** Store builds allow training only against base models with `commercial_ok == true` (excluding non-commercial bases such as `Qwen-Image` / `FLUX.1-dev` in Store mode, mirroring `LightningPresets.ForBuild(isStoreBuild)`).
4. **Footprint & Signing:** Verified signed runtime layout and reproducible offline wheel hash pinning.

### 5.5 Trainer Download & Cryptographic Hash Pinning (SHA-256)
Because `v1` downloads the optional trainer bundle on demand in Personal builds (never bundled in Store MSIX), every downloaded artifact MUST pass **cryptographic hash pinning** before extraction or execution:
1. **Pinned manifest:** Host embeds a versioned trainer lock manifest specifying the exact release/commit archive URL, expected byte size, and **SHA-256 digest** for:
   - The embedded Python runtime archive,
   - The pinned trainer repository archive (`ostris/ai-toolkit` at an immutable commit/tag), and
   - The pinned wheel lockfile / dependency wheels (`pip --require-hashes` against pinned wheel SHA-256 digests).
2. **Verify before execute (fail closed):**
   - Download into a staging `.part` path inside Host's own training runtime directory (`<DataRoot>\training\runtime\.staging\`).
   - Compute `SHA256.HashDataAsync` over the downloaded archive and compare in constant time against the pinned manifest digest **before** extracting or launching any subprocess.
   - Re-verify the installed trainer entrypoint hash/integrity prior to launching a training run; any hash mismatch, size mismatch, or missing pin **aborts immediately**, deletes the staged file, surfaces `trainer_hash_mismatch`, and **never** executes unverified code.

---

## 6. Architecture & Technical Design

### 6.1 Core Contracts & Services
- `src/Portal.AiHost.Core/Training/` (new folder):
  - `LoraTrainingModels.cs`: `LoraTrainingRequest`, `LoraTrainingPreset` (`Style`, `Object`, `Character`), `ConsentConfirmation`, `LoraTrainingProgress`, `LoraTrainingJobState`, `LoraSidecarMetadata`.
  - `ILoraTrainerBackend.cs`: abstraction over the external trainer process (`CheckEnvironmentAsync`, `RunAsync(workspace, config, progress, ct)`).
  - `AiToolkitTrainerBackend.cs`: Wave C implementation driving pinned `ostris/ai-toolkit` via YAML/JSON job config + structured stdout progress parser inside a Windows Job Object.
  - `TrainingWorkspaceManager.cs`: read-only source validation (10–50 images, no reparse points), copy + EXIF-orient/resize into `<workspace>\dataset\`, optional local captioning via `VisionService`, atomic export + unique filename generator + `.lora.json` sidecar writer, and workspace deletion.
  - `ConsentAuditLog.cs`: append-only local JSONL writer with strict non-PII schema.
  - `LoraTrainingService.cs`: enforces `BuildFlavour` / Store exclusion, enforces mandatory `ConsentConfirmation`, coordinates with `FairScheduler` (`training` kind) and `BatchSchedulePolicy` (gaming/GPU ease-off + overnight window), persists job state for pause/resume, and notifies `ModelCenter` on export.
- `src/Portal.AiHost.Contracts/`:
  - Additive IPC control messages for starting, pausing, resuming, cancelling, querying progress/previews, and deleting workspaces (source-generated JSON in `AiHostJsonContext.cs`).

---

## 7. UI & Localization

### 7.1 UI Entry Point & Design Rules
- **Entry Point:** `ModelsPage.xaml` → `Models > LoRAs` header bar → **"Train your own style"** button (hidden when `BuildFlavour.IsStoreBuild == true`).
- **Labels & Tooltips Only:** Keep all controls terse (label + `ToolTipService.ToolTip`). Avoid inline paragraphs except on the mandatory Consent & Privacy screen, where clarity is required.
- **Wizard / Panel Flow (4 compact steps):**
  1. **Setup:** Display name, Target base model (installed compatible families only), Preset (`Style` / `Object` / `Character`), Trigger word, Dataset folder picker (shows valid image count `10–50`), Auto-caption toggle, Auto-delete workspace toggle.
  2. **Consent & Privacy (Non-Skippable):** Two required checkboxes + local-only summary badge.
  3. **Run / Queue:** **"Train now"** or **"Queue for overnight"**, live progress bar, phase badge, step/loss/ETA readout, preview thumbnail strip, **Pause** / **Cancel** buttons.
  4. **Done:** **"Try in Playground"** button, **"Open in Models > LoRAs"** link, **"Delete training workspace"** button, and quick troubleshooting tips (Section 8).

### 7.2 Localization (20 Locales — `.resw` Middle-Block Rule)
All UI strings, tooltips, and `AutomationProperties.Name` / `HelpText` must be localized across all **20 locales** in `src/PortalAIHost.App/Strings/`:
`ar-SA`, `de-DE`, `en-US`, `es-ES`, `fr-FR`, `hi-IN`, `id-ID`, `it-IT`, `ja-JP`, `ko-KR`, `nl-NL`, `pl-PL`, `pt-BR`, `ru-RU`, `sv-SE`, `th-TH`, `tr-TR`, `vi-VN`, `zh-Hans`, `zh-Hant`.

- **`.resw` Middle-Block Rule:** Insert all new `<data>` entries into the middle block of each `Resources.resw` file (never at the very end before `</root>`) to prevent merge conflicts across parallel branches. Keep files valid XML, UTF-8 without BOM.
- **Planned Resource Key Prefix (`TrainLora_*`):**
  - `TrainLora_EntryBtn.Content` / `ToolTip` / `AutomationProperties.Name`
  - `TrainLora_Title`, `TrainLora_NameHeader`, `TrainLora_BaseModelHeader`, `TrainLora_PresetHeader`
  - `TrainLora_PresetStyle`, `TrainLora_PresetObject`, `TrainLora_PresetCharacter`
  - `TrainLora_TriggerHeader`, `TrainLora_FolderBtn`, `TrainLora_ImageCount` (`{0} images selected`)
  - `TrainLora_AutoCaptionToggle`, `TrainLora_AutoDeleteToggle`
  - `TrainLora_ConsentTitle`, `TrainLora_ConsentRightsCheck`, `TrainLora_ConsentLocalCheck`
  - `TrainLora_StartNowBtn`, `TrainLora_QueueOvernightBtn`, `TrainLora_PauseBtn`, `TrainLora_CancelBtn`
  - `TrainLora_StatusQueued`, `TrainLora_StatusPreparing`, `TrainLora_StatusCaptioning`, `TrainLora_StatusTraining`, `TrainLora_StatusPaused`, `TrainLora_StatusExporting`, `TrainLora_StatusCompleted`, `TrainLora_StatusCancelled`, `TrainLora_StatusFailed`
  - `TrainLora_DeleteWorkspaceBtn`, `TrainLora_TryNowBtn`, `TrainLora_OpenInLorasBtn`
  - `TrainLora_UnsupportedGpu`, `TrainLora_StoreUnavailable`, `TrainLora_UserTrainedBadge`
  - `TrainLora_TipOverfit`, `TrainLora_TipUnderfit`, `TrainLora_RetrainBtn`

### 7.3 Accessibility
- Every interactive control has localized `AutomationProperties.Name` and `AutomationProperties.HelpText`.
- Progress phase transitions and completion/error banners use `AutomationProperties.LiveSetting="Polite"`.
- Full keyboard navigation (Tab/Shift+Tab, Space/Enter to toggle checkboxes and presets, Esc to close when idle; Esc prompts confirmation if training is active).
- High-contrast theme support and RTL layout verification for `ar-SA`.

---

## 8. Feedback & Learning (Local-Only Iteration Loop)

To help users get good results without trial-and-error frustration (and without ever sending telemetry):
1. **Immediate Test Loop:** On completion, **"Try in Playground"** opens image generation with the newly trained LoRA pre-selected at its `recommendedStrength` and the `triggerWord` pre-filled in the prompt.
2. **Actionable Local Guidance:** Compact expandable tips on the Done card (labels + tooltips):
   - *Too strong / artifacts (overfitted):* "Lower strength to 0.5–0.7 in LoRAs, or retrain with fewer steps."
   - *Weak resemblance (underfitted):* "Use 15–30 varied images with clear lighting and include the trigger word in your prompt."
3. **Local Run History & One-Click Retrain:**
   - Stores a lightweight local summary per completed run (preset, image count, final loss, duration, peak VRAM, exported LoRA filename — no dataset paths/images) so users can compare runs.
   - **"Retrain with adjusted settings"** pre-populates the wizard with the previous preset and trigger word (re-requiring consent confirmation if a new dataset folder is picked).

---

## 9. Test Plan

All automated tests run in `Portal.AiHost.Core.Tests` and `PortalAIHost.App.Tests` using a deterministic fake `ILoraTrainerBackend` (no real GPU or Python install required in CI):

| # | Area | Test Case | Expected Result |
|---|---|---|---|
| 1 | **Consent Gate** | Attempt to start or queue a job with `RightsConfirmed=false` or `LocalOnlyAcknowledged=false`, or a `Character` preset job with `CharacterRulesConfirmed=false` (`"no minors, no real person without their consent, no explicit likeness"`) | Rejected with `consent_required`; workspace folder is NOT created; no files copied; no audit entry written. |
| 2 | **Consent Audit** | Start job with both consent flags accepted | Local `consent-audit.jsonl` appends 1 valid JSON line with `jobId`, `timestampUtc`, `consentVersion`, `preset`, `imageCount`, `accepted: true`; asserts zero occurrences of source folder path or image filenames. |
| 3 | **Read-Only Source** | Snapshot file list, SHA-256 hashes, and `LastWriteTimeUtc` of a 12-image source folder; run prepare → auto-caption → train → delete workspace | Source folder snapshot is byte-for-byte identical before and after; zero `.txt` or temp files created in source folder. |
| 4 | **Dataset Bounds & Safety** | Pass folder with 9 images, 51 images, and a symlink/reparse point to an outside file | `<10` and `>50` rejected with validation error; reparse point is ignored and never copied. |
| 5 | **Unique Output & No Overwrite** | Train two LoRAs with identical display name `"My Style"` and base family `"sdxl"` | Two distinct `.safetensors` and `.lora.json` files exist in `<hostModelsFolder>\loras\sdxl\`; first file's bytes and timestamp are untouched. |
| 6 | **Cancel Cleanliness** | Cancel job mid-training | Fake trainer receives cancellation token; zero `.safetensors` files appear in `<hostModelsFolder>\loras\`. |
| 7 | **`fleet/host-lora` Discovery** | Export trained LoRA + `.lora.json` sidecar, then run `LoraFolderScanner.Scan` | Discovered immediately with `BaseModelFamily="sdxl"`, `Licence="User-trained"`, `TriggerWord`, and `RecommendedStrength`. |
| 8 | **Store Build Exclusion** | Instantiate `ModelsViewModel` and `LoraTrainingService` with `isStoreBuild: true` | UI entry visibility is `false`; service `StartAsync` returns `store_build_unsupported`. |
| 9 | **Gaming / GPU Ease-Off & Overnight** | Simulate `BatchSchedulePolicy` with `OnBattery=true`, `GpuLoadPercent=85`, and `OvernightOnly=true` outside `22:00–07:00` | Job defers/pauses cleanly at checkpoint boundary and resumes when signals clear. |
| 10 | **Offline Env & Crash Scrub** | Inspect process start env vars of `AiToolkitTrainerBackend` and run crash scrubber on sample training error | `HF_HUB_OFFLINE=1`, `TRANSFORMERS_OFFLINE=1`, `WANDB_MODE=disabled`, `DO_NOT_TRACK=1` all set; dataset path/captions stripped from crash output. |
| 11 | **Trainer SHA-256 Hash Pinning** | Supply a tampered trainer archive or mismatched SHA-256 digest to the trainer installer/launcher | Download/launch aborts fail-closed with `trainer_hash_mismatch`, staged bytes are deleted, and trainer process is never started. |
| 12 | **Localization (20 Locales)** | Validate all 20 `Resources.resw` files | Valid XML, no UTF-8 BOM, every `TrainLora_*` key present and non-empty across all 20 locales. |
