namespace PortalAIHost.App.ViewModels;

/// <summary>Explicit state model for the This PC's AI settings panel.</summary>
public enum AiSettingsState
{
    HostUnavailable,
    HomePcBusy,
    StartupLocked,
    HomePcNotPaired,
    Ready,
}

public enum AiSettingsPrimaryAction
{
    None,
    Reconnect,
    PairHomePc,
}

public sealed record AiSettingsStatus(
    AiSettingsState State,
    string StatusKey,
    string DefaultStatusText,
    AiSettingsPrimaryAction PrimaryAction,
    string PrimaryActionKey,
    string DefaultPrimaryActionLabel,
    bool ShowStatusBar,
    bool StartupToggleEnabled,
    string StartupDisabledReasonKey,
    string DefaultStartupDisabledReason,
    bool HostControlsEnabled,
    string HostControlsDisabledReasonKey,
    string DefaultHostControlsDisabledReason,
    bool HomePcModeEnabled,
    string HomePcModeDisabledReasonKey,
    string DefaultHomePcModeDisabledReason,
    bool HomePcPairedControlsEnabled,
    string HomePcPairedDisabledReasonKey,
    string DefaultHomePcPairedDisabledReason,
    bool RestoreDefaultsEnabled,
    string RestoreDisabledReasonKey,
    string DefaultRestoreDisabledReason);

public static class AiSettingsStateModel
{
    private const string HostUnavailableReasonKey = "SettingsAi_Disabled_HostUnavailable";
    private const string HostUnavailableReasonDefault = "Start the host service to change AI and Home PC settings.";
    private const string HomePcBusyReasonKey = "SettingsAi_Disabled_HomePcBusy";
    private const string HomePcBusyReasonDefault = "Wait for the current Home PC request to finish.";
    private const string StartupLockedReasonKey = "SettingsAi_Disabled_StartupLocked";
    private const string StartupLockedReasonDefault = "Start with Windows is managed by Windows or your install mode and cannot be changed here.";
    private const string HomePcNotPairedReasonKey = "SettingsAi_Disabled_HomePcNotPaired";
    private const string HomePcNotPairedReasonDefault = "Pair a Home PC first to configure fallback, relay, and unpair options.";

