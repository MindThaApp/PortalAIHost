namespace PortalAIHost.App.ViewModels;

/// <summary>
/// Explicit state model for the Home page.
/// Each state names the real cause, exposes at most one primary action, and determines
/// which cards and controls are valid in that state.
/// </summary>
public enum HomePageState
{
    HostStarting,
    HostStopped,
    ClientMode,
    NeedsModelLoadingCatalogue,
    NeedsModelCatalogueUnavailable,
    NeedsModelReadyToDownload,
    NeedsModelNoRecommendation,
    Ready,
}

public enum HomePrimaryAction
{
    None,
    StartHost,
    RetryCatalogue,
    DownloadRecommended,
    OpenModels,
    TryIt,
}

public sealed record HomePageStatus(
    HomePageState State,
    string StatusKey,
    string DefaultStatusText,
    HomePrimaryAction PrimaryAction,
    bool ShowNoHostCard,
    bool CanStartHost,
    bool ShowClientLinkCard,
    bool ShowOnboardingCard,
    bool ShowInstalledCard,
    bool CanTryIt,
    bool CanRetryCatalogue,
    bool CanDownloadRecommended);

public static class HomeStateModel
{
    public static HomePageStatus Evaluate(
        bool hostConnected,
        bool hostStarting,
        bool hideLocalModel,
        bool hasInstalledChatModel,
        bool loadingCatalogue,
        bool catalogueUnavailable,
        bool hasRecommendation)
    {
        if (!hostConnected)
        {
            if (hostStarting)
            {
                return new HomePageStatus(
                    HomePageState.HostStarting,
                    "Home_State_HostStarting",
                    "Starting the local AI host.",
                    HomePrimaryAction.None,
                    ShowNoHostCard: true,
                    CanStartHost: false,
                    ShowClientLinkCard: false,
                    ShowOnboardingCard: false,
                    ShowInstalledCard: false,
                    CanTryIt: false,
                    CanRetryCatalogue: false,
                    CanDownloadRecommended: false);
            }

            return new HomePageStatus(
                HomePageState.HostStopped,
                "Home_State_HostStopped",
                "The local AI host is not running.",
                HomePrimaryAction.StartHost,
                ShowNoHostCard: true,
                CanStartHost: true,
                ShowClientLinkCard: false,
                ShowOnboardingCard: false,
                ShowInstalledCard: false,
                CanTryIt: false,
                CanRetryCatalogue: false,
                CanDownloadRecommended: false);
        }

        if (hideLocalModel)
        {
            return new HomePageStatus(
                HomePageState.ClientMode,
                "Home_State_ClientMode",
                "Connected to your home PC.",
                HomePrimaryAction.None,
                ShowNoHostCard: false,
                CanStartHost: false,
                ShowClientLinkCard: true,
                ShowOnboardingCard: false,
                ShowInstalledCard: false,
                CanTryIt: false,
                CanRetryCatalogue: false,
                CanDownloadRecommended: false);
        }

        if (hasInstalledChatModel)
        {
            return new HomePageStatus(
                HomePageState.Ready,
                "Home_State_Ready",
                "The local AI host is running and ready.",
                HomePrimaryAction.TryIt,
                ShowNoHostCard: false,
                CanStartHost: false,
                ShowClientLinkCard: false,
                ShowOnboardingCard: false,
                ShowInstalledCard: true,
                CanTryIt: true,
                CanRetryCatalogue: false,
                CanDownloadRecommended: false);
        }

        if (loadingCatalogue)
        {
            return new HomePageStatus(
                HomePageState.NeedsModelLoadingCatalogue,
                "Home_State_LoadingCatalogue",
                "Checking available models for this PC.",
                HomePrimaryAction.None,
                ShowNoHostCard: false,
                CanStartHost: false,
                ShowClientLinkCard: false,
                ShowOnboardingCard: true,
                ShowInstalledCard: false,
                CanTryIt: false,
                CanRetryCatalogue: false,
                CanDownloadRecommended: false);
        }

        if (catalogueUnavailable)
        {
            return new HomePageStatus(
                HomePageState.NeedsModelCatalogueUnavailable,
                "Home_State_CatalogueUnavailable",
                "Could not reach the model catalogue.",
                HomePrimaryAction.RetryCatalogue,
                ShowNoHostCard: false,
                CanStartHost: false,
                ShowClientLinkCard: false,
                ShowOnboardingCard: true,
                ShowInstalledCard: false,
                CanTryIt: false,
                CanRetryCatalogue: true,
                CanDownloadRecommended: false);
        }

        if (hasRecommendation)
        {
            return new HomePageStatus(
                HomePageState.NeedsModelReadyToDownload,
                "Home_State_ReadyToDownload",
                "No chat model is installed yet. Download the recommended model to get started.",
                HomePrimaryAction.DownloadRecommended,
                ShowNoHostCard: false,
                CanStartHost: false,
                ShowClientLinkCard: false,
                ShowOnboardingCard: true,
                ShowInstalledCard: false,
                CanTryIt: false,
                CanRetryCatalogue: false,
                CanDownloadRecommended: true);
        }

        return new HomePageStatus(
            HomePageState.NeedsModelNoRecommendation,
            "Home_State_NoRecommendation",
            "No recommended model fits this PC automatically. Browse Models to choose one.",
            HomePrimaryAction.OpenModels,
            ShowNoHostCard: false,
            CanStartHost: false,
            ShowClientLinkCard: false,
            ShowOnboardingCard: true,
            ShowInstalledCard: false,
            CanTryIt: false,
            CanRetryCatalogue: false,
            CanDownloadRecommended: false);
    }
}
