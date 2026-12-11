# Portal AI Host — Unified Training & Per-Project Learning Architecture (`training`)

- **Status:** Draft v1.0 (Spec-First — coordinator review required before implementation)
- **Target Repo:** `PortalAIHost` (`docs/specs/training.md`)
- **Spec Branch:** `fleet/host-spec-training`
- **Signed Catalogue Rule:** This specification and its future implementation waves **never** modify `catalogue/catalogue-gen.json`, `catalogue/catalogue.json`, `catalogue/catalogue-upscale.json`, or their `.sig` signature files.
- **Assumption Convention:** Every unconfirmed threshold, runtime timing estimate, hardware limit, or future contract detail is explicitly marked `ASSUMPTION`.
- **Privacy & Placeholder Convention:** All examples and test fixtures use placeholder names (`"Client A"`, `"Client B"`, `"Project Alpha"`, `"Person A"`, `"Person B"`, `"Milo"`). No real client paths, real names, LAN IPs, or credentials appear anywhere in this document.

---

## 1. Purpose, Grounding & Unification

Today, local learning and fine-tuning across the Portal Windows fleet are designed across separate feature specifications:

| Existing Spec / Component | Verified Location | What It Covers Today | Unified Role Under `training` |
|---|---|---|---|
| **Wave C LoRA Training (`host-train-lora`)** | `docs/specs/host-train-lora.md` | 10–50 image Style/Object/Character LoRA training, read-only source copy, `consent-audit.jsonl`, `fleet/host-lora` `.lora.json` sidecars | Becomes the image/video adapter path inside **Tier 4** (`train.job.*` + `train.adapter.*`). |
| **Wave B Overnight Queue (`host-overnight-queue`)** | `docs/specs/host-overnight-queue.md` | `UnattendedBatchScheduler`, `BatchSchedulePolicy`, `OvernightQueueService`, `ISleepBlocker` (`try/finally` release), gaming/battery ease-off, Morning Report | Orchestrates **Tier 3/4** unattended and overnight training jobs safely. |
| **Wave F Arena (`host-arena`)** | `docs/specs/host-arena.md` | Side-by-side chat/image comparison, blind A/B reveal-after-vote, local Elo/win-rate ledger, non-silent default promotion | Evaluates **Tier 4** trained adapters against base or prior versions before promotion. |
| **Wave A Local Folder RAG (`host-local-rag`)** | `docs/specs/host-local-rag.md` | `rag.db` (SQLCipher + DPAPI `rag.key`), FTS5 + int8 vectors, read-only OneDrive-safe ingestion, `rag_feedback` | Powers **Tier 2** (`project` / `app` / `user` knowledge retrieval). |
| **Model Negotiation (`model-negotiation`)** | `docs/specs/model-negotiation.md` | `POST /host/models/negotiate`, `ModelLease`, Amendment 2 download consent, 50 GB disk floor, `kid_safe`, `ModelResidencyPool` | Negotiates frozen base embedders, trainer capability checks, and `ModelLease` memory protection. |
| **Shared Photos & People (`portal-photos-shared`)** | `docs/specs/portal-photos-shared.md` | `Portal.Photos`, SQLCipher `people.db`, `face_exclusions`, `face_feedback`, `threshold_override`, `PeopleRead` permission gate | Shares opt-in People/Pet memory and Tier-3 matching heads across `PhotosPortal`, `Home`, and `FilesPortal`. |
| **GPU Vendors (`gpu-vendors`)** | `docs/specs/gpu-vendors.md` | DXGI/NVML/ROCm/XDNA 2 probe, Strix Halo `gfx1151` Windows ROCm nightlies, Large Model Mode, NVIDIA `UNTESTED` gate | Defines exact hardware execution paths for Tiers 1–4 across AMD and NVIDIA. |
| **Permissions (`Portal.Permissions`)** | `../docs/specs/ai-permissions.md` | 10+ `ToolCapability` enums, `Deny -> Ask -> Allow`, scoped TTL grants, Tier-3 `AlwaysAsk`, `Child` lockouts | Gates cross-app `user` scope sharing, promotions, raw-pack exports, and destructive scope resets. |
| **App Learning Loops** | `Takeoff` (`takeoff-ai-recognition.md`), `OandMPortal` (`SPEC.md`), `PhotosPortal` (`photos-portal.md`), `Home` (`home.md`) | Symbol prototype/negative banks, O&M tag aliases, cat/person re-ID, search/caption calibration | Standardized onto the four scopes (`project -> app -> user -> base`) and unified `train.*` APIs. |

This specification defines **one unified, local-first learning and training architecture** hosted by **Portal AI Host** (`127.0.0.1`) serving all Portal Windows applications without duplicating datasets, schedulers, permission checks, or safety gates.

---

## 2. Learning Tiers (Cheapest to Heaviest)

Every learning signal routes to the **cheapest tier capable of solving the task accurately**, escalating to heavier tiers only when runtime memory, retrieval, or lightweight heads cannot capture the pattern.

| Tier | Name | Compute & Latency | Storage Artifact | Base Weights Mutated? | Store Build (`STORE_BUILD`) | `PersonalBuild` |
|---|---|---|---|---|---|---|
| **(a)** | **Instant memory** | Zero training; `< 10 ms` update & retrieval | SQLite / SQLCipher rows (prototypes, hard negatives, aliases, preferences) | No | **Included** | **Included** |
| **(b)** | **RAG / project knowledge** | Embedding pass only (batch-friendly, incremental by chunk hash) | `rag.db` (`chunk`, `chunk_fts`, int8 vectors) | No | **Included** | **Included** |
| **(c)** | **Small heads / classifiers on frozen embeddings** | Seconds on CPU, DirectML, or XDNA 2 NPU | Linear / MLP / SVM weights (`.head.onnx` or `.head.json`, `< 5 MB`) | No (base encoder frozen) | **Included** | **Included** |
| **(d)** | **LoRA / QLoRA fine-tunes** | Minutes to hours; overnight Host queue on GPU / unified memory | Adapter weights (`.safetensors` / `.gguf` LoRA + `.lora.json`) | No (base weights read-only; hot-swapped at inference) | **Excluded** (pending §7.4 exit gate) | **Included** |
| **(e)** | **Full or continued pre-training** | **Out of scope** | N/A | N/A | **Excluded** | **Excluded** |

### 2.1 Tier (a) — Instant Memory (Zero Training)
- **What it stores:** User corrections, confirmed examples, hard negatives (`"Not this person"`, rejected symbol crops, false-alarm motion frames), lexical aliases (`"AHU_G01" -> "AHU-01"`), custom vocabulary/names, sorting rules, and bounded threshold nudges (`threshold_override` in `[-0.08, +0.08]`).
- **How it works at runtime:**
  1. Deterministic pre-passes (exact tag aliases, exclusion pairs, file-routing rules) execute *before* model inference.
  2. Nearest-prototype cosine similarity and hard-negative margin penalties adjust detection scores immediately (`S_pos - beta * S_neg`).
  3. Up to `K` (default `3–5`, `ASSUMPTION`) recent scope-matched corrections inject as few-shot context hints into chat/classification prompts.
- **When used:** First-line response to **every** thumbs-down, relabel, accept, reject, or `"Add missed"` action across all 9 apps. Takes effect on the very next frame, page, or turn with zero GPU queue wait.

### 2.2 Tier (b) — RAG / Project Knowledge (`host-local-rag`)
- **What it stores:** Chunked documents, PDF page/clause coordinates, line ranges, FTS5 full-text tokens, and int8-quantised embeddings inside Host's SQLCipher `rag.db` (`host-local-rag.md`).
- **How it works at runtime:** Hybrid vector + BM25 + clause-boost Reciprocal Rank Fusion (`RRF`) retrieves grounded passages with mandatory file/page/clause citations; `rag_feedback` adjusts per-chunk ranking bonuses (`b_fb`) locally.
- **When used:** Grounding answers in large, changing document sets — O&M handover manuals, engineering standards, AI Portal Work Projects, meeting transcript archives, or domain glossaries — where factual provenance matters more than style adaptation.

### 2.3 Tier (c) — Small Heads / Classifiers on Frozen Embeddings (Seconds to Train)
- **What it stores:** Compact supervised heads — regularized logistic regression, linear/cosine margin classifiers, prototype-weighted k-NN/SVM boundaries, or 1–2 layer MLPs (`<= 2M` parameters `ASSUMPTION`) — fitted exclusively over **frozen** embeddings extracted by Host vision, audio, or text backbones (`SigLIP 2`, `DINOv2`, face/pet embeddings, acoustic embeddings).
- **How it works at runtime:**
  - Trains in **1–15 seconds** (`ASSUMPTION`) in-process using .NET 10 SIMD / ONNX Runtime / lightweight matrix solvers — **zero Python or PyTorch download required**, making Tier (c) **100% Microsoft Store-safe**.
  - At inference, Host (or the client via `Portal.AiHost.Client`) extracts frozen backbone embeddings once (caching them per asset/crop) and runs the small head in `< 2 ms`.
