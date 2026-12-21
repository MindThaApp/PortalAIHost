using Portal.AiHost.Core.Cloud;
using Xunit;

namespace Portal.AiHost.Core.Tests.Cloud;

public sealed class CloudBackendStateModelTests
{
    private static CloudBackendFacts Facts(Func<CloudBackendFacts, CloudBackendFacts>? tweak = null)
    {
        var f = new CloudBackendFacts(PersonalBuild: true, Enabled: true, UsesFake: false, HasKey: true, HasEndpoint: true,
            SpentTodayUsd: 1, MaxDayUsd: 10, RecentFailures: 0, LastFailure: null);
        return tweak?.Invoke(f) ?? f;
    }

    [Fact]
    public void The_store_build_has_no_cloud_and_every_control_says_why()
    {
        var v = CloudBackendStateModel.From(Facts(f => f with { PersonalBuild = false, Enabled = true, HasKey = true }));
        Assert.Equal(CloudBackendState.DisabledInStoreBuild, v.State);
        Assert.False(v.Available);
        Assert.Equal("disabled", v.UnavailableReason);
        Assert.Equal(CloudPrimaryAction.None, v.PrimaryAction);
        foreach (var c in new[] { v.EnableSwitch, v.KeyBox, v.EndpointBox, v.CapBoxes, v.TestButton })
        {
            Assert.False(c.Enabled);
            Assert.False(string.IsNullOrWhiteSpace(c.DisabledReason));
        }
    }

    [Fact]
    public void Off_offers_turn_on_and_lets_the_user_prepare_a_key()
    {
        var v = CloudBackendStateModel.From(Facts(f => f with { Enabled = false }));
        Assert.Equal(CloudBackendState.Off, v.State);
        Assert.Equal(CloudPrimaryAction.TurnOn, v.PrimaryAction);
        Assert.True(v.EnableSwitch.Enabled);
        Assert.True(v.KeyBox.Enabled);
        Assert.False(v.TestButton.Enabled);
        Assert.Equal("Turn cloud rendering on first.", v.TestButton.DisabledReason);
        Assert.False(v.Available);
    }

    [Fact]
    public void No_key_names_the_missing_key_and_asks_for_it()
    {
        var v = CloudBackendStateModel.From(Facts(f => f with { HasKey = false }));
        Assert.Equal(CloudBackendState.NoKey, v.State);
        Assert.Contains("No RunPod key", v.StatusLine);
        Assert.Equal(CloudPrimaryAction.EnterKey, v.PrimaryAction);
        Assert.True(v.KeyBox.Enabled);
        Assert.False(v.TestButton.Enabled);
        Assert.Equal("no_key", v.UnavailableReason);
    }

    [Fact]
    public void No_endpoint_is_its_own_state_with_its_own_text()
    {
        var v = CloudBackendStateModel.From(Facts(f => f with { HasEndpoint = false }));
        Assert.Equal(CloudBackendState.NoEndpoint, v.State);
        Assert.Contains("endpoint", v.StatusLine);
        Assert.DoesNotContain("key", v.StatusLine);
        Assert.Equal(CloudPrimaryAction.EnterEndpoint, v.PrimaryAction);
        Assert.Equal("no_endpoint", v.UnavailableReason);
    }

    [Fact]
    public void A_used_up_day_cap_says_how_much_and_offers_a_higher_cap()
    {
        var v = CloudBackendStateModel.From(Facts(f => f with { SpentTodayUsd = 10.5, MaxDayUsd = 10 }));
        Assert.Equal(CloudBackendState.CapReached, v.State);
        Assert.Contains("$10.00", v.StatusLine);
        Assert.Contains("$10.50", v.StatusLine);
        Assert.Equal(CloudPrimaryAction.RaiseCap, v.PrimaryAction);
        Assert.True(v.CapBoxes.Enabled);
        Assert.False(v.Available);
        Assert.Equal("cap", v.UnavailableReason);
    }

    [Fact]
    public void A_failing_provider_shows_the_last_problem_and_offers_a_test()
    {
        var v = CloudBackendStateModel.From(Facts(f => f with { RecentFailures = 3, LastFailure = "The provider answered HTTP 502." }));
        Assert.Equal(CloudBackendState.ProviderFailing, v.State);
        Assert.Contains("HTTP 502", v.StatusLine);
        Assert.Equal(CloudPrimaryAction.TestConnection, v.PrimaryAction);
        Assert.True(v.TestButton.Enabled);
        Assert.Equal("provider_failing", v.UnavailableReason);
    }

