using Portal.AiHost.Core.Backends;
using Xunit;

namespace Portal.AiHost.Tests.Backends;

public sealed class RouterProtocolContractsTests
{
    [Fact]
    public void RequestTooLarge413_ParsesAndNeverRetriesOrFailsOver()
    {
        const string json = """{"error":{"type":"request_too_large","limit_tokens":8192,"estimated_tokens":12400,"model":"qwen-32b","message":"too long"}}""";
        var parsed = RouterRequestTooLarge413.TryParse(json);
        Assert.NotNull(parsed);
        Assert.Equal("qwen-32b", parsed!.Model);
        Assert.Equal(12400, parsed.EstimatedTokens);
        Assert.Equal(8192, parsed.LimitTokens);
        Assert.Equal("Request too long for qwen-32b: about 12400 tokens, limit 8192.", parsed.HonestStatusLine);

        var breaker = new LanFailoverCircuitBreaker();
        for (var i = 0; i < 5; i++)
        {
            var decision = breaker.EvaluateMainProbe(MainProbeOutcomeKind.RequestTooLarge413);
            Assert.Equal(LanFailoverState.Main, decision.NextState);
            Assert.False(decision.RetryMainOnce);
            Assert.Null(decision.WaitBeforeRetry);
        }
    }

    [Fact]
    public void Estimator_UsesCeilCharsOver3PlusMaxTokens()
    {
        Assert.Equal(1024 + 4, RouterRequestEstimator.EstimateTokens(10));
        Assert.True(RouterRequestEstimator.ExceedsLimit(30_000, 1024, 8192, out var est));
        Assert.Equal(11_024, est);
    }

    [Fact]
    public void ResponseHeaders_ParseRouteModelReasonAndRulesVersion()
    {
        var headers = new Dictionary<string, string>
        {
            ["X-Portal-Route"] = "qwen-32b",
            ["X-Portal-Route-Reason"] = "classifier-complex",
            ["X-Portal-Rules-Version"] = "v4",
        };

        var meta = RouterResponseMetadata.FromHeaders(headers);
        Assert.Equal("qwen-32b", meta.RoutedModel);
        Assert.Equal("classifier-complex", meta.RouteReason);
        Assert.Equal("v4", meta.RulesVersion);
        Assert.Equal("Routed to qwen-32b (classifier-complex)", meta.FormatStatusDetail());
    }

    [Fact]
    public void RouterModelsAnd409Conflict_ParseFullBreakdown()
    {
        const string modelsJson = """{"models":[{"id":"qwen-32b","size_gb":19.5,"kv_gb":4.0,"footprint_gb":23.5,"max_request_tokens":16384}]}""";
        var models = RouterModelSpec.TryParseList(modelsJson);
        Assert.Single(models);
        Assert.Equal(23.5, models[0].FootprintGb, 1);
        Assert.Equal(16384, models[0].MaxRequestTokens);

        const string conflictJson = """{"error":{"mem_gb":14.2,"need_gb":23.5,"qwen_gb":19.5,"model_gb":23.5,"file_gb":19.5,"runtime_gb":4.0}}""";
        var conflict = RouterMemoryConflict409.TryParse(conflictJson);
        Assert.NotNull(conflict);
        Assert.Equal(14.2, conflict!.MemGb, 1);
        Assert.Equal(23.5, conflict.NeedGb, 1);
        Assert.Contains("14.2 GB available", conflict.HonestStatusLine);
        Assert.Contains("need 23.5 GB", conflict.HonestStatusLine);
    }

    [Fact]
    public void SseLineParser_AcceptsStandardFields_AndIgnoresStrayLines()
    {
        Assert.True(SseLineParser.TryParseLine("data: {\"ok\":true}", out var f1, out var v1));
        Assert.Equal("data", f1);
        Assert.Equal("{\"ok\":true}", v1);

        Assert.True(SseLineParser.TryParseLine("event: message", out var f2, out var v2));
        Assert.Equal("event", f2);
        Assert.Equal("message", v2);

        Assert.False(SseLineParser.TryParseLine(": keepalive comment", out _, out _));
        Assert.False(SseLineParser.TryParseLine("115\r\n", out _, out _));
        Assert.False(SseLineParser.TryParseLine("stray-header: nope", out _, out _));
        Assert.False(SseLineParser.TryParseLine("", out _, out _));
    }
}
