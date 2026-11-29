namespace Portal.AiHost.Core.Abstractions;

/// <summary>What ffprobe says about a clip an upscale will read.</summary>
public sealed record VideoClipInfo(double DurationSeconds, int Width, int Height, double Fps);

/// <summary>One video upscale as the job code hands it to the runner. <see cref="JobDir"/> belongs to this job alone.</summary>
public sealed record VideoUpscaleRun(
    string InputPath,
    string JobDir,
    string OutputPath,
    string Tier,
    int Scale,
    int? TargetHeight,
    bool Steady,
    double StartSeconds,
    double? EndSeconds,
    string Audio,
    string Device);

/// <summary>Progress of a video upscale: stage word (probing, upscaling, encoding, joining, saving) and counts.</summary>
public sealed record VideoUpscaleProgressInfo(string Stage, int SegmentsDone, int SegmentsTotal, long FramesDone, long FramesTotal);

/// <summary>
/// The video upscale pipeline as the job code sees it (the Host wraps ffmpeg, the ONNX helper and the segment state
/// file). Failures are <see cref="EngineException"/> with a short stable code.
/// </summary>
public interface IVideoUpscaler
{
    /// <summary>Why a tier cannot run now: <c>no_ffmpeg</c>, <c>no_engine</c>, <c>no_model</c>, or null when it can.</summary>
    string? Blocker(string tier);

    /// <summary>Length and size of a clip; null when it cannot be read.</summary>
    Task<VideoClipInfo?> ProbeAsync(string path, CancellationToken ct);

    /// <summary>Runs or resumes the upscale. A second call for the same <see cref="VideoUpscaleRun.JobDir"/> continues from the finished segments.</summary>
    Task RunAsync(VideoUpscaleRun run, IProgress<VideoUpscaleProgressInfo>? progress, CancellationToken ct);
}
