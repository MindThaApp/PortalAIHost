using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Engine.Upscale;

/// <summary>The ffmpeg side of the video upscale pipeline, so tests can run it without ffmpeg.</summary>
public interface IVideoUpscaleMedia
{
    /// <summary>First video stream, length and audio codec of a file; null when it cannot be read.</summary>
    Task<VideoSourceInfo?> ProbeAsync(string path, CancellationToken ct);

    /// <summary>Runs ffmpeg with the arguments. Throws <see cref="EngineException"/> when it fails, <see cref="OperationCanceledException"/> on cancel.</summary>
    Task RunAsync(IReadOnlyList<string> args, CancellationToken ct);
}

/// <summary>One video upscale. <see cref="JobDir"/> is a folder this job owns; the input is only ever read.</summary>
public sealed record VideoUpscaleJob(
    string InputPath,
    string JobDir,
    string OutputPath,
    string Model,
    int Scale,
    int? TargetHeight = null,
    bool Steady = true,
    double StartSeconds = 0,
    double? EndSeconds = null,
    string Audio = VideoUpscaleArgs.AudioCopy,
    MediaEncodeSettings? Encode = null,
    double SegmentSeconds = UpscaleSegmenter.DefaultSegmentSeconds);

/// <summary>Stage names of <see cref="VideoUpscaleProgress"/> (the job's <c>stage</c> field).</summary>
public static class VideoUpscaleStages
{
    public const string Probing = "probing";
    public const string Upscaling = "upscaling";
    public const string Encoding = "encoding";
    public const string Joining = "joining";
    public const string Saving = "saving";
}

public sealed record VideoUpscaleProgress(string Stage, int SegmentsDone, int SegmentsTotal, long FramesDone, long FramesTotal);

public sealed record VideoUpscaleResult(string OutputPath, int Width, int Height, double DurationSeconds, string Fps, int Segments,
    int SegmentsKept, string Audio);

/// <summary>A segment the state file records as finished.</summary>
public sealed record FinishedSegment(int Index, int Frames, long Bytes, string Sha256);

/// <summary>The job's state file (<c>state.json</c> in the job folder): which segments are finished and their hashes.</summary>
public sealed class VideoUpscaleState
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;

    /// <summary>Hash of everything that changes the segments (source, range, model, scale, encode ...). A different one means start over.</summary>
    public string Fingerprint { get; set; } = "";

    public int SegmentFrames { get; set; }

    public long TotalFrames { get; set; }

    public List<FinishedSegment> Done { get; set; } = [];
}

/// <summary>
/// Video upscale in segments: ffmpeg decodes a few seconds of frames, the engine upscales them, ffmpeg encodes the
/// segment; after the last one the segments are joined by stream copy together with the source's sound into a NEW file.
/// A state file records each finished segment and its SHA-256, so a job that was stopped (crash, restart, pause)
/// skips what is done and redoes only the unfinished segment. The input is never written; every file the pipeline
/// deletes lies inside <see cref="VideoUpscaleJob.JobDir"/> and was made by the pipeline.
/// </summary>
public sealed class VideoUpscalePipeline(IVideoUpscaleMedia media)
{
    public const string StateFileName = "state.json";

    public static string SegmentFile(string jobDir, int index) =>
        Path.Combine(jobDir, "segments", $"seg-{index.ToString("D5", CultureInfo.InvariantCulture)}.mp4");

    private static string FramesDir(string jobDir, int index, string leaf) =>
        Path.Combine(jobDir, "work", $"seg-{index.ToString("D5", CultureInfo.InvariantCulture)}", leaf);

