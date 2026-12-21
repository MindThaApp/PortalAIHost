using System.Text;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Api;
using Portal.AiHost.Core.Dashboard;
using Portal.AiHost.Core.Routing;
using Portal.AiHost.Core.Runtime;
using Portal.AiHost.Core.Tests.Support;

namespace Portal.AiHost.Core.Tests.Routing;

/// <summary>
/// While the cloud spend record cannot be read, routing refuses every cloud send with the real cause, local requests
/// keep working, and "Check again" brings cloud back once the file is readable.
/// </summary>
public sealed class CloudLedgerRoutingTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private string FilePath => Path.Combine(_dir.Path, CloudSpendStore.FileName);

    // Illustrative fixture rates only.
    private static readonly CloudPriceLoad Priced = CloudPriceEstimates.Parse(Encoding.UTF8.GetBytes(
        """{ "schema_version": 1, "currency_symbol": "£", "defaults": { "input_per_1m_tokens": 1.0, "output_per_1m_tokens": 2.0 } }"""));

    private const string Valid = """{"schema_version":1,"policy":"cloud_first","monthly_cap":20,"spend":{}}""";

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

    private static ApiContext Ctx() =>
        new(new ApiRequest { Method = "POST", Path = "/v1/chat/completions", Body = Encoding.UTF8.GetBytes("""{"model":"m","messages":[{"role":"user","content":"hello there"}]}""") },
            new TrackingSink(new NullSink()), "req_1", TimeProvider.System);

    private CloudRoutingService Service(IInferenceBackend cloud) =>
        new(new CloudSpendStore(_dir.Path), new Keys(CloudProviderIds.OpenAI), () => Priced, cloud);

    /// <summary>Puts the spend record in the given unreadable state and returns a lock to dispose, if any.</summary>
    private IDisposable? Break(string reason)
    {
        switch (reason)
        {
            case "newer version":
                File.WriteAllText(FilePath, """{"schema_version":9,"policy":"cloud_first","monthly_cap":20,"spend":{},"added_later":1}""");
                return null;
            case "damaged":
                File.WriteAllText(FilePath, "{ not json");
                return null;
            case "too large":
                File.WriteAllText(FilePath, "{\"pad\":\"" + new string('x', 300 * 1024) + "\"}");
                return null;
            default:
                File.WriteAllText(FilePath, Valid);
                return new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.None);
        }
    }

    public static TheoryData<string> Reasons => new() { "newer version", "damaged", "too large", "locked" };

    [Theory]
    [MemberData(nameof(Reasons))]
    public async Task Every_cloud_send_is_refused_with_the_cause_and_the_file_is_left_as_it_was(string reason)
    {
        using var hold = Break(reason);
        var before = hold is null ? File.ReadAllBytes(FilePath) : null;
        var cloud = new Recorder();
        var svc = Service(cloud);
        Assert.False(svc.Store.LedgerUsable);
        Assert.Equal(reason, svc.Store.UnusableReason);

        // Defaults in memory are local first: no local model means the request would go to cloud.
        var wrapped = svc.Wrap(new Recorder(), () => false);
        var ex = await Assert.ThrowsAsync<ApiException>(() => wrapped.HandleAsync(InferenceRoute.ChatCompletions, Ctx()));

        Assert.Equal(ErrorCodes.CloudRoutingBlocked, ex.Code);
        Assert.Equal(CloudLedgerText.ErrorParam, ex.Param);
        Assert.Equal(CloudLedgerText.StatusLine(reason), ex.Message);
        Assert.Contains(reason switch
        {
            "newer version" => "Update the Host",
            "damaged" => "provider's dashboard",
            "too large" => "too large",
            _ => "close any program",
        }, ex.Message);
        Assert.Contains("Local requests are not affected", ex.Message);
        Assert.StartsWith(CloudLedgerText.CauseLine(reason, CloudSpendStore.FileName), ex.Message);
        Assert.Equal(0, cloud.Calls);
        Assert.Equal(RouteReason.CloudBlockedLedgerUnreadable, svc.LastDecision!.Reason);
        Assert.Equal(RouteAction.CheckLedgerAgain, svc.LastDecision.PrimaryAction);
        if (before is not null) Assert.Equal(before, File.ReadAllBytes(FilePath));
    }

    [Fact]
    public void Each_cause_has_its_own_status_line()
    {
        var lines = new[] { "newer version", "damaged", "too large", "locked" }.Select(r => CloudLedgerText.StatusLine(r)).ToList();
        Assert.Equal(lines.Count, lines.Distinct().Count());
        Assert.All(lines, l => Assert.Contains("cloud requests are refused", l));
        Assert.Contains(CloudSpendStore.FileName, CloudLedgerText.StatusLine("damaged"));
    }

    [Fact]
    public async Task Local_requests_still_run_while_the_record_cannot_be_read()
    {
        Break("damaged");
        var local = new Recorder();
        var cloud = new Recorder();
        var svc = Service(cloud);
        var wrapped = svc.Wrap(local, () => true);

        await wrapped.HandleAsync(InferenceRoute.ChatCompletions, Ctx());
        await wrapped.HandleAsync(InferenceRoute.Health, Ctx());

        Assert.Equal(2, local.Calls);
        Assert.Equal(0, cloud.Calls);
    }

    [Fact]
    public void Policy_and_cap_changes_are_refused_with_the_cause()
    {
        Break("newer version");
        var before = File.ReadAllBytes(FilePath);
        var svc = Service(new Recorder());

        Assert.False(svc.SetPolicy(RoutingPolicy.LocalOnly));
        Assert.Equal(CloudLedgerText.StatusLine("newer version"), svc.LedgerBlockedLine);
        var b = Assert.Throws<ApiException>(() => svc.SetMonthlyCap(50m));

        Assert.Equal(ErrorCodes.CloudRoutingBlocked, b.Code);
        Assert.Equal(CloudLedgerText.ErrorParam, b.Param);
        Assert.Equal(CloudLedgerText.StatusLine("newer version"), b.Message);
        Assert.Equal(before, File.ReadAllBytes(FilePath));
    }

    [Fact]
    public void Panel_state_offers_only_check_again()
    {
        Break("damaged");
        var info = Service(new Recorder()).GetInfo();

        Assert.Equal("ledger_unreadable", info.State);
        Assert.Equal("damaged", info.LedgerProblem);
        Assert.Equal(CloudLedgerText.StatusLine("damaged"), info.StatusLine);
        Assert.Equal("check_ledger_again", info.PrimaryAction);
        Assert.Equal("Check again", info.PrimaryActionLabel);
        Assert.False(string.IsNullOrWhiteSpace(info.PrimaryActionTooltip));
        Assert.False(info.PolicyPickerEnabled);
        Assert.False(info.CapEditorEnabled);
    }

    [Fact]
    public void Panel_state_text_is_not_shared_with_any_other_state()
    {
        using var hold = Break("locked");
        var state = CloudAccountsStateBuilder.Build(new CloudSpendStore(_dir.Path), new Keys(CloudProviderIds.OpenAI), true);
        Assert.Equal(CloudAccountsStateKind.LedgerUnreadable, state.Kind);
        Assert.Equal(RouteAction.CheckLedgerAgain, state.PrimaryAction);
        Assert.DoesNotContain("monthly cap", state.StatusLine);
        Assert.Contains("close any program", state.StatusLine);
        Assert.Equal(CloudLedgerText.StatusLine("locked"), state.StatusLine);
    }

    [Fact]
    public async Task Check_again_after_the_file_is_restored_lets_cloud_run_without_a_restart()
    {
        Break("damaged");
        var cloud = new Recorder();
        var svc = Service(cloud);
        Assert.Equal("ledger_unreadable", svc.GetInfo().State);

        File.WriteAllText(FilePath, Valid);
        var info = svc.CheckLedgerAgain();

        Assert.True(svc.Store.LedgerUsable);
        Assert.Null(info.LedgerProblem);
        Assert.NotEqual("ledger_unreadable", info.State);
        Assert.Equal(20m, info.MonthlyCap);
        await svc.Wrap(new Recorder(), () => false).HandleAsync(InferenceRoute.ChatCompletions, Ctx());
        Assert.Equal(1, cloud.Calls);
        Assert.True(svc.Store.SpentThisMonth() > 0m);
    }

    [Fact]
    public async Task Check_again_after_the_lock_is_released_lets_cloud_run()
    {
        var cloud = new Recorder();
        CloudRoutingService svc;
        using (Break("locked"))
        {
            svc = Service(cloud);
            Assert.Equal("locked", svc.Store.UnusableReason);
        }

        Assert.True(svc.CheckLedgerAgain().LedgerProblem is null);
        await svc.Wrap(new Recorder(), () => false).HandleAsync(InferenceRoute.ChatCompletions, Ctx());
        Assert.Equal(1, cloud.Calls);
    }
}
