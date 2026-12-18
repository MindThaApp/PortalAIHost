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
    public async Task RouteClassifier_SmallClassifierFailsSafeToBigModelOnTimeoutOrError()
    {
        var req = new RouteRequestFeatures("auto", false, false, 20, "Hello there");

        var timedOut = await RouteClassifier.ClassifyWithFallbackAsync(
            req, "fast", "big", "vis",
            async (_, ct) => { await Task.Delay(500, ct); return false; },
            classifierTimeout: TimeSpan.FromMilliseconds(20));
        Assert.Equal("big", timedOut.SelectedModel);
        Assert.Equal("classifier-timeout-failsafe", timedOut.Reason);

        var errored = await RouteClassifier.ClassifyWithFallbackAsync(
            req, "fast", "big", "vis",
            (_, _) => throw new InvalidOperationException("boom"));
        Assert.Equal("big", errored.SelectedModel);
        Assert.Equal("classifier-error-failsafe", errored.Reason);
    }

    [Fact]
    public void LeaseAndMemoryPolicy_AlongsideThenSwapThen409WithNumbers()
    {
        const long GB = 1024L * 1024 * 1024;
        var now = new DateTimeOffset(2026, 12, 17, 13, 50, 0, TimeSpan.Zero);
        var loaded = new[]
        {
            new LoadedModelInfo("default-7b", RouterModelRole.Default, new(5 * GB, 2 * GB)),
            new LoadedModelInfo("extra-14b", RouterModelRole.OnDemand, new(10 * GB, 2 * GB)),
        };

        // 1. Alongside after targeted eviction of extra-14b (weights + KV = 12 GB).
        var alongside = LeaseAndMemoryPolicy.PlanLoad("mid-14b", new(8 * GB, 2 * GB), 18 * GB, 16 * GB, loaded, null, now, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(20));
        Assert.Equal(LoadPlanKind.LoadAlongside, alongside.Kind);
        Assert.Equal(["extra-14b"], alongside.ModelsToUnloadFirst);

        // 2. SwapDefault when unloading extra-14b alone isn't enough, but unloading default-7b too meets headroom.
        var swap = LeaseAndMemoryPolicy.PlanLoad("big-24b", new(14 * GB, 4 * GB), 18 * GB, 16 * GB, loaded, null, now, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(20));
        Assert.Equal(LoadPlanKind.SwapDefault, swap.Kind);
        Assert.Equal(["extra-14b", "default-7b"], swap.ModelsToUnloadFirst);

        // 3. RejectConflict409 with exact byte numbers when even swap isn't enough.
        var conflict = LeaseAndMemoryPolicy.PlanLoad("huge-70b", new(40 * GB, 8 * GB), 10 * GB, 16 * GB, loaded, null, now, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(20));
        Assert.Equal(LoadPlanKind.RejectConflict409, conflict.Kind);
        Assert.Contains("409 Conflict", conflict.RejectReason);
        Assert.Equal(64 * GB, conflict.RequiredBytes);
        Assert.Equal(10 * GB, conflict.FreeBytes);
    }

    [Fact]
    public void LeaseAndMemoryPolicy_RuntimeMemoryGuardThresholds()
    {
        const long GB = 1024L * 1024 * 1024;
        Assert.Equal(MemoryGuardLevel.Ok, LeaseAndMemoryPolicy.EvaluateRuntimeMemory(20 * GB));
        Assert.Equal(MemoryGuardLevel.Warn16Gb, LeaseAndMemoryPolicy.EvaluateRuntimeMemory(14 * GB));
        Assert.Equal(MemoryGuardLevel.UnloadNonCore8Gb, LeaseAndMemoryPolicy.EvaluateRuntimeMemory(7 * GB));
    }

    [Fact]
    public void RulesInjector_WarnsAt1200CapsAt2000AndSkipsEmbeddingsAndClassifier()
    {
        Assert.False(RulesInjector.ShouldInject("/v1/embeddings"));
        Assert.False(RulesInjector.ShouldInject("/v1/chat/completions", isClassifierCall: true));
        Assert.True(RulesInjector.ShouldInject("/v1/chat/completions"));

        var warned = RulesInjector.Prepare(new string('a', 1_300));
        Assert.True(warned.WarningExceeded);
        Assert.False(warned.Truncated);

        var capped = RulesInjector.Prepare(new string('b', 2_500));
        Assert.True(capped.WarningExceeded);
        Assert.True(capped.Truncated);
        Assert.Equal(2_000, capped.SystemMessage!.Length);
    }
}
