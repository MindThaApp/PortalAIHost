namespace PortalAIHost.App.ViewModels;

/// <summary>Explicit state model for the Other devices settings page so every state has an honest status and valid controls.</summary>
public enum DevicesSettingsPageState
{
    Loading,
    HostUnavailable,
    Disabled,
    PublicNetwork,
    RemoteProblem,
    Pairing,
    NoDevices,
    Ready,
}

/// <summary>Single primary action offered for the current Other devices settings page state.</summary>
public enum DevicesSettingsPrimaryAction
{
    None,
    Retry,
    EnableRemote,
    OpenNetworkSettings,
    CancelPairing,
    PairDevice,
}

public sealed record DevicesSettingsStateView(
    DevicesSettingsPageState State,
    string StatusKey,
    string DefaultStatusText,
    DevicesSettingsPrimaryAction PrimaryAction,
    string? PrimaryActionKey,
    string? DefaultPrimaryActionText,
    string? PrimaryActionTooltipKey,
    string? DefaultPrimaryActionTooltip,
    bool ShowStatusBar,
    bool IsStatusError,
    bool IsStatusWarning,
    bool CanToggleRemote,
    string RemoteToggleTooltipKey,
    string DefaultRemoteToggleTooltip,
    bool CanPairDevice,
    string PairDeviceTooltipKey,
    string DefaultPairDeviceTooltip,
    bool CanEditFineTune,
    string FineTuneTooltipKey,
    string DefaultFineTuneTooltip,
    bool CanEditRelayAdmission,
    string RelayAdmissionTooltipKey,
    string DefaultRelayAdmissionTooltip,
    bool CanRotateRelayKey,
    string RotateRelayKeyTooltipKey,
    string DefaultRotateRelayKeyTooltip)
{
    public bool HasPrimaryAction => PrimaryAction != DevicesSettingsPrimaryAction.None;
}

