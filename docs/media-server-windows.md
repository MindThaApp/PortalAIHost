# Strix Halo Media Server — Windows Apps Specification (Ledger 311)

This document specifies what each Windows Portal app needs to connect to the Linux AI Max media server and expose the browser interface, while reusing existing code across the suite.

## 1. Portal AI Host (`PortalAIHost`)

### 1.1 Existing classes to reuse
- **Reuse `ExternalBackendHub`, `ExternalBackend`, `BackendStore`, `BackendProfile`, `CustomBackendProfiles`, `BackendHttp`, `LoopbackGuard`, and `OpenAiDtos` (`src/Portal.AiHost.Core/Backends/*.cs`, `src/Portal.AiHost.Contracts/OpenAiDtos.cs`); do not add a new backend registry or LAN OpenAI client.**
- **Reuse `HomeLabService`, `HomeLabCenter`, `HomeLabMonitor`, `HomeLabProbe`, `HomeLabStore`, `HomeLabSecrets`, and `DpapiBackendKeyProtector` (`src/Portal.AiHost.Core/HomeLab/*.cs`, `src/Portal.AiHost.Platform.Windows/Identity/DpapiBackendKeyProtector.cs`); do not add a new LAN host probe or secret store.**
- **Reuse `ComfyUiBackend`, `ComfyUiWorkflow`, `ComfyUiStore`, and `ComfyUiGuard` (`src/Portal.AiHost.Core/Backends/ComfyUi/*.cs`); do not add a new ComfyUI client.**
- **Reuse `HealthChecker`, `AiHostRuntime.Health`, `AiHostRuntime.Backend`, and `IInferenceBackend` (`src/Portal.AiHost.Core/Runtime/*.cs`); do not add a new health-check service.**
- **Reuse `LanServer`, `RemoteAccess`, and `WindowsLanNetworkProbe` (`src/Portal.AiHost.Server/LanServer.cs`, `RemoteAccess.cs`, `src/Portal.AiHost.Platform.Windows/Security/WindowsLanNetworkProbe.cs`); do not add a new LAN HTTP server.**
- **Reuse `PairingService`, `DevicePairingClient`, `PairingLink`, `RelayBridge`, `RelayConnector`, `RelayProtocol`, and `RemoteBackend` (`src/Portal.AiHost.Core/Remote/*.cs`, `src/Portal.AiHost.Server/RelayBridge.cs`); do not add a new pairing or relay layer.**
- **Reuse `GenerationService` (and all partials `.Director.cs`, `.Durability.cs`, `.Inbox.cs`, `.Media.cs`, `.Overnight.cs`, `.Upscale.cs`, `.UpscaleVideo.cs`) and `GenerationJobStore` (`src/Portal.AiHost.Core/Generation/*.cs`); do not add a new job queue.**
- **Reuse `SpeechJobs`, `VoiceService`, `VoiceLibrary`, `FfmpegRunner`, and `FfmpegArgs` (`src/Portal.AiHost.Core/Voice/*.cs`, `src/Portal.AiHost.Engine/Ffmpeg*.cs`); do not add new speech or ffmpeg wrappers.**

