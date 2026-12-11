# Portal AI Host — Wave J Spec: Host Dashboard (`host-dashboard`)

- **Status:** SPEC FIRST — awaiting coordinator review before implementation
- **Spec branch:** `fleet/host-spec-dashboard`
- **Target implementation branch:** `fleet/host-dashboard` (after coordinator sign-off)
- **Scope:** Local-only per-model telemetry dashboard, uptime & reliability tracking, optional read-only GPU temperature sensing, user-editable "Saved vs cloud" estimate, accessible UI across all 20 locales, and local-first Feedback & learning.

---

## 1. Goals & Non-Goals

### Goals
1. Give the user a clear, live and historical view of how each local model performs on this PC: speed, memory footprint, optional GPU temperature, uptime, idle-unload behavior, and reliability.
2. Provide a transparent **"Saved vs cloud" estimate** driven strictly by a **user-editable JSON price file** in Host's own data root — never invented or hardcoded market prices, and explicitly labelled **"Estimate"** everywhere it appears.
3. Keep all telemetry strictly local, metadata-only (counts, timings, byte sizes, model IDs — never prompts, answers, file paths, or personal content), exportable to unique non-overwriting CSV/JSON files, and clearable with destructive-code safeguards.
4. Pair every visual chart with an accessible, high-contrast-safe data table, using concise labels and tooltips across all 20 supported locales.

### Non-Goals
- No cloud telemetry upload of usage history or user price tables.
- No kernel-mode hardware drivers (no WinRing0 / LibreHardwareMonitor) and no administrator elevation for temperature sensors.
- No modifications to signed catalogue files (`catalogue/catalogue-gen.json*` is never touched).
- No hardcoded third-party cloud provider pricing tables.

---

## 2. Grounding in Existing `PortalAIHost` Code

Every metric in this spec builds on existing `PortalAIHost` runtime and telemetry classes rather than inventing parallel subsystems:

| Existing Component | Location | What It Already Measures | Gaps Filled by `host-dashboard` |
| --- | --- | --- | --- |
| `UsageSampler` & `IProcessUsageProbe` | `src/Portal.AiHost.Core/Runtime/UsageSampler.cs` | Polls active engine PIDs at `>= 1500 ms` (`MinInterval`), sums `RamBytes`, `VramBytes`, and `CpuPercent` into `HostUsage`. | Currently sums all PIDs into one total. Needs per-PID/per-model attribution and live + peak tracking per model slot. |
| `ProcessUsageProbe` | `src/Portal.AiHost.Platform.Windows/Usage/ProcessUsageProbe.cs` | Reads `Process.WorkingSet64`, `TotalProcessorTime`, and PDH `\GPU Process Memory(pid_*)\Dedicated Usage` per PID. | Needs optional `\GPU Process Memory(pid_*)\Shared Usage` read for unified-memory GPUs (`ASSUMPTION` — see §3.2) and multi-PID query cache so multiple engines do not reopen PDH queries on every tick. |
| `ActivityTracker` | `src/Portal.AiHost.Core/Runtime/ActivityTracker.cs` | In-memory daily per-app `Requests`, `Tokens`, `Running`, and single global `LastTokensPerSecond`. Resets at local midnight; never persisted. | Not keyed by `model_id`; does not separate prompt vs completion tokens; does not capture prompt eval speed or TTFT; not persisted across restarts. |
| `DeviceStatsStore` | `src/Portal.AiHost.Core/Remote/DeviceStats.cs` | Atomic JSON persistence (`AtomicFile.Write`), compile-time `JsonSerializerContext`, 7-day rolling retention, strict filename regex, corrupt-file recovery, safe single-file `Delete`. | Serves as the persistence and safety template for `DashboardMetricsStore`. |
| `GpuPressureTracker` & `PdhGpuMemorySource` | `src/Portal.AiHost.Core/Runtime/GpuPressure.cs`, `src/Portal.AiHost.Platform.Windows/Usage/PdhGpuMemorySource.cs` | Per-process dedicated GPU memory and total/other GPU engine utilization for `GET /host/performance` (`GpuPressureInfo`). | Already distinguishes Host's own PIDs (`IsOwn`) from other programs; dashboard reuses its live GPU utilization reading rather than adding a duplicate PDH timer. |
| `PerformanceModel` & `ModelsAndHardware` | `src/Portal.AiHost.Models/Planning/PerformanceModel.cs`, `src/Portal.AiHost.Models/Abstractions/ModelsAndHardware.cs` | `GpuProfile.IsUnifiedMemory`, `EffectiveVramBytes`, `MemoryBudgetStatus` / `EngineMemoryStatus` (`VariableGraphicsMemoryBytes`, planned RAM/VRAM per slot), `SpeedEstimate` (`PromptTokensPerSecond`, `GenerationTokensPerSecond`). | Provides hardware baseline, unified-memory detection, and planned vs measured comparison. |
| `EngineSupervisor` | `src/Portal.AiHost.Engine/EngineSupervisor.cs` | Lifecycle states (`Stopped`, `Loading`, `Ready`, `Stopping`, `Failed`), crash window & `RestartBackoff`, `BackendFallback` (Vulkan → CPU), and `IdleLoopAsync` exit-lag measurement (`Stopwatch` + `FormatIdleUnloadLog` from merged `fleet/host-unload-lag`, commit `b121005`). | Expose structured lifecycle/unload events (`IdleUnloadRecorded`, crash/retry/fallback counters, loaded-duration stopwatch) to the dashboard collector. |
| `GenerationJob` | `src/Portal.AiHost.Contracts/GenerationDtos.cs` | Image/video jobs with `Model`, `Kind`, `State`, `Stage`, `Step`, `Steps`, `Frames`, `CreatedAt`, `StartedAt`, `FinishedAt`. | Record per-job `sec_per_step`, `total_render_ms`, and `output_video_seconds` on job completion. |
| `SpeechJobInfo` / `VoiceCapabilities` | `src/Portal.AiHost.Contracts/VoiceDtos.cs`, `src/Portal.AiHost.Core/Voice/SpeechJobs.cs` | TTS `CreatedAt`, `FinishedAt`, `Result.DurationMs`, `SecondsPer1000Chars`, `EstimateSource`; STT `TranscriptionResponse.DurationSeconds`. | Record TTS realtime factor (`rtf`) and total audio minutes for TTS and STT per model/voice engine. |