    public static AiSettingsStatus Evaluate(
        bool hostAvailable,
        bool startupChangeable,
        bool homePaired,
        bool homeBusy)
    {
        if (!hostAvailable)
        {
            return new AiSettingsStatus(
                State: AiSettingsState.HostUnavailable,
                StatusKey: "SettingsAi_State_HostUnavailable",
                DefaultStatusText: "Host service is unavailable. Start the host to change startup, idle memory, notification, and Home PC settings.",
                PrimaryAction: AiSettingsPrimaryAction.Reconnect,
                PrimaryActionKey: "SettingsAi_Action_Reconnect",
                DefaultPrimaryActionLabel: "Retry",
                ShowStatusBar: true,
                StartupToggleEnabled: false,
                StartupDisabledReasonKey: HostUnavailableReasonKey,
                DefaultStartupDisabledReason: HostUnavailableReasonDefault,
                HostControlsEnabled: false,
                HostControlsDisabledReasonKey: HostUnavailableReasonKey,
                DefaultHostControlsDisabledReason: HostUnavailableReasonDefault,
                HomePcModeEnabled: false,
                HomePcModeDisabledReasonKey: HostUnavailableReasonKey,
                DefaultHomePcModeDisabledReason: HostUnavailableReasonDefault,
                HomePcPairedControlsEnabled: false,
                HomePcPairedDisabledReasonKey: HostUnavailableReasonKey,
                DefaultHomePcPairedDisabledReason: HostUnavailableReasonDefault,
                RestoreDefaultsEnabled: false,
                RestoreDisabledReasonKey: HostUnavailableReasonKey,
                DefaultRestoreDisabledReason: HostUnavailableReasonDefault);
        }

        if (homeBusy)
        {
            return new AiSettingsStatus(
                State: AiSettingsState.HomePcBusy,
                StatusKey: "SettingsAi_State_HomePcBusy",
                DefaultStatusText: "Updating Home PC connection. Home PC controls will unlock once the request finishes.",
                PrimaryAction: AiSettingsPrimaryAction.None,
                PrimaryActionKey: "",
                DefaultPrimaryActionLabel: "",
                ShowStatusBar: true,
                StartupToggleEnabled: startupChangeable,
                StartupDisabledReasonKey: startupChangeable ? "" : StartupLockedReasonKey,
                DefaultStartupDisabledReason: startupChangeable ? "" : StartupLockedReasonDefault,
                HostControlsEnabled: true,
                HostControlsDisabledReasonKey: "",
                DefaultHostControlsDisabledReason: "",
                HomePcModeEnabled: false,
                HomePcModeDisabledReasonKey: HomePcBusyReasonKey,
                DefaultHomePcModeDisabledReason: HomePcBusyReasonDefault,
                HomePcPairedControlsEnabled: false,
                HomePcPairedDisabledReasonKey: HomePcBusyReasonKey,
                DefaultHomePcPairedDisabledReason: HomePcBusyReasonDefault,
                RestoreDefaultsEnabled: false,
                RestoreDisabledReasonKey: HomePcBusyReasonKey,
                DefaultRestoreDisabledReason: HomePcBusyReasonDefault);
        }

        if (!startupChangeable)
        {
            return new AiSettingsStatus(
                State: AiSettingsState.StartupLocked,
                StatusKey: "SettingsAi_State_StartupLocked",
                DefaultStatusText: "Start with Windows cannot be changed here (managed by Windows or your install mode). Other AI settings are ready.",
                PrimaryAction: AiSettingsPrimaryAction.None,
                PrimaryActionKey: "",
                DefaultPrimaryActionLabel: "",
                ShowStatusBar: true,
                StartupToggleEnabled: false,
                StartupDisabledReasonKey: StartupLockedReasonKey,
                DefaultStartupDisabledReason: StartupLockedReasonDefault,
                HostControlsEnabled: true,
                HostControlsDisabledReasonKey: "",
                DefaultHostControlsDisabledReason: "",
                HomePcModeEnabled: true,
                HomePcModeDisabledReasonKey: "",
                DefaultHomePcModeDisabledReason: "",
                HomePcPairedControlsEnabled: homePaired,
                HomePcPairedDisabledReasonKey: homePaired ? "" : HomePcNotPairedReasonKey,
                DefaultHomePcPairedDisabledReason: homePaired ? "" : HomePcNotPairedReasonDefault,
                RestoreDefaultsEnabled: true,
                RestoreDisabledReasonKey: "",
                DefaultRestoreDisabledReason: "");
        }

        if (!homePaired)
        {
            return new AiSettingsStatus(
                State: AiSettingsState.HomePcNotPaired,
                StatusKey: "SettingsAi_State_HomePcNotPaired",
                DefaultStatusText: "No Home PC is paired yet. Pair a Home PC to configure fallback, relay, and unpair options.",
                PrimaryAction: AiSettingsPrimaryAction.PairHomePc,
                PrimaryActionKey: "SettingsAi_Action_PairHomePc",
                DefaultPrimaryActionLabel: "Pair Home PC",
                ShowStatusBar: true,
                StartupToggleEnabled: true,
                StartupDisabledReasonKey: "",
                DefaultStartupDisabledReason: "",
                HostControlsEnabled: true,
                HostControlsDisabledReasonKey: "",
                DefaultHostControlsDisabledReason: "",
                HomePcModeEnabled: true,
                HomePcModeDisabledReasonKey: "",
                DefaultHomePcModeDisabledReason: "",
                HomePcPairedControlsEnabled: false,
                HomePcPairedDisabledReasonKey: HomePcNotPairedReasonKey,
                DefaultHomePcPairedDisabledReason: HomePcNotPairedReasonDefault,
                RestoreDefaultsEnabled: true,
                RestoreDisabledReasonKey: "",
                DefaultRestoreDisabledReason: "");
        }

        return new AiSettingsStatus(
            State: AiSettingsState.Ready,
            StatusKey: "SettingsAi_State_Ready",
            DefaultStatusText: "All AI and Home PC settings are ready.",
            PrimaryAction: AiSettingsPrimaryAction.None,
            PrimaryActionKey: "",
            DefaultPrimaryActionLabel: "",
            ShowStatusBar: false,
            StartupToggleEnabled: true,
            StartupDisabledReasonKey: "",
            DefaultStartupDisabledReason: "",
            HostControlsEnabled: true,
            HostControlsDisabledReasonKey: "",
            DefaultHostControlsDisabledReason: "",
            HomePcModeEnabled: true,
            HomePcModeDisabledReasonKey: "",
            DefaultHomePcModeDisabledReason: "",
            HomePcPairedControlsEnabled: true,
            HomePcPairedDisabledReasonKey: "",
            DefaultHomePcPairedDisabledReason: "",
            RestoreDefaultsEnabled: true,
            RestoreDisabledReasonKey: "",
            DefaultRestoreDisabledReason: "");
    }
}
