using System.Diagnostics;
using System.Text.Json;

namespace Portal.AiHost.VisionHelper.Tests;

/// <summary>
/// scripts/lib/Test-StoreHelpers.ps1 (used by build-msix.ps1): a Store package must fail when the x64 helpers it advertises
/// are missing; other builds only warn. Runs the function in PowerShell on a layout made in this test's own temp folder.
/// </summary>
public sealed class StoreHelperCheckTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "portal-store-helper-tests-" + Guid.NewGuid().ToString("N"));

    public StoreHelperCheckTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "engine"));
        Directory.CreateDirectory(Path.Combine(_root, "catalogue"));
        foreach (var n in new[] { "vision.lock.json", "ffmpeg.lock.json" })
        {
            File.Copy(Path.Combine(ModelRegistryTests.RepoRoot(), "engine", n), Path.Combine(_root, "engine", n));
        }
    }

    public void Dispose()
    {
        // Only this test's own folder under %TEMP%, made in the constructor.
        if (Directory.Exists(_root) && Path.GetFileName(_root).StartsWith("portal-store-helper-tests-", StringComparison.Ordinal))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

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

    private (int Code, string Output) Run(string switches)
    {
        var shell = Pwsh();
        Assert.SkipWhen(shell is null, "PowerShell is not on PATH.");
        var lib = Path.Combine(ModelRegistryTests.RepoRoot(), "scripts", "lib", "Test-StoreHelpers.ps1");
        var cmd = $"$ErrorActionPreference='Stop'; . '{lib}'; Assert-StoreHelpers -Repo '{_root}' {switches}";
        var psi = new ProcessStartInfo(shell!) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", cmd })
        {
            psi.ArgumentList.Add(a);
        }

        using var p = Process.Start(psi)!;
        var err = p.StandardError.ReadToEndAsync();
        var output = p.StandardOutput.ReadToEnd();
        Assert.True(p.WaitForExit(60_000));
        return (p.ExitCode, output + err.Result);
    }

    private void Touch(string rel)
    {
        var path = Path.Combine(_root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "x");
    }

    /// <summary>Makes everything the Store path requires (cleared vision models only, never SFace).</summary>
    private void StageAll(bool signatures)
    {
        Touch(@"engine\upscale\portal-upscale.exe");
        Touch(@"catalogue\catalogue-upscale.json");
        if (signatures)
        {
            Touch(@"catalogue\catalogue-upscale.json.sig");
        }

        Touch(@"engine\vision\portal-vision.exe");
        using var vl = JsonDocument.Parse(File.ReadAllText(Path.Combine(_root, "engine", "vision.lock.json")));
        foreach (var m in vl.RootElement.GetProperty("models").EnumerateArray())
        {
            if (m.GetProperty("licence_class").GetString() != "commercial_ok" || m.TryGetProperty("licence_review", out _))
            {
                continue;
            }

            Touch(@"engine\vision-models\" + m.GetProperty("file").GetString());
            if (m.TryGetProperty("parts", out var parts))
            {
                foreach (var part in parts.EnumerateArray())
                {
                    Touch(@"engine\vision-models\" + part.GetProperty("file").GetString());
                }
            }
        }

        using var ff = JsonDocument.Parse(File.ReadAllText(Path.Combine(_root, "engine", "ffmpeg.lock.json")));
        var tag = ff.RootElement.GetProperty("tag").GetString();
        var sha = ff.RootElement.GetProperty("builds").EnumerateArray().First(b => b.GetProperty("flavour").GetString() == "x64").GetProperty("sha256").GetString();
        Touch(@"engine\ffmpeg\ffmpeg.exe");
        Touch(@"engine\ffmpeg\ffprobe.exe");
        File.WriteAllText(Path.Combine(_root, "engine", "ffmpeg", ".engine-fetch"), $"{tag} {sha}");
        Touch(@"engine\voice\portal-voice-server.exe");
    }

    [Fact]
    public void Store_build_fails_and_names_every_missing_helper()
    {
        var (code, output) = Run("-Store");
        Assert.NotEqual(0, code);
        foreach (var expected in new[]
        {
            @"engine\upscale\portal-upscale.exe", "build-upscale.ps1", @"catalogue-upscale.json",
            @"engine\vision\portal-vision.exe", "build-vision.ps1", @"yunet", "fetch-vision.ps1",
            @"engine\ffmpeg", @"ffmpeg.exe", @"ffprobe.exe", "fetch-ffmpeg.ps1",
            @"engine\voice\portal-voice-server.exe", "build-voice.ps1",
        })
        {
            Assert.Contains(expected, output, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Dry_run_with_placeholder_identity_also_fails_when_helpers_are_missing()
    {
        var (code, output) = Run("-Store -PlaceholderIdentity");
        Assert.NotEqual(0, code);
        Assert.Contains("portal-upscale.exe", output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Non_store_build_only_warns()
    {
        var (code, output) = Run(string.Empty);
        Assert.Equal(0, code);
        Assert.Contains("portal-upscale.exe", output, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("portal-voice-server.exe", output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Allow_missing_helpers_turns_the_failure_into_warnings()
    {
        var (code, output) = Run("-Store -PlaceholderIdentity -AllowMissingHelpers");
        Assert.Equal(0, code);
        Assert.Contains("portal-vision.exe", output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Store_build_passes_with_everything_staged_and_does_not_need_sface()
    {
        StageAll(signatures: true);
        var (code, output) = Run("-Store");
        Assert.True(code == 0, output);
        Assert.DoesNotContain("sface", output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Real_store_build_needs_the_upscale_signature_but_the_dry_run_does_not()
    {
        StageAll(signatures: false);
        var (realCode, realOutput) = Run("-Store");
        Assert.NotEqual(0, realCode);
        Assert.Contains("catalogue-upscale.json.sig", realOutput, StringComparison.OrdinalIgnoreCase);
        var (dryCode, dryOutput) = Run("-Store -PlaceholderIdentity");
        Assert.True(dryCode == 0, dryOutput);
    }
}