- **When used:** Discriminating visually or semantically close classes once `>= 5` labelled examples and hard negatives exist: Takeoff custom symbol variants (`DL-A` vs `DL-A-EM`), Home pet re-ID (`"Milo"` vs `"Intruder cat"`), PhotosPortal cleanup/scene classification, or FilesPortal smart sorting categories.

### 2.4 Tier (d) — LoRA / QLoRA Fine-Tunes (Overnight Host Queue)
- **What it stores:** Rank-bounded Low-Rank Adaptation (`LoRA` / `QLoRA`) weight deltas stored alongside immutable base models in `<hostModelsFolder>\loras\` or scoped `<DataRoot>\training\adapters\`, exported as `.safetensors` (image/video/vision) or `.gguf` LoRA adapters (chat/language models) with `.lora.json` metadata sidecars.
- **Modalities supported:**
  1. **Image & Video LoRAs:** Style, object, cast/character consistency (`SDXL`, `FLUX`, `Qwen-Image`, `Wan 2.1/2.2`, `LTX` where licence permits) building on `host-train-lora.md`.
  2. **Chat / Language Model LoRAs:** Domain formatting, O&M/client house style, writing voice, transcript summarization structure (`ModelKinds.Chat` models such as `Qwen3` / `Llama` exported to GGUF LoRA for hot-swap in `llama-server`).
  3. **Vision-Language (`VLM`) & Speech LoRAs (`ASSUMPTION`):** Adapter tuning on `Qwen3-VL` projection/attention layers for scanned form/legend layouts or `Whisper` LoRA adapters for specialized technical accents/jargon.
- **When used:** Only when Tiers (a)–(c) are insufficient — typically `>= 10–50` curated image examples (visual style/object) or `>= 50–200` curated input/output pairs (`ASSUMPTION`, writing style, structured templates, accent adaptation) — and queued to run overnight / on AC power via `OvernightQueueService`.

### 2.5 Tier (e) — Full or Continued Pre-Training (Explicitly Out of Scope)
Full-parameter fine-tuning and continued pre-training of foundation models are **permanently out of scope** in Portal AI Host for four technical and safety reasons:
1. **Memory & Hardware Impossibility on Consumer PCs:** Full AdamW optimizer states, gradients, and master FP32 weights require roughly **12–16×** the base parameter memory (e.g., an 8B model demands `~100–130 GB` before batch activations, exceeding discrete `8–24 GB` GPUs and saturating even a `128 GB` Strix Halo unified pool; 30B–70B models cannot fit at all).
2. **Compute & Thermal Budget:** Meaningful continued pre-training requires thousands of GPU-hours, causing severe laptop thermal throttling, fan noise, and multi-day energy draw incompatible with overnight desktop scheduling.
3. **Catastrophic Forgetting & Safety Regression:** Mutating all base weights degrades general reasoning, breaks structured `json_schema` / tool-calling reliability, and can silently erode `kid_safe` content boundaries across every app on the PC.
4. **Immutability, Integrity & Licensing:** Portal AI Host treats every downloaded base model as an immutable, hash-verified artifact. Modifying base weights breaks catalogue verification, precludes per-project hot-swapping, and violates model redistribution/provenance boundaries. Adapters keep base weights **read-only and untouched**.

---

## 3. Hierarchical Scopes & Strict Cross-Client Isolation

### 3.1 Four Scopes & Resolution Precedence

Every learned artifact (Tier (a) memory row, Tier (b) RAG index, Tier (c) classifier head, Tier (d) LoRA adapter) is tagged with an explicit `(scope_kind, scope_id)` pair:

| Scope Level | `scope_kind` | Example `scope_id` | Owned By | Typical Contents |
|---|---|---|---|---|
| **1 (Narrowest)** | `project` | `proj_takeoff_riverside`, `proj_oandm_clientA` | Specific client job, manual, film, or folder project | Project-specific symbols, tag aliases, client house style, project RAG docs, project LoRA |
| **2** | `app` | `takeoff`, `oandmportal`, `aiportal`, `home`, `photosportal`, `studioportal`, `voiceportal`, `meetingportal`, `filesportal` | One Portal application | App-wide default workflows, personal symbol library, app preferences |
| **3** | `user` | `user_local_default` (Windows profile) | PC owner via Host broker | Cross-app shared People/Pets (`Portal.Photos`), shared vocabulary/jargon, shared writing preferences |
| **4 (Broadest)** | `base` | `catalogue_default` | Signed Host catalogue & frozen base models | Immutable base weights, default thresholds, system prompts |

**Deterministic Resolution Chain (`project -> app -> user -> base`):**
1. **Lookup order:** When an app issues an inference, retrieval, or classification request carrying `(app_id, project_id?)`, Host resolves active learning layers strictly from narrowest to broadest: `project` -> `app` -> `user` -> `base`.
2. **Override & composition rules:**
   - **Hard negatives & exclusions:** A rejection or exclusion (`face_exclusions`, symbol hard negative) at a narrower scope (`project`) **always** overrides positive matches inherited from `app` or `user`.
   - **Classifier heads & LoRAs:** The narrowest qualified active adapter/head (`project` over `app` over `user`) binds to the request; optional stacked LoRAs (`user` style + `project` glossary `ASSUMPTION`) are allowed only where the runtime backend supports multi-LoRA scaling cleanly, otherwise narrowest-wins applies deterministically.
   - **Cross-app `user` gating:** The `user` scope is **never** read automatically by an app; the calling app must hold an active `Portal.Permissions` grant (`ai-permissions.md`, §8.3) for the exact sub-scope requested (e.g., `PeopleRead` or `UserGlossaryRead`).

### 3.2 Strict Cross-Client Isolation Invariant

> **HARD INVARIANT — ZERO CROSS-CLIENT CONTAMINATION:**
> Data captured inside `project:A` (Client A's drawings, O&M manuals, supplier datasheets, client emails, meeting transcripts, or style examples) **NEVER** trains, seeds, or enters `project:B`, `app`, or `user` scopes automatically.

- **Physical & Logical Partitioning:**
  - Each `project` scope stores its dataset rows, embeddings, classifier heads, and LoRA weights under `<DataRoot>\training\scopes\project\<project_id>\` (with `project_id` indexed in SQLCipher `training.db` and `rag.db`).
  - Training job builders enforce a strict query predicate `WHERE scope_kind = @kind AND scope_id = @id`; mixing rows across distinct `project_id`s is rejected at the service boundary (`cross_scope_violation`).
- **Explicit Promotion Gate (`project -> app` or `project -> user`):**
  - Moving a generally useful artifact out of a client project (e.g., promoting a generic manufacturer symbol `"Downlight type A"` into the user's personal library, or saving a reusable BSRIA checklist rule to `OandMPortal` app scope) requires an **explicit user confirmation action** (such as ticking `[x] Save to my library` or clicking **`Promote to App / User Library…`**).
  - Promotion creates a **sanitized copy** (stripping client project name, document paths, and raw client metadata unless explicitly chosen) and logs `{ source_scope, target_scope, item_id, user_confirmed: true, utc }`.

### 3.3 Signed Export / Import of a Project's Learned Pack (`.portallearn`)

Users frequently need to move a trained project setup to another PC or share a non-sensitive recognition/template pack with a colleague:

1. **Bundle Format (`<slug>-<YYYYMMDD>.portallearn`):**
   - Non-overwriting ZIP container written via `AtomicFile.UniquePath` (never overwrites existing files).
   - Contains `manifest.json`, `manifest.sig`, `adapters/` (Tier-4 `.safetensors` / `.gguf` LoRA + `.lora.json`), `heads/` (Tier-3 `.head.onnx` / linear weights), and `rules/` (Tier-1 aliases, threshold deltas, non-raw centroids).
2. **Exclude-Raw-Data Default (`include_raw_examples = false`):**
   - By default, `.portallearn` exports **zero raw training examples** — no client PDFs, drawing crops, photos, voice clips, or source document excerpts.
   - An explicit, unchecked-by-default checkbox **`Include raw training examples`** must be ticked (with a clear warning: *"Raw examples may contain client drawings or personal content"*) to bundle dataset items.
   - **Biometric hard block:** Raw face images/embeddings (`PeopleStore`) and raw voice cloning samples are **never** included in shareable `.portallearn` packs (`ASSUMPTION`: full-PC encrypted backup handles personal restoration separately); `Child` profiles disable raw export completely.
3. **Signing & Safe Import Verification:**
   - **Signing:** Export generates a deterministic SHA-256 hash table of every entry inside `manifest.json` and signs `manifest.json` locally using an Ed25519 keypair stored in Windows Credential Manager / DPAPI (`manifest.sig` `ASSUMPTION`: supports local user-key self-signing for PC migration and optional verified publisher/team key trust for colleague packs).
   - **Import Gate:** On import, Host verifies ZIP path-traversal safety (`PathGuard`), validates `manifest.sig` and SHA-256 hashes, checks base-model compatibility (`base_model_id`, `embedding_model_id`, `dim`) and Store licence compliance, shows a structured preview (`"Import 1 LoRA + 4 symbol heads into Project Beta (0 raw files)"`), and writes strictly into the user-selected target scope without overwriting existing versions.

---

## 4. Data Pipeline

```text
[App Feedback / Correction]  (train.capture; skipped if Learning=Off or TemporaryChat)
           │
           ▼
