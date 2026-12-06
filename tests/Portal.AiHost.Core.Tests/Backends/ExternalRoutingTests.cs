using System.Text;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Auth;
using Portal.AiHost.Core.Runtime;
using Portal.AiHost.Core.Tests.Support;

namespace Portal.AiHost.Core.Tests.Backends;

public sealed class ExternalRoutingTests
{
    [Theory]
    [InlineData("""{"model":"ollama/llama3.2:3b","messages":[]}""", "ollama/llama3.2:3b")]
    [InlineData("""{"messages":[{"role":"user","content":"{\"model\":\"x/y\"}"}],"stream":true,"model":"jan/m"}""", "jan/m")]
    [InlineData("""{"nested":{"model":"x/y"},"model":"a/b"}""", "a/b")]
    [InlineData("""{"messages":[]}""", null)]
    [InlineData("""{"model":5}""", null)]
    [InlineData("""[{"model":"x/y"}]""", null)]
    [InlineData("""not json""", null)]
    public void OnlyTheTopLevelModelFieldIsRead(string body, string? expected) =>
        Assert.Equal(expected, AiHostRuntime.PeekModel(Encoding.UTF8.GetBytes(body)));

    [Fact]
    public async Task TheGrantIsOffByDefaultAndUnknownAppsAreRefused()
    {
        using var dir = new TempDir();
        using var registry = new ClientRegistry(new ClientRegistryOptions { DataDirectory = dir.Path }, new FakeKeyProtector(),
            new ManualTimeProvider());
        Assert.False(registry.Get("com.example.app").UseExternalModels);
        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            registry.SetUseExternalModelsAsync("com.example.app", true, CancellationToken.None));
        Assert.Equal(ErrorCodes.NotFound, ex.Code);
        Assert.False(registry.Get("com.example.app").UseExternalModels);
    }
}
