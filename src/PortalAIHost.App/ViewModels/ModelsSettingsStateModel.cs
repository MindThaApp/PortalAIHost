namespace PortalAIHost.App.ViewModels;

/// <summary>Explicit state model for the Models &amp; Storage settings panel.</summary>
public enum ModelsSettingsState
{
    HostUnavailable,
    MovingModels,
    MovePending,
    MediaEncoderUnavailable,
    Ready,
}

public enum ModelsSettingsPrimaryAction
{
    None,
    Reconnect,
    CancelMove,
    MoveModels,
}

public sealed record ModelsSettingsStatus(
    ModelsSettingsState State,
    string StatusKey,
    string DefaultStatusText,
    ModelsSettingsPrimaryAction PrimaryAction,
    string PrimaryActionKey,
    string DefaultPrimaryActionLabel,
    bool ShowStatusBar,
    bool FolderInputEnabled,
    string FolderDisabledReasonKey,
    string DefaultFolderDisabledReason,
    bool MoveButtonEnabled,
    string MoveDisabledReasonKey,
    string DefaultMoveDisabledReason,
    bool CancelMoveVisible,
    bool WatchedFoldersEnabled,
    string WatchedFoldersDisabledReasonKey,
    string DefaultWatchedFoldersDisabledReason,
    bool MediaControlsEnabled,
    string MediaDisabledReasonKey,
    string DefaultMediaDisabledReason,
    bool MusicClearEnabled,
    string MusicClearDisabledReasonKey,
    string DefaultMusicClearDisabledReason,
    bool RestoreDefaultsEnabled,
    string RestoreDisabledReasonKey,
    string DefaultRestoreDisabledReason);

public static class ModelsSettingsStateModel
{
    private const string HostUnavailableReasonKey = "SettingsModels_Disabled_HostUnavailable";
    private const string HostUnavailableReasonDefault = "Start the host service to change model storage settings.";
    private const string MovingReasonKey = "SettingsModels_Disabled_Moving";
    private const string MovingReasonDefault = "Wait for the current model move to finish or cancel it first.";
    private const string NoMediaEncoderReasonKey = "SettingsModels_Disabled_NoMediaEncoder";
    private const string NoMediaEncoderReasonDefault = "No media encoder was found on this PC.";

