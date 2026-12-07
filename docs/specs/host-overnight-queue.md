# Portal AI Host — Overnight Queue Specification (`host-overnight-queue`)

- **Status:** Draft (Wave B Specification — Spec First, pending coordinator review)
- **Branch:** `fleet/host-spec-overnight-queue`
- **Target Repo:** `PortalAIHost` (`Portal.AiHost.Core`, `Portal.AiHost.Platform.Windows`, `PortalAIHost.App`)
- **Depends On (Merged):**
  - `UnattendedBatchScheduler` (`src/Portal.AiHost.Core/Services/UnattendedBatchScheduler.cs`)
  - `GET /v1/events/feed` (`ApiPipeline.MapEventsFeed` in `src/Portal.AiHost.Core/Api/ApiPipeline.cs`, `docs/api-v1.md`)
  - `GenerationOutputFolder` (`src/Portal.AiHost.Core/Generation/GenerationOutputFolder.cs`)
  - `AtomicFile` (`src/Portal.AiHost.Core/Settings/AtomicFile.cs`)
  - `GpuPressureTracker` (`src/Portal.AiHost.Core/Runtime/GpuPressure.cs`)
  - `EaseOffLeases` & `AiHostRuntime.EaseOff` (`src/Portal.AiHost.Core/Runtime/EaseOffLeases.cs`, `src/Portal.AiHost.Core/Runtime/AiHostRuntime.EaseOff.cs`)
  - `EaseOffSensors` & `PowerStatus` / `PowerRequestSleepBlocker` (`src/Portal.AiHost.Models.Windows/Power/EaseOffSensors.cs`, `src/Portal.AiHost.Models.Windows/Power/PowerStatus.cs`)

---

## 1. Goal & Scope

Give desktop users a friendly, unattended **Overnight Queue** UI and durable batch runner built directly on top of the merged `UnattendedBatchScheduler`. Users can queue heavy local workloads — **image/video renders**, **image/video upscales**, and **audio transcriptions** — and choose **"Run at night / when idle"** so their PC completes the work while they are away, pauses automatically if they play a game or use the GPU, keeps the PC awake *only* while jobs are actively executing, lets the PC sleep as soon as the queue finishes or pauses, and presents a concise **Morning Report** with clickable links to newly created output files.

