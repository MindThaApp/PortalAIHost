using System.Text.Json;

namespace Portal.AiHost.Contracts;

// Music creation and stems (docs/design/music-stems.md, docs/api-v1.md "Music and stems"). The wire shapes match the
// Music Portal contract (HOST-MUSIC-CONTRACT.md) field for field; fields the Host adds are marked additive. kind, stage,
// role, detail and licence_class are open sets: clients keep unknown values as strings.

/// <summary>Values of <see cref="MusicJobRequest.Kind"/>.</summary>
public static class MusicJobKinds
{
    public const string Generate = "generate";
    public const string Extend = "extend";
    public const string Loop = "loop";
    public const string Remake = "remake";

    /// <summary>The worker operation of a stems job (never a request kind).</summary>
    public const string Separate = "separate";

    public static bool IsKnown(string? kind) => kind is Generate or Extend or Loop or Remake;
}

/// <summary>What a music model does: <c>music</c> (generate, extend, loop, remake) or <c>stems</c> (separation).</summary>
public static class MusicModelKinds
{
    public const string Music = "music";
    public const string Stems = "stems";
}

/// <summary>Values of <c>stage</c> of a running music or stems job (open set).</summary>
public static class MusicStages
{
    public const string Loading = "loading";
    public const string Preparing = "preparing";
    public const string Generating = "generating";
    public const string Separating = "separating";
    public const string Encoding = "encoding";
    public const string Saving = "saving";
}

/// <summary>Values of a music model's <c>licence_class</c> (open set).</summary>
public static class MusicLicenceClasses
{
    public const string CommercialOk = "commercial_ok";
    public const string NonCommercial = "non_commercial";
}

/// <summary>Stem names a stems job may ask for (piano and guitar need a 6-stem model).</summary>
public static class StemNames
{
    public const string Vocals = "vocals";
    public const string Drums = "drums";
    public const string Bass = "bass";
    public const string Other = "other";
    public const string Piano = "piano";
    public const string Guitar = "guitar";

    public static readonly IReadOnlyList<string> All = [Vocals, Drums, Bass, Other, Piano, Guitar];
    public static readonly IReadOnlyList<string> Four = [Vocals, Drums, Bass, Other];
}

/// <summary>Output file types (open set). Stems never offer mp3.</summary>
public static class MusicFormats
{
    public const string Wav = "wav";
    public const string Flac = "flac";
    public const string Mp3 = "mp3";

    public static bool IsKnown(string? f) => f is Wav or Flac or Mp3;
}

/// <summary>Limits of the music and stems routes.</summary>
public static class MusicLimits
{
    public const double MinDurationS = 5;
    public const double MaxDurationS = 240;
    public const double DefaultDurationS = 30;
    public const double MinBpm = 40;
    public const double MaxBpm = 220;
    public const int MaxCount = 4;
    public const int MinBars = 1;
    public const int MaxBars = 32;
    public const double MinExtendS = 5;
    public const double MaxExtendS = 240;
    public const double DefaultExtendS = 30;
    public const double MinRemakeStrength = 0;
    public const double MaxRemakeStrength = 1;
    public const double DefaultRemakeStrength = 0.5;
    public const double MinRemakeSourceS = 1;

    /// <summary>Longest source of an extend job (and of a loop's source), in seconds.</summary>
    public const double MaxExtendSourceS = 600;

    /// <summary>Longest source of a stems job, in seconds.</summary>
    public const double MaxStemsSourceS = 1200;

    public const int MaxPromptChars = 2000;
    public const int MaxLyricsChars = 8000;
    public const int MaxModelIdChars = 64;

    /// <summary>Open music and stems jobs (queued or running) per app; more answer queue_full.</summary>
    public const int MaxOpenJobsPerApp = 8;

    /// <summary>Finished jobs remembered until the Host quits (their files stay).</summary>
    public const int MaxRememberedJobs = 200;
}

/// <summary>A source audio: the id of one of the caller's own audio uploads. No field ever takes a path.</summary>
public sealed class MusicSource
{
    public string? Upload { get; set; }
}

/// <summary>POST /host/music/jobs and /host/music/jobs/estimate.</summary>
public sealed class MusicJobRequest
{
    public string? Kind { get; set; }
    public string? Prompt { get; set; }
    public string? Lyrics { get; set; }

    /// <summary>Default true.</summary>
    public bool? Instrumental { get; set; }

    public double? DurationS { get; set; }
    public double? Bpm { get; set; }

    /// <summary><c>"&lt;note&gt; major|minor"</c>, for example "F# minor".</summary>
    public string? Key { get; set; }

    public long? Seed { get; set; }
    public int? Count { get; set; }
    public MusicSource? Source { get; set; }
    public double? ExtendS { get; set; }
    public int? Bars { get; set; }

    /// <summary>
    /// Remake only (0 to 1, default 0.5): how closely the remake follows the source song. 0 starts from noise (only the
    /// length comes from the source); 1 stays as close to the source as possible while still running refinement steps.
    /// </summary>
    public double? Strength { get; set; }

    public string? Format { get; set; }
    public string? Model { get; set; }
}

/// <summary>POST /host/stems/jobs.</summary>
public sealed class StemsJobRequest
{
    public MusicSource? Source { get; set; }
    public List<string>? Stems { get; set; }
    public string? Format { get; set; }
    public string? Model { get; set; }
}

