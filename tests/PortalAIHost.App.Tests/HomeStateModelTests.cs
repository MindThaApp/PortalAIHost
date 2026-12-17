using PortalAIHost.App.ViewModels;
using Xunit;

namespace PortalAIHost.App.Tests;

public sealed class HomeStateModelTests
{
    [Fact]
    public void HostStarting_DisablesStartAndHidesLocalModelCards()
    {
        var s = HomeStateModel.Evaluate(
            hostConnected: false,
            hostStarting: true,
            hideLocalModel: false,
            hasInstalledChatModel: false,
            loadingCatalogue: false,
            catalogueUnavailable: false,
            hasRecommendation: false);

        Assert.Equal(HomePageState.HostStarting, s.State);
        Assert.Equal(HomePrimaryAction.None, s.PrimaryAction);
        Assert.True(s.ShowNoHostCard);
        Assert.False(s.CanStartHost);
        Assert.False(s.ShowClientLinkCard);
        Assert.False(s.ShowOnboardingCard);
        Assert.False(s.ShowInstalledCard);
        Assert.False(s.CanTryIt);
        Assert.False(s.CanRetryCatalogue);
        Assert.False(s.CanDownloadRecommended);
    }

    [Fact]
    public void HostStopped_OffersStartHostAsPrimaryAction()
    {
        var s = HomeStateModel.Evaluate(
            hostConnected: false,
            hostStarting: false,
            hideLocalModel: false,
            hasInstalledChatModel: true,
            loadingCatalogue: false,
            catalogueUnavailable: false,
            hasRecommendation: true);

        Assert.Equal(HomePageState.HostStopped, s.State);
        Assert.Equal(HomePrimaryAction.StartHost, s.PrimaryAction);
        Assert.True(s.ShowNoHostCard);
        Assert.True(s.CanStartHost);
        Assert.False(s.ShowInstalledCard);
        Assert.False(s.CanTryIt);
    }

    [Fact]
    public void ClientMode_HidesLocalOnboardingAndInstalledCards()
    {
        var s = HomeStateModel.Evaluate(
            hostConnected: true,
            hostStarting: false,
            hideLocalModel: true,
            hasInstalledChatModel: true,
            loadingCatalogue: false,
            catalogueUnavailable: false,
            hasRecommendation: true);

        Assert.Equal(HomePageState.ClientMode, s.State);
        Assert.Equal(HomePrimaryAction.None, s.PrimaryAction);
        Assert.True(s.ShowClientLinkCard);
        Assert.False(s.ShowNoHostCard);
        Assert.False(s.ShowOnboardingCard);
        Assert.False(s.ShowInstalledCard);
        Assert.False(s.CanTryIt);
    }

    [Fact]
    public void Ready_ShowsInstalledCardAndEnablesTryIt()
    {
        var s = HomeStateModel.Evaluate(
            hostConnected: true,
            hostStarting: false,
            hideLocalModel: false,
            hasInstalledChatModel: true,
            loadingCatalogue: false,
            catalogueUnavailable: false,
            hasRecommendation: false);

        Assert.Equal(HomePageState.Ready, s.State);
        Assert.Equal(HomePrimaryAction.TryIt, s.PrimaryAction);
        Assert.True(s.ShowInstalledCard);
        Assert.True(s.CanTryIt);
        Assert.False(s.ShowOnboardingCard);
        Assert.False(s.ShowNoHostCard);
    }

    [Fact]
    public void NeedsModelLoadingCatalogue_ShowsOnboardingWithoutPrematureActions()
    {
        var s = HomeStateModel.Evaluate(
            hostConnected: true,
            hostStarting: false,
            hideLocalModel: false,
            hasInstalledChatModel: false,
            loadingCatalogue: true,
            catalogueUnavailable: false,
            hasRecommendation: false);

        Assert.Equal(HomePageState.NeedsModelLoadingCatalogue, s.State);
        Assert.Equal(HomePrimaryAction.None, s.PrimaryAction);
        Assert.True(s.ShowOnboardingCard);
        Assert.False(s.CanRetryCatalogue);
        Assert.False(s.CanDownloadRecommended);
        Assert.False(s.CanTryIt);
    }

    [Fact]
    public void NeedsModelCatalogueUnavailable_OffersRetryCatalogue()
    {
        var s = HomeStateModel.Evaluate(
            hostConnected: true,
            hostStarting: false,
            hideLocalModel: false,
            hasInstalledChatModel: false,
            loadingCatalogue: false,
            catalogueUnavailable: true,
            hasRecommendation: false);

        Assert.Equal(HomePageState.NeedsModelCatalogueUnavailable, s.State);
        Assert.Equal(HomePrimaryAction.RetryCatalogue, s.PrimaryAction);
        Assert.True(s.ShowOnboardingCard);
        Assert.True(s.CanRetryCatalogue);
        Assert.False(s.CanDownloadRecommended);
    }

    [Fact]
    public void NeedsModelReadyToDownload_OffersDownloadRecommended()
    {
        var s = HomeStateModel.Evaluate(
            hostConnected: true,
            hostStarting: false,
            hideLocalModel: false,
            hasInstalledChatModel: false,
            loadingCatalogue: false,
            catalogueUnavailable: false,
            hasRecommendation: true);

        Assert.Equal(HomePageState.NeedsModelReadyToDownload, s.State);
        Assert.Equal(HomePrimaryAction.DownloadRecommended, s.PrimaryAction);
        Assert.True(s.ShowOnboardingCard);
        Assert.True(s.CanDownloadRecommended);
        Assert.False(s.CanRetryCatalogue);
    }

    [Fact]
    public void NeedsModelNoRecommendation_OffersOpenModels()
    {
        var s = HomeStateModel.Evaluate(
            hostConnected: true,
            hostStarting: false,
            hideLocalModel: false,
            hasInstalledChatModel: false,
            loadingCatalogue: false,
            catalogueUnavailable: false,
            hasRecommendation: false);

        Assert.Equal(HomePageState.NeedsModelNoRecommendation, s.State);
        Assert.Equal(HomePrimaryAction.OpenModels, s.PrimaryAction);
        Assert.True(s.ShowOnboardingCard);
        Assert.False(s.CanDownloadRecommended);
        Assert.False(s.CanRetryCatalogue);
    }

    [Fact]
    public void EveryStateHasDistinctStatusKeyAndDefaultText()
    {
        var all = new[]
        {
            HomeStateModel.Evaluate(false, true, false, false, false, false, false),
            HomeStateModel.Evaluate(false, false, false, false, false, false, false),
            HomeStateModel.Evaluate(true, false, true, false, false, false, false),
            HomeStateModel.Evaluate(true, false, false, false, true, false, false),
            HomeStateModel.Evaluate(true, false, false, false, false, true, false),
            HomeStateModel.Evaluate(true, false, false, false, false, false, true),
            HomeStateModel.Evaluate(true, false, false, false, false, false, false),
            HomeStateModel.Evaluate(true, false, false, true, false, false, false),
        };

        Assert.Equal(Enum.GetValues<HomePageState>().Length, all.Select(x => x.State).Distinct().Count());
        Assert.Equal(all.Length, all.Select(x => x.StatusKey).Distinct().Count());
        Assert.Equal(all.Length, all.Select(x => x.DefaultStatusText).Distinct().Count());
        Assert.All(all, s =>
        {
            Assert.False(string.IsNullOrWhiteSpace(s.StatusKey));
            Assert.False(string.IsNullOrWhiteSpace(s.DefaultStatusText));
        });
    }
}
