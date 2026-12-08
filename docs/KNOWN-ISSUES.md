# Known Issues

## Unkillable GPU Driver-Teardown Processes on Cancelled or Timed-Out Model Loads

**Symptom**
When cancelling or timing out a large model load on Windows (for example, a 70+ GB GGUF on a UMA or high-VRAM Vulkan device), the `llama-server.exe` child process may ignore `TerminateProcess` / `Kill(entireProcessTree: true)` and remain visible at the OS PID level with a single remaining thread (`Threads.Count <= 1`) in kernel/graphics-driver teardown while the driver finishes unwinding in-flight GPU memory mappings or I/O IRPs.

**What Portal AI Host Does**
- `EngineSupervisor.TearDownRunAsync` issues `Process.Kill(entireProcessTree: true)` and monitors the process using a bounded `TeardownTimeout` (`30s` default) and `TeardownStalledThreadGrace` (`5s` default when `Threads.Count <= 1`).
- Instead of spinning indefinitely on an unkillable driver-teardown PID, Portal AI Host detaches the stalled handle and surfaces the localized warning:
  > *"The graphics driver is still freeing memory; restart Windows if it doesn't clear"*
- See [load-cancel.md](design/load-cancel.md) for the full lifecycle, byte-progress tracking, timeout, and teardown state machine.

**Workaround**
Wait briefly for the graphics driver to release the pinned allocation; if memory does not return or the orphaned PID remains stuck in kernel teardown, restart Windows to clear the driver state.
