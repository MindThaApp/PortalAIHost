# Portal AI Host — Wave E Specification: Local Voice Assistant (`host-voice-assistant`)

- **Status:** Draft specification for review (SPEC FIRST — no implementation code yet)
- **Roadmap item:** Wave E (`host-voice-assistant`)
- **Implementation branch (after approval):** `fleet/host-voice-assistant`
- **Target platform:** Windows 10/11 (x64), WinUI 3 (`PortalAIHost.App`), .NET 10 (`Portal.AiHost.Server` / `Portal.AiHost.Core` / `Portal.AiHost.Engine`)
- **Signed-catalogue rule:** `catalogue/catalogue-gen.json*` is **never** modified directly. Any new speech-to-text model entries belong in `docs/catalogue-stt.proposed.json` without invented hashes until signed.

---

## 1. Goal & Scope

Provide a 100% local, privacy-first voice assistant experience powered by Portal AI Host: speak a prompt via push-to-talk, stream the reply from the active local chat model, and hear the answer read aloud sentence-by-sentence using the host's local text-to-speech engine.

### In Scope
1. End-to-end local **Speech-in → Streaming Chat → Sentence-by-sentence Local TTS-out** pipeline with instant **barge-in** cancellation.
2. Activation plan for the reserved `POST /v1/audio/transcriptions` endpoint (`docs/api-v1.md` §9) reusing Voice Portal's offline `whisper.cpp` engine contract (`IRecognizerBackend` / `WhisperBackend`).
3. **Push-to-talk (PTT) default** and strict microphone privacy: microphone off by default, explicit user opt-in in Settings + Windows privacy permission, **no always-listening or wake-word by default**, local-only RAM audio buffers.
4. UI integration in **Try It** (`TryItPage.xaml`), status visibility in **Home** (`HomePage.xaml`), optional global push-to-talk hotkey, and seamless interoperability with **AI Portal** (`AIPortal.Core.Voice.HttpVoiceHostClient`).
5. **Gaming ease-off** (`GET /host/performance`, `POST /host/ease-off`) and **multi-model memory budget** (Wave D `host-multi-model`) awareness.
6. WinUI 3 labels-and-tooltips-only UI, 20-locale `.resw` localization (middle-block rule), accessibility (live captions + keyboard-only fallback), **Feedback & learning**, and a full automated test plan.

### Explicit Non-Goals (v1)
- Cloud speech-to-text or cloud text-to-speech.
- Always-listening or wake-word detection enabled by default.
- Persisting raw microphone recordings to disk.
- Full-duplex simultaneous talk-over (echo cancellation); v1 uses deterministic push-to-talk with instant barge-in.
- Controlling physical security actuators by voice (locks, alarms, unlock actions — see §4.1 Home Hard Rules).

### Store vs Personal Split
| Capability | Store Build (`STORE_BUILD`) | Personal Build (`!IsStoreBuild`) | Notes |
|---|---|---|---|
| **Push-to-talk Voice Assistant (`TryIt` + `/v1/audio/transcriptions` + TTS)** | **Ships in v1** | **Ships in v1** | Same privacy invariants (mic off by default, RAM-only audio, no wake word). |
| **Pinned STT model (`Whisper base.en` / `whisper.cpp` Whisper)** | **Ships in v1** (MIT) | **Ships in v1** (MIT) | Store-safe MIT licence (`THIRD-PARTY-NOTICES.md`); downloaded on demand, never bundled in MSIX. |
| **Pinned Built-in TTS (`Kokoro-82M` v1.0)** | **Ships in v1** (Apache-2.0) | **Ships in v1** (Apache-2.0) | Store-safe Apache-2.0 licence (`af_heart`, `am_michael`, `bf_emma`, `bm_george`). |
| **Pinned Voice Cloning TTS (`Pocket TTS`)** | **Ships in v1** (weights CC-BY-4.0, ONNX export Apache-2.0; attribution in `THIRD-PARTY-NOTICES.md`) | **Ships in v1** | Allowed **only** with verified consent metadata (`consent` badge required). |
| **Custom / third-party `PORTAL_CUSTOM_MODELS` voice/STT weights** | **Excluded** | **Allowed** (opt-in local folder) | Non-commercial or unverified external weights never appear in Store builds. |

### Pinned STT & TTS Models and Verified Licences
Grounded in `PortalAIHost/docs/THIRD-PARTY-NOTICES.md`, `src/Portal.AiHost.VoiceServer/SherpaSynthesizer.cs`, `SherpaTranscriber.cs`, and `VoicePortal/src/VoicePortal.Capture/models.manifest.json`:

