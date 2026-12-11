using Portal.AiHost.Contracts;

namespace Portal.AiHost.Core.Generation;

// Read-only helpers for in-process callers (the overnight queue): the finished file of a job of the caller. The same
// lookups the GET .../result routes use; nothing here creates, moves or deletes a file.

public sealed partial class GenerationService
{
    /// <summary>The finished image or video file of a succeeded job of the caller (also one from before a restart), or null.</summary>
    public string? ResultPathOf(string kind, (string AppId, string DeviceId) owner, string id)
    {
        if (!_jobs.ContainsKey(id))
        {
            return RestoredResult(StoreKindOf(kind), owner, id);
        }

        return _jobs.TryGetValue(id, out var job) && job.Kind == kind && job.AppId == owner.AppId && job.DeviceId == owner.DeviceId
               && job.SnapshotState() == GenerationJobStates.Succeeded && job.ResultPath is { } path && File.Exists(path)
            ? path
            : null;
    }

    /// <summary>The finished file of a succeeded picture upscale of the caller (also one from before a restart), or null.</summary>
    public string? UpscaleResultPathOf((string AppId, string DeviceId) owner, string id)
    {
        if (!_upscales.TryGetValue(id, out var job))
        {
            return RestoredResult(GenerationJobStore.KindImageUpscale, owner, id);
        }

        return job.AppId == owner.AppId && job.DeviceId == owner.DeviceId && job.ResultPathIfSucceeded() is { } path && File.Exists(path)
            ? path
            : null;
    }

    /// <summary>The finished file of a succeeded video upscale of the caller, or null.</summary>
    public string? VideoUpscaleResultPathOf((string AppId, string DeviceId) owner, string id) =>
        _videoUpscales.TryGetValue(id, out var job) && job.AppId == owner.AppId && job.DeviceId == owner.DeviceId
        && job.ResultPathIfSucceeded() is { } path && File.Exists(path)
            ? path
            : null;
}
