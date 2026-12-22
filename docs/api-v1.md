# Portal AI Host API, version 1

Status: draft 1, 2026-11-20. Audience: teams building apps that use Portal AI Host (Voice Portal, PDF Portal, Files
Portal, a future chat app, third-party tools). This document is self-contained. .NET apps should use the
`Portal.AiHost.Client` NuGet package, which implements everything here, but any HTTP client works.

Phase 1 is **Windows, same PC only** (loopback). **LAN access** (a paired device on the same home network) uses the
same API and tokens over TLS; see [remote-v1.md](remote-v1.md). Internet relay access comes later.

## 1. Basics

- **Protocol:** HTTP/1.1 over `127.0.0.1` only. No TLS on loopback. All bodies are UTF-8 JSON.
- **OpenAI-compatible:** `/v1/chat/completions`, `/v1/embeddings` and `/v1/models` follow the OpenAI shapes, so
  existing OpenAI client libraries work if you set their base URL to `http://127.0.0.1:<port>/v1` and their API key
  to your Portal AI Host token.
- **Host extras:** live under `/host/...`.
- **Versioning:** this is API version `1`. Within v1, changes are additive only: new endpoints, new optional request
  fields and new response fields. **Clients must ignore unknown fields and unknown enum values.** A breaking change
  would ship as `/host/v2/...` and `api_version: "2"`, with v1 kept alongside.
- **Privacy guarantee for clients:** the host never stores or logs prompt or response content. It logs only counts
  and timings.

## 2. Finding the host (discovery)

Try these in order and use the first that answers correctly:

1. **Override:** the environment variable `PORTAL_AI_HOST_URL` (for example `http://127.0.0.1:41870`). For
   development only.
2. **Discovery file:** `%LOCALAPPDATA%\Packages\<HostPFN>\LocalState\discovery\host.json`.
   - `<HostPFN>` is the host's package family name. It is fixed once the Store identity is reserved, and the client
     library carries the list (Store build first, then the developer build).
   - Example file:
     ```json
     {
       "schema": 1,
       "service": "portal-ai-host",
       "api_version": "1",
       "base_url": "http://127.0.0.1:41870",
       "port": 41870,
       "pid": 18244,
       "instance_id": "6f1c2a9e4b7d4c0f9a51d3e8b2c47a10",
       "host_version": "1.0.0",
       "started_at": "2026-11-20T21:04:11Z"
     }
     ```
3. **Default port:** `http://127.0.0.1:41870`. If that port is taken, the host uses 41871-41879 or an OS-assigned
   port, and then only the discovery file knows the port.

**Validate** with `GET /host/ping`. You must get `service == "portal-ai-host"`, and if you read the discovery file,
the same `instance_id`. A mismatch or a refused connection means the file is stale and the host is not running.

**Host not running:** the app may start it by opening the URI `portal-ai-host:start`, then wait up to 10 s and
re-discover. If the host is not installed, that URI fails. Fall back to your built-in model, or show "Get Portal AI
Host".

## 3. Access tokens

Every endpoint except `/host/ping` and `/host/auth/requests*` needs `Authorization: Bearer <token>`.

**Getting a token (once per app, after a user action):**
1. Call `POST /host/auth/requests`. Do this only when the user has chosen to use the host (for example by switching
   on "Use Portal AI Host"), never silently at start-up.
   ```json
   { "app_id": "com.mindthaapp.voiceportal", "app_name": "Voice Portal", "app_version": "1.3.0",
     "reason": "Meeting minutes and summaries" }
   ```
   - `app_id` is stable reverse-DNS.
   - `app_name` and `reason` are shown to the user.

   The response is `202 Accepted`:
   ```json
   { "request_id": "ar_9d2f0c7b61e44a3f8b0e5c1a7d93e2f4", "status": "pending",
     "expires_at": "2026-11-20T21:14:11Z", "poll_wait_ms": 25000 }
   ```
2. The host shows: "Voice Portal wants to use Portal AI Host. Allow?" It also shows the verified package name or the
   exe path of the calling process.
3. Long-poll with `GET /host/auth/requests/{request_id}?wait_ms=25000`. The call returns when the status changes or
   when the wait ends. Repeat while `pending`. The request expires after 10 minutes.
   ```json
   { "status": "approved", "token": "pah_3hY...43chars", "token_id": "tk_51c0e2",
     "app_id": "com.mindthaapp.voiceportal" }
   ```

**Statuses:**
- `pending`, `approved` (the token is included **once**), `denied`, `expired`, and `claimed` (already approved and
  the token was already collected).
- After `denied`, new requests from the same `app_id` are refused with `403 access_denied` for 24 h, unless the user
  re-allows the app in the host.

**Storing the token:**
- Store it encrypted for the current user (Windows: DPAPI `CurrentUser`). Never log it.
- Tokens do not expire on a timer.

**Revocation:**
- The user can revoke an app at any time in the host. Your next call gets `401 token_revoked`.
- When that happens, delete the token, show "Access to Portal AI Host was removed", and do not request again until
  the user asks.
- `401 token_invalid` (for example after the host was reinstalled) is handled the same way.

**Signing out:** `DELETE /host/auth/token` revokes your own token. It returns `204`.

**Limits:**
- One pending request per `app_id`, and 10 requests per hour per app (`429 rate_limited`).
- Requests from a process running as a different Windows user are refused.

**Tool tokens (host 1.0.10, [design/tool-tokens.md](design/tool-tokens.md)):** scripts and other tools that are not
apps use a token the user makes in the host ("Tool access", off by default). There is no HTTP route that mints or
revokes one: the user creates it in the host, sees its limits, and copies it once. It is sent like any token
(`Authorization: Bearer pah_...`), from this PC only. Each token has scopes (`chat`, `embeddings`, `images`, `video`,
`speech`; read-only status routes are always allowed), a requests-per-minute limit, a concurrency limit and an
optional expiry. Refusals: `403 tool_scope_denied` (route not granted), `429 tool_limit_reached`
(`details.reason` `per_minute` or `concurrent`), `401 token_expired`, `403 tool_access_off` (the user switched tool
access off; the token is kept) and `401 token_revoked`. `DELETE /host/auth/token` refuses tool tokens.

## 4. Request rules and headers

**Request headers (all optional except auth):**

| Header | Values | Default | Meaning |
|---|---|---|---|
| `Authorization` | `Bearer pah_...` | — | Required. |
| `X-Portal-Priority` | `interactive`, `batch` | `interactive` | Use `batch` for background work (minutes, bulk summaries). |
| `X-Portal-Deadline-Ms` | 1000–3600000 | 120000 interactive, 1800000 batch | Total time budget: queue + model load + generation. |
| `X-Portal-Load` | `wait`, `fail` | `wait` | If the model is not loaded: wait for it (within the deadline), or fail fast with `503 model_loading` while loading starts. |
| `X-Portal-Client-Request-Id` | up to 64 chars `[A-Za-z0-9._-]` | — | Echoed back, for your logs. |
| `X-Portal-Context-Tokens` | 512 up to `context_tokens` | — | Ask for a smaller working context for this request. Clamped, never an error (see below). |
| `X-Portal-Local-Only` | `1` | — | Never send this request to another PC (host 1.0.10, see below). |

**`X-Portal-Local-Only` (host 1.0.10, `host_features` lists `local_only_header`):**
- **Server mode** (this PC runs the models): no change; the request is served here.
- **Client mode** (this host sends model requests to a paired PC): with `1`, the request is never sent to the PC.
  When the user allows this PC's own model (`client_fallback` is `local`) it is served here, even while the PC is
  reachable. Otherwise the host answers `409 remote_route_refused` and sends nothing away. The refusal does not name
  the PC, its address or the route. This applies to every model route (`/host/capabilities`, `/v1/models`,
  `/host/performance`, `/host/health`, `/host/warmup`, `/host/tokenize`, chat and embeddings; ease-off is always
  refused because it belongs to the PC).
- A missing header, or any value other than `1`, leaves routing unchanged. Older hosts ignore the header, so check
  `host_features` first.

**`X-Portal-Context-Tokens` (chat requests, host 1.0.2):**
- **What it does:** the engine's context size is fixed when the model loads, so the host cannot shrink it for one
  request. Instead the host clamps the asked value to 512 up to `context_tokens` (the context each request gets), then
  caps the reply length so that the prompt plus the reply stays inside that context. The cap goes on `max_tokens`
  (or `max_completion_tokens` when you sent that). It never raises a value you sent and never leaves less than 16
  tokens for the reply.
- **Prompt size:** the host estimates it as characters divided by three, plus four tokens per message, which errs on
  the high side. It does not count tokens exactly and does not reject a long prompt; a prompt longer than the asked
  context just gets the 16 token minimum reply.
- **Answer:** the effective value is sent back in a response header of the same name.
- **Ignored values:** a value that is not a whole number is ignored, as if the header were missing. A request without
  the header is not changed at all.

**Response headers:** `X-Portal-Request-Id`, `X-Portal-Queue-Ms` (time spent waiting), `X-Portal-Model` (the model
id that served the request) and `X-Portal-Capabilities-Revision`. When the revision changes, re-fetch
`/host/capabilities`.

**Other rules:**
- **Content type:** POST bodies must be sent with `Content-Type: application/json`.
- **No browser calls:** any request with an `Origin` header is refused (`403 forbidden_origin`). The `Host` header
  must be `127.0.0.1:<port>`, `localhost:<port>` or `[::1]:<port>`.
- **Body size:** at most `limits.max_request_bytes` from `/host/capabilities` (default 4 MiB).

**Queue and fairness:**
- The host runs a small number of parallel slots.
- Interactive requests go before batch ones, and apps take turns, so one app's backlog cannot starve another.
- One slot is kept free for interactive work whenever there is more than one slot.
- Running requests are never interrupted. **Batch clients should send pieces that finish in 2 minutes or less**
  (for example, chunked minutes followed by a merge step).
- Each app may have up to 8 queued requests. Beyond that, the host answers `429 queue_full`.
- **Per-app controls (set by the user on the host's Apps page).**
  - *Priority* is `high`, `normal` (default) or `low`. Within the interactive or batch class, a higher-priority app
    goes first, then apps take turns, then arrival order. A request that has waited 60 seconds moves up one level
    (and another level every further 60 seconds, up to `high`), so a `low` app is never starved.
  - *Pause*: while the user has paused your app, a new chat, embeddings or warm-up request is refused with
    `403 app_paused`. Requests already queued are not started until the user resumes; running requests finish.
    Their deadlines still apply. Pausing is not revoking: your token stays valid, so keep it.
  - Read your own state from `client.paused` and `client.priority` in `GET /host/status`.

#### Batch work waits while the PC is busy

- While a game or another program keeps the graphics card busy, the host holds **new batch-priority work**
  (`X-Portal-Priority: batch`): chat, embeddings and rerank. The user's settings decide when this applies ("pause
  video jobs while gaming" and "pause batch work while the GPU is busy"; battery and the overnight window hold batch
  work in the same way).
- Held requests stay in the queue and start on their own when the PC is free again, in the usual order (priority,
  then apps take turns). The host then warms up the model the next held request needs, once, in the background.
- Interactive requests are never held, and a request that is already running is never stopped.
- A held request still honours its deadline (`504 deadline_exceeded`, `details.phase` `queued`), your cancel, and host
  shutdown (`503 host_stopping`). There is no new error code. Batch requests held longer than 5 minutes are **not**
  promoted to interactive while the hold lasts.
- `queue.paused_for_gpu` in `GET /host/status` is `true` while the hold is because the PC is busy; `waiting_batch`
  counts the held requests.

## 5. Errors

All errors use the OpenAI shape, with two optional extras:

```json
{ "error": { "message": "The model is loading. Try again shortly.", "type": "unavailable",
             "code": "model_loading", "param": null,
             "retry_after_ms": 3000, "details": { "progress": 0.42 } } }
```

`Retry-After` (in seconds) is also set when a retry makes sense. Switch on `code`; the `message` text is not fixed
and may be localised later. Each code always comes with the same `type` (OpenAI-style), listed below.

| HTTP | `code` | `type` | Retry? | Meaning / what to do |
|---|---|---|---|---|
| 400 | `invalid_request` | `invalid_request_error` | no | Malformed JSON or field. `param` names the field. |
| 400 | `unsupported_parameter` | `invalid_request_error` | no | For example `n > 1`, image content, or `tools` on a model without tool support. |
| 400 | `context_length_exceeded` | `invalid_request_error` | no | `details`: `prompt_tokens`, `context_tokens`. Trim the history or split the input. |
| 401 | `auth_required` | `authentication_error` | no | The bearer token is missing. |
| 401 | `token_invalid` | `authentication_error` | no | Unknown token. Delete it and ask the user before requesting again. |
| 401 | `token_revoked` | `authentication_error` | no | The user removed access. Delete the token. |
| 401 | `device_unauthorized` | `authentication_error` | no | LAN only: the device is not paired (or was removed), or its request signature is not valid. `details.reason` says which ([remote-v1.md](remote-v1.md) section 4). |
| 403 | `pairing_failed` | `permission_error` | no | LAN only: a pairing step was refused. `details.reason` is `no_offer`, `expired`, `wrong_code`, `code_voided`, `invalid`, `no_session` or `too_many_devices` ([remote-v1.md](remote-v1.md) section 3). |
| 403 | `access_denied` | `permission_error` | no | The user denied the access request (24 h cool-down). |
| 403 | `model_control_required` | `permission_error` | no | LAN and relay only: this paired device does not have Model control, so it may not list, load or unload the PC's models. The PC owner turns it on per device. |
| 409 | `model_conflict` | `conflict_error` | no | A device model call conflicts with what is loaded. `details.reason` is `owner_changed`, `in_use_by_host`, `in_use_by_device` or `not_loaded_by_device` ([client-mode-v1.md](client-mode-v1.md) section 4.7). |
| 404 | `model_not_found` | `not_found_error` | no | LAN and relay: the paired device may not use that model (its allowed-models list on the PC). On this PC: a model from another app (`<backend>/<id>`, section 6, `GET /v1/models`) that is not listed now (unknown, hidden, or the user switched that app off). The host never picks another model instead. |
| 503 | `device_paused` | `unavailable` | yes | LAN and relay only: the PC owner paused this device or the calling app. `retry_after_ms` is set. |
| 503 | `device_quiet_hours` | `unavailable` | yes | LAN and relay only: inside the device's quiet hours. `retry_after_ms` is the time until they end. |
| 503 | `host_busy_gaming` | `unavailable` | yes | LAN and relay only: gaming mode is on and a full-screen game or heavy GPU use is detected. |
| 429 | `device_limit_reached` | `rate_limit_error` | yes | LAN and relay only: today's request or token limit of the device is used up. `retry_after_ms` is the time until midnight on the PC. |
| 403 | `app_paused` | `permission_error` | no | The user paused your app in the host. Approval is kept. Requests that were already queued wait; running ones finish. Tell the user generation is paused, and retry only after `GET /host/status` shows `client.paused: false`. |
| 403 | `forbidden_origin` | `permission_error` | no | Browser origin or bad `Host` header. |
| 404 | `not_found` | `not_found_error` | no | Unknown route or request id. |
| 404 | `feature_disabled` | `not_found_error` | no | The endpoint exists in the API but is switched off on this host (for example a future feature). |
| 413 | `request_too_large` | `invalid_request_error` | no | The body is over `max_request_bytes`. |
| 429 | `queue_full` | `rate_limit_error` | yes | Back off for `retry_after_ms`. |
| 429 | `rate_limited` | `rate_limit_error` | yes | Too many access requests. |
| 503 | `no_model` | `unavailable` | no | No model of the needed kind is installed. `details.kind` is `chat` or `embedding`. Fall back and tell the user. |
| 503 | `model_loading` | `unavailable` | yes | Only with `X-Portal-Load: fail`. `details.progress` runs from 0 to 1. |
| 503 | `engine_restarting` | `unavailable` | yes | The engine stopped and is restarting. Retry shortly. |
| 503 | `insufficient_memory` | `unavailable` | no | The model cannot load in the memory available now. Fall back. |
| 503 | `host_stopping` | `unavailable` | no | The host is quitting. Fall back. |
| 503 | `auth_unavailable` | `unavailable` | yes | The host cannot read its token store right now (for example a locked file). Your token is not lost: keep it and retry shortly. |
| 503 | `remote_unreachable` | `unavailable` | yes | Client mode only: the PC that runs the AI cannot be reached now. `details.reason` is `offline`, `relay_host_offline`, `relay_busy`, `relay_admission`, `clock`, `refused`, `cert_changed`, `paused`, `quiet_hours`, `gaming_busy` or `limit_reached`; `retry_after_ms` follows the reconnect backoff. Use your own built-in AI meanwhile. |
| 504 | `deadline_exceeded` | `timeout` | no | `details.phase` is `queued`, `loading` or `generating`. |
| 400 | `consent_required` | `invalid_request_error` | no | Creating a voice needs `consent`: `own_voice` or `permission`. |
| 400 | `unsupported_audio` | `invalid_request_error` | no | The voice sample is not a readable MP3 or WAV file (or this host cannot read MP3 yet). |
| 400 | `unsupported_media` | `invalid_request_error` | no | An upload is not a readable picture or video (wrong content type, or ffprobe cannot read it). |
| 404 | `voice_not_found` | `not_found_error` | no | No voice with that id. |
| 409 | `voice_in_use` | `conflict_error` | no | A speech job that is queued or running uses the voice. Cancel it or wait, then remove the voice. |
| 500 | `engine_error` | `server_error` | once | The engine failed unexpectedly. Retry at most once, then fall back. |
| 500 | `internal_error` | `server_error` | once | Unexpected host error. Retry at most once, then fall back. |
| 503 | `engine_missing` | `unavailable` | no | The engine the request needs is not part of this installation (the image and video engine, or the music add-on). Tell the user; do not retry. `details.kind` is `image`, `video`, `music` or `stems`. |
| 503 | `audio_encoder_missing` | `unavailable` | no | MP4 audio could not be encoded because the Windows AAC encoder is missing (Windows N editions without the Media Feature Pack). Tell the user in their language to add "Media Feature Pack" under Settings > System > Optional features (`ms-settings:optionalfeatures`); do not retry automatically. Video-only output is not affected. |
| 503 | `engine_blocked_by_windows` | `unavailable` | no | Windows Smart App Control or Application Control policy blocked the engine or helper from starting. Tell the user how to recover; do not retry automatically. |
| 404 | `model_not_installed` | `not_found_error` | no | Image, video, music and stems jobs: no installed model of the kind, or the named `model` is not installed (`param` is `model`). `details.kind` is `image`, `video`, `music` or `stems`. |
| 404 | `face_not_found` | `not_found_error` | no | `POST /host/faces/embed`: no detected face overlaps the requested `box` (`param` is `box`). Pick a box from `POST /host/faces/analyse`, or draw a tighter one. |
| 409 | `tier_unavailable` | `conflict_error` | no | Video upscales: the tier needs hardware or an add-on this PC does not have. |
| 409 | `not_paused` | `conflict_error` | no | Video upscales: `resume` was asked for a job that is not paused. |
| 400 | `decode_failed` | `invalid_request_error` | no | Faces and embeddings: the upload has a supported type but its picture cannot be decoded (damaged or cut off). Skip the file. |
| 400 | `audio_too_long` | `invalid_request_error` | no | Music and stems: the source audio is longer than the job takes (`param` is `source`; `details.max_s` and `details.source_s`). 600 s for extend and loop sources, 1200 s for stems. |
| 507 | `insufficient_storage` | `unavailable` | no | Music and stems: not enough free disk space on this PC for the outputs (`details.needed_bytes`). Tell the user to free space. |
| 409 | `remote_route_refused` | `conflict_error` | no | `X-Portal-Local-Only: 1` was sent and this host could only serve the request through the paired PC. Nothing was sent away. Use your own built-in AI or ask the user to allow this PC's model. |
| 401 | `token_expired` | `authentication_error` | no | Tool tokens only: the token's expiry date has passed. The user makes a new one in the host. |
| 403 | `tool_access_off` | `permission_error` | no | Tool tokens only: the user switched tool access off in the host. The token is kept and works again when it is switched on. |
| 403 | `tool_scope_denied` | `permission_error` | no | Tool tokens only: the token does not grant this endpoint. |
| 403 | `capability_not_allowed` | `permission_error` | no | Paired devices only: the owner switched off the capability this endpoint needs for this device (`details.capability` is `chat`, `embeddings`, `images`, `video` or `voice`). Hide the feature; the owner can switch it on again on the PC. |
| 429 | `tool_limit_reached` | `rate_limit_error` | yes | Tool tokens only: `details.reason` is `per_minute` or `concurrent`. Back off for `retry_after_ms`. |
| 503 | `backend_unavailable` | `unavailable` | yes | Models from other apps only: the app that serves the model (for example Ollama or LM Studio) is not answering, needs a key, or answered in a way the host refuses. `details.backend` is the backend id, `details.reason` is `not_running`, `needs_key` or `error`; `retry_after_ms` is set. Nothing else was tried. Ask the user to start that app, or pick another model. |
| 400 | `feature_not_supported` | `invalid_request_error` | no | Models from other apps only: the request needs something the app does not report for that model (`tools`, `json_schema` output, pictures, embeddings, or chat with an embedding model). `param` names the field. Unknown counts as not supported; the user can tick a feature in the host. |
| 403 | `external_models_not_allowed` | `permission_error` | no | The request names a model from another app, and the user has not allowed your app to use them (off by default, per app). Tool tokens and paired devices never may. Use the host's own model (`default`). |
| 403 | `cloud_routing_blocked` | `permission_error` | no | The routing policy, a missing cloud key or price list, or the monthly cloud cap leaves no place to run the request. The message names the real cause; the user fixes it in the host (Settings, Cloud accounts). When the host cannot read its cloud spend record (saved by a newer version, damaged, too large, or locked by another program) every cloud request is refused with this code and `param` set to `cloud_spend_record`; local requests are not affected. The host keeps the file untouched (with a timestamped backup copy) and uses it again after "Check again" (`cloud_routing.check_ledger` on the control pipe) once it is readable; no restart is needed. While it cannot be read, `cloud_routing.set_policy` and `cloud_routing.set_cap` are refused with the same code. |
| 500 | `interrupted_by_restart` | `server_error` | yes | Only in a job's `error`: the host stopped (crash or restart) while the job was running, or could not queue it again. Start the job again. |
| 429 | `cloud_cap_reached` | `rate_limit_error` | no | Video jobs only, personal build: a cloud render would pass the per-job or per-day spend cap, so it was refused (`details.reason` is `cap`). Raise the cap in Settings, lower the job, or use `backend: "local"`. |
| 403 | `confirmation_required_in_host` | `permission_error` | no | `POST /host/video/jobs/{id}/confirm` over HTTP: a cloud job is confirmed by the owner in the Host window only, never by an API caller. |
| 409 | `price_changed` | `conflict_error` | no | A cloud job's price changed between what the owner was shown and what the Host would charge: nothing was sent; the owner sees the new price and confirms again in the Host window. |
| 409 | `job_not_awaiting_confirmation` | `conflict_error` | no | The job is not waiting for the owner's confirmation (already confirmed, declined, expired or finished). |

