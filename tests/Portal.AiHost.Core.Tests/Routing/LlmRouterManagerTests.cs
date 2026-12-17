using Portal.AiHost.Core.Backends;
using Portal.AiHost.Core.Routing;
using Xunit;

namespace Portal.AiHost.Core.Tests.Routing;

public sealed class LlmRouterManagerTests
{
    [Fact]
    public void EvaluateState_AllStatesHaveDistinctHonestStatusLines()
    {
        var disabled = LlmRouterManager.EvaluateState(false, true, MainProbeOutcomeKind.Up, 1, 8, 64, 8);
        var noEp = LlmRouterManager.EvaluateState(true, false, MainProbeOutcomeKind.Up, 1, 8, 64, 8);
        var down = LlmRouterManager.EvaluateState(true, true, MainProbeOutcomeKind.ConnectionRefused, 1, 8, 64, 8);
        var swapping = LlmRouterManager.EvaluateState(true, true, MainProbeOutcomeKind.Swapping, 1, 8, 64, 8);
        var noModels = LlmRouterManager.EvaluateState(true, true, MainProbeOutcomeKind.Up, 0, 0, 64, 8);
        var pressure = LlmRouterManager.EvaluateState(true, true, MainProbeOutcomeKind.Up, 2, 60, 64, 8);
        var ready = LlmRouterManager.EvaluateState(true, true, MainProbeOutcomeKind.Up, 2, 24, 64, 8);

        Assert.Equal(RouterManagerState.Disabled, disabled.State);
        Assert.Equal(RouterManagerState.NoEndpoint, noEp.State);
        Assert.Equal(RouterManagerState.Unreachable, down.State);
        Assert.Equal(RouterManagerState.SwappingModel, swapping.State);
        Assert.Equal(RouterManagerState.NoModelsLoaded, noModels.State);
        Assert.Equal(RouterManagerState.MemoryPressure, pressure.State);
        Assert.Equal(RouterManagerState.Ready, ready.State);
        Assert.True(ready.CanSendRequests);

        var statuses = new[]
        {
            disabled.StatusText, noEp.StatusText, down.StatusText,
            swapping.StatusText, noModels.StatusText, pressure.StatusText, ready.StatusText,
        };
        Assert.Equal(7, statuses.Distinct().Count());
    }

    [Fact]
    public void SelectRoute_AppliesRuleInjectionAndCapabilityFiltering()
    {
        var models = new[]
        {
            new RouterModelEntry("fast-7b", "Fast 7B", 32768, 6, SupportsVision: false, SupportsTools: true, IsLoaded: true, Priority: 10),
            new RouterModelEntry("vision-32b", "Vision 32B", 65536, 20, SupportsVision: true, SupportsTools: true, IsLoaded: false, Priority: 20),
        };
        var rules = new[]
        {
            new RoutingRule("r-code", "Coding", "fast-7b", SystemPromptPrefix: "Be concise.", Temperature: 0.2, MaxTokens: 2048),
        };

        var codeRoute = LlmRouterManager.SelectRoute(new RouterRequestContext("Coding", 4000, RequiresTools: true), models, rules);
        Assert.True(codeRoute.Succeeded);
        Assert.Equal("fast-7b", codeRoute.ModelId);
        Assert.Equal("Be concise.", codeRoute.InjectedSystemPrefix);
        Assert.Equal(0.2, codeRoute.Temperature);

        var visionRoute = LlmRouterManager.SelectRoute(new RouterRequestContext("General", 4000, RequiresVision: true), models, rules);
        Assert.True(visionRoute.Succeeded);
        Assert.Equal("vision-32b", visionRoute.ModelId);
    }

    [Fact]
    public void PlanLease_EvictsIdleLruModelsAndProtectsPinnedOrActive()
    {
        var now = new DateTime(2026, 12, 17, 18, 0, 0, DateTimeKind.Utc);
        var leases = new[]
        {
            new ModelLease("pinned-30b", 30, now.AddHours(-5), IsActive: false, IsPinned: true),
            new ModelLease("idle-old-20b", 20, now.AddHours(-2), IsActive: false, IsPinned: false),
            new ModelLease("active-10b", 10, now.AddMinutes(-1), IsActive: true, IsPinned: false),
        };

        // Budget 64 GB, headroom 8 GB => max 56 GB. Current used 60 GB. Need 16 GB -> must evict idle-old-20b (60-20+16=56 <= 56).
        var ok = LlmRouterManager.PlanLease("new-16b", 16, leases, totalBudgetGb: 64, headroomGb: 8);
        Assert.True(ok.Allowed);
        Assert.Single(ok.ModelsToUnload);
        Assert.Equal("idle-old-20b", ok.ModelsToUnload[0]);

        // Need 30 GB -> even after evicting idle-old-20b, 40+30=70 > 56 -> denied.
        var denied = LlmRouterManager.PlanLease("huge-30b", 30, leases, totalBudgetGb: 64, headroomGb: 8);
        Assert.False(denied.Allowed);
    }
}
