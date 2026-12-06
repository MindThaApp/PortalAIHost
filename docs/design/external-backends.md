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
| Other (llama.cpp server, vLLM, KoboldCpp) | user-entered | `/v1/models` | Same shape. |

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
