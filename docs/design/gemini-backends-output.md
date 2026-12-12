# "Works with" — Full Feature Implementation

---

## SECTION 1 — Research (per app)

### Tier 1 (Ship First)

#### 1. Ollama
1. **Default port(s):** `11434` (`http://127.0.0.1:11434` / `http://localhost:11434`). Configurable via `OLLAMA_HOST`.
2. **API format:** Both native Ollama REST API and OpenAI-compatible API (`/v1/`).
   - Native base URL: `http://localhost:11434/api` (`/api/tags`, `/api/chat`, `/api/generate`, `/api/embed`, `/api/version`, `/api/show`).
   - OpenAI-compatible base URL: `http://localhost:11434/v1` (`/v1/models`, `/v1/chat/completions`, `/v1/completions`, `/v1/embeddings`).
3. **Model listing endpoint and response shape:**
   - Native `GET /api/tags`: `{ "models": [ { "name": "llama3.2:3b", "model": "llama3.2:3b", "modified_at": "...", "size": 2019393189, "digest": "...", "details": { "format": "gguf", "family": "llama", "parameter_size": "3.2B", "quantization_level": "Q4_K_M" } } ] }`
   - OpenAI `GET /v1/models`: `{ "object": "list", "data": [ { "id": "llama3.2:3b", "object": "model", "created": 1710000000, "owned_by": "library" } ] }`
4. **Auth requirements:** None by default on localhost.
5. **Windows detection:**
   - Process names: `ollama.exe`, `ollama app.exe`
   - Default install paths: `%LOCALAPPDATA%\Programs\Ollama`
   - Registry: `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall` (Inno Setup entry for Ollama)
   - Env vars: `OLLAMA_HOST`, `OLLAMA_MODELS`, `OLLAMA_ORIGINS`
6. **Health check endpoint:** `GET /` returns `200 OK` with plain text `"Ollama is running"`. `GET /api/version` returns `{ "version": "..." }`.
7. **Streaming support:** Yes. Native `/api/chat` uses newline-delimited JSON (NDJSON); OpenAI `/v1/chat/completions` uses Server-Sent Events (`data: {...}\n\n` ending with `data: [DONE]`).
8. **Quirks vs OpenAI spec:**
   - Native `/api/chat` defaults `stream: true` if omitted (unlike OpenAI which defaults `stream: false`).
   - Model names use `name:tag` format (e.g., `llama3.2:3b`, `llama3.2:latest`).
   - First request to an unloaded model can take 5–30 seconds while loading into VRAM (`keep_alive` defaults to 5m).
   - `/v1/chat/completions` ignores `logprobs` and `n > 1` on older builds.
9. **Platform:** Windows native (x64 and ARM64). Does not require WSL.
10. **Chat completions request/response differences:** OpenAI `/v1/chat/completions` matches OpenAI closely. Native `/api/chat` uses `{ "model", "messages", "stream", "options": { "temperature", "num_predict" } }` and returns `{ "model", "message": { "role", "content" }, "done": true, "prompt_eval_count", "eval_count" }`.
11. **Embeddings support:** Yes — native `POST /api/embed` (accepts `input` as string or array) and OpenAI `POST /v1/embeddings`.
12. **Vision/multimodal support:** Yes (e.g., `llava`, `llama3.2-vision`, `gemma3`, `qwen2.5vl`). Native uses `images: ["<base64>"]` on message; OpenAI `/v1/chat/completions` supports `image_url` content parts.
13. **Current stable version (late 2026):** UNVERIFIED (0.6.x–0.12.x+ rapid release cadence).
14. **Licence:** MIT.
15. **How user starts server:** Auto-starts on Windows login via tray app (`ollama app.exe` spawns `ollama.exe serve`), or manually via `ollama serve`.

---

#### 2. LM Studio
1. **Default port(s):** `1234` (`http://localhost:1234`).
2. **API format:** OpenAI-compatible (`/v1/`) plus LM Studio REST API (`/api/v0/`).
   - Base URL: `http://localhost:1234/v1` (`/v1/models`, `/v1/chat/completions`, `/v1/completions`, `/v1/embeddings`).
3. **Model listing endpoint and response shape:**
   - `GET /v1/models`: `{ "data": [ { "id": "lmstudio-community/Meta-Llama-3.1-8B-Instruct-GGUF", "object": "model", "owned_by": "organization_owner" } ], "object": "list" }`
   - `GET /api/v0/models` (extended metadata): includes `state` (`loaded` / `not-loaded`), `max_context_length`, `quantization`, `type` (`llm`, `vlm`, `embeddings`).
4. **Auth requirements:** None by default (optional API token configurable in server settings).
5. **Windows detection:**
   - Process names: `LM Studio.exe`, `lms.exe`
   - Default install paths: `%LOCALAPPDATA%\Programs\LM Studio`, `%LOCALAPPDATA%\LM-Studio`
   - Registry: `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall`
   - Env vars: `LMSTUDIO_HOST` (UNVERIFIED)
6. **Health check endpoint:** `GET /v1/models` returns `200 OK` when the local server is running.
7. **Streaming support:** Yes, standard OpenAI SSE (`text/event-stream`).
8. **Quirks vs OpenAI spec:**
   - Model IDs are often publisher/repo paths (e.g., `meta-llama-3.1-8b-instruct` or `lmstudio-community/Llama-3.2-3B-Instruct-GGUF`).
   - JIT model loading: requesting a downloaded-but-unloaded model may auto-load it (causing a delay) if JIT loading is enabled, or return `400`/`404` if disabled.
   - Server is **not** started by default on first install; user must toggle it in Developer tab or run `lms server start`.
9. **Platform:** Windows native (x64 and ARM64). Does not require WSL.
10. **Chat completions request/response differences:** Standard OpenAI format. Includes optional `stats` object in some versions (`tokens_per_second`, `time_to_first_token`).
11. **Embeddings support:** Yes, `POST /v1/embeddings` when an embedding model is loaded.
12. **Vision/multimodal support:** Yes, via standard OpenAI `image_url` base64 data URIs on VLM models.
13. **Current stable version (late 2026):** UNVERIFIED (0.3.x+).
14. **Licence:** Proprietary (free for personal and commercial use under LM Studio terms).
15. **How user starts server:** Manual toggle in LM Studio Developer tab ("Start Server"), CLI `lms server start`, or optional "Start server on launch" setting.

---

#### 3. Jan (Jan AI / Menlo Research)
1. **Default port(s):** `1337` (`http://localhost:1337`).
2. **API format:** OpenAI-compatible (`/v1/`).
   - Base URL: `http://localhost:1337/v1` (`/v1/models`, `/v1/chat/completions`, `/v1/completions`, `/v1/embeddings`).
3. **Model listing endpoint and response shape:**
   - `GET /v1/models`: `{ "object": "list", "data": [ { "id": "llama3.2-3b-instruct", "object": "model", "created": 1710000000, "owned_by": "jan" } ] }`
4. **Auth requirements:** Optional Bearer token (`Authorization: Bearer <key>`) configurable in Local API Server settings; disabled or empty by default in standard local mode (newer versions may generate a default key if enabled).
5. **Windows detection:**
   - Process names: `Jan.exe`, `cortex.exe`, `cortex-server.exe`
   - Default install paths: `%LOCALAPPDATA%\Programs\Jan`, `%USERPROFILE%\jan`
   - Registry: `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall`
   - Env vars: None standard.
6. **Health check endpoint:** `GET /v1/models` or `GET /healthz` (UNVERIFIED on all versions; `/v1/models` is reliable).
7. **Streaming support:** Yes, standard OpenAI SSE.
8. **Quirks vs OpenAI spec:**
   - Local API Server must be explicitly started from the Jan UI (Local API Server panel).
   - CORS is configurable in Jan settings.
   - Switching models may unload the previous model depending on Cortex engine settings.
9. **Platform:** Windows native (x64; ARM64 UNVERIFIED). Does not require WSL.
10. **Chat completions request/response differences:** Standard OpenAI format.
11. **Embeddings support:** Yes, `POST /v1/embeddings` (when embedding model is loaded).
12. **Vision/multimodal support:** Yes, on supported VLM models via OpenAI `image_url` format.
13. **Current stable version (late 2026):** UNVERIFIED (0.5.x–0.7.x+).
14. **Licence:** AGPL-3.0 (Apache-2.0 for some Cortex components).
15. **How user starts server:** Manual click "Start Server" in Jan's Local API Server tab (or auto-start option in settings).

---

### Tier 2 (Ship Second)

#### 4. GPT4All (Nomic)
1. **Default port(s):** `4891` (`http://localhost:4891`).
2. **API format:** OpenAI-compatible (`/v1/`).
   - Base URL: `http://localhost:4891/v1` (`/v1/models`, `/v1/chat/completions`, `/v1/completions`).
3. **Model listing endpoint and response shape:**
   - `GET /v1/models`: `{ "object": "list", "data": [ { "id": "Llama 3 8B Instruct", "object": "model", "created": 0, "owned_by": "humanity", "permissions": [] } ] }`
4. **Auth requirements:** None.
5. **Windows detection:**
   - Process names: `chat.exe`, `gpt4all.exe`
   - Default install paths: `%LOCALAPPDATA%\nomic.ai\GPT4All`, `%PROGRAMFILES%\GPT4All`
   - Registry: `HKCU\Software\nomic.ai\GPT4All` (UNVERIFIED)
   - Env vars: None standard.
6. **Health check endpoint:** `GET /v1/models`.
7. **Streaming support:** Yes, OpenAI SSE (`stream: true`).
8. **Quirks vs OpenAI spec:**
   - Model IDs are human-readable display names with spaces (e.g., `"Llama 3 8B Instruct"`).
   - Single-model concurrency: processes one request at a time; concurrent requests queue or fail.
   - Local API Server is disabled by default; must be enabled in Settings → Application → Enable Local API Server.
9. **Platform:** Windows native (x64). Does not require WSL.
10. **Chat completions request/response differences:** Standard OpenAI format; some fields like `tools`/`tool_choice` and `response_format` are unsupported.
11. **Embeddings support:** Limited/UNVERIFIED on HTTP server (Nomic Embed is primarily used internally for LocalDocs).
12. **Vision/multimodal support:** No (text-only via local API server).
13. **Current stable version (late 2026):** UNVERIFIED (3.x).
14. **Licence:** MIT.
15. **How user starts server:** Enable "Enable Local API Server" in GPT4All Settings; runs while GPT4All app is open.

---

#### 5. Msty
1. **Default port(s):** `10000` (`http://localhost:10000`).
2. **API format:** OpenAI-compatible (`/v1/`) and Ollama-compatible proxy (`/api/`).
   - Base URL: `http://localhost:10000/v1` (`/v1/models`, `/v1/chat/completions`, `/v1/embeddings`).
3. **Model listing endpoint and response shape:**
   - `GET /v1/models`: OpenAI list format `{ "object": "list", "data": [ { "id": "...", "object": "model" } ] }`.
   - `GET /api/tags`: Ollama-compatible model list.
4. **Auth requirements:** None by default (optional key in Local AI Service settings).
5. **Windows detection:**
   - Process names: `Msty.exe`, `msty-server.exe`
   - Default install paths: `%LOCALAPPDATA%\Programs\Msty`, `%APPDATA%\Msty`
   - Registry: `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall`
   - Env vars: None standard.
6. **Health check endpoint:** `GET /v1/models` or `GET /`.
7. **Streaming support:** Yes, OpenAI SSE and Ollama NDJSON.
8. **Quirks vs OpenAI spec:**
   - Msty bundles its own local AI service (based on Ollama/llama.cpp) on port `10000` so it does not collide with Ollama on `11434`.
   - Model names follow Ollama `name:tag` conventions for local models.
9. **Platform:** Windows native (x64; ARM64 UNVERIFIED). Does not require WSL.
10. **Chat completions request/response differences:** Standard OpenAI format on `/v1/chat/completions`.
11. **Embeddings support:** Yes, `POST /v1/embeddings` and `POST /api/embed`.
12. **Vision/multimodal support:** Yes, on supported VLM models.
13. **Current stable version (late 2026):** UNVERIFIED (1.x–2.x).
14. **Licence:** Proprietary (free tier available).
15. **How user starts server:** Auto-starts with Msty desktop app when Local AI Service is enabled.

---

#### 6. LocalAI
1. **Default port(s):** `8080` (`http://localhost:8080`).
2. **API format:** OpenAI-compatible (`/v1/`).
   - Base URL: `http://localhost:8080/v1` (`/v1/models`, `/v1/chat/completions`, `/v1/completions`, `/v1/embeddings`).
3. **Model listing endpoint and response shape:**
   - `GET /v1/models`: `{ "object": "list", "data": [ { "id": "llama-3.2-3b-instruct", "object": "model" } ] }`
4. **Auth requirements:** Optional Bearer token (`API_KEY` env var); none by default.
5. **Windows detection:**
   - Process names: `local-ai.exe` (or running inside Docker/WSL)
   - Default install paths: User-chosen or Docker container
   - Registry: None.
   - Env vars: `LOCALAI_ADDRESS`, `LOCALAI_MODELS_PATH`, `API_KEY`
6. **Health check endpoint:** `GET /readyz` returns `200 OK`.
7. **Streaming support:** Yes, OpenAI SSE.
8. **Quirks vs OpenAI spec:**
   - Port `8080` is commonly shared with llama.cpp server and web dev servers — must verify response signature.
   - Frequently run via Docker Desktop / WSL2 on Windows rather than native binary.
9. **Platform:** Linux-first; Windows via Docker/WSL2 (native Windows binary experimental/UNVERIFIED).
10. **Chat completions request/response differences:** Standard OpenAI format.
11. **Embeddings support:** Yes, `POST /v1/embeddings`.
12. **Vision/multimodal support:** Yes, via OpenAI `image_url` format on VLM backends.
13. **Current stable version (late 2026):** UNVERIFIED (2.x–3.x).
14. **Licence:** MIT.
15. **How user starts server:** Manual CLI (`local-ai run`) or `docker run -p 8080:8080 localai/localai`.

---

### Tier 3 (Power Users)

#### 7. llama.cpp server (`llama-server`)
1. **Default port(s):** `8080` (`http://localhost:8080`). Configurable via `--port`.
2. **API format:** OpenAI-compatible (`/v1/`) plus native endpoints (`/completion`, `/embedding`, `/health`, `/props`).
   - Base URL: `http://localhost:8080/v1` (`/v1/models`, `/v1/chat/completions`, `/v1/completions`, `/v1/embeddings`).
3. **Model listing endpoint and response shape:**
   - `GET /v1/models`: `{ "object": "list", "data": [ { "id": "Meta-Llama-3.1-8B-Instruct-Q4_K_M.gguf", "object": "model", "created": 1710000000, "owned_by": "llamacpp", "meta": { "vocab_type": 2, "n_vocab": 128256, "n_ctx_train": 131072, "n_embd": 4096, "n_params": 8030261248, "size": 4920739200 } } ] }`
4. **Auth requirements:** Optional Bearer token if launched with `--api-key`. None by default.
5. **Windows detection:**
   - Process names: `llama-server.exe`, `server.exe`
   - Default install paths: User-chosen (often via `winget`, `scoop`, or GitHub release zip)
   - Registry: None.
   - Env vars: `LLAMA_ARG_PORT`, `LLAMA_ARG_HOST`, `LLAMA_API_KEY`
6. **Health check endpoint:** `GET /health` returns `200 OK` `{ "status": "ok" }` (or `503` `{ "status": "loading model" }` while loading).
7. **Streaming support:** Yes, OpenAI SSE.
8. **Quirks vs OpenAI spec:**
   - Serves a single loaded GGUF model at a time (or router mode in newer builds).
   - `/v1/models` returns the GGUF filename or `--alias` as `id`.
   - Embeddings require launching with `--embedding` flag.
9. **Platform:** Windows native (x64 and ARM64; CUDA, Vulkan, SYCL, CPU). Does not require WSL.
10. **Chat completions request/response differences:** Standard OpenAI format. Returns extra `timings` object.
11. **Embeddings support:** Yes, `POST /v1/embeddings` (when `--embedding` is enabled).
12. **Vision/multimodal support:** Yes, when launched with `--mmproj` projector file, via OpenAI `image_url`.
13. **Current stable version (late 2026):** Rolling build numbers (`b4xxx`–`b6xxx+`).
14. **Licence:** MIT.
15. **How user starts server:** Manual CLI: `llama-server.exe -m model.gguf --port 8080`.

---

#### 8. Kobold.cpp
1. **Default port(s):** `5001` (`http://localhost:5001`).
2. **API format:** Native KoboldAI API (`/api/v1/`) AND OpenAI-compatible API (`/v1/`).
   - Native base URL: `http://localhost:5001/api/v1` (`/api/v1/model`, `/api/v1/generate`, `/api/extra/generate/stream`, `/api/extra/version`).
   - OpenAI base URL: `http://localhost:5001/v1` (`/v1/models`, `/v1/chat/completions`, `/v1/completions`).
3. **Model listing endpoint and response shape:**
   - Native `GET /api/v1/model`: `{ "result": "koboldcpp/Meta-Llama-3.1-8B-Instruct-Q4_K_M" }`
   - OpenAI `GET /v1/models`: `{ "object": "list", "data": [ { "id": "koboldcpp/...", "object": "model" } ] }`
4. **Auth requirements:** Optional `--password` (Bearer token). None by default.
5. **Windows detection:**
   - Process names: `koboldcpp.exe`, `koboldcpp_cu12.exe`, `koboldcpp_nocuda.exe`
   - Default install paths: Standalone portable `.exe` (user-chosen)
   - Registry: None.
   - Env vars: None standard.
6. **Health check endpoint:** `GET /api/v1/model` or `GET /api/extra/version`.
7. **Streaming support:** Yes — OpenAI SSE on `/v1/chat/completions`, and Kobold SSE on `/api/extra/generate/stream`.
8. **Quirks vs OpenAI spec:**
   - Single-model server; single-request queue by default unless `--multiuser` is enabled.
   - Native Kobold API uses `prompt` + `max_length` + `max_context_length` instead of `messages`.
9. **Platform:** Windows native (x64; ARM64 UNVERIFIED). Does not require WSL.
10. **Chat completions request/response differences:** OpenAI endpoint is compatible; native `/api/v1/generate` requires flattening chat messages into a prompt string and returns `{ "results": [ { "text": "..." } ] }`.
11. **Embeddings support:** Yes, `POST /v1/embeddings` (when `--embeddingsmodel` is configured).
12. **Vision/multimodal support:** Yes, when `--mmproj` is loaded.
13. **Current stable version (late 2026):** UNVERIFIED (1.8x–1.10x+).
14. **Licence:** AGPL-3.0.
15. **How user starts server:** Double-click `koboldcpp.exe` (opens launcher GUI) or CLI `koboldcpp.exe --model model.gguf --port 5001`.

---

#### 9. text-generation-webui (oobabooga)
1. **Default port(s):** `5000` (OpenAI API server; Web UI is on `7860`).
2. **API format:** OpenAI-compatible (`/v1/`).
   - Base URL: `http://localhost:5000/v1` (`/v1/models`, `/v1/chat/completions`, `/v1/completions`, `/v1/embeddings`).
3. **Model listing endpoint and response shape:**
   - `GET /v1/models`: `{ "object": "list", "data": [ { "id": "loaded-model-name", "object": "model" } ] }`
4. **Auth requirements:** Optional `--api-key` (Bearer token). None by default.
5. **Windows detection:**
   - Process names: `python.exe` (command line contains `server.py` and `--api`)
   - Default install paths: User-chosen (`text-generation-webui`)
   - Registry: None.
   - Env vars: `OPENAI_API_KEY` (optional)
6. **Health check endpoint:** `GET /v1/models`.
7. **Streaming support:** Yes, OpenAI SSE.
8. **Quirks vs OpenAI spec:**
   - Must be started with `--api` flag to expose port `5000`.
   - Supports extra sampling parameters (`top_k`, `min_p`, `repetition_penalty`, `mode`, `character`).
9. **Platform:** Windows native (via Python/conda/one-click installer). Does not require WSL.
10. **Chat completions request/response differences:** Standard OpenAI format.
11. **Embeddings support:** Yes, `POST /v1/embeddings` (when embedding model/extension is configured).
12. **Vision/multimodal support:** Via multimodal extensions (e.g., `multimodal`).
13. **Current stable version (late 2026):** Rolling releases (`v2.x`–`v3.x+`, UNVERIFIED).
14. **Licence:** AGPL-3.0.
15. **How user starts server:** Manual `start_windows.bat --api` or `python server.py --api`.

---

#### 10. vLLM
1. **Default port(s):** `8000` (`http://localhost:8000`).
2. **API format:** OpenAI-compatible (`/v1/`).
   - Base URL: `http://localhost:8000/v1` (`/v1/models`, `/v1/chat/completions`, `/v1/completions`, `/v1/embeddings`).
3. **Model listing endpoint and response shape:**
   - `GET /v1/models`: `{ "object": "list", "data": [ { "id": "meta-llama/Llama-3.1-8B-Instruct", "object": "model", "max_model_len": 8192, "owned_by": "vllm" } ] }`
4. **Auth requirements:** Optional `--api-key` (`VLLM_API_KEY` env var). None by default.
5. **Windows detection:**
   - Process names: `vllm` / `python` (typically inside WSL2 or Docker on Windows)
   - Default install paths: WSL2 / Docker
   - Registry: None.
   - Env vars: `VLLM_API_KEY`, `VLLM_HOST_IP`
6. **Health check endpoint:** `GET /health` returns `200 OK` (empty body). `GET /version` returns `{ "version": "..." }`.
7. **Streaming support:** Yes, OpenAI SSE.
8. **Quirks vs OpenAI spec:**
   - Requires WSL2 or Docker on Windows (Linux-only CUDA runtime).
   - High concurrency via continuous batching.
   - Model ID is the HuggingFace repo ID or `--served-model-name`.
9. **Platform:** Linux-native; requires WSL2 or Docker on Windows.
10. **Chat completions request/response differences:** Standard OpenAI format; supports guided decoding extensions.
11. **Embeddings support:** Yes, `POST /v1/embeddings` (when serving an embedding model).
12. **Vision/multimodal support:** Yes, via OpenAI `image_url` on supported VLM models.
13. **Current stable version (late 2026):** UNVERIFIED (0.7.x–0.12.x+).
14. **Licence:** Apache-2.0.
15. **How user starts server:** Manual CLI in WSL2/Docker: `vllm serve <model> --port 8000`.

---

