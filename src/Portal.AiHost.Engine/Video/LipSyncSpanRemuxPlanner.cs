using System.Globalization;
using System.Text;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Engine.Video;

/// <summary>One re-lip-synced video clip covering the interval [<see cref="StartSeconds"/>, <see cref="EndSeconds"/>].</summary>
public sealed record LipSyncSpanClip(string ClipPath, double StartSeconds, double EndSeconds);

/// <summary>Inputs for planning a non-destructive lip-sync span remux.</summary>
public sealed record LipSyncRemuxRequest(
    string OriginalVideoPath,
    double OriginalDurationSeconds,
    IReadOnlyList<LipSyncSpanClip> Spans,
    string WorkDirectory,
    string DesiredOutputPath,
    string? ReplacementAudioPath = null,
    MediaEncodeSettings? Encode = null);

/// <summary>One ordered slice of the reconstructed timeline, either an untouched original gap or a lip-synced span.</summary>
public sealed record LipSyncTimelineSegment(
    int Index,
    bool IsLipSynced,
    string SourcePath,
    double StartSeconds,
    double EndSeconds,
    string SegmentOutputPath)
{
    public double DurationSeconds => EndSeconds - StartSeconds;
}

/// <summary>One ffmpeg invocation in the remux plan.</summary>
public sealed record LipSyncRemuxStep(string Name, IReadOnlyList<string> FfmpegArgs, string OutputPath);

/// <summary>
/// Complete pure-logic plan for splicing re-lip-synced span clips back into an original video without modifying or
/// overwriting the user's source media.
/// </summary>
public sealed record LipSyncRemuxPlan(
    IReadOnlyList<LipSyncTimelineSegment> Segments,
    IReadOnlyList<LipSyncRemuxStep> TrimSteps,
    string ConcatListPath,
    string ConcatListContent,
    LipSyncRemuxStep ConcatAndMuxStep,
    string FinalOutputPath);

/// <summary>
/// Pure-logic planner that takes an original video's duration and re-lip-synced span clips with [start, end]
/// timestamps, builds the ordered timeline of untouched gaps and replaced spans, resolves a unique non-overwriting
/// output path, and generates exact non-destructive ffmpeg trim, concat, and audio-mux argument lists (all using
/// <c>-n</c>).
/// </summary>
public static class LipSyncSpanRemuxPlanner
{
    /// <summary>Gaps shorter than this (1 ms) are treated as contiguous with the adjacent span.</summary>
    public const double MinGapSeconds = 0.001;

    private static readonly string[] Quiet = ["-hide_banner", "-nostdin", "-loglevel", "info", "-stats"];