    [Fact]
    public void Two_failures_do_not_yet_count_as_a_failing_provider() =>
        Assert.Equal(CloudBackendState.Ready, CloudBackendStateModel.From(Facts(f => f with { RecentFailures = 2 })).State);

    [Fact]
    public void Ready_is_available_and_every_control_works()
    {
        var v = CloudBackendStateModel.From(Facts());
        Assert.Equal(CloudBackendState.Ready, v.State);
        Assert.True(v.Available);
        Assert.Null(v.UnavailableReason);
        Assert.Contains("$9.00 left", v.StatusLine);
        foreach (var c in new[] { v.EnableSwitch, v.KeyBox, v.EndpointBox, v.CapBoxes, v.TestButton })
        {
            Assert.True(c.Enabled);
            Assert.Null(c.DisabledReason);
        }
    }

    [Fact]
    public void The_test_provider_needs_no_key_and_no_endpoint_and_says_so()
    {
        var v = CloudBackendStateModel.From(Facts(f => f with { UsesFake = true, Enabled = false, HasKey = false, HasEndpoint = false }));
        Assert.Equal(CloudBackendState.Ready, v.State);
        Assert.True(v.Available);
        Assert.Contains("test provider", v.StatusLine);
        Assert.False(v.KeyBox.Enabled);
        Assert.Equal("The test provider needs no key.", v.KeyBox.DisabledReason);
        Assert.False(v.EndpointBox.Enabled);
    }

    [Fact]
    public void Every_state_has_its_own_status_line()
    {
        var lines = new[]
        {
            Facts(f => f with { PersonalBuild = false }), Facts(f => f with { Enabled = false }), Facts(f => f with { HasKey = false }),
            Facts(f => f with { HasEndpoint = false }), Facts(f => f with { SpentTodayUsd = 99 }), Facts(f => f with { RecentFailures = 5 }), Facts(),
        }.Select(f => CloudBackendStateModel.From(f).StatusLine).ToList();
        Assert.Equal(lines.Count, lines.Distinct().Count());
    }

    [Fact]
    public void Precedence_puts_the_store_build_first_then_off_then_key_then_endpoint_then_cap_then_failures()
    {
        var all = Facts(f => f with { PersonalBuild = false, Enabled = false, HasKey = false, HasEndpoint = false, SpentTodayUsd = 99, RecentFailures = 9 });
        Assert.Equal(CloudBackendState.DisabledInStoreBuild, CloudBackendStateModel.From(all).State);
        all = all with { PersonalBuild = true };
        Assert.Equal(CloudBackendState.Off, CloudBackendStateModel.From(all).State);
        all = all with { Enabled = true };
        Assert.Equal(CloudBackendState.NoKey, CloudBackendStateModel.From(all).State);
        all = all with { HasKey = true };
        Assert.Equal(CloudBackendState.NoEndpoint, CloudBackendStateModel.From(all).State);
        all = all with { HasEndpoint = true };
        Assert.Equal(CloudBackendState.CapReached, CloudBackendStateModel.From(all).State);
        all = all with { SpentTodayUsd = 0 };
        Assert.Equal(CloudBackendState.ProviderFailing, CloudBackendStateModel.From(all).State);
    }

    [Fact]
    public void A_used_up_month_cap_names_the_total_and_offers_the_monthly_cap()
    {
        var v = CloudBackendStateModel.From(Facts(f => f with { SpentMonthUsd = 10, MaxMonthUsd = 10 }));
        Assert.Equal(CloudBackendState.CapReached, v.State);
        Assert.Contains("across chat, images and video", v.StatusLine);
        Assert.Equal(CloudPrimaryAction.RaiseMonthlyCap, v.PrimaryAction);
        Assert.True(v.CapBoxes.Enabled);
    }

    [Fact]
    public void A_used_up_day_cap_says_it_counts_cloud_video_only()
    {
        var v = CloudBackendStateModel.From(Facts(f => f with { SpentTodayUsd = 10.5, MaxDayUsd = 10 }));
        Assert.Contains("cloud video", v.StatusLine);
    }

    [Fact]
    public void The_cancel_failed_line_lists_the_jobs_to_check()
    {
        var v = CloudBackendStateModel.From(Facts(f => f with { UnresolvedCancels = 2, UnresolvedIds = new[] { "job-a", "job-b" } }));
        Assert.Contains("job-a, job-b", v.StatusLine);
    }
}
