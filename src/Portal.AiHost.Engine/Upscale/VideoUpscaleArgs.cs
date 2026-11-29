using System.Globalization;
using System.Text;
using System.Text.Json;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Engine.Upscale;

/// <summary>What ffprobe reports about a video to upscale: first video stream, container length, first audio stream.</summary>
public sealed record VideoSourceInfo(int Width, int Height, int FpsNum, int FpsDen, double DurationSeconds, string? AudioCodec)
{
    public double Fps => FpsNum / (double)FpsDen;
}

/// <summary>
/// Pure command-line builders of the video upscale pipeline. Every builder takes full local paths and returns the
/// argument list (never a shell string). Inputs are opened read-only (ffmpeg never writes to an input) and every
/// output is a new path: <c>-n</c> makes ffmpeg refuse to overwrite.
/// </summary>
public static class VideoUpscaleArgs
{
    public const int MaxFps = 120;
    public const double MaxSourceSeconds = 30 * 60;
    public const int MaxOutputHeight = 4320;

    public const string AudioCopy = "copy";
    public const string AudioNone = "none";
    public const string AudioAac = "aac";

    /// <summary>Filters of the "Steady" option: light de-flicker and mild temporal noise reduction.</summary>
    public const string SteadyFilter = "deflicker=size=5:mode=pm,hqdn3d=1.2:1.2:3:3";

    private static readonly string[] Quiet = ["-hide_banner", "-nostdin", "-loglevel", "info", "-stats"];

    // Audio codecs the MP4 container takes as they are; anything else is re-encoded to AAC.
    private static readonly HashSet<string> Mp4Audio = new(["aac", "mp3", "ac3"], StringComparer.OrdinalIgnoreCase);

    private static string N(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);

    private static string I(long v) => v.ToString(CultureInfo.InvariantCulture);

    private static string Full(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.Contains("://", StringComparison.Ordinal) || path.StartsWith("pipe:", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("A media path must be a full local file path.", nameof(path));
        }

        return path;
    }

    /// <summary>Probe as JSON: streams (type, codec, size, rates) and the container duration. Local files only.</summary>
    public static IReadOnlyList<string> Probe(string input) =>
    [
        "-v", "error", "-protocol_whitelist", "file",
        "-show_entries", "stream=codec_type,codec_name,width,height,r_frame_rate,avg_frame_rate",
        "-show_entries", "format=duration", "-of", "json", Full(input),
    ];

    /// <summary>Reads the JSON of <see cref="Probe"/>. Null when there is no video stream or no usable size, rate or length.</summary>
    public static VideoSourceInfo? ParseProbe(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("streams", out var streams) || streams.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            int width = 0, height = 0, num = 0, den = 1;
            var haveVideo = false;
            string? audio = null;
            foreach (var s in streams.EnumerateArray())
            {
                var type = Str(s, "codec_type");
                if (type == "video" && !haveVideo)
                {
                    haveVideo = true;
                    width = Int(s, "width");
                    height = Int(s, "height");
                    // Variable frame rate becomes constant at the average rate.
                    if (!TryRate(Str(s, "avg_frame_rate"), out num, out den) && !TryRate(Str(s, "r_frame_rate"), out num, out den))
                    {
                        return null;
                    }
                }
                else if (type == "audio" && audio is null)
                {
                    audio = Str(s, "codec_name") ?? "unknown";
                }
            }

            double duration = 0;
            if (root.TryGetProperty("format", out var fmt) && Str(fmt, "duration") is { } d &&
                double.TryParse(d, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) && double.IsFinite(parsed))
            {
                duration = parsed;
            }

            return haveVideo && width > 0 && height > 0 && duration > 0 ? new VideoSourceInfo(width, height, num, den, duration, audio) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static int Int(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.TryGetInt32(out var i) ? i : 0;

    private static bool TryRate(string? text, out int num, out int den)
    {
        num = 0;
        den = 1;
        if (text is null)
        {
            return false;
        }

        var parts = text.Split('/');
        if (parts.Length is < 1 or > 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out num) ||
            (parts.Length == 2 && !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out den)))
        {
            return false;
        }

        return num > 0 && den > 0;
    }

