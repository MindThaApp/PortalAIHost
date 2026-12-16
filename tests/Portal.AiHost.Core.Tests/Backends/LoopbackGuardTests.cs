using System.Net;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Backends;
using Portal.AiHost.FakeEngine;

namespace Portal.AiHost.Core.Tests.Backends;

public sealed class LoopbackGuardTests
{
    [Theory]
    [InlineData("127.0.0.1:11434", "http://127.0.0.1:11434")]
    [InlineData("http://127.0.0.1:1234/", "http://127.0.0.1:1234")]
    [InlineData("http://127.0.0.1:1234/v1", "http://127.0.0.1:1234")]
    [InlineData("http://LOCALHOST:8080", "http://localhost:8080")]
    [InlineData("http://[::1]:8080/", "http://[::1]:8080")]
    [InlineData("http://[::ffff:127.0.0.1]:8080", "http://127.0.0.1:8080")]
    [InlineData("http://192.168.1.5:11434", "http://192.168.1.5:11434")]
    [InlineData("http://10.0.0.5:8080", "http://10.0.0.5:8080")]
    [InlineData("http://172.16.0.10:11434", "http://172.16.0.10:11434")]
    [InlineData("http://169.254.1.2:8080", "http://169.254.1.2:8080")]
    [InlineData("http://[::ffff:10.0.0.1]:80", "http://10.0.0.1:80")]
    public void AcceptsAddressesOnThisPc(string typed, string origin)
    {
        var address = LoopbackGuard.Parse(typed, out var error);
        Assert.Null(error);
        Assert.Equal(origin, address!.Origin);
    }

