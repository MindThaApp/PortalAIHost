# Portal AI Host — Model Parking, Swapping & Preemption Spec (`host-model-parking`)

- **Status:** Draft (Design Only)
- **Target Repo:** `PortalAIHost`
- **Builds On:** `ModelResidencyPool` ([docs/specs/host-multi-model.md](host-multi-model.md), [docs/design/multi-model-pool-core.md](../design/multi-model-pool-core.md)) and `ModelNegotiationService` ([docs/specs/model-negotiation.md](model-negotiation.md), [docs/design/model-negotiation-core.md](../design/model-negotiation-core.md))

---

## Executive Summary

Today `PortalAIHost` supervises `chat`, `chat.2`, and `embedding` inside `ModelResidencyPool`, while **image/video generation (`SdCppEngine`)**, **speech (`VoiceEngineClient`)**, and **music/stems (`AddonMusicWorker`)** sit outside pool eviction and cooldown coordination. As a result:

- A `chat -> voice -> picture -> video -> chat` workflow cannot automatically evict an idle `chat` model to free VRAM for an image or video render (`PlanGenerationAsync` only knows how to yield a CPU-only `chat.2`).
- When a `chat` model is unloaded between steps, `llama-server` exits under `--load-mode dio` (DirectIO), bypassing the Windows OS file cache and forcing a full disk reload even when tens of gigabytes of system RAM are free.
- `NegotiationFairness.SwapCooldown` (60 s) blocks a single user flow from swapping models across steps inside one minute at equal priority.
- `GamingPause` only pauses queued video jobs; it does not yield idle GPU-resident models when a game or external GPU workload takes the card.

This spec extends the **existing `ModelResidencyPool`** (no second pool) to unify GPU/RAM residency, honest per-state status/actions, RAM-warm parking, flow lookahead prefetch, game/GPU preemption, and 32 GB vs 8 GB memory budgets.

---

## 1. What Happens Today: `chat -> voice -> picture -> video -> chat`

Step-by-step trace of `origin/main` across the current codebase:

### Step 1: `chat`
1. `POST /v1/chat/completions` enters `AiHostRuntime.ChatAsync` (`src/Portal.AiHost.Core/Runtime/AiHostRuntime.cs:1456`).
2. `AcquireAsync` -> `AcquireTrackedAsync` (`AiHostRuntime.cs:1585`, `src/Portal.AiHost.Core/Runtime/AiHostRuntime.Residency.cs:401`) acquires a scheduler slot and calls `_pool.BeginRequest(slot)` (`src/Portal.AiHost.Core/Runtime/ModelResidencyPool.cs:197`), incrementing active requests and stamping `LastUsedTicks`.
3. `LoadForRequestAsync` -> `EnsureLoadedAsync` -> `LoadCoreAsync` (`AiHostRuntime.cs:1119`, `1159`) acquires `_placeGate`, calls `DecidePlacementAsync` (`AiHostRuntime.cs:1049`) -> `PlacementPlanner.Plan` (`src/Portal.AiHost.Models/Planning/PlacementPlanner.cs:268`) against `CommittedExceptAll` (`AiHostRuntime.cs:1007`).
4. On `insufficient_memory`, `LoadCoreAsync` calls `EvictLruForAsync` (`AiHostRuntime.Residency.cs:253`), which stops idle, unpinned, unleased, non-cooldown-protected slots in `ModelResidencyPool` via `StopForEvictionAsync` (`AiHostRuntime.Residency.cs:370`).
5. `StartWithCapFallbackAsync` (`src/Portal.AiHost.Core/Runtime/AiHostRuntime.Performance.cs:80`) launches `EngineSupervisor.StartAsync` (`src/Portal.AiHost.Engine/EngineSupervisor.cs:240`), spawning `llama-server.exe` inside a Windows `JobObject` (`EngineSupervisor.cs:482`) with `--load-mode dio` falling back to `none` -> `mmap` -> `auto` (`src/Portal.AiHost.Engine/LlamaServerAdapter.cs:191`, `src/Portal.AiHost.Engine/LlamaHelpCapabilities.cs:76`, `EngineSupervisor.cs:372`).
6. When streaming/response ends, `TrackedLease.DisposeAsync` (`AiHostRuntime.Residency.cs:407`) decrements `ActiveRequests` and updates `LastUsedTicks`. **`llama-server.exe` remains loaded in VRAM (and/or RAM)** until evicted or stopped by `EngineSupervisor.IdleLoopAsync` (`EngineSupervisor.cs:1278`) after `HostShell.IdlePolicyFor` (`src/PortalAIHost.Service/HostShell.cs:388`, default 600 s, or 300 s on battery, unless `KeepLoaded == true` or `ModelResidencyPool.HeldByLease` at `ModelResidencyPool.cs:328` is active).

