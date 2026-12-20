# Spec gaps: what is left, ranked

Date 2026-12-06. Against main `3be595f`, updated on branch `host/smaller-gaps-wave2` (from `f4a81d1`) (manifest version 1.0.11.0; 1.0.10 is the last submitted Store build).
Checked in the source: routes, services, tests, lock files, catalogues and build scripts were read; nothing was built or
run on a real PC. Anything that needs a real PC or a package build is marked UNVERIFIED with the check to do.

Status words: DONE (real backend, shipped or ready to ship), STUB (route exists, fake or no-model worker only),
BLOCKED (needs an owner decision or licence clearance), TODO (not started or not finished), UNVERIFIED (cannot be
shown from the repo). Rows that are DONE and shipped are not repeated; their names are at the bottom.
The owner's open list is `docs/OWNER-DECISIONS.md`; section 7 here mirrors it.

## 1. Music and stems, real engine

Design: `docs/design/music-stems.md` (phases in its section 11). Personal build first: ACE-Step Python add-on plus
Demucs from an owner-only folder. Store phase waits on the owner.

| Row | Status | Evidence | Next / who decides |
|---|---|---|---|
| 1a Routes `/host/music/jobs`, `/estimate`, `/models`, `/host/stems/jobs`; job service, validation, audio uploads, WAV only | STUB | `Contracts/Constants.cs` 399-402, `Core/Music/*`, `FakeMusicWorker`, `MusicJobTests`, `MusicCoreTests`; commits `f872a04`, `040ebe3`, `ef64622` | Real worker (1c) |
| 1b Store gate and `engine/music.lock.json` | DONE | `f96a50a`, `MusicLicenceGateTests`; lock keeps ACE-Step `non_commercial`, `licence_review: pending`, PLACEHOLDER hashes on purpose | Fill only after 1e |
| 1c Personal add-on worker: ACE-Step generate, extend, loop; Demucs 4 and 6 stems; adapter; install check; owner install script | TODO | `MusicAddon.Resolve` loader exists, but no add-on worker class exists and `HostShell.MusicWorker` is never set in `Program.cs`, so every build answers `no_model` | Build (phase 3, 4-5 days) |
| 1d Audio pipeline (flac, mp3, peaks, decoded-length limit `audio_too_long`), estimates from a real probe, retention action | TODO | WAV only today; `FitsThisPc` is a constant `true` (`MusicService.cs` 190, 764) | Phase 4, after 1c |
| 1e Store phase: native port of a cleared model, catalogue pack, soak | BLOCKED | Owner clears the ACE-Step weight licence and training-data terms (OWNER-DECISIONS 4) | Owner. Demucs weights are never Store (MUSDB18-HQ, non-commercial) |

## 2. Upscaling packaging

| Row | Status | Evidence | Next / who decides |
|---|---|---|---|
| 2a Helper, image and video upscale routes, jobs, client methods | DONE | Image route is wired to the helper (`Program.cs` 101, `UpscaleHelperRunner`); video via `VideoUpscaleRunner`; `UpscaleJobTests`, `VideoUpscaleJobTests`; `AiHostClient.Upscale.cs` has image and video methods | The Host window has no upscale screen; the UI is AI Portal's |
| 2b Auto-call `build-upscale.ps1` and `build-vision.ps1` from `build-msix.ps1` | DONE | `build-msix.ps1` builds either helper for x64 when it is missing, before the Store-helper check; `PackagingContractTests.StorePackageScript_BuildsTheUpscaleAndVisionHelpers_WhenTheyAreMissing` | Still UNVERIFIED: open a built package and look for `engine\upscale\portal-upscale.exe` |
| 2c Signed `catalogue-upscale.json` in the package | DONE | Real Real-ESRGAN ONNX pins, no PLACEHOLDER; `.sig` present (`ca1936c`); copied by `build-msix.ps1` 226 | - |
| 2d Real model run through helper and signed list | UNVERIFIED | Tests use fakes | On a PC: download an upscale model, run an image and a video job from the built package |
| 2e Best tier add-on (Python, `addons/best-upscale`) | UNVERIFIED | `BestTierHardware.cs`, `abff6b4`; personal only | Owner: 12 GB+ NVIDIA test (section 7) |

## 3. Caption and OCR models

| Row | Status | Evidence | Next / who decides |
|---|---|---|---|
| 3a `POST /host/vision/caption` and `/host/vision/ocr` | STUB | `351156b`, `f175699`, `00bfa19`; `Core/Vision/VisionWorkers.cs` defaults answer `model_not_installed`; tests use `FakeCaptionWorker`, `FakeOcrWorker` | Real worker (3b) |
| 3b Licence-clean model and helper (Store) | BLOCKED | Qwen2.5-VL-3B is research-licensed and not allowed. Candidates: the Apache-2.0 Qwen3-VL sizes, or a detector plus recogniser pair for OCR | Owner makes the licence call; then build the helper and extend the Store gate for caption and OCR weights |
| 3c Personal build: caption or OCR model from `PORTAL_CUSTOM_MODELS` | TODO | `VisionModelRegistry.cs` 320 accepts custom tasks `embed` and `face` only | Allow `caption` and `ocr` plus a worker that can run them |

## 4. Video on a normal PC

| Row | Status | Evidence | Next / who decides |
|---|---|---|---|
| 4a Image-to-video, first and last frame, extend, join, reference pictures | DONE | `Constants.cs` 360-366, `GenerationDirectorTests`, `GenerationJobTests`, `api-v1.md` | - |
| 4b Wan 2.2 5B (Q4, Q8) | DONE | `catalogue-gen.json`: `wan2.2-ti2v-5b-q4`, `-q8` | - |
| 4c Wan 2.2 14B | TODO | The only 14B entry is Wan 2.1 FLF2V Q4 | Add after 4d |
| 4d Offload and estimates from measured runs | PARTLY DONE | Wan 2.1 1.3B was run on an RX 6600 (8 GB, Vulkan): 832x480, 17 frames, 15 steps = 274 s, peak card memory 7.48 GiB; the number feeds `GET /host/video/fit` (`VideoFit.Measured`, `docs/api-v1.md`). The run also fixed: `.safetensors` downloads (`735d00e5`), the 8 GB minimum (`22e3d1b5`), flash attention off on AMD (`d4202dc0`). Other models (Wan 2.2 5B and the rest) have no measured run | Run the same clip for each other model once the owner approves each download; add its row to `VideoFit.Measured` |