**Streaming errors:** if an error happens after a stream has started (HTTP 200 already sent), the host sends one
final event `data: {"error":{...}}` and closes the stream **without** `data: [DONE]`.

## 6. Endpoints

### `GET /host/ping` (no auth)
```json
{ "service": "portal-ai-host", "api_version": "1", "host_version": "1.0.0",
  "instance_id": "6f1c2a9e4b7d4c0f9a51d3e8b2c47a10" }
```

### `GET /host/status`
```json
{
  "api_version": "1",
  "host_version": "1.0.0",
  "instance_id": "6f1c2a9e4b7d4c0f9a51d3e8b2c47a10",
  "state": "ready",
  "client": { "app_id": "com.mindthaapp.voiceportal", "token_id": "tk_51c0e2", "approved_at": "2026-11-20T21:05:02Z",
             "paused": false, "priority": "normal" },
  "models": {
    "chat": {
      "id": "qwen3-30b-a3b-q4km", "display_name": "Qwen3 30B A3B",
      "state": "loaded", "loaded_since": "2026-11-20T21:06:40Z", "load_progress": 1.0,
      "keep_loaded": false, "idle_unload_seconds": 600
    },
    "embedding": { "id": "embed-small-q8", "display_name": "Small embeddings", "state": "unloaded",
                   "load_progress": 0.0, "keep_loaded": false, "idle_unload_seconds": 600 }
  },
  "queue": { "running": 1, "waiting": 3, "waiting_interactive": 1, "waiting_batch": 2, "yours_waiting": 0,
             "paused_for_gpu": false },
  "hardware": {
    "os": "windows", "arch": "x64", "cpu_cores": 12, "ram_bytes": 68719476736,
    "gpus": [ { "name": "AMD Radeon RX 6600", "vendor": "amd", "vram_bytes": 8589934592, "backend": "vulkan" } ]
  },
  "upgrade_available": false,
  "sharing": { "lan": false, "relay": false },
  "serves_from": "this_pc",
  "usage": { "ram_used_bytes": 19327352832, "vram_used_bytes": 7516192768, "cpu_percent": 34,
             "generation_tokens_per_second": 21.5, "updated_at": "2026-11-23T21:40:02Z" }
}
```
- `state` is one of `ready` (loaded and idle), `busy` (generating), `loading`, `idle` (installed but not loaded; the
  next request loads it), `no_model`, `downloading` (no usable model yet) or `error`.
- `client.paused` is `true` while the user has paused your app (new generation requests get `403 app_paused`).
  `client.priority` is `high`, `normal` or `low`.
