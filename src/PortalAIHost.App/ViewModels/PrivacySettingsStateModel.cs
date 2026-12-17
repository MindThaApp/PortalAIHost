namespace PortalAIHost.App.ViewModels;

/// <summary>Explicit state model for the Privacy settings panel.</summary>
public enum PrivacySettingsState
{
    HostUnavailable,
    CrashReportsOff,
    Ready,
}

public enum PrivacySettingsPrimaryAction
{
    None,
    Reconnect,
}

public sealed record PrivacySettingsStatus(
    PrivacySettingsState State,
    string StatusKey,
    string DefaultStatusText,
    PrivacySettingsPrimaryAction PrimaryAction,
    string PrimaryActionKey,
    string DefaultPrimaryActionLabel,
    bool ShowStatusBar,
    bool CrashReportsToggleEnabled,
    string CrashReportsDisabledReasonKey,
    string DefaultCrashReportsDisabledReason,
    bool RestoreDefaultsEnabled,
    string RestoreDisabledReasonKey,
    string DefaultRestoreDisabledReason);

public static class PrivacySettingsStateModel
{
    private const string AlreadyDefaultReasonKey = "SettingsPrivacy_Disabled_AlreadyDefault";
    private const string AlreadyDefaultReasonDefault = "Privacy settings are already at their defaults.";

    public static PrivacySettingsStatus Evaluate(
        bool hostAvailable,
        bool sendCrashReports)
    {
        if (!hostAvailable)
        {
            return new PrivacySettingsStatus(
                State: PrivacySettingsState.HostUnavailable,
                StatusKey: "SettingsPrivacy_State_HostUnavailable",
                DefaultStatusText: "Host service is unavailable. Crash report changes are saved locally and will sync when the host starts.",
                PrimaryAction: PrivacySettingsPrimaryAction.Reconnect,
                PrimaryActionKey: "SettingsPrivacy_Action_Reconnect",
                DefaultPrimaryActionLabel: "Retry",
                ShowStatusBar: true,
                CrashReportsToggleEnabled: true,
                CrashReportsDisabledReasonKey: "",
                DefaultCrashReportsDisabledReason: "",
                RestoreDefaultsEnabled: !sendCrashReports,
                RestoreDisabledReasonKey: sendCrashReports ? AlreadyDefaultReasonKey : "",
                DefaultRestoreDisabledReason: sendCrashReports ? AlreadyDefaultReasonDefault : "");
        }

        if (!sendCrashReports)
        {
            return new PrivacySettingsStatus(
                State: PrivacySettingsState.CrashReportsOff,
                StatusKey: "SettingsPrivacy_State_CrashReportsOff",
                DefaultStatusText: "Crash reports are off. No diagnostic reports are sent.",
                PrimaryAction: PrivacySettingsPrimaryAction.None,
                PrimaryActionKey: "",
                DefaultPrimaryActionLabel: "",
                ShowStatusBar: false,
                CrashReportsToggleEnabled: true,
                CrashReportsDisabledReasonKey: "",
                DefaultCrashReportsDisabledReason: "",
                RestoreDefaultsEnabled: true,
                RestoreDisabledReasonKey: "",
                DefaultRestoreDisabledReason: "");
        }

        return new PrivacySettingsStatus(
            State: PrivacySettingsState.Ready,
            StatusKey: "SettingsPrivacy_State_Ready",
            DefaultStatusText: "Crash reports are on (default).",
            PrimaryAction: PrivacySettingsPrimaryAction.None,
            PrimaryActionKey: "",
            DefaultPrimaryActionLabel: "",
            ShowStatusBar: false,
            CrashReportsToggleEnabled: true,
            CrashReportsDisabledReasonKey: "",
            DefaultCrashReportsDisabledReason: "",
            RestoreDefaultsEnabled: false,
            RestoreDisabledReasonKey: AlreadyDefaultReasonKey,
            DefaultRestoreDisabledReason: AlreadyDefaultReasonDefault);
    }
}
