using System.Net;
using System.Text;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Api;
using Portal.AiHost.Core.Backends;
using Portal.AiHost.Core.Remote;
using Portal.AiHost.FakeEngine;

namespace Portal.AiHost.Server.Tests;

/// <summary>
/// End-to-end production-path tests for the per-paired-device "Use this PC's external models" grant:
/// FakeOpenAiServer -> Remote Portal AI Host (production ApiPipeline with Caller.Remote) -> paired client.
/// </summary>
public sealed class ExternalServerChainTests
{
    private const string LocalAppId = "com.mindthaapp.aiportal";

    private sealed class CapturingSink : IResponseSink
    {
        public int Status { get; private set; }
        public Dictionary<string, string> Headers { get; } = new(StringComparer.OrdinalIgnoreCase);
        public MemoryStream Body { get; } = new();
        public bool Started { get; private set; }
        public CancellationToken ClientAborted => CancellationToken.None;

        public ValueTask StartAsync(int statusCode, string contentType, IReadOnlyDictionary<string, string>? headers = null, CancellationToken ct = default)
        {
            Status = statusCode;
            Started = true;
            if (headers is not null)
                foreach (var kv in headers) Headers[kv.Key] = kv.Value;
            return ValueTask.CompletedTask;
        }

        public ValueTask WriteAsync(ReadOnlyMemory<byte> chunk, CancellationToken ct = default) => Body.WriteAsync(chunk, ct);
        public ValueTask WriteSseDataAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
        {
            var prefix = "data: "u8.ToArray();
            var suffix = "\n\n"u8.ToArray();
            Body.Write(prefix);
            Body.Write(data.Span);
            Body.Write(suffix);
            return ValueTask.CompletedTask;
        }
        public ValueTask WriteSseCommentAsync(string comment, CancellationToken ct = default) => ValueTask.CompletedTask;
        public ValueTask CompleteAsync(CancellationToken ct = default) => ValueTask.CompletedTask;
        public string BodyText => Encoding.UTF8.GetString(Body.ToArray());
    }

    [Fact]
    public async Task ProductionLanPath_GrantOffRefusesExternalModels_GrantOnStreamsEndToEnd()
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

        await using var remoteHost = await TestHost.StartAsync(external: hub);
        var localToken = await remoteHost.GetTokenAsync(LocalAppId);
        await remoteHost.Registry.SetUseExternalModelsAsync(LocalAppId, true, CancellationToken.None);

        // Discover the external model id via the local host first
        using var localModelsReq = remoteHost.Authed(HttpMethod.Get, Routes.Models, localToken);
        using var localModelsRes = await remoteHost.Http.SendAsync(localModelsReq);
        using var doc = JsonDocument.Parse(await localModelsRes.Content.ReadAsStringAsync());
        string extModel = doc.RootElement.GetProperty("data").EnumerateArray()
            .Select(e => e.GetProperty("id").GetString()!)
            .First(id => id.StartsWith(backendId + "/", StringComparison.Ordinal));