---

## 3. Per-Model Live & Historical Metrics

All metrics are keyed by `(model_id, kind)` where `kind` is one of `chat`, `embedding`, `image`, `video`, `upscale`, `speech`, `transcription`.

### 3.1 Speed Metrics

1. **Text & Chat Models (`chat`, `embedding`):**
   - **Prompt evaluation speed (`prompt_tok_s`):**
     - Primary source: engine timing fields returned by `llama-server` (`timings.prompt_per_second`, or `timings.prompt_n / (timings.prompt_ms / 1000.0)`). `ASSUMPTION`: Verify whether the bundled `llama-server` build emits `timings` on both streaming and non-streaming `/v1/chat/completions` responses or requires an opt-in request flag (`timings_per_token` / server flag).
     - Fallback when engine `timings` are absent: `prompt_tokens / ttft_seconds` when `prompt_tokens > 0` and streaming `ttft_ms >= 50`. Omitted (`null`) when neither is available.
   - **Generation speed (`gen_tok_s`):**
     - Primary source: `timings.predicted_per_second` when present; otherwise `completion_tokens / generation_seconds` measured between first output token and stream completion (minimum 50 ms duration guard, matching `ActivityTracker.RequestScope.Dispose`).
   - **Time to first token (`ttft_ms`):**
     - Monotonic `Stopwatch` elapsed milliseconds from `StartGeneration()` (after queue wait and any model load) to receipt of the first non-empty content delta in streaming mode.
     - Omitted (`null`) for non-streaming requests so total response time is never misreported as TTFT.
   - **Token counters:** `prompt_tokens` and `completion_tokens` are tracked separately (counts only; no text ever stored).
   - **Aggregations:** Live last-request value, rolling median (p50) and p95 over the last 20 requests in memory, and daily weighted average persisted per model.

