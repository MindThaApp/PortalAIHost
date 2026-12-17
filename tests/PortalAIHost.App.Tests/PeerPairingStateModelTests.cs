using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;
using Xunit;

namespace PortalAIHost.App.Tests;

public sealed class PeerPairingStateModelTests
{
    private static readonly KeyStrings Strings = new();

    private static PeerHostSummary Peer(
        string id = "peer-1",
        string name = "AI Max PC",
        bool paired = true,
        bool hasToken = true,
        bool enabled = true,
        string status = BackendStatuses.Running,
        string? problem = null) => new()
    {
        Id = id,
        Name = name,
        Address = "192.168.1.50",
        Port = 47821,
        DeviceId = "dev-1",
        Paired = paired,
        HasToken = hasToken,
        Enabled = enabled,
        Status = status,
        Problem = problem,
    };

    [Fact]
    public void EvaluatePeer_Unpaired_DisablesTestAndNamesCause()
    {
        var eval = PeerPairingStateModel.EvaluatePeer(Peer(paired: false, hasToken: false, status: BackendStatuses.Unknown), isBusy: false, Strings);

        Assert.Equal(PeerPairingState.Unpaired, eval.State);
        Assert.Equal("Vm_WwPeerStateUnpaired", eval.StatusText);
        Assert.False(eval.CanTest);
        Assert.Equal("Vm_WwPeerStateUnpaired", eval.TestDisabledReason);
        Assert.False(eval.IsOffline);
        Assert.False(eval.StatusIsError);
    }

    [Fact]
    public void EvaluatePeer_Busy_IsPairingStateAndDisablesTest()
    {
        var eval = PeerPairingStateModel.EvaluatePeer(Peer(), isBusy: true, Strings);

        Assert.Equal(PeerPairingState.Pairing, eval.State);
        Assert.Equal("Vm_WwPeerStateChecking", eval.StatusText);
        Assert.False(eval.CanTest);
        Assert.Equal("Vm_WwPeerStateChecking", eval.TestDisabledReason);
    }

    [Fact]
    public void EvaluatePeer_AwaitingApproval_IsPairingStateWithDistinctStatus()
    {
        var eval = PeerPairingStateModel.EvaluatePeer(Peer(hasToken: false, status: BackendStatuses.NeedsKey), isBusy: false, Strings);

        Assert.Equal(PeerPairingState.Pairing, eval.State);
        Assert.Equal("Vm_WwPeerStateAwaitingApproval", eval.StatusText);
        Assert.True(eval.StatusNeedsAttention);
        Assert.False(eval.StatusIsError);
        Assert.False(eval.IsOffline);
        Assert.True(eval.CanTest);
    }

    [Fact]
    public void EvaluatePeer_PairedRunning_IsGoodState()
    {
        var eval = PeerPairingStateModel.EvaluatePeer(Peer(status: BackendStatuses.Running), isBusy: false, Strings);

        Assert.Equal(PeerPairingState.Paired, eval.State);
        Assert.Equal("Vm_WwStatusRunning", eval.StatusText);
        Assert.True(eval.StatusIsGood);
        Assert.False(eval.IsOffline);
        Assert.False(eval.StatusIsError);
        Assert.True(eval.CanTest);
    }

    [Fact]
    public void EvaluatePeer_Offline_IsOfflineAndDistinctFromError()
    {
        var offline = PeerPairingStateModel.EvaluatePeer(Peer(status: BackendStatuses.NotRunning), isBusy: false, Strings);
        var error = PeerPairingStateModel.EvaluatePeer(Peer(status: BackendStatuses.Error, problem: "revoked"), isBusy: false, Strings);

        Assert.Equal(PeerPairingState.Offline, offline.State);
        Assert.True(offline.IsOffline);
        Assert.False(offline.StatusIsError);
        Assert.Equal("Vm_WwStatusOffline", offline.StatusText);

        Assert.Equal(PeerPairingState.Error, error.State);
        Assert.False(error.IsOffline);
        Assert.True(error.StatusIsError);
        Assert.Equal("Vm_WwPeerErrorRevoked", error.StatusText);
        Assert.NotEqual(offline.StatusText, error.StatusText);
    }

    [Fact]
    public void EvaluatePeer_CertificateChanged_NamesCertCause()
    {
        var eval = PeerPairingStateModel.EvaluatePeer(Peer(status: BackendStatuses.Error, problem: "fingerprint_changed"), isBusy: false, Strings);

        Assert.Equal(PeerPairingState.Error, eval.State);
        Assert.True(eval.StatusIsError);
        Assert.Equal("Vm_WwPeerErrorCertChanged", eval.StatusText);
    }

    [Fact]
    public void EvaluateSection_AllFiveStatesHaveDistinctStatusAndOnePrimaryAction()
    {
        var unpaired = PeerPairingStateModel.EvaluateSection([], isPairing: false, hostAvailable: true, lastError: null, Strings);
        var pairing = PeerPairingStateModel.EvaluateSection([], isPairing: true, hostAvailable: true, lastError: null, Strings);
        var paired = PeerPairingStateModel.EvaluateSection([Peer(status: BackendStatuses.Running)], isPairing: false, hostAvailable: true, lastError: null, Strings);
        var offline = PeerPairingStateModel.EvaluateSection([Peer(status: BackendStatuses.NotRunning)], isPairing: false, hostAvailable: true, lastError: null, Strings);
        var error = PeerPairingStateModel.EvaluateSection([Peer(status: BackendStatuses.Error, problem: "revoked")], isPairing: false, hostAvailable: true, lastError: null, Strings);
        var hostDown = PeerPairingStateModel.EvaluateSection([], isPairing: false, hostAvailable: false, lastError: null, Strings);

        Assert.Equal(PeerPairingState.Unpaired, unpaired.State);
        Assert.Equal(PeerPairingPrimaryAction.PairHost, unpaired.PrimaryAction);
        Assert.True(unpaired.PrimaryActionEnabled);

        Assert.Equal(PeerPairingState.Pairing, pairing.State);
        Assert.Equal(PeerPairingPrimaryAction.None, pairing.PrimaryAction);
        Assert.False(pairing.PrimaryActionEnabled);

        Assert.Equal(PeerPairingState.Paired, paired.State);
        Assert.Equal(PeerPairingPrimaryAction.PairAnother, paired.PrimaryAction);
        Assert.True(paired.StatusIsGood);
        Assert.True(paired.PrimaryActionEnabled);

        Assert.Equal(PeerPairingState.Offline, offline.State);
        Assert.Equal(PeerPairingPrimaryAction.RetryConnection, offline.PrimaryAction);
        Assert.True(offline.PrimaryActionEnabled);

        Assert.Equal(PeerPairingState.Error, error.State);
        Assert.Equal(PeerPairingPrimaryAction.FixError, error.PrimaryAction);
        Assert.True(error.StatusIsError);
        Assert.True(error.PrimaryActionEnabled);

        Assert.Equal(PeerPairingState.Error, hostDown.State);
        Assert.Equal(PeerPairingPrimaryAction.None, hostDown.PrimaryAction);
        Assert.False(hostDown.PrimaryActionEnabled);

        var statuses = new[] { unpaired.StatusText, pairing.StatusText, paired.StatusText, offline.StatusText, error.StatusText, hostDown.StatusText };
        Assert.Equal(statuses.Length, statuses.Distinct(StringComparer.Ordinal).Count());
    }
}
