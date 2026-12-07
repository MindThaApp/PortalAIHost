# GPU Vendors, Hardware Acceleration & NPU Architecture Specification

Status: **Research Spec** (no implementation code in this change).
Date: 2026-12-07.
Branch: `fleet/host-spec-gpu-vendors`.
Related:
- [hardware-backends-and-upscaling.md](../hardware-backends-and-upscaling.md)
- [architecture.md](../architecture.md)
- [api-v1.md](../api-v1.md)
- [catalogue-gen-wan22.proposed.json](../catalogue-gen-wan22.proposed.json)

> **Verification & Integrity Rule:** Every licence, EULA clause, SDK term, and hardware support claim below is linked to its primary source. Unverified runtime details or future vendor behaviour are explicitly marked **`ASSUMPTION`**. No NVIDIA code path may be marked verified until run on real NVIDIA hardware (Section 6).

---

## 1. Purpose and Scope

PortalAIHost currently ships Vulkan and CPU engine builds in its MSIX package and detects adapters via DXGI (`WindowsHardwareProbe.cs`, `GpuProfile`). This specification defines the full multi-vendor GPU and NPU architecture for PortalAIHost across:

1. **Hardware-aware model catalogue** (DXGI vendor/VRAM detection, `"requires"` schema, UI visibility/grey-out rules, signed-catalogue workflow, Store vs Personal licence gating).
2. **NVIDIA CUDA, TensorRT, and RTX/Maxine paths** (on-demand CUDA engine builds, redistributable EULA compliance, FP8/NVFP4 quantisation for RTX 40/50, ComfyUI CUDA integration).
3. **Full 9-category capability matrix** covering both **NVIDIA-only / best-on-NVIDIA** and **AMD-only / ROCm / NPU** options (Video, Image, Chat/LLM, Speech-to-Text, Text-to-Speech, Upscaling, Face Restore, Live Video Effects, Vision).
4. **AMD optimisation and CUDA-on-AMD** (legal analysis of the EULA's output/reverse-engineering restriction (section 1.2 item 8), ZLUDA / SCALE / HIPIFY evaluation, native ROCm/HIP on Windows & Linux including **Strix Halo `gfx1151`**, Ryzen AI XDNA 2 NPU via Lemonade / ONNX Runtime GenAI, AMD-specific tools/models, and Unified Memory "Large model mode").
5. **Testing, benchmarking, and feedback/learning loops** (NVIDIA real-hardware test plan, AMD reference benchmark template at `docs/benchmarks/amd.md`, and local-first Feedback & learning).

---

## 2. Hardware-Aware Catalogue

### 2.1 Hardware Detection

PortalAIHost extends its existing `WindowsHardwareProbe` (`src/Portal.AiHost.Models.Windows/Hardware/WindowsHardwareProbe.cs`) and `GpuProfile` (`src/Portal.AiHost.Models/Abstractions/ModelsAndHardware.cs`):

| Signal | Source | Notes |
|---|---|---|
| GPU adapter name, vendor ID, LUID, dedicated VRAM, shared system memory, driver string | DXGI (`Dxgi.cs`) | Already implemented. Vendor IDs: `0x10DE` (NVIDIA), `0x1002` (AMD), `0x8086` (Intel). Microsoft Basic Render (`0x1414`) excluded. |
| Unified-memory / integrated APU flag and `EffectiveVramBytes` | `WindowsHardwareProbe.IsIntegratedAdapter` & `GpuProfile` | Already merged (`fleet/portalaihost-unified-memory-vram`). Recognises AMD Strix Halo (`8060S`, `8050S`, `8040S`), Radeon `890M`/`780M`, Intel integrated Arc/Iris/UHD, Apple Silicon, Qualcomm. |
| NVIDIA driver version, CUDA driver version, compute capability (`major.minor`) | NVML (`nvml.dll` in `System32` via P/Invoke) | New. Zero download. Missing `nvml.dll` or failed init = no usable CUDA. |
| AMD ROCm/HIP target architecture (`gfx*`, e.g., `gfx1151`, `gfx1100`) | AMD HIP runtime probe (`amdhip64.dll` if present) or `llama-server --list-devices` | New. Used to gate `amd-rocm` models and select matching prebuilt HIP/PyTorch targets. |
| AMD Ryzen AI NPU (XDNA / XDNA 2) presence & driver version | DXGI MCDM adapter enumeration + Windows NPU driver query | New. `ASSUMPTION`: Exact WMI/SetupAPI device ID filter for XDNA 2 (`IPU`/`NPU Compute Accelerator Device`) will be confirmed against the owner's Strix Halo PC during implementation. |
| Smart App Control enforcement state | Registry `HKLM\SYSTEM\CurrentControlSet\Control\CI\Policy` | Detects whether unsigned on-demand engine DLLs will be blocked by Windows. |

### 2.2 Catalogue `"requires"` Schema Extension

Model catalogue entries gain an optional `"requires"` object (additive; older hosts ignore unknown fields):

```json
"requires": {
  "backend": "nvidia-cuda",
  "min_vram_gb": 12,
  "min_compute_capability": "8.9",
  "amd_targets": [],
  "unified_memory_ok": true
}
```

Allowed values for `requires.backend`:
- `"any"` (default when omitted): runs on Vulkan, CPU, DirectML, CUDA, or HIP.
- `"nvidia-cuda"`: requires an NVIDIA GPU (`0x10DE`) with usable NVML/CUDA driver and optional `min_compute_capability` (e.g., `"8.9"` for Ada FP8, `"12.0"` for Blackwell NVFP4).
- `"amd-rocm"`: requires an AMD GPU (`0x1002`) with ROCm/HIP runtime and matching `amd_targets` (e.g., `["gfx1100", "gfx1151"]`).
- `"amd-npu"`: requires an AMD Ryzen AI XDNA 2 NPU with Ryzen AI / Vitis AI Execution Provider or Lemonade server.
- `"directml"`: requires any DirectX 12 GPU (AMD, NVIDIA, Intel).

Memory check rule:
- On discrete GPUs: `min_vram_gb` is checked against `GpuProfile.VramBytes`.
- On unified-memory APUs when **Large model mode** is enabled (Section 5.5): `min_vram_gb` is checked against `GpuProfile.EffectiveVramBytes` minus reserved OS headroom.

### 2.3 Catalogue UI Visibility and Grey-Out Rules

- **NVIDIA PCs:** Models with `"backend": "nvidia-cuda"` are shown normally alongside `"any"` models. Models with `"backend": "amd-rocm"` or `"amd-npu"` are shown **greyed out (disabled)** with an explanatory tooltip (e.g., *"Requires an AMD Radeon GPU with ROCm (detected: NVIDIA GeForce RTX 4080)"*).
- **Non-NVIDIA PCs (AMD, Intel, CPU-only):** Models with `"backend": "nvidia-cuda"` remain discoverable in the catalogue list so users understand what is available on other hardware, but are **greyed out (disabled)** with a tooltip naming the missing requirement (e.g., *"Requires an NVIDIA GPU with CUDA (detected: AMD Radeon 8060S)"* or *"Requires NVIDIA RTX 50-series (NVFP4, Compute Capability 12.0+)"*).
- **Insufficient VRAM:** Any model whose `min_vram_gb` exceeds available graphics memory is greyed out with the exact gap shown in the tooltip (e.g., *"Needs 24 GB graphics memory; 12 GB detected"*).

### 2.4 Signed Catalogue and Store vs Personal Build Policy

1. **Signed-catalogue rule:** `catalogue/catalogue.json` and `catalogue/catalogue-gen.json` (and their `.sig` files) are **never edited directly** by automated branches. All new vendor-specific model entries are proposed in `docs/catalogue-*.proposed.json` (following the pattern in [catalogue-gen-wan22.proposed.json](../catalogue-gen-wan22.proposed.json)) for owner review and signing via `scripts/sign-catalogue.ps1`.
2. **Store vs Personal gating by licence:**
   - **Microsoft Store build (commercial):** Only includes engines and models whose licences explicitly permit commercial use and redistribution (MIT, Apache-2.0, BSD-3-Clause, CC-BY-4.0, NVIDIA Open Model License / OpenMDW-1.1, and NVIDIA SDK Attachment A redistributables where all EULA conditions are met).
   - **Personal build (non-Store):** May additionally surface non-commercial research models (e.g., S-Lab License 1.0) or experimental paths (such as **ZLUDA** as **Personal opt-in** only, intersecting the EULA's output/reverse-engineering restriction (section 1.2 item 8)), always behind an explicit opt-in warning and never enabled by default.

---

## 3. CUDA Engine Builds & Redistributable Licensing

### 3.1 On-Demand Engine Flavours (NVIDIA PCs Only)

The base MSIX continues to bundle only Vulkan and CPU builds so AMD, Intel, and CPU-only users do not download ~0.6–1.0 GB of unused CUDA binaries. On NVIDIA PCs (compute capability `>= 6.1` for CUDA 12.x), PortalAIHost offers an opt-in, SHA-256-pinned download managed via `engine/flavours.json` inside the signed package:

| Component | Repository / Source | Licence | Delivery | Notes |
|---|---|---|---|---|
| `llama.cpp` (CUDA 12.x build) | [ggml-org/llama.cpp](https://github.com/ggml-org/llama.cpp) | **MIT** | On-demand download (NVIDIA only) | Vulkan remains default on non-NVIDIA and prior to opt-in. |
| `stable-diffusion.cpp` (CUDA 12.x build) | [leejet/stable-diffusion.cpp](https://github.com/leejet/stable-diffusion.cpp) | **MIT** | On-demand download (NVIDIA only) | Per-job process; falls back to Vulkan if CUDA init fails. |
| CUDA Runtime (`cudart`, `cuBLAS`, `cuBLASLt`) | [NVIDIA CUDA Toolkit](https://developer.nvidia.com/cuda-toolkit) | **NVIDIA CUDA Toolkit EULA (Attachment A)** | Shared on-demand download (NVIDIA only) | Stored once under `engines\cudart12\`; prepended to child `PATH`. |
| ComfyUI (CUDA path) | [Comfy-Org/ComfyUI](https://github.com/Comfy-Org/ComfyUI) | **GPL-3.0** | External user install via ComfyUI connector | **Never bundled** in closed-source MSIX due to GPL-3.0 copyleft; detected read-only via connector. |
| TensorRT-LLM (optional high-speed LLM backend) | [NVIDIA/TensorRT-LLM](https://github.com/NVIDIA/TensorRT-LLM) | **Apache-2.0** (source); **NVIDIA Software License Agreement** (TensorRT runtime / prebuilt binaries) | External / on-demand add-on (future phase) | Targets RTX 40 (FP8) and RTX 50 (NVFP4). |

### 3.2 NVIDIA CUDA Toolkit EULA — Redistributable Terms

Official links:
- **CUDA Toolkit EULA:** https://docs.nvidia.com/cuda/eula/index.html
- **Attachment A (Redistributable Components):** https://docs.nvidia.com/cuda/eula/index.html#attachment-a

Key obligations for distributing `cudart`, `cuBLAS`, and `cuBLASLt` with PortalAIHost:
1. **Binary form, unmodified:** Redistributable files listed in Attachment A may be distributed only in binary/object form, unmodified.
2. **Material additional functionality:** Must be distributed as part of a larger application (PortalAIHost) that provides material functionality beyond the CUDA libraries.
3. **End-user flow-down & notices:** End users must be bound by terms at least as protective of NVIDIA's IP as the CUDA EULA, and NVIDIA's copyright/licence notices must be included in `THIRD-PARTY-NOTICES.md` and shown before first CUDA download.
4. **Hardware restriction:** Licensed for execution on NVIDIA hardware only (see Section 5.1 for the EULA's output/reverse-engineering restriction (section 1.2 item 8)).

### 3.3 TensorRT / TensorRT-LLM and FP8 / NVFP4 Quantisation (RTX 40 & RTX 50)

- **TensorRT-LLM:** Open-source under **Apache-2.0** ([github.com/NVIDIA/TensorRT-LLM](https://github.com/NVIDIA/TensorRT-LLM)); underlying NVIDIA TensorRT runtime libraries and NGC containers are governed by the **NVIDIA Software License Agreement**.
- **RTX 40-Series (Ada Lovelace, Compute Capability 8.9):** Native hardware **FP8** Tensor Core execution for near-lossless 8-bit LLM and diffusion acceleration.
- **RTX 50-Series (Blackwell, Compute Capability 12.0+):** Native hardware **NVFP4** (4-bit floating-point) and **FP8** execution, roughly halving weight memory compared to FP8 while preserving accuracy better than naive INT4.
- **Catalogue integration:** Models offering FP8 or NVFP4 checkpoints declare `"min_compute_capability": "8.9"` (FP8) or `"12.0"` (NVFP4) under `requires` so older NVIDIA cards automatically fall back to GGUF Q4/Q8 via `llama.cpp` CUDA or Vulkan.

---

## 4. Full Category Matrix (NVIDIA vs AMD)

Every category in PortalAIHost has both an **NVIDIA-only / best-on-NVIDIA** row and an **AMD-only / ROCm / NPU** row. Universal Vulkan/CPU fallbacks remain available across all categories.

| Category | Vendor Path | Recommended Models / SDKs | Backend / Runtime | Licence & Source | Store vs Personal | Hardware Requirement |
|---|---|---|---|---|---|---|
| **1. Video** | **NVIDIA (Best/Only)** | **NVIDIA Cosmos** (World Foundation Models); Wan 2.2 / LTX in FP8 / NVFP4 | ComfyUI CUDA / PyTorch CUDA / TensorRT | Cosmos code: **Apache-2.0**; weights: **NVIDIA Open Model License** ([github.com/nvidia-cosmos](https://github.com/nvidia-cosmos), [huggingface.co/nvidia](https://huggingface.co/nvidia)) | **Store-eligible** (commercial use permitted; keep attribution) | NVIDIA 12–24+ GB VRAM (RTX 40/50 for FP8/NVFP4) |
| **1. Video** | **AMD (ROCm/Vulkan)** | Wan 2.2 A14B (Q4/Q8 two-expert), LTX via ComfyUI | `sd.cpp` Vulkan / HIP (`-DSD_HIPBLAS=ON`); ComfyUI PyTorch ROCm (`gfx1151`) | Wan 2.2: **Apache-2.0** ([huggingface.co/Wan-AI](https://huggingface.co/Wan-AI)); `sd.cpp`: **MIT** | **Store-eligible** (`sd.cpp` path); ComfyUI is external user install | AMD 12+ GB VRAM or Strix Halo unified memory (Large model mode) |
| **2. Image** | **NVIDIA (Best/Only)** | **NVIDIA Sana** (high-speed linear diffusion); FLUX / SDXL in FP8 / NVFP4 | ComfyUI CUDA / TensorRT / `sd.cpp` CUDA | Sana: **Apache-2.0** ([github.com/NVlabs/Sana](https://github.com/NVlabs/Sana), [huggingface.co/Efficient-Large-Model](https://huggingface.co/Efficient-Large-Model)) *(note: Gemma text encoder subject to Gemma Terms of Use)* | **Store-eligible** (verify Gemma flow-down notice at pin) | NVIDIA 8–16+ GB VRAM (RTX 40/50 for FP8/NVFP4) |
| **2. Image** | **AMD (ROCm/ONNX)** | FLUX / SDXL / SD 3.5 GGUF; **AMD-optimised ONNX** image pipelines (Amuse ecosystem) | `sd.cpp` Vulkan / HIP; ComfyUI PyTorch ROCm (`gfx1151`); ONNX DirectML | `sd.cpp`: **MIT**; AMD ONNX wrappers: **MIT** (base model licences vary — e.g., FLUX.1-dev is non-commercial) | **Per base model** (Apache-2.0/MIT in Store; FLUX.1-dev Personal only) | AMD RDNA 3 / RDNA 3.5 (`gfx1151`) 8+ GB VRAM |
| **3. Chat / LLM** | **NVIDIA (Best/Only)** | **NVIDIA Nemotron** family (Nano / Super); FP8 & NVFP4 quants of Qwen / Llama | `llama.cpp` CUDA 12.x; TensorRT-LLM (optional) | Nemotron weights: **NVIDIA Open Model License / OpenMDW-1.1** ([huggingface.co/nvidia](https://huggingface.co/nvidia)); `llama.cpp`: **MIT**; TensorRT-LLM: **Apache-2.0** | **Store-eligible** (commercial use permitted; keep notices) | NVIDIA 8+ GB VRAM (RTX 40 FP8 / RTX 50 NVFP4) |
| **3. Chat / LLM** | **AMD (ROCm/NPU)** | Qwen / Phi / Llama GGUF (up to Q8/FP16 in Large model mode); **AMD Ryzen AI Hybrid ONNX** (`amd/Phi-4-mini-instruct-onnx-ryzenai-*`, Qwen ONNX) | `llama.cpp` HIP (`gfx1151`) / Vulkan; **AMD Lemonade Server** + ONNX Runtime GenAI (hybrid NPU+iGPU) | `llama.cpp`: **MIT**; Lemonade: **Apache-2.0** ([github.com/lemonade-sdk/lemonade](https://github.com/lemonade-sdk/lemonade)); `onnxruntime-genai`: **MIT**; AMD ONNX wrappers: **MIT** + base model licence | **Store-eligible** (for MIT/Apache-2.0/permissive base models) | AMD ROCm GPU (`gfx1151` / `gfx1100`) or Ryzen AI XDNA 2 NPU |
| **4. Speech-to-Text (STT)** | **NVIDIA (Best/Only)** | **NVIDIA Canary** (multilingual ASR/translation); **NVIDIA Parakeet** (TDT/RNNT low-latency ASR) | NeMo / ONNX Runtime CUDA / TensorRT | Canary: **CC-BY-4.0** ([huggingface.co/nvidia](https://huggingface.co/nvidia)); Parakeet: **CC-BY-4.0** or **NVIDIA Open Model License** (check per checkpoint) | **Store-eligible** (commercial use allowed with CC-BY-4.0 attribution) | NVIDIA 4+ GB VRAM (CUDA) |
| **4. Speech-to-Text (STT)** | **AMD (NPU/ROCm)** | **AMD Whisper ONNX** (`Whisper-tiny`/`base` on NPU); `whisper.cpp` (Vulkan / HIP) | Ryzen AI XDNA 2 NPU via Lemonade / Vitis AI EP; `whisper.cpp` HIP/Vulkan | Whisper weights: **MIT**; `whisper.cpp`: **MIT**; Ryzen AI Software runtime: **AMD Software EULA** ([amd.com/eulas](https://www.amd.com/en/resources/support-articles/rest-pages/amd-software-eulas.html)) | **Store-eligible** (`whisper.cpp` Vulkan/HIP); NPU path requires user-installed Ryzen AI / NPU driver | AMD XDNA 2 NPU (low power) or Radeon Vulkan/HIP |
| **5. Text-to-Speech (TTS)** | **NVIDIA (Best/Only)** | **NVIDIA Magpie TTS** (`nvidia/magpie_tts_multilingual_357m`) | PyTorch CUDA / NeMo / ONNX CUDA | **NVIDIA Open Model License** ([huggingface.co/nvidia/magpie_tts_multilingual_357m](https://huggingface.co/nvidia/magpie_tts_multilingual_357m)) | **Store-eligible** (commercial use permitted; keep notices) | NVIDIA 4+ GB VRAM (CUDA) |
| **5. Text-to-Speech (TTS)** | **AMD (ROCm/DirectML)** | Kokoro-82M / Piper ONNX | ONNX Runtime DirectML / CPU; PyTorch ROCm (`gfx1151`) | Kokoro: **Apache-2.0**; Piper: **MIT** *(check individual voice licences)* | **Store-eligible** | Any AMD GPU (DirectML/ROCm) or CPU |
| **6. Upscaling** | **NVIDIA (Best/Only)** | **NVIDIA RTX Video SDK** (RTX Video Super Resolution & HDR); **SeedVR2** (3B/7B Best tier) | RTX Video SDK native DLL (`nvngx_vsr.dll`); PyTorch CUDA (SeedVR2) | RTX Video SDK: **NVIDIA RTX SDK EULA** (object-code integrated only, NVIDIA RTX only, no standalone redistribution, [developer.nvidia.com/rtx-video-sdk](https://developer.nvidia.com/rtx-video-sdk)); SeedVR2: **Apache-2.0** | **Store-eligible** (subject to RTX SDK EULA integration & attribution review) | NVIDIA RTX 20/30/40/50 (RTX Video); 12–24+ GB VRAM (SeedVR2) |
| **6. Upscaling** | **AMD (Native/DirectML)** | **AMD FidelityFX Super Resolution (FSR)**; Real-ESRGAN / SwinIR ONNX | **FidelityFX SDK** (DX12/Vulkan compute shaders); ONNX Runtime DirectML (`portal-upscale`) | FidelityFX SDK: **MIT** ([github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK](https://github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK)); Real-ESRGAN: **BSD-3-Clause**; SwinIR: **Apache-2.0** | **Store-eligible** | Any AMD DX12/Vulkan GPU |
| **7. Face Restore** | **NVIDIA (Best/Only)** | **GFPGAN v1.4** (CUDA/TensorRT accelerated); *CodeFormer (Personal/external only)* | ONNX Runtime CUDA / ComfyUI CUDA | GFPGAN: **Apache-2.0** ([github.com/TencentARC/GFPGAN](https://github.com/TencentARC/GFPGAN)); CodeFormer: **S-Lab License 1.0 (Non-Commercial)** | **GFPGAN: Store-eligible**; **CodeFormer: NEVER Store** (Personal / external ComfyUI only) | NVIDIA 4+ GB VRAM |
| **7. Face Restore** | **AMD (DirectML/ROCm)** | **GFPGAN v1.4** (ONNX DirectML or ComfyUI ROCm `gfx1151`) | ONNX Runtime DirectML / PyTorch ROCm | GFPGAN: **Apache-2.0** | **Store-eligible** | Any AMD DX12 GPU or ROCm `gfx1151` |
| **8. Live Video Effects** | **NVIDIA (Best/Only)** | **NVIDIA Broadcast / Maxine SDKs** (Video Effects, Audio Effects, AR SDK: background blur/removal, eye contact, studio voice, auto-frame) | Maxine native SDK runtime (integrated object code) | **NVIDIA Software License Agreement for SDKs** ([developer.nvidia.com/maxine](https://developer.nvidia.com/maxine)): object-code integrated only, material additional functionality, exclusive access, NVIDIA RTX only, attribution required, no critical applications | **Store-eligible** (requires owner EULA sign-off & NVIDIA branding compliance; never standalone) | NVIDIA GeForce RTX / RTX Ada / RTX Blackwell |
| **8. Live Video Effects** | **AMD (NPU/DirectML)** | Lightweight ONNX background segmentation (MODNet/RMBG-class), RNNoise / DeepFilterNet audio denoise | **Ryzen AI XDNA 2 NPU** (Vitis AI EP) or ONNX Runtime DirectML | ONNX Runtime: **MIT**; RNNoise: **BSD-3-Clause** *(verify individual segmentation model licence at pin; exclude NC models)* | **Store-eligible** (permissive models only) | AMD XDNA 2 NPU (preferred for always-on low power) or DX12 iGPU |
| **9. Vision (VLM / Detection)** | **NVIDIA (Best/Only)** | **NVIDIA Nemotron VL** (`Nemotron Nano VL` / `Nemotron-3.5-Super-VL`) | TensorRT-LLM / `llama.cpp` CUDA (mmproj) | **NVIDIA Open Model License / OpenMDW-1.1** ([huggingface.co/nvidia](https://huggingface.co/nvidia)) | **Store-eligible** (commercial use permitted; keep notices) | NVIDIA 8–24+ GB VRAM |
| **9. Vision (VLM / Detection)** | **AMD (ROCm/NPU)** | Qwen2.5-VL / Llama-Vision via `llama.cpp` HIP/Vulkan; **Always-on detectors** (YOLO-class / cat detector) on NPU | `llama.cpp` HIP (`gfx1151`) / Vulkan; **Ryzen AI XDNA 2 NPU** (Vitis AI EP / ONNX) | `llama.cpp`: **MIT**; Qwen2.5-VL: **Apache-2.0** (most sizes; verify per checkpoint); detector model must be Apache-2.0/MIT (avoid AGPL Ultralytics weights in Store) | **Store-eligible** (Apache-2.0/MIT models only) | AMD ROCm GPU for VLM; XDNA 2 NPU for continuous low-power detection |

---

## 5. AMD Optimisation & CUDA-on-AMD

### 5.1 NVIDIA CUDA EULA Output/Reverse-Engineering Restriction (Section 1.2 Item 8) & CUDA-on-AMD Analysis

#### Verified NVIDIA CUDA EULA Clause
The **NVIDIA CUDA Toolkit End User License Agreement** ([docs.nvidia.com/cuda/eula/index.html](https://docs.nvidia.com/cuda/eula/index.html)) sets out **the EULA's output/reverse-engineering restriction (section 1.2 item 8)**:

> **"You may not reverse engineer, decompile or disassemble any portion of the output generated using SDK elements for the purpose of translating such output artifacts to target a non-NVIDIA platform."**

#### Evaluation of CUDA-on-AMD Options

| Tool | Mechanism | Current Status (2026) | Licence & Source | Legal Risk vs CUDA EULA | PortalAIHost Policy |
|---|---|---|---|---|---|
| **ZLUDA** (`vosen/ZLUDA`) | Binary/PTX runtime compatibility layer running unmodified CUDA binaries on AMD GPUs (via ROCm/HIP). | Active independent hobby project (AMD corporate funding ended; codebase rewritten cleanly; **ZLUDA 6** released June 2026 adding 32-bit PhysX & Blender texture support, ROCm 7 integration). | Dual **Apache-2.0 OR MIT** ([github.com/vosen/ZLUDA](https://github.com/vosen/ZLUDA)) | **HIGH RISK.** Converting compiled CUDA artifacts at runtime to run on AMD directly intersects the EULA's output/reverse-engineering restriction (section 1.2 item 8) above. | **Personal opt-in ONLY. NEVER in Microsoft Store.** Must be off by default, opt-in behind an explicit warning dialog, and clearly labelled **"Experimental — Personal Opt-In Only (Not for Commercial / Store Use)"**. |
| **SCALE** (Spectral Compute) | Clean-room CUDA C++ compiler toolchain (`nvcc` drop-in) compiling CUDA source directly to native AMD machine code + CUDA-X API replacements. | Active commercial company ($6M funding late 2025); targets **AMD Instinct CDNA 3/4** (MI300/MI350) and NVIDIA; expanding to PyTorch/vLLM. | **Proprietary** ([scale-lang.com](https://scale-lang.com/)). Free for non-commercial/academic only; commercial licensing required for enterprise/CSP. | Lower EULA conflict (compiles source directly without NVIDIA `nvcc` output), **but** proprietary commercial licence & datacentre-only GPU focus. | **Not adopted.** Does not target consumer Windows RDNA 3.5 (`gfx1151`) and cannot be redistributed in Store or Personal desktop builds (`ASSUMPTION`: revisit only if Spectral Compute releases a consumer Windows SDK with redistributable desktop terms). |
| **HIPIFY / HIP Ports** (`ROCm/HIPIFY`, `ROCm/hipify_torch`) | Build-time source-to-source conversion (`hipify-clang`, `hipify-perl`, Python regex) converting open-source CUDA C++ source into portable HIP C++ source. | Mature, actively maintained by AMD as part of ROCm. | **MIT License** ([github.com/ROCm/HIPIFY](https://github.com/ROCm/HIPIFY), [github.com/ROCm/hipify_torch](https://github.com/ROCm/hipify_torch)) | **LOW / CLEAN.** Operates on open-source C++ source code before compilation; does not reverse-engineer or convert NVIDIA SDK binary output under the EULA's output/reverse-engineering restriction (section 1.2 item 8). | **Allowed (Store & Personal)** when compiling open-source engines from source, though **native upstream ROCm/HIP builds are preferred**. |

### 5.2 Native AMD Stack (Preferred Over CUDA-on-AMD Binary Compatibility)

Native AMD execution is strictly preferred over any binary compatibility layer restricted by the EULA's output/reverse-engineering restriction (section 1.2 item 8) for performance, stability, and legal clarity:

1. **`llama.cpp` and `stable-diffusion.cpp` via AMD HIP SDK on Windows:**
   - Both engines are **MIT-licensed** and support native HIP/hipBLAS compilation on Windows (`-DGGML_HIP=ON` for `llama.cpp`, `-DSD_HIPBLAS=ON` for `stable-diffusion.cpp`) with `-DAMDGPU_TARGETS="gfx1151;gfx1100"`.
   - Delivery mirrors CUDA: Vulkan stays the zero-download default in the MSIX; HIP flavours download on demand on supported AMD GPUs (e.g., Strix Halo `gfx1151`, RDNA 3 `gfx1100`).
   - Note: Older AMD cards not on AMD's Windows HIP support matrix (e.g., RX 6600 `gfx1032`) stay on Vulkan.

2. **PyTorch ROCm on Windows for ComfyUI — Strix Halo (`gfx1151`) Status:**
   - **Verified finding:** Standard PyTorch ROCm wheels (`download.pytorch.org`) historically targeted `gfx1100` (RDNA 3) and fail on Strix Halo (`gfx1151`, RDNA 3.5 / Radeon 8060S) with `RuntimeError: No HIP GPUs are available` or `HIP error: invalid device function`.
   - **Working Windows path:** Native Windows ComfyUI on `gfx1151` works using **`gfx1151`-specific PyTorch and ROCm wheels** from AMD's dedicated index (`https://rocm.nightlies.amd.com/v2/gfx1151/` / AMD's "TheRock" modular wheel builds) in a Python 3.11/3.12 virtual environment (`uv` recommended), with BIOS UMA frame buffer left low/dynamic (e.g., 512 MB) so Windows GTT/TTM allocates from the full unified LPDDR5x pool.
   - **Known Windows `gfx1151` caveats:**
     - Concurrent heavy browser/GPU usage alongside large diffusion or LLM jobs can trigger Windows TDR driver timeouts.
     - Windows **Smart App Control** can block unsigned wheel DLLs (must be surfaced clearly in Host diagnostics).
   - PortalAIHost's ComfyUI connector detects an existing user-installed `gfx1151` ROCm ComfyUI instance read-only without modifying its venv or files.

3. **ROCm on Linux (Planned Linux Host):**
   - **ROCm 7.x+ (`7.1`/`7.2`+)** includes explicit `gfx1151` target packages and prebuilt `llama.cpp` binaries via `repo.radeon.com`.
   - Requires a modern Linux kernel (**6.18+** or updated HWE) to avoid early `amdgpu` VGPR/firmware hang bugs on Strix Halo.
   - **`llama.cpp` HIP is mature and preferred** over PyTorch/vLLM on Linux `gfx1151` (vLLM + Flash Attention still hits occasional eager-mode fallbacks or hangs on consumer APUs).

4. **Vulkan vs HIP Per-Model Selection:**
   - Settings exposes per-engine backend preference: `Auto`, `AMD ROCm (HIP)`, `Vulkan`, `CPU` (and `NVIDIA CUDA` on NVIDIA PCs).
   - `Auto` selects per model/family based on real measured data in `docs/benchmarks/amd.md` (Section 6.2), with automatic one-shot fallback to Vulkan if a HIP process fails to initialise.

### 5.3 Ryzen AI NPU (XDNA 2 on Strix Halo)

Strix Halo pairs the Radeon 8060S iGPU with an **AMD XDNA 2 NPU**. PortalAIHost uses the NPU in two distinct roles:

1. **Hybrid NPU + iGPU Chat & Speech (via Lemonade / ONNX Runtime GenAI):**
   - **AMD Lemonade Server** ([github.com/lemonade-sdk/lemonade](https://github.com/lemonade-sdk/lemonade), **Apache-2.0**, OpenAI-compatible API at `http://localhost:13305/v1`) and **ONNX Runtime GenAI** ([github.com/microsoft/onnxruntime-genai](https://github.com/microsoft/onnxruntime-genai), **MIT**) support hybrid execution on Ryzen AI PCs: the **XDNA 2 NPU** accelerates prompt prefill (cutting Time-to-First-Token) while the **iGPU** handles token decode.
   - PortalAIHost can connect to a local Lemonade server as an optional external OpenAI-compatible provider (zero bundling of AMD's proprietary Ryzen AI Software installer, which is governed by the [AMD Software EULA](https://www.amd.com/en/resources/support-articles/rest-pages/amd-software-eulas.html)).
   - Supports AMD's hybrid ONNX LLM packages and Whisper ONNX STT models.

2. **Always-On Low-Power Background Jobs (NPU-Only):**
   - Small, continuous workloads — **wake-word detection**, **continuous camera object/cat detection**, and **background voice activity / denoise** — are routed exclusively to the **XDNA 2 NPU** via ONNX Runtime + Vitis AI Execution Provider.
   - Keeping these jobs on the NPU leaves the Radeon 8060S iGPU idle, cutting fan noise, heat, and battery/wall power draw during 24/7 operation.

### 5.4 AMD-Specific Tools and Models

| Item | Description | Licence & Source | PortalAIHost Integration |
|---|---|---|---|
| **Amuse** (TensorStack / AMD) | .NET + ONNX Runtime desktop studio for image/video/audio generation on AMD hardware. | Source code: **Apache-2.0** ([tensorstack.ai](https://tensorstack.ai/)); official prebuilt binaries: **Amuse License** ([amuse-ai.com](https://amuse-ai.com/)). Individual downloaded models carry their own upstream licences. | Do **not** bundle Amuse binaries. Optional read-only model-folder discovery in a future pass (`ASSUMPTION`: exact on-disk cache layout of Amuse v3+ to be verified before implementation). |
| **AMD-Optimised ONNX Models on Hugging Face** | Pre-quantised (AMD Quark: AWQ/GPTQ, UINT4 weights, BFP16 activations) Phi-3.5/Phi-4-mini, Qwen2.5/Qwen3, Llama-3.x, and Whisper ONNX models for Ryzen AI hybrid/NPU execution. | Dual-layer: AMD packaging/scripts **MIT** ([huggingface.co/amd](https://huggingface.co/amd)); **base model retains upstream licence** (e.g., Microsoft Phi, Tongyi Qianwen, Meta Llama). | Catalogue entries check **both** layers; only commercially clean base models enter the Store catalogue. |
| **AMD FidelityFX Super Resolution (FSR)** | GPU-accelerated spatial and temporal upscaling shaders (FSR 1/2/3+ via FidelityFX SDK). | **MIT License** ([github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK](https://github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK)). | **Store-eligible.** Complements ONNX DirectML Real-ESRGAN as a very fast, low-overhead real-time/video upscale option on AMD (and cross-vendor DX12/Vulkan) GPUs. |

### 5.5 Unified Memory ("Large Model Mode")

Building directly on the merged `fleet/portalaihost-unified-memory-vram` work (`GpuProfile.IsUnifiedMemory`, `GpuProfile.EffectiveVramBytes = VramBytes + SharedMemoryBytes` in `ModelsAndHardware.cs`):

- **Trigger:** Shown in **Settings > Hardware** on unified-memory PCs with `>= 64 GB` total system RAM (such as 96–128 GB AMD Strix Halo systems).
- **Behaviour when enabled:**
  - Exposes `"large_model_mode": true` and effective shared pool budget in `/v1/hardware`.
  - Unlocks high-precision Q8/FP16 LLM tiers (e.g., 32B–70B+ LLMs) and large two-expert video models (e.g., Wan 2.2 A14B Q8) in the catalogue fit-checker.
  - Enforces a configurable **OS memory reserve** (default `16 GB`, user-adjustable `8–32 GB`) so Windows and desktop apps remain responsive and avoid system-wide OOM freezes.
  - Displays a one-time setup tip recommending dynamic BIOS UMA allocation (rather than a small static carve-out) so Vulkan/HIP can draw from the full GTT/shared pool.

---

## 6. Test & Benchmark Plan

### 6.1 NVIDIA Test Plan (Mandatory Gate — Never Ship Untested)

Because the owner's development PC is AMD (Strix Halo), **every NVIDIA-only code path and catalogue entry MUST be marked `UNTESTED` in specs, release notes, and UI metadata until executed on real NVIDIA hardware.**

**Test environments (at least one required before removing `UNTESTED`):**
1. Dedicated local NVIDIA test machine (Windows 11 x64, RTX 40-series or RTX 50-series), **or**
2. Short-lived cloud GPU VM (Windows Server/11 or Linux for Linux Host; e.g., RTX 4090 / RTX 5090 / L40S instance) running the exact release MSIX and automated test harness.

**Mandatory NVIDIA verification checklist (real run required):**
- [ ] DXGI (`0x10DE`) + NVML (`nvml.dll`) probe reports accurate driver version, CUDA driver version, compute capability, and dedicated VRAM.
- [ ] Hardware-aware catalogue enables `nvidia-cuda` entries on NVIDIA PC and greys them out with accurate tooltips on the AMD reference PC.
- [ ] On-demand download of `cudart12` + `llama-cuda12` + `sd-cuda12`: consent dialog, EULA notice, SHA-256 verification, staging rename, Smart App Control behaviour, and clean fallback to Vulkan on forced failure.
- [ ] Real inference run: `llama.cpp` CUDA (including Nemotron), `sd.cpp` CUDA, and ComfyUI CUDA (Sana / Cosmos).
- [ ] RTX 40 FP8 (`cc 8.9`) and RTX 50 NVFP4 (`cc 12.0+`) gate and inference verification (if hardware available; otherwise keep NVFP4 marked `UNTESTED`).
- [ ] RTX Video SDK and Maxine/Broadcast SDK integration check (object-code loading, attribution display, graceful disable on non-RTX hardware).
- [ ] Logged raw output archived in `docs/benchmarks/nvidia.md` (future file, created only with real measurements).

### 6.2 AMD Reference Benchmark Template (`docs/benchmarks/amd.md`)

The owner's AMD PC (Strix Halo / Radeon 8060S + XDNA 2 NPU) is the reference AMD test machine. When implementation begins, real measurements will be recorded in `docs/benchmarks/amd.md` using the template below. **Rule: real measured numbers only — never commit estimates or placeholder numbers as benchmark results.**

```markdown
# AMD Reference Benchmarks

## Machine & Environment
- **CPU / APU:** <exact model, e.g., AMD Ryzen AI Max+ 395 (Strix Halo)>
- **GPU / Target:** <e.g., AMD Radeon 8060S (gfx1151)>
- **NPU:** <e.g., AMD XDNA 2 NPU, driver version>
- **RAM / BIOS UMA Setting:** <e.g., 128 GB LPDDR5x, UMA dynamic / 512 MB>
- **OS & Driver:** <Windows 11 build, Adrenalin version, HIP SDK / ROCm version>
- **Date:** <YYYY-MM-DD>

## 1. Chat / LLM (Vulkan vs HIP vs NPU Hybrid)
| Model & Quant | Backend | Large Model Mode | Prompt Prefill (tok/s) | Decode (tok/s) | TTFT (ms) | Peak Mem (GB) | Package Power (W) | Notes |
|---|---|---|---|---|---|---|---|---|

## 2. Image & Video Generation (Vulkan vs HIP vs ComfyUI ROCm gfx1151)
| Model & Quant | Resolution / Frames | Backend | Total Time (s) | s/step or s/frame | Peak Mem (GB) | Notes |
|---|---|---|---|---|---|---|

## 3. Speech, Upscaling & Always-On NPU Jobs
| Workload & Model | Backend (NPU / DirectML / HIP / Vulkan) | Latency / RTF / FPS | GPU Util (%) | NPU Util (%) | Package Power (W) | Notes |
|---|---|---|---|---|---|---|
```

---

## 7. Feedback & Learning

In line with Portal Apps' local-first feedback policy:

1. **Local-first self-improvement (on-device, default):**
   - PortalAIHost records per-machine measured throughput and stability outcomes (e.g., *"Model X on HIP hit a driver timeout → auto-prefer Vulkan for Model X on this driver"*, or per-model `tok/s` / `s/frame` used to improve time estimates).
   - Users can trigger **"Report backend issue / switch backend"** directly from a failed or slow job card; the correction immediately updates the local preference table for that model and hardware fingerprint.
   - All local learning data is stored inside the Host's own data root and is **viewable and clearable** in **Settings > Feedback & learning**.
2. **Opt-in developer loop:**
   - Strictly opt-in. Sends only anonymised hardware compatibility telemetry (GPU vendor/model, driver version, ROCm/CUDA/NPU version, backend pass/fail code, coarse speed bucket) so future catalogue defaults improve across GPU families.
   - **Never** sends prompts, generated images/videos, audio, documents, or file paths unless the user explicitly ticks *"Include this example"* on a single item.

---

## 8. Open Decisions & Assumptions

1. **`ASSUMPTION` — XDNA 2 NPU enumeration on Windows:** Exact DXGI MCDM / SetupAPI device class filter for detecting AMD XDNA 2 NPU and driver version without elevated privileges will be verified directly on the owner's Strix Halo PC during implementation.
2. **`ASSUMPTION` — Amuse v3+ model cache layout:** Read-only model discovery for Amuse is deferred until its exact on-disk folder structure and manifest format are inspected on a real install.
3. **`ASSUMPTION` — Spectral Compute SCALE consumer support:** SCALE currently targets datacentre AMD Instinct (CDNA 3/4) under proprietary terms; assumed out of scope for consumer Windows RDNA 3.5 unless Spectral Compute ships a redistributable desktop SDK.
4. **Owner sign-off required before Store shipping:**
   - Confirm NVIDIA CUDA Toolkit EULA Attachment A, RTX Video SDK EULA, and Maxine/Broadcast SDK EULA flow-down text and attribution placement for the Store listing and `THIRD-PARTY-NOTICES.md`.
   - Confirm whether `docs/catalogue-gpu-vendors.proposed.json` entries should be split into separate Store and Personal signed catalogues or filtered at runtime from one signed catalogue carrying a `distribution: "store" | "personal"` flag.
