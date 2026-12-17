using Portal.AiHost.Server.Routing;

namespace Portal.AiHost.Server.Tests;

public sealed class RouterManagerCoreTests
{
    [Fact]
    public void RouteClassifier_RoutesExplicitImagesToolsLongPromptAndRegexGuard()
    {
        Assert.Equal("custom", RouteClassifier.Classify(new("custom", false, false, 10, "hi"), "fast", "big", "vis").SelectedModel);
        Assert.Equal("vis", RouteClassifier.Classify(new("auto", false, true, 10, "describe"), "fast", "big", "vis").SelectedModel);
        Assert.Equal("big", RouteClassifier.Classify(new("auto", true, false, 10, "hi"), "fast", "big", "vis").SelectedModel);
        Assert.Equal("big", RouteClassifier.Classify(new("auto", false, false, 9000, "hi"), "fast", "big", "vis").SelectedModel);
        Assert.Equal("big", RouteClassifier.Classify(new("auto", false, false, 50, "Please refactor this class"), "fast", "big", "vis").SelectedModel);
        Assert.Equal("fast", RouteClassifier.Classify(new("auto", false, false, 20, "Hello there"), "fast", "big", "vis").SelectedModel);
    }

    [Fact]
    public void LeaseAndMemoryPolicy_EnforcesHeadroomTargetedEvictionAndExclusiveLease()
    {
        const long GB = 1024L * 1024 * 1024;
        var now = new DateTimeOffset(2026, 12, 17, 12, 30, 0, TimeSpan.Zero);
        var loaded = new[]
        {
            new LoadedModelInfo("default-7b", RouterModelRole.Default, 5 * GB),
            new LoadedModelInfo("extra-14b", RouterModelRole.OnDemand, 10 * GB),
        };

        // Active unexpired lease blocks another on-demand load.
        var activeLease = new ActiveLease("extra-14b", "client-1", now.AddMinutes(-1), now.AddSeconds(-10));
        var blocked = LeaseAndMemoryPolicy.PlanLoad("big-32b", 20 * GB, 12 * GB, 16 * GB, loaded, activeLease, now, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(20));
        Assert.False(blocked.Allowed);

        // Once expired, targeted eviction unloads extra-14b (not default-7b) to meet 16 GB headroom.
        var expiredLease = new ActiveLease("extra-14b", "client-1", now.AddMinutes(-30), now.AddMinutes(-10));
        var ok = LeaseAndMemoryPolicy.PlanLoad("big-14b", 10 * GB, 20 * GB, 16 * GB, loaded, expiredLease, now, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(20));
        Assert.True(ok.Allowed);
        Assert.Equal(["extra-14b"], ok.ModelsToUnloadFirst);
    }

    [Fact]
    public void RulesInjector_CapsLengthAndProducesDeterministicHash()
    {
        var empty = RulesInjector.Prepare("   ");
        Assert.Null(empty.SystemMessage);
        Assert.Equal("none", empty.VersionHash);

        var a = RulesInjector.Prepare("Be concise.", maxChars: 100);
        var b = RulesInjector.Prepare("Be concise.", maxChars: 100);
        Assert.Equal(a.VersionHash, b.VersionHash);
        Assert.False(a.Truncated);

        var longRule = RulesInjector.Prepare(new string('x', 50), maxChars: 20);
        Assert.True(longRule.Truncated);
        Assert.Equal(20, longRule.SystemMessage!.Length);
    }
}
