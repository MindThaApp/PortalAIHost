using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;

namespace Portal.AiHost.Core.Dashboard;

/// <summary>
/// Turns daily files into a <see cref="DashboardSnapshot"/>. Pure: no clock, no disk, so every figure is testable with
/// plain data. Speeds are weighted (tokens over time summed, not an average of averages); a missing measurement is null,
/// never 0.
/// </summary>
public static class DashboardAggregator
{
    /// <summary>Inclusive local days of a range. "24h" is the current local day; "all" is the whole retention window.</summary>
    public static (DateOnly From, DateOnly To) RangeOf(string? range, DateOnly today, int retentionDays) =>
        range switch
        {
            DashboardRanges.Last24Hours => (today, today),
            DashboardRanges.Last30Days => (today.AddDays(-29), today),
            DashboardRanges.All => (today.AddDays(-(Math.Max(1, retentionDays) - 1)), today),
            _ => (today.AddDays(-6), today),
        };

    public static string NormalizeRange(string? range) => DashboardRanges.IsKnown(range) ? range! : DashboardRanges.Last7Days;

    public static DashboardSnapshot Build(IReadOnlyList<DashboardDayFile> days, string? range, string? modelId,
        DateTimeOffset now, int retentionDays, DateTimeOffset startedAtUtc, CloudPriceLoad prices, DashboardLive live,
        Func<string, string, string?>? displayName = null)
    {
        range = NormalizeRange(range);
        var filter = string.IsNullOrEmpty(modelId) ? null : modelId;
        bool Keep(DashboardModelDay r) => filter is null || string.Equals(r.ModelId, filter, StringComparison.Ordinal);

        var rows = days.SelectMany(d => d.Models).Where(Keep)
            .GroupBy(r => (r.Kind, r.ModelId))
            .Select(g => Combine(g.Key.Kind, g.Key.ModelId, days, filter))
            .OrderByDescending(r => r.Requests).ThenBy(r => r.ModelId, StringComparer.Ordinal).ThenBy(r => r.Kind, StringComparer.Ordinal)
            .ToList();

        var usage = rows.Select(r => new CloudUsage(r.ModelId, r.PromptTokens, r.CompletionTokens, r.ImagesCompleted,
            r.VideoSecondsCompleted, r.AudioSecondsTotal)).ToList();
        var activeSeconds = days.SelectMany(d => d.Models).Where(Keep).Sum(r => r.ActiveMs) / 1000.0;
        var estimate = CloudPriceEstimates.Estimate(prices, usage, activeSeconds);

        foreach (var row in rows)
        {
            row.DisplayName = displayName?.Invoke(row.ModelId, row.Kind);
            if (estimate.Configured && prices.File is { } file)
            {
                row.EstimatedVsCloud = CloudPriceEstimates.GrossFor(file,
                    new CloudUsage(row.ModelId, row.PromptTokens, row.CompletionTokens, row.ImagesCompleted,
                        row.VideoSecondsCompleted, row.AudioSecondsTotal));
            }
        }

        foreach (var m in live.Models)
        {
            m.DisplayName ??= displayName?.Invoke(m.ModelId, m.Kind);
        }

        return new DashboardSnapshot
        {
            GeneratedAt = now,
            Range = range,
            RetentionDays = retentionDays,
            Uptime = new DashboardUptime
            {
                StartedAtUtc = startedAtUtc,
                UptimeSeconds = Math.Max(0, (long)(now - startedAtUtc).TotalSeconds),
                ServiceStartsInRange = days.Sum(d => d.ServiceStarts),
            },
            Live = live,
            Models = rows,
            Series = days.Select(d => Point(d, filter)).ToList(),
            Estimate = estimate,
        };
    }

    private static DashboardSeriesPoint Point(DashboardDayFile day, string? filter)
    {
        var rows = day.Models.Where(r => filter is null || r.ModelId == filter).ToList();
        return new DashboardSeriesPoint
        {
            Day = day.Day,
            Requests = rows.Sum(r => r.Requests),
            PromptTokens = rows.Sum(r => r.PromptTokens),
            CompletionTokens = rows.Sum(r => r.CompletionTokens),
            GenTokensPerSecond = Rate(rows.Sum(r => r.GenTokens), rows.Sum(r => r.GenMs), 1),
            PromptTokensPerSecond = Rate(rows.Sum(r => r.PromptEvalTokens), rows.Sum(r => r.PromptEvalMs), 1),
            SecPerStep = Per(rows.Sum(r => r.SamplingMs), 1000.0 * rows.Sum(r => r.StepsDone), 3),
            Rtf = Per(rows.Sum(r => r.RtfWallMs), rows.Sum(r => r.RtfAudioMs), 3),
            RamPeakBytes = rows.Count == 0 ? 0 : rows.Max(r => r.RamPeakBytes),
            VramPeakBytes = rows.Count == 0 ? 0 : rows.Max(r => r.VramPeakBytes),
            Errors = rows.Sum(r => r.RequestErrors),
            UptimeSeconds = day.UptimeSeconds,
            ServiceStarts = day.ServiceStarts,
        };
    }