/// <summary>One file of a finished job.</summary>
public sealed class MusicOutput
{
    /// <summary><c>out_1</c>, <c>out_2</c>...</summary>
    public string Id { get; set; } = "";

    /// <summary>mix, variation_2..4, or a stem name (open set).</summary>
    public string Role { get; set; } = "";

    /// <summary>GET this path (with the token) for the file.</summary>
    public string Url { get; set; } = "";

    public string ContentType { get; set; } = "";
    public double DurationS { get; set; }
    public long Bytes { get; set; }

    /// <summary>Additive: the file's name.</summary>
    public string? FileName { get; set; }

    /// <summary>Additive: the loudest sample of each of 200 equal slices of the file (0 to 1), for drawing a waveform.</summary>
    public List<float>? Peaks { get; set; }

    /// <summary>Additive, apps on this PC: the Host's own file. For reading; copy it before relying on it.</summary>
    public string? Path { get; set; }
}

public sealed class MusicResult
{
    public List<MusicOutput> Outputs { get; set; } = [];
}

/// <summary>A music or stems job (<c>mus_</c> or <c>stm_</c> and 32 hex digits).</summary>
public sealed class MusicJob
{
    public string Id { get; set; } = "";

    /// <summary><c>generation.music</c> or <c>generation.stems</c>.</summary>
    public string Object { get; set; } = "";

    /// <summary>queued, running, succeeded, failed or cancelled.</summary>
    public string State { get; set; } = "";

    public int? QueuePosition { get; set; }

    /// <summary>While running: see <see cref="MusicStages"/>.</summary>
    public string? Stage { get; set; }

    /// <summary>0 to 1, never goes back.</summary>
    public double Progress { get; set; }

    public string Model { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Additive.</summary>
    public DateTimeOffset? StartedAt { get; set; }

    /// <summary>Additive.</summary>
    public DateTimeOffset? FinishedAt { get; set; }

    /// <summary>Additive: while queued or running, the expected run time in seconds.</summary>
    public int? EstimatedSeconds { get; set; }

    /// <summary>Additive, music jobs: the seed used, so a variation can be repeated.</summary>
    public long? Seed { get; set; }

    public GenerationPlanInfo? Plan { get; set; }

    /// <summary>Set when failed (or cancelled by the Host): <c>code</c> and <c>message</c>, plus the usual extras.</summary>
    public ApiErrorBody? Error { get; set; }

    /// <summary>Set when succeeded.</summary>
    public MusicResult? Result { get; set; }
}

public sealed class MusicJobList
{
    public string Object { get; set; } = "list";
    public List<MusicJob> Data { get; set; } = [];
}

/// <summary>POST /host/music/jobs/estimate: the same checks as create, nothing queued, no model loaded.</summary>
public sealed class MusicEstimate
{
    public string Object { get; set; } = "generation.music.estimate";
    public string Model { get; set; } = "";
    public int EstimatedSeconds { get; set; }

    /// <summary><c>hardware</c> (from the model's rate on this PC) or later <c>measured</c>.</summary>
    public string EstimateSource { get; set; } = "hardware";

    public bool FitsThisPc { get; set; }
    public GenerationPlanInfo? Plan { get; set; }

    /// <summary>Expected size of all outputs together.</summary>
    public long OutputBytes { get; set; }
}

/// <summary>One music or stems model (GET /host/music/models, and the <c>models</c> lists in capabilities).</summary>
public sealed class MusicModelInfo
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary><c>music</c> or <c>stems</c> (open set).</summary>
    public string Kind { get; set; } = "";

    /// <summary><c>commercial_ok</c> or <c>non_commercial</c> (open set).</summary>
    public string LicenceClass { get; set; } = "";

    /// <summary>GET /host/music/models only: <c>catalogue</c> or <c>custom</c>.</summary>
    public string? Source { get; set; }

    public double MaxDurationS { get; set; }

    /// <summary>music: generate, extend, loop, remake, vocals, lyrics; stems: vocals, drums, bass, other, piano, guitar (open set).</summary>
    public Dictionary<string, bool> Supports { get; set; } = [];

    /// <summary>GET /host/music/models only.</summary>
    public long? SizeBytes { get; set; }

    /// <summary>GET /host/music/models only.</summary>
    public bool? FitsThisPc { get; set; }

    /// <summary>GET /host/music/models only: the model a job of its kind uses when it names none.</summary>
    public bool? Default { get; set; }
}

/// <summary><c>generation.music</c> and <c>generation.stems</c> of GET /host/capabilities (additive; older Hosts leave them out).</summary>
public sealed class MusicCapability
{
    public bool Available { get; set; }

    /// <summary>ready, busy, no_model, no_engine, later needs_download (open set; unknown means not available).</summary>
    public string Detail { get; set; } = GenerationDetailStates.NoEngine;

    public List<MusicModelInfo> Models { get; set; } = [];
    public double MaxDurationS { get; set; }
    public List<string> Formats { get; set; } = [];
}

/// <summary>Both music capability objects together (what the music service hands the capabilities builder).</summary>
public sealed record MusicAvailability(MusicCapability Music, MusicCapability Stems);

/// <summary>Helpers for the music error details.</summary>
public static class MusicErrorDetails
{
    public static Dictionary<string, JsonElement> Kind(string kind) =>
        new() { ["kind"] = JsonSerializer.SerializeToElement(kind, AiHostJsonContext.Default.String) };
}
