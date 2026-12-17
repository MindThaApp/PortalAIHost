namespace PortalAIHost.App.ViewModels;

/// <summary>Explicit state model for the Models page so every state has an honest status and valid controls.</summary>
public enum ModelsPageState
{
    Loading,
    HostUnavailable,
    Error,
    CatalogueUnavailableEmpty,
    CatalogueUnavailableWithInstalled,
    Empty,
    Ready,
}

/// <summary>Single primary action offered for the current Models page state.</summary>
public enum ModelsPrimaryAction
{
    None,
    Retry,
}

public sealed record ModelsStateView(
    ModelsPageState State,
    string StatusKey,
    string DefaultStatusText,
    ModelsPrimaryAction PrimaryAction,
    string? PrimaryActionKey,
    string? DefaultPrimaryActionText,
    bool ShowStatusBar,
    bool IsStatusError,
    bool ShowStorageCard,
    bool ShowProfilesExpander,
    bool ShowBrowseControls,
    bool ShowMoreHeader)
{
    public bool CanRetry => PrimaryAction == ModelsPrimaryAction.Retry;
}

public static class ModelsStateModel
{
    public static ModelsStateView Evaluate(
        bool isLoading,
        bool hostUnavailable,
        string? errorMessage,
        bool catalogueUnavailable,
        int installedCount,
        int catalogueCount,
        bool hasProfiles)
    {
        var safeInstalled = Math.Max(0, installedCount);
        var safeCatalogue = Math.Max(0, catalogueCount);
        var totalModels = safeInstalled + safeCatalogue;

        if (isLoading)
        {
            return new ModelsStateView(
                ModelsPageState.Loading,
                "ModelsState_Loading",
                "Loading models...",
                ModelsPrimaryAction.None,
                PrimaryActionKey: null,
                DefaultPrimaryActionText: null,
                ShowStatusBar: true,
                IsStatusError: false,
                ShowStorageCard: false,
                ShowProfilesExpander: false,
                ShowBrowseControls: false,
                ShowMoreHeader: false);
        }

        if (hostUnavailable)
        {
            return new ModelsStateView(
                ModelsPageState.HostUnavailable,
                "ModelsState_HostUnavailable",
                "AI Host is not running. Start the host, then try again.",
                ModelsPrimaryAction.Retry,
                PrimaryActionKey: "ModelsState_Retry",
                DefaultPrimaryActionText: "Try again",
                ShowStatusBar: true,
                IsStatusError: true,
                ShowStorageCard: false,
                ShowProfilesExpander: false,
                ShowBrowseControls: false,
                ShowMoreHeader: false);
        }

        if (!string.IsNullOrWhiteSpace(errorMessage))
        {
            return new ModelsStateView(
                ModelsPageState.Error,
                "ModelsState_Error",
                errorMessage.Trim(),
                ModelsPrimaryAction.Retry,
                PrimaryActionKey: "ModelsState_Retry",
                DefaultPrimaryActionText: "Try again",
                ShowStatusBar: true,
                IsStatusError: true,
                ShowStorageCard: totalModels > 0,
                ShowProfilesExpander: hasProfiles && totalModels > 0,
                ShowBrowseControls: totalModels > 0,
                ShowMoreHeader: safeCatalogue > 0);
        }

        if (catalogueUnavailable)
        {
            if (safeInstalled == 0)
            {
                return new ModelsStateView(
                    ModelsPageState.CatalogueUnavailableEmpty,
                    "ModelsState_CatalogueUnavailableEmpty",
                    "The model catalogue could not be reached and no models are installed yet. Check your connection and try again, or add a local model file.",
                    ModelsPrimaryAction.Retry,
                    PrimaryActionKey: "ModelsState_Retry",
                    DefaultPrimaryActionText: "Try again",
                    ShowStatusBar: true,
                    IsStatusError: true,
                    ShowStorageCard: true,
                    ShowProfilesExpander: false,
                    ShowBrowseControls: false,
                    ShowMoreHeader: false);
            }

            return new ModelsStateView(
                ModelsPageState.CatalogueUnavailableWithInstalled,
                "ModelsState_CatalogueUnavailableWithInstalled",
                "The model catalogue could not be reached. Showing your installed models only.",
                ModelsPrimaryAction.Retry,
                PrimaryActionKey: "ModelsState_Retry",
                DefaultPrimaryActionText: "Try again",
                ShowStatusBar: true,
                IsStatusError: false,
                ShowStorageCard: true,
                ShowProfilesExpander: hasProfiles,
                ShowBrowseControls: true,
                ShowMoreHeader: false);
        }

        if (totalModels == 0)
        {
            return new ModelsStateView(
                ModelsPageState.Empty,
                "ModelsState_Empty",
                "No models are available yet. Refresh the catalogue or add your own model file.",
                ModelsPrimaryAction.Retry,
                PrimaryActionKey: "ModelsState_Retry",
                DefaultPrimaryActionText: "Try again",
                ShowStatusBar: true,
                IsStatusError: false,
                ShowStorageCard: true,
                ShowProfilesExpander: false,
                ShowBrowseControls: false,
                ShowMoreHeader: false);
        }

        return new ModelsStateView(
            ModelsPageState.Ready,
            "ModelsState_Ready",
            "Models are ready.",
            ModelsPrimaryAction.None,
            PrimaryActionKey: null,
            DefaultPrimaryActionText: null,
            ShowStatusBar: false,
            IsStatusError: false,
            ShowStorageCard: true,
            ShowProfilesExpander: hasProfiles,
            ShowBrowseControls: true,
            ShowMoreHeader: safeCatalogue > 0);
    }
}
