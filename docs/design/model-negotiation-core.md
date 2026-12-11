# Capability-based model negotiation: phase 1 (core, HTTP, admin pipe, client library)

Spec: [docs/specs/model-negotiation.md](../specs/model-negotiation.md). Phase 1 builds the host side and the client
library only. The WinUI pages and the `.resw` strings are the UI lane (section "Left for later" below). It builds on
the residency pool ([multi-model-pool-core.md](multi-model-pool-core.md)): budget, least-recently-used eviction and
running-request protection are the pool's; negotiation adds leases and a swap cooldown to the same pool.

## Ratified answers to spec section 9

1. **Paired devices get installed models only.** A remote negotiation never offers or starts a download. When only a
   download would do, the answer is `refused` with `needs_download_on_host`. The consent route answers
   `access_denied` for devices. A Host opt-in toggle to change this is a later UI-lane item; it is not built.
2. **The 15 % rule is accepted as written.** Under `quality: "balanced"` the best-ranked installed model that meets
   `min_context` and every need, and whose quality is at least 85 % of the best downloadable match, wins over the
   download (`NegotiationMatcher.BalancedInstalledTolerance = 0.15`). The download is then not offered at all; when
   no installed model is close enough, the download is offered with the best installed one as `alternative_installed`.
3. **Consent tokens bind strictly** to (negotiation id, model id, app id, and the device id, which is null for apps
   on this PC). They expire after 15 minutes and work once. A token presented for another model or negotiation is
   refused without being used up, so the right request can still follow.

## What phase 1 built

Contracts (`src/Portal.AiHost.Contracts/NegotiationDtos.cs`, entries in `AiHostJsonContext`): request, response,
offer, refusal, lease, the download (consent) body and the admin pipe payloads. New `HostSettings` fields:
`auto_download_models` (default false), `min_free_disk_bytes` (default 50 GB), `max_auto_download_bytes` (none).
`CatalogueLicence.ClickThroughRequired` is read from the signed list when present (default false); the catalogue
files, signature and schema are unchanged.

Core (`src/Portal.AiHost.Core/Negotiation/`, pure where it can be, tested with fakes and a hand-moved clock):

