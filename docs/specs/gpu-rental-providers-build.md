# Build spec: several GPU rental providers for cloud video (row 112)

Status: build plan for owner review. Personal build only; the Store build contains none of this code.
Builds on what is already on main: `docs/specs/gpu-rental-services.md` (goal and guardrails),
`docs/gpu-rental-spec.md` (hosted chat providers), and the shipped cloud video path (`Portal.AiHost.Core/Cloud`:
`ICloudRenderProvider`, `RunPodServerlessProvider`, `FakeCloudProvider`, `CloudRenderService`, `CloudGuard`,
`CloudStores`, `CloudSettings`). **Reuse these; do not add a second provider interface, cap store or guard.**

## 1. Owner decisions (20/12)

- Provider-neutral, several providers, not RunPod only.
- The price is shown before every job. Nothing is charged until the owner confirms that job.
- Keep the caps already in the Host: per render and per month (dollars in the Host; AI Portal shows pounds) and the
  `max_cost_usd` request field.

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
   channel the pairing flow already uses (`approvals.approve`).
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
5. Vast.ai adapter with lifecycle supervisor (only after 1 to 4 are reviewed).

## 5. Not doing

No billing, resale or stored payment methods. No auto-start of rented instances. No provider that cannot report a
price or cannot be cancelled. Nothing runs against a paid API in tests or by me without the owner's go-ahead.

## 6. Questions for the owner

- Which provider accounts exist today (RunPod only?). Live tests of an adapter need the owner's key and an OK per run.
- Is the confirm dialog allowed to show a "remember for this provider for 1 hour" tick? Default in this spec: no.
