# Spec gaps and shipped inventory

Date 2026-12-22. Refreshed against `origin/main` `45f0be63` (from v1.0.3 `b1a7ff9` and v1.0.11 `3be595f`; manifest version `1.0.13.0` in `src/PortalAIHost.App/Package.appxmanifest`, `1.0.14` release notes drafted at `83da4fc3`).
Checked in the repository: `src/`, `tests/`, `scripts/`, `catalogue/`, `deploy/`, and `git log b1a7ff9..45f0be63` were inspected; nothing was built or run on a real PC during this refresh.

Status words:
- `built` — implemented and wired in `src/` (with unit/integration tests where noted). Items that still need a real PC or Store package check are marked `unverified on hardware`.
- `partly` — core service, adapter, state model, or partial wiring exists in `src/`, with remaining gaps explicitly noted.
- `missing` — specification, design note, or draft exists, with no implementation in `src/` yet.
- `held` — waits on an owner decision, legal/licence clearance, or real-hardware verification (`docs/OWNER-DECISIONS.md`).

The owner's open list is `docs/OWNER-DECISIONS.md`; Section 7 summarises open owner holds.

---

## 1. Music and stems

Design: `docs/design/music-stems.md`. Personal build uses an owner-installed Python add-on (`PORTAL_MUSIC_ADDON`); Store builds wait on licence clearance.

| Row | Status | Evidence | Next / who decides |
|---|---|---|---|
| 1a Routes `/host/music/jobs`, `/estimate`, `/models`, `/host/stems/jobs`; job service, validation, audio uploads | `built` | `src/Portal.AiHost.Contracts/Constants.cs`, `src/Portal.AiHost.Contracts/MusicDtos.cs`, `src/Portal.AiHost.Core/Music/MusicService.cs`, `MusicService.Run.cs`; commits `f872a04e`, `040ebe3f`, `ef64622f`, `0f8696b2` | - |
| 1b Store gate and `engine/music.lock.json` | `built` | `engine/music.lock.json`, `MusicLicenceGateTests`; commit `f96a50ab` (keeps ACE-Step `non_commercial`, `licence_review: pending`, `PLACEHOLDER` hashes on purpose) | Fill hashes only after 1e |
| 1c Personal add-on worker: ACE-Step generate/extend/loop, Demucs 4 and 6 stems, process adapter, install reader | `built` (personal only; unverified on hardware) | `src/Portal.AiHost.Core/Music/AddonMusicWorker.cs`, `MusicAddonInstall.cs`, `src/PortalAIHost.Service/Program.cs` 119 & 284 (`CreateMusicWorker()`); commits `5c51ed75`, `60464817`, `5eee02be`. Packaged Store builds pass `null` | Owner hardware run against real ACE-Step / Demucs weights |
| 1d Audio pipeline (FLAC/MP3 via ffmpeg, waveform peaks, `audio_too_long`, learned estimates, memory fit, clear action, retention) | `partly` | `MusicAudio.cs`, `MusicService.cs` 232 & 598, `MusicRateStore.cs`, `MusicOutputFolder.cs`, `SettingsViewModel.Music.cs` 102; commits `2ce59a5f` (flac/mp3, peaks, `CapabilitiesRevision`), `47da67c1` (`FitsMemory`, `InsufficientMemory`, `app_paused`), `28cd3c40` (manual Clear music results) | Automatic 7-day retention cleanup is `held` on OWNER-DECISIONS #6 |
| 1e Store phase: native port of a cleared model, signed pack, soak | `held` | `docs/OWNER-DECISIONS.md` #4; ACE-Step weight licence and training-data terms unresolved; Demucs weights (MUSDB18-HQ, non-commercial) are never Store | Owner licence clearance |

---

## 2. Upscaling packaging

