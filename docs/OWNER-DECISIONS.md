# Owner decisions (living list)

One line per item: what it is, the options, the recommendation, and what it blocks.
Only these wait for the owner: Store submits, pricing and money, paid API runs, legal, licence and privacy wording,
deleting user data, creating repos or accounts, and brand or identity choices. Everything else proceeds on a default.

## Open (waiting on the owner)

1. **Native review of machine translations.** The 1.0.8 What's new, the 1.0.9 text and the 19 user guides were translated by machine. Options: ship as they are, or pay for a native check per language. Recommendation: ship now, check the top languages first. Blocks: nothing.
2. **Turn on "Relay access key" in Host Settings** (Other devices > Also reach this PC away from home). The relay is already updated. Owner action.
3. **Hardware tests on the NVIDIA and Best-tier PCs.** Owner action; blocks the "tested on real hardware" claim for those tiers.
4. **ACE-Step licence clearance (music creation and stems).** Check the weight licence and the training-data terms. Until cleared, ACE-Step stays `non_commercial` with `licence_review: pending` in `engine/music.lock.json`, the Store gate refuses it, and the Store build reports music and stems as `no_model`. Recommendation: clear both before any Store music work. Blocks: the Store phase only; the personal build proceeds (docs/design/music-stems.md).
5. **"Made with Portal" tag on music files.** Options: no tag; an optional short metadata comment (`Made with Portal`, no PC, user or path info); an audible watermark. Recommendation and default in use: no audible watermark, no required tag, metadata comment off. Also to check before the Store phase: whether the EU AI Act's machine-readable marking of generated audio applies to a local Store app; if so, a metadata marker (never audible) meets it. Blocks: nothing now.
6. **Retention of Host-made music and stems results.** Stems of a long song are about 1 GB. Options: keep everything (manual "Clear music results" in Settings), or delete results 7 days after the job finished (only the Host's own files by name pattern). Recommendation: 7 days. Default until decided: nothing is deleted automatically. Blocks: nothing.

## Proceeding on default (the owner may override)

- **Windows N editions have no AAC fallback.** MP4 sound uses the Windows audio encoder; without the Media Feature Pack the Host returns the clear `audio_encoder_missing` error. Recommendation in use: keep it that way.
- **ffmpeg's native AAC is not used.** Revisit in a later version if the Windows encoder proves a problem.
- **SFace in the Store build: excluded** by the licence gate until the owner clears the MS-Celeb-1M question; the personal build may use it (Orchestrator, 2026-12-06).
- **Faces and the custom-model slot are for the personal build.** `PORTAL_CUSTOM_MODELS` is read only from an owner-only local folder, never copied, never in git, the package or the signed catalogue.
- **Photo OCR is not on the Host yet.** AI Portal was told to plan for it later; PDF OCR stays separate.
- **Machine-translated guides ship without native review** (see Open 1).
- **Embedding model for photo search** is chosen for a commercial licence (Apache-2.0 or MIT) and checked on both code and weights.
- **Music and stems routes, phases 1-2 (defaults picked by the Host):** a generate job without `duration_s` makes 30 s, an extend without `extend_s` adds 30 s, a loop without `bars` has 4 bars (4/4 time); `duration_s` on extend or loop and `count` over 1 on extend are `unsupported_parameter`; `lyrics` with `instrumental` left out (default true) is refused, as the contract says. Until the ffmpeg audio pipeline lands (phase 4) the Host offers `wav` only (24-bit, sample peak held at -1 dBFS); `flac` and `mp3` answer `unsupported_parameter`. WAV uploads are checked by the Host itself, other audio types need ffmpeg. `fits_this_pc` is true and `plan` is left out until the real worker reports its memory (phase 3). The Store gate's checks for music are C# tests that run the PowerShell gate, like the existing vision gate tests (not Pester). The gate now also runs on every Store layout, not only when the vision helper is staged.

## Decided

- 2026-12-05, owner: sd.cpp licence approved.
- 2026-12-05, owner: the upscale list file was already signed; the relay is deployed.
- 2026-12-05, owner: Pocket TTS (CC-BY-4.0, free) pinned for voice cloning, with a consent field required in the API.
- 2026-12-05, owner via Orchestrator: MP4 audio uses the Windows Media Foundation AAC encoder, stock pinned ffmpeg, a clear error and no fallback.
- 2026-12-06, owner: 1.0.8 is certified by the Store.
- 2026-12-06, owner: 1.0.9 contains the vision groundwork, refreshed guides, cleanups and the 20-language text; faces stay in portable builds only.
- 2026-12-06, owner via Orchestrator: MP4 AAC uses the Windows encoder for this version; `host/aac-mf` goes into the next release line (1.0.9) as normal, after review and tests; ffmpeg native AAC next version.
- 2026-12-06, Orchestrator: signing key and `sentry-dsn.txt` are backed up and hash-verified in the owner's backup folder.
- 2026-12-06, coordinator: local API server (spec 26 s3) is owned by the Host in its Settings as "tool tokens": off by default, per-token limits, the user approves each token in the Host, no API to mint or revoke tokens; AI Portal may deep-link to the Host page. Scheduled for 1.0.10, after 1.0.9.
- 2026-12-06, coordinator: `serves_from` (this_pc / paired_pc + route lan|relay) on /host/status and /host/capabilities approved; old Hosts read as unknown, never this_pc. Host decision: the read-only field goes into 1.0.9 (no routing change); the `X-Portal-Local-Only` refusal flag (409 remote_route_refused) changes FallbackRouter and goes to 1.0.10 with tool tokens.
- 2026-12-06, Host (default picked, override if wanted): `serves_from` while the paired PC is unreachable and no fallback is set stays `paired_pc` with `route` omitted (requests still go to that PC and fail); once the PC is known to be away and the fallback is `local` it reads `this_pc` at once, before the first laptop-model request. In client mode before the link has reported, it reads `unknown`.
- Proceeding on default (see list above): the photo-search embedding model (SigLIP 2 base, Apache-2.0, about 690 MB) is bundled in the Store package, which grows from about 1.07 GB to about 1.76 GB; override if a download-on-demand add-on is preferred.
- 2026-12-06, owner (standing rule): Store versions stay safe and licence-clean; personal versions are more capable. The personal Host build may load non-commercial models (SFace, InsightFace, MUSDB Demucs) and Python add-ons from an owner-only local folder, never in the Store package or catalogue.
- 2026-12-06, owner via Orchestrator: Host "Music creation" and "Stems" are scheduled after 1.0.9: ACE-Step as a Python add-on first for the personal build, a native port later for the Store.
- 2026-12-06, owner: Store submits are delegated to the Orchestrator. The Host prepares the 1.0.9 submit set and reports when its gates are green (tests, packaged smoke test once testing resumes).
- Proceeding on default: Settings redesign (docs/design/settings-redesign.md): live status cards, video encoder inside "Models and storage", no guided setup flow yet. About 34 hours in four steps, planned for 1.0.10; the two wrong screen-reader texts (SettingsAllowReplace, SettingsEaseOffAppBusy) are fixed in the first step.
