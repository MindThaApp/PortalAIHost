using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Remote;
using Portal.AiHost.Core.Remote.Client;
using Portal.AiHost.FakeEngine;

namespace Portal.AiHost.Compat.Tests;

/// <summary>
/// The device side of pairing and the encrypted session, using the same client code the Windows tests use
/// (<see cref="DevicePairingClient"/>, <see cref="RemoteHostLink"/>), against the Linux host's real LAN listener on loopback.
/// </summary>
public sealed class PairingCompatTests : IAsyncLifetime
{
    private sealed class XorProtector : ISecretProtector
    {
        public byte[] Protect(byte[] plaintext) => plaintext.Select(b => (byte)(b ^ 0x21)).ToArray();

        public byte[] Unprotect(byte[] protectedData) => protectedData.Select(b => (byte)(b ^ 0x21)).ToArray();
    }

    private LinuxCompatHost _host = null!;
    private readonly TempFolder _device = new();
    private readonly List<IDisposable> _links = [];

    public async ValueTask InitializeAsync() =>
        _host = await LinuxCompatHost.StartAsync(new FakeEngineOptions { Reply = "paired reply" });

    public async ValueTask DisposeAsync()
    {
        foreach (var l in _links)
        {
            l.Dispose();
        }

        await _host.DisposeAsync();
        _device.Dispose();
    }

    private ClientStateStore Store() => new(_device.Path, new XorProtector());

    private static DevicePairingClient Client(ClientStateStore store) => new(new LanConnector(), store) { AllowLoopback = true };

    [LinuxFact]
    public async Task A_device_pairs_from_the_qr_text_and_pins_the_host_fingerprint()
    {
        var offer = _host.OpenPairing();
        Assert.True(PairingLink.TryParse(offer.QrText, out var link));
        var store = Store();

        var outcome = await Client(store).PairAsync(PairingTarget.FromLink(link!, "Laptop"));

        Assert.True(outcome.Succeeded, outcome.Message);
        Assert.Equal(1, await _host.PairedDeviceCountAsync());
        var saved = store.LoadRemote()!;
        Assert.Equal(offer.Fingerprint, saved.Fingerprint);
        Assert.Equal(offer.Port, saved.Port);
        Assert.NotNull(store.LoadDeviceKey());
    }

    [LinuxFact]
    public async Task A_typed_code_pairs_and_a_wrong_code_does_not()
    {
        var offer = _host.OpenPairing();
        var wrong = await Client(Store()).PairAsync(PairingTarget.FromTypedCode("127.0.0.1", offer.Port, "AAAA-BBBB-CCCC", "Laptop"));
        Assert.False(wrong.Succeeded);
        Assert.Equal(0, await _host.PairedDeviceCountAsync());

        var ok = await Client(Store()).PairAsync(PairingTarget.FromTypedCode("127.0.0.1", offer.Port, offer.Code, "Laptop"));
        Assert.True(ok.Succeeded, ok.Message);
        Assert.Equal(1, await _host.PairedDeviceCountAsync());
    }

    [LinuxFact]
    public async Task A_paired_device_gets_a_token_and_chats_over_the_encrypted_session()
    {
        var offer = _host.OpenPairing();
        var store = Store();
        Assert.True(PairingLink.TryParse(offer.QrText, out var parsed));
        Assert.True((await Client(store).PairAsync(PairingTarget.FromLink(parsed!, "Laptop"))).Succeeded);

        var link = new RemoteHostLink(store, new LanConnector(), TimeProvider.System, new RemoteHostLinkOptions { WatchNetwork = false });
        _links.Add(link);
        Assert.True(await link.ReconnectAsync());
        Assert.Equal(RemoteLinkState.Connected, link.Status.State);

        var asking = link.RequestTokenAsync();
        await _host.ApproveAsync(await _host.NextPendingRequestAsync());
        Assert.Equal(TokenOutcome.Approved, await asking);

        var models = await link.SendAsync(new RemoteRequest("GET", Routes.Models, []));
        Assert.Equal(200, models.Status);
        Assert.Contains("qwen3-30b-a3b-q4km", models.Body, StringComparison.Ordinal);

        var chat = await link.SendAsync(new RemoteRequest("POST", Routes.ChatCompletions, [],
            System.Text.Encoding.UTF8.GetBytes("""{ "messages": [ { "role": "user", "content": "Hi" } ] }""")));
        Assert.Equal(200, chat.Status);
        Assert.Contains("paired reply", chat.Body, StringComparison.Ordinal);
    }

    [LinuxFact]
    public async Task Pairing_needs_a_code_the_host_opened()
    {
        var offer = _host.OpenPairing();
        _host.Host.Remote.CancelPairing();
        var outcome = await Client(Store()).PairAsync(PairingTarget.FromTypedCode("127.0.0.1", offer.Port, offer.Code, "Laptop"));
        Assert.False(outcome.Succeeded);
        Assert.Equal(0, await _host.PairedDeviceCountAsync());
    }
}