| Role | Model Name / ID | Runtime | Verified Licence & Source | Store Status |
|---|---|---|---|---|
| **STT (Host default)** | **Whisper `base.en`** (`sherpa-onnx-whisper-base.en` int8 ONNX) | `sherpa-onnx` (Apache-2.0) + ONNX Runtime (MIT) via `portal-voice-server.exe` | **MIT** — see `THIRD-PARTY-NOTICES.md` (`Whisper base.en`) | **Store-safe** (`commercial_ok: true`) |
| **STT (VoicePortal / optional multilingual GGML)** | **Whisper** `tiny` / `base` / `small` / `medium` / `large-v3-turbo` (`ggml-*.bin`, `q5_0` / `q5_1` / `q8_0`) | `Whisper.net` / `whisper.cpp` (MIT) | **MIT** — `https://huggingface.co/ggerganov/whisper.cpp` (`VoicePortal` `models.manifest.json`) | **Store-safe** (`commercial_ok: true`) |
| **STT (Optional European ASR in VoicePortal)** | **NVIDIA Parakeet TDT 0.6B v3 int8** (`sherpa-onnx-nemo-parakeet-tdt-0.6b-v3-int8`) | `sherpa-onnx` (Apache-2.0) | **CC-BY-4.0** (attribution required) — `VoicePortal` `models.manifest.json` | **Store-safe with attribution** |
| **TTS (Built-in voices)** | **Kokoro-82M** (multi-lang v1.0 ONNX export; voices `af_heart`, `am_michael`, `bf_emma`, `bm_george`) | `sherpa-onnx` (Apache-2.0) via `portal-voice-server.exe` | **Apache-2.0** — `https://huggingface.co/hexgrad/Kokoro-82M` | **Store-safe** (`commercial_ok: true`) |
| **TTS (Voice cloning)** | **Pocket TTS** by Kyutai (`cloning` ONNX export) | `sherpa-onnx` (Apache-2.0) via `portal-voice-server.exe` | Weights **CC-BY-4.0** (`https://huggingface.co/kyutai/pocket-tts`, attribution in `THIRD-PARTY-NOTICES.md`); ONNX export code **Apache-2.0** (`https://github.com/KevinAHM/pocket-tts-onnx-export`) | **Store-safe with attribution & consent gate** |

---

## 2. Verified Existing Contracts

Every contract referenced below was inspected in the current repositories:

| Component | Real File / Contract | Verified Details |
|---|---|---|
| Host REST API (Chat) | `PortalAIHost/docs/api-v1.md` §6 | `POST /v1/chat/completions` (`stream: true`, SSE `data:` chunks, `: portal` progress comments, `reasoning_content` separate from `content`, cancel by closing HTTP stream within ~1 s). |
| Host REST API (Voices & TTS) | `PortalAIHost/docs/api-v1.md` §6, `Portal.AiHost.Client/AiHostClient.Voice.cs`, `Portal.AiHost.Core/Voice/SpeechJobs.cs` | `GET /host/voices` (`voices` + `builtin`), `POST /host/speech/jobs` (`voice_id` or `builtin_voice`, `text`, `speed` 0.5–2.0, `format: "wav"`), `GET /host/speech/jobs/{id}`, `GET /host/speech/jobs/{id}/audio` (`audio/wav`, 16-bit mono 24 kHz), `DELETE /host/speech/jobs/{id}` (cancel). `SpeechJobOptions`: `MaxChunkChars = 300`, `MaxTextChars = 20_000` (15k/20k/40k by tier), `MaxQueuedPerApp = 8` (4/8/12 by tier). |
| Host REST API (STT Reserved) | `PortalAIHost/docs/api-v1.md` §9 | `POST /v1/audio/transcriptions` is reserved, optional, off by default (`404 feature_disabled`). When enabled, a `transcription` section appears in `/host/capabilities` and `/host/status`. |
| Host Performance & Ease-Off | `PortalAIHost/docs/api-v1.md` §6 | `GET /host/performance` (`ease_off`, `eased_off_now`: `app_busy`, `fullscreen`, `gpu_busy`, `battery`), `POST /host/ease-off` (`reason`, `ttl_ms`, `reserved_bytes`), `DELETE /host/ease-off`. |
| Host Try It UI | `PortalAIHost/src/PortalAIHost.App/Pages/TryItPage.xaml` | In-memory conversation (`ViewModel.Messages`), `TryItPrompt` (`TextBox` with `Ctrl+Enter`), `TryItSend`, `TryItStop`, `TryItClear`, `TryItThinking` expander. |
| Voice Portal Offline STT Contract | `VoicePortal/src/VoicePortal.EngineHost/IRecognizerBackend.cs`, `WhisperBackend.cs`, `VoicePortal.Engine/WhisperEngineClient.cs` | `IRecognizerBackend` (`Engine`, `PrimaryPath`, `Runtime`, `TrySetThreads`, `CreateSession(language, prompt, translate)`), `IRecognizerSession.Transcribe(float[] samples, Action<RecognizedSegment> onSegment, CancellationToken)` on 16 kHz mono float32 PCM. `WhisperBackend` wraps `Whisper.net` (`whisper.cpp`), Vulkan first with CPU fallback (`ConfigureRuntime(bool cpuOnly)`), `EstimateRequiredBytes(fileBytes) => fileBytes + fileBytes / 4 + 256 MiB`. `WhisperEngineClient` supervises a child worker process with automatic CPU restart on GPU crash and 10-minute idle unload. |
| Voice Portal Host TTS Client | `VoicePortal/src/VoicePortal.TextModel/Remote/VoiceHostClient.cs` | Consumes `host/capabilities`, `host/voices`, `host/speech/jobs*`, `host/speech/jobs/{id}/audio`, `MaxBodyBytes = 4 MiB`. |
| AI Portal Voice Client & State Machine | `AIPortal/src/AIPortal.Core/Voice/VoiceHostClient.cs`, `VoiceFlow.cs`, `VoicePortalDictationHandoff.cs` | `HttpVoiceHostClient` checks `voice.transcription` and `voice.speech` in `GET /host/capabilities`, posts raw 16-bit mono WAV (`Content-Type: audio/wav`, `X-Portal-Priority: interactive`) to `POST /v1/audio/transcriptions` expecting `{ "text": "..." }`, and synthesises via `POST /host/speech/jobs`. `VoiceFlow` defines states `Idle → Listening → Transcribing → Thinking → Speaking`. |

