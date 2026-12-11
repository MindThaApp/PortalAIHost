# Portal AI Host — Spec: Capability-Based Model Negotiation (`model-negotiation`)

- **Status:** Draft (Spec-First — coordinator review required before implementation)
- **Target Repo:** `PortalAIHost` (`docs/specs/model-negotiation.md`)
- **Planned Implementation Branch:** `fleet/host-model-negotiation` (plus per-app follow-up tasks after Host merges)
- **Scope:** Capability-based model selection, automatic loading, Amendment 2 in-chat download consent, Wave D (`host-multi-model`) fairness & lease lifecycle, `Portal.AiHost.Client` adoption API, local feedback/learning, 20-locale UI, and automated test plan.
- **Conventions:**
  - Unverified product, platform, or timing estimates are explicitly marked `ASSUMPTION`.
  - Never modify signed `catalogue/catalogue-gen.json` or `.sig`.

---

## 1. Current State & Gap Analysis

Every class, method, and constant below is verified against `origin/main` in `PortalAIHost`:

### 1.1 How `AiHostRuntime.AutoLoadNamedModelAsync` Works Today

In `src/Portal.AiHost.Core/Runtime/AiHostRuntime.cs` (`lines 624, 673–701, 1251, 1287`), `src/Portal.AiHost.Server/ModelControl.cs` (`lines 28–36, 301–315, 369–404, 574–619`), and `src/Portal.AiHost.Server/RemoteAccess.cs` (`line 116`):

| Aspect | Current Behaviour (`origin/main`) | Gap for Local & Fleet Apps |
|---|---|---|
| **Trigger points** | Called only inside `EmbeddingsAsync` (`AiHostRuntime.cs:1251`) and `ChatAsync` (`AiHostRuntime.cs:1287`) when `body.Model` is non-empty. | Never runs for `/host/image/jobs`, `/host/video/jobs`, `/host/speech/jobs`, `/host/vision/*`, `/host/music/jobs`, or `/host/tokenize`; cannot negotiate by capability before sending a payload. |
| **Caller restriction** | Guarded by `ctx.Request.Caller?.Remote?.Id is not { } deviceId` (`AiHostRuntime.cs:678`) and `ModelControl.AutoLoadAsync` (`Granted(deviceId) && MayUse(deviceId, modelId)`). | **Local apps on the same PC receive zero auto-load.** Local apps must accept whatever model is currently active in slot 1 or fail with `ErrorCodes.NoModel` / `ErrorCodes.UnsupportedParameter` (e.g., `RejectPicturesForTextModel` when a text-only chat model is active). |
| **Lookup mode** | Exact `requestedModel` string (`modelId`) matched only against `_host.ListInstalledAsync` where `installed.Kind == kind` (`ModelControl.cs:308–312`). | Apps must hard-code or guess exact model IDs. No capability query (task, `min_context`, `vision`, `tools`, `json_schema`, `reasoning`, `quality`, `max_wait_sec`). |
| **Uninstalled models** | Silently returns without loading if `installed is null`. Callers cannot discover what model would satisfy their task, its download size, or its licence. | No `needs-download` or `needs-consent` handshake; apps cannot ask the user in chat to download a missing model. |
| **Slot & rate limits** | Fixed 2 slots per kind (`ModelSlots.Second(kind)` = `kind.2`, e.g., `chat`, `chat.2`, `embedding`, `embedding.2`), throttled to **1 automatic load per device per 60 seconds** (`AutoLoadGap = TimeSpan.FromSeconds(60)`), skipped whenever `AnyLoading(kind)` is true (`AiHostRuntime.cs:687`). | Cannot coexist cleanly with 3+ concurrent workloads (e.g., chat + vision + embedding + speech/generation) as envisioned in Wave D (`host-multi-model`), and swallows `ApiException` / `EngineException` silently (`AiHostRuntime.cs:697–700`). |
| **Lease & lifecycle** | `ISchedulerLease` (`FairScheduler`) covers only queue wait + single-request generation; `IdleUnload` (`EngineSupervisor.IdleLoopAsync`) starts counting down immediately after each HTTP call completes. | Multi-step workflows (e.g., `OandMPortal` assembling a 2,000-document manual across hundreds of turns, or `MeetingPortal` summarising transcripts) risk having their model evicted or idle-unloaded mid-workflow. |

### 1.2 Goals

1. **Capability-first negotiation for ALL callers:** Local Portal apps (`AI Portal`, `OandM`, `Meeting`, `Voice`, `Music`, `Studio`, `Takeoff`, `Life`, `Estimate`, etc.) and granted paired remote devices negotiate by capability and receive deterministic state, ETA, memory impact, eviction preview, and a scoped lease.
2. **Wave D fairness & residency:** Integrate directly with `host-multi-model` (`ModelResidencyPool`, 70% default `EffectiveVramBytes` cap, deterministic LRU eviction, active-request protection, `GamingPause`, `EaseOffLeases`, user-pinned models, and anti-thrash cooldown).
3. **Amendment 2 loading & download policy (active rule):**
   - **Loading** an already-installed model is **automatic**.
   - **Downloading** an uninstalled model happens **only after explicit in-chat permission in the client app** (default), or automatically **only** if the user opted in via `Settings > Models > "Let apps download models automatically"` (**OFF by default**).
   - Enforce a **50 GB minimum free disk budget** on the models drive, optional per-download size cap, build-flavour licence rules (`Store` vs `Personal`), and never auto-accept click-through licences (`needs-consent`).
4. **Simple fleet adoption:** Extend `Portal.AiHost.Client` and `Portal.AiHost.Contracts` (AOT-safe) so every app adopts capability negotiation + leases in a few lines of C#.

---

## 2. Capability-Based Negotiation API (HTTP + Control Pipe)

All new DTOs live in `Portal.AiHost.Contracts` and are registered in `AiHostJsonContext` (`PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower`, `DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull`, zero reflection, NativeAOT-safe).

### 2.1 Capability Request Contract

**Endpoint:** `POST /host/models/negotiate` (authenticated via Bearer token for local apps or `PORTALAI1` signed headers for paired remote devices).

```json
{
  "task": "long-document-assembly",
  "kind": "chat",
  "min_context": 32000,
  "needs": ["vision", "tools", "json_schema"],
  "require_kid_safe": false,
  "quality": "best",
  "max_wait_sec": 120,
  "priority": "interactive",
  "preferred_model_id": null,
  "lease_ttl_sec": 300,
  "allow_external_backends": false,
  "allow_peer_hosts": false
}
```

#### Request Fields (`ModelNegotiateRequest`)

