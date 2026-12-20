# Build spec: more video and image models (row 109)

Status: build plan for owner review. Research and licence findings are already in `docs/specs/ltx-video.md`;
the draft catalogue entries are in `docs/catalogue-gen-images.proposed.json`, `docs/catalogue-gen-wan22.proposed.json`
and `docs/catalogue-gen-lora.proposed.json`. **Reuse those; this spec only decides what to add, how the fit figures
are made honest, and what needs the owner.**

## 1. What the catalogue holds today (`catalogue/catalogue-gen.json`, signed)

Video: `wan2.1-t2v-1.3b` (min 8 GB, measured on an RX 6600: 274 s for 832x480x17, 7.5 GiB peak), `wan2.2-ti2v-5b-q4`
(6), `wan2.2-ti2v-5b-q8` (8), `wan2.1-flf2v-14b-q4` (12), `wan2.1-vace-1.3b-q8` (6). Image: `sd-1.5` (4).

## 2. Requested models and verdicts

| Model | Runs where | Licence | Verdict |
|---|---|---|---|
| FLUX.1 schnell, FLUX.2 klein 4B (q4) | sd.cpp (pinned build) | Apache-2.0 | add; proposed entries exist |
| Qwen-Image 2512, Qwen-Image-Edit 2511 (q4) | sd.cpp | Apache-2.0 | add; edit model needs the image-input route |
| Z-Image Turbo (q4) | sd.cpp | Apache-2.0 | add |
| Wan 2.2 A14B (q4/q8) | sd.cpp | Apache-2.0 | add, but 12 GB+ cards only; honest "no" on 8 GB |
| LTX-2.5 (22B) | ComfyUI bridge, not sd.cpp | LTX community licence (gated; revenue limit) | Personal build metadata only; never auto-downloaded; Store build shows nothing |
| HunyuanVideo 1.5 | sd.cpp or ComfyUI | Tencent licence excludes the UK, EU and South Korea | NOT added to any catalogue the owner ships from the UK (see `ltx-video.md` section 3) |
| Veo 3.1 | cloud only (Gemini API or Vertex) | Google terms, SynthID | a cloud provider under row 112 (adapter after fal/Replicate), with the same confirm-price gate |

Dropped from the list: "Happy Horse". No source for it could be given, so it is not in this spec until the owner supplies a link.

### Licence sources (model cards read 20/12/2026)

A catalogue entry is added only when its model card states the licence. What each card says (page text only):

| Model | Evidence read 20/12/2026 (exact URLs) | Licence id | Rests on |
|---|---|---|---|
| FLUX.1 schnell | https://huggingface.co/black-forest-labs/FLUX.1-schnell (card; its LICENSE path returned 404) and the official repository https://github.com/black-forest-labs/flux (README table lists schnell as apache-2.0 and links https://github.com/black-forest-labs/flux/blob/main/model_licenses/LICENSE-FLUX1-schnell, plain Apache 2.0 text, fetched 20/12/2026) | apache-2.0 | Black Forest Labs' own repository: licence text plus README table. Gated download (agree to share Hugging Face details); no commercial or revenue limit stated |
| FLUX.2 klein 4B | https://huggingface.co/black-forest-labs/FLUX.2-klein-4B (card) and https://huggingface.co/black-forest-labs/FLUX.2-klein-4B/blob/main/LICENSE.md | apache-2.0 | LICENSE file (plain Apache text) plus card. The 4B card says the 9B models use a non-commercial licence: only the 4B is added; the 9B card was not read, so nothing 9B is ever listed |
| Z-Image Turbo | https://huggingface.co/Tongyi-MAI/Z-Image-Turbo (card; no LICENSE file there, 404) and https://github.com/Tongyi-MAI/Z-Image/blob/main/LICENSE | apache-2.0 | GitHub repo LICENSE file plus card metadata |
| Qwen-Image 2512 | https://huggingface.co/Qwen/Qwen-Image-2512 (card; no LICENSE file there, 404) and https://github.com/QwenLM/Qwen-Image/blob/main/LICENSE | apache-2.0 | GitHub repo LICENSE file (copyright Alibaba Cloud) plus card metadata |
| Qwen-Image-Edit 2511 | https://huggingface.co/Qwen/Qwen-Image-Edit-2511 (card, has a License Agreement section naming Apache 2.0; no LICENSE file there, 404) and the Qwen-Image GitHub LICENSE above | apache-2.0 | Card text plus the GitHub repo LICENSE file |
| Wan 2.2 TI2V 5B | https://huggingface.co/Wan-AI/Wan2.2-TI2V-5B (card; links LICENSE.txt, not fetched) | apache-2.0 | Card text and metadata; conduct limits only (no harm, misinformation, vulnerable groups) |
| Wan 2.2 T2V A14B | https://huggingface.co/Wan-AI/Wan2.2-T2V-A14B (card) | apache-2.0 | Same as 5B |

