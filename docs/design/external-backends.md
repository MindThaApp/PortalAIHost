# Working with other local LLM apps (Jan, Ollama, LM Studio and others)

Status: design for owner review. Nothing is built. Target: after 1.0.10 (earliest 1.1).

Two directions were asked for. This note scopes both, recommends an order, and lists the traps.

## 1. Summary and recommendation

| | A. Host uses other apps ("external backends") | B. Other apps use Host ("Host as provider") |
|---|---|---|
| What the user gets | Every Portal app can use the models they already run in Ollama, LM Studio or Jan. No second download. | Their Jan/Ollama/LM Studio chat gets Portal's tools (PDF, files, images, speech). |
| Size | M (about 2 to 3 days of build plus tests) | L (an MCP server with a real tool catalogue behind it) |
| Risk | Low: read-only calls to a local port, the Host stays the front door. | Higher: it exposes capabilities that touch the user's files to a third-party app. |
| Depends on | Nothing new. Fits the existing `IInferenceBackend` seam. | Tool tokens (done), plus a tool catalogue owned by the other Portal apps. |

**Ship A first.** It is small, it is what most users meet first ("I already have Ollama"), and it needs no new trust
boundary. B should follow in two steps: a thin "OpenAI-compatible endpoint with a tool token" (already possible today,
only needs documenting and a copy-ready snippet in Settings), then an MCP server once the hub tool catalogue is stable.

## 2. Direction A: Host as consumer

### 2.1 Architecture

`IInferenceBackend` already abstracts "who answers the model routes" (local engine, or the paired PC in client mode).
A third implementation, `ExternalBackend`, forwards the chat and embedding routes to an OpenAI-compatible server on
this PC.

- **Routing is per model, not all-or-nothing.** `GET /v1/models` merges the Host's own models with each enabled
  backend's models, each external entry marked `"source": "external"`, `"backend": "<name>"`, `"kind": "chat"`. A
  request that names an external model id goes there; anything else (`default`, a Host model id) is served exactly as
  today. This avoids a global switch that would change every app's behaviour.
- **One front door.** Apps still call only the Host (loopback, `pah_` token, queue, ease-off, pause, the body and
  image limits). The Host never hands an app the other server's address.
- **Clean fallbacks.** If a backend is down, its models disappear from the list and a request that names one gets
  `503 backend_unavailable` (typed, with `retry_after`); it never silently switches to a different model. Apps that
  send `default` are unaffected.
- **Pass-through, not translation.** All three tools speak the OpenAI chat shape. The Host validates the request with
  its own `RequestValidator` first, forwards, and streams the answer back through the same SSE writer it uses now.
  Only the fields the Host documents are forwarded (unknown fields are dropped, so a client cannot reach
  backend-specific switches).

### 2.2 Endpoints and discovery

| App | Default address | Model list | Notes |
|---|---|---|---|
| Ollama | `http://127.0.0.1:11434/v1` | `/v1/models` (also `/api/tags`) | OpenAI layer is partial but covers chat and embeddings. |
| LM Studio | `http://127.0.0.1:1234/v1` | `/v1/models` | Model must be loaded or "JIT" loading enabled. |
| Jan | `http://127.0.0.1:1337/v1` | `/v1/models` | Server must be started in Jan; may need an API key. |
| Others | see section 8 | `/v1/models` | Same shape; the full list, ports and first-wave choice are in section 8. |

- **Discovery is a probe, not a scan.** "Detect" tries only the three known ports on `127.0.0.1`, with a 1 second
  timeout, and lists what answers. No network scan, no other hosts. The user confirms before anything is saved.