| Field | Type | Default | Semantics |
|---|---|---|---|
| `task` | `string` | `"chat"` | Canonical workload hint (open string): `"chat"`, `"long-document-assembly"`, `"coding"`, `"reasoning"`, `"vision-qa"`, `"ocr"`, `"embedding"`, `"transcription"`, `"speech"`, `"image-generation"`, `"video-generation"`, `"upscale"`, `"music-generation"`, `"stems"`, `"symbol-detection"`. Matched against `CatalogueEntry.EffectiveCategory`, `CatalogueEntry.Advice.GoodFor`, and task-to-kind mapping. |
| `kind` | `string?` | Derived from `task` | Optional explicit `ModelKinds` value (`chat`, `embedding`, `transcription`, `voice`, `image`, `video`, `lora`). |
| `min_context` | `int?` | `null` | Minimum usable context window in tokens (for `chat` / `long-document-assembly`). Verified against `CatalogueEntry.ContextMax` and planned `Placement.ContextTokens`. |
| `needs` | `List<string>?` | `[]` | Required capability flags (open set): `"vision"`, `"tools"`, `"json_schema"`, `"reasoning"`, `"streaming"`, `"embeddings"`, `"inpaint"`, `"i2v"`, `"t2v"`, `"stems_6"`, `"voice_cloning"`, `"kid_safe"`. Every listed capability is a hard filter. |
| `require_kid_safe` | `bool` | `false` | Hard child-safety constraint. When `true` (or when `"kid_safe"` is included in `needs`, or when enforced server-side for `KidsPortal` / a Household `Child` profile), Host filters candidates strictly to `kid_safe == true` across chat, image, TTS, and vision jobs with zero fallback. |
| `quality` | `string` | `"balanced"` | Tier preference: `"best"` \| `"balanced"` \| `"fast"`. |
| `max_wait_sec` | `int` | `60` | Maximum seconds the caller is willing to wait for load/queue (`0` = fail-fast / probe-only without blocking). Clamped to `[0, 3600]`. |
| `priority` | `string?` | Header `X-Portal-Priority` or `"interactive"` | `"interactive"` (foreground user-facing app) or `"batch"` (background job). |
| `preferred_model_id` | `string?` | `null` | Optional hint if the caller prefers a specific model when it meets all requirements. |
| `lease_ttl_sec` | `int?` | `300` | Requested initial lease lifetime in seconds (`[30, 1800]`). |
| `allow_external_backends` | `bool` | `false` | Whether "Works with" models (`ExternalBackendHub`, gated by `AppControl.UseExternalModels`) may satisfy the request. |
| `allow_peer_hosts` | `bool` | `false` | Whether paired LAN peer hosts (`PeerHostHub`, local callers only) may satisfy the request. |

#### Catalogue Metadata & `kid_safe` Schema

- **Catalogue & metadata attribute (`CatalogueModels.cs`):**
  - Add optional `public bool? KidSafe { get; init; }` (serialized as `"kid_safe": true` under `SnakeCaseLower`) on `ModelFeatures` (and projected via `CatalogueEntry.IsKidSafe` and `ModelNegotiateResponse.model.kid_safe` plus `GET /host/models` / `GET /host/image/models`).
  - **Fail-closed default:** When `"kid_safe"` is omitted or `null` in catalogue JSON, external GGUF metadata, or user-added models, it evaluates strictly as `false` (unverified / not kid-safe).
  - Signed `catalogue/catalogue-gen.json` and `.sig` are **never** modified by this spec or runtime; any catalogue curation of `"kid_safe": true` happens only through signed catalogue releases, or locally via an admin/parent PIN-protected allow-list override stored in Host Household/local settings (`docs/specs/host-household.md` §5).
- **Negotiation request normalization:**
  - `effective_kid_safe = request.RequireKidSafe || request.Needs.Contains("kid_safe") || callerPolicy.IsKidSafeSession`
  - `callerPolicy.IsKidSafeSession` is `true` whenever the request arrives from `KidsPortal` (`com.mindthaapp.kidsportal`) or from any device/token bound to a Host Household `Child` profile (`docs/specs/host-household.md` §5). A client in a `Child` or `KidsPortal` session cannot clear `effective_kid_safe` by sending `"require_kid_safe": false`.

### 2.2 Capability Matching & Ranking Algorithm

Executed inside `ModelNegotiator` (`Portal.AiHost.Core.Runtime`), reading `IModelStore`, `IReadOnlyList<CatalogueEntry>`, `ModelResidencyPool` (Wave D), `PlacementPlanner`, `ModelFitCheck`, `Recommender`, and `NegotiationFeedbackStore` (Section 6):

1. **Caller & Policy Gate:**
   - Check `AppControls.Get(appId).Paused` → if true, return `refused` (`reason: "app_paused"`, HTTP `403 app_paused` or negotiation state `refused` — see §2.3).
   - If caller is a paired remote device (`ctx.Principal.IsRemote`):
     - Require `DeviceModelControl(deviceId)` (or device negotiation grant); otherwise return `refused` (`reason: "remote_not_granted"`).
     - Restrict candidate models to `device.AllowedModels` (when non-empty).
     - Local-only kinds/routes (`VisionCaption`, `VisionOcr`, `FacesAnalyse`, `MusicJobs`, `StemsJobs`) are excluded for remote callers unless explicitly enabled in a future remote contract.
   - Check `GamingPause`: if gaming pause is active and GPU loads are held, return `refused` (`reason: "host_busy_gaming"`) unless a CPU-only match satisfies `quality == "fast"` and policy permits.
2. **Build-Flavour & Engine Filtering:**
   - Enforce `CatalogueLicenceFilter.IsAllowedInBuild(entry, isStoreBuild)` (`CatalogueModels.cs:185–199`). Any candidate that matches capability requirements but has `!entry.IsStoreAllowed` on a Store build is recorded as a filtered reason so that if **no** Store-allowed model matches, the host returns `refused` (`reason: "licence_disallowed_in_store"`).
   - Filter out entries whose required engine/flavour is missing (`!Available`, `!ImageVideoEnginePresent()`, `!MusicWorker`, or Smart App Control blocked).
3. **Hard Capability & Kid-Safe Filtering:**
   - Match `Kind` (or task-derived kind).
   - **Kid-safe gate (`effective_kid_safe == true`):**
     - Applies uniformly to **chat** (`kind: "chat"`), **image** (`kind: "image"` / `task: "image-generation"`), **TTS / speech** (`kind: "voice"` / `task: "speech"`), and **vision** (`"vision-qa"` / `needs: ["vision"]`) jobs.
     - Candidate models (Resident, Installed, Catalogue, and any External/Peer models if otherwise permitted) MUST satisfy **`kid_safe == true`** (either via signed catalogue `features.kid_safe == true` or via a local admin/parent PIN-approved allow-list entry in Household settings) AND must not match uncensored/abliterated/adult blocklist rules (`docs/specs/host-household.md` §5.2).
     - **Strict zero-fallback rule:** If no installed, resident, or allow-listed model has `kid_safe == true` (for chat, image, TTS, or vision), Host MUST return `state: "refused"` with `reason: "no-kid-safe-model"` and **`alternative_installed: null`**. Host MUST NEVER fall back to an untagged (`kid_safe` absent/`null`), `kid_safe: false`, or currently resident non-kid-safe model.
     - **Parental / household lock tie-in:** Default catalogue curation is a strict allow-list (`kid_safe` defaults to `false`). Only an authenticated PC owner / Admin behind the local Parent/Household PIN (when configured, over the local admin control pipe `\\.\pipe\PortalAIHost.Control.<UserSID>`, never over HTTP) can designate local/external `kid_safe` overrides or edit Household `Child` `AllowedModels`. If a `Child` profile also disables image generation (`ChildSafetyPolicy.AllowImageGen == false`), image requests are blocked upstream with `403 household_policy_blocked` (`image_gen_blocked`); when image generation is enabled (or requested by a `require_kid_safe: true` caller), `kid_safe == true` remains mandatory on the selected image model.
   - If `min_context > 0`: require `entry.ContextMax >= min_context` (or for external/user-added GGUF models, read metadata context from `GgufReader` / `ActiveModel.ContextTokens`).
   - For each capability in `needs`:
     - `"vision"` → `entry.IsVision` (`Features.Vision && Files.Any(f => f.Role == FileRoles.Mmproj)`), or for vision helper tasks (`/host/vision/caption`, `/host/vision/ocr`), the corresponding vision model slot.
     - `"tools"` → `entry.Features.Tools`.
     - `"json_schema"` → `entry.Features.JsonSchema`.
     - `"reasoning"` → `entry.Features.Reasoning`.
     - `"kid_safe"` → enforces `effective_kid_safe == true` per the Kid-safe gate above.
   - Check hardware fit via `PlacementPlanner.Plan` (including `min_context` KV-cache sizing!) against the pool's GPU and RAM budgets (Section 3). Models that cannot fit even on an empty pool (`!planWithEviction.Fits`) are disqualified (`insufficient_memory`).
