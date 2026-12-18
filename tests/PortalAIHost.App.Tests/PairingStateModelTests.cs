using PortalAIHost.App.ViewModels;
using Xunit;

namespace PortalAIHost.App.Tests;

public sealed class PairingStateModelTests
{
    [Fact]
    public void AwaitingLink_WhenEmptyAndNoClipboardLink_DisablesCheckWithReason()
    {
        var s = PairingStateModel.Evaluate(
            step: PairingViewModel.StepLink,
            hasLinkText: false,
            clipboardHasLink: false,
            deviceNameValid: true,
            hasError: false,
            isPaired: false);

        Assert.Equal(PairingState.AwaitingLink, s.State);
        Assert.Equal("Pairing_State_AwaitingLink", s.StatusKey);
        Assert.NotEmpty(s.DefaultStatusText);
        Assert.Equal(PairingPrimaryAction.None, s.PrimaryAction);
        Assert.Empty(s.PrimaryActionKey);
        Assert.True(s.LinkInputEnabled);
        Assert.False(s.PasteLinkEnabled);
        Assert.False(s.CheckEnabled);
        Assert.Equal("Pairing_Disabled_EmptyLink", s.CheckDisabledReasonKey);
        Assert.NotEmpty(s.DefaultCheckDisabledReason);
        Assert.False(s.DeviceNameEnabled);
        Assert.False(s.BackEnabled);
        Assert.False(s.ConfirmEnabled);
        Assert.False(s.CancelPairingEnabled);
    }

    [Fact]
    public void ClipboardLinkDetected_WhenEmptyAndClipboardHasLink_OffersPasteLink()
    {
        var s = PairingStateModel.Evaluate(
            step: PairingViewModel.StepLink,
            hasLinkText: false,
            clipboardHasLink: true,
            deviceNameValid: true,
            hasError: false,
            isPaired: false);

        Assert.Equal(PairingState.ClipboardLinkDetected, s.State);
        Assert.Equal("Pairing_State_ClipboardLinkDetected", s.StatusKey);
        Assert.Equal(PairingPrimaryAction.PasteLink, s.PrimaryAction);
        Assert.Equal("Pairing_Action_PasteLink", s.PrimaryActionKey);
        Assert.NotEmpty(s.DefaultPrimaryActionLabel);
        Assert.True(s.LinkInputEnabled);
        Assert.True(s.PasteLinkEnabled);
        Assert.False(s.CheckEnabled);
        Assert.Equal("Pairing_Disabled_EmptyLink", s.CheckDisabledReasonKey);
        Assert.False(s.ConfirmEnabled);
        Assert.False(s.CancelPairingEnabled);
    }

    [Fact]
    public void LinkReady_WhenLinkTextEntered_OffersCheckLink()
    {
        var s = PairingStateModel.Evaluate(
            step: PairingViewModel.StepLink,
            hasLinkText: true,
            clipboardHasLink: false,
            deviceNameValid: true,
            hasError: false,
            isPaired: false);

        Assert.Equal(PairingState.LinkReady, s.State);
        Assert.Equal("Pairing_State_LinkReady", s.StatusKey);
        Assert.Equal(PairingPrimaryAction.CheckLink, s.PrimaryAction);
        Assert.Equal("Pairing_Action_CheckLink", s.PrimaryActionKey);
        Assert.True(s.LinkInputEnabled);
        Assert.False(s.PasteLinkEnabled);
        Assert.True(s.CheckEnabled);
        Assert.Empty(s.CheckDisabledReasonKey);
        Assert.False(s.ConfirmEnabled);
    }