#### 11. AnythingLLM
1. **Default port(s):** `3001` (`http://localhost:3001`).
2. **API format:** OpenAI-compatible developer API (`/api/v1/openai/`) plus AnythingLLM REST API (`/api/v1/`).
   - OpenAI-compatible base URL: `http://localhost:3001/api/v1/openai` (`/models`, `/chat/completions`).
3. **Model listing endpoint and response shape:**
   - `GET /api/v1/openai/models`: `{ "object": "list", "data": [ { "id": "workspace-slug", "object": "model", "owned_by": "anythingllm" } ] }` (workspaces are exposed as models).
4. **Auth requirements:** **Required.** Bearer token (`Authorization: Bearer <API_KEY>`) generated in AnythingLLM Settings → Developer API.
5. **Windows detection:**
   - Process names: `AnythingLLM.exe`
   - Default install paths: `%LOCALAPPDATA%\Programs\anythingllm-desktop`
   - Registry: `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall`
   - Env vars: None standard.
6. **Health check endpoint:** `GET /api/ping` returns `{ "online": true }`.
7. **Streaming support:** Yes, OpenAI SSE on `/api/v1/openai/chat/completions`.
8. **Quirks vs OpenAI spec:**
   - Requires API key even on localhost.
   - "Models" in `/api/v1/openai/models` correspond to AnythingLLM **workspaces** (RAG-backed), not raw LLM weights.
9. **Platform:** Windows native (x64 and ARM64). Does not require WSL.
10. **Chat completions request/response differences:** Standard OpenAI format on `/api/v1/openai/chat/completions`, backed by workspace RAG context.
11. **Embeddings support:** Internal to workspaces; OpenAI `/v1/embeddings` not exposed.
12. **Vision/multimodal support:** Depends on underlying LLM provider configured in AnythingLLM.
13. **Current stable version (late 2026):** UNVERIFIED (1.7.x+).
14. **Licence:** MIT.
15. **How user starts server:** Auto-starts when AnythingLLM Desktop is running.

---

#### 12. Open WebUI
1. **Default port(s):** `3000` (Docker default) or `8080` (`pip install open-webui` default).
2. **API format:** OpenAI-compatible proxy (`/api/chat/completions`, `/api/models`, or `/openai/v1/`).
   - Base URL: `http://localhost:3000/api` (or `:8080/api`).
3. **Model listing endpoint and response shape:**
   - `GET /api/models`: `{ "data": [ { "id": "llama3.2:3b", "name": "llama3.2:3b", "object": "model", "owned_by": "ollama" } ] }`
4. **Auth requirements:** **Required.** Bearer token (`Authorization: Bearer sk-...`) generated in Account → API Keys (or JWT session token).
5. **Windows detection:**
   - Process names: `open-webui.exe` / `python.exe` (or Docker container)
   - Default install paths: Python venv or Docker container
   - Registry: None.
   - Env vars: `WEBUI_SECRET_KEY`, `OLLAMA_BASE_URL`
6. **Health check endpoint:** `GET /health` returns `{ "status": true }`.
7. **Streaming support:** Yes, OpenAI SSE.
8. **Quirks vs OpenAI spec:**
   - Requires an API key (cannot query `/api/models` unauthenticated).
   - Acts as a frontend/aggregator over Ollama and OpenAI backends; may duplicate models already discovered directly from Ollama.
9. **Platform:** Cross-platform Python/Docker (runs natively via `pip` on Windows or via Docker/WSL2).
10. **Chat completions request/response differences:** Standard OpenAI format at `POST /api/chat/completions`.
11. **Embeddings support:** Internal RAG; not a primary standalone embeddings server.
12. **Vision/multimodal support:** Yes, passes through OpenAI `image_url` to underlying VLM models.
13. **Current stable version (late 2026):** UNVERIFIED (0.5.x–0.7.x+).
14. **Licence:** Open WebUI License (BSD-3-Clause with branding clause).
15. **How user starts server:** Manual `open-webui serve` or `docker run -p 3000:8080 ghcr.io/open-webui/open-webui:main`.

---

## SECTION 2 — Backend Registry JSON

```json src/PortalAIHost/Assets/backends.json
[
  {
    "id": "ollama",
    "name": "Ollama",
    "tier": 1,
    "website": "https://ollama.com",
    "default_ports": [11434],
    "base_url_template": "http://localhost:{port}",
    "api_formats": ["openai_compatible", "native"],
    "endpoints": {
      "models": { "method": "GET", "path": "/api/tags", "openai_compat": "/v1/models" },
      "chat": { "method": "POST", "path": "/api/chat", "openai_compat": "/v1/chat/completions" },
      "completions": { "method": "POST", "path": "/api/generate", "openai_compat": "/v1/completions" },
      "embeddings": { "method": "POST", "path": "/api/embed", "openai_compat": "/v1/embeddings" },
      "health": { "method": "GET", "path": "/" },
      "version": { "method": "GET", "path": "/api/version" }
    },
    "auth": { "required": false, "type": null, "header": null, "default_key": null },
    "detection": {
      "process_names": ["ollama.exe", "ollama app.exe"],
      "service_names": [],
      "install_paths": ["%LOCALAPPDATA%\\Programs\\Ollama"],
      "registry_keys": ["HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\Ollama_is1"],
      "env_vars": ["OLLAMA_HOST", "OLLAMA_MODELS"]
    },
    "capabilities": {
      "streaming": true,
      "embeddings": true,
      "vision": true,
      "function_calling": true,
      "concurrent_requests": true
    },
    "model_name_format": "name:tag",
    "model_name_examples": ["llama3.2:3b", "mistral:7b", "nomic-embed-text:latest"],
    "quirks": [
      "Native /api/chat defaults to stream:true if omitted",
      "Cold model load can take 5-30s before first token",
      "Model names include :tag suffix"
    ],
    "windows_native": true,
    "arm64": true,
    "requires_wsl": false,
    "auto_starts": true,
    "licence": "MIT",
    "version_checked": "0.6+"
  },
  {
    "id": "lmstudio",
    "name": "LM Studio",
    "tier": 1,
    "website": "https://lmstudio.ai",
    "default_ports": [1234],
    "base_url_template": "http://localhost:{port}",
    "api_formats": ["openai_compatible"],
    "endpoints": {
      "models": { "method": "GET", "path": "/v1/models", "openai_compat": "/v1/models" },
      "chat": { "method": "POST", "path": "/v1/chat/completions", "openai_compat": "/v1/chat/completions" },
      "completions": { "method": "POST", "path": "/v1/completions", "openai_compat": "/v1/completions" },
      "embeddings": { "method": "POST", "path": "/v1/embeddings", "openai_compat": "/v1/embeddings" },
      "health": { "method": "GET", "path": "/v1/models" },
      "version": null
    },
    "auth": { "required": false, "type": "bearer", "header": "Authorization", "default_key": null },
    "detection": {
      "process_names": ["LM Studio.exe", "lms.exe"],
      "service_names": [],
      "install_paths": ["%LOCALAPPDATA%\\Programs\\LM Studio", "%LOCALAPPDATA%\\LM-Studio"],
      "registry_keys": [],
      "env_vars": []
    },
    "capabilities": {
      "streaming": true,
      "embeddings": true,
      "vision": true,
      "function_calling": true,
      "concurrent_requests": true
    },
    "model_name_format": "publisher/model-name",
    "model_name_examples": ["lmstudio-community/Meta-Llama-3.1-8B-Instruct-GGUF", "qwen2.5-7b-instruct"],
    "quirks": [
      "Local server must be started manually in Developer tab or via 'lms server start'",
      "JIT model loading may delay first response"
    ],
    "windows_native": true,
    "arm64": true,
    "requires_wsl": false,
    "auto_starts": false,
    "licence": "Proprietary",
    "version_checked": "0.3+"
  },
  {
    "id": "jan",
    "name": "Jan",
    "tier": 1,
    "website": "https://jan.ai",
    "default_ports": [1337],
    "base_url_template": "http://localhost:{port}",
    "api_formats": ["openai_compatible"],
    "endpoints": {
      "models": { "method": "GET", "path": "/v1/models", "openai_compat": "/v1/models" },
      "chat": { "method": "POST", "path": "/v1/chat/completions", "openai_compat": "/v1/chat/completions" },
      "completions": { "method": "POST", "path": "/v1/completions", "openai_compat": "/v1/completions" },
      "embeddings": { "method": "POST", "path": "/v1/embeddings", "openai_compat": "/v1/embeddings" },
      "health": { "method": "GET", "path": "/v1/models" },
      "version": null
    },
    "auth": { "required": false, "type": "bearer", "header": "Authorization", "default_key": null },
    "detection": {
      "process_names": ["Jan.exe", "cortex.exe", "cortex-server.exe"],
      "service_names": [],
      "install_paths": ["%LOCALAPPDATA%\\Programs\\Jan", "%USERPROFILE%\\jan"],
      "registry_keys": [],
      "env_vars": []
    },
    "capabilities": {
      "streaming": true,
      "embeddings": true,
      "vision": true,
      "function_calling": true,
      "concurrent_requests": false
    },
    "model_name_format": "model-id",
    "model_name_examples": ["llama3.2-3b-instruct", "mistral-ins-7b-q4"],
    "quirks": [
      "Local API Server must be toggled on in Jan settings",
      "Optional API key may be configured by user"
    ],
    "windows_native": true,
    "arm64": false,
    "requires_wsl": false,
    "auto_starts": false,
    "licence": "AGPL-3.0",
    "version_checked": "0.5+"
  },
  {
    "id": "gpt4all",
    "name": "GPT4All",
    "tier": 2,
    "website": "https://www.nomic.ai/gpt4all",
    "default_ports": [4891],
    "base_url_template": "http://localhost:{port}",
    "api_formats": ["openai_compatible"],
    "endpoints": {
      "models": { "method": "GET", "path": "/v1/models", "openai_compat": "/v1/models" },
      "chat": { "method": "POST", "path": "/v1/chat/completions", "openai_compat": "/v1/chat/completions" },
      "completions": { "method": "POST", "path": "/v1/completions", "openai_compat": "/v1/completions" },
      "embeddings": null,
      "health": { "method": "GET", "path": "/v1/models" },
      "version": null
    },
    "auth": { "required": false, "type": null, "header": null, "default_key": null },
    "detection": {
      "process_names": ["chat.exe", "gpt4all.exe"],
      "service_names": [],
      "install_paths": ["%LOCALAPPDATA%\\nomic.ai\\GPT4All", "%PROGRAMFILES%\\GPT4All"],
      "registry_keys": [],
      "env_vars": []
    },
    "capabilities": {
      "streaming": true,
      "embeddings": false,
      "vision": false,
      "function_calling": false,
      "concurrent_requests": false
    },
    "model_name_format": "Display Name",
    "model_name_examples": ["Llama 3 8B Instruct", "Mistral Instruct"],
    "quirks": [
      "Model IDs contain spaces",
      "Single-request concurrency only",
      "Local API Server must be enabled in Application Settings"
    ],
    "windows_native": true,
    "arm64": false,
    "requires_wsl": false,
    "auto_starts": false,
    "licence": "MIT",
    "version_checked": "3.x"
  },
  {
    "id": "msty",
    "name": "Msty",
    "tier": 2,
    "website": "https://msty.app",
    "default_ports": [10000],
    "base_url_template": "http://localhost:{port}",
    "api_formats": ["openai_compatible", "native"],
    "endpoints": {
      "models": { "method": "GET", "path": "/v1/models", "openai_compat": "/v1/models" },
      "chat": { "method": "POST", "path": "/v1/chat/completions", "openai_compat": "/v1/chat/completions" },
      "completions": { "method": "POST", "path": "/v1/completions", "openai_compat": "/v1/completions" },
      "embeddings": { "method": "POST", "path": "/v1/embeddings", "openai_compat": "/v1/embeddings" },
      "health": { "method": "GET", "path": "/v1/models" },
      "version": null
    },
    "auth": { "required": false, "type": "bearer", "header": "Authorization", "default_key": null },
    "detection": {
      "process_names": ["Msty.exe", "msty-server.exe"],
      "service_names": [],
      "install_paths": ["%LOCALAPPDATA%\\Programs\\Msty", "%APPDATA%\\Msty"],
      "registry_keys": [],
      "env_vars": []
    },
    "capabilities": {
      "streaming": true,
      "embeddings": true,
      "vision": true,
      "function_calling": true,
      "concurrent_requests": true
    },
    "model_name_format": "name:tag",
    "model_name_examples": ["llama3.2:3b", "qwen2.5:7b"],
    "quirks": [
      "Runs bundled local AI service on port 10000 to avoid Ollama port conflict"
    ],
    "windows_native": true,
    "arm64": false,
    "requires_wsl": false,
    "auto_starts": true,
    "licence": "Proprietary",
    "version_checked": "1.x"
  },
  {
    "id": "localai",
    "name": "LocalAI",
    "tier": 2,
    "website": "https://localai.io",
    "default_ports": [8080],
    "base_url_template": "http://localhost:{port}",
    "api_formats": ["openai_compatible"],
    "endpoints": {
      "models": { "method": "GET", "path": "/v1/models", "openai_compat": "/v1/models" },
      "chat": { "method": "POST", "path": "/v1/chat/completions", "openai_compat": "/v1/chat/completions" },
      "completions": { "method": "POST", "path": "/v1/completions", "openai_compat": "/v1/completions" },
      "embeddings": { "method": "POST", "path": "/v1/embeddings", "openai_compat": "/v1/embeddings" },
      "health": { "method": "GET", "path": "/readyz" },
      "version": null
    },
    "auth": { "required": false, "type": "bearer", "header": "Authorization", "default_key": null },
    "detection": {
      "process_names": ["local-ai.exe"],
      "service_names": [],
      "install_paths": [],
      "registry_keys": [],
      "env_vars": ["LOCALAI_ADDRESS", "LOCALAI_MODELS_PATH"]
    },
    "capabilities": {
      "streaming": true,
      "embeddings": true,
      "vision": true,
      "function_calling": true,
      "concurrent_requests": true
    },
    "model_name_format": "model-name",
    "model_name_examples": ["llama-3.2-3b-instruct", "bert-embeddings"],
    "quirks": [
      "Port 8080 may conflict with llama.cpp server or web servers",
      "Commonly run via Docker/WSL2 on Windows"
    ],
    "windows_native": false,
    "arm64": false,
    "requires_wsl": true,
    "auto_starts": false,
    "licence": "MIT",
    "version_checked": "2.x"
  },
  {
    "id": "llamacpp",
    "name": "llama.cpp server",
    "tier": 3,
    "website": "https://github.com/ggml-org/llama.cpp",
    "default_ports": [8080],
    "base_url_template": "http://localhost:{port}",
    "api_formats": ["openai_compatible"],
    "endpoints": {
      "models": { "method": "GET", "path": "/v1/models", "openai_compat": "/v1/models" },
      "chat": { "method": "POST", "path": "/v1/chat/completions", "openai_compat": "/v1/chat/completions" },
      "completions": { "method": "POST", "path": "/v1/completions", "openai_compat": "/v1/completions" },
      "embeddings": { "method": "POST", "path": "/v1/embeddings", "openai_compat": "/v1/embeddings" },
      "health": { "method": "GET", "path": "/health" },
      "version": null
    },
    "auth": { "required": false, "type": "bearer", "header": "Authorization", "default_key": null },
    "detection": {
      "process_names": ["llama-server.exe"],
      "service_names": [],
      "install_paths": [],
      "registry_keys": [],
      "env_vars": ["LLAMA_ARG_PORT", "LLAMA_ARG_HOST"]
    },
    "capabilities": {
      "streaming": true,
      "embeddings": true,
      "vision": true,
      "function_calling": true,
      "concurrent_requests": true
    },
    "model_name_format": "filename.gguf",
    "model_name_examples": ["Meta-Llama-3.1-8B-Instruct-Q4_K_M.gguf"],
    "quirks": [
      "Health endpoint returns 503 while model is loading",
      "Embeddings require --embedding launch flag"
    ],
    "windows_native": true,
    "arm64": true,
    "requires_wsl": false,
    "auto_starts": false,
    "licence": "MIT",
    "version_checked": "rolling"
  },
  {
    "id": "koboldcpp",
    "name": "Kobold.cpp",
    "tier": 3,
    "website": "https://github.com/LostRuins/koboldcpp",
    "default_ports": [5001],
    "base_url_template": "http://localhost:{port}",
    "api_formats": ["kobold", "openai_compatible"],
    "endpoints": {
      "models": { "method": "GET", "path": "/api/v1/model", "openai_compat": "/v1/models" },
      "chat": { "method": "POST", "path": "/api/v1/generate", "openai_compat": "/v1/chat/completions" },
      "completions": { "method": "POST", "path": "/api/v1/generate", "openai_compat": "/v1/completions" },
      "embeddings": { "method": "POST", "path": "/v1/embeddings", "openai_compat": "/v1/embeddings" },
      "health": { "method": "GET", "path": "/api/v1/model" },
      "version": { "method": "GET", "path": "/api/extra/version" }
    },
    "auth": { "required": false, "type": "bearer", "header": "Authorization", "default_key": null },
    "detection": {
      "process_names": ["koboldcpp.exe", "koboldcpp_cu12.exe", "koboldcpp_nocuda.exe"],
      "service_names": [],
      "install_paths": [],
      "registry_keys": [],
      "env_vars": []
    },
    "capabilities": {
      "streaming": true,
      "embeddings": true,
      "vision": true,
      "function_calling": false,
      "concurrent_requests": false
    },
    "model_name_format": "koboldcpp/filename",
    "model_name_examples": ["koboldcpp/Meta-Llama-3.1-8B-Instruct-Q4_K_M"],
    "quirks": [
      "Single-model server; single-request queue unless --multiuser is enabled",
      "Native Kobold API uses flat prompt strings rather than chat messages"
    ],
    "windows_native": true,
    "arm64": false,
    "requires_wsl": false,
    "auto_starts": false,
    "licence": "AGPL-3.0",
    "version_checked": "1.8+"
  },
  {
    "id": "oobabooga",
    "name": "text-generation-webui",
    "tier": 3,
    "website": "https://github.com/oobabooga/text-generation-webui",
    "default_ports": [5000],
    "base_url_template": "http://localhost:{port}",
    "api_formats": ["openai_compatible"],
    "endpoints": {
      "models": { "method": "GET", "path": "/v1/models", "openai_compat": "/v1/models" },
      "chat": { "method": "POST", "path": "/v1/chat/completions", "openai_compat": "/v1/chat/completions" },
      "completions": { "method": "POST", "path": "/v1/completions", "openai_compat": "/v1/completions" },
      "embeddings": { "method": "POST", "path": "/v1/embeddings", "openai_compat": "/v1/embeddings" },
      "health": { "method": "GET", "path": "/v1/models" },
      "version": null
    },
    "auth": { "required": false, "type": "bearer", "header": "Authorization", "default_key": null },
    "detection": {
      "process_names": ["python.exe"],
      "service_names": [],
      "install_paths": [],
      "registry_keys": [],
      "env_vars": []
    },
    "capabilities": {
      "streaming": true,
      "embeddings": true,
      "vision": false,
      "function_calling": false,
      "concurrent_requests": false
    },
    "model_name_format": "model-folder-name",
    "model_name_examples": ["Llama-3.1-8B-Instruct"],
    "quirks": [
      "Must be launched with --api flag to enable OpenAI API on port 5000"
    ],
    "windows_native": true,
    "arm64": false,
    "requires_wsl": false,
    "auto_starts": false,
    "licence": "AGPL-3.0",
    "version_checked": "2.x"
  },
  {
    "id": "vllm",
    "name": "vLLM",
    "tier": 3,
    "website": "https://docs.vllm.ai",
    "default_ports": [8000],
    "base_url_template": "http://localhost:{port}",
    "api_formats": ["openai_compatible"],
    "endpoints": {
      "models": { "method": "GET", "path": "/v1/models", "openai_compat": "/v1/models" },
      "chat": { "method": "POST", "path": "/v1/chat/completions", "openai_compat": "/v1/chat/completions" },
      "completions": { "method": "POST", "path": "/v1/completions", "openai_compat": "/v1/completions" },
      "embeddings": { "method": "POST", "path": "/v1/embeddings", "openai_compat": "/v1/embeddings" },
      "health": { "method": "GET", "path": "/health" },
      "version": { "method": "GET", "path": "/version" }
    },
    "auth": { "required": false, "type": "bearer", "header": "Authorization", "default_key": null },
    "detection": {
      "process_names": [],
      "service_names": [],
      "install_paths": [],
      "registry_keys": [],
      "env_vars": ["VLLM_API_KEY", "VLLM_HOST_IP"]
    },
    "capabilities": {
      "streaming": true,
      "embeddings": true,
      "vision": true,
      "function_calling": true,
      "concurrent_requests": true
    },
    "model_name_format": "org/model-name",
    "model_name_examples": ["meta-llama/Llama-3.1-8B-Instruct", "Qwen/Qwen2.5-7B-Instruct"],
    "quirks": [
      "Requires WSL2 or Docker on Windows",
      "High concurrency via continuous batching"
    ],
    "windows_native": false,
    "arm64": false,
    "requires_wsl": true,
    "auto_starts": false,
    "licence": "Apache-2.0",
    "version_checked": "0.7+"
  },
  {
    "id": "anythingllm",
    "name": "AnythingLLM",
    "tier": 3,
    "website": "https://anythingllm.com",
    "default_ports": [3001],
    "base_url_template": "http://localhost:{port}",
    "api_formats": ["openai_compatible"],
    "endpoints": {
      "models": { "method": "GET", "path": "/api/v1/openai/models", "openai_compat": "/api/v1/openai/models" },
      "chat": { "method": "POST", "path": "/api/v1/openai/chat/completions", "openai_compat": "/api/v1/openai/chat/completions" },
      "completions": null,
      "embeddings": null,
      "health": { "method": "GET", "path": "/api/ping" },
      "version": null
    },
    "auth": { "required": true, "type": "bearer", "header": "Authorization", "default_key": null },
    "detection": {
      "process_names": ["AnythingLLM.exe"],
      "service_names": [],
      "install_paths": ["%LOCALAPPDATA%\\Programs\\anythingllm-desktop"],
      "registry_keys": [],
      "env_vars": []
    },
    "capabilities": {
      "streaming": true,
      "embeddings": false,
      "vision": false,
      "function_calling": false,
      "concurrent_requests": true
    },
    "model_name_format": "workspace-slug",
    "model_name_examples": ["my-workspace"],
    "quirks": [
      "Requires Developer API key even on localhost",
      "Exposes workspaces as models rather than raw LLM weights"
    ],
    "windows_native": true,
    "arm64": true,
    "requires_wsl": false,
    "auto_starts": true,
    "licence": "MIT",
    "version_checked": "1.7+"
  },
  {
    "id": "openwebui",
    "name": "Open WebUI",
    "tier": 3,
    "website": "https://openwebui.com",
    "default_ports": [3000, 8080],
    "base_url_template": "http://localhost:{port}",
    "api_formats": ["openai_compatible"],
    "endpoints": {
      "models": { "method": "GET", "path": "/api/models", "openai_compat": "/api/models" },
      "chat": { "method": "POST", "path": "/api/chat/completions", "openai_compat": "/api/chat/completions" },
      "completions": null,
      "embeddings": null,
      "health": { "method": "GET", "path": "/health" },
      "version": null
    },
    "auth": { "required": true, "type": "bearer", "header": "Authorization", "default_key": null },
    "detection": {
      "process_names": ["open-webui.exe"],
      "service_names": [],
      "install_paths": [],
      "registry_keys": [],
      "env_vars": ["WEBUI_SECRET_KEY"]
    },
    "capabilities": {
      "streaming": true,
      "embeddings": false,
      "vision": true,
      "function_calling": true,
      "concurrent_requests": true
    },
    "model_name_format": "provider-model-id",
    "model_name_examples": ["llama3.2:3b"],
    "quirks": [
      "Requires API key for model listing and chat completions",
      "Often proxies Ollama models which may already be discovered directly"
    ],
    "windows_native": true,
    "arm64": false,
    "requires_wsl": false,
    "auto_starts": false,
    "licence": "Open WebUI License",
    "version_checked": "0.5+"
  }
]
```