4. **Tiered Scoring (`best` | `balanced` | `fast`) + Locality Bonus:**
   - Partition surviving candidates into three availability buckets:
     1. **Resident** (already loaded in `ModelResidencyPool` with `State == Ready` and compatible context).
     2. **Installed** (complete on disk in `IModelStore`, or valid read-only external/watched model).
     3. **Catalogue (Not Installed)** (`entry.IsDownloadable` in signed `catalogue.json`).
   - **Rule:** If an **Installed** (or **Resident**) model satisfies all hard requirements (`kind`, `min_context`, `needs`, `Fits`) **and** meets the quality floor for the requested `quality` tier (`ASSUMPTION`: within `<= 15%` quality score of the best catalogue option for `balanced`, or `>=` threshold for `fast`, whereas `quality: "best"` always prefers the strictly highest-quality qualifying model — even if uninstalled, unless `max_wait_sec == 0`), select the best qualifying resident/installed model first to avoid unnecessary multi-GB downloads.
   - Ranking formula per tier:
     - `best`: `Quality` desc → `Resident` bonus → `Installed` bonus → `TokensPerSecond` desc → `Id` asc.
     - `balanced`: `(Quality * 0.65 + SpeedNorm * 0.35 + ResidencyBonus - EvictionCostPenalty + LocalFeedbackDelta)` desc → `Id` asc.
     - `fast`: `Resident` first → `EstimatedReadyEtaSec` asc (load time + queue wait) → `TokensPerSecond` desc → `Quality` desc → `Id` asc.
   - If `preferred_model_id` satisfies all hard constraints and fits the requested tier, give it tie-break priority.

### 2.3 Negotiation Response States & Schema

`POST /host/models/negotiate` returns `200 OK` (or `202 Accepted` for async `loading`/`queued`, or SSE stream when `Accept: text/event-stream` is sent) with `ModelNegotiateResponse`:

```json
{
  "negotiation_id": "neg_8f21c0a4",
  "state": "needs-download",
  "model": {
    "model_id": "qwen3-32b-q4km",
    "display_name": "Qwen3 32B",
    "kind": "chat",
    "context_tokens": 32768,
    "capabilities": ["tools", "json_schema", "reasoning"],
    "kid_safe": false,
    "estimated_tps": 28.4
  },
  "eta_sec": 0,
  "memory_impact": {
    "vram_bytes": 20401094656,
    "ram_bytes": 1073741824,
    "gpu_budget_percent_after": 62
  },
  "would_unload": [
    {
      "slot": "chat",
      "model_id": "qwen3-14b-q4km",
      "display_name": "Qwen3 14B",
      "vram_bytes": 11811160064,
      "ram_bytes": 0
    }
  ],
  "download": {
    "bytes_total": 20401094656,
    "size_display": "19.0 GB",
    "licence_spdx": "Apache-2.0",
    "licence_url": "https://www.apache.org/licenses/LICENSE-2.0",
    "commercial_ok": true,
    "click_through_required": false,
    "suggested_prompt": "This needs Qwen3 32B (19 GB, Apache-2.0). Download it?"
  },
  "alternative_installed": {
    "model_id": "qwen3-14b-q4km",
    "display_name": "Qwen3 14B",
    "context_tokens": 32768
  },
  "lease": null
}
```

#### Canonical Response States (`NegotiationStates`)

| `state` | When Returned | Payload Fields & Next Step |
|---|---|---|
| `ready` | Best matching model is already resident and warm (or finished loading within `max_wait_sec`). | `lease` is populated (`lease_id`, `expires_at`, `heartbeat_interval_sec`); `eta_sec: 0`; `would_unload: []`. Caller proceeds immediately to inference. |
| `loading` | Best matching model is **installed** and Host automatically started loading it (evicting `would_unload` if needed). | `negotiation_id`, `load_progress` (`0.0–1.0`), `eta_sec`, `would_unload`, and `lease` (pending activation). Stream emits `: portal {"event":"loading","progress":0.42}` or client polls `GET /host/models/negotiate/{id}`. |
| `queued` | Installed model cannot load immediately because active streams/leases hold memory (`ActiveRequests > 0` or `ActiveLeaseCount > 0`) or higher-priority work is ahead. | `negotiation_id`, `queue_position`, `eta_sec`. Emits `: portal {"event":"queued","position":1}`. |
| `needs-download` | Best matching model is not installed, `AutoDownloadModels == false` (default), passes disk budget + size cap + build licence filter, and has no click-through requirement. | `download` object populated (`bytes_total`, `size_display`, `licence_spdx`, `licence_url`, `commercial_ok`, `click_through_required: false`, `suggested_prompt`). Also includes `alternative_installed` if an installed model satisfies all hard constraints (never populated with a non-`kid_safe` model when `effective_kid_safe == true`). Host does **not** download until client sends explicit consent (Section 4). |
| `needs-consent` | Best matching model requires a **click-through / custom EULA** (`click_through_required: true`), regardless of whether `AutoDownloadModels` is ON or OFF. | `consent` object populated (`model_id`, `display_name`, `bytes_total`, `licence_spdx`, `licence_url`, `consent_summary`). Host NEVER auto-accepts click-through licences; user must accept explicitly before download begins. |
| `refused` | Request cannot be fulfilled under current policy, hardware, disk, or licence rules. | `refusal` object populated: `{ "reason": "<RefusalReason>", "message": "<plain-language>", "suggested_actions": [...] }`. |

#### Machine-Readable Refusal Reasons (`NegotiationRefusalReasons`)

| `reason` | Trigger Condition |
|---|---|
| `low_disk` | Downloading the required model would drop free space on the models drive below the disk budget (default **50 GB free** + `ModelDownloader` headroom). `suggested_actions` lists `unload_models` (if any) or `open_models_to_remove` — Host **never** deletes models automatically. |
| `licence_disallowed_in_store` | All capable models in the catalogue have `!entry.IsStoreAllowed` and Host is running as a Store build. |
| `exceeds_size_cap` | `AutoDownloadModels == true` and model size exceeds `HostSettings.MaxAutoDownloadBytes` (`ASSUMPTION`: when triggered in interactive chat, falls back to `needs-download` in-chat prompt rather than hard refusal so the user can still override manually, or returns `refused` for unattended batch). |
| `no_matching_model` | No model in store or catalogue meets `kind` + `min_context` + `needs`. |
| `no-kid-safe-model` | Caller requested a kid-safe session (`require_kid_safe: true`, `"kid_safe"` in `needs`, `KidsPortal`, or Household `Child` profile) and no installed or allow-listed model for the requested kind (`chat`, `image`, `voice`, `vision`) has `kid_safe == true`. Host refuses strictly and never falls back to an untagged/unverified model. |
| `insufficient_memory` | Model exceeds total GPU + RAM budget even if all unpinned, unleased models were evicted. |
| `pinned_conflict` | Model would fit, but user-pinned models (`ResidentModelEntry.Pinned == true`) hold required memory. Includes `pinned_models` list. |
| `active_lease_conflict` | `max_wait_sec == 0` (or deadline expired) while another app holds an active lease/stream on required memory. |
| `host_busy_gaming` | `GamingPause` is engaged and GPU loads are held. |
| `app_paused` | User paused this calling app in `PortalAIHost` (`AppControl.Paused == true`). |
| `remote_not_granted` | Paired remote device lacks `ModelControl` / negotiation grant or model is outside `AllowedModels`. |
| `offline_catalogue_unavailable` | No installed model matches and signed `catalogue.json` is unavailable/disabled. |
| `engine_missing` | Required runtime (`stable-diffusion.cpp`, `whisper-server`, `voice-server`, etc.) is not installed or blocked by Smart App Control (`engine_blocked_by_windows`). |

