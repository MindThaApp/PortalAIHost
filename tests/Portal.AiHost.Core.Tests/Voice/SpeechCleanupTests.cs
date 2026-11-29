using Portal.AiHost.Core.Voice;

namespace Portal.AiHost.Core.Tests.Voice;

public sealed class SpeechCleanupTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "speech-cleanup-" + Guid.NewGuid().ToString("N"));

    public SpeechCleanupTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, true);
        }
        catch (IOException)
        {
        }
    }

    private string Make(string rel, DateTime lastWriteUtc)
    {
        var p = Path.Combine(_root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, "x");
        File.SetLastWriteTimeUtc(p, lastWriteUtc);
        return p;
    }

    [Fact]
    public void SweepsOnlyOldHostFiles()
    {
        var now = DateTime.UtcNow;
        var old = Make("out/speech-1-a.wav", now.AddHours(-2));
        var fresh = Make("out/speech-2-b.wav", now.AddMinutes(-5));
        var other = Make("out/notes.wav", now.AddHours(-5));
        var nested = Make("out/sub/speech-3-c.wav", now.AddHours(-5));
        var outside = Make("speech-4-d.wav", now.AddHours(-5));

        var n = SpeechCleanup.Sweep(Path.Combine(_root, "out"), now.AddHours(-1));

        Assert.Equal(1, n);
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(fresh));
        Assert.True(File.Exists(other));
        Assert.True(File.Exists(nested));
        Assert.True(File.Exists(outside));
    }

    [Fact]
    public void NullCutoffSweepsAllHostFiles()
    {
        var a = Make("out/speech-1-a.wav", DateTime.UtcNow);
        var keep = Make("out/other.txt", DateTime.UtcNow);

        Assert.Equal(1, SpeechCleanup.Sweep(Path.Combine(_root, "out"), null));
        Assert.False(File.Exists(a));
        Assert.True(File.Exists(keep));
    }

    [Fact]
    public void MissingFolderIsFine() => Assert.Equal(0, SpeechCleanup.Sweep(Path.Combine(_root, "nope"), null));

    [Fact]
    public async Task ManagerSweepsAllOnStartup()
    {
        var stale = Make("out/speech-9-z.wav", DateTime.UtcNow);
        var engine = new Portal.AiHost.FakeEngine.FakeSpeechEngine();
        var lib = new VoiceLibrary(Path.Combine(_root, "voices"));
        await using var jobs = new SpeechJobManager(lib, engine, new SpeechJobOptions { OutputDirectory = Path.Combine(_root, "out") });
        Assert.False(File.Exists(stale));
    }
}
