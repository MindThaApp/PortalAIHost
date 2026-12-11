namespace Portal.AiHost.Contracts.Control;

// Dashboard (docs/specs/host-dashboard.md, docs/design/dashboard-core.md): local per-model metrics over the admin pipe only.
// Wire names are snake_case. Every value is a number, a model id, a model kind or a fixed error code: no prompt, answer,
// file name or other content ever appears here. Money fields are estimates and always travel with is_estimate = true.

/// <summary>Values of <see cref="DashboardGetRequest.Range"/>.</summary>
public static class DashboardRanges
{
    /// <summary>Today (the current local day).</summary>
    public const string Last24Hours = "24h";
    public const string Last7Days = "7d";
    public const string Last30Days = "30d";

    /// <summary>Every day kept (the retention window).</summary>
    public const string All = "all";

    public static bool IsKnown(string? range) => range is Last24Hours or Last7Days or Last30Days or All;
}

/// <summary>Values of <see cref="DashboardExportRequest.Format"/>.</summary>
public static class DashboardExportFormats
{
    public const string Csv = "csv";
    public const string Json = "json";
}

/// <summary>Fixed English text shipped with every money figure (the UI shows its own localised word "Estimate").</summary>
public static class DashboardEstimateText
{
    public const string Disclaimer = "Estimate calculated from user-editable cloud-price-estimates.json";
}

/// <summary>Payload of <c>dashboard.get</c>. Optional (defaults: 7d, all models).</summary>
public sealed class DashboardGetRequest
{
    /// <summary>See <see cref="DashboardRanges"/>.</summary>
    public string Range { get; set; } = DashboardRanges.Last7Days;

    /// <summary>Restrict the model rows and series to one model id.</summary>
    public string? ModelId { get; set; }
}

/// <summary>Payload of <c>dashboard.export</c>.</summary>
public sealed class DashboardExportRequest
{
    /// <summary>See <see cref="DashboardExportFormats"/>.</summary>
    public string Format { get; set; } = DashboardExportFormats.Csv;

    /// <summary>See <see cref="DashboardRanges"/>.</summary>
    public string Range { get; set; } = DashboardRanges.Last30Days;

    /// <summary>An existing folder to write into; null: the host's own exports folder. A file never replaces another file.</summary>
    public string? OutputDirectory { get; set; }
}

/// <summary>Answer to <c>dashboard.export</c>.</summary>
public sealed class DashboardExportResult
{
    public string FilePath { get; set; } = "";
    public string Format { get; set; } = DashboardExportFormats.Csv;
}

/// <summary>Answer to <c>dashboard.clear</c>.</summary>
public sealed class DashboardClearResult
{
    /// <summary>Number of daily stats files deleted.</summary>
    public int RemovedFiles { get; set; }
}

/// <summary>Host uptime facts.</summary>
public sealed class DashboardUptime
{
    public DateTimeOffset StartedAtUtc { get; set; }
    public long UptimeSeconds { get; set; }

    /// <summary>Host starts counted inside the range.</summary>
    public int ServiceStartsInRange { get; set; }
}

/// <summary>Memory now and peak since the model loaded today, for one loaded model.</summary>
public sealed class DashboardLiveModel
{
    public string ModelId { get; set; } = "";
    public string? DisplayName { get; set; }
    public string Kind { get; set; } = "";
    public long RamBytes { get; set; }
    public long VramBytes { get; set; }
    public long RamPeakBytes { get; set; }
    public long VramPeakBytes { get; set; }
}

/// <summary>What the PC does right now.</summary>
public sealed class DashboardLive
{
    public long RamUsedBytes { get; set; }
    public long VramUsedBytes { get; set; }
    public int? GpuUtilisationPercent { get; set; }
    public string GpuPressureState { get; set; } = GpuPressureStates.Unknown;

    /// <summary>Null when no read-only sensor exists: the UI hides the temperature cleanly. Never 0 or negative.</summary>
    public int? GpuTempC { get; set; }

    public bool IsUnifiedMemory { get; set; }
    public List<DashboardLiveModel> Models { get; set; } = [];
}

/// <summary>One model over the selected range. Null speed fields mean "unknown", never 0.</summary>
public sealed class DashboardModelRow
{
    public string ModelId { get; set; } = "";
    public string? DisplayName { get; set; }

    /// <summary>chat, embedding, image, video, upscale, speech, transcription, voice or other.</summary>
    public string Kind { get; set; } = "";

    public long Requests { get; set; }
    public long PromptTokens { get; set; }
    public long CompletionTokens { get; set; }
    public double? GenTokensPerSecond { get; set; }
    public double? PromptTokensPerSecond { get; set; }