### Non-Goals
- No cloud scheduling, remote push notifications, or telemetry upload (everything is 100% local on the user's PC).
- No destructive file operations: existing user files are never modified or overwritten.
- No prompt, audio, or document text is ever stored in the titles-only `GET /v1/events/feed` log.
- No modifications to `catalogue/catalogue-gen.json*`.

### Store vs Personal
- **Ships in both Store and Personal builds:** The Overnight Queue scheduler, wake-lock manager (`ISleepBlocker`), Morning Report toast/card, and `OvernightFeedbackStore` ship in **both** the Microsoft Store build (`STORE_BUILD` / `-p:StoreBuild=true`) and Personal builds using only standard Windows APIs (`SetThreadExecutionState` / `PowerRequestSleepBlocker`, `GetLastInputInfo`, `AppNotificationManager`).
- **Build-flavour job gating:** Overnight Queue only enqueues and runs job kinds and models permitted in the active build flavour (for example, Store builds exclude Personal-only LoRA training or non-commercial model presets, while Personal builds can schedule any engine enabled in that build).

---

## 2. Architecture & Integration with Existing Host Services

The Overnight Queue splits cleanly into three layers that mirror the existing `PortalAIHost` solution layout:

```
┌──────────────────────────────────────────────────────────────────────┐
│ PortalAIHost.App (WinUI 3)                                           │
│  • OvernightQueuePage / HomePage Morning Report card                 │
│  • Settings > Speed & Power (Anchor_overnight)                       │
│  • AppNotificationManager (Morning Report Windows toast)             │
│  • OvernightQueueViewModel + PipeHostControl (admin pipe)            │
└───────────────────────────────┬──────────────────────────────────────┘
                                │ Local Admin Named Pipe / Loopback API
┌───────────────────────────────▼──────────────────────────────────────┐
│ Portal.AiHost.Core                                                   │
│  • OvernightQueueService (persistent FIFO/reordered job queue)       │
│  • OvernightScheduleEvaluator (quiet hours + idle + ease-off gates)  │
│  • UnattendedBatchScheduler (existing: GPU pause flag + titles feed) │
│  • GenerationOutputFolder + AtomicFile (unique non-overwriting I/O)  │
│  • OvernightFeedbackStore (local-only preference tuning)             │
└───────────────────────────────┬──────────────────────────────────────┘
                                │ Abstractions (ISleepBlocker, IIdleTimeProvider, IEaseOffSensors)
┌───────────────────────────────▼──────────────────────────────────────┐
│ Portal.AiHost.Platform.Windows                                       │
│  • OvernightWakeLock (SetThreadExecutionState / PowerRequest)        │
│  • Win32IdleTimeProvider (GetLastInputInfo)                          │
│  • EaseOffSensors (SHQueryUserNotificationState, PowerStatus)        │
└──────────────────────────────────────────────────────────────────────┘
```

### 2.1 Building on `UnattendedBatchScheduler`
Currently `UnattendedBatchScheduler` (`src/Portal.AiHost.Core/Services/UnattendedBatchScheduler.cs`) provides:
- `IsPausedForInteractiveGpu` and `UpdateInteractiveGpuState(bool fullscreenOrGameActive)` (already subscribed to `GpuPressureTracker.StateChanged` in `AiHostRuntime` lines 143–144).
- `CanRunNextBatchJob()` returning `!_pausedForInteractiveGpu`.
- `RecordJobEvent(string jobId, string title, string status)` and `GetReadOnlyFeed(int limit = 50)` exposed via `GET /v1/events/feed`.

**Extensions to `UnattendedBatchScheduler` (additive, backward-compatible):**
- Keep `GET /v1/events/feed` strictly titles-only (`job_id`, `title`, `status`, `timestamp`) — never place prompts, file contents, or transcript text into `title`.
- Emit concise status events for overnight queue transitions: `"queued"`, `"running"`, `"paused_gpu"`, `"paused_battery"`, `"done"`, `"failed"`, `"cancelled"`.
- Combine `GpuPressureTracker` (`GpuPressureStates.Busy`), `EaseOffSensors.IsFullscreen()`, `EaseOffLeases.Any`, and `PowerStatus.IsOnBattery()` (when "Pause on battery" is enabled) into a single gating predicate `CanRunNextBatchJob()` (or `GetPauseReason()` returning `null | "gpu_busy" | "fullscreen" | "app_busy" | "battery" | "user_paused"`).

### 2.2 Supported Job Types & Existing Host Routes
Each queued item stores a compact, validated job descriptor referencing existing host capabilities (see `docs/api-v1.md`):

| Job Kind | Underlying Host Pipeline / Route | Output Location |
|---|---|---|
| **Image Render** (`image_render`) | `POST /host/image/jobs` (image generation engine) | `<root>\images\` (`.png` / `.jpg`) |
| **Video Render** (`video_render`) | `POST /host/video/jobs` (video generation engine + optional MP4 conversion) | `<root>\videos\` (`.mp4` / `.avi`) |
| **Image Upscale** (`image_upscale`) | `POST /host/image/upscales` (`portal-upscale.exe`, tiers `fast`/`balanced`/`best`) | `<root>\images\` (`.png`) |
| **Video Upscale** (`video_upscale`) | `POST /host/video/upscales` | `<root>\videos\` (`.mp4`) |
| **Transcription** (`transcription`) | `POST /v1/audio/transcriptions` (Whisper local voice engine) | `<root>\transcripts\` (`.txt` and/or `.srt`) |

> **ASSUMPTION:** Existing `POST /v1/audio/transcriptions` (`docs/api-v1.md` §Speech to text) enforces `voice.max_transcribe_seconds` (120 s) per request. For longer overnight recordings (e.g., lectures or podcasts), the overnight transcription runner will either chunk audio into overlapping segments within `max_transcribe_seconds` and stitch the transcript, or enforce the same limit with a clear pre-queue validation warning. This chunking behaviour should be confirmed before coding.

---

## 3. Scheduling: "Run at Night / When Idle"

Users choose a scheduling mode per queue (with a quick toggle on the Overnight Queue header):

1. **Run at night / when idle (default):** Jobs start automatically when **either** of the configured triggers is satisfied (or **both**, selectable via a compact mode selector: *Quiet hours OR idle* [default], *Quiet hours only*, *Idle only*):
   - **Quiet-hours window:** Configurable local start and end time (default `23:00` – `07:00`). Supports overnight wraparound (`start > end`, e.g., `23:00` to `07:00` spans midnight) as well as daytime windows (`start < end`). Evaluated using `TimeProvider` local time so unit tests can drive exact clock transitions deterministically.
   - **Idle threshold:** Configurable user inactivity duration (default `10 minutes`; allowed range `5` – `60` minutes). Measured on Windows via `GetLastInputInfo` (`user32.dll`, `LASTINPUTINFO.dwTime` compared against `Environment.TickCount64` with 32-bit wraparound handling).
2. **Run now (manual override):** Starts draining the queue immediately while still respecting gaming/GPU ease-off unless the user explicitly overrides.
3. **Paused (manual):** Halts dispatch of new jobs; any in-flight job finishes its current step or is cooperatively cancelled if the user clicks Pause & Stop Current.

### 3.1 Gaming, GPU & Ease-Off Preemption
Before starting each queued job — and on every `AiHostRuntime.EaseOffPollInterval` (3 s) tick while a job runs — `OvernightScheduleEvaluator` checks:
1. **`EaseOffSensors.IsFullscreen()`** (`SHQueryUserNotificationState` returning `QUNS_BUSY`, `QUNS_RUNNING_D3D_FULL_SCREEN`, or `QUNS_PRESENTATION_MODE`).
2. **`GpuPressureTracker.Current.State == GpuPressureStates.Busy`** (other-process GPU utilisation ≥ 50% or free VRAM < 15% with other-process VRAM ≥ 20%, already debounced with `EnterSamples = 3`, `ClearSamples = 5`).
3. **`EaseOffLeases.Any`** (another local Portal app called `POST /host/ease-off`).
4. **`PowerStatus.IsOnBattery()`** (when the user's "Pause on battery" setting is ON — default ON on laptops).

**Preemption behaviour:**
- **Between jobs:** No new job is started while any ease-off condition is active. The queue status transitions to `Paused (gaming / GPU busy)` or `Paused (on battery)` and releases the wake lock immediately.
- **During an active job:**
  - If the active engine supports cooperative pause/yield, the runner pauses or lowers priority via `AiHostRuntime.ApplyTuning` (`ProcessPriorityClass.Idle`, half CPU ceiling).
  - For GPU-bound renders/upscales when a fullscreen game starts (`QUNS_RUNNING_D3D_FULL_SCREEN` or `GpuPressureStates.Busy`), the runner **preempts** the active job cleanly (cancels the current engine run, cleans partial files **strictly inside Host's own work directory** `<root>\.work\<jobId>\` — never touching external or user folders — returns the item to the front of the queue with status `paused_gpu` and `ResumeCount++`, and releases the wake lock).
  - Once all ease-off conditions clear and remain clear for a cooldown window (default `60 s`, avoiding flap between game alt-tabs), the queue automatically resumes if still within the schedule window (or idle).

---

## 4. Power Management & Sleep Safety

A core invariant of the Overnight Queue is: **never leave the PC unable to sleep after work finishes, pauses, cancels, or crashes.**

### 4.1 Wake-Lock Mechanism
- **Win32 `SetThreadExecutionState`:**
  - Official reference: [SetThreadExecutionState function (winbase.h) — Microsoft Learn](https://learn.microsoft.com/en-us/windows/win32/api/winbase/nf-winbase-setthreadexecutionstate).
  - **Acquire:** Call `SetThreadExecutionState(EXECUTION_STATE.ES_CONTINUOUS | EXECUTION_STATE.ES_SYSTEM_REQUIRED)`.
    - `ES_DISPLAY_REQUIRED` is **intentionally omitted** so the monitor can power off normally overnight.
    - `ES_AWAYMODE_REQUIRED` is **intentionally omitted** so explicit user sleep requests (power button / Start > Sleep) are respected.
  - **Release:** Call `SetThreadExecutionState(EXECUTION_STATE.ES_CONTINUOUS)` to clear `ES_SYSTEM_REQUIRED` and restore normal idle-sleep eligibility.
  - **Thread-affinity requirement:** Because `SetThreadExecutionState` is per-thread, all acquire and release calls MUST execute on a single dedicated STA/worker thread owned by `OvernightWakeLock` (or dispatch to that thread), never across arbitrary thread-pool threads.
- **Alternative / Complementary Handle-Based API (`PowerRequestSleepBlocker`):**
  - Note that `Portal.AiHost.Platform.Windows` already ships `PowerRequestSleepBlocker : ISleepBlocker` (`src/Portal.AiHost.Models.Windows/Power/PowerStatus.cs`, lines 37–112) using `PowerCreateRequest` / `PowerSetRequest(PowerRequestSystemRequired)` / `PowerClearRequest` / `CloseHandle`.
  - Both mechanisms clear automatically if the host process crashes (the OS tears down thread execution states and kernel handles on process exit).
  - The overnight runner MUST depend on the `ISleepBlocker` abstraction (`IDisposable Acquire(string reason)`) so tests can inject a deterministic `FakeSleepBlocker` and verify exact acquire/release pairing.
  - > **ASSUMPTION:** Implementation will either provide an `ExecutionStateSleepBlocker : ISleepBlocker` backed by a dedicated thread calling `SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED)` / `SetThreadExecutionState(ES_CONTINUOUS)` (matching the explicit spec requirement) or unify with `PowerRequestSleepBlocker`; either way, `ISleepBlocker` guarantees `IDisposable` RAII semantics and `powercfg /requests` / sleep-timer verification.

### 4.2 Strict Acquire / Release Invariant
```csharp
// Structural invariant inside OvernightQueueRunner.ExecuteJobAsync:
using var wakeLock = _sleepBlocker.Acquire($"Portal AI Host overnight job {job.Id}");
try
{
    await RunJobCoreAsync(job, linkedCts.Token).ConfigureAwait(false);
}
finally
{
    // wakeLock.Dispose() ALWAYS runs on completion, exception, cancellation, or gaming preemption.
    // Outside this scope, activeWakeLocks == 0 and Windows is free to sleep.
}
```

- **When acquired:** Immediately before starting an active job's engine invocation. Never acquired while the queue is empty, waiting for quiet hours, waiting for idle, or paused for gaming/battery.
- **When released:** Guaranteed in `finally` / `using` disposal on:
  1. Job completion (succeeded).
  2. Job failure (engine error, OOM, I/O error).
  3. User cancel or Pause.
  4. Gaming / GPU / battery preemption.
  5. Host shutdown (`HostStopping` token) or process crash (OS auto-release).
- **Zero-leak guarantee:** Between jobs, if no next eligible job can start immediately, the wake lock is NOT held; the PC returns to normal Windows sleep policy immediately.

---

## 5. Crash-Safe Queue Persistence & Output Safety

### 5.1 Queue State File
- Stored under the host's local app-data folder as `overnight-queue.json` and written exclusively via `AtomicFile.Write` (`src/Portal.AiHost.Core/Settings/AtomicFile.cs` — unique `.pah-tmp` file, `FileOptions.WriteThrough`, `Flush(flushToDisk: true)`, then atomic `File.Replace` / `File.Move`).
- Schema (versioned, `"schema_version": 1`):
  - `schedule`: `{ mode, quiet_start_local, quiet_end_local, idle_minutes, pause_on_battery, pause_on_fullscreen, pause_on_gpu_busy }`
  - `items[]`: `{ id, kind, title, created_at, status, order_index, payload_ref, attempt_count, output_path, error_code, started_at, finished_at }`
  - `last_morning_report`: `{ run_id, started_at, finished_at, completed_count, failed_count, skipped_count, total_runtime_seconds, items[] }`
- **Privacy:** `title` is a short user-visible label (e.g., `"Upscale IMG_4021.png (2x)"` or `"Render #3"`). Raw prompts/inputs stay in the host's private job payload store and are purged once the job completes or is cancelled.
- **Crash recovery on startup:**
  1. `GenerationOutputFolder.SweepStaleWork()` runs first (existing crash-sweep logic: finished non-empty partials publish to unique names; running/cancelled partials are deleted; unknown/failed leftovers move to `<root>\recovered\`).
  2. Any queue item left in `status == "running"` at startup is reconciled against `SweepResult`:
     - If its `jobId` appears in `SweepResult.Published`, mark `completed` and attach the published path.
     - Otherwise, if `attempt_count < MaxAutoRetries` (default `2`), reset to `queued` (or `skipped` with reason `"interrupted_by_crash"` if retries exhausted).

### 5.2 Non-Overwriting Output Rules
- **Images, videos, and upscales:** Always written inside `<root>\.work\<jobId>\` and finalized via `GenerationOutputFolder.Publish(partialPath, kind, jobId, createdAt)` which calls `AtomicFile.UniquePath(folder, name)` and `File.Move(partialPath, target, overwrite: false)` (retrying with ` (2)`, ` (3)`, … on collision).
- **Transcriptions:** Extend `GenerationOutputFolder` with `FinishedFolder("transcript")` → `<root>\transcripts\` and `OwnedExtensions` support for `.txt` / `.srt` (or a dedicated `PublishTranscript` method using the exact same `AtomicFile.UniquePath` + `File.Move(..., overwrite: false)` + `GenerationOutputFolder.MarkerName` root boundary check).
- **Hard guarantee (work-dir-only cleanup & non-overwrite):** Partial-output cleanup (during crash sweep, cancel, or gaming preemption) is **strictly limited to Host's own work directory** (`<root>\.work\<jobId>\`, verified against `GenerationOutputFolder.MarkerName` and `<root>` containment checks) — Host **never** deletes, moves, or cleans up files in external directories or user source folders. User files outside `<root>` are read-only inputs; finished files inside `<root>` are **never** overwritten or deleted by the host.

---

## 6. Morning Report Notification & In-App Card

When an overnight run finishes (all eligible items reached terminal state `completed`, `failed`, or `skipped`, and at least 1 item ran during the session):

### 6.1 Windows Toast Notification (`AppNotificationManager`)
- Uses Windows App SDK `AppNotificationManager.Default` ([App notifications quickstart — Microsoft Learn](https://learn.microsoft.com/en-us/windows/apps/windows-app-sdk/notifications/app-notifications/app-notifications-quickstart)).
- **Unpackaged / MSIX compatibility:** `PortalAIHost.App.csproj` currently builds with `<WindowsPackageType>None</WindowsPackageType>` (and a Store MSIX flavour via `-p:StoreBuild=true`). The app calls `AppNotificationManager.Default.Register()` at startup and `Unregister()` on exit, registering an `NotificationInvoked` handler so clicking the toast brings `PortalAIHost.App` to the foreground and navigates directly to the Morning Report.
  - > **ASSUMPTION:** `PortalAIHost.App.csproj` currently references `Microsoft.WindowsAppSDK.WinUI`, `Foundation`, and `InteractiveExperiences` (v2.3.x). Adding `AppNotificationManager` requires confirming whether `Microsoft.WindowsAppSDK.Notifications` (or `Microsoft.Windows.AppNotifications` inside `Foundation`) is already exposed in WinAppSDK 2.3.12 or needs an explicit `<PackageReference>`.
- **Toast content (concise, titles-only, no prompt text):**
  - Title: `Morning Report`
  - Body: `5 completed, 1 failed · 42m total` (localized format string)
  - Primary action button: `Open report` (focuses app → Overnight Queue / Morning Report)
  - Secondary action button: `Open outputs` (opens `<root>` in File Explorer via `Launcher.LaunchFolderPathAsync`)
- **Do Not Disturb / Focus Assist:** Never bypasses Windows Focus Assist or DND; Windows suppresses or queues the toast according to OS settings while the in-app card is always available.

### 6.2 In-App Morning Report Card
- Displayed at the top of `OvernightQueuePage` and as a dismissible summary card on `HomePage` whenever an unread Morning Report exists.
- Contents:
  - **Summary strip:** Completed count, Failed count, Skipped count, Total runtime (formatted `Xh Ym`), and sleep-release confirmation chip (`PC free to sleep`).
  - **Output folder links:** Clickable `HyperlinkButton` links to each touched output folder (`Images`, `Videos`, `Transcripts`) plus per-item `Open folder` / `Reveal file` buttons.
  - **Item list:** Concise rows showing job title, kind icon, status badge (`Completed`, `Failed`, `Skipped`), duration, and clickable output link (or short friendly error with `Retry` button for failed items).
  - **Feedback strip:** Compact thumbs-up / thumbs-down buttons (see §8).
  - **Dismiss action:** Marks report as read (keeps history accessible until cleared).

---

## 7. UI Design, Controls, Localization & Accessibility

### 7.1 Navigation & Entry Points
- **Primary page:** Add `NavQueue` (`Tag="queue"`) to `MainWindow.xaml` `NavigationView.MenuItems` (or a dedicated section accessible from `HomePage` + `CommandPaletteViewModel` `Ctrl+K` action `"Overnight Queue"`).
- **Settings integration:** Add an **Overnight Queue** card in `Settings > Speed & Power` (`SpeedSettings.xaml`) with anchor `Anchor_overnight` registered in `SettingsSearchIndex` so search and `SettingsAnchors.Show` scroll/highlight it cleanly.
- **Quick enqueue:** "Add to Overnight Queue" action on Try It (`TryItPage.xaml`) and via the local admin control pipe so other Portal apps can also enqueue unattended work.

### 7.2 UI Hygiene Rule — Labels and Tooltips Only
- **Strict rule:** Buttons and icon controls use **concise labels and tooltips only (`ToolTipService.ToolTip`)**. Never place explanatory description paragraphs or sub-captions underneath buttons.
- **Controls on Overnight Queue page:**
  - **Schedule bar:** Mode selector (`Run at night / when idle`, `Run now`, `Paused`), Quiet hours `TimePicker` pair (Start / End), Idle threshold `ComboBox` (`5m`, `10m`, `15m`, `30m`, `60m`), `Pause on battery` toggle, `Pause for games & GPU` toggle.
  - **Queue toolbar:** `Add job` (split/flyout: Image render, Video render, Upscale, Transcription), `Pause` / `Resume`, `Cancel all`, `Clear completed`.
  - **Per-job row controls:** `Move up`, `Move down` (plus drag-and-drop reordering), `Cancel` / `Remove`, and `Open output` (when completed).
  - **Status chip:** Live pill showing `Waiting for quiet hours`, `Waiting for idle`, `Running (PC kept awake)`, `Paused (gaming / GPU)`, `Paused (battery)`, or `Idle (PC free to sleep)`.

### 7.3 Localization (20 Locales, `.resw` Middle-Block Rule)
- All user-visible strings, tooltips, `AutomationProperties.Name`, `AutomationProperties.HelpText`, and toast templates MUST be localized across all **20 shipped locales** in `src/PortalAIHost.App/Strings/`:
  `ar-SA`, `de-DE`, `en-US`, `es-ES`, `fr-FR`, `hi-IN`, `id-ID`, `it-IT`, `ja-JP`, `ko-KR`, `nl-NL`, `pl-PL`, `pt-BR`, `ru-RU`, `sv-SE`, `th-TH`, `tr-TR`, `vi-VN`, `zh-Hans`, `zh-Hant`.
- **`.resw` middle-block rule:** Insert new `<data>` entries into a dedicated middle block inside each `Resources.resw` (never appending blindly at the very end of the file, to minimize cross-branch merge conflicts). Save as UTF-8 without BOM.
- **RTL support (`ar-SA`):** Use logical `Margin`/`Padding` and `FlowDirection`-aware layouts; format time windows and durations with `CultureInfo.CurrentCulture`.

### 7.4 Accessibility
- Every interactive control has a localized `AutomationProperties.Name` and `AutomationProperties.HelpText` (mirroring `ToolTipService.ToolTip`).
- Decorative `FontIcon` glyphs set `AutomationProperties.AccessibilityView="Raw"`.
- Queue state transitions (running, paused for gaming, morning report ready) announce via `AutomationProperties.LiveSetting="Polite"`.
- Keyboard-only reordering: `Alt+Up` / `Alt+Down` on focused queue rows in addition to explicit `Move up` / `Move down` buttons.
- Respects `SettingsAnchors.ReducedMotion` and Windows High Contrast (`AccessibilitySettings.HighContrast`).

---

## 8. Feedback & Local-Only Preference Learning

Users can give lightweight feedback directly on the **Morning Report card** and on **individual finished outputs**:

- **Controls:** Compact thumbs-up (`Good`) and thumbs-down (`Needs adjustment`) icon buttons with tooltips only (no prose underneath). Clicking thumbs-down optionally opens a compact, dismissible tag flyout with one-click reasons:
  - *Morning Report:* `Too late / ran too long`, `Woke / kept PC on`, `Too noisy (toast)`, `Wrong schedule window`.
  - *Individual output:* `Too slow`, `Prefer higher quality`, `Prefer faster preset`, `Wrong output format`.
- **Local-only preference tuning (`OvernightFeedbackStore`):**
  - Persisted strictly on-device via `AtomicFile.Write` in `overnight-preferences.json` (never transmitted off the PC; zero network calls; zero prompt/content storage).
  - Applies conservative, transparent local adjustments (always surfaced as a reversible suggestion or subtle default tweak, never silently overriding an explicit user setting):
    - Repeated `Too noisy (toast)` thumbs-down → offers/toggles `Silent morning report (in-app only)`.
    - Repeated `Prefer faster preset` vs `Prefer higher quality` on upscales/renders → nudges the default tier (`fast` / `balanced` / `best`) pre-selected in the "Add job" dialog.
    - Repeated `Too late / ran too long` → suggests tightening the quiet-hours end time or enabling the per-night runtime cap.
    - Tracks local acceptance ratio per job kind to order quick-add defaults.
  - **User control:** Settings > Speed & Power (`Anchor_overnight`) includes a `Reset learned preferences` button (clears `overnight-preferences.json` cleanly).

---

## 9. Test Plan

All unit tests run deterministically in `Portal.AiHost.Core.Tests` and `PortalAIHost.App.Tests` using `FakeTimeProvider`, `FakeSleepBlocker`, `FakeIdleTimeProvider`, `FakeEaseOffSensors`, and temp directories (no real GPU, sleep, or toast side effects required in CI).

| Area | Test Cases | Expected Invariant |
|---|---|---|
| **1. Idle-trigger & quiet-hours scheduling** | Quiet hours spanning midnight (`23:00`–`07:00`) at `22:59`, `23:00`, `02:30`, `07:00`; daytime window (`09:00`–`17:00`); idle threshold reached (`idle >= 10m`) vs user active (`idle < 10m`); `Run now` override; `Paused` blocks start. | Dispatch triggers strictly on configured window/idle rules; midnight wraparound has zero off-by-one errors. |
| **2. Wake-lock acquire/release invariant** | Normal job completion; engine throws exception; user cancels mid-job; gaming-pause preemption; empty queue; 3 sequential jobs followed by idle wait. | `FakeSleepBlocker.ActiveCount` is `1` ONLY during active job execution, and `0` in all terminal/paused/waiting states (verified via `finally` disposal). |
| **3. Crash-safe queue persistence** | Save queue via `AtomicFile.Write`, reload in fresh `OvernightQueueService`; simulate crash with item in `running` + `job.state == "finished"` (reconciles to `completed` via `SweepStaleWork`); simulate crash with `running` + `job.state == "running"` (partial deleted, item re-queued up to `MaxAutoRetries`). | Zero corrupted JSON, zero lost queued items, no duplicate execution of already-published outputs. |
| **4. Unique non-overwriting output & work-dir-only cleanup** | Pre-create target filename in `<root>\images\`, `<root>\videos\`, and `<root>\transcripts\`; publish 3 colliding outputs; attempt path traversal outside `<root>`; run partial cleanup on cancel/crash with an external folder path nearby. | Existing files remain byte-for-byte untouched; new files receive unique ` (2)`, ` (3)` suffixes; out-of-root paths throw `InvalidOperationException`; partial cleanup touches only `<root>\.work\<jobId>\` inside Host's own work directory and never touches external/user folders. |
| **5. Gaming-pause & ease-off preemption** | `GpuPressureTracker` transitions to `Busy` (after 3 samples); `EaseOffSensors.IsFullscreen()` returns `true`; `EaseOffLeases.Set(...)` active; `PowerStatus.IsOnBattery()` returns `true` with `PauseOnBattery = true`; then all clear past cooldown. | Active job preempts/defers cleanly, `UnattendedBatchScheduler.IsPausedForInteractiveGpu` reflects state, wake lock releases immediately, and queue resumes automatically after cooldown. |
| **6. Morning report & feedback learning** | Run completes with mixed `completed` / `failed` / `skipped` items; verify Morning Report counts, runtime sum, and folder links; record thumbs-down (`Too noisy`) and verify local preference suggestion + `Reset learned preferences` clears file. | Accurate counts/links, zero prompt text in `GET /v1/events/feed` or toast payload, preference store stays local-only and resettable. |
| **7. UI & localization checks** | Verify `SettingsAnchors` / `SettingsSearchIndex` contains `overnight`; verify all 20 `.resw` files parse as valid XML without BOM and contain every new key; verify keyboard reorder (`Alt+Up`/`Alt+Down`) and Clear completed command in `OvernightQueueViewModel`. | All 20 locales balanced and valid; zero missing anchors; ViewModel commands update collection cleanly. |

---

## 10. Open Questions / Assumptions Summary

1. **ASSUMPTION (Long audio transcription chunking):** Confirm whether overnight transcriptions longer than `voice.max_transcribe_seconds` (120 s) should be chunked automatically by the overnight runner or rejected at enqueue time with a length warning.
2. **ASSUMPTION (WinAppSDK Notifications package):** Confirm whether `AppNotificationManager` is directly available via existing `Microsoft.WindowsAppSDK.Foundation` 2.3.12 in `PortalAIHost.App.csproj` or requires an explicit `Microsoft.WindowsAppSDK.Notifications` package reference for both unpackaged and MSIX Store builds.
3. **ASSUMPTION (Wake-lock backend):** Confirm preference between a dedicated-thread `SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED)` implementation vs reusing the existing handle-based `PowerRequestSleepBlocker` (`PowerSetRequest(PowerRequestSystemRequired)`) behind `ISleepBlocker` (both satisfy the sleep-safety invariant and auto-release on crash).
