# `stable-diffusion.cpp` Runtime & Wrapper Evaluation for PortalAIHost / StudioPortal

- **Status:** Draft specification — **`NEEDS-COORDINATOR`** before bundling any new binaries or adding NuGet dependencies.
- **Date:** 2026-12-09
- **Scope:** Evaluation only (zero product code or signed catalogue edits). Compares **`TensorStack.StableDiffusionCpp`** (`0.17.1`), **`StableDiffusion.NET`** (`7.0.0`), and **`PortalAIHost`'s existing out-of-process `SdCppEngine`** (`sd-cli.exe`, `engine/sdcpp.lock.json`) against model coverage, AMD Vulkan UMA support, MSIX/Store packaging, API stability, progress/cancellation, and licensing.

---

## 1. Executive Summary & Recommendation

**Do not replace `PortalAIHost`'s `llama.cpp` process supervisor (`EngineSupervisor`)** — `TensorStack.LlamaCpp` offers no advantage over Host's tuned `llama-server` supervisor (UMA heap budget accounting, capability detection, `--mmproj`/tools/grammar, `/v1/embeddings`, `/v1/rerank`, router mode, draft speculative decoding).

For **image and video generation (`stable-diffusion.cpp`)**, **do not take either NuGet package (`TensorStack.StableDiffusionCpp` or `StableDiffusion.NET 7.0.0`) directly as an MSIX dependency right now**:

1. **`StableDiffusion.NET 7.0.0` (Rejected for Host/Studio):** Cleanest `MIT` MSIX layout (`46.26 MB` Vulkan NuGet without extra tools), **but** upstream pushed its last NuGet release on `2026-06-11`, leaving it ~6 months behind `leejet/stable-diffusion.cpp`. Its `DiffusionModel` API executes synchronously (`GenerateImage` / `GenerateVideo`) with **no per-request `CancellationToken`** and relies on global static C-callback events (`StableDiffusionCpp.Progress`, `Log`, `Preview`), which is unsafe for concurrent/cancellable service jobs.
2. **`TensorStack.StableDiffusionCpp 0.17.1` (Conditional candidate via curated fork, not raw NuGet):** Actively maintained (`Apache-2.0`, released `2026-12-08`), async `GenerateImageAsync` / `GenerateVideoAsync`, `IProgress<PipelineProgress>`, `CancellationToken`, upscaling, and up-to-date `stable-diffusion.cpp` architectures (`FLUX`, `Wan 2.2`, `Z-Image`, `Krea`, `--llm` / `Qwen3VL` text encoders, per-tensor CPU offload). **However, taking the raw NuGet package pulls two Store/host blockers:**
   - Hard dependency on **`TensorStack.Media 0.17.1`** (`83.31 MB` `.nupkg` containing `97.77 MB` `ffmpeg.exe` + `97.64 MB` `ffprobe.exe` = ~195 MB of duplicate binaries alongside `PortalAIHost`'s existing FFmpeg).
   - Targets **`net10.0-windows10.0.17763` only** (incompatible with Linux Phase-2 planning without porting) and defaults `StableDiffusionBackend.InitializeAsync()` to runtime GitHub downloads unless pointed at a locally bundled `backendPath` via `Pipeline(string backendPath)`.
   - Single primary maintainer (`~51` GitHub stars); `NativeApi.LibraryVersion` checks exact native commit match, tying managed P/Invoke structs to a specific `stable-diffusion.cpp` ABI revision.
3. **Recommended Path:**
   - **Short term (lowest risk, fastest):** Keep `PortalAIHost`'s isolated out-of-process **`SdCppEngine`** (`sd-cli.exe`) and run the controlled UMA benchmark (`sd-cli` vs standalone TensorStack native sample vs local ComfyUI/Amuse workflows). Bump `engine/sdcpp.lock.json` (`master-1142-908965d` -> current upstream release) and add missing CLI flags in `SdCppArgs.cs` (`--llm`, `--llm_vision`, etc.) to unlock **`FLUX.1 [schnell]`**, **`Z-Image`**, and **`Wan 2.2`**. Out-of-process execution keeps native GPU/Vulkan OOM or driver faults isolated inside `JobObject` with instant OS-level process kill on cancellation.
   - **Medium term (if benchmarks prove warm model retention gives `>= 2x` latency win for interactive iteration):** Fork the clean `Apache-2.0` C# P/Invoke core of `TensorStack.StableDiffusionCpp` into a dedicated **`PortalAIHost.SdCppWorker`** child executable (preserving process isolation for GPU memory safety while eliminating the `195 MB` `TensorStack.Media` dependency, stripping GitHub auto-downloaders, and keeping all native DLLs static inside MSIX `app\`).

---

## 2. Current State in `PortalAIHost`

- **Pinned binary (`engine/sdcpp.lock.json`):** `leejet/stable-diffusion.cpp` `master-1142-908965d` (`sd-master-908965d-bin-win-vulkan-x64.zip`, `31,076,374` bytes, `MIT`). Uses Vulkan across AMD, NVIDIA, and Intel GPUs, plus `--backend cpu`.
- **Managed runner (`src/Portal.AiHost.Engine/SdCppEngine.cs`, `SdCppArgs.cs`, `SdCppProgress.cs`):**
  - Supports `-M img_gen|vid_gen`, `--diffusion-model`, `--high-noise-diffusion-model`, `--clip_l`, `--clip_g`, `--t5xxl`, `--vae`, `--clip_vision`, `--vae_tiling`, `--flash_attn`, `--offload_to_cpu`, `--max_vram`, previews, and LoRA folders.
  - Gaps vs latest upstream `stable-diffusion.cpp`: does not yet expose `--llm` / `--llm_vision` required by LLM-backed text encoders (`Z-Image`, `FLUX.2`, `Qwen-Image`).
- **Owner beta note:** `sdcpp` is currently omitted from trimmed preview zips unless explicitly bundled (`~31 MB` compressed impact when enabled).

---

## 3. Head-to-Head Comparison Table

*(Facts inspected directly from `api.nuget.org` package registrations/manifests, `.nupkg` archive contents, and upstream GitHub source repositories as of `2026-12-09`. Benchmark timings remain `PENDING` until executed on an AMD Vulkan UMA device.)*

| Criterion | `PortalAIHost` `SdCppEngine` (Current Out-of-Process CLI) | `TensorStack.StableDiffusionCpp` (`0.17.1`) | `StableDiffusion.NET` + `Backend.Vulkan` (`7.0.0`) |
|---|---|---|---|
| **Underlying Engine** | `leejet/stable-diffusion.cpp` (`sd-cli.exe`, `master-1142-908965d`) | `leejet/stable-diffusion.cpp` (custom/pinned native DLL ABI) | `leejet/stable-diffusion.cpp` (packaged per release) |
| **Package / Code Licence** | `MIT` (binary) | `Apache-2.0` (`saddam213/TensorStack`) | `MIT` (`DarthAffe/StableDiffusion.NET`) |
| **Latest Release / Cadence** | Repository pin (updatable at will) | **`0.17.1` (`2026-12-08`)**, 46 releases, active | `7.0.0` (`2026-06-11`; Vulkan `2026-05-07`), 25 releases (~6 mo idle) |
| **Maintainer Bus Factor** | First-party (`PortalAIHost`) | Single primary maintainer (`~51` stars, `20` forks) | Single primary maintainer (`~119` stars, `17` forks) |
| **Target Frameworks** | `net10.0` | **`net10.0-windows10.0.17763` only** | `net8.0`, `net9.0` (cross-platform Win + Linux) |
| **FLUX.1 [schnell]** | Supported (`-m` / `--diffusion-model` + T5XXL/CLIP-L/VAE) | Supported | Supported |
| **Z-Image (`Qwen3-4B` TE)** | Needs `--llm` flag in `SdCppArgs.cs` + recent `sd-cli` pin | Supported (`LlmPath` in `StableDiffusionOptions`) | Lagging unless native DLL & P/Invoke ABI manually updated |
| **Wan 2.2 (5B TI2V / 14B)** | Supported (`--high-noise-diffusion-model`, `vid_gen`) | Supported (`GenerateVideoOptions`, `AudioVaePath`) | Partial (upstream `stable-diffusion.cpp` snapshot from mid-2026) |
| **LTX Video / MiniMax** | Partial (depends on upstream pin bump) | Supported in recent commits (`MiniMax-H3`, video pipelines) | Stale mid-2026 native snapshot |
| **AMD Vulkan UMA Support** | Yes (`--backend`, `--offload_to_cpu`, `--vae_tiling`, `--max_vram`) | Yes (Vulkan native build + `ParamsBackend = "*=cpu"`) | Yes (`runtimes/win-x64/native/vulkan/stable-diffusion.dll`) |
| **MSIX / Store Payload Cost** | **`~31.1 MB` zip** (or unpacked bin); zero extra deps | Core `0.08 MB` + **`TensorStack.Media` (`83.31 MB` zip / `~195 MB` ffmpeg+ffprobe)** + **`Microsoft.Extensions.Logging 11.0.0`** | Core `0.55 MB` + Vulkan `46.26 MB` (`win-x64` `76.2 MB` + `linux-x64` `66.5 MB`; strips Linux RID on Win publish) |
| **Runtime Download Behavior** | Managed cleanly by Host (`engine/` verified before run) | Default `StableDiffusionBackend` downloads zips from GitHub at runtime (**must override via `backendPath` for Store**) | Native DLLs live inside `runtimes/` in MSIX package (Store-safe static payload) |
| **Process Crash Isolation** | **Yes** (`JobObject` isolated child process; driver OOM cannot crash Host service) | **No** (in-process P/Invoke unless hosted inside separate worker exe) | **No** (in-process P/Invoke unless hosted inside separate worker exe) |
| **Progress & Cancellation** | Regex stdout parsing + instant process-tree termination on `Cancel` | Async pipeline, `IProgress<PipelineProgress>`, `CancellationToken` | Global static events (`Progress`, `Log`, `Preview`), **blocking sync calls with no per-call `CancellationToken`** |
| **Warm Model Caching** | Cold-loads per `sd-cli` run (fast on local NVMe, overhead per prompt) | Keeps `StableDiffusionContext` warm in VRAM across generations | Keeps `DiffusionModel` warm in VRAM across generations |
| **Forkability / Long-Term Risk** | Full control | **Low lock-in** (`Apache-2.0` fork straightforward if abandoned) | **Low lock-in** (`MIT` fork straightforward; ABI lag remains work) |

---

## 4. Packaging & Compliance Notes (Store vs Personal)

1. **Zero Runtime Executable Downloads in Store:** Store MSIX builds must bundle verified native binaries inside the package (`Engine\` or `runtimes\win-x64\native\`). If any `TensorStack.StableDiffusionCpp` code is ever reused, `StableDiffusionBackend.SetupAsync()` GitHub download paths **must be removed or disabled at compile time**.
2. **No Duplicate Media Binaries:** `PortalAIHost` already bundles `ffmpeg`. Depending on `TensorStack.Media` adds `~195 MB` (`ffmpeg.exe` + `ffprobe.exe`) unnecessarily to every Store `.msix` per architecture (`win-x64` package impact `~83–195 MB`). An `Apache-2.0` source fork or custom build trimming `TensorStack.Media` is mandatory before adopting `TensorStack.StableDiffusionCpp`.
3. **NOTICE & Attribution:** Both `TensorStack` (`Apache-2.0`) and `StableDiffusion.NET` (`MIT`) + upstream `leejet/stable-diffusion.cpp` (`MIT`) are Store-compatible open-source licences; any adopted components must add attributions to `docs/THIRD-PARTY-NOTICES.md`.
4. **Weight Licensing Separate from Engine Licensing:**
   - **Store-safe image/video weights:** `Apache-2.0` / `MIT` / `FLUX.1-schnell` (`Apache-2.0`), `Wan 2.1 / Wan 2.2` (`Apache-2.0`), `Z-Image Turbo` (`Apache-2.0`, verify exact repo card).
   - **Personal-only:** Non-commercial variants (`FLUX.1-dev`, `FLUX.2`, uncensored weights).

---

## 5. AMD Vulkan UMA Benchmark Plan (Pending Execution)

Before making the final engine/wrapper architecture decision (`sd-cli.exe` pin update vs forked `TensorStack.StableDiffusionCpp` worker vs ComfyUI), execute the following repeatable comparison harness on the **50/50 UMA hardware configuration (~64 GB dedicated Vulkan heap / ~64 GB host RAM)**:

| Prompt / Scenario | Model & Quantisation | `sd-cli.exe` (`stable-diffusion.cpp` Vulkan) | `TensorStack.StableDiffusionCpp` Sample (Vulkan) | Reference Host / ComfyUI Workflow |
|---|---|---|---|---|
| **Fast Image (`1024x1024`, 4 steps)** | `FLUX.1 [schnell]` (`Q4_K_S` / `Q4_K_M`) | `PENDING` (load s, gen s, peak VRAM, output QA) | `PENDING` (warm + cold, cancel latency) | `PENDING` |
| **Compact Prompt Image (`1024x1024`, 8–9 steps)** | `Z-Image Turbo` + `Qwen3-4B` `--llm` (`Q4_K_M`) | `PENDING` (requires latest `sd-cli` + `--llm`) | `PENDING` | `PENDING` |
| **Short Video (`480x832` / `832x480`, 49 frames)** | `Wan 2.2 5B TI2V` (`Q4_K_M` / `FP8`) | `PENDING` (check Vulkan allocation & display responsiveness) | `PENDING` (verify if standalone Vulkan bypasses reported `"SD error"`) | `PENDING` |

### Acceptance Criteria for Architectural Decision
1. **Stability:** Zero display/DWM freezes across 5 consecutive runs per model, clean VRAM release (`<= 5 s` after unload/exit), and cancellation completes within `<= 3 s`.
2. **Quality:** Zero blank/black frames or Vulkan shader corruption on `FLUX.1 [schnell]`, `Z-Image`, and `Wan 2.2 5B` (`--vae_tiling` verified if needed).
3. **Warm-Load Delta:** Measure whether keeping models warm via in-process `TensorStack.StableDiffusionCpp` (hosted inside an isolated child worker) reduces repeat prompt latency by `>= 2.0x` enough to justify maintaining an `Apache-2.0` fork over simple `sd-cli.exe` invocation.

---

## 6. Coordinator Decision Required

- **`NEEDS-COORDINATOR`:** Approve this specification and choose next action after the UMA benchmark run:
  - **Path 1 (Default Recommendation):** Keep `SdCppEngine` out-of-process CLI, update `engine/sdcpp.lock.json` to current `stable-diffusion.cpp` Vulkan release, and wire `--llm` / `--llm_vision` in `SdCppArgs.cs`.
  - **Path 2 (Conditional):** Only if benchmarks confirm clear value from warm model caching or `TensorStack` fixes `"SD error"` failures on Wan `5B` where `sd-cli` fails, approve an `Apache-2.0` stripped child worker excluding `TensorStack.Media`.
