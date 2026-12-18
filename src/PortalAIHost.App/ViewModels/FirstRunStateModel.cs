namespace PortalAIHost.App.ViewModels;

/// <summary>
/// Explicit state model for the first-run welcome flow.
/// Each state names the real cause, exposes at most one primary action, and determines
/// which navigation and setup controls are valid in that state.
/// </summary>
public enum FirstRunState
{
    HostUnavailable,
    CheckingHardware,
    Welcome,
    ModelOffer,
    NoModelFits,
    Downloading,
    DownloadFailed,
    DownloadComplete,
    ReadyToFinishLater,
    ReadyToFinish,
}

public enum FirstRunPrimaryAction
{
    None,
    Next,
    StartRecommended,
    DownloadModel,
    RetryDownload,
    UseHomePc,
    Finish,
    Skip,
}

public sealed record FirstRunStatus(
    FirstRunState State,
    string StatusKey,
    string DefaultStatusText,
    FirstRunPrimaryAction PrimaryAction,
    bool CanGoBack,
    bool CanGoNext,
    bool CanFinish,
    bool CanSkip,
    bool CanStartRecommended,
    bool CanDownload,
    bool CanRetryDownload,
    bool CanChooseLater,
    bool CanUseHomePc,
    bool ShowOffer,
    bool ShowNoModel,
    bool ShowProgress,
    bool ShowLaterNote);

