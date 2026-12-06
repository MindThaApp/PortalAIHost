# Owner decisions (living list)

One line per item: what it is, the options, the recommendation, and what it blocks.
Only these wait for the owner: Store submits, pricing and money, paid API runs, legal, licence and privacy wording,
deleting user data, creating repos or accounts, and brand or identity choices. Everything else proceeds on a default.

## Open (waiting on the owner)

1. **SFace face-recognition licence.** The SFace weights were trained on MS-Celeb-1M. Options: clear it (then set `licence_class: commercial_ok` and `licence_review: cleared` in `engine/vision.lock.json` and `VisionModelRegistry.BuiltIn`), or keep faces out of the Store build. Recommendation: keep faces out of the Store until a written licence check is done; portable and personal builds keep them. Blocks: face finding in the Store package.
2. **Submit 1.0.9 to the Store.** Needs the owner's go once the package is built and the packaged smoke test has passed. Blocks: release of 1.0.9.
3. **Merge the 1.0.8 branch (`host/aac-mf`) into main.** Held until the packaged install-and-smoke test passes after testing resumes, then the Orchestrator's command. Blocks: main matching the certified 1.0.8.
4. **Music generation and stem separation on the Host.** Options: schedule it (about a week), or leave it. First step would be a licence check of the ACE-Step and Demucs weights. Recommendation: do the licence check first, then decide. Blocks: the new Music Portal app.
5. **Native review of machine translations.** The 1.0.8 What's new, the 1.0.9 text and the 19 user guides were translated by machine. Options: ship as they are, or pay for a native check per language. Recommendation: ship now, check the top languages first. Blocks: nothing.
6. **Turn on "Relay access key" in Host Settings** (Other devices > Also reach this PC away from home). The relay is already updated. Owner action.
7. **Back up the signing key folder** `%LOCALAPPDATA%\PortalAIHost-signing-key\` (the `.pem` and `sentry-dsn.txt`). Owner action; losing the key blocks catalogue signing.
8. **Hardware tests on the NVIDIA and Best-tier PCs.** Owner action; blocks the "tested on real hardware" claim for those tiers.

## Proceeding on default (the owner may override)

- **Windows N editions have no AAC fallback.** MP4 sound uses the Windows audio encoder; without the Media Feature Pack the Host returns the clear `audio_encoder_missing` error. Recommendation in use: keep it that way.
- **ffmpeg's native AAC is not used.** Revisit in a later version if the Windows encoder proves a problem.
- **Faces and the custom-model slot are for the personal build.** `PORTAL_CUSTOM_MODELS` is read only from an owner-only local folder, never copied, never in git, the package or the signed catalogue.
- **Photo OCR is not on the Host yet.** AI Portal was told to plan for it later; PDF OCR stays separate.
- **Machine-translated guides ship without native review** (see Open 5).
- **Embedding model for photo search** is chosen for a commercial licence (Apache-2.0 or MIT) and checked on both code and weights.

## Decided

- 2026-12-05, owner: sd.cpp licence approved.
- 2026-12-05, owner: the upscale list file was already signed; the relay is deployed.
- 2026-12-05, owner: Pocket TTS (CC-BY-4.0, free) pinned for voice cloning, with a consent field required in the API.
- 2026-12-05, owner via Orchestrator: MP4 audio uses the Windows Media Foundation AAC encoder, stock pinned ffmpeg, a clear error and no fallback.
- 2026-12-06, owner: 1.0.8 is certified by the Store.
- 2026-12-06, owner: 1.0.9 contains the vision groundwork, refreshed guides, cleanups and the 20-language text; faces stay in portable builds only.