## 5. On-screen checks for everything since 1.0.10

Built and unit-tested, never looked at on a real screen in this check. Built: Settings home with live cards, task chips
and search (`fab2a24`), card pages with Fine-tune and Restore defaults, Works with page (`61b1bb4`), per-app "use other
apps' models" switch on the Apps page. Not built: the music Settings action (see 6).

| Check | Status |
|---|---|
| Light, dark and high contrast on the home, every card page, Works with, Apps | UNVERIFIED |
| 100, 150 and 200 percent scale, and 200 percent text size | UNVERIFIED |
| Narrow window (cards and chips wrap, Back and breadcrumb reachable) | UNVERIFIED |
| Right-to-left (Arabic) | UNVERIFIED |
| German long strings (card sentences, Restore defaults, Works with rows) | UNVERIFIED |
| Keyboard only and Narrator (home cards, Fine-tune expander state, Restore, grant switch) | UNVERIFIED |
| Reduced motion | UNVERIFIED |
| `scripts/check-settings-uia.ps1` (UI Automation check planned in the settings design) | TODO: not written |

## 6. Smaller items

| Row | Status | Evidence / next |
|---|---|---|
| Benchmark and learned rates | PARTLY | `scripts/measure-upscale.ps1` exists (supports `-DryRun` / `-SelfTest` and synthetic PNG input, verified by `MeasureUpscaleScriptTests`; never run against a real model on hardware); learned-rate persistence not built — only `DefaultUpscaleRate` / `DefaultRate` exist (`HostShell.cs` 1514, `GenerationService.Upscale.cs` 19) |
| `lang-runtime` merge | DONE (branch obsolete) | The picker is in main (`9d90b0a`, `Controls/LanguagePicker`, Look page); the branch tip only carries older version bumps. Delete the branch when convenient |
| Music extras: "Clear music results" Settings action, `CapabilitiesRevision` bump for music, separate `app_paused` reporting, real music `insufficient_memory` and a real music `FitsThisPc` | TODO | `fits_this_pc` is DONE for model lists (`2e27399`) and the Music Settings card shows status (`e05857e`), but the music estimate still sets `FitsThisPc` to a constant `true` (`MusicService.cs` 190, 764); the clear action, revision bump and `app_paused` reporting are not in source |
| Detect-only face route | TODO | Only if a measurement shows analyse is too slow |
| Personal-build ArcFace / InsightFace loaders from `PORTAL_CUSTOM_MODELS` | PARTLY | Generic custom `face` and `embed` ONNX slot exists with tests (`ModelRegistryTests`); no ArcFace or InsightFace specific loader. UNVERIFIED with a real model |
| Photo OCR on the Host | TODO | Same as 3; AI Portal was told to plan for it later |
| Media-library endpoints caption, OCR, tag | STUB / TODO | Caption and OCR are stubs (3a); tag does not exist |
| AI Portal told the embed endpoint exists | UNVERIFIED | Ask the AI Portal session |
| Trim DirectML debug files in `engine\vision` | UNVERIFIED | `build-vision.ps1` publishes with `DebugType=none`; check the built `engineision` folder for leftover debug files |
| "Another app is using the GPU" note on the Performance page | PARTLY | The host now reports GPU pressure through the performance status (`1933542`, `GpuPressure.cs`, `GpuPressureTests`); the window still has no note for it (no such string in `Resources.resw`) |
| Works with: custom profiles | TODO | Built-in profiles only (Ollama, LM Studio, Jan, llama.cpp, KoboldCpp, GPT4All, text-generation-webui, LocalAI, vLLM, generic) |
| Works with: client mode does not route to external models | TODO | Design gap; local only |
| Works with: demo profile list in `FakeHostControl` shows wave 1 only | TODO | `FakeHostControl.cs` 1453 onward; UI demo only |
| Works with: Test and Refresh buttons make the same call | TODO | Both end in `RefreshBackendsAsync` (`WorksWithViewModel.cs` 272); merge or differentiate |
| llama.cpp probing 8080 and 9931 | DONE | `BackendProfile.cs` 104 |
| Settings entries in the command palette | BLOCKED | Owner question; the palette exists (`MainWindow`, `ShellShortcuts`) |
| Real-install test of every app named in Store text | UNVERIFIED | Needs real installs; Store text stays generic until then (section 7) |

## 7. Owner actions (mirrors OWNER-DECISIONS.md)

| Action | Blocks |
|---|---|
| Native review of machine translations: 1.0.8-1.0.11 What's new, Store text and the 19 guides (OWNER 1) | Nothing; ship as is, check top languages first |
| Turn on "Relay access key" in Host Settings (OWNER 2) | Away-from-home relay use |
| Hardware tests: NVIDIA PC (CUDA flavour) and Best-tier PC (12 GB+ NVIDIA) (OWNER 3) | "Tested on real hardware" claim |
| ACE-Step weight licence and training-data clearance (OWNER 4) | Store music and stems (1e) |
| SFace and MS-Celeb-1M question | Face recognition in the Store build (stays excluded) |
| Music tag default and EU AI Act marking check (OWNER 5; default: no tag, no watermark) | Store phase of music |
| Music result retention (OWNER 6; recommend 7 days; default: nothing deleted) | Retention action (1d) |
| Tool-token default limits and 16-token cap (proceeding on default) | Nothing |
| Works with open decisions: 503 versus `model_not_found` split, 8192 output-token cap (`ExternalBackend.cs` 23), first add turning the main switch on, LM Studio vision default | Works with polish |
| Settings Restore decisions: Devices restore turns Remote off; AI restore resets home PC settings | Restore wording and behaviour |
| Store text naming apps needs real-install tests (OWNER 7; stay generic) | Naming Ollama, LM Studio, Jan |
| Caption and OCR model licence call (3b) | Real caption and OCR |