| Row | Status | Evidence | Next / who decides |
|---|---|---|---|
| 2a Image and video upscale helper, routes, job runner, and client methods | `built` | `src/Portal.AiHost.UpscaleHelper/`, `src/Portal.AiHost.Core/Generation/GenerationService.Upscale.cs`, `GenerationService.UpscaleVideo.cs`, `src/PortalAIHost.Service/Program.cs` 113, `VideoUpscaleRunner.cs`, `src/Portal.AiHost.Client/AiHostClient.Upscale.cs`; commits `db034fbe`, `9ef75bd5`, `26834821` | Host window has no upscale screen (UI is in AI Portal) |
| 2b Auto-call `build-upscale.ps1` and `build-vision.ps1` from `build-msix.ps1` | `built` | `scripts/build-msix.ps1` 301–341 builds either x64 helper when missing and checks after building; commits `3e49558c`, `05386575`, `ec70b098` | Verify `engine\upscale\portal-upscale.exe` inside a built Store MSIX |
| 2c Signed `catalogue/catalogue-upscale.json` | `built` | `catalogue/catalogue-upscale.json` & `.sig` (4 Real-ESRGAN ONNX entries, real hashes); commit `81038cc1` | - |
| 2d Real model run through helper and signed list | `held` | Tests use fakes; needs a real package run on hardware | Owner: download an upscale model and run an image + video job |
| 2e Best tier add-on (`addons/best-upscale`) | `held` | `src/Portal.AiHost.Engine/Upscale/BestTierUpscaleEngine.cs`; personal only | Owner: 12 GB+ NVIDIA PC test (`OWNER-DECISIONS.md` #3) |

---

## 3. Caption and OCR models

| Row | Status | Evidence | Next / who decides |
|---|---|---|---|
| 3a `POST /host/vision/caption` and `POST /host/vision/ocr` | `partly` | Routes & DTOs in `Contracts/VisionDtos.cs`, `Core/Vision/VisionService.cs`, `VisionWorkers.cs`, `VisionAddon.cs`, wired in `Program.cs` 76, 116–117; commits `351156b0`, `e24f6143`. Personal build wires `VisionAddon` (transformers captions, RapidOCR); Store builds fall back to `UnavailableCaptionWorker`/`UnavailableOcrWorker` (`model_not_installed`) | Store workers wait on 3b |
| 3b Licence-clean caption and OCR model and helper (Store) | `held` | `docs/OWNER-DECISIONS.md` #11; Qwen2.5-VL-3B is research-licensed and disallowed; Qwen3-VL 4B/8B chat vision is in `catalogue-gen.json` (`73145802`), but Store `VisionHelper` caption/OCR models need an owner licence call | Owner picks licence-clean caption + OCR models, then extend helper & Store gate |
| 3c Personal build: `caption` and `ocr` tasks from `PORTAL_CUSTOM_MODELS` | `built` (personal only; unverified on real weights) | `src/Portal.AiHost.Engine/Vision/VisionModelRegistry.cs`, `src/Portal.AiHost.Core/Vision/VisionAddon.cs`; commits `2bbe9770`, `e24f6143` | Test against owner local custom models |

---

## 4. Video on a normal PC

| Row | Status | Evidence | Next / who decides |
|---|---|---|---|
| 4a Image-to-video, first and last frame, extend, join, reference pictures | `built` | `src/Portal.AiHost.Contracts/Constants.cs`, `GenerationService.Director.cs`, `docs/api-v1.md`; commits `9ec1baa6`, `bdaa4a22` | - |
| 4b Wan 2.2 5B (Q4, Q8) | `built` | `catalogue/catalogue-gen.json` (`wan2.2-ti2v-5b-q4`, `wan2.2-ti2v-5b-q8`); commits `42353131`, `2db761c7` | - |
| 4c Wan 2.2 14B | `partly` | Drafted with placeholders in `docs/catalogue-gen-wan22.proposed.json` (`wan2.2-a14b-q4`, `wan2.2-a14b-q8`); commit `aa43b586` (moved out of signed `catalogue-gen.json`, which still carries `wan2.1-flf2v-14b-q4`) | Pin real hashes, run 4d measurements, and owner-sign `catalogue-gen.json` |
| 4d Offload, fit endpoint, and estimates from measured runs | `partly` | `GET /host/video/fit` & `src/Portal.AiHost.Core/Generation/VideoFit.cs`; commits `3d5a9974`, `735d00e5`, `22e3d1b5`, `d4202dc0` (AMD flash-attention off; measured Wan 2.1 1.3B RX 6600 run) | Measure Wan 2.2 5B and remaining catalogue models on owner hardware |

---

## 5. On-screen, accessibility, density, and UI verification

Built and unit-tested in code (`PortalAIHost.App.Tests`, `src/PortalAIHost.App/tools/`), including Settings home/cards/Fine-tune/Restore (`61b1bb42`), 4-level button & toolbar density (`35791ff1`), non-modal dialogs (`617c17b6`), keyboard list-wrap (`e3749f3f`), RTL/narrow/a11y audit (`106b617a`, `aea40eef`, `cf5d385a`), design-checklist pass (`9b5b378c`), navigation/palette structure test (`fabf4b8a`), and pseudo-loc/untranslated checks (`628df843`).

| Check | Status | Evidence | Next / who decides |
|---|---|---|---|
| Light, dark, and high contrast across Home, Settings cards, Works with, Apps, HomeLab | `held` | Theme/brush fixes in `9b5b378c`, `106b617a`; not visually checked on a real screen | Visual pass on real PC |
| 100%, 150%, and 200% DPI scale, and 200% text size | `held` | Wrapping & adaptive layouts in `eeb0fd76`, `106b617a`; unverified on real display | Visual pass on real PC |
| Narrow window wrapping and reachable Back/breadcrumb | `held` | `106b617a`, `9b5b378c`; unverified on real display | Visual pass on real PC |
| Right-to-left (`ar-SA`) and long strings (`de-DE`) across all 20 locales | `held` | RTL layout `65c8ca9e`, pseudo-loc/resource tests `628df843`, guide/UI translations `d9e806d1`, `fc300212` | Native & on-screen review |
| Keyboard-only, Narrator, and Reduced Motion | `held` | `ListWrapNavigation` (`e3749f3f`), `aea40eef`, `cf5d385a`, `fabf4b8a`; needs live Narrator/UIA pass | Narrator & keyboard pass on real PC |
| UIA smoke scripts | `partly` | `src/PortalAIHost.App/tools/` has `ui-check.ps1`, `ui-lora-check.ps1` (`f4d0e61d`), `ui-downloads-check.ps1`, `ui-models-in-place-check.ps1`, `ui-split-gguf-check.ps1`, `app-discovery-uia-check.ps1`; `scripts/check-settings-uia.ps1` does not exist | Add `scripts/check-settings-uia.ps1` if a dedicated Settings UIA sweep is still wanted |

---

## 6. Smaller items (carried from v1.0.3–v1.0.11)

| Row | Status | Evidence / next |
|---|---|---|
| Benchmark and learned upscale rates | `built` (unverified on hardware) | `scripts/measure-upscale.ps1` (`add622c2`, `6b7fcf8c`) + `UpscaleRateStore.cs` (`faefad4d`) persist learned rates per tier and device; still needs a real model timing run on hardware |
| `lang-runtime` branch merge | `built` | Merged in `31557e5b` / `9d90b0a`; `Controls/LanguagePicker` is in main |
| Music extras: Clear music results, `CapabilitiesRevision` bump, `app_paused`, real `FitsMemory` / `InsufficientMemory` | `partly` | Clear action (`28cd3c40`), `CapabilitiesRevision` bump (`2ce59a5f`), `app_paused` & real `FitsMemory` (`47da67c1`) are `built`; automatic 7-day retention action stays `held` (`OWNER-DECISIONS.md` #6) |
| Detect-only face route | `missing` | Only `/host/faces/analyse` and `/host/faces/embed` exist (`Constants.cs` 464–467); add only if measurement shows analyse is slow |
| Personal-build ArcFace / InsightFace loaders from `PORTAL_CUSTOM_MODELS` | `built` (unverified on real model) | `VisionModelRegistry.cs` 25, 113 supports `"arcface"` and `"insightface"` loader hints (`2bbe9770`) |
| Photo OCR on the Host | `partly` | `built` for Personal builds via `VisionAddon` + RapidOCR (`e24f6143`); Store builds stay `held` (`OWNER-DECISIONS.md` #11) |
| Media-library endpoints: caption, OCR, tag | `partly` | Caption and OCR routes are `partly` (3a); `/host/vision/tag` is `missing` (0 hits in `src/`) |
| AI Portal told the embed endpoint exists | `held` | Cross-repo check with AI Portal session |
| Trim DirectML debug files in `engine\vision` | `built` (unverified on package) | `scripts/build-vision.ps1` 39–41 sets `DebugType=none` and deletes `*.pdb` on Release; `build-msix.ps1` 253 & 410 enforces 0 `.pdb` files |
| "Another app is using the GPU" note on Performance page | `built` | `src/PortalAIHost.App/ViewModels/SettingsViewModel.Performance.cs` 179 + calm note UI (`19335426`, `e77f8ec8`) |
| Works with: custom profiles | `built` | `src/Portal.AiHost.Core/Backends/CustomBackendProfiles.cs` loads `works-with/*.json` (`2d98351f`) |
| Works with: client mode routes to external models | `built` | Per-device `UseExternalModels` grant in `DeviceStore`, `LanServer`, `DevicesSettings.xaml`, and `PerAppComputeOverridePolicy` (`aa78125b`, `c9eed37b`, `0caed918`, `da0231b1`, `1f67e675`) |
| Works with: demo profile list in `FakeHostControl` | `partly` | `FakeHostControl.cs` 2527–2533 seeds 4 profiles (`ollama`, `lmstudio`, `jan`, `openai`) rather than all 11 built-in profiles |
| Works with: merge Test and Refresh buttons | `built` | Merged to a single Refresh models action in `WorksWithSettings.xaml` 148 and `WorksWithViewModel.cs` 311 (`94bacf8f`) |
| `llama.cpp` probing 8080 and 9931 | `built` | `src/Portal.AiHost.Core/Backends/BackendProfile.cs` |
| Settings entries in the command palette | `built` | `CommandPaletteViewModel.cs` 269–274 adds every `SettingsSections.Pages` topic (`3b7e9c9e`) |
| Real-install test of every app named in Store text | `held` | `docs/OWNER-DECISIONS.md` #7; Store text stays generic until apps pass real-install tests |

---

## 7. Owner actions (mirrors `docs/OWNER-DECISIONS.md` + open spec holds)

| Action | Status | Blocks |
|---|---|---|
| Native review of machine translations (1.0.8–1.0.14 UI strings, Store text, 19 guides) | `held` | Nothing (ships as-is; top languages checked first) |
| Turn on "Relay access key" in Host Settings (`OWNER-DECISIONS` #2) | `held` | Away-from-home relay use |
| Hardware tests: NVIDIA PC (CUDA flavour), 12 GB+ NVIDIA Best-tier, and remaining video fit measurements (`OWNER-DECISIONS` #3) | `held` | "Tested on real hardware" claim and Best-tier / Wan 2.2 5B measured timings |
| ACE-Step weight licence & training-data clearance (`OWNER-DECISIONS` #4) | `held` | Store music and stems (1e) |
| SFace / MS-Celeb-1M clearance (`OWNER-DECISIONS` #12) | `held` | Face recognition in Store builds (stays personal-only) |
| Music tag & EU AI Act marking check; 7-day music retention confirmation (`OWNER-DECISIONS` #5, #6) | `held` | Store music phase and automatic music cleanup (1d) |
| Caption & OCR model licence call (`OWNER-DECISIONS` #11) | `held` | Store caption and OCR (3b) |
| Real-install test of external apps named in Store text (`OWNER-DECISIONS` #7) | `held` | Naming Ollama, LM Studio, Jan in Store listings |
| Works with & Settings Restore defaults sign-off (`OWNER-DECISIONS` #9, #10) | `held` | Confirming built defaults |
| GFPGAN clean-room ONNX / StyleGAN2 legal clearance (`PhotoRestorePortal` v1) | `held` | Store `gfpgan-v1.4` (`commercial_ok: false` until cleared) |
| Cloud/GPU rental additional providers & terms (`docs/specs/gpu-rental-*`) | `held` | Expanding beyond BYOK RunPod/Replicate |
| HomeLab Phase 2 scope (telemetry/thermals + Wake-on-LAN) & Smart Home (`docs/specs/home.md`) | `held` | Phase 2 HomeLab extensions; spinning out Home app |

---

## 8. HomeLab tab

Design (Phase 1 status board): `docs/design/homelab-tab.md`. Extended telemetry/WoL spec: originally drafted in Section 8 of this file.

| Area | Status | Evidence | Next / gap |
|---|---|---|---|
| 8.0 Phase 1 HomeLab status board (`homelab.get`, `homelab.save`, `homelab.probe_now`, HTTP/TCP/ping probes, monitor, secret-free store, `HomeLabPage`, 20 locales) | `built` | `src/Portal.AiHost.Contracts/HomeLabMessages.cs`, `ControlMessages.cs` 338–345, `src/Portal.AiHost.Core/HomeLab/*`, `HostShell.cs` 779–784, `src/PortalAIHost.App/Pages/HomeLabPage.xaml`, `HomeLabViewModel.cs`, `HomeLabStateModel.cs`; commits `16954554`, `0c64888f`, `1a739047`, `a8644fd8`, `0867e83f` | - |
| 8.1–8.2 This PC extended telemetry (whole-system CPU %, GPU/CPU temperatures, unified VGM + shared memory split card, ease-off banner) | `partly` | Unified memory & `GpuPressure` (`dee41027`, `5022645d`, `19335426`) and `HomeLab` service probes exist; whole-system CPU %, thermals (`nvmlDeviceGetTemperature`), and the HomeLab "This PC" hardware card are `missing` | `held` on owner Phase 2 scope decision |
| 8.3 Disks & storage breakdown (`homelab.storage_scan`, per-kind store breakdown, external folders) | `missing` | `IModelStore` / `WindowsHardwareProbe.ReadDrives()` exist; `homelab.storage_scan` and HomeLab storage UI are not built | `held` on owner Phase 2 decision |
| 8.4 Engine routing map card (chat, embeddings, image, video, speech targets + fallbacks) | `missing` | Underlying hubs exist (`RemoteHostLink`, `ExternalBackendHub`, `ComfyUiBackend`, `A1111Backend`); unified HomeLab routing map card is not built | `held` on owner Phase 2 decision |
| 8.5 Wake-on-LAN (`homelab.wol_set_mac`, `homelab.wol_wake`, `homelab.wol_cancel`, `event.homelab_wake`, UDP port 9 packet) | `missing` | Zero `wol` or `homelab.wol_*` symbols in `src/` | `held` on owner Phase 2 decision |
| 8.6 Optional `thermals` and `storage` blocks on `GET /host/status` | `missing` | Not in `StatusDtos` / `AiHostRuntime` | Additive after 8.2–8.3 |

---

## 9. Prioritized item: `fleet/host-restore-models` (`PhotoRestorePortal`)

| Row | Status | Evidence | Next / gap |
|---|---|---|---|
| 9.1 Restoration models (`ddcolor-v1`, `gfpgan-v1.4`, `LaMa`) and `docs/catalogue-restore.proposed.json` | `missing` | Neither `docs/catalogue-restore.proposed.json` nor `catalogue/catalogue-restore.json` exists in repo; Store `gfpgan-v1.4` clearance is `held` | Author `docs/catalogue-restore.proposed.json`, build/wire `portal-restore` worker, owner-sign Store entries |
| 9.2 Host `init_upload`, `mask_image`, and `inpaint_mode` (`POST /host/image/jobs`) | `partly` | `init_upload`, `mask_image`, and `inpaint_mode: "original"` are `built` with capability flags `init_upload` and `inpaint` (`src/Portal.AiHost.Core/Generation/GenerationService.cs`, `10fe0e26`); `inpaint_mode: "fill"` is refused (`400 unsupported_parameter`) and `generation.inpaint_fill` stays `false` (`d6dee80e`) | Engine-side masked fill support (`inpaint_fill`) |

---

## 10. Shipped and expanded areas since `b1a7ff9` (v1.0.3 → `45f0be63`)

### 10.1 Cloud video rendering & GPU rental

| Feature | Status | Evidence (commits & `src/`) | Gap / notes |
|---|---|---|---|
| Cloud render core, RunPod Serverless provider, routing policy, crash-safe spend ledger, monthly/daily caps | `built` (personal build only; unverified against live RunPod) | `src/Portal.AiHost.Core/Cloud/{CloudRenderService.cs,CloudStores.cs,RunPodServerlessProvider.cs,FakeCloudProvider.cs}`, `src/Portal.AiHost.Core/Routing/{CloudRoutingService.cs,CloudSpendStore.cs,CloudRoutePlanner.cs}`, `HostShell.cs` 563–595; commits `ec42940e`, `2a0968e5`, `39436f7a`, `ae0c4377`, `4f0bdc6b`, `3ed30b52`, `fc8703d0`, `11e77932` | Live RunPod key/run requires owner account |
| Cloud price confirmation modal, Settings cloud card, 20 locales | `built` | `src/PortalAIHost.App/ViewModels/{CloudConfirmCoordinator.cs,CloudRenderCardViewModel.cs,CloudSettingsCardModel.cs}`, `WorksWithSettings.xaml`; commits `674528cf`, `c4a49609`, `be0e1f91`, `83da4fc3`, `c0a52874` | - |
| Cloud download redirect-hop guard | `built` | `src/Portal.AiHost.Core/Cloud/CloudGuard.cs`; commit `45f0be63` | - |
| Replicate cloud render provider | `partly` | `src/Portal.AiHost.Core/Cloud/ReplicateProvider.cs` and `tests/Portal.AiHost.Core.Tests/Cloud/ReplicateProviderTests.cs`; commits `780fdedf`, `affc7dbc`. `CloudRenderService.ActiveProvider()` (`CloudRenderService.cs` 143–158) still constructs only `FakeCloudProvider` or `RunPodServerlessProvider` | Wire provider selection (`replicate` vs `runpod`) in `CloudRenderService`, `CloudSettings`, and UI |
| Additional GPU rental providers & specs (`Vast.ai`, `fal.ai`, `Veo`, etc.) | `missing` / `held` | Specs in `docs/gpu-rental-spec.md`, `docs/specs/gpu-rental-{providers-build,provider-terms,services}.md`; commits `bdfa862f`, `0da1cfd7`, `160feb62`, `c71621a5` | `held` on owner provider terms & priorities |

### 10.2 UI Density, Shell, Settings & Localization

| Feature | Status | Evidence (commits & `src/`) | Gap / notes |
|---|---|---|---|
| 4-level button & toolbar density (Dense / Compact default / Comfortable / Spacious) | `built` | `src/PortalAIHost.App/App.xaml` 35–60, `Controls/DensityMenu.cs`, `MainWindow.xaml.cs` 54; commit `35791ff1` | - |
| Settings redesign (Steps 1–3: 6 topic pages + Tool access, live home cards, search, Fine-tune, Restore defaults) | `built` | `src/PortalAIHost.App/Pages/Settings/*`, `SettingsHome.xaml`, `ToolAccessSettings.xaml`; commits `32fe7dc3`, `5aea574d`, `61b1bb42` | Step 4 minor follow-ups (`docs/design/settings-redesign.md` §7: full-snapshot restore & Fine-tune state memory) remain `missing` |
| 20-language UI strings, RTL Arabic layout, 20 User Guides & Store listings, pseudo-loc checks | `built` | `src/PortalAIHost.App/Strings/*` (20 locales), `docs/USER-GUIDE*.md`, `docs/store/`; commits `31557e5b`, `b2a3bb96`, `fc300212`, `628df843` | Native human review `held` (`OWNER-DECISIONS.md` #1) |
| Explicit UI state models across pages & cards | `built` | `HomeStateModel`, `AppsStateModel`, `DevicesStateModel`, `HomeLabStateModel`, `WorksWithStateModel`, `SettingsPage`/`SettingsHome`/`About`/`WhatsNew`/`FirstRun`/`Health`/`Live`/`Shell`/`TrayPopup`/`ComfyUi`/`A1111` state models; commits `94bacf8f`..`278bc1cf` | - |
| Tray load/unload, close-to-tray, Stop host, single-instance relaunch, flyout dismiss, taskbar icon | `built` | `0da77a48`, `16c1bac2`, `1795c0a1`, `6082f7e7` | - |
| Non-modal dialog conversions & keyboard list-wrap | `built` | `ListWrapPolicy.cs`, `ListWrapNavigation`, `617c17b6`, `e3749f3f` | - |
| Portal Suite App Discovery (`SuiteAppsPage`) | `built` | `src/Portal.AppDirectory/`, `src/PortalAIHost.App/Pages/SuiteAppsPage.xaml`; commit `1f3091c8` | - |
| Personal build flag & About/tray build stamp | `built` | `BuildFlavour` (`PersonalBuild` MSBuild flag); commits `889ad300`, `4242c403`, `d50ce642` | - |

### 10.3 Remote, Peer Host, Client Mode & Device Consent

| Feature | Status | Evidence (commits & `src/`) | Gap / notes |
|---|---|---|---|
| LAN pairing, TLS pinning, and relay host side | `built` | `src/Portal.AiHost.Core/Remote/*`, `src/Portal.AiHost.Server/{LanServer.cs,RelayBridge.cs,RemoteAccess.cs}` | Owner turns on Relay access key (`OWNER-DECISIONS.md` #2) |
| `serves_from` & `X-Portal-Local-Only` refusal (`409 remote_route_refused`) | `built` | `ServesFromInfo.cs`, `FallbackRouter.cs`; commits `edbec809`, `4c448519`, `e6bcb357` | - |
| Remote LAN backends (30s health checks, offline state, local fallback) | `built` | `src/Portal.AiHost.Core/Backends/ExternalBackendHub.cs`, `LoopbackGuard.cs`; commit `a147be34` | - |
| Peer Host backend routing over paired LAN E2E channel | `built` | `src/Portal.AiHost.Core/Remote/Peers/{PeerHostHub.cs,PeerHostRouter.cs,PeerHostStore.cs}`, `AiHostRuntime.Backend.cs` 46–61, `WorksWithSettings.xaml` 308; commit `7622e744` | Spec `docs/specs/host-to-host-pairing.md` (`8a96f288`) covers fuller host-to-host forwarding |
| Per-device `UseExternalModels` grant & UI toggle | `built` | `DeviceStore.cs`, `LanServer.cs`, `DevicesSettings.xaml` 100; commits `aa78125b`, `c9eed37b`, `0caed918`, `da0231b1` | - |
| Per-capability device consent, `GET /host/inbox`, speech inbox & device toggles | `built` | `DeviceGate.cs`, `GenerationService.Inbox.cs`, `DevicesPage.xaml`; commits `8dee1bd3`, `24fb5635`, `5e69c6d4`, `02f2a8b3` | Per-capability rate/count limits and push notification for "needs you" items remain `missing` |
| Client-mode edit race fix & per-app compute override (`PerAppComputeOverridePolicy`) | `built` | `ba0249ff`, `4f31ab28`, `1f67e675`, `6c836fa9` | - |

### 10.4 LLM Router Manager, External Backends & MCP

| Feature | Status | Evidence (commits & `src/`) | Gap / notes |
|---|---|---|---|
| LLM Router Manager (`RouterManagerCore`: fail-safe 5s classifier, lease/memory policy, rules injector) | `partly` | `src/Portal.AiHost.Server/Routing/RouterManagerCore.cs` + `tests/Portal.AiHost.Server.Tests/RouterManagerCoreTests.cs` (`73ab84b6`, `d726d69a`, `779524b0`, `b6cab534`) | Not yet wired into `AiHostRuntime`, `ApiPipeline`, `ControlHandler`, or UI |
| MCP server over stdio (`portal-ai-host-mcp`: `list_models`, `chat`, `embed`) | `built` | `src/PortalAIHost.Mcp/`, `scripts/build-portable.ps1` (`26d6e03a`, `50d24386`, `dd66786e`) | Personal build Settings card; Store builds keep MCP card hidden |
| Works with built-in profiles (11 incl. Open WebUI, TabbyAPI), custom profiles, tool-call relay caps, metadata guard | `built` | `src/Portal.AiHost.Core/Backends/{BackendProfile.cs,CustomBackendProfiles.cs,LoopbackGuard.cs}`; commits `9d0a9e58`, `a2fbbec1`, `edc36cab`, `0c745494`, `7d2489f7`, `2d98351f`, `6c7470c0`, `083ffd22` | Works with option B docs panel (Host as OpenAI-compatible provider) remains `missing` (`FEATURE-BACKLOG` EN-22) |
| ComfyUI generation backend, workflow import, WS progress, Settings card, MCP chat adapter | `partly` | `src/Portal.AiHost.Core/Backends/ComfyUi/{ComfyUiBackend.cs,ComfyUiWebSocketProgress.cs,ComfyUiMcpAdapter.cs}`, `WorksWithSettings.xaml` 421; commits `3c352ad4`, `5fdd61d1`, `84a30aa8` | `ComfyUiBackend` wired in `HostShell` & `ControlHandler`; `ComfyUiMcpAdapter` (`d58b3a97`) is standalone in Core (not wired into `PortalAIHost.Mcp`) |
| Automatic1111 / Forge backend & Settings card | `built` | `src/Portal.AiHost.Core/Backends/A1111/*`, `WorksWithSettings.xaml` 488, `ControlHandler.cs` 309–319; commits `62a6794c`, `a7467de2` | - |
| SwarmUI backend & OpenCode job hand-off | `partly` | `src/Portal.AiHost.Core/Backends/SwarmUi/*`, `src/Portal.AiHost.Core/Backends/OpenCode/*` (`3b7d96a3`, `a71bbc66`) | Core classes & state models only; not wired in `HostShell`, `ControlHandler`, or `PortalAIHost.App` |
| Tool tokens & Tool access page | `built` | `4b3ad209`, `5aea574d` | - |

### 10.5 GPU Detection, UMA Tuning, Residency Pool, Model Negotiation & Prompt Cache

| Feature | Status | Evidence (commits & `src/`) | Gap / notes |
|---|---|---|---|
| `Portal.LocalRunner` shared GPU/runner/sizing library & `Pack-LocalRunner.ps1` | `built` | `src/Portal.LocalRunner/`, `scripts/Pack-LocalRunner.ps1`; commits `f7ed592a`, `2e82e366`, `d1e09aa0` | - |
| Per-heap Vulkan/DXGI budget, Strix Halo UMA placement, 1.89x UMA spill, JobObject/OOM fixes, CUDA 12 with Vulkan retry | `built` | `src/Portal.AiHost.Platform.Windows/`, `LlamaServerAdapter.cs`; commits `c99ee59b`, `dee41027`, `d16f135a`, `5022645d`, `b1ebbaa7`, `40ce1c57`, `03f57adb`, `33453295` | NVIDIA CUDA hardware run remains `held` (`OWNER-DECISIONS.md` #3) |
| Multi-model residency pool (`ModelResidencyPool`, `GET /host/models/loaded`, pin & thrash health) | `partly` | `src/Portal.AiHost.Core/Runtime/{ModelResidencyPool.cs,AiHostRuntime.Residency.cs}`; commits `e67ab18c`, `15fab677`, `7d723ba2` | Runtime pool & API wired; UI memory budget views (`host-multi-model.md` §6) remain `missing` |
| Capability-based model negotiation (`POST /host/negotiate`, consent tokens, leases, `Portal.AiHost.Client`) | `built` | `src/Portal.AiHost.Core/Negotiation/*`, `HostShell.cs` 734–736, `ShellNegotiationHost.cs`; commits `427112a1`, `de2a128e`, `a49ff6dd` | - |
| Prompt caching (`PromptCachePolicy`, `--slot-save-path`, capability-gated llama features) | `partly` | `LlamaServerAdapter.cs` 265, `Program.cs` 122 (`ResolveLlamaFeatures`), `HostShell.cs`; commits `ca034b92`, `6f536602`, `f7454976`, `452f63eb` | Remaining `docs/specs/prompt-cache.md` items (cache reuse metrics, speculative decode) are `missing` |

### 10.6 Scheduling, Overnight Queue, Job Durability, Events Feed & Dashboard Metrics

| Feature | Status | Evidence (commits & `src/`) | Gap / notes |
|---|---|---|---|
| Unattended batch scheduler, GPU busy / gaming pause hold, `GET /v1/events/feed` | `built` | `src/Portal.AiHost.Core/Services/UnattendedBatchScheduler.cs`, `Core/Generation/GamingPause.cs`, `Core/Runtime/GpuPressure.cs`, `ApiPipeline`; commits `d23b28e6`, `56cd8df6`, `8ff20369`, `4288b55f`, `91a4e09e` | - |
| Job durability across restart (`GenerationJobStore`, `interrupted_by_restart`) | `built` | `src/Portal.AiHost.Core/Generation/{GenerationJobStore.cs,GenerationService.Durability.cs}`, `HostShell.cs` 1896; commits `a7aca676`, `0812f674`, `837d46e4` | - |
| Overnight queue (`OvernightQueueService`, `OvernightQueueRunner`, `overnight.*` pipe messages, Settings schedule toggles) | `partly` | `src/Portal.AiHost.Core/Overnight/*`, `HostShell.cs` 1741–1768, `SpeedSettings.xaml` 420–430; commits `936988df`, `b7b909e3` | Dedicated Overnight page, morning-report toast, status push, and transcription kind (`host-overnight-queue.md` §§6–7) remain `missing` |
| Dashboard metrics store, collectors, and generation/speech/upscale hooks | `partly` | `src/Portal.AiHost.Core/Dashboard/*`, `HostShell.Dashboard.cs`, `ControlHandler.cs` 1224; commits `c0006dd1`, `f52c442d`, `0dbde73e`, `e77b538d` | Dashboard UI page (`docs/specs/host-dashboard.md` §7) remains `missing` |
| Video queue priority (draft/final), dry-run estimate, clip start trim | `built` | `src/Portal.AiHost.Core/Generation/VideoQueuePlan.cs`, `GenerationService.cs` 609–817; commits `d358b3c1`, `b44ff78e` | - |

### 10.7 Models, Vision, Speech, LoRA & Media Server / Linux Host

| Feature | Status | Evidence (commits & `src/`) | Gap / notes |
|---|---|---|---|
| Portable zip build (`build-portable.ps1` with `portable.marker` & MCP exe) | `built` | `scripts/build-portable.ps1`; commits `9e26d4bb`, `50d24386` | - |
| Vision embeddings (`SigLIP 2`, `/host/vision/embed`), face analysis (`/host/faces/analyse`, `/embed`), Qwen3-VL chat vision | `built` | `src/Portal.AiHost.VisionHelper/`, `Core/Vision/`, `catalogue/catalogue-gen.json`; commits `3cdf76ab`, `c8dda83d`, `73145802`, `2b835d10` | Faces stay out of Store packages (`OWNER-DECISIONS.md` #12) |
| Speech TTS (Pocket TTS / Kokoro) & Whisper STT (`POST /v1/audio/transcriptions`) + MP4 AAC (`aac_mf`) | `built` | `src/Portal.AiHost.VoiceServer/`, `Core/Voice/`, `scripts/fetch-voice.ps1`; commits `3b0438ce`, `96fcb174`, `2b7ca495`, `e47c42e3` | Windows N editions require Media Feature Pack (`audio_encoder_missing`) |
| LoRA adapter support, Lightning speed presets & Store licence allow-list / UK / adult gates | `built` | `src/Portal.AiHost.Core/Generation/LoraFolderScanner.cs`; commits `dd93e61f`, `a63141c4`, `f88d9165` | `docs/catalogue-gen-images.proposed.json` & `catalogue-gen-lora.proposed.json` await pin/signing |
| Local LoRA training (`LoraTrainingService`, `TrainingWorkspaceManager`, sidecar, 20-locale strings) | `partly` | `src/Portal.AiHost.Core/Training/*`, `Resources.resw` (`TrainLora_*`); commit `101bd2a6` | Core service & strings built; not wired into `HostShell`, `ControlHandler`, or a `PortalAIHost.App` Train LoRA page |
| In-place model discovery, Models > Downloads tab, split-GGUF grouping & verification | `built` | `src/PortalAIHost.App/Pages/ModelsPage.xaml`, `src/PortalAIHost.App/tools/ui-*-check.ps1`; commits `57bf4fda`, `00f6b99d`, `9abf7220`, `60c14ef6`, `513c946e`, `a10a542a` | - |
| Linux headless host (`Portal.AiHost.Platform.Linux`, `PortalAIHost.LinuxService`, `deploy/aimax` Quadlets & scripts) | `built` (unverified on real Linux `gfx1151` hardware) | `src/Portal.AiHost.Platform.Linux/`, `src/PortalAIHost.LinuxService/`, `deploy/aimax/`, `scripts/{fetch-engine-linux.sh,publish-linux.sh,check-linux-scripts.sh}`; commits `c0e9e770`, `be078639`, `a201cc6a`, `f81c9d21`, `55b0cb4d` | Needs real Strix Halo Linux verification |
| Media server pipelines (Overdub splice, Lip-sync workflows/remux, NAS path mapping, Media backend registry, Browser UI) | `partly` | `WebUiHandler` wired in `src/Portal.AiHost.Server/LanServer.cs` 105, 273 (`1a3c7160`, `08b59bb5`, `61be3913`). Standalone Core/Engine components + state models: `OverdubOrchestrator` (`9ec3104a`), `ComfyUiLipSyncWorkflows` / `LipSyncPresetStateModel` (`0425878e`, `e6224cb2`), `LipSyncSpanRemuxPlanner` (`163b7fdb`), `NasPathMapper` (`aa078446`), `MediaBackendRegistry` (`b9d7a987`, `e11dd15f`) | Overdub, lip-sync, NAS mapping, and media registry are not yet wired into `HostShell` / `ControlHandler` / UI (`docs/media-server-spec.md`, `media-server-windows.md`, `media-server-linux.md`) |

---

## 11. Unimplemented Spec-First Documents (`docs/specs/*`)

| Spec file | Status | Notes |
|---|---|---|
| `docs/specs/host-arena.md` | `missing` | Wave F side-by-side comparison, voting, Elo ledger (`0` hits in `src/`) |
| `docs/specs/host-household.md` | `missing` / `held` | Wave H household accounts, bedtime, kids-safe PIN mode (waits on legal/privacy wording) |
| `docs/specs/host-live-video.md` | `missing` | Wave I virtual camera (`MFCreateVirtualCamera`) and live effects |
| `docs/specs/host-local-rag.md` | `missing` | Wave A local folder RAG (`rag.db`, hybrid search; embeddings & rerank routes already exist) |
| `docs/specs/host-recipes.md` | `missing` | Wave G one-click Host recipes & `.autoportal` export |
| `docs/specs/host-voice-assistant.md` | `missing` | Wave E push-to-talk STT -> chat -> TTS orchestrator (individual routes exist) |
| `docs/specs/home.md` | `missing` / `held` | Smart home, security, deterrent & recording (recommended to spin out later) |
| `docs/specs/portal-photos-shared.md` | `missing` | Shared `Portal.Photos` / People store across Portal suite apps |
| `docs/specs/training.md` | `missing` | Unified per-project learning store & tiers (distinct from `Core/Training` LoRA service) |
| `docs/specs/image-models.md`, `ltx-video.md`, `more-image-video-models.md`, `sdcpp-evaluation.md`, `gpu-vendors.md` | `partly` / `missing` | Proposed catalogues drafted (`docs/catalogue-gen-*.proposed.json`, `b679f54f`); new image/LTX/NPU/ROCm runtime items await coordinator approval and owner catalogue signing |