    private static DashboardModelRow Combine(string kind, string modelId, IReadOnlyList<DashboardDayFile> days, string? _)
    {
        var parts = days.OrderBy(d => d.Day, StringComparer.Ordinal)
            .SelectMany(d => d.Models.Where(r => r.Kind == kind && r.ModelId == modelId)).ToList();

        var lags = parts.SelectMany(p => p.IdleLagSamples).OrderBy(v => v).ToList();
        var lastMemory = parts.LastOrDefault(p => p.RamLastBytes > 0 || p.VramLastBytes > 0);
        var codes = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var p in parts)
        {
            foreach (var (code, count) in p.ErrorCodes)
            {
                codes[code] = codes.GetValueOrDefault(code) + count;
            }
        }

        var peakTemp = parts.Where(p => p.GpuTempPeakC is not null).Select(p => p.GpuTempPeakC!.Value).DefaultIfEmpty(0).Max();
        var ttftCount = parts.Sum(p => p.TtftCount);
        var jobs = parts.Sum(p => p.RenderJobs);
        return new DashboardModelRow
        {
            ModelId = modelId,
            Kind = kind,
            Requests = parts.Sum(p => p.Requests),
            PromptTokens = parts.Sum(p => p.PromptTokens),
            CompletionTokens = parts.Sum(p => p.CompletionTokens),
            GenTokensPerSecond = Rate(parts.Sum(p => p.GenTokens), parts.Sum(p => p.GenMs), 1),
            PromptTokensPerSecond = Rate(parts.Sum(p => p.PromptEvalTokens), parts.Sum(p => p.PromptEvalMs), 1),
            TtftMs = ttftCount > 0 ? Math.Round(parts.Sum(p => p.TtftMsSum) / (double)ttftCount, 1) : null,
            SecPerStep = Per(parts.Sum(p => p.SamplingMs), 1000.0 * parts.Sum(p => p.StepsDone), 3),
            TotalRenderMs = jobs > 0 ? Math.Round(parts.Sum(p => p.RenderMsSum) / (double)jobs, 1) : null,
            Rtf = Per(parts.Sum(p => p.RtfWallMs), parts.Sum(p => p.RtfAudioMs), 3),
            ImagesCompleted = parts.Sum(p => p.ImagesCompleted),
            VideoSecondsCompleted = Math.Round(parts.Sum(p => p.VideoSecondsCompleted), 3),
            AudioSecondsTotal = Math.Round(parts.Sum(p => p.AudioSecondsTotal), 3),
            RamPeakBytes = parts.Count == 0 ? 0 : parts.Max(p => p.RamPeakBytes),
            VramPeakBytes = parts.Count == 0 ? 0 : parts.Max(p => p.VramPeakBytes),
            RamLastBytes = lastMemory?.RamLastBytes ?? 0,
            VramLastBytes = lastMemory?.VramLastBytes ?? 0,
            GpuTempPeakC = peakTemp > 0 ? peakTemp : null,
            LoadedSeconds = parts.Sum(p => p.LoadedSeconds),
            IdleUnloadCount = parts.Sum(p => p.IdleUnloads),
            IdleUnloadMedianLagMs = lags.Count > 0 ? Median(lags) : null,
            IdleUnloadMaxLagMs = parts.Sum(p => p.IdleUnloads) > 0 ? parts.Max(p => p.IdleLagMaxMs) : null,
            RequestErrorCount = parts.Sum(p => p.RequestErrors),
            EngineCrashCount = parts.Sum(p => p.EngineCrashes),
            EngineRetryCount = parts.Sum(p => p.EngineRetries),
            BackendFallbackCount = parts.Sum(p => p.BackendFallbacks),
            ErrorCodes = codes,
        };
    }

    private static long Median(List<long> sorted)
    {
        var mid = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
    }

    /// <summary>tokens per second from tokens and milliseconds; null without a measured time (no division by zero).</summary>
    private static double? Rate(long tokens, long ms, int digits) =>
        tokens > 0 && ms > 0 ? Math.Round(tokens / (ms / 1000.0), digits) : null;

    /// <summary>numerator / denominator, null when the denominator or the numerator is not positive.</summary>
    private static double? Per(long numerator, double denominator, int digits) =>
        numerator > 0 && denominator > 0 ? Math.Round(numerator / denominator, digits) : null;
}