## 8. Feature spec: HomeLab dashboard tab

Status: **TODO** (spec only; no UI or control-pipe implementation yet). Scope: a dedicated **HomeLab** tab inside the existing `PortalAIHost.App` window — **not** a separate application. It provides a single local-first operational view of **this PC**, **paired Hosts**, and **LAN backends** across common home-network setups (for example, a main PC plus a dual-boot Windows/Linux workstation and a NAS holding model storage or lightweight services).

### 8.1 Goals and topology patterns

- **Single pane of glass inside Portal AI Host:** keep HomeLab in the Host window (`PortalAIHost.App`) alongside Home, Models, Apps, and Devices rather than shipping another app or web UI.
- **This PC:** live CPU/GPU/memory telemetry, unified-memory vs dedicated-VRAM breakdown, gaming/busy ease-off state, and disk/model storage usage.
- **Paired Hosts:** paired Portal AI Host instances reachable over LAN TLS (`RemoteHostLink` / `ClientStateStore`, `docs/remote-v1.md`) or relay (`RemoteRoutes.Relay`), plus paired client devices managed in `DeviceStore` (`devices.json`).
- **LAN backends:** external servers configured on private LAN addresses (`LoopbackGuard.IsPrivateLanAddress`, `BackendAddress.IsRemote` in `ExternalBackendHub` / `BackendStore`), ComfyUI (`ComfyUiBackend`), and future external image servers (such as Automatic1111 / Forge).
- **Dual-boot workstation + NAS pattern (generic):**
  - A dual-boot workstation (e.g., Windows running Portal AI Host vs Linux running Ollama, llama.cpp, or ComfyUI) may share one LAN IP and MAC address with mutually exclusive services. The dashboard treats each configured host/backend independently: whichever OS is booted shows `Online`, while the inactive OS entry shows `Offline` calmly (no error banners or retry storms).
  - A NAS or low-power home server may expose mounted model folders or lightweight CPU/iGPU backends. Mounted network paths are never probed on a tight background timer so sleeping drives stay spun down.

### 8.2 Hardware telemetry: CPU, GPU, memory, and ease-off

| Metric | Existing source in repo | Gap / proposed addition |
|---|---|---|
| CPU cores & architecture | `WindowsHardwareProbe.ProbeAsync` (`HardwareProfile.CpuCores`, `Arch`) | Existing |
| Engine CPU % | `UsageSampler.Get` (`HostUsage.CpuPercent`, sampled at most every 1.5 s via `ProcessUsageProbe`) | Add optional whole-system CPU % for the dashboard card (`ASSUMPTION`: read-only PDH/GetSystemTimes counter on Windows; omitted if unavailable) |
| System RAM (total, available, limit, planned) | `WindowsHardwareProbe.GetMemory`, `AiHostRuntime.Memory` (`memory` block in `GET /host/status`: `ram_limit_bytes`, `ram_planned_bytes`, `ram_free_bytes`, per-slot `engines`) | Existing |
| Discrete GPU VRAM & budget | `WindowsHardwareProbe` / `Dxgi` (`GpuProfile.VramBytes`, `VramBudgetBytes`), `UsageSampler` (`vram_used_bytes`), `NvmlProbe` (`NvmlDevice.TotalBytes`) | Existing |
| Unified-memory VGM + shared pool | `GpuProfile.IsUnifiedMemory`, `VramBytes` (Variable Graphics Memory / dedicated pool), `SharedMemoryBytes` (shared system RAM pool), `EffectiveVramBytes` (`VramBytes + SharedMemoryBytes` on unified APUs) | Display dedicated/VGM and shared system pools side-by-side on unified-memory PCs (e.g., high-RAM APUs) with a clear note that shared pool draws from system RAM (avoid double-counting) |
| GPU utilization & pressure | `GpuPressureTracker` (`gpu_pressure` in `GET /host/performance` via `PdhGpuSampleSource` / `PdhGpuMemorySource`: `state`, `gpu_utilisation_percent`, `other_processes_vram_bytes`, `reason`) | Surface directly on the This PC card (closes the UI half of section 6 "Another app is using the GPU") |
| GPU / CPU temperature | Not probed today (`NvmlProbe` reads name, total memory, and compute capability only) | Proposed optional read-only thermal probe (`ASSUMPTION`: NVML `nvmlDeviceGetTemperature` on NVIDIA; optional vendor/OS read-only sensors where no admin rights or kernel drivers are required). When unavailable, omit cleanly rather than guessing |
| Gaming / busy ease-off state | `GET /host/performance` (`eased_off_now`: `app_busy`, `fullscreen`, `gpu_busy`, `battery`; `ease_off` rules), `GamingPause.IsPaused` (`Core/Generation/GamingPause.cs`) | Show active ease-off / gaming-pause chips (e.g., "Eased off: full-screen app", "Video paused while gaming", "GPU busy: another app") |

### 8.3 Disks and model storage use

- **Existing sources:**
  - `WindowsHardwareProbe.ReadDrives()` returns `DriveProfile(Root, FileSystem, FreeBytes)` for ready `Fixed` and `Removable` drives.
  - `IModelStore` / `ModelStore` tracks `StoreLocation(Path, StoreId, FreeBytes, FileSystem)` and `StoredModel` (`Kind`, `Origin` = `Catalogue` vs `External`, `TotalBytes`, `Files`).
  - `HealthChecker` (`disk` check) warns below 2 GB free and fails below 256 MB free on the models drive.