- `queue.paused_for_gpu` is `true` while batch-priority requests are held because the PC is busy: a game or another
  program is using the graphics card. Missing (read as `false`) on older hosts. See
  [Batch work waits while the PC is busy](#batch-work-waits-while-the-pc-is-busy).
- `serves_from`, `route` and `paired_pc_name` say where chats are served from right now; see
  [Where chats are served from](#where-chats-are-served-from).
- `models.<kind>.state` is one of `unloaded`, `loading`, `loaded`, `failed` or `not_installed`. The keys under
  `models` are model kinds. Expect more kinds later (for example `transcription`) and ignore unknown ones. While a
  paired device holds a model in the second chat slot (Model control, [client-mode-v1.md](client-mode-v1.md) section
  4.7) an extra key `chat.2` appears with the same fields; it is absent otherwise. Treat `chat` as the PC's own model.
- `usage` is the live use of the engine process (read-only): `ram_used_bytes` (working set) and `vram_used_bytes` 
  (dedicated graphics memory), `cpu_percent` (share of the whole PC, 0 to 100), `generation_tokens_per_second` 
  (speed of the last finished request; missing until one has finished) and `updated_at`. It is sampled at most every 
  1.5 seconds and only while someone asks, so reading it often costs nothing extra. It is missing when the host cannot 
  read the engine. Ignore unknown fields.
- `memory` is the planned memory of every running engine against the user's RAM limit (read-only; missing until the
  host knows the PC's hardware): `ram_limit_bytes`, `ram_planned_bytes`, `ram_free_bytes`, `vram_total_bytes`,
  `vram_planned_bytes`, `vram_free_bytes` and `engines`, a list of `{ slot, model_id, ram_bytes, vram_bytes, loading,
  cpu_only }`. `slot` is `chat`, `chat.2`, `embedding` or `apps` (memory apps reserved with `reserved_bytes` on
  `POST /host/ease-off`). A model that is still loading counts from the moment its placement is decided
  (`loading: true`), so two loads started together cannot both claim the same free memory. A load that would not fit
  under `ram_limit_bytes` is refused with `503 insufficient_memory`; the message is a plain sentence and `details`
  carries `ram_limit_bytes` and `ram_planned_bytes`. These are the host's plan, not what the operating system
  reports. Ignore unknown fields.
  Additive (multi-model residency pool): `gpu_budget_percent` (25 to 90, default 70), `vram_budget_bytes` (that share
  of the GPU-visible memory, at least 1 GB, leaving at least 0.5 GB or 10 %; on unified-memory graphics also at most
  `ram_limit_bytes`), `vram_budget_free_bytes` (`vram_budget_bytes` minus `vram_planned_bytes`, never below 0) and
  `gpu_budget_enforced` (`true` once the user chose a budget; `false` means the default is shown for information and
  placement keeps its earlier limits). All four are missing without a supported graphics card and on older hosts.
  `vram_free_bytes` keeps its meaning (free dedicated video memory).
- `loaded_models` (additive; missing when nothing is resident and on older hosts) lists the models in memory now, one
  entry per engine slot plus a running image or video job: `{ slot, model_id, display_name, kind, state, vram_bytes,
  ram_bytes, loaded_since, last_used_at, active_requests, pinned }`. `state` is `loading`, `ready`, `busy` (requests
  running on it) or `stopping`; `slot` is `chat`, `chat.2`, `embedding` or `generation`. `pinned` is `true` while the
  kind's "Keep loaded" setting is on. Ids, names, states and byte counts only: never prompts or file paths.
  When a model does not fit next to the others, the host stops the idle engines it loaded itself, least recently used
  first, and only when a dry run shows the new model then fits; an engine with a running request, a kept-loaded model,
  a device's second chat slot and other apps' models are never stopped. If it still does not fit the load is refused
  with `503 insufficient_memory` as before and nothing was stopped. Stopping an engine frees memory only; model files
  are never touched, and the next request loads the model again.

### `GET /host/capabilities`
What the current model on this machine can do. It changes when the user switches models, when hardware changes or
the host re-plans memory; the revision number tells you when.
```json
{
  "api_version": "1",
  "capabilities_revision": 7,
  "chat": {
    "available": true,
    "model": {
      "id": "qwen3-30b-a3b-q4km", "display_name": "Qwen3 30B A3B", "family": "qwen3",
      "params_total_b": 30.5, "params_active_b": 3.3, "quant": "Q4_K_M", "size_bytes": 18600000000
    },
    "context_tokens": 32768,
    "context_tokens_max": 131072,
    "max_output_tokens": 8192,
    "parallel_slots": 2,
    "features": { "streaming": true, "system_prompt": true, "json_object": true, "json_schema": true,
                  "tools": true, "reasoning": true, "vision": false },
    "placement": { "backend": "vulkan", "gpu_offload": "partial", "gpu_layers": 48, "total_layers": 48,
                   "moe_expert_layers_on_cpu": 30 },
    "speed_estimate": { "prompt_tokens_per_second": 350, "generation_tokens_per_second": 22 }
  },
  "embeddings": {
    "available": true,
    "model": { "id": "embed-small-q8", "display_name": "Small embeddings" },
    "dimensions": 768,
    "max_input_tokens": 512,
    "max_batch_inputs": 64,
    "normalized": true
  },
  "limits": {
    "max_request_bytes": 4194304,
    "max_chat_request_bytes": 50331648,
    "max_image_bytes": 8388608,
    "max_images_per_request": 4,
    "max_queued_per_app": 8,
    "default_deadline_ms": { "interactive": 120000, "batch": 1800000 },
    "max_deadline_ms": 3600000
  },
  "endpoints": ["chat.completions", "embeddings", "models", "tokenize", "warmup", "performance", "ease-off", "health",
                "voices", "speech"],
  "serves_from": "this_pc",
  "host_features": ["local_only_header"],
  "voice": { "cloning": true, "speech": true, "formats": ["wav"], "sample_formats": ["wav", "mp3"],
             "max_sample_seconds": 30, "max_text_chars": 20000, "max_jobs_per_app": 8,
             "seconds_per_1000_chars": 12, "seconds_per_1000_chars_cloned": 25,
             "estimate_source": "hardware", "estimate_source_cloned": "hardware" }
}
```
`host_features` (host 1.0.10) lists optional behaviours of the host you are talking to (in client mode too: it is
never the paired PC's list). Today: `local_only_header` (`X-Portal-Local-Only`, section 4). Ignore names you do not
know; a missing list means none.

`chat.external_models` appears only for an app the user allowed to use models from other apps on this PC (section 6,
`GET /v1/models`), and only while at least one of them answers. Every other field keeps its meaning: `chat.model`
and `chat.features` still describe the host's own model. Older hosts, and apps without the permission, never see the
field, so the shape is unchanged for them.
```json
"external_models": [
  { "id": "ollama/llama3.2:3b", "backend": "ollama", "backend_name": "Ollama", "kind": "chat",
    "context_tokens": 131072,
    "features": { "streaming": true, "tools": "yes", "json_schema": "unknown", "vision": "no",
                  "reasoning": "no", "embeddings": "no" } }
]
```
- `features` values (except `streaming`) are `yes`, `no` or `unknown`. Only `yes` means the request is passed on; for
  `no` and `unknown` the host answers `feature_not_supported`. A feature the app does not report stays `unknown`
  unless the user ticks it in the host.
- `kind` is `chat` or `embedding`. `context_tokens` is absent when the app does not say.
- The list changes when the user changes the apps or when one starts or stops: `capabilities_revision` goes up.

`endpoints` lists `"performance"` on hosts that have `GET /host/performance` (1.0.2 and later) and `"ease-off"` on
hosts that have `POST /host/ease-off` (1.0.3 and later), and `"health"` on hosts that have `GET /host/health`
(1.0.3 and later). Check for them before calling; older hosts do not list them. `"models.loaded"` is listed on hosts
that have `GET /host/models/loaded`.

`voice` appears on hosts that have the voice feature (section 6, Voice) and is absent on older hosts. `cloning` is
true when a voice can be made from a sample, `speech` when text can be read aloud with any voice. Both are `false` (and
`formats` is empty, with `reason: "no_model"`) while the voice engine or its models are not installed, so check them
before showing voice controls. `formats` lists the audio formats a speech job can produce: **WAV only for now. MP3
output is not offered**; it may be added later, and will then appear in this list, so never assume it.
`sample_formats` lists what a voice sample may be (`wav`, plus `mp3` when the host can decode it).

**How to use the fields:**
- `context_tokens` is the usable context **per request** right now. It grows on machines with more memory (up to
  `context_tokens_max`, the model's limit), so read it rather than assuming a size. Plan chunk sizes from it and
  from `speed_estimate`.
- **Model unavailable:** when there is no model of a kind, its section is `{ "available": false, "reason":
  "no_model" }`. Other reasons are `insufficient_memory` and `disabled`.
- **Unloaded models:** the numbers describe the model *as it will load*. Querying capabilities never triggers a load.
- **Feature flags:**
  - `features.tools`: the model and host support OpenAI tool calling (section 7).
  - `features.reasoning`: the model can produce separate reasoning text.
- **`speed_estimate`** is a planning hint, not a promise.

#### Where chats are served from
`/host/status` and `/host/capabilities` both carry the same three additive, optional fields. They describe where chats
are answered **right now**, so read them again when `capabilities_revision` changes or when you show the information.

| Field | Values | When present |
|---|---|---|
| `serves_from` | `this_pc`, `paired_pc` or `unknown` | Always, on hosts that have the field. |
| `route` | `lan` or `relay` | Only while `serves_from` is `paired_pc` and the route is known. Omitted while the paired PC cannot be reached. |
| `paired_pc_name` | the label the user gave that PC | Only while `serves_from` is `paired_pc`. |

- `this_pc`: this machine's own model answers. That is the normal host mode, and also a laptop in client mode that has
  fallen back to its own model because the paired PC is away.
- `paired_pc`: the host is in client mode and its paired PC answers, over the home network (`lan`) or the relay
  (`relay`). If the paired PC cannot be reached and there is no fallback, it stays `paired_pc` with no `route`.
- `unknown`: the host cannot tell yet (for example client mode before the link has reported its first state).
- **Older hosts do not have these fields.** Treat a missing `serves_from` as `unknown`, never as `this_pc`.
- Nothing else about the paired PC is ever shown here: no address, device id, key or token.

### `GET /host/performance` (host 1.0.2)
The limits the host runs under. Read-only: apps show these and link to the host's Settings, they never change them.
```json
{
  "preset": "balanced",
  "memory_limit_bytes": 54975581388,
  "keep_free_bytes": 8589934592,
  "compute": "auto",
  "compute_effective": "gpu",
  "gpu_memory_limit_bytes": 8053063680,
  "cpu_threads": 10,
  "priority": "low",
  "cpu_ceiling_percent": 100,
  "ease_off": ["fullscreen", "battery", "app_busy"],
  "eased_off_now": null,
  "fit": "fits_partial",
  "gpu_pressure": { "state": "busy", "other_processes_vram_bytes": 2147483648, "gpu_utilisation_percent": 85, "reason": "other_app_load" },
  "ranges": {
    "memory_limit_bytes": { "min": 2147483648, "max": 60129542144, "step": 1073741824 },
    "keep_free_bytes": { "min": 2147483648, "max": 34359738368, "step": 1073741824 },
    "gpu_memory_limit_bytes": { "min": 1073741824, "max": 8053063680, "step": 536870912 },
    "cpu_threads": { "min": 1, "max": 11 },
    "gpu_available": true
  },
  "settings_link": "portal-ai-host:settings/performance"
}
```
- `preset`: `quiet`, `balanced`, `fast` or `custom`. `compute`: `auto`, `gpu` or `cpu`; `compute_effective` is
  where the model really runs (`gpu` or `cpu`). `priority`: `low` (the engine runs below normal priority) or `normal`.
- `memory_limit_bytes` is also a hard cap on the engine process (a Windows job object), as well as the figure the
  host plans against. `keep_free_bytes` is memory the host leaves free for other programs.
- `gpu_memory_limit_bytes` and `ranges.gpu_memory_limit_bytes` are left out when the PC has no supported graphics
  card (4 GB of graphics memory or more); `ranges.gpu_available` says whether `gpu` can be chosen.
- `fit` is for the active chat model under these limits: `fits_fully`, `fits_partial`, `cpu_only`,
  `needs_smaller_model` or `too_big`. It is left out when no chat model is active.
- `gpu_pressure` (additive; an older host leaves it out) says whether another program is using the graphics card, so an
  app can explain a slow answer. Information only: the host never unloads a model or changes anything because of it.
  - `state`: `none`, `busy` or `unknown` (open set; treat an unknown value as `unknown`). `busy` means programs other than
    the host and its engines use the card's engines heavily (about 50 % or more together) or hold a large part of its
    memory (20 % or more of the card while less than 15 % of it is free). The host's own use is subtracted first.
  - `other_processes_vram_bytes`: graphics memory held by other programs. `gpu_utilisation_percent`: use of the card's
    engines, 0 to 100, all programs together. Both are left out when they cannot be read.
  - `reason`: a fixed code, never text: `other_app_load`, `other_app_memory` (with `busy`); `no_counters`,
    `no_per_process_memory`, `no_sample`, `not_monitored` (with `unknown`). Left out for `none`.
  - `unknown` is used when per-program figures are not available (no Windows graphics counters, several graphics
    cards, or no sample yet); the host never says `busy` or `none` without them. The state changes only after the
    same reading holds for 3 samples in a row (5 to clear `busy`), at the host's existing 2-second graphics sampling.
  - Privacy: only byte counts, a percentage and fixed codes. Names, paths and process ids of other programs are never
    reported.
- `memory_cap_active` is `false`, with a `memory_cap_reason`, when an engine could not start under the memory cap and
  was started once without it (the cap is `memory_limit_bytes` plus 1 GB or 10 %, whichever is larger).
- `cpu_ceiling_percent` (20 to 100, host 1.0.3; always `100` before) is the most of the PC's processor the engine may
  use, enforced as a hard cap on the engine process. `100` means no cap.
- `ease_off` lists the rules that are on (`fullscreen`, `gpu_busy`, `battery`, `app_busy`; empty before 1.0.3).
  `eased_off_now` is `null`, or the rule that is easing the host off right now (`app_busy`, `fullscreen`, `gpu_busy`
  or `battery`, in that order when several apply), so an app can say "Slower while a game is running". While the host
  eases off, the engine runs at the lowest priority and at most half of the processor (never above the user's own
  ceiling), then returns to its saved priority and ceiling when the reason ends. `gpu_busy` is accepted as a setting but
  is not detected yet in 1.0.3, so it never fires by itself.
- Changes apply live: the host re-plans, and if the loaded model no longer fits it reloads with the new placement or
  unloads. Watch `X-Portal-Capabilities-Revision`. Nothing is deleted; model files are never touched.
- Additive (multi-model residency pool): `gpu_memory_budget_percent` and `gpu_memory_budget_bytes` (the GPU budget as
  in `memory` of `GET /host/status`; missing without a supported graphics card), `ranges.gpu_memory_budget_percent`
  (`{ min: 25, max: 90, step: 5 }`, or missing) and `loaded_models` (the same list as in `GET /host/status`).

### `GET /host/models/loaded` (multi-model residency pool)

Read-only: the GPU budget and the models resident now, in one small answer. Open to apps on this PC, to tool tokens
and to paired devices without any extra capability, like `GET /host/status`; it carries ids, names, states and byte
counts only (never prompts or file paths). Listed as `"models.loaded"` in `endpoints` of `GET /host/capabilities`.
```json
{
  "gpu_budget_percent": 70, "vram_budget_bytes": 6012954214, "vram_effective_total_bytes": 8589934592,
  "vram_planned_bytes": 4831838208, "ram_limit_bytes": 27487790694, "ram_planned_bytes": 0,
  "is_unified_memory": false, "gpu_budget_enforced": false,
  "loaded_models": [
    { "slot": "chat", "model_id": "qwen3-4b-q4km", "display_name": "Qwen3 4B", "kind": "chat", "state": "ready",
      "vram_bytes": 4294967296, "ram_bytes": 0, "loaded_since": "2026-12-07T15:00:00Z",
      "last_used_at": "2026-12-07T15:24:10Z", "active_requests": 0, "pinned": false }
  ]
}
```
- `gpu_budget_percent`, `vram_budget_bytes` and `vram_effective_total_bytes` are missing without a supported graphics
  card. `vram_effective_total_bytes` is the GPU-visible memory the budget is a share of (on unified memory: dedicated
  plus shared, at most the RAM size).
- Only `GET` exists; the budget and unloading are admin-pipe actions (section 10).

### Model negotiation (`POST /host/models/negotiate`, leases)

Ask for what a task needs, not for a model name; the host picks the model, loads it and keeps it loaded while the app
holds a lease. Spec: `docs/specs/model-negotiation.md`; design notes: `docs/design/model-negotiation-core.md`. Listed as
`"models.negotiate"` and `"models.leases"` in `endpoints` of `GET /host/capabilities`. Every route needs a token;
tool tokens are refused. A paired device also needs Model control and the capability of the kind it asks for. Every
negotiation and lease belongs to the app (and device) that made it: another caller's id answers `not_found`.

`POST /host/models/negotiate`
```json
{ "task": "summarize", "kind": "chat", "min_context": 32000, "needs": ["tools", "json_schema"],
  "quality": "balanced", "max_wait_sec": 60, "priority": "interactive", "preferred_model_id": null, "lease_ttl_sec": 300 }
```
- All fields are optional. `kind` follows from `task` when missing (`embeddings` -> embedding, `speech` -> voice,
  otherwise chat); `vision-qa` adds the `vision` need. `needs` are hard: `vision`, `tools`, `json_schema`,
  `reasoning`, `streaming`, `embeddings`. `quality` is `best`, `balanced` (default) or `fast`. `max_wait_sec`
  defaults to 60 (at most 3600); `0` means "only what can be had now" and never offers a download. `priority` is
  `interactive` or `batch` (the `X-Portal-Priority: batch` header counts too). `lease_ttl_sec` is 30..1800.
- Ranking: `best` = highest quality; `fast` = loaded now first, then shortest time to ready; `balanced` = quality and
  speed together, preferring loaded and installed models. Under `balanced` an installed model within 15 % of the best
  downloadable model's quality wins over the download.

Answer (`200`, or `202` while `loading`, `queued` or `downloading`):
```json
{ "negotiation_id": "neg_8f21...", "state": "needs-download",
  "model": { "model_id": "qwen3-32b-q4km", "display_name": "Qwen3 32B", "kind": "chat", "context_tokens": 32768,
             "capabilities": ["json_schema", "tools"], "estimated_tps": 28.4 },
  "eta_sec": 0, "memory_impact": { "vram_bytes": 20401094656, "ram_bytes": 0, "gpu_budget_percent_after": 62 },
  "would_unload": [ { "slot": "chat.2", "model_id": "qwen3-14b-q4km", "display_name": "Qwen3 14B", "vram_bytes": 11811160064 } ],
  "download": { "model_id": "qwen3-32b-q4km", "display_name": "Qwen3 32B", "bytes_total": 20401094656,
                "size_display": "19.0 GB", "licence_spdx": "Apache-2.0", "licence_url": "https://...", "commercial_ok": true,
                "click_through_required": false, "suggested_prompt": "This needs Qwen3 32B (19.0 GB, Apache-2.0). Download it?",
                "consent_token": "cns_...", "consent_expires_at": "2026-12-11T10:15:00Z" },
  "alternative_installed": { "model_id": "qwen3-14b-q4km", "display_name": "Qwen3 14B", "context_tokens": 32768 },
  "expires_at": "2026-12-11T10:30:00Z" }
```
- `state`: `ready` (with `lease`), `loading`, `queued` (with `queue_position`), `needs-download` (with `download`),
  `needs-consent` (with `consent`: the licence must be accepted in the app first), `downloading` (with `bytes_done`),
  `refused` (with `refusal`), `failed` or `cancelled`.
- `refusal`: `{ reason, message, suggested_actions, free_bytes?, needed_bytes?, min_free_bytes?, pinned_models? }`.
  Reasons: `low_disk`, `licence_disallowed_in_store`, `exceeds_size_cap`, `no_matching_model`, `insufficient_memory`,
  `pinned_conflict`, `active_lease_conflict`, `host_busy_gaming`, `app_paused`, `remote_not_granted`,
  `needs_download_on_host`, `offline_catalogue_unavailable`, `engine_missing`, `load_failed`, `download_failed`.
- The host never starts a download by itself for this call. The download size and licence come from the signed model
  list only. Answers carry ids, names, sizes and states: never prompts or file paths.
- Paired devices get installed models only; a model that would need a download answers `refused` with
  `needs_download_on_host`.
- With the host setting "Let apps download models automatically" (off by default), a request from an app on this PC
  starts the download at once when the model is within the optional size cap and its licence needs no click-through;
  a batch request over the cap is refused with `exceeds_size_cap`.

`GET /host/models/negotiate/{id}` reads the negotiation and moves it on (poll it about once a second).
`DELETE /host/models/negotiate/{id}` cancels it, pauses a download it started (the parts stay for a later resume)
and ends its lease.

`POST /host/models/negotiate/{id}/download` (apps on this PC only; devices get `access_denied`)
```json
{ "model_id": "qwen3-32b-q4km", "consent_token": "cns_...", "user_consented": true, "licence_accepted": false }
```
Send it only after the user agreed in the app. The token belongs to this negotiation, this model and this app, is good
for 15 minutes and works once: `invalid_request` for another model, a used or unknown token; `consent_required`
when `user_consented` is false, the licence needs acceptance and `licence_accepted` is false, or the token expired.
The host checks the disk and the licence again, then starts the download with its own downloader and answers
`downloading`; when it is complete the model is loaded and the negotiation becomes `ready`.

Leases: a `ready` answer holds `lease: { lease_id, model_id, slot, priority, expires_at, heartbeat_interval_sec,
ttl_sec }`. While a lease lives, the host does not unload the model when idle and no device or app replaces it.
- `POST /host/models/leases/{id}/heartbeat` renews it (every `heartbeat_interval_sec`, a third of the lifetime) and
  answers the lease; `not_found` once it ended.
- `DELETE /host/models/leases/{id}` ends it (`204`). `GET /host/models/leases` answers `{ "leases": [...] }`, the
  caller's own.
- Leases also end without heartbeats, when the app is paused or loses access, when a device loses Model control, and
  when the PC owner unloads the model.

### `GET /host/health` (host 1.0.3)
Whether the host is working, in plain words, with a fix name where the host's own window has one. Needs a token.
Check for `"health"` in `endpoints` first. Read-only: it changes nothing and starts no engine.
```json
{
  "status": "warn",
  "needs_attention": 1,
  "checks": [
    { "id": "service", "status": "ok", "title": "Host service", "detail": "Portal AI Host is running and apps can connect." },
    { "id": "graphics", "status": "warn", "title": "Graphics card",
      "detail": "No supported graphics card was found, so models run on the processor. That works, but replies are slower." },
    { "id": "model", "status": "fail", "title": "Chat model", "detail": "...", "fix_action": "check_files", "fix_target": "chat-14b" }
  ]
}
```
- `status` is the worst check: `ok`, `warn` or `fail`. `needs_attention` counts the checks that are not `ok`.
- Each check has `id`, `status`, `title` and `detail` (one or two sentences meant for the user), and sometimes
  `fix_action` and `fix_target`. Clients ignore ids and fix names they do not know.
- Checks, in order: `service` (the API is listening), `engine_files` (the engine program files are there; fails
  without the processor build, warns without the graphics build), `graphics` (warns, never fails, when the model runs on
  the processor only), `model` (the active chat model: fails when a file check marked it damaged, when its files are
  gone, or when its engine failed to start), `disk` (the models drive: warns under 2 GB free, fails under 256 MB),
  `memory` (fails when the chat model does not fit the memory limit; the same fit words as `/host/performance`),
  `ease_off` (warns while the host is easing off, with the reason) and `memory_cap` (warns when an engine had to
  start without the memory cap).
- `fix_action` is one of `load_model`, `restart_engine`, `check_files` (`fix_target` is the model id),
  `open_performance` (`fix_target` is the `portal-ai-host:settings/performance` link) or `open_models`. Each names an
  operation the host's window already has; none deletes or overwrites a file. Apps do not run fixes over HTTP: they
  can show the `detail` and open the host's window with the link.

### `POST /host/ease-off` and `DELETE /host/ease-off` (host 1.0.3)
An app doing live, time-critical work (for example live dictation) asks the host to ease off batch work meanwhile.
Needs a token. Check for `"ease-off"` in `endpoints` first.
```json
{ "reason": "live_audio", "ttl_ms": 30000, "reserved_bytes": 1073741824 }
```
- `ttl_ms` is required (1000 to 120000, clamped). The request ends on its own when the time passes, so **renew it**
  (send it again) while the work goes on, for example every `ttl_ms / 2`. `DELETE /host/ease-off` ends it at once.
- `reason` is a short label of letters, digits, `_` and `-` (longer or other characters are dropped). It is never
  shown with any content.
- `reserved_bytes` (optional) is memory the app's own models hold; the host plans around it while the request lasts.
- Each app has one request. A repeat from the same app replaces its earlier one, and `DELETE` ends only the
  caller's own request (and is not an error when there is none). Both answer `204`. At most 64 apps may hold a
  request; a 65th gets `400 invalid_request`.
- The request only eases off when the `app_busy` rule is on in the host's settings; it is still stored when it is off.
- While it is active `GET /host/performance` reports `eased_off_now: "app_busy"`.

### `GET /v1/models`
OpenAI shape, with extra fields.
```json
{ "object": "list", "data": [
  { "id": "qwen3-30b-a3b-q4km", "object": "model", "owned_by": "portal-ai-host", "kind": "chat",
    "active": true, "loaded": true, "context_tokens": 32768 },
  { "id": "embed-small-q8", "object": "model", "owned_by": "portal-ai-host", "kind": "embedding",
    "active": true, "loaded": false }
] }
```
**Does it fit this PC? (`fits_this_pc`, additive).** Each entry the host lists carries `fits_this_pc` (a string) and,
unless it is `yes`, `fits_this_pc_reason`. Older hosts leave both out; ignore values you do not know (open sets).

| `fits_this_pc` | Meaning |
|---|---|
| `yes` | Comfortably within this PC's memory, with headroom. |
| `tight` | Fits only with part of the model on the processor, with a smaller context, or with little headroom. |
| `no` | The host would refuse to load it (`insufficient_memory`). |
| `unknown` | The hardware or the model's size is not known. Never a guess. |

`fits_this_pc_reason` is a fixed code, never free text: `vram_short`, `ram_short`, `needs_gpu`, `no_hardware_info`,
`size_unknown`, `not_runnable`, `external_app` (open set). The answer uses the same planner that decides loads and typical
free memory (not what happens to be open now), under the memory limits the user set, so it does not flip while the user
works. Models served by another local app (`source: "external"`) are `unknown` with `external_app`.

Rows that already had a boolean `fits_this_pc` (`GET /host/image/models`, `GET /host/video/models`, `GET /host/models`)
keep it unchanged and carry the same information as `fits_this_pc_level` (the values above) and `fits_this_pc_reason`.

**`model` field in requests:**
- Send `"default"` (chat) or `"default-embedding"`.
- An active model's id is also accepted.
- In v1, any other name is served by the active model of the needed kind, and `X-Portal-Model` tells you which.
- Only active models serve requests. The user chooses the active model in the host.
- **Second chat model.** When a paired device with Model control holds a second chat model, `GET /v1/models` lists it
  too (same `kind: "chat"`, `active: true`), and a request that names it by id is served by it. Every other name still
  goes to the PC's own chat model. A device that names an installed model that is not loaded gets it loaded first when
  its grant and the conflict rules allow; otherwise it is served as above.

**Models from other apps on this PC ("Works with").** The user can add apps that already serve models on this PC
(Ollama, LM Studio, Jan, or any OpenAI-compatible server on 127.0.0.1 or ::1) in the host. When the user also allows
your app to use them (per app, off by default), `GET /v1/models` lists their models too, with three extra fields:
```json
{ "id": "ollama/llama3.2:3b", "object": "model", "owned_by": "ollama", "kind": "chat", "active": true,
  "loaded": false, "context_tokens": 131072, "source": "external", "backend": "ollama" }
```
- The id is `<backend>/<the model's id in that app>`. `source` is `external` and `backend` is the backend id; the
  host's own models have neither field.
- A request whose `model` is such an id goes to that app, through the same per-app queue, pause and ease-off as the
  host's own model. Every other name is served as described above.
- The host never falls back to another model: an app that does not answer gives `backend_unavailable` (503, with
  `retry_after_ms`), a model that is no longer listed gives `model_not_found`.
- Only the documented request fields are passed on; the answer comes back in the host's shape (its own response id,
  `model` set to the full id, reasoning always in `reasoning_content`).
- Without the user's permission for your app, these models are not listed and naming one gives
  `external_models_not_allowed` (403). A model whose app is not answering drops out of the list.
- Requests that need `tools`, `json_schema` output, pictures or embeddings are refused with `feature_not_supported`
  (400) unless the app reports that feature for the model (see `chat.external_models[].features` in
  `GET /host/capabilities`).
- Each external model in `GET /v1/models` and in `chat.external_models` has `serves_from`: `this_pc` (a local app runs
  it) or `gateway` (a gateway app such as Open WebUI, which may pass the request on to an online service). A request
  with `X-Portal-Local-Only: 1` for a gateway model is refused with `409 remote_route_refused`. The host's own models
  have no per-model `serves_from`. This is not the `serves_from` field of `GET /host/status`, which says where chat
  requests are answered (`this_pc`, `paired_pc`, `unknown`).

### `GET /host/backends`
Read-only list of the apps the user connected under "Works with":
`{ "enabled": true, "backends": [ { "id", "name", "profile", "port", "enabled", "status", "model_count", "gateway" } ] }`.
`port` is the loopback port; there is no other address and never a key. An app the user has not allowed to use other
apps' models gets `enabled` as set and an empty list. Adding or removing an app is not possible over HTTP: the user does
it in the Host.

`GET /host/status` has a `works_with` block with counts only: `{ "enabled", "configured", "enabled_backends",
"running", "gateway_present" }`.

### `POST /host/warmup`
Body `{ "kind": "chat" }` (or `"embedding"`). It starts loading in the background and returns `202` with
`{ "state": "loading", "load_progress": 0.0 }`. If the model is already loaded, the response is `200` with
`{"state":"loaded"}`. Call it when the user opens a feature that will need the model soon.

### `POST /host/tokenize`
Counts tokens exactly as the active chat model will. Use it to trim chat history to `context_tokens`.

Request (either form):
```json
{ "model": "default", "messages": [ { "role": "system", "content": "..." }, { "role": "user", "content": "..." } ] }
{ "model": "default", "text": "plain text to count" }
```
Response:
```json
{ "tokens": 1534, "context_tokens": 32768 }
```
With `messages`, the count includes the chat template. Like any request, this loads the model if it is not loaded.

### `POST /v1/chat/completions`
OpenAI request shape. **Supported:**
- `messages`: roles `system`, `user`, `assistant` and `tool`. `content` is a string or an array of `{"type":"text"}`
  and `{"type":"image_url"}` parts (pictures: see "Pictures" below).
- `stream` and `stream_options.include_usage`.
- `max_tokens` / `max_completion_tokens`, clamped to `max_output_tokens`.
- `temperature`, `top_p`, `stop`, `seed`, `presence_penalty`, `frequency_penalty`.
- `response_format`: `{"type":"json_object"}`, or `{"type":"json_schema","json_schema":{...}}`, which constrains the
  output to the schema.
- `reasoning_effort`: `none` (the default: no reasoning text, which is fastest), or `low`, `medium` or `high`, which
  switch reasoning on where the model supports it. Reasoning text arrives in `reasoning_content`, separate from
  `content`.
- `tools`, `tool_choice` and `parallel_tool_calls`: see section 7.

**Pictures (vision).** When `chat.features.vision` in `/host/capabilities` is `true`, the loaded model reads pictures. Add a
part `{"type":"image_url","image_url":{"url":"data:image/png;base64,..."}}` to a `user` message (a bare string for
`image_url` is accepted too). Rules, all checked before the engine sees anything:
- Only base64 data URLs of PNG, JPEG, WebP or GIF; the first bytes must match the declared type. Web addresses, `file:`
  URLs and paths are refused (`400 invalid_request`): the host never fetches or opens anything for a caller.
- At most `limits.max_images_per_request` (4) pictures per request and `limits.max_image_bytes` (8 MiB) per picture,
  decoded; more returns `413 request_too_large`.
- A chat request may be up to `limits.max_chat_request_bytes` (48 MiB), because pictures travel as base64. Every other
  endpoint keeps `limits.max_request_bytes`. Over the LAN, chat shares the 4 MiB `max_request_bytes`.
- Pictures are only read. Nothing is stored, changed or written to disk; they live in the request and the engine's memory.
- Pictures in `system`, `assistant` or `tool` messages, or sent to a model that is not vision-capable, return `400
  unsupported_parameter`. Check `features.vision` (or the model's `category` of `vision` in `/host/models`) first.
- A picture uses a few hundred to about a thousand tokens of the context, depending on its size.

Vision models come with a second catalogue file with role `mmproj` (the picture projector); the host passes it to the engine
as `--mmproj` and shows the model under `category: "vision"`.

**Not supported in v1:** `n > 1`, audio content parts, and `logprobs`. These return `400
unsupported_parameter`. Unknown fields are ignored.

**Non-streaming response:** OpenAI shape (`id`, `object: "chat.completion"`, `created`, `model`, `choices[0]
.message`, `finish_reason`, `usage`). `finish_reason` is one of `stop`, `length` or `tool_calls`.

**Streaming (`"stream": true`):**
- Server-Sent Events, `Content-Type: text/event-stream`. Each event is `data: <chat.completion.chunk JSON>`, and the
  stream ends with `data: [DONE]`.
- **Progress comments:** while a request waits in the queue or for a model load, the host sends SSE comment lines at
  least every 5 s. Standard SSE parsers ignore them, but apps may parse them to show "Waiting (2 ahead)..." or
  "Loading model 42 %...":
  ```
  : portal {"event":"queued","position":2}
  : portal {"event":"loading","progress":0.42}
  : portal {"event":"started"}
  ```
- Headers (HTTP 200) are sent as soon as the request is accepted into the queue, so a later failure arrives as an
  in-stream error event (section 5).
- With `stream_options.include_usage`, the last chunk before `[DONE]` carries `usage`.

**Cancellation:**
- Close the connection (for example, cancel the `HttpClient` request). The host removes a queued request, or stops
  generation within about 1 s and frees the slot.
- There is no separate cancel call, and no charge or side effect remains.
- Use this for "Stop" buttons and when the user leaves a screen.

**Timeouts:** set `X-Portal-Deadline-Ms`. When the deadline passes the host ends the request (`504
deadline_exceeded`, or an in-stream error). Set your HTTP client's own timeout slightly longer than the deadline, or
infinite for streams.

### `POST /v1/embeddings`
- **Request:** `{ "model": "default-embedding", "input": "text" | ["text", ...], "encoding_format": "float" |
  "base64" }`. At most `max_batch_inputs` items, each at most `max_input_tokens` tokens. Longer items get `400
  context_length_exceeded`, with the index in `param`.
- **Response:** OpenAI shape. Vectors are L2-normalised.
- **Store `model` with your vectors.** Vectors from different models must never be compared. Re-embed when
  `X-Portal-Model` differs from the stored id.

### Image and video jobs (preview)

Pictures and short clips are made by a separate generation engine (stable-diffusion.cpp, Vulkan or processor build)
that the host starts as its own process for each job. Generation takes seconds to hours, so these routes are an
asynchronous job API, not a streaming call. They need a token like every model route, from this PC or from a paired
device (LAN or relay). A paired device also needs **Model control** from the PC owner, and its allowed-models list
must allow the model; the device's pause, quiet hours, gaming mode and daily request limit apply to `POST`.

| Route | What it does |
|---|---|
| `POST /host/image/jobs`, `POST /host/video/jobs` | Checks and queues a job. `202` with the job (state `queued`) and a `Location` header. |
| `GET /host/{kind}/jobs` | This app's jobs of that kind on this host, newest first (`{ "object": "list", "data": [...] }`). |
| `GET /host/{kind}/jobs/{id}` | State, stage, progress, preview link, plan and result. |
| `DELETE /host/{kind}/jobs/{id}` | Cancels a queued or running job and answers with its state once it has ended (a finished job is returned as it is). |
| `GET /host/{kind}/jobs/{id}/result` | The finished file: `image/png`, or `video/x-msvideo` (MJPEG AVI) for video. `404 not_found` until `succeeded`. |
| `GET /host/{kind}/jobs/{id}/preview` | The latest preview picture (`image/png`) while the job runs, when the engine writes one; otherwise `404 not_found`. |

**What can run:** `/host/status` and `/host/capabilities` carry `"generation": { "image": true, "video": false, "queued": 0, "running": 0 }`.
`image` and `video` are true only when the engine is installed and an available model of that kind is installed;
the counts cover every app on this host. Capabilities then also list the endpoints `image.jobs` and `video.jobs` (and `video.joins` while ffmpeg is installed, and `image.upscales` while the upscale helper and an upscale model are installed — see planned upscale sections below).
`generation.video_features` lists what the installed video models can do (see "Video director modes").
Older hosts leave `generation` out.

To send people to the right place when no model of a kind is installed, open `portal-ai-host:models?category=image`
(or `video`): the host's Models page opens filtered to that category. An unknown category opens the generic page.

`generation.detail` (additive; older hosts leave it out) says why a kind is or is not available:
`"detail": { "image": "ready", "video": "no_model" }`. Values per kind (an open set, ignore unknown ones):
`ready` (engine and a model installed, no job running), `busy` (a job is running now; new jobs still queue),
`no_model` (engine installed, no usable model of that kind) and `no_engine` (the image and video engine is not
installed; both kinds then show `no_engine`). The `image` and `video` booleans keep their meaning: true for `ready` and `busy`.

**Installed models.** `GET /host/image/models` and `GET /host/video/models` (token needed, same rules as the jobs
routes) list the installed models of that kind, the default first. Read-only:

```json
{ "object": "list", "data": [
  { "id": "sd-1.5-q8", "display_name": "Stable Diffusion 1.5", "category": "image", "kind": "image", "family": "sd1.5",
    "size_bytes": 2147483648, "fits_this_pc": true, "runnable": true, "default": true } ] }
```

`id` is what a job's `model` takes. `size_bytes` is the total size of the model's files. `fits_this_pc` is true when a
job with the model's default settings fits this PC's memory budget now (the plan a job uses, not counting other image
or video jobs). `runnable` is false when the engine cannot run the model's family (jobs with it are refused).
`default` marks the model a job uses when it names none. `fits_this_pc_level` and `fits_this_pc_reason` add the
four-level answer described under `GET /v1/models`. An empty `data` means no model of that kind is installed.

`{kind}` is `image` or `video`. A job belongs to the app and device that created it: any other caller gets
`404 not_found`. The host remembers the last 200 finished jobs until it quits; their files stay on disk.

**Request.** Every field but `prompt` is optional. Omitted values come from the model's catalogue defaults, then from
the engine's defaults for the model family.

```json
{ "model": "sd-1.5-q8", "prompt": "a lighthouse at dusk, oil painting", "negative_prompt": "blurry",
  "width": 512, "height": 512, "steps": 20, "seed": 42, "cfg_scale": 7.5, "sampler": "euler_a" }
```

```json
{ "model": "wan2.1-t2v-1.3b", "prompt": "waves on a beach at sunset", "width": 832, "height": 480,
  "frames": 33, "fps": 16, "steps": 20 }
```

- `model`: an installed image or video model id. Omitted: the first installed model of the kind.
- `width`, `height`: 64-2048, multiples of 16. `steps`: 1-150. `cfg_scale`: 0-30. `seed`: omitted or negative picks a
  random seed, which the result reports.
- `frames` (1-241) and `fps` (1-60) are for video only (`400 unsupported_parameter` on an image job).
- `init_image`: base64 PNG or JPEG (a `data:image/png;base64,` prefix is accepted), within `max_request_bytes`, or
  the id of this app's picture upload (`upl_...`, for pictures that do not fit the request limit; another app's id is
  `404 not_found`). Video: the first frame (image to video), only for models that support it. Image: the picture to
  rework (image to image), with `strength` (0-1: how much of it is replaced; omitted is 0.75). Image jobs without a
  `width` and `height` keep the picture's size, rounded down to a multiple of 16.
- `init_upload`: the id (`upl_...`) of this app's finished picture upload, as the start picture of an image job (the same
  as `init_image` with an upload id; on a video job it is the first frame). Send `init_image` or `init_upload`, not both
  (`400 invalid_request`, `param: "init_upload"`). A value that is not an upload id is `400 invalid_request`; an unknown,
  expired or another app's upload is `404 not_found`, `param: "init_upload"`. `GET /host/capabilities` lists
  `generation.init_upload: true` while images can run.
- `inpaint_mode`: `original` (the default and the only value now: pixels outside the mask are kept). Any other value is
  `400 unsupported_parameter`, `param: "inpaint_mode"`. `generation.inpaint: true` says masks are supported; `generation.inpaint_fill: false` says `fill` is not available yet.
- `mask_image` (inpaint; image jobs with an `init_image` or `init_upload` only): a PNG of exactly the same size as `init_image`, base64
  or a picture upload id. White pixels are repainted, black pixels are kept (grey is in between). Without a mask the
  whole picture is reworked by `strength`. A mask on a video job, without `init_image`, as a JPEG or in another size
  is `400 invalid_request` (`param: "mask_image"`).
- Start pictures and masks are PNG or JPEG only (by their first bytes, never by name), 64-4096 pixels per side, at
  most 16 megapixels and 32 MiB; anything else is `400 invalid_request` naming the field. The host only reads them:
  each is copied into the job's own work folder, the engine reads that copy, and the copy is removed with the job. The
  result is always a new file in the host's `images` folder under a unique name; the caller's picture is never
  changed. A picture too big for a request goes through `POST /host/uploads` first.
- `end_image`, `extend_from`, `join_previous` and `reference_images` are video only: see "Video director modes" below.
- `container` (video only): `avi` (default, motion JPEG, what older hosts always return) or `mp4` (H.264, plays
  everywhere). `mp4` needs ffmpeg on the host: the host lists `"video_containers": ["avi", "mp4"]` in `generation`
  while it is there, and answers `400 unsupported_parameter` (`param: "container"`) for `mp4` otherwise. The clip is
  made as an AVI first and then converted (stage `converting`); if the conversion fails the job still succeeds with
  the AVI, so check `result.content_type`. On an image job `container` is `400 unsupported_parameter`.
- `encode` (video with `container: "mp4"`, and joins): how the MP4 is encoded, see "Encode settings" below.

**Job:**

```json
{ "id": "gen_6f1c2a9e4b7d4c0f9a51d3e8b2c47a10", "object": "generation.job", "kind": "video",
  "model": "wan2.1-t2v-1.3b", "state": "running", "stage": "sampling", "progress": 0.42, "step": 9, "steps": 20,
  "created_at": "2026-11-27T14:03:22+00:00", "started_at": "2026-11-27T14:03:25+00:00",
  "preview_url": "/host/video/jobs/gen_6f1c2a9e4b7d4c0f9a51d3e8b2c47a10/preview",
  "plan": { "backend": "vulkan", "gpu_bytes": 4047483904, "cpu_bytes": 6979321856, "on_cpu": ["text_encoder"] } }
```

```json
{ "id": "gen_0c4b8e2f9a1d4c7b8e3f2a1b0c9d8e7f", "object": "generation.job", "kind": "image", "model": "sd-1.5-q8",
  "state": "succeeded", "progress": 1, "created_at": "2026-11-27T14:03:22+00:00",
  "started_at": "2026-11-27T14:03:23+00:00", "finished_at": "2026-11-27T14:03:41+00:00",
  "plan": { "backend": "vulkan", "gpu_bytes": 3221225472, "cpu_bytes": 536870912, "on_cpu": [] },
  "result": { "url": "/host/image/jobs/gen_0c4b8e2f9a1d4c7b8e3f2a1b0c9d8e7f/result", "content_type": "image/png",
              "file_name": "20261127-140322-gen_0c4b8e2f9a1d4c7b8e3f2a1b0c9d8e7f.png", "bytes": 412345,
              "width": 512, "height": 512, "seed": 42 } }
```

- `state`: `queued`, then `running`, then `succeeded`, `failed` or `cancelled`. While queued, `queue_position` (1 is
  next).
- `stage` while running: `loading`, `encoding`, `sampling`, `decoding`, `saving`. `progress` runs from 0 to 1 over the
  whole job and never goes back; `step` and `steps` count the engine's current progress bar.
- `plan`: where the work runs, decided when the job starts. `on_cpu` lists what was moved off the graphics card to
  fit: `text_encoder`, `vae`, `weights` (weights kept in RAM and streamed to the card). Video never falls back to the
  processor unless the PC owner chose processor-only in Settings.
- While a game runs and the PC owner turned on "Pause video jobs while I play" (`pause_media_jobs_while_gaming`, off by
  default), a queued **video** job stays `queued` and carries `paused_reason: "paused_for_game"` until the game has been
  gone for 10 seconds; it then starts by itself. A running video job is never stopped (the engine has no safe point inside
  one clip); it finishes. Image jobs, chat and embeddings are never held. The set of `paused_reason` words is open.
- A failed job has `error`, with the same body as an API error (for example `insufficient_memory`, `engine_error`,
  or `model_not_installed` when the model was removed while the job waited). A job the host ended because it is
  quitting is `cancelled` with `error.code` `host_stopping`.

**Rules:**
- **One job at a time.** Image and video jobs share one engine and one queue (the fair queue, batch class). A job
  waits at most 12 hours. An app may have at most 8 jobs queued or running (`429 queue_full`).
- **Memory.** `POST` refuses at once with `503 insufficient_memory` (`details.needed_bytes`) when the job cannot fit
  this PC even with no other image or video job running. When the job starts it is planned again against the memory
  left, chat and embedding engines included. Its plan is reserved until it ends, so a chat model that loads meanwhile
  sees what is really left. The PC owner's memory, graphics-memory, processor-thread and backend settings apply.
- **Errors at `POST`:** `503 engine_missing` (engine not installed), `404 model_not_installed`,
  `400 unsupported_parameter` (a `model` the engine cannot run, `frames` on an image job, a start picture for a model
  without image to video), `400 invalid_request`, and for paired devices `403 model_control_required` and
  `404 model_not_found`.
- **Files.** Results go to a folder the host owns (`generated\images` and `generated\videos` in the host's data
  folder) under new unique names; nothing is ever overwritten. A job's partial output stays in its own work folder
  until it finishes, and cancel or failure delete only that partial file. Model files are never touched.
- Poll `GET /host/{kind}/jobs/{id}` every 1-2 seconds while a job runs, and less often while it is queued.
- **Jobs across a restart.** Image, video and (planned) image upscale jobs are recorded in the host's data folder at each state
  change. After the host restarts (or crashes), `GET` of a job from before still answers for 24 hours after it ended:
  a finished job keeps its state and result; a job that was **running** is `failed` with `error.code`
  `interrupted_by_restart` (its partial output is kept in `generated\recovered`, never deleted); a job that was
  **queued** is queued again under the same id (also after a quit from the tray), or `failed` with the reason when
  it cannot be (for example `model_not_installed`, or `interrupted_by_restart` when its request held an inline picture
  too large to keep). The request is kept only while the job waits and is dropped once it starts. Video upscales (planned) resume
  from their last finished segment (see "Video upscales (planned)").

### Video backends: this PC or a cloud GPU (personal build, built)

Additive. The Store build never lists or accepts a cloud backend; every request stays on this PC.

| Route / message | Where mapped (`file:line`) | What it does |
|---|---|---|
| `GET /host/capabilities` | `src/Portal.AiHost.Core/Runtime/AiHostRuntime.cs:1740`, wired via `src/PortalAIHost.Service/HostShell.cs:589-595,1901` and `src/Portal.AiHost.Core/Generation/GenerationService.cs:164-172`; served at `src/Portal.AiHost.Server/AiHostServer.cs:266` and `src/Portal.AiHost.Server/LanServer.cs:435` | Populates `video.backends`, `video.spent_this_month_usd` and `video.month_start` (personal build only). |
| `POST /host/video/jobs` (`?dry_run=true`) | `src/PortalAIHost.Service/HostShell.cs:1906` -> `src/Portal.AiHost.Core/Generation/GenerationService.cs:356-369`; served at `src/Portal.AiHost.Server/AiHostServer.cs:266` and `src/Portal.AiHost.Server/LanServer.cs:435,470,479` | Accepts `backend` (`auto`, `local`, `cloud`) and `max_cost_usd`. `?dry_run=true` returns `200` with cost estimate; otherwise queues in `awaiting_confirmation` (`202` + `Location`). |
| `GET /host/video/jobs`, `GET /host/video/jobs/{id}`, `DELETE /host/video/jobs/{id}`, `GET /host/video/jobs/{id}/result`, `GET /host/video/jobs/{id}/preview` | `src/PortalAIHost.Service/HostShell.cs:1906` -> `src/Portal.AiHost.Core/Generation/GenerationService.cs:370,386-392,400-401`; served at `src/Portal.AiHost.Server/AiHostServer.cs:266` and `src/Portal.AiHost.Server/LanServer.cs:435` | Lists, reads, cancels and fetches results/previews of cloud or local video jobs; reports `backend`, `cloud_state`, `cost_so_far_usd`, `estimate_usd`, `confirm_expires_at` and `reason`. |
| `POST /host/video/jobs/{id}/confirm` | `src/PortalAIHost.Service/HostShell.cs:1906` -> `src/Portal.AiHost.Core/Generation/GenerationService.cs:396-397`; served at `src/Portal.AiHost.Server/AiHostServer.cs:266` and `src/Portal.AiHost.Server/LanServer.cs:435` | Always returns `403 confirmation_required_in_host` over HTTP (loopback, LAN and relay). |
| Admin pipe `cloud.confirmations.list`, `cloud.job.confirm`, `cloud.job.decline`, push `event.cloud_confirm_pending` | `src/PortalAIHost.Service/ControlHandler.cs:119-140`, `src/PortalAIHost.Service/HostShell.cs:678,2120-2126` | Host-window-only (`\\.\pipe\PortalAIHost.Control.<UserSID>`) confirmation flow before anything is sent or billed. |
| Admin pipe `cloud.settings.get`, `cloud.settings.save`, `cloud.settings.key.save`, `cloud.settings.key.clear`, `cloud.settings.test` | `src/PortalAIHost.Service/ControlHandler.cs:1067-1088` | Host-window-only cloud render settings, DPAPI-protected API key management, and connection test. |
| Admin pipe `cloud_routing.get`, `cloud_routing.set_policy`, `cloud_routing.set_cap`, `cloud_routing.check_ledger` | `src/PortalAIHost.Service/ControlHandler.cs:236-265` | Host-window-only routing policy (`local_first`, `cloud_first`, `local_only`), shared monthly cloud cap, and spend-record recheck. |

- `GET /host/capabilities` has `video.backends`: a list of `{ id, available, reason, price_per_gpu_second_usd, max_frames, max_side }`. `id` is `local`, `cloud:runpod` or `cloud:fake` (`CloudRenderService.ActiveId` at `src/Portal.AiHost.Core/Cloud/CloudRenderService.cs:158` selects `cloud:fake` when enabled or `PORTALAIHOST_FAKE_CLOUD=1`, else `cloud:runpod`; `cloud:replicate` and `ReplicateProvider` also exist in `src/Portal.AiHost.Core/Cloud/CloudModels.cs:11` and `src/Portal.AiHost.Core/Cloud/ReplicateProvider.cs:17`). `reason` is null while available, else a stable word: `no_model` (`local` only), `disabled`, `no_key`, `no_endpoint`, `cap`, `provider_failing`, `cancel_failed` or `ledger_unavailable` (`src/Portal.AiHost.Core/Cloud/CloudBackendStateModel.cs:91-165`).
- `POST /host/video/jobs` takes `backend` (`auto`, the default, `local` or `cloud`) and `max_cost_usd`. `auto` uses this PC when the job can run there and the cloud when it cannot and the cloud is ready. `local` never leaves the PC. `cloud` needs the cloud to be ready, else the answer names the cause (`feature_disabled`, `backend_unavailable` or `cloud_cap_reached`, each with `details.reason`). A cloud job takes at most `max_frames` frames (241) and `max_side` pixels (1280).
- `?dry_run=true` adds `backend` (the id that would run the job), `estimated_cost_usd` and `cost_basis` (`built_in_rate`: a conservative guess, not a quote). Local estimates carry no cost.
- A job that would pass the per-job cap, the request's `max_cost_usd`, today's cap or the shared monthly cap is refused at submit with `cloud_cap_reached`. A running job that reaches a cap, or waits for a GPU longer than the idle time, is cancelled at the provider.
- A job shows `backend`, `cloud_state` (the provider's own state word), `cost_so_far_usd` and, when it failed or was stopped, `reason`: `no_key`, `no_endpoint`, `cap`, `provider_failed`, `timed_out`, `cancelled`, `cancel_failed`, `confirmation_expired`, `confirmation_stale`, `ledger_unavailable`, `no_workflow` or `disabled` (`src/Portal.AiHost.Contracts/GenerationDtos.cs:681-703`).
- **The owner confirms every cloud job.** A cloud job is created in state `awaiting_confirmation`: nothing has been sent to the provider and nothing is charged. The job shows `estimate_usd` (the price shown to the owner, in US dollars) and `confirm_expires_at` (15 minutes after it was created). The Host window asks the owner to confirm that price via the admin control pipe (`cloud.confirmations.list` / `cloud.job.confirm`); only then does the job go to the provider (state `queued`, then `running`). An app cannot confirm: `POST /host/video/jobs/{id}/confirm` always answers `403` with `error.code` `confirmation_required_in_host`, whatever the token, and the job keeps waiting. If the owner does not confirm in time the job fails with `reason` `confirmation_expired` and costs nothing. `DELETE` on a waiting job cancels it. `backend=auto` may choose the cloud but never skips the confirmation; no setting does. If the provider, price or cap changed after it was shown, the Host window gets `price_changed` with the new figure and the job keeps waiting. The caps (per job, per day, monthly, `max_cost_usd`) are checked again at the moment of confirmation and when the job starts (`confirmation_stale` if they changed). A job still waiting when the Host restarts ends as `interrupted_by_restart` and nothing is sent.
- Poll `GET /host/video/jobs/{id}` and show the state to the user as "waiting for approval on the PC": the wait is the owner's, not a fault.
- The provider key is stored only in its DPAPI-protected form and is never returned, logged or put in an error. Cloud addresses must be https and may only reach the provider's own host; result downloads are validated on every redirect hop (`src/Portal.AiHost.Core/Cloud/CloudGuard.cs`). The result is saved in the Host's own output folder under a unique name.
- A test provider failure can be injected with a prompt word: `[cloud-fail:failed]`, `[cloud-fail:timeout]`, `[cloud-fail:no_output]`, `[cloud-fail:unreachable]`; `[cloud-slow]` makes the run last a minute.

### Video director modes (start and end frames, extend, references)

Extra inputs of `POST /host/video/jobs` for a storyboard or "director" app. Every mode is optional and every output is
a new file. All of them are checked at `POST`, before the job is queued.

**What can be used.** `generation.video_features` in `/host/status` and `/host/capabilities` lists what at least one
installed, runnable video model can do (an open set, ignore unknown ids):

| Id | Meaning | Request fields |
|---|---|---|
| `video.i2v` | Start from a picture (image to video). | `init_image` |
| `video.flf2v` | First and last frame: the clip starts at one picture and ends at another. | `init_image` and `end_image` |
| `video.extend` | Continue a finished clip. Needs an `i2v` model and ffmpeg on the host. | `extend_from`, `join_previous` |
| `video.reference` | Keep a character or object from one or more pictures (VACE models). | `reference_images` |

`GET /host/video/models` adds `features` to each model with the ids that model supports (`video.extend` only while
ffmpeg is installed), and `max_reference_images` (0 when it takes none). Enable a UI control only for the model the
user picked; the list in `generation` is the union over all models. A request a model cannot do is
`400 unsupported_parameter` with `param` naming the field.

```json
{ "object": "list", "data": [
  { "id": "wan2.2-ti2v-5b-q4", "display_name": "Wan 2.2 Text/Picture-to-Video 5B (compact)", "category": "video",
    "kind": "video", "family": "wan", "size_bytes": 8497662272, "fits_this_pc": true, "runnable": true, "default": true,
    "features": ["video.i2v", "video.extend"], "max_reference_images": 0 },
  { "id": "wan2.1-flf2v-14b-q4", "kind": "video", "family": "wan", "features": ["video.flf2v"], "max_reference_images": 0 },
  { "id": "wan2.1-vace-1.3b-q8", "kind": "video", "family": "wan", "features": ["video.reference"], "max_reference_images": 1 } ] }
```

(`display_name`, `category`, sizes and flags are shortened in the last two rows.)

**Picture inputs** (`init_image`, `end_image`, each of `reference_images`) take one of:
- base64 PNG or JPEG (a `data:image/png;base64,` prefix is accepted), counted in `max_request_bytes`; or
- the id of one of this app's finished picture uploads (`"upl_..."`, `POST /host/uploads`, apps on this PC only).
  Use this for a big picture. The upload is copied into the job's own work folder, so it can expire or be deleted
  once the job is queued. Another app's id, an unfinished upload or a video is `404 not_found`.

Every picture must be PNG or JPEG (checked by its first bytes; WebP is `400 invalid_request`) and at most 32 MiB
(`400 invalid_request`, `param` names the field). The host scales a picture to the clip size, so give the clip
`width` and `height` of the same shape as the picture (a different shape is cropped).

**Start picture, image to video**

```json
{ "model": "wan2.2-ti2v-5b-q4", "prompt": "the cat turns its head and blinks", "init_image": "upl_0123...", "frames": 33 }
```

**First and last frame**

```json
{ "model": "wan2.1-flf2v-14b-q4", "prompt": "a glass flower blossoms", "init_image": "<base64>", "end_image": "<base64>" }
```

`end_image` needs `init_image` (`400 invalid_request`). A model that only does first-last-frame (`video.flf2v`
without `video.i2v`) needs both pictures; a start picture alone is `400 unsupported_parameter`.

**Extend a clip**

```json
{ "model": "wan2.2-ti2v-5b-q4", "prompt": "the camera follows her as she walks on", "extend_from": "gen_6f1c...", "join_previous": true }
```

- `extend_from`: the id of one of this app's finished video jobs or joins, or of a finished video upload. The host
  takes the last frame of that clip (ffmpeg) as the start picture, so `init_image` cannot be given as well
  (`400 invalid_request`). An unknown, unfinished or another app's id is `404 not_found`; no ffmpeg is
  `503 engine_missing`; a model without `video.i2v` is `400 unsupported_parameter`.
- `end_image` may be combined with `extend_from` only on a model that has both `video.i2v` and `video.flf2v` (continue
  towards a given last frame); no model shipped with the host has both yet.
- `width` and `height`, when omitted, follow the extended clip (rounded down to a multiple of 16, within the model's
  limit), so the join looks consistent. `fps` and `frames` come from the model as usual; the new part's first frame is
  the extended clip's last picture.
- `join_previous` (default `true`): the result is the old clip followed by the new part, joined with a cut, as an
  MP4 (`result.joined` is `true`). Set `false` to get only the new part, in `container` as usual. The old clip is
  never changed; the joined clip is a new file.
- The job reports `extend_from` (the id given). Chain extensions by passing the new job's id as the next `extend_from`.

**Reference pictures (character consistency)**

```json
{ "model": "wan2.1-vace-1.3b-q8", "prompt": "a red fox runs through a snowy forest", "reference_images": ["<base64>"] }
```

- Only for `video.reference` models; at most `max_reference_images` pictures (1 for the VACE 1.3B model; more is
  `400 invalid_request`, an empty list is ignored).
- A reference model uses the picture as the look of the subject, not as the first frame: `init_image` and
  `extend_from` on such a model are `400 unsupported_parameter`.
- Quality note: a reference keeps the subject recognisable, not identical. Describe the subject in the prompt too.

**Models that bring the modes** (catalogue 4, Models page, category video): Wan 2.2 TI2V 5B (`wan2.2-ti2v-5b-q4`,
`wan2.2-ti2v-5b-q8`): `video.i2v`, `video.extend`. Wan 2.1 first-last-frame 14B (`wan2.1-flf2v-14b-q4`, a 12 GB card
or more): `video.flf2v`. Wan 2.1 VACE 1.3B (`wan2.1-vace-1.3b-q8`, 6 GB or more): `video.reference`, one picture.
Wan 2.1 T2V 1.3B takes text only. Always read `features` instead of matching ids.

**Not available with this engine version:** control video (video to video), several references on one model,
audio-driven clips, and a first-last-frame on the compact 5B model. Ask `features` before showing a control.

**Errors at `POST`** (in addition to the list above): `400 invalid_request` (`param`: `init_image`, `end_image`,
`reference_images[i]`, `extend_from`), `400 unsupported_parameter` (the model cannot do the mode), `404 not_found`
(upload or clip id), `503 engine_missing` (extend without ffmpeg).

### MP4 output, last picture and joins (needs ffmpeg)

The package carries ffmpeg (LGPL build) in `engine\ffmpeg`; H.264 is encoded with the Windows media encoder. Without
it these features report off and nothing else changes: `generation.video_containers` is `["avi"]`,
`generation.video_joins` is false and the endpoint `video.joins` is not listed.

| Route | What it does |
|---|---|
| `GET /host/video/jobs/{id}/last-frame` | The last picture of a finished video job as `image/png` (use it as the `init_image` of the next clip). `404 not_found` until `succeeded`, `503 engine_missing` without ffmpeg. |
| `POST /host/video/joins` | Joins clips into one MP4. `202` with a join job (`object: "generation.join"`, same fields as a job) and a `Location` header. |
| `GET /host/video/joins`, `GET /host/video/joins/{id}` | This app's joins, newest first; one join with `state`, `stage`, `progress` and `result`. |
| `DELETE /host/video/joins/{id}` | Cancels a queued or running join and answers with its state once it has ended. |
| `GET /host/video/joins/{id}/result`, `GET /host/video/joins/{id}/last-frame` | The MP4 (`video/mp4`) and its last picture. |
| `GET /host/media/encoders` | The encoders that passed a test encode on this PC (built; `src/PortalAIHost.Service/HostShell.cs:1906` -> `src/Portal.AiHost.Core/Generation/GenerationService.cs:402` -> `src/Portal.AiHost.Core/Generation/GenerationService.Media.cs:162`; `src/Portal.AiHost.Server/AiHostServer.cs:266`, `src/Portal.AiHost.Server/LanServer.cs:435`). `503 engine_missing` without ffmpeg. |

**Encode settings.** The optional `encode` object of an MP4 video job or a join picks the encoder. Omitted, the
clip is H.264 from the Windows encoder, exactly as before. Fields (all optional):
- `codec`: `h264` (default), `hevc`, `av1` or `auto` (same as `h264`). `vp9` is `400 unsupported_parameter` (it
  needs WebM, which MP4 jobs do not offer, `src/Portal.AiHost.Core/Generation/MediaEncodeResolver.cs:26-29`). A codec this PC cannot encode is `400 unsupported_parameter` too.
- `preset`: `fast`, `balanced` (default) or `best`.
- `mode`: `quality` (default) or `bitrate`. `quality` is 0-100 (higher is better, omitted: the preset's own value);
  `bitrate_kbps` (100-200000) is required, and only allowed, in mode `bitrate` (sending `quality` in `bitrate` mode or
  `bitrate_kbps` in `quality` mode is `400 invalid_request`).
- The host picks the encoder itself: the card's hardware encoder for the codec, then the Windows one, then software
  (`libsvtav1` for AV1). Unknown fields are ignored; a wrong value is `400 invalid_request` with `param`
  (`encode.codec`, `encode.quality`, ...). `encode` needs `container: "mp4"` on a video job (`400 unsupported_parameter`
  otherwise).

**`GET /host/media/encoders` (built):**
- Mapped at `src/Portal.AiHost.Core/Generation/GenerationService.Media.cs:162` (wired by `src/PortalAIHost.Service/HostShell.cs:1906` -> `src/Portal.AiHost.Core/Generation/GenerationService.cs:402`); served at `src/Portal.AiHost.Server/AiHostServer.cs:266` and `src/Portal.AiHost.Server/LanServer.cs:435`; peer-forwardable at `src/Portal.AiHost.Core/Remote/Peers/PeerHostRouter.cs:406`.
- Returns `{ "object": "list", "data": [{ "id": "h264_amf", "codec": "h264", "hardware": true, "vendor": "AMD", "modes": ["quality", "bitrate"] }], "auto": { "h264": "h264_amf", "av1": "libsvtav1" } }` (`vendor` is one of `AMD`, `NVIDIA`, `Intel`, `Windows` or `software`; `auto` lists the highest-ranked passing encoder per probed codec: `h264`, `hevc`, `av1`, and `vp9` if `libvpx-vp9` passes, `src/Portal.AiHost.Core/Generation/MediaEncodeResolver.cs:72-88`).
- On the first call, `EncoderProbe` (`src/Portal.AiHost.Engine/EncoderProbe.cs:12-48`, candidate table in `src/Portal.AiHost.Engine/FfmpegEncoders.cs:26-42`) runs a 0.1 s test encode into the null muxer (5 s timeout per candidate, `src/Portal.AiHost.Engine/FfmpegRunner.cs:26`) for each candidate present in `ffmpeg -encoders`; the passing list is cached for the lifetime of the host process (`src/Portal.AiHost.Engine/FfmpegRunner.cs:91-97`).
- `generation.media_encoders` is `true` and `endpoints` lists `"media.encoders"` (`src/Portal.AiHost.Core/Runtime/AiHostRuntime.cs:836`) while ffmpeg is installed. Classified as `RouteClass.Media` (`src/Portal.AiHost.Core/Api/RouteCapabilities.cs:91-94`): tool tokens require the `images` or `video` scope (`403 tool_scope_denied`, `:159`) and paired devices require the `images` or `video` capability (`403 capability_not_allowed`, `:177`). Without ffmpeg, the route answers `503 engine_missing` (`src/Portal.AiHost.Core/Generation/GenerationService.Media.cs:106-109`).

```json
{ "clips": ["gen_6f1c2a9e4b7d4c0f9a51d3e8b2c47a10", "gen_0a1b2c3d4e5f60718293a4b5c6d7e8f9"],
  "transitions": [{ "kind": "crossfade", "seconds": 0.5 }],
  "audio": [{ "speech_job": "speech_...", "role": "voice", "volume": 1, "start_seconds": 0.5 },
            { "data_base64": "UklGR...", "role": "music", "volume": 0.6 }],
  "duck": true }
```

- `clips` (1-20, in order): each is the **id of a finished video job** of this app (or of a finished join). A file
  name, path, folder, drive or URL is `400 invalid_request`; an unknown id, another app's job or a job without a
  result is `404 not_found`. `param` names the entry (`clips[1]`).
- `transitions`: omitted means cuts. One entry is used between every two clips; otherwise give one per gap (clips
  minus one). `kind` is `cut` or `crossfade`; a crossfade has `seconds` (0.05-5, default 0.5) and is limited to half
  of the shorter clip. Clips are fitted into the size and frame rate of the first clip without stretching.
- `audio` (up to 4 tracks): generated clips carry no sound, so only these tracks are heard. Each has exactly one
  source: `speech_job` (a finished speech job of this app) or `data_base64` (WAV or MP3, small: the request is limited
  to `max_request_bytes`). `role` is `music` (default) or `voice`, `volume` 0-2 (default 1), `start_seconds` the
  offset in the video. With `duck: true` and both roles, the music sinks while the voice speaks. The sound is cut or
  padded to the video's length and fades out over its last half second.
- The result is a **new, uniquely named file** in `generated\videos`; no input clip is changed, moved or deleted. A
  join does not wait in the generation queue: one join runs at a time on the processor, at most 2 are open per app.
  `result.width` and `result.height` are the picture size of the joined file.
- Errors at `POST`: `503 engine_missing` (no ffmpeg), `400 invalid_request`, `404 not_found`, `429 queue_full`, and for
  paired devices `403 model_control_required`.
- MP3 voice samples: when ffmpeg is installed, `voice.sample_formats` includes `"mp3"` and `POST /host/voices` decodes
  the upload through pipes (no temporary file); otherwise MP3 is `unsupported_audio`.

### Uploads (inputs bigger than a JSON body, built)

For a picture, clip or audio file that does not fit in a 4 MiB JSON body. Apps on this PC only in this version: over the LAN or the
relay `POST /host/uploads` answers `404 feature_disabled` (`src/Portal.AiHost.Core/Generation/UploadService.cs:141-145`). Capabilities list the endpoint `"uploads"` (`src/Portal.AiHost.Core/Runtime/AiHostRuntime.cs:841`) and
`limits.max_upload_bytes` (`:821`) while uploads work.

| Route | Where mapped (`file:line`) | What it does |
|---|---|---|
| `POST /host/uploads` | `src/PortalAIHost.Service/HostShell.cs:1827` -> `src/Portal.AiHost.Core/Generation/UploadService.cs:138`; loopback raw-stream bypass `src/Portal.AiHost.Server/AiHostServer.cs:202-222,269-271`; LAN gate `src/Portal.AiHost.Server/LanServer.cs:435,471` | The raw file as the body (no JSON). `Content-Type` is `image/png`, `image/jpeg`, `image/webp`, `video/mp4`, `video/quicktime`, `video/webm`, `video/x-matroska`, or (music and stems sources) `audio/wav` (also `audio/x-wav`, `audio/wave`), `audio/mpeg`, `audio/flac`, `audio/ogg`, `audio/mp4` or `audio/aac`; any other type is `400 unsupported_media`, and an empty body is `400 invalid_request`. Streams to the host's `uploads\` folder under a new unique `upl_<32 hex>` name. `201` with `{ "id": "upl_...", "object": "upload", "bytes", "content_type", "expires_at" }` (audio adds `duration_s`) and a `Location` header (`UploadService.cs:151-152,386-393`). |
| `GET /host/uploads/{id}` | `src/PortalAIHost.Service/HostShell.cs:1827` -> `src/Portal.AiHost.Core/Generation/UploadService.cs:154`; served at `src/Portal.AiHost.Server/AiHostServer.cs:266`, `src/Portal.AiHost.Server/LanServer.cs:435` | The record of one upload (`200` with the same `UploadInfo` JSON shape, no content; `404 not_found` for an unknown, unfinished, expired, or another app's id). |
| `DELETE /host/uploads/{id}` | `src/PortalAIHost.Service/HostShell.cs:1827` -> `src/Portal.AiHost.Core/Generation/UploadService.cs:156`; served at `src/Portal.AiHost.Server/AiHostServer.cs:266`, `src/Portal.AiHost.Server/LanServer.cs:435` | Deletes this app's upload (the host's copy only). `204`. |

- Classified as `RouteClass.Media` (`src/Portal.AiHost.Core/Api/RouteCapabilities.cs:91-94`): tool tokens require the `images` or `video` scope (`403 tool_scope_denied`, `:159`), and paired devices require the `images` or `video` capability (`403 capability_not_allowed`, `:177`).
- A body over `limits.max_upload_bytes` (default 8 GiB, `UploadService.cs:20`) is `413 request_too_large`; a declared `Content-Length` over it is refused before any byte is read (`UploadService.cs:187-190`).
- At most 4 uploads are open per app (`429 queue_full`, `retry_after_ms: 10000`, `UploadService.cs:22,217-220`); delete one to make room.
- Pictures are checked by their first bytes (`UploadService.cs:355-377`). A video is checked with ffprobe in a child process before it is kept: `400 unsupported_media` when it cannot be read, `503 engine_missing` without ffmpeg (`UploadService.cs:192-195,236-243`). A WAV is checked and measured by the host itself; the other audio types must start like their type and are measured with ffprobe (`503 engine_missing` without ffmpeg, `UploadService.cs:197-200,317-353`). Audio uploads are refused for non-local callers with `404 feature_disabled` (`UploadService.cs:181-185`). A refused or cancelled upload leaves no file.
- An upload belongs to the app that made it: another app's id is `404 not_found`. An upload expires 24 hours after it was last used (`UploadService.cs:25`; any job, join, vision call or planned upscale that takes it counts as use). The host removes expired files at start and every 30 minutes (`UploadService.cs:28,453-514`), and only files of its own `upl_` name pattern.
- A join takes an upload id in `clips` like a job id: `{ "clips": ["upl_...", "gen_..."] }`. Only video uploads are clips; a picture is `404 not_found` there.

### Faces (apps on this PC only)

Finds the faces of a picture upload and describes each with an embedding for matching. Everything runs on this PC
(the vision helper `portal-vision.exe` with ONNX Runtime, DirectML or CPU; ffmpeg decodes the picture). Faces are
biometric data: the host never logs boxes, embeddings or paths, never stores them and never sends them anywhere. Over
the LAN or the relay both routes answer `404 feature_disabled`. Capabilities list `faces.analyse` while the helper,
ffmpeg (x64 only) and both face models are installed.

| Route | What it does |
|---|---|
| `GET /host/vision/models` | The vision models on this PC, as a JSON array: `[{ "id", "version", "task", "dim"?, "licence_class", "source", "languages"? }]`. `task` is `face_detect` (finds faces), `face` (embeds an aligned face), `embed` (embeds pictures and texts into one space, below), `caption` or `ocr` (picture captions and text recognition, below; listed only while a model is installed). `licence_class` is `commercial_ok` or `non_commercial`. `source` is `catalogue` (pinned by the host) or `custom` (the owner's own folder, below). |
| `POST /host/faces/analyse` | `{ "upload_id": "upl_...", "model"?: "<face model id>" }`. `200` with `{ "model": { "id", "version", "dim" }, "faces": [ { "box": [x, y, w, h], "score", "landmarks": [[x, y] x 5], "quality", "embedding" } ], "width", "height" }`. |
| `POST /host/faces/embed` | `{ "upload_id": "upl_...", "box": [x, y, w, h], "model"?: "<face model id>" }`. Embeds the ONE face the caller chose. `200` with `{ "model": { "id", "version", "dim" }, "face": { "box", "score", "landmarks", "quality", "embedding" }, "width", "height" }`. |

- The upload must be one of this app's picture uploads (PNG, JPEG or WebP). Another app's id, an unknown or expired id is `404 not_found`; a video upload is `400 unsupported_media`; a malformed id is `400 invalid_request`.
- `width` and `height` are the picture's size with its EXIF orientation applied; `box` and `landmarks` are pixels of that upright picture. Landmarks are right eye, left eye, nose tip, right and left mouth corner (the subject's right is on the picture's left). `score` is the detector's (faces under 0.7 are left out; at most 64 faces, best first).
- `embedding` is base64 of `dim` little-endian float32 values, L2-normalised: the cosine similarity of two faces is their dot product. For SFace (`sface-2021dec`, `dim` 128) OpenCV suggests 0.363 as the same-person threshold.
- `quality` (0-1) is a weighted geometric mean: detector score `((score - 0.6) / 0.4)^0.2` x face size `((shorter side in pixels - 24) / 72)^0.3` x sharpness `(v / (v + 100))^0.25` (v: variance of the Laplacian of the aligned 112 x 112 grey face) x frontal `(1 - max(yaw, pitch))^0.25` (yaw: nose offset from the eye midpoint over half the eye distance; pitch: how far the nose depth below the eye line, over the mouth depth, is from 0.49, over 0.35), each part clamped to 0-1. Below about 0.3 a face is usually too small, blurred or turned to match reliably.
- The picture is decoded at most 1280 pixels on its longer side for alignment and fitted into the detector's 640 x 640 input, so a face smaller than about 2% of the picture's longer side may be missed.
- One analysis runs at a time and two more may wait; the next is `429 queue_full` with `retry_after_ms` (and `Retry-After`). Send one request at a time per app and retry after the given time.
- Errors: `400 decode_failed` (damaged picture: skip it), `413 request_too_large` (a file over 256 MiB or a picture over 150 megapixels), `404 model_not_installed` (no face model, or the named `model` is not installed; `param` is `model`), `400 unsupported_parameter` (a custom model that does not take a 112 x 112 face), `503 engine_missing` (no helper or no ffmpeg on this PC, for example on Arm64), `500 engine_error` (retry once).
- `POST /host/faces/embed`: the same rules as analyse (apps on this PC only: over the LAN or the relay `404 feature_disabled` before the body is read; tool tokens are refused; an upload of this app only; the same face model, licence rules, queue and `429 queue_full`; `model_not_installed` when no face model is installed). `box` is four finite numbers in pixels of the upright picture (the same coordinates `analyse` returns), width and height above 0, inside the picture with a small tolerance (the larger of 2 pixels and 1% of the longer side); anything else is `400 invalid_request` with `param` `box`. The host finds the faces as `analyse` does and embeds the detected face whose box overlaps the requested one the most, with an intersection over union of at least 0.5. `face` is that detected face (its own `box`, `score`, `landmarks`, `quality` and `embedding`, encoded as in analyse), so the caller can see what was embedded. When no detected face overlaps enough the answer is `404 face_not_found` (`param` `box`): the host never embeds another face. A picture with several faces costs the same as an analysis, since detection runs on the whole picture.
- Custom models: the PC's owner may set the environment variable `PORTAL_CUSTOM_MODELS` to a folder. Each subfolder holds a `model.json` (`{ "id", "version", "task": "face" | "embed", "dim", "licence_class", "file"?, "languages"? }`, no other keys) and one `.onnx` file inside that subfolder. Entries that do not pass the checks are skipped. A custom `face` model takes the same aligned 112 x 112 RGB face (NCHW float 0-255) as SFace and is used with `"model": "<its id>"`. Custom models are never copied, shipped or listed in the catalogue.

### Embeddings of pictures and texts (apps on this PC only)

`POST /host/vision/embed` turns pictures and texts into vectors of one shared space, for search by meaning ("dog on a
beach" finds the pictures) and for finding similar pictures. Everything runs on this PC (the vision helper with ONNX
Runtime, DirectML or CPU; ffmpeg decodes the pictures); texts and pictures are never logged, stored or sent anywhere.
The input is only the caller's own picture uploads (`upl_...`), never a path. Over the LAN or the relay the route answers
`404 feature_disabled`. Capabilities list `vision.embed` while the helper, ffmpeg (x64 only) and the embedding model are
installed.

```
POST /host/vision/embed
{ "model"?: "<embedding model id>", "items": [ { "upload_id": "upl_..." } | { "text": "a dog on a beach" }, ... ] }

200 { "model": { "id": "siglip2-base-p16-224", "version": "1", "dim": 768 },
      "vectors": [ { "index": 0, "embedding": "<base64>" }, ... ] }
```

- `items` holds 1 to 32 entries, each with exactly one of `upload_id` and `text` (a text is 1 to 2000 characters; the model reads its first 63 tokens). More than 32 items, an item with both or neither, or an empty or malformed one is `400 invalid_request` (`param` names the item, for example `items[3]`). `vectors` has one entry per item, in order; `index` is the item's position.
- `embedding` is base64 of `dim` little-endian float32 values, L2-normalised, as for faces: the cosine similarity of two vectors is their dot product. A picture vector and a text vector of one model share one space: rank pictures by the dot product with the vector of the search text. Never compare vectors of different `model` ids or `version`s: store the model id and version beside each vector and embed again when they change. Raw similarities are small (about 0.05 to 0.15 for a picture and a matching text, higher between texts): rank by them, do not apply a fixed threshold.
- The built-in model is SigLIP 2 base (patch 16, 224 px; `siglip2-base-p16-224`, version `1`, `dim` 768, Apache-2.0, `licence_class` `commercial_ok`; about 690 MB on disk). It was trained on multilingual data, with the most on English: texts in other languages work, with less accuracy. Texts are lower-cased and trimmed by the host before they are read, as the model was trained.
- A picture is squashed whole (no crop) to 224 x 224. It is decoded at most 1024 pixels on its longer side (the EXIF orientation is applied), then resized with the bilinear filter of the Pillow library and normalised as the model's reference code does. A stored picture of any shape works; a very thin one loses detail.
- The upload must be one of this app's picture uploads (PNG, JPEG or WebP). Another app's id, an unknown or expired id is `404 not_found`; a video upload is `400 unsupported_media`; a malformed id is `400 invalid_request` (these are checked for every item before any work starts, and `param` is `items[i].upload_id`).
- A damaged picture fails the whole request with `400 decode_failed` and `param` `items[i].upload_id` (a file over 256 MiB or a picture over 150 megapixels: `413 request_too_large`, same `param`): drop that item and send the rest again. Other errors: `404 model_not_installed` (no embedding model, or the named `model` is not installed; `param` is `model`), `400 unsupported_parameter` (a custom `embed` model, which this host cannot run), `503 engine_missing` (no helper, or pictures without ffmpeg; for example on Arm64), `500 engine_error` (retry once).
- One request runs at a time (faces and embeddings share the line) and two more may wait; the next is `429 queue_full` with `retry_after_ms` (and `Retry-After`). Send one request at a time per app. Speed (measured on a 12-core PC with a mid-range graphics card): the picture tower alone takes about 25 ms per picture on DirectML and about 220 ms on the CPU; with decoding (ffmpeg, three pictures at a time, below-normal priority) a batch of 32 pictures of 2 megapixels takes about 3 to 7 seconds on the CPU and 2 to 7 seconds on DirectML, depending on how busy the PC is. A text takes about 15 ms. The first call after a few idle minutes also loads the models (2 to 5 seconds). The models are freed after 3 idle minutes.
- The picture tower runs in float32. The text tower is the 8-bit export (a third of the disk space, used only for short queries): a text vector differs from the full-precision one by a cosine similarity of 0.95 to 0.99, which changes the order of search results very little (rank correlation 0.97 against the full-precision pair on test pictures). Vectors can differ in the last digits between a batch of one and a batch of eight, and between DirectML and the CPU (cosine above 0.999): compare by similarity, never by equality.

### Picture captions and text recognition (apps on this PC only)

`POST /host/vision/caption` describes a picture in words and `POST /host/vision/ocr` reads the text in a picture, for a
media library (search by what is in a picture, search inside scans). Everything runs on this PC; pictures and the
texts that come out are never logged, stored or sent anywhere. The input is only the caller's own picture uploads
(`upl_...`), never a path. Over the LAN or the relay both routes answer `404 feature_disabled`, before the body is read;
a tool token is refused with `403 tool_scope_denied`. **This Host version ships the contract with no model**: until a
model is installed both routes answer `404 model_not_installed` (message "No caption model is installed on this PC." or
"No OCR model is installed on this PC.") after the upload checks, and capabilities report `available: false`.

```
POST /host/vision/caption
{ "upload_id": "upl_...", "style"?: "short" | "detailed", "language"?: "en", "model"?: "<caption model id>" }
200 { "model": { "id": "...", "version": "..." }, "text": "A dog on a beach." }

POST /host/vision/ocr
{ "upload_id": "upl_...", "languages"?: ["en", "de"], "model"?: "<ocr model id>" }
200 { "model": { "id": "...", "version": "..." }, "text": "Invoice 42
Total 9.99",
      "lines"?: [ { "text": "Invoice 42", "box": [x, y, w, h] }, ... ] }
```

- `style` is `short` (one sentence; the default) or `detailed` (a few sentences); anything else is `400 invalid_request`
  (`param` `style`). `language` is a language tag (`en`, `de-DE`; letters and digits in groups of up to 8 joined by
  dashes, at most 35 characters; `param` `language`): a model that cannot write that language answers in its own, so show
  the caption as given. `languages` of an OCR request is a hint of up to 8 such tags (`400 invalid_request`, `param`
  `languages` or `languages[i]`). `model` is an id from `GET /host/vision/models` (1 to 64 characters).
- `text` of a caption is plain text of at most 4000 characters. `text` of an OCR answer is all text in reading order, lines
  joined by a line feed, at most 100000 characters. `lines` (at most 2000, each text at most 2000 characters) is present
  only when the model gives line boxes; `box` is x, y, width, height in pixels of the upright picture (EXIF orientation
  applied), as for faces. The host removes control characters, invisible direction marks and zero-width characters from
  every text and replaces broken characters with U+FFFD, so a text is safe to show and to store. A line whose cleaned text
  is empty or whose box is not four finite numbers is left out.
- The upload must be one of this app's picture uploads (PNG, JPEG or WebP). Another app's id, an unknown or expired id is
  `404 not_found`; a video upload is `400 unsupported_media`; a malformed id is `400 invalid_request` (`param` `upload_id`).
- One request of any vision route (faces, embeddings, captions, text) runs at a time and two more may wait; the next is
  `429 queue_full` with `retry_after_ms` (and `Retry-After`). Pause, ease-off and the app grant apply as to every route.
- Error codes, in the names of this API (the media-library request calls the same conditions `model_missing`,
  `unsupported_format`, `too_large`, `decode_failed`, `busy` and `unavailable`):

  | Condition | Status and code |
  |---|---|
  | No model installed, or the named `model` is not (`param` `model`) | `404 model_not_installed` |
  | A video upload, or a file that is not a picture | `400 unsupported_media` |
  | A file over 256 MiB or a picture over 150 megapixels | `413 request_too_large` |
  | A damaged picture | `400 decode_failed` (skip the file) |
  | The line is full | `429 queue_full` with `retry_after_ms` |
  | No helper on this PC (for example Arm64), or the helper did not start | `503 engine_missing` |
  | The model failed or gave no text | `500 engine_error` (retry once) |

- Capabilities: `GET /host/capabilities` has a `vision` object (additive; an older Host leaves it out, and so does
  every answer to a paired device):

  ```json
  { "vision": { "caption": { "available": false, "detail": "no_model", "models": [] },
                "ocr":     { "available": true,  "detail": "ready",
                             "models": [ { "id": "...", "version": "...", "task": "ocr", "licence_class": "commercial_ok",
                                           "source": "catalogue", "languages": ["en", "de"] } ] } } }
  ```

  `detail` is `ready` or `no_model` (an open set: any other value means not available). `endpoints` lists `vision.caption`
  and `vision.ocr` only while the part is available. `GET /host/vision/models` lists the models with `task` `caption` or
  `ocr` and a `licence_class`; with no model it lists none of them. The Store package lists only `commercial_ok`
  caption and OCR models (docs/design/vision-endpoints.md).

### Image upscales (planned)

Status: **planned** (routes exist in code at `src/PortalAIHost.Service/HostShell.cs:1906` -> `src/Portal.AiHost.Core/Generation/GenerationService.cs:405` -> `src/Portal.AiHost.Core/Generation/GenerationService.Upscale.cs:365-391`, served at `src/Portal.AiHost.Server/AiHostServer.cs:266` and `src/Portal.AiHost.Server/LanServer.cs:435,471,480`; end-to-end packaging, Best add-on and UI workflows are not yet complete).

`POST /host/image/upscales` upscales a picture of this app. Listed as `image.upscales` in `/host/capabilities` while an
upscale model and the helper (`engine\upscale\portal-upscale.exe`) are installed. The new picture is published as a new
file under a unique name; the input is never changed.

| Route | What it does |
|---|---|
| `POST /host/image/upscales` | Queues. `202` with the job (`object: "generation.upscale"`) and `Location`. |
| `POST /host/image/upscales/estimate` | Same body; returns the estimate without queueing. |
| `GET /host/image/upscales`, `GET /host/image/upscales/{id}` | This app's upscales, newest first; one upscale. |
| `DELETE /host/image/upscales/{id}` | Cancels and removes the partial file; answers once ended. |
| `GET /host/image/upscales/{id}/result` | The finished PNG (`404 not_found` until `succeeded`). |

**Capabilities:** `/host/status` and `/host/capabilities` include `generation.upscale`:

```json
{
  "image": true,
  "detail": "ready",
  "tiers": { "fast": "ready", "balanced": "ready", "best": "needs_download" }
}
```

- `detail` is `ready`, `no_model` (no `.onnx` file in the upscale models folder) or `no_engine` (`portal-upscale.exe`
  not installed). Each tier carries the same values, with `best` showing `needs_download` until the Best add-on is
  installed.
- `endpoints` includes `image.upscales` only while `generation.upscale.image` is `true`.

**Request:**

```json
{
  "source": { "job": "gen_..." },
  "tier": "balanced",
  "scale": 2,
  "device": "auto"
}
```

- `source` is exactly one id: `{ "job": "gen_..." }` (this app's finished image job) or `{ "upload": "upl_..." }`
  (this app's picture upload). A path, folder or URL is `400 invalid_request`; another app's id is `404 not_found`.
- `tier`: `fast`, `balanced` (default) or `best` (only while the Best add-on is installed). `scale`: `2` (default) or `4`.
  `device`: `auto` (default), `gpu` or `cpu`. Anything else is `400 unsupported_parameter` with `param`.
- A GPU upscale runs one at a time; a CPU upscale runs in its own lane and never blocks the GPU one.
- At most 8 open upscales per app (`429 queue_full` with `retry_after_ms`).
- Paired devices need Model control (`403 model_control_required` without it).
- No model or no helper: `503 engine_missing`. Host shutting down: `503 host_stopping`.

**Estimate response** (`200`):

```json
{
  "tier": "balanced",
  "device": "gpu",
  "available": true,
  "seconds_per_image": 4.2,
  "warning": "none"
}
```

When `available` is `false`, `reason` is `"no_engine"` or `"no_model"`. `warning` is `none`, `slow` (above 10 seconds
per image) or `very_slow` (above 100 seconds per image). A slow tier is never hidden; clients show the warning and let
the person decide.

**Job response** (`202` on create, `200` on get/cancel) uses the standard generation job shape with
`"object": "generation.upscale"`, `"kind": "image"`, `"stage": "upscaling"` while running, and
`"result": { "url": "/host/image/upscales/{id}/result", "content_type": "image/png", "file_name": "...", "bytes": ... }`
once `succeeded`.

Client library: `GetUpscaleAvailabilityAsync`, `HasImageUpscalesAsync`, `EstimateImageUpscaleAsync`,
`CreateImageUpscaleAsync`, `GetImageUpscaleAsync`, `ListImageUpscalesAsync`, `CancelImageUpscaleAsync`,
`DownloadImageUpscaleResultAsync`, `WaitForImageUpscaleAsync`.

### Which video model fits this PC (`GET /host/video/fit`)

Read-only, needs a token (an app on this PC or a paired device). Answers for the catalogue's video models, not only the
installed ones, so an app can say "this PC can make video with X (6 GB download)" before anything is installed. It
uses the host's own fit check (the planner that refuses loads and fills `fits_this_pc`), so the numbers agree with
`GET /host/video/models` and the Models page. Listed as `"video.fit"` in `endpoints` of `GET /host/capabilities`.

```json
{ "object": "video.fit",
  "hardware": { "gpu_name": "AMD Radeon RX 6600", "vram_bytes": 8573157376, "has_gpu": true },
  "engine": { "present": false, "gpu_build": false, "reason": "engine_missing" },
  "recommended": "wan2.1-t2v-1.3b",
  "models": [
    { "id": "wan2.1-t2v-1.3b", "display_name": "Wan 2.1 Text-to-Video 1.3B", "family": "wan", "quant": "fp16 + Q4_K_M text encoder",
      "licence": "Apache-2.0", "installed": false, "download_size_bytes": 6747264190,
      "download_link": "portal-ai-host:models?category=video",
      "fit": "fits_partial", "fit_reason": "vram_short", "available": false, "unavailable_reason": "engine_missing",
      "est_source": "not_measured", "features": [], "audio_to_video": false } ] }
```

- `fit`: `fits_fully` (all on the card), `fits_partial` (runs, part of the work on the processor or shared memory, slower),
  `too_big` (would not load), `cpu_only` (no usable graphics card), `unknown` (hardware not read yet). An open set: treat
  an unknown value like `unknown`. `fit_reason` is a `fits_this_pc_reason` code and is omitted for `fits_fully`.
- `available`: a job with this model can run on this PC now. When false, `unavailable_reason` is `engine_missing` (the
  local video engine is not installed), `not_verified` (listed in the catalogue but not yet run end to end on a host; do
  not offer it), `coming_soon` (the catalogue marks it unavailable) or `too_big`. Only `wan2.1-t2v-1.3b` is verified
  in this version; the others are always `not_verified`.
- `est_seconds_per_clip` with `est_clip` `{ width, height, frames }` and `est_source: "measured"` come from a real timed run
  and are quoted only for a card of about the size it was timed on (7 to 10 GiB); any other card gets no time and
  `est_source: "not_measured"`: never show a made-up time. Measured so far: `wan2.1-t2v-1.3b` on an AMD Radeon RX 6600
  (8 GB, Vulkan): 832x480, 17 frames (about 1 s at 16 fps), 15 steps = 274 s from a warm start (14.6 s a step plus 45 s
  of picture decoding), peak card memory 7.45 GiB. A 33-frame clip on the same card spills past the card memory and
  needs about 170 s a step (close to an hour), so offer short clips on an 8 GB card.
- `audio_to_video` is false for every model today (no catalogue model makes the picture from a soundtrack).
- `recommended` is the best verified model whose `fit` is `fits_fully` or `fits_partial` (fully first, then quality); null
  when none. It can be set while its `available` is false: look at that model's row before offering it.
- `download_size_bytes` is the full catalogue download. No HTTP call starts a video model download yet: send the user to
  `download_link` (the host's Models page on the video category, started by the host's own downloader, with licence and
  disk checks). Once `installed` is true, pass `id` as `model` of `POST /host/video/jobs`; a job on an unavailable model
  is refused with the same error codes as before (`engine_missing`, `unsupported_model`).
- An older host answers `404 not_found`: treat that as "unknown, use `GET /host/video/models`".

### Cloud spend this month and the cost of a cloud job (personal build, built)

Only a personal build with the cloud backend answers these; a Store build omits them. Money is US dollars; the host's
own ledger is the only source, never a guess from the app's side.

- `GET /host/capabilities` (`src/Portal.AiHost.Core/Runtime/AiHostRuntime.cs:1740`, `src/PortalAIHost.Service/HostShell.cs:589-595,1901`, `src/Portal.AiHost.Core/Generation/GenerationService.cs:164-172`, `src/Portal.AiHost.Server/AiHostServer.cs:266`, `src/Portal.AiHost.Server/LanServer.cs:435`) `video.spent_this_month_usd` and `video.month_start`: what cloud renders cost this UTC month
  so far (the same per-day ledger the day cap uses, so a render that was cancelled or stopped by a cap counts what it
  used) and the first day of that month (`yyyy-MM-01`, UTC). The day cap and the job cap are unchanged.
- `GET /host/video/jobs/{id}` (`src/PortalAIHost.Service/HostShell.cs:1906`, `src/Portal.AiHost.Core/Generation/GenerationService.cs:386-387`, `src/Portal.AiHost.Server/AiHostServer.cs:266`, `src/Portal.AiHost.Server/LanServer.cs:435`) `cost_so_far_usd`: on a cloud job it follows the bill while it runs, and once the job has
  ended (`succeeded`, `failed` or `cancelled`) it is the final cost the host charged for it. There is no separate
  final-cost field.

```json
{ "video": { "backends": [ ... ], "spent_this_month_usd": 1.84, "month_start": "2026-12-01" } }
```

### Video upscales (planned)

Status: **planned** (routes exist in code at `src/PortalAIHost.Service/HostShell.cs:1906` -> `src/Portal.AiHost.Core/Generation/GenerationService.cs:406` -> `src/Portal.AiHost.Core/Generation/GenerationService.UpscaleVideo.cs:574-615`, served at `src/Portal.AiHost.Server/AiHostServer.cs:266` and `src/Portal.AiHost.Server/LanServer.cs:435`; end-to-end packaging, Best tier and UI workflows are not yet complete).

Listed as `video.upscales` (and `generation.upscale.video` is `true`) while ffmpeg, the upscale helper and an
upscale model for a tier are installed. Fast and Balanced tiers only; the Best tier does not run video yet.

| Route | What it does |
|---|---|
| `POST /host/video/upscales` | Queues. `202` with the job (`object: "generation.upscale"`, `kind: "video"`) and `Location`. |
| `POST /host/video/upscales/estimate` | Same body; returns the estimate without queueing. |
| `GET /host/video/upscales`, `GET /host/video/upscales/{id}` | This app's video upscales, newest first; one upscale. |
| `DELETE /host/video/upscales/{id}` | Cancels; answers once ended. A cancelled job's work folder is removed. |
| `POST /host/video/upscales/{id}/resume` | Resumes a `paused` job from its last finished segment (body `{}`). `202` with the job. `409 not_paused` otherwise. |
| `GET /host/video/upscales/{id}/result` | The finished MP4 (Range requests). |

Request: `{ "source": { "upload": "upl_..." } | { "job": "gen_..." }, "tier": "balanced", "scale": 2,
"target_height": 1080, "steady": true, "range": { "start_seconds": 0, "end_seconds": 12.5 }, "audio": "copy",
"device": "auto" }`. (The `encode` object is not read yet: segments use the Host's default H.264 settings.)
- `source` is exactly one id: this app's video upload or finished video job. The source is only ever read.
- `scale` 2, 3 or 4, or `target_height` 720 to 4320 (the model runs at its own scale, the result is resized with
  lanczos). `steady` (default `true`) adds light de-flicker and noise reduction while each segment is encoded.
- `audio`: `copy` (default; AAC, MP3 and AC-3 are copied, any other codec becomes AAC because MP4 cannot hold it),
  `aac` or `none`. A source without sound gives a result without sound. `range` cuts the picture and the sound alike.
- Limits (`400 unsupported_parameter` with `param`): 30 minutes in, 120 frames per second, 4320 lines out.
  A file ffprobe cannot read is `400 invalid_request`.

How it runs. The clip is probed and its frame rate made constant (the average rate), then split into segments of
about 3 seconds (whole frames). Each segment is decoded to frames, upscaled, and encoded on its own (closed GOP); a
state file in the job's folder records every finished segment with its size and SHA-256. After the last segment the
segments are joined by stream copy together with the source's sound into a new file in the Host's `generated\videos\`
folder under a unique name; nothing is ever overwritten.

Jobs are remembered. Each job has a folder `jobs\upscale\<id>` with a small record and its segments. A job that was
queued or running when the Host stopped (quit, crash, restart) continues by itself at the next start; one that was
`paused` stays paused until `resume`. A job whose source clip is gone (an expired upload) ends as `failed` with
`not_found`. The segments are deleted once the result exists.

Resume. A job that was stopped keeps its folder. On `resume` a segment whose
file still matches the state file is skipped, the first missing or changed one is redone, and frames an engine had
already upscaled in the stopped segment are kept. At most one segment of work is lost. Changing the model, scale,
range, rate or encode settings starts the job over.

A failure the person cannot fix by retrying (`invalid_request`, `unsupported_parameter`, `tier_unavailable`,
`model_not_installed`, `not_found`) ends the job as `failed`; any other engine stop pauses it with the work kept
(`paused_reason` is the code, for example `engine_error`).

Gaming pause (opt-in). The PC owner can turn on Settings > Speed > "Pause video jobs while I play" (the Host setting
`pause_media_jobs_while_gaming`, off by default). While it is on and a full-screen program (a game) has been seen for
5 seconds, an upscale that has not started waits, and a running upscale stops when its current segment is finished;
once the program has been gone for 10 seconds the same job continues from its last finished segment. Such a job is
`paused` with `paused_reason` `paused_for_game`; it needs no `resume` call (a `resume` still works and just queues it
again). Nothing is deleted or restarted from the beginning. A Host restart while a job is paused for a game continues it
at the next start like a running one. The set of `paused_reason` words is open: show an unknown one as a plain pause.

Estimate: the answer has `frames`, `seconds_total` and `seconds_per_image` (seconds per frame) beside `warning`.

Job: `state` adds `paused` (with `paused_reason`); `stage` is `probing`, `upscaling`, `encoding`, `joining` or
`saving`; `frames_done`, `frames_total`, `segments_done` and `segments_total` count the work. Errors:
`503 engine_missing`, `404 model_not_installed`, `409 tier_unavailable`, `429 queue_full`.

Client library: `CreateVideoUpscaleAsync`, `EstimateVideoUpscaleAsync`, `GetVideoUpscaleAsync`, `ListVideoUpscalesAsync`,
`CancelVideoUpscaleAsync`, `ResumeVideoUpscaleAsync` and `DownloadVideoUpscaleResultAsync`.

### Music and stems (apps on this PC only, host 1.1)

Music creation (generate, extend, loop) and stem separation. Same PC only in this version: over the LAN or the relay
every route below answers `404 feature_disabled`, and paired devices do not see the `music` and `stems` objects in
capabilities. All routes need a token; a job belongs to the app that made it (another app's id is `404 not_found`).

**What can run.** `GET /host/capabilities` carries two additive objects in `generation` (older hosts leave them out):

```json
"generation": { "image": true, "video": false, "queued": 0, "running": 0,
  "detail": { "image": "ready", "video": "no_model", "music": "no_model", "stems": "no_model" },
  "music": { "available": false, "detail": "no_model", "models": [], "max_duration_s": 240, "formats": [] },
  "stems": { "available": false, "detail": "no_model", "models": [], "max_duration_s": 1200, "formats": [] } }
```

- `detail`: `ready`, `busy` (a job runs; new ones still queue; `available` stays true), `no_model`, `no_engine` (no music
  engine on this PC), `worker_error` (the music engine failed to say what it has; the rest of capabilities is unaffected)
  and later `needs_download`. `detail`, `licence_class`, `kind`, `stage` and output `role` are open
  sets: keep unknown values as strings and treat an unknown `detail` as "not available, show the Host's Models page"
  (`portal-ai-host:models?category=music` or `category=stems`).
- `models` lists `{ id, name, kind, licence_class, max_duration_s, supports }` inside each object. `supports` is a
  dictionary of booleans: music `generate`, `extend`, `loop`, `vocals`, `lyrics`; stems `vocals`, `drums`, `bass`, `other`,
  `piano`, `guitar`. `licence_class` is `commercial_ok` or `non_commercial`; a `non_commercial` model only exists in the
  owner's personal build, and the host never refuses a job because of it.
- `formats` lists the output types this host makes now (`wav`; `flac` and `mp3` once the ffmpeg audio pipeline is in).
  Stems never list `mp3`. Empty while not available.
- The Store build reports `available: false, detail: "no_model"` until a cleared model is installed. That is a calm empty
  state, not an error. A Store install never uses the personal add-on or custom models, whatever is on the PC.
- `endpoints` lists `music.jobs` and `stems.jobs` while each is available.

| Route | What it does |
|---|---|
| `GET /host/music/models` | The music and stems models: `[{ id, name, kind, licence_class, source ("catalogue" or "custom"), max_duration_s, supports, size_bytes, fits_this_pc, default }]`, each kind's default first. |
| `POST /host/music/jobs` | Checks and queues a music job. `202` with the job (`state: "queued"`) and `Location: /host/music/jobs/{id}`. |
| `POST /host/music/jobs/estimate` | The same checks as create; queues nothing and loads no model. `200` with an estimate. |
| `POST /host/stems/jobs` | Checks and queues a stems job. `202` with the job and `Location: /host/stems/jobs/{id}`. |
| `GET /host/{music,stems}/jobs` | `{ "object": "list", "data": [...] }`, newest first, this app's jobs only. |
| `GET /host/{music,stems}/jobs/{id}` | The job. Poll every 1-2 s while running, less often while queued. |
| `DELETE /host/{music,stems}/jobs/{id}` | Cancels a queued or running job and answers once it has ended (a cancelled job reads `cancelled` with no `result` and leaves no file); a finished job is returned unchanged. |
| `GET /host/{music,stems}/jobs/{id}/result/{output_id}` | The file of one output (`out_1`, `out_2`...) with its `content_type`. `404 not_found` until `succeeded`. |
| `GET /host/{music,stems}/jobs/{id}/result` | The first output (`out_1`). |

**Music request:**
`{ kind ("generate" | "extend" | "loop", default generate), prompt, lyrics?, instrumental? (default true), duration_s?
(5-240, default 30; generate only), bpm? (40-220), key? ("C major", "F# minor"), seed?, count? (1-4, default 1; not
extend), source? ({ "upload": "upl_..." }: extend needs one, loop may take one, generate takes none), extend_s? (5-240,
default 30; extend only), bars? (1-32, default 4; loop only), format? ("wav" | "flac" | "mp3", default wav), model? }`.
A loop's length is `bars` x 4 beats at `bpm`; without `bpm` it needs a `source` to take the tempo from. An extend output
is the source plus its continuation as one file. Sources are your own audio uploads (`POST /host/uploads`); no field
takes a path.

**Stems request:** `{ source: { "upload": "upl_..." }, stems? (default ["vocals", "drums", "bass", "other"]; "piano" and
"guitar" need a 6-stem model, which is then picked by default), format? ("wav" | "flac"), model? }`.

**Checks** (each answers `param`):
- `400 invalid_request`: an unknown `kind`, `format` or stem name; a missing `prompt` (generate); `duration_s`, `bpm`,
  `count`, `extend_s` or `bars` out of range; `key` not in the form above; `extend` or a stems job without `source`; a loop
  without `bpm` or `source`.
- `400 unsupported_parameter`: `extend_s` on any kind but extend, `bars` on any kind but loop, `duration_s` on extend or
  loop, `count` over 1 on extend, a `source` on generate; `lyrics` with `instrumental` true (or left out) or on a model
  that cannot sing; a `format` this host does not make now (`formats`), `mp3` on a stems job; a `model` that cannot do the
  kind (`param: "model"`), stems the model cannot make (`param: "stems"`).
- `404 model_not_installed` (`param: "model"`, `details.kind` `music` or `stems`); `400 unsupported_media` (a picture or
  video upload as `source`); `404 not_found` (an unknown or another app's upload); `400 audio_too_long` (`details.max_s`,
  `details.source_s`; 600 s for extend and loop sources, 1200 s for stems); `429 queue_full` (8 open music and stems jobs
  per app, with `retry_after_ms`); `507 insufficient_storage` (free disk below the space this job needs - source copy, work
  files and outputs, with headroom - plus what the other open music and stems jobs on this PC need, plus 1 GB; checked
  again when the job starts, which then fails with the same code);
  `503 engine_missing` (no music engine on this PC, `details.kind`); `503 host_stopping`.

**Job:**
```json
{ "id": "mus_6f1c2a9e4b7d4c0f9a51d3e8b2c47a10", "object": "generation.music", "state": "succeeded", "progress": 1,
  "model": "ace-step-v1", "created_at": "2026-12-06T10:00:00Z", "started_at": "2026-12-06T10:00:01Z",
  "finished_at": "2026-12-06T10:01:30Z", "seed": 7,
  "result": { "outputs": [
    { "id": "out_1", "role": "mix", "url": "/host/music/jobs/mus_6f1c.../result/out_1", "content_type": "audio/wav",
      "duration_s": 30.0, "bytes": 7938044, "file_name": "20261206-100000-mus_6f1c...-mix.wav",
      "path": "C:\\...\\generated\\music\\20261206-100000-mus_6f1c...-mix.wav" } ] } }
```
- `id` is `mus_` (or `stm_`) and 32 hex digits; `object` is `generation.music` or `generation.stems`; `state` is
  `queued`, `running`, `succeeded`, `failed` or `cancelled`; `queue_position` while queued.
- `stage` while running: `loading`, `preparing`, `generating` (music) or `separating` (stems), `encoding`, `saving`.
  `progress` (0-1) never goes back: loading 0-0.10, preparing 0.10-0.15, generating or separating 0.15-0.85 (an equal slice
  per output), encoding 0.85-0.97, saving 0.97-1.
- Additive fields: `started_at`, `finished_at`, `estimated_seconds` (while queued or running), `seed` (music: the seed
  used, so a variation can be repeated) and on each output `file_name` and `path` (the host's own file, for reading on
  this PC; copy it into your own library before relying on it). `plan` (`{ backend, gpu_bytes, cpu_bytes, on_cpu }`)
  comes with the real engine.
- Roles: generate and loop give `mix` for the first output and `variation_2` to `variation_4` for the rest; extend gives
  `mix`; stems give one output per stem asked for, in that order. Outputs are 24-bit WAV with the peak held at -1 dBFS (no
  loudness change); `duration_s` and `bytes` are measured from the written file. Results get new unique file names and
  never replace a file.
- A failed job carries `error: { code, message, type }`: `engine_error` (retry once), `engine_restarting` (retry),
  `engine_blocked_by_windows`, `model_not_installed`, `app_paused`. A job the host cancels because it is quitting reads
  `cancelled` with `error.code` `host_stopping`. The host remembers the last 200 finished jobs until it quits.

**Estimate:**
```json
{ "object": "generation.music.estimate", "model": "ace-step-v1", "estimated_seconds": 95,
  "estimate_source": "hardware", "fits_this_pc": true, "output_bytes": 42336000 }
```

Music and stems jobs share the image and video queue (one heavy job at a time) and wait up to 12 hours.

### Voice: cloning and text to speech (host 1.1)

Make a voice once from a short recording, then read any text with it. The library of voices lives in the host and is
shared by every Portal app on this PC and by paired devices, so a voice made in Voice Portal can be used by AI
Portal or Studio Portal. All routes need a token; paired devices sign requests as everywhere else. If the
`voice` capability says `speech: false` the jobs are refused with `503 no_model`.

**Consent.** Cloning a voice needs a statement of whose voice it is. `consent` is required and must be `own_voice`
(the person using this PC) or `permission` (the speaker agreed). The host stores it with the voice. Apps must ask the
user, never fill it in silently, and must not clone a voice without the speaker's permission.

**`POST /host/voices`** creates a voice. Body (JSON, so at most `max_request_bytes`, about 3 MB of audio):
`{ "name": "Anna", "consent": "own_voice", "sample_base64": "...", "sample_format": "wav" }`. The sample is an MP3 or WAV
file of 3 to 30 seconds of speech (10 to 30 seconds is best); `sample_format` is optional. For long WAV files send
mono 24 kHz, or MP3. The host stores its own converted copy (mono, 24 kHz, 16 bit) under a new unique id and never
keeps or changes the original. Answer `201`: `{ "id": "vc_...", "name", "consent", "created_at", "created_by",
"duration_ms", "sample_rate" }`.

**Sample format.** Send WAV when you can: a client may convert a recording to WAV itself (mono, 16-bit, 24 kHz keeps it
small) and that always works, whatever the host has installed. MP3 through the host is optional: it works only when
`sample_formats` in the capabilities lists `"mp3"`, and otherwise the host answers `unsupported_audio`.

**`GET /host/voices`** answers `{ "voices": [ ... ], "builtin": [ { "id": "af_heart", "name": "Heart (US, female)",
"language": "en-US" } ] }`. The built-in voices are fixed voices that need no sample (empty when that model is not
installed).

**`PATCH /host/voices/{id}`** with `{ "name": "New name" }` renames a voice. **`DELETE /host/voices/{id}`** removes it
(`204`). Both are allowed for the app that made the voice and for apps on the host PC; a paired device can change only its
own voices (`403 access_denied` otherwise).

**`POST /host/speech/jobs`** starts reading. Body: `{ "voice_id": "vc_..." | "builtin_voice": "af_heart", "text": "...",
"speed": 1.0, "format": "wav" }`. Send exactly one of `voice_id` and `builtin_voice`. `speed` is 0.5 to 2.0 (default 1);
`text` is at most `max_text_chars`. Answer `202` with the job: `{ "id": "sp_...", "status": "queued", "progress": 0,
"created_at", "estimated_seconds" }`. Jobs run one at a time; each app may have `max_jobs_per_app` waiting or running
(`429 queue_full`).

**Limits and estimates.** The host sets the voice limits from the PC that generates the speech, so show these values
instead of hard-coding your own. Three tiers: low (4 cores or fewer, or under 8 GB RAM) 15,000 characters and 4 jobs per
app; mid 20,000 and 8; high (12 cores or more and 32 GB or more) 40,000 and 12. `max_sample_seconds` is 30 on every PC
because it is what the model needs, not what the hardware can do (a sample must be at least 3 seconds). A sample is sent
base64 encoded inside the 4 MB request cap, so 30 seconds fits as a mono 24 kHz 16-bit WAV (about 1.4 MB, 1.9 MB encoded);
a stereo 48 kHz WAV of the same length does not. `seconds_per_1000_chars` (built-in voices) and
`seconds_per_1000_chars_cloned` say how long reading takes. `estimate_source` and `estimate_source_cloned` are
`"hardware"` (a rough default for the PC's tier) until the host has timed a few jobs, then `"measured"` (the median of the
last 20 completed jobs, kept across restarts). `estimated_seconds` on a job is the rough time left until it is done,
including the jobs ahead of it; it is present only while the job is queued or running.

**`GET /host/speech/jobs/{id}`** returns `status` (`queued`, `running`, `completed`, `failed`, `cancelled`), `progress`
(0 to 1), `queue_position` and `estimated_seconds` while queued (or running), and when completed `result`: `{ "format": "wav", "file_name", "bytes",
"duration_ms", "sample_rate", "path" }`. `path` is the file on the host PC and is set only for apps on that PC; every app
can fetch the audio itself with **`GET /host/speech/jobs/{id}/audio`** (`audio/wav`). A failed job has
`error: { "code", "message" }`. Jobs are visible only to the app that made them.

**`DELETE /host/speech/jobs/{id}`** cancels a queued or running job and returns it with status `cancelled`; a finished
job is returned unchanged. The result file is never deleted by the host.

Result files are written to the host's own output folder under a unique name (`speech-<time>-<job id>.wav`) and never
overwrite another file. Every file the host makes carries a WAV `LIST/INFO` comment `Made with Portal` (and software
`Portal AI Host`); keep it when you pass the audio on, and tell listeners that the voice is generated.

**Output formats.** WAV (16-bit mono, 24 kHz) only. MP3 output is not offered yet; the capability's `formats` list will say
when it is.

### Speech to text (host 1.1)

**`POST /v1/audio/transcriptions`** turns a recording into text, on this PC, with Whisper base.en (English). It is
OpenAI-compatible and needs a token like every other route. Send the recording in one of three ways:

- JSON: `{ "audio_base64": "...", "format": "wav", "language": "en" }` (`format` and `language` are optional).
- The bare file as the body with `Content-Type: audio/wav` (`?language=en` is optional).
- An OpenAI-style `multipart/form-data` form with a `file` part (and an optional `language` part; `model` is ignored).

The recording is a WAV file of any rate (it is converted to 16 kHz mono; MP3 works when `voice.sample_formats` lists
`mp3`), at most `voice.max_transcribe_seconds` (120) long and within `max_request_bytes`. Answer `200`:
`{ "text": "Hello there.", "duration_seconds": 2.4 }`; silence gives `"text": ""`. Errors: `400 unsupported_audio` (not a
readable recording), `400 invalid_request` (missing audio, too long), `503 no_model` (the listening model is not
installed) and `503 engine_error`. Check `voice.transcription` in `/host/capabilities` first; it is absent on older hosts
and `false` while the model is not installed. The recording is held in memory only: the host never writes it to disk.
Listening and speaking share one voice engine, one request at a time, so stop speech before you start listening.

Client library: `GetVoiceCapabilitiesAsync`, `ListVoicesAsync`, `CreateVoiceAsync`, `RenameVoiceAsync`, `DeleteVoiceAsync`,
`StartSpeechAsync`, `GetSpeechJobAsync`, `CancelSpeechAsync`, `DownloadSpeechAsync` and `SpeakAsync` (start, poll, download).

## 7. Building a chat UI on the API

Everything a chat screen needs is in v1:
- **System prompts and history:** send the full `messages` list each turn. The API is stateless, and the host keeps
  no conversation. It reuses its prompt cache automatically when a new turn extends an earlier one, so long chats stay
  fast.
- **Long context:** budget with `/host/tokenize` against `capabilities.chat.context_tokens`, and drop or summarise the
  oldest turns.
- **Streaming and Stop:** use `stream: true` and close the connection on Stop.
- **Tool / function calling** (when `features.tools` is true):
  - Standard OpenAI `tools` (type `function`, with JSON-schema `parameters`) and `tool_choice` (`auto`, `none`,
    `required` or a named function) are passed to the engine.
  - Responses carry `message.tool_calls`, and streams carry `delta.tool_calls` fragments, as OpenAI does.
  - Your app runs the tool and sends the result back as a `{"role":"tool","tool_call_id":...}` message.
  - Quality depends on the model, and the host does not run tools itself.
  - The host never executes tools, for its own models or for models from other apps: it only relays `tools`, `tool_calls` and
    `role: "tool"` messages. A request may carry at most 64 tools of at most 32 KB each (`400 invalid_request`), and a
    reply from another app with more than 64 tool calls, or more than 64 KB of arguments in one call, is refused as an
    `engine_error`.
  - Tool definitions need `type: "function"` and a function `name` of 1 to 64 characters (letters, digits, `_`, `-`, `.`).
    Ids, types and names in a reply are capped at 256 bytes each, arguments at 64 KB, all counted in UTF-8 bytes.
  - If a stream ends with an error, discard any partial tool calls received so far; they are incomplete.
- **Structured output:** use `response_format` with `json_schema`.

## 8. Client checklist

- Discover as in section 2. Cache the base URL, and re-discover once when the connection is refused.
- Request access only after a user action. Store the token encrypted, and never log it.
- Send `X-Portal-Priority: batch` for background jobs, and keep each request to 2 minutes or less.
- Set a deadline on every request.
- **Retry only these:** `queue_full`, `model_loading`, `engine_restarting` and a refused connection. Use jittered
  backoff from 250 ms to 4 s, honour `retry_after_ms`, stay within the deadline, and make at most 3 tries.
  - Never retry 400, 401, 403 or 413.
  - Never retry or switch to a fallback after the first streamed token. Show the error instead.
- **Fall back** to your built-in model on: host not installed or not running, `no_model`, `insufficient_memory`,
  `host_stopping`, a revoked or denied token, or a deadline before the first token. Tell the user, for example
  "Portal AI Host is closed — using this PC's model". Do not fall back for embeddings unless you re-embed everything
  with the fallback model.
- Ignore unknown JSON fields, unknown `: portal` comment events and unknown `models`/capabilities sections.

## 9. Reserved for later (do not use yet)

- **Remote access over the internet:** the same endpoints and tokens, end-to-end encrypted through a relay, after
  the same one-time pairing. Not available yet.

**LAN access** is available (off by default, host 1.0.3): the same endpoints and tokens over TLS on the home network,
after one-time pairing. A token is tied to the device it was issued to: a loopback token does not work from a
device, and a device token does not work on loopback. The full protocol (pairing, request signing, certificate
pinning) is in [remote-v1.md](remote-v1.md).

## 10. Admin control pipe (the host's own window only)

Not for client apps. The window talks to the host over `\.\pipe\PortalAIHost.Control.<UserSID>` (current user
only). Messages are JSON envelopes `{ "id", "type", "payload" }`; answers are `ok` or `error`
(`{ "code", "message" }`, codes from section 5). Pushes have no `id`. Field names are snake_case.

**Tool tokens (host 1.0.10)**

- `tools.get`: answers `ToolTokenListing` `{ enabled, tokens: [ { token_id, name, scopes, requests_per_minute,
  max_concurrent, created_at, expires_at, last_used_at, revoked, expired } ] }`. Never the token text.
- `tools.set_enabled` `{ enabled }`: the "Tool access" switch (default off); answers the listing.
- `tools.create` `{ name, scopes, requests_per_minute, max_concurrent, expires_in_days }`: the user approved these
  limits; answers `{ token, summary }`. This is the only place the token text ever appears. `feature_disabled` while
  tool access is off; `invalid_request` for a value out of range or more than 16 active tokens.
- `tools.revoke` `{ token_id }`: revokes at once; answers the listing. The record is kept and marked revoked.

**Works with: models from other apps on this PC**

Only the pipe adds or changes these apps; there is no HTTP route for it. The list is saved in `backends.json` in the
host's data folder (atomic temp-and-replace writes, like `settings.json`). API keys are protected with Windows DPAPI
for the current user and never appear in an answer, a push, a log line or an error message.

- `backends.get` answers `BackendListing` `{ enabled, backends: [...], profiles: [...] }`. No network call.
  - `enabled` is the "Use apps I already have" switch (off by default). While it is off no app sees these models.
  - Each backend: `id, name, profile_id, address, enabled, has_key, status, checked_at?, version?, models`. `status` is
    `unknown`, `running`, `not_running`, `needs_key`, `error` or `disabled`.
  - Each model: `id` (the full `<backend>/<id>`), `raw_id` (the id inside that app, used by `backends.set_model_flags`),
    `display_id` (cleaned and cut for display), `kind`, `hidden`, `loaded?`, `context_tokens?`, `features` (what apps
    see), `reported` (what the app itself said) and `manual` (the user's ticks: `tools, json_schema, vision, reasoning,
    embeddings`, each true or false). Feature values are `yes`, `no` or `unknown`.
  - Each profile: `id, name, ports, auth, embeddings, notes`. The profiles are built into the host (`ollama`,
    `lmstudio`, `jan`, `llamacpp`, `koboldcpp`, `gpt4all`, `textgen`, `localai`, `vllm`, and `openai` for any
    OpenAI-compatible server); they are never read from a file.
- `backends.probe` answers `BackendProbeListing` `{ results: [ { profile_id, name, address, found, status, version?,
  model_count?, already_added } ] }`. It asks each built-in profile's own ports on 127.0.0.1 once (11434, 1234, 1337,
  9931, 8080, 5001, 4891, 5000, 8000; 1 second each) and nothing else: no scan, no other address, no background timer.
  Nothing is saved. An app is named only when its fingerprint matches. When something answers on a profile port
  without matching (or a port shared by two profiles asks for a key), one result with `profile_id` `openai` stands
  for that address instead. At most one found result is returned per address.
- `backends.add` `{ profile_id, name?, address?, key? }`: saves an app the user confirmed and asks it for its models
  once; answers the listing. `address` defaults to the profile's port; it must be `http://127.0.0.1:<port>`,
  `http://[::1]:<port>` or a name that resolves only to those (checked again on every connection). `https`, other
  addresses, paths, the host's own ports 41890-41899 and an address already added are refused with
  `invalid_request`. The id is the profile id (`ollama`) or, for `openai`, made from the name (`my-server`), with
  `-2`, `-3` added when taken.
- `backends.remove` `{ id }`: forgets the app and its key (only its record in `backends.json`); answers the listing.
- `backends.set_enabled` `{ id?, enabled }`: one app on or off, or the main switch when `id` is missing.
- `backends.refresh` `{ id? }`: asks one app, or every enabled one, for its models now.
- `backends.set_key` `{ id, key? }`: saves the app's API key (sent only to that app, as `Authorization: Bearer`), or
  removes it when `key` is missing or empty; then asks the app again. `feature_disabled` when keys cannot be
  protected on this PC.
- `backends.set_model_flags` `{ id, model, hidden?, tools?, json_schema?, vision?, reasoning?, embeddings? }`:
  `model` is the `raw_id`. Hides or shows a model, or ticks a feature the app does not report. A tick only turns a
  feature on; it never turns off what the app reported. A missing field keeps its value.
- All answer `not_found` for an unknown `id`. The models apps see change at once; apps learn of it through
  `capabilities_revision`.
- The host never starts, stops, loads or unloads anything in these apps, and never sends them a request of its own
  beyond `GET` of their model list, version and model details (Ollama `POST /api/show`).

**Client mode (steps 3 and 5)**

The current-user control pipe (api-v1 section 10) provides `client.status` and
`client.setmode` `{ mode: "server" | "client" }` from step 3. Step 5 adds:

- `client.setfallback` `{ fallback: "none" | "local" }`: saves the explicit fallback choice.
- `client.setrelaymode` `{ relay_mode: "auto" | "manual" }`: saves the relay policy (default `auto`).
- `client.userelay` `{ enabled: true | false }`: changes session-only relay permission; resets when the host quits.
- `client.promptshown` (no payload): persists `fallback_prompt_shown` and clears the one-time pending prompt.

All answer `ClientModeStatus`. Its step 5 properties are `ClientFallback`, `FallbackUnset`,
`FallbackPromptPending`, `UsingLaptopModel`, `RelayMode`, and `UseRelay`; on the wire these are
`client_fallback`, `fallback_unset`, `fallback_prompt_pending`, `using_laptop_model`, `relay_mode`, and `use_relay`.
`ClientFallback` is `none` until explicitly chosen; `FallbackUnset` distinguishes that from an explicit None.
The status also includes `Mode`, `Paired`, `PcName`, `State`, `Route`, `Reason`, `RttMs`, and `Refused`
(snake_case on the wire). `Refused` is `not_paired` or `failed` when a mode switch is refused.
Settings persist `client_fallback` (null until chosen), `relay_mode`, and `fallback_prompt_shown` (default false).
Use these messages to change them; generic `settings.set` preserves the host-owned values.

**Models**

- `models.list` answers `{ models: [...], models_folder, free_bytes, upgrade_model_id, catalogue_available }`.
  `models_bytes` is the disk space the models in the current folder use. Each model has `id, display_name, kind,
  engine, size_bytes, quality, recommended, installed, active, fits_this_pc, reason`, plus:
  - `category`: use-case group the Models page lists the model under (`chat`, `coding`, `reasoning`, `vision`, `search`,
    `image`, `video`, `speech`, `other`); absent from an older host, then derive it from `kind`;
  - `coming_soon`: `true` when the host has no engine for the model yet; it is listed but cannot be downloaded;
  - `min_vram_gb`, `recommended_vram_gb`: graphics memory in GB (with CPU offload / recommended), only when the model list gives them;
  - `last_used_at`: when an engine last loaded the model (absent when never);
  - `damaged`, `damaged_reason`: a file check found a file that does not match the model list (nothing was deleted);
  - `advice_summary`, `good_for`, `caveats`: the model list's advice, each only when present;
  - `memory_needed_bytes`: memory the planner says the model needs on this PC (0 when unknown);
  - `licence_name`, `licence_url`: the model's licence (SPDX name and an https link);
  - `existing_copy`: the model is a file the user added in place (used where it is, never deleted);
  - `download_state`: `downloading`, `paused`, `failed`, or absent when there is no unfinished download;
  - `bytes_done`: bytes already on disk for an unfinished download;
  - `store_folder`: absent for the current models folder; set for a model left in an earlier models folder
    (see "Changing the models folder"). Such a model can only be removed.
  - `catalogue_available` is `false` when no signed model list could be loaded; only installed models are listed
    then. A listing without the field means `true`.
- `downloads.start` / `downloads.resume` `{ catalogue_id }`: start, or continue a paused or failed download from
  its partial files. Refused up front with an error answer: `feature_disabled` (no model list, or no models
  folder), `not_found` (not in the list), `invalid_request` (not downloadable, a file the user added, or not
  enough free space; the message says how much is needed). Later failures arrive as `event.download_progress`
  with `state` `failed` (or `paused` when the drive is full) and a `message`; no failure is silent.
- `downloads.pause` keeps the partial files; `downloads.cancel` removes only the unfinished files the host made.
- `models.remove` `{ catalogue_id, store_folder?, switch_to_id? }`: removes a model through the store rules: only
  files the host downloaded and recorded (checked by marker, path, size and file ID) are deleted; a file the user
  added is only forgotten. The model in use can be removed too: the host first switches to `switch_to_id` (another
  installed model of the same kind) or, when none is given, leaves that kind with no model; it stops the engine and
  waits (up to 30 seconds) until the engine let go of the files, then removes. `invalid_request` when the switch
  target is not an installed model of that kind, when the model is downloading, when an engine does not let go in
  time, or when the store refuses (nothing that failed a check is deleted). A model that is not in use but is still
  loaded (an old engine still stopping) is refused with "try again in a few seconds". With `store_folder`, it
  removes from that earlier models folder with the same rules; the folder itself is never deleted.
- `models.verify` `{ catalogue_id }`: re-hashes an installed model against the model list's SHA-256 values.
  Read-only. The answer comes when the check has started; progress and the result arrive as `event.store_progress`
  with `operation` `verify`. A mismatch (or a missing file) ends with `state` `damaged` and a `message`; the model is
  marked damaged (`damaged` in `models.list`) and nothing is deleted or changed. The window offers "Download again",
  which the user confirms; it is `models.remove` followed by `downloads.start`. `invalid_request` for a file the user
  added (no checksum), a model that is not fully downloaded, a model not in the model list, or while another move or
  check runs.
- `models.import` `{ path }`: "Add your own model". `path` is the full path of a `.gguf` file on this PC. The host
  checks the header up front (`GGUF` magic, version 2 or 3, readable metadata) and refuses anything else with
  `invalid_request` and a plain message (not a GGUF file, cut short, unknown format version; `not_found` when the file
  is missing). Then it copies the file into its own models folder: written as a `.part` inside the store, size and
  SHA-256 checked, renamed into place, and recorded in `store.json` with its file ID and a `user_added` flag (older
  versions ignore the flag). The original file is only read: never moved, changed or deleted. The answer comes when
  the copy has started; progress and the result arrive as `event.store_progress` with `operation` `import`: `running`
  with `bytes_done`/`bytes_total`, then `done` (`catalogue_id` is the new model, `message` says what was added; the
  same file added twice ends `done` with the existing model), `failed` (not enough free space, read error, the file
  changed while copying) or `cancelled`. A cancelled or failed import removes only its own `.part`. The new model
  appears in `models.list` with `user_added` true, kind `chat` (or `embedding` for BERT-style architectures), name
  from the file's `general.name`, no memory-fit estimate (`fits_this_pc` is not meaningful), and activates and
  removes like any other model; removing it deletes only the host's copy. It has no checksum in the model list, so
  `models.verify` refuses it. Refused while a move, check, clean or another import runs.
- `store.open_folder` answers `{ path }`: the models folder. The host changes nothing; the window opens the path in
  Explorer itself. `not_found` when the folder does not exist, `feature_disabled` without a models folder.
- `store.move` `{ parent_folder }`: moves the models to `parent_folder\Portal AI Host Models`. Copy, verify (re-hash
  the copy), switch, and only then delete the old copies, one file at a time and only files the old `store.json`
  lists whose new copy verified. The host stops its engines first (they load again on the next request). Refused up
  front (`invalid_request`): not enough free space (the message says how much is needed, the models' size plus 2 %
  plus 2 GB), a folder that is missing, FAT32, inside the current models folder or already holding a store, a
  download running, or another move or check running. The answer comes when the move has started; progress arrives
  as `event.store_progress` with `operation` `move`. On success the models folder setting is the new folder.
- `store.cancel`: cancels a running move, check or import. A cancelled move undoes the copy and leaves the old folder as
  it was (`state` `cancelled`). Once the host has switched, the move can no longer be cancelled.
- `event.store_progress` `{ operation, state, catalogue_id?, fraction, bytes_done, bytes_total, message?,
  left_behind? }`: `operation` is `move`, `verify` or `import`; `state` is `running`, `removing_old` (move: switched, removing the
  old copies), `done`, `failed`, `cancelled` or `damaged` (verify). `left_behind` lists old files a finished move
  did not delete because they did not pass the checks.
- `event.download_progress` `{ catalogue_id, state, bytes_done, bytes_total, eta_seconds, message }`, `state` one
  of `queued, downloading, paused, verifying, done, failed, cancelled, removing, removed, remove_failed`
  (`removing` and `remove_failed` let the window show "Removing" at once and roll back with the reason in `message`).

**Status**

- `status.get` answers `{ status, safe_mode, unclean_exits, base_url, upgrade_model_id, on_battery,
  store_problem }`. `store_problem` is a plain-language reason the models folder could not be opened (a folder
  without the host's marker, a damaged `store.json`, a missing parent); the folder is left untouched and
  downloads are off until the setting is changed.

**Live activity and the tray pop-up**

- `clients.list` answers `{ clients: [...] }`; each client has `token_id, app_id, app_name, device_id, created_at,
  last_used_at?, revoked, paused, priority, use_external_models` (`priority` is `high`, `normal` or `low`;
  `use_external_models` is the "Works with" permission, false by default).
- `apps.set_control` `{ app_id, paused?, priority?, use_external_models? }`: pauses or resumes an approved app,
  sets its queue priority, and/or allows or stops its use of models from other apps. A missing field keeps its value. Pausing keeps the approval and the token. Errors: `not_found` (no
  approved app with that id), `invalid_request` (priority is not `high`, `normal` or `low`). The setting is saved
  in `clients.json` (`app_controls`) with the approved apps and survives restarts. Removing access does not clear it.
- `activity.get` answers `{ apps: [...] }`: today's per-app counts, newest first. Each app has `app_id, app_name,
  requests, last_seen, tokens, running` (`running` = requests generating right now). Counts and times only, never
  content; kept in memory and reset at local midnight.
- `engine.load` / `engine.unload` `{ kind? }` (chat when missing): load the active model now, or stop its engine
  process now. Unload never touches model files; the next request loads the model again. The answer comes when the
  work is done; failures are error answers (for example `insufficient_memory`, or `not_found` when no model is active).
- `models.residency` (no payload) answers the body of `GET /host/models/loaded`.
- `models.unload` `{ model_id?, slot?, force? }`: stops the engine of one resident model, found by `slot` (wins when
  both are given) or `model_id`. Engine process only; model files are never touched and the model stays chosen, so the
  next request loads it again. A model with running requests answers `model_conflict` (nothing changes) unless
  `force` is `true`; an unknown or not loaded model answers `not_found`. `engine.unload` keeps working as before.
  Unloading a slot also ends the apps' model leases on it.
- `negotiation.list` (no payload) answers `{ negotiations: [{ negotiation_id, state, app_id, app_name, device_id,
  model_id, display_name, kind, priority, bytes_done, bytes_total, created_at }] }`: open model negotiations, for the host
  window's download and consent views.
- `negotiation.cancel` `{ negotiation_id }`: cancels one (a download it started is paused, its parts kept);
  `not_found` when unknown or finished.
- `leases.list` (no payload) answers `{ leases: [...] }` with every live model lease and its holder (`app_id`,
  `app_name`, `device_id`). `leases.force_release` `{ lease_id }` ends one; `not_found` when unknown or expired.
- `memory.set_budget_percent` `{ percent }`: clamps to 25..90, saves it (and the derived byte cap as
  `gpu_memory_limit_bytes`, so placement and `GET /host/performance` agree), stops idle engines least recently used
  first while the planned video memory is above the new budget (busy, kept-loaded and device engines stay), applies
  the limits and answers `{ percent, budget_bytes, evicted_model_ids }`.
- `event.tray_popup` `{ x, y }` (push): the tray icon was clicked at that screen position. A connected window shows
  its small status pop-up. With no window connected the host starts the window with `--tray-popup=x,y` instead.
- `status.get` carries the same `usage` as `GET /host/status`.

**Try it**

- `tryit.stream` `{ run_id, request }` (`request` is a chat request; `run_id` is chosen by the window): runs the chat
  through the same queue and engine as app requests, with the host itself as the caller (`app_id` `host.tryit`,
  shown as "Try it" in `activity.get`). The reply is capped at 768 tokens and never beyond the room left in one
  context slot. Pieces arrive as `event.tryit_chunk` pushes `{ run_id, seq, content?, reasoning? }`, batched about
  every 40 ms and numbered from 1. The answer comes when generation has ended: `{ run_id, cancelled, finish_reason?,
  first_token_ms?, total_ms, wait_ms, tokens, chunks, tokens_per_second? }`. `chunks` is the number of pushes sent;
  the answer can arrive before the last pushes, so the window waits until it has `chunks` pieces. `first_token_ms`
  counts from the start of generation (after queueing and loading, `wait_ms`). Nothing is stored; no text is kept.
- `tryit.cancel` stops the running Try it request at once (the stream answer then has `cancelled: true`) and frees its
  queue slot. A new `tryit.stream` also replaces a running one. `tryit.chat` is the older one-piece version.
- The same path exists only on the pipe; there is no HTTP route for it.

**Settings**

- `settings.get` / `settings.set` carry `HostSettings` (`start_with_windows, backend, models_folder,
  max_memory_percent, prevent_sleep_while_downloading, bandwidth_cap_bytes_per_second, kinds`, the performance keys
  `preset, memory_limit_bytes, keep_free_bytes, compute, gpu_memory_limit_bytes, cpu_threads, priority,
  cpu_ceiling_percent, ease_off`, and the
  host-owned `previous_store_folders`, which `settings.set` ignores).
- **Notifications:** `muted_notifications` (list of `downloads`, `approvals`, `problems`; omitted or empty means all on)
  names the notification kinds the user turned off. Unknown names are ignored, so a kind added later starts on.
  No pipe message was added: the host raises notifications itself from the tray icon (see architecture.md,
  "Notifications"), and a click opens the window page through the existing show path.
- **Performance keys:** a key left out keeps its default (`null` bytes and threads mean "the default for this PC").
  An older `max_memory_percent` becomes `memory_limit_bytes` the first time the new host reads the file; until then it
  still applies. `backend` is the older name of `compute`: when `compute` is `auto`, `backend` still counts, and the
  window writes both.
- `settings.set` answers `SettingsSaved` `{ models_folder_changed, applies_at_restart, note, folder_refused,
  performance_reloaded }`. The performance limits apply at once; `performance_reloaded` (`{ reloaded: [kind],
  unloaded: [kind] }`) is set when a model was reloaded with a new placement or stopped because it no longer fits.
- **Other devices (LAN access, [remote-v1.md](remote-v1.md)):** `remote` in `HostSettings` is `{ enabled, port }` (off,
  48123 by default; the port is 48123 to 48133, the range the package firewall rule opens). Saving settings starts or
  stops the LAN listener at once. Messages: `remote.get` answers `{ enabled, listening, port, problem?, host_name,
  addresses, fingerprint?, devices: [{ device_id, name, created_at, last_seen_at? }], pairing? }`;
  `remote.pair_start` opens a code and answers `{ code, expires_at, qr_text, host_name, address, port, fingerprint }`
  (`feature_disabled` while the setting is off); `remote.pair_cancel`; `remote.device_remove` `{ device_id }` removes
  the device and revokes its tokens (`not_found` for an unknown id). Model control ([client-mode-v1.md](client-mode-v1.md)
  section 4.7): `remote.model_control` `{ device_id, enabled }` turns the per-device grant on or off at once (answers
  `remote.get`'s shape; `not_found` for an unknown id), `remote.take_back` `{ kind }` unloads the model a device loaded
  (memory only) and gives this PC's own choice back; `remote.get` also carries `devices[].model_control`,
  `allow_replace_models` and `loaded_models: [{ kind, model_id, display_name, device_id?, device_name?, placement }]`. The
  setting `remote.allow_replace_models` is "Devices may replace models". `event.remote_changed` (push, no payload) means
  ask `remote.get` again. `approvals.list` and `event.approval_pending` carry `device_name` for a request from a
  device, and `clients.list` carries `device_name`.
- `health.get` answers the `GET /host/health` body (`HealthReport`). Read-only.
- `performance.get` (optional `HostSettings` payload) answers `{ info, ram_bytes, logical_cores, gpu_name,
  gpu_vram_bytes, gpu_unavailable_reason, fit_model, smaller_model, memory_stops, presets }`: `info` is the
  `GET /host/performance` body (for the payload's settings when one is sent, which are previewed and not saved),
  `memory_stops` has one entry per 1 GB step of the memory slider with the best model that fits there, and `presets`
  has the values of Quiet, Balanced and Fast on this PC.
  `folder_refused` is set when the new models folder was refused (missing, FAT32, or inside the current models
  folder); the other settings were still saved and the models folder stayed as it was.

**Changing the models folder**

- The host keeps models in its own marked subfolder `Portal AI Host Models` inside the chosen folder. The chosen
  folder must already exist; the subfolder is created at the next host start (never missing parents). An
  existing `Portal AI Host Models` folder is only used when it carries the host's marker.
- Nothing is moved or deleted when the folder changes. The previous store folder is kept in
  `previous_store_folders`; its models stay listed (with `store_folder`) so their space can be freed with
  `models.remove`.

## GET /v1/events/feed

Authenticated read-only feed of recent host engine/job events, for apps on this PC and for paired devices (the same device signature and token rules as every other route). Listed as the endpoint `events.feed` in `/host/capabilities` (titles and status only — never prompt or document content).

Response (`200 OK`, `application/json`):
```json
{
  "paused_for_gpu": false,
  "events": [
    { "job_id": "chat-2", "title": "chat engine", "status": "Ready", "timestamp": "2026-12-07T09:25:00Z" }
  ]
}
```

## GET /host/inbox

Authenticated, read-only list of the **caller's own** jobs across kinds, newest first, for apps on this PC and for
paired devices (on the home network and through the relay; the same device signature and token rules as every other
route). Listed as the endpoint `inbox` in `/host/capabilities` while the job routes are there. Meant for a phone's
"what did I ask the PC for" screen.

- **Whose jobs:** exactly the jobs the job lists return to the same caller, keyed by app id and device. A device never
  sees another device's jobs or the jobs of apps on this PC, and an app on this PC never sees a device's jobs, even for
  the same app id.
- **Kinds:** `image` and `video` jobs, `image_upscale` (planned), `video_upscale` (planned) and `video_join`. Jobs from before a host restart
  are included while they are kept. Speech jobs have no per-app list yet and are not included. A device only gets the
  kinds whose capability the owner left on (`images` for pictures and picture upscales, `video` for clips, upscales and
  joins; docs/client-mode-v1.md 5.7).
- **Titles only:** each item carries `id`, `kind`, `title` (a fixed label for the kind such as `Picture` or
  `Joined video`), `status` (the job state), `created_at`, `finished_at` and `result_url`. Never the prompt, negative
  prompt, seed, model, file name or a path. `result_url` is a relative route, present only while the job succeeded and
  its file is still on the PC; fetch it with the same signature and token.
- **Paging:** `limit` 1 to 100 (default 20). `before` is the `next_before` value of the previous page (a job id), or an
  ISO 8601 time to start below. An id that is not in the caller's inbox is `400 invalid_request` (`param` `before`).
  `next_before` is left out on the last page.

Tool tokens are refused (`403 tool_scope_denied`).

Response (`200 OK`, `application/json`):
```json
{
  "object": "list",
  "data": [
    { "id": "gen_8f2c", "kind": "image", "title": "Picture", "status": "succeeded",
      "created_at": "2026-12-11T10:00:00+00:00", "finished_at": "2026-12-11T10:01:12+00:00",
      "result_url": "/host/image/jobs/gen_8f2c/result" },
    { "id": "join_41aa", "kind": "video_join", "title": "Joined video", "status": "running",
      "created_at": "2026-12-11T09:58:00+00:00" }
  ],
  "next_before": "join_41aa"
}
```