---

## SECTION 3 — C# Data Models

```csharp src/PortalAIHost/Models/ExternalBackend.cs
using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PortalAIHost.Services.Backends;

/// <summary>
/// Represents the lifecycle state of an external local AI backend.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<BackendStatus>))]
public enum BackendStatus
{
    NotInstalled,
    Installed,
    Running,
    Connected,
    Error
}

/// <summary>
/// Represents the kind of change reported by <see cref="BackendEvent"/>.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<BackendChangeKind>))]
public enum BackendChangeKind
{
    Added,
    Removed,
    ModelsChanged,
    StatusChanged
}

/// <summary>
/// Describes a single HTTP endpoint in a backend registry entry.
/// </summary>
public sealed record BackendEndpointDefinition(
    [property: JsonPropertyName("method")] string Method,
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("openai_compat")] string? OpenAiCompat = null);

/// <summary>
/// Describes all API endpoints supported by a backend.
/// </summary>
public sealed record BackendEndpoints(
    [property: JsonPropertyName("models")] BackendEndpointDefinition? Models,
    [property: JsonPropertyName("chat")] BackendEndpointDefinition? Chat,
    [property: JsonPropertyName("completions")] BackendEndpointDefinition? Completions,
    [property: JsonPropertyName("embeddings")] BackendEndpointDefinition? Embeddings,
    [property: JsonPropertyName("health")] BackendEndpointDefinition? Health,
    [property: JsonPropertyName("version")] BackendEndpointDefinition? Version);

/// <summary>
/// Describes authentication requirements for a backend.
/// </summary>
public sealed record BackendAuth(
    [property: JsonPropertyName("required")] bool Required,
    [property: JsonPropertyName("type")] string? Type,
    [property: JsonPropertyName("header")] string? Header,
    [property: JsonPropertyName("default_key")] string? DefaultKey);

/// <summary>
/// Describes Windows process, path, registry, and environment detection hints for a backend.
/// </summary>
public sealed record BackendDetection(
    [property: JsonPropertyName("process_names")] IReadOnlyList<string> ProcessNames,
    [property: JsonPropertyName("service_names")] IReadOnlyList<string> ServiceNames,
    [property: JsonPropertyName("install_paths")] IReadOnlyList<string> InstallPaths,
    [property: JsonPropertyName("registry_keys")] IReadOnlyList<string> RegistryKeys,
    [property: JsonPropertyName("env_vars")] IReadOnlyList<string> EnvVars);

/// <summary>
/// Describes feature capabilities supported by a backend.
/// </summary>
public sealed record BackendCapabilities(
    [property: JsonPropertyName("streaming")] bool Streaming,
    [property: JsonPropertyName("embeddings")] bool Embeddings,
    [property: JsonPropertyName("vision")] bool Vision,
    [property: JsonPropertyName("function_calling")] bool FunctionCalling,
    [property: JsonPropertyName("concurrent_requests")] bool ConcurrentRequests);

/// <summary>
/// Static registry definition for an external local LLM backend, deserialised from <c>backends.json</c>.
/// </summary>
public sealed record BackendDefinition(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("tier")] int Tier,
    [property: JsonPropertyName("website")] string Website,
    [property: JsonPropertyName("default_ports")] IReadOnlyList<int> DefaultPorts,
    [property: JsonPropertyName("base_url_template")] string BaseUrlTemplate,
    [property: JsonPropertyName("api_formats")] IReadOnlyList<string> ApiFormats,
    [property: JsonPropertyName("endpoints")] BackendEndpoints Endpoints,
    [property: JsonPropertyName("auth")] BackendAuth Auth,
    [property: JsonPropertyName("detection")] BackendDetection Detection,
    [property: JsonPropertyName("capabilities")] BackendCapabilities Capabilities,
    [property: JsonPropertyName("model_name_format")] string ModelNameFormat,
    [property: JsonPropertyName("model_name_examples")] IReadOnlyList<string> ModelNameExamples,
    [property: JsonPropertyName("quirks")] IReadOnlyList<string> Quirks,
    [property: JsonPropertyName("windows_native")] bool WindowsNative,
    [property: JsonPropertyName("arm64")] bool Arm64,
    [property: JsonPropertyName("requires_wsl")] bool RequiresWsl,
    [property: JsonPropertyName("auto_starts")] bool AutoStarts,
    [property: JsonPropertyName("licence")] string Licence,
    [property: JsonPropertyName("version_checked")] string VersionChecked,
    [property: JsonPropertyName("is_custom")] bool IsCustom = false);

/// <summary>
/// Represents a model exposed by an external backend, normalised for Portal AI Host.
/// </summary>
public sealed record ExternalModel(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("backend_id")] string BackendId,
    [property: JsonPropertyName("backend_name")] string BackendName,
    [property: JsonPropertyName("parameter_size")] string? ParameterSize = null,
    [property: JsonPropertyName("quantization")] string? Quantization = null,
    [property: JsonPropertyName("supports_vision")] bool SupportsVision = false,
    [property: JsonPropertyName("supports_embeddings")] bool SupportsEmbeddings = false,
    [property: JsonPropertyName("context_length")] int? ContextLength = null);

/// <summary>
/// Represents a discovered running or installed external backend instance.
/// </summary>
public sealed record DiscoveredBackend(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("base_url")] string BaseUrl,
    [property: JsonPropertyName("version")] string? Version,
    [property: JsonPropertyName("response_time_ms")] long ResponseTimeMs,
    [property: JsonPropertyName("models")] IReadOnlyList<ExternalModel> Models,
    [property: JsonPropertyName("capabilities")] BackendCapabilities Capabilities,
    [property: JsonPropertyName("is_custom")] bool IsCustom,
    [property: JsonPropertyName("status")] BackendStatus Status = BackendStatus.Connected,
    [property: JsonPropertyName("tier")] int Tier = 1,
    [property: JsonPropertyName("install_path")] string? InstallPath = null,
    [property: JsonPropertyName("website")] string? Website = null);

/// <summary>
/// Event payload raised when the set of discovered backends, their status, or their models change.
/// </summary>
public sealed record BackendEvent(
    [property: JsonPropertyName("kind")] BackendChangeKind Kind,
    [property: JsonPropertyName("backend_id")] string BackendId,
    [property: JsonPropertyName("backend")] DiscoveredBackend? Backend = null,
    [property: JsonPropertyName("previous_status")] BackendStatus? PreviousStatus = null,
    [property: JsonPropertyName("new_status")] BackendStatus? NewStatus = null);

/// <summary>
/// Normalised OpenAI-shaped chat message used by the proxy layer.
/// </summary>
public sealed record ChatMessage(
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("content")] string Content);

/// <summary>
/// Normalised OpenAI-shaped chat completion request.
/// </summary>
public sealed record ChatRequest(
    [property: JsonPropertyName("model")] string Model,
    [property: JsonPropertyName("messages")] IReadOnlyList<ChatMessage> Messages,
    [property: JsonPropertyName("stream")] bool Stream = false,
    [property: JsonPropertyName("temperature")] double? Temperature = null,
    [property: JsonPropertyName("max_tokens")] int? MaxTokens = null,
    [property: JsonPropertyName("top_p")] double? TopP = null,
    [property: JsonPropertyName("stop")] IReadOnlyList<string>? Stop = null);

/// <summary>
/// Normalised token usage statistics.
/// </summary>
public sealed record ChatUsage(
    [property: JsonPropertyName("prompt_tokens")] int PromptTokens,
    [property: JsonPropertyName("completion_tokens")] int CompletionTokens,
    [property: JsonPropertyName("total_tokens")] int TotalTokens);

/// <summary>
/// A single choice in a non-streaming chat completion response.
/// </summary>
public sealed record ChatChoice(
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("message")] ChatMessage Message,
    [property: JsonPropertyName("finish_reason")] string? FinishReason);

/// <summary>
/// Normalised OpenAI-shaped non-streaming chat completion response.
/// </summary>
public sealed record ChatResponse(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("object")] string Object,
    [property: JsonPropertyName("created")] long Created,
    [property: JsonPropertyName("model")] string Model,
    [property: JsonPropertyName("choices")] IReadOnlyList<ChatChoice> Choices,
    [property: JsonPropertyName("usage")] ChatUsage? Usage = null);

/// <summary>
/// Delta payload inside a streaming chat completion chunk.
/// </summary>
public sealed record StreamDelta(
    [property: JsonPropertyName("role")] string? Role = null,
    [property: JsonPropertyName("content")] string? Content = null);

/// <summary>
/// A single choice inside a streaming chat completion chunk.
/// </summary>
public sealed record StreamChoice(
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("delta")] StreamDelta Delta,
    [property: JsonPropertyName("finish_reason")] string? FinishReason = null);

/// <summary>
/// Normalised OpenAI-shaped streaming chat completion chunk.
/// </summary>
public sealed record StreamChunk(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("object")] string Object,
    [property: JsonPropertyName("created")] long Created,
    [property: JsonPropertyName("model")] string Model,
    [property: JsonPropertyName("choices")] IReadOnlyList<StreamChoice> Choices);

/// <summary>
/// Normalised OpenAI-shaped embedding request.
/// </summary>
public sealed record EmbeddingRequest(
    [property: JsonPropertyName("model")] string Model,
    [property: JsonPropertyName("input")] IReadOnlyList<string> Input);

/// <summary>
/// A single embedding vector item.
/// </summary>
public sealed record EmbeddingData(
    [property: JsonPropertyName("object")] string Object,
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("embedding")] float[] Embedding);

/// <summary>
/// Normalised OpenAI-shaped embedding response.
/// </summary>
public sealed record EmbeddingResponse(
    [property: JsonPropertyName("object")] string Object,
    [property: JsonPropertyName("data")] IReadOnlyList<EmbeddingData> Data,
    [property: JsonPropertyName("model")] string Model,
    [property: JsonPropertyName("usage")] ChatUsage? Usage = null);

/// <summary>
/// Utility helpers for parsing model metadata from raw backend model identifiers.
/// </summary>
public static partial class ModelNameParser
{
    [GeneratedRegex(@"(?i)(?:^|[:\-_/\s])(\d+(?:\.\d+)?[bm])(?=$|[:\-_/\s.])")]
    private static partial Regex ParameterSizeRegex();

    [GeneratedRegex(@"(?i)(?:^|[:\-_/\s.])(q\d+(?:_[a-z0-9]+)*|fp16|bf16|f16|f32|int4|int8|awq|gptq|exl2)(?=$|[:\-_/\s.])")]
    private static partial Regex QuantizationRegex();

    /// <summary>
    /// Extracts parameter size, quantization, and capability hints from a raw model identifier.
    /// </summary>
    public static (string? ParameterSize, string? Quantization, bool SupportsVision, bool SupportsEmbeddings) Parse(string modelName)
    {
        if (string.IsNullOrWhiteSpace(modelName))
        {
            return (null, null, false, false);
        }

        string? paramSize = null;
        var paramMatch = ParameterSizeRegex().Match(modelName);
        if (paramMatch.Success)
        {
            paramSize = paramMatch.Groups[1].Value.ToUpperInvariant();
        }

        string? quant = null;
        var quantMatch = QuantizationRegex().Match(modelName);
        if (quantMatch.Success)
        {
            quant = quantMatch.Groups[1].Value.ToUpperInvariant();
        }

        var lower = modelName.ToLowerInvariant();
        bool supportsVision = lower.Contains("vision")
            || lower.Contains("llava")
            || lower.Contains("-vl")
            || lower.Contains("vl-")
            || lower.Contains("minicpm-v")
            || lower.Contains("pixtral")
            || lower.Contains("moondream");

        bool supportsEmbeddings = lower.Contains("embed")
            || lower.Contains("bge-")
            || lower.Contains("e5-")
            || lower.Contains("minilm");

        return (paramSize, quant, supportsVision, supportsEmbeddings);
    }
}

/// <summary>
/// Source-generated <see cref="System.Text.Json"/> serialization context for AOT compatibility.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = true)]
[JsonSerializable(typeof(BackendDefinition))]
[JsonSerializable(typeof(List<BackendDefinition>))]
[JsonSerializable(typeof(IReadOnlyList<BackendDefinition>))]
[JsonSerializable(typeof(DiscoveredBackend))]
[JsonSerializable(typeof(List<DiscoveredBackend>))]
[JsonSerializable(typeof(ExternalModel))]
[JsonSerializable(typeof(BackendEvent))]
[JsonSerializable(typeof(ChatMessage))]
[JsonSerializable(typeof(ChatRequest))]
[JsonSerializable(typeof(ChatResponse))]
[JsonSerializable(typeof(StreamChunk))]
[JsonSerializable(typeof(EmbeddingRequest))]
[JsonSerializable(typeof(EmbeddingResponse))]
public sealed partial class ExternalBackendJsonContext : JsonSerializerContext;
```

---

## SECTION 4 — Backend Discovery Service