- **Loopback only in version 1.** The address must resolve to `127.0.0.1` or `::1` (checked after DNS, redirects not
  followed). A remote OpenAI-compatible server (a cloud API, another PC's Ollama) is out of scope: it would send the
  user's prompts off the PC, which conflicts with the privacy promise, and needs its own consent wording.
- Optional API key per backend, stored with DPAPI like the Host's other secrets, never shown again after saving,
  never logged, never sent to apps.

### 2.3 Capability negotiation

The Host cannot assume an external model can do what its own model can. Per model, the Host records what it can learn
and otherwise reports "unknown", never "yes":

- `context_tokens`: from the backend's model info where available (Ollama `/api/show`, LM Studio `/api/v0/models`);
  otherwise unknown, and the Host applies its own conservative cap.
- `vision`, `tools`, `reasoning`, `json_schema`: Ollama and LM Studio publish capability flags; Jan does not. When
  unknown, the Host reports `features.vision=false`, `tools=false` etc. for that model, and the Settings row says
  "not reported by this app". A power user can tick a capability manually (stored per model id).
- `/host/capabilities` gains `chat.external_models[]` (id, backend name, kind, features). The existing `chat.features`
  keeps describing the Host's own default model so old clients are not misled.
- `embeddings`: forwarded only when the backend lists the model as an embedding model. Vectors from an external model
  carry that model's id and dimension; apps must already treat vectors from different models as incomparable (spec 19
  `model_id`/`model_version`).

### 2.4 Gotchas

1. **Model name mismatch.** Ollama ids look like `llama3.2:3b`, LM Studio ids are file paths, Jan uses its own ids.
   Apps see `<backend>/<id>` (for example `ollama/llama3.2:3b`) so two backends cannot collide and the Host can route
   without guessing. The raw id is shown in Settings.
2. **Chat templates and stop tokens** differ; the backend applies its own. The Host must not pre-template.
3. **Tool calling and JSON schema** are inconsistent across backends. Without a reported flag the Host refuses
   `tools` / `response_format: json_schema` for that model with `400 feature_not_supported` instead of letting the
   backend ignore it and return plain text.
   When the model is ticked for tools, `tools`, `tool_choice` and `parallel_tool_calls` are forwarded and the tool calls in
   the reply (whole or streamed) are relayed in order and unchanged. The Host never executes tools: the calling app does,
   and sends the result back as a `role: "tool"` message. Limits: 64 tools of 32 KB each in a request; at most 64 tool
   calls and 64 KB of arguments per call in a reply (over the cap the reply is refused as `engine_error`, never trimmed).
   A follow-up request whose history holds assistant `tool_calls` or `role: "tool"` messages is forwarded even when the
   request has no `tools` and the model is not ticked for tools: only a request that sends `tools` is checked against
   the model's tool flag.
4. **Streaming differences** (usage chunks, `[DONE]`, reasoning field names such as `reasoning` vs
   `reasoning_content`). The Host normalises to its documented shape.
5. **Memory fight.** Both apps may load a model onto the same GPU. The Host cannot see the other app's VRAM use. Its
   own engine keeps working, but it should say so in the Performance page ("another app is using the GPU") using the
   existing health view, and external requests never trigger a Host model unload.
6. **Queue and fairness.** External requests go through the same per-app queue and pause/ease-off rules, so a paused
   Host is paused for external models too.
7. **Prompt privacy.** Prompts go to a local process the user chose. State this in the add dialog; no telemetry or
   crash text may contain prompts or backend addresses.
8. **Never start or stop the other app.** The Host only talks to a running server. It does not launch, install or
   configure Jan/Ollama/LM Studio.
9. **Security of the address.** Reject a configured address that is not loopback after resolution, refuse redirects,
   cap response sizes, and treat every field in a backend reply as untrusted data (model names are escaped in UI and
   logs).
10. **Version drift.** These apps change their APIs often. Pin nothing; probe `/v1/models` and treat any extra field as
    optional. A "Test connection" button shows exactly what was found.

### 2.5 Settings UI

New page under Settings: **Works with** (sits next to Models and storage; deep link `settings/backends`). Cards, no
long form:

1. Header card: switch **Use apps I already have** (default off), one-line explanation in the tooltip.
2. **Detected** strip: chips for Ollama, LM Studio, Jan when their port answers, each with an **Add** button.
3. Backend cards (one per saved backend): name, address, status pill (Running / Not running, in words and colour),
   model count, **Test**, **Refresh models**, **Remove**, optional API key field, per-backend switch.
