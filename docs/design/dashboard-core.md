# Dashboard: phase 1 (core, collectors, admin pipe)

Spec: `docs/specs/host-dashboard.md`. Phase 1 builds the data side and the admin-pipe messages. There is no window page,
no `.resw` string and no HTTP route yet (spec 6.2, assumption 6: v1 is control pipe only). The page, the strings and
the settings controls are the UI lane (UI-09).

## What is built

### Core (`src/Portal.AiHost.Core/Dashboard/`)

- **`DashboardStore`**: one file per local day, `<data>\dashboard-stats\yyyy-MM-dd.json` (`schema_version: 1`, snake_case,
  source-generated JSON context, written with `AtomicFile`). A day holds uptime seconds, host starts and one row per
  (model id, kind): request and token sums, the milliseconds behind each speed (so speeds are weighted, never an
  average of averages), image and video and audio totals, memory last and peak, loaded seconds, idle unloads (count,
  max, up to 32 lag samples for the median), request errors by fixed code, crashes, retries, fallbacks and the GPU
  temperature peak (always absent for now, see below).
  - Debounced writes: changes stay in memory; `Tick()` writes after the flush interval (30 s), `Flush()` and `Dispose()`
    write at once (the host calls `Dispose` at shutdown, after the engines stopped). A failed write keeps the numbers
    for the next try.
  - Day change: the old day is written, the new day is loaded from disk if it exists (a restart continues the day).
  - Retention 30, 90 (default) or 365 days. Pruning runs when the day changes, when retention changes and after a
    write.
  - Corrupt, truncated or oversized (over 4 MiB) day files are skipped when reading and replaced atomically by the next
    write of that day. Nothing blocks. Rows read from disk are forced back inside the rules (ids, codes, bounds,
    no negatives), so a hand-edited file cannot widen them.
- **`DashboardRules`**: what may be stored. Model ids must match `^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$` (catalogue and
  store ids all do), kinds come from a fixed list, error codes must be snake_case words of at most 40 characters.
  Anything else is replaced by `other`, `other` or `unknown_error` before it reaches a row. A model's display name is
  looked up at read time from the catalogue and is never written to a file.
- **`DashboardCollector` / `DashboardRequestScope`**: the request hook. Used by `AiHostRuntime.ChatAsync` (inside the
  existing activity scope). It records requests, the engine's own token counts, time to first token (streaming only), prompt
  speed (prompt tokens over the time to first token), generation speed (completion tokens over the time from the first
  token to the end when streaming, over the whole call when not) and API error codes (`ApiException.Code`; other failures
  become `engine_error`). A cancelled wait records nothing. It never throws into the request.
- **`DashboardSampler`**: reads the engines that are ready with the existing `IProcessUsageProbe` (working set and
  dedicated graphics memory per process, the same probe `UsageSampler` uses), records the current and peak memory per
  model and adds loaded seconds. The host timer calls it every 5 s.
- **Generation jobs**: `GenerationService` records image and video jobs (`RecordGenerationJob`: steps, sampling time
  from the first sampling progress to the end of the run, total render time, images, video seconds) and job failures
  by code.
- **Engine events**: `EngineSupervisor` has two new events, `IdleUnloaded` (kind, model, exit lag in ms; the lag
  `fleet/host-unload-lag` already measured) and `CrashRecorded` (kind, model, whether a restart follows).
  `BackendFallback` already existed. `HostShell` subscribes and feeds the store.
- **`CloudPriceEstimates`**: reads and validates the user's `<data>\cloud-price-estimates.json` (schema in spec 4.2),
  names the bad field instead of throwing, creates the starter template with `FileMode.CreateNew` (an existing file is
  never opened for writing) and does the estimate maths in `decimal` (spec 4.3). **No price is built in**: the template
  has every rate at 0 and no example model, and a file with only zeros counts as not configured, so there is never a fake
  `0.00` saving.
- **`DashboardAggregator`**: pure functions from day files to `DashboardSnapshot` (model rows, daily series, estimate).
  A missing measurement is `null`, never 0, and nothing divides by zero.
- **`DashboardExporter`**: CSV and JSON. File names are `portal-ai-host-dashboard-<local time>.csv|json`, then
  ` (2)`, ` (3)`; the file is created with `CreateNew`, so a race cannot overwrite. CSV has an `# Estimate` comment line and
  the column `estimated_vs_cloud_estimate`; JSON has `is_estimate: true` and the disclaimer at the top and in the estimate.
- **`DashboardService`**: the facade the pipe uses (`Get`, `Export`, `Clear`, `PricesStatus`, `CreatePricesTemplate`,
  `Tick`).

### Contracts and host

