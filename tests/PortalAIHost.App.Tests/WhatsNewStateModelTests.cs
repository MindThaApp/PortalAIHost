using PortalAIHost.App.ViewModels;
using Xunit;

namespace PortalAIHost.App.Tests;

public sealed class WhatsNewStateModelTests
{
    [Fact]
    public void Empty_WhenNavigationAvailable_ShowsStatusBar_HidesCards_OffersGoHome()
    {
        var s = WhatsNewStateModel.Evaluate(
            cardCount: 0,
            isStoreBuild: false,
            navigationAvailable: true);

        Assert.Equal(WhatsNewState.Empty, s.State);
        Assert.Equal("WhatsNew_State_Empty", s.StatusKey);
        Assert.NotEmpty(s.DefaultStatusText);
        Assert.Equal(WhatsNewPrimaryAction.GoHome, s.PrimaryAction);
        Assert.Equal("WhatsNew_Action_GoHome", s.PrimaryActionKey);
        Assert.NotEmpty(s.DefaultPrimaryActionLabel);
        Assert.True(s.ShowStatusBar);
        Assert.False(s.ShowCards);
        Assert.False(s.ShowMeLinksEnabled);
        Assert.Equal("WhatsNew_Disabled_NoHighlights", s.ShowMeDisabledReasonKey);
        Assert.NotEmpty(s.DefaultShowMeDisabledReason);
        Assert.True(s.DoneEnabled);
        Assert.Empty(s.DoneDisabledReasonKey);
        Assert.Empty(s.DefaultDoneDisabledReason);
    }

    [Fact]
    public void Empty_WhenNavigationUnavailable_DisablesDoneWithReason_AndOffersNoPrimaryAction()
    {
        var s = WhatsNewStateModel.Evaluate(
            cardCount: 0,
            isStoreBuild: false,
            navigationAvailable: false);

        Assert.Equal(WhatsNewState.Empty, s.State);
        Assert.Equal(WhatsNewPrimaryAction.None, s.PrimaryAction);
        Assert.Empty(s.PrimaryActionKey);
        Assert.Empty(s.DefaultPrimaryActionLabel);
        Assert.True(s.ShowStatusBar);
        Assert.False(s.ShowCards);
        Assert.False(s.ShowMeLinksEnabled);
        Assert.False(s.DoneEnabled);
        Assert.Equal("WhatsNew_Disabled_NavigationUnavailable", s.DoneDisabledReasonKey);
        Assert.NotEmpty(s.DefaultDoneDisabledReason);
    }

    [Fact]
    public void Empty_NegativeCardCount_TreatedAsEmpty()
    {
        var s = WhatsNewStateModel.Evaluate(
            cardCount: -3,
            isStoreBuild: true,
            navigationAvailable: true);

        Assert.Equal(WhatsNewState.Empty, s.State);
        Assert.False(s.ShowCards);
        Assert.False(s.ShowMeLinksEnabled);
    }

    [Fact]
    public void NavigationUnavailable_WithCards_ShowsCardsAndStatusBar_DisablesLinksAndDoneWithReason()
    {
        var s = WhatsNewStateModel.Evaluate(
            cardCount: 5,
            isStoreBuild: false,
            navigationAvailable: false);

        Assert.Equal(WhatsNewState.NavigationUnavailable, s.State);
        Assert.Equal("WhatsNew_State_NavigationUnavailable", s.StatusKey);
        Assert.NotEmpty(s.DefaultStatusText);
        Assert.Equal(WhatsNewPrimaryAction.None, s.PrimaryAction);
        Assert.Empty(s.PrimaryActionKey);
        Assert.Empty(s.DefaultPrimaryActionLabel);
        Assert.True(s.ShowStatusBar);
        Assert.True(s.ShowCards);
        Assert.False(s.ShowMeLinksEnabled);
        Assert.Equal("WhatsNew_Disabled_NavigationUnavailable", s.ShowMeDisabledReasonKey);
        Assert.NotEmpty(s.DefaultShowMeDisabledReason);
        Assert.False(s.DoneEnabled);
        Assert.Equal("WhatsNew_Disabled_NavigationUnavailable", s.DoneDisabledReasonKey);
        Assert.NotEmpty(s.DefaultDoneDisabledReason);
    }