public static class DevicesSettingsStateModel
{
    public static DevicesSettingsStateView Evaluate(
        bool isLoading,
        bool available,
        bool remoteEnabled,
        bool hasPublicNetworkWarning,
        bool hasRemoteProblem,
        bool pairingOpen,
        bool hasDevices,
        bool remoteRelay,
        bool relayAdmission)
    {
        if (isLoading)
        {
            return new DevicesSettingsStateView(
                DevicesSettingsPageState.Loading,
                "DevicesState_Loading",
                "Checking other-devices settings...",
                DevicesSettingsPrimaryAction.None,
                PrimaryActionKey: null,
                DefaultPrimaryActionText: null,
                PrimaryActionTooltipKey: null,
                DefaultPrimaryActionTooltip: null,
                ShowStatusBar: true,
                IsStatusError: false,
                IsStatusWarning: false,
                CanToggleRemote: false,
                RemoteToggleTooltipKey: "DevicesState_LoadingTip",
                DefaultRemoteToggleTooltip: "Checking other-devices settings with the host.",
                CanPairDevice: false,
                PairDeviceTooltipKey: "DevicesState_LoadingTip",
                DefaultPairDeviceTooltip: "Checking other-devices settings with the host.",
                CanEditFineTune: false,
                FineTuneTooltipKey: "DevicesState_LoadingTip",
                DefaultFineTuneTooltip: "Checking other-devices settings with the host.",
                CanEditRelayAdmission: false,
                RelayAdmissionTooltipKey: "DevicesState_LoadingTip",
                DefaultRelayAdmissionTooltip: "Checking other-devices settings with the host.",
                CanRotateRelayKey: false,
                RotateRelayKeyTooltipKey: "DevicesState_LoadingTip",
                DefaultRotateRelayKeyTooltip: "Checking other-devices settings with the host.");
        }

        if (!available)
        {
            return new DevicesSettingsStateView(
                DevicesSettingsPageState.HostUnavailable,
                "DevicesState_HostUnavailable",
                "AI Host is not running. Start the host to share it with other devices.",
                DevicesSettingsPrimaryAction.Retry,
                PrimaryActionKey: "DevicesState_Retry",
                DefaultPrimaryActionText: "Try again",
                PrimaryActionTooltipKey: "DevicesState_RetryTip",
                DefaultPrimaryActionTooltip: "Check again whether AI Host is running.",
                ShowStatusBar: true,
                IsStatusError: true,
                IsStatusWarning: false,
                CanToggleRemote: false,
                RemoteToggleTooltipKey: "DevicesState_NoHostTip",
                DefaultRemoteToggleTooltip: "Start AI Host before changing device-sharing settings.",
                CanPairDevice: false,
                PairDeviceTooltipKey: "DevicesState_NoHostTip",
                DefaultPairDeviceTooltip: "Start AI Host before changing device-sharing settings.",
                CanEditFineTune: false,
                FineTuneTooltipKey: "DevicesState_NoHostTip",
                DefaultFineTuneTooltip: "Start AI Host before changing device-sharing settings.",
                CanEditRelayAdmission: false,
                RelayAdmissionTooltipKey: "DevicesState_NoHostTip",
                DefaultRelayAdmissionTooltip: "Start AI Host before changing device-sharing settings.",
                CanRotateRelayKey: false,
                RotateRelayKeyTooltipKey: "DevicesState_NoHostTip",
                DefaultRotateRelayKeyTooltip: "Start AI Host before changing device-sharing settings.");
        }

        if (!remoteEnabled)
        {
            return new DevicesSettingsStateView(
                DevicesSettingsPageState.Disabled,
                "DevicesState_Disabled",
                "Sharing with other devices is off. Turn it on to pair phones or other PCs.",
                DevicesSettingsPrimaryAction.EnableRemote,
                PrimaryActionKey: "DevicesState_Enable",
                DefaultPrimaryActionText: "Turn on",
                PrimaryActionTooltipKey: "DevicesState_EnableTip",
                DefaultPrimaryActionTooltip: "Allow other devices on your network to connect to this PC.",
                ShowStatusBar: true,
                IsStatusError: false,
                IsStatusWarning: false,
                CanToggleRemote: true,
                RemoteToggleTooltipKey: "DevicesState_ToggleReadyTip",
                DefaultRemoteToggleTooltip: "Allow or stop other devices from using this PC.",
                CanPairDevice: false,
                PairDeviceTooltipKey: "DevicesState_PairDisabledTip",
                DefaultPairDeviceTooltip: "Turn on sharing with other devices before pairing.",
                CanEditFineTune: false,
                FineTuneTooltipKey: "DevicesState_FineTuneDisabledTip",
                DefaultFineTuneTooltip: "Turn on sharing with other devices before changing fine-tune options.",
                CanEditRelayAdmission: false,
                RelayAdmissionTooltipKey: "DevicesState_FineTuneDisabledTip",
                DefaultRelayAdmissionTooltip: "Turn on sharing with other devices before changing fine-tune options.",
                CanRotateRelayKey: false,
                RotateRelayKeyTooltipKey: "DevicesState_FineTuneDisabledTip",
                DefaultRotateRelayKeyTooltip: "Turn on sharing with other devices before changing fine-tune options.");
        }

        var canEditAdmission = remoteRelay;
        var admissionTipKey = canEditAdmission ? "DevicesState_AdmissionReadyTip" : "DevicesState_AdmissionNeedsRelayTip";
        var admissionTip = canEditAdmission
            ? "Require a relay key before devices can reach this PC away from home."
            : "Turn on away-from-home relay before changing relay key admission.";

        var canRotateKey = remoteRelay && relayAdmission;
        var rotateTipKey = canRotateKey
            ? "DevicesState_RotateReadyTip"
            : !remoteRelay
                ? "DevicesState_AdmissionNeedsRelayTip"
                : "DevicesState_RotateNeedsAdmissionTip";
        var rotateTip = canRotateKey
            ? "Create a new relay key. Devices paired with the old key will need to pair again for away-from-home access."
            : !remoteRelay
                ? "Turn on away-from-home relay before changing relay key admission."
                : "Turn on relay key admission before rotating the relay key.";

        if (hasPublicNetworkWarning)
        {
            return new DevicesSettingsStateView(
                DevicesSettingsPageState.PublicNetwork,
                "DevicesState_PublicNetwork",
                "This network is set to Public, so other devices may be blocked from connecting.",
                DevicesSettingsPrimaryAction.OpenNetworkSettings,
                PrimaryActionKey: "DevicesState_OpenNetwork",
                DefaultPrimaryActionText: "Open network settings",
                PrimaryActionTooltipKey: "DevicesState_OpenNetworkTip",
                DefaultPrimaryActionTooltip: "Open Windows network settings to switch this network to Private.",
                ShowStatusBar: true,
                IsStatusError: false,
                IsStatusWarning: true,
                CanToggleRemote: true,
                RemoteToggleTooltipKey: "DevicesState_ToggleReadyTip",
                DefaultRemoteToggleTooltip: "Allow or stop other devices from using this PC.",
                CanPairDevice: !pairingOpen,
                PairDeviceTooltipKey: pairingOpen ? "DevicesState_PairAlreadyOpenTip" : "DevicesState_PairReadyTip",
                DefaultPairDeviceTooltip: pairingOpen ? "A pairing code is already open." : "Show a code and QR to pair a phone or another PC.",
                CanEditFineTune: true,
                FineTuneTooltipKey: "DevicesState_FineTuneReadyTip",
                DefaultFineTuneTooltip: "Adjust away-from-home relay and model-switching permissions.",
                CanEditRelayAdmission: canEditAdmission,
                RelayAdmissionTooltipKey: admissionTipKey,
                DefaultRelayAdmissionTooltip: admissionTip,
                CanRotateRelayKey: canRotateKey,
                RotateRelayKeyTooltipKey: rotateTipKey,
                DefaultRotateRelayKeyTooltip: rotateTip);
        }

        if (hasRemoteProblem)
        {
            return new DevicesSettingsStateView(
                DevicesSettingsPageState.RemoteProblem,
                "DevicesState_RemoteProblem",
                "Other-devices sharing hit a problem. Check the details below or try again.",
                DevicesSettingsPrimaryAction.Retry,
                PrimaryActionKey: "DevicesState_Retry",
                DefaultPrimaryActionText: "Try again",
                PrimaryActionTooltipKey: "DevicesState_RetryStatusTip",
                DefaultPrimaryActionTooltip: "Refresh other-devices status from AI Host.",
                ShowStatusBar: true,
                IsStatusError: false,
                IsStatusWarning: true,
                CanToggleRemote: true,
                RemoteToggleTooltipKey: "DevicesState_ToggleReadyTip",
                DefaultRemoteToggleTooltip: "Allow or stop other devices from using this PC.",
                CanPairDevice: !pairingOpen,
                PairDeviceTooltipKey: pairingOpen ? "DevicesState_PairAlreadyOpenTip" : "DevicesState_PairReadyTip",
                DefaultPairDeviceTooltip: pairingOpen ? "A pairing code is already open." : "Show a code and QR to pair a phone or another PC.",
                CanEditFineTune: true,
                FineTuneTooltipKey: "DevicesState_FineTuneReadyTip",
                DefaultFineTuneTooltip: "Adjust away-from-home relay and model-switching permissions.",
                CanEditRelayAdmission: canEditAdmission,
                RelayAdmissionTooltipKey: admissionTipKey,
                DefaultRelayAdmissionTooltip: admissionTip,
                CanRotateRelayKey: canRotateKey,
                RotateRelayKeyTooltipKey: rotateTipKey,
                DefaultRotateRelayKeyTooltip: rotateTip);
        }

        if (pairingOpen)
        {
            return new DevicesSettingsStateView(
                DevicesSettingsPageState.Pairing,
                "DevicesState_Pairing",
                "Waiting for your other device to scan the code or enter the pairing digits.",
                DevicesSettingsPrimaryAction.CancelPairing,
                PrimaryActionKey: "DevicesState_CancelPairing",
                DefaultPrimaryActionText: "Cancel pairing",
                PrimaryActionTooltipKey: "DevicesState_CancelPairingTip",
                DefaultPrimaryActionTooltip: "Close the current pairing code.",
                ShowStatusBar: true,
                IsStatusError: false,
                IsStatusWarning: false,
                CanToggleRemote: true,
                RemoteToggleTooltipKey: "DevicesState_ToggleReadyTip",
                DefaultRemoteToggleTooltip: "Allow or stop other devices from using this PC.",
                CanPairDevice: false,
                PairDeviceTooltipKey: "DevicesState_PairAlreadyOpenTip",
                DefaultPairDeviceTooltip: "A pairing code is already open.",
                CanEditFineTune: true,
                FineTuneTooltipKey: "DevicesState_FineTuneReadyTip",
                DefaultFineTuneTooltip: "Adjust away-from-home relay and model-switching permissions.",
                CanEditRelayAdmission: canEditAdmission,
                RelayAdmissionTooltipKey: admissionTipKey,
                DefaultRelayAdmissionTooltip: admissionTip,
                CanRotateRelayKey: canRotateKey,
                RotateRelayKeyTooltipKey: rotateTipKey,
                DefaultRotateRelayKeyTooltip: rotateTip);
        }

        if (!hasDevices)
        {
            return new DevicesSettingsStateView(
                DevicesSettingsPageState.NoDevices,
                "DevicesState_NoDevices",
                "Ready to pair. No other devices are connected yet.",
                DevicesSettingsPrimaryAction.PairDevice,
                PrimaryActionKey: "DevicesState_Pair",
                DefaultPrimaryActionText: "Pair a device",
                PrimaryActionTooltipKey: "DevicesState_PairReadyTip",
                DefaultPrimaryActionTooltip: "Show a code and QR to pair a phone or another PC.",
                ShowStatusBar: false,
                IsStatusError: false,
                IsStatusWarning: false,
                CanToggleRemote: true,
                RemoteToggleTooltipKey: "DevicesState_ToggleReadyTip",
                DefaultRemoteToggleTooltip: "Allow or stop other devices from using this PC.",
                CanPairDevice: true,
                PairDeviceTooltipKey: "DevicesState_PairReadyTip",
                DefaultPairDeviceTooltip: "Show a code and QR to pair a phone or another PC.",
                CanEditFineTune: true,
                FineTuneTooltipKey: "DevicesState_FineTuneReadyTip",
                DefaultFineTuneTooltip: "Adjust away-from-home relay and model-switching permissions.",
                CanEditRelayAdmission: canEditAdmission,
                RelayAdmissionTooltipKey: admissionTipKey,
                DefaultRelayAdmissionTooltip: admissionTip,
                CanRotateRelayKey: canRotateKey,
                RotateRelayKeyTooltipKey: rotateTipKey,
                DefaultRotateRelayKeyTooltip: rotateTip);
        }

        return new DevicesSettingsStateView(
            DevicesSettingsPageState.Ready,
            "DevicesState_Ready",
            "Sharing is on and paired devices can use this PC.",
            DevicesSettingsPrimaryAction.None,
            PrimaryActionKey: null,
            DefaultPrimaryActionText: null,
            PrimaryActionTooltipKey: null,
            DefaultPrimaryActionTooltip: null,
            ShowStatusBar: false,
            IsStatusError: false,
            IsStatusWarning: false,
            CanToggleRemote: true,
            RemoteToggleTooltipKey: "DevicesState_ToggleReadyTip",
            DefaultRemoteToggleTooltip: "Allow or stop other devices from using this PC.",
            CanPairDevice: true,
            PairDeviceTooltipKey: "DevicesState_PairReadyTip",
            DefaultPairDeviceTooltip: "Show a code and QR to pair a phone or another PC.",
            CanEditFineTune: true,
            FineTuneTooltipKey: "DevicesState_FineTuneReadyTip",
            DefaultFineTuneTooltip: "Adjust away-from-home relay and model-switching permissions.",
            CanEditRelayAdmission: canEditAdmission,
            RelayAdmissionTooltipKey: admissionTipKey,
            DefaultRelayAdmissionTooltip: admissionTip,
            CanRotateRelayKey: canRotateKey,
            RotateRelayKeyTooltipKey: rotateTipKey,
            DefaultRotateRelayKeyTooltip: rotateTip);
    }
}