- **Proposed additions:**
  - **Drive capacity bars:** extend `DriveProfile` (or HomeLab snapshot DTO) with `TotalBytes` alongside `FreeBytes` for fixed/removable drives so the card can render used/free bars without changing `GET /host/status` compatibility.
  - **Portal AI Host store breakdown:** aggregate `StoredModel.TotalBytes` by `Kind` (`chat`, `embedding`, `image`, `video`, `speech`, `vision`, `music`) plus downloaded engine flavours (`EngineCenter`) and temp/output caches (`GenerationOutputFolder`, `MusicOutputFolder`).
  - **External discovered model folder breakdown:**
    - Group user-adopted `ModelOrigin.External` files by parent directory to show where external weights live and how much space they occupy.
    - Optional, **on-demand** read-only scan (`homelab.storage_scan`) of user-approved third-party model folders (e.g., Ollama, LM Studio, ComfyUI directories on local drives or mounted NAS paths) reporting folder name, file count, and byte total.
    - Strictly read-only: never follows symlinks or junctions (matching `ModelStoreAdopt.cs` `SourceIsLink` invariant), never modifies or deletes external files, and never scans unmounted or sleeping network shares automatically.

### 8.4 Engine routing map

A compact routing table/card grid answering "which machine is serving each engine right now, and what happens if it goes offline":

| Engine kind | Local engine / service | External / remote targets | Status chips & fallback |
|---|---|---|---|
| **Chat** (`chat`, plus `chat.2` when Model control is active) | `AiHostRuntime` / local engine | Paired Host (`serves_from: paired_pc`, `route`: `lan` or `relay`), `ExternalBackendHub` (`ollama`, `lmstudio`, `jan`, `llamacpp`, `koboldcpp`, `gpt4all`, `text-generation-webui`, `localai`, `vllm`, generic profile (`BuiltInProfiles.GenericId`)) | `Online`, `Offline`, `Loading`, `Busy`, `Degraded`; fallback target from `client_fallback` (`local` / `none`) and `BackendStoreData.FallbackToLocal` |
| **Embeddings** (`embedding`) | `AiHostRuntime` / local embedding engine | Paired Host (`RemoteHostLink`), `ExternalBackendHub` profiles with `EmbeddingSupport == true` (e.g., Ollama, LM Studio, llama.cpp, KoboldCpp) | Same status chips + fallback target (`this_pc` or `none`) |
| **Image** (`image`) | `GenerationService` (local sd.cpp) | `ComfyUiBackend` (`Core/Backends/ComfyUi/ComfyUiBackend.cs`), proposed **A1111 / Forge** external backend (not yet implemented; marked `TODO`) | Status from local engine or `ComfyUiBackend.GetConfig().Status`; fallback to local when configured |
| **Video** (`video`) | `GenerationService` + `VideoUpscaleRunner` | `ComfyUiBackend` video workflows | Status + `GamingPause.IsPaused` badge when paused for a full-screen game |
| **Speech** (`speech`) | `VoiceService` (`ISpeechEngine`, Pocket TTS / Kokoro / Whisper) | Local only in v1 (`ASSUMPTION`: remote speech routing may be added in a future remote-v2 milestone) | `Ready`, `Not installed`, `Busy` |

- **Status chip rules:**
  - Local engines reflect live `GET /host/status` (`models.<kind>.state` and `state`).
  - Paired Host reflects `RemoteHostLink` (`RemoteLinkState`: `Connected`, `Connecting`, `Unreachable`, `Revoked`, `FingerprintChanged`) plus RTT and transport (`LAN` vs `Relay`).
  - LAN backends reflect `ExternalBackendHub` live health checks (`HealthCheckInterval` default 30 s) and `ComfyUiBackend` last test status.
  - Note: section 6 notes that client mode does not yet route to external models; the routing map shows the actual effective target and never implies unsupported routing.

### 8.5 Wake-on-LAN (WoL)

- **Opt-in MAC address storage:**
  - Off/unset by default. Per paired LAN Host (`ClientRemote` in `client\remote.json`) or remote LAN backend (`StoredBackend` in `backends.json`, where `BackendAddress.IsRemote` is true), the user may optionally enter a 6-byte MAC address (`AA:BB:CC:DD:EE:FF` or `AA-BB-CC-DD-EE-FF`, normalised to uppercase colon-separated form).
  - `ASSUMPTION`: an optional user-clicked "Detect MAC on LAN" helper may read the OS ARP cache for that already-configured private LAN IP to pre-fill the field for user confirmation, but no MAC is ever saved silently or scanned across the subnet.
- **Magic packet format & transport:**
  - Standard 102-byte WoL payload: 6 bytes of `0xFF` followed by 16 repetitions of the target 6-byte MAC address.
  - Sent via **UDP port 9** to the **local subnet directed broadcast address** of the active private-LAN network interface matching the target's subnet (falling back to `255.255.255.255` bound to that private-LAN NIC only if subnet mask lookup fails). Never routed over the internet or the relay.
- **Explicit user action only:**
  - Triggered strictly by an explicit **"Wake machine"** button click in the HomeLab tab (or command palette confirmation).
  - Never triggered automatically on app launch, background health check, or incoming `/v1/*` or `/host/*` API request, so a sleeping workstation is never woken unexpectedly.
- **Readiness polling:**
  - After sending the magic packet, the host starts a bounded wake tracker (default timeout **90 s**, polling every **3 s**):
    - For a paired Portal AI Host: probes LAN TLS `GET /host/ping` (signed via `RemoteHostLink`, LAN only).
    - For a LAN backend: runs the backend's existing lightweight reachability/fingerprint probe (`ExternalBackendHub` / `ComfyUiBackend`).
  - Pushes `event.homelab_wake` updates (`sent` -> `polling` with elapsed seconds -> `online` | `timed_out` | `failed`). User can cancel polling at any time.
  - On timeout, displays plain guidance ("Machine did not answer after 90 s — check BIOS/UEFI Wake-on-LAN and network adapter power settings") with a manual Retry button.