### Step 2: `voice`
1. `POST /v1/speech-jobs` (`src/Portal.AiHost.Core/Voice/VoiceService.cs:339`) or `POST /v1/audio/transcriptions` (`VoiceService.cs:135`) dispatches through `VoiceEngineClient` (`src/Portal.AiHost.Engine/VoiceServerAdapter.cs:111`), which lazily starts `portal-voice-server.exe` (`EngineKinds.VoiceServer`) on its own `EngineSupervisor` (`VoiceServerAdapter.cs:232`).
2. `VoiceServerArgs.Build` hardcodes `--provider cpu` (`VoiceServerAdapter.cs:54`). Inside the child helper, `SherpaSynthesizer` (`src/Portal.AiHost.VoiceServer/SherpaSynthesizer.cs:178`) runs Kokoro-82M or Pocket TTS on CPU (unloading one kind before loading the other), and `SherpaTranscriber` (`src/Portal.AiHost.VoiceServer/SherpaTranscriber.cs:40`) runs Whisper `base.en` int8 on CPU.
3. **Pool interaction:** Voice is not a slot in `AiHostRuntime._kinds` (`docs/design/multi-model-pool-core.md:9`), reserves 0 VRAM, is invisible to `CommittedExceptAll`, and **does not evict `chat`**. Its own lifetime is governed solely by its supervisor's `IdleLoopAsync`.
4. *(If the music/stems add-on runs instead:)* `MusicService.RunAsync` (`src/Portal.AiHost.Core/Music/MusicService.Run.cs:78`) acquires `SchedulerKind = AiHostRuntime.GenerationSlot` (`src/Portal.AiHost.Core/Music/MusicService.cs:99`) and checks `FreeMemoryForMusic()` (`HostShell.cs:1954`) rather than `PlacementPlanner` or `ModelResidencyPool`, so it neither reserves VRAM in `_generationReserved` nor evicts `chat`. `AddonMusicWorker` (`src/Portal.AiHost.Core/Music/AddonMusicWorker.cs:42`) holds one Python process that unloads weights via `{"op":"unload"}` after `UnloadAfterIdle = 10 min` (`AddonMusicWorker.cs:20`) and exits via `{"op":"quit"}` after `QuitAfterIdle = 30 min` (`AddonMusicWorker.cs:22`, `462`).

### Step 3: `picture`
1. `GenerationService.RunAsync` (`src/Portal.AiHost.Core/Generation/GenerationService.cs:1480`) acquires a scheduler lease on `SchedulerKind = AiHostRuntime.GenerationSlot` (`GenerationService.cs:1504`).
2. `GenerationService` calls `_o.Runtime.PlanGenerationAsync` (`GenerationService.cs:1656`, `src/Portal.AiHost.Core/Runtime/AiHostRuntime.Generation.cs:67`), which runs `MemoryBudget.From` against `CommittedExcept(GenerationSlot)` and `GenerationPlanner.Plan` (`src/Portal.AiHost.Models/Planning/GenerationPlanner.cs:111`).
3. **Gap today:** `PlanGenerationAsync` **does not** enter `_placeGate` and **does not** call `EvictLruForAsync`. Only `video` jobs check `DirectorCanYield` -> `YieldDirectorAsync` (`GenerationService.cs:1657`, `src/Portal.AiHost.Core/Runtime/AiHostRuntime.Memory.cs:186`), which only stops `chat.2` when `chat.2` is CPU-only (`GpuLayers <= 0`). If the resident `chat` model from Step 1 leaves less free VRAM than the image needs, **`picture` fails immediately with `insufficient_memory`** (`GenerationService.cs:1670`) without evicting idle `chat` or `embedding`.
4. If the picture does fit next to `chat`, `ReserveGeneration` (`AiHostRuntime.Generation.cs:109`, `GenerationService.cs:1674`) records the plan in `_generationReserved`, and `SdCppEngine.RunAsync` (`src/Portal.AiHost.Engine/SdCppEngine.cs:88`) spawns a one-shot `sd-cli.exe` process inside a `JobObject` (`SdCppEngine.cs:186`), runs the diffusion job, and exits — returning 100% of its VRAM/RAM on process exit (`SdCppEngine.cs:41`).

### Step 4: `video`
1. `GenerationService.RunAsync` sets `holdsForGame = job.Kind == ModelKinds.Video` (`GenerationService.cs:1499`). While `GamingPause.IsPaused` (`src/Portal.AiHost.Core/Generation/GamingPause.cs:41`), queued video jobs wait in `HoldForGameAsync` (`GenerationService.cs:1803`) and release/reacquire the scheduler lease.
2. When unpaused, video runs through `PlanGenerationAsync` (`GenerationService.cs:1656`). If `chat` is still loaded in slot 1 and uses VRAM needed by the video model, `video` fails with `insufficient_memory` unless the user manually unloads `chat` or `IdleLoopAsync` already stopped it after 10 min.
3. When it fits, `SdCppEngine.RunAsync` spawns `sd-cli.exe -M vid_gen` (`src/Portal.AiHost.Engine/SdCppArgs.cs:165`), runs to completion, and exits, releasing all VRAM/RAM.

### Step 5: `chat` again
1. If `chat` remained resident through Steps 2–4, `IsLoaded(sup, model)` (`AiHostRuntime.cs:985`, `1122`) is true and the request runs immediately with zero reload latency.
2. If `chat` was unloaded (manually, by `IdleLoopAsync`, or after future pool eviction), `LoadCoreAsync` performs a **full cold process launch** of `llama-server.exe`. Because `PlacementPlanner` defaults to `loadMode: "dio"` (`PlacementPlanner.cs:581`) and `LlamaCapabilitiesCache` selects `dio` (`LlamaHelpCapabilities.cs:76`), `llama-server.exe` opens GGUF files with DirectIO (`FILE_FLAG_NO_BUFFERING`), **bypassing the Windows standby page cache** and re-reading every gigabyte from disk even when RAM is available.
3. Additionally, if the workflow uses model negotiation within 60 s across steps, `NegotiationFairness.SwapCooldown` (60 s, `src/Portal.AiHost.Core/Negotiation/NegotiationFairness.cs:27`) blocks equal-rank callers (`ForegroundRank = 2`) from evicting a recently loaded model once its lease ends (`AiHostRuntime.Residency.cs:243`), and `AiHostRuntime.AutoLoadGap` (`AiHostRuntime.cs:887`) throttles paired-device auto-loads to once per 60 s.

---

## 2. Can `stable-diffusion.cpp` Stay Loaded Between Jobs (`sd-server`)?

