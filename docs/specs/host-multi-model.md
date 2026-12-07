# Portal AI Host — Wave D Spec: Multi-Model Residency Pool (`host-multi-model`)

- **Status:** Draft (Spec-First, pending review before implementation)
- **Branch:** `fleet/host-spec-multi-model`
- **Target Repo:** `PortalAIHost`
- **Scope:** Multi-model GPU/RAM residency pool, deterministic LRU eviction, per-model unload/pin controls, additive HTTP & control-pipe contracts, and local feedback/learning diagnostics.

---

## 1. Problem Statement & Goals

Today, `PortalAIHost` supervises a fixed set of per-kind engine slots (`chat`, `chat.2`, `embedding`, plus transient `generation` reservations in `AiHostRuntime.Generation.cs` and `VoiceService` speech workers). While `PlacementPlanner` and `AiHostRuntime.CommittedExcept` already subtract memory held by other active slots, the host lacks a unified residency pool with an explicit GPU memory budget and automatic eviction:

1. Switching between models (for example, between a primary chat model, a coding/reasoning chat model, an embedding model, voice, or an image/video job) either fails with `insufficient_memory` when committed VRAM/RAM is full, or forces manual unload/reload cycles.
2. There is no percentage-based GPU residency cap (default **70%** of GPU-visible memory) that works uniformly across discrete GPUs (e.g., 8 GB VRAM) and large unified-memory APUs (e.g., 96 GB `EffectiveVramBytes`).
3. Users cannot see all currently resident models with live VRAM/RAM footprints or unload/pin individual models from **Home** or **Models**.

### Goals

- **Multi-model residency pool:** Keep multiple models loaded concurrently (chat + embeddings + voice/image/second chat) within a user-configurable GPU memory budget (default **70% of `EffectiveVramBytes`**) and existing RAM budget.
- **Instant switching & deterministic LRU eviction:** Serve requests immediately when a model is already resident; when a new load would exceed budget, deterministically evict the least-recently-used idle unpinned model(s) before loading.
- **Active-job safety:** Never evict an engine that is actively streaming or executing a request (`IEngineSupervisor.ActiveRequests > 0` or active generation job).
- **Predictable subsystem interactions:** Define exact rules for `IdleUnload`, `EaseOffLeases`, and `GamingPause`.
- **Clean UI & 20-locale parity:** Surface resident models and per-model controls on Home and Models with labels + tooltips only, across all 20 shipped `.resw` locales.
- **Additive, AOT-safe contracts:** Extend `GET /host/status`, `GET /host/performance`, and the per-user named control pipe without breaking older clients.

### Non-Goals & Guardrails

- No admin mutation routes on HTTP; all budget and unload/pin mutations remain strictly on the per-user named control pipe (`\\.\pipe\PortalAIHost.Control.<UserSID>`).
- Never delete, move, or modify model files on disk during eviction or unload; unloading stops the engine child process only.
- Never modify `catalogue/catalogue-gen.json*`.
- Never log prompts, replies, file paths, or tokens; host logs record only slot/model IDs, eviction reasons, and byte counts.

---

## 2. Grounding in Existing Codebase

Every class, route, and control command referenced below was verified against `origin/main`:

