using Portal.AiHost.Contracts;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>Explicit prerequisite and interaction states for the Try it page.</summary>
public enum TryItReadinessState
{
    HostOffline,
    NoModel,
    Downloading,
    HostError,
    Busy,
    ReadyEmptyPrompt,
    ReadyToSend,
}

/// <summary>Single primary recovery action shown when Try it is blocked by a prerequisite.</summary>
public enum TryItPrimaryAction
{
    None,
    StartHost,
    OpenModels,
    OpenHome,
}

/// <summary>Evaluated UI state for the Try it page.</summary>
public sealed record TryItStateResult(
    TryItReadinessState State,
    string StatusKey,
    string DefaultStatusText,
    bool ShowPrerequisiteBanner,
    TryItPrimaryAction PrimaryAction,
    string PrimaryActionKey,
    string DefaultPrimaryActionLabel,
    bool CanInteractWithPrompt,
    bool SendEnabled,
    string SendTooltipKey,
    string DefaultSendTooltip,
    bool StopVisible);

/// <summary>
/// Pure, unit-tested state model for <see cref="TryItViewModel"/>.
/// Every prerequisite and interaction state has a distinct, honest status line, one primary action
/// when blocked, and reason tooltips for disabled controls.
/// </summary>
public static class TryItStateModel
{
    public static TryItStateResult Evaluate(HostSnapshot snapshot, bool isBusy, string? prompt)
    {
        if (!snapshot.Connected || snapshot.Status is null)
        {
            return new TryItStateResult(
                TryItReadinessState.HostOffline,
                "Vm_TryStateOffline",
                "The host is not running. Start the host before asking a question.",
                ShowPrerequisiteBanner: true,
                TryItPrimaryAction.StartHost,
                "Vm_TryActionStartHost",
                "Start host",
                CanInteractWithPrompt: false,
                SendEnabled: false,
                "Vm_TrySendTipOffline",
                "Start the host before asking a question.",
                StopVisible: false);
        }

        var hostState = snapshot.Status.State;
        if (string.Equals(hostState, HostStates.NoModel, StringComparison.OrdinalIgnoreCase))
        {
            return new TryItStateResult(
                TryItReadinessState.NoModel,
                "Vm_TryStateNoModel",
                "No chat model is installed yet. Download a model in Models to try it here.",
                ShowPrerequisiteBanner: true,
                TryItPrimaryAction.OpenModels,
                "Vm_TryActionOpenModels",
                "Open Models",
                CanInteractWithPrompt: false,
                SendEnabled: false,
                "Vm_TrySendTipNoModel",
                "Install a chat model in Models first.",
                StopVisible: false);
        }

        if (string.Equals(hostState, HostStates.Downloading, StringComparison.OrdinalIgnoreCase))
        {
            return new TryItStateResult(
                TryItReadinessState.Downloading,
                "Vm_TryStateDownloading",
                "A model is still downloading. Wait for it to finish before asking a question.",
                ShowPrerequisiteBanner: true,
                TryItPrimaryAction.OpenModels,
                "Vm_TryActionOpenModels",
                "Open Models",
                CanInteractWithPrompt: false,
                SendEnabled: false,
                "Vm_TrySendTipDownloading",
                "Wait for the model download to finish.",
                StopVisible: false);
        }

        if (string.Equals(hostState, HostStates.Error, StringComparison.OrdinalIgnoreCase))
        {
            return new TryItStateResult(
                TryItReadinessState.HostError,
                "Vm_TryStateError",
                "The host reported an error and cannot answer right now. Check Home for details.",
                ShowPrerequisiteBanner: true,
                TryItPrimaryAction.OpenHome,
                "Vm_TryActionOpenHome",
                "Open Home",
                CanInteractWithPrompt: false,
                SendEnabled: false,
                "Vm_TrySendTipError",
                "Resolve the host error on Home before asking a question.",
                StopVisible: false);
        }

        if (isBusy)
        {
            return new TryItStateResult(
                TryItReadinessState.Busy,
                "Vm_TryStateBusy",
                "Generating an answer. Click Stop to cancel.",
                ShowPrerequisiteBanner: false,
                TryItPrimaryAction.None,
                "",
                "",
                CanInteractWithPrompt: false,
                SendEnabled: false,
                "Vm_TrySendTipBusy",
                "Wait for the current answer or click Stop.",
                StopVisible: true);
        }

        var hasPrompt = !string.IsNullOrWhiteSpace(prompt);
        if (!hasPrompt)
        {
            return new TryItStateResult(
                TryItReadinessState.ReadyEmptyPrompt,
                "Vm_TryStateReadyEmpty",
                "Ready. Type a question or pick a suggestion to test the model.",
                ShowPrerequisiteBanner: false,
                TryItPrimaryAction.None,
                "",
                "",
                CanInteractWithPrompt: true,
                SendEnabled: false,
                "Vm_TrySendTipEmpty",
                "Type a question first.",
                StopVisible: false);
        }

        return new TryItStateResult(
            TryItReadinessState.ReadyToSend,
            "Vm_TryStateReady",
            "Ready to ask the active model.",
            ShowPrerequisiteBanner: false,
            TryItPrimaryAction.None,
            "",
            "",
            CanInteractWithPrompt: true,
            SendEnabled: true,
            "Vm_TrySendTipReady",
            "Ask the active model (Ctrl+Enter).",
            StopVisible: false);
    }
}