    public async Task<VideoUpscaleResult> RunAsync(VideoUpscaleJob job, IUpscaleEngine engine, IProgress<VideoUpscaleProgress>? progress,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(engine);
        Validate(job);

        var state0 = await engine.CheckAsync(ct).ConfigureAwait(false);
        if (!state0.IsReady)
        {
            throw new UpscaleEngineException(state0.Status switch
            {
                UpscaleEngineStatus.NotInstalled => "engine_missing",
                UpscaleEngineStatus.NeedsHardware => "tier_unavailable",
                _ => "engine_error",
            }, state0.Reason ?? "The upscale engine is not ready.");
        }

        progress?.Report(new VideoUpscaleProgress(VideoUpscaleStages.Probing, 0, 0, 0, 0));
        var info = await media.ProbeAsync(job.InputPath, ct).ConfigureAwait(false)
            ?? throw new UpscaleEngineException("invalid_request", "The video could not be read.");
        if (info.Fps > VideoUpscaleArgs.MaxFps)
        {
            throw new UpscaleEngineException("unsupported_parameter", "The video has more than 120 frames per second.");
        }

        var start = Math.Clamp(job.StartSeconds, 0, info.DurationSeconds);
        var end = Math.Min(job.EndSeconds ?? info.DurationSeconds, info.DurationSeconds);
        var rangeSeconds = end - start;
        if (rangeSeconds <= 0)
        {
            throw new UpscaleEngineException("invalid_request", "The range holds no pictures.");
        }

        if (rangeSeconds > VideoUpscaleArgs.MaxSourceSeconds)
        {
            throw new UpscaleEngineException("unsupported_parameter", "The video is longer than 30 minutes.");
        }

        var outHeight = job.TargetHeight ?? info.Height * job.Scale;
        if (outHeight > VideoUpscaleArgs.MaxOutputHeight)
        {
            throw new UpscaleEngineException("unsupported_parameter", "The result would be taller than 4320 lines.");
        }

        var totalFrames = UpscaleSegmenter.FrameCount(rangeSeconds, info.FpsNum, info.FpsDen);
        var segFrames = UpscaleSegmenter.SegmentFrames(job.SegmentSeconds, info.FpsNum, info.FpsDen);
        var segments = UpscaleSegmenter.Plan(totalFrames, segFrames);
        var audio = VideoUpscaleArgs.ResolveAudio(job.Audio, info.AudioCodec);

        Directory.CreateDirectory(Path.Combine(job.JobDir, "segments"));
        var fingerprint = Fingerprint(job, info, start, end, segFrames);
        var state = LoadState(job.JobDir, fingerprint);
        state.SegmentFrames = segFrames;
        state.TotalFrames = totalFrames;
        var kept = VerifyKept(job.JobDir, state, segments);
        var keptBefore = kept.Count;
        var finished = segments.Where(s => kept.Contains(s.Index)).Sum(s => (long)s.FrameCount);

        foreach (var seg in segments)
        {
            ct.ThrowIfCancellationRequested();
            if (kept.Contains(seg.Index))
            {
                continue;
            }

            progress?.Report(new VideoUpscaleProgress(VideoUpscaleStages.Upscaling, kept.Count, segments.Count, finished, totalFrames));
            var done = await DoSegmentAsync(job, engine, info, seg, start, finished, totalFrames, kept.Count, segments.Count, progress, ct)
                .ConfigureAwait(false);
            state.Done.RemoveAll(d => d.Index == seg.Index);
            state.Done.Add(done);
            SaveState(job.JobDir, state);
            kept.Add(seg.Index);
            finished += seg.FrameCount;
        }

        progress?.Report(new VideoUpscaleProgress(VideoUpscaleStages.Joining, segments.Count, segments.Count, totalFrames, totalFrames));
        var partial = Path.Combine(job.JobDir, "result.partial.mp4");
        DeleteOwnedFile(job.JobDir, partial);
        var list = Path.Combine(job.JobDir, "concat.txt");
        DeleteOwnedFile(job.JobDir, list);
        WriteAtomic(list, Encoding.UTF8.GetBytes(VideoUpscaleArgs.ConcatList(segments.Select(s => SegmentFile(job.JobDir, s.Index)))));
        await media.RunAsync(VideoUpscaleArgs.ConcatWithAudio(list, audio == VideoUpscaleArgs.AudioNone ? null : job.InputPath, start,
            rangeSeconds, audio, partial), ct).ConfigureAwait(false);

        progress?.Report(new VideoUpscaleProgress(VideoUpscaleStages.Saving, segments.Count, segments.Count, totalFrames, totalFrames));
        if (!File.Exists(partial) || new FileInfo(partial).Length == 0)
        {
            throw new UpscaleEngineException("engine_error", "ffmpeg wrote no result.");
        }

        // Never overwrites: Move throws when the output name was taken meanwhile.
        File.Move(partial, job.OutputPath, overwrite: false);

        var width = job.TargetHeight is { } th
            ? (int)(Math.Round(info.Width * (double)th / info.Height / 2) * 2)
            : info.Width * job.Scale;
        return new VideoUpscaleResult(job.OutputPath, width / 2 * 2, outHeight / 2 * 2, totalFrames * info.FpsDen / (double)info.FpsNum,
            $"{info.FpsNum}/{info.FpsDen}", segments.Count, keptBefore, audio);
    }

