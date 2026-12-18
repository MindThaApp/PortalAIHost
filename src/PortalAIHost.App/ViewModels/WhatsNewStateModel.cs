namespace PortalAIHost.App.ViewModels;

/// <summary>Explicit state model for the What's New page.</summary>
public enum WhatsNewState
{
    Empty,
    NavigationUnavailable,
    StoreBuild,
    Ready,
}

public enum WhatsNewPrimaryAction
{
    None,
    GoHome,
}

public sealed record WhatsNewStatus(
    WhatsNewState State,
    string StatusKey,
    string DefaultStatusText,
    WhatsNewPrimaryAction PrimaryAction,
    string PrimaryActionKey,
    string DefaultPrimaryActionLabel,
    bool ShowStatusBar,
    bool ShowCards,
    bool ShowMeLinksEnabled,
    string ShowMeDisabledReasonKey,
    string DefaultShowMeDisabledReason,
    bool DoneEnabled,
    string DoneDisabledReasonKey,
    string DefaultDoneDisabledReason);

public static class WhatsNewStateModel
{
    private const string NoHighlightsReasonKey = "WhatsNew_Disabled_NoHighlights";
    private const string NoHighlightsReasonDefault = "There are no release highlights to open for this build.";
    private const string NavigationUnavailableReasonKey = "WhatsNew_Disabled_NavigationUnavailable";
    private const string NavigationUnavailableReasonDefault = "Page navigation is currently unavailable.";

    public static WhatsNewStatus Evaluate(
        int cardCount,
        bool isStoreBuild,
        bool navigationAvailable)
    {
        if (cardCount <= 0)
        {
            return new WhatsNewStatus(
                State: WhatsNewState.Empty,
                StatusKey: "WhatsNew_State_Empty",
                DefaultStatusText: "No release highlights are available for this build yet.",
                PrimaryAction: navigationAvailable ? WhatsNewPrimaryAction.GoHome : WhatsNewPrimaryAction.None,
                PrimaryActionKey: navigationAvailable ? "WhatsNew_Action_GoHome" : "",
                DefaultPrimaryActionLabel: navigationAvailable ? "Go to Home" : "",
                ShowStatusBar: true,
                ShowCards: false,
                ShowMeLinksEnabled: false,
                ShowMeDisabledReasonKey: NoHighlightsReasonKey,
                DefaultShowMeDisabledReason: NoHighlightsReasonDefault,
                DoneEnabled: navigationAvailable,
                DoneDisabledReasonKey: navigationAvailable ? "" : NavigationUnavailableReasonKey,
                DefaultDoneDisabledReason: navigationAvailable ? "" : NavigationUnavailableReasonDefault);
        }

        if (!navigationAvailable)
        {
            return new WhatsNewStatus(
                State: WhatsNewState.NavigationUnavailable,
                StatusKey: "WhatsNew_State_NavigationUnavailable",
                DefaultStatusText: "Page navigation is not available right now. You can still read the highlights below.",
                PrimaryAction: WhatsNewPrimaryAction.None,
                PrimaryActionKey: "",
                DefaultPrimaryActionLabel: "",
                ShowStatusBar: true,
                ShowCards: true,
                ShowMeLinksEnabled: false,
                ShowMeDisabledReasonKey: NavigationUnavailableReasonKey,
                DefaultShowMeDisabledReason: NavigationUnavailableReasonDefault,
                DoneEnabled: false,
                DoneDisabledReasonKey: NavigationUnavailableReasonKey,
                DefaultDoneDisabledReason: NavigationUnavailableReasonDefault);
        }

        if (isStoreBuild)
        {
            return new WhatsNewStatus(
                State: WhatsNewState.StoreBuild,
                StatusKey: "WhatsNew_State_StoreBuild",
                DefaultStatusText: "Showing release highlights for the Microsoft Store build.",
                PrimaryAction: WhatsNewPrimaryAction.GoHome,
                PrimaryActionKey: "WhatsNew_Action_Done",
                DefaultPrimaryActionLabel: "Done",
                ShowStatusBar: true,
                ShowCards: true,
                ShowMeLinksEnabled: true,
                ShowMeDisabledReasonKey: "",
                DefaultShowMeDisabledReason: "",
                DoneEnabled: true,
                DoneDisabledReasonKey: "",
                DefaultDoneDisabledReason: "");
        }

        return new WhatsNewStatus(
            State: WhatsNewState.Ready,
            StatusKey: "WhatsNew_State_Ready",
            DefaultStatusText: "Release highlights are ready.",
            PrimaryAction: WhatsNewPrimaryAction.GoHome,
            PrimaryActionKey: "WhatsNew_Action_Done",
            DefaultPrimaryActionLabel: "Done",
            ShowStatusBar: false,
            ShowCards: true,
            ShowMeLinksEnabled: true,
            ShowMeDisabledReasonKey: "",
            DefaultShowMeDisabledReason: "",
            DoneEnabled: true,
            DoneDisabledReasonKey: "",
            DefaultDoneDisabledReason: "");
    }
}