- **Security boundaries & assumptions:**
  - **Control pipe only:** `homelab.wol_set_mac` and `homelab.wol_wake` exist exclusively on the per-user named pipe (`\\.\pipe\PortalAIHost.Control.<UserSID>`). No HTTP endpoint on loopback, LAN, or relay can trigger WoL or read stored MAC addresses.
  - **Private LAN only:** refused when target address is loopback, non-RFC1918/non-link-local, or reachable only via relay (`RemoteRoutes.Relay`).
  - **Rate limit:** at most one magic packet burst per target every **10 s** to prevent accidental spam.
  - `ASSUMPTION`: target machine has BIOS/UEFI WoL enabled, Ethernet/WoL-capable NIC powered in S3/S5, and OS settings configured (Windows Fast Startup disabled or NIC wake enabled; Linux `ethtool -s <iface> wol g`).
  - `ASSUMPTION`: on a dual-boot workstation, WoL boots the firmware's default OS entry; Portal AI Host does not select or switch boot targets.

### 8.6 Control-pipe and remote-API extensions (existing vs proposed)

**Existing control-pipe messages (`src/Portal.AiHost.Contracts/ControlMessages.cs`) reused as-is:**
- `status.get`, `performance.get`, `health.get`, `hardware.get`, `hardware.reprobe`, `activity.get`, `engines.list`, `remote.get`, `client.status`, `backends.get`, `backends.refresh`, `backends.set_fallback`, `comfyui.get`, `comfyui.test`, `store.cleanup_scan`.

**Proposed additive control-pipe messages (`ControlTypes`):**

| Message type | Direction | Payload / Answer | Notes |
|---|---|---|---|
| `homelab.get` | UI -> Host | Request: none; Answer: `HomeLabSnapshot` | Returns this PC telemetry + ease-off, drive/store summary, engine routing map, paired Host status, and LAN backend statuses. Fast, non-blocking (uses cached probe data; no network scan). |
| `homelab.refresh` | UI -> Host | Request: optional `{ "target_id": "..." }`; Answer: `HomeLabSnapshot` | Runs on-demand reachability checks for paired Host / LAN backends and refreshes local hardware/usage snapshot. |
| `homelab.storage_scan` | UI -> Host | Request: optional `{ "include_external_folders": true }`; Answer: `HomeLabStorageReport` | Computes per-kind Portal store sizes and read-only external model folder totals on demand (never automatic on background timer; nothing persisted to disk without a user click). |
| `homelab.wol_set_mac` | UI -> Host | Request: `{ "target_kind": "paired_host" \| "backend", "target_id": "...", "mac": "AA:BB:CC:DD:EE:FF" \| null }`; Answer: `HomeLabSnapshot` | Validates and atomically saves (or clears when `null`) the opt-in MAC address in `client\remote.json` or `backends.json`. |
| `homelab.wol_wake` | UI -> Host | Request: `{ "target_kind": "paired_host" \| "backend", "target_id": "..." }`; Answer: `{ "wake_id": "...", "status": "sent", "timeout_seconds": 90 }` | Validates private-LAN target + rate limit, sends UDP port 9 magic packet on local subnet, starts bounded readiness polling. |
| `homelab.wol_cancel` | UI -> Host | Request: `{ "wake_id": "..." }`; Answer: `ok` | Stops readiness polling early. |
| `event.homelab_wake` | Host -> UI push | `{ "wake_id": "...", "target_id": "...", "state": "sent" \| "polling" \| "online" \| "timed_out" \| "failed", "elapsed_seconds": 12, "reason": null }` | Live wake-polling progress pushed over the control pipe. |

**Existing remote HTTP API endpoints (`docs/api-v1.md`, `docs/remote-v1.md`) reused for paired Hosts:**
- `GET /host/ping` (signed on LAN/relay), `GET /host/status` (`hardware`, `usage`, `memory`, `models`, `serves_from`, `route`), `GET /host/performance` (`gpu_pressure`, `eased_off_now`, `fit`), `GET /host/health` (`checks` including `disk`, `memory`, `ease_off`).

**Proposed additive remote HTTP API extensions (optional, backward-compatible per `api-v1.md` §1):**
- Optional `thermals` object on `GET /host/status` (or dedicated read-only `GET /host/telemetry` gated by paired-device signature + token): `{ "gpu_temp_c": 58, "cpu_temp_c": 52 }` — individual fields omitted when unreadable; older hosts omit the block completely.
- Optional `storage` summary on `GET /host/status`: `{ "store_free_bytes": ..., "store_total_bytes": ..., "models_total_bytes": ... }` — byte counts only, never exposing local drive letters, file paths, or non-store drives over the network.
- `ASSUMPTION`: no remote WoL route and no remote MAC-address field is ever added to the HTTP API.

### 8.7 UI layout, localization, and accessibility

- **Navigation entry (`src/PortalAIHost.App/MainWindow.xaml`):**
  - Add `<NavigationViewItem x:Uid="NavHomeLab" Tag="homelab" ... />` in `NavigationView.MenuItems` (between `NavDevices` and `NavTryIt`), add `"homelab"` to `ShowRequest` page routing, and register a "Go to HomeLab" entry in the Command Palette (`Ctrl+K`).
  - Page & ViewModel: `src/PortalAIHost.App/Pages/HomeLabPage.xaml` + `HomeLabViewModel.cs` (backed by `PipeHostControl` and `FakeHostControl` for design/UI tests).
- **Card layout (responsive WinUI 3 grid, consistent with `HomePage.xaml` and `SettingsHome.xaml`):**
  1. **Summary header bar:** online/offline node counts, current active route badge, ease-off/gaming badge if active, and a manual **Refresh** button.
  2. **This PC card:** CPU %, RAM used/planned/limit bar, GPU card(s) with dedicated VRAM (or unified VGM + shared memory split), GPU utilization & pressure badge, optional temperature chip, and ease-off/gaming-pause banner with link to `Settings > Speed`.
  3. **Disks & Model Storage card:** fixed-drive capacity bars, Portal store size breakdown by model kind, external/discovered model folder breakdown (with on-demand **Scan folders** button), and quick link to `Settings > Models` / Cleanup.
  4. **Engine Routing Map card:** rows for Chat, Embeddings, Image, Video, Speech, and External backends showing active machine, transport chip (`Local`, `LAN`, `Relay`), status chip (`Online`, `Offline`, `Busy`, `Degraded`), and configured fallback target.
  5. **Paired Hosts & LAN Backends section:** one card per paired Host (`ClientRemote`) and per remote LAN backend (`ExternalBackendHub` / `ComfyUiBackend` / future A1111) showing reachability, RTT / last-seen time, remote hardware summary (when paired Host is online), opt-in MAC configuration link, and **"Wake machine"** button with inline readiness-polling progress and Cancel action.
