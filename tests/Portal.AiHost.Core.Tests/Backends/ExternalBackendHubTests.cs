using System.Net;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Backends;
using Portal.AiHost.FakeEngine;

namespace Portal.AiHost.Core.Tests.Backends;

public sealed class ExternalBackendHubTests
{
    private static readonly string[] AllFeatures = ["tools", "json_schema", "vision", "reasoning", "embeddings"];

    private static string Feature(ExternalModelFeatures f, string name) => name switch
    {
        "tools" => f.Tools,
        "json_schema" => f.JsonSchema,
        "vision" => f.Vision,
        "reasoning" => f.Reasoning,
        _ => f.Embeddings,
    };

    [Fact]
    public async Task AGenericServerListsItsModelsWithNothingClaimed()
    {
        await using var server = FakeOpenAiServer.Start();
        using var fx = new HubFixture();
        var added = await fx.AddAsync(BuiltInProfiles.GenericId, server.Address, name: "Test server");
        Assert.Equal("test-server", added.Id);
        Assert.Equal(BackendStatuses.Running, added.Status);
        Assert.Equal(2, added.Models.Count);

        // The main switch is off by default: nothing reaches apps until the user turns it on.
        Assert.False(fx.Hub.Enabled);
        Assert.Empty(fx.Hub.ListForApps());

        await fx.SwitchOnAsync();
        var models = fx.Hub.ListForApps();
        Assert.Equal(["test-server/llama3.2:3b", "test-server/nomic-embed-text"], models.Select(m => m.Id));
        Assert.All(models, m => Assert.All(AllFeatures, f => Assert.NotEqual(FeatureSupport.Yes, Feature(m.Features, f))));
        Assert.All(models, m => Assert.Equal(ModelKinds.Chat, m.Kind));
        Assert.All(fx.Hub.ModelEntries(), e =>
        {
            Assert.Equal(ModelSources.External, e.Source);
            Assert.Equal("test-server", e.Backend);
        });
    }

    [Fact]
    public async Task OllamaDetailsGiveKindsFeaturesAndVersion()
    {
        await using var server = FakeOpenAiServer.Start(s =>
        {
            s.Flavor = FakeOpenAiFlavor.Ollama;
            s.OllamaCapabilities["llama3.2:3b"] = ["completion", "tools", "vision"];
        });
        using var fx = new HubFixture();
        var added = await fx.AddAsync("ollama", server.Address);
        Assert.Equal("ollama", added.Id);
        Assert.Equal("0.9.1", added.Version);

        var chat = added.Models.Single(m => m.RawId == "llama3.2:3b");
        Assert.Equal(ModelKinds.Chat, chat.Kind);
        Assert.Equal(FeatureSupport.Yes, chat.Features.Tools);
        Assert.Equal(FeatureSupport.Yes, chat.Features.Vision);
        Assert.Equal(FeatureSupport.No, chat.Features.Reasoning);
        Assert.Equal(FeatureSupport.Unknown, chat.Features.JsonSchema);
        Assert.Equal(8192, chat.ContextTokens);

        var embed = added.Models.Single(m => m.RawId == "nomic-embed-text");
        Assert.Equal(ModelKinds.Embedding, embed.Kind);
        Assert.Equal(FeatureSupport.Yes, embed.Features.Embeddings);
        Assert.Equal(2, server.RequestsTo("/api/show").Count());
    }

    [Fact]
    public async Task LmStudioDetailsComeFromItsV0List()
    {
        await using var server = FakeOpenAiServer.Start(s =>
        {
            s.Flavor = FakeOpenAiFlavor.LmStudio;
            s.Models = ["qwen2-vl", "text-embedding-nomic"];
            s.LmStudioTypes["qwen2-vl"] = "vlm";
            s.LmStudioTypes["text-embedding-nomic"] = "embeddings";
        });
        using var fx = new HubFixture();
        var added = await fx.AddAsync("lmstudio", server.Address);

        var vlm = added.Models.Single(m => m.RawId == "qwen2-vl");
        Assert.Equal(FeatureSupport.Yes, vlm.Features.Vision);
        Assert.True(vlm.Loaded);
        Assert.Equal(32768, vlm.ContextTokens);
        var embed = added.Models.Single(m => m.RawId == "text-embedding-nomic");
        Assert.Equal(ModelKinds.Embedding, embed.Kind);
        Assert.False(embed.Loaded);
    }

    [Fact]
    public async Task JanReportsNothingSoEverythingStaysUnknownExceptEmbeddings()
    {
        await using var server = FakeOpenAiServer.Start(s => s.Models = ["llama3.2-3b-instruct"]);
        using var fx = new HubFixture();
        var added = await fx.AddAsync("jan", server.Address);
        var m = Assert.Single(added.Models);
        Assert.Equal(FeatureSupport.Unknown, m.Features.Tools);
        Assert.Equal(FeatureSupport.Unknown, m.Features.Vision);
        Assert.Equal(FeatureSupport.No, m.Features.Embeddings);
    }

