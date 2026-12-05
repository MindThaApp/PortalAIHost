# Spec gaps: specs against main

Status as of main `2b4a7d6` (version 1.0.7.0). The tables below were written at 1.0.3; where the 1.0.7.0 column
differs, the 1.0.7.0 column wins. Status words: built, partly, missing, held (waits on the owner or on hardware).

## Re-checked at 1.0.7.0

| Row | At 1.0.3 | At 1.0.7.0 (checked in the source) |
|---|---|---|
| 11a Upscaler wired into the app | partly | Host routes, image and video upscale jobs and the client methods exist (`AiHostClient.Upscale.cs`, `GenerationService.Upscale*.cs`); `docs/api-v1.md` documents both. Whether the window offers an upscale UI still needs an on-screen check |
| 15 Scheduling | missing | `BatchSchedulePolicy` (battery, GPU load, overnight window) is wired into the scheduler and Settings; the GPU slot versus processor lane split is only partly there; the gaming pause for video upscale is not confirmed |
| 16 Benchmark and learned rates | partly | still open; the script has not run against a real model |
| 17 Client methods and docs | partly | built for image and video |
| Video director API | built | start and end frames, extend, join and reference pictures are in main and in `api-v1.md` |
| Release text | partly (overclaims) | the corrected What's new shipped in 1.0.7.0 |
| UI strings | partly | 20 languages ship in 1.0.7.0; `lang-runtime` (language picker with flags) is not merged |
| Window and accessibility | open in the design guide | high contrast, reduced motion and `UISettings` are handled; About, What's new and the tray pop-up exist |

Still open and owner-gated: sd.cpp in the Store package (licence review), signing `catalogue-upscale.json`, deploying the
relay and turning admission on, the Pocket TTS pin, the NVIDIA test pass. Still open and buildable: learned rates and
the benchmark, Wan 2.2 offload and estimates, the engine presets UI, and merging `lang-runtime`.

## Hardware backends and upscaling (hardware-backends-and-upscaling.md, section 9)

| # | Item | Status | Evidence | Size | Dependencies / owner action |
|---|---|---|---|---|---|
| 1 | NVML probe, `hardware` capability block | built | `98956c5`, `Engine/Hardware/NvmlProbe.cs` | - | - |
| 2 | Flavour manifest and flavour store | built | `48fe713` | - | - |
| 3 | Flavour downloader (resumable, hash-checked) | built | `c7114d2` | - | - |
| 4 | Candidate backend selector, per-flavour bad marks | built | `98956c5`, `Engine/Hardware/BackendSelector.cs` | - | Settings combos: check |
| 5 | CUDA 12 pins for llama.cpp, sd.cpp, cudart | done | `engine/cuda.lock.json` pins real upstream assets, measured on the downloaded zips (zip and per-file SHA-256, sizes): llama.cpp b12600 CUDA 12.4 build, stable-diffusion.cpp master-1142-908965d CUDA 12 build, and the CUDA 12.8 runtime both share (same tags as the Vulkan and processor pins). `CudaFlavourTests` checks the pins | - | EULA accepted 27/11 |
| 6 | sd.cpp CUDA flavour, retry on Vulkan | done (needs an NVIDIA PC to confirm) | `CudaFlavourResolver` (installed and verified, NVIDIA card and driver, Smart App Control, bad marks, through `BackendSelector`) feeds both engines: llama starts on CUDA first (shared runtime folder first on its PATH) and a failed start or a crash marks CUDA bad for that driver and restarts on Vulkan, then the processor; an sd.cpp job that cannot start on CUDA runs again on Vulkan. Fake-based tests in `SupervisorTests`, `SdCppEngineTests`, `CudaFlavourTests` | - | 5 |
| 7 | Re-probe on fingerprint change, "NVIDIA card found" InfoBar, Engine downloads list | done | Engine downloads card in Settings; `EngineCenter.RefreshHardwareAsync` re-probes on each list (30 s throttle) and starts afresh when the fingerprint changes; Settings InfoBar suggests the CUDA engine once per fingerprint (`EngineTipStore`) | - | 3, 4 |
| 8 | Encoder probe, `/host/media/encoders`, `encode` object | built | `87c4b10`, merge `d9e688f` | - | Media card in Settings: check |
| 9 | Smart App Control detection, "blocked by Windows" path | done | `Engine/Hardware/SmartAppControl.cs`: registry probe, blocked-load recognition, selector skips CUDA with "Blocked by Windows"; the Settings engine list shows the "Blocked by Windows" state with its tooltip | S | 4, 7 |
| 10 | `/host/uploads` with limits, expiry, ffprobe check | built | `1184bdc`, `5f64372` | - | - |
| 11 | `portal-upscale.exe` helper and host client | built | `7b32e61`, `src/Portal.AiHost.UpscaleHelper` | - | - |
| 11a | Upscaler wired into the app (Host routes, UI) | partly | Host: video upscale routes, runner over ffmpeg and the helper, jobs/upscale registry; the image upscale still has no helper wiring in the Service; no UI | M | 12 |
| 12 | `catalogue-upscale.json`, ONNX files pinned | partly | four Real-ESRGAN ONNX exports pinned by Hugging Face commit, size and SHA-256 (BSD-3-Clause); loaded with its own signature; the owner still has to sign it (sign-catalogue.ps1 -CataloguePath catalogue/catalogue-upscale.json); portal-upscale.exe is built by build-upscale.ps1, not pinned | S | Owner signs |
| 13 | Image upscale jobs and estimate route | built | `db034fb`, `GenerationService.Upscale.cs`, `UpscaleJobTests.cs` | - | 12 for real models |
| 14 | Video upscale pipeline (segments, resume, audio, concat) | built | pipeline, routes, job registry with resume at start, `VideoUpscaleJobTests.cs`; gaming-mode pause not built | S left | 12 |
| 15 | Scheduling: GPU slot vs processor lane, gaming pause | missing | - | M | 14 |
| 16 | Benchmark, learned rates, `scripts\measure-upscale.ps1` | partly | `scripts/measure-upscale.ps1` parses but has not run against a real model; host benchmark and learned rates missing | M (script alone S) | 13; owner runs the script |
| 17 | Client library methods, api-v1.md upscale sections | partly | video upscale methods and docs done; image upscale methods missing | S | 13 |
| 18 | CUDA test pass | held | - | M | NVIDIA card |
| 19 | Best tier add-on | partly | `abff6b4`, `cd64526`, `Engine/Upscale/BestTierHardware.cs` | L | 18; 12 GB+ NVIDIA card for the live test |

