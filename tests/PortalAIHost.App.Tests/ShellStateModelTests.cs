using System.Collections.Generic;
using PortalAIHost.App.ViewModels;
using Xunit;

namespace PortalAIHost.App.Tests;

public sealed class ShellStateModelTests
{
    [Fact]
    public void Starting_ShowsProgressAndDisablesStartAndConnectedBanners()
    {
        var s = ShellStateModel.Evaluate(
            hostConnected: false,
            starting: true,
            hasStartError: true,
            showFirstRun: true,
            pendingApprovalCount: 2,
            hasDeviceNotice: true);

        Assert.Equal(ShellState.Starting, s.State);
        Assert.Equal("Shell_State_Starting", s.StatusKey);
        Assert.Equal(ShellPrimaryAction.None, s.PrimaryAction);
        Assert.True(s.ShowStartProgress);
        Assert.False(s.CanStartHost);
        Assert.True(s.CanNavigatePages);
        Assert.False(s.ShowFirstRunBanner);
        Assert.False(s.ShowPendingApproval);
        Assert.False(s.CanAnswerApproval);
        Assert.False(s.ShowDeviceNotice);
        Assert.False(s.CanDismissDeviceNotice);
        Assert.True(s.CanOpenCommandPalette);
    }

    [Fact]
    public void StartFailed_OffersRetryStartHostAndHidesConnectedBanners()
    {
        var s = ShellStateModel.Evaluate(
            hostConnected: false,
            starting: false,
            hasStartError: true,
            showFirstRun: true,
            pendingApprovalCount: 1,
            hasDeviceNotice: true);

        Assert.Equal(ShellState.StartFailed, s.State);
        Assert.Equal("Shell_State_StartFailed", s.StatusKey);
        Assert.Equal(ShellPrimaryAction.RetryStartHost, s.PrimaryAction);
        Assert.False(s.ShowStartProgress);
        Assert.True(s.CanStartHost);
        Assert.True(s.CanNavigatePages);
        Assert.False(s.ShowFirstRunBanner);
        Assert.False(s.ShowPendingApproval);
        Assert.False(s.CanAnswerApproval);
        Assert.False(s.ShowDeviceNotice);
        Assert.False(s.CanDismissDeviceNotice);
        Assert.True(s.CanOpenCommandPalette);
    }

    [Fact]
    public void HostOffline_WithoutError_OffersStartHost()
    {
        var s = ShellStateModel.Evaluate(
            hostConnected: false,
            starting: false,
            hasStartError: false,
            showFirstRun: false,
            pendingApprovalCount: 0,
            hasDeviceNotice: false);

        Assert.Equal(ShellState.HostOffline, s.State);
        Assert.Equal("Shell_State_HostOffline", s.StatusKey);
        Assert.Equal(ShellPrimaryAction.StartHost, s.PrimaryAction);
        Assert.False(s.ShowStartProgress);
        Assert.True(s.CanStartHost);
        Assert.True(s.CanNavigatePages);
        Assert.False(s.ShowFirstRunBanner);
        Assert.False(s.ShowPendingApproval);
        Assert.False(s.CanAnswerApproval);
        Assert.False(s.ShowDeviceNotice);
        Assert.False(s.CanDismissDeviceNotice);
        Assert.True(s.CanOpenCommandPalette);
    }

    [Fact]
    public void FirstRunRequired_OffersCompleteFirstRunAndSurfacesSecondaryFlags()
    {
        var s = ShellStateModel.Evaluate(
            hostConnected: true,
            starting: false,
            hasStartError: false,
            showFirstRun: true,
            pendingApprovalCount: 1,
            hasDeviceNotice: true);

        Assert.Equal(ShellState.FirstRunRequired, s.State);
        Assert.Equal("Shell_State_FirstRunRequired", s.StatusKey);
        Assert.Equal(ShellPrimaryAction.CompleteFirstRun, s.PrimaryAction);
        Assert.False(s.ShowStartProgress);
        Assert.False(s.CanStartHost);
        Assert.True(s.CanNavigatePages);
        Assert.True(s.ShowFirstRunBanner);
        Assert.True(s.ShowPendingApproval);
        Assert.True(s.CanAnswerApproval);
        Assert.True(s.ShowDeviceNotice);
        Assert.True(s.CanDismissDeviceNotice);
        Assert.True(s.CanOpenCommandPalette);
    }

