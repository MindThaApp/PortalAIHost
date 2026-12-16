using Portal.AiHost.Core.Routing;
using Xunit;

namespace Portal.AiHost.Core.Tests;

public sealed class PerAppComputeOverridePolicyTests
{
    [Fact]
    public void Auto_mode_reports_gpu_busy_note_when_another_app_holds_gpu()
    {
        var view = PerAppComputeOverridePolicy.Evaluate(ComputeTarget.Auto, OverrideStep.Off, "Media Studio", clientMode: true, externalModelsAllowed: true);
        Assert.Equal(ComputeTarget.Auto, view.EffectiveTarget);
        Assert.Equal("Another app (Media Studio) is using the GPU.", view.GpuBusyNote);
        Assert.True(view.CanRouteClientToExternal);
        Assert.False(view.CanApplyOverride);
    }

    [Fact]
    public void Manual_override_requires_warning_step_before_becoming_effective()
    {
        var step0 = PerAppComputeOverridePolicy.Evaluate(ComputeTarget.GpuOnly, OverrideStep.Off, null, clientMode: false, externalModelsAllowed: false);
        Assert.Equal(ComputeTarget.Auto, step0.EffectiveTarget);
        Assert.False(step0.CanApplyOverride);
        Assert.Null(step0.GpuBusyNote);

        var step1 = PerAppComputeOverridePolicy.Evaluate(ComputeTarget.GpuOnly, OverrideStep.WarningShown, null, clientMode: false, externalModelsAllowed: false);
        Assert.Equal(ComputeTarget.Auto, step1.EffectiveTarget);
        Assert.True(step1.CanApplyOverride);
        Assert.Contains("VRAM", step1.StatusText, StringComparison.Ordinal);

        var step2 = PerAppComputeOverridePolicy.Evaluate(ComputeTarget.GpuOnly, OverrideStep.Confirmed, null, clientMode: false, externalModelsAllowed: false);
        Assert.Equal(ComputeTarget.GpuOnly, step2.EffectiveTarget);
        Assert.Contains("GPU only", step2.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public void Ddr_override_warns_about_speed_and_client_mode_respects_external_grant()
    {
        var warn = PerAppComputeOverridePolicy.Evaluate(ComputeTarget.DdrOnly, OverrideStep.WarningShown, null, clientMode: true, externalModelsAllowed: false);
        Assert.Contains("slower", warn.StatusText, StringComparison.OrdinalIgnoreCase);
        Assert.False(warn.CanRouteClientToExternal);

        var confirmed = PerAppComputeOverridePolicy.Evaluate(ComputeTarget.DdrOnly, OverrideStep.Confirmed, null, clientMode: true, externalModelsAllowed: true);
        Assert.Equal(ComputeTarget.DdrOnly, confirmed.EffectiveTarget);
        Assert.True(confirmed.CanRouteClientToExternal);
    }
}
