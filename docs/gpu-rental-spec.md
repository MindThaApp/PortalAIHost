# Cloud providers for Works with (design, for owner review)

Status: design only, nothing implemented. Builds on `docs/design/external-backends.md` (Works with) and the
`feat/backend-adapters` work (`serves_from`, gateway flag, `X-Portal-Local-Only`).
Provider URLs, auth schemes and pricing fields below come from memory of the providers' public docs and must be
re-checked against each provider's current documentation before building each profile.

## 0. Summary and the one hard rule

Add hosted inference services as a second kind of backend next to the local apps. Apps keep using `/v1/models` and
`/v1/chat/completions`; a cloud model is `<provider>/<model id>` with `serves_from: "gateway"`, a `provider` tag and
a price when known.

**Hard rule: this is a personal-build feature. The Store build contains none of the code** (compile-time flag, not a
hidden setting). Reason: the Store listing and privacy text promise that requests stay on the PC; cloud routing breaks
that promise. Privacy wording for the personal build is an owner decision (section 9).

The loopback guard stays exactly as it is. Cloud backends use a separate guard (section 4) so no change to the
loopback rules is needed and no setting can make a loopback profile reach the internet.

## 1. Services and priority

| Tier | Service | Shape | Notes |
|---|---|---|---|
| 1 | OpenRouter | OpenAI-compatible, `https://openrouter.ai/api/v1` | `/models` lists price per token. Many models; best first provider. |
| 1 | Together AI | OpenAI-compatible, `https://api.together.xyz/v1` | `/models` includes pricing. |
| 1 | Fireworks AI | OpenAI-compatible, `https://api.fireworks.ai/inference/v1` | Price not always in the list; static table fallback. |
| 1 | Groq | OpenAI-compatible, `https://api.groq.com/openai/v1` | No pricing in API; static table. Very fast, small model set. |
| 1 | RunPod Serverless | OpenAI-compatible per endpoint (vLLM worker), `https://api.runpod.ai/v2/<endpoint id>/openai/v1` | The user adds an endpoint id, not a model list. Billed per GPU-second, not per token (see 6). Cold starts can be slow. |
| 2 | Hugging Face | Inference Providers router (OpenAI-compatible) and dedicated Inference Endpoints (each has its own URL, often OpenAI-compatible) | Treat as "OpenAI-compatible with a user-entered URL on a hugging-face host". |
| 2 | Replicate | Prediction API: create, poll or stream, per-model input schemas | Needs a thin translator for chat-type models only; image and audio models are a later step. |
| 3 | Vast.ai, Lambda | Raw rented machines | Out of scope: the user would run their own server; that is already covered by a manual Works with entry once it is reachable. Not planned. |

Build order: the OpenAI-compatible adapter once (covers all Tier 1), then per-provider profile data and pricing
readers, then RunPod's endpoint-id flow, then Hugging Face, then Replicate.

## 2. How it fits the existing design

- A `CloudProfile` is data like `BackendProfile`: id, display name, base URL template (host fixed per profile),
  auth scheme (bearer header), models path, chat path, embeddings path, pricing reader (`openrouter`, `together`,
  `static`, `none`), capability mapping (tools, vision, json schema from the provider's model fields where given,
  otherwise unknown, which the existing rules treat as "refuse the feature").
- Requests go through the same pipeline as other external backends: validation, per-app queue, ease-off, grants,
  the 8192 output cap, tool-call caps and reply caps added in feat/backend-adapters. Only the transport guard differs.
- New per-app grant `use_cloud_models`, off by default, separate from `use_external_models`. Granting local apps does
  not grant the cloud. Tool tokens can be limited to cloud, local or both. Unknown apps never get cloud.
- `/v1/models` entries gain `provider` (for example `openrouter`) and `price` (section 6); `serves_from` is `gateway`.
  Local models keep their current fields.

## 3. UX on the Works with page

1. **Add cloud provider** (icon + short label; tooltip carries the explanation). It opens a provider picker: cards
   with the provider's name only; each card is a profile.
2. The user pastes the key (password box). RunPod also asks for the endpoint id; Hugging Face asks for the endpoint
   URL (must be https on a `huggingface.cloud`/`hf.space`/`huggingface.co`-family host).
