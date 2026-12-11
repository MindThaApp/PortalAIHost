using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Dashboard;
using Portal.AiHost.Core.Tests.Support;

namespace Portal.AiHost.Core.Tests.Dashboard;

public sealed class DashboardExportAndClearTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero));

    public void Dispose() => _dir.Dispose();

    private DashboardService Create(out DashboardStore store)
    {
        store = new DashboardStore(_dir.Path, _time, TimeZoneInfo.Utc);
        store.RecordRequest("chat", "qwen3-8b", 1_000_000, 500_000, 5000, 500, 500, 5500);
        store.RecordGenerationJob("image", "sd-1.5", 20, 10_000, 12_000, 2, 0);
        return new DashboardService(_dir.Path, store, null, _time, displayName: (id, _) => id == "qwen3-8b" ? "Qwen3 8B" : null);
    }

    [Fact]
    public void Export_never_overwrites_and_numbers_the_collisions()
    {
        var path1 = DashboardExporter.WriteUnique(_dir.Path, _time.GetUtcNow(), "csv", "one");
        var path2 = DashboardExporter.WriteUnique(_dir.Path, _time.GetUtcNow(), "csv", "two");
        var path3 = DashboardExporter.WriteUnique(_dir.Path, _time.GetUtcNow(), "csv", "three");

        Assert.Equal(3, new[] { path1, path2, path3 }.Distinct().Count());
        Assert.EndsWith(" (2).csv", path2);
        Assert.EndsWith(" (3).csv", path3);
        Assert.Equal("one", File.ReadAllText(path1));
        Assert.Equal("two", File.ReadAllText(path2));
        Assert.Equal("three", File.ReadAllText(path3));
    }

    [Fact]
    public void Export_does_not_touch_a_file_that_already_has_the_name()
    {
        var first = DashboardExporter.WriteUnique(_dir.Path, _time.GetUtcNow(), "json", "keep me");
        var stamp = File.GetLastWriteTimeUtc(first);
        DashboardExporter.WriteUnique(_dir.Path, _time.GetUtcNow(), "json", "new");
        Assert.Equal("keep me", File.ReadAllText(first));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(first));
    }

    [Fact]
    public void Csv_export_marks_every_money_column_as_an_estimate()
    {
        using var service = Create(out _);
        File.WriteAllText(CloudPriceEstimates.PathIn(_dir.Path),
            """{ "defaults": { "input_per_1m_tokens": 2.0, "output_per_1m_tokens": 10.0, "per_image": 0.5 } }""");

        var result = service.Export(new DashboardExportRequest { Format = "csv", Range = "7d" });
        Assert.StartsWith(Path.Combine(_dir.Path, "exports"), result.FilePath);
        var lines = File.ReadAllLines(result.FilePath);
        Assert.StartsWith("# Estimate", lines[0]);
        Assert.Contains("estimated_vs_cloud_estimate", lines[1]);
        Assert.Contains("2026-11-20,qwen3-8b,chat,1,1000000,500000", lines[2]);
        Assert.EndsWith(",7", lines[2]); // 1 M input * 2 + 0.5 M output * 10 = 7
        Assert.EndsWith(",1", lines[3]); // 2 images * 0.5 = 1
    }

    [Fact]
    public void Csv_export_without_prices_leaves_the_estimate_empty()
    {
        using var service = Create(out _);
        var lines = File.ReadAllLines(service.Export(new DashboardExportRequest { Format = "csv" }).FilePath);
        Assert.All(lines.Skip(2), l => Assert.EndsWith(",", l));
    }

    [Fact]
    public void Json_export_carries_the_estimate_marker_and_disclaimer()
    {
        using var service = Create(out _);
        var result = service.Export(new DashboardExportRequest { Format = "json", Range = "30d" });
        using var doc = JsonDocument.Parse(File.ReadAllText(result.FilePath));
        Assert.True(doc.RootElement.GetProperty("is_estimate").GetBoolean());
        Assert.Contains("Estimate", doc.RootElement.GetProperty("disclaimer").GetString());
        Assert.True(doc.RootElement.GetProperty("snapshot").GetProperty("estimate").GetProperty("is_estimate").GetBoolean());
        Assert.Equal(2, doc.RootElement.GetProperty("snapshot").GetProperty("models").GetArrayLength());
    }

    [Fact]
    public void Export_to_a_given_folder_needs_an_existing_absolute_one()
    {
        using var service = Create(out _);
        var folder = Path.Combine(_dir.Path, "mine");
        Directory.CreateDirectory(folder);
        var ok = service.Export(new DashboardExportRequest { Format = "json", OutputDirectory = folder });
        Assert.Equal(folder, Path.GetDirectoryName(ok.FilePath));

        Assert.Equal(ErrorCodes.InvalidRequest, Assert.Throws<ApiException>(() =>
            service.Export(new DashboardExportRequest { OutputDirectory = "relative\\folder" })).Code);
        Assert.Equal(ErrorCodes.InvalidRequest, Assert.Throws<ApiException>(() =>
            service.Export(new DashboardExportRequest { OutputDirectory = Path.Combine(_dir.Path, "missing") })).Code);
        Assert.Equal(ErrorCodes.InvalidRequest, Assert.Throws<ApiException>(() =>
            service.Export(new DashboardExportRequest { Format = "xml" })).Code);
    }

    [Fact]
    public void Snapshot_uses_display_names_only_for_the_reply_never_the_file()
    {
        using var service = Create(out var store);
        store.Flush();
        var snapshot = service.Get(new DashboardGetRequest { Range = "24h" });
        Assert.Equal("Qwen3 8B", snapshot.Models.Single(m => m.ModelId == "qwen3-8b").DisplayName);
        Assert.DoesNotContain("Qwen3", File.ReadAllText(Path.Combine(store.Folder, "2026-11-20.json")));
        Assert.Equal(1, snapshot.Uptime.ServiceStartsInRange + 1); // none recorded in this test: 0 + 1
        Assert.Equal(90, snapshot.RetentionDays);
    }

    [Fact]
    public void Service_clear_leaves_prices_and_other_data_alone()
    {
        using var service = Create(out var store);
        store.Flush();
        File.WriteAllText(CloudPriceEstimates.PathIn(_dir.Path), "mine");
        var export = service.Export(new DashboardExportRequest { Format = "csv" });

        Assert.Equal(1, service.Clear().RemovedFiles);
        Assert.Equal("mine", File.ReadAllText(CloudPriceEstimates.PathIn(_dir.Path)));
        Assert.True(File.Exists(export.FilePath)); // exports are the user's files
        Assert.True(service.PricesStatus().Exists);
        Assert.False(service.CreatePricesTemplate().Created);
    }

    [Fact]
    public void Estimate_in_the_snapshot_follows_the_price_file()
    {
        using var service = Create(out _);
        Assert.False(service.Get(null).Estimate.Configured);

        Assert.True(service.CreatePricesTemplate().Created);
        Assert.False(service.Get(null).Estimate.Configured);

        File.WriteAllText(CloudPriceEstimates.PathIn(_dir.Path),
            """{ "currency_symbol": "EUR", "defaults": { "input_per_1m_tokens": 2.0, "output_per_1m_tokens": 10.0 } }""");
        var estimate = service.Get(null).Estimate;
        Assert.True(estimate.Configured);
        Assert.Equal(7m, estimate.GrossEstimate);
        Assert.Equal("EUR", estimate.CurrencySymbol);
        Assert.True(estimate.IsEstimate);
        Assert.Equal(7m, service.Get(null).Models.Single(m => m.ModelId == "qwen3-8b").EstimatedVsCloud);
    }
}
