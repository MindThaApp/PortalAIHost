namespace PortalAIHost.App.ViewModels;

/// <summary>Explicit state model for the "Use my home PC" pairing dialog.</summary>
public enum PairingState
{
    AwaitingLink,
    ClipboardLinkDetected,
    LinkReady,
    InvalidLink,
    ReadyToConfirm,
    ConfirmInvalidDeviceName,
    ConfirmFailed,
    Pairing,
    Paired,
}

public enum PairingPrimaryAction
{
    None,
    PasteLink,
    CheckLink,
    Confirm,
    RetryConfirm,
    CancelPairing,
    Close,
}

public sealed record PairingStatus(
    PairingState State,
    string StatusKey,
    string DefaultStatusText,
    PairingPrimaryAction PrimaryAction,
    string PrimaryActionKey,
    string DefaultPrimaryActionLabel,
    bool LinkInputEnabled,
    bool PasteLinkEnabled,
    bool CheckEnabled,
    string CheckDisabledReasonKey,
    string DefaultCheckDisabledReason,
    bool DeviceNameEnabled,
    bool BackEnabled,
    bool ConfirmEnabled,
    string ConfirmDisabledReasonKey,
    string DefaultConfirmDisabledReason,
    bool CancelPairingEnabled);

public static class PairingStateModel
{
    private const string EmptyLinkReasonKey = "Pairing_Disabled_EmptyLink";
    private const string EmptyLinkReasonDefault = "Paste or enter a pairing link first.";
    private const string InvalidDeviceNameReasonKey = "Pairing_Disabled_InvalidDeviceName";
    private const string InvalidDeviceNameReasonDefault = "Enter a device name between 1 and 64 characters.";