    [Fact]
    public async Task UserTicksShowAndHiddenModelsVanish()
    {
        await using var server = FakeOpenAiServer.Start();
        using var fx = new HubFixture();
        var added = await fx.AddAsync(BuiltInProfiles.GenericId, server.Address, name: "srv");
        await fx.SwitchOnAsync();

        var listing = fx.Hub.SetModelFlags(new BackendModelFlagsCommand { Id = added.Id, Model = "llama3.2:3b", Tools = true });
        var model = listing.Backends[0].Models.Single(x => x.RawId == "llama3.2:3b");
        Assert.Equal(FeatureSupport.Yes, model.Features.Tools);
        Assert.Equal(FeatureSupport.Unknown, model.Reported.Tools);
        Assert.True(model.Manual.Tools);

        fx.Hub.SetModelFlags(new BackendModelFlagsCommand { Id = added.Id, Model = "nomic-embed-text", Embeddings = true });
        Assert.Equal(ModelKinds.Embedding, fx.Hub.ListForApps().Single(x => x.Id == "srv/nomic-embed-text").Kind);

        fx.Hub.SetModelFlags(new BackendModelFlagsCommand { Id = added.Id, Model = "llama3.2:3b", Hidden = true });
        Assert.DoesNotContain(fx.Hub.ListForApps(), x => x.Id == "srv/llama3.2:3b");
        await Assert.ThrowsAsync<ApiException>(() => fx.Hub.ResolveAsync("srv/llama3.2:3b", CancellationToken.None));

        // Clearing every setting removes the record again.
        fx.Hub.SetModelFlags(new BackendModelFlagsCommand { Id = added.Id, Model = "llama3.2:3b", Hidden = false, Tools = false });
        Assert.DoesNotContain(fx.Store.Snapshot().Backends[0].Models, x => x.Id == "llama3.2:3b");
    }

    [Fact]
    public async Task HostileIdsAreLeftOutAndNamesCleaned()
    {
        var longId = new string('m', ExternalModelIds.MaxRawIdLength + 1);
        await using var server = FakeOpenAiServer.Start(s => s.Models = ["good", "bad\u0000id", "rtl‮exe.gnp", longId, " padded", "good"]);
        using var fx = new HubFixture();
        var added = await fx.AddAsync(BuiltInProfiles.GenericId, server.Address, name: "<script>Srv\u0007");
        Assert.Equal(["good"], added.Models.Select(m => m.RawId));
        Assert.DoesNotContain('\u0007', added.Name);
    }

    [Fact]
    public async Task ADownBackendHidesItsModelsAndAnswers503()
    {
        var server = FakeOpenAiServer.Start();
        var address = server.Address;
        using var fx = new HubFixture();
        var added = await fx.AddAsync(BuiltInProfiles.GenericId, address, name: "srv");
        await fx.SwitchOnAsync();
        Assert.NotEmpty(fx.Hub.ListForApps());

        await server.DisposeAsync();
        fx.Hub.MarkStale(added.Id, BackendStatuses.Running);
        await fx.Hub.EnsureFreshAsync(CancellationToken.None);
        Assert.Empty(fx.Hub.ListForApps());

        var ex = await Assert.ThrowsAsync<ApiException>(() => fx.Hub.ResolveAsync("srv/llama3.2:3b", CancellationToken.None));
        Assert.Equal(ErrorCodes.BackendUnavailable, ex.Code);
        Assert.Equal(5000, ex.RetryAfterMs);
    }

    [Fact]
    public async Task AClosedPortIsNotRunning()
    {
        int port;
        await using (var gone = FakeOpenAiServer.Start())
        {
            port = gone.Port;
        }

        using var fx = new HubFixture();
        var added = await fx.AddAsync(BuiltInProfiles.GenericId, $"http://127.0.0.1:{port}", name: "srv");
        Assert.Equal(BackendStatuses.NotRunning, added.Status);
        Assert.Empty(added.Models);
    }

