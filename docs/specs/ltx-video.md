# Local & Cloud Video Generation Spec — LTX Video, Happy Horse, HunyuanVideo 1.5, Local Video Tools & Google Veo

**Status:** Research & design specification only (no implementation code in this change).  
**Target:** PortalAIHost (`v1 = ComfyUI bridge + read-only external model folder reuse`; opt-in Veo cloud connector deferred post-v1).  
**Research date:** 2026-12-07.  
**Signed catalogue note:** This spec does **not** modify `catalogue/catalogue-gen.json` or its signature. Any proposed catalogue entries are provided as illustrative `*.proposed.json` schemas for owner review, hash pinning, and signing.

---

## Executive Summary & Catalogue Verdicts

| Subject | Latest Verified Release | Downloadable Local Weights? | Licence / Territory Verdict | Store Catalogue | Personal / Local Catalogue |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **LTX Video (Lightricks)** | **LTX-2.5** (22B, Aug 2026; predecessor LTX-2.3; legacy LTX-Video 0.9.x) | **Yes** (gated on Hugging Face; requires HF licence acceptance) | **LTX-2.x Community License** ([Section 2.1](https://github.com/Lightricks/LTX-2/blob/main/LICENSE-2_x)): free for entities with **less than \$10M in annual revenues**; paid Commercial Use Agreement required for entities with **annual revenues of \$10M or more** (aggregated across affiliates under Section 1.6). Inference/desktop code is **Apache-2.0**. | **No (blocked without legal sign-off & gated HF flow)** — the **annual revenues of \$10M or more** threshold excludes enterprise Store users; weights are HF-gated. | **Yes (ComfyUI backend / BYO weights)** with clear **annual revenues of \$10M or more** licence notice. |
| **Happy Horse** (`happyhorse.com`) | **HappyHorse-1.0 / 1.1** (Alibaba) | **NO — closed / cloud-only** | **Unconfirmed / proprietary cloud ToS.** Marketing claimed open source / Apache-2.0, but no official weights or canonical repo exist on GitHub or Hugging Face. | **No** | **No** (revisit only if official weights + canonical `LICENSE` are published). |
| **HunyuanVideo 1.5** (Tencent) | **HunyuanVideo 1.5** (~8.3B DiT, Nov 2025) | Yes (`tencent/HunyuanVideo-1.5`) | **CRITICAL — NOT LICENSED FOR UK USE.** Opening clause of Tencent Hunyuan Community License explicitly excludes the **European Union, United Kingdom, and South Korea**. | **NO — EXCLUDED** | **NO — EXCLUDED** (keep out of **both** Store and Personal catalogues). |
| **Google Flow / Veo** *(Deferred post-v1)* | **Veo 3.1** (Lite / Fast / Standard) & Veo 2.0 | Cloud API only (Gemini API / Vertex AI; **no Flow API**) | Google Generative AI / Google Cloud Terms; per-second billing; mandatory **SynthID** watermark. | **Deferred from v1.** Post-v1: opt-in cloud connector only (off by default), BYO key in Windows Credential Manager, mandatory pre-render cost & upload confirmation. | Same as Store (deferred from v1). |

### v1 Scope Cut & Store vs Personal Summary

- **Clean `v1` Scope Cut:** **`v1 = ComfyUI bridge + folder reuse`** (loopback ComfyUI workflow execution for LTX-2.x/video + passive, read-only model folder reuse for ComfyUI, Wan2GP, and LTX Desktop, plus Media Studio clip import). **Google Veo cloud connector is deferred post-v1.**
- **Store vs Personal (`v1`):**
  - **Microsoft Store build:** Ships the **ComfyUI bridge** and **read-only external folder reuse** (indexing only permissive/commercially clean models already placed on disk by the user; never bundles or auto-downloads LTX-2.x weights due to the **annual revenues of \$10M or more** commercial threshold and gated HF distribution, and always excludes HunyuanVideo 1.5).
  - **Personal build:** Ships the same `v1` ComfyUI bridge + read-only folder reuse and additionally surfaces LTX-2.x Personal catalogue metadata/guidance with the explicit **annual revenues of \$10M or more** Commercial Entity notice and user-driven HF token flow. HunyuanVideo 1.5 remains **excluded from both Store and Personal**.

---

## 1. LTX Video (Lightricks)

### 1.1 Verified Release History & Architecture
- **Latest flagship: LTX-2.5** (released August 2026) — 22B-parameter open-weights audio-video foundation model.
  - Capabilities: Text-to-Video (T2V), Image-to-Video (I2V), native synchronized audio-video generation, native multi-shot scene consistency across cuts, automatic clip duration, Diffusion Fidelity Rendering (DFR), and a fine-tuned **Gemma 4 12B** text encoder.
  - Official Hugging Face repo: <https://huggingface.co/Lightricks/LTX-2.5> (gated; user must accept terms with a Hugging Face account/token).
  - Official IC-LoRA upscaler repo: <https://huggingface.co/Lightricks/LTX-2.5-22b-IC-LoRA-Pixel-Spatial-Upscaler>
- **Previous stable release: LTX-2.3** (22B) — widely deployed in ComfyUI workflows with convolutional VAE decoding and x2 spatial upscaling.
  - Official Hugging Face repo: <https://huggingface.co/Lightricks/LTX-2.3>
- **Code & ComfyUI repositories:**
  - <https://github.com/Lightricks/LTX-2>
  - <https://github.com/Lightricks/ComfyUI-LTXVideo>
  - Legacy LTX-Video 0.9.x (video-only, no native audio, lower quality ceiling): <https://github.com/Lightricks/LTX-Video>

### 1.2 Commercial Licence Terms (Store vs. Personal)
- **Software / inference code (`ltx-pipelines`, `LTX-Desktop`):** **Apache-2.0** (permissive, no revenue cap).
- **LTX-2 / LTX-2.3 / LTX-2.5 model weights:** **LTX-2.x Community License Agreement** ([`LICENSE-2_x` in `Lightricks/LTX-2`](https://github.com/Lightricks/LTX-2/blob/main/LICENSE-2_x), custom open-weights licence, **not** OSI-approved):
  - **Verbatim Section 2.1 clause (`Grant of License`):**
    > *"Entities with annual revenues of at least \$10,000,000 (the 'Commercial Entities') are required to obtain a paid license for any use (excluding use solely for a Non-Commercial Purpose as set forth in Section 2.2) of LTX-2.x and Derivatives of LTX-2.x (such paid license referred to herein as a 'Commercial Use Agreement'), as will be provided by the Licensor."*
  - **Entity aggregation (`Section 1.6`):** Annual revenues are calculated on an aggregative basis across all subsidiaries, affiliates, and companies under common Control.
  - **Free tier (`Section 2.1` & `Section 2.2`):** Individuals and entities with **less than \$10M in annual revenues** may download, modify, self-host, and use LTX-2.x commercially at no cost; entities with **annual revenues of \$10M or more** must obtain a paid Commercial Use Agreement from `licensing@ltx.io` (unless use falls strictly within Section 2.2 Non-Commercial Purpose).
  - **Gated distribution:** Weights on Hugging Face require accepting the licence terms and authenticating with a Hugging Face read token.
- **Legacy LTX-Video 0.9.7 / 0.9.8:** Code is **Apache-2.0**; earlier weights used permissive / OpenRAIL-style terms without the annual revenues of \$10M or more restriction, but lack synchronized audio and lag significantly behind LTX-2.3 / LTX-2.5 in quality.
- **PortalAIHost Catalogue Policy:**
  - **Store catalogue:** **Exclude LTX-2.x weights by default.** Microsoft Store distribution reaches enterprise PCs that may have **annual revenues of \$10M or more**, and PortalAIHost's Store downloader does not silently accept third-party gated HF licences on a user's behalf.
  - **Personal / Local catalogue (and ComfyUI external backend):** **Eligible**, provided the UI displays the LTX-2.x Community License (noting the **annual revenues of \$10M or more** Commercial Entity requirement) and either reuses weights the user already downloaded via ComfyUI / LTX Desktop or guides the user through explicit Hugging Face authentication.

### 1.3 Weight Files, Sizes, VRAM & RAM Requirements
Full-precision LTX-2.5 checkpoints plus text encoders, VAEs, and upscalers require substantial disk and GPU memory:

| Component | Official / Community Filename | Precision | Est. Disk Footprint | Notes |
| :--- | :--- | :--- | :--- | :--- |
| Diffusion Transformer (Full) | `ltx-2.5-22b-distilled-transformer-bf16.safetensors` | BF16 | ~44 GB (`ASSUMPTION` — pin from HF LFS) | Requires 32–48 GB+ VRAM without heavy CPU offload |
| Diffusion Transformer (Quantised) | `ltx-2.5-22b-distilled-transformer-comfy-int8-convrot.safetensors` | INT8 / FP8 | ~22 GB (`ASSUMPTION` — pin from HF LFS) | Recommended for 16–24 GB GPUs in ComfyUI |
| Diffusion Transformer (GGUF) | Community Q4_K_M / Q3_K_S GGUF (`ASSUMPTION` — community repackage) | Q4_K_M / Q3_K_S | ~12–15 GB (`ASSUMPTION`) | Requires `city96/ComfyUI-GGUF` custom node |
| Text Encoder (Gemma 4 12B) | `gemma4-12b-with-proj-ltx-2.5-bf16.safetensors` or `...-comfy-int8-convrot.safetensors` | BF16 / INT8 | ~24 GB (BF16) / ~12 GB (INT8) (`ASSUMPTION`) | INT8 strongly recommended for <=24 GB VRAM |
| Video VAE | `ltx-2.5-video-vae-bf16.safetensors` (or `ltx-2.5-video-vae-conv-bf16.safetensors`) | BF16 | ~1–2 GB (`ASSUMPTION`) | Convolutional variant lowers decode VRAM spikes |
| Audio VAE | `ltx-2.5-audio-vae-bf16.safetensors` | BF16 | <1 GB (`ASSUMPTION`) | Required for synchronized audio output |
| Spatial Upscaler / LoRAs | `ltx-2.5-latent-spatial-upscaler-x2-bf16-1.0.safetensors`, `ltx-2.5-22b-distilled-lora-450-bf16.safetensors` | BF16 | ~1–4 GB (`ASSUMPTION`) | Full bundle + aux fine-tunes can reach 100–160 GB disk |

**Hardware tiers (verified ranges):**
- **Minimum (12–16 GB VRAM + 32 GB+ system RAM):** Community GGUF (Q4_K_M / Q3_K_S) or INT8/FP8 with ComfyUI Dynamic VRAM / `--lowvram` offloading and INT8 Gemma 4 text encoder; convolutional VAE to avoid decode OOM.
- **Recommended (24 GB VRAM + 32–64 GB system RAM):** INT8/FP8 distilled LTX-2.5 or LTX-2.3 with INT8 Gemma 4 encoder; comfortable 720p/1080p T2V & I2V with x2 spatial upscaling.
- **Full BF16 (32–48 GB+ VRAM):** Workstation/datacentre GPUs.

### 1.4 Distilled Variants & LoRAs
- **Distilled transformer (`ltx-2.5-22b-distilled-*`):** Cuts inference from 20–50 steps (Dev/Base) down to **~4–8 steps without CFG**, making local generation practical on consumer GPUs.
- **Distilled LoRA (`ltx-2.5-22b-distilled-lora-450-bf16.safetensors`):** Lightning-style step-distillation LoRA for accelerating base/refinement passes.
- **In-Context LoRAs (IC-LoRAs):** Official structural/control LoRAs including pixel-spatial upscaler (`Lightricks/LTX-2.5-22b-IC-LoRA-Pixel-Spatial-Upscaler`), depth/pose/edge union control, and layout-to-render conditioning.

### 1.5 Why ComfyUI (Not `sd.cpp`) & AMD ROCm / Vulkan Support
- In PortalAIHost's embedded `stable-diffusion.cpp` engine (`src/Portal.AiHost.Engine/SdCppArgs.cs`), `SdCppArgs.Supports(family, kind)` explicitly restricts `"video"` to `GenerationFamilies.Wan` and rejects `ltx-video` (and `SdCppArgs.OutputExtension("video")` emits silent MJPEG `.avi`, which cannot carry LTX-2.5's synchronized audio track).
- Therefore, LTX-2.x must be routed through an external **ComfyUI** video backend (native ComfyUI LTX-2.5 nodes + `Lightricks/ComfyUI-LTXVideo` templates).
- **AMD GPU support (via ComfyUI):**
  - **AMD ROCm (Recommended):** Supported natively on Linux (PyTorch ROCm wheels, e.g., RDNA3 `gfx1100`) and on Windows via **ComfyUI Desktop v0.7.0+**, which configures native Windows ROCm for supported RX 7000+ GPUs without WSL. Requires matching AMD Adrenalin driver versions.
  - **Vulkan fallback:** Possible via `ComfyUI-Vulkan` / `ComfyUI-GGUF` on cards without ROCm support, but noticeably slower and more prone to OOM during VAE decode.

### 1.6 Proposed Catalogue Entry Schema (`docs/catalogue-gen-ltx25.proposed.json`)
Matches the existing `docs/catalogue-gen-wan22.proposed.json` conventions, introducing `"engine": "comfyui"` and `"gated": true` for owner review. Exact commit SHAs, file byte sizes, and SHA-256 digests carry explicit placeholders (`ASSUMPTION` until pinned from Hugging Face LFS metadata):

```json
{
  "schema_version": 1,
  "catalogue_version": 7,
  "published": "2026-12-07",
  "models": [
    {
      "id": "ltx-2.5-22b-distilled-int8",
      "display_name": "LTX-2.5 22B Distilled Audio+Video (INT8, ComfyUI)",
      "family": "ltx-video",
      "maker": "Lightricks",
      "engine": "comfyui",
      "kind": "video",
      "category": "video",
      "available": true,
      "store_eligible": false,
      "gated": true,
      "licence": {
        "spdx": "LicenseRef-LTX-2.5-Community",
        "url": "https://github.com/Lightricks/LTX-2/blob/main/LICENSE-2_x",
        "commercial_ok": true,
        "commercial_revenue_cap_usd": 10000000
      },
      "quality": 86,
      "params_total_b": 22.0,
      "params_active_b": 22.0,
      "quant": "INT8 convrot distilled transformer + INT8 Gemma 4 12B encoder",
      "hf_repo": "Lightricks/LTX-2.5",
      "hf_commit": "PLACEHOLDER-COMMIT",
      "files": [
        {
          "name": "ltx-2.5-22b-distilled-transformer-comfy-int8-convrot.safetensors",
          "role": "diffusion_model",
          "comfy_subdir": "diffusion_models",
          "size": 22000000000,
          "sha256": "PLACEHOLDER-SHA256",
          "placeholder": true,
          "urls": [
            "https://huggingface.co/Lightricks/LTX-2.5/resolve/PLACEHOLDER-COMMIT/ltx-2.5-22b-distilled-transformer-comfy-int8-convrot.safetensors"
          ]
        },
        {
          "name": "gemma4-12b-with-proj-ltx-2.5-comfy-int8-convrot.safetensors",
          "role": "text_encoder",
          "comfy_subdir": "text_encoders",
          "size": 12000000000,
          "sha256": "PLACEHOLDER-SHA256",
          "placeholder": true,
          "urls": [
            "https://huggingface.co/Lightricks/LTX-2.5/resolve/PLACEHOLDER-COMMIT/gemma4-12b-with-proj-ltx-2.5-comfy-int8-convrot.safetensors"
          ]
        },
        {
          "name": "ltx-2.5-video-vae-conv-bf16.safetensors",
          "role": "vae",
          "comfy_subdir": "vae",
          "size": 1500000000,
          "sha256": "PLACEHOLDER-SHA256",
          "placeholder": true,
          "urls": [
            "https://huggingface.co/Lightricks/LTX-2.5/resolve/PLACEHOLDER-COMMIT/ltx-2.5-video-vae-conv-bf16.safetensors"
          ]
        },
        {
          "name": "ltx-2.5-audio-vae-bf16.safetensors",
          "role": "audio_vae",
          "comfy_subdir": "vae",
          "size": 500000000,
          "sha256": "PLACEHOLDER-SHA256",
          "placeholder": true,
          "urls": [
            "https://huggingface.co/Lightricks/LTX-2.5/resolve/PLACEHOLDER-COMMIT/ltx-2.5-audio-vae-bf16.safetensors"
          ]
        }
      ],
      "min_vram_gb": 16,
      "recommended_vram_gb": 24,
      "min_system_ram_gb": 32,
      "generation": {
        "default_width": 1280,
        "default_height": 720,
        "default_steps": 8,
        "default_cfg_scale": 1.0,
        "fps": 24,
        "default_duration_s": 5,
        "max_duration_s": 10,
        "audio": true,
        "image_to_video": true,
        "upscaler_role": "latent_upscale_models"
      }
    }
  ]
}
```

### 1.7 T2V / I2V Job Preset Design (ComfyUI Bridge)
PortalAIHost maps its unified video job request onto versioned ComfyUI workflow JSON templates shipped with the Host:

| Preset ID | Mode | Base Resolution | Steps / CFG | Audio | Target Hardware |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `ltx25-t2v-fast-720p` | Text-to-Video | 1280×720 @ 24 fps, 5 s | 8 steps, CFG 1.0 (distilled) | Synchronized (toggleable) | 16 GB+ VRAM (INT8/GGUF) |
| `ltx25-i2v-fast-720p` | Image-to-Video (first-frame anchor) | 1280×720 @ 24 fps, 5 s | 8 steps, CFG 1.0 (distilled) | Synchronized (toggleable) | 16 GB+ VRAM (INT8/GGUF) |
| `ltx25-t2v-hq-1080p` | T2V + x2 Latent Spatial Upscaler | 640×360 → 1280×720 or 960×540 → 1920×1080 | 8 steps + upscaler pass | Synchronized | 24 GB+ VRAM |
| `ltx25-i2v-hq-1080p` | I2V + x2 Latent Spatial Upscaler | 960×540 → 1920×1080 | 8 steps + upscaler pass | Synchronized | 24 GB+ VRAM |

- **Output container:** MP4 (H.264/AAC) written by ComfyUI's video save node and streamed back to the calling Portal app (e.g., Media Studio) via PortalAIHost's existing job-status + artifact endpoints.
- **Automatic quantisation selection:** Based on detected GPU VRAM and system RAM (see Section 4.1), PortalAIHost selects GGUF Q4_K_M (12–16 GB), INT8/FP8 (16–24 GB), or BF16 (32 GB+), while allowing a per-model manual override in Settings.

---

## 2. Happy Horse (`HappyHorse-1.0` / `1.1`)

- **Website:** `https://www.happyhorse.com/`
- **Publisher & identity:** Developed within **Alibaba's** ecosystem (associated with its Future Life Laboratory / innovation lab, led by researchers including Zhang Di). It is a high-scoring Text-to-Video / Image-to-Video + synchronized audio generation model family (`HappyHorse-1.0` and `HappyHorse-1.1`) that topped blind human-preference leaderboards such as Artificial Analysis Video Arena.
- **Open-weights / local downloadability verdict (verified against GitHub & Hugging Face):**
  - **NOT DOWNLOADABLE FOR LOCAL EXECUTION — CLOSED / PROPRIETARY CLOUD-ONLY.**
  - Despite early promotional copy and landing pages claiming "fully open source" and referencing Apache-2.0, **no official model weights, checkpoints, or canonical inference repository exist on GitHub or Hugging Face**.
  - Publicly visible profiles or repos using the name (e.g. `happy-horse` / `happyhorse-ai`) are third-party placeholders, API wrappers, CLI clients, or community trackers — not official Alibaba weight releases.
- **Exact licence:** **Unconfirmed for self-hosted use.** Because no canonical weights or `LICENSE` file have been published, actual usage is governed by proprietary cloud API terms (Alibaba Cloud Bailian / Model Studio, or third-party API gateways such as fal.ai, Venice AI, and APIMart).
- **Hardware needs & ComfyUI support:** Not applicable for local GPUs. Only accessible in ComfyUI via cloud-backed partner API nodes (uploads prompts/images to remote servers).
- **PortalAIHost verdict:** **Do NOT add Happy Horse to either the Store or Personal local catalogue.** Do not link to unverified mirror repositories. Revisit only if Alibaba publishes official weights and a verifiable `LICENSE` file on Hugging Face / GitHub.

---

## 3. HunyuanVideo 1.5 (Tencent, ~8.3B) — CRITICAL UK LICENCE EXCLUSION

> **NOT LICENSED FOR UK USE — KEEP OUT OF BOTH STORE AND PERSONAL CATALOGUES.**

### 3.1 Verified Territory Exclusion Clause
- **Official repositories:**
  - GitHub: <https://github.com/Tencent-Hunyuan/HunyuanVideo-1.5>
  - Hugging Face: <https://huggingface.co/tencent/HunyuanVideo-1.5>
- **Licence:** **Tencent Hunyuan Community License Agreement** (`LICENSE` in both official repos).
- **Verified opening clause (verbatim):**
  > `"THIS LICENSE AGREEMENT DOES NOT APPLY IN THE EUROPEAN UNION, UNITED KINGDOM AND SOUTH KOREA AND IS EXPRESSLY LIMITED TO THE TERRITORY, AS DEFINED BELOW."`
- **Verified Section 5(c) restriction:** Prohibits using, reproducing, modifying, distributing, or displaying the Tencent Hunyuan Works (including model weights, derivatives, and outputs/results) outside the licensed Territory. In addition, commercial use elsewhere is capped at 100M monthly active users without separate Tencent permission.
- **PortalAIHost policy verdict:** Because the **United Kingdom** (as well as the **EU** and **South Korea**) is **expressly excluded** from the licence grant, **HunyuanVideo 1.5 MUST NOT be included in the Store catalogue OR the Personal catalogue**, nor auto-recommended by PortalAIHost.

### 3.2 Technical Reference (Recorded for Completeness Only)
- **Architecture:** ~8.3B-parameter DiT (down from 13B in HunyuanVideo 1.0) using Selective and Sliding Tile Attention (SSTA), bilingual (English/Chinese) glyph-aware text encoding, and a built-in 1080p super-resolution stage.
- **VRAM / RAM needs:** ~14 GB minimum VRAM with FP8 quantisation and CPU offloading (32 GB+ system RAM required); ~24 GB VRAM recommended for smooth 720p T2V/I2V + 1080p upscaling.
- **AMD ROCm / Vulkan status:** Runs on AMD RDNA3+ GPUs via ComfyUI Desktop v0.7.0+ (native Windows ROCm) or Linux ROCm; Vulkan fallback is slower with higher OOM risk.
- **Status in PortalAIHost:** **Blocked by licence territory clause** regardless of technical feasibility.

---

## 4. Other Local Video Tools

### 4.1 Strict Read-Only Rule (Applies to All External Local Tools)
Consistent with `docs/design/external-backends.md`, PortalAIHost operates under a **strict read-only boundary** with every third-party local tool:
1. **Never write, move, rename, delete, or inject files** into another tool's installation directory, `models/` / `ckpts/` / `loras/` folders, `custom_nodes/`, or YAML/JSON config files.
2. **Never auto-install, update, launch, or kill** another tool's process behind the user's back. Detection is passive (filesystem read + loopback probe with 1 s timeout); the user explicitly enables any detected tool or model folder.
3. **Loopback only:** Local backend connectors must resolve strictly to `127.0.0.1` or `::1` (no redirects followed, response sizes capped, untrusted field escaping).
4. **Upstream licences preserved:** Reusing a model file discovered in ComfyUI, Wan2GP, or LTX Desktop does not alter that model's upstream licence; PortalAIHost displays the source tool and known licence warning where applicable (and refuses to index known territory-excluded models such as HunyuanVideo 1.5 if identified by hash/metadata).

### 4.2 ComfyUI
- **Official repository:** <https://github.com/comfyanonymous/ComfyUI> | Desktop app: <https://www.comfy.org/>
- **Quantised loaders:**
  - **FP8 / INT8:** Native ComfyUI loaders (`UNETLoader` / `CheckpointLoaderSimple`) support FP8 and ComfyUI INT8 safetensors out of the box.
  - **GGUF:** Supported via `city96/ComfyUI-GGUF` (<https://github.com/city96/ComfyUI-GGUF>), loading `.gguf` diffusion models from `models/diffusion_models/` or `models/unet/`.
- **Low-VRAM offload & automatic selection:**
  - Modern ComfyUI uses **Dynamic VRAM** automatically; for constrained GPUs (8–16 GB), `--lowvram` (splits transformer layers, keeps text encoders on CPU) or `--novram` (heavy offload fallback) can be configured by the user in ComfyUI Desktop Settings or launch args.
  - **PortalAIHost auto-pick + user override:** PortalAIHost reads available GPU VRAM and system RAM to recommend the highest-fit quantisation (`GGUF Q4_K_M` for 12–16 GB VRAM, `INT8/FP8` for 16–24 GB VRAM, `BF16` for 32 GB+ VRAM), while always exposing an explicit per-model override dropdown in Settings.
- **Read-only auto-detection (Windows):**
  - **ComfyUI Desktop:** Inspect `%APPDATA%\ComfyUI\extra_models_config.yaml` (read-only) and standard desktop install root `%LOCALAPPDATA%\Programs\@comfyorgcomfyui-electron` (`ASSUMPTION` — confirm installer path on target Windows builds) plus user-configured base paths from the YAML.
  - **ComfyUI Portable / Git install:** User-selected folder (or optional scan of common roots if user clicks "Detect"), reading `extra_model_paths.yaml` (read-only) and indexing `models/{diffusion_models,checkpoints,loras,vae,text_encoders,latent_upscale_models}`.
  - **Backend API:** Loopback HTTP + WebSocket on `http://127.0.0.1:8188` (`/system_stats`, `/object_info`, `/prompt`, `/history`, `/view`). Mature, stable, and the **primary recommended local video backend** for LTX-2.x and other non-`sd.cpp` video models.

### 4.3 Wan2GP (`DeepBeepMeep/WanGP`)
- **Official repository:** <https://github.com/deepbeepmeep/WanGP> (formerly *Wan2GP*).
- **Licence:** **WanGP Community License 2.0** — free for local use, internal company use, personal modifications, and commercial use of generated outputs; **prohibits** selling, white-labelling, bundling into a paid product, or offering a hosted/paid SaaS using WanGP without a separate agreement. Weights inside `ckpts/` / `models/` retain their respective third-party upstream licences.
- **Install detection & read-only model reuse:**
  - Detect user-pointed WanGP root (presence of `wgp.py` + `ckpts/` or `models/`).
  - Index compatible Wan 2.1 / Wan 2.2 / LTX checkpoints and LoRAs **read-only** so PortalAIHost (or ComfyUI) can reference them without duplicating 20–50 GB of weights.
- **Gradio API stability assessment (optional backend connector):**
  - **Gradio HTTP API (`wgp.py --listen --server-port 7860`, optional `--auth` / `WANGP_AUTH_PASSWORD`):** **NOT stable enough for a supported connector.** Gradio UI endpoint indices and component payloads shift frequently across WanGP updates, and third-party launchers (e.g., Stability Matrix) introduce dependency/wrapper mismatches (`gradio.Error` breakage, reconnect loops).
  - **Alternative programmatic paths:** WanGP offers a headless CLI queue (`python wgp.py --process queue.json` / `.zip` with dry-run validation) and an in-process Python API (`shared.api.init(root=...)` / `session.submit_task(...)`).
  - **Recommendation:** Support **read-only model folder reuse** in v1. Do **not** build a Gradio API connector. If demand warrants an optional backend later, evaluate the headless `--process` JSON queue only after verifying WanGP Community License 2.0 compliance (ensuring PortalAIHost never bundles or white-labels WanGP).

### 4.4 LTX Desktop (`Lightricks/LTX-Desktop`)
- **Official repository:** <https://github.com/Lightricks/LTX-Desktop> (active beta; Windows, Linux CUDA, Apple Silicon macOS).
- **Architecture:** Electron + React/TypeScript frontend managing a local Python/FastAPI backend.
- **Licence:** Dual-layer — **Apache-2.0** for the application source code; **LTX-2.x Community License** (paid Commercial Use Agreement required for entities with **annual revenues of \$10M or more**, per [Section 2.1](https://github.com/Lightricks/LTX-2/blob/main/LICENSE-2_x)) for the gated model weights downloaded during first-run Hugging Face setup.
- **Read-only model reuse:**
  - LTX Desktop stores ~100–160 GB of LTX-2.x transformers, Gemma 4 text encoders, VAEs, spatial upscalers, and IC-LoRAs in its local `models/` directory.
  - PortalAIHost can detect/accept the LTX Desktop `models/` path **read-only** so users who already authenticated with Hugging Face in LTX Desktop do not need a second 100 GB download.
- **External backend & Media Studio interop:**
  - **Local FastAPI backend:** Because LTX Desktop is currently in beta and its internal FastAPI port, auth, and route schemas are not published as a stable public contract (`ASSUMPTION` — re-verify upon v1.0 stable release), PortalAIHost should **not** couple to its private FastAPI routes yet.
  - **Media Studio clip/project interop:** Clean v1 interop is **read-only file/clip import** — Media Studio imports rendered MP4/WAV clips (and optional JSON prompt/seed sidecars, if exported) from LTX Desktop's user-chosen output folder. Native timeline project import is deferred until Lightricks documents a stable project schema (`ASSUMPTION`).

### 4.5 Compatibility Matrix

| Tool | Official Source | Auto-Detect (Read-Only) | Reuse Models / LoRAs (Read-Only) | Use as PortalAIHost Backend | Media Studio Interop | Key Caveat |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| **ComfyUI** (Desktop & Portable) | <https://github.com/comfyanonymous/ComfyUI> <br> <https://www.comfy.org/> | **Yes** (loopback `:8188` probe + read-only YAML/folder inspect) | **Yes** (`diffusion_models`, `loras`, `vae`, `text_encoders`, `latent_upscale_models`) | **Yes — Primary** (HTTP/WS `/prompt` API; supports LTX-2.x, GGUF, FP8, ROCm/CUDA) | **Yes** (direct MP4 + audio clip handoff via Host job API) | User must start ComfyUI; custom nodes (`ComfyUI-GGUF`, `ComfyUI-LTXVideo`) managed by user. |
| **Wan2GP** (`WanGP`) | <https://github.com/deepbeepmeep/WanGP> | **Manual / Opt-in folder** (`wgp.py` + `ckpts/`) | **Yes** (`ckpts/` & `models/` read-only index) | **No (Gradio unstable)**; headless `--process` deferred/experimental only | Indirect (via reused weights or imported output clips) | WanGP Community License 2.0 forbids bundling/white-labelling; Gradio API drifts. |
| **LTX Desktop** | <https://github.com/Lightricks/LTX-Desktop> | **Manual / Opt-in folder** (`models/` directory) | **Yes** (avoids duplicate 100–160 GB LTX-2.x download) | **Deferred** (app is beta; internal FastAPI contract unversioned) | **Clip import (v1)**; project timeline import deferred | Weights remain subject to LTX-2.x Community License (paid licence required at **annual revenues of \$10M or more**). |

*Strict rule across every row: PortalAIHost never writes to, modifies, or manages files inside any external tool's directories.*

---

## 5. Google Flow / Veo Optional Cloud Backend *(Deferred Post-v1)*

> **v1 Scope Cut:** The Google Veo cloud connector is **deferred out of `v1`**. `v1` ships only the **ComfyUI bridge + read-only external folder reuse**. The specification below governs the post-v1 Veo connector when implemented.

### 5.1 Official APIs Only (No Google Flow Scraping)
- **Google Flow** is a consumer creative web application powered by Veo models and has **no official public developer API**. PortalAIHost must **never** scrape Flow, replay browser cookies, or call unofficial third-party Flow wrappers.
- All cloud Veo requests must go strictly through official Google developer endpoints:
  - **Gemini API (Google AI Studio):** <https://ai.google.dev/gemini-api/docs/video> (API-key authentication via `google-genai` REST/SDK).
  - **Google Cloud Vertex AI:** <https://cloud.google.com/vertex-ai/generative-ai/docs/video/overview> (for enterprise/GA endpoints such as `veo-3.1-generate-001`, using Google Cloud project credentials / IAM).

### 5.2 Privacy, Defaults & Credential Storage
- **Off by default:** The Veo cloud connector is disabled on fresh installs and upgrades. No outbound cloud requests ever occur unless the user explicitly enables the connector in Settings and configures their own key.
- **Bring Your Own Key (BYO):** The user supplies their own Gemini API key (or Vertex AI credentials). Keys are stored in **Windows Credential Manager** (per-user encrypted credential vault), never written in plaintext to settings JSON, never logged, and never exposed to calling Portal apps.
- **Per-app grant:** Mirrors `docs/design/external-backends.md` — client apps require an explicit user grant to invoke cloud video backends (off by default).

### 5.3 Mandatory Pre-Render Cost Estimate & Confirmation Gate
Before **every** cloud Veo render job (no silent background renders), PortalAIHost / the calling app must present a confirmation dialog containing:
1. **Explicit privacy warning (verbatim):**
   > **`cloud: uploads your prompt and images`**
2. **Pre-render cost estimate:** Calculated as `duration_seconds × per_second_rate` for the chosen model tier, resolution, and audio setting (e.g., `"Estimated cost: $0.50 (5 s × $0.10/s — Veo 3.1 Fast, 720p with audio). Verify current Google pricing; failed requests are not billed."`).
3. **Explicit user confirmation button** (e.g., **Confirm & Upload to Google**) — cancelling aborts with zero network traffic.

### 5.4 Current Veo Models, Pricing & Terms (Verified)
Per official Google Vertex AI / Gemini API documentation (rates in USD per second of generated output; 1 billing count = 1 second; failed / non-200 requests are not charged):

| Model Tier | Resolution | Video Only (No Audio) | Video + Native Audio | Notes |
| :--- | :--- | :--- | :--- | :--- |
| **Veo 3.1 Lite** | 720p <br> 1080p | \$0.03 / s <br> \$0.05 / s | \$0.05 / s <br> \$0.08 / s | Lowest-cost drafting tier |
| **Veo 3.1 Fast** | 720p <br> 1080p <br> 4K | \$0.08 / s <br> \$0.10 / s <br> \$0.25 / s | \$0.10 / s <br> \$0.12 / s <br> \$0.30 / s | Fast prototyping & iteration |
| **Veo 3.1 Standard** (`veo-3.1-generate-001` GA on Vertex AI) | 720p / 1080p <br> 4K | \$0.20 / s <br> \$0.40 / s | \$0.40 / s <br> \$0.60 / s | Highest quality, up to 8 s @ 24 fps |

- **API lifecycle note:** Preview model IDs on Gemini API (e.g. `veo-3.1-generate-preview`) rotate and deprecate over time, while GA identifiers (`veo-3.1-generate-001`, legacy `veo-2.0-generate-001`) are hosted on Vertex AI. PortalAIHost should treat the rate table as an informational estimate and link directly to Google's live pricing page (<https://ai.google.dev/pricing> and <https://cloud.google.com/vertex-ai/generative-ai/pricing>).
- **Watermarking & Terms:** All Veo outputs embed an invisible **SynthID** digital watermark in both video pixels and audio waveforms. Usage is subject to Google's Generative AI / Cloud Terms of Service and Prohibited Use Policy.

---

## 6. Feedback & Learning

To improve local hardware matching and video workflow reliability without compromising user privacy:
- **Local outcome tracking (on-device only):** Record anonymous, local-only job metrics (model family, quantisation, GPU VRAM tier, success/OOM status, wall-clock seconds) so PortalAIHost can refine its automatic quantisation picker on that machine (e.g., stepping down from INT8 to GGUF Q4_K_M after an OOM).
- **User feedback hooks:** Provide lightweight thumbs-up / report-issue feedback in Settings / job history for external tool detection misses, VRAM auto-pick mismatches, and Veo cost-estimate clarity.
- **Privacy boundary:** Diagnostics and user-submitted feedback **never** include prompts, reference images, generated video/audio, API keys, or local file paths outside sanitised error codes.

---

## 7. Test Plan (Automated Offline & Integration Checks)

All checks below run offline with mock HTTP/ComfyUI handlers and temporary fixture folders (no live downloads, no real Hugging Face tokens, and no real cloud Veo billing during tests):

1. **Store & Licence Allow-List Gate Tests:**
   - Assert Store build (`IsStoreBuild == true`) rejects `LTX-2.5` (`store_eligible: false`, `annual revenues of $10M or more` threshold) and never surfaces `HunyuanVideo-1.5` (`NOT LICENSED FOR UK USE`).
   - Assert Personal build rejects `HunyuanVideo-1.5` in both catalogue loading and read-only external folder indexing (detecting `HunyuanVideo-1.5` path/repo metadata and excluding it from UK builds).
   - Assert Personal build displays the LTX-2.x Community License notice (`annual revenues of $10M or more` per `LICENSE-2_x` Section 2.1) before activating LTX-2.x workflows.
2. **`v1` Read-Only Folder Reuse & ComfyUI Bridge Tests:**
   - Snapshot file timestamps, byte sizes, and directory listings across simulated ComfyUI (`extra_models_config.yaml` + `models/`), Wan2GP (`ckpts/`), and LTX Desktop (`models/`) fixtures; run discovery and indexing, then assert **zero files created, modified, renamed, or deleted** in any external folder.
   - Assert ComfyUI bridge enforces strict loopback (`127.0.0.1` / `::1` only), rejects non-loopback hosts, and refuses HTTP redirects.
   - Assert VRAM/RAM quantisation picker selects `GGUF Q4_K_M` (12–16 GB), `INT8/FP8` (16–24 GB), `BF16` (32 GB+), and steps down cleanly after a simulated OOM failure.
3. **Storage & Download Budget Gate Tests:**
   - Assert model/cache budget checks block a queued download when free disk space is below `required_bytes + safety_headroom_bytes`, returning a user-facing error without partial file corruption.
4. **Veo Cost-Confirm & Spend-Budget Test *(Post-v1 Cloud Connector)*:**
   - **Pre-render Cost-Confirm Gate:** Submit a Veo render job (e.g., 5 s Veo 3.1 Fast 720p with audio = `\$0.50` estimate) against a mock HTTP handler. Assert the confirmation modal is required with verbatim `"cloud: uploads your prompt and images"` and calculated cost (`duration_seconds × per_second_rate`).
   - **Cancel Path:** Click **Cancel** in the confirmation modal and assert **0 outbound HTTP requests** were sent and **0 bytes** uploaded.
   - **Confirm Path & Budget Cap:** Click **Confirm & Upload to Google** and assert **exactly 1** authenticated request is dispatched using the Credential Manager BYO key; also assert that a job exceeding the user's configured per-job or monthly spend budget cap is **blocked prior to network dispatch** and that Veo defaults to **OFF** on fresh install/upgrade.

---

## 8. Open Assumptions & Verification Checklist (Before Implementation)

Items marked `ASSUMPTION` above must be pinned before writing implementation code or signing catalogue entries:
1. Pin exact Hugging Face commit SHAs, file byte sizes, and SHA-256 checksums for `Lightricks/LTX-2.5` safetensors and community GGUF quantisations.
2. Confirm default Windows install path of ComfyUI Desktop (`%LOCALAPPDATA%\Programs\@comfyorgcomfyui-electron`) across current releases.
3. Confirm whether Lightricks publishes a stable local FastAPI or timeline project schema for `Lightricks/LTX-Desktop` when it exits beta.
4. Confirm owner legal sign-off on Store vs. Personal catalogue treatment for LTX-2.x's **annual revenues of \$10M or more** Community License (`LICENSE-2_x` Section 2.1).
5. Re-verify current Gemini API vs. Vertex AI Veo model IDs and per-second rate table at post-v1 implementation time.
