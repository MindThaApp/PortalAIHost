# Multi-model residency pool: phase 1 (core, read-only API, admin pipe)

Spec: [docs/specs/host-multi-model.md](../specs/host-multi-model.md). Phase 1 builds the host side only. The WinUI
pages and the `.resw` strings are the UI lane (section "Left for the UI" below).

## Ratified answers to spec section 9

1. **Slots:** v1 keeps the existing fixed slot set (`chat`, `chat.2`, `embedding`) plus the transient `generation`
   reservation. No dynamic slots. Voice runs in its own service on this host and is not an engine slot, so it is not
   evicted by the pool.
2. **Unload ships, Pin is deferred.** The pool already carries a `Pinned` flag (`ResidentModel.Pinned`,
   `pinned` on the wire). In v1 it is set from the kind's existing "Keep loaded" setting, so a kept-loaded model is
   never evicted. A per-model Pin control (`models.set_pinned`) is not built.
3. **Gaming pause is unchanged.** No new eviction of chat or embedding engines on gaming pause.
4. **Learnt out-of-memory margins live in memory only** and reset when the host restarts.

## What phase 1 built

Core (`src/Portal.AiHost.Core/Runtime/ModelResidencyPool.cs`, pure and tested without engines):

- `GpuResidencyBudget`: spec 3.2. `BestGpu` memory (unified capped at RAM), percent clamped to 25..90 (default 70),
  at least 1 GB, at most total minus max(0.5 GB, 10 %), and on unified memory at most the RAM limit. An older saved
  `gpu_memory_limit_bytes` reads as its rounded share until a percent is chosen.
- `LruEviction`: spec 4.1/4.2. Candidates are ready, idle (no running request), not pinned, evictable and not the
  target slot, ordered by last use, then load time, then ordinal slot key. `SelectForDeficit` (unified memory counts
  RAM and VRAM as one pool) and `SelectUntilFits` (shortest prefix that passes a dry run). Both return null, never a
  partial set, when the candidates cannot cover the need.
- `ModelResidencyPool`: per-slot running-request count and last use (injected `TimeProvider`), eviction and
  out-of-memory counters, and per-model margins (10 % of the planned bytes per OOM, at least 512 MB, at most 8 GB).

Runtime (`AiHostRuntime.Residency.cs`, hooks in `AiHostRuntime.cs`):

- **Admission (spec 3.3/4.1):** inside the existing placement gate, after the existing device-claim rule. Only when
  the planner refuses with `insufficient_memory`, the host dry-runs the load with the least recently used idle engines
  removed (one more at a time, the same planner and `CommittedExcept` the normal path uses). Only if a prefix makes
  the model fit are those engines stopped (engine process only) and the load goes on with that decision. Otherwise
  nothing is stopped and the original refusal is thrown. Victims are re-checked for a new request just before stopping.
- **Who can be evicted:** only engines in the host's own supervisor set. Never a device's `chat.2` (stopping it
  ends the device's model, see `LoadForRequestAsync`), never a kept-loaded kind, never a busy engine, never other
  apps' models ("Works with" backends are not supervisors) and never a running image or video job.
- **Busy tracking:** every queue lease the runtime takes (`AcquireTrackedAsync`) counts as a running request on its
  slot until the lease ends; this also stamps last use.
- **OOM degradation (spec 4.3):** when an engine start fails with `insufficient_memory` although the planner said it
  fits, the margin is recorded, the next idle LRU engine is stopped and the start is retried once. With nothing to
  stop the original error stands; the existing failure path gives the reservation back. A model with a learnt margin
  gets idle engines stopped before its next load when planned memory plus margin would pass the RAM limit or GPU budget.
- **Budget reduction (spec 8.1):** `EnforceGpuBudgetAsync` stops idle engines, LRU first, until the planned video
  memory fits the new budget or no idle engine is left.
- **Unload by model:** `UnloadModelAsync(slot | model_id, force)` reuses `UnloadAsync`; busy without force is
  `model_conflict`, unknown is `not_found`.

API (all additive, documented in [docs/api-v1.md](../api-v1.md)):

- `GET /host/status`: `loaded_models`; `memory.gpu_budget_percent`, `vram_budget_bytes`, `vram_budget_free_bytes`,
  `gpu_budget_enforced`. `vram_free_bytes` keeps its old meaning (the spec's change of it would break current UIs).
- `GET /host/performance`: `gpu_memory_budget_percent`, `gpu_memory_budget_bytes`, `loaded_models`,
  `ranges.gpu_memory_budget_percent`.
- New `GET /host/models/loaded` (`ResidencyStatus`), listed as `models.loaded` in capabilities. Route class `Status`
  in `RouteCapabilities`: read-only, ids, names and bytes only, so devices and tool tokens may read it like
  `/host/status`. Other methods on the path stay unlisted (refused for devices and tools).
- Admin pipe: `models.residency`, `models.unload`, `memory.set_budget_percent` (DTOs in Contracts, registered in
  `AiHostJsonContext`). The busy check of `models.unload` runs before the device claim is touched.

## Phase 1 decisions beyond the four answers (settled)

Settled by the coordinator on 2026-12-11; no owner decision is needed. Waiting for a busy model to finish before evicting it (spec 4.2 case A) is deliberately left for a later phase.

- **The default 70 % is shown, not enforced.** Enforcing it by default would make chat and embedding unload each other
  on an 8 GB card where both fit today (6 GB + 0.6 GB > 5.6 GB) and would spill loaded models to the processor
  without any setting the user touched. The budget is enforced once the user chooses one (`memory.set_budget_percent`
  writes the percent and the derived `gpu_memory_limit_bytes`, which the planner already honours).
  `gpu_budget_enforced` tells the UI which case it is.
- **Eviction happens on refusal, not to avoid partial offload.** When the planner fits a model by putting some layers
  on the processor, nothing is evicted (avoids thrashing between two models that fit together today).
- **No wait-for-busy (spec 4.2 case A):** when only busy engines hold the memory, the load is refused at once with
  `insufficient_memory`, exactly as before. Waiting on a release signal with `: portal` keepalives is left for later.
- `generation` entries report `kind: "generation"` (the reservation does not say image or video).

## Left for the UI lane (and later phases)

- Settings > Speed: GPU budget slider (`Anchor_gpubudget`, 25..90 step 5) calling `memory.set_budget_percent`, with
  the live "70 % - 5.6 GB of 8 GB" readout from `GET /host/performance`; search index entry.
- Models and Home: loaded-models list from `status.loaded_models` with state chip, footprint and an Unload button
  (`models.unload`, disabled while `active_requests > 0`); "Loaded" badge; "Unload all".
- `IHostControl` / `PipeHostControl` methods for the three pipe commands, and the `.resw` keys in all 20 locales.
- Later: per-model Pin (`models.set_pinned`), wait-for-busy admission, eviction on new ease-off reservations,
  thrash detection in `/host/health`, residency metrics (hit rate, load latency).

## Files

Model files are never deleted, moved or written by any of this: every eviction and unload is `IEngineSupervisor.StopAsync`.
