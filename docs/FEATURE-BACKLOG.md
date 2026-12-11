# Portal AI Host: feature backlog

**Summary: 50 built, 21 partial, 42 missing, 15 owner-blocked (78 open items).**

Date 2026-12-11. Checked against `origin/main` (`0f14f9a`) plus the unmerged branches named in the Notes column. Every
row was checked in the source with targeted searches (routes in `Contracts/Constants.cs`, services, tests, branch
diffs). Nothing was built or run. Rows marked UNVERIFIED need a real PC.

Status words: **BUILT** (counted only, not listed), **PARTIAL** (some code on main or finished on an unmerged branch),
**MISSING** (no code found), **OWNER** (waits for an owner decision; a recommended answer is given).
Sizes: S under 2 days, M 2 to 6 days, L over 6 days (one person).

## Sources read

- `docs/SPEC-GAPS.md` (sections 1 to 9), `docs/OWNER-DECISIONS.md`, `docs/media-and-agents-plan.md`, `docs/product-spec.md`
- Wave specs in `docs/specs/`: host-local-rag (A), host-overnight-queue (B), host-train-lora (C), host-multi-model (D),
  host-voice-assistant (E), host-arena (F), host-recipes (G), host-household (H), host-live-video (I), host-dashboard (J),
  plus model-negotiation, prompt-cache, training, home, portal-photos-shared, linux-ai-server, gpu-vendors, image-models,
  ltx-video, sdcpp-evaluation
- Designs in `docs/design/` (homelab-tab, external-backends, scheduling, settings-redesign, vision-endpoints, music-stems)
  and `docs/gpu-rental-spec.md`, `docs/hardware-backends-and-upscaling.md`
- Fleet roadmap SPEC-3 (Portal Apps workspace, PortalAIHost roadmap) (unattended batch runs with warm-up and
  gaming pause, phone job inbox with per-capability consent, read-only titles feed, local speech to text, embedding and
  search layer)
- AI Portal needs from the Host: `AIPortal docs/roadmap/19`, `27`, `28-*` (embeddings, caption, OCR, tag, voice)

## Built, counted only (50 items)

- Hardware and engines (8): NVML probe and hardware block, flavour manifest/store/downloader, backend selector with bad marks, CUDA 12 pins with Vulkan retry, re-probe and NVIDIA InfoBar, encoder probe, Smart App Control path, UMA job-limit and Vulkan OOM fixes.
- API v1 (9): chat, embeddings, rerank, tokenize, warmup, uploads, status, performance, health; `serves_from` and `X-Portal-Local-Only`; llama.cpp feature exposure.
- Generation and audio (9): image jobs with init picture and mask, video jobs with first and last frame, extend, join, Wan 2.2 5B, director, image and video upscale with signed list, speech jobs with Pocket TTS and Kokoro, voice library with consent field, Whisper speech to text (`/v1/audio/transcriptions` through sherpa-onnx), MP4 AAC through Windows encoder.
- Vision (3): `/host/vision/models`, `/host/faces/analyse` and `/embed`, `/host/vision/embed` (SigLIP 2).
- Remote and integration (10): LAN pairing with TLS pinning, relay host side, client mode, tool tokens and Tool access page, Works with (10 profiles, per-app grant), ComfyUI backend, MCP server (`portal-ai-host-mcp`), UMA tuning, titles-only events feed `GET /v1/events/feed`, unattended batch scheduler policy with GPU pause.
- App shell (11): Models page by category, Settings home with live cards and Fine-tune, Restore defaults, language picker with 20 languages, list-wrap keyboard navigation, non-modal dialogs, GPU pressure note, gaming pause for video, Suite apps page, close-button names and tooltips, What's new and Store text for 20 languages.

## Lanes (separate folders, little merge conflict)