[1. Ingestion & Consent Tagging]  -> Validates licence, PII scrub option, face/voice consent
           │
           ▼
[2. Dataset Store & Viewer]       -> Inspect, Edit, Delete, Exact SHA-256 + Near-Dedupe
           │
           ▼
[3. Stratified Group Split]       -> Reproducible Train / Val / Hold-out (no burst/page leak)
           │
           ▼
[4. Scoped Training Workspace]    -> Read-only copy into Host training/work/<job_id>/dataset/
```

### 4.1 Ingestion from Fleet Feedback (`feedback-everywhere`)
`train.capture` accepts normalized `TrainingCaptureEvent` records from every Portal app:
- **Signal types:** `thumbs_up`, `thumbs_down`, `accept`, `reject` (hard negative), `relabel` (hard negative on old class + positive on new class), `add_missed`, `edit_output` (user-corrected caption, summary, translation, or classification), and `preference_override`.
- **Bypass rules:** Events originating inside a `TemporaryChatSession` (`ai-permissions.md` §4.2) or when the scope's `"Learning"` toggle is `Off` are **dropped before persistence** (returning `captured: false, reason: "learning_disabled"`).

### 4.2 Dataset Viewer, Edit, Delete & Deduplication
Exposed in Host's **Learning** page (and linked from each app's `"What it learned"` panel):
- **Inspect & Edit:** Lists items per `(scope_kind, scope_id)` with input thumbnail/snippet preview, target label/output, capture source (`app_id`, `signal_type`, `utc`), split tag (`train`/`val`), PII-scrubbed status, and consent badge. Users can edit labels/captions or toggle item inclusion.
- **Delete:** Single-item or filtered multi-select deletion runs inside SQLCipher `training.db` (`PRAGMA secure_delete=ON`) and Host's owned `training/datasets/` directory only, never touching user source files.
- **Exact & Near Deduplication (`train.dataset.dedupe`):**
  - **Exact:** `SHA-256` content hash blocks duplicate captures of the identical crop/text pair.
  - **Near-duplicate:**
    - *Images/crops:* 64-bit `dHash` Hamming distance `<= 6` (`ASSUMPTION`, matching `Portal.Photos`) or cosine similarity `>= 0.96` on frozen embeddings.
    - *Text/pairs:* Normalized whitespace/case hash + token Jaccard / embedding cosine `>= 0.96` (`ASSUMPTION`).
  - Near-duplicates are flagged in the viewer and collapsed automatically (keeping the latest user-verified correction) so repeated clicks neither bias gradients nor leak across train/validation splits.

### 4.3 Automatic Stratified Train / Validation Split
Before any Tier-3 or Tier-4 training run, `DatasetSplitter` assigns deterministic split tags (`train` vs `val`) using a seeded PRNG (`split_seed` saved per dataset version):
- **Default ratio:** `80% train / 20% val` when `N >= 25` (`ASSUMPTION`); for compact `10–24` sample datasets, reserves `max(3, floor(N * 0.20))` stratified validation examples (or runs deterministic 5-fold cross-validation in Tier-3 so every small dataset still receives an honest hold-out metric `ASSUMPTION`).
- **Stratification:** Preserves class/category proportions (`Downlight A`, `Exit Sign`, `Our cat`, `Intruder cat`, doc types) across `train` and `val`.
- **Group-aware anti-leakage:** Items sharing a `group_key` (same PDF page, same burst timestamp window `<= 2 s`, same conversation/document ID) are assigned atomically to the **same** split so validation scores reflect true generalization.

### 4.4 Optional PII Scrubbing & Mandatory Licence / Consent Flags
1. **Optional PII Scrubbing (`pii_scrub_enabled`):**
   - **Default (`ASSUMPTION`):** `true` for text/chat/transcript datasets (`AI Portal`, `MeetingPortal`, `VoicePortal`, `OandMPortal`); `false` for exact technical CAD/symbol datasets where alphanumeric part codes must remain verbatim.
   - Uses deterministic local regex + Luhn checks (`Portal.Permissions` zero-secret patterns + `TakeoffCrashRedactor` / `TranscriptRedactor` patterns) to mask email addresses, phone numbers, API keys/tokens, payment cards, IBANs, local Windows profile paths (`%USERPROFILE%\` -> `<USER_DIR>`), and optional person names (configurable) before writing staged training text.
2. **Mandatory Licence & Consent Flags (`ConsentAttestation`):**
   - Every dataset item records `source_licence` (`"user_owned"` | `"client_project"` | `"permissive_open"` | `"unknown"`), `contains_human_face` (`bool`), `contains_human_voice` (`bool`), and `consent_attested` (`bool`).
   - **Hard Biometric & Likeness Gate:** Any Tier-3 biometric enrolment (`vision.face.embed`) or Tier-4 job involving human faces (`Character` preset / `contains_human_face == true`) or voices (`contains_human_voice == true`, matching `DubPortal` `VoiceConsentAttestation`) **MUST** receive explicit, unchecked-by-default user confirmation:
     1. *"I own these examples or have explicit permission from every person shown or recorded."*
     2. *"Training stays 100% on this PC. Nothing is uploaded."*
   - Backend enforces `ConsentConfirmation` independently of the UI (`consent_required`); non-PII `consent-audit.jsonl` records only `{ jobId, utc, scopeKind, consentVersion, itemCount, accepted: true }` — zero paths, zero names, zero images.

---

## 5. Jobs, Scheduler, Budgets & Safe Checkpointing

### 5.1 Overnight / Idle / AC-Power Scheduler & Resource Limits
Training jobs extend `OvernightQueueService` (`host-overnight-queue.md`), `UnattendedBatchScheduler`, and `FairScheduler` (`training` scheduler kind, concurrency `= 1` GPU training slot):

- **Execution Triggers (Configurable on Host Learning Page):**
  - **Overnight window (default for Tier 4):** Configurable quiet hours (default `22:00`–`07:00` matching `BatchSchedulePolicy.DefaultOvernightStart/End`), evaluated via `TimeProvider`.
  - **When PC is idle:** `IIdleTimeProvider` (`GetLastInputInfo` >= `10 min` configurable `5–60 min`).
  - **On AC power only:** `PauseOnBattery = true` default on laptops; pauses immediately on battery transition.
  - **Run now (manual override):** Starts Tier-3 immediately (seconds) or starts Tier-4 immediately while still respecting gaming ease-off unless overridden.
- **Configurable GPU / VRAM & Power Limits:**
  - **VRAM/Unified Memory Cap:** Coordinates with Wave D `ModelResidencyPool` (default **70% of `EffectiveVramBytes`**, respecting Strix Halo `Large model mode` `16 GB` OS reserve). Unloads idle inference slots before launching Tier-4 training; never evicts active `ActiveRequests > 0` or `Pinned` inference sessions without yielding (`queued`).
  - **GPU Busy & Fullscreen Gaming Preemption:** Evaluates `EaseOffSensors.IsFullscreen()`, `GpuPressureTracker` (`HighGpuLoadThresholdPercent = 70%`), and `EaseOffLeases` every `3 s` (`AiHostRuntime.EaseOffPollInterval`). If triggered mid-job, signals checkpoint save at next step boundary, terminates trainer subprocess to release 100% VRAM, sets state `Paused (gaming / GPU)`, releases `ISleepBlocker`, and auto-resumes after `60 s` clear cooldown.
  - **Power / Thermal Profile (`ASSUMPTION`):** `Eco` (below-normal priority, reduced batch size / lower duty cycle on laptops), `Balanced` (default), or `Max` (full GPU throughput overnight).
- **Pause / Resume, Live Progress & ETA:**
  - States: `Queued` -> `Preparing` -> `Splitting` -> `Training` -> `Evaluating` -> `Completed` | `RejectedRegression` | `Paused` | `Cancelled` | `Failed`.
  - Live telemetry: current step/total, epoch, training loss, validation loss, peak VRAM/RAM, EWMA-calibrated ETA, and preview thumbnails (for image/video LoRAs).
  - Uses `ISleepBlocker` (`try/finally` invariant from `host-overnight-queue.md` §4.2) **only** while actively executing a job (`ES_CONTINUOUS | ES_SYSTEM_REQUIRED` — display still turns off; PC sleeps immediately when paused or done).

### 5.2 Pre-Launch Energy, Time & Disk-Space Estimate + Disk Budget Guard
Before `train.job.create` accepts a Tier-4 (or large Tier-3) job, Host runs `TrainingPreflightEstimator`:
- **Estimates returned to UI & API:**
  - `estimated_duration_sec` (calibrated from hardware profile + observed local step throughput)
  - `estimated_vram_bytes` & `estimated_ram_bytes` (`PlacementPlanner`)
  - `estimated_disk_bytes` (staged dataset copy + rolling checkpoints + final adapter)
  - `estimated_energy_class` (`"Low (< 5 Wh)"`, `"Moderate (5–40 Wh)"`, `"High (> 40 Wh — AC recommended)"` `ASSUMPTION`, derived from package TDP × duration)
- **Disk Budget Guard:**
  - Enforces the `model-negotiation.md` §4.3 reserve: `driveFreeBytes >= estimated_disk_bytes + safetyMargin (25%) + settings.MinFreeDiskBytes (default 50 GB)`.
  - If insufficient space, blocks launch with `low_disk` and actionable suggestions (`"Free 12.4 GB or clean old training workspaces"`) — **never** deletes user models or existing adapters automatically.

### 5.3 Resumable Checkpoints & Safe Cancel (Work-Dir Containment)
- **Resumable Checkpoints:** Tier-4 trainers save resumable state (`optimizer.pt` / adapter state + step metadata) inside `<HostDataRoot>\training\work\<job_id>\checkpoints\` every `N` steps (e.g., `200` steps `ASSUMPTION`) and on cooperative pause. Retaining only the latest `2` rolling checkpoints bounds disk growth.
- **Safe Cancel:**
  - Cancelling invokes Windows Job Object termination (`JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`) on the trainer process tree so zero orphaned `python.exe` / subprocesses hold VRAM.
  - **Atomic Promotion Guarantee:** Partial weights stay strictly inside `<HostDataRoot>\training\work\<job_id>\output\`. Only **after** training completes **and** Section 6's hold-out regression gate passes are weights promoted atomically (`AtomicFile` / unique filename) into `<DataRoot>\training\adapters\` or `<hostModelsFolder>\loras\`. A cancelled or failed job **never** leaves a partial or corrupted adapter live.
- **Work-Dir Containment Cleanup:**
  - Cleanup routines verify canonical full paths (`PathGuard`), require a `.portal-training-work` marker inside `<HostDataRoot>\training\work\<job_id>\`, and **only** clean inside that owned job work directory — never touching user source folders, `.takeoff`/project archives, or published adapters.

---

## 6. Evaluation, Regression Gate & Safety

### 6.1 Mandatory Hold-Out Metrics Comparison (Before vs After)
Every Tier-3 classifier and Tier-4 LoRA candidate **MUST** pass an automated offline evaluation phase (`Evaluating`) on the dataset's locked `val` / hold-out split *before* activation:

| Modality / Task | Baseline Measured (`Before`) | Candidate Measured (`After`) | Primary Gate Metrics (`ASSUMPTION` thresholds) |
|---|---|---|---|
| **Takeoff Symbols (Tier c/d)** | Current active prototype bank / prior head `v(n-1)` | Newly fitted head / LoRA | Macro-F1, Recall, Precision on held-out crops + hard-negative false-positive rate (`candidate >= baseline` AND hard-neg FP `<= baseline`) |
| **Home Pet / Person Re-ID (Tier c)** | Enrolled centroids `v(n-1)` | Updated head / threshold | Household false-trigger rate on `"our_cat"` / `"household"` fixtures (`MUST == 0` false deterrent triggers!) + Intruder recall |
| **Chat / O&M / Meeting / Voice Text (Tier c/d)** | Base `ModelKinds.Chat` (or prior LoRA `v(n-1)`) | Base + candidate LoRA | Held-out JSON schema validity (`>= 99%` / `>= baseline`), citation-presence check (`O&M`), ROUGE/token-accuracy or held-out cross-entropy loss (`val_loss <= baseline_val_loss`) |
| **Image / Video Style LoRA (Tier d)** | Base `image`/`video` model (with trigger prompt) | Base + candidate LoRA | Held-out reconstruction / perceptual alignment score (CLIP/SigLIP similarity to validation style crops `>= baseline`) + non-collapse check (diversity guard) |

### 6.2 Auto-Reject Regression Gate
- **Rule:** If `candidate` scores **worse** than `baseline` on the primary metric — OR violates any hard safety invariant (such as `json_schema` validity regression, citation drop, or any false-positive trigger on Home's `"our_cat"` / `"person_in_frame"` safety fixtures) — Host **automatically rejects** promotion:
  - Job transitions to `RejectedRegression` with an explicit side-by-side metric summary (`"Rejected: validation F1 88.4% < baseline 91.2%"`).
  - The prior live adapter/head remains untouched and active; no silent downgrade is ever possible.
  - User can inspect the comparison in Host's **Learning** page (`Datasets` / `Jobs`), adjust/clean noisy training examples, and re-queue.

### 6.3 Integration with A/B Arena (`host-arena.md`)
For Tier-4 adapters (and optionally Tier-3 model/prompt tweaks) that **pass** the automated hold-out gate:
- Host's job completion card and **Learning > Adapters** view expose a one-click **`Compare in Arena`** button.
- Launches `TryItPage` in `Compare` mode (`host-arena.md` §3) configured automatically with:
  - **Left / Model A:** Base model (or previous adapter `v(n-1)`).
  - **Right / Model B:** Base model + newly trained adapter `v(n)` (via `train.adapter.attach` per-side).
  - Supports **Blind mode (`Model A / Model B`)** with randomized left/right assignment and reveal-after-vote, feeding the local `arena/votes.jsonl` ledger so the user visually/qualitatively confirms the adapter before (or after) making it default for a scope.

### 6.4 Versioning, One-Click Rollback, `"Reset learning"` & Drift Alerts
1. **Immutable Versioning & One-Click Rollback:**
   - Every promoted head or adapter receives an immutable version (`v1`, `v2`, ..., stored with unique filenames, keeping the last `10` versions `ASSUMPTION` per `(scope_kind, scope_id, target_key)`).
   - **Rollback:** One-click **`Roll back to v(n-1)`** swaps the active pointer atomically via `AtomicFile.Write` in `< 50 ms` — zero retraining required.
2. **`"Reset learning"` per Scope:**
   - Available per `project`, per `app`, or per `user` scope in Host **Learning** and in every client app's Settings panel.
   - Displays exact item/adapter counts to clear, defaults dialog focus to `Cancel`, wipes only the target scope's dataset rows, heads, and adapters inside Host's `DataRoot` (`PRAGMA secure_delete=ON`), reverts resolution to the next parent scope (`app` / `user` / `base`), and **never** touches user documents, photos, or base models.
3. **Drift Alerts:**
   - Host monitors lightweight rolling health indicators locally (`rolling_reject_rate` over the last `20–50` predictions, confidence score distribution shift, and `base_model_changed` / `embedding_model_changed` hash mismatches):
     - **Behavioural drift:** If user rejection/correction rate exceeds baseline by `>= 15%` (`ASSUMPTION`), Host raises a subtle, non-blocking `InfoBar` / status chip (`"Accuracy dipped on Project Alpha — review recent corrections or retrain"`).
     - **Embedding / base-model drift:** If the user switches the underlying frozen embedder (e.g., `SigLIP 2` -> newer embedder, or `ModelKey` change in `Portal.Photos`), Host flags dependent Tier-3 heads as `NeedsRefit` (never comparing vectors across mismatched `model_key`s!) and offers a one-click **`Re-fit heads (seconds)`** action.

---

## 7. Training Engines, Verified Licences & Hardware Execution

### 7.1 Verified Engine & Library Licence Audit

All licences below were verified against upstream repositories on **2026-12-07**:

| Engine / Library | Upstream Source | Verified SPDX Licence | Role in `training` | Store Build (`STORE_BUILD`) | `PersonalBuild` | Key Caveats & Compliance Rules |
|---|---|---|---|---|---|---|
| **`ostris/ai-toolkit`** | `github.com/ostris/ai-toolkit` | **MIT** | Primary Tier-4 image & video LoRA trainer (FLUX, SDXL, SD 3.5, Wan 2.1/2.2, Qwen-Image) | **Excluded** (pending §7.4 MSIX/Python exit gate) | **Included** | Base-model licences still govern trained weights and generated outputs. |
| **`kohya-ss/sd-scripts`** | `github.com/kohya-ss/sd-scripts` | **Apache-2.0** (core; MIT/BSD-3 deps e.g. `bitsandbytes`, `BLIP`) | Secondary/fallback Tier-4 SD 1.5 / SDXL / FLUX trainer | **Excluded** (pending §7.4 exit gate) | **Included** | Preserve `NOTICE` attribution; inspect optional third-party scripts before any Store enablement. |
| **`kohya-ss/musubi-tuner`** | `github.com/kohya-ss/musubi-tuner` | **Apache-2.0** (core; verify ported model code subdirs) | Specialized Tier-4 video LoRA trainer (Wan 2.1/2.2, Qwen-Image) | **Excluded** (pending §7.4 exit gate) | **Included** | Verify upstream licences of any ported video architecture subdirectory before Store consideration. |
| **Hugging Face `PEFT`** | `github.com/huggingface/peft` | **Apache-2.0** | Tier-4 chat/language-model & VLM LoRA / QLoRA (`transformers` Apache-2.0) + GGUF LoRA export | **Excluded** (pending §7.4 exit gate) | **Included** | Permissive Apache-2.0; exports `.safetensors` or GGUF LoRA via MIT `llama.cpp` converter. |
| **Unsloth (`unslothai/unsloth`)** | `github.com/unslothai/unsloth` | **Core library: Apache-2.0**; **`unsloth-zoo` dep: LGPL-3.0**; **Studio/CLI UI (`studio/*`, `unsloth_cli/*`): AGPL-3.0**; **Multi-GPU/Enterprise: Commercial Pro tier** | Optional accelerated single-GPU Tier-4 language-model LoRA/QLoRA optimizer | **Excluded** | **Optional opt-in (single-GPU core ONLY; AGPL UI strictly excluded)** | **Strict rules:** (1) **NEVER** include or launch `studio/*` or `unsloth_cli/*` (AGPL-3.0); (2) Single-GPU only (multi-GPU scaling requires paid Unsloth Pro/Enterprise); (3) Document `unsloth-zoo` LGPL-3.0 notice in `THIRD-PARTY-NOTICES.md` and run isolated in user venv. |
| **`llama.cpp` (`finetune` & LoRA inference)** | `github.com/ggml-org/llama.cpp` | **MIT** | **Inference + per-request GGUF LoRA hot-swap (`llama-server`)**; narrow legacy GGUF `finetune` | **Inference / Hot-swap Included** | **Included** | Upstream `llama.cpp` maintainers have sidelined/deprioritized in-tree `finetune` (experimental/incomplete on modern architectures). Host uses `llama.cpp` primarily for fast GGUF LoRA inference & hot-swap, and uses `PEFT` (Apache-2.0) for training -> GGUF LoRA conversion. |
| **`.NET 10` + `ONNX Runtime` (Tier 3)** | `microsoft/onnxruntime` | **MIT** | In-process Tier-3 small heads/classifiers on frozen embeddings | **Included** | **Included** | Zero Python, zero PyTorch, zero copyleft; ships natively inside Store MSIX. |
| **`bghira/SimpleTuner`** | `github.com/bghira/SimpleTuner` | **AGPL-3.0-or-later** | **DISQUALIFIED** | **NEVER** | **NEVER** | Strong network copyleft incompatible with Portal distribution rules. |
| **`Nerogar/OneTrainer`** | `github.com/Nerogar/OneTrainer` | **AGPL-3.0** | **DISQUALIFIED** | **NEVER** | **NEVER** | Strong network copyleft incompatible with Portal distribution rules. |
| **Ultralytics YOLO (`ultralytics`)** | `github.com/ultralytics/ultralytics` | **AGPL-3.0** | **DISQUALIFIED** | **NEVER** | **NEVER** | Strong copyleft; replaced by Apache-2.0/MIT models (`DINOv2`, `MobileSAM`, `RF-DETR` Nano–Large). |

> **Zero AGPL Gate:** CI packaging and dependency-audit scripts MUST fail if `SimpleTuner`, `OneTrainer`, `unsloth` Studio/CLI (`AGPL-3.0`), `Ultralytics`, or any `AGPL-*` / `GPL-*` package appears in any manifest, wheel lockfile, or MSIX payload.

### 7.2 Hardware Execution Paths (AMD Strix Halo 128 GB vs NVIDIA CUDA)

Aligned with `docs/specs/gpu-vendors.md` §§2–6 and `docs/specs/host-train-lora.md` §5.3:

| Hardware Target | Tiers (a)–(c) (Instant, RAG, Small Heads) | Tier (d) (LoRA / QLoRA Overnight) | Memory & Driver Notes |
|---|---|---|---|
| **AMD Strix Halo 128 GB (`gfx1151`, Radeon 8060S + XDNA 2 NPU)** | **Native & Fast:** CPU SIMD + `llama.cpp` / `sd.cpp` Vulkan or HIP + ONNX Runtime DirectML + **Ryzen AI XDNA 2 NPU** (continuous low-power embedding extraction & Tier-3 inference) | **Windows:** Native PyTorch ROCm nightlies (`rocm.nightlies.amd.com/v2/gfx1151/` "TheRock" modular wheels) in isolated Python 3.11/3.12 `uv` venv (**PersonalBuild opt-in**).<br>**Linux Host (planned):** ROCm `7.1`/`7.2+` (`gfx1151`, kernel `6.18+`). | **Strix Halo specifics:** (1) Keep BIOS UMA low/dynamic (`512 MB`) + enable **Large model mode** (`16 GB` OS reserve -> up to `~96–112 GB` shared GTT); (2) Standard `bitsandbytes` 4-bit QLoRA often fails on Windows ROCm — auto-select `bf16`/`fp16` LoRA (fits easily inside 128 GB unified memory!); (3) Watch Windows TDR timeouts and surface **Smart App Control** unsigned-DLL blocks clearly; (4) `torchvulkan` is **unsupported** for Tier-4 PyTorch training. |
| **AMD Discrete RDNA 3 (`gfx1100`, e.g. RX 7900)** | Native Vulkan / HIP / DirectML | Windows ROCm (`gfx1100`) or Linux ROCm | Minimum `16 GB` VRAM recommended for FLUX/Wan 2.2; `bf16`/`fp16` LoRA without `bitsandbytes` on Windows ROCm. |
| **NVIDIA CUDA (`0x10DE`, RTX 20/30/40/50)** *(Marked **`UNTESTED`** until verified on real NVIDIA GPU)* | Native `llama.cpp` CUDA (`cudart12`) + ONNX Runtime CUDA/TensorRT | PyTorch CUDA 12.x + `bitsandbytes` QLoRA + SDPA/Flash + FP8 (Ada `cc 8.9`) / NVFP4 (`cc 12.0`, `ASSUMPTION`) | Tier-1 launch target once verified on real NVIDIA hardware (`gpu-vendors.md` §6.1). Minimum `8 GB` VRAM (SD1.5/SDXL 8-bit/QLoRA), `12–16+ GB` recommended (`16–24 GB` for FLUX / Wan 2.2 / 14B–32B chat). |
| **CPU-Only / Intel / Legacy Vulkan-Only GPUs** | **Fully Supported** (Tier 1–3 run on CPU SIMD / DirectML / Vulkan) | **Unsupported for Tier 4 in v1** | Clear inline hardware notice shown (`"Local LoRA training requires NVIDIA CUDA or supported AMD ROCm GPU"`). |

### 7.3 Store Build vs `PersonalBuild` Matrix

| Capability | Microsoft Store Build (`STORE_BUILD` / `BuildFlavour.IsStoreBuild == true`) | `PersonalBuild` (`-p:PersonalBuild=true` / `!BuildFlavour.IsStoreBuild`) |
|---|---|---|
| **Tier (a) Instant memory + Tier (b) `host-local-rag`** | **Included** | **Included** |
| **Tier (c) Small heads / classifiers on frozen embeddings** | **Included** (`.NET` / ONNX Runtime MIT; Apache-2.0/MIT frozen backbones only) | **Included** (+ user-supplied/non-commercial frozen backbones such as `InsightFace`, `DINOv3`) |
| **Tier (d) LoRA / QLoRA fine-tuning suite** | **Excluded** (hidden in UI, `train.job.create` returns `store_build_unsupported` for Tier 4) | **Included** (`ai-toolkit`, `sd-scripts`, `musubi-tuner`, `PEFT`, optional single-GPU core `unsloth`) |
| **Character likeness / Face / Voice adapters** | **Excluded** (pending biometric & Store policy clearance) | **Included (OFF by default; mandatory `ConsentAttestation`)** |
| **Non-commercial base models (`FLUX.1-dev`, `CodeFormer`, `InsightFace`)** | **Excluded** | **Included** (labelled `commercial_ok: false`) |
| **LoRA hot-swap inference (`train.adapter.attach`)** | **Included for user-imported Apache-2.0/MIT/User-owned compatible LoRAs** | **Included (all compatible LoRAs)** |

### 7.4 Personal Build (`PersonalBuild` Flavour) & Store Exit Criteria
In compliance with the fleet standing rule (`inbox.md` line 539), everything useful that is not yet Store-safe lives strictly behind `-p:PersonalBuild=true` (`!BuildFlavour.IsStoreBuild`) and is **never** shipped or enabled in `STORE_BUILD`:
1. **Full Local LoRA/QLoRA Training Suite:** Chat/text LoRAs (`PEFT` + GGUF export, optional single-GPU `unsloth` core), VLM LoRAs, and Image/Video LoRAs (`ai-toolkit`, `sd-scripts`, `musubi-tuner`), including **Character** likeness presets and **Voice** accent/glossary adapters (always consent-gated).
2. **Experimental AMD Windows ROCm `gfx1151` Training Runner:** Opt-in isolated `uv` venv using AMD's `gfx1151` nightly wheels, clearly flagged as experimental until signed/packaged.
3. **Non-Commercial Frozen Backbones & Base Weights:** `InsightFace`/`ArcFace` (`buffalo_l`, `antelopev2`), `sface-2021dec`, `DINOv3`, `FLUX.1-dev` / `FLUX.2-dev`.
4. **Store Build Exit Criteria (Required Before Lifting `STORE_BUILD` Guard on Tier 4):**
   - Full transitive dependency audit of pinned trainer wheels in `docs/THIRD-PARTY-NOTICES.md` (zero GPL/AGPL packages).
   - Microsoft Store Policy 10.2 sign-off for signed optional companion trainer package (never unreviewed runtime code downloads inside the base Store MSIX).
   - Strict `commercial_ok == true` base-model enforcement during Store training.

---

## 8. IPC / HTTP API Contract (`127.0.0.1` + Admin Control Pipe)

All HTTP routes run strictly on `127.0.0.1:<port>` (Bearer `pah_...`, rejecting any browser `Origin` header with `403 forbidden_origin`, rejecting paired LAN/relay devices unless explicitly scoped `ASSUMPTION`: all `train.*` dataset/job routes are **loopback-only** in v1, returning `404 feature_disabled` over remote relay!). All DTOs live in `Portal.AiHost.Contracts` using NativeAOT-safe `AiHostJsonContext` (`SnakeCaseLower`, zero reflection).

### 8.1 Unified `train.*` API Surface

| Logical Operation | HTTP Route / Pipe Method | Required Permission / Scope | Purpose & Behaviour |
|---|---|---|---|
| **`train.capture`** | `POST /host/training/capture` | `training.write` (local app) | Ingests a `TrainingCaptureEvent` (`scope_kind`, `scope_id`, `tier`, `signal_type`, `input_ref`, `label`, `correction`, `consent_flags`). Respects `Learning=Off` / `TemporaryChat`. |
| **`train.dataset.list`** | `GET /host/training/datasets` | `training.read` | Lists datasets filtered by `scope_kind`, `scope_id`, `app_id`, `modality`. |
| **`train.dataset.get`** | `GET /host/training/datasets/{id}` | `training.read` | Returns counts, class balance, `pii_scrub_enabled`, `split_stats`, `consent_summary`. |
| **`train.dataset.items`** | `GET / PATCH / DELETE /host/training/datasets/{id}/items[/{item_id}]` | `training.read` / `training.write` | Inspect, edit labels/notes, toggle inclusion, or delete items inside Host's owned store. |
| **`train.dataset.dedupe`** | `POST /host/training/datasets/{id}/dedupe` | `training.write` | Runs exact SHA-256 + near-duplicate (`dHash` / cosine) scan and marks/collapses dupes. |
| **`train.dataset.split`** | `POST /host/training/datasets/{id}/split` | `training.write` | Executes stratified group-aware `train`/`val` assignment. |
| **`train.dataset.promote`** | `POST /host/training/datasets/{id}/promote` | `training.write` + `Portal.Permissions` prompt | Explicitly promotes selected sanitized items from `project` -> `app` or `user` (`user_confirmed_promotion: true` required). |
| **`train.dataset.export`** / **`import`** | `POST /host/training/packs/export` & `/import` | `training.read` / `training.write` + Tier-3 prompt if raw included | Exports/imports signed `.portallearn` bundles (`exclude_raw_data: true` default). |
| **`train.job.estimate`** | `POST /host/training/jobs/estimate` | `training.read` | Returns duration ETA, VRAM/RAM fit, disk bytes, energy bucket, and `low_disk` / `store_build_unsupported` pre-checks. |
| **`train.job.create`** | `POST /host/training/jobs` | `training.write` + `ConsentConfirmation` | Validates `BuildFlavour`, `ConsentConfirmation`, disk budget, and queues/starts Tier-3 or Tier-4 job. |
| **`train.job.list`** / **`get`** | `GET /host/training/jobs` & `/{id}` | `training.read` | Queries queue, live phase, step/loss/ETA, previews, and hold-out evaluation report. |
| **`train.job.pause`** / **`resume`** / **`cancel`** | `POST .../pause`, `POST .../resume`, `DELETE /host/training/jobs/{id}` | `training.write` (or admin pipe `training.job_control`) | Cooperative checkpoint pause, resume, or safe Job-Object cancel + work-dir cleanup. |
| **`train.adapter.list`** | `GET /host/training/adapters` | `training.read` | Lists versioned heads & LoRA adapters per scope with `baseline_metric` vs `current_metric` & drift status. |
| **`train.adapter.attach`** | `POST /host/training/adapters/attach` **+ per-request `adapter_id` / `project_id` / `loras[]`** | `training.read` (`user` scope needs `Portal.Permissions`) | Binds or hot-swaps a Tier-3 head or Tier-4 LoRA **per request or per project** without reloading base weights! |
| **`train.adapter.detach`** | `POST /host/training/adapters/detach` | `training.write` | Detaches session/project adapter binding cleanly. |
| **`train.adapter.rollback`** | `POST /host/training/adapters/{id}/rollback` | `training.write` | Atomically restores active pointer to `target_version` (`v(n-1)`). |
| **`train.scope.reset`** | `POST /host/training/scopes/{kind}/{id}/reset` | `training.write` + Tier-3 `AlwaysAsk` | Wipes all learned datasets, heads, and adapters for the target scope inside `DataRoot`. |

### 8.2 Per-Request & Per-Project LoRA Hot-Swap (`train.adapter.attach`)
To support instant switching across concurrent client projects (e.g., `O&M Project A` vs `O&M Project B`, or `StudioPortal Cast A` vs `Cast B`) without unloading multi-gigabyte base models:
- **Explicit attach (`train.adapter.attach`):** Binds `{ "adapter_id": "adp_01J...", "scope_kind": "project", "scope_id": "proj_A", "scale": 0.85, "lease_id": "lease_..." }` for a session.
- **Zero-reload per-request hot-swap:** Existing inference routes (`POST /v1/chat/completions`, `POST /host/image/jobs`, `POST /host/video/jobs`, `POST /host/faces/analyse`, `POST /host/vision/*`) accept additive fields:
  ```json
  {
    "model": "qwen3-30b-a3b-instruct-2507-q4km",
    "learning_context": {
      "project_id": "proj_oandm_clientA",
      "adapters": [{ "adapter_id": "adp_oandm_style_v2", "scale": 0.75 }],
      "resolution_order": ["project", "app", "user", "base"]
    }
  }
  ```
- **Runtime execution:**
  - `llama-server` loads pre-registered GGUF LoRAs (`--lora` / `/lora-adapters` dynamic scaling) per request with `scale: 0.0` for inactive adapters and active `scale` for the request's project, preserving prefix KV cache slots where compatible (`ASSUMPTION`: prompt-cache prefix keys include active `(adapter_id, scale)` hash so Project A's cached KV state never leaks into Project B!).
  - Image/video engines (`sd.cpp` / `ComfyUI`) apply `loras[]` per job (`fleet/host-lora` contract) strictly scoped to that job.
  - Cross-client isolation check: if `adapter.scope_kind == "project"` and `adapter.scope_id != request.learning_context.project_id`, Host **refuses** the call (`403 cross_scope_denied`).

### 8.3 Permission Prompts (`ai-permissions.md`) & Capability Negotiation (`model-negotiation.md`)
1. **`Portal.Permissions` Integration (`ai-permissions.md`):**
   - Extends `ToolCapability` additively (`TrainingRead`, `TrainingWrite`, `PeopleRead` per `portal-photos-shared.md`):
     - **Cross-app `user` scope access:** Whenever App B asks to read/use `user`-scope learning (e.g., `MeetingPortal` reading `VoicePortal` vocabulary, `Home` reading `PhotosPortal` `PeopleStore`), `Portal.Permissions` shows `ActionPreview` (`Allow once`, `Allow for this app` with TTL, `Deny`).
     - **`project -> app/user` promotion:** Always prompts with explicit sanitized preview.
     - **Tier-3 `AlwaysAsk` floor:** `"Reset learning"` (`train.scope.reset`), raw-example `.portallearn` export, and biometric voice/face training consent **always** prompt (`AskEveryTime`) with default focus on `Cancel` and cannot be bypassed by `AlwaysAllow`.
     - **`Child` profile lockouts:** `Child` profiles are hard-locked to `Never` for `user`-scope biometric sharing, voice cloning, Tier-4 LoRA training, and raw-pack export.
2. **`model-negotiation.md` Integration:**
   - Apps negotiate training/embedding capability via `POST /host/models/negotiate`:
     - `task`: `"classifier-fit"`, `"lora-train-chat"`, `"lora-train-vision"`, `"lora-train-image"`, `"lora-train-video"`, `"symbol-detection"`.
     - `needs`: `["frozen_embed", "lora_hotswap", "train_tier3", "train_tier4"]`.
   - Returns exact `ModelLease` (`await using var lease = ...`) to hold the frozen encoder or base model during Tier-3 fitting or evaluation, respects `AutoDownloadModels == false` (Amendment 2), enforces `MinFreeDiskBytes` (50 GB), and returns deterministic refusal codes (`store_build_unsupported`, `low_disk`, `host_busy_gaming`, `licence_disallowed_in_store`).

---

## 9. UI & Accessibility (20 Locales, `.resw` Middle-Block Rule)

### 9.1 Host `"Learning"` Page (`PortalAIHost.App`)
- **Navigation Entry (`ASSUMPTION`):** Added as a clean `"Learning"` entry (`LearningPage`, `Tag="learning"`, reachable in 1 click from `Nav` or `Models > LoRAs` / `Settings > Learning` and `Ctrl+K` Command Palette `"Learning"`).
- **Four Focused Tabs / Pivots (Labels & Tooltips Only):**
  1. **Scopes & Adapters:** Scope filter (`All`, `Project`, `App`, `User`), active version pill (`v2`), baseline vs current hold-out metric delta (`+4.2% F1`), drift alert badge (when triggered), and concise buttons: `Compare in Arena`, `Roll back`, `Export pack`, `Reset`.
  2. **Datasets:** Scope/app selector, searchable list of captured items with inline `Edit`, `Delete`, `Deduplicate`, `PII scrub` toggle, and consent indicator icon (tooltip shows exact attestation status).
  3. **Training Queue:** Schedule mode (`Overnight`, `When idle`, `On AC`), GPU/VRAM limit slider, Power profile (`Eco` / `Balanced` / `Max`), pre-launch estimate strip (`Time`, `Disk`, `Energy`), live progress bar + loss/ETA + preview strip, `Pause`, `Resume`, `Cancel`.
  4. **Storage:** Per-scope disk usage breakdown (`Datasets`, `Checkpoints`, `Adapters`), `Clean work cache` button, `Reset all learning` (Tier-3 confirmation).

### 9.2 Client-App Compact `"Learning"` Panel (Uniform Across All 9 Apps)
Every client app exposes the identical compact panel inside its **Project Settings** and **App Settings > Learning**:

```text
+---------------------------------------------------------------+
| Learning        [On / Off]   (Scope: Project Alpha)           |
| What it learned: 18 symbols · 4 hard negatives · v2 (+3.8%)   |
| [View in Host]   [Export pack]   [Reset]                      |
+---------------------------------------------------------------+
```

- **Strict UI Hygiene Rule:** Short 1–4 word labels and icons only (`Learning`, `On`/`Off`, `What it learned`, `View in Host`, `Export pack`, `Reset`). All explanations live strictly inside `ToolTipService.ToolTip` and `AutomationProperties.HelpText` — **zero** explanatory paragraphs beneath toggles or buttons.

### 9.3 Localization (20 Locales, `.resw` Middle-Block Rule) & Accessibility
- All new strings, tooltips, and `AutomationProperties.Name` / `HelpText` must be localized across all **20 shipped locales** in `src/PortalAIHost.App/Strings/<locale>/Resources.resw` (and corresponding resource files in each client app):
  `ar-SA`, `de-DE`, `en-US`, `es-ES`, `fr-FR`, `hi-IN`, `id-ID`, `it-IT`, `ja-JP`, `ko-KR`, `nl-NL`, `pl-PL`, `pt-BR`, `ru-RU`, `sv-SE`, `th-TH`, `tr-TR`, `vi-VN`, `zh-Hans`, `zh-Hant`.
- **`.resw` Middle-Block Rule:** Insert all new `<data>` entries into the existing middle block before `</root>`, preserving valid XML, UTF-8 without BOM, and identical key/placeholder parity across all 20 files.
- **Planned Key Prefix (`Learning_*`):** `Learning_NavTitle`, `Learning_TabScopes`, `Learning_TabDatasets`, `Learning_TabQueue`, `Learning_TabStorage`, `Learning_ToggleHeader`, `Learning_ToggleTip`, `Learning_WhatLearned`, `Learning_CompareArenaBtn`, `Learning_RollbackBtn`, `Learning_ResetBtn`, `Learning_ExportPackBtn`, `Learning_ImportPackBtn`, `Learning_DedupeBtn`, `Learning_PiiScrubToggle`, `Learning_ConsentTitle`, `Learning_ConsentRightsCheck`, `Learning_ConsentLocalCheck`, `Learning_DriftAlertBadge`, `Learning_RegressionRejectedBanner`, `Learning_StoreUnavailableTip`.
- **Accessibility:**
  - `AutomationProperties.Name` and `HelpText` on every control; decorative `FontIcon`s set `AutomationProperties.AccessibilityView="Raw"`.
  - `AutomationProperties.LiveSetting="Polite"` announces job state changes, auto-reject evaluation outcomes, and drift alerts.
  - Full keyboard navigation (`Tab`, `Esc` cancel confirmation, `Delete` defaulting focus to `Cancel`), WCAG contrast with icon + text + colour status badges, and `ar-SA` RTL mirroring.

---

## 10. Per-App Mapping Table (All 9 Portal Apps)

| # | App | What It Learns | Tier(s) Used | Scope(s) & Isolation | Store vs `PersonalBuild` Notes |
|---|---|---|---|---|---|
| **1** | **PDF Portal Takeoff** (`FilesPortal` / `PortalTakeoff`) | Custom product/symbol appearance, rotation/scale variants, hard-negative rejections, `"similar-but-different"` distinctions, legend code mappings | **(a)** Prototype + hard-negative bank<br>**(c)** Frozen-embedding symbol head (`DINOv2`/`SigLIP 2`)<br>**(d)** Optional overnight symbol LoRA | **`project`** (per `.takeoff` file; strict cross-client isolation) + opt-in **`user`** library (`user-symbols.takeofflib` via explicit `"Save to my library"`) | **(a)–(c)** Store-safe (`Apache-2.0`/`MIT` models); **(d)** `PersonalBuild` only (`takeoff-ai-recognition.md` §6.3) |
| **2** | **O&M Portal** (`OandMPortal`) | Client-specific document types, equipment tag aliases (`AHU_G01 -> AHU-01`), UK BSRIA BG 79 section mappings, client house style & templates | **(a)** Deterministic tag aliases, rules & 3-shot hints<br>**(b)** `host-local-rag` per-project index<br>**(d)** Optional client template/style chat LoRA | **`project`** (one O&M manual / client) -> **`app`** (reusable company templates via explicit promotion only) | **(a)–(b)** Store-safe; **(d)** `PersonalBuild` only |
| **3** | **AI Portal** (`AIPortal`) | Writing style, tone/formatting preferences, coding conventions, Work Project documents & domain knowledge | **(a)** `memories` + prompt/style preferences<br>**(b)** `host-local-rag` Work Project docs<br>**(d)** Optional writing/project chat LoRA (per-project hot-swap) | **`project`** (Work Project) -> **`app`** -> **`user`** (opt-in cross-app writing/memory via `Portal.Permissions`) | **(a)–(b)** Store-safe; **(d)** `PersonalBuild` only |
| **4** | **Home** (`PortalAIHost` Home) | Individual **pets** (`"Our cat Milo"` vs `"Intruder cat"`), household **people** (`MatchOnly` presence), **false-alarm suppression** (zone masks, time calibration, `"Not our cat"` / `"Person A"`) | **(a)** Hard-negative exclusions & threshold calibration<br>**(c)** Frozen-embedding pet & person re-ID heads | **`project`** (home/camera-zone) -> **`app`** (`Home`) -> opt-in **`user`** (`Portal.Photos` `PeopleStore` + Pet Re-ID via `Portal.Permissions`) | **Pets (c)** Store-safe; **People (c)** `PersonalBuild` only unless Store-cleared embedder lands; **never auto-unlocks doors or disarms alarms** |
| **5** | **PhotosPortal** (`PhotosPortal` / `Portal.Photos`) | Named **People**, **Pets**, scene/receipt/blurry cleanup corrections, enhance/upscale preferences, search dismissals, caption edits | **(a)** `face_exclusions`, `threshold_override`, caption locks, search/enhance prefs<br>**(c)** Frozen-embedding clustering/re-ID centroids & cleanup heads | **`app`** (`PhotosPortal` library) -> **`user`** (shared `PeopleStore` + Pets store gated by `Portal.Permissions`) | **Search/Pets/Detect** Store-safe; **People embed (`InsightFace`/`sface`)** `PersonalBuild` until cleared; **Restore module NO-GO gated** |
| **6** | **Media Studio / StudioPortal** (`StudioPortal`) | Visual **style LoRAs**, Cast/character reference consistency, Director pacing/crossfade/aspect preferences | **(a)** Pacing/crossfade/seed/prompt presets<br>**(d)** Image & video style/object/character **LoRAs** (`ai-toolkit` / `musubi-tuner` / `sd-scripts`, hot-swapped per project) | **`project`** (film/Cast) -> **`app`** (`StudioPortal`) -> **`user`** (opt-in Host `Models > LoRAs`) | **(a)** Store-safe; **(d)** Training `PersonalBuild` only (Store allows compatible Apache-2.0/MIT LoRA attach only) |
| **7** | **VoicePortal** (`VoicePortal`) | Custom **vocabulary**, technical acronyms, pronunciation corrections, **accent** adaptation, formatting style | **(a)** Custom dictionary, pronunciation & formatting rules<br>**(b)** Optional domain glossary RAG<br>**(c)** Acoustic/command head<br>**(d)** Optional Whisper accent / consent-attested voice LoRA | **`project`** (client/domain glossary) -> **`app`** (`VoicePortal`) -> **`user`** (shared glossary with `MeetingPortal` via `Portal.Permissions`) | **(a)–(c)** Store-safe; **(d)** `PersonalBuild` + mandatory `VoiceConsentAttestation` (`Child` locked to `Never`) |
| **8** | **MeetingPortal** (`MeetingPortal`) | Participant **names**, speaker labels, company **jargon**/acronyms, summary/action-item style preferences | **(a)** Name/jargon dictionary, speaker corrections, summary prefs<br>**(b)** Transcript series `host-local-rag`<br>**(d)** Optional summary-style chat LoRA | **`project`** (client/meeting series) -> **`app`** -> **`user`** (opt-in shared names/jargon with `VoicePortal` via `Portal.Permissions`) | **(a)–(b)** Store-safe; **(d)** `PersonalBuild` only |
| **9** | **FilesPortal** (`FilesPortal`) | Smart **sorting rules** (folder/extension/person/event/place rules), search ranking preferences, document/photo categorization | **(a)** Deterministic sorting/organize rule preferences<br>**(c)** Frozen-embedding file/photo category classifier (reusing `Portal.Photos` / `SigLIP 2` / OCR) | **`project`** (watched workspace/folder) -> **`app`** (`FilesPortal`) -> **`user`** (opt-in `Portal.Photos` `PeopleRead` via `Portal.Permissions`) | **100% Store-safe**; strictly read-only by default (Organize runs `copy -> verify -> delete` only on explicit confirm) |