### Findings from Pinned Release & Codebase
- **Pinned artifact (`engine/sdcpp.lock.json:1-14`):** `leejet/stable-diffusion.cpp` tag `master-1206-baf0da0`, asset `sd-master-baf0da0-bin-win-vulkan-x64.zip` (`32,536,919` bytes).
- **Host packaging & invocation:**
  - `scripts/fetch-sdcpp.ps1:33,69` and `scripts/build-msix.ps1:154` require and stage only `sd-cli.exe` (or `sd.exe`).
  - `SdCppEngine.cs:14, 39-49` runs `sd-cli.exe` as one isolated child process per job because: (a) exiting releases 100% of VRAM/RAM immediately for `chat`, (b) cancellation kills the `JobObject` process tree cleanly (`SdCppEngine.cs:223-244`), and (c) `sd-cli.exe` stdout gives reliable step progress (`SdCppProgress.cs`).
- **Upstream `stable-diffusion.cpp` server (`examples/server`, `sd-server`):**
  - Upstream `leejet/stable-diffusion.cpp` provides `sd-server.exe` (bundled alongside `sd-cli.exe` in standard Windows release archives) with persistent weight caching in memory, OpenAI-compatible + WebUI endpoints (`POST /v1/images/generations`, `POST /sdapi/v1/txt2img`, `GET /sdapi/v1/progress`), and native async job routes (`GET /sdcpp/v1/jobs/{id}`, `POST /sdcpp/v1/jobs/{id}/cancel`).
  - **Critical limitation:** `sd-server` loads a fixed model configuration at startup and **has no REST endpoint to unload or park VRAM weights back into RAM while staying alive**. Clearing its 3–22+ GB VRAM footprint for a chat or video swap still requires stopping `sd-server.exe` (or running `--offload-to-cpu` during generation, which is a slower execution mode rather than parked standby).
- **Decision (`docs/specs/sdcpp-evaluation.md:20-26, 67-76`):**
  - Keep `sd-cli.exe` as the default one-shot runner for single image/video jobs and low-VRAM (8 GB) machines.
  - Only consider a short-lived resident `sd-server.exe` (or dedicated `Apache-2.0` worker) for **32 GB+ workstations during an active multi-image burst or flow lease**, supervised by `ModelResidencyPool` with a strict idle unload (`e.g. 60 s`) and immediate `StopAsync` on `chat`/video VRAM demand or `GamingPause`. Verify `sd-server.exe` presence in `sd-master-baf0da0-bin-win-vulkan-x64.zip` and update `scripts/fetch-sdcpp.ps1` / `build-msix.ps1` before enabling.

---

## 3. Weight Residency & RAM Parking Capabilities per Engine

