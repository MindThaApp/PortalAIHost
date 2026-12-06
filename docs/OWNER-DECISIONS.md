# Owner decisions (living list)

One line per item: what it is, the options, the recommendation, and what it blocks.
Only these wait for the owner: Store submits, pricing and money, paid API runs, legal, licence and privacy wording,
deleting user data, creating repos or accounts, and brand or identity choices. Everything else proceeds on a default.

## Open (waiting on the owner)

1. **Native review of machine translations.** The 1.0.8 What's new, the 1.0.9 text, the 1.0.10 text (What's new cards, Store listing and the Tool access guide section in all 19 other languages) and the 19 user guides were translated by machine. Options: ship as they are, or pay for a native check per language. Recommendation: ship now, check the top languages first. Blocks: nothing.
2. **Turn on "Relay access key" in Host Settings** (Other devices > Also reach this PC away from home). The relay is already updated. Owner action.
3. **Hardware tests on the NVIDIA and Best-tier PCs.** Owner action; blocks the "tested on real hardware" claim for those tiers.

4. **Working with other local AI apps (Jan, Ollama, LM Studio).** Design in `docs/design/external-backends.md`. Options: (A) the Host forwards model requests to those apps on this PC; (B) those apps use the Host, first as an OpenAI-compatible provider (already works with a tool token, needs a docs panel), later as an MCP server. Recommendation: build A with the B docs panel first (about 3 days), loopback only, a separate per-app grant; MCP later, read-only, after a security review. UI name agreed: "Works with", crediting each app by name. Wider field (GPT4All, KoboldCpp, llama.cpp, oobabooga, LocalAI, vLLM, Msty, AnythingLLM) is in section 8: wave 1 Ollama, LM Studio, Jan, llama.cpp; the rest are data profiles, no code change. Blocks: nothing until the owner picks the order.

## Proceeding on default (the owner may override)

- **Windows N editions have no AAC fallback.** MP4 sound uses the Windows audio encoder; without the Media Feature Pack the Host returns the clear `audio_encoder_missing` error. Recommendation in use: keep it that way.
- **ffmpeg's native AAC is not used.** Revisit in a later version if the Windows encoder proves a problem.
- **SFace in the Store build: excluded** by the licence gate until the owner clears the MS-Celeb-1M question; the personal build may use it (Orchestrator, 2026-12-06).
- **Faces and the custom-model slot are for the personal build.** `PORTAL_CUSTOM_MODELS` is read only from an owner-only local folder, never copied, never in git, the package or the signed catalogue.
- **Photo OCR is not on the Host yet.** AI Portal was told to plan for it later; PDF OCR stays separate.
- **Machine-translated guides ship without native review** (see Open 1).
- **Embedding model for photo search** is chosen for a commercial licence (Apache-2.0 or MIT) and checked on both code and weights.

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
- Proceeding on default (Host 1.0.10, tool tokens): the user creates each tool token on a Host page (the create dialog showing the limits is the approval) and copies it once; scopes chat / embeddings / images / video / speech (read-only status always allowed; ease-off, faces, picture embeddings and device model control never); defaults 30 requests per minute, 1 at a time, 30-day expiry (never-expiring allowed); at most 16 active tokens; switching tool access off keeps the tokens but refuses them (403 tool_access_off). Override any of these if wanted.
- Proceeding on default (Host 1.0.10, `X-Portal-Local-Only`): in client mode a local-only request runs on this PC's own model whenever the user allows it (`client_fallback` local), even while the paired PC is reachable, and does not change `serves_from` or the Home chip; with fallback none it is refused with 409 `remote_route_refused`. The rule covers every model route, including `/host/capabilities`.
- Proceeding on default (see list above): the photo-search embedding model (SigLIP 2 base, Apache-2.0, about 690 MB) is bundled in the Store package, which grows from about 1.07 GB to about 1.76 GB; override if a download-on-demand add-on is preferred.
- 2026-12-06, owner (standing rule): Store versions stay safe and licence-clean; personal versions are more capable. The personal Host build may load non-commercial models (SFace, InsightFace, MUSDB Demucs) and Python add-ons from an owner-only local folder, never in the Store package or catalogue.
- 2026-12-06, owner via Orchestrator: Host "Music creation" and "Stems" are scheduled after 1.0.9: ACE-Step as a Python add-on first for the personal build, a native port later for the Store.
- 2026-12-06, owner: Store submits are delegated to the Orchestrator. The Host prepares the 1.0.9 submit set and reports when its gates are green (tests, packaged smoke test once testing resumes).
- Proceeding on default: Settings redesign (docs/design/settings-redesign.md): live status cards, video encoder inside "Models and storage", no guided setup flow yet. About 34 hours in four steps, planned for 1.0.10; the two wrong screen-reader texts (SettingsAllowReplace, SettingsEaseOffAppBusy) are fixed in the first step.
- Proceeding on default: Settings redesign step 1 (six topic pages with a plain home list and drill-in). The language picker moves to "Look and feel" (it is a display choice); Media sits in "Models and storage" as in the proposal; each section keeps its existing Reset link until step 2 replaces them with one Restore defaults per page. Links keep working: `settings/performance` opens "Speed and memory", and `settings/<page>/<anchor>` is accepted (`ai`, `speed`, `models`, `devices`, `look`, `privacy`).
- Proceeding on default (Host 1.0.10, Tool access page): "Tool access" is the seventh Settings topic (`settings/tools`; the link `portal-ai-host://tools` and a window page value `tools` open it). The create dialog's Create button is the approval and only enables when the name and limits are valid; the dialog says the token's scopes, limits and expiry in one plain sentence first. The new token is shown once in a dialog (Copy keeps it open; Done closes it and clears the text box), copied with clipboard history and cloud sync switched off. Revoke asks first and the revoked token stays listed, greyed. While tool access is off the tokens stay listed as "Paused" and Create is disabled. Override any of these if wanted.
