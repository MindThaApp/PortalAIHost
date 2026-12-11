# Overnight queue: phase 1 (core and platform)

Spec: `docs/specs/host-overnight-queue.md`. Phase 1 builds the data side, the scheduler, the runner and the admin pipe
messages. There is no window page, no strings and no toast yet; those are the UI phase.

## What is built

### Core (`src/Portal.AiHost.Core/Overnight/`)

- **`OvernightQueueService`**: the persisted queue in `<data>\overnight-queue.json` (`schema_version: 1`), written only
  with `AtomicFile` after every change. Items carry `kind`, `title`, `status`, `order_index`, `attempt_count`,
  `resume_count`, `service_job_id`, `output_path`, `error_code` and times. The file also holds the schedule, the last
  morning report and the private payloads (prompts, upload ids) keyed by `payload_ref`. A payload is cleared as soon as its
  item ends (completed, failed, skipped, cancelled) or is removed. Payloads are never part of a report or of the events
  feed.
  - Enqueue checks the kind, a short title (1 to 80 characters, no control characters, not the prompt or a long piece
    of it) and inputs that match the kind. It also enforces a queue limit (200).
  - An unreadable file, or one with a newer schema version, is renamed beside itself to
    `overnight-queue.unreadable-<time>.json`, with ` (2)`, ` (3)` and so on if that name is taken, and the queue starts
    empty. Nothing is deleted or overwritten.
  - A failed save keeps the previous file (`AtomicFile`). The queue in memory is saved again at the next change.
  - Crash recovery (spec 5.1) handles items left `running`, in this order:
    1. The output the generation sweep published for the item's job (`...-<jobId>.ext`) marks the item completed.
    2. A job the generation service still reports as succeeded marks it completed, with its file.
    3. A job the service still has queued or running is re-attached, not submitted twice.
    4. Otherwise the item is queued again while `attempt_count < 2`. After that it is skipped with
       `interrupted_by_crash`.
- **`OvernightScheduleEvaluator`**: decides when a job may start.
  - Quiet hours (`HH:mm` local), including windows that span midnight. A start equal to the end is an empty window.
  - Idle threshold, 5 to 60 minutes.
  - Modes: `quiet_or_idle` (the default), `quiet_only`, `idle_only`, `run_now` and `paused`. `resume_mode` remembers the
    trigger mode, so Resume and the end of Run now go back to it.
  - Ease-off gates: another app's ease-off lease (always on), full screen, GPU busy and battery. Each of the last three
    has its own toggle.
  - A 60-second cooldown after the last ease-off reading, so alt-tabbing does not make the queue start and stop.
  - The clock, the sensors and idle time are injected (`TimeProvider`, `IOvernightSensors`, `IIdleTimeProvider`).
- **`OvernightQueueRunner`**: runs one job at a time.
  - The wake lock (`ISleepBlocker`) is taken right before the engine run and released in `finally`. That covers success,
    failure, exceptions, user cancel, pause with stop, ease-off preemption and shutdown. It is never held while the queue
    is empty, waiting or paused.
  - On every 3-second tick while a job runs, an ease-off rule that is on stops the job. The item goes back to the front
    with `resume_count + 1` and the attempt is not counted.
  - When the queue drains after at least one item ran, the runner writes the morning report and raises
    `MorningReportReady`. The report has counts, total runtime, output folders and the items. After that, Run now
    returns to the saved mode.
  - Feed events go through `UnattendedBatchScheduler.RecordJobEvent` with the user's title only: `queued`, `running`,
    `paused_gpu`, `paused_battery`, `done`, `failed`, `cancelled`, and `skipped`.
- **`GenerationOvernightExecutor`** (`IOvernightJobExecutor`) submits work in-process to the host's own
  `GenerationService`, the same code behind `POST /host/image/jobs`, `/host/video/jobs`, `/host/image/upscales` and
  `/host/video/upscales`. It then follows the job to the end.
  - Outputs are published by the service through `GenerationOutputFolder`: unique names, never an overwrite. Partial
    files are cleaned by the service, only inside `<root>\.work\<jobId>`.
  - The service still gates models by build flavour (`IsStoreBuild`). The queue has a `KindAllowed` hook for kind-level
    gating; every phase-1 kind ships in both builds.
  - Small additions to `GenerationService`: `CancelUpscaleAsync` and `CancelVideoUpscaleAsync`, which the DELETE routes
    now use too; `GetVideoUpscale`; and read-only result-path lookups (`GenerationService.Overnight.cs`).

### Platform

- `Win32IdleTimeProvider` (`Platform.Windows/Usage`): `GetLastInputInfo`, a read-only query that handles the 32-bit tick
  count wrapping around.
- The real sensors are wired in `HostShell.StartOvernight`:
  - full screen: `EaseOffSensors.IsFullscreen`;
  - GPU: `UnattendedBatchScheduler.IsPausedForInteractiveGpu` (GPU pressure busy or the gaming pause), or
    `EaseOffSensors.IsGpuBusy`;
  - leases: `AiHostRuntime.EaseOffLeaseActive`;
  - battery: `EaseOffSensors.IsOnBattery`.
- The wake lock is the existing `PowerRequestSleepBlocker`. `Program` passes it in; tests and test mode use no wake lock.
- Recovery runs in the background after the generation service has restored its jobs. The runner starts after that.
  On quit, the runner stops before the generation service, so a running item goes back to the queue.

### Admin pipe (no HTTP route)

Every message answers `OvernightQueueReport`: schedule, items without payloads, last morning report, `state`,
`pause_reason` and `keeping_awake`.

| Message | Payload |
|---|---|
| `overnight.get` | none |
| `overnight.enqueue` | `OvernightEnqueueCommand` (`kind`, `title`, `payload`) |
| `overnight.reorder` | `OvernightReorderCommand` (`id`, `to_index` among waiting items) |
| `overnight.remove` | `OvernightItemCommand`; a running item is cancelled first |
| `overnight.clear_finished` | none |
| `overnight.pause` | `OvernightPauseCommand` (`stop_current`), optional |
| `overnight.resume`, `overnight.run_now` | none |
| `overnight.save_schedule` | `OvernightSchedule` |
| `overnight.mark_report_read` | none |

## Not built yet

- **Transcription.** It is part of the schema and can be enqueued (`payload.audio_path`). The runner skips it with
  `not_supported_yet` and does not wake the PC. Still open: chunking past `voice.max_transcribe_seconds` (spec open
  question 1) and `<root>\transcripts\` publishing.
- **UI phase:**
  - `OvernightQueuePage`, the Home morning report card, the Settings > Speed & Power card (`Anchor_overnight`) and
    "Add to Overnight Queue" on Try It;
  - `.resw` strings in all 20 locales;
  - the `AppNotificationManager` toast, which should subscribe to `MorningReportReady` through a pipe push event, still
    to be added;
  - `OvernightFeedbackStore` (spec section 8).
- **Pipe push.** No event is pushed on status changes yet; the window polls `overnight.get`.
- **Upscale inputs.** Upscale items refer to an upload or job id of `payload.owner_app_id`. A path-based source for
  user files still needs an upload step in the UI phase.
- **Lower priority when easing off.** A running job is stopped, not slowed down: the spec's `ApplyTuning` path is not
  used.
