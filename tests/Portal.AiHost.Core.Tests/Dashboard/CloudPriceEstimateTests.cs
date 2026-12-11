using System.Text;
using Portal.AiHost.Core.Dashboard;
using Portal.AiHost.Core.Tests.Support;

namespace Portal.AiHost.Core.Tests.Dashboard;

public sealed class CloudPriceEstimateTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    private static CloudPriceLoad Parse(string json) => CloudPriceEstimates.Parse(Encoding.UTF8.GetBytes(json));

    // Illustrative test fixtures only: the host ships no prices.
    private const string Priced = """
        { "schema_version": 1, "currency_symbol": "EUR", "currency_code": "EUR",
          "defaults": { "input_per_1m_tokens": 2.0, "output_per_1m_tokens": 10.0, "per_image": 0.04,
                        "per_second_video": 0.05, "per_minute_audio": 0.006 },
          "model_overrides": { "big-model": { "input_per_1m_tokens": 4.0, "output_per_1m_tokens": 20.0 } },
          "electricity": { "enabled": false, "rate_per_kwh": 0.5, "estimated_watts_active": 200 } }
        """;

    [Fact]
    public void A_missing_file_is_not_configured_and_computes_no_fake_zero()
    {
        var load = CloudPriceEstimates.Load(_dir.Path);
        Assert.False(load.Exists);
        Assert.False(load.Configured);
        var estimate = CloudPriceEstimates.Estimate(load, [new CloudUsage("m", 1_000_000, 1_000_000, 5, 5, 5)], 3600);
        Assert.False(estimate.Configured);
        Assert.Null(estimate.GrossEstimate);
        Assert.Null(estimate.NetEstimate);
        Assert.True(estimate.IsEstimate);
    }

    [Fact]
    public void The_template_is_all_zero_valid_and_not_configured()
    {
        Assert.True(CloudPriceEstimates.CreateTemplateIfAbsent(_dir.Path));
        var load = CloudPriceEstimates.Load(_dir.Path);
        Assert.True(load.Exists);
        Assert.True(load.Valid);
        Assert.False(load.Configured);
        Assert.Null(CloudPriceEstimates.Estimate(load, [new CloudUsage("m", 5, 5, 5, 5, 5)], 10).GrossEstimate);
        Assert.False(CloudPriceEstimates.Status(_dir.Path).Configured);
    }

    [Fact]
    public void The_template_never_overwrites_an_existing_file()
    {
        var path = CloudPriceEstimates.PathIn(_dir.Path);
        File.WriteAllText(path, "my own prices, even invalid ones");
        Assert.False(CloudPriceEstimates.CreateTemplateIfAbsent(_dir.Path));
        Assert.Equal("my own prices, even invalid ones", File.ReadAllText(path));
        Assert.False(CloudPriceEstimates.Status(_dir.Path, created: false).Created);

        Assert.True(CloudPriceEstimates.CreateTemplateIfAbsent(Path.Combine(_dir.Path, "second")));
        Assert.False(CloudPriceEstimates.CreateTemplateIfAbsent(Path.Combine(_dir.Path, "second")));
    }

    [Fact]
    public void Gross_estimate_math_table()
    {
        var load = Parse(Priced);
        Assert.True(load.Configured);
        var file = load.File!;
        // text: 500k input at 2/M + 250k output at 10/M = 1.0 + 2.5
        Assert.Equal(3.5m, CloudPriceEstimates.GrossFor(file, new CloudUsage("small", 500_000, 250_000, 0, 0, 0)));
        // override model: 500k at 4/M + 250k at 20/M = 2.0 + 5.0
        Assert.Equal(7.0m, CloudPriceEstimates.GrossFor(file, new CloudUsage("big-model", 500_000, 250_000, 0, 0, 0)));
        // images 10 * 0.04, video 60 s * 0.05, audio 120 s = 2 min * 0.006
        Assert.Equal(0.4m + 3.0m + 0.012m, CloudPriceEstimates.GrossFor(file, new CloudUsage("x", 0, 0, 10, 60, 120)));
        // an override that names only some fields falls back to the defaults for the rest
        Assert.Equal(0.4m, CloudPriceEstimates.GrossFor(file, new CloudUsage("big-model", 0, 0, 10, 0, 0)));
    }

    [Fact]
    public void Estimate_totals_follow_the_electricity_switch()
    {
        var usage = new[] { new CloudUsage("small", 1_000_000, 0, 0, 0, 0) };
        var off = CloudPriceEstimates.Estimate(Parse(Priced), usage, 7200);
        Assert.Equal(2.0m, off.GrossEstimate);
        Assert.Null(off.ElectricityOffsetEstimate);
        Assert.Equal(2.0m, off.NetEstimate);
        Assert.False(off.ElectricityEnabled);
        Assert.Equal("EUR", off.CurrencySymbol);

        // 2 h * 0.2 kW * 0.5 per kWh = 0.2
        var on = CloudPriceEstimates.Estimate(Parse(Priced.Replace("\"enabled\": false", "\"enabled\": true")), usage, 7200);
        Assert.Equal(0.2m, on.ElectricityOffsetEstimate);
        Assert.Equal(1.8m, on.NetEstimate);
        Assert.True(on.IsEstimate);
        Assert.Contains("Estimate", on.Disclaimer);
    }

    [Theory]
    [InlineData("{ nope", "json")]
    [InlineData("""{ "schema_version": 2 }""", "schema_version")]
    [InlineData("""{ "defaults": { "per_image": -1 } }""", "defaults.per_image")]
    [InlineData("""{ "defaults": { "input_per_1m_tokens": 1000001 } }""", "defaults.input_per_1m_tokens")]
    [InlineData("""{ "defaults": { "per_minute_audio": "NaN" } }""", "defaults.per_minute_audio")]
    [InlineData("""{ "defaults": { "per_second_video": 1e999 } }""", "defaults.per_second_video")]
    [InlineData("""{ "model_overrides": { "m1": { "per_image": -0.5 } } }""", "model_overrides.m1.per_image")]
    [InlineData("""{ "electricity": { "rate_per_kwh": -1 } }""", "electricity.rate_per_kwh")]
    [InlineData("""{ "electricity": { "estimated_watts_active": 2000000 } }""", "electricity.estimated_watts_active")]
    [InlineData("""{ "currency_symbol": "" }""", "currency_symbol")]
    [InlineData("""{ "currency_symbol": "TOOLONG" }""", "currency_symbol")]
    public void Bad_files_return_a_named_error_and_never_throw(string json, string field)
    {
        var load = Parse(json);
        Assert.True(load.Exists);
        Assert.False(load.Valid);
        Assert.False(load.Configured);
        Assert.Contains(field, load.ValidationError);
        var estimate = CloudPriceEstimates.Estimate(load, [new CloudUsage("m", 1, 1, 1, 1, 1)], 1);
        Assert.False(estimate.Valid);
        Assert.Null(estimate.GrossEstimate);
    }

    [Fact]
    public void An_unreadable_oversized_file_is_invalid()
    {
        File.WriteAllBytes(CloudPriceEstimates.PathIn(_dir.Path), new byte[CloudPriceEstimates.MaxFileBytes + 1]);
        var load = CloudPriceEstimates.Load(_dir.Path);
        Assert.False(load.Valid);
    }

    [Fact]
    public void No_prices_are_built_in()
    {
        var template = Parse(CloudPriceEstimates.TemplateJson().ReplaceLineEndings("\n"));
        var f = template.File!;
        Assert.All(new decimal?[] { f.Defaults.InputPer1MTokens, f.Defaults.OutputPer1MTokens, f.Defaults.PerImage,
            f.Defaults.PerSecondVideo, f.Defaults.PerMinuteAudio }, v => Assert.Equal(0m, v));
        Assert.Empty(f.ModelOverrides);
        Assert.False(f.Electricity.Enabled);
        Assert.Equal(0m, f.Electricity.RatePerKwh);
    }
}
