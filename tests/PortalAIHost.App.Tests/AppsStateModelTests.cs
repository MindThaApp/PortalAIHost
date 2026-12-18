using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

public sealed class AppsStateModelTests
{
    [Fact]
    public void AllSixStates_HaveDistinctStatusKeysAndHonestStatusTexts()
    {
        var loading = AppsStateModel.Evaluate(isLoading: true, hostUnavailable: false, errorMessage: null, approvedCount: 0, pendingCount: 0);
        var unavailable = AppsStateModel.Evaluate(isLoading: false, hostUnavailable: true, errorMessage: null, approvedCount: 0, pendingCount: 0);
        var error = AppsStateModel.Evaluate(isLoading: false, hostUnavailable: false, errorMessage: "Request refused by host.", approvedCount: 1, pendingCount: 0);
        var empty = AppsStateModel.Evaluate(isLoading: false, hostUnavailable: false, errorMessage: null, approvedCount: 0, pendingCount: 0);
        var pending = AppsStateModel.Evaluate(isLoading: false, hostUnavailable: false, errorMessage: null, approvedCount: 0, pendingCount: 2);
        var ready = AppsStateModel.Evaluate(isLoading: false, hostUnavailable: false, errorMessage: null, approvedCount: 3, pendingCount: 0);

        Assert.Equal(AppsPageState.Loading, loading.State);
        Assert.Equal(AppsPageState.HostUnavailable, unavailable.State);
        Assert.Equal(AppsPageState.Error, error.State);
        Assert.Equal(AppsPageState.Empty, empty.State);
        Assert.Equal(AppsPageState.PendingApproval, pending.State);
        Assert.Equal(AppsPageState.Ready, ready.State);

        var keys = new[] { loading.StatusKey, unavailable.StatusKey, error.StatusKey, empty.StatusKey, pending.StatusKey, ready.StatusKey };
        Assert.Equal(6, keys.Distinct(StringComparer.Ordinal).Count());

        var texts = new[] { loading.DefaultStatusText, unavailable.DefaultStatusText, error.DefaultStatusText, empty.DefaultStatusText, pending.DefaultStatusText, ready.DefaultStatusText };
        Assert.Equal(6, texts.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void LoadingAndHostUnavailable_HideListsAndOnlyOfferRetryWhenUnavailable()
    {
        var loading = AppsStateModel.Evaluate(isLoading: true, hostUnavailable: true, errorMessage: "ignored", approvedCount: 2, pendingCount: 1);
        Assert.Equal(AppsPageState.Loading, loading.State);
        Assert.True(loading.ShowStatusBar);
        Assert.False(loading.IsStatusError);
        Assert.False(loading.CanRetry);
        Assert.False(loading.ShowApprovedSection);
        Assert.False(loading.ShowPendingSection);
        Assert.False(loading.ShowClientsList);
        Assert.False(loading.ShowEmptyState);

        var unavailable = AppsStateModel.Evaluate(isLoading: false, hostUnavailable: true, errorMessage: "ignored", approvedCount: 2, pendingCount: 1);
        Assert.Equal(AppsPageState.HostUnavailable, unavailable.State);
        Assert.True(unavailable.ShowStatusBar);
        Assert.True(unavailable.IsStatusError);
        Assert.Equal(AppsPrimaryAction.Retry, unavailable.PrimaryAction);
        Assert.True(unavailable.CanRetry);
        Assert.False(unavailable.ShowApprovedSection);
        Assert.False(unavailable.ShowPendingSection);
        Assert.False(unavailable.ShowClientsList);
        Assert.False(unavailable.ShowEmptyState);
    }

    [Fact]
    public void EmptyPendingAndReady_ExposeOnlyValidControls()
    {
        var empty = AppsStateModel.Evaluate(isLoading: false, hostUnavailable: false, errorMessage: null, approvedCount: 0, pendingCount: 0);
        Assert.Equal(AppsPrimaryAction.CreateToken, empty.PrimaryAction);
        Assert.False(empty.ShowStatusBar);
        Assert.False(empty.ShowPendingSection);
        Assert.True(empty.ShowApprovedSection);
        Assert.True(empty.ShowEmptyState);
        Assert.False(empty.ShowClientsList);

        var pendingOnly = AppsStateModel.Evaluate(isLoading: false, hostUnavailable: false, errorMessage: null, approvedCount: 0, pendingCount: 1);
        Assert.True(pendingOnly.ShowPendingSection);
        Assert.True(pendingOnly.ShowApprovedSection);
        Assert.True(pendingOnly.ShowEmptyState);
        Assert.False(pendingOnly.ShowClientsList);

        var pendingAndApproved = AppsStateModel.Evaluate(isLoading: false, hostUnavailable: false, errorMessage: null, approvedCount: 2, pendingCount: 1);
        Assert.True(pendingAndApproved.ShowPendingSection);
        Assert.True(pendingAndApproved.ShowApprovedSection);
        Assert.False(pendingAndApproved.ShowEmptyState);
        Assert.True(pendingAndApproved.ShowClientsList);

        var ready = AppsStateModel.Evaluate(isLoading: false, hostUnavailable: false, errorMessage: null, approvedCount: 2, pendingCount: 0);
        Assert.Equal(AppsPrimaryAction.None, ready.PrimaryAction);
        Assert.False(ready.ShowStatusBar);
        Assert.False(ready.ShowPendingSection);
        Assert.True(ready.ShowApprovedSection);
        Assert.False(ready.ShowEmptyState);
        Assert.True(ready.ShowClientsList);
    }

    [Fact]
    public void ErrorState_PreservesExistingListsAndOffersRetry()
    {
        var err = AppsStateModel.Evaluate(isLoading: false, hostUnavailable: false, errorMessage: "  Token rejected  ", approvedCount: 1, pendingCount: 1);
        Assert.Equal(AppsPageState.Error, err.State);
        Assert.Equal("Token rejected", err.DefaultStatusText);
        Assert.True(err.ShowStatusBar);
        Assert.True(err.IsStatusError);
        Assert.True(err.CanRetry);
        Assert.True(err.ShowPendingSection);
        Assert.True(err.ShowApprovedSection);
        Assert.True(err.ShowClientsList);
        Assert.False(err.ShowEmptyState);
    }
}
