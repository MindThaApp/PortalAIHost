using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Portal.AiHost.Contracts.Control;

namespace Portal.AiHost.Core.Dashboard;

/// <summary>Rates of one set (defaults or one model override). Missing fields stay null and fall back to the defaults.</summary>
public sealed class CloudRates
{
    [JsonPropertyName("input_per_1m_tokens")]
    public decimal? InputPer1MTokens { get; set; }
    [JsonPropertyName("output_per_1m_tokens")]
    public decimal? OutputPer1MTokens { get; set; }
    public decimal? PerImage { get; set; }
    public decimal? PerSecondVideo { get; set; }
    public decimal? PerMinuteAudio { get; set; }
}

public sealed class CloudElectricity
{
    public bool Enabled { get; set; }
    public decimal RatePerKwh { get; set; }
    public decimal EstimatedWattsActive { get; set; }
}

/// <summary>The user's own <c>cloud-price-estimates.json</c>. The host ships no prices: every number comes from this file.</summary>
public sealed class CloudPriceFile
{
    public int SchemaVersion { get; set; } = 1;
    public string? CurrencySymbol { get; set; }
    public string? CurrencyCode { get; set; }
    public string? LastUpdatedNote { get; set; }
    public CloudRates Defaults { get; set; } = new();
    public Dictionary<string, CloudRates> ModelOverrides { get; set; } = new(StringComparer.Ordinal);
    public CloudElectricity Electricity { get; set; } = new();
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = true,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(CloudPriceFile))]
internal sealed partial class CloudPriceJsonContext : JsonSerializerContext
{
}

/// <summary>Result of reading the price file.</summary>
public sealed record CloudPriceLoad(bool Exists, bool Valid, string? ValidationError, bool Configured, CloudPriceFile? File);

/// <summary>Use of one model over a range, the input of the estimate.</summary>
public sealed record CloudUsage(string ModelId, long PromptTokens, long CompletionTokens, long Images, double VideoSeconds,
    double AudioSeconds);

/// <summary>Finds, validates and creates the price file, and does the estimate maths (spec section 4).</summary>
public static class CloudPriceEstimates
{
    public const string FileName = "cloud-price-estimates.json";
    public const decimal MaxRate = 1_000_000m;
    public const int MaxFileBytes = 64 * 1024;

    public static string PathIn(string dataDirectory) => Path.Combine(Path.GetFullPath(dataDirectory), FileName);

    /// <summary>
    /// Reads and validates the file. A missing file is not an error (Exists false, not configured). A bad file never
    /// throws: it comes back invalid with the field named, and the estimate stays off until it is fixed.
    /// </summary>
    public static CloudPriceLoad Load(string dataDirectory)
    {
        var path = PathIn(dataDirectory);
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                return new CloudPriceLoad(false, true, null, false, null);
            }

            if (info.Length > MaxFileBytes)
            {
                return Invalid("file: larger than 64 KiB");
            }

            return Parse(File.ReadAllBytes(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Invalid("file: cannot be read");
        }
    }

    /// <summary>Parses and validates the JSON of a price file.</summary>
    public static CloudPriceLoad Parse(ReadOnlySpan<byte> json)
    {
        CloudPriceFile? file;
        try
        {
            file = JsonSerializer.Deserialize(json, CloudPriceJsonContext.Default.CloudPriceFile);
        }
        catch (JsonException ex)
        {
            return Invalid(string.IsNullOrEmpty(ex.Path) || ex.Path == "$" ? "json: not valid JSON" : ex.Path.TrimStart('$', '.'));
        }

        if (file is null)
        {
            return Invalid("json: empty");
        }

        if (Validate(file) is { } error)
        {
            return Invalid(error);
        }

        return new CloudPriceLoad(true, true, null, HasAnyRate(file), file);
    }

    private static CloudPriceLoad Invalid(string error) => new(true, false, error, false, null);

    /// <summary>Names the first bad field, or null.</summary>
    public static string? Validate(CloudPriceFile f)
    {
        f.Defaults ??= new CloudRates();
        f.Electricity ??= new CloudElectricity();
        f.ModelOverrides ??= new Dictionary<string, CloudRates>(StringComparer.Ordinal);
        if (f.SchemaVersion != 1)
        {
            return "schema_version";
        }

        if (f.CurrencySymbol is { } sym && (sym.Length is < 1 or > 4 || sym.Any(char.IsControl)))
        {
            return "currency_symbol";
        }

        if (f.CurrencyCode is { } code && (code.Length > 8 || code.Any(char.IsControl)))
        {
            return "currency_code";
        }

        if (RatesError(f.Defaults, "defaults") is { } e1)
        {
            return e1;
        }

        foreach (var (id, rates) in f.ModelOverrides)
        {
            if (rates is null)
            {
                return "model_overrides." + Safe(id);
            }

            if (RatesError(rates, "model_overrides." + Safe(id)) is { } e2)
            {
                return e2;
            }
        }

        return Bad(f.Electricity.RatePerKwh) ? "electricity.rate_per_kwh"
            : Bad(f.Electricity.EstimatedWattsActive) ? "electricity.estimated_watts_active"
            : null;
    }

    /// <summary>A model id inside an error text: only the safe id characters, so no odd text travels in a message.</summary>
    private static string Safe(string id) => DashboardRules.ModelId(id) == id ? id : "(model)";

    private static string? RatesError(CloudRates r, string prefix)
    {
        foreach (var (name, value) in new (string, decimal?)[]
        {
            ("input_per_1m_tokens", r.InputPer1MTokens), ("output_per_1m_tokens", r.OutputPer1MTokens),
            ("per_image", r.PerImage), ("per_second_video", r.PerSecondVideo), ("per_minute_audio", r.PerMinuteAudio),
        })
        {
            if (value is { } v && Bad(v))
            {
                return prefix + "." + name;
            }
        }

        return null;
    }

