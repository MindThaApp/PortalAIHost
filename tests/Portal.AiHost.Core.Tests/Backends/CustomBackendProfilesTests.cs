using Portal.AiHost.Core.Backends;
using Xunit;

namespace Portal.AiHost.Core.Tests.Backends;

public sealed class CustomBackendProfilesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pah-cp-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _log = [];

    public CustomBackendProfilesTests() => Directory.CreateDirectory(Path.Combine(_root, CustomBackendProfiles.FolderName));

    public void Dispose()
    {
        BuiltInProfiles.UseCustom([]);
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private void Put(string file, string json) =>
        File.WriteAllText(Path.Combine(_root, CustomBackendProfiles.FolderName, file), json);

    private IReadOnlyList<BackendProfile> Load() => CustomBackendProfiles.Load(_root, _log.Add);

    [Fact]
    public void AGoodProfileLoadsAndIsFoundAfterUseCustom()
    {
        Put("mine.json", """{"id":"my-app","name":"My app","probe_ports":[9100],"fingerprint":{"path":"/health","match_text":"my-app ok"},"auth":"bearer","embeddings":true,"notes":"Start it first."}""");
        var loaded = Load();
        var p = Assert.Single(loaded);
        Assert.Equal("my-app", p.Id);
        Assert.Equal("127.0.0.1", p.ProbeHost);
        Assert.Equal([9100], p.ProbePorts);
        BuiltInProfiles.UseCustom(loaded);
        Assert.NotNull(BuiltInProfiles.Find("my-app"));
        Assert.NotNull(BuiltInProfiles.Find("ollama"));
    }

    [Theory]
    [InlineData("""{"id":"x1","name":"X","probe_host":"192.168.1.5"}""")]
    [InlineData("""{"id":"x1","name":"X","models_path":"/v1/models?x=1"}""")]
    [InlineData("""{"id":"x1","name":"X","chat_path":"http://evil/x"}""")]
    [InlineData("""{"id":"x1","name":"X","notes":"run cmd.exe now"}""")]
    [InlineData("""{"id":"x1","name":"X","auth":"basic"}""")]
    [InlineData("""{"id":"x1","name":"X","extra":1}""")]
    [InlineData("""{"id":"x1","name":"X","probe_ports":[70000]}""")]
    [InlineData("""{"id":"X 1","name":"X"}""")]
    [InlineData("""{"id":"x1","name":"X","detail_kind":"shell"}""")]
    [InlineData("""{"id":"x1","name":"X","detail_kind":"ollama_show"}""")]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    public void UnsafeOrMalformedProfilesAreSkipped(string json)
    {
        Put("bad.json", json);
        Assert.Empty(Load());
        Assert.Single(_log);
        Assert.DoesNotContain("evil", _log[0]);
        Assert.DoesNotContain("cmd.exe", _log[0]);
    }

    [Fact]
    public void ABuiltInIdCannotBeReplacedAndDuplicatesAreDropped()
    {
        Put("a.json", """{"id":"ollama","name":"Fake Ollama"}""");
        Put("b.json", """{"id":"twin","name":"One"}""");
        Put("c.json", """{"id":"twin","name":"Two"}""");
        var loaded = Load();
        Assert.Equal("One", Assert.Single(loaded).Name);
        BuiltInProfiles.UseCustom(loaded.Append(new BackendProfile { Id = "ollama", Name = "Fake" }));
        Assert.Equal("Ollama", BuiltInProfiles.Find("ollama")!.Name);
    }

    [Fact]
    public void BigFilesAndMissingFolderAreHandled()
    {
        Put("big.json", "{\"id\":\"big1\",\"name\":\"B\",\"notes\":\"" + new string('a', 20000) + "\"}");
        Assert.Empty(Load());
        Assert.Empty(CustomBackendProfiles.Load(Path.Combine(_root, "nope")));
    }

    [Fact]
    public void LoadingNeverChangesTheFiles()
    {
        Put("keep.json", """{"id":"keep","name":"Keep"}""");
        var before = File.ReadAllText(Path.Combine(_root, CustomBackendProfiles.FolderName, "keep.json"));
        Load();
        Assert.Equal(before, File.ReadAllText(Path.Combine(_root, CustomBackendProfiles.FolderName, "keep.json")));
    }
}