---

## 3. End-to-End Pipeline Architecture

```
[Mic Capture (WASAPI, 16 kHz mono, RAM only)]
        │ (on PTT release)
        ▼
[1. Speech-to-Text]  POST /v1/audio/transcriptions  ──►  Supervised whisper.cpp worker
        │                                                 (IRecognizerBackend / WhisperBackend)
        │ transcript text (in memory)
        ▼
[2. Chat Streaming]  POST /v1/chat/completions (stream: true, X-Portal-Priority: interactive)
        │ SSE delta.content tokens (reasoning_content excluded from speech)
        ▼
[3. Sentence Chunker]  Splits complete sentences (≤ SpeechJobOptions.MaxChunkChars = 300)
        │ pipelined (max 2 in-flight jobs)
        ▼
[4. Local TTS Out]   POST /host/speech/jobs  ──►  GET /host/speech/jobs/{id}/audio (24 kHz WAV)
        │
        ▼
[5. Audio Playback]  Sequential sentence playback + live captions strip
        ▲
        │ (Barge-in: PTT press / Stop / Esc)
        └──► Halt audio (≤100 ms) + close SSE stream + DELETE /host/speech/jobs/{id}
```

### 3.1 Stage 1 — Speech-to-Text: `/v1/audio/transcriptions` Activation Plan vs Local `whisper.cpp` Worker

Two layers cooperate cleanly:

1. **Local `whisper.cpp` worker process (Host-owned):**
   - Runs as a supervised out-of-process worker (`portal-stt-worker.exe` — `ASSUMPTION`: exact binary name to follow `portal-voice-server.exe` convention) so a native GPU driver fault never crashes `PortalAIHost`.
   - Reuses Voice Portal's `IRecognizerBackend` / `IRecognizerSession` / `ModelFileSet` / `WhisperBackend` contract (16 kHz mono `float[]` PCM input, `Whisper.net` / `whisper.cpp`, Vulkan first with automatic CPU fallback on crash, `EstimateRequiredBytes(fileBytes) = fileBytes + fileBytes / 4 + 256 MiB`, configurable `IdleUnload` default 10 min).
   - Shared contract packaging: extract or mirror `IRecognizerBackend` and `WhisperBackend` via a shared internal contract (`ASSUMPTION`: either a shared NuGet/project reference with Voice Portal or a clean source-compatible contract in `Portal.AiHost.Engine`, decided during implementation review).
   - Accepts optional `prompt` (initial prompt for local custom vocabulary from §8 Feedback & learning) and `language` (`"auto"` default or BCP-47 hint).

2. **`POST /v1/audio/transcriptions` HTTP activation plan:**
   - **Off by default:** remains `404 feature_disabled` until (a) a compatible Whisper GGML model is installed in the host models folder, AND (b) transcription is enabled in Host Settings (or auto-enabled when the user installs a speech-input model — `ASSUMPTION`: require explicit Settings toggle or model-install opt-in; never silently activate).
   - **Capabilities & status advertisement (additive v1):**
     - `GET /host/capabilities`:
       - Adds `"audio.transcriptions"` to `endpoints`.
       - Sets `voice.transcription: true` (directly satisfies `AIPortal.Core.Voice.HttpVoiceHostClient.GetCapabilitiesAsync`).
       - Adds top-level `"transcription"` object (per `docs/api-v1.md` §9):
         ```json
         "transcription": {
           "available": true,
           "model": { "id": "whisper-small-q5", "display_name": "Whisper Small" },
           "formats": ["wav"],
           "sample_rate": 16000,
           "max_audio_seconds": 120
         }
         ```
         (`ASSUMPTION`: 120 s max single-utterance cap for 16 kHz 16-bit mono WAV ≈ 3.84 MB, fitting safely inside `limits.max_request_bytes` = 4 MiB.)
     - `GET /host/status`:
       - Adds `models.transcription` with standard model state (`unloaded`, `loading`, `loaded`, `failed`, `not_installed`).
   - **Accepted request formats on `POST /v1/audio/transcriptions`:**
     - **Raw WAV (`Content-Type: audio/wav`):** 16-bit mono PCM WAV in the request body (≤ 4 MiB). Matches `AIPortal.Core.Voice.HttpVoiceHostClient.BuildTranscribeRequest` out of the box.
     - **Multipart (`Content-Type: multipart/form-data`):** fields `file` (WAV), optional `model`, `language`, `prompt`, `response_format` (`json` default, or `text`). Matches standard v1 REST audio clients.
   - **Response (`200 OK`, `application/json`):**
     ```json
     { "text": "What is the weather in London?", "language": "en", "duration_ms": 2340 }
     ```
   - **Error mapping:**
     - Feature off → `404 feature_disabled`
     - No Whisper model installed → `503 no_model` (`details.kind: "transcription"`)
     - Invalid / non-WAV audio or > `max_audio_seconds` → `400 unsupported_audio`
     - Body > `limits.max_request_bytes` → `413 request_too_large`
     - Insufficient memory → `503 insufficient_memory`
     - Gaming ease-off block (if user set hard-pause) → `503 host_busy_gaming` (LAN/relay) or local CPU fallback (same PC).
   - **Zero-disk rule:** request bytes are decoded in RAM (`MemoryStream` → `float[]` 16 kHz mono), sent to the worker over anonymous pipe / memory-mapped buffer, and zeroed in `finally`. No temporary WAV file is ever created.