| Lane | Name | Owns | Items |
|---|---|---|---|
| EN | Engines, models and media workers | `src/Portal.AiHost.Engine/**`, `src/Portal.AiHost.Models/**`, `src/Portal.AiHost.Core/{Music,Vision,Generation,Backends,Voice}/**`, `catalogue/`, `addons/`, `engine/`, `docs/specs/{image-models,ltx-video,sdcpp-evaluation,host-train-lora,host-live-video}.md` | 25 |
| RT | Runtime, API and remote | `src/Portal.AiHost.Core/{Runtime,Api,Services,Scheduling,Auth,Remote,Notifications,HomeLab}/**`, `src/Portal.AiHost.Contracts/**`, `src/Portal.AiHost.Client/**`, `src/PortalAIHost.Service/**`, `relay/` | 22 |
| UI | Host window (WinUI) | `src/PortalAIHost.App/{Pages,ViewModels,Controls,Services,Shell,Strings}/**`, `docs/USER-GUIDE*.md`, `docs/store/**` | 19 |
| PL | Platform, packaging and verification | `scripts/`, `tools/`, `tests/` infrastructure, `src/Portal.AiHost.Platform.*`, `src/Portal.AiHost.Models.Windows/**`, Linux server work, hardware and Store checks | 12 |

Shared hot spots, take turns or keep edits additive: `src/Portal.AiHost.Contracts/{Constants,ControlMessages,AiHostJsonContext}.cs`
(append only), `src/PortalAIHost.App/Strings/*/Resources.resw` (use the middle-block rule, one block per feature),
`docs/api-v1.md`. UI work should land after its RT or EN dependency, or against the fake host.

---

## Lane EN: Engines, models and media workers

Sorted by user value. Do the personal-build items first; Store items wait on the owner licence calls.

