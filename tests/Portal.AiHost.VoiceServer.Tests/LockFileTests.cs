using System.Text.Json;
using System.Text.RegularExpressions;

namespace Portal.AiHost.VoiceServer.Tests;

/// <summary>The pinned speech models in engine/voice.lock.json carry real values and the licences the product allows.</summary>
public sealed class LockFileTests
{
    private static JsonElement Models()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "engine", "voice.lock.json")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir.FullName, "engine", "voice.lock.json")));
        return doc.RootElement.GetProperty("models").Clone();
    }

    [Theory]
    [InlineData("fixed", "Apache-2.0")]
    [InlineData("stt", "MIT")]
    public void PinnedModelsHaveRealHashesSizesAndLicences(string folder, string licence)
    {
        var m = Models().EnumerateArray().Single(e => e.GetProperty("folder").GetString() == folder);
        Assert.Matches(new Regex("^[0-9a-f]{64}$"), m.GetProperty("sha256").GetString());
        Assert.True(m.GetProperty("size").GetInt64() > 1_000_000);
        Assert.Equal(licence, m.GetProperty("license").GetString());
        Assert.StartsWith("https://github.com/k2-fsa/sherpa-onnx/releases/download/", m.GetProperty("source").GetString());
        Assert.EndsWith(".tar.bz2", m.GetProperty("asset").GetString());
    }
}
