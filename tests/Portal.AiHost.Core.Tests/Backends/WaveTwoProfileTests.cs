using System.Net;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Backends;
using Portal.AiHost.FakeEngine;

namespace Portal.AiHost.Core.Tests.Backends;

/// <summary>
/// The llama.cpp, KoboldCpp, GPT4All, text-generation-webui and LocalAI profiles (docs/design/works-with-wave2-verified.md).
/// Every server here is a fake on 127.0.0.1 and an ephemeral port; no real app is contacted.
/// </summary>
public sealed class WaveTwoProfileTests
{
    public static TheoryData<string, FakeOpenAiFlavor> Pairs => new()
    {
        { "llamacpp", FakeOpenAiFlavor.LlamaCpp },
        { "koboldcpp", FakeOpenAiFlavor.KoboldCpp },
        { "gpt4all", FakeOpenAiFlavor.Gpt4All },
        { "textgen", FakeOpenAiFlavor.TextGenWebUi },
        { "localai", FakeOpenAiFlavor.LocalAi },
    };

    private static readonly FakeOpenAiFlavor[] AllFlavors =
    [
        FakeOpenAiFlavor.Generic, FakeOpenAiFlavor.Ollama, FakeOpenAiFlavor.LmStudio, FakeOpenAiFlavor.LlamaCpp,
        FakeOpenAiFlavor.KoboldCpp, FakeOpenAiFlavor.Gpt4All, FakeOpenAiFlavor.TextGenWebUi, FakeOpenAiFlavor.LocalAi,
    ];