    public static ModelsSettingsStatus Evaluate(
        bool hostAvailable,
        bool movingModels,
        bool moveOfferVisible,
        bool mediaAvailable)
    {
        if (!hostAvailable)
        {
            return new ModelsSettingsStatus(
                State: ModelsSettingsState.HostUnavailable,
                StatusKey: "SettingsModels_State_HostUnavailable",
                DefaultStatusText: "Host service is unavailable. Start the host to change model storage, watched folders, and video output settings.",
                PrimaryAction: ModelsSettingsPrimaryAction.Reconnect,
                PrimaryActionKey: "SettingsModels_Action_Reconnect",
                DefaultPrimaryActionLabel: "Retry",
                ShowStatusBar: true,
                FolderInputEnabled: false,
                FolderDisabledReasonKey: HostUnavailableReasonKey,
                DefaultFolderDisabledReason: HostUnavailableReasonDefault,
                MoveButtonEnabled: false,
                MoveDisabledReasonKey: HostUnavailableReasonKey,
                DefaultMoveDisabledReason: HostUnavailableReasonDefault,
                CancelMoveVisible: false,
                WatchedFoldersEnabled: false,
                WatchedFoldersDisabledReasonKey: HostUnavailableReasonKey,
                DefaultWatchedFoldersDisabledReason: HostUnavailableReasonDefault,
                MediaControlsEnabled: false,
                MediaDisabledReasonKey: HostUnavailableReasonKey,
                DefaultMediaDisabledReason: HostUnavailableReasonDefault,
                MusicClearEnabled: false,
                MusicClearDisabledReasonKey: HostUnavailableReasonKey,
                DefaultMusicClearDisabledReason: HostUnavailableReasonDefault,
                RestoreDefaultsEnabled: false,
                RestoreDisabledReasonKey: HostUnavailableReasonKey,
                DefaultRestoreDisabledReason: HostUnavailableReasonDefault);
        }

        if (movingModels)
        {
            return new ModelsSettingsStatus(
                State: ModelsSettingsState.MovingModels,
                StatusKey: "SettingsModels_State_Moving",
                DefaultStatusText: "Moving model files to the new folder. Storage changes are paused until the move finishes or is cancelled.",
                PrimaryAction: ModelsSettingsPrimaryAction.CancelMove,
                PrimaryActionKey: "SettingsModels_Action_CancelMove",
                DefaultPrimaryActionLabel: "Cancel move",
                ShowStatusBar: true,
                FolderInputEnabled: false,
                FolderDisabledReasonKey: MovingReasonKey,
                DefaultFolderDisabledReason: MovingReasonDefault,
                MoveButtonEnabled: false,
                MoveDisabledReasonKey: MovingReasonKey,
                DefaultMoveDisabledReason: MovingReasonDefault,
                CancelMoveVisible: true,
                WatchedFoldersEnabled: false,
                WatchedFoldersDisabledReasonKey: MovingReasonKey,
                DefaultWatchedFoldersDisabledReason: MovingReasonDefault,
                MediaControlsEnabled: mediaAvailable,
                MediaDisabledReasonKey: mediaAvailable ? "" : NoMediaEncoderReasonKey,
                DefaultMediaDisabledReason: mediaAvailable ? "" : NoMediaEncoderReasonDefault,
                MusicClearEnabled: true,
                MusicClearDisabledReasonKey: "",
                DefaultMusicClearDisabledReason: "",
                RestoreDefaultsEnabled: false,
                RestoreDisabledReasonKey: MovingReasonKey,
                DefaultRestoreDisabledReason: MovingReasonDefault);
        }

        if (moveOfferVisible)
        {
            return new ModelsSettingsStatus(
                State: ModelsSettingsState.MovePending,
                StatusKey: "SettingsModels_State_MovePending",
                DefaultStatusText: "New models folder saved. Move existing models to the new folder or keep them where they are.",
                PrimaryAction: ModelsSettingsPrimaryAction.MoveModels,
                PrimaryActionKey: "SettingsModels_Action_MoveModels",
                DefaultPrimaryActionLabel: "Move models",
                ShowStatusBar: true,
                FolderInputEnabled: true,
                FolderDisabledReasonKey: "",
                DefaultFolderDisabledReason: "",
                MoveButtonEnabled: true,
                MoveDisabledReasonKey: "",
                DefaultMoveDisabledReason: "",
                CancelMoveVisible: false,
                WatchedFoldersEnabled: true,
                WatchedFoldersDisabledReasonKey: "",
                DefaultWatchedFoldersDisabledReason: "",
                MediaControlsEnabled: mediaAvailable,
                MediaDisabledReasonKey: mediaAvailable ? "" : NoMediaEncoderReasonKey,
                DefaultMediaDisabledReason: mediaAvailable ? "" : NoMediaEncoderReasonDefault,
                MusicClearEnabled: true,
                MusicClearDisabledReasonKey: "",
                DefaultMusicClearDisabledReason: "",
                RestoreDefaultsEnabled: true,
                RestoreDisabledReasonKey: "",
                DefaultRestoreDisabledReason: "");
        }

        if (!mediaAvailable)
        {
            return new ModelsSettingsStatus(
                State: ModelsSettingsState.MediaEncoderUnavailable,
                StatusKey: "SettingsModels_State_NoMediaEncoder",
                DefaultStatusText: "Model storage is ready. Video output settings are unavailable because no media encoder was found.",
                PrimaryAction: ModelsSettingsPrimaryAction.None,
                PrimaryActionKey: "",
                DefaultPrimaryActionLabel: "",
                ShowStatusBar: true,
                FolderInputEnabled: true,
                FolderDisabledReasonKey: "",
                DefaultFolderDisabledReason: "",
                MoveButtonEnabled: false,
                MoveDisabledReasonKey: "",
                DefaultMoveDisabledReason: "",
                CancelMoveVisible: false,
                WatchedFoldersEnabled: true,
                WatchedFoldersDisabledReasonKey: "",
                DefaultWatchedFoldersDisabledReason: "",
                MediaControlsEnabled: false,
                MediaDisabledReasonKey: NoMediaEncoderReasonKey,
                DefaultMediaDisabledReason: NoMediaEncoderReasonDefault,
                MusicClearEnabled: true,
                MusicClearDisabledReasonKey: "",
                DefaultMusicClearDisabledReason: "",
                RestoreDefaultsEnabled: true,
                RestoreDisabledReasonKey: "",
                DefaultRestoreDisabledReason: "");
        }

        return new ModelsSettingsStatus(
            State: ModelsSettingsState.Ready,
            StatusKey: "SettingsModels_State_Ready",
            DefaultStatusText: "Model storage, watched folders, and video output are ready.",
            PrimaryAction: ModelsSettingsPrimaryAction.None,
            PrimaryActionKey: "",
            DefaultPrimaryActionLabel: "",
            ShowStatusBar: false,
            FolderInputEnabled: true,
            FolderDisabledReasonKey: "",
            DefaultFolderDisabledReason: "",
            MoveButtonEnabled: false,
            MoveDisabledReasonKey: "",
            DefaultMoveDisabledReason: "",
            CancelMoveVisible: false,
            WatchedFoldersEnabled: true,
            WatchedFoldersDisabledReasonKey: "",
            DefaultWatchedFoldersDisabledReason: "",
            MediaControlsEnabled: true,
            MediaDisabledReasonKey: "",
            DefaultMediaDisabledReason: "",
            MusicClearEnabled: true,
            MusicClearDisabledReasonKey: "",
            DefaultMusicClearDisabledReason: "",
            RestoreDefaultsEnabled: true,
            RestoreDisabledReasonKey: "",
            DefaultRestoreDisabledReason: "");
    }
}