4. Expandable **Models** list per backend: model id, kind, capabilities (with "not reported" state), a checkbox to
   expose or hide each model to apps, and manual capability toggles.
5. Footer: **Add manually** (name, address, key).

Buttons are icon plus short label with tooltips (standing rule). Keyboard support through the shared kit; all text in
the 20 languages. Control pipe messages: `backends.get`, `backends.probe`, `backends.add`, `backends.remove`,
`backends.set_enabled`, `backends.refresh`. As with tool tokens, no HTTP route lets an app add a backend.

Which apps may use external models is a separate, existing question: each approved app already has grants; external
model use becomes one more grant ("Use models from apps you run, such as Ollama"), off by default for new apps so an app the user
approved for the Host's own model does not silently reach a different model.

### 2.6 Effort and test plan

- `ExternalBackend`, probe, model merge, capability record, DPAPI key store, pipe messages, API docs: about 2 days.
- Settings page and 20 languages: about 1 day.
- Tests: a fake OpenAI server in the test project (chat, stream, embeddings, models, 401, 500, slow, closed port,
  oversized reply, redirect to a non-loopback host, hostile model names); routing by model id; fallback and typed
  errors; loopback guard; key never in logs; old-client capability shape unchanged.

## 3. Direction B: Host as provider

### 3.1 What already works

A tool token (1.0.10) lets any tool call the Host's OpenAI-compatible endpoint on loopback. So Jan, LM Studio and
anything that accepts "a custom OpenAI-compatible provider" can already use the Host's models today: base URL
`http://127.0.0.1:41890/v1` plus a tool token. This needs **no new code**, only:

- a "Use from other apps" panel on the Tool access page with the exact base URL and a copy button (the token is still
  shown once at creation, as now);
- a short guide section for Jan, LM Studio and Ollama-compatible front ends.

Ship this with direction A as the cheap half of B.

### 3.2 MCP server

Giving other apps Portal's *tools* (not just models) means the Host exposes an MCP server.

- **Transport:** Streamable HTTP on the Host's existing loopback listener at `/mcp`, with the tool token as bearer
  auth. No stdio launcher in version 1 (it would need a second executable and a different trust story).
- **Catalogue:** the Host does not own file, PDF or Studio features. It would expose its **own** capabilities first
  (chat, embeddings, image generation, speech, transcription, vision/face-free tools), each mapped to a tool token
  scope that already exists. Portal-app tools (PDF, Files, Studio) arrive only through the Portal Tools hub
  (protocol 2) once its tool catalogue is stable; the Host would relay, never implement them.
- **Scopes follow the token.** A token with only `chat` sees no image tool. Listing tools is filtered by scope, and
  every call is re-checked.
- **Side effects need the user.** Read-only tools are callable. Any tool that creates or changes a file is not exposed
  through MCP in version 1; later it shows an approval in the Host window, like app pairing.
- **Local only, never remote.** Same rule as the music routes: devices over LAN or relay get 404 on `/mcp`.

### 3.3 Gotchas

1. **Prompt injection through the other app.** A chat in Jan may include untrusted web or file text that instructs the
   model to call a Portal tool. Read-only scopes, per-token limits and no destructive tools are the defence; the user
   must be told this at token creation ("this app can use these tools whenever its chat asks").
2. **Who is calling.** All MCP clients on the PC share loopback. Only the token identifies the caller, so a leaked
   token in a config file of a third-party app is the main risk. Keep expiry default at 30 days and show last use.
3. **Client MCP support varies** (tool list changes, resources, auth styles). Start with `tools/list` and `tools/call`
   only; add `resources` later if needed.
4. **File access.** MCP tools that take a path must never accept one. Files arrive by handle from the user in the
   Host window, or not at all. This keeps the "Host never opens a path for a caller" rule intact.
5. **Maintenance load.** Every exposed tool is a public contract; keep the list tiny and versioned.

### 3.4 Effort

- 3.1 docs and panel: about half a day.
- 3.2 MCP server with Host-native tools: about 3 to 4 days plus a security review (new inbound surface).
- Hub-relayed Portal tools: depends on the hub; not scheduled.

