using CommunityToolkit.Mvvm.Input;

namespace PortalAIHost.App.ViewModels;

public sealed partial class SettingsViewModel
{
    public AiSettingsStatus AiState => AiSettingsStateModel.Evaluate(
        hostAvailable: Available,
        startupChangeable: StartupChangeable,
        homePaired: HomePaired,
        homeBusy: HomeBusy);

    public bool AiStatusBarVisible => AiState.ShowStatusBar;

    public string AiStatusText => ResolveAiText(AiState.StatusKey, AiState.DefaultStatusText);

    public bool AiStatusHasPrimaryAction => AiState.PrimaryAction != AiSettingsPrimaryAction.None;

    public string AiStatusPrimaryActionLabel => ResolveAiText(
        AiState.PrimaryActionKey,
        AiState.DefaultPrimaryActionLabel);

    public bool AiStartupToggleEnabled => AiState.StartupToggleEnabled;

    public string AiStartupDisabledReason => ResolveAiText(
        AiState.StartupDisabledReasonKey,
        AiState.DefaultStartupDisabledReason);

    public bool AiHostControlsEnabled => AiState.HostControlsEnabled;

    public string AiHostControlsDisabledReason => ResolveAiText(
        AiState.HostControlsDisabledReasonKey,
        AiState.DefaultHostControlsDisabledReason);

    public bool AiHomePcModeEnabled => AiState.HomePcModeEnabled;

    public string AiHomePcModeDisabledReason => ResolveAiText(
        AiState.HomePcModeDisabledReasonKey,
        AiState.DefaultHomePcModeDisabledReason);

    public bool AiHomePcPairedControlsEnabled => AiState.HomePcPairedControlsEnabled;

    public string AiHomePcPairedDisabledReason => ResolveAiText(
        AiState.HomePcPairedDisabledReasonKey,
        AiState.DefaultHomePcPairedDisabledReason);

    public bool AiRestoreDefaultsEnabled => AiState.RestoreDefaultsEnabled;

    public string AiRestoreDisabledReason => ResolveAiText(
        AiState.RestoreDisabledReasonKey,
        AiState.DefaultRestoreDisabledReason);

    [RelayCommand]
    private async Task RunAiPrimaryActionAsync()
    {
        switch (AiState.PrimaryAction)
        {
            case AiSettingsPrimaryAction.Reconnect:
                await LoadAsync();
                break;
            case AiSettingsPrimaryAction.PairHomePc:
                PairHomePcCommand.Execute(null);
                break;
        }
    }

    partial void OnAvailableChanged(bool value) => NotifyAiStateChanged();

    partial void OnStartupChangeableChanged(bool value) => NotifyAiStateChanged();

    partial void OnHomePairedChanged(bool value) => NotifyAiStateChanged();

    partial void OnHomeBusyChanged(bool value) => NotifyAiStateChanged();

    private void NotifyAiStateChanged()
    {
        OnPropertyChanged(nameof(AiState));
        OnPropertyChanged(nameof(AiStatusBarVisible));
        OnPropertyChanged(nameof(AiStatusText));
        OnPropertyChanged(nameof(AiStatusHasPrimaryAction));
        OnPropertyChanged(nameof(AiStatusPrimaryActionLabel));
        OnPropertyChanged(nameof(AiStartupToggleEnabled));
        OnPropertyChanged(nameof(AiStartupDisabledReason));
        OnPropertyChanged(nameof(AiHostControlsEnabled));
        OnPropertyChanged(nameof(AiHostControlsDisabledReason));
        OnPropertyChanged(nameof(AiHomePcModeEnabled));
        OnPropertyChanged(nameof(AiHomePcModeDisabledReason));
        OnPropertyChanged(nameof(AiHomePcPairedControlsEnabled));
        OnPropertyChanged(nameof(AiHomePcPairedDisabledReason));
        OnPropertyChanged(nameof(AiRestoreDefaultsEnabled));
        OnPropertyChanged(nameof(AiRestoreDisabledReason));
    }

    private string ResolveAiText(string key, string fallback)
    {
        if (string.IsNullOrEmpty(key)) return fallback;
        var localized = _s.Get(key);
        return string.IsNullOrWhiteSpace(localized) || string.Equals(localized, key, StringComparison.Ordinal)
            ? fallback
            : localized;
    }
}