2. **Image & Video Models (`image`, `video`, `upscale`):**
   - **Seconds per step (`sec_per_step`):**
     - `(sampling_finished - sampling_started).TotalSeconds / steps_completed` when `GenerationStages.Sampling` timestamps and `Steps > 0` are available. `ASSUMPTION`: `GenerationService` can record stage transition timestamps for `GenerationStages.Sampling` without modifying the external ComfyUI worker protocol; if stage timestamps are unavailable for a backend, fall back to `(FinishedAt - StartedAt).TotalSeconds / Steps` and mark the sample source as `total_wall`.
   - **Total render time (`total_render_ms`):** `(FinishedAt - StartedAt).TotalMilliseconds` (excludes queue wait).
   - **Output volume:** `images_completed` count for `image` jobs; `video_seconds_completed` (`Frames / Fps`) for `video` jobs.

3. **Voice — TTS & STT (`speech`, `transcription`):**
   - **TTS Realtime Factor (`rtf`):**
     - `wall_render_seconds / (Result.DurationMs / 1000.0)` for completed speech jobs where `Result.DurationMs > 0`.
     - Values `< 1.0` mean faster than realtime (e.g., `0.25x RTF` = `4.0x realtime`). Both the numeric RTF and friendly speed multiplier are available in tooltips.
   - **STT Realtime Factor (`rtf`):**
     - `wall_transcribe_seconds / TranscriptionResponse.DurationSeconds` when `DurationSeconds > 0`.
   - **Output volume:** `audio_seconds_total` accumulated per model for cost-estimate calculation.

### 3.2 Memory Metrics (Per-Model Live & Peak)

- **Live memory per loaded model:**
  - `UsageSampler` is extended (or wrapped by a `ModelUsageSampler`) to query `IProcessUsageProbe.Read(pid)` per `(slot, model_id, pid)` at most once per `1500 ms` (`UsageSampler.MinInterval`) while the Dashboard page is open or a model transitions state.
  - **Discrete GPU (`GpuProfile.IsUnifiedMemory == false`):**
    - `vram_current_bytes`: PDH `\GPU Process Memory(pid_<pid>_*)\Dedicated Usage`.
    - `ram_current_bytes`: `Process.WorkingSet64`.
  - **Unified-Memory GPU (`GpuProfile.IsUnifiedMemory == true`, e.g., AMD Ryzen AI Max / Windows iGPU):**
    - `vram_current_bytes`: PDH `\GPU Process Memory(pid_<pid>_*)\Dedicated Usage` (BIOS Variable Graphics Memory) + `\GPU Process Memory(pid_<pid>_*)\Shared Usage` when available.
    - `ASSUMPTION`: Availability and non-double-counting semantics of `\GPU Process Memory(pid_*)\Shared Usage` vs `WorkingSet64` vary across AMD and Intel Windows 11 WDDM drivers; during implementation, verify on unified-memory hardware and, if `Shared Usage` is unavailable or returns 0, display `Dedicated Usage` alongside `EngineMemoryStatus` planned unified-memory figures with a clear tooltip indicator (`Measured` vs `Planned`).
- **Peak memory per model:**
  - `vram_peak_bytes` and `ram_peak_bytes` updated monotonically on every sample while the model is loaded, persisted into the daily bucket so users can compare peak footprints across models even after idle unload.

### 3.3 GPU Temperature (Optional Read-Only Sensor)

