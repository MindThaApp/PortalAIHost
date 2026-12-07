# Portal AI Host — Prompt Caching & Inference Performance Specification (`prompt-cache`)

- **Status:** Draft (Spec-First — pending coordinator review before implementation waves `fleet/host-prompt-cache-*`)
- **Spec Branch:** `fleet/host-spec-prompt-cache`
- **Target Repo:** `PortalAIHost` (`docs/specs/prompt-cache.md`)
- **Related Specs:**
  - `docs/api-v1.md` and `docs/performance-and-tuning.md`
  - `docs/specs/gpu-vendors.md` (`fleet/host-spec-gpu-vendors`)
  - `docs/specs/model-negotiation.md` (`fleet/host-spec-model-negotiation`)
  - `docs/specs/host-dashboard.md` (`fleet/host-spec-dashboard`)
  - `docs/specs/host-multi-model.md` (`fleet/host-spec-multi-model`)
  - `docs/specs/host-local-rag.md` (`fleet/host-spec-local-rag`)
  - `Portal Apps/docs/specs/ai-permissions.md` (`Portal.Permissions`)
- **Conventions & Guardrails:**
  - Every unverified runtime flag detail, hardware driver limit, latency/speedup range, or product default is explicitly marked **`ASSUMPTION`**.
  - **Signed Catalogue Rule:** Never modify `catalogue/catalogue.json*` or `catalogue/catalogue-gen.json*`. Any new model/draft/KV metadata fields are proposed separately or derived from GGUF headers/runtime measurements.
  - **Benchmark Honesty Rule:** Real measured numbers belong exclusively in future `docs/benchmarks/*.md` files once implemented; this spec records only test protocols and expected `ASSUMPTION` ranges.
  - **Zero Content Logging:** Host logs and telemetry record only token counts, cache hit ratios, timings, slot IDs, and hashes — never prompt text, replies, or user file paths.

---

## 1. Grounding in Current `PortalAIHost` & `llama-server` (`b12600`)

Every existing symbol, flag, and path below is verified against `PortalAIHost` `origin/main` and the pinned `llama.cpp` release **`b12600`** (`engine/engine.lock.json`):

| Area | Current State (`origin/main` + `llama-server b12600`) | Gap Addressed by This Spec |
|---|---|---|
| **Engine CLI (`LlamaServerArgs.Build`, `src/Portal.AiHost.Engine/LlamaServerAdapter.cs`)** | Passes `--host`, `--port`, `--api-key`, `--no-webui`, `-m`, `--ctx-size`, `--parallel`, `--n-gpu-layers`, `--threads`, `--n-cpu-moe`, `--override-tensor`, `--cache-type-k`, `--cache-type-v`, `--embeddings`, `--jinja`. | `llama-server b12600` enables `--cache-prompt`, `--slots`, `--cache-idle-slots`, `-cram 8192`, `--cont-batching`, `-fa auto`, and `-sps 0.10` by default, **but** `--slot-save-path` is disabled and `--cache-reuse` defaults to `0`. |
| **Engine Proxy (`EngineSupervisor.cs:65`)** | `AllowedForwardPaths` allows only `/v1/chat/completions`, `/v1/embeddings`, `/tokenize`, `/apply-template`, `/v1/speech`. | Host cannot call `/slots` (`GET /slots`, `POST /slots/{id}?action=save\|restore\|erase`) or `/lora-adapters`; no NVMe KV persistence exists across restarts or unloads. |
| **KV Quantisation (`PlacementPlanner.cs:233-235`)** | Switches `KvType` from `f16` to `q8_0` only when `ctxTotal / slots > Q8KvAboveTokens` (`32_768`), passing `--cache-type-k` and `--cache-type-v`. | No per-model/per-workload KV policy (`q4_0`, `f8_e4m3`, asymmetric K/V), no explicit Flash Attention safety gate (`-fa`), and no prompt-cache RAM cap tuning (`-cram`). |
| **Scheduling (`FairScheduler.cs`)** | Fair queue per `kind` (`Interactive` before `Batch`; `Batch` cannot take the last free slot when `slots >= 2`). | No prefix-affinity slot routing (`id_slot`), and a `Batch` request can overwrite an idle `Interactive` chat slot's KV cache on single-slot or busy models. |
| **Usage & Visibility (`OpenAiDtos.cs`, `AiHostRuntime.cs`)** | `Usage` contains only `prompt_tokens`, `completion_tokens`, `total_tokens`; `HostUsage` reports RAM/VRAM/CPU/last tok/s. | No `cached_tokens`, `cache_hit_ratio`, or `time_to_first_token_ms` in `/v1/chat/completions`, Host Dashboard, or AI Portal message info pills. |
| **Data Root (`HostPaths.cs`)** | Resolves `DataRoot` (`%LOCALAPPDATA%\Packages\<PFN>\LocalState` packaged, `%LOCALAPPDATA%\PortalAIHost\LocalState` unpackaged, `<Portable>\LocalState` portable, or `PORTALAIHOST_TEST_DATA_ROOT` with `.portal-ai-host-test-root`). | No `<DataDirectory>\prompt-cache\` directory, disk budget, LRU evictor, optional encryption, or deterministic wipe API. |

---

## 2. Core Prompt Caching Architecture (Items 1–6)

### 2.1 Persistent KV Cache (Disk-Backed Slot Save & Restore)

Reopening a long conversation in **AI Portal** or a large specification/O&M manual in **OandM / Spec Reader** after Host restarts, idle-unloads (`IdleUnloadPolicy`), or swaps models (`ModelResidencyPool`) must resume near-instantly without re-prefilling tens of thousands of tokens.

#### Verified `llama-server` (`b12600`) Slot & Cache Flags / Endpoints
- **Launch Flags (`LlamaServerArgs.Build`):**
  - `--slots` (explicitly ensure enabled so `/slots` endpoints are active).
  - `--slot-save-path <DataDirectory>\prompt-cache\slots\<engine_instance_key>` (strictly inside Host's own data root; created on demand).
  - `--cache-prompt` (keep enabled; `--cache-idle-slots` enabled with `--cache-ram <MiB>` sized from memory budget).
  - `-sps <similarity>` (`--slot-prompt-similarity`, default `0.10`; when Host routes explicitly via `id_slot`, `llama-server` respects the pinned slot assignment).
- **Loopback Child Endpoints (internal to `EngineSupervisor` — never exposed raw to external callers):**
  - `GET /slots` — returns current slots (`id`, `is_processing`, `n_ctx`, active task/token state). `ASSUMPTION`: exact `b12600` `/slots` JSON field names (`n_past` / `next_token` / `id_task`) will be verified in a unit/integration smoke against `engine\cpu\llama-server.exe` during Wave 1.
  - `POST /slots/{id_slot}?action=save` with body `{"filename": "<entry_id>.kvbin"}` — serializes slot KV state into `--slot-save-path`, returning `{ id_slot, filename, n_saved, n_written, timings: { save_ms } }`.
  - `POST /slots/{id_slot}?action=restore` with body `{"filename": "<entry_id>.kvbin"}` — restores KV state into `id_slot`, returning `{ id_slot, filename, n_restored, n_read, timings: { restore_ms } }`.
  - `POST /slots/{id_slot}?action=erase` — clears a volatile slot's KV cache in memory without deleting any disk entry.

#### Composite Cache Key & Automatic Invalidation
Every saved KV entry is keyed by a deterministic **SHA-256** digest (`CacheEntryKey`) over canonical metadata:

```text
CacheEntryKey = SHA256(
  model_id               |  // catalogue or external model ID
  model_file_fingerprint |  // GGUF SHA-256 (or file size + mtime + header hash for user-added)
  quant                  |  // e.g. Q4_K_M, Q8_0
  kv_type_k              |  // e.g. f16, q8_0, q4_0
  kv_type_v              |  // e.g. f16, q8_0, q4_0
  context_per_slot       |  // placement.ContextTokens / placement.ParallelSlots
  backend_arch_tag       |  // vulkan | hip | cuda | cpu (guards backend-specific KV layout)
  engine_version_tag     |  // llama.cpp build tag e.g. b12600 (guards binary KV format changes)
  chat_template_hash     |  // SHA-256 of resolved Jinja template (GGUF tokenizer.chat_template or override)
  tokenizer_hash         |  // SHA-256 of GGUF vocab/merges metadata header
  system_prefix_hash     |  // SHA-256 of canonical UTF-8 system prompt + sorted tool schemas + pinned blocks
  scope_id                  // app_id + ("conv:<id>" | "doc:<doc_hash>" | "pin:<pin_id>")
)
```

- **Automatic Invalidation Rules:**
  - Switching models, changing quantisation, changing KV cache type (`f16` -> `q8_0`), changing `--ctx-size` per slot, updating `llama-server` (`engine.lock.json` tag), or editing the chat template/tokenizer changes the composite key immediately -> deterministic cache miss with **zero corrupt KV restores**.
  - Stale entries belonging to the same `(app_id, conv_or_doc_id)` under an old `model_id`/`quant`/`template_hash` are marked superseded and purged asynchronously (or immediately when disk budget needs space).
  - **Canary Prefix Verification:** Store the first 64 bytes of tokenized prefix hash (`prefix_token_hashes`) alongside the `.kvbin` metadata so Host never restores an incompatible state even if an app reuses a conversation ID with edited earlier turns.

#### Per-Conversation & Per-Document Lifecycle
- Clients pass an optional request header `X-Portal-Cache-Scope` (e.g., `conv:chat_42` or `doc:om_manual_sha256`) or additive JSON field `cache_scope` / `prompt_cache_key` on `POST /v1/chat/completions`.
- **Save Triggers:**
  1. When a turn finishes and `prompt_tokens >= MinPersistTokens` (default `512` tokens `ASSUMPTION`) and cache mode is not `ephemeral` (Temporary Chat).
  2. Immediately before an idle slot is evicted by another conversation/batch job, before `IdleUnloadPolicy` unloads the engine, before `ModelResidencyPool` evicts the model, and during graceful `HostShell` shutdown (bounded `SaveOnShutdownBudgetMs = 3000 ms` `ASSUMPTION`).
- **Restore Triggers:**
  - When a request arrives for a cold/idle slot whose `scope_id` has a valid persisted `.kvbin` in `<DataDirectory>\prompt-cache\` (and longest matching prefix tokens exceed `MinRestoreTokens = 256` `ASSUMPTION`), Host restores the `.kvbin` into the chosen slot before forwarding `/v1/chat/completions`.

#### Strict Disk Budget, Layout & Deterministic LRU Eviction
All files reside **exclusively** inside `<DataDirectory>\prompt-cache\` (following `HostPaths.DataRoot` rules; test mode requires `.portal-ai-host-test-root`):

```text
<DataDirectory>\prompt-cache\
  cache-index.json        Atomic JSON manifest (AtomicFile.Write + .bak recovery, AOT-safe)
  cache.key               Optional 32-byte random master key sealed with Windows DPAPI (CurrentUser)
  blobs\
    <entry_id>.kvbin      Saved slot KV blob (or .kvbin.enc when encryption-at-rest is enabled)
  slots\
    <engine_slot_key>\    Ephemeral staging folder passed to llama-server --slot-save-path
