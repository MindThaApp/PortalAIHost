namespace PortalAIHost.App.ViewModels;

/// <summary>Explicit state model for the Settings home page ("Your AI at a glance").</summary>
public enum SettingsHomeState
{
    HostUnreachable,
    Loading,
    SettingsUnavailable,
    ClientMode,
    Ready,
}

public enum SettingsHomePrimaryAction
{
    None,
    Retry,
    OpenDevices,
}

public sealed record SettingsHomeStatus(
    SettingsHomeState State,
    string StatusKey,
    string DefaultStatusText,
    SettingsHomePrimaryAction PrimaryAction,
    string PrimaryActionKey,
    string DefaultPrimaryActionLabel,
    bool ShowStatusBar,
    bool StartWithWindowsEnabled,
    string StartWithWindowsDisabledReasonKey,
    string DefaultStartWithWindowsDisabledReason,
    bool PresetEnabled,
    string PresetDisabledReasonKey,
    string DefaultPresetDisabledReason,
    bool RemoteToggleEnabled,
    string RemoteToggleDisabledReasonKey,
    string DefaultRemoteToggleDisabledReason,
    bool PairDeviceEnabled,
    string PairDeviceDisabledReasonKey,
    string DefaultPairDeviceDisabledReason,
    bool TaskChipsEnabled,
    bool TopicCardsEnabled);

public static class SettingsHomeStateModel
{
    private const string StartupUnavailableKey = "SettingsHome_Disabled_StartupUnavailable";
    private const string StartupUnavailableDefault = "Start with Windows cannot be changed in this environment.";

    private const string HostUnreachableKey = "SettingsHome_Disabled_HostUnreachable";
    private const string HostUnreachableDefault = "Host is not reachable. Try reconnecting first.";

    private const string LoadingKey = "SettingsHome_Disabled_Loading";
    private const string LoadingDefault = "Waiting for settings to load from the host.";

    private const string SettingsUnavailableKey = "SettingsHome_Disabled_SettingsUnavailable";
    private const string SettingsUnavailableDefault = "Settings could not be loaded from the host.";

    private const string PerformanceUnavailableKey = "SettingsHome_Disabled_PerformanceUnavailable";
    private const string PerformanceUnavailableDefault = "Performance presets are not available right now.";

    private const string RemoteOffKey = "SettingsHome_Disabled_RemoteOff";
    private const string RemoteOffDefault = "Turn on remote access first to pair a device.";