    [Fact]
    public void InvalidLink_WhenErrorOnLinkStep_ReportsInvalidLinkAndRespectsInputFlags()
    {
        var withText = PairingStateModel.Evaluate(
            step: PairingViewModel.StepLink,
            hasLinkText: true,
            clipboardHasLink: true,
            deviceNameValid: true,
            hasError: true,
            isPaired: false);

        Assert.Equal(PairingState.InvalidLink, withText.State);
        Assert.Equal("Pairing_State_InvalidLink", withText.StatusKey);
        Assert.Equal(PairingPrimaryAction.CheckLink, withText.PrimaryAction);
        Assert.True(withText.LinkInputEnabled);
        Assert.True(withText.PasteLinkEnabled);
        Assert.True(withText.CheckEnabled);
        Assert.Empty(withText.CheckDisabledReasonKey);

        var withoutText = PairingStateModel.Evaluate(
            step: PairingViewModel.StepLink,
            hasLinkText: false,
            clipboardHasLink: false,
            deviceNameValid: true,
            hasError: true,
            isPaired: false);

        Assert.Equal(PairingState.InvalidLink, withoutText.State);
        Assert.False(withoutText.CheckEnabled);
        Assert.Equal("Pairing_Disabled_EmptyLink", withoutText.CheckDisabledReasonKey);
    }

    [Fact]
    public void ReadyToConfirm_WhenOnConfirmStepWithValidName_OffersConfirm()
    {
        var s = PairingStateModel.Evaluate(
            step: PairingViewModel.StepConfirm,
            hasLinkText: true,
            clipboardHasLink: false,
            deviceNameValid: true,
            hasError: false,
            isPaired: false);

        Assert.Equal(PairingState.ReadyToConfirm, s.State);
        Assert.Equal("Pairing_State_ReadyToConfirm", s.StatusKey);
        Assert.Equal(PairingPrimaryAction.Confirm, s.PrimaryAction);
        Assert.Equal("Pairing_Action_Confirm", s.PrimaryActionKey);
        Assert.False(s.LinkInputEnabled);
        Assert.False(s.CheckEnabled);
        Assert.True(s.DeviceNameEnabled);
        Assert.True(s.BackEnabled);
        Assert.True(s.ConfirmEnabled);
        Assert.Empty(s.ConfirmDisabledReasonKey);
        Assert.False(s.CancelPairingEnabled);
    }

    [Fact]
    public void ConfirmInvalidDeviceName_DisablesConfirmWithReason()
    {
        var s = PairingStateModel.Evaluate(
            step: PairingViewModel.StepConfirm,
            hasLinkText: true,
            clipboardHasLink: false,
            deviceNameValid: false,
            hasError: false,
            isPaired: false);

        Assert.Equal(PairingState.ConfirmInvalidDeviceName, s.State);
        Assert.Equal("Pairing_State_InvalidDeviceName", s.StatusKey);
        Assert.Equal(PairingPrimaryAction.None, s.PrimaryAction);
        Assert.True(s.DeviceNameEnabled);
        Assert.True(s.BackEnabled);
        Assert.False(s.ConfirmEnabled);
        Assert.Equal("Pairing_Disabled_InvalidDeviceName", s.ConfirmDisabledReasonKey);
        Assert.NotEmpty(s.DefaultConfirmDisabledReason);
    }

    [Fact]
    public void ConfirmFailed_OffersRetryAndRespectsDeviceNameValidity()
    {
        var validName = PairingStateModel.Evaluate(
            step: PairingViewModel.StepConfirm,
            hasLinkText: true,
            clipboardHasLink: false,
            deviceNameValid: true,
            hasError: true,
            isPaired: false);

        Assert.Equal(PairingState.ConfirmFailed, validName.State);
        Assert.Equal("Pairing_State_ConfirmFailed", validName.StatusKey);
        Assert.Equal(PairingPrimaryAction.RetryConfirm, validName.PrimaryAction);
        Assert.Equal("Pairing_Action_RetryConfirm", validName.PrimaryActionKey);
        Assert.True(validName.DeviceNameEnabled);
        Assert.True(validName.BackEnabled);
        Assert.True(validName.ConfirmEnabled);
        Assert.Empty(validName.ConfirmDisabledReasonKey);

        var invalidName = PairingStateModel.Evaluate(
            step: PairingViewModel.StepConfirm,
            hasLinkText: true,
            clipboardHasLink: false,
            deviceNameValid: false,
            hasError: true,
            isPaired: false);

        Assert.Equal(PairingState.ConfirmFailed, invalidName.State);
        Assert.False(invalidName.ConfirmEnabled);
        Assert.Equal("Pairing_Disabled_InvalidDeviceName", invalidName.ConfirmDisabledReasonKey);
    }

