using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;

namespace Portal.AiHost.Core.Dashboard;

/// <summary>What the host knows about the graphics card right now (from the existing pressure tracker).</summary>
public sealed record DashboardLiveSource(int? GpuUtilisationPercent, string GpuPressureState, bool IsUnifiedMemory);

/// <summary>
/// The dashboard as the admin pipe sees it: snapshot, export, clear and price file. Owns nothing but the wiring of
/// <see cref="DashboardStore"/>, the sampler and the price file under one data folder.
/// </summary>
public sealed class DashboardService : IDisposable
{
    private readonly string _dataDirectory;
    private readonly TimeProvider _time;
    private readonly Func<DashboardLiveSource?>? _liveSource;
    private readonly Func<string, string, string?>? _displayName;

    public DashboardService(string dataDirectory, DashboardStore store, DashboardSampler? sampler = null, TimeProvider? time = null,
        Func<DashboardLiveSource?>? liveSource = null, Func<string, string, string?>? displayName = null)
    {
        _dataDirectory = Path.GetFullPath(dataDirectory);
        Store = store;
        Sampler = sampler;
        _time = time ?? TimeProvider.System;
        _liveSource = liveSource;
        _displayName = displayName;
    }

    public DashboardStore Store { get; }

    public DashboardSampler? Sampler { get; }

    public DashboardCollector Collector => field ??= new DashboardCollector(Store, _time);

    /// <summary>One timer step: memory reading and loaded time, then uptime and the debounced write.</summary>
    public void Tick()
    {
        try
        {
            Sampler?.Sample();
            Store.Tick();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Metrics never take the host down.
        }
    }

    public DashboardSnapshot Get(DashboardGetRequest? request)
    {
        var range = DashboardAggregator.NormalizeRange(request?.Range);
        return BuildSnapshot(range, request?.ModelId, out _);
    }

    private DashboardSnapshot BuildSnapshot(string range, string? modelId, out IReadOnlyList<DashboardDayFile> days)
    {
        var retention = Store.RetentionDays;
        var (from, to) = DashboardAggregator.RangeOf(range, Store.Today(), retention);
        days = Store.ReadDays(from, to);
        var prices = CloudPriceEstimates.Load(_dataDirectory);
        return DashboardAggregator.Build(days, range, modelId, _time.GetUtcNow(), retention, Store.StartedAtUtc, prices,
            LiveNow(), _displayName);
    }

    private DashboardLive LiveNow()
    {
        var models = Sampler?.Live.ToList() ?? [];
        var source = _liveSource?.Invoke();
        return new DashboardLive
        {
            RamUsedBytes = models.Sum(m => m.RamBytes),
            VramUsedBytes = models.Sum(m => m.VramBytes),
            GpuUtilisationPercent = source?.GpuUtilisationPercent,
            GpuPressureState = source?.GpuPressureState ?? GpuPressureStates.Unknown,
            GpuTempC = null, // no read-only sensor exists in this build: the field stays null and the UI hides it
            IsUnifiedMemory = source?.IsUnifiedMemory ?? false,
            Models = models,
        };
    }

    /// <summary>
    /// Exports the range as CSV or JSON to a new file. <see cref="DashboardExportRequest.OutputDirectory"/> must be an
    /// existing absolute folder; without it the host's own exports folder is used. Never replaces a file.
    /// </summary>
    public DashboardExportResult Export(DashboardExportRequest? request)
    {
        request ??= new DashboardExportRequest();
        var format = request.Format?.ToLowerInvariant();
        if (format is not (DashboardExportFormats.Csv or DashboardExportFormats.Json))
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "Export format must be csv or json.", "format");
        }

        string directory;
        if (string.IsNullOrWhiteSpace(request.OutputDirectory))
        {
            directory = Path.Combine(_dataDirectory, DashboardExporter.FolderName);
        }
        else
        {
            if (!Path.IsPathFullyQualified(request.OutputDirectory) || !Directory.Exists(request.OutputDirectory))
            {
                throw new ApiException(ErrorCodes.InvalidRequest, "The export folder must be an existing absolute folder.", "output_directory");
            }

            directory = request.OutputDirectory;
        }

        var range = DashboardAggregator.NormalizeRange(request.Range);
        var snapshot = BuildSnapshot(range, null, out var days);
        string text, ext;
        if (format == DashboardExportFormats.Csv)
        {
            text = DashboardExporter.BuildCsv(days, CloudPriceEstimates.Load(_dataDirectory));
            ext = "csv";
        }
        else
        {
            text = DashboardExporter.BuildJson(snapshot);
            ext = "json";
        }

        return new DashboardExportResult { FilePath = DashboardExporter.WriteUnique(directory, _time.GetUtcNow(), ext, text), Format = format };
    }

    /// <summary>Clear history: the dashboard's own daily files and today's numbers. Prices, settings and models stay.</summary>
    public DashboardClearResult Clear() => new() { RemovedFiles = Store.Clear() };

    public DashboardPricesStatus PricesStatus() => CloudPriceEstimates.Status(_dataDirectory);

    /// <summary>Creates the starter price file when none exists; an existing file is never touched.</summary>
    public DashboardPricesStatus CreatePricesTemplate() =>
        CloudPriceEstimates.Status(_dataDirectory, created: CloudPriceEstimates.CreateTemplateIfAbsent(_dataDirectory));

    public void Dispose() => Store.Dispose();
}