### 3.2 Stage 2 — Streaming Chat (`/v1/chat/completions`)

- Sends the full in-memory conversation `messages` array to `POST /v1/chat/completions` with:
  - `"stream": true`
  - `X-Portal-Priority: interactive`
  - `X-Portal-Deadline-Ms: 120000`
  - `"reasoning_effort": "none"` by default during voice sessions (`ASSUMPTION`: keeps time-to-first-spoken-word low; user can override in Settings if they prefer reasoning models).
- Optional concise-speech system prompt hint when speaking aloud (e.g., plain spoken sentences without markdown tables or raw code fences — `ASSUMPTION`: configurable toggle, default on for voice turns only).
- Consumes SSE `delta.content` chunks. `delta.reasoning_content` is shown only in the collapsed `TryItThinking` expander and is **never** sent to TTS.
- Supports `: portal {"event":"queued"|"loading"|"started"}` SSE comments to update the status line ("Loading model 42%...").

### 3.3 Stage 3 — Sentence-by-Sentence Local TTS (`/host/speech/jobs`)

- **Voice selection & mandatory consent metadata (verified consent badge):**
  - Populated from `GET /host/voices` (`builtin` Kokoro-82M voices plus cloned Pocket TTS `voices`). Persisted per user in Host Settings (`voice_assistant.voice_id`, `voice_assistant.voice_is_builtin`, `voice_assistant.speed` clamped to `0.5–2.0`, default `1.0`).
  - **Cloned voices only run with consent metadata:** Every cloned voice (`vc_*`) MUST carry valid `Consent` metadata (`"own_voice"` or `"permission"` in `voice.json`, enforced on `POST /host/voices` via `VoiceConsent.IsValid`). In the UI voice picker, each cloned voice displays a **verified consent badge** (`Own voice` or `Permission recorded`). Any voice entry on disk or in a request lacking valid consent metadata is refused (`400 consent_required`) and is **never** eligible for synthesis or playback.