- **Localization (20 locales):**
  - Add all new `x:Uid` and code-behind strings across all 20 existing folders in `src/PortalAIHost.App/Strings/` (`ar-SA`, `de-DE`, `en-US`, `es-ES`, `fr-FR`, `hi-IN`, `id-ID`, `it-IT`, `ja-JP`, `ko-KR`, `nl-NL`, `pl-PL`, `pt-BR`, `ru-RU`, `sv-SE`, `th-TH`, `tr-TR`, `vi-VN`, `zh-Hans`, `zh-Hant`), UTF-8 with BOM.
  - Layout must wrap cleanly for long strings (`de-DE`) and mirror cleanly for right-to-left (`ar-SA`).
- **Accessibility:**
  - Full keyboard operability (`Tab` order across cards, `Enter`/`Space` on Refresh, Scan, Wake, and Cancel buttons).
  - Screen-reader support: `AutomationProperties.Name` on every card action and progress bar; `AutomationProperties.LiveSetting="Polite"` for wake-polling state transitions and refresh results.
  - Never rely on color alone for status chips (pair icon + text label: `Online`, `Offline`, `Busy`, `Degraded`).
  - Support Light, Dark, and High Contrast themes, 100%/150%/200% DPI scaling, 200% text size, narrow windows, and Windows Reduced Motion (disable pulse/shimmer animations when reduced motion is enabled).

### 8.8 Offline behaviour, privacy, and security rules

- **100% offline capable:** zero internet requests; works on loopback and private LAN without any external service.
- **Graceful offline states:** sleeping or powered-off paired Hosts and LAN backends show cached names, last-seen timestamps, `Offline` chips, and the Wake button (when MAC is configured) without blocking navigation or showing modal error dialogs.
- **Relay-only awareness:** when a paired Host is reachable only via relay (`RemoteRoutes.Relay`) or this PC has no private-LAN interface, the **Wake machine** button is disabled with plain text ("Wake-on-LAN works on your local network only").
- **Privacy & logging invariants:**
  - Preserve `GpuPressureTracker` privacy: never report names, paths, or PIDs of other running programs.
  - Preserve `ExternalBackendHubOptions.Log` discipline: logs contain fixed event words and internal ids only — never IP addresses, MAC addresses, hostnames, API keys, or file paths.
  - Stored backend API keys remain DPAPI-protected (`BackendStore`) and are never included in `homelab.get`.
  - No automatic subnet scanning (no ARP sweep, no port sweep); only user-paired hosts and user-added backends are queried.

### 8.9 Test plan

- **Core & server unit tests (`Portal.AiHost.Core.Tests`, `Portal.AiHost.Server.Tests`):**
  - WoL magic packet builder: exact 102-byte payload (`6x 0xFF` + `16x MAC`), MAC parsing/normalisation, rejection of malformed/multicast/zero MACs, refusal for loopback/public/relay-only targets, 10 s per-target rate limit.
  - Wake readiness state machine (with fake `TimeProvider` and stub probe): `sent` -> `polling` -> `online`, `sent` -> `polling` -> `timed_out` at 90 s, and early cancellation via `homelab.wol_cancel`.
  - `HomeLabSnapshot` aggregation: discrete GPU vs unified-memory VGM + shared pool accounting, ease-off + `GpuPressure` + `GamingPause` badge precedence, engine routing map resolution across local / paired Host / LAN backends (including dual-boot mutually-exclusive online/offline entries) and fallback target display.
  - Storage breakdown: per-kind `ModelStore` totals, external `ModelOrigin.External` folder grouping, symlink refusal (`SourceIsLink`), and graceful handling of unmounted/inaccessible drives.
  - Control-pipe handler tests for `homelab.get`, `homelab.refresh`, `homelab.storage_scan`, `homelab.wol_set_mac`, `homelab.wol_wake`, `homelab.wol_cancel`, and `event.homelab_wake`, plus verification that no HTTP route exposes WoL or MAC addresses.
- **ViewModel & UI tests (`PortalAIHost.App.Tests`):**
  - `HomeLabViewModel` driven by `FakeHostControl`: initial load, offline paired Host + LAN backend rendering, Wake -> polling -> online UI state, Wake -> timeout guidance, relay-only Wake disabled state, and on-demand storage scan.
- **On-screen & real-LAN verification (manual checklist, `UNVERIFIED` until run on hardware):**
  - Light, Dark, and High Contrast themes; 100%, 150%, and 200% scale; 200% text size; narrow window wrapping; `ar-SA` RTL; `de-DE` long strings; keyboard-only + Narrator; Reduced Motion.
  - Real unified-memory APU PC (verify VGM + shared pool display) and discrete NVIDIA/AMD PC (verify VRAM + `GpuPressure` + optional temperature).
  - Real LAN Wake-on-LAN test against a sleeping paired workstation (verify UDP port 9 magic packet wakes target and polling flips to `Online`).

### 8.10 What "Scan" probes, Feedback & learning, and Store vs Personal

- **What "Scan" (`Scan folders` / `homelab.storage_scan`) probes — and nothing stored without a user click:**
  - Triggered strictly by an explicit user click on **Scan folders** (never on startup or a background timer).
  - Probes **only** (1) Host's own model and output stores (`ModelStore`, `EngineCenter`, `GenerationOutputFolder`, `MusicOutputFolder`), (2) user-adopted `ModelOrigin.External` directories, and (3) user-approved local or already-mounted external model folders (never unmounted/sleeping network shares, never symlinks/junctions, and never an ARP/port/subnet network sweep).
  - **Nothing is stored without a user click:** `homelab.storage_scan` returns an ephemeral in-memory `HomeLabStorageReport` of folder names, file counts, and byte totals to the UI. Zero folder paths, file lists, or scan snapshots are written to disk, settings, or `ModelStore` unless the user explicitly clicks a subsequent action (such as adopting a model or clearing a cache).
