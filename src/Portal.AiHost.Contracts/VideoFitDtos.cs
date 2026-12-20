namespace Portal.AiHost.Contracts;

/// <summary>GET /host/video/fit: which video models fit this PC, with honest numbers. Read-only.</summary>
public sealed class VideoFitReport
{
    public string Object { get; set; } = "video.fit";

    /// <summary>The graphics card the fit was worked out for. Null fields: the hardware has not been read yet.</summary>
    public VideoFitHardware Hardware { get; set; } = new();

    /// <summary>The local engine that runs the models. When it is not present every local model is unavailable.</summary>
    public VideoFitEngine Engine { get; set; } = new();

    /// <summary>Id of the best model that fits this PC and has been checked on the host; null when none does. Look at that model's <c>available</c> to know whether it can run now.</summary>
    public string? Recommended { get; set; }

    public List<VideoFitModel> Models { get; set; } = [];
}

public sealed class VideoFitHardware
{
    public string? GpuName { get; set; }

    /// <summary>Dedicated memory of the card (never the shared system memory a small integrated GPU borrows).</summary>
    public long? VramBytes { get; set; }

    public bool HasGpu { get; set; }
}

public sealed class VideoFitEngine
{
    public bool Present { get; set; }
    public bool GpuBuild { get; set; }

    /// <summary>Fixed code when the engine is not present (<c>engine_missing</c>).</summary>
    public string? Reason { get; set; }
}

/// <summary>One catalogue video model and how it would run here.</summary>
public sealed class VideoFitModel
{
    /// <summary>Catalogue id; also the <c>model</c> of a video job and the id the download calls take.</summary>
    public string Id { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Family { get; set; } = "";
    public string Quant { get; set; } = "";
    public string? Licence { get; set; }

    /// <summary>True when every file of the model is on this PC.</summary>
    public bool Installed { get; set; }

    /// <summary>Bytes still to download for a full install (sum of the catalogue files).</summary>
    public long DownloadSizeBytes { get; set; }

    /// <summary>Deep link that opens the host's own Models page on the video downloads (the host's downloader does the download; no HTTP call starts one yet).</summary>
    public string DownloadLink { get; set; } = "portal-ai-host:models?category=video";

    /// <summary>One of <see cref="VideoFitVerdicts"/>.</summary>
    public string Fit { get; set; } = VideoFitVerdicts.Unknown;

    /// <summary><see cref="FitReasons"/> code for the verdict; omitted for <c>fits_fully</c>.</summary>
    public string? FitReason { get; set; }

    /// <summary>True when a job with this model can run on this PC now (installed or downloadable, engine present, checked on the host, and the fit is not too_big).</summary>
    public bool Available { get; set; }

    /// <summary>Fixed code when <c>available</c> is false: <c>engine_missing</c>, <c>not_verified</c>, <c>coming_soon</c> or <c>too_big</c>.</summary>
    public string? UnavailableReason { get; set; }

    /// <summary>Seconds for one clip of <see cref="EstBasis"/>'s size on this kind of card, from a measured run. Null when nobody has measured it yet.</summary>
    public int? EstSecondsPerClip { get; set; }

    /// <summary><c>measured</c> or <c>not_measured</c>.</summary>
    public string EstSource { get; set; } = "not_measured";

    /// <summary>The clip size the estimate is for. Null with the estimate.</summary>
    public VideoFitClip? EstClip { get; set; }

    /// <summary><see cref="VideoFeatureNames"/> the model supports (text to video is implied).</summary>
    public List<string> Features { get; set; } = [];

    /// <summary>True when the model makes the picture from a soundtrack. No current model does.</summary>
    public bool AudioToVideo { get; set; }
}

public sealed class VideoFitClip
{
    public int Width { get; set; }
    public int Height { get; set; }
    public int Frames { get; set; }
}

/// <summary>Values of <c>fit</c> in <see cref="VideoFitModel"/>. Open set: ignore unknown values.</summary>
public static class VideoFitVerdicts
{
    /// <summary>Runs entirely on the card with room to spare.</summary>
    public const string FitsFully = "fits_fully";

    /// <summary>Runs, but with part of the work on the processor or memory shared with the system: slower.</summary>
    public const string FitsPartial = "fits_partial";

    /// <summary>Would not load on this PC.</summary>
    public const string TooBig = "too_big";

    /// <summary>No usable graphics card: it would run on the processor only.</summary>
    public const string CpuOnly = "cpu_only";

    public const string Unknown = "unknown";
}
