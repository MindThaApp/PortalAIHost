using System.Globalization;
using System.Text;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Settings;

namespace Portal.AiHost.Core.Dashboard;

/// <summary>
/// CSV and JSON exports. A file never replaces another: the name is
/// <c>portal-ai-host-dashboard-yyyy-MM-dd-HHmmss.ext</c>, then <c>name (2).ext</c>, <c>name (3).ext</c>, and the file is
/// created with CreateNew, so even a race cannot overwrite. Every money figure is marked as an estimate (CSV comment line
/// and column name, JSON <c>is_estimate</c> and disclaimer).
/// </summary>
public static class DashboardExporter
{
    public const string FolderName = "exports";

    public static string CsvHeaderComment =>
        "# Estimate: estimated_vs_cloud_estimate is an estimate calculated from your cloud-price-estimates.json, not a bill.";

    public static readonly string[] CsvColumns =
    [
        "day", "model_id", "kind", "requests", "prompt_tokens", "completion_tokens", "gen_tok_s", "prompt_tok_s",
        "ttft_ms", "sec_per_step", "rtf", "ram_peak_bytes", "vram_peak_bytes", "loaded_seconds", "idle_unloads",
        "request_errors", "engine_crashes", "engine_retries", "backend_fallbacks", "estimated_vs_cloud_estimate",
    ];

    /// <summary>The CSV text: a comment line, the header, then one row per day and model.</summary>
    public static string BuildCsv(IReadOnlyList<DashboardDayFile> days, CloudPriceLoad prices)
    {
        var sb = new StringBuilder();
        sb.Append(CsvHeaderComment).Append("\r\n");
        sb.Append(string.Join(',', CsvColumns)).Append("\r\n");
        foreach (var day in days.OrderBy(d => d.Day, StringComparer.Ordinal))
        {
            foreach (var r in day.Models.OrderBy(m => m.Kind, StringComparer.Ordinal).ThenBy(m => m.ModelId, StringComparer.Ordinal))
            {
                decimal? est = prices is { Valid: true, Configured: true, File: { } f }
                    ? CloudPriceEstimates.GrossFor(f, new CloudUsage(r.ModelId, r.PromptTokens, r.CompletionTokens,
                        r.ImagesCompleted, r.VideoSecondsCompleted, r.AudioSecondsTotal))
                    : null;
                sb.Append(string.Join(',',
                    day.Day, r.ModelId, r.Kind, N(r.Requests), N(r.PromptTokens), N(r.CompletionTokens),
                    D(r.GenMs > 0 && r.GenTokens > 0 ? r.GenTokens / (r.GenMs / 1000.0) : null, 1),
                    D(r.PromptEvalMs > 0 && r.PromptEvalTokens > 0 ? r.PromptEvalTokens / (r.PromptEvalMs / 1000.0) : null, 1),
                    D(r.TtftCount > 0 ? r.TtftMsSum / (double)r.TtftCount : null, 1),
                    D(r.StepsDone > 0 && r.SamplingMs > 0 ? r.SamplingMs / 1000.0 / r.StepsDone : null, 3),
                    D(r.RtfAudioMs > 0 && r.RtfWallMs > 0 ? r.RtfWallMs / (double)r.RtfAudioMs : null, 3),
                    N(r.RamPeakBytes), N(r.VramPeakBytes), N(r.LoadedSeconds), N(r.IdleUnloads), N(r.RequestErrors),
                    N(r.EngineCrashes), N(r.EngineRetries), N(r.BackendFallbacks), CloudPriceEstimates.Format(est)))
                    .Append("\r\n");
            }
        }

        return sb.ToString();
    }

    private static string N(long v) => v.ToString(CultureInfo.InvariantCulture);

    private static string D(double? v, int digits) => v is { } d ? Math.Round(d, digits).ToString("0.###", CultureInfo.InvariantCulture) : "";

    /// <summary>The JSON text: <see cref="DashboardExportDocument"/> (is_estimate, disclaimer and the snapshot).</summary>
    public static string BuildJson(DashboardSnapshot snapshot) =>
        JsonSerializer.Serialize(new DashboardExportDocument { Snapshot = snapshot }, AiHostJsonContext.Default.DashboardExportDocument);

    /// <summary>
    /// Writes the text to a new file in <paramref name="directory"/> and returns its path. The folder is created when it is
    /// the host's own exports folder; a given folder must exist.
    /// </summary>
    public static string WriteUnique(string directory, DateTimeOffset now, string extension, string text)
    {
        var dir = Path.GetFullPath(directory);
        Directory.CreateDirectory(dir);
        var stamp = now.ToLocalTime().ToString("yyyy-MM-dd-HHmmss", CultureInfo.InvariantCulture);
        var name = $"portal-ai-host-dashboard-{stamp}.{extension}";
        var bytes = new UTF8Encoding(false).GetBytes(text);
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var path = AtomicFile.UniquePath(dir, name);
            try
            {
                using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                stream.Write(bytes);
                return path;
            }
            catch (IOException) when (File.Exists(path))
            {
                // Someone else took the name between the check and the create: pick the next free one.
            }
        }

        throw new IOException("No free export file name.");
    }
}
