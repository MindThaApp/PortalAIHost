using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Platform.Windows.Pipes;

namespace Portal.AiHost.Server.Tests;

/// <summary>The dashboard over the admin pipe only: numbers, no content, and off under a plain test data root.</summary>
public sealed class DashboardPipeTests
{
    private static JsonElement Json<T>(T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> info) =>
        JsonSerializer.SerializeToElement(value, info);

    private static T Read<T>(ControlEnvelope answer, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> info) =>
        answer.Payload!.Value.Deserialize(info)!;

    [Fact]
    public async Task Without_the_test_switch_the_dashboard_is_off_and_writes_nothing()
    {
        using var root = new TestRoot();
        await using var harness = await ShellHarness.StartAsync(root);
        await using var client = await ControlPipeClient.ConnectAsync(harness.Paths.PipeName);

        Assert.Null(harness.Shell.Dashboard);
        var ex = await Assert.ThrowsAsync<ControlPipeException>(() => client.ExchangeAsync(ControlTypes.DashboardGet, null));
        Assert.Equal(ErrorCodes.FeatureDisabled, ex.Code);
        Assert.False(Directory.Exists(Path.Combine(root.Path, "dashboard-stats")));
    }

    [Fact]
    public async Task ControlPipe_serves_snapshot_export_prices_and_clear()
    {
        using var root = new TestRoot();
        await using var harness = await ShellHarness.StartAsync(root, dashboard: true);
        await using var client = await ControlPipeClient.ConnectAsync(harness.Paths.PipeName);

        var dashboard = harness.Shell.Dashboard!;
        dashboard.Store.RecordRequest("chat", "qwen3-8b", 100, 50, 1000, 100, 100, 1100);

        var snapshot = Read(await client.ExchangeAsync(ControlTypes.DashboardGet,
            Json(new DashboardGetRequest { Range = "24h" }, AiHostJsonContext.Default.DashboardGetRequest)), AiHostJsonContext.Default.DashboardSnapshot);
        Assert.Equal("24h", snapshot.Range);
        Assert.Equal(1, snapshot.Uptime.ServiceStartsInRange);
        Assert.Equal(1, snapshot.Models.Single(m => m.ModelId == "qwen3-8b").Requests);
        Assert.False(snapshot.Estimate.Configured);
        Assert.True(snapshot.Estimate.IsEstimate);
        Assert.Null(snapshot.Live.GpuTempC);

        // the payload is optional
        Assert.NotNull(Read(await client.ExchangeAsync(ControlTypes.DashboardGet, null), AiHostJsonContext.Default.DashboardSnapshot));

        var prices = Read(await client.ExchangeAsync(ControlTypes.DashboardPricesStatus, null), AiHostJsonContext.Default.DashboardPricesStatus);
        Assert.False(prices.Exists);
        prices = Read(await client.ExchangeAsync(ControlTypes.DashboardPricesCreateTemplate, null), AiHostJsonContext.Default.DashboardPricesStatus);
        Assert.True(prices.Created);
        Assert.True(prices.Exists);
        Assert.False(prices.Configured);
        prices = Read(await client.ExchangeAsync(ControlTypes.DashboardPricesCreateTemplate, null), AiHostJsonContext.Default.DashboardPricesStatus);
        Assert.False(prices.Created);

        var export = Read(await client.ExchangeAsync(ControlTypes.DashboardExport,
            Json(new DashboardExportRequest { Format = "csv", Range = "7d" }, AiHostJsonContext.Default.DashboardExportRequest)),
            AiHostJsonContext.Default.DashboardExportResult);
        Assert.StartsWith(Path.Combine(root.Path, "exports"), export.FilePath);
        Assert.Contains("# Estimate", File.ReadAllText(export.FilePath));

        var bad = await Assert.ThrowsAsync<ControlPipeException>(() => client.ExchangeAsync(ControlTypes.DashboardExport,
            Json(new DashboardExportRequest { Format = "pdf" }, AiHostJsonContext.Default.DashboardExportRequest)));
        Assert.Equal(ErrorCodes.InvalidRequest, bad.Code);

        dashboard.Store.Flush();
        var cleared = Read(await client.ExchangeAsync(ControlTypes.DashboardClear, null), AiHostJsonContext.Default.DashboardClearResult);
        Assert.Equal(1, cleared.RemovedFiles);
        Assert.True(File.Exists(Path.Combine(root.Path, "cloud-price-estimates.json")));
        Assert.True(File.Exists(export.FilePath));
    }
}