    [Theory]
    [InlineData("https://127.0.0.1:1234", "https")]
    [InlineData("http://8.8.8.8:1234", "local network")]
    [InlineData("http://1.1.1.1:80", "local network")]
    [InlineData("http://127.0.0.2:80", "local network")]
    [InlineData("http://[::ffff:8.8.8.8]:80", "local network")]
    [InlineData("http://[2001:4860:4860::8888]:80", "local network")]
    [InlineData("ftp://127.0.0.1:21", "http")]
    [InlineData("http://user:pw@127.0.0.1:1234", "user name")]
    [InlineData("http://127.0.0.1:1234/?q=1", "query")]
    [InlineData("http://127.0.0.1:1234/api/chat", "path")]
    [InlineData("http://127.0.0.1:41891", "port")]
    [InlineData("http://bad_name:1234", "address")]
    [InlineData("", "address")]
    [InlineData("http://127.0.0.1:1234\u202e", "address")]
    public void RefusesEverythingElse(string typed, string reasonPart)
    {
        Assert.Null(LoopbackGuard.Parse(typed, out var error));
        Assert.Contains(reasonPart, error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void OnlyTheTwoLoopbackAddressesAreAllowed()
    {
        Assert.True(LoopbackGuard.IsAllowedAddress(IPAddress.Loopback));
        Assert.True(LoopbackGuard.IsAllowedAddress(IPAddress.IPv6Loopback));
        Assert.True(LoopbackGuard.IsAllowedAddress(IPAddress.Loopback.MapToIPv6()));
        Assert.True(LoopbackGuard.IsAllowedAddress(IPAddress.Parse("10.0.0.5")));
        Assert.True(LoopbackGuard.IsAllowedAddress(IPAddress.Parse("172.16.0.1")));
        Assert.True(LoopbackGuard.IsAllowedAddress(IPAddress.Parse("192.168.1.50")));
        Assert.True(LoopbackGuard.IsAllowedAddress(IPAddress.Parse("169.254.10.20")));
        Assert.True(LoopbackGuard.IsAllowedAddress(IPAddress.Parse("fe80::1")));
        Assert.True(LoopbackGuard.IsAllowedAddress(IPAddress.Parse("fd00::1")));
        Assert.False(LoopbackGuard.IsAllowedAddress(IPAddress.Parse("127.0.0.2")));
        Assert.False(LoopbackGuard.IsAllowedAddress(IPAddress.Parse("8.8.8.8")));
        Assert.False(LoopbackGuard.IsAllowedAddress(IPAddress.Parse("172.32.0.1")));
        Assert.False(LoopbackGuard.IsAllowedAddress(IPAddress.Parse("2001:4860:4860::8888")));
        Assert.False(LoopbackGuard.IsAllowedAddress(new IPAddress(new byte[4])));
    }

    [Theory]
    [InlineData("169.254.169.254")]
    [InlineData("169.254.170.2")]
    [InlineData("fd00:ec2::254")]
    [InlineData("::ffff:169.254.169.254")]
    public void CloudMetadataAddressesAreRefused(string ip)
    {
        var address = IPAddress.Parse(ip);
        Assert.True(LoopbackGuard.IsCloudMetadataAddress(address));
        Assert.False(LoopbackGuard.IsPrivateLanAddress(address));
        Assert.False(LoopbackGuard.IsAllowedAddress(address));
    }

    [Fact]
    public void TheRestOfLinkLocalStaysAllowed()
    {
        Assert.True(LoopbackGuard.IsAllowedAddress(IPAddress.Parse("169.254.169.253")));
        Assert.True(LoopbackGuard.IsAllowedAddress(IPAddress.Parse("169.254.170.3")));
        Assert.True(LoopbackGuard.IsAllowedAddress(IPAddress.Parse("fe80::1")));
        Assert.True(LoopbackGuard.IsAllowedAddress(IPAddress.Parse("fd00:ec2::255")));
    }

    [Fact]
    public void TheHostsOwnPortsAreRefused()
    {
        for (var port = LoopbackGuard.HostPortFirst; port <= LoopbackGuard.HostPortLast; port++)
        {
            Assert.False(LoopbackGuard.IsUsablePort(port));
        }

        Assert.True(LoopbackGuard.IsUsablePort(11434));
        Assert.False(LoopbackGuard.IsUsablePort(0));
    }

    [Fact]
    public async Task ANameIsCheckedAfterResolution()
    {
        var resolver = new MapResolver();
        resolver.Map["local.test"] = [IPAddress.Loopback];
        resolver.Map["lan.test"] = [IPAddress.Parse("192.168.1.5")];
        resolver.Map["elsewhere.test"] = [IPAddress.Parse("8.8.8.8")];
        resolver.Map["mixed.test"] = [IPAddress.Loopback, IPAddress.Parse("8.8.8.8")];
        resolver.Map["empty.test"] = [];

        Assert.Single(await LoopbackGuard.ResolveLoopbackAsync(resolver, "local.test", CancellationToken.None));
        Assert.Single(await LoopbackGuard.ResolveLoopbackAsync(resolver, "lan.test", CancellationToken.None));
        await Assert.ThrowsAsync<LoopbackRefusedException>(() => LoopbackGuard.ResolveLoopbackAsync(resolver, "elsewhere.test", CancellationToken.None));
        await Assert.ThrowsAsync<LoopbackRefusedException>(() => LoopbackGuard.ResolveLoopbackAsync(resolver, "mixed.test", CancellationToken.None));
        await Assert.ThrowsAsync<LoopbackRefusedException>(() => LoopbackGuard.ResolveLoopbackAsync(resolver, "empty.test", CancellationToken.None));
        await Assert.ThrowsAsync<LoopbackRefusedException>(() => LoopbackGuard.ResolveLoopbackAsync(resolver, "unknown.test", CancellationToken.None));
    }

    [Fact]
    public async Task TheClientConnectsOnlyToTheCheckedAddress()
    {
        await using var server = FakeOpenAiServer.Start();
        var resolver = new MapResolver();
        resolver.Map["app.test"] = [IPAddress.Loopback];
        var connects = new ConnectLog();
        using var http = new HttpClient(LoopbackGuard.CreateHandler(resolver, TimeSpan.FromSeconds(1), connects.Record));

        using var ok = await http.GetAsync(new Uri($"http://app.test:{server.Port}/v1/models"));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.All(connects.Attempts, a => Assert.Equal(IPAddress.Loopback, a.Address));

        // The same name now resolves to a public address (a rebinding attack): refused before any socket opens.
        resolver.Map["app.test"] = [IPAddress.Parse("8.8.8.8")];
        var before = connects.Attempts.Count;
        using var http2 = new HttpClient(LoopbackGuard.CreateHandler(resolver, TimeSpan.FromSeconds(1), connects.Record));
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => http2.GetAsync(new Uri($"http://app.test:{server.Port}/v1/models")));
        Assert.Contains(Flatten(ex), e => e is LoopbackRefusedException);
        Assert.Equal(before, connects.Attempts.Count);
    }

    [Fact]
    public async Task TheClientFollowsNoRedirect()
    {
        await using var server = FakeOpenAiServer.Start(s => s.RedirectTo = "http://example.com/v1/models");
        var connects = new ConnectLog();
        using var http = new HttpClient(LoopbackGuard.CreateHandler(new MapResolver(), TimeSpan.FromSeconds(1), connects.Record));

        using var reply = await http.GetAsync(new Uri(server.Address + "/v1/models"));
        Assert.Equal(HttpStatusCode.Found, reply.StatusCode);
        Assert.All(connects.Attempts, a => Assert.True(LoopbackGuard.IsAllowedAddress(a.Address)));
        Assert.Single(server.Requests);
    }

    [Fact]
    public void ProfilesAreValidAndStatic()
    {
        Assert.Equal(["ollama", "lmstudio", "jan", "llamacpp", "koboldcpp", "gpt4all", "textgen", "localai", "vllm", "tabbyapi", "openwebui", BuiltInProfiles.GenericId], BuiltInProfiles.All.Select(p => p.Id));
        Assert.Equal([11434], BuiltInProfiles.Ollama.ProbePorts);
        Assert.Equal([1234], BuiltInProfiles.LmStudio.ProbePorts);
        Assert.Equal([1337], BuiltInProfiles.Jan.ProbePorts);
        Assert.Empty(BuiltInProfiles.Generic.ProbePorts);
        Assert.All(BuiltInProfiles.All, p => Assert.Empty(BackendProfileValidator.Validate(p)));
    }

    [Theory]
    [InlineData("ProbeHost", "10.0.0.5")]
    [InlineData("ProbeHost", "localhost")]
    [InlineData("ModelsPath", "/../etc")]
    [InlineData("ModelsPath", "C:\\Windows\\cmd.exe")]
    [InlineData("ChatPath", "/run.ps1")]
    [InlineData("ChatPath", "http://elsewhere/v1")]
    [InlineData("Name", "Ollama & calc")]
    [InlineData("Id", "Bad Id")]
    [InlineData("Port", "41890")]
    public void TheValidatorRefusesUnsafeProfiles(string field, string value)
    {
        var p = BuiltInProfiles.Ollama;
        p = field switch
        {
            "ProbeHost" => p with { ProbeHost = value },
            "ModelsPath" => p with { ModelsPath = value },
            "ChatPath" => p with { ChatPath = value },
            "Name" => p with { Name = value },
            "Id" => p with { Id = value },
            _ => p with { ProbePorts = [int.Parse(value, System.Globalization.CultureInfo.InvariantCulture)] },
        };
        Assert.NotEmpty(BackendProfileValidator.Validate(p));
    }

    [Theory]
    [InlineData("My Server!", "my-server")]
    [InlineData("  ", "server")]
    [InlineData("\u0007", "server")]
    [InlineData("A very long server name that goes on", "a-very-long-server-name")]
    public void IdsFromNamesAreSafe(string name, string expected)
    {
        var id = BackendIds.FromName(name);
        Assert.True(BackendIds.IsValid(id));
        Assert.StartsWith(expected[..Math.Min(expected.Length, 20)], id, StringComparison.Ordinal);
    }

    [Fact]
    public void HostileTextIsCleanedAndCut()
    {
        Assert.Equal("a\uFFFDb", BackendText.Clean("a\u202eb", 10));
        Assert.Equal("abcd…", BackendText.Clean("abcdefgh", 5));
        Assert.False(BackendText.IsDisplaySafe("x\u0000"));
        Assert.False(ExternalModelIds.IsUsableRawId(new string('m', ExternalModelIds.MaxRawIdLength + 1)));
        Assert.False(ExternalModelIds.IsUsableRawId(" padded"));
        Assert.False(ExternalModelIds.IsUsableRawId("line\nbreak"));
        Assert.True(ExternalModelIds.IsUsableRawId("org/model:7b-q4"));
    }

    [Theory]
    [InlineData("ollama/llama3.2:3b", "ollama", "llama3.2:3b")]
    [InlineData("lmstudio/org/model", "lmstudio", "org/model")]
    public void ExternalIdsSplitAtTheFirstSlash(string id, string backend, string raw)
    {
        Assert.True(ExternalModelIds.TrySplit(id, out var b, out var r));
        Assert.Equal(backend, b);
        Assert.Equal(raw, r);
    }

    [Theory]
    [InlineData("llama")]
    [InlineData("/x")]
    [InlineData("x/")]
    [InlineData(null)]
    public void LocalIdsAreNotExternal(string? id) => Assert.False(ExternalModelIds.TrySplit(id, out _, out _));

    [Fact]
    public void UserTicksOnlyTurnFeaturesOn()
    {
        var reported = new ReportedFeatures(Tools: FeatureSupport.No);
        var with = reported.With(new StoredBackendModel { Id = "m", Vision = true });
        Assert.Equal(FeatureSupport.No, with.Tools);
        Assert.Equal(FeatureSupport.Yes, with.Vision);
        Assert.Equal(FeatureSupport.Unknown, with.JsonSchema);
        Assert.Equal(FeatureSupport.Yes, reported.With(new StoredBackendModel { Id = "m", Tools = true }).Tools);
    }

    private static IEnumerable<Exception> Flatten(Exception ex)
    {
        for (Exception? e = ex; e is not null; e = e.InnerException)
        {
            yield return e;
        }
    }
}