```csharp src/PortalAIHost/Services/ExternalBackendService.cs
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace PortalAIHost.Services.Backends;

/// <summary>
/// Discovers, monitors, and proxies requests to external local LLM backends running on the same machine.
/// </summary>
public sealed class ExternalBackendService : IDisposable
{
    private const int MaxConcurrentScans = 4;
    private static readonly TimeSpan PerBackendTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan WatchInterval = TimeSpan.FromSeconds(30);

    private readonly string _registryPath;
    private readonly string _customBackendsPath;
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly IBackendDetector _detector;
    private readonly AdapterFactory _adapterFactory;

    private readonly Lock _stateLock = new();
    private readonly List<BackendDefinition> _definitions = [];
    private readonly List<BackendDefinition> _customDefinitions = [];
    private readonly ConcurrentDictionary<string, DiscoveredBackend> _discovered = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, bool> _disconnectedIds = new(StringComparer.OrdinalIgnoreCase);

    private CancellationTokenSource? _watchCts;
    private Task? _watchTask;
    private bool _disposed;

    /// <summary>
    /// Initialises a new instance of <see cref="ExternalBackendService"/>.
    /// </summary>
    /// <param name="registryPath">Path to <c>backends.json</c>.</param>
    /// <param name="customBackendsPath">Path to <c>custom-backends.json</c>.</param>
    /// <param name="httpClient">Optional shared <see cref="HttpClient"/> (for testing or DI).</param>
    /// <param name="detector">Optional process/install detector implementation.</param>
    /// <param name="adapterFactory">Optional API adapter factory.</param>
    public ExternalBackendService(
        string? registryPath = null,
        string? customBackendsPath = null,
        HttpClient? httpClient = null,
        IBackendDetector? detector = null,
        AdapterFactory? adapterFactory = null)
    {
        var appDataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PortalAIHost");

        _registryPath = registryPath ?? Path.Combine(AppContext.BaseDirectory, "Assets", "backends.json");
        _customBackendsPath = customBackendsPath ?? Path.Combine(appDataDir, "custom-backends.json");

        if (httpClient is not null)
        {
            _httpClient = httpClient;
            _ownsHttpClient = false;
        }
        else
        {
            var handler = new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                PooledConnectionIdleTimeout = TimeSpan.FromMinutes(1),
                MaxConnectionsPerServer = 8,
                ConnectTimeout = PerBackendTimeout
            };
            _httpClient = new HttpClient(handler, disposeHandler: true);
            _ownsHttpClient = true;
        }

        _detector = detector ?? new BackendDetector();
        _adapterFactory = adapterFactory ?? new AdapterFactory();
    }

    /// <summary>
    /// Snapshot of currently discovered backends.
    /// </summary>
    public IReadOnlyList<DiscoveredBackend> CurrentBackends
    {
        get
        {
            return _discovered.Values
                .OrderBy(b => b.Tier)
                .ThenBy(b => b.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }

    /// <summary>
    /// Snapshot of all loaded backend definitions (built-in and custom).
    /// </summary>
    public IReadOnlyList<BackendDefinition> RegisteredDefinitions
    {
        get
        {
            lock (_stateLock)
            {
                return [.. _definitions, .. _customDefinitions];
            }
        }
    }

    /// <summary>
    /// Raised when a backend is added, removed, changes status, or updates its model list.
    /// </summary>
    public event EventHandler<BackendEvent>? BackendsChanged;

    /// <summary>
    /// Loads the built-in <c>backends.json</c> registry and merges any user-added custom backends from <c>custom-backends.json</c>.
    /// </summary>
    public async Task LoadRegistryAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var loadedBuiltIn = await ReadDefinitionsFileAsync(_registryPath, ct).ConfigureAwait(false);
        var loadedCustom = await ReadDefinitionsFileAsync(_customBackendsPath, ct).ConfigureAwait(false);

        lock (_stateLock)
        {
            _definitions.Clear();
            _definitions.AddRange(loadedBuiltIn);

            _customDefinitions.Clear();
            foreach (var custom in loadedCustom)
            {
                _customDefinitions.Add(custom with { IsCustom = true });
            }
        }
    }

    /// <summary>
    /// Scans all registered backends in parallel (up to 4 concurrent) with a 3-second timeout per backend.
    /// </summary>
    public async Task<IReadOnlyList<DiscoveredBackend>> ScanAllAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        var definitions = RegisteredDefinitions;
        var results = new ConcurrentBag<DiscoveredBackend>();
        using var semaphore = new SemaphoreSlim(MaxConcurrentScans, MaxConcurrentScans);

        var tasks = definitions.Select(async def =>
        {
            await semaphore.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var discovered = await ScanDefinitionInternalAsync(def, ct).ConfigureAwait(false);
                if (discovered is not null)
                {
                    results.Add(discovered);
                    UpdateDiscoveredState(discovered);
                }
            }
            finally
            {
                semaphore.Release();
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);

        // Remove any previously discovered backends that are no longer in the registry
        var activeIds = definitions.Select(d => d.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var existingId in _discovered.Keys.ToArray())
        {
            if (!activeIds.Contains(existingId) && _discovered.TryRemove(existingId, out var removed))
            {
                RaiseBackendsChanged(new BackendEvent(BackendChangeKind.Removed, existingId, removed, removed.Status, BackendStatus.NotInstalled));
            }
        }

        return CurrentBackends;
    }

    /// <summary>
    /// Scans a single registered backend by its identifier.
    /// </summary>
    public async Task<DiscoveredBackend?> ScanSingleAsync(string backendId, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(backendId);

        var def = RegisteredDefinitions.FirstOrDefault(d => d.Id.Equals(backendId, StringComparison.OrdinalIgnoreCase));
        if (def is null)
        {
            return null;
        }

        var result = await ScanDefinitionInternalAsync(def, ct).ConfigureAwait(false);
        if (result is not null)
        {
            UpdateDiscoveredState(result);
        }

        return result;
    }

    /// <summary>
    /// Starts a background watcher loop that re-scans all backends every 30 seconds and raises <see cref="BackendsChanged"/> on deltas.
    /// </summary>
    public Task WatchAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        lock (_stateLock)
        {
            if (_watchTask is { IsCompleted: false })
            {
                return _watchTask;
            }

            _watchCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var token = _watchCts.Token;

            _watchTask = Task.Run(async () =>
            {
                using var timer = new PeriodicTimer(WatchInterval);
                try
                {
                    await ScanAllAsync(token).ConfigureAwait(false);
                    while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
                    {
                        await ScanAllAsync(token).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException)
                {
                    // Normal shutdown
                }
            }, token);

            return _watchTask;
        }
    }

    /// <summary>
    /// Stops the background watcher loop if running.
    /// </summary>
    public void StopWatching()
    {
        lock (_stateLock)
        {
            _watchCts?.Cancel();
            _watchCts?.Dispose();
            _watchCts = null;
            _watchTask = null;
        }
    }

    /// <summary>
    /// Marks a backend as disconnected in Portal AI Host without terminating its OS process.
    /// </summary>
    public void DisconnectBackend(string backendId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backendId);
        _disconnectedIds[backendId] = true;

        if (_discovered.TryGetValue(backendId, out var existing))
        {
            var updated = existing with { Status = BackendStatus.Running };
            _discovered[backendId] = updated;
            RaiseBackendsChanged(new BackendEvent(
                BackendChangeKind.StatusChanged,
                backendId,
                updated,
                existing.Status,
                BackendStatus.Running));
        }
    }

    /// <summary>
    /// Re-enables routing to a previously disconnected backend.
    /// </summary>
    public void ReconnectBackend(string backendId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backendId);
        _disconnectedIds.TryRemove(backendId, out _);
    }

    /// <summary>
    /// Adds a user-defined custom backend by URL, auto-detecting its API format, and persists it to <c>custom-backends.json</c>.
    /// </summary>
    public async Task<DiscoveredBackend> AddCustomBackendAsync(string name, string baseUrl, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(baseUrl);

        var trimmedUrl = baseUrl.Trim().TrimEnd('/');
        if (!Uri.TryCreate(trimmedUrl, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("Base URL must be a valid HTTP or HTTPS URI.", nameof(baseUrl));
        }

        if (!IsLoopbackHost(uri.Host))
        {
            throw new InvalidOperationException("Only loopback addresses (localhost, 127.0.0.1, ::1) are permitted for local backends.");
        }

        var detectedFormat = await DetectCustomApiFormatAsync(trimmedUrl, ct).ConfigureAwait(false);
        var slug = GenerateCustomId(name);
        var port = uri.Port > 0 ? uri.Port : (uri.Scheme == Uri.UriSchemeHttps ? 443 : 80);

        var endpoints = detectedFormat == "native"
            ? new BackendEndpoints(
                Models: new BackendEndpointDefinition("GET", "/api/tags", "/v1/models"),
                Chat: new BackendEndpointDefinition("POST", "/api/chat", "/v1/chat/completions"),
                Completions: new BackendEndpointDefinition("POST", "/api/generate", "/v1/completions"),
                Embeddings: new BackendEndpointDefinition("POST", "/api/embed", "/v1/embeddings"),
                Health: new BackendEndpointDefinition("GET", "/"),
                Version: new BackendEndpointDefinition("GET", "/api/version"))
            : new BackendEndpoints(
                Models: new BackendEndpointDefinition("GET", "/v1/models", "/v1/models"),
                Chat: new BackendEndpointDefinition("POST", "/v1/chat/completions", "/v1/chat/completions"),
                Completions: new BackendEndpointDefinition("POST", "/v1/completions", "/v1/completions"),
                Embeddings: new BackendEndpointDefinition("POST", "/v1/embeddings", "/v1/embeddings"),
                Health: new BackendEndpointDefinition("GET", "/v1/models"),
                Version: null);

        var definition = new BackendDefinition(
            Id: slug,
            Name: name.Trim(),
            Tier: 3,
            Website: trimmedUrl,
            DefaultPorts: [port],
            BaseUrlTemplate: trimmedUrl,
            ApiFormats: [detectedFormat],
            Endpoints: endpoints,
            Auth: new BackendAuth(false, null, null, null),
            Detection: new BackendDetection([], [], [], [], []),
            Capabilities: new BackendCapabilities(true, true, false, false, true),
            ModelNameFormat: "model-id",
            ModelNameExamples: [],
            Quirks: [],
            WindowsNative: true,
            Arm64: true,
            RequiresWsl: false,
            AutoStarts: false,
            Licence: "Custom",
            VersionChecked: "custom",
            IsCustom: true);

        lock (_stateLock)
        {
            _customDefinitions.RemoveAll(d => d.Id.Equals(slug, StringComparison.OrdinalIgnoreCase));
            _customDefinitions.Add(definition);
        }

        await SaveCustomBackendsAsync(ct).ConfigureAwait(false);

        var discovered = await ScanDefinitionInternalAsync(definition, ct).ConfigureAwait(false)
            ?? new DiscoveredBackend(
                Id: definition.Id,
                Name: definition.Name,
                BaseUrl: trimmedUrl,
                Version: null,
                ResponseTimeMs: 0,
                Models: [],
                Capabilities: definition.Capabilities,
                IsCustom: true,
                Status: BackendStatus.Error,
                Tier: definition.Tier,
                Website: definition.Website);

        UpdateDiscoveredState(discovered);
        return discovered;
    }

    /// <summary>
    /// Removes a user-added custom backend and updates <c>custom-backends.json</c>.
    /// </summary>
    public async Task<bool> RemoveCustomBackendAsync(string backendId, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(backendId);

        bool removedFromList;
        lock (_stateLock)
        {
            removedFromList = _customDefinitions.RemoveAll(d => d.Id.Equals(backendId, StringComparison.OrdinalIgnoreCase)) > 0;
        }

        if (!removedFromList)
        {
            return false;
        }

        await SaveCustomBackendsAsync(ct).ConfigureAwait(false);

        if (_discovered.TryRemove(backendId, out var removed))
        {
            RaiseBackendsChanged(new BackendEvent(
                BackendChangeKind.Removed,
                backendId,
                removed,
                removed.Status,
                BackendStatus.NotInstalled));
        }

        return true;
    }

    /// <summary>
    /// Lists all models available on a discovered backend, normalised to <see cref="ExternalModel"/>.
    /// </summary>
    public async Task<IReadOnlyList<ExternalModel>> GetModelsAsync(DiscoveredBackend backend, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(backend);

        var def = GetDefinitionOrThrow(backend.Id);
        var adapter = _adapterFactory.Create(def);
        return await adapter.ListModelsAsync(_httpClient, backend.BaseUrl, def, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Sends a non-streaming chat completion request to the specified external backend.
    /// </summary>
    public async Task<ChatResponse> ChatAsync(
        string backendId,
        string model,
        IList<ChatMessage> messages,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var (backend, def, adapter) = ResolveConnectedBackend(backendId);

        var request = new ChatRequest(
            Model: model,
            Messages: messages.ToArray(),
            Stream: false);

        return await adapter.ChatAsync(_httpClient, backend.BaseUrl, def, request, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Sends a streaming chat completion request to the specified external backend and yields normalised <see cref="StreamChunk"/> items.
    /// </summary>
    public async IAsyncEnumerable<StreamChunk> ChatStreamAsync(
        string backendId,
        string model,
        IList<ChatMessage> messages,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var (backend, def, adapter) = ResolveConnectedBackend(backendId);

        var request = new ChatRequest(
            Model: model,
            Messages: messages.ToArray(),
            Stream: true);

        await foreach (var chunk in adapter.ChatStreamAsync(_httpClient, backend.BaseUrl, def, request, ct).ConfigureAwait(false))
        {
            yield return chunk;
        }
    }

    /// <summary>
    /// Sends an embeddings request to the specified external backend.
    /// </summary>
    public async Task<EmbeddingResponse> EmbedAsync(
        string backendId,
        string model,
        IList<string> inputs,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var (backend, def, adapter) = ResolveConnectedBackend(backendId);

        var request = new EmbeddingRequest(model, inputs.ToArray());
        return await adapter.EmbedAsync(_httpClient, backend.BaseUrl, def, request, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopWatching();

        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }

    private async Task<DiscoveredBackend?> ScanDefinitionInternalAsync(BackendDefinition def, CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(PerBackendTimeout);
        var token = timeoutCts.Token;

        var installResult = def.IsCustom
            ? (Status: BackendStatus.Installed, InstallPath: (string?)null)
            : await _detector.DetectInstalledAsync(def, token).ConfigureAwait(false);

        var runningResult = def.IsCustom
            ? (IsRunning: true, Pid: (int?)null, Port: def.DefaultPorts.FirstOrDefault())
            : await _detector.DetectRunningAsync(def, token).ConfigureAwait(false);

        var port = def.IsCustom
            ? def.DefaultPorts.FirstOrDefault()
            : await _detector.FindPortAsync(def, runningResult.Pid, token).ConfigureAwait(false);

        var baseUrl = def.IsCustom
            ? def.BaseUrlTemplate.TrimEnd('/')
            : def.BaseUrlTemplate.Replace("{port}", port.ToString(), StringComparison.Ordinal).TrimEnd('/');

        var adapter = _adapterFactory.Create(def);
        var sw = Stopwatch.StartNew();
        bool healthy = false;
        string? version = null;
        IReadOnlyList<ExternalModel> models = [];

        try
        {
            (healthy, version) = await adapter.HealthCheckAsync(_httpClient, baseUrl, def, token).ConfigureAwait(false);
            if (healthy)
            {
                models = await adapter.ListModelsAsync(_httpClient, baseUrl, def, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            healthy = false;
        }
        catch (HttpRequestException)
        {
            healthy = false;
        }
        catch (JsonException)
        {
            healthy = false;
        }

        sw.Stop();

        BackendStatus status;
        if (healthy)
        {
            status = _disconnectedIds.ContainsKey(def.Id)
                ? BackendStatus.Running
                : BackendStatus.Connected;
        }
        else if (runningResult.IsRunning && !def.IsCustom)
        {
            status = BackendStatus.Running;
        }
        else if (def.IsCustom)
        {
            status = BackendStatus.Error;
        }
        else
        {
            status = installResult.Status;
        }

        return new DiscoveredBackend(
            Id: def.Id,
            Name: def.Name,
            BaseUrl: baseUrl,
            Version: version,
            ResponseTimeMs: healthy ? sw.ElapsedMilliseconds : 0,
            Models: models,
            Capabilities: def.Capabilities,
            IsCustom: def.IsCustom,
            Status: status,
            Tier: def.Tier,
            InstallPath: installResult.InstallPath,
            Website: def.Website);
    }

    private void UpdateDiscoveredState(DiscoveredBackend updated)
    {
        if (!_discovered.TryGetValue(updated.Id, out var existing))
        {
            _discovered[updated.Id] = updated;
            RaiseBackendsChanged(new BackendEvent(BackendChangeKind.Added, updated.Id, updated, null, updated.Status));
            return;
        }

        _discovered[updated.Id] = updated;

        if (existing.Status != updated.Status)
        {
            RaiseBackendsChanged(new BackendEvent(
                BackendChangeKind.StatusChanged,
                updated.Id,
                updated,
                existing.Status,
                updated.Status));
        }

        var oldModelIds = existing.Models.Select(m => m.Id).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        var newModelIds = updated.Models.Select(m => m.Id).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        if (!oldModelIds.SequenceEqual(newModelIds, StringComparer.Ordinal))
        {
            RaiseBackendsChanged(new BackendEvent(
                BackendChangeKind.ModelsChanged,
                updated.Id,
                updated,
                existing.Status,
                updated.Status));
        }
    }

    private async Task<string> DetectCustomApiFormatAsync(string baseUrl, CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(PerBackendTimeout);
        var token = timeoutCts.Token;

        // 1. Try OpenAI /v1/models
        if (await ProbeEndpointAsync($"{baseUrl}/v1/models", HttpMethod.Get, token).ConfigureAwait(false))
        {
            return "openai_compatible";
        }

        // 2. Try Ollama /api/tags
        if (await ProbeEndpointAsync($"{baseUrl}/api/tags", HttpMethod.Get, token).ConfigureAwait(false))
        {
            return "native";
        }

        // 3. Try OpenAI /v1/chat/completions (OPTIONS or empty POST returning 400/405/200)
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Options, $"{baseUrl}/v1/chat/completions");
            using var resp = await _httpClient.SendAsync(req, token).ConfigureAwait(false);
            if ((int)resp.StatusCode < 500)
            {
                return "openai_compatible";
            }
        }
        catch
        {
            // Fall back to openai_compatible
        }

        return "openai_compatible";
    }

    private async Task<bool> ProbeEndpointAsync(string url, HttpMethod method, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(method, url);
            using var resp = await _httpClient.SendAsync(req, ct).ConfigureAwait(false);
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    private (DiscoveredBackend Backend, BackendDefinition Definition, IBackendAdapter Adapter) ResolveConnectedBackend(string backendId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backendId);

        if (_disconnectedIds.ContainsKey(backendId))
        {
            throw new InvalidOperationException($"Backend '{backendId}' is currently disconnected.");
        }

        if (!_discovered.TryGetValue(backendId, out var backend) || backend.Status != BackendStatus.Connected)
        {
            throw new InvalidOperationException($"Backend '{backendId}' is not connected.");
        }

        var def = GetDefinitionOrThrow(backendId);
        var adapter = _adapterFactory.Create(def);
        return (backend, def, adapter);
    }

    private BackendDefinition GetDefinitionOrThrow(string backendId)
    {
        var def = RegisteredDefinitions.FirstOrDefault(d => d.Id.Equals(backendId, StringComparison.OrdinalIgnoreCase));
        return def ?? throw new KeyNotFoundException($"No backend definition found for '{backendId}'.");
    }

    private async Task<List<BackendDefinition>> ReadDefinitionsFileAsync(string path, CancellationToken ct)
    {
        if (!File.Exists(path))
        {
            return [];
        }

        try
        {
            await using var stream = File.OpenRead(path);
            var items = await JsonSerializer.DeserializeAsync(
                stream,
                ExternalBackendJsonContext.Default.ListBackendDefinition,
                ct).ConfigureAwait(false);

            return items ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private async Task SaveCustomBackendsAsync(CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(_customBackendsPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        List<BackendDefinition> snapshot;
        lock (_stateLock)
        {
            snapshot = [.. _customDefinitions];
        }

        await using var stream = File.Create(_customBackendsPath);
        await JsonSerializer.SerializeAsync(
            stream,
            snapshot,
            ExternalBackendJsonContext.Default.ListBackendDefinition,
            ct).ConfigureAwait(false);
    }

    private void RaiseBackendsChanged(BackendEvent evt)
    {
        BackendsChanged?.Invoke(this, evt);
    }

    private static bool IsLoopbackHost(string host)
    {
        return host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.Equals("127.0.0.1", StringComparison.Ordinal)
            || host.Equals("::1", StringComparison.Ordinal)
            || host.Equals("[::1]", StringComparison.Ordinal);
    }

    private static string GenerateCustomId(string name)
    {
        var chars = name.Trim().ToLowerInvariant()
            .Select(c => char.IsLetterOrDigit(c) ? c : '-')
            .ToArray();
        var slug = new string(chars).Trim('-');
        while (slug.Contains("--", StringComparison.Ordinal))
        {
            slug = slug.Replace("--", "-", StringComparison.Ordinal);
        }

        return string.IsNullOrEmpty(slug) ? $"custom-{Guid.NewGuid():N}" : $"custom-{slug}";
    }
}
```

---

## SECTION 5 — API Format Adapters