## 4. Order

1. **1.1-a:** direction A (external backends) plus the 3.1 "use Host from Jan/LM Studio" panel and guide text.
2. **1.1-b or later:** MCP server for the Host's own capabilities, after an independent security review.
3. **Later:** hub-relayed Portal tools, only when the hub catalogue exists and side effects have an approval flow.

## 5. Store and licence notes

- No models are bundled or downloaded by this feature, so the licence gate is not touched.
- Store wording: the feature talks to the user's own local apps on loopback; the privacy page gets one sentence that
  prompts for an external model go to that app, not to the Host's own engine. This wording is the owner's.
- No broadcast, scan or remote address in version 1, so no firewall prompt.

## 6. Open questions for the owner

1. Direction A first, then B-lite, then MCP: agreed? (Recommended.)
2. Loopback only for external backends in version 1, with no remote or cloud OpenAI-compatible servers? (Recommended.)
3. Grant model: external models need a separate per-app grant, off by default? (Recommended.)
4. MCP: build only after a security review and only read-only tools? (Recommended.)
5. Name: agreed with the owner, "Works with" (see section 7). Superseded the earlier "Other AI apps" idea.

## 7. Naming and credit (owner-agreed)

The apps are significant contributors, so the UI credits each by its own name instead of a generic label.

- Settings page: **Works with**. Its header names the apps actually detected or added, for example "Works with Ollama, LM Studio and Jan".
- Detected chips use the real name: "Ollama is running on this PC".
- Model rows and the model list show the source: "llama3.2 - from Ollama" (the id already carries `ollama/`).
- Guide, What's new and the Store listing carry one line: the Host works with Ollama, LM Studio and Jan, so people can use the models they already have.
- Names only, in text. No logos or brand colours until each app's brand rules are checked. The About page says the Host is not affiliated with them.
- An app is named in the Store text only after it has been tested against a real install ("Works with" is a compatibility claim).

## 8. The wider field and an extensible "Works with" page