- **Strict safety constraints:** Read-only user-mode APIs only. No kernel drivers, no WinRing0 / LibreHardwareMonitor, no UAC/admin prompt, no fan/clock/voltage writes.
- **Polling:** `IGpuTemperatureProbe` polled at most once every `3000 ms`, and only when the Dashboard is actively viewed or an engine is running.
- **Vendor probe chain (in order, matched to `PerformanceModel.BestGpuProfile(hw)`):**
  1. **NVIDIA (`NvmlTemperatureProbe`):** Dynamic `NativeLibrary.TryLoad("nvml.dll")` -> `nvmlInit_v2`, match adapter (index or PCI bus/LUID), `nvmlDeviceGetTemperature(handle, NVML_TEMPERATURE_GPU, out uint tempC)`. `ASSUMPTION`: `nvml.dll` is installed in `%SystemRoot%\System32` by standard NVIDIA GeForce/Studio/Quadro drivers on Windows 11 and permits unprivileged read-only temperature queries.
  2. **AMD (`AdlxTemperatureProbe`):** Dynamic `NativeLibrary.TryLoad` of AMD ADLX (`amdadlx64.dll` via `IADLXGPUMetrics::GPUTemperature` / `GPUJunctionTemperature`) with optional read-only fallback to `atiadlxx.dll`. `ASSUMPTION`: ADLX/ADL DLL presence and edge-vs-junction sensor availability depend on the installed AMD Adrenalin driver version and differ between discrete Radeon cards and Ryzen AI APUs; must be verified on target AMD hardware.
  3. **Intel / Other:** Optional dynamic `NativeLibrary.TryLoad` of Intel Graphics Control Library (`ControlLib.dll`) read-only temperature API (`ASSUMPTION`: not present on all Intel driver packages; do NOT fall back to `MSAcpi_ThermalZoneTemperature`, which requires admin privileges and typically reports motherboard/CPU zones rather than GPU die temperature).
- **Graceful unavailability:**
  - If no vendor DLL loads or the query returns an error, the probe records `TemperatureProbeStatus.Unavailable` for the session (no retry spam per tick) and returns `null`.
  - When `null`, the Dashboard **cleanly hides** the GPU temperature summary card, temperature chart series, and table column. It never displays `0 °C`, `-1 °C`, `NaN`, or a scary error banner.
- **Display & history:**
  - Live temperature (`°C` default; optional `°F` display toggle) plus per-model session/daily `peak_gpu_temp_c` recorded while that model is actively executing.

### 3.4 Uptime & Reliability Metrics

- **Host service uptime:**
  - `HostUptimeTracker` records `ServiceStartedAtUtc` on `PortalAIHost.Service` startup and persists `service_starts` and `uptime_seconds` per day.
- **Per-engine loaded duration:**
  - `EngineSupervisor` tracks `Stopwatch` elapsed time while in `EngineState.Ready` (including active inference), accumulating `loaded_seconds` per `(model_id, kind)` on state exit and periodic flush.
- **Idle-unload count & exit lag (integrates merged `fleet/host-unload-lag`, commit `b121005`):**
  - `EngineSupervisor.IdleLoopAsync` already measures `Stopwatch` elapsed time from idle timeout firing to engine process exit and logs via `FormatIdleUnloadLog(_kind, lag)`.
  - Extend `EngineSupervisor` with a lightweight event `event EventHandler<IdleUnloadEvent>? IdleUnloaded` carrying `(Kind, ModelId, ExitLagMs, TimestampUtc)`.
  - Dashboard aggregates per engine kind & model: `idle_unload_count`, `last_idle_unload_lag_ms`, `median_idle_unload_lag_ms`, and `max_idle_unload_lag_ms`.
- **Error & retry counts:**
  - Per-model counters for:
    - `request_error_count` (HTTP 5xx, engine timeout, or failed generation/speech job).
    - `engine_crash_count` (unexpected process exits recorded in `EngineSupervisor._crashes`).
    - `engine_retry_count` (automatic `RestartBackoff` recovery attempts).
    - `backend_fallback_count` (`EngineSupervisor.BackendFallback` Vulkan → CPU transitions).
  - Counts and fixed error codes only; never exception messages containing paths or user text.

---

## 4. "Saved vs Cloud" Estimate

### 4.1 No-Invented-Prices Rule
- Portal AI Host **must never** ship invented or hardcoded cloud provider pricing as factual defaults.
- All reference rates live in a **user-editable JSON file** in Host's own data root:
  `<DataDirectory>\cloud-price-estimates.json`
- Until the user edits or creates this file with non-zero rates, the Dashboard displays an unconfigured setup prompt ("Set your reference prices to see an estimate") with a button to create a starter template (with `0` values) and open it in the user's default editor.

### 4.2 Schema for `cloud-price-estimates.json`