    public static SettingsHomeStatus Evaluate(
        bool hostUnreachable,
        bool isLoading,
        bool settingsAvailable,
        bool isClientMode,
        bool startupChangeable,
        bool performanceAvailable,
        bool remoteEnabled)
    {
        var startupReasonKey = startupChangeable ? "" : StartupUnavailableKey;
        var startupReasonDefault = startupChangeable ? "" : StartupUnavailableDefault;

        if (hostUnreachable)
        {
            return new SettingsHomeStatus(
                State: SettingsHomeState.HostUnreachable,
                StatusKey: "SettingsHome_State_HostUnreachable",
                DefaultStatusText: "Portal AI Host is not responding. Some live settings are unavailable.",
                PrimaryAction: SettingsHomePrimaryAction.Retry,
                PrimaryActionKey: "SettingsHome_Action_Retry",
                DefaultPrimaryActionLabel: "Try again",
                ShowStatusBar: true,
                StartWithWindowsEnabled: startupChangeable,
                StartWithWindowsDisabledReasonKey: startupReasonKey,
                DefaultStartWithWindowsDisabledReason: startupReasonDefault,
                PresetEnabled: false,
                PresetDisabledReasonKey: HostUnreachableKey,
                DefaultPresetDisabledReason: HostUnreachableDefault,
                RemoteToggleEnabled: false,
                RemoteToggleDisabledReasonKey: HostUnreachableKey,
                DefaultRemoteToggleDisabledReason: HostUnreachableDefault,
                PairDeviceEnabled: false,
                PairDeviceDisabledReasonKey: HostUnreachableKey,
                DefaultPairDeviceDisabledReason: HostUnreachableDefault,
                TaskChipsEnabled: true,
                TopicCardsEnabled: true);
        }

        if (isLoading)
        {
            return new SettingsHomeStatus(
                State: SettingsHomeState.Loading,
                StatusKey: "SettingsHome_State_Loading",
                DefaultStatusText: "Loading current settings from the host.",
                PrimaryAction: SettingsHomePrimaryAction.None,
                PrimaryActionKey: "",
                DefaultPrimaryActionLabel: "",
                ShowStatusBar: true,
                StartWithWindowsEnabled: startupChangeable,
                StartWithWindowsDisabledReasonKey: startupReasonKey,
                DefaultStartWithWindowsDisabledReason: startupReasonDefault,
                PresetEnabled: false,
                PresetDisabledReasonKey: LoadingKey,
                DefaultPresetDisabledReason: LoadingDefault,
                RemoteToggleEnabled: false,
                RemoteToggleDisabledReasonKey: LoadingKey,
                DefaultRemoteToggleDisabledReason: LoadingDefault,
                PairDeviceEnabled: false,
                PairDeviceDisabledReasonKey: LoadingKey,
                DefaultPairDeviceDisabledReason: LoadingDefault,
                TaskChipsEnabled: true,
                TopicCardsEnabled: true);
        }

        if (!settingsAvailable)
        {
            return new SettingsHomeStatus(
                State: SettingsHomeState.SettingsUnavailable,
                StatusKey: "SettingsHome_State_SettingsUnavailable",
                DefaultStatusText: "Host settings could not be loaded. Try refreshing.",
                PrimaryAction: SettingsHomePrimaryAction.Retry,
                PrimaryActionKey: "SettingsHome_Action_Retry",
                DefaultPrimaryActionLabel: "Try again",
                ShowStatusBar: true,
                StartWithWindowsEnabled: startupChangeable,
                StartWithWindowsDisabledReasonKey: startupReasonKey,
                DefaultStartWithWindowsDisabledReason: startupReasonDefault,
                PresetEnabled: false,
                PresetDisabledReasonKey: SettingsUnavailableKey,
                DefaultPresetDisabledReason: SettingsUnavailableDefault,
                RemoteToggleEnabled: false,
                RemoteToggleDisabledReasonKey: SettingsUnavailableKey,
                DefaultRemoteToggleDisabledReason: SettingsUnavailableDefault,
                PairDeviceEnabled: false,
                PairDeviceDisabledReasonKey: SettingsUnavailableKey,
                DefaultPairDeviceDisabledReason: SettingsUnavailableDefault,
                TaskChipsEnabled: true,
                TopicCardsEnabled: true);
        }

        var presetReasonKey = performanceAvailable ? "" : PerformanceUnavailableKey;
        var presetReasonDefault = performanceAvailable ? "" : PerformanceUnavailableDefault;
        var pairReasonKey = remoteEnabled ? "" : RemoteOffKey;
        var pairReasonDefault = remoteEnabled ? "" : RemoteOffDefault;

        if (isClientMode)
        {
            return new SettingsHomeStatus(
                State: SettingsHomeState.ClientMode,
                StatusKey: "SettingsHome_State_ClientMode",
                DefaultStatusText: "Connected to a home PC in client mode.",
                PrimaryAction: SettingsHomePrimaryAction.OpenDevices,
                PrimaryActionKey: "SettingsHome_Action_OpenDevices",
                DefaultPrimaryActionLabel: "Open Devices",
                ShowStatusBar: true,
                StartWithWindowsEnabled: startupChangeable,
                StartWithWindowsDisabledReasonKey: startupReasonKey,
                DefaultStartWithWindowsDisabledReason: startupReasonDefault,
                PresetEnabled: performanceAvailable,
                PresetDisabledReasonKey: presetReasonKey,
                DefaultPresetDisabledReason: presetReasonDefault,
                RemoteToggleEnabled: true,
                RemoteToggleDisabledReasonKey: "",
                DefaultRemoteToggleDisabledReason: "",
                PairDeviceEnabled: remoteEnabled,
                PairDeviceDisabledReasonKey: pairReasonKey,
                DefaultPairDeviceDisabledReason: pairReasonDefault,
                TaskChipsEnabled: true,
                TopicCardsEnabled: true);
        }

        return new SettingsHomeStatus(
            State: SettingsHomeState.Ready,
            StatusKey: "SettingsHome_State_Ready",
            DefaultStatusText: "All settings are up to date.",
            PrimaryAction: SettingsHomePrimaryAction.None,
            PrimaryActionKey: "",
            DefaultPrimaryActionLabel: "",
            ShowStatusBar: false,
            StartWithWindowsEnabled: startupChangeable,
            StartWithWindowsDisabledReasonKey: startupReasonKey,
            DefaultStartWithWindowsDisabledReason: startupReasonDefault,
            PresetEnabled: performanceAvailable,
            PresetDisabledReasonKey: presetReasonKey,
            DefaultPresetDisabledReason: presetReasonDefault,
            RemoteToggleEnabled: true,
            RemoteToggleDisabledReasonKey: "",
            DefaultRemoteToggleDisabledReason: "",
            PairDeviceEnabled: remoteEnabled,
            PairDeviceDisabledReasonKey: pairReasonKey,
            DefaultPairDeviceDisabledReason: pairReasonDefault,
            TaskChipsEnabled: true,
            TopicCardsEnabled: true);
    }
}