```csharp src/PortalAIHost/Services/BackendAdapters.cs
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace PortalAIHost.Services.Backends;

/// <summary>
/// Translates between Portal AI Host's normalised OpenAI-shaped types and an external backend's wire format.
/// </summary>
public interface IBackendAdapter
{
    /// <summary>
    /// Checks whether the backend is reachable and optionally retrieves its version string.
    /// </summary>
    Task<(bool Healthy, string? Version)> HealthCheckAsync(
        HttpClient httpClient,
        string baseUrl,
        BackendDefinition definition,
        CancellationToken ct = default);

    /// <summary>
    /// Lists models exposed by the backend, normalised to <see cref="ExternalModel"/>.
    /// </summary>
    Task<IReadOnlyList<ExternalModel>> ListModelsAsync(
        HttpClient httpClient,
        string baseUrl,
        BackendDefinition definition,
        CancellationToken ct = default);

    /// <summary>
    /// Executes a non-streaming chat completion request.
    /// </summary>
    Task<ChatResponse> ChatAsync(
        HttpClient httpClient,
        string baseUrl,
        BackendDefinition definition,
        ChatRequest request,
        CancellationToken ct = default);

    /// <summary>
    /// Executes a streaming chat completion request and yields normalised <see cref="StreamChunk"/> items.
    /// </summary>
    IAsyncEnumerable<StreamChunk> ChatStreamAsync(
        HttpClient httpClient,
        string baseUrl,
        BackendDefinition definition,
        ChatRequest request,
        CancellationToken ct = default);

    /// <summary>
    /// Executes an embeddings request.
    /// </summary>
    Task<EmbeddingResponse> EmbedAsync(
        HttpClient httpClient,
        string baseUrl,
        BackendDefinition definition,
        EmbeddingRequest request,
        CancellationToken ct = default);
}

/// <summary>
/// Selects the appropriate <see cref="IBackendAdapter"/> for a given <see cref="BackendDefinition"/>.
/// </summary>
public sealed class AdapterFactory
{
    private readonly OpenAiAdapter _openAi = new();
    private readonly OllamaNativeAdapter _ollamaNative = new();
    private readonly KoboldAdapter _kobold = new();

    /// <summary>
    /// Returns the best adapter for <paramref name="definition"/> based on its declared <c>api_formats</c>.
    /// </summary>
    public IBackendAdapter Create(BackendDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        if (definition.ApiFormats.Count == 0)
        {
            return _openAi;
        }

        // Prefer OpenAI-compatible passthrough when declared first or exclusively
        var primary = definition.ApiFormats[0];
        if (primary.Equals("kobold", StringComparison.OrdinalIgnoreCase))
        {
            return _kobold;
        }

        if (primary.Equals("native", StringComparison.OrdinalIgnoreCase) &&
            definition.Id.Equals("ollama", StringComparison.OrdinalIgnoreCase))
        {
            return _ollamaNative;
        }

        if (definition.ApiFormats.Any(f => f.Equals("openai_compatible", StringComparison.OrdinalIgnoreCase)))
        {
            return _openAi;
        }

        if (definition.ApiFormats.Any(f => f.Equals("native", StringComparison.OrdinalIgnoreCase)))
        {
            return _ollamaNative;
        }

        return _openAi;
    }

    /// <summary>
    /// Returns a specific adapter by format name (<c>openai_compatible</c>, <c>native</c>, or <c>kobold</c>).
    /// </summary>
    public IBackendAdapter CreateByFormat(string format) => format.ToLowerInvariant() switch
    {
        "native" or "ollama" => _ollamaNative,
        "kobold" => _kobold,
        _ => _openAi
    };
}

/// <summary>
/// Passthrough adapter for OpenAI-compatible local backends (LM Studio, Jan, GPT4All, Msty, LocalAI, llama.cpp, vLLM, etc.).
/// </summary>
public sealed class OpenAiAdapter : IBackendAdapter
{
    /// <inheritdoc />
    public async Task<(bool Healthy, string? Version)> HealthCheckAsync(
        HttpClient httpClient,
        string baseUrl,
        BackendDefinition definition,
        CancellationToken ct = default)
    {
        var healthPath = definition.Endpoints.Health?.Path ?? "/v1/models";
        using var req = CreateRequest(HttpMethod.Get, $"{baseUrl}{healthPath}", definition);
        using var resp = await httpClient.SendAsync(req, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            return (false, null);
        }

        string? version = null;
        if (definition.Endpoints.Version is { Path: { Length: > 0 } versionPath })
        {
            try
            {
                using var vReq = CreateRequest(HttpMethod.Get, $"{baseUrl}{versionPath}", definition);
                using var vResp = await httpClient.SendAsync(vReq, ct).ConfigureAwait(false);
                if (vResp.IsSuccessStatusCode)
                {
                    var vJson = await vResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    using var doc = JsonDocument.Parse(vJson);
                    if (doc.RootElement.TryGetProperty("version", out var vProp))
                    {
                        version = vProp.GetString();
                    }
                }
            }
            catch
            {
                // Version is optional
            }
        }

        return (true, version);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ExternalModel>> ListModelsAsync(
        HttpClient httpClient,
        string baseUrl,
        BackendDefinition definition,
        CancellationToken ct = default)
    {
        var path = definition.Endpoints.Models?.OpenAiCompat
            ?? definition.Endpoints.Models?.Path
            ?? "/v1/models";

        using var req = CreateRequest(HttpMethod.Get, $"{baseUrl}{path}", definition);
        using var resp = await httpClient.SendAsync(req, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);

        var models = new List<ExternalModel>();
        if (!doc.RootElement.TryGetProperty("data", out var dataProp) || dataProp.ValueKind != JsonValueKind.Array)
        {
            return models;
        }

        foreach (var item in dataProp.EnumerateArray())
        {
            var id = item.TryGetProperty("id", out var idProp) ? idProp.GetString() : null;
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            var displayName = NormalizeDisplayName(id);
            var (paramSize, quant, vision, embed) = ModelNameParser.Parse(id);

            int? ctxLen = null;
            if (item.TryGetProperty("max_model_len", out var maxLenProp) && maxLenProp.TryGetInt32(out var maxLen))
            {
                ctxLen = maxLen;
            }
            else if (item.TryGetProperty("meta", out var metaProp) &&
                     metaProp.TryGetProperty("n_ctx_train", out var ctxProp) &&
                     ctxProp.TryGetInt32(out var nCtx))
            {
                ctxLen = nCtx;
            }

            models.Add(new ExternalModel(
                Id: id,
                Name: displayName,
                BackendId: definition.Id,
                BackendName: definition.Name,
                ParameterSize: paramSize,
                Quantization: quant,
                SupportsVision: vision,
                SupportsEmbeddings: embed,
                ContextLength: ctxLen));
        }

        return models;
    }

    /// <inheritdoc />
    public async Task<ChatResponse> ChatAsync(
        HttpClient httpClient,
        string baseUrl,
        BackendDefinition definition,
        ChatRequest request,
        CancellationToken ct = default)
    {
        var path = definition.Endpoints.Chat?.OpenAiCompat
            ?? definition.Endpoints.Chat?.Path
            ?? "/v1/chat/completions";

        var payload = request with { Stream = false };
        var json = JsonSerializer.Serialize(payload, ExternalBackendJsonContext.Default.ChatRequest);

        using var req = CreateRequest(HttpMethod.Post, $"{baseUrl}{path}", definition);
        req.Content = new StringContent(json, Encoding.UTF8, "application/json");

        using var resp = await httpClient.SendAsync(req, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var result = await JsonSerializer.DeserializeAsync(
            stream,
            ExternalBackendJsonContext.Default.ChatResponse,
            ct).ConfigureAwait(false);

        return result ?? throw new JsonException("Empty chat completion response from backend.");
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<StreamChunk> ChatStreamAsync(
        HttpClient httpClient,
        string baseUrl,
        BackendDefinition definition,
        ChatRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var path = definition.Endpoints.Chat?.OpenAiCompat
            ?? definition.Endpoints.Chat?.Path
            ?? "/v1/chat/completions";

        var payload = request with { Stream = true };
        var json = JsonSerializer.Serialize(payload, ExternalBackendJsonContext.Default.ChatRequest);

        using var req = CreateRequest(HttpMethod.Post, $"{baseUrl}{path}", definition);
        req.Content = new StringContent(json, Encoding.UTF8, "application/json");
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        using var resp = await httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await foreach (var chunk in ParseOpenAiSseStreamAsync(stream, ct).ConfigureAwait(false))
        {
            yield return chunk;
        }
    }

    /// <inheritdoc />
    public async Task<EmbeddingResponse> EmbedAsync(
        HttpClient httpClient,
        string baseUrl,
        BackendDefinition definition,
        EmbeddingRequest request,
        CancellationToken ct = default)
    {
        var path = definition.Endpoints.Embeddings?.OpenAiCompat
            ?? definition.Endpoints.Embeddings?.Path
            ?? "/v1/embeddings";

        var json = JsonSerializer.Serialize(request, ExternalBackendJsonContext.Default.EmbeddingRequest);
        using var req = CreateRequest(HttpMethod.Post, $"{baseUrl}{path}", definition);
        req.Content = new StringContent(json, Encoding.UTF8, "application/json");

        using var resp = await httpClient.SendAsync(req, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var result = await JsonSerializer.DeserializeAsync(
            stream,
            ExternalBackendJsonContext.Default.EmbeddingResponse,
            ct).ConfigureAwait(false);

        return result ?? throw new JsonException("Empty embeddings response from backend.");
    }

    /// <summary>
    /// Parses an OpenAI Server-Sent Events stream into normalised <see cref="StreamChunk"/> instances.
    /// </summary>
    public static async IAsyncEnumerable<StreamChunk> ParseOpenAiSseStreamAsync(
        Stream stream,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);

        while (!ct.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
            if (line is null)
            {
                break;
            }

            if (line.Length == 0 || line.StartsWith(':'))
            {
                continue;
            }

            if (!line.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var data = line["data:".Length..].Trim();
            if (data.Length == 0)
            {
                continue;
            }

            if (data.Equals("[DONE]", StringComparison.Ordinal))
            {
                yield break;
            }

            StreamChunk? chunk;
            try
            {
                chunk = JsonSerializer.Deserialize(data, ExternalBackendJsonContext.Default.StreamChunk);
            }
            catch (JsonException)
            {
                continue;
            }

            if (chunk is not null)
            {
                yield return chunk;
            }
        }
    }

    internal static HttpRequestMessage CreateRequest(HttpMethod method, string url, BackendDefinition definition)
    {
        var req = new HttpRequestMessage(method, url);
        if (!string.IsNullOrEmpty(definition.Auth.DefaultKey))
        {
            var header = definition.Auth.Header ?? "Authorization";
            var value = definition.Auth.Type?.Equals("bearer", StringComparison.OrdinalIgnoreCase) == true
                ? $"Bearer {definition.Auth.DefaultKey}"
                : definition.Auth.DefaultKey;
            req.Headers.TryAddWithoutValidation(header, value);
        }

        return req;
    }

    internal static string NormalizeDisplayName(string rawId)
    {
        var lastSlash = rawId.LastIndexOf('/');
        var name = lastSlash >= 0 && lastSlash < rawId.Length - 1
            ? rawId[(lastSlash + 1)..]
            : rawId;

        if (name.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^5];
        }

        return name;
    }
}

/// <summary>
/// Adapter for Ollama's native REST API (<c>/api/tags</c>, <c>/api/chat</c>, <c>/api/embed</c>, <c>/api/version</c>).
/// </summary>
public sealed class OllamaNativeAdapter : IBackendAdapter
{
    /// <inheritdoc />
    public async Task<(bool Healthy, string? Version)> HealthCheckAsync(
        HttpClient httpClient,
        string baseUrl,
        BackendDefinition definition,
        CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/");
        using var resp = await httpClient.SendAsync(req, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            return (false, null);
        }

        string? version = null;
        try
        {
            using var vReq = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/version");
            using var vResp = await httpClient.SendAsync(vReq, ct).ConfigureAwait(false);
            if (vResp.IsSuccessStatusCode)
            {
                var body = await vResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("version", out var vProp))
                {
                    version = vProp.GetString();
                }
            }
        }
        catch
        {
            // Optional version endpoint
        }

        return (true, version);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ExternalModel>> ListModelsAsync(
        HttpClient httpClient,
        string baseUrl,
        BackendDefinition definition,
        CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/api/tags");
        using var resp = await httpClient.SendAsync(req, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);

        var models = new List<ExternalModel>();
        if (!doc.RootElement.TryGetProperty("models", out var modelsProp) || modelsProp.ValueKind != JsonValueKind.Array)
        {
            return models;
        }

        foreach (var item in modelsProp.EnumerateArray())
        {
            var rawName = item.TryGetProperty("name", out var nProp) ? nProp.GetString() : null;
            if (string.IsNullOrWhiteSpace(rawName))
            {
                continue;
            }

            var (parsedSize, parsedQuant, vision, embed) = ModelNameParser.Parse(rawName);
            string? paramSize = parsedSize;
            string? quant = parsedQuant;

            if (item.TryGetProperty("details", out var details) && details.ValueKind == JsonValueKind.Object)
            {
                if (details.TryGetProperty("parameter_size", out var psProp) && !string.IsNullOrWhiteSpace(psProp.GetString()))
                {
                    paramSize = psProp.GetString();
                }

                if (details.TryGetProperty("quantization_level", out var qProp) && !string.IsNullOrWhiteSpace(qProp.GetString()))
                {
                    quant = qProp.GetString();
                }
            }

            var displayName = rawName.EndsWith(":latest", StringComparison.OrdinalIgnoreCase)
                ? rawName[..^":latest".Length]
                : rawName;

            models.Add(new ExternalModel(
                Id: rawName,
                Name: displayName,
                BackendId: definition.Id,
                BackendName: definition.Name,
                ParameterSize: paramSize,
                Quantization: quant,
                SupportsVision: vision,
                SupportsEmbeddings: embed));
        }

        return models;
    }

    /// <inheritdoc />
    public async Task<ChatResponse> ChatAsync(
        HttpClient httpClient,
        string baseUrl,
        BackendDefinition definition,
        ChatRequest request,
        CancellationToken ct = default)
    {
        var payloadJson = BuildOllamaChatPayload(request, stream: false);
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/chat")
        {
            Content = new StringContent(payloadJson, Encoding.UTF8, "application/json")
        };

        using var resp = await httpClient.SendAsync(req, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
        var root = doc.RootElement;

        var model = root.TryGetProperty("model", out var mProp) ? mProp.GetString() ?? request.Model : request.Model;
        var role = "assistant";
        var content = string.Empty;

        if (root.TryGetProperty("message", out var msgProp))
        {
            if (msgProp.TryGetProperty("role", out var rProp))
            {
                role = rProp.GetString() ?? "assistant";
            }

            if (msgProp.TryGetProperty("content", out var cProp))
            {
                content = cProp.GetString() ?? string.Empty;
            }
        }

        int promptTokens = root.TryGetProperty("prompt_eval_count", out var pt) && pt.TryGetInt32(out var pVal) ? pVal : 0;
        int completionTokens = root.TryGetProperty("eval_count", out var ctProp) && ctProp.TryGetInt32(out var cVal) ? cVal : 0;
        var finishReason = root.TryGetProperty("done_reason", out var dr) ? dr.GetString() ?? "stop" : "stop";

        return new ChatResponse(
            Id: $"ollama-{Guid.NewGuid():N}",
            Object: "chat.completion",
            Created: DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            Model: model,
            Choices: [new ChatChoice(0, new ChatMessage(role, content), finishReason)],
            Usage: new ChatUsage(promptTokens, completionTokens, promptTokens + completionTokens));
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<StreamChunk> ChatStreamAsync(
        HttpClient httpClient,
        string baseUrl,
        BackendDefinition definition,
        ChatRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var payloadJson = BuildOllamaChatPayload(request, stream: true);
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/chat")
        {
            Content = new StringContent(payloadJson, Encoding.UTF8, "application/json")
        };

        using var resp = await httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        var id = $"ollama-{Guid.NewGuid():N}";
        var created = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        while (!ct.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
            if (line is null)
            {
                break;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            var model = root.TryGetProperty("model", out var mProp) ? mProp.GetString() ?? request.Model : request.Model;
            bool done = root.TryGetProperty("done", out var dProp) && dProp.GetBoolean();

            string? content = null;
            string? role = null;
            if (root.TryGetProperty("message", out var msgProp))
            {
                if (msgProp.TryGetProperty("content", out var cProp))
                {
                    content = cProp.GetString();
                }

                if (msgProp.TryGetProperty("role", out var rProp))
                {
                    role = rProp.GetString();
                }
            }

            var finishReason = done
                ? (root.TryGetProperty("done_reason", out var dr) ? dr.GetString() ?? "stop" : "stop")
                : null;

            yield return new StreamChunk(
                Id: id,
                Object: "chat.completion.chunk",
                Created: created,
                Model: model,
                Choices: [new StreamChoice(0, new StreamDelta(role, content), finishReason)]);

            if (done)
            {
                yield break;
            }
        }
    }

    /// <inheritdoc />
    public async Task<EmbeddingResponse> EmbedAsync(
        HttpClient httpClient,
        string baseUrl,
        BackendDefinition definition,
        EmbeddingRequest request,
        CancellationToken ct = default)
    {
        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms))
        {
            writer.WriteStartObject();
            writer.WriteString("model", request.Model);
            writer.WritePropertyName("input");
            writer.WriteStartArray();
            foreach (var text in request.Input)
            {
                writer.WriteStringValue(text);
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/embed")
        {
            Content = new ByteArrayContent(ms.ToArray())
        };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

        using var resp = await httpClient.SendAsync(req, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
        var root = doc.RootElement;

        var data = new List<EmbeddingData>();
        if (root.TryGetProperty("embeddings", out var embArray) && embArray.ValueKind == JsonValueKind.Array)
        {
            int idx = 0;
            foreach (var vec in embArray.EnumerateArray())
            {
                var floats = vec.EnumerateArray().Select(e => e.GetSingle()).ToArray();
                data.Add(new EmbeddingData("embedding", idx++, floats));
            }
        }

        return new EmbeddingResponse(
            Object: "list",
            Data: data,
            Model: request.Model);
    }

    private static string BuildOllamaChatPayload(ChatRequest request, bool stream)
    {
        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms))
        {
            writer.WriteStartObject();
            writer.WriteString("model", request.Model);
            writer.WriteBoolean("stream", stream);

            writer.WritePropertyName("messages");
            writer.WriteStartArray();
            foreach (var msg in request.Messages)
            {
                writer.WriteStartObject();
                writer.WriteString("role", msg.Role);
                writer.WriteString("content", msg.Content);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();

            if (request.Temperature is not null || request.MaxTokens is not null || request.TopP is not null)
            {
                writer.WritePropertyName("options");
                writer.WriteStartObject();
                if (request.Temperature is { } temp)
                {
                    writer.WriteNumber("temperature", temp);
                }

                if (request.MaxTokens is { } maxTokens)
                {
                    writer.WriteNumber("num_predict", maxTokens);
                }

                if (request.TopP is { } topP)
                {
                    writer.WriteNumber("top_p", topP);
                }

                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(ms.ToArray());
    }
}

/// <summary>
/// Adapter for Kobold.cpp's native KoboldAI API (<c>/api/v1/model</c>, <c>/api/v1/generate</c>, <c>/api/extra/generate/stream</c>).
/// </summary>
public sealed class KoboldAdapter : IBackendAdapter
{
    /// <inheritdoc />
    public async Task<(bool Healthy, string? Version)> HealthCheckAsync(
        HttpClient httpClient,
        string baseUrl,
        BackendDefinition definition,
        CancellationToken ct = default)
    {
        using var req = OpenAiAdapter.CreateRequest(HttpMethod.Get, $"{baseUrl}/api/v1/model", definition);
        using var resp = await httpClient.SendAsync(req, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
        {
            return (false, null);
        }

        string? version = null;
        try
        {
            using var vReq = OpenAiAdapter.CreateRequest(HttpMethod.Get, $"{baseUrl}/api/extra/version", definition);
            using var vResp = await httpClient.SendAsync(vReq, ct).ConfigureAwait(false);
            if (vResp.IsSuccessStatusCode)
            {
                var body = await vResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("version", out var vProp))
                {
                    version = vProp.GetString();
                }
            }
        }
        catch
        {
            // Optional version
        }

        return (true, version);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ExternalModel>> ListModelsAsync(
        HttpClient httpClient,
        string baseUrl,
        BackendDefinition definition,
        CancellationToken ct = default)
    {
        using var req = OpenAiAdapter.CreateRequest(HttpMethod.Get, $"{baseUrl}/api/v1/model", definition);
        using var resp = await httpClient.SendAsync(req, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);

        if (!doc.RootElement.TryGetProperty("result", out var resProp))
        {
            return [];
        }

        var rawId = resProp.GetString();
        if (string.IsNullOrWhiteSpace(rawId) || rawId.Equals("ReadOnly", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        var displayName = OpenAiAdapter.NormalizeDisplayName(rawId);
        var (paramSize, quant, vision, embed) = ModelNameParser.Parse(rawId);

        return
        [
            new ExternalModel(
                Id: rawId,
                Name: displayName,
                BackendId: definition.Id,
                BackendName: definition.Name,
                ParameterSize: paramSize,
                Quantization: quant,
                SupportsVision: vision,
                SupportsEmbeddings: embed)
        ];
    }

    /// <inheritdoc />
    public async Task<ChatResponse> ChatAsync(
        HttpClient httpClient,
        string baseUrl,
        BackendDefinition definition,
        ChatRequest request,
        CancellationToken ct = default)
    {
        var payload = BuildKoboldPayload(request);
        using var req = OpenAiAdapter.CreateRequest(HttpMethod.Post, $"{baseUrl}/api/v1/generate", definition);
        req.Content = new StringContent(payload, Encoding.UTF8, "application/json");

        using var resp = await httpClient.SendAsync(req, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);

        var text = string.Empty;
        if (doc.RootElement.TryGetProperty("results", out var results) &&
            results.ValueKind == JsonValueKind.Array &&
            results.GetArrayLength() > 0 &&
            results[0].TryGetProperty("text", out var textProp))
        {
            text = textProp.GetString() ?? string.Empty;
        }

        return new ChatResponse(
            Id: $"kobold-{Guid.NewGuid():N}",
            Object: "chat.completion",
            Created: DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            Model: request.Model,
            Choices: [new ChatChoice(0, new ChatMessage("assistant", text.Trim()), "stop")]);
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<StreamChunk> ChatStreamAsync(
        HttpClient httpClient,
        string baseUrl,
        BackendDefinition definition,
        ChatRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var payload = BuildKoboldPayload(request);
        using var req = OpenAiAdapter.CreateRequest(HttpMethod.Post, $"{baseUrl}/api/extra/generate/stream", definition);
        req.Content = new StringContent(payload, Encoding.UTF8, "application/json");
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        using var resp = await httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        await using var stream = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        var id = $"kobold-{Guid.NewGuid():N}";
        var created = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        while (!ct.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
            if (line is null)
            {
                break;
            }

            if (!line.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var data = line["data:".Length..].Trim();
            if (string.IsNullOrEmpty(data))
            {
                continue;
            }

            using var doc = JsonDocument.Parse(data);
            var root = doc.RootElement;
            var token = root.TryGetProperty("token", out var tokProp) ? tokProp.GetString() : null;
            var finishReason = root.TryGetProperty("finish_reason", out var frProp) && frProp.ValueKind == JsonValueKind.String
                ? frProp.GetString()
                : null;

            yield return new StreamChunk(
                Id: id,
                Object: "chat.completion.chunk",
                Created: created,
                Model: request.Model,
                Choices: [new StreamChoice(0, new StreamDelta("assistant", token), finishReason)]);
        }
    }

    /// <inheritdoc />
    public Task<EmbeddingResponse> EmbedAsync(
        HttpClient httpClient,
        string baseUrl,
        BackendDefinition definition,
        EmbeddingRequest request,
        CancellationToken ct = default)
    {
        // Kobold.cpp exposes OpenAI-compatible /v1/embeddings when --embeddingsmodel is enabled
        var openAi = new OpenAiAdapter();
        return openAi.EmbedAsync(httpClient, baseUrl, definition, request, ct);
    }

    private static string BuildKoboldPayload(ChatRequest request)
    {
        var promptBuilder = new StringBuilder();
        foreach (var msg in request.Messages)
        {
            promptBuilder.Append(msg.Role switch
            {
                "system" => $"System: {msg.Content}\n",
                "user" => $"User: {msg.Content}\n",
                "assistant" => $"Assistant: {msg.Content}\n",
                _ => $"{msg.Role}: {msg.Content}\n"
            });
        }

        promptBuilder.Append("Assistant:");

        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms))
        {
            writer.WriteStartObject();
            writer.WriteString("prompt", promptBuilder.ToString());
            writer.WriteNumber("max_length", request.MaxTokens ?? 512);
            if (request.Temperature is { } temp)
            {
                writer.WriteNumber("temperature", temp);
            }

            if (request.TopP is { } topP)
            {
                writer.WriteNumber("top_p", topP);
            }

            writer.WritePropertyName("stop_sequence");
            writer.WriteStartArray();
            writer.WriteStringValue("\nUser:");
            if (request.Stop is not null)
            {
                foreach (var s in request.Stop)
                {
                    writer.WriteStringValue(s);
                }
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(ms.ToArray());
    }
}
```

---

## SECTION 6 — Process Detection

```csharp src/PortalAIHost/Services/BackendDetector.cs
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace PortalAIHost.Services.Backends;

/// <summary>
/// Abstraction for detecting installed and running external backend processes on Windows.
/// </summary>
public interface IBackendDetector
{
    /// <summary>
    /// Checks whether a backend is installed via install paths, registry keys, or environment variables.
    /// </summary>
    Task<(BackendStatus Status, string? InstallPath)> DetectInstalledAsync(
        BackendDefinition definition,
        CancellationToken ct = default);

    /// <summary>
    /// Checks whether a backend process is currently running, returning its PID and any command-line port.
    /// </summary>
    Task<(bool IsRunning, int? Pid, int? Port)> DetectRunningAsync(
        BackendDefinition definition,
        CancellationToken ct = default);

    /// <summary>
    /// Determines the port a backend is listening on using command-line args, environment variables, or default ports.
    /// </summary>
    Task<int> FindPortAsync(
        BackendDefinition definition,
        int? pid,
        CancellationToken ct = default);
}

/// <summary>
/// Represents a lightweight snapshot of a running OS process for testable process inspection.
/// </summary>
public sealed record ProcessSnapshot(int Pid, string ProcessName, string? CommandLine = null);

/// <summary>
/// Windows process, install-path, registry, and environment detector for local AI backends.
/// Never starts or terminates any process.
/// </summary>
public sealed partial class BackendDetector : IBackendDetector
{
    private readonly Func<IReadOnlyList<ProcessSnapshot>> _processProvider;
    private readonly Func<string, bool> _directoryExists;
    private readonly Func<string, string?> _getEnvVar;

    [GeneratedRegex(@"(?i)(?:--port|-p)\s*[=\s]\s*(\d{2,5})")]
    private static partial Regex CliPortRegex();

    [GeneratedRegex(@":(\d{2,5})(?:/|$)")]
    private static partial Regex HostPortRegex();

    /// <summary>
    /// Initialises a new <see cref="BackendDetector"/> using live Windows OS providers or custom test delegates.
    /// </summary>
    public BackendDetector(
        Func<IReadOnlyList<ProcessSnapshot>>? processProvider = null,
        Func<string, bool>? directoryExists = null,
        Func<string, string?>? getEnvVar = null)
    {
        _processProvider = processProvider ?? GetLiveProcesses;
        _directoryExists = directoryExists ?? Directory.Exists;
        _getEnvVar = getEnvVar ?? Environment.GetEnvironmentVariable;
    }

    /// <inheritdoc />
    public Task<(BackendStatus Status, string? InstallPath)> DetectInstalledAsync(
        BackendDefinition definition,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ct.ThrowIfCancellationRequested();

        // 1. Check install paths
        foreach (var rawPath in definition.Detection.InstallPaths)
        {
            var expanded = Environment.ExpandEnvironmentVariables(rawPath);
            if (_directoryExists(expanded) || File.Exists(expanded))
            {
                return Task.FromResult<(BackendStatus, string?)>((BackendStatus.Installed, expanded));
            }
        }

        // 2. Check registry keys (Windows only)
        if (OperatingSystem.IsWindows())
        {
            foreach (var regKey in definition.Detection.RegistryKeys)
            {
                var installLocation = TryReadRegistryInstallLocation(regKey);
                if (installLocation is not null)
                {
                    return Task.FromResult<(BackendStatus, string?)>((BackendStatus.Installed, installLocation));
                }
            }
        }

        // 3. Check environment variables
        foreach (var envVar in definition.Detection.EnvVars)
        {
            var val = _getEnvVar(envVar);
            if (!string.IsNullOrWhiteSpace(val))
            {
                return Task.FromResult<(BackendStatus, string?)>((BackendStatus.Installed, null));
            }
        }

        return Task.FromResult<(BackendStatus, string?)>((BackendStatus.NotInstalled, null));
    }

    /// <inheritdoc />
    public Task<(bool IsRunning, int? Pid, int? Port)> DetectRunningAsync(
        BackendDefinition definition,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ct.ThrowIfCancellationRequested();

        if (definition.Detection.ProcessNames.Count == 0)
        {
            return Task.FromResult<(bool, int?, int?)>((false, null, null));
        }

        var expectedNames = definition.Detection.ProcessNames
            .Select(StripExeExtension)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var processes = _processProvider();
        foreach (var proc in processes)
        {
            ct.ThrowIfCancellationRequested();

            var normalizedName = StripExeExtension(proc.ProcessName);
            if (!expectedNames.Contains(normalizedName))
            {
                continue;
            }

            var cmdLine = proc.CommandLine;
            if (cmdLine is null && OperatingSystem.IsWindows())
            {
                cmdLine = TryGetCommandLineWmi(proc.Pid);
            }

            // For python.exe (e.g., text-generation-webui), verify command line mentions server.py
            if (normalizedName.Equals("python", StringComparison.OrdinalIgnoreCase) &&
                definition.Id.Equals("oobabooga", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrEmpty(cmdLine) ||
                    !cmdLine.Contains("server.py", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
            }

            var port = ParsePortFromCommandLine(cmdLine);
            return Task.FromResult<(bool, int?, int?)>((true, proc.Pid, port));
        }

        return Task.FromResult<(bool, int?, int?)>((false, null, null));
    }

    /// <inheritdoc />
    public Task<int> FindPortAsync(
        BackendDefinition definition,
        int? pid,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ct.ThrowIfCancellationRequested();

        // 1. Inspect command line of running PID if available
        if (pid is { } processId)
        {
            var snap = _processProvider().FirstOrDefault(p => p.Pid == processId);
            var cmdLine = snap?.CommandLine ?? (OperatingSystem.IsWindows() ? TryGetCommandLineWmi(processId) : null);
            var cliPort = ParsePortFromCommandLine(cmdLine);
            if (cliPort is > 0 and <= 65535)
            {
                return Task.FromResult(cliPort.Value);
            }
        }

        // 2. Inspect relevant environment variables (e.g. OLLAMA_HOST, LLAMA_ARG_PORT, LOCALAI_ADDRESS)
        foreach (var envVar in definition.Detection.EnvVars)
        {
            var value = _getEnvVar(envVar);
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            if (int.TryParse(value.Trim(), out var directPort) && directPort is > 0 and <= 65535)
            {
                return Task.FromResult(directPort);
            }

            var match = HostPortRegex().Match(value);
            if (match.Success && int.TryParse(match.Groups[1].Value, out var hostPort) && hostPort is > 0 and <= 65535)
            {
                return Task.FromResult(hostPort);
            }
        }

        // 3. Fall back to the first default port
        var fallback = definition.DefaultPorts.Count > 0 ? definition.DefaultPorts[0] : 8080;
        return Task.FromResult(fallback);
    }

    /// <summary>
    /// Extracts a <c>--port</c> or <c>-p</c> argument from a process command line if present.
    /// </summary>
    public static int? ParsePortFromCommandLine(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
        {
            return null;
        }

        var match = CliPortRegex().Match(commandLine);
        if (match.Success && int.TryParse(match.Groups[1].Value, out var port) && port is > 0 and <= 65535)
        {
            return port;
        }

        return null;
    }

    private static IReadOnlyList<ProcessSnapshot> GetLiveProcesses()
    {
        var list = new List<ProcessSnapshot>();
        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                list.Add(new ProcessSnapshot(proc.Id, proc.ProcessName));
            }
            catch
            {
                // Process may have exited or be inaccessible
            }
            finally
            {
                proc.Dispose();
            }
        }

        return list;
    }

    [SupportedOSPlatform("windows")]
    private static string? TryGetCommandLineWmi(int pid)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                $"SELECT CommandLine FROM Win32_Process WHERE ProcessId = {pid}");
            using var results = searcher.Get();
            foreach (ManagementBaseObject obj in results)
            {
                using (obj)
                {
                    return obj["CommandLine"]?.ToString();
                }
            }
        }
        catch
        {
            // WMI access denied or process exited
        }

        return null;
    }

    [SupportedOSPlatform("windows")]
    private static string? TryReadRegistryInstallLocation(string fullKeyPath)
    {
        try
        {
            var splitIdx = fullKeyPath.IndexOf('\\');
            if (splitIdx <= 0)
            {
                return null;
            }

            var hiveName = fullKeyPath[..splitIdx].ToUpperInvariant();
            var subKeyPath = fullKeyPath[(splitIdx + 1)..];

            var root = hiveName switch
            {
                "HKCU" or "HKEY_CURRENT_USER" => Registry.CurrentUser,
                "HKLM" or "HKEY_LOCAL_MACHINE" => Registry.LocalMachine,
                _ => null
            };

            if (root is null)
            {
                return null;
            }

            using var key = root.OpenSubKey(subKeyPath);
            if (key is null)
            {
                return null;
            }

            return key.GetValue("InstallLocation")?.ToString()
                ?? key.GetValue("DisplayIcon")?.ToString()
                ?? string.Empty;
        }
        catch
        {
            return null;
        }
    }

    private static string StripExeExtension(string processName)
    {
        return processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? processName[..^4]
            : processName;
    }
}
```

