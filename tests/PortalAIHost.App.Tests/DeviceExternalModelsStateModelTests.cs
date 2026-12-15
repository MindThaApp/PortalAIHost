using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

public sealed class DeviceExternalModelsStateModelTests
{
    [Fact]
    public void AllFiveStates_HaveDistinctStatusLinesPrimaryActionsAndHonestToggleEnablement()
    {
        var sClient = DeviceExternalModelsStateModel.Evaluate(mainExternalSwitchOn: true, hostInClientMode: true, devicePaused: false, grantOn: false);
        var sMainOff = DeviceExternalModelsStateModel.Evaluate(mainExternalSwitchOn: false, hostInClientMode: false, devicePaused: false, grantOn: false);
        var sPaused = DeviceExternalModelsStateModel.Evaluate(mainExternalSwitchOn: true, hostInClientMode: false, devicePaused: true, grantOn: false);
        var sOff = DeviceExternalModelsStateModel.Evaluate(mainExternalSwitchOn: true, hostInClientMode: false, devicePaused: false, grantOn: false);
        var sOn = DeviceExternalModelsStateModel.Evaluate(mainExternalSwitchOn: true, hostInClientMode: false, devicePaused: false, grantOn: true);

        Assert.Equal(DeviceExternalModelsState.HostInClientMode, sClient.State);
        Assert.False(sClient.ToggleEnabled);
        Assert.Equal(DeviceExternalModelsAction.SwitchToLocalMode, sClient.PrimaryAction);

        Assert.Equal(DeviceExternalModelsState.MainSwitchOff, sMainOff.State);
        Assert.False(sMainOff.ToggleEnabled);
        Assert.Equal(DeviceExternalModelsAction.EnableExternalBackends, sMainOff.PrimaryAction);

        Assert.Equal(DeviceExternalModelsState.DevicePaused, sPaused.State);
        Assert.False(sPaused.ToggleEnabled);
        Assert.Equal(DeviceExternalModelsAction.ResumeDevice, sPaused.PrimaryAction);

        Assert.Equal(DeviceExternalModelsState.GrantOff, sOff.State);
        Assert.True(sOff.ToggleEnabled);
        Assert.Equal(DeviceExternalModelsAction.AllowExternalModels, sOff.PrimaryAction);

        Assert.Equal(DeviceExternalModelsState.GrantOn, sOn.State);
        Assert.True(sOn.ToggleEnabled);
        Assert.Equal(DeviceExternalModelsAction.RevokeExternalModels, sOn.PrimaryAction);

        var keys = new[] { sClient.StatusKey, sMainOff.StatusKey, sPaused.StatusKey, sOff.StatusKey, sOn.StatusKey };
        Assert.Equal(5, keys.Distinct(StringComparer.Ordinal).Count());
        var texts = new[] { sClient.DefaultStatusText, sMainOff.DefaultStatusText, sPaused.DefaultStatusText, sOff.DefaultStatusText, sOn.DefaultStatusText };
        Assert.Equal(5, texts.Distinct(StringComparer.Ordinal).Count());
    }
}