    public static PairingStatus Evaluate(
        int step,
        bool hasLinkText,
        bool clipboardHasLink,
        bool deviceNameValid,
        bool hasError,
        bool isPaired)
    {
        if (isPaired)
        {
            return new PairingStatus(
                State: PairingState.Paired,
                StatusKey: "Pairing_State_Paired",
                DefaultStatusText: "Paired with your home PC.",
                PrimaryAction: PairingPrimaryAction.Close,
                PrimaryActionKey: "Pairing_Action_Close",
                DefaultPrimaryActionLabel: "Done",
                LinkInputEnabled: false,
                PasteLinkEnabled: false,
                CheckEnabled: false,
                CheckDisabledReasonKey: "",
                DefaultCheckDisabledReason: "",
                DeviceNameEnabled: false,
                BackEnabled: false,
                ConfirmEnabled: false,
                ConfirmDisabledReasonKey: "",
                DefaultConfirmDisabledReason: "",
                CancelPairingEnabled: false);
        }

        if (step == PairingViewModel.StepWorking)
        {
            return new PairingStatus(
                State: PairingState.Pairing,
                StatusKey: "Pairing_State_Pairing",
                DefaultStatusText: "Connecting to your home PC and verifying its identity.",
                PrimaryAction: PairingPrimaryAction.CancelPairing,
                PrimaryActionKey: "Pairing_Action_Cancel",
                DefaultPrimaryActionLabel: "Cancel",
                LinkInputEnabled: false,
                PasteLinkEnabled: false,
                CheckEnabled: false,
                CheckDisabledReasonKey: "",
                DefaultCheckDisabledReason: "",
                DeviceNameEnabled: false,
                BackEnabled: false,
                ConfirmEnabled: false,
                ConfirmDisabledReasonKey: "",
                DefaultConfirmDisabledReason: "",
                CancelPairingEnabled: true);
        }

        if (step == PairingViewModel.StepConfirm)
        {
            if (hasError)
            {
                return new PairingStatus(
                    State: PairingState.ConfirmFailed,
                    StatusKey: "Pairing_State_ConfirmFailed",
                    DefaultStatusText: "Pairing failed. Review the error and try again, or go back to enter a new link.",
                    PrimaryAction: PairingPrimaryAction.RetryConfirm,
                    PrimaryActionKey: "Pairing_Action_RetryConfirm",
                    DefaultPrimaryActionLabel: "Try again",
                    LinkInputEnabled: false,
                    PasteLinkEnabled: false,
                    CheckEnabled: false,
                    CheckDisabledReasonKey: "",
                    DefaultCheckDisabledReason: "",
                    DeviceNameEnabled: true,
                    BackEnabled: true,
                    ConfirmEnabled: deviceNameValid,
                    ConfirmDisabledReasonKey: deviceNameValid ? "" : InvalidDeviceNameReasonKey,
                    DefaultConfirmDisabledReason: deviceNameValid ? "" : InvalidDeviceNameReasonDefault,
                    CancelPairingEnabled: false);
            }

            if (!deviceNameValid)
            {
                return new PairingStatus(
                    State: PairingState.ConfirmInvalidDeviceName,
                    StatusKey: "Pairing_State_InvalidDeviceName",
                    DefaultStatusText: "Enter a device name between 1 and 64 characters to continue.",
                    PrimaryAction: PairingPrimaryAction.None,
                    PrimaryActionKey: "",
                    DefaultPrimaryActionLabel: "",
                    LinkInputEnabled: false,
                    PasteLinkEnabled: false,
                    CheckEnabled: false,
                    CheckDisabledReasonKey: "",
                    DefaultCheckDisabledReason: "",
                    DeviceNameEnabled: true,
                    BackEnabled: true,
                    ConfirmEnabled: false,
                    ConfirmDisabledReasonKey: InvalidDeviceNameReasonKey,
                    DefaultConfirmDisabledReason: InvalidDeviceNameReasonDefault,
                    CancelPairingEnabled: false);
            }

            return new PairingStatus(
                State: PairingState.ReadyToConfirm,
                StatusKey: "Pairing_State_ReadyToConfirm",
                DefaultStatusText: "Verify the PC name and fingerprint match your home PC, then confirm.",
                PrimaryAction: PairingPrimaryAction.Confirm,
                PrimaryActionKey: "Pairing_Action_Confirm",
                DefaultPrimaryActionLabel: "Confirm and pair",
                LinkInputEnabled: false,
                PasteLinkEnabled: false,
                CheckEnabled: false,
                CheckDisabledReasonKey: "",
                DefaultCheckDisabledReason: "",
                DeviceNameEnabled: true,
                BackEnabled: true,
                ConfirmEnabled: true,
                ConfirmDisabledReasonKey: "",
                DefaultConfirmDisabledReason: "",
                CancelPairingEnabled: false);
        }

        if (hasError)
        {
            return new PairingStatus(
                State: PairingState.InvalidLink,
                StatusKey: "Pairing_State_InvalidLink",
                DefaultStatusText: "That does not look like a valid pairing link. Copy a fresh link from your home PC.",
                PrimaryAction: PairingPrimaryAction.CheckLink,
                PrimaryActionKey: "Pairing_Action_CheckLink",
                DefaultPrimaryActionLabel: "Check link",
                LinkInputEnabled: true,
                PasteLinkEnabled: clipboardHasLink,
                CheckEnabled: hasLinkText,
                CheckDisabledReasonKey: hasLinkText ? "" : EmptyLinkReasonKey,
                DefaultCheckDisabledReason: hasLinkText ? "" : EmptyLinkReasonDefault,
                DeviceNameEnabled: false,
                BackEnabled: false,
                ConfirmEnabled: false,
                ConfirmDisabledReasonKey: "",
                DefaultConfirmDisabledReason: "",
                CancelPairingEnabled: false);
        }

        if (hasLinkText)
        {
            return new PairingStatus(
                State: PairingState.LinkReady,
                StatusKey: "Pairing_State_LinkReady",
                DefaultStatusText: "Check the pairing link to inspect your home PC's name and fingerprint.",
                PrimaryAction: PairingPrimaryAction.CheckLink,
                PrimaryActionKey: "Pairing_Action_CheckLink",
                DefaultPrimaryActionLabel: "Check link",
                LinkInputEnabled: true,
                PasteLinkEnabled: clipboardHasLink,
                CheckEnabled: true,
                CheckDisabledReasonKey: "",
                DefaultCheckDisabledReason: "",
                DeviceNameEnabled: false,
                BackEnabled: false,
                ConfirmEnabled: false,
                ConfirmDisabledReasonKey: "",
                DefaultConfirmDisabledReason: "",
                CancelPairingEnabled: false);
        }

        if (clipboardHasLink)
        {
            return new PairingStatus(
                State: PairingState.ClipboardLinkDetected,
                StatusKey: "Pairing_State_ClipboardLinkDetected",
                DefaultStatusText: "A pairing link is on your clipboard. Paste it to continue.",
                PrimaryAction: PairingPrimaryAction.PasteLink,
                PrimaryActionKey: "Pairing_Action_PasteLink",
                DefaultPrimaryActionLabel: "Paste link",
                LinkInputEnabled: true,
                PasteLinkEnabled: true,
                CheckEnabled: false,
                CheckDisabledReasonKey: EmptyLinkReasonKey,
                DefaultCheckDisabledReason: EmptyLinkReasonDefault,
                DeviceNameEnabled: false,
                BackEnabled: false,
                ConfirmEnabled: false,
                ConfirmDisabledReasonKey: "",
                DefaultConfirmDisabledReason: "",
                CancelPairingEnabled: false);
        }

        return new PairingStatus(
            State: PairingState.AwaitingLink,
            StatusKey: "Pairing_State_AwaitingLink",
            DefaultStatusText: "Paste the pairing link from your home PC to get started.",
            PrimaryAction: PairingPrimaryAction.None,
            PrimaryActionKey: "",
            DefaultPrimaryActionLabel: "",
            LinkInputEnabled: true,
            PasteLinkEnabled: false,
            CheckEnabled: false,
            CheckDisabledReasonKey: EmptyLinkReasonKey,
            DefaultCheckDisabledReason: EmptyLinkReasonDefault,
            DeviceNameEnabled: false,
            BackEnabled: false,
            ConfirmEnabled: false,
            ConfirmDisabledReasonKey: "",
            DefaultConfirmDisabledReason: "",
            CancelPairingEnabled: false);
    }
}