### 2.4 Full HTTP & Control Pipe Endpoints

#### HTTP Routes (`Portal.AiHost.Server` / `ApiPipeline` / `Routes`)

| Method & Path | Auth & Scope | Purpose |
|---|---|---|
| `POST /host/models/negotiate` | Bearer token / `PORTALAI1` signed device | Submit capability request. Supports JSON response or SSE progress stream (`Accept: text/event-stream`). |
| `GET /host/models/negotiate/{id}` | Same caller (`AppId` + `DeviceId` bound) | Poll negotiation progress (`loading`, `downloading`, `verifying`, `ready`, `failed`, `cancelled`). |
| `POST /host/models/negotiate/{id}/download` | Same caller (local app; remote only if policy allows — `ASSUMPTION`: remote downloads require host-side confirmation or `AllowRemoteDownloads` toggle, OFF by default) | Trigger download **for that exact `model_id`** after user clicked/typed Yes in chat. Body: `{ "model_id": "...", "user_consented": true, "licence_accepted": false }`. |
| `DELETE /host/models/negotiate/{id}` | Same caller | Cancel an in-flight negotiation or its associated download. |
| `POST /host/models/leases/{lease_id}/heartbeat` | Same caller | Renew lease `expires_at` by `lease_ttl_sec`. |
| `DELETE /host/models/leases/{lease_id}` | Same caller | Release lease immediately when task/turn completes so `IdleUnload` and LRU eviction can proceed. |
| `GET /host/models/leases` | Same caller (or all for admin) | Inspect caller's active leases and expiry times. |

#### Control Pipe Commands (`ControlTypes` in `ControlMessages.cs`)

Admin-only over `\\.\pipe\PortalAIHost.Control.<UserSID>` (never exposed on HTTP):

| Command | Payload / Return | Purpose |
|---|---|---|
| `negotiation.list` | `NegotiationSnapshot` | Lists active negotiations, queued/downloading tasks, and requesting app names for Home/Models/Tray UI. |
| `negotiation.cancel_download` | `CancelNegotiationDownloadCommand { NegotiationId }` | User cancels an app-requested download from the tray popup, toast, or Models page. |
| `leases.list` | `LeaseListing` | Lists all active model leases (`lease_id`, `app_name`, `model_id`, `slot`, `priority`, `expires_at`) for host UI inspection. |
| `leases.force_release` | `ForceReleaseLeaseCommand { LeaseId }` | Allows the PC owner to force-release a stuck app lease from Host UI. |
| Push `event.negotiation_progress` | `NegotiationProgressEvent` | Live pipe push to `PortalAIHost.App` (and Tray popup) for active app-triggered loads and downloads. |

---

## 3. Fairness with Wave D (`host-multi-model`) & Lease Lifecycle

Model negotiation builds directly on top of the `ModelResidencyPool` defined in `docs/specs/host-multi-model.md`. It does **not** create a parallel memory allocator or separate eviction system.

### 3.1 Priority Hierarchy (`Foreground App > Background Job`)

| Priority Rank | Caller Class | Rules |
|---|---|---|
| **1 (Highest)** | **PC Owner Direct Action** (`PortalAIHost.App` pipe: Activate, Load, Unload, Pin, Try It) | Always wins (`OwnerChangedAsync` / `TakeBackAsync`). Never blocked by background leases or remote devices. |
| **2** | **Interactive Foreground App** (`priority: "interactive"` + optional Windows foreground HWND check when local) | Can evict idle unpinned unleased models and **pre-empt** waiting `batch` negotiations or idle `batch`-loaded models (respecting active-request safety and cooldown). |
| **3** | **Interactive Background / Paired Remote App** (`priority: "interactive"` non-foreground or granted paired device) | Participates in round-robin fairness (`FairScheduler`); cannot evict an active foreground lease. |
| **4 (Lowest)** | **Background Batch Job** (`priority: "batch"`, e.g. overnight indexing, bulk O&M classification, scheduled summaries) | Yields to `interactive` requests; respects `FairScheduler.BatchGate` (battery, busy GPU, overnight window) and `GamingPause`; never evicts a model loaded by an active foreground app within cooldown. |

### 3.2 Memory Budget, Deterministic LRU, Pinning & Anti-Thrash Cooldown

1. **Unified Wave D Budget:** Every negotiated load plans via `PlacementPlanner.Plan` against `gpuBudgetBytes` (default **70% of `EffectiveVramBytes`**, range `25–90%`) and `ramLimitBytes` (`MemoryLimitBytes` / `KeepFreeBytes`), counting unified-memory pools once (`VramBytes` + `RamBytes` without double-counting).
2. **Deterministic LRU Eviction:** When a negotiated load exceeds free budget, `ModelResidencyPool` selects an eviction set $E$ sorted deterministically by:
   - `LastUsedAt` ascending → `LoadedSince` ascending → `Slot` ordinal ascending.
   - **Strictly non-evictable:**
     - `ActiveRequests > 0` (actively streaming/generating)
     - `ActiveLeaseCount > 0` (held by an active, non-expired client lease)
     - `Pinned == true` (user-pinned in Host UI)
     - `Slot` inside anti-thrash cooldown (unless overridden by strictly higher priority `Interactive > Batch` or PC Owner action)
3. **Anti-Thrash Cooldown (Generalizing `AutoLoadGap`):**
   - Keep `AutoLoadGap = TimeSpan.FromSeconds(60)` (renamed/generalized as `SwapCooldown = TimeSpan.FromSeconds(60)` per slot/model, configurable in tests via `TimeProvider`).
   - Once a model is loaded into a slot for App A, another app B at the **same or lower priority** cannot evict that model for `60 s` even after App A's lease ends — App B's negotiation either uses an already-resident compatible model, runs on a second slot if memory fits, queues until cooldown expires (`state: "queued"`), or fails fast if `max_wait_sec == 0`.
   - **Pre-emption exception:** An `Interactive` foreground app (Priority 2) **may** bypass cooldown on a model loaded by a `Batch` job (Priority 4) once `ActiveRequests == 0` and `ActiveLeaseCount == 0`, ensuring background jobs never stall interactive user work.
   - **No-fit protection:** Never evict any resident model unless a dry-run `PlacementPlanner.Plan` confirms the target model fits after evicting $E$.
4. **Dynamic Pool Slots (`ASSUMPTION` aligned with Wave D §3.1):**
   - Negotiation uses the multi-model residency pool slots (`chat`, `chat.2`, `embedding`, `voice`, transient `generation`, and up to `MaxResidentEngines = 6` dynamic task slots when memory allows), eliminating the old 2-slot-per-kind ceiling on high-VRAM / 96 GB unified-memory machines.

### 3.3 Leases, Heartbeats & Automatic Expiry

Clients hold a **Model Lease** while executing a multi-step task so `IdleUnload` (`EngineSupervisor.IdleLoopAsync`) and LRU eviction do not yank the model out mid-workflow:

1. **Acquisition:** Granted when negotiation reaches `ready` (or reserved upon `loading` completion). Increments `ResidentModelEntry.ActiveLeaseCount`.
2. **Protection:** While `ActiveLeaseCount > 0`:
   - `IdleUnloadPolicy` treats the slot as held (`IdleUnload` timer is suspended until `ActiveLeaseCount == 0`, at which point the normal `IdleUnloadSeconds` countdown restarts from `now`).
   - Deterministic LRU evictor skips the entry.
3. **Explicit Release (`DELETE /host/models/leases/{lease_id}`):**
   - Clients MUST release the lease as soon as the task/turn completes (handled automatically by `await using var lease` in `Portal.AiHost.Client`).
   - Immediately decrements `ActiveLeaseCount`, updates `LastUsedAt = now`, and notifies any `queued` negotiations waiting on memory (`SemaphoreSlim` / pool-release signal).
4. **Heartbeat & Expiry Safety:**
   - Default `lease_ttl_sec = 300` (5 minutes; max `1800` s).
   - `Portal.AiHost.Client`'s `ModelLease` runs a background heartbeat (`POST /host/models/leases/{id}/heartbeat`) every `TTL / 3` (e.g., every 100 s) while the `ModelLease` object is alive and not disposed.
   - A `TimeProvider`-backed lease reaper sweeps every `15 s` (matching `HostShell.NotificationLoopAsync`). If a client crashes, loses connection, or leaks a lease without calling `DisposeAsync`, the lease expires at `expires_at`, decrements `ActiveLeaseCount`, and restores normal `IdleUnload` and LRU eligibility.
   - **App revocation / pause safety:** If the user revokes an app's token or pauses the app (`AppControls.SetAsync(appId, paused: true)`), Host immediately expires all leases held by that `appId`.

---

## 4. Amendment 2 Loading & Download Rules (Active Specification)

> **Supersedes Amendment 1 default:** Amendment 1 proposed `AutoDownloadModels = true` by default. **Amendment 2 replaces that default:** automatic loading is ON for installed models, while downloading requires **in-chat user permission in the client app** unless the user explicitly enables `"Let apps download models automatically"` in Host Settings (**OFF by default**).

### 4.1 Default Behaviour: Auto-Load Installed, In-Chat Consent for Downloads

1. **Loading is automatic:** Whenever a negotiated model is already installed (`IModelStore` complete, external, or resident), Host loads it automatically (subject to Section 3 fairness and budget) without prompting the user.
2. **In-chat permission flow (when `AutoDownloadModels == false`, the default):**
   - **Step 1 (Negotiate):** Client app (e.g., `AI Portal`, `OandM`, `Meeting`) calls `POST /host/models/negotiate` for its task. Host selects the best missing catalogue model (passing licence & disk checks) and returns `state: "needs-download"` with `download: { bytes_total, size_display, licence_spdx, licence_url, commercial_ok, suggested_prompt }`.
   - **Step 2 (In-chat prompt):** Client app renders a clean, localized in-chat confirmation message with **Download** / **Cancel** (and optional **Use installed `<alt>` instead** when `alternative_installed != null`):
     > `"This needs Qwen3 32B (19 GB, Apache-2.0). Download it?"`
   - **Step 3 (Explicit consent command):** Only after the user clicks/answers **Yes** in chat does the client send:
     `POST /host/models/negotiate/{negotiation_id}/download`
     with payload `{ "model_id": "qwen3-32b-q4km", "user_consented": true }`.
   - **Step 4 (Server verification):** Host verifies:
     - `negotiation_id` exists, belongs to the same authenticated `app_id` (and `device_id`), and is not expired (`15 min` consent window).
     - `request.ModelId` **exact-matches** the `model_id` quoted in that negotiation (`ModelId == negotiated.ModelId`) — Host **never** downloads a different model or larger quant than what the user saw in chat.
     - `user_consented == true`.
     - Disk budget and licence checks still pass at download start time.
   - **Step 5 (Download → Load → Resume):** Host starts `ModelDownloader.DownloadAsync` (showing tray/toast progress), loads the verified model into the residency pool upon completion, transitions negotiation to `ready` with an active `ModelLease`, and notifies the client (via SSE / `GET /host/models/negotiate/{id}`) so the paused task continues automatically.

### 4.2 Settings > Models: `"Let apps download models automatically"` (OFF by Default)

Add to `HostSettings` (`src/Portal.AiHost.Contracts/ControlMessages.cs`):

- `AutoDownloadModels` (`bool`, **default `false`** — OFF by default).
- `MinFreeDiskBytes` (`long`, **default `50L * 1024 * 1024 * 1024`** = **50 GB** on the models drive).
- `MaxAutoDownloadBytes` (`long?`, **default `null`** = no extra cap beyond disk budget; optional user-configurable cap in Settings, e.g., `10 GB`, `25 GB`, `50 GB`, `Unlimited`).

When `AutoDownloadModels == true`:
- Eligible uninstalled models (passing disk budget, `MaxAutoDownloadBytes` if set, `CatalogueLicenceFilter.IsAllowedInBuild`, and `click_through_required == false`) start downloading automatically on `POST /host/models/negotiate`, returning `state: "loading"` / `"downloading"` with progress events and raising the toast + tray progress notification.
- Models with `click_through_required == true` **still** return `state: "needs-consent"` and never auto-download.

### 4.3 Disk Budget Enforcement & Never-Auto-Delete Rule

Grounded in `ModelDownloader.CheckDisk` (`src/Portal.AiHost.Models/Download/ModelDownloader.cs:242–249`) and `ModelCenter.FreeBytes` (`ModelCenter.cs:312–327`):

- **Required free space check (runs before any download starts and periodically during download):**
  ```text
  remainingBytes   = entry.TotalBytes - alreadyDownloadedPartBytes
  downloaderMargin = (long)(remainingBytes * 0.02) + 2 GiB   // existing ModelDownloader headroom
  requiredFree     = remainingBytes + downloaderMargin + settings.MinFreeDiskBytes   // default 50 GB
  ```
  If `driveFreeBytes < requiredFree`:
  - Refuse negotiation/download with `state: "refused"`, `reason: "low_disk"`, HTTP/details `{ free_bytes, needed_bytes, min_free_bytes: 53687091200, drive_name }`.
  - Plain-language suggested actions: unload resident models to free memory, or open `Portal AI Host > Models` so the **user** can remove unused models (`suggested_actions: ["open_models_to_remove"]`).
  - **Hard safety invariant:** Host **NEVER** deletes any installed model file or folder automatically to make room for a download.

### 4.4 Licence Rules (`Store` vs `Personal`, No Auto Click-Through)

1. **Build-flavour enforcement (`CatalogueLicenceFilter`):**
   - **Store build (`isStoreBuild == true`):** Only models with `entry.IsStoreAllowed` (`CommercialOk == true && !string.IsNullOrWhiteSpace(Licence.Spdx)`) may be recommended, auto-downloaded, or approved via negotiation. Otherwise refuse with `reason: "licence_disallowed_in_store"`.
   - **Personal build (`isStoreBuild == false`):** Non-commercial models (`CommercialOk == false`) may be offered with their true `licence_spdx` and `commercial_ok: false` displayed clearly in the in-chat prompt.
2. **Click-through / custom EULA guard (`click_through_required`):**
   - Add `ClickThroughRequired` (`bool`, default `false`) to `CatalogueLicence` (`CatalogueModels.cs:173–178`).
   - If `entry.Licence.ClickThroughRequired == true`:
     - Negotiation returns `state: "needs-consent"` (even when `AutoDownloadModels == true`).
     - Host **NEVER** auto-accepts a click-through licence. The user must explicitly review `licence_url` and accept in UI / explicit consent flow (`licence_accepted: true` on `POST .../download` or in Host UI) before download begins.