- `NegotiationMatcher` (spec 2.2): filters by kind, allowed list (devices), needs and context, engine, Store
  licence (download candidates only; installed files are the user's own), hardware fit, then the remote
  installed-only rule. Ranks by tier: `best` quality first, `fast` loaded-now and shortest time to ready first,
  `balanced` a weighted score (quality 0.65, speed 0.35, a bonus for loaded and installed models, a small penalty
  when something must be unloaded). Every order ends on the model id, so the result never depends on input order.
  `max_wait_sec: 0` never selects a download.
- `NegotiationFairness` (spec 3.1/3.2): ranks owner 1, app on this PC 2, paired device 3, batch 4; a 60 second swap
  cooldown protects a model a negotiation just loaded from requests of the same or a lower rank. The owner always
  wins; plain requests without negotiation do not see the cooldown.
- `ConsentTokens`: answer 3 above.
- `ModelLeaseTable` (spec 3.3): leases bound to app and device, TTL clamped to 30..1800 s, heartbeat every third of
  it, expiry by sweep on the injected clock, `HoldLease` on the pool while live. Ends on: release, expiry, owner
  force-release, owner unload of the slot, app paused or revoked, device losing Model control.
- `ModelNegotiationService`: the state machine of spec 2.3 (`ready`, `loading`, `queued`, `needs-download`,
  `needs-consent`, `downloading`, `refused`, `failed`, `cancelled`). Waits up to 2 s for a quick load on the first
  answer, moves on when polled, sweeps every 15 s. A batch negotiation in the queue waits while an interactive one
  for the same kind waits too. Disk rule (spec 4.3): size + 2 % + 2 GB headroom + the kept-free reserve (50 GB,
  never below 10 GB) must fit, else `low_disk` with the numbers.
- `NegotiationRoutes`: `POST /host/models/negotiate`, `GET` and `DELETE /host/models/negotiate/{id}`,
  `POST /host/models/negotiate/{id}/download`, `GET /host/models/leases`, `POST /host/models/leases/{id}/heartbeat`,
  `DELETE /host/models/leases/{id}`. Route class `ModelNegotiation` in `RouteCapabilities`: no tool token may call
  it; a device needs Model control and the capability of the negotiated kind, which the service checks per call.
- Pool changes (`ModelResidencyPool.cs`, `AiHostRuntime.Residency.cs`): leased slots and cooldown-protected slots
  are never eviction candidates; the eviction re-check before a stop also skips leased slots.

Host (`src/PortalAIHost.Service/`):

- `ShellNegotiationHost`: the inventory from the model listing and the signed list, the residents from the pool.
  Loads go through the existing paths: a device through Model control (its grant, allowed list and conflict rules),
  an app on this PC through the runtime: the model already chosen in a slot is simply loaded; otherwise the kind's
  second slot is used when no device holds it and nothing there is busy, leased or inside the cooldown. The PC's own
  choice in the first slot is never replaced by an app; that case waits (`queued`) or is refused. Downloads go through
  the existing downloader (`ModelCenter.StartAsync`: unique part files, verified, never overwrites). A cancel uses
  `ModelCenter.PauseAsync`, never `CancelAsync`, so partial files are kept and nothing is deleted.
- Wiring in `HostShell`: routes mapped, the 15 s reaper, leases end at once when an app is paused or revoked or a
  device loses Model control, the idle unload keeps a leased model (and starts its countdown again when the last
  lease ends), and Model control refuses a device load that would replace a leased model (`in_use_by_host`).
- Admin pipe (`ControlHandler`): `negotiation.list`, `negotiation.cancel`, `leases.list`,
  `leases.force_release`; `models.unload` also ends the leases on that slot.

Client library (`src/Portal.AiHost.Client/AiHostClient.Negotiation.cs`): `NegotiateAsync` (an older host answers a
local `refused` with `not_supported` instead of throwing), `GetNegotiationAsync`, `WaitForNegotiationAsync`,
`ConfirmDownloadAndWaitAsync`, `CancelNegotiationAsync`, `AcquireNegotiatedLeaseAsync`, `NegotiateAndEnsureAsync`,
`ListModelLeasesAsync`, and `ModelLease` (heartbeats in the background, released on `DisposeAsync`).

## Decisions taken in phase 1 (please confirm)

- **"Let apps download models automatically"** (default off, setting field only): when on, a negotiation from an app
  on this PC starts the download at once if the model is within `max_auto_download_bytes` (or no cap is set) and its
  licence needs no click-through. Over the cap an interactive app gets the normal `needs-download` question and a
  batch job gets `exceeds_size_cap`. Devices never trigger downloads, whatever the setting.
- **Apps on this PC use the second slot of a kind** for a model that is not already chosen. The first slot stays the
  owner's choice. A paired device that holds the second slot keeps it.
- `memory_impact` and `would_unload` are estimates from the pool's current state; the real eviction happens at load
  time under the runtime's placement gate.
- Version labels: the API section is not tagged with a host version yet.

## Follow-ups after the merge

- The owner's own pick or load in the host window (activate a model, the Load button, the tray) now starts the swap
  cooldown for that slot (`ModelResidencyPool.MarkOwnerChoice`): an app's negotiated load cannot evict it for 60 s.
  Apps still never take the owner's first slot; second slots are not marked.
- `NegotiateAndEnsureAsync` has a trailing optional `onLicenceConsent`. When `offer.ClickThroughRequired` is set, a yes
  from `onDownloadConsent` is not enough: without a licence yes the call returns null and downloads nothing. The consent
  prompt must show the licence name and link.

## Left for later

- UI lane: the consent card in the host window (download offers and licence click-through), the toast for a
  background app's offer, the settings toggle and size cap for automatic downloads, a leases list with force-release,
  and the Host opt-in for device downloads (answer 1). All `.resw` strings.
- Fleet adoption: each Portal app moving from model names to `NegotiateAndEnsureAsync`.
- Not built from the spec yet: the answer-quality feedback store, a server-sent event stream instead of polling,
  peer hosts and external backends (`allow_peer_hosts`, `allow_external_backends` are not in the request contract
  yet; unknown fields are ignored), a push event
  for negotiation changes on the pipe, and `click_through_required` in the catalogue schema.