- **Feedback & learning:** HomeLab cards include Host's standard lightweight feedback controls (window-only `PrintWindow` screenshot option and scrubbed preview via Settings > Send feedback respecting telemetry opt-out) plus local-only UI preference memory (last expanded topology card / refresh preference stored in Host settings and resettable in Settings > Feedback & learning — zero network transmission).
- **Store vs Personal:** The HomeLab tab ships in **both** Microsoft Store (`STORE_BUILD`) and Personal builds with identical read-only telemetry, storage breakdown, engine routing visibility, and explicit user-triggered Wake-on-LAN; each build displays only the engines and model folders available to that build (e.g., Personal-only custom model folders appear only in Personal builds).

## 9. Prioritized item: `fleet/host-restore-models` (`PhotoRestorePortal`)

Status: **TODO (Priority Host dependency — blocks `PhotoRestorePortal` v1 GO).**
Companion app spec: `PhotoRestorePortal/docs/SPEC.md` (§2.3.3 Host Contract Requests H2 & H3).
Signed-catalogue guardrail: **`catalogue/catalogue-gen.json` and `catalogue/catalogue-gen.json.sig` are NEVER edited by hand**; proposed entries live in a draft file (`docs/catalogue-restore.proposed.json`) until pinned commits/SHA-256 digests and legal review are signed by the owner.

### 9.1 Restoration model entries (`GFPGAN` & `DDColor`) and verified licence nuances

| Model ID (proposed) | Task | Upstream & Licence | Exact Licence Nuance & Store Status |
|---|---|---|---|
| `ddcolor-artistic` / `ddcolor-modelscope` | B&W / faded photo colourisation | `piddnad/DDColor` (`https://github.com/piddnad/DDColor`), weights `piddnad/DDColor-models` / `piddnad/ddcolor_modelscope` — **Apache-2.0** | **Store-safe (`commercial_ok: true`):** Both codebase and published weights carry **Apache-2.0** with standard copyright/NOTICE attribution. Ready to pin ONNX export + SHA-256 for Store and Personal builds. |
| `gfpgan-v1.4` | Portrait face restoration | `TencentARC/GFPGAN` (`https://github.com/TencentARC/GFPGAN`) — core repository **Apache-2.0** | **NUANCE — Legal / Owner Clearance Required before `commercial_ok: true`:** While GFPGAN's own repository code is **Apache-2.0**, the upstream `LICENSE` explicitly excludes third-party components (`StyleGAN2` referencing **NVIDIA Source Code License-NC** non-commercial, and `DFDNet` under **CC BY-NC-SA 4.0**), and pre-trained `GFPGANv1.4` weights inherit StyleGAN2 priors / FFHQ research terms. **Rule:** Ship in `docs/catalogue-restore.proposed.json` with `licence_review: "pending"` (and `PLACEHOLDER-SHA256` until pinned). For **Store (`commercial_ok: true`)**, either obtain owner/legal sign-off for isolated clean-room ONNX inference without StyleGAN2-NC/DFDNet code OR replace with a clean Apache-2.0/MIT-trained face restorer; if un-cleared, keep `gfpgan-v1.4` **`commercial_ok: false` (Personal-only)**. |

*(Note: Super-resolution models `Real-ESRGAN` `BSD-3-Clause` and `SwinIR` `Apache-2.0` are already covered in signed `catalogue/catalogue-upscale.json`; scratch/tear inpainting candidate `LaMa` `https://github.com/advimman/lama` is **Apache-2.0**.)*

**Proposed draft schema (`docs/catalogue-restore.proposed.json` — unsigned draft only, never `catalogue/catalogue-gen.json*`):**
```json
{
  "schema_version": 1,
  "catalogue_version": 1,
  "notes": "PROPOSED DRAFT ONLY — DO NOT SHIP UNSIGNED. Never edit catalogue/catalogue-gen.json*. SHA-256 digests remain PLACEHOLDER until pinned and owner-signed.",
  "models": [
    {
      "id": "ddcolor-v1",
      "display_name": "DDColor Photo Colourisation",
      "maker": "piddnad / Alibaba DAMO",
      "family": "ddcolor",
      "engine": "portal-restore",
      "kind": "restore_colorize",
      "category": "image",
      "available": true,
      "licence": {
        "spdx": "Apache-2.0",
        "url": "https://github.com/piddnad/DDColor/blob/master/LICENSE",
        "commercial_ok": true
      },
      "files": [
        { "name": "ddcolor_modelscope.onnx", "size": 0, "sha256": "PLACEHOLDER-SHA256", "placeholder": true }
      ]
    },
    {
      "id": "gfpgan-v1.4",
      "display_name": "GFPGAN Face Restoration (v1.4)",
      "maker": "TencentARC",
      "family": "gfpgan",
      "engine": "portal-restore",
      "kind": "restore_face",
      "category": "image",
      "available": true,
      "licence": {
        "spdx": "Apache-2.0",
        "url": "https://github.com/TencentARC/GFPGAN/blob/master/LICENSE",
        "commercial_ok": false,
        "licence_review": "pending",
        "notes": "Core repo Apache-2.0; upstream LICENSE excludes StyleGAN2 (NVIDIA-NC) and DFDNet (CC-BY-NC-SA-4.0). Keep commercial_ok=false until owner legal sign-off on clean-room ONNX weights."
      },
      "files": [
        { "name": "GFPGANv1.4.onnx", "size": 0, "sha256": "PLACEHOLDER-SHA256", "placeholder": true }
      ]
    }
  ]
}
```

### 9.2 Host `init_upload` and `mask_image` API contract (`POST /host/image/jobs`)

**Status: PARTIAL.** `init_upload`, `mask_image` and `inpaint_mode: "original"` are shipped. `inpaint_mode: "fill"` is refused (`400 unsupported_parameter`) and `generation.inpaint_fill` is `false` until the engine can fill masked pixels; that is an engine dependency.

