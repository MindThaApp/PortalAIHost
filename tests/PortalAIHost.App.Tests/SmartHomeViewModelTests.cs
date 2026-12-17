using System;
using Portal.AiHost.Core.SmartHome;
using PortalAIHost.App.ViewModels;
using Xunit;

namespace PortalAIHost.App.Tests;

public sealed class SmartHomeViewModelTests
{
    [Fact]
    public void PhoneAlerts_OffByDefault_AndMediaAttachmentsRequirePrivacyNoticeAcknowledgement()
    {
        var vm = new SmartHomeViewModel(isPersonalBuildOverride: false);
        Assert.False(vm.PhoneAlertsEnabled);
        Assert.False(vm.PhoneAlertMediaAttachmentsEnabled);
        Assert.Contains("APNs", vm.PhoneAlertPrivacyNotice, StringComparison.Ordinal);

        // Cannot update while NotConfigured
        Assert.False(vm.TryUpdatePhoneAlerts(enabled: true, includeMediaAttachments: false, privacyNoticeAcknowledged: true));

        // Transition to Ready
        vm.HasHubOrCameraConfigured = true;
        vm.IsHomeAssistantConfigured = true;
        vm.IsHomeAssistantReachable = true;
        vm.IsRecordingTargetHealthy = true;
        vm.RefreshState();
        Assert.Equal(SmartHomeSetupState.Ready, vm.StateSnapshot.State);

        // Media attachments blocked without privacy notice acknowledgement
        Assert.False(vm.TryUpdatePhoneAlerts(enabled: true, includeMediaAttachments: true, privacyNoticeAcknowledged: false));
        Assert.False(vm.PhoneAlertsEnabled);

        // Allowed once acknowledged
        Assert.True(vm.TryUpdatePhoneAlerts(enabled: true, includeMediaAttachments: true, privacyNoticeAcknowledged: true));
        Assert.True(vm.PhoneAlertsEnabled);
        Assert.True(vm.PhoneAlertMediaAttachmentsEnabled);
        Assert.NotEmpty(vm.AuditLog);
    }

    [Fact]
    public void ModeSwitchAndKillSwitch_LogAuditEntries()
    {
        var vm = new SmartHomeViewModel(isPersonalBuildOverride: true);
        vm.HasHubOrCameraConfigured = true;
        vm.IsRecordingTargetHealthy = true;
        vm.RefreshState();

        Assert.True(vm.TrySetMode(HomeMode.Away));
        Assert.Equal(HomeMode.Away, vm.ActiveMode);

        vm.SetDeterrentKillSwitch(true);
        Assert.True(vm.DeterrentKillSwitchActive);

        Assert.Equal(2, vm.AuditLog.Count);
        Assert.Equal("mode_change", vm.AuditLog[0].Action);
        Assert.Equal("deterrent_kill_switch", vm.AuditLog[1].Action);
    }

    [Fact]
    public void StoreBuild_DisablesPersonalBuildFeaturesAndFaceRecognition()
    {
        var storeVm = new SmartHomeViewModel(isPersonalBuildOverride: false)
        {
            FaceRecognitionOptIn = true,
            BiometricNoticeAcknowledged = true
        };
        storeVm.RefreshState();

        Assert.False(storeVm.IsPersonalBuild);
        Assert.False(storeVm.StateSnapshot.CanUsePersonalBuildFeatures);
        Assert.False(storeVm.CanEnableFaceRecognition);
    }
}
