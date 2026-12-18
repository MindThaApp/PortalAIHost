# LLM Router Manager — Specification & Phased Plan

**Target:** Portal AI Host (`Portal.AiHost.Server`, `Portal.AiHost.Contracts`, `PortalAIHost.App`) and AI Portal (`AIPortal.Core`, `AIPortal`)

## 1. Architecture & Ownership
- **Portal AI Host** owns routing, on-demand model leases, memory headroom enforcement, and rules injection because it directly observes hardware (GPU/UMA free memory, loaded llama.cpp/vision/external backends, and in-flight requests).
- **AI Portal** provides a Settings > Router Manager page (rules editor, model role list, live status) communicating with the Host over existing control/dashboard contracts. When no Host is paired, AI Portal's built-in local engine (Ledger 263) reuses the same pure-core router library.

## 2. Reuse Inventory (No Parallel Stack)
- `Server/FallbackRouter.cs` (`IInferenceBackend`): extend/wrap as the single OpenAI-compatible `/v1/chat/completions` routing entry point across all backends.
- `Contracts` (`ControlMessages`, `HardwareDtos`, `DashboardMessages`): extend with router status DTOs (loaded models, active lease, free memory, in-flight count, rules version) and rules/role update messages.
- `Remote/Peers/PeerHostRouter.cs`: remote peer backend dispatch when a routed model lives on a paired peer Host.
- **External-server support (Ledger 97)**: LM Studio / LocalAI / Ollama external backends plug in as `IInferenceBackend` targets with per-model default params.
- `Engine/Vision/VisionModelRegistry.cs`: identifies vision-capable models when a request carries image inputs.

## 3. Core Features
1. **Single OpenAI-Compatible Endpoint**: accepts `model: "auto"` or an explicit model ID across local llama.cpp, vision, external servers, and paired peers.
2. **Model Roles**:
   - `default`: kept loaded for everyday prompts; automatically reloaded and verified after an on-demand lease expires.
   - `resident`: lightweight helper models (e.g. fast classifier) kept resident when memory headroom allows.
   - `on-demand`: large/specialist models loaded under a single exclusive lease with idle timeout and max-duration timeout.
3. **"Auto" Routing**:
   - Requests with **tools**, **images** (`VisionModelRegistry`), or **long prompts** (above configurable token/char threshold) route directly to the designated big/vision model.
   - Otherwise, a fast **regex guard** + optional **small classifier** (with few-shot examples) selects fast vs reasoning/big model.
   - Selected route and reason are returned in response headers (`X-Portal-Route`, `X-Portal-Route-Reason`).
4. **User Rules Injection**:
   - Short user-editable rules file injected as the first `system` message (hot-reloaded on file change, exposed via `X-Portal-Rules-Version` header).
   - Enforces a strict max character/token cap so injected rules never bloat KV cache.
5. **Per-Model Default Params & Live Status**:
   - Per-model defaults (temperature, top_p, max_tokens, context cap) applied when omitted by the caller.
   - Live status endpoint/DTO reports: loaded models + roles, active on-demand lease (model, holder, idle/max remaining), free memory, and in-flight request count.

## 4. Memory, Lease & Concurrency Safety Rules (Binding — Spec v2)
1. **Single Load/Unload Lock**: **ONE** exclusive lock serialises every model load and unload across all backends so concurrent requests never race on memory or eviction.
2. **Footprint & Platform-Defined Free Memory**:
   - **Footprint = weights + KV cache** (never weights alone).
   - **"Free memory"** is defined per platform: on Windows UMA use the **DXGI memory budget**, and count **NPU-locked memory** as used.
3. **Swap-the-Default Decision Order**:
   - Decision order for an on-demand load: **(1) load alongside** (if `freeMemory >= footprint + headroom`) → **(2) swap the default** (if unloading non-core + default frees enough) → **(3) reject with `409 Conflict`** including exact byte numbers (`required`, `free`, `headroom`).
   - Swap sequence: persist lease to disk **first** (crash-safe expiry) → return `503 Service Unavailable` with `Retry-After` to incoming requests while swapping → pause the default-model keeper **only** during a real swap → drain in-flight requests with a bounded timeout → unload by explicit model ID (never "unload all") → load target.
   - On lease release or expiry: unload on-demand model by ID → reload `default` → run a **1-token verification** (retry once on failure) → resume default-model keeper.
4. **No Silent JIT Loads**: requesting an unloaded `on-demand` model ID directly returns `409 Conflict` (must acquire a lease explicitly; disable LM Studio silent JIT loading).
5. **Runtime Memory Guard**: continuously monitor free memory; **warn at 16 GB** free and **automatically unload non-core models at 8 GB** free.
6. **Classifier Fail-Safe**: small classifier runs with a **5 s timeout** and **fails safe to the big model** on timeout or error.
7. **Rules Injection Cap & Exclusions**:
   - Measured on the **injected text**: **warn at 1,200 chars**, **hard cap at 2,000 chars**.
   - **Skip** rules injection for `/v1/embeddings` and internal classifier calls.
   - Missing rules file = clean **pass-through** (`X-Portal-Rules-Version: none`).
8. **Request Size Cap & Per-Model Reasoning Defaults**:
   - Cap incoming prompt/context size because `llama.cpp` parallel slots share one KV cache; reject oversized requests with `413`/`400`.
   - Per-model defaults include **reasoning/thinking** effort/budget alongside temperature, `top_p`, and `max_tokens`.

## 5. Store-Safe vs Personal-Build Split
- **Store-safe**: pure-core route classifier, rules injection, lease/memory policy, AI Portal Settings UI talking to a paired Host or in-app local engine, external-server routing (opt-in localhost/LAN).
- **Personal-build only**: launching unmanaged local binaries, host-to-host LAN peer auto-discovery/broadcast, and elevated GPU memory telemetry probes.

## 6. AI Portal Settings Page State Model (Controls Rule)
One explicit, unit-tested state model (`RouterManagerPageStateModel`):
- `NoHost`: status `"No Portal AI Host paired — using local router defaults"`; primary action `"Pair a Host…"`; Host-only lease controls hidden/disabled with tooltip.
- `HostOffline`: status `"Portal AI Host is offline"`; primary action `"Start or reconnect Host"`; live swap/rules-push controls disabled with tooltip.
- `HostBusySwapping`: status `"Host is swapping models…"`; primary action disabled; role/swap buttons disabled with tooltip.
- `Ready`: status `"Router ready (<defaultModel>, <freeMem> free)"`; rules editor, role selector, and live status active.

## 7. Phased Implementation Steps (Smallest First)
1. **Step 1 — Pure Core (`fleet/portalaihost-router-manager-step1`)**: `RouteClassifier` (tools/images/long-prompt + regex guard), `LeaseAndMemoryPolicy` (exclusive lease, idle/max timeout, 16 GB UMA headroom, targeted eviction, request size cap), `RulesInjector` (cap + version hash), and comprehensive unit tests.
2. **Step 2 — Host Integration (`fleet/portalaihost-router-manager-host`)**: wire `RouteClassifier`, `LeaseAndMemoryPolicy`, and `RulesInjector` into `Server/FallbackRouter.cs`, `PeerHostRouter.cs`, and `Contracts` DTOs (`X-Portal-Route`, `X-Portal-Rules-Version`).
3. **Step 3 — AI Portal Settings UI (`fleet/aiportal-router-manager-ui`)**: `RouterManagerPageStateModel` + unit tests + Settings > Router Manager page (rules editor, model roles, live status) localised across all locales.
