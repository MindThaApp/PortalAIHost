using CommunityToolkit.Mvvm.Input;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

public sealed partial class SettingsViewModel
{
    public LookSettingsStatus LookState => LookSettingsStateModel.Evaluate(
        hostAvailable: Available,
        isAtDefaults: ReadAppearance() == AppearancePrefs.Default);

    public bool LookStatusBarVisible => LookState.ShowStatusBar;

    public string LookStatusText => ResolveLookText(
        LookState.StatusKey,
        LookState.DefaultStatusText);

    public bool LookStatusHasPrimaryAction => LookState.PrimaryAction != LookSettingsPrimaryAction.None;

    public string LookStatusPrimaryActionLabel => ResolveLookText(
        LookState.PrimaryActionKey,
        LookState.DefaultPrimaryActionLabel);

    public bool LookAppearanceControlsEnabled => LookState.AppearanceControlsEnabled;

    public string LookAppearanceDisabledReason => ResolveLookText(
        LookState.AppearanceDisabledReasonKey,
        LookState.DefaultAppearanceDisabledReason);

    public bool LookRestoreDefaultsEnabled => LookState.RestoreDefaultsEnabled;

    public string LookRestoreDisabledReason => ResolveLookText(
        LookState.RestoreDisabledReasonKey,
        LookState.DefaultRestoreDisabledReason);

    [RelayCommand]
    private async Task RunLookPrimaryActionAsync()
    {
        if (LookState.PrimaryAction == LookSettingsPrimaryAction.Reconnect)
        {
            await LoadAsync();
        }
    }

    partial void OnAvailableChanged(bool value) => NotifyLookStateChanged();

    private void NotifyLookStateChanged()
    {
        OnPropertyChanged(nameof(LookState));
        OnPropertyChanged(nameof(LookStatusBarVisible));
        OnPropertyChanged(nameof(LookStatusText));
        OnPropertyChanged(nameof(LookStatusHasPrimaryAction));
        OnPropertyChanged(nameof(LookStatusPrimaryActionLabel));
        OnPropertyChanged(nameof(LookAppearanceControlsEnabled));
        OnPropertyChanged(nameof(LookAppearanceDisabledReason));
        OnPropertyChanged(nameof(LookRestoreDefaultsEnabled));
        OnPropertyChanged(nameof(LookRestoreDisabledReason));
    }

    private string ResolveLookText(string key, string fallback)
    {
        if (string.IsNullOrEmpty(key)) return fallback;
        var localized = _s.Get(key);
        return string.IsNullOrWhiteSpace(localized) || string.Equals(localized, key, StringComparison.Ordinal)
            ? fallback
            : localized;
    }
}