| Engine & Pinned Release | Official / Upstream Memory Mechanics | What It Can Really Do for RAM Parking vs VRAM | Implications for `PortalAIHost` |
|---|---|---|---|
| **`llama.cpp` (`llama-server`, `b12600`, `engine/engine.lock.json:3`)** | Supports `--load-mode` (`auto`, `none`, `mmap`, `mlock`, `mmap+mlock`, `dio`) (`LlamaHelpCapabilities.cs:76-105`), router mode (`--models-dir`, `--models-max`, `POST /models/unload`, `LlamaServerAdapter.cs:135-160`), and upstream `--sleep-idle-seconds` (PR #18228). On Vulkan (`ggml-vulkan`), GPU layers allocate `DEVICE_LOCAL` (or `DEVICE_LOCAL \| HOST_VISIBLE` with ReBAR) buffers. **There is no runtime API to detach Vulkan buffers into process RAM without unloading the model.** | **Cannot hold a loaded `llama_model` off GPU in process RAM and re-attach to Vulkan.** Instead, it supports two real mechanisms:<br>1. **Process Stop + Warm Windows Standby Page Cache:** Stopping `llama-server.exe` frees 100% of VRAM and process commit. If the GGUF file was read via buffered I/O (`--load-mode none` or `mmap`), Windows keeps weight pages in the **Standby List** in RAM so the next `llama-server.exe` start reads from RAM rather than NVMe. By contrast, `--load-mode dio` (`FILE_FLAG_NO_BUFFERING`) **bypasses the OS file cache** and forces cold disk reads.<br>2. **CPU-only / Partial MoE (`-ngl 0` / `--n-cpu-moe`):** Runs weights in RAM actively, not parked idle. | Keep `PlacementPlanner`'s fast `dio` path for cold loads on UMA (`28.3 s` vs `117–128 s` for `mmap`, `PlacementPlanner.cs:578`), **and** measure `--load-mode none` vs `mmap` + warm page-cache pre-read for warm reloads (`Parked in RAM -> GPU`, Section 8). Stopping `llama-server.exe` + keeping GGUF pages warm in OS Standby RAM (when host RAM headroom allows) is the safe, zero-VRAM parking path for `b12600`. |
| **`stable-diffusion.cpp` (`sd-cli.exe` / `sd-server.exe`, `master-1206-baf0da0`, `engine/sdcpp.lock.json:4`)** | `sd-cli.exe` loads and exits per job (`SdCppEngine.cs:40`). `sd-server.exe` caches weights in VRAM across requests. `--offload-to-cpu` streams diffusion layers from RAM during active inference (`SdCppArgs.cs:297`). No runtime "park VRAM to RAM" API exists. | **Stop process (`sd-cli.exe` exit or `sd-server.exe` stop) + OS Standby Page Cache.** Standard buffered file loads populate Windows standby RAM on systems with spare RAM, accelerating consecutive `sd-cli.exe` startups. | Track `generation` in `ModelResidencyPool` (`_placeGate`), evicting idle `chat` before starting if needed, and optionally keep `sd-cli` weights warm in OS standby RAM on 62 GB machines. |
| **ONNX Runtime / `sherpa-onnx` (`portal-voice-server.exe`, `portal-upscale.exe`)** | **Voice (`VoiceServerAdapter.cs:54`, `SherpaSynthesizer.cs:178`, `SherpaTranscriber.cs:40`):** Hardcoded `--provider cpu` (`Pocket TTS` ~150–250 MB RAM, `Kokoro-82M` ~350–500 MB RAM, `Whisper base.en` ~250–400 MB RAM).<br>**Upscale (`OnnxUpscaleEngine.cs:34`, `UpscaleHelper.cs:48`):** DirectML (`dml`). Per ORT DirectML docs, ORT's BFC memory arena holds peak VRAM until `InferenceSession.Dispose()` (`enable_mem_pattern = false` required). | **Voice:** Already stays cheaply in RAM with 0 VRAM; can remain parked in RAM (`Loaded` on CPU) on both 62 GB and 16 GB systems and idle-unload after timeout.<br>**ONNX DirectML:** Cannot move a live DML session off VRAM into RAM; must dispose session / stop `portal-upscale.exe` (`UpscaleHelper.Stop()`) to return VRAM, leaving `.onnx` bytes in OS standby RAM. | Register `voice` as a CPU-only resident entry (0 VRAM) in `ModelResidencyPool` status so the UI shows it honestly and RAM pressure can idle-unload it. Stop `portal-upscale.exe` whenever idle or preempted. |
| **Python Music Worker (`AddonMusicWorker.cs`, `addons/music/portal_music/server.py`)** | Long-lived Python/PyTorch child speaking JSON-lines (`server.py:108`). Supports `{"op":"unload"}` (`server.py:98`, `AddonMusicWorker.cs:477`) which runs `_backend.unload()` + `gc.collect()` + `torch.cuda.empty_cache()` (`runtime.py:36`) while keeping Python alive (`UnloadAfterIdle = 10 min`), and `{"op":"quit"}` (`QuitAfterIdle = 30 min`). | **Process alive (`~150–400 MB` RAM), GPU VRAM freed on `unload`.** PyTorch technically supports `.to("cpu")` + `empty_cache()` in Python to keep decoded state dicts in process RAM across VRAM swaps, though `server.py:101` currently drops `_backend` completely on `unload`. | Wire `AddonMusicWorker` into `ModelResidencyPool` via `AiHostRuntime.GenerationSlot`; call `{"op":"unload"}` immediately when `chat`, `picture`, `video`, or `GamingPause` needs VRAM instead of waiting 10 minutes. |

---

## 4. Residency State Model (`On GPU`, `Parked in RAM`, `On Disk`, Transitions & Preemption)

Every resident or tracked model slot exposes **one explicit state**, **one honest status text** (never reusing the same string for different causes), and **one primary action** (plus secondary icon+label buttons only when usable right now; disabled controls carry a reason tooltip). All labels follow the **icon + short label only** rule (explanations in tooltips / `AutomationProperties.HelpText`), with keys added across all 20 `.resw` locales.

| State ID | Meaning & Memory Footprint | Honest Status Text (User-Facing Template) | Primary Action (Icon + Short Label) | Secondary Actions Allowed |
|---|---|---|---|---|
| `on_gpu_ready` | Loaded on GPU, `ActiveRequests == 0`. Holds `VramBytes` (+ `RamBytes` if hybrid). | `"Ready on graphics card ({VramText})"` (if pinned: `"Kept loaded on graphics card ({VramText})"`) | **Unload** *(stops engine / drops to On Disk, or Park on 62 GB tier)* | **Pin / Unpin** *(where supported)* |
| `on_gpu_busy` | Actively serving a request/stream or generation job (`ActiveRequests > 0`). | `"In use on graphics card ({VramText})"` | *(None enabled — disabled **Unload** with tooltip: `"Finish or cancel the active job before unloading"`)* | **Cancel** *(only for cancellable generation/music job)* |
| `parked_in_ram` | Off GPU (`0 VRAM`). Either CPU-resident helper (`voice`, ~250–500 MB RAM) or warm OS standby RAM entry (`StandbyBytes`, reclaimable by Windows). | - CPU helper: `"Ready in memory ({RamText}, 0 VRAM)"`<br>- Warm standby: `"Warmed in memory for fast reload ({RamText}, 0 VRAM)"` | **Load to card** *(or **Wake**)* | **Clear from memory** *(releases CPU worker / drops standby pin)* |
| `on_disk` | Installed on disk; `0 VRAM`, `0 process RAM`. | `"On disk ({SizeText}, not loaded)"` | **Load** | *(None — Remove lives on Models management)* |
| `loading_disk_to_gpu` | Cold load from disk into VRAM (`EngineState.Starting`/`Loading`, cold path). | `"Loading from disk ({ProgressPercent}%, {BytesRead}/{BytesTotal})"` | **Cancel load** | *(Unload disabled with tooltip: `"Cancel load to stop"`)* |
| `waking_ram_to_gpu` | Reloading from warm RAM standby / parked CPU state onto GPU. | `"Moving from memory to graphics card ({ProgressPercent}%)"` | **Cancel load** | *(None)* |
| `parking_gpu_to_ram` | Stopping GPU allocation cleanly while retaining warm RAM state / CPU worker. | `"Moving off graphics card to memory…"` | *(Wait — disabled action with tooltip: `"Stopping graphics engine"`)* | *(None)* |
| `unloading_to_disk` | Stopping engine process (`EngineState.Stopping`) to free both VRAM and RAM. | `"Unloading to free memory…"` | *(Wait — disabled action with tooltip: `"Waiting for engine to exit"`)* | *(None)* |
| `evicted_lru` | Stopped automatically by `ModelResidencyPool` to fit another model (`EvictionReason` stored). | `"Unloaded to make room for {ReplacementName}"` | **Reload** | *(Dismiss)* |
| `preempted_game` | Stopped or held because `GamingPause` / `GpuPressureTracker` detected a game or busy external GPU app. | - Fullscreen game: `"Paused while a game is running"`<br>- External GPU app: `"Paused while another program uses the graphics card"` | **Reload now** *(disabled while game/GPU pressure active, tooltip: `"Available when the game closes"`)* | *(None)* |
| `preempted_owner` | Stopped because the PC owner's direct action or a higher-priority interactive request took the slot. | `"Unloaded for a higher-priority request"` | **Reload** | *(None)* |
| `failed_oom` | Load/run failed with `ErrorCodes.InsufficientMemory`. | `"Not enough memory ({DetailText})"` | **Retry on smaller settings** *(or **Try again**)* | **Copy details** |
| `failed_teardown_stalled` | Driver/process teardown stalled beyond `TeardownTimeout` (`EngineSupervisor.TeardownStalled == true`). | `"Previous engine is still closing in the graphics driver"` | **View details** *(or **Restart host** guidance)* | **Copy details** |

---

## 5. Memory Budgets & Preemption Policy

### 5.1 Budget Comparison: `32 GB VRAM + 62 GB RAM` vs `8 GB VRAM + 16 GB RAM`

Using `PlacementPlanner` (`PlacementPlanner.cs:133-163`), `MemoryBudget.From` (`PlacementPlanner.cs:186-260`), and `GpuResidencyBudget` (`ModelResidencyPool.cs:11-75`):

| Tier | `32 GB VRAM + 62 GB RAM` (High-VRAM Discrete Workstation) | `8 GB VRAM + 16 GB RAM` (Mainstream Discrete PC) |
|---|---|---|
| **Windows + User Apps RAM Headroom** | `Max(Min(4 GiB, 62/4), 15% × 62 GiB)` = **`9.3 GiB`** reserved (`KeepFreeBytes` raises if configured). Usable host RAM cap (`80%` default): **`49.6 GiB`**. | `Max(Min(4 GiB, 16/4), 15% × 16 GiB)` = **`4.0 GiB`** reserved (`TypicalOtherUseFraction = 25%` = `4.0 GiB`). Usable host RAM cap (`80%`): **`12.8 GiB`** (practical safe ceiling alongside browser/IDE: **`~9–10 GiB`**). |
| **Windows + DWM VRAM Reserve** | `DiscreteDesktopReserveBytes` (`1.5 GiB`) + `10%` `VramReserveFraction` (`3.2 GiB`) = **`4.7 GiB`**. Max usable VRAM = **`~27.3 GiB`**. | `DiscreteDesktopReserveBytes` (`1.5 GiB`) + `10%` `VramReserveFraction` (`0.8 GiB`) = **`2.3 GiB`**. Max usable VRAM = **`~5.7 GiB`**. |
| **`GpuResidencyBudget` (Default 70% / Max 90%)** | Default 70% = **`22.4 GiB`**; Max 90% = **`27.3–28.8 GiB`**. | Default 70% = **`5.6 GiB`**; Max 90% = **`5.7–6.7 GiB`** (capped by `DiscreteDesktopReserveBytes`). |
| **Concurrent GPU Residency** | Fits **2–3 models simultaneously** (e.g., `19.5 GB` 30B chat + `0.5 GB` embedding; or `5.3 GB` FLUX.2-klein + `18 GB` chat; or `10.5 GB` Wan 2.2 5B Q8 + `11.6 GB` 20B chat). | Fits **1 heavy model** (e.g., `5.5 GB` Qwen3 8B chat **OR** `5.3 GB` FLUX.2-klein **OR** `6.7 GB` Wan 2.1 1.3B via offload), optionally with `0.5 GB` embedding if total <= `5.7 GiB`. |
| **RAM Parking Policy** | **Enabled up to a 24 GiB Parked-Standby Soft Cap** (leaving **`>= 20 GiB`** free RAM for Windows, user apps, and active `sd-cli`/CPU buffers). Idle evicted `chat` / `image` weights remain warm in OS standby RAM; `voice` (`~0.5 GiB`) stays resident in RAM. | **Conservative / Off for large multi-GB models:** `voice` (`~0.25–0.5 GiB`) stays resident in RAM, while multi-GB language or diffusion weights drop straight to **`On Disk`** whenever available RAM drops below **`6 GiB`** (or parked bytes would leave `< 4 GiB` headroom), preventing Windows pagefile thrash. |

### 5.2 Games and Other GPU Programs Win (Preemption / Yield Policy)

Current `GamingPause` (`src/Portal.AiHost.Core/Generation/GamingPause.cs:41`) + `GpuPressureTracker` (`src/Portal.AiHost.Core/Runtime/GpuPressure.cs:46`, `BusyUtilisationPercent = 50%`, `LowFreeVramFraction = 15%`, `OtherVramFraction = 20%`, `EnterSamples = 3`, `ClearSamples = 5`) only pause queued video jobs and ease off CPU priority (`AiHostRuntime.EaseOff.cs:88`).

**New Preemption Rules (Non-Negotiable: Games and User GPU Apps Win):**
1. **Trigger:** Preemption engages when `GamingPause.IsPaused == true` (5 s fullscreen hysteresis) **or** `GpuPressureTracker.Current.State == GpuPressureStates.Busy` (3 consecutive samples of >= 50% external GPU load or external VRAM >= 20% with < 15% free VRAM) — gated by `PauseMediaJobsWhileGaming` / GPU-yield setting (enabled by default).
2. **Immediate Yield on Trigger:**
   - **Idle GPU-resident engines (`chat`, `chat.2`, `embedding`, `sd-server`, `upscale`):** Stop engine processes via `StopForEvictionAsync` (**even if `KeepLoaded` / pinned**), returning 100% of VRAM to the game/GPU app. Record state as `preempted_game` (distinct from `evicted_lru`).
   - **Python music worker:** Immediately send `{"op":"unload"}` when idle (`AddonMusicWorker`) rather than waiting `UnloadAfterIdle` (10 min).
   - **Active jobs (`ActiveRequests > 0`):** Do not corrupt an active interactive chat stream mid-token; let the active turn finish (or wait up to a short drain), and stop the engine **the instant `ActiveRequests` hits `0`** while preempted. Queued batch/video/music/image jobs remain held (`PausedForGame`).
3. **While Preempted:**
   - Reject new background/batch/negotiated GPU loads with `ErrorCodes.HostBusyGaming` / `NegotiationRefusalReasons.HostBusyGaming` (`ModelNegotiationService.cs:419`).
   - Interactive local chat can still fall back to CPU (`-ngl 0`) if `AllowCpuFallback` and RAM headroom allow, without touching VRAM.
4. **On Release (`10 s` clear in `GamingPause`, `5` clear samples in `GpuPressureTracker`):**
   - **Never eagerly reload all preempted models at once** (prevents VRAM spikes on brief alt-tab). Reload strictly on demand on the next request (or explicit user click on **Reload now**).

---

## 6. Edge Cases

| Edge Case | Current Behaviour | Required Parking & Residency Behaviour |
|---|---|---|
| **Process Crash** | `EngineSupervisor.HandleCrashAsync` (`EngineSupervisor.cs:1118`) retries up to `MaxCrashes = 3` (`EngineSupervisor.cs:44`) with backoff (`1s, 5s, 30s`), or marks `Failed` immediately on Vulkan `InsufficientMemory` (`EngineSupervisor.cs:1203`). `SdCppEngine` throws `EngineError`/`InsufficientMemory`; `AddonMusicWorker` throws `EngineRestarting`. | - If an engine crashes while **idle** or during **Waking / Loading**, release `ks.Reserved`, `_pool.ClearHolder(slot)`, and `ActiveRequests` cleanly.<br>- Never leave a slot stuck in `waking_ram_to_gpu` or `parking_gpu_to_ram`; transition to `failed_oom` (if OOM) or `on_disk` / `Failed`.<br>- Never auto-restart a crashed engine while `preempted_game` is active; move it to `preempted_game`. |
| **User / Caller Cancel** | `AiHostRuntime.CancelLoadAsync` (`AiHostRuntime.cs:717`) cancels `ks.LoadCts` and calls `sup.StopAsync`. `SdCppEngine` kills the `JobObject` tree (`SdCppEngine.cs:223`). `AddonMusicWorker` sends `{"op":"cancel"}` then kills after 5 s (`AddonMusicWorker.cs:422`). | - Cancel in-flight **lookahead / prefetch** immediately if the flow step is cancelled or superseded.<br>- Ensure `ks.Reserved` and `_generationReserved` are always cleared in `finally`, leaving state at `on_disk` (or `failed_teardown_stalled` if driver teardown exceeds `TeardownTimeout = 30 s`, `EngineSupervisor.cs:920`). |
| **Sleep / Hibernate / Resume** | `Program.cs:216` hooks `tray.Resumed` -> `HostShell.OnResumeAsync` (`HostShell.cs:1250`) -> `AiHostRuntime.CheckEnginesAfterResumeAsync` (`AiHostRuntime.cs:813`). Probes `Ready` supervisors with `CountTokensAsync("ping")`, restarts failed/unhealthy ones, skips `ModelSlots.IsSecond`. Does not check `AddonMusicWorker` or parked RAM state. | - On resume, any Vulkan engine returning `VK_ERROR_DEVICE_LOST` or failing the ping probe stops cleanly and reloads only if `KeepLoaded` (and not `preempted_game`).<br>- After **hibernate** (`hiberfil.sys`), Windows standby RAM pages may be evicted: `parked_in_ram` standby entries validate file/cache presence lazily and degrade seamlessly to `loading_disk_to_gpu` without surfacing an error.<br>- Reset stale `SwapCooldown` timestamps (`HolderSince`) across suspend/hibernate gaps longer than `SwapCooldown` (`60 s`) automatically via `TimeProvider` UTC delta. |
| **Low Memory / OOM / VRAM Pressure** | Pre-load: `ValidateDesktopReserve` (`PlacementPlanner.cs:483`), `EvictLruForAsync` (`AiHostRuntime.Residency.cs:253`), `MakeRoomForMarginAsync` (`AiHostRuntime.Residency.cs:316`). Load OOM: `EvictOneAfterOomAsync` (`AiHostRuntime.Residency.cs:345`) adds `RecordOom` margin (`512 MB..8 GB`) and retries once. `EaseOffLeases` (`EaseOffLeases.cs`) subtracts `ReservedBytes` in `CommittedExceptAll` (`AiHostRuntime.cs:1029`) without proactively evicting. | - **Proactive RAM pressure eviction:** When `POST /host/ease-off` (`AiHostRuntime.EaseOff.cs:128`) or live `MemorySnapshot.AvailableRamBytes` drops below `Headroom`, evict in strict order: **(1)** warm standby / parked RAM entries, **(2)** idle `AddonMusicWorker` / `voice` CPU worker, **(3)** idle LRU GPU models holding host buffers.<br>- **Unified Generation + Music admission:** Route `PlanGenerationAsync` and `MusicService` through `_placeGate` + `EvictLruForAsync` so an incoming `picture`/`video`/`music` job evicts idle `chat` first rather than failing or triggering driver OOM. |

---

## 7. Flow Prefetch / Lookahead & Fixing the 60-Second Swap Cooldown

### 7.1 Why the Current 60-Second Cooldown Slows a Single User Flow
Exact cooldown locations today:
- `src/Portal.AiHost.Core/Negotiation/NegotiationFairness.cs:27`: `public static readonly TimeSpan SwapCooldown = TimeSpan.FromSeconds(60);`
- `src/Portal.AiHost.Core/Negotiation/NegotiationFairness.cs:38-49`: `IsCooldownProtected(holderRank, loadedAt, requesterRank, now, cooldown)` returns `true` whenever `requester >= holderRank` and `now - loadedAt < 60 s`.
- `src/Portal.AiHost.Core/Runtime/ModelResidencyPool.cs:352-375`: `MarkLoadedFor` / `MarkOwnerChoice` stamps `HolderRank` and `HolderSince`.
- `src/Portal.AiHost.Core/Runtime/AiHostRuntime.Residency.cs:242-243` and `src/PortalAIHost.Service/ShellNegotiationHost.cs:195`: enforce `IsCooldownProtected` during LRU eviction and slot-2 takeover.
- `src/Portal.AiHost.Core/Runtime/AiHostRuntime.cs:887, 948-956`: `AutoLoadGap = TimeSpan.FromSeconds(60)` rate-limits per-device auto-loads.

**Problem in a single-user multi-step flow (`chat -> voice -> picture -> video -> chat`):**
1. App A negotiates `chat` at `t = 0` (`ForegroundRank = 2`). It finishes Step 1 at `t = 8 s` and releases its lease (`ActiveLeases == 0`).
2. At `t = 10 s`, the **same user flow** moves to `picture` or `video` (also `ForegroundRank = 2`), or back to `chat` with another model. Because `HolderRank == 2` and `10 s < 60 s`, `IsCooldownProtected` evaluates `2 >= 2 -> true` and **refuses to evict App A's own idle Step 1 model for up to 50 seconds**!
3. The 60 s cooldown was designed to stop *two competing apps* from thrashing a slot (`docs/specs/model-negotiation.md:221`), **not** to block one user flow from advancing through its own steps.

### 7.2 Flow-Aware Cooldown & Prefetch Design
1. **Flow-Scoped Cooldown Bypass:**
   - Extend `ModelResidencyPool.MarkLoadedFor` to also store `(string? AppId, string? FlowId)`.
   - In `NegotiationFairness.IsCooldownProtected`, pass the requester's `(AppId, FlowId)`. **Cooldown never blocks:**
     - `OwnerRank` (1) or un-negotiated requests (`null`), as today;
     - The **same `FlowId`** (when both holder and requester carry a non-empty `flow_id`); or
     - The **same `AppId`** once the holder has `ActiveRequests == 0 && ActiveLeases == 0` (the app explicitly finished its own step and released its lease).
   - Cross-app anti-thrash protection (`App A` vs `App B` at `rank >= holderRank`) keeps the full `60 s` `SwapCooldown`.
2. **Flow Prefetch / Lookahead Contract (`POST /host/models/prefetch` or `next_hint` on `ModelNegotiateRequest`):**
   - While Step $k$ runs (e.g. `chat` generating a scene script, or `voice` synthesizing narration), the client sends a best-effort advisory hint:
     `{ "flow_id": "...", "next_kind": "image", "next_model_id": "flux2-klein-4b-q4", "lead_sec": 5 }`.
   - **Rule 1 (Zero interference with active step):** Prefetch **never** evicts an active or leased model (`ActiveRequests > 0` or `ActiveLeases > 0`).
   - **Rule 2 (Fits alongside Step $k$):** If `PlacementPlanner` / `GenerationPlanner` confirms Step $k+1$ fits in remaining GPU+RAM headroom (e.g. 32 GB VRAM workstation running `8B` chat + `5.3 GB` `flux2-klein-4b`), Host pre-warms Step $k+1$ (or starts its `llama-server` / `voice` engine) before Step $k$ finishes.
   - **Rule 3 (Does not fit in VRAM alongside Step $k$):** Host pre-warms Step $k+1$'s model files sequentially into the **Windows OS Standby RAM cache** (bounded by the tier's RAM headroom, skipped on 16 GB RAM when `< 6 GiB` free), so when Step $k$ releases its lease and evicts, Step $k+1$ starts from RAM rather than cold disk.
   - **Rule 4 (Cancelled / Preempted immediately):** Any `GamingPause`, `GpuPressure` busy event, flow cancel, or new interactive request aborts the background pre-read immediately via `CancellationToken`.

