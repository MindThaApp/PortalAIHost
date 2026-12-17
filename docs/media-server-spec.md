# Strix Halo Media Server Specification (Ledger 310)

This specification compares the Strix Halo (AI Max, Linux/ROCm) LAN-only media server proposal against what already exists in `PortalAIHost` and `StudioPortal`, identifies genuine gaps, defines a phased implementation plan, and records verified code and model-weight licences for both Store and Personal builds.

## 1. Already in spec / code

Every item below already exists on `origin/main` in `PortalAIHost` or `StudioPortal`. New work must reuse or extend these components rather than creating parallel implementations.

### ComfyUI client & Wan 2.2 catalogue
- **Reuse `ComfyUiBackend` (`PortalAIHost/src/Portal.AiHost.Core/Backends/ComfyUi/ComfyUiBackend.cs`); do not add a new ComfyUI HTTP client.**
- **Reuse `ComfyUiWorkflow` (`PortalAIHost/src/Portal.AiHost.Core/Backends/ComfyUi/ComfyUiWorkflow.cs`); do not add a new ComfyUI workflow serializer/templating layer.**
- **Reuse `ComfyUiGuard` and `ComfyUiStore` (`PortalAIHost/src/Portal.AiHost.Core/Backends/ComfyUi/ComfyUiGuard.cs`, `ComfyUiStore.cs`); do not add a new ComfyUI URL guard or config store.**
- **Reuse `ComfyUiViewModel` (`PortalAIHost/src/PortalAIHost.App/ViewModels/ComfyUiViewModel.cs`); do not add a new ComfyUI settings view model.**
- **Reuse `catalogue-gen-wan22.proposed.json` (`PortalAIHost/docs/catalogue-gen-wan22.proposed.json`) and `Wan22CatalogueTests` (`PortalAIHost/tests/Portal.AiHost.Core.Tests/Models/Wan22CatalogueTests.cs`); do not add a second Wan 2.2 catalogue schema.**
- **Reuse `SdCppEngine`, `SdCppArgs`, `SdCppProgress`, and `GenerationPlanner` (`PortalAIHost/src/Portal.AiHost.Engine/SdCppEngine.cs`, `SdCppArgs.cs`, `SdCppProgress.cs`, `PortalAIHost/src/Portal.AiHost.Models/Planning/GenerationPlanner.cs`); do not add a new native `sd.cpp` runner or memory planner.**
- **Reuse `HostGenerationService` (`StudioPortal/src/StudioPortal.Core/Generation/HostGenerationService.cs`); do not add a new Media Studio image/video job client.**

### Job queue & progress reporting
- **Reuse `GenerationService` (`PortalAIHost/src/Portal.AiHost.Core/Generation/GenerationService.cs`, `GenerationService.Media.cs`, `GenerationService.Upscale.cs`); do not add a new image/video/join/upscale job queue.**
- **Reuse `AiHostRuntime.Generation` and `ProgressPump` (`PortalAIHost/src/Portal.AiHost.Core/Runtime/AiHostRuntime.Generation.cs`, `ProgressPump.cs`); do not add a new generation runtime facade or progress pump.**
- **Reuse `UploadService` (`PortalAIHost/src/Portal.AiHost.Core/Generation/UploadService.cs`); do not add a new `/host/uploads` store.**
- **Reuse `DirectorRunner` (`StudioPortal/src/StudioPortal.Core/Director/Runner/DirectorRunner.cs`); do not add a new Media Studio shot-by-shot job runner.**

### Transcription (Whisper / Sherpa)
- **Reuse `SherpaTranscriber` (`PortalAIHost/src/Portal.AiHost.VoiceServer/SherpaTranscriber.cs`) and `TranscriptionInput` (`PortalAIHost/src/Portal.AiHost.Core/Voice/TranscriptionInput.cs`); do not add a duplicate local transcription wrapper.**
- Note: `PortalAIHost/docs/product-spec.md` (§13) already specifies `POST /v1/audio/transcriptions` as the OpenAI-compatible transcription endpoint; remote LAN speech servers (Speaches / faster-whisper / WhisperX) should plug behind this existing contract.

