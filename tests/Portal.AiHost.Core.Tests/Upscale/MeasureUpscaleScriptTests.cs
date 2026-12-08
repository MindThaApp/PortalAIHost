using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Portal.AiHost.Core.Tests.Upscale;

/// <summary>
/// Contract tests for <c>scripts\measure-upscale.ps1</c>: PowerShell AST parse, parameter surface, alignment with
/// <c>Portal.AiHost.UpscaleHelper</c> IPC/tiling/device rules, and <c>-DryRun</c> / <c>-SelfTest</c> execution.
/// </summary>
public sealed class MeasureUpscaleScriptTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "portal-measure-upscale-tests-" + Guid.NewGuid().ToString("N"));

    public MeasureUpscaleScriptTests()
    {
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir) && Path.GetFileName(_tempDir).StartsWith("portal-measure-upscale-tests-", StringComparison.Ordinal))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private static string RepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir, "PortalAIHost.slnx")))
            {
                return dir;
            }

            dir = Path.GetDirectoryName(dir);
        }

        throw new InvalidOperationException("Repository root not found from test output directory.");
    }

    private static string ScriptPath() => Path.Combine(RepoRoot(), "scripts", "measure-upscale.ps1");

    private static string? FindPowerShell()
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(dir))
            {
                continue;
            }

            foreach (var name in new[] { "pwsh.exe", "powershell.exe" })
            {
                var candidate = Path.Combine(dir.Trim(), name);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    private static (int Code, string Output) RunPowerShellCommand(string shell, string command)
    {
        var psi = new ProcessStartInfo(shell)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", command })
        {
            psi.ArgumentList.Add(arg);
        }

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start PowerShell.");
        var err = proc.StandardError.ReadToEndAsync();
        var stdout = proc.StandardOutput.ReadToEnd();
        Assert.True(proc.WaitForExit(60_000), "PowerShell command timed out.");
        return (proc.ExitCode, stdout + err.Result);
    }

    private static (int Code, string Output) RunScriptArgs(string shell, params string[] scriptArgs)
    {
        var psi = new ProcessStartInfo(shell)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-NonInteractive");
        psi.ArgumentList.Add("-ExecutionPolicy");
        psi.ArgumentList.Add("Bypass");
        psi.ArgumentList.Add("-File");
        psi.ArgumentList.Add(ScriptPath());
        foreach (var a in scriptArgs)
        {
            psi.ArgumentList.Add(a);
        }

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start PowerShell.");
        var err = proc.StandardError.ReadToEndAsync();
        var stdout = proc.StandardOutput.ReadToEnd();
        Assert.True(proc.WaitForExit(60_000), "measure-upscale.ps1 timed out.");
        return (proc.ExitCode, stdout + err.Result);
    }

    [Fact]
    public void Script_parses_cleanly_via_PowerShell_AST_and_exposes_expected_parameters()
    {
        var shell = FindPowerShell();
        Assert.SkipWhen(shell is null, "PowerShell is not on PATH.");

        var script = ScriptPath();
        Assert.True(File.Exists(script), $"Missing script at {script}");

        var psCommand = $$"""
            $errors = $null
            $tokens = $null
            $ast = [System.Management.Automation.Language.Parser]::ParseFile('{{script.Replace("'", "''", StringComparison.Ordinal)}}', [ref]$tokens, [ref]$errors)
            $errList = @($errors | ForEach-Object { $_.Message })
            $params = @($ast.ParamBlock.Parameters | ForEach-Object { $_.Name.VariablePath.UserPath })
            [pscustomobject]@{ errors = $errList; params = $params } | ConvertTo-Json -Compress
            """;

        var (code, output) = RunPowerShellCommand(shell!, psCommand);
        Assert.True(code == 0, $"AST parse command failed ({code}): {output}");

        using var doc = JsonDocument.Parse(output.Trim());
        var errors = doc.RootElement.GetProperty("errors");
        Assert.Equal(0, errors.GetArrayLength());

        var parameters = doc.RootElement.GetProperty("params").EnumerateArray()
            .Select(e => e.GetString()!)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var expected in new[]
        {
            "Model", "InputPath", "HelperExe", "Device", "Scale", "Width", "Height",
            "Tile", "Overlap", "Threads", "Runs", "TimeoutSeconds", "OutputJson", "Force",
            "DryRun", "PrintProtocol",
        })
        {
            Assert.Contains(expected, parameters);
        }
    }

    [Fact]
    public void Script_protocol_and_tiling_rules_align_with_UpscaleHelper_source()
    {
        var root = RepoRoot();
        var helperDir = Path.Combine(root, "src", "Portal.AiHost.UpscaleHelper");
        var sessionSrc = File.ReadAllText(Path.Combine(helperDir, "UpscaleSession.cs"));
        var tilerSrc = File.ReadAllText(Path.Combine(helperDir, "Tiler.cs"));
        var upscalerSrc = File.ReadAllText(Path.Combine(helperDir, "Upscaler.cs"));
        var programSrc = File.ReadAllText(Path.Combine(helperDir, "Program.cs"));
        var scriptSrc = File.ReadAllText(ScriptPath());

        // Tiler.MinTile = 32 and overlap * 2 >= tile guard.
        var minTileMatch = Regex.Match(tilerSrc, @"public\s+const\s+int\s+MinTile\s*=\s*(\d+);");
        Assert.True(minTileMatch.Success);
        Assert.Contains($"$Tile -lt {minTileMatch.Groups[1].Value}", scriptSrc, StringComparison.Ordinal);
        Assert.Contains("overlap * 2 >= tile", tilerSrc, StringComparison.Ordinal);
        Assert.Contains("($Overlap * 2) -ge $Tile", scriptSrc, StringComparison.Ordinal);

        // Program.cs --version flag.
        Assert.Contains("\"--version\"", programSrc, StringComparison.Ordinal);
        Assert.Contains("--version", scriptSrc, StringComparison.Ordinal);

        // UpscaleSession ops and events used by measure-upscale.ps1.
        foreach (var op in new[] { "ping", "load", "upscale", "quit" })
        {
            Assert.Contains($"case \"{op}\":", sessionSrc, StringComparison.Ordinal);
            Assert.Contains($"'{op}'", scriptSrc, StringComparison.Ordinal);
        }

        foreach (var ev in new[] { "ready", "pong", "loaded", "progress", "done", "error" })
        {
            Assert.Contains($"\"{ev}\"", sessionSrc, StringComparison.Ordinal);
            Assert.Contains($"'{ev}'", scriptSrc, StringComparison.Ordinal);
        }

        // DeviceChoice values in Upscaler.cs.
        Assert.Contains("\"cpu\"", upscalerSrc, StringComparison.Ordinal);
        Assert.Contains("\"dml\"", upscalerSrc, StringComparison.Ordinal);
        Assert.Contains("\"dml:\"", upscalerSrc, StringComparison.Ordinal);
        Assert.Contains("cpu|dml", scriptSrc, StringComparison.Ordinal);
    }

    [Fact]
    public void DryRun_writes_structured_json_with_synthetic_png_and_never_overwrites_existing_output()
    {
        var shell = FindPowerShell();
        Assert.SkipWhen(shell is null, "PowerShell is not on PATH.");

        var outJson = Path.Combine(_tempDir, "dryrun-results.json");
        var (code, output) = RunScriptArgs(
            shell!,
            "-SelfTest",
            "-Width", "64",
            "-Height", "48",
            "-Scale", "4",
            "-Device", "cpu",
            "-OutputJson", outJson);

        Assert.True(code == 0, $"DryRun failed ({code}): {output}");
        Assert.True(File.Exists(outJson), "Expected OutputJson file to be created.");

        using var doc = JsonDocument.Parse(File.ReadAllText(outJson));
        var root = doc.RootElement;
        Assert.True(root.GetProperty("dry_run").GetBoolean());
        Assert.Equal(1, root.GetProperty("schema_version").GetInt32());
        Assert.Equal("cpu", root.GetProperty("settings").GetProperty("requested_device").GetString());
        Assert.Equal("synthetic", root.GetProperty("settings").GetProperty("input_source").GetString());

        var row = Assert.Single(root.GetProperty("results").EnumerateArray());
        Assert.Equal("dry_run", row.GetProperty("status").GetString());
        Assert.Equal(64, row.GetProperty("input_width").GetInt32());
        Assert.Equal(48, row.GetProperty("input_height").GetInt32());
        Assert.Equal(256, row.GetProperty("output_width").GetInt32());
        Assert.Equal(192, row.GetProperty("output_height").GetInt32());

        // Refuses to overwrite existing OutputJson unless -Force is passed.
        var (refuseCode, refuseOut) = RunScriptArgs(shell!, "-DryRun", "-OutputJson", outJson);
        Assert.NotEqual(0, refuseCode);
        Assert.Contains("already exists", refuseOut, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("-Device", "cuda")]
    [InlineData("-Scale", "3")]
    [InlineData("-Tile", "16")]
    [InlineData("-Overlap", "128")]
    public void Invalid_parameters_are_rejected_before_running_helper(string flag, string value)
    {
        var shell = FindPowerShell();
        Assert.SkipWhen(shell is null, "PowerShell is not on PATH.");

        var (code, _) = RunScriptArgs(shell!, "-DryRun", flag, value);
        Assert.NotEqual(0, code);
    }
}