| Component | Verified Location | Current Role |
|---|---|---|
| `GpuProfile.EffectiveVramBytes` | `src/Portal.AiHost.Models/Abstractions/ModelsAndHardware.cs` | Returns `VramBytes + Math.Max(0, SharedMemoryBytes)` when `IsUnifiedMemory` (`IsIntegrated \|\| Vendor == "apple"`), else `VramBytes`. |
| `PerformanceModel` | `src/Portal.AiHost.Models/Planning/PerformanceModel.cs` | `BestGpu(hw)` caps unified `EffectiveVramBytes` at `hw.RamBytes`; `BestGpuProfile(hw)` picks discrete GPU unless unified GPU is `>= 32 GiB` and larger (or no discrete GPU exists). `GpuRange(vram)` exposes `[1 GiB, vram - 0.5 GiB]`. |
| `PlacementPlanner` & `MemoryBudget` | `src/Portal.AiHost.Models/Planning/PlacementPlanner.cs` | `MemoryBudget.From(hw, mem, settings, committed)` computes `RamBudgetBytes` and `VramBudgetBytes` using `CommittedMemory`, `VramReserveFraction` (`0.10`), and `GpuMemoryLimitBytes`. |
| `EngineSupervisor` | `src/Portal.AiHost.Engine/EngineSupervisor.cs` | Supervises one child process (`llama-server`, etc.) with `ActiveRequests`, `_lastActivityTicks`, `IdleLoopAsync` (`IdleUnloadPolicy`), `ClassifyExit` (OOM detection -> `ErrorCodes.InsufficientMemory`), and `JobObject` memory/CPU caps. |
| `AiHostRuntime` | `src/Portal.AiHost.Core/Runtime/AiHostRuntime.cs` | Owns `_active`, `_kinds` (`KindState`: `Load`, `LastPlan`, `Reserved`, `LoadedSince`), `_placeGate`, `CommittedExcept`, `DecidePlacementAsync`, `EnsureLoadedAsync`, `LoadCoreAsync`, `UnloadAsync`, `BuildStatus`. |
| `AiHostRuntime.Memory` | `src/Portal.AiHost.Core/Runtime/AiHostRuntime.Memory.cs` | `BuildMemoryBudget(hw)`, `CanReserve`, `YieldDirectorAsync`, `ResumeDirectorAsync`, `InsufficientMemory`. |
| `AiHostRuntime.Performance` | `src/Portal.AiHost.Core/Runtime/AiHostRuntime.Performance.cs` | `ApplyPerformanceAsync`, `BuildPerformanceViewAsync`, `StartWithCapFallbackAsync`, `GET /host/performance`. |
| `AiHostRuntime.EaseOff` & `EaseOffLeases` | `src/Portal.AiHost.Core/Runtime/AiHostRuntime.EaseOff.cs`, `EaseOffLeases.cs` | Tracks app-reported `ReservedBytes` (from `POST /host/ease-off`) and applies CPU priority/ceiling tuning. |
| `AiHostRuntime.Generation` & `GamingPause` | `src/Portal.AiHost.Core/Runtime/AiHostRuntime.Generation.cs`, `src/Portal.AiHost.Core/Generation/GamingPause.cs` | Tracks `_generationReserved` for running image/video jobs and `GamingPause` (`DefaultEngageAfter = 5 s`, `DefaultReleaseAfter = 10 s`). |
| `GpuPressureTracker` & `UnattendedBatchScheduler` | `src/Portal.AiHost.Core/Runtime/GpuPressure.cs`, `src/Portal.AiHost.Core/Services/UnattendedBatchScheduler.cs` | Tracks external GPU utilisation/VRAM with hysteresis (`EnterSamples = 3`, `ClearSamples = 5`) and pauses batch jobs on busy GPU. |
| Contracts & Pipe | `src/Portal.AiHost.Contracts/HostDtos.cs`, `ControlMessages.cs`, `Constants.cs`, `ErrorCodes.cs`; `src/PortalAIHost.Service/ControlHandler.cs`; `src/PortalAIHost.App/Services/PipeHostControl.cs` | Defines `HostStatus`, `MemoryBudgetStatus`, `EngineMemoryStatus`, `PerformanceInfo`, `HostSettings`, `ControlTypes`, and pipe dispatch. |
| App UI | `src/PortalAIHost.App/ViewModels/MemoryBudgetViewModel.cs`, `Pages/HomePage.xaml`, `Pages/ModelsPage.xaml`, `Pages/Settings/SpeedSettings.xaml`, `Strings/<20 locales>/Resources.resw` | Displays RAM/VRAM/VGM budget bars on Models, live meters + Unload/Load on Home, and Performance/Memory sliders in Settings (`Anchor_gpumemory`, `Anchor_memory`, `Anchor_gamingpause`). |

---

## 3. Multi-Model Residency Pool Architecture

### 3.1 Pool Model & Resident Entries

Introduce a thread-safe residency coordinator (`ModelResidencyPool`, `Portal.AiHost.Core.Runtime`) owned by `AiHostRuntime` and synchronized with `_placeGate`.

Each resident entry (`ResidentModelEntry`) represents one loaded or loading model slot:

- `Slot` (string): slot key (`chat`, `chat.2`, `embedding`, `voice`, or transient `generation`).
- `ModelId` (string): catalogue or external model ID.
- `DisplayName` (string): plain-language model name.
- `Kind` (string): `ModelKinds` value (`chat`, `embedding`, `voice`, `image`, `video`).
- `State` (string): `loading` | `ready` | `busy` | `stopping`.
- `VramBytes` (long): planned GPU memory reservation (`PlanResult.GpuBytes`, or `GenerationPlan` GPU bytes).
- `RamBytes` (long): planned system RAM reservation (`PlanResult.CpuBytes`, or `GenerationPlan` RAM bytes).
- `LoadedSince` (DateTimeOffset): UTC timestamp when the engine reached `EngineState.Ready`.
- `LastUsedAt` (DateTimeOffset): UTC timestamp of the most recent request start or completion (initialized to `LoadedSince` on load, updated on `Acquire` and `Release` via `TimeProvider.GetUtcNow()`).
- `ActiveRequests` (int): live count from `IEngineSupervisor.ActiveRequests` (or `1` while a `generation` job is running).
- `Pinned` (bool): whether the user pinned this model in memory (`ASSUMPTION`: optional in v1; defaults to `false`).

> **ASSUMPTION:** In Wave D, multi-model concurrency builds on the existing slot supervisors (`chat`, `chat.2`, `embedding`, `voice`) plus transient `generation` reservations, and may optionally allocate additional dynamic chat/task slots up to a small pool ceiling (e.g. `MaxResidentEngines = 6`) so two chat models + embedding + voice + image can coexist when GPU memory permits. Confirming whether dynamic pool slots beyond `chat.2` are created on demand or fixed per kind is an implementation decision to ratify during spec review.

### 3.2 GPU Memory Budget Calculation

