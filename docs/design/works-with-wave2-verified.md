# Works with, waves 2 and 3: verified facts

Checked on 2026-12-06 against each project's own documentation or source code (the default branch on that date, or
the latest release where noted). Blogs, mirrors and forum posts were not used as evidence. Anything that could not be
confirmed from an official source is marked **UNVERIFIED** and is not encoded in a profile.

"Fingerprint" is a GET that only that app answers in that way. Every built-in profile probes 127.0.0.1 only, on its own
ports, on demand. When two profiles share a port (8080), the probe tells them apart by fingerprint and shows the
generic "OpenAI-compatible server" result when neither matches.

## Summary

| App | Default port | Fingerprint | Models path | Embeddings | Auth | Verdict |
|---|---|---|---|---|---|---|
| llama.cpp server | 9931 (current); 8080 in older builds and the official Docker examples | `GET /props` has JSON key `build_info` | `/v1/models` | Y (`/v1/embeddings`; embedding models) | none, or bearer with `--api-key` | profile, ports 9931 and 8080 |
| KoboldCpp | 5001 | `GET /api/extra/version` contains `KoboldCpp` (`"result"` field) | `/v1/models` | Y when an embeddings model is loaded | none, or bearer with `--password` | profile, port 5001 |
| GPT4All | 4891 (server is opt-in in settings) | `GET /v1/models` items carry `owned_by: "humanity"` | `/v1/models` | N (not in the server's endpoint list) | none | profile, port 4891 |
| text-generation-webui | 5000 (needs `--api`) | `GET /v1/internal/model/info` has JSON key `lora_names` | `/v1/models` | Y (`/v1/embeddings`) | none, or bearer with `--api-key` | profile, port 5000 |
| LocalAI | 8080 | `GET /.well-known/localai.json` has JSON key `endpoints` | `/v1/models` | Y | none, or bearer with API keys | profile, port 8080 |
| vLLM | 8000 (see Wave 3) | `"owned_by":"vllm"` in `/v1/models` | `/v1/models` | Y | none, or bearer with `--api-key` | profile, port 8000 (Wave 3) |
| Msty | no stable documented default | none | not documented | not documented | not documented | manual add only |
| AnythingLLM | 3001 | not used | `/api/v1/openai/models` lists **workspaces** | n/a | bearer (required) | manual add only, with care |
| Open WebUI | n/a | n/a | n/a | n/a | n/a | skip (a front end, not a model server) |

## Per app

### llama.cpp server (`llama-server`)

- Port: the server README's option table says `--port` "default: 9931" and host default `127.0.0.1`; its examples use
  `localhost:9931`. The official Docker examples still publish `--port 8080`, and builds released before the change
  used 8080, so the profile probes both.
- API: `POST /v1/chat/completions`, `GET /v1/models` (top-level `object` and `data`, items `owned_by: "llamacpp"`),
  `/v1/embeddings`.
- Fingerprint: `GET /props` answers JSON with `default_generation_settings`, `total_slots`, `model_path`,
  `chat_template`, `build_info` and more. KoboldCpp also serves a `/props` for compatibility, with
  `default_generation_settings` and `model_path` but **without** `build_info`, so the key used is `build_info`. The
  same field gives the version.
- Auth: `--api-key` (bearer). `/health` is documented as public; whether `/props` is exempt is **UNVERIFIED**, so a
  401 on `/props` is reported as "needs a key".
- Source: https://github.com/ggml-org/llama.cpp/blob/master/tools/server/README.md

### KoboldCpp

- Port: `defaultport = 5001` in `koboldcpp.py`; the README lists `http://localhost:5001` and the OpenAI API at
  `http://localhost:5001/v1`.
- API: `/v1/models`, `/v1/chat/completions`, `/v1/embeddings` (needs an embeddings model loaded).
- Fingerprint: `GET /api/extra/version` returns `{"result": "KoboldCpp", "version": ..., ...}`. The version comes from
  the same answer.
- Auth: `--password`, checked as a bearer token on secured endpoints. Whether `/api/extra/version` is secured is
  **UNVERIFIED** (the source reports `"protected"` in that answer, which suggests it is public).
- Only the OpenAI layer is used. KoboldCpp's own API is never called beyond the fingerprint and version.
- Sources: https://github.com/LostRuins/koboldcpp (README and `koboldcpp.py`)

### GPT4All

- Port: "The server listens on port 4891 by default"; only on 127.0.0.1; HTTP only; the server must be switched on in
  the app's settings.
- API: `GET /v1/models`, `GET /v1/models/<name>`, `POST /v1/completions`, `POST /v1/chat/completions`. No embeddings
  route is listed.
- Fingerprint: every model item in `/v1/models` has `owned_by: "humanity"` (`gpt4all-chat/src/server.cpp`). With no
  model installed the list is empty and the app is not detected; it can still be added manually.
- Auth: none documented.
- Note: the repository's last push was in May 2025. The profile is kept because it is data only and costs nothing.
- Sources: https://github.com/nomic-ai/gpt4all/blob/main/gpt4all-bindings/python/docs/gpt4all_api_server/home.md and
  `gpt4all-chat/src/server.cpp`

### text-generation-webui

- Port: needs `--api`; "5000 by default", changed with `--api-port`.
- API: `/v1/models` (`object`, `data`), `/v1/chat/completions`, `/v1/embeddings`, plus `/v1/internal/*`.
- Fingerprint: `GET /v1/internal/model/info` returns `model_name` and `lora_names` (`modules/api/typing.py`).
- Auth: `--api-key`, checked as `Authorization: Bearer <key>`; 401 otherwise.
- Version: no version route found; left unknown.
- Sources: https://github.com/oobabooga/text-generation-webui/blob/main/docs/12%20-%20OpenAI%20API.md and
  `modules/api/script.py`

### LocalAI

- Port: bind address default `:8080` (`core/cli/run.go`). On Windows it runs in Docker or WSL; a published port still
  answers on 127.0.0.1.
- API: `/v1/models`, `/v1/chat/completions`, `/v1/embeddings` (`core/http/routes/localai.go`).
- Fingerprint: `GET /.well-known/localai.json` (named after the app) returns `version` and an `endpoints` map. Present
  in release v5.2.0; which older releases have it is **UNVERIFIED** (older ones then show as the generic result).
  `GET /version` gives the version.
- Auth: `LOCALAI_API_KEY` / `API_KEY` turns on bearer auth for all requests; which routes stay public is
  **UNVERIFIED**, so a 401 on the shared port is shown as the generic result needing a key.
- Source: https://github.com/mudler/LocalAI (`core/http/routes/localai.go`, `core/cli/run.go`)

### vLLM

- The GPU install page says vLLM "does not support Windows natively" and suggests WSL.
- `/v1/models`, `/v1/chat/completions`, `/v1/embeddings`, `/version`, `/health` exist. `--api-key` covers `/v1` and a
  few other prefixes only.
- Default port 8000 appears only in a client example: **UNVERIFIED** as a documented default.
- `/version` returns a plain `version` key, which other servers can answer too: not a reliable fingerprint.
- Verdict: superseded by Wave 3 below (profile added).
- Sources: https://docs.vllm.ai/en/latest/getting_started/installation/gpu/ and
  https://docs.vllm.ai/en/latest/serving/online_serving/

### Msty

- Its Local AI service is built on Ollama's API. A default port of 11964 appears only on an unofficial mirror of the
  older 2.x docs; the current docs did not show one: **UNVERIFIED**.
- It would answer like Ollama, so a fingerprint could not tell it from Ollama anyway.
- Verdict: manual add through the generic profile, with the address shown in Msty's own settings.

### AnythingLLM

- `server/endpoints/api/openai/index.js`: `GET /v1/openai/models` lists **workspaces**, and chat "Model must be a
  workspace slug"; answers use the workspace's documents and its own model choice. A key is required. Port 3001
  (`SERVER_PORT || 3001`).
- It cannot honour the Host's model contract (the model id is not a model). No profile. A user can still add it
  manually; the generic profile reads `/v1/models`, which is not where AnythingLLM lists workspaces, so a manual add
  will usually find no models. Supporting it would need its own decision (see section 8.4, question 3, of
  external-backends.md).
- Source: https://github.com/Mintplex-Labs/anything-llm (`server/endpoints/api/openai/index.js`, `server/index.js`)

### Open WebUI

- A chat front end that itself talks to Ollama or OpenAI servers. It is now a manual-add profile (`openwebui`, gateway):
  no fingerprint was verified offline, so there is no port probe; its models are marked `serves_from: gateway` and
  requests with `X-Portal-Local-Only` are refused, because it may forward requests to online services.
- TabbyAPI (exllamav2, not TabbyML) shares port 5000 with text-generation-webui. No reliable fingerprint could be
  verified offline, so there is no profile; it can still be added as an OpenAI-compatible server.

## Port clash handling (8080)

- llama.cpp (older builds, Docker) and LocalAI both default to 8080.
- Both profiles probe 8080 with their own fingerprint; only the matching one is shown.
- If neither matches but something answers, the probe asks `/v1/models`; an OpenAI-style list there is shown as
  "OpenAI-compatible server" (the generic profile), never as a named app.
- If the shared port asks for a key and nothing matched, one generic "needs a key" result is shown, since the app
  cannot be named without the key.

## Wave 3 (vLLM, Tabby)

Checked on 2026-12-06 against the projects' own documentation and source (default branch). Text fetched from the web
was treated as data. Several source files were moved or renamed on the default branch; items read only through a search
excerpt of the source are marked **UNVERIFIED** below.

| App | Default port | Fingerprint | Models path | Embeddings | Auth | Native Windows | Verdict |
|---|---|---|---|---|---|---|---|
| vLLM | 8000 (`vllm serve --port`, "Default: 8000") | `GET /v1/models` text `"owned_by":"vllm"` | `/v1/models` | Y (`/v1/embeddings`, embedding models only) | none, or bearer with `--api-key` | No (WSL or Linux; a published port answers on 127.0.0.1) | profile, port 8000 |
| Tabby | 8080 (`serve.rs`: `default_value_t = 8080`) | `GET /v1/health` JSON (`model`, `device`, `version`...) would be unique | none: only `/v1beta/models` | none public | not shown in the routes file | Not checked | no profile; skip |

### vLLM

- Port: the `vllm serve` reference lists `--port` "Port number." with default 8000. It does not list a host default.
- API: `/v1/models`, `/v1/chat/completions`, `/v1/embeddings` (embedding models only), `/health`, `/version`.
- Fingerprint: the `ModelCard` class in the OpenAI protocol module defaults `owned_by` to `"vllm"`; the API reference for
  v0.15.0 lists it. The match text is the compact JSON pair `"owned_by":"vllm"`. Its web framework writes compact JSON;
  a proxy that re-formats the answer would show as the generic result (safe side). The class moved between modules on
  the default branch, and the value was read through the API reference and a search excerpt of the source, not
  the current file: **UNVERIFIED** against the latest file, kept because the API reference documents it.
- `/version` answers a bare `{"version": ...}`, so it is not used as a fingerprint and no version is shown.
- Auth: the `--api-key` help says it "only authenticates endpoints under the /v1, /v2, /inference, and /cohere path
  prefixes", so `/v1/models` asks for the key when one is set. The profile then shows "needs a key" under vLLM's name
  (port 8000 is not shared with another profile). `/health` is documented as public but is not used.
- Windows: the GPU install page says vLLM "does not support Windows natively" (see wave 2 notes above). The profile is
  data only; it matches when vLLM runs in WSL or Docker with a port published to 127.0.0.1.
- Sources: https://docs.vllm.ai/en/latest/cli/serve/ , https://docs.vllm.ai/en/latest/serving/online_serving/ ,
  https://docs.vllm.ai/en/v0.15.0/api/vllm/entrypoints/openai/engine/protocol/ , https://github.com/vllm-project/vllm

### Tabby

- Tabby is a self-hosted code-completion server (editor extensions). `crates/tabby/src/serve.rs` routes: `/v1/health`
  (GET and POST), `/v1/completions`, `/v1/chat/completions` (and `/v1beta/...` copies), `/v1beta/models`,
  `/v1/events`, a swagger page. There is **no** `/v1/models` and no public embeddings route (embeddings are internal,
  for code search). Default port 8080, shared with llama.cpp and LocalAI.
- `/v1/health` returns Tabby's own state struct (`model`, `chat_model`, `device`, `arch`, `cpu_info`, `cpu_count`,
  `cuda_devices`, `version`, ...), which would be a unique fingerprint. Which keys exist today and whether health stays
  public with an auth token set are **UNVERIFIED** (the auth layer is in the account server, not in the routes file).
- Verdict: **skip, no profile.** The Host's model contract needs `/v1/models`; Tabby cannot list models there, and its chat
  endpoint serves one configured chat model for editor use. A manual add through the generic profile would find no
  models. Adding it would need its own decision.
- Sources: https://github.com/TabbyML/tabby (`crates/tabby/src/serve.rs`, `crates/tabby/src/services/health.rs`),
  https://tabby.tabbyml.com/docs/administration/usage-collection/
