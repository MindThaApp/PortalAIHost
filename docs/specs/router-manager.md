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

## 4. Memory & Concurrency Safety Rules (Binding)
1. **Pre-load free-memory check**: before every model load, verify free memory >= `modelFootprint + headroom` (configurable headroom; default **16 GB** on unified memory / UMA systems).
2. **Targeted eviction only**: unload extra non-default models first to reclaim headroom; **never** run "unload all" to fix one model load failure.
3. **Exclusive on-demand lease**: at most one on-demand model lease at a time; on lease release/expiry, reload and health-verify the `default` model.
4. **Request size cap**: cap incoming prompt/context size because `llama.cpp` parallel slots share one KV cache; reject oversized requests with a clear `413`/`400` message rather than OOMing.
5. **Short rules**: cap injected user rules length (default <= 2,000 chars) and warn in the editor when approaching the cap.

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