The pool enforces a **GPU memory budget** derived from the active GPU's effective memory:

1. **Effective GPU-visible memory (`VramEffectiveTotalBytes`):**
   - Obtained via `PerformanceModel.BestGpu(hw)`:
     - **Discrete GPU** (`!IsUnifiedMemory`): `gpu.VramBytes`.
     - **Unified-memory GPU** (`IsUnifiedMemory`, e.g., AMD Ryzen AI Max / iGPU / Apple Silicon): `Math.Min(gpu.EffectiveVramBytes, hw.RamBytes)`.
2. **Default GPU budget percentage:** **70%** (`DefaultGpuMemoryBudgetPercent = 70`).
3. **Safe floor & ceiling bounds:**
   - **Floor:** `25%` (`MinGpuMemoryBudgetPercent = 25`), further floored at `PerformanceModel.MinGpuLimitBytes` (`1 GiB`) when the GPU has `>= 4 GiB` (`MinGpuForChoiceBytes`).
   - **Ceiling:** `90%` (`MaxGpuMemoryBudgetPercent = 90`), preserving at least `10%` (`PlannerSettings.VramReserveFraction = 0.10`) and at least `0.5 GiB` (`PerformanceModel.GpuReserveBytes`) for Windows DWM, display buffers, and driver overhead.
   - **Unified-memory additional guard (`ASSUMPTION`):** On unified-memory machines, the effective GPU budget bytes are also capped by `Math.Min(effectiveTotal * percent / 100, limits.MemoryLimitBytes)` so the GPU pool can never violate the user's system RAM ceiling (`MemoryLimitBytes` / `KeepFreeBytes`). Furthermore, on unified-memory GPUs, a model's `VramBytes` and `RamBytes` draw from the same physical pool, so total committed memory is counted once (no double-counting, matching `PlacementPlanner.MinimumMemory` where `b.Unified` adds `0` separate VRAM).
4. **Budget formula:**
   ```text
   rawBudgetBytes = VramEffectiveTotalBytes * clampedPercent / 100
   maxSafeBytes   = Math.Max(MinGpuLimitBytes, VramEffectiveTotalBytes - Math.Max(GpuReserveBytes, (long)(VramEffectiveTotalBytes * 0.10)))
   gpuBudgetBytes = Math.Clamp(rawBudgetBytes, MinGpuLimitBytes, maxSafeBytes)
   if (isUnified) gpuBudgetBytes = Math.Min(gpuBudgetBytes, RamLimitBytes)
   ```
5. **Compatibility with `HostSettings.GpuMemoryLimitBytes`:**
   - Add `GpuMemoryBudgetPercent` (`int?`, default `70` when both `GpuMemoryBudgetPercent` and `GpuMemoryLimitBytes` are null) to `HostSettings`.
   - Precedence:
     - If an existing user explicitly saved `GpuMemoryLimitBytes` (pre-Wave D upgrade) and `GpuMemoryBudgetPercent` is null, preserve their byte cap and compute the display percentage as `Round(GpuMemoryLimitBytes * 100.0 / VramEffectiveTotalBytes)` clamped to `[25, 90]`.
     - When the user adjusts the GPU memory budget percent in Settings or via `memory.set_budget_percent`, save `GpuMemoryBudgetPercent` and clear/update `GpuMemoryLimitBytes` to the derived byte value so `PlacementPlanner` (`MemoryBudget.From`) and `PerformanceInfo.GpuMemoryLimitBytes` stay 100% consistent.

### 3.3 Placement & Admission Control

When a request requires loading model $M$ into slot $S$ inside `_placeGate`:

1. **Fast path (already resident):** If $M$ is already loaded in any matching slot with `State == Ready`, update `LastUsedAt = now` and dispatch immediately (zero load latency).
2. **Plan against current committed memory:** Call `PlacementPlanner.Plan(M, hw, mem, planner, CommittedExcept(S))`.
3. **Check GPU & RAM budgets:**
   - Compute `neededVram = plan.GpuBytes`, `neededRam = plan.CpuBytes`.
   - Compute `committedVram` and `committedRam` across all other resident/loading slots, `_leases.ReservedBytes`, and `_generationReserved`.
   - If `plan.Fits` and `committedVram + neededVram <= gpuBudgetBytes` and `committedRam + neededRam <= ramLimitBytes`: reserve `ks.Reserved = plan` and proceed to `StartWithCapFallbackAsync`.
4. **Eviction path (budget exceeded):** If the model does not fit alongside currently resident models, invoke the **Deterministic LRU Evictor** (Section 4) inside `_placeGate` to determine a minimal eviction set $E$ that frees enough VRAM and/or RAM.
   - Verify first with a dry-run `PlacementPlanner.Plan` excluding $E$ that $M$ *would* fit if $E$ were unloaded. **Never evict existing models if $M$ cannot fit even on an empty pool** (prevents destructive thrashing when a user requests a model larger than the entire budget).
   - Stop every engine in $E$ (`StopAsync`), clear their `LastPlan`, reserve `ks.Reserved = plan`, and start $M$.

---

## 4. Instant Switching, Deterministic LRU Eviction & Subsystem Interactions

