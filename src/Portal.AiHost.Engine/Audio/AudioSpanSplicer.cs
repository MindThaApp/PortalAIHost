using System.Globalization;
using System.Text;

namespace Portal.AiHost.Engine;

/// <summary>
/// One edit span to apply to a source audio file:
/// delete (<see cref="EndSeconds"/> &gt; <see cref="StartSeconds"/>, <see cref="ReplacementAudioPath"/> null),
/// insert (<see cref="EndSeconds"/> == <see cref="StartSeconds"/>, <see cref="ReplacementAudioPath"/> set),
/// or replace (<see cref="EndSeconds"/> &gt; <see cref="StartSeconds"/>, <see cref="ReplacementAudioPath"/> set).
/// </summary>
public sealed record AudioSpliceSpan(
    double StartSeconds,
    double EndSeconds,
    string? ReplacementAudioPath = null,
    double ReplacementDurationSeconds = 0);

/// <summary>Configuration for <see cref="AudioSpanSplicer"/>.</summary>
public sealed record AudioSpliceOptions(
    double CrossfadeSeconds = 0.03,
    int SampleRate = 48000,
    string? OutputFormat = null);

/// <summary>One trimmed audio segment in a splice plan.</summary>
public sealed record AudioSpliceSegment(
    int InputIndex,
    double TrimStartSeconds,
    double TrimEndSeconds,
    double DurationSeconds);

/// <summary>Resolved inputs, segments, and per-join crossfades for an audio splice.</summary>
public sealed record AudioSplicePlan(
    IReadOnlyList<string> InputPaths,
    IReadOnlyList<AudioSpliceSegment> Segments,
    IReadOnlyList<double> CrossfadesSeconds,
    double EstimatedDurationSeconds);

/// <summary>
/// Builds non-destructive ffmpeg filtergraphs and unique output paths for word-timestamp audio splicing
/// with configurable crossfades on top of <see cref="FfmpegArgs"/> and <see cref="FfmpegRunner"/>.
/// </summary>
public static class AudioSpanSplicer
{
    /// <summary>Shortest crossfade kept between two audio segments; anything shorter becomes a hard cut.</summary>
    public const double MinCrossfadeSeconds = 0.005;

    private static readonly string[] Quiet = ["-hide_banner", "-nostdin", "-loglevel", "info", "-stats"];

    private static string N(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    private static string ValidateFullLocalPath(string path, string paramName)
    {
        if (string.IsNullOrWhiteSpace(path)
            || !Path.IsPathFullyQualified(path)
            || path.Contains("://", StringComparison.Ordinal)
            || path.StartsWith("pipe:", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("A media path must be a full local file path.", paramName);
        }

        return path;
    }

    /// <summary>
    /// Generates a unique output path that never equals <paramref name="sourceAudioPath"/> and does not
    /// collide with any existing file or directory on disk.
    /// </summary>
    public static string CreateUniqueOutputPath(
        string sourceAudioPath,
        string? outputDirectory = null,
        string suffix = "-edited",
        string? extension = null)
    {
        ValidateFullLocalPath(sourceAudioPath, nameof(sourceAudioPath));

        var directory = string.IsNullOrWhiteSpace(outputDirectory)
            ? Path.GetDirectoryName(sourceAudioPath) ?? throw new ArgumentException("Source path has no directory.", nameof(sourceAudioPath))
            : ValidateFullLocalPath(outputDirectory, nameof(outputDirectory));

        var stem = Path.GetFileNameWithoutExtension(sourceAudioPath);
        if (string.IsNullOrWhiteSpace(stem))
        {
            stem = "audio";
        }

        var ext = string.IsNullOrWhiteSpace(extension)
            ? Path.GetExtension(sourceAudioPath)
            : (extension.StartsWith('.') ? extension : "." + extension);
        if (string.IsNullOrEmpty(ext))
        {
            ext = ".wav";
        }

        var effectiveSuffix = suffix ?? string.Empty;
        var candidate = Path.Combine(directory, $"{stem}{effectiveSuffix}{ext}");
        var counter = 2;
        while (File.Exists(candidate)
            || Directory.Exists(candidate)
            || string.Equals(candidate, sourceAudioPath, StringComparison.OrdinalIgnoreCase))
        {
            candidate = Path.Combine(directory, $"{stem}{effectiveSuffix} ({counter.ToString(CultureInfo.InvariantCulture)}){ext}");
            counter++;
        }

        return candidate;
    }

    /// <summary>
    /// Resolves source and replacement segments and clamps per-join crossfade durations.
    /// Overlapping or adjacent spans are normalized in chronological order without duplicating source audio.
    /// </summary>
    public static AudioSplicePlan BuildPlan(
        string sourceAudioPath,
        double sourceDurationSeconds,
        IReadOnlyList<AudioSpliceSpan> spans,
        AudioSpliceOptions? options = null)
    {
        ValidateFullLocalPath(sourceAudioPath, nameof(sourceAudioPath));
        ArgumentNullException.ThrowIfNull(spans);

        if (!double.IsFinite(sourceDurationSeconds) || sourceDurationSeconds <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sourceDurationSeconds), "Source duration must be finite and positive.");
        }

        var opt = options ?? new AudioSpliceOptions();
        if (!double.IsFinite(opt.CrossfadeSeconds) || opt.CrossfadeSeconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "CrossfadeSeconds must be finite and non-negative.");
        }

