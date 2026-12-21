# Relay redeploy plan (untracked, do not commit)
Target: Cloudflare Worker `portal-relay` (Durable Objects Room + Limiter), live at the workers.dev subdomain `portalai` (host default RemoteDtos.RelayDefaultUrl). /v1/health already answers ok, so this is a REDEPLOY to add the 27/11 admission-token code. No env vars or secrets: wrangler.toml has no vars; auth is the logged-in Cloudflare account.
1. [OWNER] Confirm the Cloudflare account that owns workers.dev subdomain `portalai` is the one to deploy with (a 404 at the `aiportal` subdomain means the live relay is under `portalai`).
2. Work from origin/main (7c011eab at time of writing), clean checkout or worktree; relay/ is not on the local branch fix/pathmap.
3. cd relay && npm ci && npm test && npm run typecheck (vitest in the Workers runtime; must pass).
4. [OWNER] `npx wrangler login` in a browser (OAuth). Alternative: owner creates a scoped API token and sets CLOUDFLARE_API_TOKEN (env var name only) in the shell session.
5. `npx wrangler deploy --dry-run` and read the plan (migration tag v1 is already applied; no new migration needed).
6. [OWNER GO] `npx wrangler deploy`. Free plan is enough; Workers Paid (~$5/mo) only if limits are hit, ask first (account/money).
7. Verify: curl https://portal-relay.portalai.workers.dev/v1/health -> ok.
8. Verify admission: real host + device test through the relay (docs/remote-v1.md section 10.5); a wrong X-Portal-Admission must close with 4403.
9. Rollback: `npx wrangler rollback` (previous version), or redeploy the earlier commit.
10. After success: update What's new wording on the relay key (it says admission is off until redeploy) and record in handover notes.
No DNS, domain or payment needed. Homelab (192.168.4.4) is not involved.