    /// <summary>
    /// Decodes one segment's frames to numbered PNGs (<c>%06d.png</c> from 1) at the constant rate. The seek lands half
    /// a frame after the segment's first frame so that rounding never picks the neighbour.
    /// </summary>
    public static IReadOnlyList<string> ExtractFrames(string input, string framesPattern, UpscaleSegment segment, VideoSourceInfo info, double rangeStartSeconds)
    {
        var start = rangeStartSeconds + (segment.StartFrame + 0.5) * info.FpsDen / info.FpsNum;
        var a = new List<string>(Quiet) { "-n", "-ss", N(start), "-protocol_whitelist", "file,pipe", "-i", Full(input) };
        a.AddRange(["-map", "0:v:0", "-an", "-sn", "-dn", "-vf", $"fps={info.FpsNum}/{info.FpsDen}", "-frames:v", I(segment.FrameCount),
            "-start_number", "1", Full(framesPattern)]);
        return a;
    }

    /// <summary>
    /// Encodes the upscaled frames of one segment (closed GOP, no audio). Output is yuv420p with even sides; with a
    /// target height the picture is resized with lanczos to it (width follows the aspect ratio).
    /// </summary>
    public static IReadOnlyList<string> EncodeSegment(string framesPattern, VideoSourceInfo info, string output, MediaEncodeSettings? encode,
        int? targetHeight, bool steady)
    {
        var filters = new List<string>();
        if (steady)
        {
            filters.Add(SteadyFilter);
        }

        filters.Add(targetHeight is { } h
            ? $"scale=-2:{I(h / 2 * 2)}:flags=lanczos"
            : "scale=trunc(iw/2)*2:trunc(ih/2)*2");
        filters.Add("format=yuv420p");

        var a = new List<string>(Quiet) { "-n", "-framerate", $"{info.FpsNum}/{info.FpsDen}", "-start_number", "1", "-i", Full(framesPattern),
            "-an", "-vf", string.Join(',', filters) };
        a.AddRange(encode is null
            ? ["-c:v", FfmpegArgs.VideoEncoder, "-rate_control", "quality", "-quality", "80"]
            : FfmpegEncoders.VideoArgs(encode));
        a.AddRange(["-flags", "+cgop", "-f", "mp4", Full(output)]);
        return a;
    }

    /// <summary>The audio mode that will really run: <c>copy</c> falls back to AAC when MP4 cannot hold the source codec.</summary>
    public static string ResolveAudio(string requested, string? sourceCodec) =>
        sourceCodec is null || requested == AudioNone
            ? AudioNone
            : requested == AudioCopy && Mp4Audio.Contains(sourceCodec) ? AudioCopy : AudioAac;

    /// <summary>One line of an ffmpeg concat list for a file (single quotes escaped the concat way).</summary>
    public static string ConcatLine(string path) => "file '" + Full(path).Replace("'", "'\\''", StringComparison.Ordinal) + "'";

    /// <summary>The text of the concat list file.</summary>
    public static string ConcatList(IEnumerable<string> segmentFiles)
    {
        var sb = new StringBuilder();
        foreach (var f in segmentFiles)
        {
            sb.Append(ConcatLine(f)).Append('\n');
        }

        return sb.ToString();
    }

    /// <summary>
    /// Joins the segment files (stream copy, no re-encode) listed in <paramref name="listFile"/> and, unless
    /// <paramref name="audio"/> is none, adds the source's sound for the same range (copied or AAC). The source is
    /// opened for reading only.
    /// </summary>
    public static IReadOnlyList<string> ConcatWithAudio(string listFile, string? source, double rangeStartSeconds, double rangeSeconds,
        string audio, string output)
    {
        var a = new List<string>(Quiet) { "-n", "-f", "concat", "-safe", "0", "-protocol_whitelist", "file,pipe", "-i", Full(listFile) };
        var withAudio = audio != AudioNone && source is not null;
        if (withAudio)
        {
            a.AddRange(["-ss", N(rangeStartSeconds), "-t", N(rangeSeconds), "-protocol_whitelist", "file,pipe", "-i", Full(source!)]);
        }

        a.AddRange(["-map", "0:v:0"]);
        if (withAudio)
        {
            a.AddRange(["-map", "1:a:0", "-c:a", audio == AudioCopy ? "copy" : FfmpegArgs.AudioEncoder]);
            if (audio == AudioAac)
            {
                a.AddRange(["-b:a", "192k"]);
            }

            a.Add("-shortest");
        }

        a.AddRange(["-c:v", "copy", "-movflags", "+faststart", "-f", "mp4", Full(output)]);
        return a;
    }
}