- `DashboardMessages.cs` (namespace `Portal.AiHost.Contracts.Control`) and entries in `AiHostJsonContext`.
- Control messages: `dashboard.get` (payload optional: range `24h|7d|30d|all`, optional `model_id`), `dashboard.export`
  (format, range, optional existing absolute `output_directory`; default `<data>\exports\`), `dashboard.clear`,
  `dashboard.prices.status`, `dashboard.prices.create_template`. All are wired in `ControlHandler` and answer
  `feature_disabled` when the dashboard is not running.
- `HostShell.Dashboard.cs`: creates the store under the data root, starts the 5 s timer, subscribes to the engine events.
  Not started under a test data root unless `HostShellOptions.DashboardInTestMode` is set (tests only).

## Privacy and bounds statement

- Local only: nothing leaves the PC; there is no HTTP route and no network code.
- Stored: numbers, model ids from the catalogue or store, model kinds, durations and fixed error codes. Never a prompt,
  an answer, a message, a transcript, a file path, a file name, an exception message or any user content. Every public
  entry point of the store sanitises its text arguments (`DashboardRules`), and the privacy test feeds sentences, paths
  and multi-line text into all of them and proves none appear in any written file or snapshot.
- Bounds: retention 30/90/365 days; a day file is capped at 256 KiB (rows with the fewest requests go first); the folder
  at 16 MiB (oldest days go first, today is never dropped); 64 named model rows per day (the rest share one `other` row per
  kind); 16 error codes per row; 32 idle-lag samples per row; the price file at 64 KiB.
- Deletion: the only `File.Delete` calls on stats are in `DashboardStore.TryDeleteOwn`, which first re-checks that the
  path is a regular file directly inside `dashboard-stats\`, named `yyyy-MM-dd.json`, not a reparse point or link, with
  exact parent equality; the folder itself must not be a link. There is no recursion. Clear history, retention and the
  folder cap all go through it. `cloud-price-estimates.json`, `settings.json`, `device-stats\`, models and export files
  are never touched.

## Spec section 10: decisions taken

| # | Decision |
| --- | --- |
| 1 | `llama-server` timings are **not** used. Speeds come from the measured request times and the engine's token counts. Prompt speed is only known for streamed requests (prompt tokens over time to first token); non-streamed requests show generation speed over the whole call and leave prompt speed and first token unknown (`null`). A time under 50 ms gives no speed. |
| 2 | Memory per model is the existing probe's working set plus dedicated graphics memory of the engine process. The `Shared Usage` counter is not read (unverified). On unified-memory hardware the reading is what the probe gives; `is_unified_memory` is reported so the UI can label it. The planned figures stay in `models.residency`. |
| 3 | GPU temperature: no read-only sensor exists in the code base (`NvmlProbe` reads no temperature), and phase 1 adds no driver DLL P/Invoke. `gpu_temp_c` and `gpu_temp_peak_c` stay `null` (omitted from JSON) and the UI hides them. `RecordGpuTemperature` and the stored peak are ready for a later sensor. |
| 4 | Image and video `sec_per_step` uses the time from the first `sampling` progress to the end of the run (this includes decode and save), without changing the engine protocol; the render time covers the whole run. When no sampling progress arrives, the render time stands in. |
| 5 | Electricity offset is off by default, uses only the user's own `rate_per_kwh` and `estimated_watts_active`, and uses the summed active time of the models in range. |
| 6 | No HTTP route (control pipe only). |

Other choices: retention 90 days; the flush interval 30 s; uptime counts timer ticks (a tick longer than 5 minutes, such as
after sleep, adds at most 5 minutes); `range` `24h` means the current local day; export names use local time.

## Hooked since the first cut

- **Speech and transcription**: `SpeechJobManager` (speech jobs) and `VoiceService.TranscribeAsync` (`POST /v1/audio/transcriptions`)
  call `RecordAudioJob` (kind `speech` or `transcription`, model id `portal-voice`, wall time from a `Stopwatch`, audio seconds
  from the result or the recording) and `RecordError` with the error code on failure. The host sets `VoiceService.Dashboard`
  after the store starts. Nothing of the text, voice or recording passes through.
- **Embeddings and rerank**: `AiHostRuntime` records one `RecordRequest` per call (kind `embedding` or `rerank`, prompt tokens
  from the engine's usage, zero completion tokens, active time from a `Stopwatch` started when the engine starts). A failure
  after the engine started is a request with an error code; a failure while loading is `RecordError` only. A cancelled call
  records nothing. The numbers are written before the answer is sent.
- **Upscale jobs**: image upscales call `RecordGenerationJob` (kind `upscale`, model name of the upscale model file without
  folder or extension, one image, no steps) and video upscales the same with the model id `video-<tier>`. `RecordGenerationJob`
  fits because an upscale job is a timed render with a count of finished outputs; `RecordRequest` would add tokens that do
  not exist. Failures call `RecordError` with the error code. A video upscale that is resumed counts each finished run.

## Not built yet

- The "Report metric or sensor issue" action, local learning back into the estimators (spec section 8) and the UI.

## For the UI lane (UI-09)

- Call `dashboard.get` with a range; poll about every 5 s while the page is open. Use `live.models` for the current
  memory and `models` for the table. Hide the temperature card and column while `live.gpu_temp_c` is absent.
- Show the word "Estimate" next to every money figure (`estimate.is_estimate` is always true). `estimate.configured`
  false with `valid` true means "set your reference prices": offer `dashboard.prices.create_template`, then open
  `dashboard.prices.status.path` in the default editor. `valid` false: show `validation_error` (the field name).
- Export returns the path of the new file; clear returns the number of removed files and must be confirmed first.
- Null speed, first token, speed per step or real-time factor means unknown: show a dash, not 0.
- Add the localised strings to all 20 `Resources.resw` files; nothing in this phase touched them.