public static class FirstRunStateModel
{
    public static FirstRunStatus Evaluate(
        int step,
        bool checking,
        bool hasError,
        bool hasModel,
        bool downloadStarted,
        bool downloadDone,
        bool downloadFailed,
        bool choseLater)
    {
        var clampedStep = Math.Clamp(step, FirstRunViewModel.StepWelcome, FirstRunViewModel.StepWhere);
        var canGoBack = clampedStep > FirstRunViewModel.StepWelcome;
        var isLast = clampedStep == FirstRunViewModel.StepWhere;
        var showLaterNote = choseLater && !downloadStarted;

        if (downloadFailed)
        {
            return new FirstRunStatus(
                FirstRunState.DownloadFailed,
                "FirstRun_State_DownloadFailed",
                "The model download failed.",
                FirstRunPrimaryAction.RetryDownload,
                CanGoBack: canGoBack,
                CanGoNext: !isLast,
                CanFinish: isLast,
                CanSkip: true,
                CanStartRecommended: false,
                CanDownload: false,
                CanRetryDownload: true,
                CanChooseLater: !isLast,
                CanUseHomePc: true,
                ShowOffer: false,
                ShowNoModel: false,
                ShowProgress: true,
                ShowLaterNote: false);
        }

        if (hasError)
        {
            return new FirstRunStatus(
                FirstRunState.HostUnavailable,
                "FirstRun_State_HostUnavailable",
                "The local host is not running.",
                FirstRunPrimaryAction.Skip,
                CanGoBack: canGoBack,
                CanGoNext: false,
                CanFinish: false,
                CanSkip: true,
                CanStartRecommended: false,
                CanDownload: false,
                CanRetryDownload: false,
                CanChooseLater: false,
                CanUseHomePc: true,
                ShowOffer: false,
                ShowNoModel: false,
                ShowProgress: false,
                ShowLaterNote: false);
        }

        if (checking)
        {
            return new FirstRunStatus(
                FirstRunState.CheckingHardware,
                "FirstRun_State_CheckingHardware",
                "Checking your PC hardware and available models.",
                FirstRunPrimaryAction.None,
                CanGoBack: canGoBack,
                CanGoNext: !isLast,
                CanFinish: false,
                CanSkip: true,
                CanStartRecommended: false,
                CanDownload: false,
                CanRetryDownload: false,
                CanChooseLater: false,
                CanUseHomePc: true,
                ShowOffer: false,
                ShowNoModel: false,
                ShowProgress: false,
                ShowLaterNote: false);
        }

        if (downloadStarted && !downloadDone)
        {
            return new FirstRunStatus(
                FirstRunState.Downloading,
                "FirstRun_State_Downloading",
                "Downloading the recommended model.",
                isLast ? FirstRunPrimaryAction.Finish : FirstRunPrimaryAction.Next,
                CanGoBack: canGoBack,
                CanGoNext: !isLast,
                CanFinish: isLast,
                CanSkip: true,
                CanStartRecommended: false,
                CanDownload: false,
                CanRetryDownload: false,
                CanChooseLater: false,
                CanUseHomePc: false,
                ShowOffer: false,
                ShowNoModel: false,
                ShowProgress: true,
                ShowLaterNote: false);
        }

        if (downloadDone && !isLast)
        {
            return new FirstRunStatus(
                FirstRunState.DownloadComplete,
                "FirstRun_State_DownloadComplete",
                "The recommended model is downloaded and ready.",
                FirstRunPrimaryAction.Next,
                CanGoBack: canGoBack,
                CanGoNext: true,
                CanFinish: false,
                CanSkip: true,
                CanStartRecommended: false,
                CanDownload: false,
                CanRetryDownload: false,
                CanChooseLater: false,
                CanUseHomePc: false,
                ShowOffer: false,
                ShowNoModel: false,
                ShowProgress: true,
                ShowLaterNote: false);
        }

        if (clampedStep == FirstRunViewModel.StepWelcome)
        {
            return new FirstRunStatus(
                FirstRunState.Welcome,
                "FirstRun_State_Welcome",
                "Ready to configure local models on this PC.",
                hasModel ? FirstRunPrimaryAction.StartRecommended : FirstRunPrimaryAction.Next,
                CanGoBack: false,
                CanGoNext: true,
                CanFinish: false,
                CanSkip: true,
                CanStartRecommended: hasModel,
                CanDownload: false,
                CanRetryDownload: false,
                CanChooseLater: false,
                CanUseHomePc: true,
                ShowOffer: false,
                ShowNoModel: false,
                ShowProgress: false,
                ShowLaterNote: false);
        }

        if (clampedStep == FirstRunViewModel.StepModel)
        {
            if (hasModel)
            {
                return new FirstRunStatus(
                    FirstRunState.ModelOffer,
                    "FirstRun_State_ModelOffer",
                    "A recommended model fits this PC and is ready to download.",
                    FirstRunPrimaryAction.DownloadModel,
                    CanGoBack: true,
                    CanGoNext: true,
                    CanFinish: false,
                    CanSkip: true,
                    CanStartRecommended: false,
                    CanDownload: true,
                    CanRetryDownload: false,
                    CanChooseLater: true,
                    CanUseHomePc: true,
                    ShowOffer: true,
                    ShowNoModel: false,
                    ShowProgress: false,
                    ShowLaterNote: false);
            }

            return new FirstRunStatus(
                FirstRunState.NoModelFits,
                "FirstRun_State_NoModelFits",
                "No catalogue model fits this PC right now.",
                FirstRunPrimaryAction.UseHomePc,
                CanGoBack: true,
                CanGoNext: true,
                CanFinish: false,
                CanSkip: true,
                CanStartRecommended: false,
                CanDownload: false,
                CanRetryDownload: false,
                CanChooseLater: true,
                CanUseHomePc: true,
                ShowOffer: false,
                ShowNoModel: true,
                ShowProgress: false,
                ShowLaterNote: false);
        }

        if (showLaterNote)
        {
            return new FirstRunStatus(
                FirstRunState.ReadyToFinishLater,
                "FirstRun_State_ReadyToFinishLater",
                "Setup is ready to finish; you can choose a model later.",
                FirstRunPrimaryAction.Finish,
                CanGoBack: true,
                CanGoNext: false,
                CanFinish: true,
                CanSkip: true,
                CanStartRecommended: false,
                CanDownload: false,
                CanRetryDownload: false,
                CanChooseLater: false,
                CanUseHomePc: true,
                ShowOffer: false,
                ShowNoModel: false,
                ShowProgress: false,
                ShowLaterNote: true);
        }

        return new FirstRunStatus(
            FirstRunState.ReadyToFinish,
            "FirstRun_State_ReadyToFinish",
            "Setup is complete and ready to finish.",
            FirstRunPrimaryAction.Finish,
            CanGoBack: true,
            CanGoNext: false,
            CanFinish: true,
            CanSkip: true,
            CanStartRecommended: false,
            CanDownload: false,
            CanRetryDownload: false,
            CanChooseLater: false,
            CanUseHomePc: false,
            ShowOffer: false,
            ShowNoModel: false,
            ShowProgress: downloadStarted,
            ShowLaterNote: false);
    }
}
