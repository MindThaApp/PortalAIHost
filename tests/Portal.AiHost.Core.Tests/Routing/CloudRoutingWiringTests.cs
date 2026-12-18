using System.Text;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Api;
using Portal.AiHost.Core.Dashboard;
using Portal.AiHost.Core.Routing;
using Portal.AiHost.Core.Runtime;
using Portal.AiHost.Core.Tests.Support;

namespace Portal.AiHost.Core.Tests.Routing;

public sealed class CloudRoutingWiringTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    // Illustrative fixture rates only.
    private static readonly CloudPriceLoad Priced = CloudPriceEstimates.Parse(Encoding.UTF8.GetBytes(
        """{ "schema_version": 1, "currency_symbol": "£", "defaults": { "input_per_1m_tokens": 1.0, "output_per_1m_tokens": 2.0 } }"""));
    private static readonly CloudPriceLoad Unpriced = new(false, true, null, false, null);

    private sealed class Keys(params string[] have) : ICloudKeyAvailability
    {
        public bool HasKey(string id) => have.Contains(id);
    }

    private sealed class Recorder : IInferenceBackend
    {
        public int Calls;
        public Task HandleAsync(InferenceRoute route, ApiContext context) { Calls++; return Task.CompletedTask; }
    }

    private sealed class NullSink : IResponseSink
    {
        public CancellationToken ClientAborted => CancellationToken.None;
        public ValueTask StartAsync(int s, string c, IReadOnlyDictionary<string, string>? h, CancellationToken ct) => default;
        public ValueTask WriteAsync(ReadOnlyMemory<byte> d, CancellationToken ct) => default;
        public ValueTask WriteSseDataAsync(ReadOnlyMemory<byte> j, CancellationToken ct) => default;
        public ValueTask WriteSseCommentAsync(string c, CancellationToken ct) => default;
        public ValueTask CompleteAsync(CancellationToken ct) => default;
    }

    private static ApiContext Ctx(string json = """{"model":"m","messages":[{"role":"user","content":"hello there"}]}""") =>
        new(new ApiRequest { Method = "POST", Path = "/v1/chat/completions", Body = Encoding.UTF8.GetBytes(json) },
            new TrackingSink(new NullSink()), "req_1", TimeProvider.System);

    private CloudRoutingService Service(ICloudKeyAvailability keys, CloudPriceLoad prices, IInferenceBackend? cloud = null) =>
        new(new CloudSpendStore(_dir.Path), keys, () => prices, cloud);

    private static ChatCompletionRequest Body(string text, int? maxTokens = null, int? maxCompletion = null) => new()
    {
        Model = "gpt-x",
        Messages = [new ChatMessage { Content = new ChatContent(text) }],
        MaxTokens = maxTokens,
        MaxCompletionTokens = maxCompletion,
    };

    // ---- describe callback ----

    [Fact]
    public void Describe_uses_the_host_token_estimate_and_all_providers()
    {
        var body = Body(new string('a', 300));
        var r = CloudRequestDescriber.Describe(body, localAvailable: true);
        Assert.True(r.LocalAvailable);
        Assert.False(r.LocalFailed);
        Assert.Equal(CloudProviderIds.Known, r.Candidates.Select(c => c.ProviderId).ToList());
        var u = r.Candidates[0].Usage;
        Assert.Equal(AiHostRuntime.EstimatePromptTokens(body), u.PromptTokens);
        Assert.Equal("gpt-x", u.ModelId);
        Assert.Equal(CloudRequestDescriber.DefaultCompletionTokens, u.CompletionTokens);
    }

    [Fact]
    public void Describe_completion_follows_the_request_limit()
    {
        Assert.Equal(200, CloudRequestDescriber.Describe(Body("x", maxTokens: 200), false).Candidates[0].Usage.CompletionTokens);
        Assert.Equal(50, CloudRequestDescriber.Describe(Body("x", maxTokens: 200, maxCompletion: 50), false).Candidates[0].Usage.CompletionTokens);
        Assert.False(CloudRequestDescriber.Describe(Body("x"), false).LocalAvailable);
    }

    [Fact]
    public void Describe_callback_reads_the_chat_body()
    {
        var describe = CloudRequestDescriber.Create(() => true);
        var r = describe(InferenceRoute.ChatCompletions, Ctx());
        Assert.True(r.LocalAvailable);
        Assert.Equal("m", r.Candidates[0].Usage.ModelId);
        Assert.True(r.Candidates[0].Usage.PromptTokens > 0);
    }

    // ---- composition ----

    [Fact]
    public void Without_a_cloud_connection_the_backend_is_returned_unchanged()
    {
        var svc = Service(new Keys(CloudProviderIds.OpenAI), Priced);
        var local = new Recorder();
        Assert.False(svc.CloudConnected);
        Assert.Same(local, svc.Wrap(local, () => true));
    }

    [Fact]
    public async Task Default_local_first_runs_locally_and_never_calls_cloud()
    {
        var local = new Recorder();
        var cloud = new Recorder();
        var svc = Service(new Keys(CloudProviderIds.OpenAI), Priced, cloud);
        Assert.Equal(RoutingPolicy.LocalFirst, svc.Store.Policy);
        var wrapped = svc.Wrap(local, () => true);
        await wrapped.HandleAsync(InferenceRoute.ChatCompletions, Ctx());
        Assert.Equal(1, local.Calls);
        Assert.Equal(0, cloud.Calls);
        Assert.Equal(0m, svc.Store.SpentThisMonth());
    }

    [Fact]
    public async Task Wrapped_backend_is_reused_for_the_same_local_backend()
    {
        var svc = Service(new Keys(), Priced, new Recorder());
        var local = new Recorder();
        Assert.Same(svc.Wrap(local, () => true), svc.Wrap(local, () => true));
        Assert.NotSame(svc.Wrap(local, () => true), svc.Wrap(new Recorder(), () => true));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Non_chat_routes_always_answer_locally_even_when_cloud_is_blocked()
    {
        var local = new Recorder();
        var cloud = new Recorder();
        var svc = Service(new Keys(), Priced, cloud);
        svc.SetPolicy(RoutingPolicy.LocalOnly);
        var wrapped = svc.Wrap(local, () => false);
        await wrapped.HandleAsync(InferenceRoute.Health, Ctx());
        await wrapped.HandleAsync(InferenceRoute.Models, Ctx());
        Assert.Equal(2, local.Calls);
        Assert.Equal(0, cloud.Calls);
    }

    [Fact]
    public async Task Cloud_first_with_key_and_prices_calls_cloud_and_records_spend()
    {
        var local = new Recorder();
        var cloud = new Recorder();
        var svc = Service(new Keys(CloudProviderIds.OpenAI), Priced, cloud);
        svc.SetPolicy(RoutingPolicy.CloudFirst);
        await svc.Wrap(local, () => true).HandleAsync(InferenceRoute.ChatCompletions, Ctx());
        Assert.Equal(1, cloud.Calls);
        Assert.Equal(0, local.Calls);
        Assert.True(svc.Store.SpentThisMonth() > 0m);
    }

    [Fact]
    public async Task Blocked_request_ends_with_cloud_routing_blocked_and_a_real_cause()
    {
        var local = new Recorder();
        var svc = Service(new Keys(), Priced, new Recorder());
        svc.SetPolicy(RoutingPolicy.LocalOnly);
        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            svc.Wrap(local, () => false).HandleAsync(InferenceRoute.ChatCompletions, Ctx()));
        Assert.Equal("cloud_routing_blocked", ex.Code);
        Assert.Contains("Local only", ex.Message);
        Assert.Equal(0, local.Calls);
    }

    [Fact]
    public async Task Cloud_fallback_without_prices_is_blocked_with_the_price_cause()
    {
        var svc = Service(new Keys(CloudProviderIds.OpenAI), Unpriced, new Recorder());
        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            svc.Wrap(new Recorder(), () => false).HandleAsync(InferenceRoute.ChatCompletions, Ctx()));
        Assert.Equal("cloud_routing_blocked", ex.Code);
        Assert.Contains("prices", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    // ---- settings ----

    [Fact]
    public void Defaults_are_local_first_ten_cap_and_not_connected()
    {
        var info = Service(new Keys(), Priced).GetInfo();
        Assert.Equal("local_first", info.Policy);
        Assert.Equal(10m, info.MonthlyCap);
        Assert.False(info.CloudConnected);
    }

    [Theory]
    [InlineData("local_first", RoutingPolicy.LocalFirst)]
    [InlineData("cloud_first", RoutingPolicy.CloudFirst)]
    [InlineData("local_only", RoutingPolicy.LocalOnly)]
    public void Policy_names_round_trip(string name, RoutingPolicy policy)
    {
        Assert.True(CloudRoutingService.TryParsePolicy(name, out var parsed));
        Assert.Equal(policy, parsed);
        Assert.Equal(name, CloudRoutingService.PolicyName(policy));
        var svc = Service(new Keys(), Priced);
        svc.SetPolicy(policy);
        Assert.Equal(name, svc.GetInfo().Policy);
        // Saved: a new store on the same folder sees it.
        Assert.Equal(policy, new CloudSpendStore(_dir.Path).Policy);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("always_cloud")]
    public void Unknown_policy_names_are_refused(string? name) =>
        Assert.False(CloudRoutingService.TryParsePolicy(name, out _));

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("2000000")]
    public void Cap_that_is_not_above_zero_is_refused_and_keeps_the_old_cap(string cap)
    {
        var svc = Service(new Keys(), Priced);
        var ex = Assert.Throws<ApiException>(() => svc.SetMonthlyCap(decimal.Parse(cap, System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal("invalid_request", ex.Code);
        Assert.Equal(10m, svc.GetInfo().MonthlyCap);
    }

    [Fact]
    public void Valid_cap_is_saved()
    {
        var svc = Service(new Keys(), Priced);
        svc.SetMonthlyCap(25.5m);
        Assert.Equal(25.5m, svc.GetInfo().MonthlyCap);
        Assert.Equal(25.5m, new CloudSpendStore(_dir.Path).MonthlyCap);
    }

    // ---- panel state, every state ----

    [Fact]
    public void Panel_local_only()
    {
        var svc = Service(new Keys(CloudProviderIds.OpenAI), Priced);
        svc.SetPolicy(RoutingPolicy.LocalOnly);
        var i = svc.GetInfo();
        Assert.Equal("local_only", i.State);
        Assert.Equal("change_policy", i.PrimaryAction);
        Assert.False(i.CapEditorEnabled);
        Assert.True(i.PolicyPickerEnabled);
    }

    [Fact]
    public void Panel_no_keys()
    {
        var i = Service(new Keys(), Priced).GetInfo();
        Assert.Equal("no_keys", i.State);
        Assert.Equal("add_cloud_key", i.PrimaryAction);
        Assert.False(i.CapEditorEnabled);
        Assert.All(i.Providers, p => Assert.False(p.HasKey));
    }

    [Fact]
    public void Panel_prices_missing()
    {
        var i = Service(new Keys(CloudProviderIds.Gemini), Unpriced).GetInfo();
        Assert.Equal("prices_missing", i.State);
        Assert.Equal("set_prices", i.PrimaryAction);
        Assert.True(i.CapEditorEnabled);
        Assert.True(i.Providers.Single(p => p.ProviderId == CloudProviderIds.Gemini).HasKey);
    }

    [Fact]
    public void Panel_ready_warning_and_paused_follow_spend()
    {
        var svc = Service(new Keys(CloudProviderIds.OpenAI), Priced);
        var ready = svc.GetInfo();
        Assert.Equal("ready", ready.State);
        Assert.Equal("none", ready.PrimaryAction);

        svc.Store.Record(CloudProviderIds.OpenAI, 8m);
        var warn = svc.GetInfo();
        Assert.Equal("warning", warn.State);
        Assert.Equal("raise_cap", warn.PrimaryAction);
        Assert.Equal(8m, warn.Providers.Single(p => p.ProviderId == CloudProviderIds.OpenAI).SpentThisMonth);

        svc.Store.Record(CloudProviderIds.OpenAI, 2m);
        var paused = svc.GetInfo();
        Assert.Equal("paused", paused.State);
        Assert.Equal("raise_cap", paused.PrimaryAction);

        svc.SetMonthlyCap(50m);
        Assert.Equal("ready", svc.GetInfo().State);
    }

    [Fact]
    public void Status_lines_differ_for_every_state()
    {
        var lines = new HashSet<string>();
        var a = Service(new Keys(), Priced); lines.Add(a.GetInfo().StatusLine);
        var b = Service(new Keys(CloudProviderIds.Gemini), Unpriced); lines.Add(b.GetInfo().StatusLine);
        var c = Service(new Keys(CloudProviderIds.Gemini), Priced); lines.Add(c.GetInfo().StatusLine);
        c.Store.Record(CloudProviderIds.Gemini, 8m); lines.Add(c.GetInfo().StatusLine);
        c.Store.Record(CloudProviderIds.Gemini, 2m); lines.Add(c.GetInfo().StatusLine);
        c.SetPolicy(RoutingPolicy.LocalOnly); lines.Add(c.GetInfo().StatusLine);
        Assert.Equal(6, lines.Count);
    }

    // ---- error code ----

    [Fact]
    public void Blocked_error_code_is_catalogued_and_matches_the_backend_constant()
    {
        Assert.Equal("cloud_routing_blocked", ErrorCodes.CloudRoutingBlocked);
        Assert.Equal(ErrorCodes.CloudRoutingBlocked, PolicyRoutingBackend.BlockedCode);
        Assert.True(ErrorCatalog.TryGet(ErrorCodes.CloudRoutingBlocked, out var info));
        Assert.Equal(403, info.HttpStatus);
    }
}
