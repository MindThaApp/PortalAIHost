# Build spec: several GPU rental providers for cloud video (row 112)

Status: build plan for owner review. Personal build only; the Store build contains none of this code.
Builds on what is already on main: `docs/specs/gpu-rental-services.md` (goal and guardrails),
`docs/gpu-rental-spec.md` (hosted chat providers), and the shipped cloud video path (`Portal.AiHost.Core/Cloud`:
`ICloudRenderProvider`, `RunPodServerlessProvider`, `FakeCloudProvider`, `CloudRenderService`, `CloudGuard`,
`CloudStores`, `CloudSettings`). **Reuse these; do not add a second provider interface, cap store or guard.**

## 1. Owner decisions (20/12)

- Provider-neutral, several providers, not RunPod only.
- The price is shown before every job. Nothing is charged until the owner confirms that job.
- Keep the caps already in the Host (dollars in the Host; AI Portal shows pounds): the per-job cap, the per-day cap and
  the per-request `max_cost_usd` field. What really exists today (`CloudSpendStore`, `CloudRenderService.CheckCaps`):
  per job (`MaxJobUsd`, default 2.0), per day (`MaxDayUsd`, default 10.0, from the per-day ledger) and per request
  (`max_cost_usd`, lowered to the job cap). There is NO month cap: the month is only a read-out
  (`SpentThisMonth`, shown in `/host/capabilities`). Batch 2 adds the monthly limit as ONE monthly cloud budget
  for the owner: the Hub's cloud accounts cap (`cloud-routing.json`). Cloud video GPU spend is recorded in that same
  ledger under the id `gpu-video`, and `CheckCaps` (submit, confirm, send, every poll) reads the Hub cap and the Hub
  month total, so video and other cloud spend count together. There is no second monthly setting. Batch 1 does not change caps.

## 2. What exists

| Piece | State |
|---|---|
| `ICloudRenderProvider` (submit, status, cancel, fetch, price per GPU-second) | shipped, one real adapter (RunPod Serverless) and a fake |
| Spend caps: per job, per day, per request (`CheckCaps`, `CloudSpendStore`) | shipped; month-to-date shown in `/host/capabilities` |
| Guard: https only, provider host only, key in DPAPI | shipped (`CloudGuard`) |
| Price before a job | PARTLY: the dry-run estimate and `EstimateCostUsd` exist; a job still runs without a confirmation step |
| More providers | none |

## 3. Gaps to build

1. **Confirmation gate (the owner's hard rule).** A cloud job is created in state `awaiting_confirmation` with the
   estimate in the response (`estimate_usd`, `price_basis`, `provider`, `gpu`, `max_cost_usd`). It reaches the
   provider only after `POST /host/video/jobs/{id}/confirm` carrying the same `estimate_usd` it was shown. A changed
   price (provider repriced) makes the confirm answer `409 price_changed` with the new figure. A job nobody confirms
   expires after 15 minutes and costs nothing. `backend=auto` may pick the cloud but never skips confirmation;
   there is no setting that does. The confirm must come from a window the owner uses (Host tray prompt or the app's
   own dialog), not be auto-approvable by an API client's token: the `confirm` route needs the Host UI approval
   channel the pairing flow already uses (`approvals.approve`, the control message the Host UI sends; it is never
   exposed on the HTTP API). The `confirm` route is therefore not reachable with any API token: a paired client's
   token, a local-only token and an anonymous call all get `403`, and the app's own dialog is the only caller.
   Test (batch 1): a paired client's token calling `POST /host/video/jobs/{id}/confirm` gets 403 and the job stays
   `awaiting_confirmation`; the same call through the approval channel succeeds. An API client therefore cannot spend
   money alone; it can only create a job that waits for the owner.
   **Crash and restart between confirm and result.** The confirmed estimate and the provider job id are written to the
   spend ledger the moment the provider accepts the job (before polling). On Host start, every ledger entry without a
   final result is reconciled: ask the provider for the job's status, record what it reports (result fetched if still
   available, otherwise failed with the cost so far). A job is never submitted a second time after a restart; a re-run
   needs a new job and a new confirm. A job still `awaiting_confirmation` at restart expires (nothing was sent).
2. **Provider choice.** `cloud_providers` list in `/host/capabilities` (id, name, available, reason, price basis).
   A job names `provider` or takes the cheapest that fits (price basis shown, never hidden).