---

## 8. Measurements to Run on a 32 GB GPU & Pass Marks

Target test rig: **32 GB discrete GPU (Vulkan) + 64 GB RAM (~62 GiB usable Windows)**, using representative catalogue models (`catalogue/catalogue.json`, `catalogue/catalogue-gen.json`, `engine/voice.lock.json`, and `scripts/measure-gen.ps1`):
- Chat: `qwen3-30b-a3b-instruct-2507-q4km` (18.56 GB GGUF) and `qwen3-8b-q4km` (5.03 GB GGUF)
- Voice: `Pocket TTS` + `Kokoro-82M` + `Whisper base.en` (`sherpa-onnx` CPU)
- Picture: `flux2-klein-4b-q4` (5.29 GB total)
- Video: `wan2.2-ti2v-5b-q8` (10.46 GB) or `wan2.1-flf2v-14b-q4` (16.52 GB)

| # | Measurement Scenario | What to Record | Pass Mark |
|---|---|---|---|
| **M1** | **Cold load (`On Disk -> GPU`)** | Wall time from `StartAsync` to `/health == 200` (`llama-server` `--load-mode dio` vs `none` vs `mmap`), and `sd-cli` `Loading` stage duration (`flux2-klein-4b-q4`, `wan2.2-ti2v-5b-q8`). | - `qwen3-8b` <= **4 s**; `qwen3-30b-a3b` <= **12 s**<br>- `flux2-klein-4b` load <= **4 s**; `wan2.2-ti2v-5b` load <= **8 s** |
| **M2** | **Warm reload (`Parked in RAM / Standby -> GPU`)** | Stop `llama-server` (0 VRAM), keep GGUF in Windows standby RAM (`none` or pre-read vs `dio`), measure reload time to `/health == 200`. | - Warm reload achieves **>= 2.0x speedup** vs cold NVMe load (or **<= 4 s** for `18.6 GB` `qwen3-30b-a3b`), with **<= 1.5 GB** process working set when idle (`none` vs `mmap`). |
| **M3** | **Full flow swap latency (`chat -> voice -> picture -> video -> chat`)** | Total non-inference overhead (eviction + load + cooldown check) across all 5 steps: (a) baseline without lookahead, (b) with flow-aware cooldown bypass + lookahead prefetch. | - **0** false `insufficient_memory` errors when models individually fit.<br>- **0 s** cooldown stall on same-flow transitions.<br>- Combined swap overhead **<= 15 s** across the 5-step flow (with lookahead). |
| **M4** | **Peak RSS / Commit / VRAM & DWM headroom** | Peak process private bytes, working set, DXGI dedicated VRAM used, and minimum free VRAM observed during concurrent residency (`18.6 GB` chat + `5.3 GB` image) and eviction transitions. | - Windows + DWM free VRAM **never drops below `2.0 GB`** (target >= `4.7 GB` reserve).<br>- Process memory returns to `0 B` within **<= 3 s** of `StopAsync`.<br>- Host RAM free stays **>= `9.3 GB`** on 62 GB rig. |
| **M5** | **Game preemption latency** | Time from fullscreen game launch -> `GamingPause` engage (`5 s` hysteresis) -> idle GPU engines stopped -> VRAM returned to DXGI budget. | - Total time from `GamingPause` state flip to `0 B` Host GPU VRAM = **<= 3 s** (`<= 8 s` total including 5 s hysteresis).<br>- **0** eager reloads on alt-tab / pause clear. |