---

## SECTION 7 — Settings UI: "Works with" page

```xml src/PortalAIHost/Views/Settings/WorksWithPage.xaml
<Page
    x:Class="PortalAIHost.Views.Settings.WorksWithPage"
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
    xmlns:d="http://schemas.microsoft.com/expression/blend/2008"
    xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
    xmlns:vm="using:PortalAIHost.Views.Settings"
    mc:Ignorable="d"
    NavigationCacheMode="Required">

    <Page.Resources>
        <DataTemplate x:Key="ModelRowTemplate" x:DataType="vm:ExternalModelItemViewModel">
            <Grid Padding="8,6" ColumnSpacing="12">
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="*" />
                    <ColumnDefinition Width="Auto" />
                    <ColumnDefinition Width="Auto" />
                </Grid.ColumnDefinitions>
                <StackPanel Grid.Column="0" Spacing="2">
                    <TextBlock Text="{x:Bind Name}" Style="{StaticResource BodyStrongTextBlockStyle}" />
                    <TextBlock Text="{x:Bind MetadataSummary}" Style="{StaticResource CaptionTextBlockStyle}" Foreground="{ThemeResource TextFillColorSecondaryBrush}" />
                </StackPanel>
                <StackPanel Grid.Column="1" Orientation="Horizontal" Spacing="6" VerticalAlignment="Center">
                    <FontIcon
                        Glyph="&#xE722;"
                        FontSize="14"
                        ToolTipService.ToolTip="Vision / Multimodal"
                        Visibility="{x:Bind VisionVisibility}" />
                    <FontIcon
                        Glyph="&#xE9D9;"
                        FontSize="14"
                        ToolTipService.ToolTip="Embeddings"
                        Visibility="{x:Bind EmbeddingsVisibility}" />
                </StackPanel>
                <TextBlock
                    Grid.Column="2"
                    Text="{x:Bind ParameterSize}"
                    VerticalAlignment="Center"
                    Style="{StaticResource CaptionTextBlockStyle}"
                    Foreground="{ThemeResource TextFillColorSecondaryBrush}" />
            </Grid>
        </DataTemplate>
    </Page.Resources>

    <ScrollViewer Padding="36,24,36,36">
        <StackPanel Spacing="24" MaxWidth="920" HorizontalAlignment="Left">

            <!-- Page Header -->
            <Grid>
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="*" />
                    <ColumnDefinition Width="Auto" />
                </Grid.ColumnDefinitions>

                <StackPanel Grid.Column="0" Spacing="4">
                    <TextBlock Text="Works with" Style="{StaticResource TitleTextBlockStyle}" />
                    <TextBlock
                        Text="Use models from other AI apps on this PC"
                        Style="{StaticResource BodyTextBlockStyle}"
                        Foreground="{ThemeResource TextFillColorSecondaryBrush}" />
                </StackPanel>

                <StackPanel Grid.Column="1" Orientation="Horizontal" Spacing="10" VerticalAlignment="Center">
                    <ProgressRing
                        Width="20"
                        Height="20"
                        IsActive="{x:Bind ViewModel.IsScanning, Mode=OneWay}"
                        Visibility="{x:Bind ViewModel.ScanningVisibility, Mode=OneWay}" />
                    <Button
                        x:Name="RefreshButton"
                        Click="RefreshButton_Click"
                        IsEnabled="{x:Bind ViewModel.CanRefresh, Mode=OneWay}">
                        <StackPanel Orientation="Horizontal" Spacing="8">
                            <FontIcon Glyph="&#xE72C;" FontSize="14" />
                            <TextBlock Text="Refresh" />
                        </StackPanel>
                    </Button>
                </StackPanel>
            </Grid>

            <!-- Connected Section -->
            <StackPanel Spacing="8">
                <TextBlock Text="Connected" Style="{StaticResource BodyStrongTextBlockStyle}" />
                <TextBlock
                    Text="No running AI apps detected yet. Start Ollama, LM Studio, or Jan and click Refresh."
                    Style="{StaticResource CaptionTextBlockStyle}"
                    Foreground="{ThemeResource TextFillColorSecondaryBrush}"
                    Visibility="{x:Bind ViewModel.NoConnectedVisibility, Mode=OneWay}" />

                <ItemsRepeater ItemsSource="{x:Bind ViewModel.ConnectedBackends}">
                    <ItemsRepeater.Layout>
                        <StackLayout Spacing="8" />
                    </ItemsRepeater.Layout>
                    <ItemsRepeater.ItemTemplate>
                        <DataTemplate x:DataType="vm:BackendCardViewModel">
                            <Expander
                                HorizontalAlignment="Stretch"
                                HorizontalContentAlignment="Stretch"
                                IsExpanded="{x:Bind IsExpanded, Mode=TwoWay}">
                                <Expander.Header>
                                    <Grid Padding="0,8" ColumnSpacing="12">
                                        <Grid.ColumnDefinitions>
                                            <ColumnDefinition Width="Auto" />
                                            <ColumnDefinition Width="*" />
                                            <ColumnDefinition Width="Auto" />
                                            <ColumnDefinition Width="Auto" />
                                        </Grid.ColumnDefinitions>

                                        <Ellipse
                                            Grid.Column="0"
                                            Width="10"
                                            Height="10"
                                            VerticalAlignment="Center"
                                            Fill="{x:Bind StatusBrush, Mode=OneWay}" />

                                        <StackPanel Grid.Column="1" Spacing="2">
                                            <TextBlock Text="{x:Bind Name}" Style="{StaticResource BodyStrongTextBlockStyle}" />
                                            <TextBlock
                                                Text="{x:Bind Subtitle, Mode=OneWay}"
                                                Style="{StaticResource CaptionTextBlockStyle}"
                                                Foreground="{ThemeResource TextFillColorSecondaryBrush}" />
                                        </StackPanel>

                                        <TextBlock
                                            Grid.Column="2"
                                            Text="{x:Bind ResponseTimeText, Mode=OneWay}"
                                            VerticalAlignment="Center"
                                            Style="{StaticResource CaptionTextBlockStyle}"
                                            Foreground="{ThemeResource TextFillColorSecondaryBrush}" />

                                        <Button
                                            Grid.Column="3"
                                            Content="Disconnect"
                                            Tag="{x:Bind Id}"
                                            Click="DisconnectButton_Click"
                                            VerticalAlignment="Center" />
                                    </Grid>
                                </Expander.Header>

                                <Expander.Content>
                                    <StackPanel Spacing="6">
                                        <TextBlock
                                            Text="Models"
                                            Style="{StaticResource CaptionTextBlockStyle}"
                                            Foreground="{ThemeResource TextFillColorSecondaryBrush}" />
                                        <ItemsRepeater
                                            ItemsSource="{x:Bind Models}"
                                            ItemTemplate="{StaticResource ModelRowTemplate}" />
                                    </StackPanel>
                                </Expander.Content>
                            </Expander>
                        </DataTemplate>
                    </ItemsRepeater.ItemTemplate>
                </ItemsRepeater>
            </StackPanel>

            <!-- Available (Installed, Not Running) Section -->
            <StackPanel Spacing="8" Visibility="{x:Bind ViewModel.HasAvailableVisibility, Mode=OneWay}">
                <TextBlock Text="Available" Style="{StaticResource BodyStrongTextBlockStyle}" />
                <ItemsRepeater ItemsSource="{x:Bind ViewModel.AvailableBackends}">
                    <ItemsRepeater.Layout>
                        <StackLayout Spacing="8" />
                    </ItemsRepeater.Layout>
                    <ItemsRepeater.ItemTemplate>
                        <DataTemplate x:DataType="vm:BackendCardViewModel">
                            <Border
                                Background="{ThemeResource CardBackgroundFillColorDefaultBrush}"
                                BorderBrush="{ThemeResource CardStrokeColorDefaultBrush}"
                                BorderThickness="1"
                                CornerRadius="4"
                                Padding="16,12">
                                <Grid ColumnSpacing="12">
                                    <Grid.ColumnDefinitions>
                                        <ColumnDefinition Width="Auto" />
                                        <ColumnDefinition Width="*" />
                                    </Grid.ColumnDefinitions>
                                    <Ellipse
                                        Grid.Column="0"
                                        Width="10"
                                        Height="10"
                                        VerticalAlignment="Center"
                                        Fill="{x:Bind StatusBrush, Mode=OneWay}" />
                                    <StackPanel Grid.Column="1" Spacing="2">
                                        <TextBlock Text="{x:Bind Name}" Style="{StaticResource BodyStrongTextBlockStyle}" />
                                        <TextBlock
                                            Text="{x:Bind HintText, Mode=OneWay}"
                                            Style="{StaticResource CaptionTextBlockStyle}"
                                            Foreground="{ThemeResource TextFillColorSecondaryBrush}" />
                                        <TextBlock
                                            Text="{x:Bind InstallPath}"
                                            Style="{StaticResource CaptionTextBlockStyle}"
                                            Foreground="{ThemeResource TextFillColorTertiaryBrush}"
                                            TextTrimming="CharacterEllipsis" />
                                    </StackPanel>
                                </Grid>
                            </Border>
                        </DataTemplate>
                    </ItemsRepeater.ItemTemplate>
                </ItemsRepeater>
            </StackPanel>

            <!-- Not Installed Section (Collapsed by Default) -->
            <Expander Header="Not installed" HorizontalAlignment="Stretch" HorizontalContentAlignment="Stretch" IsExpanded="False">
                <ItemsRepeater ItemsSource="{x:Bind ViewModel.NotInstalledBackends}">
                    <ItemsRepeater.Layout>
                        <StackLayout Spacing="8" />
                    </ItemsRepeater.Layout>
                    <ItemsRepeater.ItemTemplate>
                        <DataTemplate x:DataType="vm:BackendCardViewModel">
                            <Grid Padding="4,6">
                                <Grid.ColumnDefinitions>
                                    <ColumnDefinition Width="*" />
                                    <ColumnDefinition Width="Auto" />
                                </Grid.ColumnDefinitions>
                                <TextBlock Grid.Column="0" Text="{x:Bind Name}" VerticalAlignment="Center" />
                                <HyperlinkButton
                                    Grid.Column="1"
                                    Content="Learn more"
                                    NavigateUri="{x:Bind WebsiteUri}" />
                            </Grid>
                        </DataTemplate>
                    </ItemsRepeater.ItemTemplate>
                </ItemsRepeater>
            </Expander>

            <!-- Custom Backends Section -->
            <StackPanel Spacing="8">
                <Grid>
                    <Grid.ColumnDefinitions>
                        <ColumnDefinition Width="*" />
                        <ColumnDefinition Width="Auto" />
                    </Grid.ColumnDefinitions>
                    <TextBlock Grid.Column="0" Text="Custom backends" Style="{StaticResource BodyStrongTextBlockStyle}" VerticalAlignment="Center" />
                    <Button Grid.Column="1" x:Name="AddCustomButton" Content="Add backend" Click="AddCustomButton_Click" />
                </Grid>

                <ItemsRepeater ItemsSource="{x:Bind ViewModel.CustomBackends}">
                    <ItemsRepeater.Layout>
                        <StackLayout Spacing="8" />
                    </ItemsRepeater.Layout>
                    <ItemsRepeater.ItemTemplate>
                        <DataTemplate x:DataType="vm:BackendCardViewModel">
                            <Border
                                Background="{ThemeResource CardBackgroundFillColorDefaultBrush}"
                                BorderBrush="{ThemeResource CardStrokeColorDefaultBrush}"
                                BorderThickness="1"
                                CornerRadius="4"
                                Padding="16,12">
                                <Grid ColumnSpacing="12">
                                    <Grid.ColumnDefinitions>
                                        <ColumnDefinition Width="Auto" />
                                        <ColumnDefinition Width="*" />
                                        <ColumnDefinition Width="Auto" />
                                    </Grid.ColumnDefinitions>
                                    <Ellipse
                                        Grid.Column="0"
                                        Width="10"
                                        Height="10"
                                        VerticalAlignment="Center"
                                        Fill="{x:Bind StatusBrush, Mode=OneWay}" />
                                    <StackPanel Grid.Column="1" Spacing="2">
                                        <TextBlock Text="{x:Bind Name}" Style="{StaticResource BodyStrongTextBlockStyle}" />
                                        <TextBlock
                                            Text="{x:Bind BaseUrl}"
                                            Style="{StaticResource CaptionTextBlockStyle}"
                                            Foreground="{ThemeResource TextFillColorSecondaryBrush}" />
                                    </StackPanel>
                                    <Button
                                        Grid.Column="2"
                                        Content="Remove"
                                        Tag="{x:Bind Id}"
                                        Click="RemoveCustomButton_Click" />
                                </Grid>
                            </Border>
                        </DataTemplate>
                    </ItemsRepeater.ItemTemplate>
                </ItemsRepeater>
            </StackPanel>

            <!-- Settings Toggles & InfoBar -->
            <StackPanel Spacing="12">
                <Border
                    Background="{ThemeResource CardBackgroundFillColorDefaultBrush}"
                    BorderBrush="{ThemeResource CardStrokeColorDefaultBrush}"
                    BorderThickness="1"
                    CornerRadius="4"
                    Padding="16,12">
                    <ToggleSwitch
                        Header="Check for new backends automatically"
                        IsOn="{x:Bind ViewModel.AutoCheckEnabled, Mode=TwoWay}"
                        Toggled="AutoCheckToggle_Toggled" />
                </Border>

                <Border
                    Background="{ThemeResource CardBackgroundFillColorDefaultBrush}"
                    BorderBrush="{ThemeResource CardStrokeColorDefaultBrush}"
                    BorderThickness="1"
                    CornerRadius="4"
                    Padding="16,12">
                    <ToggleSwitch
                        Header="Show external models in Portal apps"
                        IsOn="{x:Bind ViewModel.ShowExternalModels, Mode=TwoWay}" />
                </Border>

                <InfoBar
                    IsOpen="True"
                    IsClosable="False"
                    Severity="Informational"
                    Message="Portal AI Host is not affiliated with these apps. Compatibility is tested but not guaranteed." />
            </StackPanel>

        </StackPanel>
    </ScrollViewer>
</Page>
```

```csharp src/PortalAIHost/Views/Settings/WorksWithPage.xaml.cs
using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using PortalAIHost.Services.Backends;

namespace PortalAIHost.Views.Settings;

/// <summary>
/// WinUI 3 Settings page for managing external local AI backends ("Works with").
/// </summary>
public sealed partial class WorksWithPage : Page
{
    /// <summary>
    /// ViewModel bound to this page.
    /// </summary>
    public WorksWithViewModel ViewModel { get; }

    /// <summary>
    /// Initialises a new instance of <see cref="WorksWithPage"/>.
    /// </summary>
    public WorksWithPage(ExternalBackendService backendService)
    {
        ArgumentNullException.ThrowIfNull(backendService);
        ViewModel = new WorksWithViewModel(backendService, DispatcherQueue);
        InitializeComponent();
    }

    /// <inheritdoc />
    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        await ViewModel.InitializeAsync();
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.RefreshAsync();
    }

    private void DisconnectButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string backendId })
        {
            ViewModel.DisconnectBackend(backendId);
        }
    }

    private async void RemoveCustomButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string backendId })
        {
            await ViewModel.RemoveCustomBackendAsync(backendId);
        }
    }

    private async void AddCustomButton_Click(object sender, RoutedEventArgs e)
    {
        var nameBox = new TextBox
        {
            Header = "Backend name",
            PlaceholderText = "e.g. My Local Server"
        };

        var urlBox = new TextBox
        {
            Header = "Base URL (localhost only)",
            PlaceholderText = "http://localhost:8080"
        };

        var statusText = new TextBlock
        {
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Text = string.Empty
        };

        var detectButton = new Button { Content = "Auto-detect" };
        detectButton.Click += async (_, _) =>
        {
            detectButton.IsEnabled = false;
            statusText.Text = "Probing endpoint...";
            var detected = await ViewModel.ProbeCustomUrlAsync(urlBox.Text);
            statusText.Text = detected
                ? "Endpoint responded and looks compatible."
                : "Could not reach endpoint. Check URL and ensure server is running.";
            detectButton.IsEnabled = true;
        };

        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(nameBox);
        panel.Children.Add(urlBox);
        panel.Children.Add(detectButton);
        panel.Children.Add(statusText);

        var dialog = new ContentDialog
        {
            Title = "Add custom backend",
            Content = panel,
            PrimaryButtonText = "Add",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };

        var result = await dialog.ShowAsync();
        if (result == ContentDialogResult.Primary &&
            !string.IsNullOrWhiteSpace(nameBox.Text) &&
            !string.IsNullOrWhiteSpace(urlBox.Text))
        {
            await ViewModel.AddCustomBackendAsync(nameBox.Text.Trim(), urlBox.Text.Trim());
        }
    }

    private void AutoCheckToggle_Toggled(object sender, RoutedEventArgs e)
    {
        ViewModel.ApplyWatcherSetting();
    }
}
```

