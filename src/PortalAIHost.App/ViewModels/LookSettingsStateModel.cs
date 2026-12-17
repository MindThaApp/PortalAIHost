namespace PortalAIHost.App.ViewModels;

/// <summary>Explicit state model for the Look &amp; feel settings panel.</summary>
public enum LookSettingsState
{
    HostUnavailable,
    Customized,
    Default,
}

public enum LookSettingsPrimaryAction
{
    None,
    Reconnect,
}

public sealed record LookSettingsStatus(
    LookSettingsState State,
    string StatusKey,
    string DefaultStatusText,
    LookSettingsPrimaryAction PrimaryAction,
    string PrimaryActionKey,
    string DefaultPrimaryActionLabel,
    bool ShowStatusBar,
    bool AppearanceControlsEnabled,
    string AppearanceDisabledReasonKey,
    string DefaultAppearanceDisabledReason,
    bool RestoreDefaultsEnabled,
    string RestoreDisabledReasonKey,
    string DefaultRestoreDisabledReason);

public static class LookSettingsStateModel
{
    private const string AlreadyDefaultReasonKey = "SettingsLook_Disabled_AlreadyDefault";
    private const string AlreadyDefaultReasonDefault = "Appearance settings are already at their defaults.";

    public static LookSettingsStatus Evaluate(
        bool hostAvailable,
        bool isAtDefaults)
    {
        if (!hostAvailable)
        {
            return new LookSettingsStatus(
                State: LookSettingsState.HostUnavailable,
                StatusKey: "SettingsLook_State_HostUnavailable",
                DefaultStatusText: "Host service is unavailable. Appearance changes apply locally right away.",
                PrimaryAction: LookSettingsPrimaryAction.Reconnect,
                PrimaryActionKey: "SettingsLook_Action_Reconnect",
                DefaultPrimaryActionLabel: "Retry",
                ShowStatusBar: true,
                AppearanceControlsEnabled: true,
                AppearanceDisabledReasonKey: "",
                DefaultAppearanceDisabledReason: "",
                RestoreDefaultsEnabled: !isAtDefaults,
                RestoreDisabledReasonKey: isAtDefaults ? AlreadyDefaultReasonKey : "",
                DefaultRestoreDisabledReason: isAtDefaults ? AlreadyDefaultReasonDefault : "");
        }

        if (!isAtDefaults)
        {
            return new LookSettingsStatus(
                State: LookSettingsState.Customized,
                StatusKey: "SettingsLook_State_Customized",
                DefaultStatusText: "Custom appearance is active.",
                PrimaryAction: LookSettingsPrimaryAction.None,
                PrimaryActionKey: "",
                DefaultPrimaryActionLabel: "",
                ShowStatusBar: false,
                AppearanceControlsEnabled: true,
                AppearanceDisabledReasonKey: "",
                DefaultAppearanceDisabledReason: "",
                RestoreDefaultsEnabled: true,
                RestoreDisabledReasonKey: "",
                DefaultRestoreDisabledReason: "");
        }

        return new LookSettingsStatus(
            State: LookSettingsState.Default,
            StatusKey: "SettingsLook_State_Default",
            DefaultStatusText: "Appearance is using the default settings.",
            PrimaryAction: LookSettingsPrimaryAction.None,
            PrimaryActionKey: "",
            DefaultPrimaryActionLabel: "",
            ShowStatusBar: false,
            AppearanceControlsEnabled: true,
            AppearanceDisabledReasonKey: "",
            DefaultAppearanceDisabledReason: "",
            RestoreDefaultsEnabled: false,
            RestoreDisabledReasonKey: AlreadyDefaultReasonKey,
            DefaultRestoreDisabledReason: AlreadyDefaultReasonDefault);
    }
}
