using CommunityToolkit.Mvvm.Input;

namespace PortalAIHost.App.ViewModels;

public sealed partial class SettingsViewModel
{
    public PrivacySettingsStatus PrivacyState => PrivacySettingsStateModel.Evaluate(
        hostAvailable: Available,
        sendCrashReports: SendCrashReports);

    public bool PrivacyStatusBarVisible => PrivacyState.ShowStatusBar;

    public string PrivacyStatusText => ResolvePrivacyText(
        PrivacyState.StatusKey,
        PrivacyState.DefaultStatusText);

    public bool PrivacyStatusHasPrimaryAction => PrivacyState.PrimaryAction != PrivacySettingsPrimaryAction.None;

    public string PrivacyStatusPrimaryActionLabel => ResolvePrivacyText(
        PrivacyState.PrimaryActionKey,
        PrivacyState.DefaultPrimaryActionLabel);

    public bool PrivacyCrashReportsToggleEnabled => PrivacyState.CrashReportsToggleEnabled;

    public string PrivacyCrashReportsDisabledReason => ResolvePrivacyText(
        PrivacyState.CrashReportsDisabledReasonKey,
        PrivacyState.DefaultCrashReportsDisabledReason);

    public bool PrivacyRestoreDefaultsEnabled => PrivacyState.RestoreDefaultsEnabled;

    public string PrivacyRestoreDisabledReason => ResolvePrivacyText(
        PrivacyState.RestoreDisabledReasonKey,
        PrivacyState.DefaultRestoreDisabledReason);

    [RelayCommand]
    private async Task RunPrivacyPrimaryActionAsync()
    {
        if (PrivacyState.PrimaryAction == PrivacySettingsPrimaryAction.Reconnect)
        {
            await LoadAsync();
        }
    }

    partial void OnAvailableChanged(bool value) => NotifyPrivacyStateChanged();

    private void NotifyPrivacyStateChanged()
    {
        OnPropertyChanged(nameof(PrivacyState));
        OnPropertyChanged(nameof(PrivacyStatusBarVisible));
        OnPropertyChanged(nameof(PrivacyStatusText));
        OnPropertyChanged(nameof(PrivacyStatusHasPrimaryAction));
        OnPropertyChanged(nameof(PrivacyStatusPrimaryActionLabel));
        OnPropertyChanged(nameof(PrivacyCrashReportsToggleEnabled));
        OnPropertyChanged(nameof(PrivacyCrashReportsDisabledReason));
        OnPropertyChanged(nameof(PrivacyRestoreDefaultsEnabled));
        OnPropertyChanged(nameof(PrivacyRestoreDisabledReason));
    }

    private string ResolvePrivacyText(string key, string fallback)
    {
        if (string.IsNullOrEmpty(key)) return fallback;
        var localized = _s.Get(key);
        return string.IsNullOrWhiteSpace(localized) || string.Equals(localized, key, StringComparison.Ordinal)
            ? fallback
            : localized;
    }
}