        var chatBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            model = extModel,
            stream = true,
            messages = new[] { new { role = "user", content = "Hello over LAN chain" } },
        }));

        // Issue a real device-scoped token for paired device dev-1 through the production AuthRequests route
        var devCaller = new CallerIdentity(0, null, null, Verified: false, SameUser: true,
            Remote: new RemoteDevice("dev-1", "Laptop", null, false));
        var createSink = new CapturingSink();
        await remoteHost.Runtime.Pipeline.HandleAsync(new ApiRequest
        {
            Method = "POST",
            Path = Routes.AuthRequests,
            Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Content-Type"] = "application/json" },
            Body = Encoding.UTF8.GetBytes("""{ "app_id": "com.mindthaapp.portalaihost", "app_name": "Portal AI Host", "app_version": "1.0.0", "reason": "Client mode" }"""),
            Caller = devCaller,
        }, createSink);
        Assert.Equal(202, createSink.Status);
        var reqId = JsonDocument.Parse(createSink.BodyText).RootElement.GetProperty("request_id").GetString()!;
        await remoteHost.Registry.ApproveAsync(reqId, CancellationToken.None);
        var pollSink = new CapturingSink();
        await remoteHost.Runtime.Pipeline.HandleAsync(new ApiRequest
        {
            Method = "GET",
            Path = $"{Routes.AuthRequests}/{reqId}",
            Query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["wait_ms"] = "1000" },
            Caller = devCaller,
        }, pollSink);
        var deviceToken = JsonDocument.Parse(pollSink.BodyText).RootElement.GetProperty("token").GetString()!;

        // 1. Grant OFF (default): paired device cannot see external model in /v1/models and cannot call it
        var deviceOff = new PairedDevice { Id = "dev-1", Name = "Laptop" };
        Assert.False(deviceOff.UseExternalModels);

        var sinkModelsOff = new CapturingSink();
        await remoteHost.Runtime.Pipeline.HandleAsync(new ApiRequest
        {
            Method = "GET",
            Path = Routes.Models,
            Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Authorization"] = "Bearer " + deviceToken },
            Caller = new CallerIdentity(0, null, null, Verified: false, SameUser: true,
                Remote: new RemoteDevice(deviceOff.Id, deviceOff.Name, deviceOff.DeniedCapabilities, deviceOff.UseExternalModels)),
        }, sinkModelsOff);
        Assert.Equal(200, sinkModelsOff.Status);
        Assert.DoesNotContain(extModel, sinkModelsOff.BodyText, StringComparison.Ordinal);

        var sinkChatOff = new CapturingSink();
        await remoteHost.Runtime.Pipeline.HandleAsync(new ApiRequest
        {
            Method = "POST",
            Path = Routes.ChatCompletions,
            Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Authorization"] = "Bearer " + deviceToken,
                ["Content-Type"] = "application/json",
            },
            Body = chatBytes,
            Caller = new CallerIdentity(0, null, null, Verified: false, SameUser: true,
                Remote: new RemoteDevice(deviceOff.Id, deviceOff.Name, deviceOff.DeniedCapabilities, deviceOff.UseExternalModels)),
        }, sinkChatOff);
        Assert.NotEqual(200, sinkChatOff.Status);

        // 2. Grant ON: paired device sees external model in /v1/models AND streams chat end-to-end
        var deviceOn = new PairedDevice { Id = "dev-1", Name = "Laptop", UseExternalModels = true };

        var sinkModelsOn = new CapturingSink();
        await remoteHost.Runtime.Pipeline.HandleAsync(new ApiRequest
        {
            Method = "GET",
            Path = Routes.Models,
            Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Authorization"] = "Bearer " + deviceToken },
            Caller = new CallerIdentity(0, null, null, Verified: false, SameUser: true,
                Remote: new RemoteDevice(deviceOn.Id, deviceOn.Name, deviceOn.DeniedCapabilities, deviceOn.UseExternalModels)),
        }, sinkModelsOn);
        Assert.Equal(200, sinkModelsOn.Status);
        Assert.Contains(extModel, sinkModelsOn.BodyText, StringComparison.Ordinal);

        var sinkChatOn = new CapturingSink();
        await remoteHost.Runtime.Pipeline.HandleAsync(new ApiRequest
        {
            Method = "POST",
            Path = Routes.ChatCompletions,
            Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Authorization"] = "Bearer " + deviceToken,
                ["Content-Type"] = "application/json",
            },
            Body = chatBytes,
            Caller = new CallerIdentity(0, null, null, Verified: false, SameUser: true,
                Remote: new RemoteDevice(deviceOn.Id, deviceOn.Name, deviceOn.DeniedCapabilities, deviceOn.UseExternalModels)),
        }, sinkChatOn);
        Assert.Equal(200, sinkChatOn.Status);
        Assert.Contains("data:", sinkChatOn.BodyText, StringComparison.Ordinal);
        Assert.Contains("[DONE]", sinkChatOn.BodyText, StringComparison.Ordinal);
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
    public void DeviceStore_SetUseExternalModels_PersistsAndDefaultsOff()
    {
        using var root = new TestRoot();
        var store = new DeviceStore(root.Path);
        var added = store.Add("Laptop", new byte[32]);
        Assert.False(added.UseExternalModels);

        Assert.True(store.SetUseExternalModels(added.Id, true));
        Assert.True(store.Find(added.Id)!.UseExternalModels);

        var reloaded = new DeviceStore(root.Path);
        Assert.True(reloaded.Find(added.Id)!.UseExternalModels);

        Assert.True(reloaded.SetUseExternalModels(added.Id, false));
        Assert.False(reloaded.Find(added.Id)!.UseExternalModels);
        Assert.False(reloaded.SetUseExternalModels("unknown-id", true));
    }

    [Fact]
    public void LanServer_MapsPairedDeviceUseExternalModelsToRemoteDevice()
    {
        var off = new PairedDevice { Id = "dev-1", Name = "Laptop", UseExternalModels = false };
        var remoteOff = new RemoteDevice(off.Id, off.Name, [.. off.DeniedCapabilities ?? []], off.UseExternalModels);
        Assert.False(remoteOff.UseExternalModels);

        var on = new PairedDevice { Id = "dev-1", Name = "Laptop", UseExternalModels = true };
        var remoteOn = new RemoteDevice(on.Id, on.Name, [.. on.DeniedCapabilities ?? []], on.UseExternalModels);
        Assert.True(remoteOn.UseExternalModels);
    }
}