        if (opt.SampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "SampleRate must be positive.");
        }

        var ordered = new List<AudioSpliceSpan>(spans.Count);
        for (var i = 0; i < spans.Count; i++)
        {
            var s = spans[i];
            if (!double.IsFinite(s.StartSeconds) || !double.IsFinite(s.EndSeconds) || s.StartSeconds < 0 || s.EndSeconds < s.StartSeconds)
            {
                throw new ArgumentOutOfRangeException(nameof(spans), $"Span at index {i.ToString(CultureInfo.InvariantCulture)} has invalid timestamps.");
            }

            if (s.ReplacementAudioPath is not null)
            {
                ValidateFullLocalPath(s.ReplacementAudioPath, nameof(spans));
                if (!double.IsFinite(s.ReplacementDurationSeconds) || s.ReplacementDurationSeconds <= 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(spans), $"Replacement span at index {i.ToString(CultureInfo.InvariantCulture)} requires a positive duration.");
                }
            }

            ordered.Add(s);
        }

        ordered.Sort(static (a, b) =>
        {
            var cmp = a.StartSeconds.CompareTo(b.StartSeconds);
            return cmp != 0 ? cmp : a.EndSeconds.CompareTo(b.EndSeconds);
        });

        var inputs = new List<string> { sourceAudioPath };
        var segments = new List<AudioSpliceSegment>();
        var cursor = 0.0;

        foreach (var span in ordered)
        {
            var spanStart = Math.Clamp(span.StartSeconds, 0, sourceDurationSeconds);
            var spanEnd = Math.Clamp(span.EndSeconds, spanStart, sourceDurationSeconds);
            var effectiveStart = Math.Max(cursor, spanStart);

            if (effectiveStart > cursor)
            {
                segments.Add(new AudioSpliceSegment(0, cursor, effectiveStart, effectiveStart - cursor));
            }

            if (span.ReplacementAudioPath is not null)
            {
                var inputIndex = inputs.Count;
                inputs.Add(span.ReplacementAudioPath);
                segments.Add(new AudioSpliceSegment(inputIndex, 0, span.ReplacementDurationSeconds, span.ReplacementDurationSeconds));
            }

            cursor = Math.Max(cursor, spanEnd);
        }

        if (cursor < sourceDurationSeconds)
        {
            segments.Add(new AudioSpliceSegment(0, cursor, sourceDurationSeconds, sourceDurationSeconds - cursor));
        }

        var crossfades = new List<double>(Math.Max(0, segments.Count - 1));
        var total = segments.Count > 0 ? segments[0].DurationSeconds : 0.0;

        for (var i = 1; i < segments.Count; i++)
        {
            var prevDur = segments[i - 1].DurationSeconds;
            var nextDur = segments[i].DurationSeconds;
            var clamped = Math.Min(opt.CrossfadeSeconds, Math.Min(prevDur, nextDur) / 2.0);
            if (clamped < MinCrossfadeSeconds)
            {
                clamped = 0;
            }

            crossfades.Add(clamped);
            total += nextDur - clamped;
        }

        return new AudioSplicePlan(inputs, segments, crossfades, total);
    }

    /// <summary>
    /// Builds the ffmpeg argument list for <paramref name="plan"/>. Always includes <c>-n</c> so ffmpeg
    /// refuses to overwrite an existing output file, and restricts protocols to <c>file,pipe</c>.
    /// </summary>
    public static IReadOnlyList<string> BuildFfmpegArgs(
        AudioSplicePlan plan,
        string outputPath,
        AudioSpliceOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ValidateFullLocalPath(outputPath, nameof(outputPath));

        if (plan.Segments.Count == 0)
        {
            throw new ArgumentException("The splice plan contains no audio segments.", nameof(plan));
        }

        if (plan.CrossfadesSeconds.Count != plan.Segments.Count - 1)
        {
            throw new ArgumentException("Crossfade count must be one less than segment count.", nameof(plan));
        }

        var opt = options ?? new AudioSpliceOptions();
        if (opt.SampleRate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "SampleRate must be positive.");
        }

        var args = new List<string>(Quiet) { "-n" };
        foreach (var input in plan.InputPaths)
        {
            ValidateFullLocalPath(input, nameof(plan));
            args.AddRange(["-protocol_whitelist", "file,pipe", "-i", input]);
        }

        var graph = new StringBuilder();
        for (var i = 0; i < plan.Segments.Count; i++)
        {
            var seg = plan.Segments[i];
            graph.Append(CultureInfo.InvariantCulture,
                $"[{seg.InputIndex}:a]atrim=start={N(seg.TrimStartSeconds)}:end={N(seg.TrimEndSeconds)},asetpts=PTS-STARTPTS,aresample={opt.SampleRate},aformat=sample_fmts=fltp:channel_layouts=stereo[s{i}];");
        }

        if (plan.Segments.Count == 1)
        {
            graph.Append("[s0]anull[aout]");
        }
        else
        {
            var acc = "s0";
            for (var i = 1; i < plan.Segments.Count; i++)
            {
                var cf = plan.CrossfadesSeconds[i - 1];
                var next = i == plan.Segments.Count - 1 ? "aout" : $"m{i}";
                if (cf >= MinCrossfadeSeconds)
                {
                    graph.Append(CultureInfo.InvariantCulture,
                        $"[{acc}][s{i}]acrossfade=d={N(cf)}:c1=tri:c2=tri[{next}];");
                }
                else
                {
                    graph.Append(CultureInfo.InvariantCulture,
                        $"[{acc}][s{i}]concat=n=2:v=0:a=1[{next}];");
                }

                acc = next;
            }
        }

        args.AddRange(["-filter_complex", graph.ToString().TrimEnd(';'), "-vn", "-map", "[aout]"]);
        AppendCodecArgs(args, opt.OutputFormat, outputPath);
        args.Add(outputPath);
        return args;
    }

    /// <summary>
    /// Executes a non-destructive audio splice through <paramref name="runner"/> and returns the unique output path.
    /// </summary>
    public static async Task<string> SpliceAsync(
        FfmpegRunner runner,
        string sourceAudioPath,
        double sourceDurationSeconds,
        IReadOnlyList<AudioSpliceSpan> spans,
        string? outputDirectory = null,
        AudioSpliceOptions? options = null,
        TimeSpan? timeout = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(runner);
        var plan = BuildPlan(sourceAudioPath, sourceDurationSeconds, spans, options);
        var ext = FormatToExtension(options?.OutputFormat);
        var outputPath = CreateUniqueOutputPath(sourceAudioPath, outputDirectory, "-edited", ext);
        var args = BuildFfmpegArgs(plan, outputPath, options);
        await runner.RunToolAsync(args, timeout ?? TimeSpan.FromMinutes(10), ct).ConfigureAwait(false);
        return outputPath;
    }

    private static string? FormatToExtension(string? format) => format?.Trim().ToLowerInvariant() switch
    {
        null or "" => null,
        "wav" => ".wav",
        "flac" => ".flac",
        "mp3" => ".mp3",
        "aac" or "m4a" => ".m4a",
        _ => throw new ArgumentException($"Unsupported audio format '{format}'.", nameof(format)),
    };

    private static void AppendCodecArgs(List<string> args, string? outputFormat, string outputPath)
    {
        var fmt = string.IsNullOrWhiteSpace(outputFormat)
            ? Path.GetExtension(outputPath).TrimStart('.').ToLowerInvariant()
            : outputFormat.Trim().ToLowerInvariant();

        switch (fmt)
        {
            case "flac":
                args.AddRange(["-c:a", "flac", "-sample_fmt", "s32", "-compression_level", "5"]);
                break;
            case "mp3":
                args.AddRange(["-c:a", "libmp3lame", "-b:a", "320k"]);
                break;
            case "aac":
            case "m4a":
                args.AddRange(["-c:a", FfmpegArgs.AudioEncoder, "-b:a", "192k"]);
                break;
            case "wav":
            case "":
                args.AddRange(["-c:a", "pcm_s16le"]);
                break;
            default:
                throw new ArgumentException($"Unsupported audio format '{fmt}'.", nameof(outputFormat));
        }
    }
}