### 4.1 Deterministic LRU Eviction Algorithm

Candidate selection when freeing `deficitVram` and/or `deficitRam` for target slot $S$:

1. **Eligibility filter:** A resident entry $e$ is evictable if and only if:
   - `e.Slot != S`
   - `e.State == Ready` (not currently `Loading` or `Stopping`)
   - `e.ActiveRequests == 0` (no active chat stream, embedding call, speech synthesis, or running generation job)
   - `!e.Pinned`
2. **Deterministic ordering:** Sort eligible candidates by:
   1. `e.LastUsedAt` ascending (least recently used first)
   2. `e.LoadedSince` ascending (oldest loaded first, if `LastUsedAt` ties)
   3. `e.Slot` ordinal ascending (deterministic tie-breaker for tests and reproducibility)
3. **Selection:** Accumulate candidates in order into eviction set $E$ until both:
   - `freedVram >= deficitVram` (where on unified memory, VRAM + RAM share one pool), AND
   - `freedRam >= deficitRam`.
4. **Dry-run verification:** Re-plan target model $M$ with `CommittedExcept(S, ignoredSlots: E)`. If `plan.Fits`, execute `StopAsync` on each $e \in E$ (emitting `EngineStateChanged` and logging `evict lru <slot> (<model_id>): freed <vram> VRAM / <ram> RAM for <target_model_id>`).

### 4.2 Active-Job Protection & Busy/Pinned Handling