    [Fact]
    public async Task AWrongOrMissingKeyIsNeedsKeyAndTheRightKeyWorks()
    {
        const string key = "sk-local-abcdef0123456789";
        await using var server = FakeOpenAiServer.Start(s => s.RequiredKey = key);
        using var fx = new HubFixture();
        var added = await fx.AddAsync(BuiltInProfiles.GenericId, server.Address, name: "srv");
        Assert.Equal(BackendStatuses.NeedsKey, added.Status);
        Assert.False(added.HasKey);

        var listing = await fx.Hub.SetKeyAsync(new BackendKeyCommand { Id = added.Id, Key = key }, CancellationToken.None);
        Assert.True(listing.Backends[0].HasKey);
        Assert.Equal(BackendStatuses.Running, listing.Backends[0].Status);
        Assert.Contains(server.Requests, r => r.Headers.TryGetValue("Authorization", out var a) && a == "Bearer " + key);

        Assert.All(fx.Logs, line => Assert.DoesNotContain(key, line, StringComparison.Ordinal));
        Assert.DoesNotContain(key, System.Text.Json.JsonSerializer.Serialize(listing, AiHostJsonContext.Default.BackendListing),
            StringComparison.Ordinal);
        Assert.DoesNotContain(key, new BackendKeyCommand { Id = "x", Key = key }.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(key, new BackendAddCommand { ProfileId = "openai", Key = key }.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ServerErrorsOversizedAndSlowRepliesAreHandled()
    {
        await using var oversized = FakeOpenAiServer.Start(s => s.Models = Enumerable.Range(0, 2000).Select(i => "model-" + i).ToList());
        using (var fx = new HubFixture(maxListBytes: 4096))
        {
            var added = await fx.AddAsync(BuiltInProfiles.GenericId, oversized.Address, name: "big");
            Assert.Equal(BackendStatuses.Error, added.Status);
            Assert.Empty(added.Models);
        }

        await using var slow = FakeOpenAiServer.Start(s => s.Delay = TimeSpan.FromSeconds(3));
        using (var fx = new HubFixture(listTimeout: TimeSpan.FromMilliseconds(300)))
        {
            var started = DateTime.UtcNow;
            var added = await fx.AddAsync(BuiltInProfiles.GenericId, slow.Address, name: "slow");
            Assert.Equal(BackendStatuses.NotRunning, added.Status);
            Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(2.5));
        }

        await using var redirect = FakeOpenAiServer.Start(s => s.RedirectTo = "http://example.com/v1/models");
        using (var fx = new HubFixture())
        {
            var added = await fx.AddAsync(BuiltInProfiles.GenericId, redirect.Address, name: "moved");
            Assert.Equal(BackendStatuses.Error, added.Status);
            Assert.All(fx.Connects.Attempts, a => Assert.True(LoopbackGuard.IsAllowedAddress(a.Address)));
        }
    }

    [Fact]
    public async Task ANameThatResolvesElsewhereIsRefusedOnAddAndOnEveryCall()
    {
        await using var server = FakeOpenAiServer.Start();
        using var fx = new HubFixture();
        fx.Resolver.Map["remote.test"] = [IPAddress.Parse("192.168.1.5")];
        var refused = await Assert.ThrowsAsync<ApiException>(() =>
            fx.AddAsync(BuiltInProfiles.GenericId, $"http://remote.test:{server.Port}", name: "remote"));
        Assert.Equal(ErrorCodes.InvalidRequest, refused.Code);
        Assert.Empty(fx.Store.Snapshot().Backends);

        fx.Resolver.Map["rebind.test"] = [IPAddress.Loopback];
        var added = await fx.AddAsync(BuiltInProfiles.GenericId, $"http://rebind.test:{server.Port}", name: "rebind");
        Assert.Equal(BackendStatuses.Running, added.Status);

        fx.Resolver.Map["rebind.test"] = [IPAddress.Parse("10.0.0.5")];
        var requests = server.Requests.Count;
        var listing = await fx.Hub.RefreshAsync(added.Id, CancellationToken.None);
        Assert.Equal(BackendStatuses.Error, listing.Backends[0].Status);
        Assert.Equal(requests, server.Requests.Count);
        Assert.All(fx.Connects.Attempts, a => Assert.True(LoopbackGuard.IsAllowedAddress(a.Address)));
    }

    [Theory]
    [InlineData("https://127.0.0.1:1234")]
    [InlineData("http://10.0.0.5:1234")]
    [InlineData("http://127.0.0.1:41890")]
    public async Task UnsafeAddressesAreRefusedOnAdd(string address)
    {
        using var fx = new HubFixture();
        var ex = await Assert.ThrowsAsync<ApiException>(() => fx.AddAsync(BuiltInProfiles.GenericId, address));
        Assert.Equal(ErrorCodes.InvalidRequest, ex.Code);
        Assert.Empty(fx.Connects.Attempts);
    }

    [Fact]
    public async Task TheSameAddressCannotBeAddedTwiceAndIdsStayUnique()
    {
        await using var a = FakeOpenAiServer.Start();
        await using var b = FakeOpenAiServer.Start();
        using var fx = new HubFixture();
        Assert.Equal("srv", (await fx.AddAsync(BuiltInProfiles.GenericId, a.Address, name: "srv")).Id);
        Assert.Equal("srv-2", (await fx.AddAsync(BuiltInProfiles.GenericId, b.Address, name: "srv")).Id);
        await Assert.ThrowsAsync<ApiException>(() => fx.AddAsync(BuiltInProfiles.GenericId, a.Address, name: "again"));

        var after = fx.Hub.Remove("srv");
        Assert.Equal(["srv-2"], after.Backends.Select(x => x.Id));
        Assert.Equal(ErrorCodes.NotFound, Assert.Throws<ApiException>(() => fx.Hub.Remove("srv")).Code);
    }

    [Fact]
    public async Task ADisabledBackendOrSwitchHidesModels()
    {
        await using var server = FakeOpenAiServer.Start();
        using var fx = new HubFixture();
        var added = await fx.AddAsync(BuiltInProfiles.GenericId, server.Address, name: "srv");
        await fx.SwitchOnAsync();
        Assert.NotEmpty(fx.Hub.ListForApps());

        var listing = await fx.Hub.SetEnabledAsync(new BackendEnableCommand { Id = added.Id, Enabled = false }, CancellationToken.None);
        Assert.Equal(BackendStatuses.Disabled, listing.Backends[0].Status);
        Assert.Empty(fx.Hub.ListForApps());
        Assert.Equal(ErrorCodes.ModelNotFound,
            (await Assert.ThrowsAsync<ApiException>(() => fx.Hub.ResolveAsync("srv/llama3.2:3b", CancellationToken.None))).Code);

        await fx.Hub.SetEnabledAsync(new BackendEnableCommand { Id = added.Id, Enabled = true }, CancellationToken.None);
        await fx.Hub.SetEnabledAsync(new BackendEnableCommand { Id = null, Enabled = false }, CancellationToken.None);
        Assert.Empty(fx.Hub.ListForApps());
    }

    [Fact]
    public async Task ProbingTriesOnlyTheProfilePortsOnLoopbackAndSavesNothing()
    {
        await using var ollama = FakeOpenAiServer.Start(s => s.Flavor = FakeOpenAiFlavor.Ollama);
        await using var other = FakeOpenAiServer.Start(s => s.Flavor = FakeOpenAiFlavor.Generic);
        using var fx = new HubFixture(probePorts: p => p.Id switch
        {
            "ollama" => [ollama.Port],
            "lmstudio" => [other.Port],
            _ => [],
        });

        var probe = await fx.Hub.ProbeAsync(CancellationToken.None);
        var found = probe.Results.Single(r => r.ProfileId == "ollama");
        Assert.True(found.Found);
        Assert.Equal(BackendStatuses.Running, found.Status);
        Assert.Equal("0.9.1", found.Version);
        Assert.Equal(2, found.ModelCount);
        Assert.False(probe.Results.Single(r => r.ProfileId == "lmstudio").Found);
        Assert.Empty(fx.Store.Snapshot().Backends);
        Assert.All(fx.Connects.Attempts, a =>
        {
            Assert.Equal(IPAddress.Loopback, a.Address);
            Assert.Contains(a.Port, new[] { ollama.Port, other.Port });
        });
    }

    [Fact]
    public async Task WithoutAnOverrideOnlyTheBuiltInPortsAreTried()
    {
        // Every attempt is recorded and refused before a socket opens: no real app on this PC is contacted.
        using var fx = new HubFixture(refuseConnects: true, defaultProbePorts: true);
        var probe = await fx.Hub.ProbeAsync(CancellationToken.None);
        Assert.All(probe.Results, r => Assert.False(r.Found));
        Assert.Equal(new[] { 1234, 1337, 4891, 5000, 5001, 8000, 8080, 9931, 11434 },fx.Connects.Attempts.Select(a => a.Port).Distinct().Order());
        Assert.All(fx.Connects.Attempts, a => Assert.Equal(IPAddress.Loopback, a.Address));
    }

    [Fact]
    public async Task ChangesRaiseTheChangedEvent()
    {
        await using var server = FakeOpenAiServer.Start();
        using var fx = new HubFixture();
        var raised = 0;
        fx.Hub.Changed += (_, _) => Interlocked.Increment(ref raised);
        await fx.AddAsync(BuiltInProfiles.GenericId, server.Address, name: "srv");
        await fx.SwitchOnAsync();
        Assert.True(raised >= 1);
    }

    [Fact]
    public async Task NoBackgroundTimerAndNoCallWhileOff()
    {
        await using var server = FakeOpenAiServer.Start();
        using var fx = new HubFixture();
        await fx.AddAsync(BuiltInProfiles.GenericId, server.Address, name: "srv");
        var count = server.Requests.Count;

        // The switch is off: listing for apps does not call the app.
        await fx.Hub.EnsureFreshAsync(CancellationToken.None);
        await Task.Delay(300);
        Assert.Equal(count, server.Requests.Count);
    }
}