3. **Kid-safe strict allow-list (`Store` vs `Personal` & Parental PIN tie-in):**
   - **Store build (`isStoreBuild == true`):** A model offered in a kid-safe session MUST pass **both** `CatalogueLicenceFilter.IsAllowedInBuild` (`IsStoreAllowed == true`) **and** `kid_safe == true`. Non-commercial, missing-SPDX, or uncensored models are excluded.
   - **Personal build (`isStoreBuild == false`):** Non-commercial models may appear in adult sessions, **but** any kid-safe session (`require_kid_safe: true`, `KidsPortal`, or Household `Child` profile) still strictly requires `kid_safe == true` and excludes uncensored/abliterated/adult models.
   - **Parental/Household lock:** Default catalogue safety curation is a strict allow-list (`kid_safe` absent/`null` evaluates to `false`). Only an authenticated PC owner / Admin behind the Parent/Household PIN (via the local admin control pipe, never via HTTP) may approve `kid_safe` local overrides or modify a `Child` member's `AllowedModels`. If no matching model qualifies, return `refused` (`reason: "no-kid-safe-model"`).

### 4.5 Windows Toast, Tray Progress, Cancel & Resumable Downloads

Grounded in `NotificationCenter`, `NotificationEvents`, `TrayIcon.ShowBalloon` (`Program.cs:183`), and `TrayPopupWindow.xaml`:

1. **Toast notification:**
   - When an app triggers a download (either via in-chat consent or auto-download), Host raises a Windows toast/balloon via `NotificationCenter` (`NotificationKinds.Downloads`):
     - **Title:** `"Downloading model"` (localized)
     - **Body:** `"{AppName} asked for {ModelDisplayName}. Downloading {SizeDisplay}"` — e.g., `"AI Portal asked for Qwen3 32B. Downloading 19 GB"`.
     - Clicking the toast opens `PortalAIHost.App` directly to the **Models** page showing the download.
2. **Tray popup live progress & cancel:**
   - `TrayPopupWindow.xaml` adds a compact download tile (shown only while an app-requested download is active, matching the `HasActiveJob` pattern in `TrayPopupWindow.xaml:27–63`) displaying:
     - `"{AppName} · {ModelDisplayName}"`
     - Progress bar (`BytesDone / BytesTotal`) + `"7.4 GB of 19 GB · ~4m left"`
     - One-click **Cancel** button (`negotiation.cancel_download` / `downloads.cancel`), with tooltip `"Cancel download"`.
3. **Clean pause & resume after interruption:**
   - Reuses `ModelDownloader`'s existing `.part` + `.part.json` sidecar + incremental SHA-256 verification (`ModelDownloader.cs:90–94`).
   - If Windows sleeps, network drops, or Host restarts mid-download, partial bytes are preserved; retrying negotiation or clicking Resume continues from `BytesDone` without re-downloading completed parts.
   - Clicking **Cancel** pauses cleanly and discards unfinished `.part` files (`ModelDownloader.CancelAsync`), never touching any already-installed model.

---

## 5. `Portal.AiHost.Client` Library & Fleet Adoption

### 5.1 Shared Client Package Extensions (`src/Portal.AiHost.Client`)

Extend `AiHostClient` (`Portal.AiHost.Client`) in a new partial file `AiHostClient.Negotiation.cs` (AOT-safe, zero reflection, shipped with `Portal.AiHost.Contracts`):

```csharp
// 1. Negotiate by capability
var neg = await aiHost.NegotiateAsync(new ModelCapabilityRequest
{
    Task = "long-document-assembly",
    MinContext = 32_000,
    Needs = ["vision"],
    Quality = ModelQuality.Best,
    MaxWait = TimeSpan.FromSeconds(120),
    Priority = AiPriority.Interactive,
}, ct);

// 2. Handle state (ready / loading / queued / needs-download / needs-consent / refused)
if (neg.State == NegotiationStates.NeedsDownload && neg.Download is { } dl)
{
    if (!await AskUserInChatAsync(dl.SuggestedPrompt)) return; // "This needs Qwen3 32B (19 GB, Apache-2.0). Download it?"
    neg = await aiHost.ConfirmDownloadAndWaitAsync(neg.NegotiationId, dl.ModelId, progress, ct);
}

// 3. Hold lease for multi-turn work, auto-renewed by heartbeat, auto-released on dispose
await using var lease = await aiHost.AcquireNegotiatedLeaseAsync(neg, progress, ct);
var reply = await aiHost.ChatAsync(new ChatCompletionRequest { Model = lease.ModelId, Messages = messages }, ct);
```

Key client API surface:

- `NegotiateAsync(ModelCapabilityRequest request, CancellationToken ct)` → `Task<NegotiationResult>` (`ModelCapabilityRequest` exposes `RequireKidSafe` mapped to `require_kid_safe`)
- `ConfirmDownloadAndWaitAsync(string negotiationId, string modelId, IProgress<NegotiationProgress>? progress = null, CancellationToken ct = default)` → `Task<NegotiationResult>` (sends `user_consented: true` for exact `modelId`, streams progress until `ready`, `refused`, or cancelled)
- `AcquireNegotiatedLeaseAsync(NegotiationResult result, IProgress<NegotiationProgress>? progress = null, CancellationToken ct = default)` → `Task<ModelLease>` (waits if `loading`/`queued`, returns `ModelLease : IAsyncDisposable` with automatic `PeriodicTimer` heartbeat and guaranteed `DELETE /host/models/leases/{id}` on `DisposeAsync`)
- `NegotiateAndEnsureAsync(...)` convenience wrapper for callers providing a `Func<DownloadPrompt, Task<bool>> onDownloadConsent` callback (2–4 lines in any app!).
- **Fallback compatibility:** If Host is older (returns `404 not_found` on `POST /host/models/negotiate`), `AiHostClient` gracefully falls back to checking `GetCapabilitiesAsync()` / `GetModelsAsync()` and warns via `FallbackActivated` or returns a compatible best-effort result so older Hosts never break.

### 5.2 Fleet Adoption Matrix (Follow-Up Tasks After Host Merges)