Ports and details below are from memory of each project's documentation and must be checked against a real install
before the first-wave apps are named anywhere (see section 7). The wave 2 and 3 rows were checked against each
project's own documentation and source in works-with-wave2-verified.md, which supersedes this table where they differ
(for example, llama.cpp's current default port is 9931). "OpenAI API" means chat completions and `/v1/models`;
embeddings are noted where known.

| App | OpenAI-compatible API | Default address (verify) | Detection fingerprint | Wave |
|---|---|---|---|---|
| Ollama | Yes (chat, embeddings, models) | `127.0.0.1:11434` | `GET /` answers "Ollama is running"; `/api/version` | 1 |
| LM Studio | Yes (chat, embeddings, models) | `127.0.0.1:1234` | `/v1/models` plus `/api/v0/models` (LM Studio only) | 1 |
| Jan | Yes | `127.0.0.1:1337` | `/v1/models`; needs the API server started and may need a key | 1 |
| llama.cpp server | Yes (chat, embeddings with `--embeddings`, models) | `127.0.0.1:8080` | `GET /props` or `/health` (llama.cpp only) | 1 (it is the Host's own engine family; cheap) |
| KoboldCpp | Yes under `/v1` (plus its own API) | `127.0.0.1:5001` | `GET /api/extra/version` | 2 |
| GPT4All | Yes, opt-in "local API server" setting; chat and models, embeddings limited | `127.0.0.1:4891` | `/v1/models` with GPT4All-style ids; port | 2 |
| text-generation-webui (oobabooga) | Yes when started with `--api` | `127.0.0.1:5000` | `/v1/internal/model/info` (webui only) | 2 |
| LocalAI | Yes, the most complete (chat, embeddings, images, audio) | `127.0.0.1:8080` (clashes with llama.cpp) | `/version`, `/system`, readiness `/readyz` | 2 |
| Msty | Local AI service is Ollama-compatible and OpenAI-style; the port is not a stable default | user-entered (verify) | none reliable; treated as a manual add until verified | 2, manual add |
| vLLM | Yes (chat, embeddings, models) | `127.0.0.1:8000` | `/version`, `/v1/models` | 3: mostly Linux, so on Windows it runs in WSL or Docker, which is not a typical local-app setup; works through manual add |
| AnythingLLM | Developer API under `/api/v1` with an API key; its "OpenAI-compatible" endpoint talks to **workspaces** (documents plus a model), not raw models | `127.0.0.1:3001` | `/api/ping` | Not a model backend. Later and separate: it answers with the user's documents and its own model choice, so it cannot honour the Host's model contract. Offer it only as a manual add with a clear label. |

**Why this wave order.** Wave 1 is the apps with the largest user base and a stable, well-documented OpenAI layer, plus
llama.cpp, which costs almost nothing extra. Wave 2 are real backends but smaller audiences or opt-in setups that need
a real-install check first. Wave 3 and AnythingLLM do not fit a "Windows user already runs this" story or the model
contract.

### 8.1 Extensible by data, not code

A new app that speaks the OpenAI API should need a data entry, not a release.

- **Backend profiles.** Each app is a small JSON profile: `id`, `name`, `probe_ports[]`, `fingerprint` (a path and a
  string or JSON key to match), `models_path`, optional `capabilities_path` and how to read it, `auth` (`none`,
  `bearer`), `embedding_support`, `notes`. Profiles ship in the package, and a newer signed list can add profiles
  between releases, the same way the signed upscale and vision model lists work.
- **Generic profile.** "OpenAI-compatible server" has no fingerprint: the user enters a name, address and optional key,
  and the Host checks `/v1/models`. Any app not in the list works this way today, so Msty, AnythingLLM and future apps
  are never blocked on a release.
- **What a profile cannot do.** It cannot change the loopback-only rule, the dropped-unknown-fields rule or the
  per-app grant, and it cannot execute anything. It only describes how to recognise and read an app. A profile with a
  non-loopback probe address is rejected at load.
- **Port clashes.** llama.cpp and LocalAI both default to 8080, and others change ports freely. Detection therefore
  fingerprints the answer, not just "the port is open", and shows "something is answering on 8080 that looks like an
  OpenAI server" with the generic profile when no fingerprint matches.
- **Custom profiles.** An advanced user can add their own profile file in the Host's data folder; it goes through the
  same validation. Nothing in a profile is trusted for display without escaping.

### 8.2 Settings page changes

The "Works with" detected strip is built from the profiles (one chip per profile whose fingerprint matched), so a new
profile adds a chip with no UI change. The credit rules in section 7 apply to every profile: the app's own name, text
only, named in Store text only after it was tested.

### 8.3 Effort impact

Profiles instead of per-app code add about half a day to direction A, and then saves effort for every later app.
Wave 1 test work is a fake server per fingerprint (four) plus the generic one; wave 2 apps are added as profiles after
a check on a real install.

### 8.4 Open questions

1. Wave 1 as above (Ollama, LM Studio, Jan, llama.cpp), the rest as profiles after real-install checks? (Recommended.)
2. A signed profile list delivered between releases, or profiles only inside the package at first? (Recommend
   package-only in the first release; add the signed list once the format has settled.)
3. AnythingLLM: manual add only, with a label that it answers from its workspaces? (Recommended.)

### 8.2 Custom profiles (shipped)

A custom "Works with" profile is a JSON file in `works-with\` inside the Host's data folder (at most 32 files, 16 KB each).
Fields: `id`, `name`, `probe_ports`, `fingerprint` (`path` plus `match_text` or `json_key`), `version` (`path`, `json_key`),
`models_path`, `chat_path`, `embeddings_path`, `detail_kind` (`none`, `ollama_show`, `lmstudio_v0`), `detail_path`, `auth`
(`none` or `bearer`), `embeddings`, `notes`, `gateway`. Unknown fields are refused. Each file goes through the same
validator as a built-in profile (127.0.0.1 only, plain paths, no executable text). A profile that fails, or that reuses a
built-in or earlier id, is skipped with a log line naming the file and field, never the content. Files are only read.