    [Fact]
    public void StoreBuild_ShowsStatusBar_ShowsCards_EnablesLinksAndDone()
    {
        var s = WhatsNewStateModel.Evaluate(
            cardCount: 8,
            isStoreBuild: true,
            navigationAvailable: true);

        Assert.Equal(WhatsNewState.StoreBuild, s.State);
        Assert.Equal("WhatsNew_State_StoreBuild", s.StatusKey);
        Assert.NotEmpty(s.DefaultStatusText);
        Assert.Equal(WhatsNewPrimaryAction.GoHome, s.PrimaryAction);
        Assert.Equal("WhatsNew_Action_Done", s.PrimaryActionKey);
        Assert.NotEmpty(s.DefaultPrimaryActionLabel);
        Assert.True(s.ShowStatusBar);
        Assert.True(s.ShowCards);
        Assert.True(s.ShowMeLinksEnabled);
        Assert.Empty(s.ShowMeDisabledReasonKey);
        Assert.Empty(s.DefaultShowMeDisabledReason);
        Assert.True(s.DoneEnabled);
        Assert.Empty(s.DoneDisabledReasonKey);
        Assert.Empty(s.DefaultDoneDisabledReason);
    }

    [Fact]
    public void Ready_HidesStatusBar_ShowsCards_EnablesLinksAndDone()
    {
        var s = WhatsNewStateModel.Evaluate(
            cardCount: 9,
            isStoreBuild: false,
            navigationAvailable: true);

        Assert.Equal(WhatsNewState.Ready, s.State);
        Assert.Equal("WhatsNew_State_Ready", s.StatusKey);
        Assert.NotEmpty(s.DefaultStatusText);
        Assert.Equal(WhatsNewPrimaryAction.GoHome, s.PrimaryAction);
        Assert.Equal("WhatsNew_Action_Done", s.PrimaryActionKey);
        Assert.NotEmpty(s.DefaultPrimaryActionLabel);
        Assert.False(s.ShowStatusBar);
        Assert.True(s.ShowCards);
        Assert.True(s.ShowMeLinksEnabled);
        Assert.Empty(s.ShowMeDisabledReasonKey);
        Assert.True(s.DoneEnabled);
        Assert.Empty(s.DoneDisabledReasonKey);
    }

    [Fact]
    public void AllStates_HaveDistinctStatusKeysAndNonEmptyDefaultText()
    {
        var states = new[]
        {
            WhatsNewStateModel.Evaluate(0, isStoreBuild: false, navigationAvailable: true),
            WhatsNewStateModel.Evaluate(5, isStoreBuild: false, navigationAvailable: false),
            WhatsNewStateModel.Evaluate(8, isStoreBuild: true, navigationAvailable: true),
            WhatsNewStateModel.Evaluate(9, isStoreBuild: false, navigationAvailable: true),
        };

        Assert.Equal(Enum.GetValues<WhatsNewState>().Length, states.Select(x => x.State).Distinct().Count());
        Assert.Equal(states.Length, states.Select(x => x.StatusKey).Distinct().Count());
        Assert.Equal(states.Length, states.Select(x => x.DefaultStatusText).Distinct().Count());
        Assert.All(states, x =>
        {
            Assert.NotEmpty(x.StatusKey);
            Assert.NotEmpty(x.DefaultStatusText);
        });
    }

    [Fact]
    public void PriorityOrder_EmptyBeatsNavigationUnavailableAndStoreBuild()
    {
        var emptyOverNav = WhatsNewStateModel.Evaluate(0, isStoreBuild: true, navigationAvailable: false);
        Assert.Equal(WhatsNewState.Empty, emptyOverNav.State);

        var navOverStore = WhatsNewStateModel.Evaluate(4, isStoreBuild: true, navigationAvailable: false);
        Assert.Equal(WhatsNewState.NavigationUnavailable, navOverStore.State);
    }
}