    [Fact]
    public void Pairing_DisablesInputsAndEnablesCancelOnly()
    {
        var s = PairingStateModel.Evaluate(
            step: PairingViewModel.StepWorking,
            hasLinkText: true,
            clipboardHasLink: true,
            deviceNameValid: true,
            hasError: false,
            isPaired: false);

        Assert.Equal(PairingState.Pairing, s.State);
        Assert.Equal("Pairing_State_Pairing", s.StatusKey);
        Assert.Equal(PairingPrimaryAction.CancelPairing, s.PrimaryAction);
        Assert.Equal("Pairing_Action_Cancel", s.PrimaryActionKey);
        Assert.False(s.LinkInputEnabled);
        Assert.False(s.PasteLinkEnabled);
        Assert.False(s.CheckEnabled);
        Assert.False(s.DeviceNameEnabled);
        Assert.False(s.BackEnabled);
        Assert.False(s.ConfirmEnabled);
        Assert.True(s.CancelPairingEnabled);
    }

    [Fact]
    public void Paired_TakesPrecedenceAndOffersClose()
    {
        var s = PairingStateModel.Evaluate(
            step: PairingViewModel.StepWorking,
            hasLinkText: true,
            clipboardHasLink: true,
            deviceNameValid: true,
            hasError: true,
            isPaired: true);

        Assert.Equal(PairingState.Paired, s.State);
        Assert.Equal("Pairing_State_Paired", s.StatusKey);
        Assert.Equal(PairingPrimaryAction.Close, s.PrimaryAction);
        Assert.Equal("Pairing_Action_Close", s.PrimaryActionKey);
        Assert.False(s.LinkInputEnabled);
        Assert.False(s.DeviceNameEnabled);
        Assert.False(s.BackEnabled);
        Assert.False(s.ConfirmEnabled);
        Assert.False(s.CancelPairingEnabled);
    }

    [Fact]
    public void EveryState_HasDistinctStatusKeyAndDefaultStatusText()
    {
        var statuses = new[]
        {
            PairingStateModel.Evaluate(PairingViewModel.StepLink, false, false, true, false, false),
            PairingStateModel.Evaluate(PairingViewModel.StepLink, false, true, true, false, false),
            PairingStateModel.Evaluate(PairingViewModel.StepLink, true, false, true, false, false),
            PairingStateModel.Evaluate(PairingViewModel.StepLink, true, false, true, true, false),
            PairingStateModel.Evaluate(PairingViewModel.StepConfirm, true, false, true, false, false),
            PairingStateModel.Evaluate(PairingViewModel.StepConfirm, true, false, false, false, false),
            PairingStateModel.Evaluate(PairingViewModel.StepConfirm, true, false, true, true, false),
            PairingStateModel.Evaluate(PairingViewModel.StepWorking, true, false, true, false, false),
            PairingStateModel.Evaluate(PairingViewModel.StepWorking, true, false, true, false, true),
        };

        Assert.Equal(Enum.GetValues<PairingState>().Length, statuses.Select(x => x.State).Distinct().Count());
        Assert.Equal(statuses.Length, statuses.Select(x => x.StatusKey).Distinct().Count());
        Assert.Equal(statuses.Length, statuses.Select(x => x.DefaultStatusText).Distinct().Count());
    }
}
