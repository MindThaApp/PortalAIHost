using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;

namespace Portal.AiHost.Contracts.Tests;

/// <summary>The dashboard messages read and write the same snake_case JSON.</summary>
public class DashboardContractTests
{
    private static readonly AiHostJsonContext Ctx = AiHostJsonContext.Default;

    private static void RoundTrip<T>(string json, JsonTypeInfo<T> info)
    {
        var value = JsonSerializer.Deserialize(json, info);
        Assert.NotNull(value);
        var written = JsonSerializer.Serialize(value, info);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(json), JsonNode.Parse(written)),
            $"Round trip changed the JSON.\nExpected: {json}\nActual:   {written}");
    }

    [Fact]
    public void Message_names() => Assert.Equal(
        ["dashboard.get", "dashboard.export", "dashboard.clear", "dashboard.prices.status", "dashboard.prices.create_template"],
        [ControlTypes.DashboardGet, ControlTypes.DashboardExport, ControlTypes.DashboardClear,
         ControlTypes.DashboardPricesStatus, ControlTypes.DashboardPricesCreateTemplate]);

    [Fact]
    public void GetRequest() => RoundTrip("""{ "range": "30d", "model_id": "qwen3-8b" }""", Ctx.DashboardGetRequest);

    [Fact]
    public void ExportRequest() => RoundTrip("""{ "format": "json", "range": "all", "output_directory": "C:/exports" }""", Ctx.DashboardExportRequest);

    [Fact]
    public void ExportAndClearResults()
    {
        RoundTrip("""{ "file_path": "C:/data/exports/a.csv", "format": "csv" }""", Ctx.DashboardExportResult);
        RoundTrip("""{ "removed_files": 4 }""", Ctx.DashboardClearResult);
    }

    [Fact]
    public void PricesStatus() => RoundTrip("""
        { "exists": true, "valid": false, "validation_error": "defaults.per_image", "configured": false,
          "path": "C:/data/cloud-price-estimates.json", "created": false }
        """, Ctx.DashboardPricesStatus);

    [Fact]
    public void Snapshot() => RoundTrip("""
        { "schema_version": 1, "generated_at": "2026-12-11T10:00:00+00:00", "range": "7d", "retention_days": 90,
          "uptime": { "started_at_utc": "2026-12-11T08:00:00+00:00", "uptime_seconds": 7200, "service_starts_in_range": 2 },
          "live": { "ram_used_bytes": 4000, "vram_used_bytes": 8000, "gpu_utilisation_percent": 41, "gpu_pressure_state": "none",
                    "is_unified_memory": true,
                    "models": [ { "model_id": "qwen3-8b", "display_name": "Qwen3 8B", "kind": "chat", "ram_bytes": 4000,
                                  "vram_bytes": 8000, "ram_peak_bytes": 5000, "vram_peak_bytes": 9000 } ] },
          "models": [ { "model_id": "qwen3-8b", "display_name": "Qwen3 8B", "kind": "chat", "requests": 12, "prompt_tokens": 1200,
                        "completion_tokens": 800, "gen_tokens_per_second": 41.5, "prompt_tokens_per_second": 310.2, "ttft_ms": 220.5,
                        "images_completed": 0, "video_seconds_completed": 0, "audio_seconds_total": 0,
                        "ram_peak_bytes": 5000, "vram_peak_bytes": 9000, "ram_last_bytes": 4000, "vram_last_bytes": 8000,
                        "loaded_seconds": 3600, "idle_unload_count": 2, "idle_unload_median_lag_ms": 350, "idle_unload_max_lag_ms": 500,
                        "request_error_count": 1, "engine_crash_count": 0, "engine_retry_count": 0, "backend_fallback_count": 0,
                        "error_codes": { "rate_limited": 1 }, "estimated_vs_cloud": 1.25 } ],
          "series": [ { "day": "2026-12-11", "requests": 12, "prompt_tokens": 1200, "completion_tokens": 800,
                        "gen_tokens_per_second": 41.5, "ram_peak_bytes": 5000, "vram_peak_bytes": 9000, "errors": 1,
                        "uptime_seconds": 7200, "service_starts": 2 } ],
          "estimate": { "configured": true, "valid": true, "currency_symbol": "EUR", "currency_code": "EUR", "is_estimate": true,
                        "disclaimer": "Estimate calculated from user-editable cloud-price-estimates.json",
                        "gross_estimate": 1.25, "electricity_offset_estimate": 0.2, "net_estimate": 1.05, "electricity_enabled": true } }
        """, Ctx.DashboardSnapshot);

    [Fact]
    public void ExportDocument()
    {
        var doc = new DashboardExportDocument();
        var node = JsonNode.Parse(JsonSerializer.Serialize(doc, Ctx.DashboardExportDocument))!;
        Assert.True((bool)node["is_estimate"]!);
        Assert.Contains("Estimate", (string)node["disclaimer"]!);
        Assert.NotNull(node["snapshot"]);
    }

    [Fact]
    public void Absent_temperature_and_speeds_are_omitted_not_zero()
    {
        var json = JsonSerializer.Serialize(new DashboardSnapshot { Models = [new DashboardModelRow { ModelId = "m" }] }, Ctx.DashboardSnapshot);
        Assert.DoesNotContain("gpu_temp_c", json);
        Assert.DoesNotContain("gpu_temp_peak_c", json);
        Assert.DoesNotContain("gen_tokens_per_second", json);
        Assert.DoesNotContain("estimated_vs_cloud", json);
        Assert.Contains("\"is_estimate\":true", json);
    }

    [Fact]
    public void Ranges_and_formats()
    {
        Assert.All(new[] { "24h", "7d", "30d", "all" }, r => Assert.True(DashboardRanges.IsKnown(r)));
        Assert.False(DashboardRanges.IsKnown("1y"));
        Assert.Equal("csv", DashboardExportFormats.Csv);
        Assert.Equal("json", DashboardExportFormats.Json);
    }
}