```

- **Disk Budget (`HostSettings.PromptCacheMaxBytes`):**
  - Default: `min(10% of models-drive free space, 16 GiB)` clamped to `[1 GiB, 64 GiB]` (`ASSUMPTION`). User-adjustable presets in Settings: `Off (0)`, `2 GB`, `5 GB`, `10 GB`, `20 GB`, `50 GB`.
  - Free-disk safety floor: never write a new cache blob if drive free space would drop below `5 GiB` (`ASSUMPTION`, separate from the `50 GiB` model-download budget).
- **Deterministic LRU Eviction:**
  - Unpinned entries only (`!IsPinned`) are sorted deterministically by:
    1. `LastAccessedUtc` ascending
    2. `CreatedUtc` ascending
    3. `EntryId` ordinal ascending
  - Evict oldest unpinned entries until `CurrentDiskBytes + IncomingBytes <= PromptCacheMaxBytes`.
  - Pinned entries on disk are capped at `50%` of `PromptCacheMaxBytes` (`ASSUMPTION`) so pins cannot starve normal conversation caching.
- **Settings UI (`PortalAIHost.App`):**
  - **Storage & Cache** section under Settings:
    - Enable persistent prompt cache toggle (`PromptCacheEnabled`, default `true`).
    - Maximum cache size selector (`PromptCacheMaxBytes`).
    - **Per-app breakdown list:** app display name, cached entry count, and disk space used (e.g., `AI Portal · 14 chats · 2.4 GB`). Never shows prompt/document titles or text inside Host Settings unless strictly local/opaque.
    - **Clear all** button with confirmation dialog (and optional `Clear unpinned only` vs `Clear everything`), deleting only regular verified `.kvbin`/`.kvbin.enc` files inside `<DataDirectory>\prompt-cache\`.

---

### 2.2 Partial Reuse After Edits (`--cache-reuse N`, Chunking & Benchmark Protocol)

When a user edits an earlier chat turn, updates a paragraph in an open document, or inserts/removes a tool definition, exact prefix matching stops at the first changed token.

- **Engine Flag (`llama-server b12600`):**
  - `--cache-reuse N`: *"min chunk size to attempt reusing from the cache via KV shifting, requires prompt caching to be enabled (default: 0)"*.
  - Recommended default when supported by model architecture: **`N = 256` tokens** (`ASSUMPTION`), configurable per profile (`0` off, `64`, `128`, `256`, `512`).
- **How Partial Reuse Works:**
  1. `llama-server` compares the incoming token sequence against the slot's existing KV tokens up to divergence index $D$.
  2. When a suffix chunk of length $\ge N$ matches later tokens in the slot, `llama-server` shifts KV cache positions (`seq_rm` + `seq_add` / RoPE position shift) rather than recomputing attention keys/values from token $D$ onward.
- **Chunking & Re-Anchoring Rules for Portal Apps:**
  1. **Canonical Stable-First Prompt Order:** `[System Prompt] -> [Tool Schemas (sorted lexicographically by function name)] -> [Pinned Reference Docs (clause/page-aligned)] -> [Conversation History] -> [Volatile Turn / Current Date-Time / User Message]`.
  2. **Zero Volatile Prefix Pollution:** Never embed live timestamps (`HH:mm:ss`), request GUIDs, or turn counters in the system prompt or early tool definitions; append per-turn context at the tail.
  3. **Token-Aligned Document Anchoring:** For Spec/Standards Reader and `OandM` large-document Q&A, group unchanged document sections into `>= 256`-token page/clause chunks before any user-edited or newly retrieved dynamic chunks so `--cache-reuse 256` preserves hit rates across minor edits.
  4. **Architecture Guard (`supports_kv_shift`):** Hybrid SSM/recurrent/linear-attention or certain Sliding Window Attention (SWA) models may not support arbitrary KV position shifting cleanly (`ASSUMPTION`). Host maintains an engine/architecture capability guard that sets `--cache-reuse 0` automatically when a model family disallows KV shifting or logs a shift failure.

#### Benchmark Measurement Protocol (Target `docs/benchmarks/prompt-cache.md`)
Real numbers will only be committed to `docs/benchmarks/prompt-cache.md` after implementation runs on real hardware. Protocol:
- **Matrix:** `--cache-reuse` in `{0, 64, 256, 512}` across `8k` and `32k` prompt lengths with edits at `25%`, `50%`, and `85%` depth (e.g., 2,000-line spec edit + 20-turn chat edit).
- **Captured Metrics:** `ttft_ms` (median p50 & p95 over 5 warm runs after 1 warmup), `prompt_eval_ms`, `cached_tokens`, `prompt_tokens`, `effective_prefill_tok_s`, and perplexity/exact-token parity spot check vs `--cache-reuse 0`.
- **Expected Ranges (`ASSUMPTION`):** `40–85%` TTFT reduction on late/mid-context edits where unedited suffix/prefix spans `>= 2,000` tokens; `< 5%` shift overhead vs full prefill when chunks are `< 256` tokens (hence `N = 256` floor avoids micro-fragmentation thrash).

---

### 2.3 Pinned Prefixes (`cache.pin` / `cache.unpin` + `Portal.Permissions`)

Long-running workflows (coding assistants with 4k-token tool schemas, `OandMPortal` opening a 2,000-document standard, `MeetingPortal` summarisation templates) repeatedly start fresh chats with the same immutable preamble.

#### HTTP & Control Pipe API (`Portal.AiHost.Contracts`, `AiHostJsonContext` AOT-Safe)
- **HTTP Routes (`Routes` in `Constants.cs`, advertised in `/host/capabilities` `endpoints` as `"prompt.cache"`):**
  - `POST /host/cache/pin`:
    ```json
    {
      "pin_id": "oandm-iso19650-preamble",
      "model_id": "default",
      "scope": "app",
      "ttl_sec": 86400,
      "keep_warm_in_slot": true,
      "messages": [ { "role": "system", "content": "..." } ],
      "tools": [ ... ]
    }
    ```
    Response `200 OK` (or `202 Accepted` if prefill is queued):
    ```json
    {
      "pin_id": "oandm-iso19650-preamble",
      "prefix_hash": "sha256:9b2e...",
      "model_id": "qwen3-30b-a3b-q4km",
      "token_count": 6420,
      "storage": "vram_slot",
      "expires_at_utc": "2026-12-08T18:00:00Z"
    }
    ```
  - `POST /host/cache/unpin` `{ "pin_id": "oandm-iso19650-preamble" }` (and `DELETE /host/cache/pins/{pin_id}`).
  - `GET /host/cache/pins` — returns caller's active pins (metadata only: `pin_id`, `model_id`, `token_count`, `storage`, `hit_count`, `last_hit_utc`, `expires_at_utc`).
- **Control Pipe Commands (`ControlTypes` in `ControlMessages.cs`):**
  - `cache.pin` (`CachePinCommand`), `cache.unpin` (`CacheUnpinCommand`), `cache.list` (`CacheListCommand` -> `PromptCacheStatus`), `cache.clear` (`CacheClearCommand` -> `CacheClearResult`).

#### `Portal.Permissions` (`ai-permissions.md`) Capability & Isolation Gate
1. **Authentication & App Pause Gate:** HTTP `cache.pin` / `cache.unpin` requires a valid app bearer token (`Bearer pah_...`), verifies `AppControls.Get(appId).Paused == false`, and checks `ToolCapability.ControlApps` (`apps.control`) / Host-level cache-pin grant via `Portal.Permissions` (`IPermissionEvaluator`, Tier 1 `CreateLocal` scoped to Host's own data root).
2. **Strict Cross-App Isolation:** Every pin is namespaced internally by `(CallerAppId, prefix_hash)`. App B cannot read, list, unpin, or benefit from timing hits against App A's pinned prefix unless an explicit shared workspace grant exists (`ASSUMPTION`: shared system-wide pins disabled in v1 to prevent cross-app prefix probing).
3. **Household / Child Profile Bounds:** `Child` profiles (`host-household.md`, `KidsPortal`) have `PinnedQuotaBytes` capped tightly (e.g., `<= 256 MiB` `ASSUMPTION`) and cannot pin prefixes for disallowed models.
4. **Per-App Pin Quotas:** Maximum `16` active pins and `<= 25%` of `PromptCacheMaxBytes` per `app_id` (`ASSUMPTION`); exceeding quota returns `429 cache_pin_quota_exceeded` (or unpins expired TTL entries first).
5. **Two-Tier Residency:**
   - If `keep_warm_in_slot == true` and a slot is available within `ModelResidencyPool`, Host keeps the prefix warm in RAM/VRAM slot (or `--cache-ram`).
   - Whenever slot pressure forces reuse, Host persists the pinned `.kvbin` to `<DataDirectory>\prompt-cache\blobs\` (exempt from normal LRU disk eviction until unpinned or `expires_at_utc` passes) so new chats starting with the prefix restore in milliseconds instead of re-prefilling.

---

### 2.4 Cache-Aware Scheduling (Affinity Routing + Eviction Guard)

Integrates `FairScheduler` (`src/Portal.AiHost.Core/Scheduling/FairScheduler.cs`), `ModelResidencyPool` (`docs/specs/host-multi-model.md`), and `ModelNegotiator` leases (`docs/specs/model-negotiation.md`):

1. **Prefix Affinity Routing (`SlotAffinityRouter`):**
   - Host maintains an in-memory `SlotState` map per running `llama-server` (`slot_id`, `prefix_block_hashes[]` in 128-token blocks `ASSUMPTION`, `token_count`, `owner_app_id`, `owner_priority`, `is_pinned`, `is_processing`, `last_used_utc`).
   - Incoming `/v1/chat/completions` computes prefix block hashes (via fast local BPE estimate / cached `/tokenize` prefix) and picks the target slot:
     1. **Warm Idle Match:** Idle slot with the longest matching prefix (`LCP`). Passes `"id_slot": <best_id>` and `"cache_prompt": true` to `llama-server`.
     2. **NVMe Restore Match:** If no idle slot holds the prefix, check `<DataDirectory>\prompt-cache\` for a matching `.kvbin` (`scope_id` or `prefix_hash`); pick the coldest idle slot, restore the `.kvbin` (`POST /slots/{id}?action=restore`), then run completion.
     3. **Busy Match vs Cold Free Slot:** If the matching slot is `is_processing == true` and another idle slot exists, choose waiting only if `estimated_busy_wait_ms + 0 < estimated_cold_prefill_ms` (e.g. `> 4,000` cached tokens `ASSUMPTION`); otherwise restore NVMe snapshot onto the idle slot or prefill cold.
2. **Eviction Guard (Interactive > Batch):**
   - **Slot-Level Guard:** A `Batch` request (`X-Portal-Priority: batch`) **never** evicts a hot `Interactive` slot if any cold or batch-owned slot is free. If all slots hold `Interactive` state (or `--parallel 1`), Host automatically saves the victim interactive slot (`POST /slots/{id}?action=save`) to `<DataDirectory>\prompt-cache\` *before* dispatching the batch job, guaranteeing the user's next turn restores from NVMe rather than recomputing from token 0.
   - **Model-Level Guard (`ModelResidencyPool`):** When Wave D LRU eviction considers unloading a model, active `cache.pin` slot leases and recent `Interactive` KV heat act as tie-breakers (`LastUsedAt` protection); before `StopAsync` terminates any `llama-server` process, Host flushes dirty `Interactive` slots (`>= MinPersistTokens`) to NVMe within `SaveOnEvictTimeoutMs = 1500 ms` (`ASSUMPTION`).

---

### 2.5 Visibility & Telemetry (API, Host Dashboard & AI Portal)

#### 1. Chat Response & Header Additions (`OpenAiDtos.cs`, `AiHostRuntime.cs`)
All additions are strictly additive so existing OpenAI clients continue working unchanged:
- **Response Headers (`HeaderNames`):**
  - `X-Portal-Cached-Tokens`: integer count of reused prefix tokens (`0` on cold miss).
  - `X-Portal-Cache-Hit-Ratio`: decimal string (`0.000`–`1.000`).
  - `X-Portal-Ttft-Ms`: elapsed ms from `StartGeneration()` to first non-empty token delta (streaming) or prompt eval completion.
- **JSON `Usage` & `PromptTokensDetails` (`ChatCompletionResponse` and final `ChatCompletionChunk`):**
  ```json
  "usage": {
    "prompt_tokens": 4200,
    "completion_tokens": 185,
    "total_tokens": 4385,
    "prompt_tokens_details": {
      "cached_tokens": 3920
    },
    "cache_hit_ratio": 0.933,
    "time_to_first_token_ms": 64.2,
    "cache_source": "ram_slot"
  }
  ```
  - `cache_source` values: `"ram_slot"` | `"nvme_restore"` | `"partial_shift"` | `"pinned"` | `"miss"`.
  - **Engine Extraction:** Read `timings.cache_n` / `usage.prompt_tokens_details.cached_tokens` and `timings.prompt_ms` from `llama-server` (`ASSUMPTION`: verify exact JSON keys emitted by `b12600` on both streaming and non-streaming calls; fall back to `slot.n_past` overlap if omitted).
  - **Streaming Note:** In `AiHostRuntime.ChatAsync` (`stream: true`), inject `include_usage: true` internally when calling `llama-server` so Host always captures `cached_tokens` for Dashboard stats even if the client omitted `stream_options.include_usage`, and strip/preserve according to client contract while always setting response/SSE telemetry fields cleanly.

#### 2. Host Dashboard UI (`docs/specs/host-dashboard.md`)
- **Model Row `"Cached"` Badge:** Compact pill next to active/loaded models showing cache status (e.g., `Cached · 82%`) with tooltip `"Prompt cache active: 82% of recent prompt tokens reused"` (short label + tooltip only).
- **Per-Model Cache Stats Table / Card:**
  - `cache_hit_ratio_avg` (`%`), `cached_tokens_total`, `kv_cache_ram_bytes`, `kv_cache_disk_bytes`, `median_ttft_cached_ms` vs `median_ttft_cold_ms`, and `estimated_time_saved_s`.
  - Paired accessible table with `AutomationProperties.Name`, high-contrast safe `ThemeResource` tokens, and zero prose paragraphs.

#### 3. AI Portal Per-Message Info Pill & Tooltip (`AIPortal`, additive contract)
- `Portal.AiHost.Client` (`ChatDelta.Usage` / `ChatResult`) surfaces `CachedTokens`, `CacheHitRatio`, `TimeToFirstTokenMs`, and `CacheSource` without breaking `ReplyUsage` in `AIPortal.Core`.
- In **AI Portal**, each assistant message's existing info bar / popover displays a compact **`Cached`** pill (when `cached_tokens > 0`, e.g., `Cached 93%`) with an accessible tooltip/flyout listing:
  - Prompt tokens (`4,200`)
  - Reused from cache (`3,920 · 93%`)
  - Time to first token (`64 ms`)
  - Cache source (`In memory` / `Restored from PC storage` / `Partial reuse after edit`)

---

### 2.6 Privacy, Encryption & Lifetime

1. **Strictly Local Only:** All cache blobs, manifests, and keys live strictly inside `<DataDirectory>\prompt-cache\`. Cache files are **never** uploaded, synced to OneDrive, or transferred over LAN relay / peer-host connections (`remote-v1.md` callers keep isolated `device_id` scopes on the Host PC).
2. **Optional Encryption at Rest (Mandatory Toggle, Matching `"Keep on this PC"`):**
   - Setting: `HostSettings.EncryptPromptCacheAtRest` (`bool`, opt-in toggle in Settings — `ASSUMPTION`: default `false` for max throughput on BitLocker-encrypted PCs, or user-enabled `true` for shared/sensitive PCs; clearly paired with `"Keep on this PC"` local-privacy wording).
   - **Mechanism:** 32-byte random master key stored in `<DataDirectory>\prompt-cache\cache.key` protected by Windows **DPAPI** (`ProtectedData.Protect(..., DataProtectionScope.CurrentUser)` via `AtomicFile.Write`). Blobs are encrypted using **ChaCha20-Poly1305** (`System.Security.Cryptography.ChaCha20Poly1305` / XChaCha20-Poly1305 `ASSUMPTION`: built-in .NET `ChaCha20Poly1305` with 96-bit random per-blob nonce + AAD bound to `CacheEntryKey` avoids extra native DLLs in Store MSIX!).
   - **Plaintext Staging Guard:** Because `llama-server --slot-save-path` writes/reads a file on disk, when `EncryptPromptCacheAtRest == true`, Host encrypts the staging `.kvbin` immediately after `action=save` and overwrites/deletes the unencrypted staging file right away (or uses a short-lived memory-backed/anonymous pipe if supported in future `llama.cpp`), and deletes the decrypted temp file immediately in a `finally` block after `action=restore`.
3. **Instant Deterministic Wipe (`Forget` / `Delete` / `Clear history`):**
   - Deleting a chat or document in **AI Portal** (or any Portal app) calls `DELETE /host/cache/scope/{scope_key}` (and `"Forget"` / `"Clear history"` flows call `POST /host/cache/forget` or pipe `cache.clear`).
   - Host synchronously: (a) erases matching in-memory `llama-server` slots (`?action=erase`), (b) removes matching entries from `cache-index.json`, and (c) deletes the exact regular `.kvbin`/`.kvbin.enc` files inside `<DataDirectory>\prompt-cache\blobs\`.
   - **Temporary Chat (`X-Portal-Cache-Mode: ephemeral`):** Never writes `.kvbin` to disk, never registers pins, and erases the used slot immediately upon completion/close.

---

## 3. `"Missed Features"` Performance & Quality Expansion Review

### 3.1 Competitor Feature Comparison (`LM Studio`, `Ollama`, `Jan`, `vLLM`, `SGLang`, `TensorRT-LLM`)

Verified against current 2025/2026 capabilities of the six reference ecosystems:

| Feature / Optimization | LM Studio | Ollama | Jan (Cortex / `llama.cpp`) | vLLM | SGLang | TensorRT-LLM | Portal AI Host Today |
|---|---|---|---|---|---|---|---|
| **In-memory Prefix / Prompt Caching** | Yes (`llama.cpp` + MLX checkpointing) | Yes (implicit slot prefix match) | Yes (`llama.cpp` runtime) | Yes (PagedAttention + hash APC) | Yes (**RadixAttention** prefix tree) | Yes (paged radix KV reuse) | Partial (`--cache-prompt` default in slot only) |
| **Disk-backed KV Persistence** | Partial (MLX cache checkpoints) | No | No | Via KV connectors (LMCache) | Hierarchical HiCache (CPU/disk) | Optional KV cache offload | **Missing** (Section 2.1) |
| **Partial Reuse After Edits (KV Shift)** | Partial (`llama.cpp` config) | Context shift only | Partial | Block-aligned prefix only | Prefix-tree reuse | Block-aligned reuse | **Missing** (`--cache-reuse 0`) |
| **KV Cache Quantisation (`q8_0`/`q4_0`/FP8)** | Yes (UI toggles) | Yes (`OLLAMA_KV_CACHE_TYPE`) | Yes (settings) | Yes (FP8 KV cache) | Yes (FP8 KV cache) | Yes (FP8 / INT8 KV cache) | Partial (`f16` / `q8_0` threshold only) |
| **Flash Attention** | Yes (UI toggle) | Yes (`OLLAMA_FLASH_ATTENTION`) | Yes | Yes (FlashAttention / FlashInfer) | Yes (FlashInfer / FA3) | Yes (fused TRT FMHA) | Implicit (`-fa auto` only) |
| **Speculative Decoding (Draft / N-gram)** | Yes (draft model UI) | Limited / experimental | Yes (draft models) | Yes (draft, n-gram, Eagle, Medusa) | Yes (Eagle, draft, n-gram) | Yes (draft, Eagle, Medusa, Lookahead) | **Missing** |
| **Continuous Batching & Dynamic `-np`** | Yes (engine-level) | `OLLAMA_NUM_PARALLEL` | Partial | Yes (continuous + chunked prefill) | Yes (zero-overhead scheduler) | Yes (in-flight batching) | Fixed `1..4` slots; static `-b`/`-ub` |
| **MoE CPU Expert Offload** | Yes (`llama.cpp` offload) | Partial | Partial | CPU offload / EP | Multi-GPU EP | Tensor/expert parallel | Partial (`--n-cpu-moe` only; no `--moe-cache-mib`) |
| **Grammar / FSM Compiled Cache** | Per-request | Per-request | Per-request | Yes (`xgrammar` / `outlines` cache) | Yes (compressed FSM jump cache) | Guided decoding (`xgrammar`) | **Missing** (recompiled per call) |
| **Multimodal Vision Embedding Cache** | Limited | Limited | No | Yes (multimodal encoder cache) | Yes (radix multimodal cache) | Yes (TRT vision cache) | **Missing** |
| **Chunked Prefill & Disaggregated P/D** | No | No | No | Yes (chunked prefill) | Yes (chunked prefill + P/D) | Yes (chunked context + P/D) | **Missing** |
| **Unified-Memory / NPU Hybrid Awareness** | MLX Mac; Vulkan/ROCm PC | Basic | Basic | Linux ROCm/CUDA | Linux CUDA/ROCm | NVIDIA-only | **Strong** (`GpuProfile.IsUnifiedMemory` + Wave D + `gpu-vendors.md`) |

**Key Competitor Gap Summary:**
- **Desktop peers (`LM Studio`, `Ollama`, `Jan`)** expose Flash Attention, KV cache quantisation, speculative draft models, and keep-alive tuning directly, while largely lacking disk-backed KV persistence across restarts, cache-aware multi-app scheduling, and cross-app embedding/grammar/vision caches.
- **Serving engines (`vLLM`, `SGLang`, `TensorRT-LLM`)** lead in RadixAttention prefix trees, compiled FSM grammar caches, multimodal embedding caches, chunked prefill, and multi-tier CPU/NVMe KV offloading — all concepts Portal AI Host can adopt cleanly on top of `llama-server b12600` and Host's multi-app scheduler without sacrificing Windows consumer simplicity.

---

### 3.2 Exhaustive Expansion Review (All 18 Items + Extra Discovered Gaps)

> Legend: **Effort** `S` (1–3 days), `M` (4–8 days), `L` (2–3 weeks). **Order:** Wave 1 (highest ROI / lowest risk) -> Wave 6 (advanced/hardware-specific).

#### 1. Speculative Decoding (Draft Models & N-Gram / Prompt-Lookup)
- **Current State:** Unused. `llama-server b12600` already includes `-md` / `--model-draft`, `--spec-draft-n-max`, `--spec-draft-ngl`, `--spec-type` (`ngram-simple`, `ngram-map-k`, `ngram-map-k4v`, `ngram-mod`, `ngram-cache`), and `-lcs`/`-lcd`.
- **Design:**
  - *Zero-VRAM N-gram / Prompt-Lookup (`--spec-type ngram-mod`):* Uses ~16 MB RAM (`ASSUMPTION`), zero extra model download. Ideal for code editing, RAG grounded QA, JSON transformation, and document rewriting where output tokens echo prompt spans.
  - *Paired Draft Models (`-md` + `--spec-draft-ngl`):* Pair compatible families (e.g., `Qwen3-32B` + `Qwen3-0.6B/1.7B` draft, `Qwen2.5-Coder-14B` + `0.5B` draft) when `PlacementPlanner` confirms free memory fits both target + draft KV caches.
- **Benefit:** `1.4x–2.5x` decode tok/s on memory-bandwidth-bound hardware (`ASSUMPTION`), especially impactful on unified-memory Strix Halo (~256 GB/s LPDDR5x) and CPU-offloaded MoE models.
- **Effort:** `M` (`ngram-mod` toggle is `S`; draft-model pairing + planner budget is `M`).
- **Store vs Personal:** **Store-safe** (both `llama.cpp` MIT and Apache-2.0/MIT draft models; **Personal** if pairing non-commercial/uncensored draft weights).
- **Hardware / Target:** All GPUs and unified memory (`ngram-mod` works everywhere; draft model requires `>= 16 GB` memory).
- **Recommended Order:** **Wave 2** (`ngram-mod` first in Wave 1/2, draft-model pairing in Wave 3).

#### 2. Per-Model KV Cache Quantisation (`f16`, `q8_0`, `q4_0`, `f8_e4m3`)
- **Current State:** `PlacementPlanner.cs:233` flips both K and V to `q8_0` only above `32_768` tokens/slot (`Q8KvAboveTokens`).
- **Design:** Allow per-model/per-category KV policies (`--cache-type-k` + `--cache-type-v`):
  - `coding` / `reasoning` models: default `q8_0` (preserves precision on long CoT and code diffs, ~47% KV VRAM savings).
  - `general chat` / `long-doc RAG` on 8–12 GB GPUs: allow `q8_0` K + `q4_0` V (or `q4_0`/`q4_0` opt-in "Long Context Mode", ~70–75% KV savings `ASSUMPTION` because Value vectors tolerate 4-bit quantisation much better than Key vectors).
  - NVIDIA RTX 40/50 CUDA: evaluate `f8_e4m3` (`b12600` supported!).
- **Benefit:** Doubles/quadruples usable context on 8–16 GB VRAM cards and lets 2–3 models coexist in Wave D `ModelResidencyPool`.
- **Effort:** `S`.
- **Store vs Personal:** **Store-safe**.
- **Hardware / Target:** All GPUs (`-fa on` required for quantized KV in `llama.cpp`).
- **Recommended Order:** **Wave 1**.

#### 3. Flash Attention (`-fa`) Rules & Safety Checks
- **Current State:** `LlamaServerArgs` does not pass `-fa` (relies on `llama-server` `b12600` `-fa auto`); `SdCppArgs` already passes `--flash-attn`.
- **Design:** Explicit `FlashAttentionPolicy` per backend + driver probe:
  - Pass `-fa on` explicitly when `KvType != "f16"` (required by `llama.cpp` for quantized K/V).
  - Verify Vulkan (`RADV`/`AMDVLK`/Windows Vulkan coopmat), AMD HIP (`gfx1151`/`gfx1100`), and NVIDIA CUDA compatibility; auto-blacklist `-fa on` if a model uses unsupported head dimensions (e.g., uneven GQA/MLA head sizes) or triggers a Vulkan/HIP shader compile failure (single-shot automatic fallback to `-fa off` + `f16` KV cache, recorded in local Feedback & learning!).
- **Benefit:** Faster prefill (`15–35%` `ASSUMPTION`), lower scratch VRAM during long prompts, and mandatory enabler for `q8_0`/`q4_0` KV cache.
- **Effort:** `S`.
- **Store vs Personal:** **Store-safe**.
- **Hardware / Target:** Vulkan, CUDA, HIP (`gfx1151` / `gfx1100`).
- **Recommended Order:** **Wave 1** (prerequisite for item 2).

#### 4. Context Shifting & YaRN / RoPE Scaling for Long Documents
- **Current State:** `LlamaServerArgs` clamps `--ctx-size` to `CatalogueEntry.ContextMax`; `--context-shift` and `--rope-scaling` are never passed.
- **Design:**
  - Enable `--context-shift` automatically for endless chat sessions when `--cache-reuse` isn't invalidated, keeping `--keep N` (`system_prefix_tokens`) anchored at position `0..N` so system prompts and doc headers never slide out.
  - Add gated **Extended Context (YaRN)** option (`--rope-scaling yarn --yarn-orig-ctx <native_ctx> --rope-scale <factor>`, max `2x` recommended `ASSUMPTION`) for 2,000-doc O&M / Spec Reader synthesis when `CatalogueEntry` marks `supports_yarn: true`, with clear tooltip warning about slight long-range recall trade-offs.
- **Benefit:** Prevents `context_length_exceeded` crashes on marathon chats and unlocks 64k–128k synthesis on 32k-native models.
- **Effort:** `S`–`M`.
- **Store vs Personal:** **Store-safe**.
- **Hardware / Target:** High-RAM / 64–128 GB unified-memory PCs and 16+ GB VRAM GPUs.
- **Recommended Order:** **Wave 3**.

#### 5. Batching (`-b` / `-ub`) & Parallel Slot Tuning (`-np`, `--kv-unified`)
- **Current State:** `PlacementPlanner` powers `ParallelSlots` (`1, 2, 4`), while `-b` (2048) and `-ub` (512) stay at `llama-server` defaults.
- **Design:**
  - Scale `-b` / `-ub` dynamically by backend & VRAM: e.g., `b=2048, ub=1024` on fast discrete CUDA / Strix Halo HIP for faster prompt prefill; `b=1024, ub=256` on 8 GB GPUs or CPU-only to avoid TDR timeouts and interactive stutter (`ASSUMPTION`).
  - Enable `-kvu` (`--kv-unified`) when `-np > 1` so `llama-server` shares one dynamic KV allocation across parallel slots rather than statically partitioning context (`--kv-unified-per-slot` caps max single-slot context).
  - Dynamically cap `-np` (`ParallelSlots`) based on `MemoryBudget` and active `AppControls` count (1 slot on 8 GB VRAM for huge models so single-chat context stays max; 4–8 slots on 128 GB unified memory).
- **Benefit:** `15–40%` faster prompt ingestion (`ASSUMPTION`) + zero wasted idle KV RAM across parallel slots.
- **Effort:** `S`–`M`.
- **Store vs Personal:** **Store-safe**.
- **Hardware / Target:** All hardware (tuned per VRAM tier).
- **Recommended Order:** **Wave 2**.

#### 6. Embedding Cache & Reranker Cache for `host-local-rag`
- **Current State:** `POST /v1/embeddings` always forwards directly to `llama-server`.
- **Design:**
  - Content-hash keyed local SQLite / LRU cache inside `<DataDirectory>\prompt-cache\rag-embed.db` (or `host-local-rag`'s `rag.db`), keyed by `SHA256(model_id | pooling | normalized | utf8_chunk_text)`.
  - Reranker cross-encoder cache keyed by `SHA256(reranker_model_id | normalized_query | chunk_sha256)` with short/medium TTL for multi-turn follow-ups over the same retrieved clauses.
  - Batch deduplication: deduplicate identical strings inside a single `/v1/embeddings` batch before invoking `llama-server`.
- **Benefit:** Near-instant (`< 2 ms` `ASSUMPTION`) re-indexing when folders move/touch mtime or queries repeat across Portal apps.
- **Effort:** `S`.
- **Store vs Personal:** **Store-safe**.
- **Hardware / Target:** All PCs (especially CPU-bound laptops).
- **Recommended Order:** **Wave 1** (pairs directly with `host-local-rag`).

#### 7. Semantic Response Cache (Strictly Opt-In)
- **Current State:** None.
- **Design:**
  - **Strictly OFF by default** (`opt-in` per app/workspace only, e.g., deterministic classification, repetitive batch extraction, or FAQ lookup). Never active for Temporary Chat, creative writing (`temperature > 0.2`), or requests with `tools` / volatile state.
  - Two-tier match: (a) Exact canonical request hash (`model_id + seed + temp<=0.1 + system_hash + user_text_hash`), and (b) Optional embedding cosine similarity (`>= 0.96` threshold `ASSUMPTION`) over normalized user query within the same `system_prefix_hash` + `workspace_id`.
  - Respects `Forget` / `Clear history` / encryption-at-rest rules identically to KV cache.
- **Benefit:** Sub-10 ms responses (`ASSUMPTION`) for repetitive batch document-tagging/FAQ runs.
- **Effort:** `M`.
- **Store vs Personal:** **Store-safe** (strictly opt-in + clear `"Cached reply"` badge so user never confuses cached output with fresh reasoning).
- **Hardware / Target:** All PCs.
- **Recommended Order:** **Wave 5**.

#### 8. Model Warm-Up & Scheduled Preload
- **Current State:** `POST /host/warmup` exists on demand; models load lazily on first request and unload after `IdleUnloadSeconds` (600 s).
- **Design:**
  - Opt-in **Logon / Quiet-Hours Preload** (`HostSettings.PreloadSchedule`): warm primary `chat` (or pinned prefix) at Windows sign-in (with `30 s` startup delay so logon isn't slowed) or before scheduled morning work hours.
  - Respects `GamingPause`, `OnBattery` (skip preload on battery by default), `EaseOff`, and `ModelResidencyPool` budget.
- **Benefit:** Eliminates the `5–25 s` first-morning cold model load (`ASSUMPTION`).
- **Effort:** `S`.
- **Store vs Personal:** **Store-safe**.
- **Hardware / Target:** All PCs (best on >= 32 GB RAM / AC power).
- **Recommended Order:** **Wave 3**.

#### 9. `mmap` / `--no-mmap` & `mlock` Behaviour on 128 GB Unified Memory
- **Current State:** `llama-server b12600` defaults to `--load-mode auto` (`mmap` when supported). PortalAIHost does not pass `--load-mode` or `--lazy-mode`.
- **Design & Windows 11 Unified-Memory Reality (Strix Halo 128 GB):**
  - **The WDDM Page-Cache vs Shared GTT Problem:** Under `mmap`, Windows maps GGUF weights into standby file cache and faults pages on first read. Under memory pressure (e.g., opening a browser/IDE alongside a 70B model), Windows Memory Manager may page out `mmap`-backed tensor pages, causing severe decode stutter (`< 2 tok/s`), whereas `--load-mode none` (direct heap/GPU alloc, equivalent to `--no-mmap`) allocates private commit into WDDM/Vulkan/HIP buffers with predictable residency (`ASSUMPTION`: slower cold load by 1–3 s on NVMe, much steadier decode under moderate desktop pressure).
  - **Pinned Memory (`--load-mode mlock` / `mmap+mlock`) Limits:** Windows `VirtualLock` is bounded by the process working-set quota (`SetProcessWorkingSetSizeEx`) and **does not** lock GPU-driver-owned GTT/VRAM allocations (`WDDM` manages GPU residency independently). Calling `mlock` on a 60–90 GB model without quota headroom fails or starves Windows DWM/OS!
  - **Policy:**
    - Default (**Store-safe**): `--load-mode auto` on `<= 32 GB` PCs; on `>= 64 GB` unified-memory PCs in **Large Model Mode**, test and prefer `--load-mode none` (no-mmap) or `--load-mode dio` when `WeightsBytes + KvBytes <= MemoryLimitBytes - 16 GB OS reserve` (`ASSUMPTION`), paired with `--lazy-mode off` when weights fit comfortably so all tensors fault in upfront during load rather than mid-first-token.
    - **`mlock` (`--load-mode mlock`):** Gated to **Personal build (`PersonalBuild`)** or explicit advanced opt-in with strict `<= 60%` RAM safety ceiling and automatic fallback to `none` on `VirtualLock` failure.
- **Benefit:** Eliminates mid-generation page-fault stalls on 70B–120B unified-memory models.
- **Effort:** `S`–`M`.
- **Store vs Personal:** `--load-mode none / dio / auto` = **Store-safe**; `mlock` / working-set override = **Personal build** (advanced/experimental).
- **Hardware / Target:** 64–128 GB unified memory (AMD Strix Halo `gfx1151`), high-RAM workstations.
- **Recommended Order:** **Wave 2**.

#### 10. MoE Expert Offload (`--n-cpu-moe`, `--override-tensor`, `--moe-cache-mib`)
- **Current State:** `LlamaServerArgs` already emits `--n-cpu-moe` and `--override-tensor` (e.g., `exps=CPU`), and `PlacementPlanner` splits MoE expert layers between GPU and CPU.
- **Design:**
  - Expose `llama-server b12600`'s new **`--moe-cache-mib N`** (`GPU cache size in MiB for the MoE experts kept in the CPU`) and **`--moe-cache-cpu-share F`**! Instead of streaming cold expert weights across PCIe on every token, frequently routed experts stay cached in spare VRAM (`--moe-cache-mib`).
  - Add per-architecture tensor regex presets (`--override-tensor "\.ffn_.*_exps\.=CPU"`, `exps=CPU`) so 30B–120B MoE models (e.g., Qwen3-30B-A3B, Qwen3-Coder-Next 80B, GPT-OSS-120B) run on 8–16 GB dGPUs with attention/KV/shared experts hot on GPU.
- **Benefit:** `1.2x–1.8x` decode speedup (`ASSUMPTION`) on partially offloaded MoE models when spare VRAM exists for `--moe-cache-mib`.
- **Effort:** `S`.
- **Store vs Personal:** **Store-safe**.
- **Hardware / Target:** Discrete 8–24 GB GPUs running 30B–120B MoE models; fallback on unified memory when exceeding GTT budget.
- **Recommended Order:** **Wave 2**.

#### 11. Multi-GPU / NPU Split (XDNA 2 NPU Prefill + iGPU Decode & Multi-GPU Tensor Split)
- **Current State:** `PlacementPlanner.cs:127` picks only the single GPU with the most VRAM; no NPU routing exists yet.
- **Design (aligned with `docs/specs/gpu-vendors.md` §5.3):**
  - **AMD Ryzen AI Hybrid (XDNA 2 NPU + Radeon 8060S iGPU):** Connect to local **AMD Lemonade Server** (`Apache-2.0`, `http://127.0.0.1:13305/v1`) + **ONNX Runtime GenAI** (`MIT`) as an optional hybrid chat/STT provider where the **XDNA 2 NPU** executes prompt prefill and the **iGPU** executes token decode, while keeping continuous background jobs (wake-word, camera detection) strictly on NPU so the iGPU sleeps.
  - **Multi-GPU / Draft Split:** On systems with 2+ dGPUs (or dGPU + iGPU), support `--tensor-split` / `--split-mode` in `PlacementPlanner` AND `--spec-draft-device` (`-devd`) to run speculative draft models on a secondary GPU/iGPU!