```csharp src/PortalAIHost/Views/Settings/WorksWithViewModel.cs
using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using PortalAIHost.Services.Backends;
using Windows.UI;

namespace PortalAIHost.Views.Settings;

/// <summary>
/// Lightweight <see cref="ICommand"/> implementation without external MVVM frameworks.
/// </summary>
public sealed class RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null) : ICommand
{
    /// <inheritdoc />
    public event EventHandler? CanExecuteChanged;

    /// <inheritdoc />
    public bool CanExecute(object? parameter) => canExecute?.Invoke(parameter) ?? true;

    /// <inheritdoc />
    public void Execute(object? parameter) => execute(parameter);

    /// <summary>
    /// Notifies listeners that command executability has changed.
    /// </summary>
    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>
/// Display model for a single external model row inside an expanded backend card.
/// </summary>
public sealed class ExternalModelItemViewModel(ExternalModel model)
{
    public string Id => model.Id;
    public string Name => model.Name;
    public string ParameterSize => model.ParameterSize ?? string.Empty;
    public Visibility VisionVisibility => model.SupportsVision ? Visibility.Visible : Visibility.Collapsed;
    public Visibility EmbeddingsVisibility => model.SupportsEmbeddings ? Visibility.Visible : Visibility.Collapsed;

    public string MetadataSummary
    {
        get
        {
            var parts = new System.Collections.Generic.List<string>();
            if (!string.IsNullOrWhiteSpace(model.Quantization))
            {
                parts.Add(model.Quantization);
            }

            if (model.ContextLength is > 0)
            {
                parts.Add($"{model.ContextLength:N0} ctx");
            }

            return parts.Count > 0 ? string.Join(" • ", parts) : model.Id;
        }
    }
}

/// <summary>
/// Display model for a backend card in the "Works with" settings page.
/// </summary>
public sealed class BackendCardViewModel : INotifyPropertyChanged
{
    private BackendStatus _status;
    private int _modelCount;
    private long _responseTimeMs;
    private bool _isExpanded;

    public BackendCardViewModel(DiscoveredBackend backend)
    {
        Id = backend.Id;
        Name = backend.Name;
        BaseUrl = backend.BaseUrl;
        IsCustom = backend.IsCustom;
        Tier = backend.Tier;
        InstallPath = backend.InstallPath ?? string.Empty;
        WebsiteUri = Uri.TryCreate(backend.Website, UriKind.Absolute, out var uri) ? uri : null;
        Models = new ObservableCollection<ExternalModelItemViewModel>();
        UpdateFrom(backend);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Id { get; }
    public string Name { get; }
    public string BaseUrl { get; }
    public bool IsCustom { get; }
    public int Tier { get; }
    public string InstallPath { get; }
    public Uri? WebsiteUri { get; }

    public ObservableCollection<ExternalModelItemViewModel> Models { get; }

    public BackendStatus Status
    {
        get => _status;
        private set
        {
            if (_status != value)
            {
                _status = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(StatusColor));
                OnPropertyChanged(nameof(StatusBrush));
                OnPropertyChanged(nameof(Subtitle));
                OnPropertyChanged(nameof(HintText));
            }
        }
    }

    public Color StatusColor => Status switch
    {
        BackendStatus.Connected => Color.FromArgb(255, 16, 185, 129), // Green
        BackendStatus.Running => Color.FromArgb(255, 245, 158, 11),   // Amber
        BackendStatus.Error => Color.FromArgb(255, 239, 68, 68),      // Red
        _ => Color.FromArgb(255, 156, 163, 175)                       // Neutral grey
    };

    public SolidColorBrush StatusBrush => new(StatusColor);

    public int ModelCount
    {
        get => _modelCount;
        private set
        {
            if (_modelCount != value)
            {
                _modelCount = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(Subtitle));
            }
        }
    }

    public long ResponseTimeMs
    {
        get => _responseTimeMs;
        private set
        {
            if (_responseTimeMs != value)
            {
                _responseTimeMs = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ResponseTimeText));
            }
        }
    }

    public string ResponseTimeText => ResponseTimeMs > 0 ? $"{ResponseTimeMs} ms" : string.Empty;

    public string Subtitle => Status == BackendStatus.Connected
        ? $"{ModelCount} {(ModelCount == 1 ? "model" : "models")} available"
        : Status.ToString();

    public string HintText => $"Start {Name} to connect";

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded != value)
            {
                _isExpanded = value;
                OnPropertyChanged();
            }
        }
    }

    public void UpdateFrom(DiscoveredBackend backend)
    {
        Status = backend.Status;
        ModelCount = backend.Models.Count;
        ResponseTimeMs = backend.ResponseTimeMs;

        Models.Clear();
        foreach (var m in backend.Models)
        {
            Models.Add(new ExternalModelItemViewModel(m));
        }
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

/// <summary>
/// ViewModel for <see cref="WorksWithPage"/>.
/// </summary>
public sealed class WorksWithViewModel : INotifyPropertyChanged
{
    private readonly ExternalBackendService _service;
    private readonly DispatcherQueue _dispatcher;
    private bool _isScanning;
    private bool _autoCheckEnabled = true;
    private bool _showExternalModels = true;
    private bool _initialized;

    public WorksWithViewModel(ExternalBackendService service, DispatcherQueue dispatcher)
    {
        _service = service;
        _dispatcher = dispatcher;

        RefreshCommand = new RelayCommand(async _ => await RefreshAsync(), _ => CanRefresh);
        AddCustomCommand = new RelayCommand(async p =>
        {
            if (p is ValueTuple<string, string> args)
            {
                await AddCustomBackendAsync(args.Item1, args.Item2);
            }
        });
        RemoveCustomCommand = new RelayCommand(async p =>
        {
            if (p is string id)
            {
                await RemoveCustomBackendAsync(id);
            }
        });
        DisconnectCommand = new RelayCommand(p =>
        {
            if (p is string id)
            {
                DisconnectBackend(id);
            }
        });

        _service.BackendsChanged += OnServiceBackendsChanged;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<BackendCardViewModel> ConnectedBackends { get; } = [];
    public ObservableCollection<BackendCardViewModel> AvailableBackends { get; } = [];
    public ObservableCollection<BackendCardViewModel> NotInstalledBackends { get; } = [];
    public ObservableCollection<BackendCardViewModel> CustomBackends { get; } = [];

    public ICommand RefreshCommand { get; }
    public ICommand AddCustomCommand { get; }
    public ICommand RemoveCustomCommand { get; }
    public ICommand DisconnectCommand { get; }

    public bool IsScanning
    {
        get => _isScanning;
        private set
        {
            if (_isScanning != value)
            {
                _isScanning = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CanRefresh));
                OnPropertyChanged(nameof(ScanningVisibility));
                ((RelayCommand)RefreshCommand).RaiseCanExecuteChanged();
            }
        }
    }

    public bool CanRefresh => !IsScanning;
    public Visibility ScanningVisibility => IsScanning ? Visibility.Visible : Visibility.Collapsed;
    public Visibility NoConnectedVisibility => ConnectedBackends.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    public Visibility HasAvailableVisibility => AvailableBackends.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    public bool AutoCheckEnabled
    {
        get => _autoCheckEnabled;
        set
        {
            if (_autoCheckEnabled != value)
            {
                _autoCheckEnabled = value;
                OnPropertyChanged();
            }
        }
    }

    public bool ShowExternalModels
    {
        get => _showExternalModels;
        set
        {
            if (_showExternalModels != value)
            {
                _showExternalModels = value;
                OnPropertyChanged();
            }
        }
    }

    public async Task InitializeAsync()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        await _service.LoadRegistryAsync();
        await RefreshAsync();
        ApplyWatcherSetting();
    }

    public async Task RefreshAsync()
    {
        if (IsScanning)
        {
            return;
        }

        IsScanning = true;
        try
        {
            await _service.ScanAllAsync();
            RebuildCollections();
        }
        finally
        {
            IsScanning = false;
        }
    }

    public async Task AddCustomBackendAsync(string name, string baseUrl)
    {
        await _service.AddCustomBackendAsync(name, baseUrl);
        RebuildCollections();
    }

    public async Task RemoveCustomBackendAsync(string backendId)
    {
        await _service.RemoveCustomBackendAsync(backendId);
        RebuildCollections();
    }

    public void DisconnectBackend(string backendId)
    {
        _service.DisconnectBackend(backendId);
        RebuildCollections();
    }

    public void ApplyWatcherSetting()
    {
        if (AutoCheckEnabled)
        {
            _ = _service.WatchAsync();
        }
        else
        {
            _service.StopWatching();
        }
    }

    public async Task<bool> ProbeCustomUrlAsync(string baseUrl)
    {
        if (string.IsNullOrWhiteSpace(baseUrl) || !Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            using var resp = await client.GetAsync($"{uri.ToString().TrimEnd('/')}/v1/models");
            if (resp.IsSuccessStatusCode)
            {
                return true;
            }

            using var ollamaResp = await client.GetAsync($"{uri.ToString().TrimEnd('/')}/api/tags");
            return ollamaResp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    private void OnServiceBackendsChanged(object? sender, BackendEvent e)
    {
        _dispatcher.TryEnqueue(RebuildCollections);
    }

    private void RebuildCollections()
    {
        var all = _service.CurrentBackends;

        ConnectedBackends.Clear();
        AvailableBackends.Clear();
        NotInstalledBackends.Clear();
        CustomBackends.Clear();

        foreach (var b in all.OrderBy(x => x.Tier).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
        {
            var card = new BackendCardViewModel(b);
            if (b.IsCustom)
            {
                CustomBackends.Add(card);
                if (b.Status == BackendStatus.Connected)
                {
                    ConnectedBackends.Add(card);
                }

                continue;
            }

            switch (b.Status)
            {
                case BackendStatus.Connected:
                    ConnectedBackends.Add(card);
                    break;
                case BackendStatus.Installed:
                case BackendStatus.Running:
                    AvailableBackends.Add(card);
                    break;
                case BackendStatus.NotInstalled when b.Tier <= 2:
                    NotInstalledBackends.Add(card);
                    break;
            }
        }

        OnPropertyChanged(nameof(NoConnectedVisibility));
        OnPropertyChanged(nameof(HasAvailableVisibility));
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
```

---

## SECTION 8 — Unit Tests

```csharp src/PortalAIHost.Tests/Backends/ExternalBackendServiceTests.cs
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PortalAIHost.Services.Backends;

namespace PortalAIHost.Tests.Backends;

[TestClass]
public sealed class ExternalBackendServiceTests
{
    private string _tempDir = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"PortalAIHostTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    // 1-3: Registry Loading Tests
    [TestMethod]
    public async Task LoadRegistryAsync_ValidJson_LoadsDefinitions()
    {
        var regPath = Path.Combine(_tempDir, "backends.json");
        await File.WriteAllTextAsync(regPath, SampleRegistryJson);

        using var service = CreateService(regPath);
        await service.LoadRegistryAsync();

        Assert.AreEqual(2, service.RegisteredDefinitions.Count);
        Assert.IsTrue(service.RegisteredDefinitions.Any(d => d.Id == "ollama"));
        Assert.IsTrue(service.RegisteredDefinitions.Any(d => d.Id == "lmstudio"));
    }

    [TestMethod]
    public async Task LoadRegistryAsync_CorruptJson_ReturnsEmptyWithoutThrowing()
    {
        var regPath = Path.Combine(_tempDir, "backends.json");
        await File.WriteAllTextAsync(regPath, "{ not valid json [");

        using var service = CreateService(regPath);
        await service.LoadRegistryAsync();

        Assert.AreEqual(0, service.RegisteredDefinitions.Count);
    }

    [TestMethod]
    public async Task LoadRegistryAsync_MissingFile_ReturnsEmptyWithoutThrowing()
    {
        var regPath = Path.Combine(_tempDir, "does-not-exist.json");

        using var service = CreateService(regPath);
        await service.LoadRegistryAsync();

        Assert.AreEqual(0, service.RegisteredDefinitions.Count);
    }

    // 4-7: Adapter Selection Tests
    [TestMethod]
    public void AdapterFactory_OpenAiCompatible_ReturnsOpenAiAdapter()
    {
        var factory = new AdapterFactory();
        var def = MakeDefinition("lmstudio", ["openai_compatible"]);
        Assert.IsInstanceOfType<OpenAiAdapter>(factory.Create(def));
    }

    [TestMethod]
    public void AdapterFactory_OllamaNativePrimary_ReturnsOllamaNativeAdapter()
    {
        var factory = new AdapterFactory();
        var def = MakeDefinition("ollama", ["native", "openai_compatible"]);
        Assert.IsInstanceOfType<OllamaNativeAdapter>(factory.Create(def));
    }

    [TestMethod]
    public void AdapterFactory_KoboldPrimary_ReturnsKoboldAdapter()
    {
        var factory = new AdapterFactory();
        var def = MakeDefinition("koboldcpp", ["kobold", "openai_compatible"]);
        Assert.IsInstanceOfType<KoboldAdapter>(factory.Create(def));
    }

    [TestMethod]
    public void AdapterFactory_EmptyApiFormats_DefaultsToOpenAiAdapter()
    {
        var factory = new AdapterFactory();
        var def = MakeDefinition("custom", []);
        Assert.IsInstanceOfType<OpenAiAdapter>(factory.Create(def));
    }

    // 8-11: Model Name Parsing Tests
    [TestMethod]
    public void ModelNameParser_ExtractsSizeAndQuantization_FromOllamaTag()
    {
        var (size, quant, vision, embed) = ModelNameParser.Parse("llama3.2:3b-q4_0");
        Assert.AreEqual("3B", size);
        Assert.AreEqual("Q4_0", quant);
        Assert.IsFalse(vision);
        Assert.IsFalse(embed);
    }

    [TestMethod]
    public void ModelNameParser_ExtractsDecimalSizeAndKQuant_FromGgufFilename()
    {
        var (size, quant, _, _) = ModelNameParser.Parse("Meta-Llama-3.1-8.5B-Instruct-Q4_K_M.gguf");
        Assert.AreEqual("8.5B", size);
        Assert.AreEqual("Q4_K_M", quant);
    }

    [TestMethod]
    public void ModelNameParser_DetectsVisionModel()
    {
        var (_, _, vision, embed) = ModelNameParser.Parse("llava:13b-v1.6-q4_0");
        Assert.IsTrue(vision);
        Assert.IsFalse(embed);
    }

    [TestMethod]
    public void ModelNameParser_DetectsEmbeddingModel()
    {
        var (_, _, vision, embed) = ModelNameParser.Parse("nomic-embed-text:latest");
        Assert.IsFalse(vision);
        Assert.IsTrue(embed);
    }

    [TestMethod]
    public void ModelNameParser_EmptyInput_ReturnsNulls()
    {
        var (size, quant, vision, embed) = ModelNameParser.Parse("");
        Assert.IsNull(size);
        Assert.IsNull(quant);
        Assert.IsFalse(vision);
        Assert.IsFalse(embed);
    }

    // 12-16: Process Detection Tests
    [TestMethod]
    public async Task Detector_DetectRunning_FindsMatchingProcessAndPort()
    {
        var detector = new BackendDetector(
            processProvider: () => [new ProcessSnapshot(4242, "llama-server.exe", "llama-server.exe -m test.gguf --port 9090")],
            directoryExists: _ => false,
            getEnvVar: _ => null);

        var def = MakeDefinition("llamacpp", ["openai_compatible"], processNames: ["llama-server.exe"], ports: [8080]);
        var (isRunning, pid, port) = await detector.DetectRunningAsync(def);

        Assert.IsTrue(isRunning);
        Assert.AreEqual(4242, pid);
        Assert.AreEqual(9090, port);
    }

    [TestMethod]
    public async Task Detector_DetectRunning_NoMatch_ReturnsFalse()
    {
        var detector = new BackendDetector(
            processProvider: () => [new ProcessSnapshot(100, "notepad.exe")],
            directoryExists: _ => false,
            getEnvVar: _ => null);

        var def = MakeDefinition("ollama", ["native"], processNames: ["ollama.exe"]);
        var (isRunning, pid, port) = await detector.DetectRunningAsync(def);

        Assert.IsFalse(isRunning);
        Assert.IsNull(pid);
        Assert.IsNull(port);
    }

    [TestMethod]
    public async Task Detector_FindPort_UsesOllamaHostEnvVar()
    {
        var detector = new BackendDetector(
            processProvider: () => [],
            directoryExists: _ => false,
            getEnvVar: name => name == "OLLAMA_HOST" ? "http://127.0.0.1:11500" : null);

        var def = MakeDefinition("ollama", ["native"], ports: [11434], envVars: ["OLLAMA_HOST"]);
        var port = await detector.FindPortAsync(def, null);

        Assert.AreEqual(11500, port);
    }

    [TestMethod]
    public async Task Detector_FindPort_FallsBackToDefaultPort()
    {
        var detector = new BackendDetector(
            processProvider: () => [],
            directoryExists: _ => false,
            getEnvVar: _ => null);

        var def = MakeDefinition("lmstudio", ["openai_compatible"], ports: [1234]);
        var port = await detector.FindPortAsync(def, null);

        Assert.AreEqual(1234, port);
    }

    [TestMethod]
    public async Task Detector_DetectInstalled_FindsDirectory()
    {
        var detector = new BackendDetector(
            processProvider: () => [],
            directoryExists: p => p.Contains("Ollama", StringComparison.OrdinalIgnoreCase),
            getEnvVar: _ => null);

        var def = MakeDefinition("ollama", ["native"], installPaths: [@"C:\Users\Test\AppData\Local\Programs\Ollama"]);
        var (status, path) = await detector.DetectInstalledAsync(def);

        Assert.AreEqual(BackendStatus.Installed, status);
        Assert.IsNotNull(path);
    }

    [TestMethod]
    public void Detector_ParsePortFromCommandLine_HandlesShortFlag()
    {
        Assert.AreEqual(8123, BackendDetector.ParsePortFromCommandLine("server.exe -p 8123"));
        Assert.AreEqual(8124, BackendDetector.ParsePortFromCommandLine("server.exe --port=8124"));
        Assert.IsNull(BackendDetector.ParsePortFromCommandLine("server.exe --host localhost"));
    }

    // 17-20: Custom Backend Persistence Tests
    [TestMethod]
    public async Task AddCustomBackendAsync_PersistsToCustomJsonAndReloads()
    {
        var regPath = Path.Combine(_tempDir, "backends.json");
        var customPath = Path.Combine(_tempDir, "custom-backends.json");
        var handler = new StubHttpMessageHandler(_ => JsonResponse("""{"object":"list","data":[{"id":"my-model"}]}"""));

        using (var service = CreateService(regPath, customPath, handler))
        {
            var added = await service.AddCustomBackendAsync("My Server", "http://localhost:9999");
            Assert.IsTrue(added.IsCustom);
            Assert.AreEqual(BackendStatus.Connected, added.Status);
            Assert.IsTrue(File.Exists(customPath));
        }

        using (var reloaded = CreateService(regPath, customPath, handler))
        {
            await reloaded.LoadRegistryAsync();
            Assert.AreEqual(1, reloaded.RegisteredDefinitions.Count);
            Assert.AreEqual("My Server", reloaded.RegisteredDefinitions[0].Name);
        }
    }

    [TestMethod]
    public async Task RemoveCustomBackendAsync_RemovesFromDiskAndState()
    {
        var regPath = Path.Combine(_tempDir, "backends.json");
        var customPath = Path.Combine(_tempDir, "custom-backends.json");
        var handler = new StubHttpMessageHandler(_ => JsonResponse("""{"object":"list","data":[]}"""));

        using var service = CreateService(regPath, customPath, handler);
        var added = await service.AddCustomBackendAsync("Temp Backend", "http://127.0.0.1:9998");
        var removed = await service.RemoveCustomBackendAsync(added.Id);

        Assert.IsTrue(removed);
        Assert.IsFalse(service.CurrentBackends.Any(b => b.Id == added.Id));
    }

    [TestMethod]
    public async Task AddCustomBackendAsync_NonLoopbackUrl_ThrowsInvalidOperationException()
    {
        var regPath = Path.Combine(_tempDir, "backends.json");
        using var service = CreateService(regPath);

        await Assert.ThrowsExceptionAsync<InvalidOperationException>(
            () => service.AddCustomBackendAsync("Remote", "http://192.168.1.50:8080"));
    }

    [TestMethod]
    public async Task AddCustomBackendAsync_InvalidUrl_ThrowsArgumentException()
    {
        var regPath = Path.Combine(_tempDir, "backends.json");
        using var service = CreateService(regPath);

        await Assert.ThrowsExceptionAsync<ArgumentException>(
            () => service.AddCustomBackendAsync("Bad", "not-a-url"));
    }

    // 21-25: Scanning, Timeout, Concurrency, Events
    [TestMethod]
    public async Task ScanAllAsync_OfflineBackend_MarksNotInstalledOrInstalledWithoutThrowing()
    {
        var regPath = Path.Combine(_tempDir, "backends.json");
        await File.WriteAllTextAsync(regPath, SampleRegistryJson);

        var handler = new StubHttpMessageHandler(_ => throw new HttpRequestException("Connection refused"));
        using var service = CreateService(regPath, httpHandler: handler);
        await service.LoadRegistryAsync();

        var results = await service.ScanAllAsync();
        Assert.AreEqual(2, results.Count);
        Assert.IsTrue(results.All(r => r.Status != BackendStatus.Connected));
    }

    [TestMethod]
    public async Task ScanSingleAsync_Timeout_HandlesGracefully()
    {
        var regPath = Path.Combine(_tempDir, "backends.json");
        await File.WriteAllTextAsync(regPath, SampleRegistryJson);

        var handler = new StubHttpMessageHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(10), ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var service = CreateService(regPath, httpHandler: handler);
        await service.LoadRegistryAsync();

        var result = await service.ScanSingleAsync("lmstudio");
        Assert.IsNotNull(result);
        Assert.AreNotEqual(BackendStatus.Connected, result.Status);
    }

    [TestMethod]
    public async Task ScanAllAsync_ConcurrentCalls_AreThreadSafe()
    {
        var regPath = Path.Combine(_tempDir, "backends.json");
        await File.WriteAllTextAsync(regPath, SampleRegistryJson);

        var handler = new StubHttpMessageHandler(_ => JsonResponse("""{"object":"list","data":[{"id":"test-model"}]}"""));
        using var service = CreateService(regPath, httpHandler: handler);
        await service.LoadRegistryAsync();

        var tasks = Enumerable.Range(0, 6).Select(_ => service.ScanAllAsync()).ToArray();
        await Task.WhenAll(tasks);

        Assert.AreEqual(2, service.CurrentBackends.Count);
    }

    [TestMethod]
    public async Task ScanAllAsync_RaisesBackendsChanged_OnAdded()
    {
        var regPath = Path.Combine(_tempDir, "backends.json");
        await File.WriteAllTextAsync(regPath, SampleRegistryJson);

        var handler = new StubHttpMessageHandler(_ => JsonResponse("""{"object":"list","data":[{"id":"m1"}]}"""));
        using var service = CreateService(regPath, httpHandler: handler);
        await service.LoadRegistryAsync();

        var events = new List<BackendEvent>();
        service.BackendsChanged += (_, e) => events.Add(e);

        await service.ScanAllAsync();
        Assert.IsTrue(events.Any(e => e.Kind == BackendChangeKind.Added));
    }

    [TestMethod]
    public async Task DisconnectBackend_PreventsChatRouting()
    {
        var regPath = Path.Combine(_tempDir, "backends.json");
        await File.WriteAllTextAsync(regPath, SampleRegistryJson);

        var handler = new StubHttpMessageHandler(_ => JsonResponse("""{"object":"list","data":[{"id":"m1"}]}"""));
        using var service = CreateService(regPath, httpHandler: handler);
        await service.LoadRegistryAsync();
        await service.ScanAllAsync();

        service.DisconnectBackend("lmstudio");

        await Assert.ThrowsExceptionAsync<InvalidOperationException>(
            () => service.ChatAsync("lmstudio", "m1", [new ChatMessage("user", "hi")]));
    }

    // 26-30: Streaming SSE Parsing & Proxy Tests
    [TestMethod]
    public async Task ParseOpenAiSseStream_CompleteChunksAndDoneSignal_YieldsAllChunks()
    {
        const string sse =
            "data: {\"id\":\"1\",\"object\":\"chat.completion.chunk\",\"created\":1,\"model\":\"m\",\"choices\":[{\"index\":0,\"delta\":{\"content\":\"Hello\"}}]}\n\n" +
            "data: {\"id\":\"1\",\"object\":\"chat.completion.chunk\",\"created\":1,\"model\":\"m\",\"choices\":[{\"index\":0,\"delta\":{\"content\":\" world\"}}]}\n\n" +
            "data: [DONE]\n\n";

        using var ms = new MemoryStream(Encoding.UTF8.GetBytes(sse));
        var chunks = new List<StreamChunk>();
        await foreach (var c in OpenAiAdapter.ParseOpenAiSseStreamAsync(ms))
        {
            chunks.Add(c);
        }

        Assert.AreEqual(2, chunks.Count);
        Assert.AreEqual("Hello", chunks[0].Choices[0].Delta.Content);
        Assert.AreEqual(" world", chunks[1].Choices[0].Delta.Content);
    }

    [TestMethod]
    public async Task ParseOpenAiSseStream_IgnoresCommentsAndMalformedLines()
    {
        const string sse =
            ": keep-alive\n" +
            "data: {broken json\n" +
            "data: {\"id\":\"2\",\"object\":\"chat.completion.chunk\",\"created\":1,\"model\":\"m\",\"choices\":[{\"index\":0,\"delta\":{\"content\":\"ok\"}}]}\n" +
            "data: [DONE]\n";

        using var ms = new MemoryStream(Encoding.UTF8.GetBytes(sse));
        var chunks = new List<StreamChunk>();
        await foreach (var c in OpenAiAdapter.ParseOpenAiSseStreamAsync(ms))
        {
            chunks.Add(c);
        }

        Assert.AreEqual(1, chunks.Count);
        Assert.AreEqual("ok", chunks[0].Choices[0].Delta.Content);
    }

    [TestMethod]
    public async Task ChatAsync_ProxiesToOpenAiBackend()
    {
        var regPath = Path.Combine(_tempDir, "backends.json");
        await File.WriteAllTextAsync(regPath, SampleRegistryJson);

        var handler = new StubHttpMessageHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/chat/completions"))
            {
                return JsonResponse("""{"id":"chatcmpl-1","object":"chat.completion","created":1,"model":"m1","choices":[{"index":0,"message":{"role":"assistant","content":"Hi there!"},"finish_reason":"stop"}]}""");
            }

            return JsonResponse("""{"object":"list","data":[{"id":"m1"}]}""");
        });

        using var service = CreateService(regPath, httpHandler: handler);
        await service.LoadRegistryAsync();
        await service.ScanAllAsync();

        var resp = await service.ChatAsync("lmstudio", "m1", [new ChatMessage("user", "Hello")]);
        Assert.AreEqual("Hi there!", resp.Choices[0].Message.Content);
    }

    [TestMethod]
    public async Task EmbedAsync_ProxiesToOpenAiBackend()
    {
        var regPath = Path.Combine(_tempDir, "backends.json");
        await File.WriteAllTextAsync(regPath, SampleRegistryJson);

        var handler = new StubHttpMessageHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/embeddings"))
            {
                return JsonResponse("""{"object":"list","model":"nomic-embed","data":[{"object":"embedding","index":0,"embedding":[0.1,0.2,0.3]}]}""");
            }

            return JsonResponse("""{"object":"list","data":[{"id":"nomic-embed"}]}""");
        });

        using var service = CreateService(regPath, httpHandler: handler);
        await service.LoadRegistryAsync();
        await service.ScanAllAsync();

        var resp = await service.EmbedAsync("lmstudio", "nomic-embed", ["hello"]);
        Assert.AreEqual(1, resp.Data.Count);
        Assert.AreEqual(3, resp.Data[0].Embedding.Length);
    }

    [TestMethod]
    public async Task WatchAsync_AndStopWatching_CleanlyCancels()
    {
        var regPath = Path.Combine(_tempDir, "backends.json");
        await File.WriteAllTextAsync(regPath, SampleRegistryJson);
        var handler = new StubHttpMessageHandler(_ => JsonResponse("""{"object":"list","data":[]}"""));

        using var service = CreateService(regPath, httpHandler: handler);
        await service.LoadRegistryAsync();

        var watchTask = service.WatchAsync();
        await Task.Delay(50);
        service.StopWatching();
        await watchTask;
    }

    private ExternalBackendService CreateService(
        string regPath,
        string? customPath = null,
        HttpMessageHandler? httpHandler = null)
    {
        var client = new HttpClient(httpHandler ?? new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));
        var detector = new BackendDetector(() => [], _ => false, _ => null);
        return new ExternalBackendService(
            registryPath: regPath,
            customBackendsPath: customPath ?? Path.Combine(_tempDir, "custom-backends.json"),
            httpClient: client,
            detector: detector);
    }

    private static HttpResponseMessage JsonResponse(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static BackendDefinition MakeDefinition(
        string id,
        IReadOnlyList<string> apiFormats,
        IReadOnlyList<string>? processNames = null,
        IReadOnlyList<int>? ports = null,
        IReadOnlyList<string>? installPaths = null,
        IReadOnlyList<string>? envVars = null) =>
        new(
            Id: id,
            Name: id,
            Tier: 1,
            Website: "https://example.com",
            DefaultPorts: ports ?? [8080],
            BaseUrlTemplate: "http://localhost:{port}",
            ApiFormats: apiFormats,
            Endpoints: new BackendEndpoints(
                new BackendEndpointDefinition("GET", "/v1/models", "/v1/models"),
                new BackendEndpointDefinition("POST", "/v1/chat/completions", "/v1/chat/completions"),
                null,
                new BackendEndpointDefinition("POST", "/v1/embeddings", "/v1/embeddings"),
                new BackendEndpointDefinition("GET", "/v1/models"),
                null),
            Auth: new BackendAuth(false, null, null, null),
            Detection: new BackendDetection(processNames ?? [], [], installPaths ?? [], [], envVars ?? []),
            Capabilities: new BackendCapabilities(true, true, false, false, true),
            ModelNameFormat: "id",
            ModelNameExamples: [],
            Quirks: [],
            WindowsNative: true,
            Arm64: true,
            RequiresWsl: false,
            AutoStarts: false,
            Licence: "MIT",
            VersionChecked: "1.0");

    private const string SampleRegistryJson = """
    [
      {
        "id": "ollama",
        "name": "Ollama",
        "tier": 1,
        "website": "https://ollama.com",
        "default_ports": [11434],
        "base_url_template": "http://localhost:{port}",
        "api_formats": ["openai_compatible", "native"],
        "endpoints": {
          "models": { "method": "GET", "path": "/api/tags", "openai_compat": "/v1/models" },
          "chat": { "method": "POST", "path": "/api/chat", "openai_compat": "/v1/chat/completions" },
          "completions": null,
          "embeddings": { "method": "POST", "path": "/api/embed", "openai_compat": "/v1/embeddings" },
          "health": { "method": "GET", "path": "/" },
          "version": { "method": "GET", "path": "/api/version" }
        },
        "auth": { "required": false, "type": null, "header": null, "default_key": null },
        "detection": { "process_names": ["ollama.exe"], "service_names": [], "install_paths": [], "registry_keys": [], "env_vars": ["OLLAMA_HOST"] },
        "capabilities": { "streaming": true, "embeddings": true, "vision": true, "function_calling": true, "concurrent_requests": true },
        "model_name_format": "name:tag",
        "model_name_examples": ["llama3.2:3b"],
        "quirks": [],
        "windows_native": true,
        "arm64": true,
        "requires_wsl": false,
        "auto_starts": true,
        "licence": "MIT",
        "version_checked": "0.6+"
      },
      {
        "id": "lmstudio",
        "name": "LM Studio",
        "tier": 1,
        "website": "https://lmstudio.ai",
        "default_ports": [1234],
        "base_url_template": "http://localhost:{port}",
        "api_formats": ["openai_compatible"],
        "endpoints": {
          "models": { "method": "GET", "path": "/v1/models", "openai_compat": "/v1/models" },
          "chat": { "method": "POST", "path": "/v1/chat/completions", "openai_compat": "/v1/chat/completions" },
          "completions": null,
          "embeddings": { "method": "POST", "path": "/v1/embeddings", "openai_compat": "/v1/embeddings" },
          "health": { "method": "GET", "path": "/v1/models" },
          "version": null
        },
        "auth": { "required": false, "type": null, "header": null, "default_key": null },
        "detection": { "process_names": ["LM Studio.exe"], "service_names": [], "install_paths": [], "registry_keys": [], "env_vars": [] },
        "capabilities": { "streaming": true, "embeddings": true, "vision": true, "function_calling": true, "concurrent_requests": true },
        "model_name_format": "publisher/model",
        "model_name_examples": ["lmstudio-community/Meta-Llama-3.1-8B-Instruct-GGUF"],
        "quirks": [],
        "windows_native": true,
        "arm64": true,
        "requires_wsl": false,
        "auto_starts": false,
        "licence": "Proprietary",
        "version_checked": "0.3+"
      }
    ]
    """;
}

internal sealed class StubHttpMessageHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

    public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> syncHandler)
        => _handler = (req, _) => Task.FromResult(syncHandler(req));

    public StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> asyncHandler)
        => _handler = asyncHandler;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => _handler(request, cancellationToken);
}
```