---

## 9. Ordered, Unit-Testable Build Steps (No Real Models Required)

Every step builds on the existing `ModelResidencyPool`, `AiHostRuntime`, `ModelNegotiationService`, `GamingPause`, and `GpuPressureTracker` — **no second pool**. All unit tests run against `FakeEngineSupervisor`, `FakeTimeProvider`, and synthetic `HardwareProfile` / `MemorySnapshot` fixtures without downloading or running real weights.

1. **Step 1 — Pool States, Flow-Scoped Cooldown & Honest Status Model (`Portal.AiHost.Core`):**
   - Extend `ModelResidencyPool` with `HolderAppId` / `HolderFlowId` and add flow/same-app bypass to `NegotiationFairness.IsCooldownProtected`.
   - Introduce explicit residency state enum + honest single-cause status/action mapping (`ResidentStateView` / `ResidentModelInfo` additive fields in `Contracts`).
   - *Unit tests:* `NegotiationFairnessTests` (same-app/same-flow bypass vs cross-app 60 s protection), `ModelResidencyPoolTests` (state transitions, never reusing status text across causes).
2. **Step 2 — Unified Admission & Eviction for Generation & Music (`AiHostRuntime.Generation.cs`, `GenerationService.cs`, `MusicService`):**
   - Route `PlanGenerationAsync` through `_placeGate` and call `EvictLruForAsync` when an image/video job needs VRAM held by idle `chat`/`embedding` (`YieldDirectorAsync` stays as fast-path).
   - Register `AddonMusicWorker` VRAM reservation/idle-unload hook on `GenerationSlot` so `chat`/`picture`/`video` can trigger `{"op":"unload"}` before waiting 10 min.
   - *Unit tests:* `chat -> picture -> video -> chat` end-to-end residency tests with `FakeEngineSupervisor` + fake `IGenerationEngine` + fake `IMusicWorker`, verifying automatic LRU eviction and 0 `insufficient_memory` when models fit individually.
