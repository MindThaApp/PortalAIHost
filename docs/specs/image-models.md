# PortalAIHost Image Model Line-Up Specification

Status: Research specification (design only — signed `catalogue/catalogue-gen.json` untouched).
Date: 2026-12-07.
Related: [hardware-backends-and-upscaling.md](../hardware-backends-and-upscaling.md), [media-and-agents-plan.md](../media-and-agents-plan.md), [catalogue-gen-images.proposed.json](../catalogue-gen-images.proposed.json).

> **Verification note:** Licences, parameter counts, file sizes, VRAM ranges, and runtime support below are compiled from official Hugging Face model cards, GitHub repositories, and `LICENSE` files. Any figure or runtime behaviour not yet measured on the owner's AMD RX 6600 (8 GB VRAM, RDNA 2) test machine is marked `ASSUMPTION`.

---

## 1. Current State in PortalAIHost

Inspection of the current repository (`origin/main`) confirms:

- **Signed catalogue (`catalogue/catalogue-gen.json`):** Contains only **one** image model: `sd-1.5` (`Comfy-Org/stable-diffusion-v1-5-archive`, `v1-5-pruned-emaonly-fp16.safetensors`, 2.13 GB, `CreativeML-OpenRAIL-M`). All other generation entries are Wan 2.1/2.2 video models and Qwen3-VL vision-chat models.
- **Pinned `sd.cpp` runtime (`engine/sdcpp.lock.json`):** `leejet/stable-diffusion.cpp` release `master-1142-908965d` (`sd-master-908965d-bin-win-vulkan-x64.zip`, MIT). Runs on AMD, NVIDIA, and Intel GPUs via Vulkan and falls back to CPU (`--backend cpu`).
- **Engine CLI builder (`src/Portal.AiHost.Engine/SdCppArgs.cs` & `src/Portal.AiHost.Models/Abstractions/Generation.cs`):**
  - `SdCppArgs.Supports(family, "image")` currently accepts five families: `sd1.5`, `sd2`, `sdxl`, `sd3`, and `flux`.
  - `SdCppFlags.Table` maps `-m`, `--diffusion-model`, `--high-noise-diffusion-model`, `--clip_l`, `--clip_g`, `--t5xxl`, `--vae`, `--clip_vision`, `-i`, `--strength`, and `--mask`.
  - `SdCppFlags.Table` does **not** yet map `--llm` / `--llm_vision` (required by upstream `sd.cpp` for LLM-backed text encoders such as Qwen3-4B, Qwen2.5-VL, and Mistral-Small), and `GenerationFamilies` does not yet include `flux2`, `qwen-image`, `z-image`, `chroma`, or `hidream`.
- **ComfyUI backend connector:** Already merged into `PortalAIHost`, providing an immediate execution path for architectures that `SdCppArgs.cs` does not yet wire or that require multi-node workflows.

---

## 2. Licence Classification Rules

Every candidate model is placed into one of three tiers before entering any catalogue:

| Tier | Criteria | Where It May Ship |
|---|---|---|
| **Store-safe** | Permissive commercial licence on the Store allow-list (`Apache-2.0`, `MIT`, `BSD-3-Clause`, `CreativeML-OpenRAIL++-M` with no revenue cap or territory ban, and no uncensored/adult-only classification). All required companion encoders/VAEs must also be on the Store allow-list (notices recorded in `THIRD-PARTY-NOTICES.md`). | Microsoft Store & Personal builds |
| **Personal-only** | Non-commercial weights (`FLUX Non-Commercial License`, `CC BY-NC-SA 4.0`, `CC BY-NC-ND 4.0`, `CC BY-NC 4.0`, `S-Lab License 1.0`), revenue-capped commercial licences (`Stability AI Community License` — USD \$1M annual revenue cap), licences with hosting/API carve-outs requiring extra review (`CreativeML-OpenRAIL-M` + paid-API prohibition), or **uncensored / adult-only** weights (e.g., **Chroma**, hidden behind an off-by-default adult toggle). | Personal / local power-user builds only (excluded from Store catalogue) |
| **UK-excluded (`NOT LICENSED FOR UK USE`)** | Explicit territorial exclusion covering the United Kingdom (e.g., Tencent Hunyuan Community License excludes EU, UK, and South Korea). | **Excluded from BOTH Store and Personal catalogues** |

---

## 3. Critical Legal Finding: HunyuanImage UK Territory Verdict

**Verdict: `NOT LICENSED FOR UK USE` — EXCLUDE FROM BOTH STORE AND PERSONAL CATALOGUES.**

