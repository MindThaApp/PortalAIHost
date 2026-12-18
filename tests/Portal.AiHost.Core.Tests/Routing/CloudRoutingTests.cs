using System.Text;
using Portal.AiHost.Core.Dashboard;
using Portal.AiHost.Core.Routing;
using Portal.AiHost.Core.Tests.Support;

namespace Portal.AiHost.Core.Tests.Routing;

public sealed class CloudRoutingTests : IDisposable
{
    private readonly TempDir _dir = new();
    private DateTimeOffset _now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    public void Dispose() => _dir.Dispose();

    // Illustrative fixture rates only: 1M prompt tokens cost 1.00, 1M output tokens cost 2.00.
    private static readonly CloudPriceLoad Priced = CloudPriceEstimates.Parse(Encoding.UTF8.GetBytes(
        """{ "schema_version": 1, "currency_symbol": "£", "defaults": { "input_per_1m_tokens": 1.0, "output_per_1m_tokens": 2.0 } }"""));

    private sealed class Keys(params string[] have) : ICloudKeyAvailability
    {
        public bool HasKey(string id) => have.Contains(id);
    }

    private CloudSpendStore Store() => new(_dir.Path, () => _now);

    private static CloudCandidate Cand(string id, long tokens = 1_000_000) =>
        new(id, new CloudUsage("m", tokens, 0, 0, 0, 0));

    private static RouteRequest Req(bool local, bool failed = false, params CloudCandidate[] c) => new(local, failed, c);

    private CloudRoutePlanner Planner(CloudSpendStore s, ICloudKeyAvailability k, CloudPriceLoad? p = null) =>
        new(s, k, () => p ?? Priced);

    [Fact]
    public void Defaults_are_local_first_and_ten_pound_cap()
    {
        var s = Store();
        Assert.Equal(RoutingPolicy.LocalFirst, s.Policy);
        Assert.Equal(10m, s.MonthlyCap);
        Assert.Equal(SpendLevel.Ok, s.Level);
    }

    [Theory]
    [InlineData(0, SpendLevel.Ok)]
    [InlineData(7.99, SpendLevel.Ok)]
    [InlineData(8, SpendLevel.Warning)]
    [InlineData(9.99, SpendLevel.Warning)]
    [InlineData(10, SpendLevel.Paused)]
    [InlineData(12, SpendLevel.Paused)]
    public void Spend_level_thresholds(double spent, SpendLevel expected) =>
        Assert.Equal(expected, SpendCapMath.Level((decimal)spent, 10m));

    [Fact]
    public void Spend_is_tracked_per_provider_and_persists_atomically()
    {
        var s = Store();
        s.Record("openai", 1.5m);
        s.Record("openai", 0.5m);
        s.Record("gemini", 3m);
        s.SetPolicy(RoutingPolicy.CloudFirst);
        Assert.True(s.SetMonthlyCap(20m));
        var again = Store();
        Assert.Equal(2m, again.SpentThisMonth("openai"));
        Assert.Equal(5m, again.SpentThisMonth());
        Assert.Equal(RoutingPolicy.CloudFirst, again.Policy);
        Assert.Equal(20m, again.MonthlyCap);
        Assert.Empty(Directory.GetFiles(_dir.Path, "*.pah-tmp"));
    }