| ID | Feature | Source | Status | Size | Depends on | Lane | Notes |
|---|---|---|---|---|---|---|---|
| EN-01 | Music and stems real worker: ACE-Step generate, extend, loop, Demucs 4 and 6 stems, adapter, install check, owner install script (personal build, Python add-on) | SPEC-GAPS 1a, 1c; design music-stems | PARTIAL | L | - | EN | Routes `/host/music/jobs`, `/estimate`, `/models`, `/host/stems/jobs`, job service, WAV uploads and Store gate are in; `MusicAddon.Resolve` loader exists but `HostShell.MusicWorker` is never set so every build answers `no_model`. Only `FakeMusicWorker` exists. |
| EN-02 | Caption and OCR real workers for the personal build (custom `caption` and `ocr` tasks from `PORTAL_CUSTOM_MODELS`) | SPEC-GAPS 3c; design vision-endpoints | MISSING | M | - | EN | `VisionModelRegistry` accepts custom tasks `embed` and `face` only. Routes `/host/vision/caption` and `/ocr` answer `model_not_installed`. AI Portal media P4 and OCR (and PDF OCR) wait on this. |
| EN-03 | Licence-clean caption and OCR for the Store build, with Store gate extended to the new weights | SPEC-GAPS 3b; OWNER-DECISIONS 11 | OWNER | L | EN-02 | EN | OWNER: Qwen2.5-VL-3B is research-licensed and refused. Recommended: Apache-2.0 Qwen3-VL small size for captions and an Apache-2.0 detector plus recogniser pair (ONNX) for OCR; owner signs the licence check first. |
| EN-04 | Restore models: DDColor colourise, GFPGAN face restore, LaMa scratch inpaint, signed catalogue entries | SPEC-GAPS 9.1 (`fleet/host-restore-models`) | MISSING | L | EN-05 | EN | Blocks PhotoRestorePortal v1. Proposed entries stay in `docs/catalogue-restore.proposed.json`; never hand-edit `catalogue-gen.json*`. DDColor is Apache-2.0 (Store safe). GFPGAN needs a legal check (OWNER, recommended: personal build only until cleared). |
| EN-05 | Image jobs: `init_upload` upload-id input, `inpaint_mode`, mask validation errors, capabilities flags `init_upload` and `inpaint` | SPEC-GAPS 9.2 | PARTIAL | M | - | EN | `mask_image` and `init_image` exist in `GenerationService`; `init_upload` is not in `GenerationDtos`. Needs the tests listed in SPEC-GAPS 9.2 and an api-v1 section. |
| EN-06 | Automatic1111 / Forge generation backend with Settings card | SPEC-GAPS 8.4; branch `fleet/portalaihost-a1111-backend` | PARTIAL | S | - | EN | Finished on the branch (39 files, 3,099 lines, A1111 backend, API and view-model tests). Needs review, rebase and merge. Touches `ControlHandler`/`HostShell` (lane RT) with 26 lines. |
| EN-07 | sd.cpp runtime bump with Z-Image, LTX and Wan 2.2 5B entries | docs/specs/sdcpp-evaluation, image-models, ltx-video; branch `fleet/host-sdcpp-path1` | PARTIAL | S | - | EN | Branch has the bump (6 files). NEEDS-COORDINATOR before bundling new binaries. Then add catalogue entries (signed list, owner signs). |
| EN-08 | Image model line-up: Z-Image, Flux-class and other entries, per-model licence flags | docs/specs/image-models.md | MISSING | M | EN-07 | EN | Signed `catalogue-gen.json` is only touched by the owner; use a proposed file. |
| EN-09 | LTX Video and other local video models; cloud video routes (Veo, Happy Horse) as Works with providers | docs/specs/ltx-video.md | MISSING | L | EN-07, EN-27 | EN | Cloud use needs the gpu-rental design (EN-27) and owner spend rules. |
| EN-10 | Wan 2.2 14B catalogue entry | SPEC-GAPS 4c | MISSING | S | EN-12 | EN | Only a Wan 2.1 FLF2V 14B entry exists. |
| EN-11 | Audio pipeline for music: flac and mp3 output, waveform peaks, `audio_too_long`, estimates from a real probe, retention action | SPEC-GAPS 1d | MISSING | M | EN-01 | EN | `FitsThisPc` is a constant `true` (`MusicService.cs` ~190, ~764). WAV only today. |
| EN-12 | Measured offload and estimates: run `measure-gen.ps1` and `measure-upscale.ps1` on real hardware, store numbers, learned-rate persistence | SPEC-GAPS 4d, section 6 benchmark | PARTIAL | M | - | EN | Scripts exist and have dry-run tests. Needs a PC run (owner hardware) then code to persist learned rates. |
| EN-13 | Music extras: "Clear music results" action, `CapabilitiesRevision` bump for music, `app_paused` reporting, real `insufficient_memory` and `FitsThisPc` | SPEC-GAPS section 6 | MISSING | S | EN-01 | EN | Settings action lives in lane UI (UI-17). |
| EN-14 | Personal-build ArcFace / InsightFace loaders from `PORTAL_CUSTOM_MODELS`; detect-only face route | SPEC-GAPS section 6 | PARTIAL | M | - | EN | Generic custom `face` and `embed` ONNX slot exists with tests; no model-specific loader. UNVERIFIED with a real model. Detect-only route only if analyse proves slow. |
| EN-15 | Media-library tag endpoint (`/host/vision/tag`, labels scored against image vectors) | SPEC-GAPS section 6; AIPortal roadmap 19 section 5.1 | MISSING | S | EN-02 | EN | Does not exist. AI Portal can score tags itself from embeddings (see AI Portal ML-06), so this is optional. |
| EN-16 | Wave C: train your own style (LoRA trainer, dataset picker read-only, consent screen, presets, preview samples, Personal-only v1) | docs/specs/host-train-lora.md | MISSING | L | EN-17 | EN | Only `LoraFolderScanner` (using LoRAs) exists. Store gate exit criteria in spec section 5.4. OWNER decision on trainer licence matrix already in spec; recommended: Personal-only v1. |
| EN-17 | Unified training and per-project learning (tiers, scopes, jobs, regression gate) | docs/specs/training.md | MISSING | L | RT-03 | EN | Larger than Wave C; build tier 1 (preferences) first. |
| EN-18 | Wave I: live video, virtual camera with blur, relight, denoise | docs/specs/host-live-video.md | MISSING | L | RT-05 | EN | Needs `MFCreateVirtualCamera` COM source; MSIX registration rules in spec section 2.4. Frame budget 33 ms. |
| EN-19 | Works with: custom profiles | SPEC-GAPS section 6 | MISSING | M | - | EN | Built-in profiles only. |
| EN-20 | Works with: client mode routes to external models; merge Test and Refresh buttons (same call); demo list in `FakeHostControl` | SPEC-GAPS section 6 | MISSING | M | - | EN | Test/Refresh item touches lane UI. |
| EN-22 | Works with option B: Host as an OpenAI-compatible provider docs panel (tool token + base URL) | OWNER-DECISIONS 8; design external-backends | PARTIAL | S | - | EN | Option A (forward to other apps) and the MCP server are built; the docs panel was not found. Verify, then write the panel (lane UI). |
| EN-23 | Best-tier upscale add-on and real model run through helper and signed list | SPEC-GAPS 2d, 2e | PARTIAL | M | - | EN | UNVERIFIED. Needs a 12 GB+ NVIDIA PC and an upscale model download (owner hardware, OWNER-DECISIONS 3). |
| EN-25 | Prompt-cache and inference speed work: slot save, cache reuse, speculative decode and the "missed features" review | docs/specs/prompt-cache.md sections 2 and 3 | PARTIAL | L | - | EN | Capability-gated llama-server features merged 2026-12-09 (`fleet/host-llama-features`); the six core caching items are not found. Spec asks for separate `fleet/host-prompt-cache-*` waves. |
| EN-26 | GPU vendors: hardware-aware catalogue, CUDA redistributable plan, AMD optimisation, NPU hybrid | docs/specs/gpu-vendors.md | PARTIAL | L | - | EN | Flavours and NVML exist; catalogue-by-hardware, NPU and CUDA-on-AMD not found. Benchmarks in PL-08. |
| EN-27 | Cloud providers and GPU rental for Works with (keys, spend cap, routing, cost tracking) | docs/gpu-rental-spec.md | OWNER | L | EN-20 | EN | OWNER: section 11 open decisions and paid API use. Recommended: BYOK, off by default, hard spend cap, per-call approval first; no cloud code until the owner answers section 11. |

