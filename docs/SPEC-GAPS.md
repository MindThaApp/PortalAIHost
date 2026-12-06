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
| 2b Auto-call `build-upscale.ps1` from `build-msix.ps1` | TODO | The `-Store` build now fails when an x64 helper or model is missing (`3e49558`, merge `c05bd28`; see the shipped list), but the script still copies `engine\upscale` only if it is already built and never calls `build-upscale.ps1` (or `build-vision.ps1`). `engine/upscale` is not in git | Make the script build the helpers for x64. UNVERIFIED: open the submitted 1.0.10 package and look for `engine\upscale\portal-upscale.exe` |
| 2c Signed `catalogue-upscale.json` in the package | DONE | Real Real-ESRGAN ONNX pins, no PLACEHOLDER; `.sig` present (`ca1936c`); copied by `build-msix.ps1` 212 | - |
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
| 4d Offload and estimates from measured runs | UNVERIFIED | Placement and `--offload-to-cpu` exist (`GenerationPlanner.cs`, `SdCppArgs.cs`); `scripts/measure-gen.ps1` exists; no measured results are stored in the repo | Run `measure-gen.ps1` on the owner's PC, store the numbers, feed the estimates |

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
| Benchmark and learned rates | TODO | `measure-upscale.ps1` never run against a real model; only `DefaultUpscaleRate` exists (`HostShell.cs` 1274) |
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