---

## 11. Privacy, Developer Feedback Loop & Offline Test Plan

### 11.1 Strict Local Privacy Invariants
- **100% On-Device Execution:** Every captured correction, dataset item, split, classifier head, LoRA weight, and evaluation score lives strictly inside `<HostDataRoot>\training\` (SQLCipher `training.db` + DPAPI-protected `training.key` with `PRAGMA secure_delete=ON`, plus `<hostModelsFolder>\loras\` for promoted LoRAs).
- **Forced Offline Trainer Environment:** Every Tier-4 subprocess inherits `HF_HUB_OFFLINE=1`, `TRANSFORMERS_OFFLINE=1`, `DIFFUSERS_OFFLINE=1`, `WANDB_MODE=disabled`, and `DO_NOT_TRACK=1`.
- **Zero Telemetry / Crash Scrubbing:** `Portal.AiHost.CrashReports` scrubs dataset paths, client/project names, captions, OCR snippets, and prompt text from any crash log or diagnostic bundle.

### 11.2 Opt-In Developer Feedback Loop (`feedback-everywhere`)
- **Off by default (`improve_app_opt_in = 0`):** Local learning never uploads anything to developer servers or Sentry.
- **Per-Item Explicit Approval:** Clicking global **`Send feedback`** (`Idea` / `Problem` / `Praise`, optional own-HWND `PrintWindow` screenshot, live scrubbed payload preview) sends **only** what the user explicitly approves. Sharing an example (`"Include this example"`) is an unchecked-by-default per-item opt-in with exact payload preview, **disabled** for biometric face/voice items and **removed** for `Child` profiles.

### 11.3 Offline xUnit Test Plan (`Portal.AiHost.Core.Tests`, `Server.Tests`, `Contracts.Tests`, `App.Tests`)

All tests run 100% offline and deterministically using temp `PORTALAIHOST_TEST_DATA_ROOT` directories, `FakeTimeProvider`, `FakeSleepBlocker`, `FakeEaseOffSensors`, and a deterministic fake `ITrainerBackend` (zero real GPU or Python install required in CI):

| # | Test Suite | Scenarios Verified | Mandatory Invariant |
|---|---|---|---|
| **1** | **`TrainingIsolationTests`** | Capture examples in `project:A` and `project:B`; resolve `project -> app -> user -> base`; attempt cross-project query/attach; run `train.dataset.promote` with/without `user_confirmed_promotion`. | `project:A` rows/adapters never appear in `project:B`; cross-project attach returns `403 cross_scope_denied`; promotion fails without explicit user confirmation; narrower negative overrides broader positive. |
| **2** | **`TrainingEvaluationGateTests`** | Feed synthetic validation sets where candidate scores `+5%` better vs `-3%` worse vs triggers a simulated Home `"our_cat"` false-positive regression. | Better candidate promotes to `v(n+1)`; worse candidate or safety-fixture failure transitions to `RejectedRegression` and leaves `v(n)` untouched as active; one-click rollback restores `v(n-1)`. |
| **3** | **`TrainingConsentAndPrivacyTests`** | Attempt Tier-3 face/Tier-4 character/voice job with missing `ConsentConfirmation`; capture inside `TemporaryChatSession` and `Learning=Off`; run PII scrubber on emails/cards/tokens/paths; inspect `consent-audit.jsonl` and offline env vars. | Missing consent rejects with `consent_required` and creates zero workspace files; temp/disabled captures write 0 rows; PII tokens masked; `HF_HUB_OFFLINE=1` & zero paths/captions in audit/crash output. |
| **4** | **`TrainingSchedulerAndSafetyTests`** | Simulate overnight window (`22:00–07:00`), `OnBattery=true`, `GpuBusy`, fullscreen game, mid-job cancel, and `low_disk` (`< 50 GB` free). | `FakeSleepBlocker` active count is `1` only while running and `0` on pause/cancel/error; partial work stays inside `work/<job_id>/` and never enters live `adapters/` or `loras/`; cleanup refuses paths outside owned work dir; `low_disk` deletes 0 models. |
| **5** | **`TrainingDataPipelineTests`** | Run exact SHA-256 + near-duplicate (`dHash`/text) dedupe and group-aware stratified `train`/`val` split on burst/same-page groups. | Near-duplicates collapse cleanly; same `group_key` items never split across `train` and `val`; `Reset learning` wipes only target scope (`PRAGMA secure_delete=ON`) leaving source files byte-identical. |
| **6** | **`TrainingApiAndPermissionsTests`** | Round-trip all `train.*` DTOs in `AiHostJsonContext`; test `train.adapter.attach` per-request hot-swap; test `Portal.Permissions` `user`-scope prompt, TTL expiry, `Child` lockout, and `model-negotiation` lease acquisition. | NativeAOT serialization clean; `user`-scope read without grant returns `RequiresConfirmation`/`Denied`; `Child` returns `Denied`; `ModelLease` released in `finally`. |
| **7** | **`TrainingPackExportTests`** | Export `.portallearn` with default `include_raw_examples=false` vs `true`; tamper with a byte inside the archive and import. | Default export contains 0 raw source files; tampered signature fails import before touching target scope; existing targets never overwritten. |
| **8** | **`TrainingFlavourAndLocalizationTests`** | Instantiate service & ViewModel with `isStoreBuild: true` vs `false`; scan dependency manifest for AGPL (`SimpleTuner`, `OneTrainer`, `unsloth/studio`, `Ultralytics`); validate all 20 `.resw` files. | `STORE_BUILD` blocks Tier-4 job creation (`store_build_unsupported`) and hides Tier-4 wizard; zero AGPL entries allowed; all 20 `.resw` files valid XML without BOM and 100% `Learning_*` key parity. |