    [Fact]
    public void TheNewProfilesPassValidationAndKeepTheirVerifiedPorts()
    {
        Assert.Equal([9931, 8080], BuiltInProfiles.LlamaCpp.ProbePorts);
        Assert.Equal([5001], BuiltInProfiles.KoboldCpp.ProbePorts);
        Assert.Equal([4891], BuiltInProfiles.Gpt4All.ProbePorts);
        Assert.Equal([5000], BuiltInProfiles.TextGenWebUi.ProbePorts);
        Assert.Equal([8080], BuiltInProfiles.LocalAi.ProbePorts);
        foreach (var p in new[] { BuiltInProfiles.LlamaCpp, BuiltInProfiles.KoboldCpp, BuiltInProfiles.Gpt4All, BuiltInProfiles.TextGenWebUi, BuiltInProfiles.LocalAi })
        {
            Assert.Empty(BackendProfileValidator.Validate(p));
            Assert.Contains(p, BuiltInProfiles.All);
            Assert.Equal("127.0.0.1", p.ProbeHost);
            Assert.NotNull(p.Fingerprint);
            Assert.Equal(BackendDetailKind.None, p.DetailKind);
        }

        Assert.Equal(BuiltInProfiles.All.Count, BuiltInProfiles.All.Select(p => p.Id).Distinct().Count());
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public async Task EachProfileMatchesOnlyItsOwnApp(string profileId, FakeOpenAiFlavor own)
    {
        var servers = new Dictionary<FakeOpenAiFlavor, FakeOpenAiServer>();
        try
        {
            foreach (var flavor in AllFlavors)
            {
                var f = flavor;
                servers[f] = FakeOpenAiServer.Start(s => s.Flavor = f);
            }

            foreach (var (flavor, server) in servers)
            {
                using var fx = new HubFixture(probePorts: p => p.Id == profileId ? [server.Port] : []);
                var probe = await fx.Hub.ProbeAsync(CancellationToken.None);
                var mine = probe.Results.Single(r => r.ProfileId == profileId);
                Assert.Equal(flavor == own, mine.Found);
                if (flavor == own)
                {
                    Assert.Equal(BackendStatuses.Running, mine.Status);
                    Assert.Equal(2, mine.ModelCount);
                    Assert.DoesNotContain(probe.Results, r => r.ProfileId == BuiltInProfiles.GenericId);
                }
                else
                {
                    // Not this app, but an OpenAI server answers: shown as the generic profile, never under this app's name.
                    var generic = probe.Results.Single(r => r.ProfileId == BuiltInProfiles.GenericId);
                    Assert.True(generic.Found);
                    Assert.Equal(server.Address, generic.Address);
                }
            }
        }
        finally
        {
            foreach (var s in servers.Values)
            {
                await s.DisposeAsync();
            }
        }
    }

    [Theory]
    [InlineData("llamacpp", FakeOpenAiFlavor.LlamaCpp, "b7000-abc1234")]
    [InlineData("koboldcpp", FakeOpenAiFlavor.KoboldCpp, "1.99")]
    [InlineData("localai", FakeOpenAiFlavor.LocalAi, "v5.2.0")]
    [InlineData("textgen", FakeOpenAiFlavor.TextGenWebUi, null)]
    [InlineData("gpt4all", FakeOpenAiFlavor.Gpt4All, null)]
    public async Task ProbeReadsTheVersionWhereTheAppPublishesOne(string profileId, FakeOpenAiFlavor flavor, string? version)
    {
        await using var server = FakeOpenAiServer.Start(s => s.Flavor = flavor);
        using var fx = new HubFixture(probePorts: p => p.Id == profileId ? [server.Port] : []);
        var probe = await fx.Hub.ProbeAsync(CancellationToken.None);
        Assert.Equal(version, probe.Results.Single(r => r.ProfileId == profileId).Version);
    }

    [Theory]
    [MemberData(nameof(Pairs))]
    public async Task AddedAppListsItsModelsWithCapabilitiesUnknown(string profileId, FakeOpenAiFlavor flavor)
    {
        await using var server = FakeOpenAiServer.Start(s =>
        {
            s.Flavor = flavor;
            s.Models = ["qwen2.5-7b-instruct", "bge-small"];
        });
        using var fx = new HubFixture();
        var added = await fx.AddAsync(profileId, server.Address);
        Assert.Equal(BackendStatuses.Running, added.Status);
        Assert.Equal(["qwen2.5-7b-instruct", "bge-small"], added.Models.Select(m => m.RawId));
        Assert.All(added.Models, m =>
        {
            Assert.NotEqual(FeatureSupport.Yes, m.Features.Tools);
            Assert.NotEqual(FeatureSupport.Yes, m.Features.Vision);
            Assert.NotEqual(FeatureSupport.Yes, m.Features.Embeddings);
        });

        var profile = BuiltInProfiles.Find(profileId)!;
        if (!profile.EmbeddingSupport)
        {
            Assert.All(added.Models, m => Assert.Equal(FeatureSupport.No, m.Features.Embeddings));
        }
    }

    [Theory]
    [InlineData(FakeOpenAiFlavor.LlamaCpp, "llamacpp")]
    [InlineData(FakeOpenAiFlavor.LocalAi, "localai")]
    public async Task OnASharedPortTheFingerprintNamesTheApp(FakeOpenAiFlavor flavor, string expected)
    {
        await using var server = FakeOpenAiServer.Start(s => s.Flavor = flavor);
        using var fx = new HubFixture(probePorts: p => p.Id is "llamacpp" or "localai" ? [server.Port] : []);
        var probe = await fx.Hub.ProbeAsync(CancellationToken.None);
        var found = probe.Results.Where(r => r.Found).ToList();
        var only = Assert.Single(found);
        Assert.Equal(expected, only.ProfileId);
        Assert.Equal(BackendStatuses.Running, only.Status);
        Assert.Equal(server.Address, only.Address);
    }

    [Theory]
    [InlineData(FakeOpenAiFlavor.Generic)]
    [InlineData(FakeOpenAiFlavor.KoboldCpp)]
    [InlineData(FakeOpenAiFlavor.Ollama)]
    public async Task OnASharedPortAnUnknownServerShowsAsGeneric(FakeOpenAiFlavor flavor)
    {
        // KoboldCpp serves a llama.cpp-style /props; without build_info it must not be named llama.cpp.
        await using var server = FakeOpenAiServer.Start(s => s.Flavor = flavor);
        using var fx = new HubFixture(probePorts: p => p.Id is "llamacpp" or "localai" ? [server.Port] : []);
        var probe = await fx.Hub.ProbeAsync(CancellationToken.None);
        var only = Assert.Single(probe.Results, r => r.Found);
        Assert.Equal(BuiltInProfiles.GenericId, only.ProfileId);
        Assert.Equal(BuiltInProfiles.Generic.Name, only.Name);
        Assert.Equal(BackendStatuses.Running, only.Status);
        Assert.Equal(2, only.ModelCount);
        Assert.Empty(fx.Store.Snapshot().Backends);
    }

    [Fact]
    public async Task OnASharedPortAKeyRequestNamesNoApp()
    {
        await using var server = FakeOpenAiServer.Start(s =>
        {
            s.Flavor = FakeOpenAiFlavor.LlamaCpp;
            s.RequiredKey = "k-123";
        });
        using var fx = new HubFixture(probePorts: p => p.Id is "llamacpp" or "localai" ? [server.Port] : []);
        var probe = await fx.Hub.ProbeAsync(CancellationToken.None);
        var only = Assert.Single(probe.Results, r => r.Found);
        Assert.Equal(BuiltInProfiles.GenericId, only.ProfileId);
        Assert.Equal(BackendStatuses.NeedsKey, only.Status);
    }

    [Fact]
    public async Task OnItsOwnPortAKeyRequestStillNamesTheApp()
    {
        await using var server = FakeOpenAiServer.Start(s =>
        {
            s.Flavor = FakeOpenAiFlavor.TextGenWebUi;
            s.RequiredKey = "k-123";
        });
        using var fx = new HubFixture(probePorts: p => p.Id == "textgen" ? [server.Port] : []);
        var probe = await fx.Hub.ProbeAsync(CancellationToken.None);
        var only = Assert.Single(probe.Results, r => r.Found);
        Assert.Equal("textgen", only.ProfileId);
        Assert.Equal(BackendStatuses.NeedsKey, only.Status);
    }

    [Fact]
    public async Task SomethingThatIsNotAnOpenAiServerIsNotShown()
    {
        // A port that answers, but with no model list: nothing is offered.
        await using var plain = FakeOpenAiServer.Start(s => s.RedirectTo = "http://127.0.0.1:1/");
        using var fx = new HubFixture(probePorts: p => p.Id is "llamacpp" ? [plain.Port] : []);
        var probe = await fx.Hub.ProbeAsync(CancellationToken.None);
        Assert.DoesNotContain(probe.Results, r => r.Found);
    }

    [Fact]
    public async Task SharedPortProbesStayOnLoopbackAndTheProfilePorts()
    {
        await using var server = FakeOpenAiServer.Start(s => s.Flavor = FakeOpenAiFlavor.Generic);
        using var fx = new HubFixture(probePorts: p => p.Id is "llamacpp" or "localai" ? [server.Port] : []);
        await fx.Hub.ProbeAsync(CancellationToken.None);
        Assert.NotEmpty(fx.Connects.Attempts);
        Assert.All(fx.Connects.Attempts, a =>
        {
            Assert.Equal(IPAddress.Loopback, a.Address);
            Assert.Equal(server.Port, a.Port);
        });
    }
}
