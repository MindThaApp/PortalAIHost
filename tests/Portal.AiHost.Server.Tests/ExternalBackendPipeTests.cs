using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Backends;
using Portal.AiHost.FakeEngine;
using Portal.AiHost.Platform.Windows.Pipes;

namespace Portal.AiHost.Server.Tests;

/// <summary>The backends.* control messages, over the real pipe of an in-process host.</summary>
public sealed class ExternalBackendPipeTests
{
    private const string Key = "sk-pipe-test-0123456789abcdef";

    private static ExternalBackendHubOptions Options(ConcurrentQueue<string> log, params (string Profile, int Port)[] probe) => new()
    {
        Log = log.Enqueue,
        ProbePortsFor = p => probe.Where(x => x.Profile == p.Id).Select(x => x.Port).ToArray(),
    };

    private static async Task<(T Value, string Raw)> SendAsync<T>(ControlPipeClient client, string type, JsonElement? payload,
        System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> info)
    {
        var reply = await client.ExchangeAsync(type, payload);
        var raw = reply.Payload?.GetRawText() ?? "";
        return (JsonSerializer.Deserialize(raw, info)!, raw);
    }

    private static JsonElement Payload<T>(T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> info) =>
        JsonSerializer.SerializeToElement(value, info);

    [Fact]
    public async Task AddSetKeyFlagsAndRemoveNeverRevealTheKey()
    {
        using var root = new TestRoot();
        var log = new ConcurrentQueue<string>();
        await using var upstream = FakeOpenAiServer.Start(s => s.RequiredKey = Key);
        await using var harness = await ShellHarness.StartAsync(root, backendKeys: new XorSecretProtector(), external: Options(log));
        await using var client = await ControlPipeClient.ConnectAsync(harness.Paths.PipeName);
        var raws = new List<string>();
        var ctx = AiHostJsonContext.Default;

        var (empty, raw0) = await SendAsync(client, ControlTypes.BackendsGet, null, ctx.BackendListing);
        raws.Add(raw0);
        Assert.False(empty.Enabled);
        Assert.Empty(empty.Backends);
        Assert.Equal(["ollama", "lmstudio", "jan", "llamacpp", "koboldcpp", "gpt4all", "textgen", "localai", "vllm", "tabbyapi", "openwebui", BuiltInProfiles.GenericId], empty.Profiles.Select(p => p.Id));

        var (added, raw1) = await SendAsync(client, ControlTypes.BackendsAdd, Payload(new BackendAddCommand
        {
            ProfileId = BuiltInProfiles.GenericId, Name = "My server", Address = upstream.Address, Key = Key,
        }, ctx.BackendAddCommand), ctx.BackendListing);
        raws.Add(raw1);
        var backend = Assert.Single(added.Backends);
        Assert.Equal("my-server", backend.Id);
        Assert.True(backend.HasKey);
        Assert.Equal(BackendStatuses.Running, backend.Status);

        var (on, raw2) = await SendAsync(client, ControlTypes.BackendsSetEnabled,
            Payload(new BackendEnableCommand { Enabled = true }, ctx.BackendEnableCommand), ctx.BackendListing);
        raws.Add(raw2);
        Assert.True(on.Enabled);

        var (cleared, raw3) = await SendAsync(client, ControlTypes.BackendsSetKey,
            Payload(new BackendKeyCommand { Id = backend.Id, Key = null }, ctx.BackendKeyCommand), ctx.BackendListing);
        raws.Add(raw3);
        Assert.False(cleared.Backends[0].HasKey);
        Assert.Equal(BackendStatuses.NeedsKey, cleared.Backends[0].Status);

        var (keyed, raw4) = await SendAsync(client, ControlTypes.BackendsSetKey,
            Payload(new BackendKeyCommand { Id = backend.Id, Key = Key }, ctx.BackendKeyCommand), ctx.BackendListing);
        raws.Add(raw4);
        Assert.Equal(BackendStatuses.Running, keyed.Backends[0].Status);

        var (flagged, raw5) = await SendAsync(client, ControlTypes.BackendsSetModelFlags, Payload(new BackendModelFlagsCommand
        {
            Id = backend.Id, Model = "llama3.2:3b", Vision = true,
        }, ctx.BackendModelFlagsCommand), ctx.BackendListing);
        raws.Add(raw5);
        Assert.Equal(FeatureSupport.Yes, flagged.Backends[0].Models.Single(m => m.RawId == "llama3.2:3b").Features.Vision);

        var (refreshed, raw6) = await SendAsync(client, ControlTypes.BackendsRefresh,
            Payload(new BackendIdCommand { Id = backend.Id }, ctx.BackendIdCommand), ctx.BackendListing);
        raws.Add(raw6);
        Assert.Equal(2, refreshed.Backends[0].Models.Count);

        var (removed, raw7) = await SendAsync(client, ControlTypes.BackendsRemove,
            Payload(new BackendIdCommand { Id = backend.Id }, ctx.BackendIdCommand), ctx.BackendListing);
        raws.Add(raw7);
        Assert.Empty(removed.Backends);

        Assert.All(raws, r => Assert.DoesNotContain(Key, r, StringComparison.Ordinal));
        Assert.All(log, line => Assert.DoesNotContain(Key, line, StringComparison.Ordinal));
        foreach (var file in Directory.EnumerateFiles(root.Path, "*", SearchOption.AllDirectories))
        {
            Assert.DoesNotContain(Key, File.ReadAllText(file), StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("https://127.0.0.1:1234")]
    [InlineData("http://8.8.8.8:1234")]
    [InlineData("http://127.0.0.1:41890")]
    public async Task UnsafeAddressesAreRefusedOverThePipe(string address)
    {
        using var root = new TestRoot();
        await using var harness = await ShellHarness.StartAsync(root, backendKeys: new XorSecretProtector(), external: Options(new()));
        await using var client = await ControlPipeClient.ConnectAsync(harness.Paths.PipeName);
        var error = await Assert.ThrowsAsync<ControlPipeException>(() => client.ExchangeAsync(ControlTypes.BackendsAdd,
            Payload(new BackendAddCommand { ProfileId = BuiltInProfiles.GenericId, Address = address, Key = Key },
                AiHostJsonContext.Default.BackendAddCommand)));
        Assert.Equal(ErrorCodes.InvalidRequest, error.Code);
        Assert.DoesNotContain(Key, error.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(root.Path, BackendStore.FileName)));
    }

    [Fact]
    public async Task ProbeUsesOnlyTheGivenPortsAndAddsNothing()
    {
        using var root = new TestRoot();
        await using var ollama = FakeOpenAiServer.Start(s => s.Flavor = FakeOpenAiFlavor.Ollama);
        await using var harness = await ShellHarness.StartAsync(root, external: Options(new(), ("ollama", ollama.Port)));
        await using var client = await ControlPipeClient.ConnectAsync(harness.Paths.PipeName);
        var (probe, _) = await SendAsync(client, ControlTypes.BackendsProbe, null, AiHostJsonContext.Default.BackendProbeListing);
        var found = Assert.Single(probe.Results);
        Assert.True(found.Found);
        Assert.Equal("ollama", found.ProfileId);
        Assert.Equal(ollama.Address, found.Address);
        var (listing, _) = await SendAsync(client, ControlTypes.BackendsGet, null, AiHostJsonContext.Default.BackendListing);
        Assert.Empty(listing.Backends);
    }

    [Fact]
    public async Task TheGrantIsSetPerAppAndShownInTheClientList()
    {
        using var root = new TestRoot();
        await using var harness = await ShellHarness.StartAsync(root, external: Options(new()));
        await using var client = await ControlPipeClient.ConnectAsync(harness.Paths.PipeName);
        var pending = new TaskCompletionSource<PendingApproval>();
        client.ApprovalPending += (_, a) => pending.TrySetResult(a);
        var status = await client.GetStatusAsync();
        using var http = new HttpClient { BaseAddress = new Uri(status.BaseUrl!) };
        using var create = await http.PostAsync(Routes.AuthRequests, TestHost.Json(
            """{ "app_id": "com.mindthaapp.voiceportal", "app_name": "Voice Portal" }"""));
        Assert.Equal(HttpStatusCode.Accepted, create.StatusCode);
        var requestId = (await pending.Task.WaitAsync(TimeSpan.FromSeconds(5))).RequestId;
        await client.ApproveAsync(requestId);
        using (var poll = await http.GetAsync($"{Routes.AuthRequests}/{requestId}?wait_ms=1000"))
        {
            Assert.Contains("\"approved\"", await poll.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        Assert.False(Assert.Single((await client.ListClientsAsync()).Clients).UseExternalModels);

        await client.ExchangeAsync(ControlTypes.SetAppControl, Payload(new AppControlCommand
        {
            AppId = "com.mindthaapp.voiceportal", UseExternalModels = true,
        }, AiHostJsonContext.Default.AppControlCommand));
        var app = Assert.Single((await client.ListClientsAsync()).Clients);
        Assert.True(app.UseExternalModels);
        Assert.False(app.Paused);

        // Pausing keeps the grant (null means "keep").
        await client.ExchangeAsync(ControlTypes.SetAppControl, Payload(new AppControlCommand
        {
            AppId = "com.mindthaapp.voiceportal", Paused = true,
        }, AiHostJsonContext.Default.AppControlCommand));
        app = Assert.Single((await client.ListClientsAsync()).Clients);
        Assert.True(app.UseExternalModels);
        Assert.True(app.Paused);
    }

    [Fact]
    public async Task NoHttpRouteAddsABackend()
    {
        using var root = new TestRoot();
        await using var harness = await ShellHarness.StartAsync(root, external: Options(new()));
        await using var client = await ControlPipeClient.ConnectAsync(harness.Paths.PipeName);
        var status = await client.GetStatusAsync();
        using var http = new HttpClient { BaseAddress = new Uri(status.BaseUrl!) };
        foreach (var path in new[] { "/host/backends", "/v1/backends", "/host/backends/add" })
        {
            using var reply = await http.PostAsync(path, TestHost.Json("""{ "profile_id": "openai", "address": "http://127.0.0.1:9" }"""));
            Assert.NotEqual(HttpStatusCode.OK, reply.StatusCode);
        }

        Assert.False(File.Exists(Path.Combine(root.Path, BackendStore.FileName)));
    }
}
