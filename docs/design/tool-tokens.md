# Tool tokens (Host 1.0.10)

Owner decision (docs/OWNER-DECISIONS.md, "tool tokens"): the local API server for other tools (scripts, editors,
command-line programs) is owned by the Host. Off by default, per-token limits, the user approves each token in the
Host, no API to mint or revoke tokens. AI Portal may deep-link to the Host page.

## Model

- A tool token is a normal `pah_` bearer token issued by the same registry that issues app tokens (`ClientRegistry`).
  It uses the same host key (DPAPI, `host.key`), the same keyed HMAC-SHA256 digest, the same constant-time lookup and
  the same `clients.json` file with its ACL. The token text is never stored.
- Tool tokens live in their own list (`tool_tokens`) in `clients.json`. An older Host ignores that list, so after a
  downgrade the tokens are simply unknown (`401 token_invalid`); they never turn into unlimited app tokens.
- The user creates a token in the Host ("Tool access" page). The create dialog is the approval: it shows the name and
  every limit, and the token is minted only when the user confirms. The token is shown once, then only its id, name,
  limits and last use are listed.
- One switch, "Tool access", stored in `clients.json` (`tool_access_enabled`), default off. While off, new tokens
  cannot be created and every existing tool token is refused with `403 tool_access_off`. Tokens are kept, so
  switching back on restores them.
- Principal: a tool token authenticates as app id `tool:<token_id>` (a colon can never appear in an app id, so it
  never collides with an approved app), on device `local` only. Queue fairness, pause and priority treat it as one app.

## Limits (fixed when the token is created, shown in the approval)

| Limit | Range | Default |
|---|---|---|
| Scopes (what it may call) | `chat`, `embeddings`, `images`, `video`, `speech` (at least one) | `chat` |
| Requests per minute | 1-600 | 30 |
| Concurrent requests | 1-8 | 1 |
| Expiry | 1-365 days, or never | 30 days |

- Read-only routes (`/host/status`, `/host/capabilities`, `/v1/models`, `/host/health`, `/host/performance`) are
  always allowed. Every other route not covered by a granted scope is refused with `403 tool_scope_denied`: ease-off,
  faces, picture embeddings, device model control and `DELETE /host/auth/token` are never open to tools.
- Over the rate or concurrency limit: `429 tool_limit_reached`, `details.reason` = `per_minute` or `concurrent`,
  with `retry_after_ms`. Concurrency counts HTTP requests in flight (a streamed chat counts until it ends; a job
  counts only while its create call runs).
- Expired: `401 token_expired`. Revoked: `401 token_revoked`, at once (the revoked flag is checked on every request;
  requests already running finish).
- Tool tokens work over loopback only. LAN and relay callers cannot use them (device id check).

## API surface

- HTTP: none for minting or revoking. `POST /host/auth/requests` stays the app flow and never yields a tool token;
  `DELETE /host/auth/token` refuses tool tokens.
- Admin control pipe (current user only, the Host window): `tools.get`, `tools.set_enabled`, `tools.create`
  (answers the token once), `tools.revoke`.
- Deep link: AI Portal opens `portal-ai-host://tools` (or `show` with page `tools`) and the user does the rest.

## Threat notes

- A local process running as the same user can already reach the control pipe and the approval flow; tool tokens
  add no new path for it. They narrow what a pasted token can do (scopes, rate, concurrency, expiry).
- A leaked tool token is bounded by its limits and expiry and is revocable from the Host at once.
- Tool tokens are never logged; audit entries carry the token id only.
- Nothing here writes outside the Host's own data folder; revoking keeps the record (no deletes).