```json
{
  "schema_version": 1,
  "currency_symbol": "$",
  "currency_code": "USD",
  "last_updated_note": "User-entered reference rates",
  "defaults": {
    "input_per_1m_tokens": 0.0,
    "output_per_1m_tokens": 0.0,
    "per_image": 0.0,
    "per_second_video": 0.0,
    "per_minute_audio": 0.0
  },
  "model_overrides": {
    "example-chat-model-id": {
      "input_per_1m_tokens": 0.0,
      "output_per_1m_tokens": 0.0
    }
  },
  "electricity": {
    "enabled": false,
    "rate_per_kwh": 0.0,
    "estimated_watts_active": 0.0
  }
}
```

- `ASSUMPTION`: All numeric values above are `0.0` placeholders; if documentation or tests show non-zero illustrative numbers (e.g., `1.00`), they are strictly test fixtures and are never shipped in production defaults.
- **Field validation rules:**
  - `schema_version` must equal `1`.
  - `currency_symbol`: 1–4 non-control characters (default `"$"` if omitted).
  - All rate fields (`input_per_1m_tokens`, `output_per_1m_tokens`, `per_image`, `per_second_video`, `per_minute_audio`, `rate_per_kwh`, `estimated_watts_active`): finite decimal `>= 0` and `<= 1_000_000`.
  - Invalid JSON, negative values, `NaN`, or `Infinity` do not crash the host; the parser returns a structured validation error naming the invalid field and pauses the estimate display until fixed.

### 4.3 Calculation Formula

For a given model `m` over the selected date range:
- Resolve effective rates: `model_overrides[m.model_id]` field if present, otherwise `defaults` field.
- **Gross cloud estimate:**
  - `text_est = (prompt_tokens / 1_000_000m) * input_per_1m_tokens + (completion_tokens / 1_000_000m) * output_per_1m_tokens`
  - `image_est = images_completed * per_image`
  - `video_est = video_seconds_completed * per_second_video`
  - `audio_est = (audio_seconds_total / 60m) * per_minute_audio`
  - `gross_estimate = text_est + image_est + video_est + audio_est`
- **Optional electricity cost offset (`electricity.enabled == true`, off by default):**
  - `ASSUMPTION`: Estimating power draw without a wall wattmeter or hardware board-power sensor is inherently approximate; therefore electricity offset is **off by default**, uses user-supplied `rate_per_kwh` and `estimated_watts_active`, and is always labelled `Estimate`.
  - `active_hours = inference_active_seconds / 3600m`
  - `electricity_cost_estimate = active_hours * (estimated_watts_active / 1000m) * rate_per_kwh`
  - `net_estimate = gross_estimate - electricity_cost_estimate`

### 4.4 Mandatory `"Estimate"` Labelling
Every single surface that displays a monetary figure MUST explicitly display the localized word **"Estimate"**:
1. Summary KPI card header & badge: e.g., `Saved vs cloud (Estimate)` + tooltip stating `"Estimate based on your local cloud-price-estimates.json file."`
2. Per-model table column header: `Est. vs cloud (Estimate)`.
3. Electricity offset sub-line (when enabled): `Est. electricity offset (Estimate)`.
4. CSV export header comment line and column header (`estimated_vs_cloud_estimate`).
5. JSON export metadata object: `"is_estimate": true, "disclaimer": "Estimate calculated from user-editable cloud-price-estimates.json"`.

---

## 5. Persistence, Retention, Export & Clear History

