using Portal.Shell.Flyouts;
using Xunit;

namespace Portal.AiHost.Core.Tests.Shell;

public sealed class LightDismissFlyoutStateTests
{
    private static readonly IntPtr Self = new(0x1001);
    private static readonly IntPtr Companion = new(0x2002);
    private static readonly IntPtr OtherWindow = new(0x3003);

    private sealed class FakeFlyout : ILightDismissFlyoutInstance
    {
        public bool IsOpen { get; private set; }

        public FlyoutDismissReason? LastReason { get; private set; }

        public int DismissCount { get; private set; }

        public void Open(FlyoutInstanceRegistry registry)
        {
            IsOpen = true;
            registry.RegisterOpen(this);
        }

        public void Dismiss(FlyoutDismissReason reason)
        {
            if (!IsOpen)
            {
                return;
            }

            IsOpen = false;
            LastReason = reason;
            DismissCount++;
        }
    }

    [Fact]
    public void Open_ThenDeactivateToOtherWindow_Dismisses()
    {
        var state = new LightDismissFlyoutState();
        Assert.True(state.BeginShow());
        Assert.True(state.CompleteShow(state.Generation));
        state.MarkActivated();

        Assert.True(state.ShouldDismissOnDeactivation(
            OtherWindow, Self, Companion,
            companionInteracting: false, msSinceCompanionRelease: 5000,
            keepOnFocusLoss: false, isOwnedPopup: false));

        Assert.True(state.BeginHide(FlyoutDismissReason.Deactivated, 1000, out var hideGen));
        state.CompleteHide(hideGen);
        Assert.Equal(FlyoutLifecycleState.Hidden, state.State);
    }

    [Fact]
    public void InsideClickAndOwnedPopup_StayOpen()
    {
        var state = new LightDismissFlyoutState();
        state.BeginShow();
        state.CompleteShow(state.Generation);
        state.MarkActivated();

        Assert.False(state.ShouldDismissOnDeactivation(
            Self, Self, Companion,
            companionInteracting: false, msSinceCompanionRelease: 5000,
            keepOnFocusLoss: false, isOwnedPopup: false));

        Assert.False(state.ShouldDismissOnDeactivation(
            OtherWindow, Self, Companion,
            companionInteracting: false, msSinceCompanionRelease: 5000,
            keepOnFocusLoss: false, isOwnedPopup: true));

        Assert.False(state.ShouldDismissOnDeactivation(
            Companion, Self, Companion,
            companionInteracting: false, msSinceCompanionRelease: 5000,
            keepOnFocusLoss: false, isOwnedPopup: false));

        Assert.False(state.ShouldDismissOnDeactivation(
            OtherWindow, Self, Companion,
            companionInteracting: true, msSinceCompanionRelease: 5000,
            keepOnFocusLoss: false, isOwnedPopup: false));
    }

    [Fact]
    public void KeepOnFocusLoss_PreservesOpenOnDeactivation_StillAllowsEsc()
    {
        var state = new LightDismissFlyoutState();
        state.BeginShow();
        state.CompleteShow(state.Generation);
        state.MarkActivated();

        Assert.False(state.ShouldDismissOnDeactivation(
            OtherWindow, Self, IntPtr.Zero,
            companionInteracting: false, msSinceCompanionRelease: 5000,
            keepOnFocusLoss: true, isOwnedPopup: false));

        Assert.False(state.ShouldDismissOnEscape(escapeIntercepted: true));
        Assert.True(state.ShouldDismissOnEscape(escapeIntercepted: false));
    }

    [Fact]
    public void SecondTrayClick_TogglesClosed_AndSuppressesImmediateReopenOnlyAfterDeactivation()
    {
        var state = new LightDismissFlyoutState { TrayToggleGraceMs = 400 };
        state.BeginShow();
        state.CompleteShow(state.Generation);

        Assert.Equal(TrayClickAction.Hide, state.HandleTrayClick(1000));

        Assert.True(state.BeginHide(FlyoutDismissReason.Deactivated, 1000, out var gen));
        state.CompleteHide(gen);

        Assert.Equal(TrayClickAction.SuppressReopen, state.HandleTrayClick(1050));
        Assert.Equal(TrayClickAction.Show, state.HandleTrayClick(1060));

        state.BeginShow();
        state.CompleteShow(state.Generation);
        Assert.True(state.BeginHide(FlyoutDismissReason.EscapeKey, 2000, out gen));
        state.CompleteHide(gen);
        Assert.Equal(TrayClickAction.Show, state.HandleTrayClick(2050));

        state.BeginShow();
        state.CompleteShow(state.Generation);
        Assert.True(state.BeginHide(FlyoutDismissReason.SecondTrayClick, 3000, out gen));
        state.CompleteHide(gen);
        Assert.Equal(TrayClickAction.Show, state.HandleTrayClick(3050));
    }

    [Fact]
    public void SingleInstanceGuard_DismissesPreviousFlyout_AndBroadcastsSystemEvents()
    {
        var registry = new FlyoutInstanceRegistry();
        var first = new FakeFlyout();
        var second = new FakeFlyout();

        first.Open(registry);
        Assert.True(first.IsOpen);
        Assert.Equal(1, registry.ActiveCount);

        second.Open(registry);
        Assert.False(first.IsOpen);
        Assert.Equal(FlyoutDismissReason.SupersededByOtherFlyout, first.LastReason);
        Assert.True(second.IsOpen);
        Assert.Equal(1, registry.ActiveCount);

        registry.DismissAll(FlyoutDismissReason.SessionLock);
        Assert.False(second.IsOpen);
        Assert.Equal(FlyoutDismissReason.SessionLock, second.LastReason);
        Assert.Equal(0, registry.ActiveCount);
    }

    [Theory]
    [InlineData(FlyoutDismissReason.SessionLock)]
    [InlineData(FlyoutDismissReason.SessionUnlock)]
    [InlineData(FlyoutDismissReason.PowerSuspend)]
    [InlineData(FlyoutDismissReason.PowerResume)]
    [InlineData(FlyoutDismissReason.DisplayChanged)]
    [InlineData(FlyoutDismissReason.DpiChanged)]
    [InlineData(FlyoutDismissReason.ExplorerRestarted)]
    public void SystemLifecycleEvents_DismissWhenOpen(FlyoutDismissReason reason)
    {
        var state = new LightDismissFlyoutState();
        state.BeginShow();
        state.CompleteShow(state.Generation);

        Assert.True(state.ShouldDismissOnSystemEvent(reason));
    }

    [Fact]
    public void DpiChangedDuringLayout_IsSuppressed_AndRapidOpenCloseIsIdempotent()
    {
        var state = new LightDismissFlyoutState();
        state.BeginShow();
        state.CompleteShow(state.Generation);
        state.SuppressDpiDismiss = true;

        Assert.False(state.ShouldDismissOnSystemEvent(FlyoutDismissReason.DpiChanged));
        state.SuppressDpiDismiss = false;
        Assert.True(state.ShouldDismissOnSystemEvent(FlyoutDismissReason.DpiChanged));

        Assert.True(state.BeginHide(FlyoutDismissReason.ProgrammaticHide, 100, out var g1));
        Assert.False(state.BeginHide(FlyoutDismissReason.OutsideClick, 101, out _));
        state.CompleteHide(g1);

        Assert.True(state.BeginShow());
        var staleGen = state.Generation;
        Assert.True(state.MarkClosed());
        Assert.False(state.CompleteShow(staleGen));
        Assert.False(state.BeginShow());
        Assert.False(state.MarkClosed());
    }
}
