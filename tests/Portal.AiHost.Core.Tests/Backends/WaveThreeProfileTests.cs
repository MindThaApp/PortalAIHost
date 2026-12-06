using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Backends;
using Portal.AiHost.FakeEngine;

namespace Portal.AiHost.Core.Tests.Backends;

/// <summary>The vLLM profile (docs/design/works-with-wave2-verified.md, "Wave 3"). Fakes on 127.0.0.1 only; no real app is contacted.</summary>
public sealed class WaveThreeProfileTests
{
    [Fact]
    public void TheVllmProfilePassesValidationOnItsDocumentedPort()
    {
        var p = BuiltInProfiles.Vllm;
        Assert.Empty(BackendProfileValidator.Validate(p));
        Assert.Contains(p, BuiltInProfiles.All);
        Assert.Equal([8000], p.ProbePorts);
        Assert.Equal(BackendAuthKinds.Bearer, p.Auth);
    }

    [Fact]
    public async Task VllmIsNamedOnlyWhenItsOwnerFieldMatches()
    {
        await using var vllm = FakeOpenAiServer.Start(s => s.Flavor = FakeOpenAiFlavor.Vllm);
        using (var fx = new HubFixture(probePorts: p => p.Id == "vllm" ? [vllm.Port] : []))
        {
            var probe = await fx.Hub.ProbeAsync(CancellationToken.None);
            var only = Assert.Single(probe.Results, r => r.Found);
            Assert.Equal("vllm", only.ProfileId);
            Assert.Equal(BackendStatuses.Running, only.Status);
            Assert.Equal(2, only.ModelCount);
        }

        // Any other OpenAI server on the same port stays the generic result.
        foreach (var flavor in new[] { FakeOpenAiFlavor.Generic, FakeOpenAiFlavor.LlamaCpp, FakeOpenAiFlavor.Gpt4All, FakeOpenAiFlavor.LocalAi })
        {
            var f = flavor;
            await using var other = FakeOpenAiServer.Start(s => s.Flavor = f);
            using var fx = new HubFixture(probePorts: p => p.Id == "vllm" ? [other.Port] : []);
            var probe = await fx.Hub.ProbeAsync(CancellationToken.None);
            var only = Assert.Single(probe.Results, r => r.Found);
            Assert.Equal(BuiltInProfiles.GenericId, only.ProfileId);
        }
    }

    [Fact]
    public async Task VllmWithAKeyStillNamesTheApp()
    {
        await using var server = FakeOpenAiServer.Start(s =>
        {
            s.Flavor = FakeOpenAiFlavor.Vllm;
            s.RequiredKey = "k-123";
        });
        using var fx = new HubFixture(probePorts: p => p.Id == "vllm" ? [server.Port] : []);
        var probe = await fx.Hub.ProbeAsync(CancellationToken.None);
        var only = Assert.Single(probe.Results, r => r.Found);
        Assert.Equal("vllm", only.ProfileId);
        Assert.Equal(BackendStatuses.NeedsKey, only.Status);
    }

    [Fact]
    public async Task AddedVllmListsItsModels()
    {
        await using var server = FakeOpenAiServer.Start(s =>
        {
            s.Flavor = FakeOpenAiFlavor.Vllm;
            s.Models = ["qwen2.5-7b-instruct", "bge-small"];
        });
        using var fx = new HubFixture();
        var added = await fx.AddAsync("vllm", server.Address);
        Assert.Equal(BackendStatuses.Running, added.Status);
        Assert.Equal(["qwen2.5-7b-instruct", "bge-small"], added.Models.Select(m => m.RawId));
    }
}