3. **Step 3 — Tiered RAM Parking & Flow Lookahead Prefetch (`Portal.AiHost.Core`, `Portal.AiHost.Engine`, `Contracts`):**
   - Add tier-aware standby RAM policy (`32 GB / 62 GB` soft cap vs `8 GB / 16 GB` conservative cap) and `--load-mode` selection hook (`none` when warm-standby parking is enabled vs `dio`).
   - Add `flow_id` + `next_hint` on `ModelNegotiateRequest` (and `POST /host/models/prefetch`), executing background sequential file warm-up only within RAM headroom and cancelling immediately on preemption or flow cancel.
   - *Unit tests:* `PrefetchPolicyTests` (budget guards on 16 GB vs 62 GB profiles, cancellation on game pause, zero eviction of active/leased slots).
4. **Step 4 — Game / GPU Preemption, RAM Pressure & Sleep/Resume Hardening (`AiHostRuntime`, `HostShell`):**
   - Wire `GamingPause.Changed` and `GpuPressureTracker.StateChanged` to evict idle GPU-resident models (stopping processes only; marking `preempted_game`), unload idle music worker, drain active streams without corrupting tokens, and never auto-reload on clear.
   - Wire `EaseOffSetAsync` (`AiHostRuntime.EaseOff.cs`) to trigger standby/LRU eviction when `RamPlannedBytes + ReservedBytes > RamLimitBytes`, and extend `CheckEnginesAfterResumeAsync` for parked-state validation and cooldown expiry.
   - *Unit tests:* `PreemptionTests` with `FakeTimeProvider` (5 s engage, 10 s release, active request drain, no reload on clear, `EaseOff` eviction, sleep/resume cooldown & state recovery).
5. **Step 5 — UI Surface & 20-Locale Parity (`PortalAIHost.App`, `Strings/<20 locales>/Resources.resw`):**
   - Bind the honest state table, icon+short-label primary actions, and reason tooltips into Home and Models resident-model rows, following `docs/specs/host-multi-model.md` §6 and adding all new keys across all 20 `.resw` files.
   - *Unit tests:* ViewModel state-model tests covering every row in Section 4 (`SettingsPagesResourceTests` / `.resw` parity tests).