- **Sentence chunker (`VoiceSentenceChunker`):**
  - Strips markdown formatting tokens (`**`, `` ` ``, `#`, link URLs) before synthesis so TTS reads natural prose.
  - Emits a chunk on sentence terminators (`.`, `!`, `?`, `。`, `！`, `？`, or paragraph break `\n\n`) once the buffer holds at least 20 characters (`ASSUMPTION`: avoids tiny 1-word fragments like "Yes." causing choppy audio unless the stream finishes).
  - Hard-splits long clauses using `SpeechText.Split(text, maxChars)` (`SpeechJobOptions.MaxChunkChars = 300`) so latency to first audio stays short even on run-on sentences.
- **Pipelined synthesis & playback:**
  - Bounded lookahead of **2 in-flight speech jobs** (`ASSUMPTION`: stays well below `max_jobs_per_app` = 4 on low-tier PCs while hiding synthesis latency between sentences).
  - While sentence $N$ plays on the default output device, sentence $N+1$ is queued via `POST /host/speech/jobs` and polled via `GET /host/speech/jobs/{id}` (150 ms interval, matching `AIPortal.Core.Voice.HttpVoiceHostClient.PollEvery`), then fetched via `GET /host/speech/jobs/{id}/audio`.
  - **Ephemeral audio cleanup (`ASSUMPTION`):** existing `POST /host/speech/jobs` persists `speech-<time>-<job id>.wav` permanently (`docs/api-v1.md` §6). For interactive voice assistant turns, add an optional additive boolean `"ephemeral": true` on `POST /host/speech/jobs` (default `false` for backward compatibility) that keeps the WAV in memory or deletes the host's own temp file immediately after download/cancel, preventing disk bloat from conversational turns.

### 3.4 Stage 4 — Barge-In & State Machine

Reuses the proven state machine shape from `AIPortal.Core.Voice.VoiceFlow` (`Idle`, `Listening`, `Transcribing`, `Thinking`, `Speaking`) with explicit barge-in transitions:

| Current State | User Action | Immediate Behaviour |
|---|---|---|
| `Idle` | Press PTT button / hotkey | If `mic_enabled == false`, prompt to enable in Settings (never open mic). Otherwise open WASAPI capture → `Listening`. |
| `Listening` | Release PTT (hold mode) or click Stop (toggle mode) | Close WASAPI capture immediately, discard if < 250 ms or silence, else send RAM PCM to STT → `Transcribing`. |
| `Listening` | Press `Esc` / Cancel | Close WASAPI capture, zero RAM buffer, return to `Idle`. |
| `Transcribing` | Press `Esc` / Stop | Cancel HTTP request (worker aborts session via `CancellationToken`), return to `Idle`. |
| `Thinking` | Press PTT (**barge-in**) | Close `/v1/chat/completions` SSE stream, cancel any queued TTS jobs (`DELETE /host/speech/jobs/{id}`), open mic → `Listening`. |
| `Speaking` | Press PTT (**barge-in**) | Stop audio playback (target ≤ 100 ms, `ASSUMPTION`), close SSE stream if still streaming, call `DELETE /host/speech/jobs/{id}` on all queued/running jobs for the turn, open mic → `Listening`. |
| `Thinking` or `Speaking` | Press `Esc` / Stop | Same cancellation sequence as barge-in, then return to `Idle` (mic stays closed). |

---

## 4. Push-to-Talk Default & Strict Microphone Privacy

These rules are **hard privacy invariants** (inbox lines 195–196):

1. **Microphone OFF by default:**
   - Fresh install and upgrade default: `voice_assistant.mic_enabled = false`.
   - When `false`, the app **never** instantiates a capture client, never opens a WASAPI capture handle, and never triggers the Windows microphone-in-use tray icon.
2. **Explicit user opt-in + OS permission:**
   - Enabling requires the user to flip **Settings > Voice assistant > Allow microphone for voice assistant** (`ToggleSwitch`, off by default).
   - On first capture attempt after opt-in, check Windows microphone capability / privacy permission. If denied by Windows, show an inline status message with a button opening `ms-settings:privacy-microphone`; never silently retry or loop.
3. **Push-to-talk (PTT) default:**
   - Default input mode is **Hold to talk** (capture runs only while the PTT button or hotkey is physically held; releasing stops capture immediately).
   - An optional **Tap to start / tap to stop** toggle is provided in Settings for accessibility (users who cannot hold a key), with an automatic max-utterance safety cutoff (default 60 s, max 120 s — `ASSUMPTION`).
4. **NO always-listening / NO wake-word by default:**
   - Zero passive listening, zero background VAD loop, zero wake-word detector in v1.
   - **Future-wave guardrail:** if an optional NPU-accelerated wake-word mode is ever added in a later release, it MUST:
     1. Be **off by default** (`wake_word.enabled = false`).
     2. Require a **separate explicit opt-in toggle** distinct from `mic_enabled`.
     3. Display a persistent, unmistakable **mic-active indicator** in the app title bar and system tray icon whenever the mic handle is open.
     4. Process audio strictly on-device with zero network transmission.
5. **Local-only RAM audio buffers:**
   - Microphone PCM frames are accumulated in a bounded in-memory buffer (capped at `max_audio_seconds`).
   - Buffer memory is explicitly cleared (`Array.Clear`) immediately after transcription finishes, fails, or is cancelled, and on window close / system sleep.
   - **Never written to disk.** Even if the user saves a conversation transcript, only the UTF-8 text is exported to a new uniquely named file (never overwriting existing files).
6. **Visible mic-active indicator:**
   - Whenever `State == Listening`, both the Try It voice bar and the app shell header display an active red/accent microphone indicator ("Listening") with live input level feedback.

### 4.1 Home Hard Rules (Physical Security Guardrails)
Aligning with `docs/specs/home.md` hard physical-security guardrails, voice commands are strictly blocked from controlling security-critical home actions:
- **Voice can NEVER trigger lock, alarm, or unlock actions** (including locking/unlocking doors, opening/closing garages, or arming/disarming security alarms — even if the user explicitly asks by voice or a model emits a tool call).
- Any Home intent/tool router invoked from a voice assistant turn MUST enforce a hard pre-dispatch blocklist on `lock`, `unlock`, `alarm`, `disarm`, `arm`, and `garage_open` domains/services, returning a clear refusal (`"Lock, unlock, and alarm actions cannot be triggered by voice. Use the Home tab directly."`) and logging no action.

---

## 5. Integration with Host Home, Try It, AI Portal & Resource Controls

### 5.1 Try It (`TryItPage.xaml`)
- Adds a compact **Voice bar** directly above or beside `TryItSend` / `TryItStop` in `TryItPage.xaml`:
  - **Push-to-talk button** (icon + short label, tooltip explaining hold-to-talk + shortcut).
  - **Live level bar & state chip** (`Listening`, `Transcribing`, `Thinking`, `Speaking`) + visible mic-active dot when recording.
  - **Voice picker** (`ComboBox` bound to `GET /host/voices`, showing built-in and cloned voices) + **Read replies aloud** mute/unmute toggle.
  - **Live captions strip** showing the recognised utterance and currently spoken sentence.
  - When `mic_enabled == false`, clicking PTT does not open the mic; instead it shows a compact inline prompt linking directly to `Settings > Voice assistant` (`portal-ai-host:settings/voice`).
- **Optional global push-to-talk hotkey:**
  - Off by default (`voice_assistant.global_hotkey_enabled = false`).
  - Configurable in `Settings > Voice assistant` (suggested default once enabled: `Ctrl+Shift+Space` — `ASSUMPTION`; registered via Win32 `RegisterHotKey` only while opted in and `mic_enabled == true`, unregistered immediately when disabled or on exit; conflicts reported clearly without failing startup).
  - When triggered while the window is minimized/backgrounded, brings Try It to focus (or shows a compact floating status pill — `ASSUMPTION`: bring Try It to focus in v1 for simplicity and clear mic-active visibility).

### 5.2 Host Home (`HomePage.xaml`)
- **Live card** shows a passive status chip when a voice assistant turn is active (e.g., `Voice: Listening` / `Voice: Speaking`) and a quick-open button to `Try It` if voice is enabled.
- Home never captures audio on its own.

### 5.3 AI Portal (`AIPortal`) & Voice Portal Interoperability
- **AI Portal:** `AIPortal.Core.Voice.HttpVoiceHostClient` already implements the exact wire protocol (`GET /host/capabilities` checking `voice.transcription` & `voice.speech`, `POST /v1/audio/transcriptions` with `audio/wav`, `POST /host/speech/jobs`). Activating `/v1/audio/transcriptions` on Portal AI Host unlocks full local voice conversations in AI Portal with zero client breaking changes.
- **Voice Portal:** continues to use its own local `WhisperEngineClient` for dedicated dictation/meeting transcription, and continues to share the host's voice library via `VoiceHostClient`. Both apps share the same `IRecognizerBackend` / `WhisperBackend` engine contract so model files and runtime behaviour stay consistent.

### 5.4 Gaming Ease-Off & Multi-Model Memory Budget
- **Gaming ease-off (`GET /host/performance`, `POST /host/ease-off`):**
  - Before starting a voice turn, check `eased_off_now` (`fullscreen`, `gpu_busy`, `battery`, `app_busy`).
  - When a full-screen game or heavy GPU load is active (`fullscreen` or `gpu_busy`):
    - Do **not** load Whisper or TTS onto the GPU.
    - Either run Whisper on CPU-only (if CPU ceiling and RAM allow) and show a chip ("Using CPU while gaming"), or pause voice synthesis and show "Paused while gaming" with text-only reply fallback (`ASSUMPTION`: CPU-only STT + text reply when gaming, configurable in Settings).
  - While an external app (e.g., Voice Portal live dictation) holds an `app_busy` ease-off lease (`POST /host/ease-off`), host voice assistant avoids competing for the GPU.
- **Multi-model memory budget (Wave D `host-multi-model`):**
  - Wave D keeps multiple models resident within a user-adjustable memory budget (default 70% of GPU-visible memory) with LRU unload.
  - The STT worker registers its planned footprint (`WhisperBackend.EstimateRequiredBytes(fileBytes)`) as slot `transcription` in `GET /host/status` `memory.engines`, alongside `chat` and `voice` (TTS).
  - Placement policy under tight VRAM (`ASSUMPTION`):
    1. Prefer keeping the active `chat` model on GPU (highest latency impact).
    2. Place `transcription` (Whisper) on GPU only if `chat + transcription` fits inside the multi-model budget; otherwise run `transcription` on CPU (`cpuOnly: true`, typically 300–600 MB RAM for `whisper-small`).
    3. If total RAM would still exceed `ram_limit_bytes`, evict the least-recently-used idle non-active slot per Wave D LRU rules before failing with `503 insufficient_memory`.

---

## 6. UI, Localization & Accessibility

### 6.1 Labels and Tooltips Only
- Follow the fleet UI discipline: every control uses a concise label (1–4 words) plus `ToolTipService.ToolTip` and `AutomationProperties.Name` / `AutomationProperties.HelpText` for explanation. No explanatory prose paragraphs embedded in XAML.

### 6.2 Localization (20 Locales, `.resw` Middle-Block Rule)
- All new UI strings must be added across all **20 shipped locales** in `src/PortalAIHost.App/Strings/<locale>/Resources.resw`:
  `ar-SA`, `de-DE`, `en-US`, `es-ES`, `fr-FR`, `hi-IN`, `id-ID`, `it-IT`, `ja-JP`, `ko-KR`, `nl-NL`, `pl-PL`, `pt-BR`, `ru-RU`, `sv-SE`, `th-TH`, `tr-TR`, `vi-VN`, `zh-Hans`, `zh-Hant`.
- **`.resw` middle-block rule:** insert new `<data>` entries in the standard middle resource block (preserving existing file structure, UTF-8 **without BOM**, valid XML, identical key set and `{0}` placeholders across all 20 files).
- **RTL (`ar-SA`):** voice bar controls, level meter, and captions strip flow naturally with `FlowDirection` mirroring (no hardcoded left/right margins that break RTL).

Proposed key prefixes (indicative, finalised in implementation):
- `TryItVoicePtt.*`, `TryItVoiceStop.*`, `TryItVoiceMute.*`, `TryItVoicePicker.*`, `TryItVoiceMicOff.*`, `TryItVoiceStateListening`, `TryItVoiceStateTranscribing`, `TryItVoiceStateThinking`, `TryItVoiceStateSpeaking`, `TryItVoiceGamingCpu`, `TryItVoiceCaptions.*`
- `SettingsVoiceHeading`, `SettingsVoiceMicToggle.*`, `SettingsVoiceMode.*`, `SettingsVoiceHotkey.*`, `SettingsVoiceModel.*`, `SettingsVoicePrivacyLink.*`, `SettingsVoiceWakeWordNote`
- `VoiceFeedbackThumbsUp.*`, `VoiceFeedbackThumbsDown.*`, `VoiceFeedbackCorrect.*`

### 6.3 Accessibility
- **Live captions:** every voice turn renders both the recognised user transcript and the streamed assistant reply in a high-contrast, selectable text region (`IsTextSelectionEnabled="True"`), with the currently spoken sentence visually highlighted. Users with audio muted or no speakers still get the full experience.
- **Keyboard-only fallback:**
  - Full text input in `TryItPrompt` (`Ctrl+Enter` to send) remains first-class when microphone is disabled or unavailable.
  - PTT button is keyboard-focusable (`Space` / `Enter` in toggle mode, or configured hotkey).
  - `Esc` immediately stops capture, cancels streaming, and stops TTS playback from anywhere on the page.
- **Screen readers:** `AutomationProperties.LiveSetting="Polite"` on the status text and explicit `AutomationPeer.RaiseNotificationEvent` announcements for state changes (`Listening`, `Transcribing`, `Thinking`, `Speaking`, `Stopped`, `Microphone access is off`).
- **Reduced motion:** when Windows "Animation effects" is off (`UISettings.AnimationsEnabled == false`), replace animated waveform bars with a static segmented level meter.

---

## 7. Settings Surface (`SettingsPage.xaml`)

Add a **Voice assistant** section (`Anchor_voice`, indexed in `SettingsSearchIndex`) with labels and tooltips only:

| Control | Default | Behaviour |
|---|---|---|
| **Allow microphone** (`ToggleSwitch`) | `Off` | Master opt-in gate. Turning off immediately closes any open mic handle and disables PTT capture. |
| **Input mode** (`ComboBox`) | `Hold to talk` | `Hold to talk` (default) or `Tap to start / stop` (accessibility). |
| **Push-to-talk shortcut** (`ToggleSwitch` + hotkey box) | `Off` | Optional global hotkey (e.g., `Ctrl+Shift+Space` when enabled). Only active when microphone is allowed. |
| **Speech input device** (`ComboBox`) | `Windows default` | Lists active capture endpoints only when `Allow microphone` is `On` (never enumerates/opens capture while `Off`). |
| **Speech-to-text model** (status + link to Models page) | Installed Whisper model or `Not installed` | Opens `portal-ai-host:models?category=speech` to download/select a local Whisper model. |
| **Reply voice & speed** (`ComboBox` + `Slider` 0.5–2.0) | First available built-in voice, `1.0x` | Shared with `GET /host/voices`. |
| **Windows mic permissions** (button) | — | Opens `ms-settings:privacy-microphone`. |

---

## 8. Feedback & Learning

Follows the fleet-wide feedback and local-first self-improvement standard (inbox lines 302–317):

1. **Global feedback entry:**
   - Accessible from the app title bar / Settings / Help page ("Send feedback": idea / problem / praise).
   - Optional window-only screenshot (`PrintWindow` on our own `HWND`, never the full screen).
   - Routed through the existing Sentry user-feedback channel respecting the user's opt-out setting, with a preview of everything to be sent before confirmation.
2. **Per-result feedback on voice turns:**
   - Thumbs up / thumbs down + optional reason chip (`Misheard words`, `Wrong answer`, `Voice sounded unnatural`, `Too slow`) on every voice assistant reply in Try It.
   - **"Correct this"** action on the recognised user transcript bubble: lets the user fix a misheard word or proper noun inline (and optionally re-send the corrected turn).
3. **Local-first self-improvement loop:**
   - Word corrections from "Correct this" are saved to a local custom vocabulary file in Host's own data root (`%LOCALAPPDATA%\Packages\<HostPFN>\LocalState\voice\vocabulary.json` — `ASSUMPTION`) and passed as the `prompt` parameter to `IRecognizerBackend.CreateSession(language, prompt, translate)` on subsequent voice turns.
   - Users can view, edit, and clear all saved corrections and local feedback records in **Settings > Feedback & learning**.
4. **Developer loop & strict audio privacy:**
   - Aggregated, opt-in feedback reaches the team only when telemetry/feedback is enabled.
   - **Never** include transcripts, custom vocabulary, or audio in feedback reports unless the user explicitly ticks **"Include this example"** on that single item — and even then, **text only** (raw microphone audio is never retained on disk and is never transmitted).

---

## 9. Offline Fallback & Error Handling Matrix

| Failure Condition | Host / Client Behaviour | User-Facing Result |
|---|---|---|
| `mic_enabled == false` | Never open WASAPI capture | Inline link to `Settings > Voice assistant` |
| Windows mic permission denied | Catch `UnauthorizedAccessException` | Clear message + button to `ms-settings:privacy-microphone` |
| `/v1/audio/transcriptions` off (`404 feature_disabled`) or no Whisper model (`503 no_model`) | Disable PTT capture; keep text input active | Status chip + link to Models page (`category=speech`); text chat works normally |
| No chat model installed (`503 no_model`) | Refuse voice turn before capture or after transcript | Keep recognised text in `TryItPrompt` so user doesn't lose it; link to Models page |
| No TTS model installed (`voice.speech == false`) | Skip `/host/speech/jobs` | Stream text answer + captions only; subtle "Voice output unavailable" chip |
| Whisper GPU worker crashes | Restart worker once on CPU (`cpuOnly: true`), matching `WhisperEngineClient` | Seamless retry on CPU; if second crash, show friendly error and keep text mode working |
| Gaming ease-off active (`fullscreen` / `gpu_busy`) | Do not load STT/TTS on GPU | Run STT on CPU or show "Paused while gaming" chip; text fallback always available |
| `429 queue_full` on TTS | Bounded 2-job lookahead prevents self-starvation; backoff with `retry_after_ms` | Seamless retry or fallback to text-only if deadline expires |

---

## 10. Test Plan

Automated tests (xUnit, runnable offline without a physical microphone or GPU via fakes/fixtures):

1. **Mic privacy & opt-in defaults:**
   - Default settings have `mic_enabled == false`, `global_hotkey_enabled == false`, and zero wake-word state.
   - Constructing `TryItViewModel` and `VoiceAssistantCoordinator` with `mic_enabled == false` invokes **zero** calls on `IMicrophoneCapture.StartAsync` or device enumeration.
   - Attempting PTT while `mic_enabled == false` transitions to a settings-prompt state without touching `IMicrophoneCapture`.
2. **Push-to-talk lifecycle & RAM buffer hygiene:**
   - Holding PTT opens capture; releasing PTT stops capture immediately and closes the capture handle.
   - Capturing < 250 ms or pure silence discards the buffer without calling `/v1/audio/transcriptions`.
   - On completion, error, cancel, and `Dispose`, the PCM buffer is zeroed (`Array.Clear`) and zero files are created under temp or app data directories.
3. **Barge-in & cancellation:**
   - Pressing PTT during `Thinking` cancels the `/v1/chat/completions` `CancellationToken` and starts `Listening`.
   - Pressing PTT during `Speaking` halts `IAudioPlayer.Stop()`, cancels the SSE stream (if still active), calls `DELETE /host/speech/jobs/{id}` for every queued and running job in the turn, and transitions to `Listening`.
   - Pressing `Esc` during `Listening`, `Transcribing`, `Thinking`, or `Speaking` cancels all in-flight operations and returns to `Idle`.
4. **Sentence chunker & pipelined TTS:**
   - Splits streamed token fragments on `.`, `!`, `?`, `。`, `！`, `？`, and `\n\n`; strips markdown markers; enforces `MaxChunkChars = 300`.
   - Excludes `reasoning_content` deltas from TTS output.
   - Enforces max 2 concurrent in-flight `/host/speech/jobs` requests (never exceeds low-tier `max_jobs_per_app = 4`).
5. **STT endpoint contract (`/v1/audio/transcriptions`):**
   - Returns `404 feature_disabled` when transcription is off.
   - Accepts both `Content-Type: audio/wav` (matching `AIPortal.Core.Voice.HttpVoiceHostClient.BuildTranscribeRequest`) and `multipart/form-data`.
   - Rejects non-WAV payloads with `400 unsupported_audio` and oversized bodies (> 4 MiB) with `413 request_too_large`.
   - Advertises `voice.transcription: true`, `endpoints: [..., "audio.transcriptions"]`, and `transcription: { ... }` in `GET /host/capabilities` only when enabled and model installed.
6. **Offline fallback, gaming ease-off & multi-model budget:**
   - Missing TTS model completes chat reply with captions only (no unhandled exception).
   - Simulated GPU worker crash restarts once on CPU and transcribes fixture WAV.
   - Active `fullscreen` / `gpu_busy` ease-off forces CPU-only STT or pauses voice output without loading GPU weights.
   - Multi-model memory planner accounts for `transcription` slot (`WhisperBackend.EstimateRequiredBytes`) and falls back to CPU when `chat + transcription` exceeds the 70% GPU budget.
7. **Feedback & local vocabulary:**
   - "Correct this" saves custom vocabulary under Host's data root, passes it as the Whisper initial prompt on the next turn, and clears completely via Settings > Feedback & learning.
   - Feedback payload builder strips transcripts and audio unless explicitly opted in (and never includes audio).
8. **Cloned-voice consent & Home hard rules:**
   - Cloned voice without valid `consent` metadata (`"own_voice"` or `"permission"`) is excluded from selectable playback and rejected by `SpeechJobManager` / voice service with `consent_required`; UI renders the verified consent badge only when valid consent metadata is present.
   - Voice-originated intents attempting `lock`, `unlock`, or `alarm` (arm/disarm) actions against the Home domain are unconditionally blocked prior to dispatch and return the security refusal message.
9. **Localization parity:**
   - All 20 `Resources.resw` files parse as valid UTF-8 (no BOM) XML with 100% key and placeholder parity.

---

## 11. Assumptions & Open Decisions for Review

Every unverified assumption in this specification is listed here for coordinator sign-off before coding:

| # | Area | `ASSUMPTION` |
|---|---|---|
| A1 | Worker binary & contract sharing | `portal-stt-worker.exe` naming and whether `IRecognizerBackend` / `WhisperBackend` is shared via a common NuGet package with Voice Portal or mirrored in `Portal.AiHost.Engine`. |
| A2 | Max single-utterance length | 120 s hard cap (60 s default safety cutoff in tap-to-toggle mode) so 16 kHz 16-bit mono WAV stays ≤ 3.84 MB inside `limits.max_request_bytes` (4 MiB). |
| A3 | Ephemeral speech jobs | Adding an additive optional `"ephemeral": true` flag on `POST /host/speech/jobs` so voice-assistant turns do not leave permanent WAV files in Host's output folder. |
| A4 | Barge-in audio stop latency | Target ≤ 100 ms from PTT press to silence on the audio output device. |
| A5 | Reasoning & spoken-style prompt | Default `"reasoning_effort": "none"` and an optional concise-speech system instruction during voice turns to minimise time-to-first-word. |
| A6 | Sentence chunker minimum length & lookahead | 20-character minimum before flushing on punctuation (except end-of-stream) and bounded lookahead of 2 concurrent TTS jobs. |
| A7 | Global PTT hotkey default & window focus | Suggested default `Ctrl+Shift+Space` (only after user opts in) and focusing Try It window in v1 rather than a separate floating overlay. |
| A8 | Gaming ease-off policy | Default to CPU-only STT + text reply when `fullscreen`/`gpu_busy` is active, rather than hard-blocking voice input. |
| A9 | Multi-model placement priority | Keep `chat` on GPU first; run `transcription` on CPU when `chat + transcription` exceeds the Wave D 70% GPU memory budget. |
| A10 | Local vocabulary storage path | `%LOCALAPPDATA%\Packages\<HostPFN>\LocalState\voice\vocabulary.json` inside Host's own data root. |