    private async Task<FinishedSegment> DoSegmentAsync(VideoUpscaleJob job, IUpscaleEngine engine, VideoSourceInfo info, UpscaleSegment seg,
        double rangeStart, long finishedFrames, long totalFrames, int segmentsDone, int segmentsTotal, IProgress<VideoUpscaleProgress>? progress,
        CancellationToken ct)
    {
        var inDir = FramesDir(job.JobDir, seg.Index, "in");
        var outDir = FramesDir(job.JobDir, seg.Index, "out");

        // The decoded frames are cheap to redo, so a stale folder from a stopped run is replaced. Upscaled frames in
        // the out folder are kept: the engine skips the ones it already wrote.
        DeleteOwnedDir(job.JobDir, inDir);
        Directory.CreateDirectory(inDir);
        Directory.CreateDirectory(outDir);
        await media.RunAsync(VideoUpscaleArgs.ExtractFrames(job.InputPath, Path.Combine(inDir, "%06d.png"), seg, info, rangeStart), ct)
            .ConfigureAwait(false);
        var decoded = Directory.EnumerateFiles(inDir, "*.png").Count();
        if (decoded < 1)
        {
            throw new UpscaleEngineException("engine_error", "ffmpeg decoded no pictures for a segment.");
        }

        var frameProgress = progress is null
            ? null
            : new Progress<UpscaleProgress>(p => progress.Report(new VideoUpscaleProgress(VideoUpscaleStages.Upscaling, segmentsDone, segmentsTotal,
                finishedFrames + p.FramesDone, totalFrames)));
        await engine.UpscaleSegmentAsync(new UpscaleSegmentRequest(seg.Index, inDir, outDir, job.Model, job.Scale), frameProgress, ct)
            .ConfigureAwait(false);
        var upscaled = Directory.EnumerateFiles(outDir, "*.png").Count();
        if (upscaled != decoded)
        {
            throw new UpscaleEngineException("engine_error", "The engine did not write every picture of a segment.");
        }

        progress?.Report(new VideoUpscaleProgress(VideoUpscaleStages.Encoding, segmentsDone, segmentsTotal, finishedFrames, totalFrames));
        var final = SegmentFile(job.JobDir, seg.Index);
        var part = final + ".partial";
        DeleteOwnedFile(job.JobDir, part);
        DeleteOwnedFile(job.JobDir, final);
        await media.RunAsync(VideoUpscaleArgs.EncodeSegment(Path.Combine(outDir, "%06d.png"), info, part, job.Encode, job.TargetHeight, job.Steady), ct)
            .ConfigureAwait(false);
        if (!File.Exists(part) || new FileInfo(part).Length == 0)
        {
            throw new UpscaleEngineException("engine_error", "ffmpeg wrote no segment.");
        }

        File.Move(part, final, overwrite: false);
        var record = new FinishedSegment(seg.Index, decoded, new FileInfo(final).Length, HashFile(final));

        // The frames of a finished segment are no longer needed; free the disk.
        DeleteOwnedDir(job.JobDir, Path.GetDirectoryName(inDir)!);
        return record;
    }

    private static void Validate(VideoUpscaleJob job)
    {
        foreach (var p in new[] { job.InputPath, job.JobDir, job.OutputPath })
        {
            if (!Path.IsPathFullyQualified(p))
            {
                throw new ArgumentException("Paths must be full local paths.", nameof(job));
            }
        }

        if (!File.Exists(job.InputPath))
        {
            throw new UpscaleEngineException("invalid_request", "The source video is missing.");
        }

        if (File.Exists(job.OutputPath) || Directory.Exists(job.OutputPath))
        {
            throw new InvalidOperationException("The output path already exists.");
        }

        if (job.Scale is < 2 or > 4)
        {
            throw new UpscaleEngineException("unsupported_parameter", "scale is 2, 3 or 4.");
        }

        if (job.TargetHeight is { } h && (h < 720 || h > VideoUpscaleArgs.MaxOutputHeight))
        {
            throw new UpscaleEngineException("unsupported_parameter", "target_height is 720 to 4320.");
        }

        if (job.Audio is not (VideoUpscaleArgs.AudioCopy or VideoUpscaleArgs.AudioNone or VideoUpscaleArgs.AudioAac))
        {
            throw new UpscaleEngineException("unsupported_parameter", "audio is copy, none or aac.");
        }
    }