- **Models checked:** `tencent/HunyuanImage-2.1` ([HF](https://huggingface.co/tencent/HunyuanImage-2.1)), `tencent/HunyuanImage-3.0` ([HF](https://huggingface.co/tencent/HunyuanImage-3.0)), and GitHub (`Tencent-Hunyuan/HunyuanImage-2.1`).
- **Licence:** Tencent Hunyuan Community License Agreement ([LICENSE](https://huggingface.co/tencent/HunyuanImage-2.1/blob/main/LICENSE.txt)).
- **Binding territorial exclusion clause:**
  > *"THIS LICENSE AGREEMENT DOES NOT APPLY IN THE EUROPEAN UNION, UNITED KINGDOM AND SOUTH KOREA AND IS EXPRESSLY LIMITED TO THE TERRITORY, AS DEFINED BELOW."*
- **Impact:** Individuals and entities in the UK, EU, and South Korea receive **no licence grant** to download, run, modify, distribute, or display outputs from HunyuanImage-2.1 or HunyuanImage-3.0 under the community licence.
- **Policy decision:** Mark all HunyuanImage models **`NOT LICENSED FOR UK USE`**. Do not add them to Store or Personal catalogues, and do not add them to `*.proposed.json`.

---

## 4. Researched Model Line-Up

### 4.1 Master Comparison Table

*Sizes show diffusion/transformer weights plus required companion encoders/VAE where split. VRAM figures assume 1024×1024 generation unless noted; figures marked `ASSUMPTION` are planner estimates not yet measured on the owner's RX 6600 (8 GB).*

| Model / Variant | Official Source & Licence | Store vs Personal | Params | Full Size (BF16/FP16) | Quantised Size (GGUF / FP8) | VRAM / RAM Needs | AMD Status (Vulkan / ROCm) | Fast / Turbo Variant | Edit / Inpaint Variant | Routing (Today -> Target) |
|---|---|---|---|---|---|---|---|---|---|---|
| **FLUX.2 [klein] 4B** (Distilled & Base) | [black-forest-labs/FLUX.2-klein-4B](https://huggingface.co/black-forest-labs/FLUX.2-klein-4B) · `Apache-2.0` | **Store-safe** | 4B DiT + Qwen3-4B TE | ~7.75 GB DiT + ~8.05 GB TE + 0.34 GB VAE | Q4_K_M: ~2.6 GB DiT + ~2.5 GB Qwen3-4B + 0.34 GB VAE (~5.5 GB total); Q8_0: ~4.3 GB DiT | **6–8 GB VRAM** (Q4_K_M) / 12 GB (BF16); 16 GB RAM `ASSUMPTION` | `sd.cpp` Vulkan (all AMD incl. RX 6600); ComfyUI ROCm (RDNA 3/3.5/4) | Distilled 4-step sub-second variant is default | Multi-reference editing built into FLUX.2 family | ComfyUI today -> **`sd.cpp`** (once `--llm` added) |
| **FLUX.2 [klein] 9B** (Distilled, Base, KV) | [black-forest-labs/FLUX.2-klein-9B](https://huggingface.co/black-forest-labs/FLUX.2-klein-9B) · `FLUX Non-Commercial` | **Personal-only** | 9B DiT | ~18 GB DiT | FP8: ~9.5 GB DiT; GGUF Q4/Q8 community quants | **14–16 GB VRAM** (FP8/Q4) / 20–29 GB (BF16); 32 GB RAM `ASSUMPTION` | `sd.cpp` Vulkan; ComfyUI ROCm (RDNA 3+) | Distilled 4-step & KV-cached variants | Multi-reference editing | ComfyUI today -> **`sd.cpp`** (once `--llm` added) |
| **FLUX.2 [dev]** | [black-forest-labs/FLUX.2-dev](https://huggingface.co/black-forest-labs/FLUX.2-dev) · `FLUX Non-Commercial` | **Personal-only** | 32B DiT + Mistral-Small 24B TE | ~64 GB DiT + ~48 GB TE | Q4_K_M: ~20.1 GB DiT + ~14.3 GB TE (~35 GB total); FP8 TE ~14–18 GB | **24 GB VRAM** w/ aggressive CPU offload + 48–64 GB RAM `ASSUMPTION` | `sd.cpp` Vulkan (heavy streaming); ComfyUI ROCm (24 GB+ RDNA 3/4) | No official tiny turbo (use Klein) | Native multi-reference editing | **ComfyUI** (recommended) / `sd.cpp` after `--llm` |
| **FLUX.1 [schnell]** | [black-forest-labs/FLUX.1-schnell](https://huggingface.co/black-forest-labs/FLUX.1-schnell) · `Apache-2.0` | **Store-safe** | 12B DiT + T5-XXL + CLIP-L | ~23.8 GB DiT + ~9.8 GB T5 | Q4_K_M: ~6.9–7.0 GB DiT + ~3.6 GB T5 Q4 + 0.34 GB VAE; FP8: ~11.9 GB DiT | **8 GB VRAM** (Q4_K_M w/ CPU offload) / 12–16 GB comfortable; 16–32 GB RAM | **Works on `sd.cpp` Vulkan today** (AMD RX 6600+) | Native 4-step distilled | Img2img via `-i` + `--strength` | **`sd.cpp` today** |
| **FLUX.1 [dev]** | [black-forest-labs/FLUX.1-dev](https://huggingface.co/black-forest-labs/FLUX.1-dev) · `FLUX.1-dev Non-Commercial` | **Personal-only** | 12B DiT + T5-XXL + CLIP-L | ~23.8 GB DiT | Q4_K_M: ~6.9–7.0 GB DiT; Q8_0: ~12.7 GB; FP8: ~11.9 GB | **8–12 GB VRAM** (Q4_K_M w/ offload) / 16 GB (FP8); 24–32 GB RAM | **Works on `sd.cpp` Vulkan today** | Community Hyper-FLUX / Turbo LoRAs (8-step) | `FLUX.1-Fill-dev` (inpaint/outpaint, same NC licence) | **`sd.cpp` today** (ComfyUI for LoRA/ControlNet stacks) |
| **FLUX.1 [Kontext-dev]** | [black-forest-labs/FLUX.1-Kontext-dev](https://huggingface.co/black-forest-labs/FLUX.1-Kontext-dev) · `FLUX.1-dev Non-Commercial` | **Personal-only** | 12B DiT | ~23.8 GB DiT | Q4_K_M: ~6.9–7.0 GB DiT; FP8: ~11.2–11.9 GB | **8–12 GB VRAM** (Q4_K_M w/ offload) / 16 GB (FP8); 24–32 GB RAM | `sd.cpp` Vulkan (upstream supported); ComfyUI ROCm | Community Turbo LoRAs | Purpose-built instruction-based image editing | ComfyUI today -> `sd.cpp` (verify Kontext ref-image flag) |
| **Qwen-Image / Qwen-Image-2512** | [Qwen/Qwen-Image-2512](https://huggingface.co/Qwen/Qwen-Image-2512) · `Apache-2.0` | **Store-safe** | 20B DiT + Qwen2.5-VL TE | ~40 GB DiT + ~15 GB TE | Q4_K_M: ~13.1–13.9 GB DiT + ~7.7–9.4 GB FP8 TE (or Q4 GGUF TE); FP8 DiT: ~20.4 GB | **12–16 GB VRAM** (Q4_K_M w/ offload) / 24 GB (FP8); 32 GB RAM (8 GB possible w/ heavy offload `ASSUMPTION`) | `sd.cpp` Vulkan (upstream supported); ComfyUI ROCm (RDNA 3+) | `Qwen-Image-Lightning` 4-step / 8-step LoRAs (~810 MB, Apache-2.0) | See `Qwen-Image-Edit-2511` below | ComfyUI today -> **`sd.cpp`** (once `--llm` added) |
| **Qwen-Image-Edit / Edit-2511** | [Qwen/Qwen-Image-Edit-2511](https://huggingface.co/Qwen/Qwen-Image-Edit-2511) · `Apache-2.0` | **Store-safe** | 20B DiT + Qwen2.5-VL TE | ~40 GB DiT | Q4_K_M: ~13.1–13.9 GB DiT; FP8: ~20.4–20.5 GB (shares TE & VAE with Qwen-Image) | **12–16 GB VRAM** (Q4_K_M w/ offload) / 24 GB (FP8); 32 GB RAM | `sd.cpp` Vulkan (upstream supported); ComfyUI ROCm | `Qwen-Image-Lightning` Edit LoRAs (4/8-step) | Native single & multi-image instruction editing, 3D angle & identity consistency | **ComfyUI** today (multi-ref) -> `sd.cpp` for single-ref |
| **SDXL 1.0 Base** | [stabilityai/stable-diffusion-xl-base-1.0](https://huggingface.co/stabilityai/stable-diffusion-xl-base-1.0) · `CreativeML-OpenRAIL++-M` | **Store-safe** | 3.5B UNet + dual CLIP | ~6.94 GB (FP16 checkpoint) | FP16 single file ~6.5–6.9 GB (GGUF rarely needed) | **6–8 GB VRAM** (FP16); 16 GB RAM | **Works on `sd.cpp` Vulkan today** (fast on RX 6600) | `SDXL-Lightning` (2/4/8-step, Open RAIL++-M) | SDXL Inpainting checkpoints + `-i`/`--mask` | **`sd.cpp` today** |
| **SDXL Finetunes (RealVisXL V5.0 / V4.0 & DreamShaper XL)** | [RealVisXL V5.0](https://huggingface.co/SG161222/RealVisXL_V5.0), [RealVisXL V5.0 Lightning](https://huggingface.co/SG161222/RealVisXL_V5.0_Lightning), [DreamShaper XL](https://huggingface.co/Lykon/dreamshaper-xl-1-0) · `CreativeML-OpenRAIL++-M` (`openrail++`) | **Store-compatible licence** *(note: RealVisXL card flags SFW+NSFW capability; prefer Apache-2.0 Default Trio in Store)* | 3.5B | ~6.5–6.9 GB (FP16) | FP16 ~6.5 GB | **6–8 GB VRAM**; 16 GB RAM | **Works on `sd.cpp` Vulkan today** | `RealVisXL V5.0 Lightning` (5 steps) | SDXL base inpainting or `Qwen-Image-Edit-2511` | **`sd.cpp` today** |
| **Juggernaut Family** (XL v9, X v10, XI v11, Flux, Z-Image) | [Juggernaut XL v9](https://huggingface.co/RunDiffusion/Juggernaut-XL-v9) (`CreativeML-OpenRAIL-M` + no paid API), [Juggernaut XI v11](https://huggingface.co/RunDiffusion/Juggernaut-XI-v11) (`CC BY-NC-ND 4.0`, gated), [Juggernaut Pro Flux](https://www.rundiffusion.com/juggernaut-pro-flux) (hosted only) — see **§4.3** | **Personal-first / Variant-dependent** *(XI & Z-Image: **Personal-only**; Pro Flux: **Excluded**; XL v9/X: local desktop OK, no paid API — keep out of default Store trio)* | 3.5B (XL) / 12B (Flux) | ~6.5–6.9 GB (XL FP16) | FP16 ~6.5 GB (XL) | **6–8 GB VRAM** (XL); 16 GB RAM | **Works on `sd.cpp` Vulkan today** (XL v9/X) | `Juggernaut XL Lightning` (`RAIL-M`), `Juggernaut XI Lightning` (`NC-ND`) | SDXL workflow | **`sd.cpp` today** (XL v9/X/XI) |
| **SD 3.5 (Large, Large Turbo, Medium)** | [stabilityai/stable-diffusion-3.5-large](https://huggingface.co/stabilityai/stable-diffusion-3.5-large), [large-turbo](https://huggingface.co/stabilityai/stable-diffusion-3.5-large-turbo), [medium](https://huggingface.co/stabilityai/stable-diffusion-3.5-medium) · `Stability AI Community License` | **Personal-only** *(USD \$1M annual revenue cap; see §4.4)* | 8.1B (Large/Turbo), 2.5B (Medium) | Large: ~15.2 GB + ~11 GB T5; Medium: ~5 GB + T5 | Large Q4_K_M: ~4.7–5.0 GB; Q8_0: ~8.8 GB; FP8: ~8.0–8.5 GB (+ FP8 T5 ~5.2 GB) | **8 GB VRAM** (Q4_K_M w/ T5 offload) / 12–16 GB (FP8/Medium); 16–24 GB RAM | **Works on `sd.cpp` Vulkan today** | `SD 3.5 Large Turbo` (4 steps, CFG 0–1) | ControlNet / masked inpainting via ComfyUI | **`sd.cpp` today** |
| **HiDream-I1 (Full / Dev / Fast) & HiDream-E1.1** | [HiDream-ai/HiDream-I1-Full](https://huggingface.co/HiDream-ai/HiDream-I1-Full), [HiDream-E1.1](https://huggingface.co/HiDream-ai/HiDream-E1-1) · `MIT` *(+ Llama 3.1 TE!)* | **Personal-first** *(gated Llama 3.1 encoder; see §4.4)* | 17B Sparse MoE DiT + 4 TEs (CLIP-L, CLIP-G, T5-XXL, Llama-3.1-8B) | ~32 GB+ DiT + ~25 GB TEs | Q4_K_M / Q4_K_S GGUF (`city96`): ~10–11 GB DiT; FP8: ~17 GB DiT | **12–16 GB VRAM** (Q4 GGUF w/ TE offload) / 27–32 GB+ (BF16); 32–48 GB RAM | `sd.cpp` Vulkan (upstream); ComfyUI ROCm (RDNA 3+) | `HiDream-I1-Fast` (16 steps), `HiDream-I1-Dev` (28 steps) | `HiDream-E1` / `HiDream-E1.1` (MIT instruction editing) | **ComfyUI** (4-encoder graph) |
| **Z-Image / Z-Image-Turbo / Z-Image-Edit** | [Tongyi-MAI/Z-Image-Turbo](https://huggingface.co/Tongyi-MAI/Z-Image-Turbo) · `Apache-2.0` | **Store-safe** | 6B S3-DiT + Qwen3-4B TE | ~12 GB DiT + ~8 GB TE | Q4_K_M: ~3.85–4.5 GB DiT + ~2.5 GB Qwen3-4B Q4 + 0.17 GB VAE (~6.6 GB total); Q8_0: ~6.6–7.2 GB DiT | **6–8 GB VRAM** (Q4_K_M) / 10–12 GB (Q8_0) / 16 GB (BF16); 16 GB RAM | `sd.cpp` Vulkan (upstream supported, ideal for RX 6600); ComfyUI ROCm | `Z-Image-Turbo` (8 steps, CFG 1.0) | `Z-Image-Edit` (instruction edit) | ComfyUI today -> **`sd.cpp`** (once `--llm` added) |
| **Chroma (`Chroma1-HD` / `Base`)** | [lodestones/Chroma1-HD](https://huggingface.co/lodestones/Chroma1-HD) · `Apache-2.0` | **Personal-only (Adult toggle — NEVER in Store)** | 8.9B DiT (FLUX.1-schnell derived) + T5-XXL | ~17.8 GB DiT | Q4_K_M (`silveroxides`): ~5.2 GB DiT `ASSUMPTION`; Q8_0: ~9.5 GB; FP8: ~8.9 GB | **8–12 GB VRAM** (Q4_K_M w/ T5 offload); 16–24 GB RAM | `sd.cpp` Vulkan (upstream supported); ComfyUI ROCm | Community Flash/Turbo LoRAs | Img2img / inpainting via ComfyUI | **Personal-only** (ComfyUI / `sd.cpp` behind adult toggle) |
| **HunyuanImage-2.1 / 3.0** | [tencent/HunyuanImage-2.1](https://huggingface.co/tencent/HunyuanImage-2.1), [3.0](https://huggingface.co/tencent/HunyuanImage-3.0) · `Tencent Hunyuan Community License` | **`NOT LICENSED FOR UK USE`** (**Excluded from Store & Personal**) | 17B+ (2.1) / 80B MoE (3.0) | ~34 GB+ | GGUF / FP8 community quants | 16–24 GB+ VRAM | N/A (excluded) | Distilled variants exist | Refiner / edit modules | **BLOCKED — Do not integrate** |

### 4.2 Notable Open-Weight Leaderboard Contenders (Artificial Analysis / Arena.ai)

Public blind-vote Elo leaderboards ([Artificial Analysis Image Arena](https://artificialanalysis.ai/image-arena), [Arena.ai](https://arena.ai)) currently show three additional commercially licensed open-weight contenders worth tracking for ComfyUI routing:

| Model | Source & Licence | Store vs Personal | Architecture & Params | Strengths & Caveats | Routing |
|---|---|---|---|---|---|
| **GLM-Image** | [zai-org/GLM-Image](https://huggingface.co/zai-org/GLM-Image) · `MIT` *(X-Omni VQ/ViT weights under `Apache-2.0`)* | **Store-safe** (with MIT + Apache-2.0 notices) | Hybrid 9B autoregressive (GLM-4-9B) + DiT diffusion decoder | Strong knowledge-intensive generation and dense glyph/text rendering. Heavy multi-stage runtime (vLLM-Omni / ComfyUI). `ASSUMPTION`: 16–24 GB VRAM minimum. | **ComfyUI-only** |
| **LongCat-Image & LongCat-Image-Edit** | [meituan-longcat/LongCat-Image](https://huggingface.co/meituan-longcat/LongCat-Image) · `Apache-2.0` | **Store-safe** | 6B DiT | Compact 6B photorealism, strong Chinese/bilingual typography, multi-round editing. `ASSUMPTION`: 8–12 GB VRAM quantised. | **ComfyUI-only** |
| **Sana (`Sana_1600M_1024px` / `4Kpx`)** | [Efficient-Large-Model/Sana_1600M_1024px](https://huggingface.co/Efficient-Large-Model/Sana_1600M_1024px) · `Apache-2.0` *(Gemma-2-2B-IT TE under Gemma Terms of Use)* | **Store-safe** (with Gemma notice) | 1.6B Linear DiT + 32× DC-AE + Gemma-2-2B | Ultra-fast 1024px to 4K synthesis on laptop/8 GB GPUs. Requires Gemma Terms of Use compliance for the text encoder. | **ComfyUI-only** |

### 4.3 Individual Variant Licence Verification: Juggernaut & RealVis

Because fine-tune families frequently change licences between versions, each **Juggernaut** and **RealVis** variant was verified individually against its official Hugging Face model card and publisher page (2026-12-07):

| Variant | Official Repo / Publisher URL | Exact Verified Licence | Key Restrictions & Obligations | Store vs Personal Verdict |
|---|---|---|---|---|
| **Juggernaut XL v9** | [RunDiffusion/Juggernaut-XL-v9](https://huggingface.co/RunDiffusion/Juggernaut-XL-v9) | **`CreativeML Open RAIL-M`** ([CompVis License](https://huggingface.co/spaces/CompVis/stable-diffusion-license)) + RunDiffusion addendum | Ethical RAIL-M use restrictions; *"This model may not be deployed behind paid API services without explicit licensing"* (`juggernaut@rundiffusion.com`). | **Personal-first (optional local desktop only).** Keep out of default Store catalogue (`CreativeML-OpenRAIL-M` + paid-API carve-out; never expose via paid API). |
| **Juggernaut XL Lightning** | [RunDiffusion/Juggernaut-XL-Lightning](https://huggingface.co/RunDiffusion/Juggernaut-XL-Lightning) | **`CreativeML Open RAIL-M`** + RunDiffusion addendum | Same as v9 (distilled on SDXL Lightning; no paid API deployment without licence). | **Personal-first (optional local desktop only).** |
| **Juggernaut X (v10)** & **X-Hyper** | [RunDiffusion/Juggernaut-X-v10](https://huggingface.co/RunDiffusion/Juggernaut-X-v10), [Juggernaut-X-Hyper](https://huggingface.co/RunDiffusion/Juggernaut-X-Hyper) | **`CreativeML Open RAIL-M`** + RunDiffusion addendum | Same as v9 (no paid API deployment without licence). | **Personal-first (optional local desktop only).** |
| **Juggernaut XI (v11)** & **XI Lightning** | [RunDiffusion/Juggernaut-XI-v11](https://huggingface.co/RunDiffusion/Juggernaut-XI-v11), [Juggernaut-XI-Lightning](https://huggingface.co/RunDiffusion/Juggernaut-XI-Lightning) | **`CC BY-NC-ND 4.0`** (<https://creativecommons.org/licenses/by-nc-nd/4.0/>) + **HF gated terms** | **Non-commercial only**, **No Derivatives**, attribution required, **no redistribution/rehosting**, **no paid API**, **no competing platform**; requires gated HF form acceptance. | **Personal-only (NEVER in Store).** |
| **Juggernaut Z-Image** & **Z-Image-Fast** | [RunDiffusion/Juggernaut-Z-Image](https://huggingface.co/RunDiffusion/Juggernaut-Z-Image), [Juggernaut-Z-Image-Fast](https://huggingface.co/RunDiffusion/Juggernaut-Z-Image-Fast) | **`CC BY-NC 4.0`** (<https://creativecommons.org/licenses/by-nc/4.0/>) | **Non-commercial only**, attribution required. | **Personal-only (NEVER in Store).** |
| **Juggernaut Pro / Lightning / Base Flux** | [RunDiffusion Juggernaut Pro Flux](https://www.rundiffusion.com/juggernaut-pro-flux) | **Hosted / Proprietary** (no public un-gated HF download weights; `RunDiffusion/Juggernaut-Pro-Flux` returns 401/private) | Available via RunDiffusion and partner cloud APIs (fal.ai, Runware, Segmind); paid API/enterprise use requires RunDiffusion commercial licence (`juggernaut@rundiffusion.com`). | **Excluded from both Store and local Personal download catalogues** (no public local weights). |
| **RealVisXL V5.0** | [SG161222/RealVisXL_V5.0](https://huggingface.co/SG161222/RealVisXL_V5.0) | **`CreativeML Open RAIL++-M`** (`openrail++`) | Commercial and personal use permitted; Open RAIL++-M use-based restrictions and derivative propagation apply. Model card explicitly states *"Can produce sfw and nsfw images"*. | **Licence is Store-allow-listed (`CreativeML-OpenRAIL++-M`)**, but keep out of the Store Default Trio due to un-filtered NSFW note (prefer `Apache-2.0` defaults or require Store safety filters). |
| **RealVisXL V5.0 Lightning** | [SG161222/RealVisXL_V5.0_Lightning](https://huggingface.co/SG161222/RealVisXL_V5.0_Lightning) | **`CreativeML Open RAIL++-M`** (`openrail++`) | Same as `RealVisXL_V5.0` (5-step distilled variant; same SFW/NSFW model card note). | **Licence is Store-allow-listed (`CreativeML-OpenRAIL++-M`)**, subject to same Store safety review. |
| **RealVisXL V4.0** & **V4.0 Lightning** | [SG161222/RealVisXL_V4.0](https://huggingface.co/SG161222/RealVisXL_V4.0), [RealVisXL_V4.0_Lightning](https://huggingface.co/SG161222/RealVisXL_V4.0_Lightning) | **`CreativeML Open RAIL++-M`** (`openrail++`) | Same as `RealVisXL_V5.0`. *(Note: no separate `RealVisXL Inpaint` HF repo exists under `SG161222`.)* | **Licence is Store-allow-listed (`CreativeML-OpenRAIL++-M`)**, subject to same Store safety review. |

### 4.4 Licence Caveats, Chroma Adult-Only Gate & Companion Encoder Checks

1. **BLOCKER — Chroma (`lodestones/Chroma1-HD` / `Base`) Removed from Store:** Even though `Chroma1-HD` carries an `Apache-2.0` licence, it is explicitly an **uncensored** base model. **Chroma MUST NOT appear in the Store catalogue under any flag.** In **Personal builds only**, Chroma is hidden by default and gated behind an explicit **Adult / Uncensored Models** toggle (OFF by default, with a clear confirmation notice).
2. **SD 3.5 (`Stability AI Community License`):** Free commercial use is strictly limited to individuals and organisations (including affiliates) with **less than USD \$1,000,000 annual revenue**. Above USD \$1M, the Community Licence terminates and a paid Enterprise License is required. **Recommendation:** Keep SD 3.5 in the **Personal** catalogue only (not the default Store catalogue) so Store distribution never creates an automatic revenue-threshold compliance trap.
3. **HiDream-I1 (`MIT` + `Llama 3.1 Community License`):** Although HiDream's diffusion weights are MIT, its 4-encoder stack requires `meta-llama/Llama-3.1-8B-Instruct` (gated on Hugging Face, governed by the Llama 3.1 Community License: commercial OK under 700M MAU, requires `"Built with Llama"` attribution). Because of the 4-encoder download/RAM overhead and gated encoder, treat HiDream as **Personal-only** unless an un-gated commercial-allow-listed encoder flow is verified.
4. **Shared Text Encoders Save Disk & Downloads:** Both **FLUX.2 [klein] 4B** and **Z-Image-Turbo** use **Qwen3-4B** (Apache-2.0) as their text encoder, and **Qwen-Image-2512** and **Qwen-Image-Edit-2511** share **Qwen2.5-VL** and the Qwen-Image VAE. PortalAIHost's multi-file catalogue deduplication (already used for `umt5-xxl-encoder-Q4_K_M.gguf` across Wan 2.1/2.2) can share these encoders across models automatically.

---

## 5. Recommended Default Trio

### 5.1 Store-Safe Default Trio (100% Apache-2.0 / Commercial-Safe, UK-Compliant)

| Slot | Recommended Primary Model | Immediate `sd.cpp` Fallback (Zero Code Change Today) | Why This Model |
|---|---|---|---|
| **Fast** | **FLUX.2 [klein] 4B (Q4_K_M)** *(co-primary: **Z-Image-Turbo 6B Q4_K_M**)* | **SDXL-Lightning 4-step** (`CreativeML-OpenRAIL++-M`) | Apache-2.0, 4–8 step sub-second/fast generation, ~5.5–6.6 GB total download, fits 6–8 GB VRAM (including RX 6600) via `sd.cpp` Vulkan once `--llm` is wired. Z-Image-Turbo shares the Qwen3-4B encoder and excels at photorealism + bilingual text. |
| **Best quality** | **Qwen-Image-2512 (Q4_K_M + Lightning LoRA option)** | **FLUX.1 [schnell] (Q4_K_M)** (`Apache-2.0`) | Apache-2.0, leading open-weight human realism, fine textures, and text rendering. Pairs with `Qwen-Image-Lightning` for 4/8-step speed; runs in 12–16 GB VRAM (or 8 GB w/ CPU offload `ASSUMPTION`). |
| **Editing** | **Qwen-Image-Edit-2511 (Q4_K_M)** | *(ComfyUI-routed; no `sd.cpp` instruction-edit model in Store today)* | Apache-2.0, top open-weight instruction-based editing (object add/remove, style transfer, multi-person identity preservation, angle rotation). Reuses the Qwen2.5-VL encoder & VAE from Qwen-Image-2512. |

### 5.2 Personal-Only Upgrade Trio (Adds Non-Commercial Weights for Local Personal Use)

| Slot | Recommended Upgrade | Licence | When to Prefer Over Store Trio |
|---|---|---|---|
| **Fast** | **FLUX.2 [klein] 9B (FP8 / Q4)** | `FLUX Non-Commercial` | 16–24 GB VRAM PCs wanting higher detail than Klein 4B at similar 4-step speed. |
| **Best quality** | **FLUX.2 [dev] (Q4_K_M)** | `FLUX Non-Commercial` | 24 GB+ VRAM / 48–64 GB RAM machines wanting BFL's 32B flagship quality and native multi-reference conditioning. |
| **Editing** | **FLUX.1 [Kontext-dev] (Q4_K_M)** + **FLUX.1 [Fill-dev]** | `FLUX.1-dev Non-Commercial` | 8–12 GB VRAM machines where Qwen-Image-Edit (20B) is too heavy; Kontext-dev runs in ~7 GB Q4_K_M for instruction edits, and Fill-dev handles masked inpainting/outpainting. |

---

## 6. Upscalers and Face Restoration (with Licence Checks)

Aligns with `docs/hardware-backends-and-upscaling.md` (`portal-upscale` ONNX Runtime DirectML/CPU for Fast/Balanced tiers; ComfyUI for node chains).

### 6.1 Upscalers

| Model | Official Source | Licence | Store vs Personal | Size | Notes & Tier |
|---|---|---|---|---|---|
| **Real-ESRGAN (`RealESRGAN_x4plus`, `x4plus_anime_6B`, `realesr-general-x4v3`)** | [xinntao/Real-ESRGAN](https://github.com/xinntao/Real-ESRGAN) | `BSD-3-Clause` | **Store-safe** | 17–67 MB | Default `Balanced` tier in `portal-upscale` (DirectML on AMD/NVIDIA/Intel, CPU fallback). |
| **SPAN (`4x_SPAN` / commercial OpenModelDB SPAN checkpoints)** | [hongyuanyu/SPAN](https://github.com/hongyuanyu/SPAN) | `Apache-2.0` | **Store-safe** | ~5–20 MB | Default `Fast` tier: significantly faster than ESRGAN at comparable sharpness. |
| **DAT / DAT-2 (`DAT_x4`)** | [zhengchen1999/DAT](https://github.com/zhengchen1999/DAT) | `Apache-2.0` / `MIT` *(verify exact checkpoint)* | **Store-safe** | ~45–65 MB | High-detail photo/texture upscaling (`Balanced+` tier); slower than SPAN. |
| **4x-UltraSharp** | [Kim2091 / OpenModelDB](https://openmodeldb.info/models/4x-UltraSharp) | `CC BY-NC-SA 4.0` | **Personal-only** | ~67 MB | Popular photo sharp-upscaler; **non-commercial only — never ship in Store**. |
| **4x-NMKD-Siax (200k)** | OpenModelDB | `CC BY-NC-SA 4.0` | **Personal-only** | ~67 MB | Classic balanced upscaler; **non-commercial only — never ship in Store**. |

### 6.2 Face Restoration

| Model | Official Source | Licence | Store vs Personal | Size | Notes |
|---|---|---|---|---|---|
| **GFPGAN v1.4** | [TencentARC/GFPGAN](https://github.com/TencentARC/GFPGAN) | `Apache-2.0` *(include BasicSR/third-party notices)* | **Store-safe (Recommended Default)** | ~348 MB | Proven commercial-safe face restoration; runs via ONNX DirectML or ComfyUI. |
| **RestoreFormer++** | [wzhouxiff/RestoreFormerPlusPlus](https://github.com/wzhouxiff/RestoreFormerPlusPlus) | `Apache-2.0` | **Store-safe** | ~290 MB `ASSUMPTION` | Strong alternative for heavily degraded or partially occluded faces. |
| **CodeFormer** | [sczhou/CodeFormer](https://github.com/sczhou/CodeFormer) | `S-Lab License 1.0` | **Personal-only** | ~376 MB | High fidelity with tunable fidelity weight `w`, but **strictly non-commercial — never ship in Store**. |

---

## 7. Routing Matrix (`sd.cpp` vs ComfyUI) & AMD Hardware Notes

### 7.1 Routing Rule

1. **Prefer `sd.cpp` (`stable-diffusion-cpp`)** wherever supported: zero Python/PyTorch footprint, ships in MSIX (31 MB Vulkan binary), works across AMD (including RX 6600 RDNA 2), NVIDIA, Intel, and CPU, and uses Host's deterministic `--max-vram` / `--offload-to-cpu` memory planner.
2. **Route to ComfyUI** when a model requires an architecture not yet wired in `SdCppArgs.cs`, multi-image reference conditioning, LoRA/ControlNet stacks, or hybrid autoregressive+diffusion decoders.

### 7.2 Model-by-Model Routing Matrix

| Family / Model | Today (`SdCppArgs.cs` on `master-1142-908965d`) | Target After `SdCppArgs.cs` Update (`--llm` + families) | ComfyUI-Only? | Required Code / Engine Work |
|---|---|---|---|---|
| **SD 1.5** | `sd.cpp` | `sd.cpp` | No | None (already in signed catalogue) |
| **SDXL Base / Finetunes / Lightning** | `sd.cpp` | `sd.cpp` | No | None (catalogue entry only) |
| **SD 3.5 (Large / Turbo / Medium)** | `sd.cpp` | `sd.cpp` | No | None (Personal catalogue entry only) |
| **FLUX.1 (`schnell`, `dev`, `Fill-dev`)** | `sd.cpp` | `sd.cpp` | No | None (`flux` + `--diffusion-model` + `--t5xxl` + `--clip_l` + `--vae` already supported) |
| **FLUX.2 (`klein-4B`, `klein-9B`)** | ComfyUI | **`sd.cpp`** | No | Add `flux2` to `GenerationFamilies`, add `--llm` flag to `SdCppFlags.Table` |
| **Z-Image / Z-Image-Turbo** | ComfyUI | **`sd.cpp`** | No | Add `z-image` to `GenerationFamilies`, reuse `--llm` flag |
| **Qwen-Image / Qwen-Image-2512** | ComfyUI | **`sd.cpp`** | No | Add `qwen-image` to `GenerationFamilies`, reuse `--llm` flag (ComfyUI stays used for Lightning LoRA until LoRA CLI wired) |
| **Chroma (`Chroma1-HD`)** | ComfyUI | **`sd.cpp` (Personal-only behind adult toggle)** | No | Add `chroma` to `GenerationFamilies` (strictly Personal-only behind adult toggle; **never Store**) |
| **FLUX.1-Kontext-dev & Qwen-Image-Edit-2511** | ComfyUI | ComfyUI (multi-ref) / `sd.cpp` (single-ref) | Partial | Multi-image editing & 3D-camera workflows stay in ComfyUI; single-image edit can move to `sd.cpp` once ref-image flags are verified |
| **FLUX.2-dev (32B)** | ComfyUI | ComfyUI | Yes (practical) | Needs ComfyUI's block-level weight streaming & multi-ref graph on 24 GB GPUs |
| **HiDream-I1 / E1.1** | ComfyUI | ComfyUI | Yes | 4-text-encoder graph (`CLIP-L`, `CLIP-G`, `T5-XXL`, `Llama-3.1-8B`) |
| **GLM-Image / LongCat-Image / Sana** | ComfyUI | ComfyUI | Yes | Not supported in pinned `sd.cpp` |
| **Upscalers & Face Restore** | `portal-upscale` (ONNX DirectML) / ComfyUI | `portal-upscale` / ComfyUI | No | Per `docs/hardware-backends-and-upscaling.md` |

### 7.3 AMD Windows Hardware Notes (Owner's RX 6600 & Newer RDNA Cards)

- **`sd.cpp` (Vulkan):** Works out of the box on **all** AMD Vulkan 1.2+ GPUs on Windows, including RDNA 2 (`RX 6600`, `gfx1032`), RDNA 3 (`RX 7000`), RDNA 3.5 (`Strix Halo` / Ryzen AI Max), and RDNA 4 (`RX 9000`). This makes `sd.cpp` Vulkan the most reliable path for the owner's RX 6600.
- **ComfyUI on AMD Windows:** Official ComfyUI Windows Desktop/Portable builds now ship native **AMD ROCm 7.1.1+** wheels for **RDNA 3, RDNA 3.5, and RDNA 4**. Older RDNA 2 cards (such as RX 6600) are not in AMD's official Windows ROCm support list and must use community ROCm builds or `--directml` fallback (slower, occasional custom-node issues). Avoid ZLUDA due to AV false positives and maintenance lag.
- **Implication for PortalAIHost:** Prioritise wiring `--llm` and the Store-safe new families (`flux2`, `z-image`, `qwen-image`) in `SdCppArgs.cs` so AMD RDNA 2 users (including the owner's PC) can run **FLUX.2 [klein] 4B**, **Z-Image-Turbo**, and **Qwen-Image-2512** natively on Vulkan without needing ComfyUI ROCm. (`chroma` remains Personal-only behind an adult toggle.)

---

## 8. Feedback & Learning

In line with Portal's local-first learning policy:

- **In-app quick actions:** Every generated or edited image in connected apps (StudioPortal, AIPortal, PortalAIHost Try It) offers lightweight **thumbs up / thumbs down** feedback and a **"Correct this"** action (e.g., switch to a sharper/faster model tier, toggle face restore or upscaler, adjust default aspect ratio or quant tier, or report an OOM/artefact on the current GPU).
- **Local-first self-improvement loop:**
  - Corrections and per-user preferences (preferred fast/quality/edit defaults, working VRAM ceiling per model, favoured sampler/step count, upscaler/face-restore defaults) are stored locally in the Host's own data root (`LocalState`).
  - Users can inspect, edit, or wipe all learned preferences at any time in **Settings > Feedback & learning**.
- **Developer loop (opt-in only):**
  - When opted in, only aggregated, anonymised diagnostics reach the developer (e.g., GPU model/VRAM bucket, engine backend used, OOM/fallback counts, model family success rates).
  - **Never upload prompts, generated images, reference photos, masks, or faces** unless the user explicitly ticks **"Include this example"** on that single item.

---

## 9. Test Plan (Store Licence Allow-List, Adult Toggle & Hardware Fit)

All catalogue and policy tests below run deterministically offline against in-memory/fixture JSON catalogues and mock `BuildFlavour` flags:

1. **Store Build Rejects Any Non-Allow-Listed Licence (Mandatory Gate):**
   - Define the Store build licence allow-list explicitly: `{"Apache-2.0", "MIT", "BSD-3-Clause", "CreativeML-OpenRAIL++-M"}` (with `uncensored == false` and `uk_excluded == false`).
   - Automated unit test iterates across all non-allow-listed licences (`FLUX Non-Commercial`, `FLUX.1-dev Non-Commercial`, `Stability AI Community License`, `CC BY-NC-SA 4.0`, `CC BY-NC-ND 4.0` e.g. `Juggernaut-XI-v11`, `CC BY-NC 4.0` e.g. `Juggernaut-Z-Image`, `CreativeML-OpenRAIL-M` with paid-API carve-out e.g. `Juggernaut-XL-v9`, `S-Lab License 1.0` e.g. `CodeFormer`, `Tencent Hunyuan Community License`, `Proprietary`, empty/null, and unknown SPDX strings) and asserts that **when `IsStoreBuild == true`, every non-allow-listed entry is rejected** (excluded from catalogue UI, download queue, and `/v1/models`).
   - Companion-file check: assert a Store model whose primary weights are `MIT`/`Apache-2.0` is **still rejected** if any companion `text_encoder`, `llm`, or `vae` entry has a non-allow-listed or gated licence (e.g., `Llama 3.1 Community License`).
2. **Chroma Store Removal & Personal Adult-Toggle Tests:**
   - Assert **Chroma** (`id` or `family == "chroma"` / `uncensored == true`) is **100% rejected in Store builds** (`IsStoreBuild == true`), even if its SPDX field reads `Apache-2.0` or an adult flag is passed.
   - Assert in **Personal builds** (`IsStoreBuild == false`), Chroma is **hidden and blocked by default** (`AdultModelsEnabled == false`) and becomes visible only after the user explicitly enables the Adult / Uncensored Models toggle.
3. **UK Territory Exclusion Tests (`NOT LICENSED FOR UK USE`):**
   - Assert `HunyuanImage-2.1` and `HunyuanImage-3.0` (`Tencent Hunyuan Community License`) are rejected in **both** Store and Personal builds.
4. **Upscaler & Face-Restore Store Gate Tests:**
   - Assert `CodeFormer` (`S-Lab License 1.0`) and `4x-UltraSharp` / `4x-NMKD-Siax` (`CC BY-NC-SA 4.0`) are rejected in Store builds while `GFPGAN` (`Apache-2.0`), `RestoreFormer++` (`Apache-2.0`), `Real-ESRGAN` (`BSD-3-Clause`), and `SPAN` (`Apache-2.0`) pass.
5. **Hardware Fit & Shared Encoder Deduplication Tests:**
   - Assert 8 GB VRAM profile (RX 6600) resolves `FLUX.2 [klein] 4B (Q4_K_M)` and `Z-Image-Turbo (Q4_K_M)` cleanly and deduplicates shared `Qwen3-4B` / `Qwen2.5-VL` files.

---

## 10. Proposed Catalogue Draft

A non-signed starter draft for the Store-safe image models is provided at [docs/catalogue-gen-images.proposed.json](../catalogue-gen-images.proposed.json). All unverified file hashes and commits carry `"placeholder": true` and `"PLACEHOLDER-SHA256"` / `"PLACEHOLDER-COMMIT"` markers until pinned from Hugging Face LFS metadata and signed by the owner into `catalogue/catalogue-gen.json`.
