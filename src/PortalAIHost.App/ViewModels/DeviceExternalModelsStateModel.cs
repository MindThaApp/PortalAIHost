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

public enum DeviceExternalModelsAction
{
    EnableExternalBackends,
    SwitchToLocalMode,
    ResumeDevice,
    AllowExternalModels,
    RevokeExternalModels,
}

public sealed record DeviceExternalModelsStatus(
    DeviceExternalModelsState State,
    string StatusKey,
    string DefaultStatusText,
    DeviceExternalModelsAction PrimaryAction,
    string PrimaryActionKey,
    string DefaultActionLabel,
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
                DeviceExternalModelsAction.SwitchToLocalMode,
                "SettingsDeviceExtModels_Action_SwitchLocal",
                "Switch to local mode",
                ToggleEnabled: false);
        }

        if (!mainExternalSwitchOn)
        {
            return new DeviceExternalModelsStatus(
                DeviceExternalModelsState.MainSwitchOff,
                "SettingsDeviceExtModels_State_MainOff",
                "External backends are switched off on this PC.",
                DeviceExternalModelsAction.EnableExternalBackends,
                "SettingsDeviceExtModels_Action_EnableExternal",
                "Enable external backends",
                ToggleEnabled: false);
        }

        if (devicePaused)
        {
            return new DeviceExternalModelsStatus(
                DeviceExternalModelsState.DevicePaused,
                "SettingsDeviceExtModels_State_Paused",
                "This device is paused.",
                DeviceExternalModelsAction.ResumeDevice,
                "SettingsDeviceExtModels_Action_Resume",
                "Resume device",
                ToggleEnabled: false);
        }

        if (!grantOn)
        {
            return new DeviceExternalModelsStatus(
                DeviceExternalModelsState.GrantOff,
                "SettingsDeviceExtModels_State_Off",
                "This device cannot use this PC's external models.",
                DeviceExternalModelsAction.AllowExternalModels,
                "SettingsDeviceExtModels_Action_Allow",
                "Allow external models",
                ToggleEnabled: true);
        }

        return new DeviceExternalModelsStatus(
            DeviceExternalModelsState.GrantOn,
            "SettingsDeviceExtModels_State_On",
            "This device can use this PC's external models.",
            DeviceExternalModelsAction.RevokeExternalModels,
            "SettingsDeviceExtModels_Action_Revoke",
            "Revoke external models",
            ToggleEnabled: true);
    }
}