- **Benefit:** Lower TTFT and battery/thermal savings on Ryzen AI PCs; utilizes secondary GPUs on dual-GPU desktops.
- **Effort:** `L`.
- **Store vs Personal:** **Store-safe** (Lemonade Apache-2.0 + ONNX Runtime GenAI MIT; requires user-installed NPU driver, never bundled proprietary installer).
- **Hardware / Target:** AMD Strix Halo / Ryzen AI (`XDNA 2` + `gfx1151`), multi-GPU desktops.
- **Recommended Order:** **Wave 5**.

#### 12. Vision-Encoder (`mmproj`) Image-Embedding Cache
- **Current State:** Multimodal vision models re-encode attached images/screenshots if re-sent across turns or multi-crop inspections.
- **Design:**
  - Cache projected vision embeddings (output of `mmproj` CLIP/SigLIP/ViT encoder) in RAM/NVMe inside `<DataDirectory>\prompt-cache\vision\`, keyed by `SHA256(mmproj_model_id | image_sha256 | resize_profile | tile_grid)` (`ASSUMPTION`: requires either `llama.cpp` `mtmd` embedding reuse hook or Host-side vision crop pre-check before `/v1/chat/completions`, plus direct integration for `host-local-rag` / `Takeoff` / `Home` vision endpoints).
  - For multi-turn chat on the same image, keep the image tokens at the start of the conversation prefix so persistent KV cache (Section 2.1) skips re-encoding both `mmproj` and KV attention!
- **Benefit:** Eliminates `0.4–2.5 s` per-image ViT encoding delay (`ASSUMPTION`) on repeated screenshot Q&A and multi-crop symbol passes.
- **Effort:** `M` (for KV-anchored chat reuse: `S`; for standalone `mtmd` embedding blob cache: `M`–`L`).
- **Store vs Personal:** **Store-safe**.
- **Hardware / Target:** All vision-capable GPUs / unified memory.
- **Recommended Order:** **Wave 3**.

#### 13. Tokenizer & Jinja Chat-Template Pre-Compilation Cache
- **Current State:** `/tokenize` and `/apply-template` forward to `llama-server` every time; `llama-server` re-renders Jinja templates per request.
- **Design:**
  - Host-side in-memory LRU cache of compiled template metadata (`chat_template_hash`), static prefix token counts (`system + tools`), and exact `/tokenize` responses keyed by `(model_id, tokenizer_hash, utf8_chunk_sha256)` (`MaxTokenizerCacheEntries = 4096` `ASSUMPTION`).
  - Feeds `SlotAffinityRouter` (Section 2.4) so prefix matching and `X-Portal-Context-Tokens` budgeting use real exact token counts rather than the `chars / 3` fallback (`AiHostRuntime.Performance.cs:322`) on cached prefixes.
- **Benefit:** Faster request dispatch (`< 1 ms` vs `5–30 ms` Jinja + BPE overhead `ASSUMPTION`) and exact token budgeting without extra child HTTP round-trips.
- **Effort:** `S`.
- **Store vs Personal:** **Store-safe**.
- **Hardware / Target:** All PCs (especially helpful for fast `ContextBudget` fitting in `AI Portal`).
- **Recommended Order:** **Wave 1**.

#### 14. Structured-Output GBNF / JSON-Schema Grammar Cache
- **Current State:** Requests with `response_format: { type: "json_schema" }` or strict tool schemas pass JSON schema to `llama-server` on every call; `llama-server` recompiles the GBNF grammar/schema state machine each time.
- **Design:**
  - Cache compiled GBNF grammar strings and FSM/grammar state snapshots keyed by `SHA256(tokenizer_hash | json_schema_canonical | strict)` (`ASSUMPTION`: pre-convert JSON Schema -> GBNF once in Host or upstream `llama.cpp` grammar cache PR so `grammar` string / precompiled automaton is reused across batch classification/extraction turns).
- **Benefit:** Cuts `50–400 ms` per-request pre-generation stall (`ASSUMPTION`) on complex schemas (Takeoff BOM extraction, Estimate takeoff JSON, O&M clause extraction).
- **Effort:** `M`.
- **Store vs Personal:** **Store-safe**.
- **Hardware / Target:** All PCs.
- **Recommended Order:** **Wave 4**.

#### 15. Deterministic Idempotent Tool-Call Result Cache
- **Current State:** Every tool invocation in `AIPortal` / `Portal.Tools` executes fresh.
- **Design:**
  - Short-TTL (e.g., `30–300 s` `ASSUMPTION`), strictly **Tier-0 Read-Only** (`RiskTier.Read` in `ai-permissions.md`) tool result cache inside `Portal.Permissions` / Host tool bridge, keyed by `(CallerAppId, PermissionScope, ToolName, CanonicalArgsHash, TargetResourceMtimeOrVersion)`.
  - **Hard Safety Rules:**
    - **NEVER** cache Tier 1 (`CreateLocal`), Tier 2 (`ModifyOrExternalRead` / `WebAccess` / `CloudSpend`), or Tier 3 (`DestructiveOrOutward`) tools.
    - Respects `Portal.Permissions`: if a grant is revoked, expired, or blocked by `Child` policy, cached entries are rejected and purged immediately.
    - Bypassed for Temporary Chat.
- **Benefit:** Prevents redundant file reads, RAG searches, and status queries inside multi-step plan retries.
- **Effort:** `S`.
- **Store vs Personal:** **Store-safe**.
- **Hardware / Target:** All PCs.
- **Recommended Order:** **Wave 4**.

#### 16. Streaming TTS / STT Warm Pools (`VoicePortal` / Live Voice `< 300 ms`)
- **Current State:** `VoiceEngineClient` (`VoiceServerAdapter.cs`) starts `voice-server` on first chunk and shuts down on idle timeout (`IdleUnloadSeconds`).
- **Design:**
  - Keep a lightweight **Voice Warm Pool** option when live voice / dictation is active (pinned small memory footprint in `ModelResidencyPool`, e.g., Kokoro ~300 MB + Whisper tiny/base on NPU/CPU):
    - Pre-cache speaker voice embeddings (`voice_id` latent vectors for built-in Kokoro voices and consented Pocket TTS clones) in RAM so cloned/custom synthesis skips reference-audio feature extraction on every utterance.
    - True sentence/clause-pipelined streaming: start synthesizing chunk 1 as soon as LLM emits the first sentence boundary (`.`, `?`, `!`) and stream PCM frames over chunked HTTP/pipe before full reply completes.
- **Benefit:** Cuts first-audio latency from `~1.5–3.0 s` down to **`< 300 ms`** (`ASSUMPTION`, matching Live Voice assistant target).
- **Effort:** `M`.
- **Store vs Personal:** **Store-safe** (consented voices + MIT/Apache-2.0 Kokoro/Whisper; voice cloning still strictly requires `consent_required` attestation).
- **Hardware / Target:** CPU / XDNA 2 NPU / GPU.
- **Recommended Order:** **Wave 3**.

#### 17. Image & Video Pipeline Caches (`stable-diffusion.cpp` & ComfyUI)
- **Current State:** `SdCppArgs.cs` invokes `sd-cli` as a fresh per-job child process (`GenerationService`), reloading T5-XXL / CLIP text encoders, UNet/DiT weights, and VAE from disk for every single image/video job!
- **Design:**
  - Transition `stable-diffusion.cpp` execution from cold one-shot `sd-cli` CLI to a **persistent local `sd-server` / worker process** (under `ModelResidencyPool` budget) with:
    1. **Text-Encoder Embedding Cache:** Cache T5-XXL / UMT5 / CLIP-L / CLIP-G prompt embeddings keyed by `SHA256(te_model_id | prompt | negative_prompt | clip_skip)`, saving `2–10 s` per iterative prompt tweak or seed sweep (`ASSUMPTION`).
    2. **Shared VAE & DiT Residency:** Keep VAE + base DiT/UNet resident across consecutive image iterations or upscales.
    3. **LoRA Hot-Swap:** Apply/remove LoRA adapters dynamically (`--lora` weight reload without reloading the 10–25 GB base DiT/UNet; also aligns with `llama-server` `--lora-init-without-apply` + `POST /lora-adapters` for LLM LoRAs!).
    4. **ComfyUI Connector Alignment:** Detect ComfyUI's built-in node output/model cache cleanly read-only without interfering with user workflows.
- **Benefit:** `40–70%` total render-time reduction (`ASSUMPTION`) on iterative image variations, inpainting, and seed exploration.
- **Effort:** `L`.
- **Store vs Personal:** **Store-safe** (`stable-diffusion.cpp` MIT + Apache-2.0/MIT weights; non-commercial base models remain **Personal build** only).
- **Hardware / Target:** Discrete 8–24 GB GPUs + Strix Halo `gfx1151` (`HIP` / `Vulkan`).
- **Recommended Order:** **Wave 4** (LLM LoRA hot-swap `S`, `sd-server` text-encoder/VAE residency `L`).

#### 18. Automated Per-Machine Micro-Benchmarks & Auto-Tuning Wizard
- **Current State:** `PlacementPlanner` uses static heuristics (`GuessGpuBandwidth`, `Q8KvAboveTokens = 32_768`, fixed `-b 2048`).
- **Design:**
  - Opt-in **"Tune for this PC"** wizard (runs only on AC power when user clicks Run or during quiet idle maintenance if opted in):
    - Tests short deterministic 128-token prefill + 64-token decode micro-runs across candidate combinations: `-fa on/off`, `-ctk/-ctv` (`f16` vs `q8_0`), `--load-mode` (`auto` vs `none`), `-b`/`-ub`, `--n-cpu-moe` step, and `--cache-reuse 0/256`.
    - Stores verified optimal profile locally in `<DataDirectory>\tuning-profile.json` (feeding `PlacementPlanner` and `LlamaServerArgs` automatically).
    - Exports optional anonymized markdown report template matching `docs/benchmarks/` format (**real measured numbers only**; never auto-uploaded without opt-in).
- **Benefit:** Automatically resolves driver quirks (e.g. Vulkan vs HIP vs CUDA optimal flags on Strix Halo vs RTX 40/50) without users hand-editing CLI flags.
- **Effort:** `M`.
- **Store vs Personal:** **Store-safe**.
- **Hardware / Target:** All PCs.
- **Recommended Order:** **Wave 4**.

#### 19. Extra Discovered Gaps (from `vLLM` / `SGLang` / `TensorRT-LLM`)
Two additional high-value features surfaced by the competitor review:
1. **Chunked Prefill (`--cont-batching` + bounded `-ub` / prefill budget) — Effort `M`, Store-safe, Wave 4:**
   - **Gap:** On `vLLM` and `SGLang`, chunked prefill splits a huge 32k document prefill into bounded token slices (e.g., 512–1024 tokens) so an interactive 100-token chat turn isn't blocked for seconds behind a background RAG prefill.
   - **Host Adoption:** Ensure `-cb` (`--cont-batching`) stays on, tune `-ub` (`512`) so prefill yields between batches when `Interactive` slots have queued tokens, and pair with `FairScheduler` interactive slot reservation.
2. **Hierarchical Prefix-Tree Index (SGLang RadixAttention-Inspired Slot + NVMe Index) — Effort `M`, Store-safe, Wave 2:**
   - **Gap:** `llama-server`'s flat `-sps` similarity heuristic (`0.10`) does not know about saved NVMe `.kvbin` files on disk or multi-branch document prefixes across apps.
   - **Host Adoption:** Maintain an in-memory lightweight **Prefix Radix Index** inside `SlotAffinityRouter` mapping block-hash prefixes -> `{ active_slot_ids, warm_ram_pins, nvme_kvbin_ids }` (`O(prefix_blocks)` lookup in `< 0.1 ms` `ASSUMPTION`), achieving RadixAttention-grade hit routing across both volatile RAM slots and persistent NVMe blobs.

---

### 3.3 Consolidated Wave Roadmap (`fleet/host-prompt-cache-*`)

| Wave | Branch (Planned) | Scope | Primary Value |
|---|---|---|---|
| **Wave 1** | `fleet/host-prompt-cache-core` | Persistent KV cache (`--slot-save-path`, `/slots` save/restore/erase, composite invalidation key, `<DataDirectory>\prompt-cache\`, LRU disk budget, Settings UI), Flash Attention (`-fa`) + per-model KV quant (`q8_0`/`q4_0`), Embedding/Reranker cache, Tokenizer/Template cache, Response telemetry (`cached_tokens`, `ttft_ms`) + Dashboard & AI Portal badges, Optional ChaCha20-Poly1305 + DPAPI encryption & instant `Forget` wipe | Instant chat/doc reopen, 50%+ KV VRAM savings, visible cache wins, full privacy guarantees |
| **Wave 2** | `fleet/host-prompt-cache-reuse` | `--cache-reuse 256` partial KV shift + chunking rules, `SlotAffinityRouter` (Prefix Radix Index + Batch-vs-Interactive eviction guard), `--spec-type ngram-mod`, `--moe-cache-mib`, dynamic `-b`/`-ub`/`-kvu`, `--load-mode none/dio` on 64–128 GB unified memory | Huge TTFT speedup after edits, zero batch thrashing, faster MoE & unified-memory stability |
| **Wave 3** | `fleet/host-prompt-cache-pins` | `cache.pin` / `cache.unpin` HTTP + Pipe API (`Portal.Permissions` gated), Vision `mmproj` prefix/embedding reuse, Streaming Voice Warm Pool (`< 300 ms`), YaRN/Context-shift for long docs, Scheduled Preload / Warm-up | Zero cold prefill on pinned workspaces, `< 300 ms` live voice, marathon doc support |
| **Wave 4** | `fleet/host-prompt-cache-advanced` | GBNF/JSON-Schema compiled grammar cache, Tier-0 Read-Only tool-call cache, LLM LoRA hot-swap (`POST /lora-adapters`) + `sd-server` TE/VAE residency, Per-machine micro-benchmark & auto-tune wizard, Chunked prefill tuning | Sub-ms structured output, rapid image iteration, automatic per-PC optimal tuning |
| **Wave 5** | `fleet/host-prompt-cache-hybrid` | Semantic response cache (strictly opt-in), Multi-GPU `--spec-draft-device` / draft models, AMD Ryzen AI XDNA 2 NPU prefill + iGPU decode (Lemonade / ONNX Runtime GenAI) | Maximum decode speed & low-power NPU hybrid execution |

---

## 4. Feedback & Learning

Following the fleet-wide **Feedback & learning** standard:
1. **Local-First Self-Improvement (Default, Strictly On-Device):**
   - Host records per-model, per-hardware-fingerprint cache and tuning outcomes locally inside `<DataDirectory>\prompt-cache\learning.json` (never prompt text, never file paths):
     - Observed `ttft_cached_ms` vs `ttft_cold_ms`, `cache_hit_ratio`, NVMe save/restore throughput (`MB/s`), `--cache-reuse` shift failures, and `-fa` / `q8_0` OOM or shader fallbacks.
     - Automatically disables `--cache-reuse` or `-fa` on a specific `(model_id, driver_version)` if an engine error occurs, and feeds measured restore/prefill speeds into `SlotAffinityRouter` and `PlacementPlanner` ETA predictions.
   - All local learning state is **viewable and clearable** in **Settings > Feedback & learning** (and wiped on **Clear all**).
2. **Global & Contextual Feedback Entry:**
   - Settings > Cache & Storage and Host Dashboard include a subtle **"Report cache or speed issue"** action opening the existing Sentry user-feedback dialog (`CrashReporting` / `CrashScrubber`) with optional own-HWND screenshot (`PrintWindow`) and preview.
   - Developer telemetry remains **strictly opt-in**, scrubbed of all text, filenames, conversation IDs, and hashes (only coarse GPU vendor, engine build tag, hit-ratio bucket, and fixed error codes).

---

## 5. Store vs Personal & Personal Build

### 5.1 Distribution Matrix

| Capability | Microsoft Store Build (`Store`) | Personal Build (`PersonalBuild`) | Rationale |
|---|---|---|---|
| Persistent KV cache (`--slot-save-path`, LRU, DPAPI + ChaCha20-Poly1305) | **Yes** | **Yes** | 100% local MIT `llama.cpp` + standard .NET cryptography (`ChaCha20Poly1305` + `ProtectedData`). |
| `--cache-reuse`, `cache.pin`/`unpin`, Affinity routing, Telemetry | **Yes** | **Yes** | Pure Host orchestration and MIT `llama.cpp` server features. |
| `-fa`, `q8_0`/`q4_0` KV quant, `ngram-mod`, `--moe-cache-mib`, `--load-mode none/dio` | **Yes** | **Yes** | Standard MIT `llama.cpp` runtime flags, zero privileged drivers. |
| Embedding / Reranker / Grammar / Vision (`mmproj`) / Tier-0 Tool caches | **Yes** | **Yes** | Strictly local read-only caches gated by `Portal.Permissions`. |
| XDNA 2 NPU Hybrid (Lemonade `Apache-2.0` + ONNX `MIT`) | **Yes** (connects if user has NPU driver) | **Yes** | No proprietary AMD EULA binaries bundled in MSIX. |
| `mlock` / Working-Set Pinning Overrides (`--load-mode mlock`, >60% RAM lock) | **No** (hidden/disabled) | **Yes** (opt-in + warning) | Aggressive process working-set locking can starve DWM/OS stability and violate Store reliability guidelines. |
| Non-Commercial Draft Models / Base Diffusion Weights (`FLUX.1-dev`, NC LoRAs) | **No** (`CatalogueLicenceFilter`) | **Yes** | Store builds allow commercially clean (`CommercialOk == true`) models only. |
| Experimental CUDA-on-AMD (`ZLUDA`) KV/Model Paths & External TensorRT-LLM Add-on | **No** | **Yes** (opt-in warning) | NVIDIA CUDA EULA translation restriction & third-party runtime terms (`docs/specs/gpu-vendors.md` §5.1). |
| Raw Unscrubbed KV / Timing Diagnostic Dump (`prompt-cache\debug\`) | **No** | **Yes** (explicit user trigger) | Store builds never expose raw KV/slot diagnostic dumps to avoid accidental sensitive memory capture. |

### 5.2 Personal Build (`PersonalBuild` Standing Rule)

Features marked **Personal build** above MUST be compiled/gated behind the existing `PersonalBuild` build flavour (`!BuildFlavour.IsStoreBuild` / MSBuild `PersonalBuild=true` constant) and **never** appear or execute in Microsoft Store MSIX packages:
- **Pinned Memory Lock (`mlock`):** Exposes `--load-mode mlock` / `mmap+mlock` toggle in Settings > Performance > Advanced (guarded by explicit stability warning and automatic `VirtualLock` failure fallback).
- **Non-Commercial Speculative Drafts & Diffusion Caches:** Allows pairing non-commercial (`CommercialOk == false`) GGUF draft models and non-commercial LoRA/diffusion checkpoints in local caching and hot-swap pipelines.
- **External / Experimental Backend Caching:** Enables caching/routing hooks for user-installed ZLUDA or external TensorRT-LLM engines (never bundled in Store MSIX).
- **Developer Cache Inspector / Export:** Local diagnostic export of slot state, prefix radix tree layout, and per-layer timing traces (`counts & hashes only` by default; explicit opt-in debug dump strictly in `PersonalBuild`).

---

## 6. UI, Accessibility & 20-Locale `.resw` Plan

All UI surfaces obey the **labels + tooltips only** rule (concise labels, numeric metrics with units, `ToolTipService.ToolTip`, and `AutomationProperties.Name` / `HelpText` — zero inline explanatory prose paragraphs).

### 6.1 Planned UI Surfaces
1. **Portal AI Host — `Settings > Storage & Cache` (or `Settings > Performance`):**
   - Toggle: `PromptCacheEnabledToggle` (`Persistent prompt cache`)
   - ComboBox/Slider: `PromptCacheCapBox` (`Maximum cache size`: Off, 2 GB, 5 GB, 10 GB, 20 GB, 50 GB)
   - Toggle: `PromptCacheEncryptToggle` (`Encrypt cached conversations on this PC`)
   - List: `PromptCacheAppsList` (App name, count, GB used — paired with per-app Clear button)
   - Action: `PromptCacheClearAllButton` (`Clear all` -> confirmation dialog)
2. **Portal AI Host — `DashboardPage`:**
   - Compact **`Cached`** badge on model rows (`Cached · 82%`) + tooltip (`Reused prompt tokens that skipped pre-reading`).
   - Per-model columns/cards: `Cache hit (%)`, `Cached tokens`, `KV disk size`, `Median TTFT (ms)`.
3. **AI Portal — Assistant Message Info Pill:**
   - Compact **`Cached`** chip on message metadata bar (`Cached 93%`) with tooltip/flyout showing Prompt tokens, Cached tokens, Hit ratio, TTFT (ms), and Source (`In memory` / `Restored from disk` / `Partial reuse`).

### 6.2 20-Locale `.resw` Middle-Block Rule
All new resource keys must be added across all **20 shipped locales** in `src/PortalAIHost.App/Strings/<locale>/Resources.resw` (and corresponding `AIPortal` `.resw` files when AI Portal message-info UI is wired):
`ar-SA`, `de-DE`, `en-US`, `es-ES`, `fr-FR`, `hi-IN`, `id-ID`, `it-IT`, `ja-JP`, `ko-KR`, `nl-NL`, `pl-PL`, `pt-BR`, `ru-RU`, `sv-SE`, `th-TH`, `tr-TR`, `vi-VN`, `zh-Hans`, `zh-Hant`.
- **Middle-block rule:** Insert new `<data>` entries inside the middle block of existing `<data>` elements (never before `<resheader>` and never after `</root>`), UTF-8 without BOM, valid XML (`</root>` count == 1).

| Resource Key (`en-US` Source) | Value | Control / Accessibility Role |
|---|---|---|
| `SettingsPromptCache.Header` | `Prompt cache` | Settings section header |
| `SettingsPromptCacheToggle.Header` | `Save conversation cache on this PC` | `ToggleSwitch` header + `AutomationProperties.Name` |
| `SettingsPromptCacheToggle.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip` | `Reopens long chats and documents faster by keeping processed context on this PC.` | Tooltip + `HelpText` |
| `SettingsPromptCacheCap.Header` | `Maximum cache size` | `ComboBox` header |
| `SettingsPromptCacheEncrypt.Header` | `Encrypt cache on this PC` | `ToggleSwitch` header |
| `SettingsPromptCacheEncrypt.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip` | `Protects saved cache files with your Windows account key.` | Tooltip + `HelpText` |
| `SettingsPromptCacheClearBtn.Content` | `Clear all` | Button label |
| `SettingsPromptCacheClearBtn.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name` | `Clear all prompt cache files` | Screen-reader name |
| `SettingsPromptCacheAppRow` | `{0} · {1} cached · {2}` | Per-app usage row (`App`, `Count`, `Size`) |
| `DashboardCachedBadge` | `Cached` | Compact Dashboard pill |
| `DashboardCachedStat` | `Cached · {0}%` | Model row stat badge |
| `DashboardCachedTip` | `{0} prompt tokens reused out of {1} ({2}% hit rate)` | Accessible tooltip |
| `MsgInfoCachedPill` | `Cached {0}%` | AI Portal per-message pill (`ASSUMPTION` mirrored key) |
| `MsgInfoCachedTip` | `Reused {0} of {1} prompt tokens · First token in {2} ms ({3})` | AI Portal message info tooltip |

---

## 7. Destructive-Code Gate & Offline xUnit Test Plan

### 7.1 Destructive-Code Safety Invariants
Because persistent prompt caching writes and deletes `.kvbin` files, all file-mutation paths MUST enforce:
1. **Strict Root Containment:** Every write, read, and delete resolves `Path.GetFullPath(target)` and verifies it is strictly a child of `Path.GetFullPath(PromptCacheRoot)` inside `<DataDirectory>\prompt-cache\`.
2. **Reparse-Point & Link Rejection:** Check `FileAttributes.ReparsePoint` and `FileInfo.LinkTarget is not null` before any delete or read; abort immediately if true.
3. **Top-Level Whitelist Deletion:** Eviction, `Forget`, and `Clear all` operate with `SearchOption.TopDirectoryOnly` inside `blobs\` / `slots\`, matching regex `^[a-f0-9]{32,64}\.kvbin(\.enc)?$` (never recursive `Directory.Delete(root, true)` over parent folders).
4. **Atomic Manifest Writes:** `cache-index.json` uses `AtomicFile.Write` with `.bak` recovery (never `FileMode.Truncate` directly on the live manifest).
5. **Coordinator Audit List:** Every `File.Delete` / `File.Move` (`overwrite: true`) / `Directory.Delete` introduced in implementation PRs must be enumerated in the branch's gate report under `status/gates/`.

### 7.2 Offline xUnit Test Plan (`Portal.AiHost.Core.Tests`, `Portal.AiHost.Engine.Tests`, `Portal.AiHost.Server.Tests`, `PortalAIHost.App.Tests`)

All tests run 100% offline using `FakeEngineSupervisor`, `TimeProvider` (`FakeTimeProvider`), and isolated `%TEMP%` roots with `.portal-ai-host-test-root`:

1. **Composite Key & Invalidation (`PromptCacheKeyTests`):**
   - Verify changing any single dimension (`model_id`, `quant`, `kv_type_k/v`, `context_per_slot`, `backend_arch_tag`, `engine_version_tag`, `chat_template_hash`, `tokenizer_hash`, `system_prefix_hash`) produces a distinct `CacheEntryKey`.
   - Verify stale entries for the same `scope_id` are invalidated without touching other scopes or external files.
2. **Disk Budget & Deterministic LRU Eviction (`PromptCacheStoreTests`):**
   - Enforce `PromptCacheMaxBytes`: insert entries A (`t=0`), B (`t=10`), C (`t=20`); hit A at `t=30`; insert D exceeding budget -> verify **B** is evicted first, A and C survive.
   - Verify tie-breaking by `CreatedUtc` then `EntryId`.
   - Verify pinned entries are skipped by LRU and capped at `50%` of `PromptCacheMaxBytes`.
   - Verify path-traversal (`..\`), symlinks/reparse points, and non-matching filenames are rejected and never deleted.
3. **Slot Save/Restore & Partial Reuse (`LlamaServerSlotCacheTests`):**
   - Verify `LlamaServerArgs.Build` emits `--slot-save-path`, `--cache-reuse`, `-fa`, `-ctk`/`-ctv`, `--moe-cache-mib`, `--load-mode`, and `--spec-type` consistently and still satisfies `AssertLoopbackOnly`.
   - With `FakeEngineSupervisor`, verify save-before-evict on batch preemption, restore-on-reopen after simulated restart, and clean fallback if `action=restore` returns HTTP 404/error.
4. **Pinned Prefixes & `Portal.Permissions` (`PromptCachePinTests`):**
   - Verify `POST /host/cache/pin` and `unpin` enforce auth, `AppControls.Paused`, `Portal.Permissions` capability check, per-app quota (`429`), and strict cross-app isolation (App B cannot access/list App A's pins).
   - Verify `Child` / `KidsPortal` profile enforces tight pin cap.
5. **Cache-Aware Scheduling (`SlotAffinityRouterTests`):**
   - Verify incoming request routes to the idle slot with longest matching prefix (`id_slot` passed).
   - Verify `Batch` job never evicts an idle `Interactive` slot without first triggering `action=save` (or picking a cold/batch slot).
6. **Telemetry & Contracts (`PromptCacheTelemetryTests`):**
   - Verify `Usage.PromptTokensDetails.CachedTokens`, `CacheHitRatio`, `TimeToFirstTokenMs`, `CacheSource`, and `X-Portal-Cached-*` headers serialize/deserialize cleanly via `AiHostJsonContext` (NativeAOT-safe, zero reflection).
7. **Encryption, Temporary Chat & Wipe (`PromptCachePrivacyTests`):**
   - Verify `EncryptPromptCacheAtRest = true` encrypts `.kvbin.enc` with DPAPI-sealed key + `ChaCha20Poly1305` (plaintext bytes absent on disk, tamper fails closed, temp decrypted file wiped in `finally`).
   - Verify `X-Portal-Cache-Mode: ephemeral` writes zero files to disk and emits `?action=erase`.
   - Verify `DELETE /host/cache/scope/{id}` and `cache.clear` wipe matching blobs and rotate `cache.key` on Clear All.
8. **Localization & UI Tests (`PromptCacheResourceTests`):**
   - Verify all 20 `Resources.resw` files parse as valid UTF-8 XML without BOM, have exactly one `</root>`, and maintain 100% key and placeholder parity with `en-US`.

---

## 8. `ASSUMPTION` Register

| # | Area | `ASSUMPTION` to Confirm During Implementation |
|---|---|---|
| 1 | `llama-server b12600` JSON payloads | Verify exact JSON field names returned by `b12600` `GET /slots` (`n_past` / `id_task`) and `/v1/chat/completions` (`timings.cache_n`, `usage.prompt_tokens_details.cached_tokens`) against the bundled binary in Wave 1. |
| 2 | Default disk cap & min token thresholds | Defaults `PromptCacheMaxBytes = clamp(10% free, 1 GiB, 64 GiB)` (`16 GiB` cap), `MinPersistTokens = 512`, `MinRestoreTokens = 256`, `50%` pinned disk share, and `25%` per-app pin quota are initial tuning baselines. |
| 3 | `--cache-reuse 256` & hybrid models | Verify which catalogue chat architectures (`Qwen3`, `Llama`, hybrid SSM/SWA models) cleanly support KV shifting without perplexity drift; disable `--cache-reuse` on unsupported architectures. |
| 4 | Encrypted `.kvbin` staging | Verify whether `llama-server` supports named pipe/fd paths or strictly regular files under `--slot-save-path`; if regular files only, keep decrypted staging strictly transient inside `<DataDirectory>\prompt-cache\slots\` and wipe immediately after save/restore. |
| 5 | Strix Halo `--load-mode none` vs `auto` | Benchmark `--load-mode auto` (`mmap`) vs `none` (`no-mmap`) vs `dio` on 128 GB Strix Halo (`gfx1151`) under real desktop multitasking before flipping the default for Large Model Mode. |
| 6 | Expected speedup ranges | All tok/s and TTFT speedup ranges (`40–85%` edit reuse, `1.4–2.5x` speculative, `< 300 ms` voice, `40–70%` `sd-server`) are `ASSUMPTION` targets to be replaced by real measured data in `docs/benchmarks/`. |
