using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Portal.AiHost.Core.Dashboard;

/// <summary>
/// Size and count limits of the dashboard's own files. Every limit has a default; tests pass small ones.
/// </summary>
public sealed record DashboardLimits
{
    /// <summary>A daily file larger than this is shrunk (rows with the fewest requests go first) before it is written.</summary>
    public int MaxDayFileBytes { get; init; } = 256 * 1024;

    /// <summary>All daily files together; the oldest days go first.</summary>
    public long MaxFolderBytes { get; init; } = 16L * 1024 * 1024;

    /// <summary>Distinct model rows per day; further models share one "other" row per kind.</summary>
    public int MaxModelRowsPerDay { get; init; } = 64;

    /// <summary>Distinct error codes per model row and day; further codes count as "other_error".</summary>
    public int MaxErrorCodesPerRow { get; init; } = 16;

    /// <summary>Idle-unload lag samples kept per row and day (for the median).</summary>
    public int MaxIdleLagSamples { get; init; } = 32;

    /// <summary>A daily file bigger than this on disk is treated as unreadable.</summary>
    public int MaxReadBytes { get; init; } = 4 * 1024 * 1024;

    /// <summary>How long changes wait in memory before the next write.</summary>
    public TimeSpan FlushInterval { get; init; } = TimeSpan.FromSeconds(30);
}

/// <summary>
/// What may be stored. The dashboard keeps numbers, model ids, model kinds and fixed error codes, and nothing else.
/// Anything that does not look like one of those is replaced by a neutral value before it reaches a row, so a prompt,
/// a file name or a message that ends up in a model id or an error code field can never be written.
/// </summary>
public static partial class DashboardRules
{
    public const string OtherModel = "other";
    public const string OtherKind = "other";
    public const string UnknownError = "unknown_error";
    public const string OtherError = "other_error";

    /// <summary>Retention choices in days.</summary>
    public static readonly IReadOnlyList<int> RetentionChoices = [30, 90, 365];

    public const int DefaultRetentionDays = 90;

    private static readonly HashSet<string> Kinds = new(StringComparer.Ordinal)
    {
        "chat", "embedding", "image", "video", "upscale", "speech", "transcription", "voice", "rerank", OtherKind,
    };

    /// <summary>Model ids: catalogue ids and store ids. No space, no slash or backslash, no drive letter, at most 64 characters.</summary>
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._\-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex ModelIdPattern();

    /// <summary>Error codes are fixed snake_case words (api-v1 error codes).</summary>
    [GeneratedRegex(@"^[a-z][a-z0-9_]{0,39}$", RegexOptions.CultureInvariant)]
    private static partial Regex ErrorCodePattern();

    /// <summary>A daily stats file name. Anything else in the folder is never read, written or deleted.</summary>
    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}\.json$", RegexOptions.CultureInvariant)]
    public static partial Regex DayFileNamePattern();

    public static int ClampRetention(int days) => RetentionChoices.Contains(days) ? days : DefaultRetentionDays;

    public static string Kind(string? kind) => kind is not null && Kinds.Contains(kind) ? kind : OtherKind;

    public static string ModelId(string? id) => id is not null && ModelIdPattern().IsMatch(id) ? id : OtherModel;

    public static string ErrorCode(string? code) => code is not null && ErrorCodePattern().IsMatch(code) ? code : UnknownError;
}

/// <summary>One model (and kind) on one day. Sums and counts only; averages are derived when read.</summary>
public sealed class DashboardModelDay
{
    public string ModelId { get; set; } = "";
    public string Kind { get; set; } = "";

    public long Requests { get; set; }
    public long PromptTokens { get; set; }
    public long CompletionTokens { get; set; }

    /// <summary>Completion tokens and the milliseconds spent producing them (generation speed = tokens / ms).</summary>
    public long GenTokens { get; set; }
    public long GenMs { get; set; }

    /// <summary>Prompt tokens and milliseconds behind the prompt speed.</summary>
    public long PromptEvalTokens { get; set; }
    public long PromptEvalMs { get; set; }

    /// <summary>Sum and count of time to first token of streaming requests.</summary>
    public long TtftMsSum { get; set; }
    public long TtftCount { get; set; }

    /// <summary>Time the engine spent on requests and jobs (for the electricity offset).</summary>
    public long ActiveMs { get; set; }

    public long SamplingMs { get; set; }
    public long StepsDone { get; set; }
    public long RenderMsSum { get; set; }
    public long RenderJobs { get; set; }
    public long ImagesCompleted { get; set; }
    public double VideoSecondsCompleted { get; set; }
    public double AudioSecondsTotal { get; set; }

    /// <summary>Wall time and audio length of the jobs behind the real-time factor.</summary>
    public long RtfWallMs { get; set; }
    public long RtfAudioMs { get; set; }

    public long RamPeakBytes { get; set; }
    public long VramPeakBytes { get; set; }
    public long RamLastBytes { get; set; }
    public long VramLastBytes { get; set; }
    public int? GpuTempPeakC { get; set; }

    public long LoadedSeconds { get; set; }
    public int IdleUnloads { get; set; }
    public long IdleLagMaxMs { get; set; }
    public List<long> IdleLagSamples { get; set; } = [];

    public long RequestErrors { get; set; }
    public long EngineCrashes { get; set; }
    public long EngineRetries { get; set; }
    public long BackendFallbacks { get; set; }
    public Dictionary<string, long> ErrorCodes { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>The file of one local day: dashboard-stats\yyyy-MM-dd.json.</summary>
public sealed class DashboardDayFile
{
    public int SchemaVersion { get; set; } = 1;

    /// <summary>yyyy-MM-dd; must match the file name.</summary>
    public string Day { get; set; } = "";

    public long UptimeSeconds { get; set; }
    public int ServiceStarts { get; set; }
    public List<DashboardModelDay> Models { get; set; } = [];
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = false)]
[JsonSerializable(typeof(DashboardDayFile))]
internal sealed partial class DashboardJsonContext : JsonSerializerContext
{
}
