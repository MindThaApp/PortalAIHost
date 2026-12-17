using CommunityToolkit.Mvvm.Input;

namespace PortalAIHost.App.ViewModels;

public sealed partial class SettingsViewModel
{
    public ModelsSettingsStatus ModelsState => ModelsSettingsStateModel.Evaluate(
        hostAvailable: Available,
        movingModels: Moving,
        moveOfferVisible: MoveOfferVisible,
        mediaAvailable: MediaAvailable);

    public bool ModelsStatusBarVisible => ModelsState.ShowStatusBar;

    public string ModelsStatusText => ResolveModelsText(ModelsState.StatusKey, ModelsState.DefaultStatusText);

    public bool ModelsStatusHasPrimaryAction => ModelsState.PrimaryAction != ModelsSettingsPrimaryAction.None;

    public string ModelsStatusPrimaryActionLabel => ResolveModelsText(
        ModelsState.PrimaryActionKey,
        ModelsState.DefaultPrimaryActionLabel);

    public bool ModelsFolderInputEnabled => ModelsState.FolderInputEnabled;

    public string ModelsFolderDisabledReason => ResolveModelsText(
        ModelsState.FolderDisabledReasonKey,
        ModelsState.DefaultFolderDisabledReason);

    public bool ModelsMoveButtonEnabled => ModelsState.MoveButtonEnabled;

    public string ModelsMoveDisabledReason => ResolveModelsText(
        ModelsState.MoveDisabledReasonKey,
        ModelsState.DefaultMoveDisabledReason);

    public bool ModelsCancelMoveVisible => ModelsState.CancelMoveVisible;

    public bool ModelsWatchedFoldersEnabled => ModelsState.WatchedFoldersEnabled;

    public string ModelsWatchedFoldersDisabledReason => ResolveModelsText(
        ModelsState.WatchedFoldersDisabledReasonKey,
        ModelsState.DefaultWatchedFoldersDisabledReason);

    public bool ModelsMediaControlsEnabled => ModelsState.MediaControlsEnabled;

    public string ModelsMediaDisabledReason => ResolveModelsText(
        ModelsState.MediaDisabledReasonKey,
        ModelsState.DefaultMediaDisabledReason);

    public bool ModelsMusicClearEnabled => ModelsState.MusicClearEnabled;

    public string ModelsMusicClearDisabledReason => ResolveModelsText(
        ModelsState.MusicClearDisabledReasonKey,
        ModelsState.DefaultMusicClearDisabledReason);

    public bool ModelsRestoreDefaultsEnabled => ModelsState.RestoreDefaultsEnabled;

    public string ModelsRestoreDisabledReason => ResolveModelsText(
        ModelsState.RestoreDisabledReasonKey,
        ModelsState.DefaultRestoreDisabledReason);

    [RelayCommand]
    private async Task RunModelsPrimaryActionAsync()
    {
        switch (ModelsState.PrimaryAction)
        {
            case ModelsSettingsPrimaryAction.Reconnect:
                await LoadAsync();
                break;
            case ModelsSettingsPrimaryAction.CancelMove:
                await CancelMoveCommand.ExecuteAsync(null);
                break;
            case ModelsSettingsPrimaryAction.MoveModels:
                await MoveCommand.ExecuteAsync(null);
                break;
        }
    }

    partial void OnAvailableChanged(bool value) => NotifyModelsStateChanged();

    partial void OnMovingChanged(bool value) => NotifyModelsStateChanged();

    partial void OnMoveOfferVisibleChanged(bool value) => NotifyModelsStateChanged();

    partial void OnMediaAvailableChanged(bool value) => NotifyModelsStateChanged();

    private void NotifyModelsStateChanged()
    {
        OnPropertyChanged(nameof(ModelsState));
        OnPropertyChanged(nameof(ModelsStatusBarVisible));
        OnPropertyChanged(nameof(ModelsStatusText));
        OnPropertyChanged(nameof(ModelsStatusHasPrimaryAction));
        OnPropertyChanged(nameof(ModelsStatusPrimaryActionLabel));
        OnPropertyChanged(nameof(ModelsFolderInputEnabled));
        OnPropertyChanged(nameof(ModelsFolderDisabledReason));
        OnPropertyChanged(nameof(ModelsMoveButtonEnabled));
        OnPropertyChanged(nameof(ModelsMoveDisabledReason));
        OnPropertyChanged(nameof(ModelsCancelMoveVisible));
        OnPropertyChanged(nameof(ModelsWatchedFoldersEnabled));
        OnPropertyChanged(nameof(ModelsWatchedFoldersDisabledReason));
        OnPropertyChanged(nameof(ModelsMediaControlsEnabled));
        OnPropertyChanged(nameof(ModelsMediaDisabledReason));
        OnPropertyChanged(nameof(ModelsMusicClearEnabled));
        OnPropertyChanged(nameof(ModelsMusicClearDisabledReason));
        OnPropertyChanged(nameof(ModelsRestoreDefaultsEnabled));
        OnPropertyChanged(nameof(ModelsRestoreDisabledReason));
    }

    private string ResolveModelsText(string key, string fallback)
    {
        if (string.IsNullOrEmpty(key)) return fallback;
        var localized = _s.Get(key);
        return string.IsNullOrWhiteSpace(localized) || string.Equals(localized, key, StringComparison.Ordinal)
            ? fallback
            : localized;
    }
}