### 5.1 Storage Layout
- Folder: `<DataDirectory>\dashboard-stats\` (inside Host's own data root, sibling to `device-stats\`).
- One file per local calendar day: `YYYY-MM-DD.json` (regex `^\d{4}-\d{2}-\d{2}\.json$`).
- Written atomically via `AtomicFile.Write` using a compile-time `JsonSerializerContext` (AOT/trim safe, snake_case properties).
- Flushed on a debounced interval (e.g., every 30 s when dirty) and on graceful service shutdown.
- **Retention:** Default 90 days (configurable: 30 / 90 / 365 days). Files older than the retention window are pruned using the same strict filename + containment checks as `DeviceStatsStore.Prune`.
- **Corrupt file resilience:** Unreadable or truncated daily files are skipped/reset without blocking the dashboard (mirroring `DeviceStatsStore.Load`).

### 5.2 Export (Unique Non-Overwriting Files)
- Formats: **CSV** (per-day & per-model rows) and **JSON** (structured summary + per-model breakdown + estimate metadata).
- Default destination: user-selected path via `FileSavePicker` or `<DataDirectory>\exports\`.
- **Non-overwrite guarantee:** Filename uses UTC/local timestamp `portal-ai-host-dashboard-YYYY-MM-DD-HHmmss.<ext>`. If a file already exists at that path, append ` (2)`, ` (3)`, etc. (matching `IModelStore.BeginFileAsync` / unique output publishing conventions). Existing files are never overwritten.

### 5.3 Clear History (Destructive-Code Safe)
- Triggered only by explicit user action + confirmation dialog (`"Clear dashboard history?"`).
- Deletes **only** regular files directly inside `<DataDirectory>\dashboard-stats\` matching `^\d{4}-\d{2}-\d{2}\.json$`:
  - Rejects reparse points / symlinks (`FileAttributes.ReparsePoint`, `LinkTarget is not null`).
  - Verifies exact parent directory equality (`SearchOption.TopDirectoryOnly`, no recursion).
  - Mirrors `SpeechCleanup.Sweep` and `DeviceStatsStore.Delete`.
- Never deletes `cloud-price-estimates.json`, `settings.json`, `device-stats\`, or model files.

---

## 6. IPC & Contract Surface

### 6.1 Control Pipe Messages (`src/Portal.AiHost.Contracts/ControlMessages.cs`)
- `dashboard.get` — request `{ range: "24h" | "7d" | "30d" | "all", model_id?: string }` → returns `DashboardSnapshot`:
  - `uptime`: `{ started_at_utc, uptime_seconds, service_starts_in_range }`
  - `live`: `{ ram_used_bytes, vram_used_bytes, gpu_utilisation_percent, gpu_pressure_state, gpu_temp_c?, is_unified_memory, models: [LiveModelMetrics] }`
  - `models`: `[ModelDashboardRow]` (speed, memory current/peak, temp peak if available, loaded duration, idle unloads + exit lag stats, errors/retries/fallbacks, usage totals, estimate breakdown)
  - `series`: daily time-series points for charts & accessible tables
  - `estimate`: `{ configured, valid, validation_error?, currency_symbol, is_estimate: true, gross_estimate?, electricity_offset_estimate?, net_estimate?, electricity_enabled }`
- `dashboard.export` — request `{ format: "csv" | "json", range, output_directory? }` → returns `{ file_path }`
- `dashboard.clear` — clears in-memory rolling metrics and deletes `dashboard-stats\YYYY-MM-DD.json` → returns `{ removed_files }`
- `dashboard.prices.status` / `dashboard.prices.create_template` — inspects or creates the starter `cloud-price-estimates.json` (never overwrites an existing file).

### 6.2 Optional HTTP Route
- `ASSUMPTION`: v1 serves the Dashboard exclusively over the local named control pipe (`PortalAIHost.App` ↔ `PortalAIHost.Service`). If sibling Portal apps later need summary metrics, a read-only `GET /host/dashboard/summary` route can be added behind existing app auth without exposing user price files.

---

## 7. UI, Accessibility & Localization

### 7.1 Navigation & Entry Points
- Add `NavigationViewItem` (`x:Uid="NavDashboard"`, `Tag="dashboard"`) in `src/PortalAIHost.App/MainWindow.xaml` (between `NavHome` and `NavModels`).
- Register `"Dashboard"` in the `Ctrl+K` Command Palette.
- Add a quick link from `HomePage` live usage card to `DashboardPage`.

### 7.2 Page Structure (Labels & Tooltips Only)
1. **Header bar:** Title (`Dashboard`), Range selector (`Today`, `7 days`, `30 days`, `All time`), `Export` split button (`CSV`, `JSON`), `Clear history` button.
2. **KPI summary strip (4 cards; 3 when GPU temperature is unavailable):**
   - **Host uptime:** duration + active engines count.
   - **Memory:** live VRAM (or unified memory) / total + peak today.
   - **GPU temperature** *(hidden cleanly when `gpu_temp_c` is null)*: live `°C`/`°F` + peak today.
   - **Saved vs cloud (Estimate):** net estimate + `"Estimate"` pill + `Edit price file` action button (or setup CTA when unconfigured).
3. **Charts with Paired Accessible Tables:**
   - **Speed & Latency:** chart of `gen_tok_s` / `prompt_tok_s` / `sec_per_step` / `rtf` over time + paired accessible data table with full keyboard navigation (`Tab` / arrow keys) and `AutomationProperties.Name` per cell/row.
   - **Per-Model Breakdown Table:** sortable columns for Model, Kind, Speed (tok/s or s/step or RTF), TTFT, Current / Peak VRAM (or Unified Memory), Peak Temp *(hidden if unavailable)*, Loaded Time, Idle Unloads (count + median exit lag ms), Errors / Retries, and `Est. vs cloud (Estimate)`.
   - **High-Contrast Safety:** All chart strokes, fills, and table borders use WinUI 3 `ThemeResource` tokens; series use distinct dash patterns/markers in addition to color; text contrast meets WCAG AA (>= 4.5:1); `ScrollViewer` containers remain keyboard-focusable (consistent with `fleet/portalaihost-a11y-scroll`).
   - **Copy rule:** Short labels, numeric values with units, and `ToolTipService.ToolTip` / `InfoTip` definitions only — no prose paragraphs inside the page.

### 7.3 Localization (20 Locales, `.resw` Middle-Block Rule)
- Every label, column header, unit suffix, tooltip, dialog prompt, validation error, and `"Estimate"` badge string must be added to all 20 locale files under `src/PortalAIHost.App/Strings/<locale>/Resources.resw`:
  `ar-SA`, `de-DE`, `en-US`, `es-ES`, `fr-FR`, `hi-IN`, `id-ID`, `it-IT`, `ja-JP`, `ko-KR`, `nl-NL`, `pl-PL`, `pt-BR`, `ru-RU`, `sv-SE`, `th-TH`, `tr-TR`, `vi-VN`, `zh-Hans`, `zh-Hant`.
- Follow the `.resw` middle-block rule: insert new `<data>` entries inside the middle block of existing entries (never before the XML header/schema block and never after `</root>`), UTF-8 without BOM, valid XML.
- Update `USER-GUIDE.md` only after implementation, describing only real shipped UI and behavior.

---

## 8. Feedback & Learning

In line with the fleet-wide Feedback & learning standard:
1. **Global feedback entry:** Accessible from the title bar menu (`MenuFeedback`), `AboutPage` / Help, and `Settings > Feedback & learning`. Supports `idea`, `problem`, and `praise`, with an optional window-only screenshot (`PrintWindow` on our own HWND — never full screen), a preview of what will be sent, and transmission through the existing Sentry user-feedback channel (`CrashReporting` / `CrashScrubber`) respecting opt-out settings.
2. **Dashboard-specific feedback action:** A subtle `"Report metric or sensor issue"` action on the Dashboard opens the feedback dialog pre-tagged for Dashboard, attaching only scrubbed hardware-profile capability flags (e.g., GPU vendor, unified-memory flag, temperature probe status) — never prompts, file paths, or the contents of `cloud-price-estimates.json` unless the user explicitly ticks `"Include anonymized summary"`.
3. **Local-first self-improvement loop:**
   - Measured per-model speed (`prompt_tok_s`, `gen_tok_s`, `sec_per_step`, `rtf`) and peak memory footprints feed back locally into `PerformanceModel` / `SpeedEstimate` and `VoiceEstimator` so ETA and fit predictions improve automatically on this PC.
   - All learned calibration data lives in Host's own data root, is viewable and clearable in `Settings > Feedback & learning` (and cleared alongside Dashboard history when the user chooses Clear History).
4. **Developer loop:** Strictly opt-in; no usage history, price tables, prompts, audio, or images are ever sent automatically.

---

## 9. Test Plan

Before `fleet/host-dashboard` merges, automated tests in `tests/Portal.AiHost.Core.Tests` and `tests/Portal.AiHost.Engine.Tests` must cover:

1. **Metric Aggregation (`DashboardMetricsStoreTests`, `ModelUsageSamplerTests`):**
   - Per-model prompt eval tok/s, generation tok/s, and TTFT (streaming records TTFT; non-streaming leaves TTFT `null`).
   - Image/video `sec_per_step` and `total_render_ms`; TTS/STT `rtf` including zero-duration guard (`rtf == null`, no division by zero).
   - Per-model live & peak VRAM and unified-memory tracking across multiple concurrent engine PIDs.
   - Local-midnight day rollover, multi-day range aggregation (`24h`, `7d`, `30d`, `all`), retention pruning, and corrupt-file recovery.
   - Uptime, per-engine loaded duration, idle-unload count & exit-lag median/max (wired to `EngineSupervisor` `fleet/host-unload-lag`), crash/retry/fallback counts.
2. **Custom Price-Table Parsing & Validation (`CloudPriceEstimateTests`):**
   - Missing `cloud-price-estimates.json` → `Configured = false` (no fake `$0.00` saving).
   - Valid file with `defaults`, `model_overrides`, and custom `currency_symbol` calculates exact gross estimate across text, image, video, and audio.
   - Malformed JSON, wrong `schema_version`, negative numbers, `NaN`/`Infinity`, and out-of-range values return structured validation errors without throwing.
   - Optional electricity offset: ignored when `enabled: false`; subtracted accurately when `enabled: true`.
3. **Graceful Missing-Sensor Handling (`GpuTemperatureProbeTests`):**
   - Missing vendor DLL (`DllNotFoundException`) or failed query caches `Unavailable`, returns `null`, and sets `IsTemperatureAvailable = false` so the UI hides temperature elements cleanly.
   - Unified-memory GPU missing PDH `Shared Usage` counter falls back without negative or `NaN` memory values.
4. **`"Estimate"` Disclaimer Presence (`DashboardEstimateLabelTests`):**
   - View-model display strings, CSV export header/columns, and JSON export metadata all assert presence of the `"Estimate"` disclaimer and `is_estimate = true`.
5. **Export & Clear History Safety (`DashboardExportAndClearTests`):**
   - Export writes unique filenames (`(2)`, `(3)` on collision) and never overwrites existing files.
   - Clear History deletes only `YYYY-MM-DD.json` inside `dashboard-stats\`, skips reparse points/symlinks and non-matching files, and never touches `cloud-price-estimates.json` or `catalogue/catalogue-gen.json*`.
6. **Localization & Accessibility Verification:**
   - All 20 `Resources.resw` files parse as valid UTF-8 XML (no BOM) with full key parity against `en-US`.
   - Every chart view has a paired accessible table with `AutomationProperties.Name`.

---

## 10. Open Questions & `ASSUMPTION` Register

| # | Area | `ASSUMPTION` / Decision Needed Before Coding |
| --- | --- | --- |
| 1 | `llama-server` timings | `ASSUMPTION`: Verify whether the bundled `llama-server` emits `timings.prompt_per_second` / `predicted_per_second` by default on streaming `/v1/chat/completions`, or needs a request/CLI flag. |
| 2 | Unified-memory PDH | `ASSUMPTION`: Verify whether `\GPU Process Memory(pid_*)\Shared Usage` is reliable and non-overlapping with `WorkingSet64` on AMD Ryzen AI Max / Windows 11 iGPUs; otherwise fall back to `Dedicated Usage` + planned figures. |
| 3 | GPU temperature DLLs | `ASSUMPTION`: Unprivileged read-only `nvml.dll` (NVIDIA) and `amdadlx64.dll` / `atiadlxx.dll` (AMD) availability varies by driver build and APU vs discrete GPU; verify on real hardware and hide cleanly whenever unavailable. |
| 4 | Generation stage timing | `ASSUMPTION`: `GenerationService` can bracket `GenerationStages.Sampling` timestamps locally to compute `sec_per_step` without changing the ComfyUI bridge protocol. |
| 5 | Electricity offset | `ASSUMPTION`: Power draw is approximated from user-entered `estimated_watts_active` and `rate_per_kwh` (off by default) rather than assuming regional electricity tariffs or requiring board-power sensors. |
| 6 | HTTP exposure | `ASSUMPTION`: v1 exposes Dashboard data only over the local control pipe to `PortalAIHost.App`; confirm if sibling Portal apps need `GET /host/dashboard/summary` in v1 or v2. |