    private static bool Bad(decimal v) => v < 0 || v > MaxRate;

    private static bool HasAnyRate(CloudPriceFile f) =>
        Any(f.Defaults) || f.ModelOverrides.Values.Any(r => r is not null && Any(r));

    private static bool Any(CloudRates r) =>
        r.InputPer1MTokens > 0 || r.OutputPer1MTokens > 0 || r.PerImage > 0 || r.PerSecondVideo > 0 || r.PerMinuteAudio > 0;

    /// <summary>The starter file: every rate zero, electricity off, no example model.</summary>
    public static string TemplateJson() => """
        {
          "schema_version": 1,
          "currency_symbol": "$",
          "currency_code": "USD",
          "last_updated_note": "Enter the prices you want to compare with. Portal AI Host ships no prices.",
          "defaults": {
            "input_per_1m_tokens": 0.0,
            "output_per_1m_tokens": 0.0,
            "per_image": 0.0,
            "per_second_video": 0.0,
            "per_minute_audio": 0.0
          },
          "model_overrides": {},
          "electricity": {
            "enabled": false,
            "rate_per_kwh": 0.0,
            "estimated_watts_active": 0.0
          }
        }
        """.ReplaceLineEndings("\r\n") + "\r\n";

    /// <summary>
    /// Writes the starter file only when no file exists. <see cref="FileMode.CreateNew"/> fails when the path exists, so
    /// an existing file is never opened for writing, truncated or replaced. Returns whether this call created it.
    /// </summary>
    public static bool CreateTemplateIfAbsent(string dataDirectory)
    {
        var path = PathIn(dataDirectory);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            stream.Write(new UTF8Encoding(false).GetBytes(TemplateJson()));
            return true;
        }
        catch (IOException) when (File.Exists(path))
        {
            return false;
        }
    }

    /// <summary>The status DTO for the pipe.</summary>
    public static DashboardPricesStatus Status(string dataDirectory, bool created = false)
    {
        var load = Load(dataDirectory);
        return new DashboardPricesStatus
        {
            Exists = load.Exists,
            Valid = load.Valid,
            ValidationError = load.ValidationError,
            Configured = load.Configured,
            Path = PathIn(dataDirectory),
            Created = created,
        };
    }

    // ---- the maths (spec 4.3) ------------------------------------------------------------------

    private static decimal Rate(decimal? model, decimal? fallback) => model ?? fallback ?? 0m;

    /// <summary>Gross cloud estimate of one model's use, with the model's own rates where it has overrides.</summary>
    public static decimal GrossFor(CloudPriceFile file, CloudUsage u)
    {
        file.ModelOverrides.TryGetValue(u.ModelId, out var o);
        var d = file.Defaults;
        var input = Rate(o?.InputPer1MTokens, d.InputPer1MTokens);
        var output = Rate(o?.OutputPer1MTokens, d.OutputPer1MTokens);
        var image = Rate(o?.PerImage, d.PerImage);
        var video = Rate(o?.PerSecondVideo, d.PerSecondVideo);
        var audio = Rate(o?.PerMinuteAudio, d.PerMinuteAudio);
        return u.PromptTokens / 1_000_000m * input
            + u.CompletionTokens / 1_000_000m * output
            + u.Images * image
            + ToDecimal(u.VideoSeconds) * video
            + ToDecimal(u.AudioSeconds) / 60m * audio;
    }

    private static decimal ToDecimal(double v) => double.IsFinite(v) && v > 0 && v < 1e12 ? (decimal)v : 0m;

    /// <summary>Electricity cost of the active time. Zero while the offset is off.</summary>
    public static decimal ElectricityCost(CloudPriceFile file, double activeSeconds)
    {
        var e = file.Electricity;
        if (!e.Enabled)
        {
            return 0m;
        }

        return ToDecimal(activeSeconds) / 3600m * (e.EstimatedWattsActive / 1000m) * e.RatePerKwh;
    }

    /// <summary>
    /// The estimate for a range. Without a valid, non-zero price file nothing is computed (all amounts null): never a
    /// fake zero saving. Always flagged as an estimate.
    /// </summary>
    public static DashboardEstimate Estimate(CloudPriceLoad load, IEnumerable<CloudUsage> usage, double activeSeconds)
    {
        var estimate = new DashboardEstimate { Configured = false, Valid = load.Valid, ValidationError = load.ValidationError };
        if (load.File is not { } file || !load.Valid)
        {
            return estimate;
        }

        estimate.CurrencySymbol = string.IsNullOrEmpty(file.CurrencySymbol) ? "$" : file.CurrencySymbol;
        estimate.CurrencyCode = file.CurrencyCode;
        estimate.ElectricityEnabled = file.Electricity.Enabled;
        if (!load.Configured)
        {
            return estimate;
        }

        var gross = usage.Sum(u => GrossFor(file, u));
        estimate.Configured = true;
        estimate.GrossEstimate = gross;
        if (file.Electricity.Enabled)
        {
            var cost = ElectricityCost(file, activeSeconds);
            estimate.ElectricityOffsetEstimate = cost;
            estimate.NetEstimate = gross - cost;
        }
        else
        {
            estimate.NetEstimate = gross;
        }

        return estimate;
    }

    /// <summary>Invariant text of an amount for exports.</summary>
    public static string Format(decimal? value) => value is { } v ? v.ToString("0.######", CultureInfo.InvariantCulture) : "";
}