    internal static string Fingerprint(VideoUpscaleJob job, VideoSourceInfo info, double start, double end, int segFrames)
    {
        var f = new FileInfo(job.InputPath);
        var text = string.Join('|', f.Length.ToString(CultureInfo.InvariantCulture), f.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture),
            job.Model, job.Scale, job.TargetHeight, job.Steady, start.ToString("0.######", CultureInfo.InvariantCulture),
            end.ToString("0.######", CultureInfo.InvariantCulture), info.FpsNum, info.FpsDen, segFrames, job.Encode);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    private static VideoUpscaleState LoadState(string jobDir, string fingerprint)
    {
        var path = Path.Combine(jobDir, StateFileName);
        if (File.Exists(path))
        {
            try
            {
                var s = JsonSerializer.Deserialize(File.ReadAllText(path), VideoUpscaleJsonContext.Default.VideoUpscaleState);
                if (s is { Version: VideoUpscaleState.CurrentVersion } && string.Equals(s.Fingerprint, fingerprint, StringComparison.Ordinal))
                {
                    return s;
                }
            }
            catch (Exception e) when (e is JsonException or IOException)
            {
                // An unreadable state file means start over.
            }
        }

        // Different job or damaged state: the old segments no longer fit.
        DeleteOwnedDir(jobDir, Path.Combine(jobDir, "segments"));
        DeleteOwnedDir(jobDir, Path.Combine(jobDir, "work"));
        Directory.CreateDirectory(Path.Combine(jobDir, "segments"));
        return new VideoUpscaleState { Fingerprint = fingerprint };
    }

    private static void SaveState(string jobDir, VideoUpscaleState state) =>
        WriteAtomic(Path.Combine(jobDir, StateFileName), JsonSerializer.SerializeToUtf8Bytes(state, VideoUpscaleJsonContext.Default.VideoUpscaleState));

    /// <summary>The segments whose files still match the state file (same size and SHA-256). The state is trimmed to those.</summary>
    private static HashSet<int> VerifyKept(string jobDir, VideoUpscaleState state, IReadOnlyList<UpscaleSegment> segments)
    {
        var kept = new HashSet<int>();
        var good = new List<FinishedSegment>();
        foreach (var d in state.Done)
        {
            var file = SegmentFile(jobDir, d.Index);
            if (segments.Any(s => s.Index == d.Index) && File.Exists(file) && new FileInfo(file).Length == d.Bytes &&
                string.Equals(HashFile(file), d.Sha256, StringComparison.OrdinalIgnoreCase) && kept.Add(d.Index))
            {
                good.Add(d);
            }
        }

        state.Done = good;
        return kept;
    }

    // The job's own small files (state, concat list): a new temp file next to the target, then swapped in, so a crash
    // never leaves half a state file.
    private static void WriteAtomic(string path, byte[] bytes)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllBytes(temp, bytes);
        File.Move(temp, path, overwrite: true);
    }

    private static string HashFile(string path)
    {
        using var s = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(s));
    }

    private static bool Inside(string jobDir, string path)
    {
        var root = Path.GetFullPath(jobDir).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    private static void DeleteOwnedFile(string jobDir, string path)
    {
        if (!Inside(jobDir, path))
        {
            throw new InvalidOperationException("Refusing to delete outside the job folder.");
        }

        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }

    private static void DeleteOwnedDir(string jobDir, string path)
    {
        if (!Inside(jobDir, path))
        {
            throw new InvalidOperationException("Refusing to delete outside the job folder.");
        }

        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }
}

[System.Text.Json.Serialization.JsonSourceGenerationOptions(WriteIndented = true)]
[System.Text.Json.Serialization.JsonSerializable(typeof(VideoUpscaleState))]
internal sealed partial class VideoUpscaleJsonContext : System.Text.Json.Serialization.JsonSerializerContext;
