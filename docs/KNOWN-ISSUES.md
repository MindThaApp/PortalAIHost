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

## Removing Models: Recycle Bin Limits

**What Portal AI Host Does**
Removing a downloaded model sends its files to the Recycle Bin and never deletes them for good. Before anything moves, the host checks the volume that really holds the files and refuses (keeping every file and the model entry) on a subst drive, a volume mounted into a folder, a folder linked to another drive, a drive without a Recycle Bin, a Recycle Bin set to delete at once, or a Recycle Bin too small or too full for the files. The shell's delete is stopped unless Windows will recycle that very file, and the removal counts only once the Recycle Bin item is confirmed.

**Known gaps**
- If a file leaves its folder but Windows does not confirm a Recycle Bin item, the host reports the failure and keeps the model listed; it does not put the file back (no staging copy, as model files can be very large). The sink check makes this rare.
- "Free up space" deletes models a check found damaged permanently (its confirm says so). These are the app's own downloads, checked by identity first.
- A model larger than the Recycle Bin of its drive (five percent of the drive when no size is set) cannot be removed in the app; delete it from its folder, or make the Recycle Bin larger.
- The confirmed-recycle path has not been run against the real Recycle Bin in automated tests, which never put files there.
