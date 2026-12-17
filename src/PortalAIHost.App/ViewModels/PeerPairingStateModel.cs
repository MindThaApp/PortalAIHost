using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>Explicit state model for Host-to-Host pairing (per peer and for the pairing section).</summary>
public enum PeerPairingState
{
    Unpaired,
    Pairing,
    Paired,
    Offline,
    Error,
}

/// <summary>The single primary action offered for the current Host-to-Host pairing state.</summary>
public enum PeerPairingPrimaryAction
{
    PairHost,
    RetryConnection,
    FixError,
    PairAnother,
    None,
}

/// <summary>Evaluated UI state for the Host-to-Host pairing section.</summary>
public sealed record PeerPairingSectionEvaluation(
    PeerPairingState State,
    string StatusText,
    bool StatusIsGood,
    bool StatusNeedsAttention,
    bool StatusIsError,
    bool StatusIsQuiet,
    PeerPairingPrimaryAction PrimaryAction,
    string PrimaryActionLabel,
    string PrimaryActionTooltip,
    bool PrimaryActionEnabled,
    bool ShowPeerList);

/// <summary>Evaluated UI state for one paired peer host row.</summary>
public sealed record PeerRowEvaluation(
    PeerPairingState State,
    string StatusText,
    bool StatusIsGood,
    bool StatusNeedsAttention,
    bool StatusIsError,
    bool StatusIsQuiet,
    bool IsOffline,
    bool CanTest,
    string? TestDisabledReason);

/// <summary>
/// Pure, unit-tested state model for Host-to-Host pairing.
/// Every state produces one honest status line naming the real cause, one primary action that fixes it,
/// and never reuses one status text for different causes.
/// </summary>
public static class PeerPairingStateModel
{
    public static PeerRowEvaluation EvaluatePeer(PeerHostSummary peer, bool isBusy, IStrings s)
    {
        ArgumentNullException.ThrowIfNull(peer);
        ArgumentNullException.ThrowIfNull(s);

        if (isBusy)
        {
            return new PeerRowEvaluation(
                State: PeerPairingState.Pairing,
                StatusText: s.Get("Vm_WwPeerStateChecking"),
                StatusIsGood: false,
                StatusNeedsAttention: false,
                StatusIsError: false,
                StatusIsQuiet: true,
                IsOffline: false,
                CanTest: false,
                TestDisabledReason: s.Get("Vm_WwPeerStateChecking"));
        }

        if (!peer.Paired)
        {
            return new PeerRowEvaluation(
                State: PeerPairingState.Unpaired,
                StatusText: s.Get("Vm_WwPeerStateUnpaired"),
                StatusIsGood: false,
                StatusNeedsAttention: true,
                StatusIsError: false,
                StatusIsQuiet: false,
                IsOffline: false,
                CanTest: false,
                TestDisabledReason: s.Get("Vm_WwPeerStateUnpaired"));
        }

        if (!peer.Enabled || peer.Status == BackendStatuses.Disabled)
        {
            return new PeerRowEvaluation(
                State: PeerPairingState.Paired,
                StatusText: s.Get("Vm_WwStatusOff"),
                StatusIsGood: false,
                StatusNeedsAttention: false,
                StatusIsError: false,
                StatusIsQuiet: true,
                IsOffline: false,
                CanTest: true,
                TestDisabledReason: null);
        }

        if (peer.Status == BackendStatuses.Error)
        {
            var cause = DescribeErrorCause(peer.Problem, s);
            return new PeerRowEvaluation(
                State: PeerPairingState.Error,
                StatusText: cause,
                StatusIsGood: false,
                StatusNeedsAttention: false,
                StatusIsError: true,
                StatusIsQuiet: false,
                IsOffline: false,
                CanTest: true,
                TestDisabledReason: null);
        }

        if (peer.Status == BackendStatuses.NotRunning)
        {
            return new PeerRowEvaluation(
                State: PeerPairingState.Offline,
                StatusText: s.Get("Vm_WwStatusOffline"),
                StatusIsGood: false,
                StatusNeedsAttention: false,
                StatusIsError: false,
                StatusIsQuiet: true,
                IsOffline: true,
                CanTest: true,
                TestDisabledReason: null);
        }

        if (peer.Status == BackendStatuses.NeedsKey || !peer.HasToken)
        {
            return new PeerRowEvaluation(
                State: PeerPairingState.Pairing,
                StatusText: s.Get("Vm_WwPeerStateAwaitingApproval"),
                StatusIsGood: false,
                StatusNeedsAttention: true,
                StatusIsError: false,
                StatusIsQuiet: false,
                IsOffline: false,
                CanTest: true,
                TestDisabledReason: null);
        }

        if (peer.Status == BackendStatuses.Running)
        {
            return new PeerRowEvaluation(
                State: PeerPairingState.Paired,
                StatusText: s.Get("Vm_WwStatusRunning"),
                StatusIsGood: true,
                StatusNeedsAttention: false,
                StatusIsError: false,
                StatusIsQuiet: false,
                IsOffline: false,
                CanTest: true,
                TestDisabledReason: null);
        }

        return new PeerRowEvaluation(
            State: PeerPairingState.Paired,
            StatusText: s.Get("Vm_WwStatusUnknown"),
            StatusIsGood: false,
            StatusNeedsAttention: false,
            StatusIsError: false,
            StatusIsQuiet: true,
            IsOffline: false,
            CanTest: true,
            TestDisabledReason: null);
    }

