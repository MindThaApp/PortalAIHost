using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace Portal.AiHost.VisionHelper.Tests;

/// <summary>
/// The Store gate for music and stems (docs/design/music-stems.md section 9, gate tests 1-5): scripts/check-vision-licences.ps1
/// with -MusicLockFile, run on layouts made in this test's own temp folder. Test 6 (the packaged Host reports no_model) is
/// a service test in Portal.AiHost.Server.Tests (MusicJobTests).
/// </summary>
public sealed class MusicLicenceGateTests : IDisposable
{
    private static readonly byte[] Weights = [5, 6, 7, 8];
    private readonly string _root = Path.Combine(Path.GetTempPath(), "portal-music-gate-tests-" + Guid.NewGuid().ToString("N"));

    public MusicLicenceGateTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        // Only this test's own folder under %TEMP%, made in the constructor.
        if (Directory.Exists(_root) && Path.GetFileName(_root).StartsWith("portal-music-gate-tests-", StringComparison.Ordinal))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static string Sha(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));

    private static string? Pwsh()
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            foreach (var name in new[] { "pwsh.exe", "powershell.exe" })
            {
                var p = Path.Combine(dir.Trim(), name);
                if (dir.Length > 0 && File.Exists(p))
                {
                    return p;
                }
            }
        }

        return null;
    }

    private (int Code, string Output) Gate(string layout, string musicLock, string? voiceLock = null)
    {
        var shell = Pwsh();
        Assert.SkipWhen(shell is null, "PowerShell is not on PATH.");
        var visionLock = Path.Combine(_root, "vision-empty.json");
        if (!File.Exists(visionLock))
        {
            File.WriteAllText(visionLock, "{\"models\":[]}");
        }

        var psi = new ProcessStartInfo(shell!) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File",
            Path.Combine(ModelRegistryTests.RepoRoot(), "scripts", "check-vision-licences.ps1"), "-Layout", layout, "-LockFile", visionLock,
            "-MusicLockFile", musicLock })
        {
            psi.ArgumentList.Add(a);
        }

        if (voiceLock is not null)
        {
            psi.ArgumentList.Add("-VoiceLockFile");
            psi.ArgumentList.Add(voiceLock);
        }

        using var p = Process.Start(psi)!;
        var err = p.StandardError.ReadToEndAsync();
        var output = p.StandardOutput.ReadToEnd();
        Assert.True(p.WaitForExit(60_000));
        return (p.ExitCode, output + err.Result);
    }

    private string MusicLock(string licence, string review, string sha)
    {
        var path = Path.Combine(_root, "music-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, $$"""
            { "models": [ { "id": "ace-step-v1", "kind": "music", "file": "ace-step-v1.transformer.safetensors", "sha256": "{{sha}}", "size": 4,
              "licence_class": "{{licence}}", "licence_review": "{{review}}" } ] }
            """);
        return path;
    }

    private string Layout(params (string Relative, byte[] Bytes)[] files)
    {
        var layout = Path.Combine(_root, "layout-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(layout);
        foreach (var (rel, bytes) in files)
        {
            var full = Path.Combine(layout, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, bytes);
        }

        return layout;
    }

    private static readonly string AceFile = Path.Combine("engine", "music", "ace-step-v1.transformer.safetensors");

    [Fact]
    public void Gate1_a_pending_ace_step_weight_file_fails()
    {
        var (code, output) = Gate(Layout((AceFile, Weights)), MusicLock("non_commercial", "pending", Sha(Weights)));
        Assert.NotEqual(0, code);
        Assert.Contains("pending", output, StringComparison.Ordinal);
    }

    [Fact]
    public void Gate2_a_cleared_entry_with_the_right_hash_passes_and_a_wrong_hash_fails()
    {
        var cleared = MusicLock("commercial_ok", "cleared", Sha(Weights));
        var (ok, output) = Gate(Layout((AceFile, Weights)), cleared);
        Assert.True(ok == 0, output);
        var (bad, badOutput) = Gate(Layout((AceFile, [9, 9, 9, 9])), cleared);
        Assert.NotEqual(0, bad);
        Assert.Contains("SHA-256", badOutput, StringComparison.Ordinal);
    }

    [Fact]
    public void Gate3_any_unlisted_weight_file_fails_wherever_it_sits()
    {
        var cleared = MusicLock("commercial_ok", "cleared", Sha(Weights));
        foreach (var rel in new[] { "model.safetensors", Path.Combine("engine", "x.pt"), Path.Combine("engine", "music", "y.th"),
            Path.Combine("deep", "er", "z.ckpt"), Path.Combine("engine", "a.pth"), Path.Combine("engine", "b.gguf"), Path.Combine("engine", "c.npz") })
        {
            var (code, output) = Gate(Layout((AceFile, Weights), (rel, [1])), cleared);
            Assert.True(code != 0, rel);
            Assert.Contains(Path.GetFileName(rel), output, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Gate4_python_runtimes_packages_and_addon_markers_fail()
    {
        var cleared = MusicLock("commercial_ok", "cleared", Sha(Weights));
        foreach (var rel in new[] { Path.Combine("engine", "music", "python.exe"), "pythonw.exe", Path.Combine("x", "python311.dll"),
            Path.Combine("lib", "site-packages", "torch", "__init__.py"), Path.Combine("engine", "_C.cp311-win_amd64.pyd"), Path.Combine("engine", "music", "install.json") })
        {
            var (code, output) = Gate(Layout((rel, [1])), cleared);
            Assert.True(code != 0, rel);
            Assert.Contains("Python", output, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Gate5_files_named_like_demucs_or_musdb_fail()
    {
        var cleared = MusicLock("commercial_ok", "cleared", Sha(Weights));
        foreach (var rel in new[] { Path.Combine("engine", "htdemucs_6s.yaml"), "Demucs-readme.txt", Path.Combine("data", "musdb18hq-index.txt"),
            Path.Combine("htdemucs", "weights.txt") })
        {
            var (code, output) = Gate(Layout((rel, [1])), cleared);
            Assert.True(code != 0, rel);
            Assert.Contains("Demucs", output, StringComparison.Ordinal);
        }

        // An ordinary layout without any of these still passes.
        var (ok, okOutput) = Gate(Layout((Path.Combine("engine", "ffmpeg", "ffmpeg.exe"), [1]), ("PortalAIHost.exe", [2])), cleared);
        Assert.True(ok == 0, okOutput);
    }

    [Fact]
    public void Gate6_the_wider_weight_types_fail_wherever_they_sit()
    {
        var cleared = MusicLock("commercial_ok", "cleared", Sha(Weights));
        foreach (var rel in new[] { Path.Combine("engine", "m.pkl"), "k.h5", Path.Combine("engine", "music", "g.pb"), Path.Combine("x", "o.ort"),
            Path.Combine("engine", "t.tflite"), Path.Combine("engine", "f.msgpack") })
        {
            var (code, output) = Gate(Layout((AceFile, Weights), (rel, [1])), cleared);
            Assert.True(code != 0, rel);
            Assert.Contains(Path.GetFileName(rel), output, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Gate7_embedded_python_code_and_caches_fail()
    {
        var cleared = MusicLock("commercial_ok", "cleared", Sha(Weights));
        foreach (var rel in new[] { Path.Combine("engine", "music", "python311.zip"), Path.Combine("engine", "python311._pth"), Path.Combine("lib", "run.py"),
            Path.Combine("lib", "run.cpython-311.pyc"), Path.Combine("lib", "libpython3.11.so"), "python27.dll", Path.Combine("lib", "__pycache__", "x.txt") })
        {
            var (code, output) = Gate(Layout((rel, [1])), cleared);
            Assert.True(code != 0, rel);
            Assert.Contains("Python", output, StringComparison.Ordinal);
        }
    }

    private string MusicLockWithArchive(string path, string sha)
    {
        var file = Path.Combine(_root, "music-archives-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(file, $$"""
            { "allowed_archives": [ { "path": "{{path}}", "sha256": "{{sha}}" } ], "models": [] }
            """);
        return file;
    }

    [Fact]
    public void Gate8_archives_fail_unless_the_lock_file_allows_that_path_and_hash()
    {
        var empty = MusicLockWithArchive("none.zip", Sha([0]));
        foreach (var rel in new[] { "a.zip", Path.Combine("engine", "b.7z"), Path.Combine("engine", "c.tar.gz"), Path.Combine("x", "d.tgz"),
            Path.Combine("x", "e.tar"), Path.Combine("x", "f.tar.bz2"), Path.Combine("x", "g.rar") })
        {
            var (code, output) = Gate(Layout((rel, [1, 2])), empty);
            Assert.True(code != 0, rel);
            Assert.Contains("archive", output, StringComparison.Ordinal);
        }

        byte[] zip = [3, 4, 5];
        var allowed = MusicLockWithArchive("engine/tools/pack.zip", Sha(zip));
        var (ok, okOutput) = Gate(Layout((Path.Combine("engine", "tools", "pack.zip"), zip)), allowed);
        Assert.True(ok == 0, okOutput);
        var (wrongHash, wrongOutput) = Gate(Layout((Path.Combine("engine", "tools", "pack.zip"), [9])), allowed);
        Assert.NotEqual(0, wrongHash);
        Assert.Contains("SHA-256", wrongOutput, StringComparison.Ordinal);
        var (elsewhere, _) = Gate(Layout((Path.Combine("engine", "pack.zip"), zip)), allowed);
        Assert.NotEqual(0, elsewhere);

        // .NET's own System.Formats.Tar.dll (in every Store layout) is not an archive.
        var (dll, dllOutput) = Gate(Layout(("System.Formats.Tar.dll", [1]), (Path.Combine("engine", "voice", "System.Formats.Tar.dll"), [1])), empty);
        Assert.True(dll == 0, dllOutput);
    }

    [Fact]
    public void Gate9_the_voice_folder_exemption_covers_only_speech_model_types_and_listed_scripts()
    {
        var cleared = MusicLock("commercial_ok", "cleared", Sha(Weights));
        var voiceLock = Path.Combine(_root, "voice-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(voiceLock, """
            { "models": [ { "folder": "fixed", "license": "Apache-2.0", "allowed_scripts": [ "dict/generate_user_dict.py" ] },
                          { "folder": "stt", "license": "MIT" } ] }
            """);
        var fixedDir = Path.Combine("engine", "voice", "models", "fixed");
        var (ok, okOutput) = Gate(Layout((Path.Combine(fixedDir, "model.onnx"), [1]), (Path.Combine(fixedDir, "voices.bin"), [2]),
            (Path.Combine(fixedDir, "dict", "generate_user_dict.py"), [3]), (Path.Combine("engine", "voice", "models", "stt", "enc.onnx"), [4])), cleared, voiceLock);
        Assert.True(ok == 0, okOutput);

        foreach (var rel in new[] { Path.Combine(fixedDir, "extra.pt"), Path.Combine(fixedDir, "w.pkl"), Path.Combine(fixedDir, "w.safetensors"),
            Path.Combine("engine", "voice", "models", "stt", "x.msgpack") })
        {
            var (code, output) = Gate(Layout((Path.Combine(fixedDir, "model.onnx"), [1]), (rel, [5])), cleared, voiceLock);
            Assert.True(code != 0, rel);
            Assert.Contains(Path.GetFileName(rel), output, StringComparison.Ordinal);
        }

        // A script the entry does not list, or a listed one in another folder, still fails.
        foreach (var rel in new[] { Path.Combine(fixedDir, "dict", "other.py"), Path.Combine("engine", "voice", "models", "stt", "dict", "generate_user_dict.py") })
        {
            var (code, output) = Gate(Layout((rel, [6])), cleared, voiceLock);
            Assert.True(code != 0, rel);
            Assert.Contains("Python", output, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_real_music_lock_file_lists_ace_step_as_pending_non_commercial_and_never_demucs()
    {
        var path = Path.Combine(ModelRegistryTests.RepoRoot(), "engine", "music.lock.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var models = doc.RootElement.GetProperty("models").EnumerateArray().ToList();
        var ace = models.Single(m => m.GetProperty("id").GetString() == "ace-step-v1");
        Assert.Equal(("music", "non_commercial", "pending"),
            (ace.GetProperty("kind").GetString(), ace.GetProperty("licence_class").GetString(), ace.GetProperty("licence_review").GetString()));
        var stems = models.Single(m => m.GetProperty("kind").GetString() == "stems");
        Assert.Equal(ace.GetProperty("file").GetString(), stems.GetProperty("file").GetString());
        Assert.Equal("non_commercial", stems.GetProperty("licence_class").GetString());
        Assert.DoesNotContain("demucs", File.ReadAllText(path).Replace("Demucs is never listed", "", StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(models, m => m.GetProperty("licence_class").GetString() == "commercial_ok");

        // With the real lock file, an ACE-Step file in a layout fails the gate.
        var (code, _) = Gate(Layout((Path.Combine("engine", "music", ace.GetProperty("file").GetString()!), Weights)), path);
        Assert.NotEqual(0, code);
    }
}
