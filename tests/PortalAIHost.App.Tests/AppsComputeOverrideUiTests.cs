using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Routing;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;
using Xunit;

namespace PortalAIHost.App.Tests;

public sealed class AppsComputeOverrideUiTests
{
    [Fact]
    public void ClientRowViewModel_wires_two_step_compute_override_gpu_busy_note_and_client_routing()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var apps = new AppsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs);
        var summary = new ClientSummary
        {
            TokenId = "tk_1",
            AppId = "files.portal",
            AppName = "Files Portal",
            CreatedAt = DateTimeOffset.UtcNow,
            Priority = AppPriorities.Normal,
            UseExternalModels = true,
        };
        var row = new ClientRowViewModel(apps, rig.Strings, summary)
        {
            GpuBusyAppName = "Media Studio",
            IsClientMode = true,
        };

        Assert.Equal("Another app (Media Studio) is using the GPU.", row.GpuBusyNote);
        Assert.True(row.CanRouteClientToExternal);
        Assert.Equal(ComputeTarget.Auto, row.ComputeOverrideState.EffectiveTarget);

        // Step 1: selecting GPU only shows the warning without applying yet.
        row.ComputeTargetIndex = 1;
        Assert.Equal(OverrideStep.WarningShown, row.ComputeOverrideStep);
        Assert.Equal(ComputeTarget.Auto, row.ComputeOverrideState.EffectiveTarget);
        Assert.Contains("VRAM", row.ComputeStatusText, StringComparison.Ordinal);

        // Step 2: confirming activates GPU only.
        row.ConfirmComputeOverrideCommand.Execute(null);
        Assert.Equal(OverrideStep.Confirmed, row.ComputeOverrideStep);
        Assert.Equal(ComputeTarget.GpuOnly, row.ComputeOverrideState.EffectiveTarget);

        // Step 3: clicking again resets back to Automatic.
        row.ConfirmComputeOverrideCommand.Execute(null);
        Assert.Equal(0, row.ComputeTargetIndex);
        Assert.Equal(ComputeTarget.Auto, row.ComputeOverrideState.EffectiveTarget);
    }
}