Evidence status: the rows above are evidence read on 20/12/2026, not a legal review; where a row rests on card metadata only it is unverified (Wan 2.2 rows). The coordinator asked that schnell stay timing-only (out of the catalogue and any Store build) until the licence text from the official repository is recorded; that is now recorded above, and the owner still decides on signing. Entries stay in `*.proposed.json`, unsigned and
not offered, until the owner signs; every model download needs the owner's OK. Anything a card does not state stays out.

## 3. Honest fit figures for 8 GB

Rule: a figure is quoted as measured only when this repo timed it on the owner's RX 6600 (`VideoFit.Measured`).
Everything else shows the planner's memory verdict (yes, tight, no) and no time. Today's measured entry: Wan 2.1 1.3B.
Planned measurements, each in the test folder with the owner's OK per download:
- FLUX.2 klein 4B q4 at 1024 px: expected to fit 8 GB; time unmeasured until run.
- Z-Image Turbo q4, Qwen-Image 2512 q4: Qwen at q4 is about 12 GB of weights, so it will say "no" or "tight with offload"
  on 8 GB; the planner decides, we do not promise.
- Wan 2.2 TI2V 5B q4: min 6 GB in the catalogue; verify before it is advertised for 8 GB cards.
A catalogue `min_vram` is the marketed card size (the planner already allows 5% slack, so a "8 GB" card at 7.96 GiB
passes); never set it to the measured peak.

## 4. Work

1. Review the three proposed JSON files against the `catalogue.schema.json` and add missing fit/licence fields.
2. Engine check: confirm the pinned sd.cpp build (master-1206-baf0da0) accepts each model family (flux, qwen-image,
   z-image, wan 2.2). If a family needs a newer build, that is a pin bump (new SHA-256, owner approval), not a catalogue
   edit.
3. Planner and fit: add per-family memory formulas to `GenerationPlanner`/`VideoFit` only from measurements;
   unknown stays `unknown`, not `yes`.
4. Image models need an image job route already used by `sd-1.5`; reuse it, with per-model default steps/cfg/sampler in
   the catalogue entry (FLUX schnell 4 steps, cfg 1).
5. Signing: the catalogue is signed with the owner's key (`scripts/sign-catalogue.ps1`). I add entries and tests; the
   owner signs. Until signed, entries ship only in a `*.proposed.json` and are not offered.
6. Tests: catalogue loader accepts the entries; fit gives the stated verdicts for 4, 6, 8, 12, 24 GB cards; licence
   gating (Store build hides non-`commercial_ok`).

## 5. Batches

1. Entries and engine check for FLUX.2 klein, Z-Image Turbo, FLUX.1 schnell (small, likely to fit 8 GB).
2. Qwen-Image and Qwen-Image-Edit with honest tight/no verdicts.
3. Wan 2.2 family (5B for 8 GB, A14B marked 12 GB+).
4. LTX-2.5 Personal metadata + ComfyUI route (only if the owner wants the revenue-limit notice).

## 6. Needs the owner

- OK per model download for timing runs (sizes: FLUX.2 klein q4 about 2.5 GB, Z-Image q4 about 4 GB, Qwen-Image q4
  about 12 GB, Wan 2.2 5B q4 about 3 GB; check exact sizes from the entries before asking).
- Signing the catalogue after each batch.
- Decision: is HunyuanVideo excluded for good (UK licence)? Default here: yes.