| Fleet App | Current Integration (Verified) | Target Capability Request(s) | Priority & Lease Pattern |
|---|---|---|---|
| **AI Portal** (`AIPortal`) | Custom `HostConnection` + `HttpHostApi` (`AppServices.cs`); migrate/align with `NegotiateAndEnsureAsync` | `chat` (`tools`, `json_schema`), `vision-qa` (`vision`), `long-document-assembly` (`min_context: 32000`), `embedding` | `interactive`; per-chat-turn or document-reader session lease + in-chat download card (`"This needs <model> (<size>, <licence>). Download it?"`). |
| **OandM Portal** (`OandMPortal`) | Planned in `inbox.md` (`docs/SPEC.md` spec stage) | `long-document-assembly` (`min_context: 32000`, `quality: best`), `vision-qa` (`vision` for Qwen3-VL scans/drawings), `embedding` | `batch` for bulk 2,000-doc ingestion (yields to foreground apps), `interactive` for live query/drafting; task-scoped lease with heartbeat. |
| **Meeting Portal** (`MeetingPortal`) | Vendored `AiHostClient` in `MeetingPortal.Summaries/Hosting/AiHostGateway.cs` | `transcription`, `long-document-assembly` / `chat` (`json_schema`, `min_context: 16000` for transcripts), `embedding` | `interactive` on post-meeting summary, `batch` for backlog catch-up; per-meeting summary lease. |
| **Voice Portal** (`VoicePortal`) | `SharedTextModels` (`Portal.AiHost.Core` probe/store) | `transcription`, `speech` (`voice_cloning`), `chat` (`quality: fast` for live post-edit/translation) | `interactive` during live dictation/TTS; short lease released immediately on stop. |
| **Music Portal** (`MusicPortal`) | Planned `/host/music/jobs` & `/host/stems/jobs` (`Constants.cs:411–414`) | `music-generation`, `stems` (`stems_6`) | `interactive` during studio preview, `batch` for queue renders; job-scoped lease. |
| **Studio Portal** (`StudioPortal`) | Planned generation/upscale client | `image-generation`, `video-generation`, `upscale` | `interactive` for preview, `batch` for batch render; job-scoped lease. |
| **PDF Portal Takeoff / Plans / Editor** (`FilesPortal`) | Planned vision/OCR/schedule extraction | `vision-qa` / `symbol-detection` (`vision`), `ocr`, `embedding` | `interactive` on active sheet, `batch` on whole-drawing-set scan; scan-scoped lease. |
| **Life Portal / Estimate Portal** | Planned Host consumers | `chat` (`json_schema`), `ocr`, `embedding` (with `host-local-rag`) | `interactive` / `batch`; operation-scoped lease. |
| **KidsPortal** (`KidsPortal`) | Planned Host consumer (`KidsPortal/docs/SPEC.md` §2.4) | `chat` (`require_kid_safe: true`, `max_tokens` bounded), `speech` (`require_kid_safe: true`), and `image-generation` (`require_kid_safe: true` when enabled; note v1 cuts AI image generation while Host enforces the contract for both chat and image jobs) | `interactive` (Tier 2 Child Interactive); strict `no-kid-safe-model` refusal triggers bundled offline fallback with zero fallback to untagged models. |

---

## 6. Feedback & Learning (Local-Only)

Aligned with the fleet-wide feedback standard (`docs/specs/home.md` §9, `docs/specs/host-local-rag.md` §7, `docs/specs/host-multi-model.md` §7):

1. **Local Negotiation & Selection Feedback (`NegotiationFeedbackStore`):**
   - Stored strictly locally inside `<DataRoot>\negotiation-feedback.json` (or SQLite table in Host data root); **zero** prompt text, file paths, or app content ever recorded.
   - Captures:
     - **Implicit signals:** User cancels a negotiated download mid-way, overrides the negotiated model in the client app, or falls back to `alternative_installed` after slow generation.
     - **Observed performance:** Actual cold-load time vs predicted `eta_sec` (updates per-model EWMA load speed so future ETAs and `fast` rankings are accurate on this hardware), observed tokens/sec vs `MinTokensPerSecond`, and OOM/context-cut fallbacks.
     - **Explicit per-decision rating (optional in client / Host):** Thumbs up / thumbs down (`"too_slow"`, `"wrong_capabilities"`, `"too_big"`, `"good_match"`).
2. **Bounded Self-Improvement Loop:**
   - Repeated negative feedback or cancellations for `(task, model_id)` apply a bounded local ranking penalty $\Delta \in [-0.20, +0.10]$ during candidate scoring in §2.2, and can be reset anytime.
3. **Settings > Feedback & learning & Global "Send feedback":**
   - Users can view recent selection/learning entries and click **`Clear all learning data`** in `Settings > Feedback & learning`.
   - Global **"Send feedback"** (`Idea` / `Problem` / `Praise`, app-window-only `PrintWindow` screenshot, full preview before sending via existing opt-out Sentry feedback channel) never attaches app names, queries, or paths unless the user explicitly ticks **`Include this example`**.

---

## 7. UI, Accessibility & 20-Locale Localization

All UI additions follow the **labels + tooltips only** rule (short 1–4 word labels; explanations live strictly in `ToolTipService.ToolTip`, `AutomationProperties.HelpText`, and `ctl:InfoTip`).

### 7.1 Surfaces in `PortalAIHost.App`

1. **`Settings > Models` (`src/PortalAIHost.App/Pages/Settings/ModelsSettings.xaml`):**
   - New **"App model requests"** card (or inside `FineTune` + primary toggle card):
     - **`ToggleSwitch`** (`x:Name="Anchor_autodownload"`): **"Let apps download models automatically"** — **OFF by default** (`IsOn="{x:Bind ViewModel.AutoDownloadModels, Mode=TwoWay}"`). Tooltip (`ctl:InfoTip`): explains that when OFF, apps ask in chat before downloading any model; when ON, eligible models download automatically within your disk budget.
     - **`NumberBox` / `ComboBox`** (`x:Name="Anchor_diskbudget"`): **"Keep at least free (GB)"** — default **`50`** GB (min `10` GB, max `500` GB). Tooltip explains downloads pause/refuse if free space on the models drive would drop below this reserve.
     - **`ComboBox`** (`x:Name="Anchor_autodownloadcap"`): **"Max automatic download size"** — choices: `No limit`, `10 GB`, `25 GB`, `50 GB` (enabled when `AutoDownloadModels` is ON).
   - Register `"autodownload"`, `"diskbudget"`, and `"autodownloadcap"` in `SettingsSearchIndex.cs` (`SettingsSections.Models`) and verify in `SettingsPagesResourceTests`.