### Text-to-speech (TTS) & voice library
- **Reuse `SpeechJobs`, `VoiceService`, `VoiceLibrary`, `VoiceDashboard`, and `VoiceLimits` (`PortalAIHost/src/Portal.AiHost.Core/Voice/SpeechJobs.cs`, `VoiceService.cs`, `VoiceLibrary.cs`, `VoiceDashboard.cs`, `VoiceLimits.cs`); do not add a new speech job queue or shared voice/consent store.**
- **Reuse `VoiceServerAdapter` (`PortalAIHost/src/Portal.AiHost.Engine/VoiceServerAdapter.cs`) and `VoiceHttpServer` / `SherpaSynthesizer` (`PortalAIHost/src/Portal.AiHost.VoiceServer/VoiceHttpServer.cs`, `SherpaSynthesizer.cs`); do not add a new local TTS helper server.**
- **Reuse `AiHostClient.Voice` (`PortalAIHost/src/Portal.AiHost.Client/AiHostClient.Voice.cs`) and `HostSpeechService` (`StudioPortal/src/StudioPortal.Core/Generation/HostSpeechService.cs`); do not add a new TTS client.**

### FFmpeg & media assembly
- **Reuse `FfmpegRunner`, `FfmpegProcess`, `FfmpegArgs`, `FfmpegEncoders`, `FfmpegFailure`, and `FfmpegVideoUpscaleMedia` (`PortalAIHost/src/Portal.AiHost.Engine/FfmpegRunner.cs`, `FfmpegProcess.cs`, `FfmpegArgs.cs`, `FfmpegEncoders.cs`, `FfmpegFailure.cs`, `Upscale/FfmpegVideoUpscaleMedia.cs`); do not add a new ffmpeg runner or hardware-encoder probe.**
- **Reuse `MediaEncodeResolver` (`PortalAIHost/src/Portal.AiHost.Core/Generation/MediaEncodeResolver.cs`); do not add a new encode settings resolver.**
- **Reuse `HostMediaService` (`StudioPortal/src/StudioPortal.Core/Generation/HostMediaService.cs`); do not add a new Media Studio join/last-frame client.**

### Pairing, LAN TLS & E2E relay
- **Reuse `RemoteAccess`, `LanServer`, and `RelayBridge` (`PortalAIHost/src/Portal.AiHost.Server/RemoteAccess.cs`, `LanServer.cs`, `RelayBridge.cs`); do not add a new remote auth handler, LAN TLS listener, or relay bridge.**
- **Reuse `PairingService`, `DevicePairingClient`, `HostCertificate`, `LanConnector`, `RelayConnector`, and `RelayProtocol` (`PortalAIHost/src/Portal.AiHost.Core/Remote/PairingService.cs`, `Client/DevicePairingClient.cs`, `HostCertificate.cs`, `Client/LanConnector.cs`, `Client/RelayConnector.cs`, `RelayProtocol.cs`); do not add a new PAKE/X25519 pairing or remote transport layer.**
- **Reuse `HostDiscovery` and `AiHostClient.Transport` (`PortalAIHost/src/Portal.AiHost.Client/Internal/HostDiscovery.cs`, `AiHostClient.Transport.cs`); do not add a new Host discovery/transport layer.**
- **Reuse the Cloudflare Worker E2E relay (`PortalAIHost/relay/src/index.ts`) and `PortalAIHost/docs/specs/host-to-host-pairing.md`; do not add a second relay protocol.**

---

## 2. Gaps (8-point proposal vs existing code/specs)

1. **AI Max (Linux/ROCm) LAN media server & NAS storage:**
   - *Exists:* `ComfyUiBackend` talks to a ComfyUI HTTP endpoint; `LanServer` + `PairingService` handle Windows Host LAN access.
   - *Gap:* No remote OpenAI-compatible speech server adapter (Speaches / faster-whisper / WhisperX) in `PortalAIHost`; no NAS-backed media path mapping (SMB/NFS direct link) so Windows stays client-only without copying multi-GB intermediates over HTTP.