## Media, agents and voice (media-and-agents-plan.md)

| Item | Spec | Status | Evidence | Size | Dependencies / owner action |
|---|---|---|---|---|---|
| Models page by category | 7, phase 0 | built | merge `d0ef27e` | - | - |
| Cloud models, consults, hand-offs | 2, 3, phases 1-2 | not Host scope | AI Portal app | - | - |
| CPU director plus GPU engine presets, RAM budget refusal | 6.4, phase 3 | partly | `2a0e0cc`: processor-only director, reservation in memory budget; presets UI not found | M | - |
| Video engine kind, job API, MP4, joins | 4.4, phase 4 | built | `be967e0`, `6531d01` | - | - |
| sd.cpp in the Store package | 4.2 | held | `68bf328`: MSIX packaging optional; not in 1.0.3.0 | S to M | ffmpeg and sd.cpp licence review (decision 7) |
| Video panel and director | 5, phases 5-6 | not Host scope | AI Portal app | - | - |
| Wan 2.2 5B/14B with offload, estimates from runs | phase 7 | missing | - | M | phase 4 measured on the owner's PC |
| Voice helper, voice library, speech jobs | 11.4 | built | `50ac2b0`, merge `11b9a90`, `82ed3ae` | - | - |
| Voice pins | 11.4 | partly | `c9f6e85`: fetch script with placeholder pins | S | Spike approval (11.6 decision 1) |
| Open decisions | 9, 11.6 | held | - | - | Owner: ten media decisions, five voice decisions |

## API, remote and release text

| Item | Spec | Status | Evidence | Size | Dependencies / owner action |
|---|---|---|---|---|---|
| LAN pairing, authenticated requests, TLS pinning | remote-v1.md 1-9 | built | `Server/RemoteAccess.cs`, `Core/Remote/DeviceSessions.cs` | - | - |
| Relay host side and device connector | remote-v1.md 10 | partly | `Server/RelayBridge.cs`, `Core/Remote/Client/RelayConnector.cs`; relay admission is off | M | Owner: deploy the relay and turn admission on |
| What's new 1.0.3.0 | release text | partly (overclaims) | `b1a7ff9`: names MP4 video and the relay key, but sd.cpp is not in the Store package and admission is off | S | - |
| api-v1.md sections for uploads, encoders, upscale | api-v1.md | partly | uploads and encoders built; upscale part waits on 13-17 | S now, M later | 13 |
| UI strings in fr, ar, de | localization | partly (in flight) | branch `feat/localization` (`6e37b87`, `38471f5`, `5b758be`) | S to merge | Review RTL layout for Arabic |

Counts: S items 7, M items 12, L items 2.

## Can be built tonight in about 20 minutes

Each item touches its own files, so several people can take one each at the same time.

1. **What's new 1.0.3.0 correction**: remove the MP4 video and relay key claims or mark them "coming later".
   Files: the What's new text source only (the What's new page strings and `docs/store` release notes), not
   `Resources.resw` keys that `feat/localization` also changes.
2. **Draft `catalogue-upscale.json`**: unsigned entries for the Real-ESRGAN ONNX files with the schema additions.
   Files: `catalogue/catalogue-upscale.json`, `catalogue/catalogue.schema.json`. Owner signs later.
3. **`scripts\measure-upscale.ps1`**: measurement script skeleton that calls the helper on a local test image and
   writes a result file. Files: `scripts/measure-upscale.ps1` only.
4. **api-v1.md: uploads and encoders sections**: document `/host/uploads` and `/host/media/encoders` as built.
   Files: `docs/api-v1.md` only.
5. **USER-GUIDE.md: honest feature list**: state that video needs the optional sd.cpp download and that the relay is
   not yet open. Files: `docs/USER-GUIDE.md` only.