    [Fact]
    public void ApprovalPending_OffersReviewApproval()
    {
        var s = ShellStateModel.Evaluate(
            hostConnected: true,
            starting: false,
            hasStartError: false,
            showFirstRun: false,
            pendingApprovalCount: 3,
            hasDeviceNotice: false);

        Assert.Equal(ShellState.ApprovalPending, s.State);
        Assert.Equal("Shell_State_ApprovalPending", s.StatusKey);
        Assert.Equal(ShellPrimaryAction.ReviewApproval, s.PrimaryAction);
        Assert.False(s.ShowStartProgress);
        Assert.False(s.CanStartHost);
        Assert.True(s.CanNavigatePages);
        Assert.False(s.ShowFirstRunBanner);
        Assert.True(s.ShowPendingApproval);
        Assert.True(s.CanAnswerApproval);
        Assert.False(s.ShowDeviceNotice);
        Assert.False(s.CanDismissDeviceNotice);
        Assert.True(s.CanOpenCommandPalette);
    }

    [Fact]
    public void ApprovalPending_WithDeviceNotice_PreservesDeviceNoticeFlag()
    {
        var s = ShellStateModel.Evaluate(
            hostConnected: true,
            starting: false,
            hasStartError: false,
            showFirstRun: false,
            pendingApprovalCount: 1,
            hasDeviceNotice: true);

        Assert.Equal(ShellState.ApprovalPending, s.State);
        Assert.Equal(ShellPrimaryAction.ReviewApproval, s.PrimaryAction);
        Assert.True(s.ShowPendingApproval);
        Assert.True(s.ShowDeviceNotice);
        Assert.True(s.CanDismissDeviceNotice);
    }

    [Fact]
    public void DeviceNotice_OffersDismissDeviceNotice()
    {
        var s = ShellStateModel.Evaluate(
            hostConnected: true,
            starting: false,
            hasStartError: false,
            showFirstRun: false,
            pendingApprovalCount: 0,
            hasDeviceNotice: true);

        Assert.Equal(ShellState.DeviceNotice, s.State);
        Assert.Equal("Shell_State_DeviceNotice", s.StatusKey);
        Assert.Equal(ShellPrimaryAction.DismissDeviceNotice, s.PrimaryAction);
        Assert.False(s.ShowStartProgress);
        Assert.False(s.CanStartHost);
        Assert.True(s.CanNavigatePages);
        Assert.False(s.ShowFirstRunBanner);
        Assert.False(s.ShowPendingApproval);
        Assert.False(s.CanAnswerApproval);
        Assert.True(s.ShowDeviceNotice);
        Assert.True(s.CanDismissDeviceNotice);
        Assert.True(s.CanOpenCommandPalette);
    }

    [Fact]
    public void Ready_HasNoPrimaryActionAndNoBanners()
    {
        var s = ShellStateModel.Evaluate(
            hostConnected: true,
            starting: false,
            hasStartError: false,
            showFirstRun: false,
            pendingApprovalCount: 0,
            hasDeviceNotice: false);

        Assert.Equal(ShellState.Ready, s.State);
        Assert.Equal("Shell_State_Ready", s.StatusKey);
        Assert.Equal(ShellPrimaryAction.None, s.PrimaryAction);
        Assert.False(s.ShowStartProgress);
        Assert.False(s.CanStartHost);
        Assert.True(s.CanNavigatePages);
        Assert.False(s.ShowFirstRunBanner);
        Assert.False(s.ShowPendingApproval);
        Assert.False(s.CanAnswerApproval);
        Assert.False(s.ShowDeviceNotice);
        Assert.False(s.CanDismissDeviceNotice);
        Assert.True(s.CanOpenCommandPalette);
    }

    [Fact]
    public void NegativePendingApprovalCount_IsTreatedAsNone()
    {
        var s = ShellStateModel.Evaluate(
            hostConnected: true,
            starting: false,
            hasStartError: false,
            showFirstRun: false,
            pendingApprovalCount: -1,
            hasDeviceNotice: false);

        Assert.Equal(ShellState.Ready, s.State);
        Assert.False(s.ShowPendingApproval);
        Assert.False(s.CanAnswerApproval);
    }

    [Fact]
    public void EveryState_HasUniqueStatusKeyAndDefaultStatusText()
    {
        var all = new[]
        {
            ShellStateModel.Evaluate(false, true, false, false, 0, false),
            ShellStateModel.Evaluate(false, false, true, false, 0, false),
            ShellStateModel.Evaluate(false, false, false, false, 0, false),
            ShellStateModel.Evaluate(true, false, false, true, 0, false),
            ShellStateModel.Evaluate(true, false, false, false, 1, false),
            ShellStateModel.Evaluate(true, false, false, false, 0, true),
            ShellStateModel.Evaluate(true, false, false, false, 0, false),
        };

        var states = new HashSet<ShellState>();
        var keys = new HashSet<string>();
        var texts = new HashSet<string>();

        foreach (var status in all)
        {
            Assert.True(states.Add(status.State));
            Assert.False(string.IsNullOrWhiteSpace(status.StatusKey));
            Assert.False(string.IsNullOrWhiteSpace(status.DefaultStatusText));
            Assert.True(keys.Add(status.StatusKey));
            Assert.True(texts.Add(status.DefaultStatusText));
        }

        Assert.Equal(7, states.Count);
    }
}
