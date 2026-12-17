using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

public sealed class FirstRunStateModelTests
{
    [Fact]
    public void AllStates_HaveDistinctStatusKeysAndHonestStatusTexts()
    {
        var hostUnavailable = FirstRunStateModel.Evaluate(
            step: FirstRunViewModel.StepWelcome, checking: false, hasError: true, hasModel: false,
            downloadStarted: false, downloadDone: false, downloadFailed: false, choseLater: false);

        var checking = FirstRunStateModel.Evaluate(
            step: FirstRunViewModel.StepWelcome, checking: true, hasError: false, hasModel: false,
            downloadStarted: false, downloadDone: false, downloadFailed: false, choseLater: false);

        var welcome = FirstRunStateModel.Evaluate(
            step: FirstRunViewModel.StepWelcome, checking: false, hasError: false, hasModel: true,
            downloadStarted: false, downloadDone: false, downloadFailed: false, choseLater: false);

        var modelOffer = FirstRunStateModel.Evaluate(
            step: FirstRunViewModel.StepModel, checking: false, hasError: false, hasModel: true,
            downloadStarted: false, downloadDone: false, downloadFailed: false, choseLater: false);

        var noModelFits = FirstRunStateModel.Evaluate(
            step: FirstRunViewModel.StepModel, checking: false, hasError: false, hasModel: false,
            downloadStarted: false, downloadDone: false, downloadFailed: false, choseLater: false);

        var downloading = FirstRunStateModel.Evaluate(
            step: FirstRunViewModel.StepModel, checking: false, hasError: false, hasModel: true,
            downloadStarted: true, downloadDone: false, downloadFailed: false, choseLater: false);

        var downloadFailed = FirstRunStateModel.Evaluate(
            step: FirstRunViewModel.StepModel, checking: false, hasError: true, hasModel: true,
            downloadStarted: true, downloadDone: false, downloadFailed: true, choseLater: false);

        var downloadComplete = FirstRunStateModel.Evaluate(
            step: FirstRunViewModel.StepModel, checking: false, hasError: false, hasModel: true,
            downloadStarted: true, downloadDone: true, downloadFailed: false, choseLater: false);

        var readyLater = FirstRunStateModel.Evaluate(
            step: FirstRunViewModel.StepWhere, checking: false, hasError: false, hasModel: true,
            downloadStarted: false, downloadDone: false, downloadFailed: false, choseLater: true);

        var readyFinish = FirstRunStateModel.Evaluate(
            step: FirstRunViewModel.StepWhere, checking: false, hasError: false, hasModel: true,
            downloadStarted: true, downloadDone: true, downloadFailed: false, choseLater: false);

        var all = new[]
        {
            hostUnavailable,
            checking,
            welcome,
            modelOffer,
            noModelFits,
            downloading,
            downloadFailed,
            downloadComplete,
            readyLater,
            readyFinish,
        };

        Assert.Equal(Enum.GetValues<FirstRunState>().Length, all.Select(s => s.State).Distinct().Count());
        Assert.Equal(all.Length, all.Select(s => s.StatusKey).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(all.Length, all.Select(s => s.DefaultStatusText).Distinct(StringComparer.Ordinal).Count());
        Assert.All(all, s =>
        {
            Assert.False(string.IsNullOrWhiteSpace(s.StatusKey));
            Assert.False(string.IsNullOrWhiteSpace(s.DefaultStatusText));
        });
    }

    [Fact]
    public void HostUnavailable_DisablesSetupActionsAndAllowsSkipOrHomePc()
    {
        var status = FirstRunStateModel.Evaluate(
            step: FirstRunViewModel.StepWelcome, checking: false, hasError: true, hasModel: false,
            downloadStarted: false, downloadDone: false, downloadFailed: false, choseLater: false);

        Assert.Equal(FirstRunState.HostUnavailable, status.State);
        Assert.Equal(FirstRunPrimaryAction.Skip, status.PrimaryAction);
        Assert.True(status.CanSkip);
        Assert.True(status.CanUseHomePc);
        Assert.False(status.CanGoNext);
        Assert.False(status.CanFinish);
        Assert.False(status.CanStartRecommended);
        Assert.False(status.CanDownload);
        Assert.False(status.CanRetryDownload);
    }

    [Fact]
    public void CheckingHardware_HasNoPrimaryActionAndDisablesDownloads()
    {
        var status = FirstRunStateModel.Evaluate(
            step: FirstRunViewModel.StepModel, checking: true, hasError: false, hasModel: false,
            downloadStarted: false, downloadDone: false, downloadFailed: false, choseLater: false);

        Assert.Equal(FirstRunState.CheckingHardware, status.State);
        Assert.Equal(FirstRunPrimaryAction.None, status.PrimaryAction);
        Assert.True(status.CanGoBack);
        Assert.True(status.CanGoNext);
        Assert.True(status.CanSkip);
        Assert.False(status.CanDownload);
        Assert.False(status.CanStartRecommended);
        Assert.False(status.ShowOffer);
        Assert.False(status.ShowNoModel);
    }

    [Fact]
    public void Welcome_PrimaryActionDependsOnModelAvailability()
    {
        var withModel = FirstRunStateModel.Evaluate(
            step: FirstRunViewModel.StepWelcome, checking: false, hasError: false, hasModel: true,
            downloadStarted: false, downloadDone: false, downloadFailed: false, choseLater: false);

        Assert.Equal(FirstRunState.Welcome, withModel.State);
        Assert.Equal(FirstRunPrimaryAction.StartRecommended, withModel.PrimaryAction);
        Assert.True(withModel.CanStartRecommended);
        Assert.False(withModel.CanGoBack);
        Assert.True(withModel.CanGoNext);

        var withoutModel = FirstRunStateModel.Evaluate(
            step: FirstRunViewModel.StepWelcome, checking: false, hasError: false, hasModel: false,
            downloadStarted: false, downloadDone: false, downloadFailed: false, choseLater: false);

        Assert.Equal(FirstRunState.Welcome, withoutModel.State);
        Assert.Equal(FirstRunPrimaryAction.Next, withoutModel.PrimaryAction);
        Assert.False(withoutModel.CanStartRecommended);
        Assert.True(withoutModel.CanUseHomePc);
    }

    [Fact]
    public void ModelStep_OfferAndNoModelStatesAreHonest()
    {
        var offer = FirstRunStateModel.Evaluate(
            step: FirstRunViewModel.StepModel, checking: false, hasError: false, hasModel: true,
            downloadStarted: false, downloadDone: false, downloadFailed: false, choseLater: false);

        Assert.Equal(FirstRunState.ModelOffer, offer.State);
        Assert.Equal(FirstRunPrimaryAction.DownloadModel, offer.PrimaryAction);
        Assert.True(offer.CanDownload);
        Assert.True(offer.CanChooseLater);
        Assert.True(offer.ShowOffer);
        Assert.False(offer.ShowNoModel);

        var noModel = FirstRunStateModel.Evaluate(
            step: FirstRunViewModel.StepModel, checking: false, hasError: false, hasModel: false,
            downloadStarted: false, downloadDone: false, downloadFailed: false, choseLater: false);

        Assert.Equal(FirstRunState.NoModelFits, noModel.State);
        Assert.Equal(FirstRunPrimaryAction.UseHomePc, noModel.PrimaryAction);
        Assert.False(noModel.CanDownload);
        Assert.True(noModel.CanUseHomePc);
        Assert.True(noModel.CanChooseLater);
        Assert.False(noModel.ShowOffer);
        Assert.True(noModel.ShowNoModel);
    }

    [Fact]
    public void Downloading_UpdatesPrimaryActionOnLastStep()
    {
        var onModelStep = FirstRunStateModel.Evaluate(
            step: FirstRunViewModel.StepModel, checking: false, hasError: false, hasModel: true,
            downloadStarted: true, downloadDone: false, downloadFailed: false, choseLater: false);

        Assert.Equal(FirstRunState.Downloading, onModelStep.State);
        Assert.Equal(FirstRunPrimaryAction.Next, onModelStep.PrimaryAction);
        Assert.True(onModelStep.ShowProgress);
        Assert.True(onModelStep.CanGoNext);
        Assert.False(onModelStep.CanFinish);
        Assert.False(onModelStep.CanDownload);

        var onLastStep = FirstRunStateModel.Evaluate(
            step: FirstRunViewModel.StepWhere, checking: false, hasError: false, hasModel: true,
            downloadStarted: true, downloadDone: false, downloadFailed: false, choseLater: false);

        Assert.Equal(FirstRunState.Downloading, onLastStep.State);
        Assert.Equal(FirstRunPrimaryAction.Finish, onLastStep.PrimaryAction);
        Assert.True(onLastStep.ShowProgress);
        Assert.False(onLastStep.CanGoNext);
        Assert.True(onLastStep.CanFinish);
    }

    [Fact]
    public void DownloadFailed_TakesPrecedenceAndEnablesRetry()
    {
        var status = FirstRunStateModel.Evaluate(
            step: FirstRunViewModel.StepModel, checking: true, hasError: true, hasModel: true,
            downloadStarted: true, downloadDone: false, downloadFailed: true, choseLater: false);

        Assert.Equal(FirstRunState.DownloadFailed, status.State);
        Assert.Equal(FirstRunPrimaryAction.RetryDownload, status.PrimaryAction);
        Assert.True(status.CanRetryDownload);
        Assert.False(status.CanDownload);
        Assert.True(status.ShowProgress);
        Assert.True(status.CanChooseLater);
    }

    [Fact]
    public void DownloadComplete_OnModelStep_AdvancesWithNext()
    {
        var status = FirstRunStateModel.Evaluate(
            step: FirstRunViewModel.StepModel, checking: false, hasError: false, hasModel: true,
            downloadStarted: true, downloadDone: true, downloadFailed: false, choseLater: false);

        Assert.Equal(FirstRunState.DownloadComplete, status.State);
        Assert.Equal(FirstRunPrimaryAction.Next, status.PrimaryAction);
        Assert.True(status.ShowProgress);
        Assert.True(status.CanGoNext);
        Assert.False(status.CanDownload);
    }

    [Fact]
    public void LastStep_ChoseLaterNoteHiddenWhenDownloadStarted()
    {
        var laterOnly = FirstRunStateModel.Evaluate(
            step: FirstRunViewModel.StepWhere, checking: false, hasError: false, hasModel: true,
            downloadStarted: false, downloadDone: false, downloadFailed: false, choseLater: true);

        Assert.Equal(FirstRunState.ReadyToFinishLater, laterOnly.State);
        Assert.Equal(FirstRunPrimaryAction.Finish, laterOnly.PrimaryAction);
        Assert.True(laterOnly.ShowLaterNote);
        Assert.True(laterOnly.CanFinish);

        var downloadedAfterLater = FirstRunStateModel.Evaluate(
            step: FirstRunViewModel.StepWhere, checking: false, hasError: false, hasModel: true,
            downloadStarted: true, downloadDone: true, downloadFailed: false, choseLater: true);

        Assert.Equal(FirstRunState.ReadyToFinish, downloadedAfterLater.State);
        Assert.Equal(FirstRunPrimaryAction.Finish, downloadedAfterLater.PrimaryAction);
        Assert.False(downloadedAfterLater.ShowLaterNote);
        Assert.True(downloadedAfterLater.ShowProgress);
        Assert.True(downloadedAfterLater.CanFinish);
    }

    [Fact]
    public void StepOutOfRange_IsClampedSafely()
    {
        var belowRange = FirstRunStateModel.Evaluate(
            step: -5, checking: false, hasError: false, hasModel: true,
            downloadStarted: false, downloadDone: false, downloadFailed: false, choseLater: false);

        Assert.Equal(FirstRunState.Welcome, belowRange.State);
        Assert.False(belowRange.CanGoBack);

        var aboveRange = FirstRunStateModel.Evaluate(
            step: 99, checking: false, hasError: false, hasModel: true,
            downloadStarted: false, downloadDone: false, downloadFailed: false, choseLater: false);

        Assert.Equal(FirstRunState.ReadyToFinish, aboveRange.State);
        Assert.True(aboveRange.CanFinish);
        Assert.False(aboveRange.CanGoNext);
    }
}
