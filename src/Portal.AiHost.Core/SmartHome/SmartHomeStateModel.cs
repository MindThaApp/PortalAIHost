namespace Portal.AiHost.Core.SmartHome;

public enum SmartHomeSetupState
{
    NotConfigured,
    HomeAssistantUnreachable,
    RecordingTargetUnavailable,
    Ready
}

/// <summary>
/// Explicit, unit-tested state model for the Smart Home page.
/// Each state has one honest status line, one primary action that fixes it,
/// and exact enablement + reason tooltip keys for every control.
/// </summary>
public sealed record SmartHomeStateSnapshot(
    SmartHomeSetupState State,
    string StatusKey,
    string DefaultStatusText,
    string PrimaryActionKey,
    string DefaultPrimaryActionText,
    bool CanControlDevices,
    string? DevicesDisabledReasonKey,
    bool CanChangeMode,
    string? ModeDisabledReasonKey,
    bool CanManageRecording,
    string? RecordingDisabledReasonKey,
    bool CanManagePhoneAlerts,
    string? PhoneAlertsDisabledReasonKey,
    bool CanUsePersonalBuildFeatures);

public static class SmartHomeStateModel
{
    public static SmartHomeStateSnapshot Evaluate(
        bool hasHubOrCameraConfigured,
        bool isHomeAssistantConfigured,
        bool isHomeAssistantReachable,
        bool isRecordingTargetHealthy,
        bool isPersonalBuild)
    {
        if (!hasHubOrCameraConfigured)
        {
            return new SmartHomeStateSnapshot(
                State: SmartHomeSetupState.NotConfigured,
                StatusKey: "SmartHome_State_NotConfigured",
                DefaultStatusText: "No smart home hub or camera is connected yet.",
                PrimaryActionKey: "SmartHome_Action_ConnectHub",
                DefaultPrimaryActionText: "Connect Home Assistant",
                CanControlDevices: false,
                DevicesDisabledReasonKey: "SmartHome_Disabled_NotConfigured",
                CanChangeMode: false,
                ModeDisabledReasonKey: "SmartHome_Disabled_NotConfigured",
                CanManageRecording: false,
                RecordingDisabledReasonKey: "SmartHome_Disabled_NotConfigured",
                CanManagePhoneAlerts: false,
                PhoneAlertsDisabledReasonKey: "SmartHome_Disabled_NotConfigured",
                CanUsePersonalBuildFeatures: isPersonalBuild);
        }

        if (isHomeAssistantConfigured && !isHomeAssistantReachable)
        {
            return new SmartHomeStateSnapshot(
                State: SmartHomeSetupState.HomeAssistantUnreachable,
                StatusKey: "SmartHome_State_HubUnreachable",
                DefaultStatusText: "Home Assistant is unreachable or the access token was rejected.",
                PrimaryActionKey: "SmartHome_Action_ReconnectHub",
                DefaultPrimaryActionText: "Reconnect hub",
                CanControlDevices: false,
                DevicesDisabledReasonKey: "SmartHome_Disabled_HubUnreachable",
                CanChangeMode: false,
                ModeDisabledReasonKey: "SmartHome_Disabled_HubUnreachable",
                CanManageRecording: isRecordingTargetHealthy,
                RecordingDisabledReasonKey: isRecordingTargetHealthy ? null : "SmartHome_Disabled_RecordingUnavailable",
                CanManagePhoneAlerts: false,
                PhoneAlertsDisabledReasonKey: "SmartHome_Disabled_HubUnreachable",
                CanUsePersonalBuildFeatures: isPersonalBuild);
        }

        if (!isRecordingTargetHealthy)
        {
            return new SmartHomeStateSnapshot(
                State: SmartHomeSetupState.RecordingTargetUnavailable,
                StatusKey: "SmartHome_State_RecordingUnavailable",
                DefaultStatusText: "Recording location is unreachable — buffering locally on this PC.",
                PrimaryActionKey: "SmartHome_Action_CheckRecording",
                DefaultPrimaryActionText: "Check recording location",
                CanControlDevices: true,
                DevicesDisabledReasonKey: null,
                CanChangeMode: true,
                ModeDisabledReasonKey: null,
                CanManageRecording: true,
                RecordingDisabledReasonKey: null,
                CanManagePhoneAlerts: true,
                PhoneAlertsDisabledReasonKey: null,
                CanUsePersonalBuildFeatures: isPersonalBuild);
        }

        return new SmartHomeStateSnapshot(
            State: SmartHomeSetupState.Ready,
            StatusKey: "SmartHome_State_Ready",
            DefaultStatusText: "Smart home hub, cameras, and recording location are ready.",
            PrimaryActionKey: "SmartHome_Action_AddCamera",
            DefaultPrimaryActionText: "Add camera",
            CanControlDevices: true,
            DevicesDisabledReasonKey: null,
            CanChangeMode: true,
            ModeDisabledReasonKey: null,
            CanManageRecording: true,
            RecordingDisabledReasonKey: null,
            CanManagePhoneAlerts: true,
            PhoneAlertsDisabledReasonKey: null,
            CanUsePersonalBuildFeatures: isPersonalBuild);
    }
}