### 1.2 New additions required in `PortalAIHost`
1. **Remote AI Max backend registry & health checks:** Extend `BackendProfile` / `HomeLabService` with typed remote media backends (`ComfyUI`, `Speaches/WhisperX`, `LM Studio / llama-server`, `TTS`, `LipSync`, and the Linux health helper API). Each backend gets one explicit, unit-tested state model (`Unconfigured`, `Checking`, `Offline`, `AuthFailed`, `VersionMismatch`, `Busy`, `Ready`) with one honest status line and one primary action.
2. **Browser interface host:** Serve static web assets (`/web/*`) and JSON/WebSocket state endpoints from `LanServer`, gated by `PairingService` session tokens (plus optional guest read-only scope).
3. **Transcript-diff & span-splice pipeline:** Pure-logic `TranscriptDiffPlanner` and `AudioSpanSplicer` on top of `FfmpegArgs`/`FfmpegRunner`, `SpeechJobs`, and `VoiceLibrary`. Always writes to unique output paths; never modifies user originals.
4. **ComfyUI WebSocket progress listener:** Extend `ComfyUiBackend` with a WebSocket listener (adapting SwarmUI's MIT C# pattern) pushing live step/preview progress into `ProgressPump` and `GenerationService`.
5. **NAS path mapping:** Optional configuration mapping Windows UNC/drive paths (e.g., `\\nas\media\...`) to Linux AI Max mount paths (e.g., `/mnt/nas/media/...`) so large video/audio files are referenced in place over the direct NAS link rather than copied over HTTP.
6. **Store vs Personal track gate:** Enforce the licence matrix in `docs/media-server-spec.md` §4 so Store builds only enable permissive backends/weights (and external HTTP-only ComfyUI), while Personal builds can opt into GPL/AGPL tools and non-commercial weights.

---

## 2. Media Studio (`StudioPortal`)

### 2.1 Existing classes to reuse
- **Reuse `HostChatPlanner`, `ShotPlanParser`, `PlannerSchema`, and `DirectorRunner` (`src/StudioPortal.Core/Director/Planning/*.cs`, `Runner/DirectorRunner.cs`); do not add a new shot planner or Director runner.**
- **Reuse `FilmStateStore`, `ProjectStore`, `Storyboard`, `CastLibrary`, and `ShotPromptComposer` (`src/StudioPortal.Core/Director/*.cs`); do not add a new project/storyboard store.**
- **Reuse `HostGenerationService`, `HostMediaService` (`.Upscale.cs`, `.ImageUpscale.cs`), and `HostSpeechService` (`src/StudioPortal.Core/Generation/*.cs`); do not add new Host client wrappers.**
- **Reuse `TimelineEditor`, `TimelineStore`, `EditList`, `LocalFilmRenderer`, `FfmpegFilmArgs`, `FilmMaker`, `JoinPlanBuilder`, and `AudioPlan` (`src/StudioPortal.Core/Director/Timeline/*.cs`, `Assembly/*.cs`); do not add a new timeline or film renderer.**
- **Reuse `HostTranscriptionService`, `SubtitleTimelineEditor`, `SubtitleExporter`, `SubtitleParser`, `SubtitleAssGenerator`, and `SubtitleTranslationService` (`src/StudioPortal.Core/Subtitles/*.cs`); do not add a new subtitle pipeline.**

### 2.2 New additions required in `StudioPortal`
1. **Transcript Editor view model & UI:** Modelled on Audapolis/autocut concepts only (zero code copied from AGPL Audapolis). Supports word-level transcript editing, marking overdub spans, LLM edit instructions ("remove ums", "calmer"), approving overdubs, and playing before/after audio/video previews via `HostMediaService`.
2. **Lip-sync & video-queue UI:** Span-level "Re-lip-sync edited spans" action, talking-head generation mode, and draft (Wan 2.2 5B) vs overnight final (14B) queue controls backed by `HostGenerationService`.
3. **Director wired to remote ComfyUI:** Wire `DirectorRunner` capability checks (`video_containers`, `video_joins`, `generation.image_to_video`), pre-shoot dry-run estimates (`?dry_run=true`), `trim_start_seconds`, and `/host/uploads` integration.
4. **Explicit state models:** Every new panel/page has one explicit, unit-tested state model in `StudioPortal.Core` with distinct honest status lines, one primary action, and disabled-reason tooltips.

---

## 3. Browser views for other Portal apps

All four apps below can surface read/write views inside the `LanServer` browser interface by calling their existing Core/Host contracts:

| App | Existing classes to reuse | What the browser view shows |
|---|---|---|
| **AI Portal** (`AIPortal`) | `ChatEngine`, `ChatRunner`, `HostChatBackend`, `ChatDatabase`, `AttachedFilesContext`, `PromptBuilder`, `ImageGenService` | Conversation list (folders, tags, stars, search), streaming chat thread with markdown/code/citations, grounded document Q&A, and optional Writing/Translate/Compare/Code/Memory tabs. |
| **Voice Portal** (`VoicePortal`) | `DictationHost`, `FileQueue`, `LibraryView`, `LibraryRecentDictationStore`, `PlaybackService`, `LocalApiHost` | Audio-file transcription queue, searchable transcript library with audio playback & export, and TTS voices. |
| **Meeting Portal** (`MeetingPortal`) | `Meeting`, `MeetingSummary`, `LibraryContracts`, `SummaryExportContracts`, `PreMeetingBrief` | Recording status/controls, searchable meeting library, meeting detail with editable transcript, summary, action items, export, and cross-meeting insights. |
| **Music Portal** (`MusicPortal`) | `HostMusicEngine`, `IMusicEngine`, `Splitter`, `LibraryStore`, `LibrarySearch`, `AudioExporter`, `JobRunner` | Prompt-to-track generation & live progress, track extend & loops, stem separation, and generated takes library with playback & export. |

---

## 4. Packaging, capabilities & firewall

- **MSIX capability (`PortalAIHost/src/PortalAIHost.App/Package.appxmanifest`):** Currently declares only `<rescap:Capability Name="runFullTrust" />`. Add `<Capability Name="privateNetworkClientServer" />` so the Store build can legally bind and connect on the home LAN.
- **Firewall rules:** Reuse `WindowsLanNetworkProbe.cs`, `LanServer.cs`, `RemoteAccess.cs`, and `HealthChecker.cs` to detect private-network profile and Windows Defender Firewall blocks and surface one-click remediation guidance (private LAN profile only; never public profile or UPnP).
- **Store vs Personal extras:**
  - **Store build:** Permissive code + permissive weights only, LGPL FFmpeg, external HTTP-only ComfyUI, `privateNetworkClientServer` capability, complete `THIRD-PARTY-NOTICES.md` (including SwarmUI MIT notice).
  - **Personal build:** Adds optional GPL/AGPL engines and non-commercial model weights (F5-TTS, IndexTTS2, Seed-VC, Demucs) for own use only.