2. **`TrayPopupWindow.xaml` & `ModelsPage.xaml` & `HomePage.xaml`:**
   - `TrayPopupWindow.xaml`: active app-requested download tile (`"{AppName} asked for {Model}"`, `ProgressBar`, bytes/ETA line, one-click **Cancel** button).
   - `ModelsPage.xaml` / `HomePage.xaml`: show active lease chip (`"Held by AI Portal · 4m left"`) on resident models with a **Release** / **Unload** override button (tooltip warns it ends the app's active hold).

### 7.2 Localization (20 Locales, `.resw` Middle-Block Rule) & Accessibility

- Add every new UI string to `src/PortalAIHost.App/Strings/<locale>/Resources.resw` for **all 20 shipped locales**:
  `ar-SA`, `de-DE`, `en-US`, `es-ES`, `fr-FR`, `hi-IN`, `id-ID`, `it-IT`, `ja-JP`, `ko-KR`, `nl-NL`, `pl-PL`, `pt-BR`, `ru-RU`, `sv-SE`, `th-TH`, `tr-TR`, `vi-VN`, `zh-Hans`, `zh-Hant`.
- **`.resw` middle-block rule:** Insert new `<data>` entries inside the existing `<data>` block (before `</root>`, preserving UTF-8 BOM, valid XML, and identical key sets/placeholders across all 20 files).
- **Planned `.resw` keys:**
  - `SettingsAutoDownloadHeader`, `SettingsAutoDownload.Header`, `SettingsAutoDownloadHelp`, `SettingsAutoDownload.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name`
  - `SettingsDiskBudget.Header`, `SettingsDiskBudgetHelp`, `SettingsMaxAutoDownload.Header`, `SettingsMaxAutoDownloadHelp`
  - `Vm_NotifyAppDownloadTitle`, `Vm_NotifyAppDownloadBody` (`"{0} asked for {1}. Downloading {2}"`), `TrayDownloadCancelBtn.ToolTipService.ToolTip`, `TrayDownloadCancelLabel.Text`
  - `ModelsLeaseChip` (`"Held by {0}"`), `ModelsLeaseReleaseBtn.Content`, `ModelsLeaseReleaseTip`
- **Accessibility:**
  - Every control has localized `AutomationProperties.Name` and `HelpText`; decorative `FontIcon`s set `AutomationProperties.AccessibilityView="Raw"`.
  - Toast/tray download start, completion, cancellation, and refusal states announce via `AutomationProperties.LiveSetting="Polite"` in `TrayPopupWindow` / `ModelsPage`.
  - Full keyboard tab order, High Contrast borders, `>= 4.5:1` contrast, and `ar-SA` RTL layout mirroring.

---

## 8. Automated Test Plan

Implementation PRs must add automated xUnit tests across `Portal.AiHost.Contracts.Tests`, `Portal.AiHost.Core.Tests`, `Portal.AiHost.Server.Tests`, `Portal.AiHost.Client.Tests`, and `PortalAIHost.App.Tests`:

1. **Capability Matching (`ModelNegotiatorTests`):**
   - `task: "long-document-assembly"`, `min_context: 32000`, `needs: ["vision"]` selects a vision-capable model with `ContextMax >= 32000` and rejects text-only or short-context models.
   - `quality: "best"` vs `"balanced"` vs `"fast"` selects the expected ranking across installed and resident candidates; `preferred_model_id` breaks ties when qualified.
   - Paired remote device with `AllowedModels` subset can negotiate only allowed models; ungranted remote device receives `refused` (`remote_not_granted`).
   - Local app auto-loads an installed matching model (closing the `AutoLoadNamedModelAsync` local-app gap).
2. **Lease Lifecycle & Expiry (`ModelLeaseTests`):**
   - Granted lease blocks `IdleUnloadPolicy` and deterministic LRU eviction while active.
   - Explicit `DELETE /host/models/leases/{id}` immediately restores `IdleUnload` eligibility and wakes waiting `queued` callers.
   - Using `FakeTimeProvider`, verify heartbeat (`POST .../heartbeat`) extends `expires_at`, and missing heartbeats past `expires_at` trigger automatic lease expiry + decrement `ActiveLeaseCount`.
   - Pausing or revoking an app immediately expires all its active leases.
3. **Amendment 2: No-Download-Without-Consent & OFF-by-Default (`NegotiationConsentTests`):**
   - Fresh `HostSettings` has `AutoDownloadModels == false`.
   - Uninstalled best match returns `state: "needs-download"` with exact `bytes_total`, `licence_spdx`, `suggested_prompt`, and **zero** calls to `ModelDownloader.DownloadAsync`.
   - Calling `POST .../download` with `user_consented: false`, wrong `model_id`, or another app's `negotiation_id` is rejected (`400`/`403`) with zero download started.
   - Calling `POST .../download` with matching `negotiation_id`, exact `model_id`, and `user_consented: true` starts `ModelDownloader`, auto-loads upon completion, and transitions negotiation to `ready`.
   - Toggling `AutoDownloadModels = true` triggers automatic download for eligible models, while still respecting `MaxAutoDownloadBytes`.
4. **Foreground Pre-empting Background Job & Anti-Thrash (`NegotiationFairnessTests`):**
   - Background `batch` job holds an unleased idle model inside the 60 s cooldown; foreground `interactive` negotiation pre-empts and evicts the `batch` model when memory is full.
   - Same-priority or lower-priority `batch` negotiation cannot evict an `interactive` model inside the `60 s` cooldown (`queued` until cooldown clears, or `active_lease_conflict` when `max_wait_sec == 0`).
   - Active streaming request (`ActiveRequests > 0`) and user-pinned models (`Pinned == true`) are never evicted (`pinned_conflict` / `queued`).
5. **Disk Budget & Low-Disk Refusal (`NegotiationDiskBudgetTests`):**
   - With `MinFreeDiskBytes = 50 GB`, a 19 GB download when the drive has 65 GB free (`65 - 19 - headroom < 50 GB`) returns `state: "refused"`, `reason: "low_disk"`, suggests unloading/user-removing models, and asserts `IModelStore.RemoveAsync` is called **0 times**.
6. **Licence Rules & Click-Through Block (`NegotiationLicenceTests`):**
   - Store build (`isStoreBuild: true`) excludes `!IsStoreAllowed` models and returns `refused` (`licence_disallowed_in_store`) when no Store-permitted model matches.
   - Model with `ClickThroughRequired == true` returns `state: "needs-consent"` even when `AutoDownloadModels == true` and never starts downloading until `licence_accepted: true`.
7. **Toast, Tray Progress, Cancel & Resume (`NegotiationDownloadUiTests`):**
   - App-initiated download emits `ToastRequest` with `"AI Portal asked for Qwen3 32B. Downloading 19 GB"`, updates `TrayPopupViewModel`, preserves `.part` + `.part.json` on interruption/resume, and cleans up partial files on user cancel.
8. **Client Library, AOT Serialization & 20-Locale Parity:**
   - `AiHostJsonContext` round-trips all negotiation/lease DTOs cleanly (including `require_kid_safe` and `kid_safe`).
   - `AiHostClient.NegotiateAsync` + `ConfirmDownloadAndWaitAsync` + `AcquireNegotiatedLeaseAsync` tested end-to-end against `TestServer` / `FakeEngineSupervisor`, including lease disposal on cancellation.
   - `SettingsPagesResourceTests` and `LocalizationTests` pass for all 20 `.resw` files (UTF-8 BOM, valid XML, key/placeholder parity).
9. **Kid-Safe Filtering & Strict Refusal (`NegotiationKidSafeTests`):**
   - **Chat job (`kind: "chat"`):** With `require_kid_safe: true` (or `needs: ["kid_safe"]`), selects only models where `kid_safe == true`. When only untagged (`kid_safe` omitted/`null`) or `kid_safe == false` models are installed or already resident in Slot 1, Host returns `state: "refused"`, `reason: "no-kid-safe-model"`, and `alternative_installed == null` (never falling back to an untagged/unverified model).
   - **Image job (`kind: "image"` / `task: "image-generation"`):** With `require_kid_safe: true`, selects only image models where `kid_safe == true`; when installed/allow-listed image models have `kid_safe` absent or `false`, Host returns `state: "refused"` (`reason: "no-kid-safe-model"`) with zero fallback.
   - **TTS & Vision jobs (`speech`, `vision-qa`):** Under `require_kid_safe: true`, enforces `kid_safe == true` and refuses with `no-kid-safe-model` when missing.
   - **Household `Child` profile & parental lock tie-in:** Requests from `KidsPortal` or a Household `Child` device force `kid_safe == true` even if `require_kid_safe: false` is sent; unprivileged HTTP callers cannot register `kid_safe` local overrides (only the local admin control pipe with Parent/Household PIN when configured).
   - **Store vs Personal:** Store builds require `IsStoreAllowed && kid_safe == true`; Personal builds still reject non-`kid_safe` models (`no-kid-safe-model`) when `effective_kid_safe == true`.

---

## 9. Open Assumptions to Ratify Before Coding

1. **Remote device downloads (`ASSUMPTION`, §2.4):** Confirm whether paired remote devices with `ModelControl` can trigger in-chat model downloads on the home PC or whether remote callers are restricted to already-installed models by default (with an opt-in Host toggle).
2. **In-process quality floor for installed-vs-catalogue (`ASSUMPTION`, §2.2):** Confirm the `<= 15%` quality tolerance when an installed model already meets `min_context` and `needs` under `quality: "balanced"` to avoid surprising users with large download prompts when a solid model is already on disk.
3. **Consent token binding (`ASSUMPTION`, §4.1):** Confirm binding consent strictly to `(negotiation_id, model_id, app_id)` with a 15-minute expiry window.