```csharp src/PortalAIHost.Tests/Backends/BackendAdapterTests.cs
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using PortalAIHost.Services.Backends;

namespace PortalAIHost.Tests.Backends;

[TestClass]
public sealed class BackendAdapterTests
{
    [TestMethod]
    public async Task OllamaNativeAdapter_ListModels_ParsesTagsAndDetails()
    {
        const string ollamaTagsPayload = """
        {
          "models": [
            {
              "name": "llama3.2:latest",
              "details": {
                "parameter_size": "3.2B",
                "quantization_level": "Q4_K_M"
              }
            }
          ]
        }
        """;

        using var client = new HttpClient(new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(ollamaTagsPayload, Encoding.UTF8, "application/json")
            }));

        var adapter = new OllamaNativeAdapter();
        var def = CreateDef("ollama", "Ollama");

        var models = await adapter.ListModelsAsync(client, "http://localhost:11434", def);
        Assert.AreEqual(1, models.Count);
        Assert.AreEqual("llama3.2:latest", models[0].Id);
        Assert.AreEqual("llama3.2", models[0].Name);
        Assert.AreEqual("3.2B", models[0].ParameterSize);
        Assert.AreEqual("Q4_K_M", models[0].Quantization);
    }

    [TestMethod]
    public async Task OllamaNativeAdapter_ChatAsync_TranslatesResponseAndUsage()
    {
        const string ollamaChatPayload = """
        {
          "model": "llama3.2:3b",
          "message": { "role": "assistant", "content": "Hello from Ollama!" },
          "done": true,
          "done_reason": "stop",
          "prompt_eval_count": 12,
          "eval_count": 5
        }
        """;

        using var client = new HttpClient(new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(ollamaChatPayload, Encoding.UTF8, "application/json")
            }));

        var adapter = new OllamaNativeAdapter();
        var req = new ChatRequest("llama3.2:3b", [new ChatMessage("user", "Hi")]);
        var resp = await adapter.ChatAsync(client, "http://localhost:11434", CreateDef("ollama", "Ollama"), req);

        Assert.AreEqual("Hello from Ollama!", resp.Choices[0].Message.Content);
        Assert.AreEqual(12, resp.Usage?.PromptTokens);
        Assert.AreEqual(5, resp.Usage?.CompletionTokens);
        Assert.AreEqual(17, resp.Usage?.TotalTokens);
    }

    [TestMethod]
    public async Task OllamaNativeAdapter_ChatStreamAsync_ParsesNdjson()
    {
        const string ndjson =
            "{\"model\":\"llama3.2:3b\",\"message\":{\"role\":\"assistant\",\"content\":\"Hi\"},\"done\":false}\n" +
            "{\"model\":\"llama3.2:3b\",\"message\":{\"role\":\"assistant\",\"content\":\"!\"},\"done\":true,\"done_reason\":\"stop\"}\n";

        using var client = new HttpClient(new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(ndjson, Encoding.UTF8, "application/x-ndjson")
            }));

        var adapter = new OllamaNativeAdapter();
        var req = new ChatRequest("llama3.2:3b", [new ChatMessage("user", "Hi")], Stream: true);
        var chunks = new List<StreamChunk>();

        await foreach (var c in adapter.ChatStreamAsync(client, "http://localhost:11434", CreateDef("ollama", "Ollama"), req))
        {
            chunks.Add(c);
        }

        Assert.AreEqual(2, chunks.Count);
        Assert.AreEqual("Hi", chunks[0].Choices[0].Delta.Content);
        Assert.AreEqual("stop", chunks[1].Choices[0].FinishReason);
    }

    [TestMethod]
    public async Task KoboldAdapter_ListModels_ParsesResultString()
    {
        const string koboldModelPayload = """{ "result": "koboldcpp/Meta-Llama-3.1-8B-Instruct-Q4_K_M" }""";

        using var client = new HttpClient(new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(koboldModelPayload, Encoding.UTF8, "application/json")
            }));

        var adapter = new KoboldAdapter();
        var models = await adapter.ListModelsAsync(client, "http://localhost:5001", CreateDef("koboldcpp", "Kobold.cpp"));

        Assert.AreEqual(1, models.Count);
        Assert.AreEqual("Meta-Llama-3.1-8B-Instruct-Q4_K_M", models[0].Name);
        Assert.AreEqual("8B", models[0].ParameterSize);
        Assert.AreEqual("Q4_K_M", models[0].Quantization);
    }

    [TestMethod]
    public async Task KoboldAdapter_ChatAsync_TranslatesGeneratePayload()
    {
        const string koboldGenPayload = """{ "results": [ { "text": " Greetings, traveller!" } ] }""";

        using var client = new HttpClient(new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(koboldGenPayload, Encoding.UTF8, "application/json")
            }));

        var adapter = new KoboldAdapter();
        var req = new ChatRequest("koboldcpp/model", [new ChatMessage("user", "Hello")]);
        var resp = await adapter.ChatAsync(client, "http://localhost:5001", CreateDef("koboldcpp", "Kobold.cpp"), req);

        Assert.AreEqual("Greetings, traveller!", resp.Choices[0].Message.Content);
    }

    [TestMethod]
    public async Task OpenAiAdapter_ListModels_ExtractsContextLengthFromVllm()
    {
        const string vllmPayload = """
        {
          "object": "list",
          "data": [
            { "id": "meta-llama/Llama-3.1-8B-Instruct", "object": "model", "max_model_len": 8192 }
          ]
        }
        """;

        using var client = new HttpClient(new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(vllmPayload, Encoding.UTF8, "application/json")
            }));

        var adapter = new OpenAiAdapter();
        var models = await adapter.ListModelsAsync(client, "http://localhost:8000", CreateDef("vllm", "vLLM"));

        Assert.AreEqual(1, models.Count);
        Assert.AreEqual("Llama-3.1-8B-Instruct", models[0].Name);
        Assert.AreEqual(8192, models[0].ContextLength);
    }

    private static BackendDefinition CreateDef(string id, string name) =>
        new(
            Id: id,
            Name: name,
            Tier: 1,
            Website: "https://example.com",
            DefaultPorts: [8080],
            BaseUrlTemplate: "http://localhost:{port}",
            ApiFormats: ["openai_compatible"],
            Endpoints: new BackendEndpoints(
                new BackendEndpointDefinition("GET", "/v1/models", "/v1/models"),
                new BackendEndpointDefinition("POST", "/v1/chat/completions", "/v1/chat/completions"),
                null,
                new BackendEndpointDefinition("POST", "/v1/embeddings", "/v1/embeddings"),
                new BackendEndpointDefinition("GET", "/v1/models"),
                null),
            Auth: new BackendAuth(false, null, null, null),
            Detection: new BackendDetection([], [], [], [], []),
            Capabilities: new BackendCapabilities(true, true, true, true, true),
            ModelNameFormat: "id",
            ModelNameExamples: [],
            Quirks: [],
            WindowsNative: true,
            Arm64: true,
            RequiresWsl: false,
            AutoStarts: false,
            Licence: "MIT",
            VersionChecked: "1.0");
}
```

---

## SECTION 9 — Integration Guide

```markdown docs/works-with-integration.md
# "Works with" — External Backend Integration Guide

## 1. Architecture Overview

Portal AI Host discovers and proxies local LLM servers running on the same Windows PC through a four-layer pipeline:

```
Portal App  ──►  Portal AI Host Router
                        │
                        ▼
             ExternalBackendService
              ├── BackendDetector (OS process, install paths, registry, env vars)
              ├── AdapterFactory
              │     ├── OpenAiAdapter       (LM Studio, Jan, GPT4All, Msty, LocalAI, llama.cpp, vLLM, ...)
              │     ├── OllamaNativeAdapter (Ollama /api/tags, /api/chat, /api/embed)
              │     └── KoboldAdapter       (Kobold.cpp /api/v1/model, /api/v1/generate)
              └── Shared HttpClient (SocketsHttpHandler, connection pooling, 3s probe timeout)
                        │
                        ▼
             Loopback HTTP (127.0.0.1 / localhost) ──► External Local AI App
```

- **Registry (`Assets/backends.json`)**: Declarative catalogue of 12 known local LLM backends, their default ports, endpoints, capabilities, and Windows detection hints.
- **Custom Backends (`%LOCALAPPDATA%\PortalAIHost\custom-backends.json`)**: User-added loopback URLs merged at startup.
- **Settings UI (`WorksWithPage`)**: Displays Connected, Available (installed), Not Installed, and Custom backends, plus global toggles for automatic background scanning and exposing external models to Portal apps.

---

## 2. Adding Support for a New Backend

1. **Add an entry to `src/PortalAIHost/Assets/backends.json`**:
   - Choose a unique lowercase `id`, set `tier` (1–3), `default_ports`, `endpoints`, `detection`, and `capabilities`.
   - If the backend speaks OpenAI's `/v1/models` and `/v1/chat/completions` format, set `"api_formats": ["openai_compatible"]`. No C# code changes are required.
2. **Add a custom adapter (only if non-OpenAI)**:
   - Implement `IBackendAdapter` in `Services/BackendAdapters.cs`.
   - Register the format string in `AdapterFactory.Create(...)` and `AdapterFactory.CreateByFormat(...)`.
   - Add unit tests in `Tests/BackendAdapterTests.cs` using real payload samples.

---

## 3. Auto-Detection

During `ScanAllAsync()` (and every 30 seconds when `WatchAsync()` is active):

1. Up to **4 backends** are scanned concurrently, each with a strict **3-second timeout**.
2. `BackendDetector.DetectInstalledAsync` checks expanded `%LOCALAPPDATA%` / `%PROGRAMFILES%` paths, Windows uninstall registry keys, and known environment variables.
3. `BackendDetector.DetectRunningAsync` inspects running processes via `System.Diagnostics.Process` and WMI (`Win32_Process.CommandLine`) to extract custom `--port` / `-p` arguments. It **never** starts or kills processes.
4. `BackendDetector.FindPortAsync` resolves the active port in order: CLI argument → environment variable (e.g., `OLLAMA_HOST`) → default port.
5. The selected `IBackendAdapter` executes `HealthCheckAsync` and, if healthy, `ListModelsAsync`.
6. State deltas raise `BackendsChanged` (`Added`, `Removed`, `StatusChanged`, `ModelsChanged`).

---

## 4. Proxy Normalisation

All external backends are normalised to Portal AI Host's internal OpenAI-shaped records (`ChatRequest`, `ChatResponse`, `StreamChunk`, `EmbeddingRequest`, `EmbeddingResponse`):

- **OpenAI-compatible backends** pass through directly with minimal overhead.
- **Ollama native** translates `/api/tags`, `/api/chat` (including NDJSON streaming), and `/api/embed`.
- **Kobold.cpp native** flattens chat messages into a prompt for `/api/v1/generate` and parses Kobold SSE tokens.
- **Model names** are normalised via `ModelNameParser` to extract parameter size (e.g., `8B`), quantization (`Q4_K_M`), and vision/embedding capabilities.

---

## 5. How Portal Apps Consume External Models

When **"Show external models in Portal apps"** is enabled:

- Connected backends' `ExternalModel` entries are merged into the unified model catalogue served by Portal AI Host.
- Portal apps see external models alongside Host's built-in models, tagged with `backend_id` and `backend_name` (e.g., `llama3.2:3b · Ollama`).
- Disconnecting a backend in Settings immediately removes its models from routing without closing the external app.

---

## 6. Security Model

- **Loopback only**: Custom backends reject any non-loopback host (`localhost`, `127.0.0.1`, `::1` only). Portal AI Host never proxies to remote LAN/WAN hosts via "Works with".
- **No auth forwarding**: Portal app credentials are never forwarded to external backends.
- **Per-app model grants**: External models respect Portal AI Host's existing per-app permission model; apps only access models the user has enabled.

---

## 7. Known Limitations per Backend

- **Ollama**: Cold model loads can take 5–30s before the first token arrives.
- **LM Studio / Jan / GPT4All**: Local API servers are off by default until enabled by the user.
- **GPT4All & Kobold.cpp**: Single-request concurrency by default; concurrent requests queue.
- **LocalAI & vLLM**: Typically run inside WSL2 or Docker Desktop on Windows.
- **AnythingLLM & Open WebUI**: Require an API key even on localhost; AnythingLLM exposes RAG workspaces rather than raw weights.

---

## 8. Troubleshooting

- **Port conflicts (e.g., `8080`)**: LocalAI, llama.cpp server, and Open WebUI can all default to `8080`. Launch secondary servers with `--port` (e.g., `--port 8081`) or add them as a custom backend.
- **Windows Firewall**: Loopback (`127.0.0.1`) traffic does not require inbound firewall rules, but third-party security suites may block localhost IPC.
- **WSL2 networking**: Ensure WSL2 localhost forwarding (`localhostForwarding=true` in `.wslconfig`) is enabled so vLLM or Docker containers on `localhost:8000` / `8080` are reachable from Windows.
```

---

## SECTION 10 — Store listing text

```markdown store-works-with-blurb.md
**Works with your favourite local AI apps**

Portal AI Host now works with Ollama, LM Studio, Jan, and other local AI apps already on your PC.

If you already have models downloaded in Ollama, LM Studio, Jan, GPT4All, Msty, or llama.cpp, you don't need to download them again. Portal AI Host automatically detects running local AI apps on your machine and makes their models available across all your Portal apps—so your existing models just work.

Everything stays 100% local on your PC. Connect or disconnect any app with a single click in Settings, or add your own custom localhost server.
```

---

```
=== GEMINI WORKS WITH COMPLETE ===
Timestamp: 2026-12-06T14:16:30Z
Apps researched: 12
Files output:
  - src/PortalAIHost/Assets/backends.json
  - src/PortalAIHost/Models/ExternalBackend.cs
  - src/PortalAIHost/Services/ExternalBackendService.cs
  - src/PortalAIHost/Services/BackendAdapters.cs
  - src/PortalAIHost/Services/BackendDetector.cs
  - src/PortalAIHost/Views/Settings/WorksWithPage.xaml
  - src/PortalAIHost/Views/Settings/WorksWithPage.xaml.cs
  - src/PortalAIHost/Views/Settings/WorksWithViewModel.cs
  - src/PortalAIHost.Tests/Backends/ExternalBackendServiceTests.cs
  - src/PortalAIHost.Tests/Backends/BackendAdapterTests.cs
  - docs/works-with-integration.md
  - store-works-with-blurb.md
Total lines: ~1900
Status: READY_FOR_REVIEW
```