3. **Adapters, one at a time, behind the same interface.** Order and why:
   | Order | Provider | Shape | Price basis | Notes |
   |---|---|---|---|---|
   | 1 | RunPod Serverless | shipped | per GPU-second | keep |
   | 2 | fal.ai | queue API, per model | per output second or per call | exposes hosted Wan/LTX/Hunyuan; no ComfyUI workflow, so the request maps from our fields, not a workflow |
   | 3 | Replicate | prediction API | per second of GPU | per-model input schemas; thin mapper |
   | 4 | Vast.ai | rented instance | per hour | needs instance lifecycle (start, health, stop) and the idle/session guards from `gpu-rental-services.md`; highest risk of a forgotten bill |
   | 5 | Modal | functions | per second | needs a user-deployed function; lowest priority |
   Each adapter ships with a fake-server test (no network in tests), the injected-failure words the fake already has,
   and a documented price source. Prices come from the provider's API when it has one, otherwise from a table that
   carries a date; a table price older than 90 days shows "price may have changed".
4. **Mapping a request to a provider.** Today the request is a patched ComfyUI workflow (RunPod runs ComfyUI). fal and
   Replicate take structured inputs. Add `CloudRenderRequest` -> provider input mappers inside each adapter; the
   Host job code does not change.
5. **Settings.** One row per provider on the existing cloud settings page: key (password box, never shown again),
   enable, per-render and per-month caps (shared), Check button, status line naming the real cause. One state model
   per provider, unit-tested, each state with one primary action (the owner's "every control works in the state it is
   shown in" rule). All text selectable; error details copyable.
6. **Spend.** One ledger for all providers (existing `CloudSpendStore`), per-provider breakdown added to the month
   view. Failed or cancelled jobs bill what the provider reports; the cost shown is "so far" until the provider's
   final figure arrives.
7. **Security.** Keys DPAPI only; apps never see keys or provider URLs; provider error text cleaned; redirects off.
   Privacy line in the confirm dialog: "cloud: uploads your prompt and images".

## 4. Batches (each on its own branch for review)

1. Confirmation gate + `awaiting_confirmation` state + API + tests (no new provider). Doc in `api-v1.md`.
2. Provider list in capabilities, settings rows, per-provider state models.
3. fal.ai adapter + fake server tests.
4. Replicate adapter.
5. Vast.ai adapter with lifecycle supervisor (only after 1 to 4 are reviewed). Must include: a hard idle limit and a
   hard maximum runtime per rented instance, after which the Host destroys it (a kill, not a request); and a startup
   sweep that lists the account's instances carrying this Host's label and destroys any that no job in the ledger owns
   (orphans from a crash). The price shown includes the instance's per-hour rate for the full permitted runtime. The
   supervisor test uses a fake server with injected "stuck" and "forgot to stop" cases.

## 5. Not doing

No billing, resale or stored payment methods. No auto-start of rented instances. No provider that cannot report a
price or cannot be cancelled. Nothing runs against a paid API in tests or by me without the owner's go-ahead.

## 6. Questions for the owner

- Which provider accounts exist today (RunPod only?). Live tests of an adapter need the owner's key and an OK per run.
- Is the confirm dialog allowed to show a "remember for this provider for 1 hour" tick? Default in this spec: no.

## 7. Provider terms (read 20/12/2026)

See `gpu-rental-provider-terms.md`. Adapter order: Replicate next (no blocker found); fal.ai only after the owner decides whether to ask fal for written authorisation (its terms bar third-party apps that integrate with the service unless authorised in writing). The owner creates every account and key.

## 8. What the caps do and do not guarantee

The confirm dialog shows the price estimate and "the job is stopped at about" the ceiling. What is enforced, and what is not:

- Enforced: nothing is sent without the owner's confirmation of the shown price, provider and ceiling; the run is bound to those values and fails with `confirmation_stale` if any differ at send time; the per-job, per-day and per-month caps are checked at submit, at confirm, at send and at every poll; the day and month figures include cloud runs in progress.
- A failed provider cancel is never swallowed: the run ends with `cancel_failed` (with the provider job id), the id is kept across restarts, the cloud card shows the state with one action ("I checked the provider"), and new cloud jobs wait until the owner acknowledges it.
- Not guaranteed, by design of polling providers (the wording says "about"):
  - the cost is checked after each poll, so a job can pass its ceiling by up to one poll interval times the price, plus the cancel latency;
  - a job that completes in the same poll that passes the ceiling is accepted;
  - the cost is the provider's execution seconds times the configured price per GPU second, an estimate of the real bill (cold starts and idle time billed by the provider are not seen), and the ledger records that figure;
  - the monthly figure is the Hub ledger's total for the current UTC month, all cloud providers together.
- The owner can always read the real figure on the provider's own dashboard; neither provider offers an account-level hard cap in the terms read (see `gpu-rental-provider-terms.md`).
