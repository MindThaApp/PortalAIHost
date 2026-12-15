using System.Net;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Backends;
using Portal.AiHost.Core.Remote;
using Portal.AiHost.Core.Runtime;
using Portal.AiHost.FakeEngine;

namespace Portal.AiHost.Server.Tests;

/// <summary>
/// Security and end-to-end tests for the per-paired-device "Use this PC's external models" grant
/// (client-mode Portal AI Host -> remote Portal AI Host -> external OpenAI-compatible server).
/// </summary>
public sealed class ExternalServerChainTests
{
    private const string LocalAppId = "com.mindthaapp.aiportal";

    [Fact]
    public async Task PairedDeviceGrant_OffByDefault_RefusesRemoteClient()
    {
        using var root = new TestRoot();
        await using var upstream = FakeOpenAiServer.Start();
        using var hub = new ExternalBackendHub(new BackendStore(root.Path, new XorSecretProtector()), new ExternalBackendHubOptions { ProbePortsFor = _ => [] });
        await hub.AddAsync(new BackendAddCommand { ProfileId = BuiltInProfiles.LmStudio.Id, Address = upstream.Address }, CancellationToken.None);
        await hub.SetEnabledAsync(new BackendEnableCommand { Enabled = true }, CancellationToken.None);
        await using var remoteHost = await TestHost.StartAsync(external: hub);

        var device = new PairedDevice { Id = "dev-1", Name = "Laptop" };
        Assert.False(device.UseExternalModels);

        var principal = new ClientPrincipal(AiHostRuntime.ClientModeAppId, device.Id, Transport.Lan, "tok-1");
        var remote = new RemoteDevice(device.Id, device.Name, device.DeniedCapabilities, device.UseExternalModels);

        Assert.False(remoteHost.Runtime.ExternalAllowed(principal, remote));
        Assert.False(remoteHost.Runtime.ExternalAllowed(principal));
    }

    [Fact]
    public async Task PairedDeviceGrant_On_AllowsClientModeHostOnly_RefusesOtherAppsOnSameDevice()
    {
        using var root = new TestRoot();
        await using var upstream = FakeOpenAiServer.Start();
        using var hub = new ExternalBackendHub(new BackendStore(root.Path, new XorSecretProtector()), new ExternalBackendHubOptions { ProbePortsFor = _ => [] });
        await hub.AddAsync(new BackendAddCommand { ProfileId = BuiltInProfiles.LmStudio.Id, Address = upstream.Address }, CancellationToken.None);
        await hub.SetEnabledAsync(new BackendEnableCommand { Enabled = true }, CancellationToken.None);
        await using var remoteHost = await TestHost.StartAsync(external: hub);

        var remote = new RemoteDevice("dev-1", "Laptop", DeniedCapabilities: null, UseExternalModels: true);

        var clientModeHost = new ClientPrincipal(AiHostRuntime.ClientModeAppId, "dev-1", Transport.Lan, "tok-1");
        Assert.True(remoteHost.Runtime.ExternalAllowed(clientModeHost, remote));

        var otherAppOnSameDevice = new ClientPrincipal("com.mindthaapp.voiceportal", "dev-1", Transport.Lan, "tok-2");
        Assert.False(remoteHost.Runtime.ExternalAllowed(otherAppOnSameDevice, remote));
    }

    [Fact]
    public void PairedDeviceGrant_HonoursDeniedCapabilitiesList()
    {
        var device = new PairedDevice
        {
            Id = "dev-1",
            Name = "Laptop",
            UseExternalModels = true,
            DeniedCapabilities = [DeviceCapabilities.Chat],
        };

        var refusal = DeviceGate.CheckCapability(device, "POST", Routes.ChatCompletions);
        Assert.NotNull(refusal);
        Assert.Equal(ErrorCodes.CapabilityNotAllowed, refusal.Code);
    }

    [Fact]
    public async Task ExternalServer_StreamingPassesThroughEndToEnd_AndFailsHonestlyWithoutSilentFallbackWhenDown()
    {
        using var root = new TestRoot();
        await using var upstream = FakeOpenAiServer.Start();
        using var hub = new ExternalBackendHub(new BackendStore(root.Path, new XorSecretProtector()), new ExternalBackendHubOptions { ProbePortsFor = _ => [] });
        var listing = await hub.AddAsync(new BackendAddCommand
        {
            ProfileId = BuiltInProfiles.GenericId,
            Address = upstream.Address,
            Name = "ext",
        }, CancellationToken.None);
        var backendId = listing.Backends[0].Id;
        await hub.SetEnabledAsync(new BackendEnableCommand { Enabled = true }, CancellationToken.None);

        await using var host = await TestHost.StartAsync(external: hub);
        var token = await host.GetTokenAsync(LocalAppId);
        await host.Registry.SetUseExternalModelsAsync(LocalAppId, true, CancellationToken.None);

        using var modelsReq = host.Authed(HttpMethod.Get, Routes.Models, token);
        using var modelsRes = await host.Http.SendAsync(modelsReq);
        Assert.Equal(HttpStatusCode.OK, modelsRes.StatusCode);
        using var doc = JsonDocument.Parse(await modelsRes.Content.ReadAsStringAsync());
        string extModel = doc.RootElement.GetProperty("data").EnumerateArray()
            .Select(e => e.GetProperty("id").GetString()!)
            .First(id => id.StartsWith(backendId + "/", StringComparison.Ordinal));

        var chatBody = JsonSerializer.Serialize(new
        {
            model = extModel,
            stream = true,
            messages = new[] { new { role = "user", content = "Hello chain" } },
        });
        using var streamReq = host.Authed(HttpMethod.Post, Routes.ChatCompletions, token, chatBody);
        using var streamRes = await host.Http.SendAsync(streamReq);
        Assert.Equal(HttpStatusCode.OK, streamRes.StatusCode);
        var sse = await streamRes.Content.ReadAsStringAsync();
        Assert.Contains("data:", sse, StringComparison.Ordinal);
        Assert.Contains("[DONE]", sse, StringComparison.Ordinal);

        // Now shut down the external server: a request for that specific external model must fail honestly, never fall back silently.
        await upstream.DisposeAsync();
        var nonStreamBody = JsonSerializer.Serialize(new
        {
            model = extModel,
            stream = false,
            messages = new[] { new { role = "user", content = "Hello after shutdown" } },
        });
        using var downReq = host.Authed(HttpMethod.Post, Routes.ChatCompletions, token, nonStreamBody);
        using var downRes = await host.Http.SendAsync(downReq);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, downRes.StatusCode);
        var errBody = await downRes.Content.ReadAsStringAsync();
        Assert.Contains(ErrorCodes.BackendUnavailable, errBody, StringComparison.Ordinal);
    }
}