    public static PeerPairingSectionEvaluation EvaluateSection(
        IReadOnlyList<PeerHostSummary> peers,
        bool isPairing,
        bool hostAvailable,
        string? lastError,
        IStrings s)
    {
        ArgumentNullException.ThrowIfNull(peers);
        ArgumentNullException.ThrowIfNull(s);

        if (!hostAvailable)
        {
            var reason = s.Get("Vm_WwPeerSectionHostUnavailable");
            return new PeerPairingSectionEvaluation(
                State: PeerPairingState.Error,
                StatusText: reason,
                StatusIsGood: false,
                StatusNeedsAttention: false,
                StatusIsError: true,
                StatusIsQuiet: false,
                PrimaryAction: PeerPairingPrimaryAction.None,
                PrimaryActionLabel: s.Get("Vm_WwPeerActionPair"),
                PrimaryActionTooltip: reason,
                PrimaryActionEnabled: false,
                ShowPeerList: peers.Count > 0);
        }

        if (isPairing)
        {
            var pairingText = s.Get("Vm_WwPeerSectionPairing");
            return new PeerPairingSectionEvaluation(
                State: PeerPairingState.Pairing,
                StatusText: pairingText,
                StatusIsGood: false,
                StatusNeedsAttention: true,
                StatusIsError: false,
                StatusIsQuiet: false,
                PrimaryAction: PeerPairingPrimaryAction.None,
                PrimaryActionLabel: s.Get("Vm_WwPeerActionPairing"),
                PrimaryActionTooltip: pairingText,
                PrimaryActionEnabled: false,
                ShowPeerList: peers.Count > 0);
        }

        if (peers.Count == 0)
        {
            if (!string.IsNullOrWhiteSpace(lastError))
            {
                return new PeerPairingSectionEvaluation(
                    State: PeerPairingState.Error,
                    StatusText: lastError,
                    StatusIsGood: false,
                    StatusNeedsAttention: false,
                    StatusIsError: true,
                    StatusIsQuiet: false,
                    PrimaryAction: PeerPairingPrimaryAction.PairHost,
                    PrimaryActionLabel: s.Get("Vm_WwPeerActionRetryPair"),
                    PrimaryActionTooltip: s.Get("Vm_WwPeerActionRetryPairTip"),
                    PrimaryActionEnabled: true,
                    ShowPeerList: false);
            }

            return new PeerPairingSectionEvaluation(
                State: PeerPairingState.Unpaired,
                StatusText: s.Get("Vm_WwPeerSectionUnpaired"),
                StatusIsGood: false,
                StatusNeedsAttention: false,
                StatusIsError: false,
                StatusIsQuiet: true,
                PrimaryAction: PeerPairingPrimaryAction.PairHost,
                PrimaryActionLabel: s.Get("Vm_WwPeerActionPair"),
                PrimaryActionTooltip: s.Get("Vm_WwPeerActionPairTip"),
                PrimaryActionEnabled: true,
                ShowPeerList: false);
        }

        var enabledPeers = peers.Where(p => p.Enabled).ToList();
        var errorPeer = enabledPeers.FirstOrDefault(p => p.Status == BackendStatuses.Error);
        if (errorPeer is not null)
        {
            var cause = DescribeErrorCause(errorPeer.Problem, s);
            return new PeerPairingSectionEvaluation(
                State: PeerPairingState.Error,
                StatusText: s.Format("Vm_WwPeerSectionError", errorPeer.Name, cause),
                StatusIsGood: false,
                StatusNeedsAttention: false,
                StatusIsError: true,
                StatusIsQuiet: false,
                PrimaryAction: PeerPairingPrimaryAction.FixError,
                PrimaryActionLabel: s.Get("Vm_WwPeerActionRetry"),
                PrimaryActionTooltip: s.Get("Vm_WwPeerActionRetryTip"),
                PrimaryActionEnabled: true,
                ShowPeerList: true);
        }

        if (enabledPeers.Count > 0 && enabledPeers.All(p => p.Status == BackendStatuses.NotRunning))
        {
            var status = enabledPeers.Count == 1
                ? s.Format("Vm_WwPeerSectionOfflineOne", enabledPeers[0].Name)
                : s.Format("Vm_WwPeerSectionOfflineMany", enabledPeers.Count);
            return new PeerPairingSectionEvaluation(
                State: PeerPairingState.Offline,
                StatusText: status,
                StatusIsGood: false,
                StatusNeedsAttention: false,
                StatusIsError: false,
                StatusIsQuiet: true,
                PrimaryAction: PeerPairingPrimaryAction.RetryConnection,
                PrimaryActionLabel: s.Get("Vm_WwPeerActionRetry"),
                PrimaryActionTooltip: s.Get("Vm_WwPeerActionRetryTip"),
                PrimaryActionEnabled: true,
                ShowPeerList: true);
        }

        var awaitingPeer = enabledPeers.FirstOrDefault(p => p.Status == BackendStatuses.NeedsKey || !p.HasToken);
        if (awaitingPeer is not null)
        {
            return new PeerPairingSectionEvaluation(
                State: PeerPairingState.Pairing,
                StatusText: s.Format("Vm_WwPeerSectionAwaiting", awaitingPeer.Name),
                StatusIsGood: false,
                StatusNeedsAttention: true,
                StatusIsError: false,
                StatusIsQuiet: false,
                PrimaryAction: PeerPairingPrimaryAction.RetryConnection,
                PrimaryActionLabel: s.Get("Vm_WwPeerActionCheckApproval"),
                PrimaryActionTooltip: s.Get("Vm_WwPeerActionCheckApprovalTip"),
                PrimaryActionEnabled: true,
                ShowPeerList: true);
        }

        var readyCount = enabledPeers.Count(p => p.Status == BackendStatuses.Running);
        var sectionText = readyCount > 0
            ? (readyCount == 1
                ? s.Format("Vm_WwPeerSectionPairedOne", enabledPeers.First(p => p.Status == BackendStatuses.Running).Name)
                : s.Format("Vm_WwPeerSectionPairedMany", readyCount))
            : s.Get("Vm_WwPeerSectionPairedOff");

        return new PeerPairingSectionEvaluation(
            State: PeerPairingState.Paired,
            StatusText: sectionText,
            StatusIsGood: readyCount > 0,
            StatusNeedsAttention: false,
            StatusIsError: false,
            StatusIsQuiet: readyCount == 0,
            PrimaryAction: PeerPairingPrimaryAction.PairAnother,
            PrimaryActionLabel: s.Get("Vm_WwPeerActionPair"),
            PrimaryActionTooltip: s.Get("Vm_WwPeerActionPairTip"),
            PrimaryActionEnabled: true,
            ShowPeerList: true);
    }

    private static string DescribeErrorCause(string? problem, IStrings s)
    {
        if (string.IsNullOrWhiteSpace(problem))
        {
            return s.Get("Vm_WwPeerErrorGeneric");
        }

        if (string.Equals(problem, "revoked", StringComparison.OrdinalIgnoreCase))
        {
            return s.Get("Vm_WwPeerErrorRevoked");
        }

        if (string.Equals(problem, "fingerprint_changed", StringComparison.OrdinalIgnoreCase))
        {
            return s.Get("Vm_WwPeerErrorCertChanged");
        }

        return problem;
    }
}
