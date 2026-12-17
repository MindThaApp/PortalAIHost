namespace PortalAIHost.App.ViewModels;

/// <summary>Explicit state model for the About page.</summary>
public enum AboutState
{
    ClipboardBusy,
    DataFolderMissing,
    PortableMode,
    Ready,
}

public enum AboutPrimaryAction
{
    None,
    RetryCopy,
    Refresh,
    OpenDataFolder,
}

public sealed record AboutStatus(
    AboutState State,
    string StatusKey,
    string DefaultStatusText,
    AboutPrimaryAction PrimaryAction,
    string PrimaryActionKey,
    string DefaultPrimaryActionLabel,
    bool ShowStatusBar,
    bool CopyVersionEnabled,
    bool DataFolderEnabled,
    string DataFolderDisabledReasonKey,
    string DefaultDataFolderDisabledReason);

public static class AboutStateModel
{
    private const string DataFolderMissingReasonKey = "About_Disabled_DataFolderMissing";
    private const string DataFolderMissingReasonDefault = "The app data folder does not exist yet.";

    public static AboutStatus Evaluate(
        bool dataFolderExists,
        bool isPortableMode,
        bool copyFailed)
    {
        if (copyFailed)
        {
            return new AboutStatus(
                State: AboutState.ClipboardBusy,
                StatusKey: "About_State_ClipboardBusy",
                DefaultStatusText: "Clipboard is busy. Select the version text below, or try copying again.",
                PrimaryAction: AboutPrimaryAction.RetryCopy,
                PrimaryActionKey: "About_Action_RetryCopy",
                DefaultPrimaryActionLabel: "Try again",
                ShowStatusBar: true,
                CopyVersionEnabled: true,
                DataFolderEnabled: dataFolderExists,
                DataFolderDisabledReasonKey: dataFolderExists ? "" : DataFolderMissingReasonKey,
                DefaultDataFolderDisabledReason: dataFolderExists ? "" : DataFolderMissingReasonDefault);
        }

        if (!dataFolderExists)
        {
            return new AboutStatus(
                State: AboutState.DataFolderMissing,
                StatusKey: "About_State_DataFolderMissing",
                DefaultStatusText: "The app data folder has not been created yet. It appears after you save settings or download a model.",
                PrimaryAction: AboutPrimaryAction.Refresh,
                PrimaryActionKey: "About_Action_Refresh",
                DefaultPrimaryActionLabel: "Refresh",
                ShowStatusBar: true,
                CopyVersionEnabled: true,
                DataFolderEnabled: false,
                DataFolderDisabledReasonKey: DataFolderMissingReasonKey,
                DefaultDataFolderDisabledReason: DataFolderMissingReasonDefault);
        }

        if (isPortableMode)
        {
            return new AboutStatus(
                State: AboutState.PortableMode,
                StatusKey: "About_State_PortableMode",
                DefaultStatusText: "Running in portable mode. Data is stored next to the app.",
                PrimaryAction: AboutPrimaryAction.OpenDataFolder,
                PrimaryActionKey: "About_Action_OpenDataFolder",
                DefaultPrimaryActionLabel: "Open folder",
                ShowStatusBar: true,
                CopyVersionEnabled: true,
                DataFolderEnabled: true,
                DataFolderDisabledReasonKey: "",
                DefaultDataFolderDisabledReason: "");
        }

        return new AboutStatus(
            State: AboutState.Ready,
            StatusKey: "About_State_Ready",
            DefaultStatusText: "Portal AI Host is ready.",
            PrimaryAction: AboutPrimaryAction.None,
            PrimaryActionKey: "",
            DefaultPrimaryActionLabel: "",
            ShowStatusBar: false,
            CopyVersionEnabled: true,
            DataFolderEnabled: true,
            DataFolderDisabledReasonKey: "",
            DefaultDataFolderDisabledReason: "");
    }
}