- **Never evict an active model:** If `e.ActiveRequests > 0` (including an active SSE chat stream in `EngineSupervisor.StreamChatAsync`, a non-streaming `ChatAsync`/`EmbedAsync`, or an active job in `_generationReserved`), $e$ is strictly non-evictable.
- **When idle unpinned candidates are insufficient:**
  - **Case A — Busy models hold the needed memory:** If evicting currently busy (`ActiveRequests > 0`, unpinned) models would make $M$ fit, the incoming request **waits** on a pool-release signal (`SemaphoreSlim` / `TaskCompletionSource` notified whenever any engine's `ActiveRequests` drops to `0`) up to the caller's request deadline (`DeadlineScope` / `X-Portal-Deadline-Ms`), sending `: portal {"event":"queued"}` SSE keepalives every `ProgressInterval` (5 s) as required by `docs/api-v1.md`.
    - As soon as a busy model finishes and becomes idle (`ActiveRequests == 0`), re-run admission + LRU eviction.
    - If the caller's `X-Portal-Load: fail` header is set, do not wait; fail immediately with `ErrorCodes.InsufficientMemory` and `Retry-After`.
    - If the deadline expires while busy models are still running, fail with `ErrorCodes.DeadlineExceeded` (`phase: "loading"`).
  - **Case B — Pinned models hold the needed memory (no busy unpinned models can free enough):** Reject immediately with `ErrorCodes.InsufficientMemory`, plain-language message naming the pinned memory usage, and structured `Details` (`gpu_budget_bytes`, `gpu_planned_bytes`, `pinned_vram_bytes`, `ram_limit_bytes`, `ram_planned_bytes`).

### 4.3 Interaction with Existing Subsystems

| Subsystem | Current Behaviour | Wave D Pool Behaviour |
|---|---|---|
| **`IdleUnload`** (`EngineSupervisor.IdleLoopAsync`, `HostSettings.Kinds[kind].IdleUnloadSeconds`, `KeepLoaded`) | Unloads a single engine after inactivity when `ActiveRequests == 0`. | Unchanged for unpinned models: each resident engine continues to honor its per-kind `IdleUnloadPolicy`. If a model is **Pinned** (`ASSUMPTION`), `IdleUnloadPolicy` returns `null` for that slot so idle unload does not evict a pinned model. |
| **`EaseOffLeases`** (`POST /host/ease-off`, `EaseOffLeases.ReservedBytes`) | Subtracts app-reserved RAM from `CommittedExcept` and `BuildMemoryBudget`; throttles CPU priority/ceiling. | When a new or increased `EaseOffLeases` reservation causes `RamPlannedBytes + ReservedBytes > RamLimitBytes`, the pool proactively triggers deterministic LRU eviction of idle unpinned models to restore headroom, without interrupting active requests. |
| **`GamingPause`** (`GamingPause`, `HostSettings.PauseMediaJobsWhileGaming`, `GpuPressureTracker`) | Currently holds queued video jobs and pauses video upscales after `5 s` fullscreen hysteresis (`ReleaseAfter = 10 s`). | When gaming pause engages, **evict all idle GPU-resident models** (including pinned ones, stopping engine processes only — never touching files on disk). Active requests are allowed to finish (or drain cleanly), and their engines are stopped immediately upon `ActiveRequests == 0` while paused. While paused, new GPU model loads are held or rejected with `ErrorCodes.HostBusyGaming` (`ASSUMPTION`: local interactive chat either falls back to CPU if allowed or reloads on demand when gaming pause clears; batch/media jobs stay paused). When gaming pause releases (`10 s` clear), **do not** eagerly reload all evicted models at once (avoids GPU spike on alt-tab); instead, **reload on demand** on the next request. |
| **Director Yield** (`YieldDirectorAsync` / `ResumeDirectorAsync`) | Manually stops `chat.2` when CPU-only so a generation job can use its RAM. | Subsumed cleanly by the pool: generation jobs participate in admission control and LRU eviction; `YieldDirectorAsync` remains supported as an explicit fast-path for `chat.2` to preserve existing API/test contracts. |
| **OOM Graceful Degradation** (`EngineSupervisor.ClassifyExit`, `StartWithCapFallbackAsync`) | Classifies OOM exit lines as `ErrorCodes.InsufficientMemory`; retries once without Job Object cap on non-OOM cap failures. | If an engine fails during load with `ErrorCodes.InsufficientMemory` despite passing the planner check (e.g., actual driver/KV allocation exceeded estimate): (1) record the observed shortfall in the feedback tracker (Section 7), (2) if another idle unpinned model is resident, evict the next LRU candidate and retry load once, (3) if no idle candidate remains, re-plan with reduced context (`ContextTokens / 2` down to `MinContextTokens`) or CPU offload, or return `ErrorCodes.InsufficientMemory` cleanly without leaving zombie processes or stale reservations. |

---

## 5. Control Pipe & HTTP API Surface

All DTOs are registered in `AiHostJsonContext` (System.Text.Json source generation, AOT-safe, `snake_case` wire names) and are strictly additive so older clients continue to ignore unknown fields.

### 5.1 HTTP API Additions (Read-Only)

#### `GET /host/status` (`HostStatus` & `MemoryBudgetStatus`)

Add `loaded_models` to `HostStatus` and GPU budget fields to `MemoryBudgetStatus`:

```json
{
  "memory": {
    "ram_limit_bytes": 68719476736,
    "ram_planned_bytes": 1073741824,
    "ram_free_bytes": 67645734912,
    "vram_total_bytes": 103079215104,
    "vram_budget_bytes": 72155450572,
    "gpu_budget_percent": 70,
    "vram_planned_bytes": 19327352832,
    "vram_free_bytes": 52828097740,
    "is_unified_memory": true,
    "variable_graphics_memory_bytes": 68719476736,
    "engines": [ ... ]
  },
  "loaded_models": [
    {
      "slot": "chat",
      "model_id": "qwen3-14b-q4km",
      "display_name": "Qwen3 14B",
      "kind": "chat",
      "state": "ready",
      "vram_bytes": 11811160064,
      "ram_bytes": 0,
      "loaded_since": "2026-12-07T15:00:00Z",
      "last_used_at": "2026-12-07T15:24:10Z",
      "active_requests": 0,
      "pinned": false
    },
    {
      "slot": "embedding",
      "model_id": "nomic-embed-text-v1.5",
      "display_name": "Nomic Embed Text",
      "kind": "embedding",
      "state": "ready",
      "vram_bytes": 536870912,
      "ram_bytes": 0,
      "loaded_since": "2026-12-07T15:01:12Z",
      "last_used_at": "2026-12-07T15:25:02Z",
      "active_requests": 0,
      "pinned": true
    }
  ]
}
```

- `MemoryBudgetStatus` additive properties:
  - `VramBudgetBytes` (`vram_budget_bytes`): effective GPU budget cap in bytes (derived from `GpuBudgetPercent` and `EffectiveVramBytes`).
  - `GpuBudgetPercent` (`gpu_budget_percent`): active GPU memory budget percentage (`25..90`, default `70`).
  - `VramFreeBytes` (`vram_free_bytes`): computed against `VramBudgetBytes` (never below `0`).
- `LoadedModelInfo` DTO (shared by `/host/status` and `/host/performance`):
  - `Slot` (`slot`), `ModelId` (`model_id`), `DisplayName` (`display_name`), `Kind` (`kind`), `State` (`state`: `loading` | `ready` | `busy` | `stopping`), `VramBytes` (`vram_bytes`), `RamBytes` (`ram_bytes`), `LoadedSince` (`loaded_since`), `LastUsedAt` (`last_used_at`), `ActiveRequests` (`active_requests`), `Pinned` (`pinned`).

#### `GET /host/performance` (`PerformanceInfo` & `PerformanceRanges`)

Additive fields on `PerformanceInfo`:

- `gpu_memory_budget_percent` (`int`, default `70`, omitted when `!Ranges.GpuAvailable`).
- `gpu_memory_budget_bytes` (`long?`, derived from `EffectiveVramBytes * percent / 100` clamped to safe bounds).
- `loaded_models` (`List<LoadedModelInfo>`): snapshot of resident models so clients reading performance limits see current residency in one round-trip.

Additive field on `PerformanceRanges`:

- `gpu_memory_budget_percent` (`NumberRange?`: `Min = 25`, `Max = 90`, `Step = 5`; `null` when `!GpuAvailable`).

### 5.2 Control Pipe Commands (Admin Only)

Added to `ControlTypes` (`src/Portal.AiHost.Contracts/ControlMessages.cs`), handled in `src/PortalAIHost.Service/ControlHandler.cs`, and exposed via `IHostControl` / `PipeHostControl.cs`:

| Command (`ControlTypes`) | Payload DTO | Behaviour & Response |
|---|---|---|
| `memory.set_budget_percent` (`SetMemoryBudgetPercent`) | `SetMemoryBudgetPercentCommand { int Percent }` | Clamps `Percent` to `[25, 90]`, persists `HostSettings.GpuMemoryBudgetPercent` (and updates derived `GpuMemoryLimitBytes`), calls `ApplyPerformanceAsync`, triggers LRU eviction of idle unpinned models if committed GPU memory now exceeds the new cap, pushes `event.status_changed`, and returns `MemoryBudgetUpdatedResult { int Percent, long BudgetBytes, List<string> EvictedModelIds }`. |
| `models.unload` (`UnloadModel`) | `UnloadModelCommand { string? ModelId, string? Slot, bool Force = false }` | Resolves the resident model by `Slot` or `ModelId`. If `ActiveRequests > 0` and `!Force`, returns pipe error `model_conflict` (`ErrorCodes.ModelConflict`) so the UI never silently kills an active stream. Otherwise stops the engine process (files untouched), clears `Pinned` for that transient load (or preserves setting per `ASSUMPTION`), pushes `event.status_changed`, and returns `ControlPipe.Ok`. Existing `engine.unload` (`ControlTypes.UnloadEngine`) continues to work unchanged for backwards compatibility. |
| `models.set_pinned` (`SetModelPinned`, `ASSUMPTION`) | `SetModelPinnedCommand { string ModelId, string? Slot, bool Pinned }` | Toggles pin state on a resident model. When `Pinned == true`, verifies that `Sum(PinnedVramBytes) + model.VramBytes <= gpuBudgetBytes`; if pinning would exceed the budget, returns pipe error `insufficient_memory` with a plain-language reason. Pushes `event.status_changed`. |

---

## 6. UI / UX & Localization Specification

All UI additions follow the **labels + tooltips only** rule (no inline explanatory prose paragraphs; use `ToolTipService.ToolTip`, `AutomationProperties.Name`, `AutomationProperties.HelpText`, and `ctl:InfoTip` / `ctl:TipRow`).

### 6.1 Settings > Speed / Performance (`SpeedSettings.xaml`)

- Inside the `FineTune` expander (alongside `Anchor_gpumemory`), replace or pair the GPU memory slider with a **GPU memory budget (%)** slider (`x:Name="Anchor_gpubudget"`, `Minimum="25"`, `Maximum="90"`, `StepFrequency="5"`, default `70`).
- Live readout label shows percentage and resolved gigabytes (e.g., `70% · 67.2 GB of 96 GB` on unified memory, or `70% · 5.6 GB of 8 GB` on discrete GPU), updated via `memory.set_budget_percent` (or `settings.set`).
- Tooltip (`ctl:TipRow` with `HelpKey="SettingsGpuBudgetHelp"`) explains that Portal AI Host keeps multiple models loaded up to this limit and automatically unloads the least recently used idle model when space is needed.
- Register `"gpubudget"` in `SettingsSearchIndex` and verify via `SettingsPagesResourceTests`.

### 6.2 Models Page (`ModelsPage.xaml` & `MemoryBudgetViewModel.cs`)

- Extend the top Memory card (`ModelsMemoryTitle`) in `ModelsPage.xaml` and `MemoryBudgetViewModel`:
  - Show the GPU bar against `VramBudgetBytes` (e.g., `Graphics memory: 12.3 GB used · 54.9 GB free of 67.2 GB budget (70%)`), keeping `ShowVariableGraphicsMemory` intact for unified-memory GPUs.
  - Add a compact **Loaded models** list (`ItemsControl` bound to `Budget.LoadedModels`) showing each resident model's:
    - Display name + state chip (`Ready` / `Busy` / `Loading`)
    - Live footprint label (e.g., `11.0 GB VRAM` or `6.2 GB VRAM · 1.4 GB RAM`)
    - One-click **Unload** button (`FontIcon` + short label, tooltip + `AutomationProperties.Name`, disabled while `ActiveRequests > 0` with tooltip explaining it is in use)
    - Optional **Pin** `ToggleButton` (`ASSUMPTION`: pin icon + tooltip `"Keep loaded"` / `"Unpin"`)
- On `ModelRowTemplate`, show a `Loaded` badge when the model is currently in `HostStatus.LoadedModels`.

### 6.3 Home Page (`HomePage.xaml` & `HomeViewModel.cs`)

- In the **Live** card (`HomeLiveTitle`), below the RAM and VRAM `ProgressBar` rows, show a compact **Loaded models** list when `LoadedModels.Count > 0` with each model's name, live memory footprint, and one-click **Unload** (and optional **Pin**) button.
- The existing single `HomeUnloadButton` remains available as "Unload all" when multiple models are loaded (or unloads the primary chat model when only one is loaded).

### 6.4 Localization (20 Locales, `.resw` Middle-Block Rule)

All new UI strings must be added to `src/PortalAIHost.App/Strings/<locale>/Resources.resw` for **all 20 shipped locales**:
`ar-SA`, `de-DE`, `en-US`, `es-ES`, `fr-FR`, `hi-IN`, `id-ID`, `it-IT`, `ja-JP`, `ko-KR`, `nl-NL`, `pl-PL`, `pt-BR`, `ru-RU`, `sv-SE`, `th-TH`, `tr-TR`, `vi-VN`, `zh-Hans`, `zh-Hant`.

- **Middle-block rule:** Insert new `<data>` entries inside the existing string-table middle block (never past closing `</root>` or duplicating keys), preserving UTF-8 encoding (no BOM drift) and valid XML.
- Planned resource keys (labels + tooltips + accessibility names only):
  - `SettingsGpuBudget.Header`, `SettingsGpuBudgetHelp`, `Vm_GpuBudgetLine` (`{0}% · {1} of {2}`)
  - `ModelsLoadedHeader`, `ModelUnloadBtn.ToolTipService.ToolTip`, `ModelUnloadLabel.Text`, `ModelUnloadBusyTip`
  - `ModelPinBtn.ToolTipService.ToolTip`, `ModelUnpinBtn.ToolTipService.ToolTip`, `ModelPinnedBadge` (`ASSUMPTION`)
  - `Vm_ModelFootprintVram`, `Vm_ModelFootprintBoth`, `Vm_LoadedStateBusy`, `Vm_LoadedStateReady`, `Vm_LoadedStateLoading`
  - `HomeLoadedModelsLabel.Text`, `HomeUnloadAllLabel.Text`

---

## 7. Feedback & Learning (Local-Only Diagnostics)

To make multi-model residency self-healing and transparent without sending any telemetry off-device (strictly local, zero prompt/content storage):

1. **In-memory residency metrics (`ResidencyMetrics`):**
   - Track per-model rolling counts (in memory, reset on host restart):
     - `CacheHits` (request served from an already-resident engine) vs `CacheMisses` (required cold load).
     - `EvictionCount` and `EvictionTimestamps` (rolling 10-minute ring buffer).
     - `LoadLatencyMs` (EWMA of cold-load duration from `Starting` to `Ready`).
     - `OomFallbackCount` (number of times an engine hit `ErrorCodes.InsufficientMemory` despite planner approval).
2. **Thrashing detection & Health diagnostics:**
   - Define **thrashing** as `>= 3` LRU evictions of the same model within a 5-minute window (`ThrashEvictionThreshold = 3`, `ThrashWindow = 5 min`, `ASSUMPTION`).
   - When thrashing is detected, surface a `warn` check under `HealthIds.Memory` in `GET /host/health` with `FixAction = HealthFixes.OpenPerformance` and plain-language guidance (e.g., two models are repeatedly unloading each other; raise the GPU memory budget or choose a smaller model).
3. **Observed-vs-planned VRAM safety margin (`ASSUMPTION`):**
   - If a model triggers an OOM exit (`ClassifyExit == InsufficientMemory`) at load time despite `PlacementPlanner` saying it fits, record a temporary per-model `ExtraVramMarginBytes` (e.g., `+10%` of weights or `+512 MiB`, bounded and cleared on hardware fingerprint or engine version change) so subsequent placement decisions for that model automatically evict enough headroom on the first try instead of repeating an OOM cycle.
   - Surface `evictions_last_10m` and `cache_hit_rate` only in local diagnostics/health if needed; never export model usage history externally.

---

## 8. Test Plan

Implementation PRs must include automated tests covering every invariant below across `Portal.AiHost.Core.Tests`, `Portal.AiHost.Engine.Tests`, `Portal.AiHost.Server.Tests`, and `PortalAIHost.App.Tests`:

### 8.1 Budget Cap Enforcement
- **Default 70% cap:** Verify `PerformanceModel.Resolve` defaults `GpuMemoryBudgetPercent` to `70` and computes `VramBudgetBytes = EffectiveVramBytes * 0.70` (clamped by reserve).
- **Floor/ceiling clamping:** Verify `< 25` clamps to `25`, `> 90` clamps to `90`, and `GpuMemoryLimitBytes` legacy settings migrate cleanly without breaking existing users.
- **Dynamic budget reduction:** Load chat (4 GB) + embedding (1 GB) on an 8 GB GPU at 70% (5.6 GB budget); send `memory.set_budget_percent(50)` (4.0 GB budget) -> verify the older idle model is immediately evicted so committed VRAM `<= 4.0 GB`.

### 8.2 Deterministic LRU Order
- Load models A (`t=0`), B (`t=10`), C (`t=20`); use A at `t=30` -> `LastUsedAt` order is now B (`10`), C (`20`), A (`30`). Request model D requiring space from one model -> verify **B** is evicted, A and C remain resident.
- **Multi-eviction:** Request large model E requiring space from two models -> verify **B** and **C** are evicted in order, A remains resident.
- **Tie-breaking:** Two idle models with identical `LastUsedAt` and `LoadedSince` -> verify eviction order is deterministic by ordinal slot key.
- **No-fit protection:** Request model Z larger than the entire GPU+RAM budget -> verify `InsufficientMemory` is returned and **zero** existing resident models are evicted.

### 8.3 Active-Job Protection & Pinning
- **Active stream protection:** Model B is oldest (`LastUsedAt = 10`) but has `ActiveRequests = 1` (streaming); Model C (`LastUsedAt = 20`) is idle -> request D -> verify **C** is evicted and **B** continues streaming uninterrupted.
- **Wait-then-evict:** Only Model B holds enough memory and has `ActiveRequests = 1`; request D arrives with `X-Portal-Load: wait` -> verify D waits (emitting `: portal` progress), B finishes (`ActiveRequests` -> `0`), B is evicted, and D loads and succeeds.
- **Fail-fast / deadline:** Same scenario with `X-Portal-Load: fail` or expired deadline -> verify clean `InsufficientMemory` / `DeadlineExceeded` without stopping B.
- **Pin protection (`ASSUMPTION`):** Pinned idle model is skipped by LRU and `IdleUnload`; attempting to pin beyond budget returns `InsufficientMemory`; attempting to load when all memory is pinned returns `InsufficientMemory` with `pinned_vram_bytes` details.

### 8.4 Hardware Profiles: Unified-Memory 96 GB vs Discrete 8 GB
- **Unified-memory 96 GB profile** (`RamBytes = 128 GiB`, `GpuProfile(IsIntegrated: true, VramBytes: 64 GiB, SharedMemoryBytes: 32 GiB)` -> `EffectiveVramBytes = 96 GiB`):
  - Default 70% GPU budget = `67.2 GiB`.
  - Verify concurrent residency of large chat (24 GB) + second chat (16 GB) + embedding (1 GB) + voice (2 GB) = `43 GB <= 67.2 GB` with zero evictions and instant switching.
  - Verify unified-memory accounting does **not** double-count VRAM and RAM against `RamLimitBytes`.
- **Discrete 8 GB profile** (`RamBytes = 32 GiB`, `GpuProfile(IsIntegrated: false, VramBytes: 8 GiB)` -> `EffectiveVramBytes = 8 GiB`):
  - Default 70% GPU budget = `5.6 GiB`.
  - Verify chat (4.2 GB) + embedding (0.6 GB) = `4.8 GB <= 5.6 GB` coexist concurrently.
  - Verify requesting a 4.5 GB image generation job evicts idle chat (4.2 GB) while keeping embedding (0.6 GB) if `0.6 + 4.5 <= 5.6 GB`, or evicts both if needed, and reloads chat on demand on the next chat request.

### 8.5 OOM Graceful Degradation
- Simulate engine load failure with `ErrorCodes.InsufficientMemory` (Vulkan `ErrorOutOfDeviceMemory` log line in `FakeEngineSupervisor`) while another idle model is resident -> verify the pool evicts the next LRU idle model, records the OOM margin, and retries load once cleanly.
- Simulate OOM when no other idle models exist -> verify reservation `ks.Reserved` is cleared, no zombie process remains, and the caller receives `ErrorCodes.InsufficientMemory`.

### 8.6 Subsystem Interactions, Contracts & Localization
- **`GamingPause`:** Engage gaming pause -> verify all idle GPU-resident models (including pinned) are stopped, active stream drains then stops, new GPU loads are held/rejected with `host_busy_gaming`; release gaming pause -> verify zero eager reloads, and subsequent request reloads on demand.
- **`EaseOffLeases`:** Post `/host/ease-off` with `reserved_bytes` exceeding free RAM -> verify LRU eviction of idle unpinned model frees RAM without touching active requests.
- **Wire contracts:** Verify `GET /host/status`, `GET /host/performance`, `memory.set_budget_percent`, and `models.unload` serialize/deserialize cleanly through `AiHostJsonContext` (AOT-safe) and preserve backwards compatibility with older payloads.
- **UI & 20-locale parity:** Verify `MemoryBudgetViewModel` updates `LoadedModels`, `SettingsPagesResourceTests` passes for `Anchor_gpubudget`, and all 20 `Resources.resw` files parse as valid XML with full key and placeholder parity.

---

## 9. Open Assumptions to Ratify Before Coding

1. **Dynamic slots vs fixed slots (`ASSUMPTION`, §3.1):** Should Wave D support dynamic pool slots beyond `chat` + `chat.2` + `embedding` + `voice` (e.g., up to 6 resident engines), or limit v1 residency to the existing fixed slot set plus `generation`?
2. **Optional Pin control (`ASSUMPTION`, §3.1 / §5.2 / §6.2):** Confirm whether per-model **Pin** ships in Wave D v1 or is deferred to a follow-up while **Unload** ships immediately.
3. **Gaming pause scope (`ASSUMPTION`, §4.3):** Confirm whether `PauseMediaJobsWhileGaming` expands to evict all GPU-resident models on gaming pause, or whether a dedicated setting/default applies to chat/embedding engines.
4. **Adaptive OOM margin persistence (`ASSUMPTION`, §7):** Confirm keeping learned per-model OOM margins in memory only for v1 (reset on restart) vs persisting in local state.
