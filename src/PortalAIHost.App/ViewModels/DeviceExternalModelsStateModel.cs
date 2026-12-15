namespace PortalAIHost.App.ViewModels;

/// <summary>Explicit state model for the per-paired-device "Use this PC's external models" toggle.</summary>
public enum DeviceExternalModelsState
{
    MainSwitchOff,
    HostInClientMode,
    DevicePaused,
    GrantOff,
    GrantOn,
}

public sealed record DeviceExternalModelsStatus(
    DeviceExternalModelsState State,
    string StatusKey,
    string DefaultStatusText,
    bool ToggleEnabled);

public static class DeviceExternalModelsStateModel
{
    public static DeviceExternalModelsStatus Evaluate(
        bool mainExternalSwitchOn,
        bool hostInClientMode,
        bool devicePaused,
        bool grantOn)
    {
        if (hostInClientMode)
        {
            return new DeviceExternalModelsStatus(
                DeviceExternalModelsState.HostInClientMode,
                "SettingsDeviceExtModels_State_ClientMode",
                "This host is in client mode and does not serve external models.",
                ToggleEnabled: false);
        }

        if (!mainExternalSwitchOn)
        {
            return new DeviceExternalModelsStatus(
                DeviceExternalModelsState.MainSwitchOff,
                "SettingsDeviceExtModels_State_MainOff",
                "External backends are switched off on this PC.",
                ToggleEnabled: false);
        }

        if (devicePaused)
        {
            return new DeviceExternalModelsStatus(
                DeviceExternalModelsState.DevicePaused,
                "SettingsDeviceExtModels_State_Paused",
                "This device is paused.",
                ToggleEnabled: false);
        }

        if (!grantOn)
        {
            return new DeviceExternalModelsStatus(
                DeviceExternalModelsState.GrantOff,
                "SettingsDeviceExtModels_State_Off",
                "This device cannot use this PC's external models.",
                ToggleEnabled: true);
        }

        return new DeviceExternalModelsStatus(
            DeviceExternalModelsState.GrantOn,
            "SettingsDeviceExtModels_State_On",
            "This device can use this PC's external models.",
            ToggleEnabled: true);
    }
}