3. **Check and add:** the Host makes one test call (the models list, or a 1-token chat for RunPod/HF endpoints).
   Results are shown in plain words: works, key rejected (401/403), no models, rate limited, not reachable.
   Nothing is saved until the test passes; the key goes straight to the key store.
4. The provider row shows status, number of models, and **month spent** (section 6). Per model: show or hide, a
   "tools / pictures / JSON" tick like the local manual overrides, and the price when known.
5. A one-line notice on the page header while any provider is enabled: "Requests to these models leave this PC."
   Shown on the Works with page and on the Apps grant row for `use_cloud_models`.
6. Remove provider: deletes the stored key and the provider's settings; a confirmation names what is deleted.

## 4. Network rules (cloud guard)

- https only, standard port 443, host must equal the profile's fixed host (or, for RunPod/HF endpoints, match the
  profile's host pattern). No IP literals, no redirects, no cookies, no decompression surprises, reply size caps
  as for local backends, connect timeout 5 s, request timeout configurable (cold starts).
- The system proxy is allowed for cloud profiles only if the owner wants it (default: honour Windows proxy settings,
  because many PCs need it; decision in section 9). The loopback guard keeps `UseProxy=false`.
- Host name is resolved normally and then checked against the loopback and private ranges: a provider host that
  resolves to 127.x, 10.x, 192.168.x or similar is refused (stops DNS tricks that would aim a cloud profile at a local
  service).
- TLS validation is never relaxed; no per-profile "ignore certificate" option exists.
- `X-Portal-Local-Only` from an app: any cloud model request returns `409 remote_route_refused` (same as gateways
  today). Embeddings too.
- Apps never see the key, the base URL, or provider error bodies beyond a cleaned short message (`BackendText.Clean`).

## 5. API key management

- Stored per provider with the existing DPAPI key store (`DpapiBackendKeyProtector`), under a separate store file
  from tool tokens and relay keys. Decision: DPAPI over Windows Credential Manager, because DPAPI is already audited
  in this codebase and keeps keys in one Host-owned folder; Credential Manager would add a second store with a
  different failure mode. (Owner can override.)
- Keys are never returned by any route, never in `/host/status`, never in logs, crash reports or Sentry events
  (the scrubber gets the key-shape patterns `sk-`, `gsk_`, `fw_`, `r8_`, `hf_`, `rpa_` as a second line of defence
  and the Host never puts a key in an exception message), never in the control pipe responses.
- **Validate on add** (section 3). **Rotate:** "Change key" replaces the stored key after a successful test call;
  model visibility, tick overrides, price notes and spending settings are keyed by provider id, not by key, so they
  survive. A failed test keeps the old key.
- A key that starts returning 401/403 marks the provider "key rejected" and stops sending requests until the user
  changes it (no retry storm, no spend on a dead key).
- Environment variables are never read as a key source.

## 6. Cost tracking and spending cap

- **Per request:** the Host already counts prompt and completion tokens (provider `usage` when present, otherwise
  its own tokenizer estimate, flagged "estimate"). Cost = tokens x the model's price. Price sources, in order:
  provider models list (OpenRouter, Together), a signed static table shipped with the Host (Groq, Fireworks
  fallback; shown with its "as of" date), none (shown as "price unknown"; excluded from the cap maths and said so).
- **RunPod serverless** bills GPU time, not tokens. The Host cannot know the real cost per request; it shows
  elapsed seconds and, if the user entered the endpoint's per-second price, an estimate. Otherwise "cost unknown".
- **Estimates only.** The UI says "estimated" everywhere; the provider's invoice is the truth. No claim of billing
  accuracy.
- **Storage:** a small local usage log per provider and model: day, requests, prompt tokens, completion tokens,
  estimated cost, app name. No prompts or replies are stored. Kept 13 months, then rolled up; user can clear it.
- **Dashboard:** a Works with sub-page: today and this month per provider and per model, per app, a simple bar by
  day. Export to a CSV file the user chooses (save-as dialog; never overwrites).
- **Spending cap:** optional monthly (and daily) limit per provider in the user's currency units shown as the
  provider's billing currency (usually USD). At 80% a warning in the Host window; at 100% the Host stops sending to
  that provider and apps get `429 spending_cap_reached` with a clear message, until the user raises the cap or the
  month rolls over. Requests with unknown price count as zero toward the cap, so the cap is a safety net, not a
  guarantee; the page says so.