    private static string N(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    private static string Full(string path, string paramName)
    {
        if (string.IsNullOrWhiteSpace(path) ||
            !Path.IsPathFullyQualified(path) ||
            path.Contains("://", StringComparison.Ordinal) ||
            path.StartsWith("pipe:", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("A media path must be a full local file path.", paramName);
        }

        return path;
    }

    /// <summary>
    /// Resolves a unique output path that neither exists on disk (according to <paramref name="pathExists"/>) nor
    /// collides with any protected input path. Appends <c> (2)</c>, <c> (3)</c>, etc. before the file extension.
    /// </summary>
    public static string ResolveUniqueOutputPath(
        string desiredOutputPath,
        Func<string, bool>? pathExists = null,
        IEnumerable<string>? protectedPaths = null)
    {
        var fullDesired = Full(desiredOutputPath, nameof(desiredOutputPath));
        var exists = pathExists ?? File.Exists;
        var protectedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (protectedPaths is not null)
        {
            foreach (var p in protectedPaths)
            {
                if (!string.IsNullOrWhiteSpace(p))
                {
                    protectedSet.Add(Path.GetFullPath(p));
                }
            }
        }

        bool IsTaken(string candidate) =>
            protectedSet.Contains(Path.GetFullPath(candidate)) || exists(candidate);

        if (!IsTaken(fullDesired))
        {
            return fullDesired;
        }

        var dir = Path.GetDirectoryName(fullDesired) ?? string.Empty;
        var stem = Path.GetFileNameWithoutExtension(fullDesired);
        var ext = Path.GetExtension(fullDesired);

        for (var suffix = 2; suffix < int.MaxValue; suffix++)
        {
            var candidate = Path.Combine(dir, $"{stem} ({suffix.ToString(CultureInfo.InvariantCulture)}){ext}");
            if (!IsTaken(candidate))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("Unable to allocate a unique output path.");
    }

    /// <summary>Formats one line of an ffmpeg concat demuxer list file, escaping single quotes.</summary>
    public static string ConcatLine(string path) =>
        "file '" + Full(path, nameof(path)).Replace("'", "'\\''", StringComparison.Ordinal) + "'";

    /// <summary>
    /// Builds the full non-destructive remux plan: timeline segments, trim commands for untouched original gaps,
    /// concat list file content, and the final concat + audio-mux command targeting a unique output path.
    /// </summary>
    public static LipSyncRemuxPlan BuildPlan(LipSyncRemuxRequest request, Func<string, bool>? pathExists = null)
    {
        ArgumentNullException.ThrowIfNull(request);

        var originalVideo = Full(request.OriginalVideoPath, nameof(request.OriginalVideoPath));
        var workDir = Full(request.WorkDirectory, nameof(request.WorkDirectory));
        var desiredOutput = Full(request.DesiredOutputPath, nameof(request.DesiredOutputPath));
        string? replacementAudio = request.ReplacementAudioPath is null
            ? null
            : Full(request.ReplacementAudioPath, nameof(request.ReplacementAudioPath));

        if (!double.IsFinite(request.OriginalDurationSeconds) || request.OriginalDurationSeconds <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(request), "OriginalDurationSeconds must be finite and greater than zero.");
        }

        if (request.Spans is null || request.Spans.Count == 0)
        {
            throw new ArgumentException("At least one lip-sync span is required.", nameof(request));
        }

        var sortedSpans = new List<LipSyncSpanClip>(request.Spans.Count);
        foreach (var span in request.Spans)
        {
            ArgumentNullException.ThrowIfNull(span);
            Full(span.ClipPath, nameof(request.Spans));
            if (!double.IsFinite(span.StartSeconds) || !double.IsFinite(span.EndSeconds))
            {
                throw new ArgumentException("Span timestamps must be finite.", nameof(request));
            }

            if (span.StartSeconds < 0 || span.EndSeconds <= span.StartSeconds || span.EndSeconds > request.OriginalDurationSeconds)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(request),
                    $"Span [{N(span.StartSeconds)}, {N(span.EndSeconds)}] is outside [0, {N(request.OriginalDurationSeconds)}].");
            }

            sortedSpans.Add(span);
        }

        sortedSpans.Sort((a, b) => a.StartSeconds.CompareTo(b.StartSeconds));

        for (var i = 1; i < sortedSpans.Count; i++)
        {
            if (sortedSpans[i].StartSeconds < sortedSpans[i - 1].EndSeconds)
            {
                throw new ArgumentException(
                    $"Spans overlap at {N(sortedSpans[i].StartSeconds)}s (previous ends at {N(sortedSpans[i - 1].EndSeconds)}s).",
                    nameof(request));
            }
        }

        var protectedPaths = new List<string>(sortedSpans.Count + 2) { originalVideo };
        if (replacementAudio is not null)
        {
            protectedPaths.Add(replacementAudio);
        }

        foreach (var s in sortedSpans)
        {
            protectedPaths.Add(s.ClipPath);
        }

        var finalOutput = ResolveUniqueOutputPath(desiredOutput, pathExists, protectedPaths);

        var segments = new List<LipSyncTimelineSegment>();
        var trimSteps = new List<LipSyncRemuxStep>();
        var cursor = 0.0;

        void AddOriginalGap(double start, double end)
        {
            if (end - start <= MinGapSeconds)
            {
                return;
            }

            var index = segments.Count;
            var segPath = Path.Combine(workDir, $"seg_{index:D4}.mp4");
            var seg = new LipSyncTimelineSegment(index, false, originalVideo, start, end, segPath);
            segments.Add(seg);
            trimSteps.Add(new LipSyncRemuxStep(
                $"trim-{index:D4}",
                BuildTrimArgs(originalVideo, start, end - start, segPath, request.Encode),
                segPath));
        }

        foreach (var span in sortedSpans)
        {
            AddOriginalGap(cursor, span.StartSeconds);

            var index = segments.Count;
            segments.Add(new LipSyncTimelineSegment(index, true, span.ClipPath, span.StartSeconds, span.EndSeconds, span.ClipPath));
            cursor = span.EndSeconds;
        }

        AddOriginalGap(cursor, request.OriginalDurationSeconds);

        var concatListPath = Path.Combine(workDir, "concat.txt");
        var concatBuilder = new StringBuilder();
        foreach (var seg in segments)
        {
            concatBuilder.Append(ConcatLine(seg.SegmentOutputPath)).Append('\n');
        }

        var concatStep = new LipSyncRemuxStep(
            "concat-and-mux",
            BuildConcatAndMuxArgs(concatListPath, originalVideo, replacementAudio, finalOutput),
            finalOutput);

        return new LipSyncRemuxPlan(
            segments,
            trimSteps,
            concatListPath,
            concatBuilder.ToString(),
            concatStep,
            finalOutput);
    }

