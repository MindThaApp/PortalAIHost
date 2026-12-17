using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

public sealed class ModelsSettingsStateModelTests
{
    [Fact]
    public void AllFiveStates_HaveDistinctStatusKeysAndTexts()
    {
        var hostOff = ModelsSettingsStateModel.Evaluate(hostAvailable: false, movingModels: false, moveOfferVisible: false, mediaAvailable: true);
        var moving = ModelsSettingsStateModel.Evaluate(hostAvailable: true, movingModels: true, moveOfferVisible: true, mediaAvailable: true);
        var pending = ModelsSettingsStateModel.Evaluate(hostAvailable: true, movingModels: false, moveOfferVisible: true, mediaAvailable: true);
        var noMedia = ModelsSettingsStateModel.Evaluate(hostAvailable: true, movingModels: false, moveOfferVisible: false, mediaAvailable: false);
        var ready = ModelsSettingsStateModel.Evaluate(hostAvailable: true, movingModels: false, moveOfferVisible: false, mediaAvailable: true);

        Assert.Equal(ModelsSettingsState.HostUnavailable, hostOff.State);
        Assert.Equal(ModelsSettingsState.MovingModels, moving.State);
        Assert.Equal(ModelsSettingsState.MovePending, pending.State);
        Assert.Equal(ModelsSettingsState.MediaEncoderUnavailable, noMedia.State);
        Assert.Equal(ModelsSettingsState.Ready, ready.State);

        var keys = new[] { hostOff.StatusKey, moving.StatusKey, pending.StatusKey, noMedia.StatusKey, ready.StatusKey };
        Assert.Equal(5, keys.Distinct(StringComparer.Ordinal).Count());

        var texts = new[] { hostOff.DefaultStatusText, moving.DefaultStatusText, pending.DefaultStatusText, noMedia.DefaultStatusText, ready.DefaultStatusText };
        Assert.Equal(5, texts.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void HostUnavailable_DisablesAllControlsWithReasonsAndOffersReconnect()
    {
        var s = ModelsSettingsStateModel.Evaluate(hostAvailable: false, movingModels: true, moveOfferVisible: true, mediaAvailable: true);

        Assert.Equal(ModelsSettingsState.HostUnavailable, s.State);
        Assert.True(s.ShowStatusBar);
        Assert.Equal(ModelsSettingsPrimaryAction.Reconnect, s.PrimaryAction);
        Assert.False(string.IsNullOrWhiteSpace(s.DefaultPrimaryActionLabel));

        Assert.False(s.FolderInputEnabled);
        Assert.False(string.IsNullOrWhiteSpace(s.DefaultFolderDisabledReason));
        Assert.False(s.MoveButtonEnabled);
        Assert.False(string.IsNullOrWhiteSpace(s.DefaultMoveDisabledReason));
        Assert.False(s.CancelMoveVisible);
        Assert.False(s.WatchedFoldersEnabled);
        Assert.False(string.IsNullOrWhiteSpace(s.DefaultWatchedFoldersDisabledReason));
        Assert.False(s.MediaControlsEnabled);
        Assert.False(string.IsNullOrWhiteSpace(s.DefaultMediaDisabledReason));
        Assert.False(s.MusicClearEnabled);
        Assert.False(string.IsNullOrWhiteSpace(s.DefaultMusicClearDisabledReason));
        Assert.False(s.RestoreDefaultsEnabled);
        Assert.False(string.IsNullOrWhiteSpace(s.DefaultRestoreDisabledReason));
    }

    [Fact]
    public void MovingModels_DisablesStorageChangesAndOffersCancelMove()
    {
        var s = ModelsSettingsStateModel.Evaluate(hostAvailable: true, movingModels: true, moveOfferVisible: true, mediaAvailable: false);

        Assert.Equal(ModelsSettingsState.MovingModels, s.State);
        Assert.True(s.ShowStatusBar);
        Assert.Equal(ModelsSettingsPrimaryAction.CancelMove, s.PrimaryAction);
        Assert.True(s.CancelMoveVisible);

        Assert.False(s.FolderInputEnabled);
        Assert.False(string.IsNullOrWhiteSpace(s.DefaultFolderDisabledReason));
        Assert.False(s.MoveButtonEnabled);
        Assert.False(s.WatchedFoldersEnabled);
        Assert.False(s.RestoreDefaultsEnabled);
        Assert.False(s.MediaControlsEnabled);
        Assert.False(string.IsNullOrWhiteSpace(s.DefaultMediaDisabledReason));
        Assert.True(s.MusicClearEnabled);
    }

    [Fact]
    public void MovePending_EnablesMoveActionAndStorageControls()
    {
        var s = ModelsSettingsStateModel.Evaluate(hostAvailable: true, movingModels: false, moveOfferVisible: true, mediaAvailable: true);

        Assert.Equal(ModelsSettingsState.MovePending, s.State);
        Assert.True(s.ShowStatusBar);
        Assert.Equal(ModelsSettingsPrimaryAction.MoveModels, s.PrimaryAction);
        Assert.True(s.FolderInputEnabled);
        Assert.True(s.MoveButtonEnabled);
        Assert.False(s.CancelMoveVisible);
        Assert.True(s.WatchedFoldersEnabled);
        Assert.True(s.MediaControlsEnabled);
        Assert.True(s.MusicClearEnabled);
        Assert.True(s.RestoreDefaultsEnabled);
    }

    [Fact]
    public void MediaEncoderUnavailable_KeepsStorageReadyAndExplainsDisabledMedia()
    {
        var s = ModelsSettingsStateModel.Evaluate(hostAvailable: true, movingModels: false, moveOfferVisible: false, mediaAvailable: false);

        Assert.Equal(ModelsSettingsState.MediaEncoderUnavailable, s.State);
        Assert.True(s.ShowStatusBar);
        Assert.Equal(ModelsSettingsPrimaryAction.None, s.PrimaryAction);
        Assert.True(s.FolderInputEnabled);
        Assert.True(s.WatchedFoldersEnabled);
        Assert.False(s.MediaControlsEnabled);
        Assert.False(string.IsNullOrWhiteSpace(s.DefaultMediaDisabledReason));
        Assert.True(s.MusicClearEnabled);
        Assert.True(s.RestoreDefaultsEnabled);
    }

    [Fact]
    public void Ready_HidesStatusBarAndEnablesAllControlsWithoutDisabledReasons()
    {
        var s = ModelsSettingsStateModel.Evaluate(hostAvailable: true, movingModels: false, moveOfferVisible: false, mediaAvailable: true);

        Assert.Equal(ModelsSettingsState.Ready, s.State);
        Assert.False(s.ShowStatusBar);
        Assert.Equal(ModelsSettingsPrimaryAction.None, s.PrimaryAction);
        Assert.True(s.FolderInputEnabled);
        Assert.Equal("", s.DefaultFolderDisabledReason);
        Assert.True(s.WatchedFoldersEnabled);
        Assert.Equal("", s.DefaultWatchedFoldersDisabledReason);
        Assert.True(s.MediaControlsEnabled);
        Assert.Equal("", s.DefaultMediaDisabledReason);
        Assert.True(s.MusicClearEnabled);
        Assert.Equal("", s.DefaultMusicClearDisabledReason);
        Assert.True(s.RestoreDefaultsEnabled);
        Assert.Equal("", s.DefaultRestoreDisabledReason);
    }
}