Grounded in current `src/Portal.AiHost.Contracts/GenerationDtos.cs` (`GenerationJobRequest`), `src/Portal.AiHost.Core/Generation/GenerationService.cs` (lines 434–448, 831–840), and `docs/api-v1.md`:
- **Current gap on `main`:**
  1. `init_image` and `mask_image` already accept `upl_...` upload IDs via `ReadInput` / `UploadService.ResolveImage`, **but** `GenerationJobRequest` has no explicit `init_upload` field (causing clients like `PhotoRestorePortal` targeting `init_upload` to get ignored/rejected), and `GenerationService.cs:444` checks `mask.Width != init!.Width` without first checking `init is null` when `mask_image` is supplied without a start picture.
- **Required contract on `fleet/host-restore-models`:**
  1. **Upload step (`POST /host/uploads`, existing):** Caller streams full-resolution PNG/JPEG/WebP scan (and optionally a matching PNG mask) to `POST /host/uploads` (`upl_...`, max 4 open uploads per app, loopback-only, deleted by caller after job completion).
  2. **Additive `POST /host/image/jobs` request fields (`GenerationJobRequest`):**
     - `init_upload` (`string?`): ID (`upl_...`) of this app's finished picture upload (`POST /host/uploads`), bypassing the 4 MiB JSON body cap on `init_image`. Mutually exclusive with `init_image`: sending both returns `400 invalid_request` (`param: "init_upload"`). Unknown, unfinished, video, or another app's upload returns `404 not_found` (`param: "init_upload"`).
     - `mask_image` (`string?`, and optional `mask_upload` alias if needed): PNG base64 **or** `upl_...` picture upload ID of the exact same pixel `width` × `height` as the start picture (`init_image` / `init_upload`). White pixels (`255`) are repainted/restored; black pixels (`0`) are preserved unchanged; intermediate greys blend proportionally.
     - `inpaint_mode` (`string?`, optional, default `"original"`): `"original"` (preserve untouched pixels outside mask) or `"fill"`.
  3. **Strict validation & error codes (`api-v1.md` §5):**
     - `mask_image` supplied without either `init_image` or `init_upload` → `400 invalid_request` (`param: "mask_image"`, message `"mask_image requires init_image or init_upload."`).
     - `mask_image` is not PNG (checked by magic bytes) or dimensions != start picture → `400 invalid_request` (`param: "mask_image"`).
     - `mask_image` on a video job → `400 invalid_request` (`param: "mask_image"`).
     - Both `init_image` and `init_upload` supplied → `400 invalid_request` (`param: "init_upload"`).
     - Oversized/corrupt image → `413 request_too_large` / `400 unsupported_media` / `400 decode_failed`.
  4. **Capabilities & Store gate:**
     - `GET /host/capabilities` advertises `"init_upload": true` and `"inpaint": true` under `generation` once shipped.
     - Store builds filter out any restoration entry where `licence.commercial_ok != true`.
  5. **Required tests (`Portal.AiHost.Core.Tests` / `Portal.AiHost.Server.Tests`):**
     - `init_upload` round-trip via `POST /host/uploads` + `POST /host/image/jobs` (including rejecting both `init_image` + `init_upload`, and rejecting another app's `upl_...` with `404 not_found`).
     - `mask_image` without `init_image`/`init_upload` returns `400 invalid_request` (no `NullReferenceException`), non-PNG mask returns `400 invalid_request`, mismatched dimensions return `400 invalid_request`, and valid `init_upload` + PNG `mask_image` writes both inputs into the job's `.work\<jobId>\` folder without modifying any external file.
     - Store catalogue gate test confirming `ddcolor-v1` (`Apache-2.0`, `commercial_ok: true`) is allowed in Store builds while any un-cleared `commercial_ok: false` entry (e.g. pending `gfpgan-v1.4`) is rejected in Store mode.

## Shipped, no action

NVML probe and `hardware` block; flavour manifest, store and downloader; backend selector with bad marks; CUDA 12
pins and CUDA flavour with Vulkan retry (needs the NVIDIA test above); re-probe and NVIDIA InfoBar; encoder probe and
`/host/media/encoders`; Smart App Control path; `/host/uploads`; image and video upscale routes, pipeline and client;
Models page by category; video engine kind, MP4 and joins; voice helper, voice library and speech jobs (Pocket TTS,
Kokoro and Whisper pinned); LAN pairing, TLS pinning and relay host side; tool tokens and Tool access page;
`serves_from`; `/host/vision/models`, `/host/faces/analyse`, `/host/vision/embed` (SigLIP 2); Works with backends and
per-app grant; Settings home and card pages; language picker and 20 languages; api-v1 sections for uploads,
encoders and upscale; the corrected What's new text; Store build fails when x64 helpers or models are missing (`3e49558`, merge `c05bd28`); `fits_this_pc` on model lists (`2e27399`); GPU pressure reported by the host (`1933542`); opt-in gaming pause for video jobs (`a3ab99c`, `b8e6725`; UNVERIFIED with a real game); Settings Music card (`e05857e`); GPU and processor scheduling (already separate per work kind, documented in `docs/design/scheduling.md`, `e9a3ba8`; open point there: GPU upscale is not in the `generation` slot); `POST /host/faces/embed` (`2b835d1`, `face_not_found`).
Scheduling by kind (GPU upscale gate versus the generation slot) is documented in `docs/design/scheduling.md` and the section 5.4 text matches the code.

- **Strix Halo LAN media server (ledger 310):** see `docs/media-server-spec.md` for the reuse map, gaps, phased plan (WhisperX + TTS splice, lip-sync, video queue), and verified code/weights licence table.
- **Browser interface, Windows apps & Linux AI Max specs (ledger 311):** see `docs/media-server-spec.md` §5 (browser UI), `docs/media-server-windows.md` (Windows apps reuse & packaging), and `docs/media-server-linux.md` (Linux/ROCm `gfx1151` services, memory budgets & install order).