2. **Five media pipelines:**
   - *(a) Audio -> transcript (WhisperX word timestamps + diarization):* **Gap.** `SherpaTranscriber` exists, but word-level forced alignment and speaker diarization over a LAN WhisperX/Speaches backend are not yet wired into Host or Studio.
   - *(b) Edited transcript -> audio (diff + voice-clone TTS splice + crossfade + LLM edit instructions):* **Gap.** `SpeechJobs` and `VoiceLibrary` exist, but there is no transcript-diff planner, span-only voice-clone regeneration (Chatterbox / CosyVoice2 / IndexTTS2 / F5), word-timestamp crossfade splicer in `FfmpegArgs`, or LLM edit-instruction pass ("remove ums", "calmer").
   - *(c) Audio -> audio (Seed-VC / RVC, Demucs stems, ACE-Step music):* **Gap.** Not wired into `PortalAIHost` job kinds or `StudioPortal` (note: Music Portal has separate ACE-Step/Demucs work, so any Host audio-to-audio backend should expose a clean HTTP contract reusable by both apps).
   - *(d) Audio -> video (Wan S2V / InfiniteTalk talking heads, LatentSync / MuseTalk re-lip-sync):* **Gap.** Neither talking-head generation nor lip-sync re-timing exists in `ComfyUiWorkflow` or `StudioPortal`.
   - *(e) Transcript -> video (LLM shot list -> Wan 2.2 clips -> ffmpeg assembly):* *Partially exists.* `StudioPortal` already has `HostChatPlanner`, `ShotPlanParser`, `DirectorRunner`, and `HostMediaService` joins. *Gap:* Wiring `DirectorRunner` to remote ComfyUI Wan 2.2 workflows, dry-run timing estimates (`?dry_run=true`), `trim_start_seconds`, and `/host/uploads` integration in joins (tracked in `StudioPortal/docs/SPEC-GAPS.md` and `director-design.md` §5.4–5.7).
3. **Director driving ComfyUI via MCP:**
   - *Gap:* No external MCP server wrapping ComfyUI workflows (outside ComfyUI) for `PortalAIHost` LLM tool-calling.