    /// <summary>Builds non-destructive ffmpeg arguments to trim one untouched video gap from the original file.</summary>
    public static IReadOnlyList<string> BuildTrimArgs(
        string originalVideoPath,
        double startSeconds,
        double durationSeconds,
        string segmentOutputPath,
        MediaEncodeSettings? encode = null)
    {
        var a = new List<string>(Quiet)
        {
            "-n",
            "-ss", N(startSeconds),
            "-t", N(durationSeconds),
            "-protocol_whitelist", "file,pipe",
            "-i", Full(originalVideoPath, nameof(originalVideoPath)),
            "-map", "0:v:0",
            "-an", "-sn", "-dn",
        };

        if (encode is null)
        {
            a.AddRange(["-c:v", FfmpegArgs.VideoEncoder, "-rate_control", "quality", "-quality", "80", "-pix_fmt", "yuv420p"]);
        }
        else
        {
            a.AddRange(FfmpegEncoders.VideoArgs(encode));
            a.AddRange(["-pix_fmt", "yuv420p"]);
        }

        a.AddRange(["-flags", "+cgop", "-f", "mp4", Full(segmentOutputPath, nameof(segmentOutputPath))]);
        return a;
    }

    /// <summary>Builds non-destructive ffmpeg arguments to concatenate the timeline segments and mux audio.</summary>
    public static IReadOnlyList<string> BuildConcatAndMuxArgs(
        string concatListPath,
        string originalVideoPath,
        string? replacementAudioPath,
        string finalOutputPath)
    {
        var a = new List<string>(Quiet)
        {
            "-n",
            "-f", "concat",
            "-safe", "0",
            "-protocol_whitelist", "file,pipe",
            "-i", Full(concatListPath, nameof(concatListPath)),
        };

        var hasReplacementAudio = replacementAudioPath is not null;
        var audioInput = hasReplacementAudio
            ? Full(replacementAudioPath!, nameof(replacementAudioPath))
            : Full(originalVideoPath, nameof(originalVideoPath));

        a.AddRange(["-protocol_whitelist", "file,pipe", "-i", audioInput]);
        a.AddRange(["-map", "0:v:0", "-map", hasReplacementAudio ? "1:a:0" : "1:a:0?"]);
        a.AddRange(["-c:v", "copy", "-c:a", FfmpegArgs.AudioEncoder, "-b:a", "192k", "-shortest", "-movflags", "+faststart", "-f", "mp4", Full(finalOutputPath, nameof(finalOutputPath))]);
        return a;
    }
}
