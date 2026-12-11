# Model Load Progress, Cancel, Timeout & Teardown Design

## Goals
1. **Visible load progress:** While `llama-server` is loading a model, surface live progress (`bytes read / total bytes` and percentage) instead of an opaque spinner.
2. **Responsive `Cancel` action:** Let the user cancel a slow or unwanted model load from Home or the tray pop-up at any time without leaving zombie processes.
3. **Clear timeout error:** Surface an explicit, localized timeout message when an engine does not reach `/health` before the load deadline.
4. **Bounded teardown & driver-stall detection:** Never spin forever when Windows/WDDM/Vulkan kernel drivers hold an exiting engine process in an unkillable driver-teardown IRP (`Threads.Count <= 1`).

## Architecture

### 1. Progress Measurement (`ProcessIoCounters` + `LlamaLoadProgressParser`)
- `EngineSupervisor` computes `totalBytes` across `spec.ModelFiles` before launch.
- During `WaitReadyAsync` (polling every `HealthPollInterval`, default `500 ms`):
  - Queries Windows `GetProcessIoCounters` (`IO_COUNTERS.ReadTransferCount`) via `ProcessIoCounters.TryReadBytes` (injectable via `EngineSupervisorOptions.ReadProcessIoBytes` for tests).
  - Also parses stderr lines via `LlamaLoadProgressParser` (`offloaded X/Y layers`, `progress: N%`, `X / Y GB`).
  - Clamps `bytesRead` to `[0, totalBytes]` and computes `progress` in `[0.0, 0.99]`.
- `AiHostRuntime` records `BytesRead`, `BytesTotal`, and `Progress` per slot in `KindState` and exposes `LoadBytesRead`, `LoadBytesTotal`, and `LoadProgress` in `ModelStatus` (`GET /host/status` and control-pipe status pushes).

### 2. Cancel Flow (`engine.cancel_load`)
- `AiHostRuntime.LoadCoreAsync` links a per-load `CancellationTokenSource` (`KindState.LoadCts`) to `_lifetime.Token`.
- Pressing **Cancel** in Home (`HomeCancelLoadButton`) or the tray pop-up (`TrayCancelLoadBtn`) sends `ControlTypes.CancelLoadEngine` (`engine.cancel_load`) concurrently over the control pipe.
- `AiHostRuntime.CancelLoadAsync` cancels `LoadCts`, pauses auto-load (`AutoLoadPaused = true`) so the cancelled model does not immediately reload, and awaits `TearDownRunAsync`.

### 3. Bounded Teardown & Unkillable Driver-Teardown PIDs
- `EngineSupervisor.TearDownRunAsync` calls `Process.Kill(entireProcessTree: true)` and polls `(HasExited, ThreadCount)` against `EngineSupervisorOptions.TimeProvider`:
  - **Normal exit:** `HasExited == true` returns immediately.
  - **Stalled driver teardown:** If the process has not exited within `TeardownTimeout` (`30s` default) **or** remains alive past `TeardownStalledThreadGrace` (`5s`) with `Threads.Count <= 1` (characteristic of a Windows process stuck in an unkillable kernel/GPU driver teardown IRP), `EngineSupervisor` stops waiting, logs the stalled PID (`StalledTeardownPid`), sets `TeardownStalled = true`, and surfaces:
    > *"The graphics driver is still freeing memory; restart Windows if it doesn't clear"*
- The UI surfaces this via `TeardownStalledBar` (`Severity="Warning"`) on Home and the tray pop-up. Because the OS kernel holds the IRP until the driver finishes or Windows reboots, user-mode code cannot force-clear the PID; see [KNOWN-ISSUES.md](../KNOWN-ISSUES.md).