4. **SwarmUI C# code reuse:**
   - *Exists:* `ComfyUiBackend` already covers basic HTTP prompt submission and polling.
   - *Gap:* WebSocket live progress streaming, richer workflow templating, multi-backend balancing, and remote model listing/management (all available to port selectively from SwarmUI's MIT-licensed C# backend without taking its JS UI).
5. **Transcript editor in Media Studio (Audapolis / autocut ideas):**
   - *Gap:* `StudioPortal` has no text-based audio/video transcript editor UI (delete/replace words -> non-destructive cut/overdub timeline). Note: Audapolis is AGPL-3.0 (ideas only; zero code reuse in Store builds).
6. **Two-track licensing & third-party notices:**
   - *Gap:* `StudioPortal/docs/THIRD-PARTY-NOTICES.md` currently lists only `flag-icons` (MIT). Neither repo yet enforces a Store vs Personal backend/model gate based on verified code + weights licences.
7. **Remote web front:**
   - *Gap:* SwarmUI web UI can serve as LAN admin today, but there is no ASP.NET Core/Blazor remote web front in `PortalAIHost` for job monitoring, transcript edit approval, downloads, and backend restarts (behind `PairingService` / `RelayBridge` or Tailscale, never port forwarding; Store build requires `privateNetworkClientServer` capability).
8. **Hardware expectations & scheduling:**
   - *Gap:* No low-res draft (Wan 2.2 5B) vs overnight final queue priority/preset split, and no GPU-slot vs CPU-lane scheduler in `GenerationService` for Strix Halo (ROCm `gfx1151`).

---

## 3. Implementation plan

Phases are ordered by fastest user value on Strix Halo (fast Whisper/TTS/LLM first; minutes-per-clip video queue last).

### Phase 1 — WhisperX transcript + TTS splice overdub
- **Goal:** Transcribe audio/video with word-level timestamps and speaker diarization, edit text in Media Studio, and regenerate only changed spans with voice-clone TTS spliced cleanly with crossfades.
- **Reuse list:**
  - `PortalAIHost`: `TranscriptionInput`, `SpeechJobs`, `VoiceService`, `VoiceLibrary`, `FfmpegRunner`, `FfmpegArgs`, `UploadService`, `ProgressPump`, `LanServer`, `PairingService`.
  - `StudioPortal`: `HostSpeechService`, `HostMediaService`, `Director` non-destructive project folder layout (`tmp\*.part`, unique output names).
- **New components:**
  - `PortalAIHost`: `LanSpeechBackend` (OpenAI-compatible `/v1/audio/transcriptions` + word-timestamp/diarization extension talking to Speaches / WhisperX on AI Max), `VoiceCloneBackend` adapter (Chatterbox / CosyVoice2 over HTTP), `AudioSplicePlanner` + `FfmpegArgs` crossfade filtergraph builder, and `TranscriptDiffService` (word-span diff + optional LLM rewrite instruction pass).
  - `StudioPortal`: Transcript Editor page/panel (word-level selection, delete/overdub/instruction actions, non-destructive preview & export to unique filename) with explicit state model.
- **Store vs Personal track:**
  - **Store:** Speaches + `faster-whisper` (MIT) or WhisperX (BSD-2-Clause, user-supplied HF token for gated `pyannote/speaker-diarization-3.1` MIT weights); Chatterbox (MIT code + MIT weights) or CosyVoice2 (Apache-2.0 code + Apache-2.0 weights); LGPL FFmpeg build.
  - **Personal:** Adds F5-TTS (CC-BY-NC-4.0 weights), IndexTTS2 (custom bilibili licence), Seed-VC (GPL-3.0), Demucs (MUSDB18-HQ NC risk).
- **Tests:**
  - Unit tests for `TranscriptDiffService` (insert/delete/replace spans, boundary clamping, crossfade window calculation), `FfmpegArgs` splice filtergraph generation, `LanSpeechBackend` response parsing (mock HTTP), and Transcript Editor state model (every prerequisite/error/ready state).
  - Integration test with a short synthetic WAV: transcribe -> replace 2 words -> splice -> verify output duration, non-zero audio, and original file untouched.

### Phase 2 — Lip-sync & talking heads
- **Goal:** Re-lip-sync edited video spans after Phase 1 overdubs, and generate talking-head clips from audio + reference portrait.
- **Reuse list:**
  - `PortalAIHost`: `ComfyUiBackend`, `ComfyUiWorkflow`, `GenerationService`, `UploadService`, `FfmpegRunner`, `ProgressPump`.
  - `StudioPortal`: `HostGenerationService`, `HostMediaService`, Transcript Editor span selection from Phase 1.
- **New components:**
  - `PortalAIHost`: ComfyUI WebSocket progress listener (porting the MIT C# WebSocket pattern from SwarmUI into `ComfyUiBackend`), workflow templates in `ComfyUiWorkflow` for MuseTalk / LatentSync (lip-sync) and Wan S2V / InfiniteTalk (talking heads), and a span-level video-audio re-mux step in `GenerationService.Media.cs`.
  - `StudioPortal`: "Re-lip-sync edited spans" action in Transcript Editor and "Talking head" mode in Video/Director panels with explicit state models.
- **Store vs Personal track:**
  - **Store:** ComfyUI strictly as an external separate process over HTTP (never bundled/linked); Wan S2V (Apache-2.0), InfiniteTalk (Apache-2.0), MuseTalk (MIT, after auditing third-party deps `dwpose`/`S3FD`/`sd-ft-mse-vae`). LatentSync (OpenRAIL++ weights) only if OpenRAIL++ use-restriction notice is passed through.
  - **Personal:** Unrestricted access to all ComfyUI custom nodes and research weights on AI Max.
- **Tests:**
  - Unit tests for ComfyUI WebSocket progress parsing, workflow template parameter injection, span timestamp alignment, and Store/Personal backend policy gating.
  - Integration test against a mock ComfyUI HTTP+WS server verifying progress events, cancellation, and non-destructive output naming.

### Phase 3 — Video queue, Director MCP & remote web front
- **Goal:** Queue overnight Wan 2.2 5B (draft) and 14B (final) video jobs on AI Max, let the Host LLM drive ComfyUI via an external MCP server, and expose a LAN/relay-protected web front for job control.
- **Reuse list:**
  - `PortalAIHost`: `ComfyUiBackend`, `GenerationService`, `catalogue-gen-wan22.proposed.json`, `RemoteAccess`, `LanServer`, `RelayBridge`, `PairingService`, `FfmpegRunner`.
  - `StudioPortal`: `HostChatPlanner`, `ShotPlanParser`, `DirectorRunner`, `JoinPlanBuilder`, `FilmMaker`.
- **New components:**
  - `PortalAIHost`: Multi-backend queue priority (draft vs overnight final) and remote model inventory in `ComfyUiBackend` (drawing from SwarmUI's MIT C# backend patterns), `POST /host/video/jobs?dry_run=true` and `trim_start_seconds` support, NAS SMB/NFS path-reference mode for large media, standalone ComfyUI MCP server (outside ComfyUI), and ASP.NET Core/Blazor remote web front behind `PairingService` / `RelayBridge` (or Tailscale).
  - `StudioPortal`: Wire `DirectorRunner` capability checks (`video_containers`, `video_joins`, `generation.image_to_video`), draft-vs-final toggle, and crash-recovery job adoption via client request ID.
- **Store vs Personal track:**
  - **Store:** Add `privateNetworkClientServer` capability in MSIX manifest for LAN-only access; no port forwarding; ComfyUI remains external over HTTP; Wan 2.2 (Apache-2.0) and ACE-Step (MIT/Apache-2.0) permitted; update `THIRD-PARTY-NOTICES.md` for every bundled or attributed component.
  - **Personal:** SwarmUI web UI for direct admin alongside the Blazor front; optional GPL/NC models enabled via Personal profile.
- **Tests:**
  - Unit tests for draft/overnight queue ordering, dry-run VRAM/time estimation, `trim_start_seconds` ffmpeg args, MCP tool schema validation, and remote web front auth/pairing guard (rejecting unauthenticated or non-LAN/non-relay requests).

---

## 4. Licence table (code and weights verified separately)

Store build rule: permissive code AND permissive commercial-use weights only; GPL engines are Store-safe only when run as an external separate process over HTTP (never linked or bundled). Personal build may use GPL/AGPL tools and non-commercial weights for own use only.

| Project | Code licence | Weights licence | Store OK? | URL checked |
|---|---|---|---|---|
| **ComfyUI** (`Comfy-Org/ComfyUI`) | GPL-3.0 | N/A (engine; loaded models vary) | Separate process over HTTP only | https://github.com/Comfy-Org/ComfyUI |
| **Speaches** (`speaches-ai/speaches`) | MIT | N/A (server; loaded models vary) | Yes (subject to loaded weights) | https://github.com/speaches-ai/speaches |
| **faster-whisper** + OpenAI Whisper | MIT | MIT (`openai/whisper`) | Yes | https://github.com/SYSTRAN/faster-whisper , https://github.com/openai/whisper |
| **WhisperX** + `pyannote/speaker-diarization-3.1` | BSD-2-Clause | MIT (gated on Hugging Face) | Yes (user supplies own HF token after accepting terms) | https://github.com/m-bain/whisperX , https://huggingface.co/pyannote/speaker-diarization-3.1 |
| **Chatterbox TTS** (`resemble-ai/chatterbox`) | MIT | MIT (`ResembleAI/chatterbox`) | Yes | https://github.com/resemble-ai/chatterbox , https://huggingface.co/ResembleAI/chatterbox |
| **CosyVoice2** (`FunAudioLLM/CosyVoice`) | Apache-2.0 | Apache-2.0 (`FunAudioLLM/CosyVoice2-0.5B`) | Yes | https://github.com/FunAudioLLM/CosyVoice , https://huggingface.co/FunAudioLLM/CosyVoice2-0.5B |
| **IndexTTS2** (`index-tts/index-tts`) | Custom (bilibili Model Use License) | Custom (bilibili Model Use License) | Conditional (<100M MAU & <RMB 1B revenue; no training other models) | https://github.com/index-tts/index-tts , https://huggingface.co/IndexTeam/IndexTTS-2 |
| **F5-TTS** (`SWivid/F5-TTS`) | MIT | CC-BY-NC-4.0 (non-commercial) | No (Personal build only) | https://github.com/SWivid/F5-TTS , https://huggingface.co/SWivid/F5-TTS |
| **Seed-VC** (`Plachtaa/seed-vc`) | GPL-3.0 | GPL-3.0 (`Plachta/Seed-VC`) | Separate process over HTTP only | https://github.com/Plachtaa/seed-vc , https://huggingface.co/Plachta/Seed-VC |
| **RVC** (`Retrieval-based-Voice-Conversion-WebUI`) | MIT | MIT (base pretrained weights) | Yes (base weights only; user voices separate) | https://github.com/RVC-Project/Retrieval-based-Voice-Conversion-WebUI , https://huggingface.co/lj1995/VoiceConversionWebUI |
| **Demucs** (`facebookresearch/demucs`) | MIT | Not explicitly MIT (trained on MUSDB18-HQ with CC-BY-NC tracks) | No (Personal build only) | https://github.com/facebookresearch/demucs |
| **ACE-Step** (`ace-step/ACE-Step`) | MIT (v1.5) / Apache-2.0 (v1.0) | MIT (v1.5) / Apache-2.0 (v1.0) | Yes (include Apache-2.0 notices for sub-components) | https://github.com/ace-step/ACE-Step , https://huggingface.co/ACE-Step |
| **Wan 2.2 / Wan S2V** (`Wan-Video/Wan2.2`) | Apache-2.0 | Apache-2.0 (`Wan-AI/Wan2.2-S2V-14B`) | Yes | https://github.com/Wan-Video/Wan2.2 , https://huggingface.co/Wan-AI/Wan2.2-S2V-14B |
| **InfiniteTalk** (`MeiGen-AI/InfiniteTalk`) | Apache-2.0 | Apache-2.0 (`MeiGen-AI/InfiniteTalk`) | Yes | https://github.com/MeiGen-AI/InfiniteTalk , https://huggingface.co/MeiGen-AI/InfiniteTalk |
| **LatentSync** (`bytedance/LatentSync`) | Apache-2.0 | OpenRAIL++ (`ByteDance/LatentSync`) | Conditional (must pass down OpenRAIL++ use restrictions) | https://github.com/bytedance/LatentSync , https://huggingface.co/ByteDance/LatentSync |
| **MuseTalk** (`TMElyralab/MuseTalk`) | MIT | MIT (commercial-OK; test data is NC) | Yes (audit `dwpose`, `S3FD`, `sd-ft-mse-vae` deps first) | https://github.com/TMElyralab/MuseTalk , https://huggingface.co/TMElyralab/MuseTalk |
| **SwarmUI** (`mcmonkeyprojects/SwarmUI`) | MIT | N/A (orchestrator/UI) | Yes (C# backend code only; ComfyUI remains GPL-3.0) | https://github.com/mcmonkeyprojects/SwarmUI |
| **Audapolis** (`bugbakery/audapolis`) | AGPL-3.0 | N/A | No (Personal build only; ideas only for Studio) | https://github.com/bugbakery/audapolis |
| **autocut** (`mli/autocut`) | Apache-2.0 | N/A (uses Whisper) | Yes | https://github.com/mli/autocut |
| **FFmpeg** (LGPL vs GPL build) | LGPL-2.1+ (default) / GPL-2.0+ (`--enable-gpl`) | N/A | LGPL build: Yes (dynamic link + notices); GPL build: separate process only | https://ffmpeg.org/legal.html |

---

## 5. Browser interface (Ledger 311)

Portal AI Host serves a responsive browser interface on the home network so any device (phone, tablet, or another PC) can monitor jobs, edit transcripts, generate media, manage models, and check backend health without installing a native client.

### 5.1 Screens
1. **Jobs queue & progress:** Live active/queued/completed jobs with tabular-nums progress (`3 of 8`), ETA, cancel, retry, and clear-finished actions.
2. **Transcript editor:** Word-level transcript view synced to audio/video playback; edit text, mark overdub spans, approve overdubs, and play before/after audio/video previews non-destructively.
3. **Generation (image, video, music, voice):** Unified generate view with saved presets, simple defaults visible, and advanced parameters behind a `More` toggle.
4. **Downloads:** Completed outputs grouped by job/date with one-click download and copy-path; never overwrites user files.
5. **Models:** Installed and remote AI Max models with size, licence badge (Store-safe vs Personal-only), load/unload, and refresh.
6. **Backend health:** Per-backend status cards (ComfyUI, Speaches/WhisperX, LM Studio/`llama-server`, TTS, Lip-sync) with live latency, memory usage, and Restart buttons.
7. **Settings:** Appearance (Light/Dark/High-Contrast, motion preference), LAN/relay status, guest read-only toggle, and NAS path display.
8. **Pairing:** QR code / 6-digit pairing code flow backed by `PairingService`, active paired devices list, and revoke controls.

### 5.2 SwarmUI frontend reuse & Portal design alignment
- **Verified frontend licence:** `https://github.com/mcmonkeyprojects/SwarmUI` is licensed under the **MIT License** (`LICENSE.txt`, covering `src/wwwroot/` and `src/Pages/`). Retain the MIT copyright and licence notice in adapted files and in `THIRD-PARTY-NOTICES.md`.
- **Files to copy and adapt:**
  - `src/Pages/_Layout.cshtml` and `src/Pages/Text2Image.cshtml` (layout shell and generate-page structure, adapted to our static/Razor shell).
  - `src/wwwroot/js/util.js` and `src/wwwroot/js/site.js` (DOM helpers and API request wrapper, re-pointed at Portal AI Host endpoints).
  - `src/wwwroot/js/genpage/gentab/layout.js`, `params.js`, `models.js`, `presets.js`, and `src/wwwroot/js/genpage/helpers/browser.js` (split-pane layout, parameter binding, model browser, presets, and output grid).
  - `src/wwwroot/css/themes/modern.css` and `src/wwwroot/css/genpage.css` (structural layout rules only, re-skinned with Portal design tokens).
- **Leave out:** ComfyUI graph editor tabs, SwarmUI multi-tenant `Server`/`User` admin pages, extension loaders, and non-Portal themes.
- **Portal design system (`portal-design.md`):**
  - **Tokens:** Map Light/Dark/High-Contrast palette, `Segoe UI Variable` + `Cascadia Mono`, 12 px minimum font size, 4 px spacing grid, 4 px control / 8 px card radii, and `tabular-nums` for live counts to CSS custom properties.
  - **Motion:** `fast` 83 ms, `normal` 167 ms, `nav` 250 ms, `slow` 333 ms, settle curve `cubic-bezier(0.45, 0, 0.1, 1)`, compositor-only animations (`transform`, `opacity`), and `prefers-reduced-motion: reduce`.
  - **Controls rule:** Buttons, menu items, and tool lists show **icon + short label (1–3 words) only** — no description text under buttons; explanations and shortcuts go in tooltips (`title`/`aria-describedby`).
  - **No blocking modals** for pickers, filters, or model browsers (use inline panes or light-dismiss flyouts); reserve modals strictly for irreversible destructive confirmations.

### 5.3 Security & destructive-action guardrails
- **Home network only by default:** Bound to LAN interfaces via `LanServer`; never opens UPnP or advises router port forwarding.
- **Authentication:** Sign-in uses the existing `PairingService` (PAKE/X25519 + scoped session token).
- **Outside access:** Only via `RelayBridge` (E2E-encrypted relay) or Tailscale.
- **Guest read-only mode:** Optional toggle issuing a read-only session token (can view jobs, transcripts, and downloads; cannot submit, edit, restart, or delete).
- **Destructive actions:** Deleting a job, clearing an output cache, or removing a model always requires explicit confirmation, operates only on app-managed staging/cache files, and **never** deletes or overwrites the user's own source media.

### 5.4 Explicit state models (every screen)
Every browser screen has **one explicit, unit-tested C# state model** (shared with the backend API and tested in `Portal.AiHost.Server.Tests` / `PortalAIHost.App.Tests`):
- Each state exposes **one honest status line** naming the real cause (never reusing one status string for different causes).
- Each state exposes **one primary action** that fixes or advances it.
- Controls that cannot work in the current state are **hidden** or **disabled with a reason tooltip**.
- Every state (unpaired, guest read-only, offline, loading, empty, error, busy, ready) is unit-tested before handover.

### 5.5 Hosting choice: static HTML/JS + JSON/WebSocket API inside `LanServer` (Recommended)
- **Recommendation:** Serve static HTML/CSS/JS assets (adapted from SwarmUI's MIT vanilla JS) directly from Portal AI Host's existing `LanServer` (ASP.NET Core / Kestrel) alongside the existing REST + WebSocket APIs, rather than adding Blazor Server or Blazor WebAssembly.
- **Reasons:**
  1. **Zero extra runtime weight:** Keeps MSIX package size small (no Blazor WASM `.NET` runtime download to phones/tablets) and avoids persistent SignalR circuit memory per browser tab (critical on 16 GB Windows hosts).
  2. **Direct SwarmUI reuse:** SwarmUI's `genpage/*.js` and `browser.js` are already vanilla JS; adapting them into static files served by `LanServer` avoids rewriting them into Razor components.
  3. **Clean offline/mobile resilience:** Phones sleeping on Wi-Fi reconnect cleanly to stateless REST + WebSocket progress streams without Blazor Server circuit-expired reload screens.
  4. **Single auth & test boundary:** All state transitions remain pure C# state models serialized as JSON from `LanServer`, giving 100% C# unit-test coverage without headless browser overhead.