## Lane RT: Runtime, API and remote

| ID | Feature | Source | Status | Size | Depends on | Lane | Notes |
|---|---|---|---|---|---|---|---|
| RT-01 | Sentry fix: unobserved pipe `IOException` bursts, reconnect-storm backoff | merged to main (7c57f43) | BUILT | S | - | RT | DONE. The fix is on main; the old `fleet/host-sentry-1` branch is the pre-rebase copy. |
| RT-02 | Wave B overnight queue: persisted queue, run at night / when idle, wake-lock with strict acquire and release, crash-safe state file, non-overwriting outputs, preemption by gaming and ease-off | docs/specs/host-overnight-queue.md; Fleet roadmap SPEC-3 item 1 | PARTIAL | L | - | RT | Core built on main: persisted queue, schedule evaluator, runner with strict wake-lock release, crash recovery, morning-report data, `overnight.*` pipe messages (docs/design/overnight-queue-core.md). Left: transcription kind (needs a transcripts folder and chunking), the page and toast (UI-02), status push. |
| RT-03 | Per-person local learning store and job budgets (shared by training waves) | docs/specs/training.md section 5 | MISSING | M | - | RT | Foundation for EN-17. |
| RT-04 | Phone-facing job inbox: queue results and "needs you" items readable from a paired phone, with push through relay | Fleet roadmap SPEC-3 item 2; AIPortal roadmap 12 | PARTIAL | M | RT-02 | RT | Built on main: `GET /host/inbox` (caller's own image/video/upscale jobs, titles only, relay-ready) and per-device capability switches. Left: speech jobs in the inbox, a push for "needs you" items. Earlier: only the titles-only feed `GET /v1/events/feed` and toasts existed. Content never in the feed; the phone fetches a result with its own grant. |
| RT-05 | Wave D: multi-model residency pool (LRU eviction, active-job protection, memory budget, read-only API and pipe commands) | docs/specs/host-multi-model.md | MISSING | L | - | RT | Single `chat` slot plus `chat.2` only. Shares planning with model-negotiation (RT-06). |
| RT-06 | Capability-based model negotiation (ask for a capability, Host picks, lease lifecycle, `Portal.AiHost.Client` adoption) | docs/specs/model-negotiation.md | MISSING | L | RT-05 | RT | Section 9 lists open assumptions to ratify first (recommended: ratify as written). |
| RT-07 | Per-capability consent on paired devices (chat, embeddings, images, speech, faces, vision) with a limit per capability | Fleet roadmap SPEC-3 item 2; docs/specs/host-household.md section 4 | PARTIAL | M | - | RT | Built on main: per-device denied capabilities (`403 capability_not_allowed`, one route table, unknown routes refused, `remote.device_capability` pipe message). Left: the Devices page toggles (UI lane) and a per-capability limit. |
| RT-08 | Wave A: local folder RAG ("chat with your folders"): `rag.db`, read-only guard, OneDrive no-hydrate guard, hybrid search, loopback API with scopes, control-pipe admin | docs/specs/host-local-rag.md; Fleet roadmap SPEC-3 item 5 | MISSING | L | - | RT | Embeddings and rerank routes exist; no folder indexing. AI Portal has its own index; this is the shared layer for other apps. Spec says reuse the AI Portal scan rules. |
| RT-09 | Wave E: local voice assistant (STT, streaming chat, sentence TTS, barge-in state machine, push-to-talk) | docs/specs/host-voice-assistant.md | MISSING | L | - | RT | All three stages exist as routes; the orchestrating pipeline and Home hard rules do not. UI in UI-06. |
| RT-10 | Wave H: household accounts, per-person limits, bedtime windows, kids-safe mode with PIN | docs/specs/host-household.md | OWNER | L | RT-07 | RT | OWNER: age-band guardrail and safety-filter wording is a privacy/legal text. Recommended: build accounts, limits and bedtime first (no content filter), ship kids-safe filter only after wording is approved. Shared contract with KidsPortal spec. |
| RT-11 | Wave F: arena engine (parallel or sequential run, local votes, Elo ledger, export, auto-pick suggestion) | docs/specs/host-arena.md | MISSING | M | RT-05 optional | RT | Ledger stays under the data root; exports use unique names. UI in UI-07. |
| RT-12 | Wave G: recipes engine (typed steps over real routes, one-click presets, progress and cancel, copies only) and export to Automation Portal flows (`.autoportal`) | docs/specs/host-recipes.md | MISSING | L | RT-02 | RT | Preset `image.face_restore` needs EN-04. UI in UI-08. |
| RT-13 | Wave J: dashboard metrics store (speed, memory, uptime, "saved vs cloud" estimate with user-supplied prices, export, clear history) | docs/specs/host-dashboard.md | MISSING | M | - | RT | No invented prices rule. UI in UI-09. |
| RT-14 | HomeLab core: status board model, three probes, monitor with two-failure rule, store, control messages `homelab.status` and `homelab.save` | docs/design/homelab-tab.md | BUILT | S | - | RT | DONE on main: core, store, monitor, control messages and a first page. Left in UI-01: visual pass; import/export, add from address, persisted history are backlog. |
| RT-15 | HomeLab telemetry and Wake-on-LAN: whole-system CPU, temperatures, disk and model storage report, engine routing map, WoL with rate limit, `homelab.get/refresh/storage_scan/wol_*` | SPEC-GAPS section 8 | OWNER | L | RT-14 | RT | OWNER: two HomeLab specs disagree (read-only status board vs telemetry plus WoL). Recommended: ship the approved status board first (RT-14 + UI-01), then add telemetry and WoL as phase 2 with MAC stored only on explicit opt-in. |
| RT-16 | Optional `thermals` and `storage` blocks on `GET /host/status` (read-only, no paths) | SPEC-GAPS 8.6 | MISSING | S | RT-15 | RT | Additive per api-v1 section 1. |
| RT-17 | Portal.Photos shared People store and cross-app permission gating | docs/specs/portal-photos-shared.md | MISSING | L | EN-14 | RT | Four consumers (AI Portal, Files, Plans, Studio). Biometric rules and independent review required before any face store ships. |
| RT-18 | Smart home, security and cat deterrent ("Home") | docs/specs/home.md | OWNER | L | - | RT | OWNER: very large scope (23 ecosystems, cameras, NAS recording, Ring-class alerts). Recommended: do not build inside the Host; spin out as its own Personal-only app later, and park this row. |
| RT-19 | Relay access key switched on in Settings | OWNER-DECISIONS 2 | OWNER | S | - | RT | Owner action; blocks away-from-home relay use. Recommended: switch on after the next hardware pass. |
| RT-20 | Settings Restore defaults semantics (Devices restore turns Remote off; AI restore resets home PC settings) | OWNER-DECISIONS 10 | OWNER | S | - | RT | Recommended: keep as built. |
| RT-21 | Works with defaults: 503 `backend_unavailable` vs `model_not_found`, 8192 output-token cap, first add leaves main switch off, LM Studio vision default, GPT4All profile | OWNER-DECISIONS 9; SPEC-GAPS 7 | OWNER | S | - | RT | Recommended: keep as built; revisit only if an app reports a problem. |
| RT-22 | Music tag and EU AI Act marking check; music result retention (7 days) | OWNER-DECISIONS 5, 6 | OWNER | S | EN-01 | RT | Recommended: no tag, no watermark until the EU check says otherwise; retention 7 days, only the Host's own files by name pattern. |

## Lane UI: Host window

| ID | Feature | Source | Status | Size | Depends on | Lane | Notes |
|---|---|---|---|---|---|---|---|
| UI-01 | HomeLab page: summary line, grouped cards, add/edit service flyout, empty state, 20 languages | docs/design/homelab-tab.md | MISSING | M | RT-14 | UI | Owner approved the tab 2026-12-07. Labels and tooltips only, no description text under buttons. |
| UI-02 | Overnight queue page and morning report card, toast through `AppNotificationManager` | docs/specs/host-overnight-queue.md sections 6 and 7 | MISSING | M | RT-02 | UI | |
| UI-03 | Merge density (4 levels, default Compact), feedback dialog with window-only capture, startup deferral and Suite apps navigation (Ctrl+6) branches | branches `fleet/portalaihost-density`, `-feedback`, `-startup`, `fleet/host-discover-design` | PARTIAL | S | - | UI | One commit each on branches; touch shell files, so merge one at a time. AI Portal already has density and feedback on main. |
| UI-04 | Merge accessibility, tooltip, error-resource, keyboard-accelerator and settings-model branches | six one-commit side branches: accessibility, tooltips, error-resources, keyboard-accelerators, settings-models, unit-tests | PARTIAL | S | - | UI | Six one-commit branches from 2026-12-06; check each for overlap with the tooltip and close-button work already on main. |
| UI-05 | On-screen checks for everything since 1.0.10 (light, dark, high contrast, 100/150/200 percent, narrow, RTL, German, Narrator, reduced motion) | SPEC-GAPS section 5 | PARTIAL | M | - | UI | UNVERIFIED. Write `scripts/check-settings-uia.ps1` (UI Automation, off-screen) as part of this. |
| UI-06 | Voice assistant UI: Try it and Home, push-to-talk, state chips, privacy rules | docs/specs/host-voice-assistant.md section 5 | MISSING | M | RT-09 | UI | |
| UI-07 | Arena in Try it: pick 2 models, side-by-side answers, vote buttons, ledger view, export and clear | docs/specs/host-arena.md section 6 | MISSING | M | RT-11 | UI | |
| UI-08 | Recipes page: preset list, run progress, outputs, export to Automation Portal | docs/specs/host-recipes.md section 7 | MISSING | M | RT-12 | UI | |
| UI-09 | Dashboard page: per-model speed and memory, uptime, saved-vs-cloud estimate card | docs/specs/host-dashboard.md section 7 | MISSING | M | RT-13 | UI | |
| UI-10 | Household admin: members, PIN-protected controls, limits, bedtime, parent summary | docs/specs/host-household.md section 8 | MISSING | M | RT-10 | UI | |
| UI-11 | Memory budget views: Settings > Speed, Models page and Home chips for the residency pool | docs/specs/host-multi-model.md section 6 | MISSING | S | RT-05 | UI | |
| UI-12 | Train your own style page (dataset picker, consent gate, presets, progress, preview samples) | docs/specs/host-train-lora.md section 7 | MISSING | M | EN-16 | UI | Personal build only in v1. |
| UI-13 | Live video page (camera pick, effect toggles, preview, privacy note) | docs/specs/host-live-video.md section 5 | MISSING | M | EN-18 | UI | |
| UI-14 | Settings redesign step 4: behaviour follow-ups (restore snapshot covers every setting, remember Fine-tune open state) | docs/design/settings-redesign.md section 7 | MISSING | S | - | UI | About 6 hours. Steps 1 to 3 are built. |
| UI-15 | HomeLab hardware cards and Wake-on-LAN UI (This PC card, engine routing map, WoL button with progress) | SPEC-GAPS 8.7 | MISSING | M | RT-15 | UI | Waits on the OWNER answer in RT-15. |
| UI-16 | Settings entries in the command palette | SPEC-GAPS section 6 | OWNER | S | - | UI | OWNER question. Recommended: yes; AI Portal's palette already lists Settings entries. |
| UI-17 | Settings Music action: "Clear music results" with confirmation | SPEC-GAPS section 6 | MISSING | S | EN-13 | UI | Deletes only the Host's own music output by name pattern. |
| UI-18 | Works with: custom profile editor and external-backends docs panel | EN-19, EN-22 | MISSING | S | EN-19 | UI | |
| UI-19 | Machine-translated text: native review for 1.0.8 to 1.0.12 What's new, Store text and 19 guides | OWNER-DECISIONS 1 | OWNER | M | - | UI | Recommended: ship as is, check the top five languages first. |

## Lane PL: Platform, packaging and verification

| ID | Feature | Source | Status | Size | Depends on | Lane | Notes |
|---|---|---|---|---|---|---|---|
| PL-01 | `build-msix.ps1` calls `build-upscale.ps1` when the helper is not built | SPEC-GAPS 2b | MISSING | S | - | PL | The `-Store` build already fails when x64 helpers or models are missing. |
| PL-02 | Trim DirectML debug files from `engine\vision`; confirm `DebugType=none` output | SPEC-GAPS section 6 | PARTIAL | S | - | PL | UNVERIFIED on a built package. |
| PL-03 | Release 1.0.12: version bump, What's new cards, Store listings in 20 languages | branch `fleet/host-release-1.0.12` | PARTIAL | S | UI-03 | PL | One commit unmerged. Store submit is delegated to the orchestrator. |
| PL-04 | Linux UMA AI server phase 1: Linux-side llama and sd services with GTT tuning, Windows-side discovery and client | docs/specs/linux-ai-server.md | MISSING | L | - | PL | Owner AI-lab setup (dual-boot). NEEDS-COORDINATOR before code. |
| PL-05 | Linux headless `PortalAIHost.Service` port (phase 2) | docs/specs/linux-ai-server.md section 7 | MISSING | L | PL-04 | PL | |
| PL-06 | Benchmarks: Windows Vulkan vs Linux Vulkan vs Linux HIP | linux-ai-server section 8; gpu-vendors section 6 | MISSING | M | PL-04 | PL | Owner hardware. |
| PL-07 | Hardware tests on NVIDIA (CUDA flavour) and Best-tier PC | OWNER-DECISIONS 3 | OWNER | M | - | PL | Owner action. Blocks only the "tested on real hardware" claim. Recommended: run `scripts/measure-*.ps1` on the AI Max and one NVIDIA PC together. |
| PL-08 | Real-install tests for every app named in Store text | OWNER-DECISIONS 7 | OWNER | M | - | PL | Recommended: stay generic in Store text; test Ollama, LM Studio and Jan before naming. |
| PL-09 | Store phase for music (native port, catalogue pack, soak) | SPEC-GAPS 1e; OWNER-DECISIONS 4 | OWNER | L | EN-01, EN-11 | PL | OWNER: ACE-Step weight licence and training-data terms. Recommended: stay personal-only until cleared; Demucs weights are never Store. |
| PL-10 | SFace and MS-Celeb-1M question for Store face recognition | OWNER-DECISIONS 12 | OWNER | S | - | PL | Recommended: keep faces out of the Store package; personal build only. |
| PL-11 | Stale branches: `lang-runtime` obsolete; old `backup/*`, `hdesign-*`, `models-location` | SPEC-GAPS section 6 | PARTIAL | S | - | PL | Delete only after the owner agrees; archive first. |
| PL-12 | Merge `docs/spec-gaps-1`, `docs/task-packs` and refresh SPEC-GAPS after this backlog lands | branches `docs/*` | PARTIAL | S | - | PL | Docs only. `docs/client-mode-v1.md` and `docs/design/external-backends.md` still say nothing is built; keep one source of truth. |

## Owner decisions with a recommended answer

| Row | Question | Recommended answer |
|---|---|---|
| EN-03 | Licence-clean caption and OCR models for Store | Qwen3-VL small (Apache-2.0) plus an Apache-2.0 ONNX detector and recogniser; sign after licence check |
| EN-04 | GFPGAN legal clearance (third-party StyleGAN2 parts) | Personal build only until cleared |
| EN-27 | Cloud and GPU rental open decisions | BYOK, off by default, hard cap, per-call approval; no code before answers |
| PL-09 | ACE-Step licence for Store | Personal-only until cleared |
| PL-10 | SFace in Store | Excluded |
| RT-10 | Kids-safe filter wording | Accounts and limits first; filter after wording approval |
| RT-15 | Two HomeLab specs | Status board first, telemetry and WoL second |
| RT-17 | Biometric People store rules | Independent review before any build |
| RT-18 | Smart home spec | Park; spin out as a separate Personal app |
| RT-19 | Relay access key | Switch on after next hardware pass |
| RT-20, RT-21 | Restore and Works with defaults | Keep as built |
| RT-22 | Music tag, retention | No tag; 7 days retention |
| UI-16 | Settings in palette | Yes |
| UI-19 | Native translation review | Ship; check top five languages |
| PL-07, PL-08 | Hardware and real-install tests | Run together on owner PCs |