    [Fact]
    public void File_holds_no_key_material_only_ids_and_amounts()
    {
        var s = Store();
        s.Record("anthropic", 1m);
        var text = File.ReadAllText(Path.Combine(_dir.Path, CloudSpendStore.FileName));
        Assert.DoesNotContain("key", text.Replace("monthly_cap", "").Replace("schema_version", ""), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void New_month_starts_from_zero()
    {
        var s = Store();
        s.Record("openai", 9m);
        Assert.Equal(SpendLevel.Warning, s.Level);
        _now = _now.AddMonths(1);
        Assert.Equal(0m, s.SpentThisMonth());
        Assert.Equal(SpendLevel.Ok, s.Level);
    }

    [Fact]
    public void Damaged_file_falls_back_to_defaults_and_is_not_deleted()
    {
        var path = Path.Combine(_dir.Path, CloudSpendStore.FileName);
        File.WriteAllText(path, "{ not json");
        var s = Store();
        Assert.Equal(10m, s.MonthlyCap);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void Cap_must_be_positive()
    {
        var s = Store();
        Assert.False(s.SetMonthlyCap(0m));
        Assert.False(s.SetMonthlyCap(-1m));
        Assert.Equal(10m, s.MonthlyCap);
    }

    [Fact]
    public void LocalFirst_uses_local_when_available()
    {
        var d = Planner(Store(), new Keys("openai")).Decide(Req(true, false, Cand("openai")));
        Assert.Equal(RouteTarget.Local, d.Target);
        Assert.Equal(RouteReason.LocalFirstLocalOk, d.Reason);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void LocalFirst_goes_to_cloud_when_local_missing_or_failed(bool localAvail, bool failed)
    {
        var d = Planner(Store(), new Keys("openai")).Decide(Req(localAvail, failed, Cand("openai")));
        Assert.Equal(RouteTarget.Cloud, d.Target);
        Assert.Equal(RouteReason.CloudFallbackFromLocal, d.Reason);
        Assert.Equal("openai", d.ProviderId);
        Assert.Equal(1.00m, d.Estimate);
    }

    [Fact]
    public void CloudFirst_uses_cheapest_provider_with_a_key()
    {
        var s = Store();
        s.SetPolicy(RoutingPolicy.CloudFirst);
        var d = Planner(s, new Keys("openai", "gemini")).Decide(
            Req(true, false, Cand("openai", 3_000_000), Cand("gemini", 1_000_000), Cand("anthropic", 100)));
        Assert.Equal(RouteTarget.Cloud, d.Target);
        Assert.Equal("gemini", d.ProviderId);
    }

    [Fact]
    public void LocalOnly_never_goes_to_cloud()
    {
        var s = Store();
        s.SetPolicy(RoutingPolicy.LocalOnly);
        var p = Planner(s, new Keys("openai"));
        Assert.Equal(RouteReason.LocalOnlyLocalOk, p.Decide(Req(true, false, Cand("openai"))).Reason);
        var none = p.Decide(Req(false, false, Cand("openai")));
        Assert.Equal(RouteTarget.None, none.Target);
        Assert.Equal(RouteReason.LocalOnlyNoLocal, none.Reason);
        Assert.Equal(RouteAction.StartLocalModel, none.PrimaryAction);
    }

    [Fact]
    public void No_key_blocks_cloud_with_add_key_action()
    {
        var d = Planner(Store(), new Keys()).Decide(Req(false, false, Cand("openai")));
        Assert.Equal(RouteReason.CloudBlockedNoKey, d.Reason);
        Assert.Equal(RouteAction.AddCloudKey, d.PrimaryAction);
    }

    [Fact]
    public void Missing_or_invalid_prices_block_cloud_with_set_prices_action()
    {
        var unconfigured = new CloudPriceLoad(false, true, null, false, null);
        var d = Planner(Store(), new Keys("openai"), unconfigured).Decide(Req(false, false, Cand("openai")));
        Assert.Equal(RouteReason.CloudBlockedPricesMissing, d.Reason);
        Assert.Equal(RouteAction.SetPrices, d.PrimaryAction);
        var bad = new CloudPriceLoad(true, false, "defaults: bad", false, null);
        Assert.Equal(RouteReason.CloudBlockedPricesMissing, Planner(Store(), new Keys("openai"), bad).Decide(Req(false, false, Cand("openai"))).Reason);
    }

    [Fact]
    public void Warning_still_allows_cloud_and_flags_it()
    {
        var s = Store();
        s.Record("openai", 8m);
        var d = Planner(s, new Keys("openai")).Decide(Req(false, false, Cand("openai")));
        Assert.Equal(RouteTarget.Cloud, d.Target);
        Assert.True(d.Warn);
    }

    [Fact]
    public void At_cap_cloud_pauses_until_cap_is_raised()
    {
        var s = Store();
        s.Record("openai", 10m);
        var p = Planner(s, new Keys("openai"));
        var d = p.Decide(Req(false, false, Cand("openai")));
        Assert.Equal(RouteTarget.None, d.Target);
        Assert.Equal(RouteReason.CloudBlockedCapPaused, d.Reason);
        Assert.Equal(RouteAction.RaiseCap, d.PrimaryAction);
        Assert.True(s.SetMonthlyCap(20m));
        Assert.Equal(RouteTarget.Cloud, p.Decide(Req(false, false, Cand("openai"))).Target);
    }

    [Fact]
    public void Call_that_would_cross_the_cap_is_held_with_its_own_reason()
    {
        var s = Store();
        s.Record("openai", 9.5m);
        var d = Planner(s, new Keys("openai")).Decide(Req(false, false, Cand("openai")));
        Assert.Equal(RouteReason.CloudBlockedWouldExceedCap, d.Reason);
    }

    [Fact]
    public void CloudFirst_with_cloud_blocked_falls_back_to_local_and_keeps_the_reason()
    {
        var s = Store();
        s.SetPolicy(RoutingPolicy.CloudFirst);
        s.Record("openai", 10m);
        var d = Planner(s, new Keys("openai")).Decide(Req(true, false, Cand("openai")));
        Assert.Equal(RouteTarget.Local, d.Target);
        Assert.Equal(RouteReason.CloudBlockedCapPaused, d.Reason);
    }

    [Fact]
    public void Every_reason_has_a_distinct_status_line()
    {
        var lines = new HashSet<string>();
        var s = Store();
        var k = new Keys("openai");
        lines.Add(Planner(s, k).Decide(Req(true, false, Cand("openai"))).StatusLine);
        lines.Add(Planner(s, k).Decide(Req(false, false, Cand("openai"))).StatusLine);
        lines.Add(Planner(s, new Keys()).Decide(Req(false, false, Cand("openai"))).StatusLine);
        lines.Add(Planner(s, k, new CloudPriceLoad(false, true, null, false, null)).Decide(Req(false, false, Cand("openai"))).StatusLine);
        s.Record("openai", 9.5m);
        lines.Add(Planner(s, k).Decide(Req(false, false, Cand("openai"))).StatusLine);
        s.Record("openai", 1m);
        lines.Add(Planner(s, k).Decide(Req(false, false, Cand("openai"))).StatusLine);
        s.SetPolicy(RoutingPolicy.LocalOnly);
        lines.Add(Planner(s, k).Decide(Req(false, false, Cand("openai"))).StatusLine);
        Assert.Equal(7, lines.Count);
    }

    [Fact]
    public void Panel_state_for_each_state()
    {
        var s = Store();
        var none = new Keys();
        var k = new Keys("openai");

        var st = CloudAccountsStateBuilder.Build(s, none, true);
        Assert.Equal(CloudAccountsStateKind.NoKeys, st.Kind);
        Assert.Equal(RouteAction.AddCloudKey, st.PrimaryAction);
        Assert.False(st.CapEditorEnabled);

        st = CloudAccountsStateBuilder.Build(s, k, false);
        Assert.Equal(CloudAccountsStateKind.PricesMissing, st.Kind);
        Assert.Equal(RouteAction.SetPrices, st.PrimaryAction);

        st = CloudAccountsStateBuilder.Build(s, k, true);
        Assert.Equal(CloudAccountsStateKind.Ready, st.Kind);
        Assert.Equal(RouteAction.None, st.PrimaryAction);
        Assert.True(st.CapEditorEnabled);

        s.Record("openai", 8m);
        st = CloudAccountsStateBuilder.Build(s, k, true);
        Assert.Equal(CloudAccountsStateKind.Warning, st.Kind);
        Assert.Equal(8m, st.Providers.Single(p => p.ProviderId == "openai").SpentThisMonth);

        s.Record("openai", 2m);
        st = CloudAccountsStateBuilder.Build(s, k, true);
        Assert.Equal(CloudAccountsStateKind.Paused, st.Kind);
        Assert.Equal(RouteAction.RaiseCap, st.PrimaryAction);

        s.SetPolicy(RoutingPolicy.LocalOnly);
        st = CloudAccountsStateBuilder.Build(s, k, true);
        Assert.Equal(CloudAccountsStateKind.LocalOnly, st.Kind);
        Assert.Equal(RouteAction.ChangePolicy, st.PrimaryAction);
        Assert.False(st.CapEditorEnabled);
    }

    [Fact]
    public void Panel_lines_are_distinct_and_actions_have_tooltips()
    {
        var s = Store();
        var lines = new HashSet<string>();
        void Add(CloudAccountsState st)
        {
            lines.Add(st.StatusLine);
            if (st.PrimaryAction != RouteAction.None) Assert.False(string.IsNullOrWhiteSpace(st.PrimaryActionTooltip));
        }
        Add(CloudAccountsStateBuilder.Build(s, new Keys(), true));
        Add(CloudAccountsStateBuilder.Build(s, new Keys("openai"), false));
        Add(CloudAccountsStateBuilder.Build(s, new Keys("openai"), true));
        s.Record("openai", 8m);
        Add(CloudAccountsStateBuilder.Build(s, new Keys("openai"), true));
        s.Record("openai", 2m);
        Add(CloudAccountsStateBuilder.Build(s, new Keys("openai"), true));
        s.SetPolicy(RoutingPolicy.LocalOnly);
        Add(CloudAccountsStateBuilder.Build(s, new Keys("openai"), true));
        Assert.Equal(6, lines.Count);
    }
}
