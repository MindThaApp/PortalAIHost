using System.Text.Json.Nodes;
using Portal.AiHost.Core.Backends.ComfyUi;

namespace Portal.AiHost.Core.Cloud;

/// <summary>The ids of the places a video job can run.</summary>
public static class CloudBackendIds
{
    public const string Local = "local";
    public const string RunPod = "cloud:runpod";
    public const string Replicate = "cloud:replicate";
    public const string Fake = "cloud:fake";

    /// <summary>The provider id under which cloud video GPU spend is recorded in the shared monthly ledger.</summary>
    public const string GpuVideoLedger = "gpu-video";

    public static bool IsCloud(string? id) => id is not null && id.StartsWith("cloud:", StringComparison.Ordinal);
}

/// <summary>The provider's job states, folded to the few the Host needs.</summary>
public enum CloudJobState
{
    Queued,
    Running,
    Completed,
    Failed,
    Cancelled,
    TimedOut,
}

/// <summary>A picture the workflow reads (the start frame of an image-to-video job).</summary>
public sealed record CloudInputImage(string Name, byte[] Bytes);

/// <summary>What one render sends: the same patched ComfyUI workflow a local ComfyUI would get, plus its pictures.</summary>
public sealed record CloudRenderRequest(
    JsonObject? Workflow,
    IReadOnlyList<CloudInputImage> Images,
    string Prompt,
    int Width,
    int Height,
    int Frames,
    int Fps,
    int Steps)
{
    /// <summary>The longest the provider itself may let the job work, so a job nobody watches ends too. Null: the provider's usual limit.</summary>
    public int? MaxRunSeconds { get; init; }

    /// <summary>The longest the provider may keep the job at all, from the moment it is sent, with queue and loading. Null: the provider's usual limit.</summary>
    public int? MaxLifeSeconds { get; init; }
}

/// <summary>A finished output: inline bytes or an https address to read them from.</summary>
public sealed record CloudOutput(byte[]? Bytes, string? Url, string Extension);

public sealed record CloudRenderStatus(
    CloudJobState State,
    string RawState,
    double? ExecutionSeconds,
    CloudOutput? Output,
    string? Error);

/// <summary>
/// One cloud GPU provider. The Host talks to providers only through this, so Vast, Modal and others can be added
/// without touching the job code. Implementations never log or throw the key.
/// </summary>
public interface ICloudRenderProvider
{
    string Id { get; }

    string DisplayName { get; }

    /// <summary>The price the provider charges per second a GPU works for the job, or null when unknown.</summary>
    double? PricePerGpuSecondUsd { get; }

    Task<string> SubmitAsync(CloudRenderRequest request, CancellationToken ct);

    Task<CloudRenderStatus> GetStatusAsync(string remoteId, CancellationToken ct);

    Task CancelAsync(string remoteId, CancellationToken ct);

    /// <summary>Reads the output into memory (decoding or downloading it); the caller writes it to an app-owned folder.</summary>
    Task<ComfyUiOutputFile> FetchOutputAsync(CloudOutput output, CancellationToken ct);
}