- Hard stop on runaway loops: a per-app request rate limit for cloud models (default 30 per minute) independent of
  the cap.

## 7. Model routing

- Apps see local and cloud models in one `/v1/models` list, each with `serves_from`.
- **prefer_local:** a model matches "the same model" only through an explicit alias table (for example the local
  `llama-3.1-8b` and the cloud `meta-llama/Llama-3.1-8B-Instruct`), never by fuzzy name matching, because a wrong
  match could silently send a private request to the cloud. The table ships small and the user can edit it.
  When a request names a model that has both, `prefer_local` (default on) picks the local one while it is loaded or
  loadable. A request that names the cloud id explicitly is a cloud request.
- **Fallback offer, not automatic fallback:** if a local model fails (out of memory, load failure, or the Host's
  ease-off/too-slow signal) and an alias exists, the Host does not silently re-send. For an interactive app the
  error carries `cloud_alternative: "<provider>/<id>"`; the app (or a Host dialog when the request came from a
  tool token) may ask the user and resend with the cloud model. A per-app opt-in "allow automatic cloud fallback"
  exists, off by default, and is refused whenever `X-Portal-Local-Only` is set.
- Embeddings: a cloud embeddings model works where the provider has one. A document index must use one embedding
  model throughout, so the model id is part of the index and apps keep using the same one; the Host does not switch
  embedding models on its own.

## 8. Safety summary

- Personal build only (compile-time); the Store package, catalogue and licence gate contain no cloud code.
- https only, fixed hosts, no redirects, private-range resolution refused.
- Keys: DPAPI, never returned, never logged, never in telemetry; validated on add; rotation keeps settings.
- Per-app grant `use_cloud_models`, off by default; `X-Portal-Local-Only` always wins (409).
- Prompts and replies are never stored by the Host for cost tracking. The page and the Apps grant row state plainly
  that requests leave the PC and are handled under the provider's terms.
- Untrusted provider text (model names, errors, tool calls) goes through the same cleaning and caps as local backends.
- Sentry: the cloud code path never attaches request/response bodies or URLs with query strings.
- No cloud traffic at start-up or in the background except an optional model-list refresh while the page is open
  or when an app asks for models; the 15 s cache and no background poll rule from Works with apply.

## 9. What AI Portal gets without changes

- Cloud models appear in its model picker (same list, with `provider` and `price` available if it wants to show them).
- Chat and tool calls work as with other external models (tool calls follow the caps and "reported by the provider
  or ticked by the user" rule).
- Document Q&A: embeddings through the Host's `/v1/embeddings` can use a cloud embedding model (see section 7).
- Its own MCP servers can talk to these services directly, separately from the Host; that is tools, not models, and
  needs nothing from the Host.
- Optional later: AI Portal reads `price` and `serves_from` to show a "leaves this PC" badge and a cost line.

## 10. Effort and order

| Step | Content | Estimate |
|---|---|---|
| 1 | Cloud guard, key store entry, `CloudProfile`, OpenAI-compatible adapter, OpenRouter + Together, grant, Works with "Add cloud provider" flow, tests with a fake https server | 3 days |
| 2 | Groq, Fireworks (static price table), usage log, cost on `/v1/models`, per-app rate limit | 1.5 days |
| 3 | Dashboard, spending cap, CSV export | 2 days |
| 4 | RunPod endpoint flow, prefer_local alias table, cloud_alternative error field | 2 days |
| 5 | Hugging Face endpoints, Replicate chat translator | 3 days |
| 6 | Independent security review of the guard and key paths; on-screen checks | 1 day |

Total about 12 days of worker time; steps 1-2 alone deliver the useful core.

## 11. Open decisions (owner)

1. Privacy and licence wording for the personal build (requests leave the PC). Owner-only.
2. Confirm: personal build only, no Store variant ever, or a later opt-in Store variant with new Store text.
3. Honour the Windows proxy for cloud profiles (recommended: yes) or never.
4. DPAPI (recommended) or Windows Credential Manager for provider keys.
5. Default per-app cloud rate limit (30/min) and whether the spending cap defaults on (recommended: off, with a
   prompt to set one when the first provider is added).
6. Which providers first: recommend OpenRouter and Together, because one key reaches the most models and both list
   prices.
7. Paid test keys: building and testing against live providers needs the owner's keys and spend; the first
   implementation uses a fake https server only, and a live check is a separate owner-approved step.