    /// <summary>Average time to first token in streaming requests; null when none streamed.</summary>
    public double? TtftMs { get; set; }

    public double? SecPerStep { get; set; }
    public double? TotalRenderMs { get; set; }
    public double? Rtf { get; set; }
    public long ImagesCompleted { get; set; }
    public double VideoSecondsCompleted { get; set; }
    public double AudioSecondsTotal { get; set; }
    public long RamPeakBytes { get; set; }
    public long VramPeakBytes { get; set; }
    public long RamLastBytes { get; set; }
    public long VramLastBytes { get; set; }
    public int? GpuTempPeakC { get; set; }
    public long LoadedSeconds { get; set; }
    public int IdleUnloadCount { get; set; }
    public long? IdleUnloadMedianLagMs { get; set; }
    public long? IdleUnloadMaxLagMs { get; set; }
    public long RequestErrorCount { get; set; }
    public long EngineCrashCount { get; set; }
    public long EngineRetryCount { get; set; }
    public long BackendFallbackCount { get; set; }

    /// <summary>Fixed error code to count.</summary>
    public Dictionary<string, long> ErrorCodes { get; set; } = [];

    /// <summary>Estimated cloud price of this model's use; null while no valid price file is set up.</summary>
    public decimal? EstimatedVsCloud { get; set; }
}

/// <summary>One day of the series (charts and the paired accessible table).</summary>
public sealed class DashboardSeriesPoint
{
    /// <summary>Local day, yyyy-MM-dd.</summary>
    public string Day { get; set; } = "";

    public long Requests { get; set; }
    public long PromptTokens { get; set; }
    public long CompletionTokens { get; set; }
    public double? GenTokensPerSecond { get; set; }
    public double? PromptTokensPerSecond { get; set; }
    public double? SecPerStep { get; set; }
    public double? Rtf { get; set; }
    public long RamPeakBytes { get; set; }
    public long VramPeakBytes { get; set; }
    public long Errors { get; set; }

    /// <summary>Seconds the host ran that day.</summary>
    public long UptimeSeconds { get; set; }

    public int ServiceStarts { get; set; }
}

/// <summary>The "Saved vs cloud" estimate. Only computed from the user's own price file; never from built-in prices.</summary>
public sealed class DashboardEstimate
{
    /// <summary>True only with a valid price file that has at least one non-zero rate.</summary>
    public bool Configured { get; set; }

    public bool Valid { get; set; } = true;

    /// <summary>Names the field that is wrong, for example <c>defaults.per_image</c>.</summary>
    public string? ValidationError { get; set; }

    public string CurrencySymbol { get; set; } = "$";
    public string? CurrencyCode { get; set; }

    /// <summary>Always true.</summary>
    public bool IsEstimate { get; set; } = true;

    public string Disclaimer { get; set; } = DashboardEstimateText.Disclaimer;
    public decimal? GrossEstimate { get; set; }
    public decimal? ElectricityOffsetEstimate { get; set; }
    public decimal? NetEstimate { get; set; }
    public bool ElectricityEnabled { get; set; }
}

/// <summary>Answer to <c>dashboard.get</c>.</summary>
public sealed class DashboardSnapshot
{
    public int SchemaVersion { get; set; } = 1;
    public DateTimeOffset GeneratedAt { get; set; }
    public string Range { get; set; } = DashboardRanges.Last7Days;
    public int RetentionDays { get; set; }
    public DashboardUptime Uptime { get; set; } = new();
    public DashboardLive Live { get; set; } = new();
    public List<DashboardModelRow> Models { get; set; } = [];
    public List<DashboardSeriesPoint> Series { get; set; } = [];
    public DashboardEstimate Estimate { get; set; } = new();
}

/// <summary>Top level of a JSON export: the snapshot plus the estimate marker.</summary>
public sealed class DashboardExportDocument
{
    public bool IsEstimate { get; set; } = true;
    public string Disclaimer { get; set; } = DashboardEstimateText.Disclaimer;
    public DashboardSnapshot Snapshot { get; set; } = new();
}

/// <summary>Answer to <c>dashboard.prices.status</c> and <c>dashboard.prices.create_template</c>.</summary>
public sealed class DashboardPricesStatus
{
    /// <summary>Whether cloud-price-estimates.json exists.</summary>
    public bool Exists { get; set; }

    public bool Valid { get; set; } = true;
    public string? ValidationError { get; set; }

    /// <summary>Valid and at least one non-zero rate.</summary>
    public bool Configured { get; set; }

    /// <summary>The price file (for the "edit price file" action).</summary>
    public string Path { get; set; } = "";

    /// <summary>True when this call wrote the starter template. An existing file is never replaced.</summary>
    public bool Created { get; set; }
}
