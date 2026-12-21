using System.Diagnostics;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Portal.AiHost.Core.Tests.Packaging;

/// <summary>
/// Contract tests for build hardening (<c>Directory.Build.props</c>/<c>Directory.Build.targets</c>),
/// packaging scripts (PowerShell AST and <c>-DryRun</c>), manifest/resource/JSON parity,
/// Release publish leak scrubbing, and Debug PDB path mapping.
/// </summary>
public sealed class PackagingContractTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(
        Path.GetTempPath(),
        "portal-packaging-contract-tests-" + Guid.NewGuid().ToString("N"));

    public PackagingContractTests()
    {
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir) &&
            Path.GetFileName(_tempDir).StartsWith("portal-packaging-contract-tests-", StringComparison.Ordinal))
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

    private static (int Code, string Output) RunPowerShellCommand(string shell, string command, int timeoutMs = 120_000)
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
        Assert.True(proc.WaitForExit(timeoutMs), "PowerShell command timed out.");
        return (proc.ExitCode, stdout + err.Result);
    }

    private static (int Code, string Output) RunScriptArgs(string shell, string scriptPath, params string[] scriptArgs)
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
        psi.ArgumentList.Add(scriptPath);
        foreach (var a in scriptArgs)
        {
            psi.ArgumentList.Add(a);
        }

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start PowerShell.");
        var err = proc.StandardError.ReadToEndAsync();
        var stdout = proc.StandardOutput.ReadToEnd();
        Assert.True(proc.WaitForExit(120_000), $"{Path.GetFileName(scriptPath)} timed out.");
        return (proc.ExitCode, stdout + err.Result);
    }

    private static (int Code, string Output) RunDotnet(string workingDir, params string[] args) =>
        RunDotnet(workingDir, 300_000, args);

    private static (int Code, string Output) RunDotnet(string workingDir, int timeoutMs, params string[] args)
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start dotnet.");
        var err = proc.StandardError.ReadToEndAsync();
        var stdout = proc.StandardOutput.ReadToEnd();
        Assert.True(proc.WaitForExit(timeoutMs), $"dotnet {string.Join(' ', args)} timed out.");
        return (proc.ExitCode, stdout + err.Result);
    }

    private static List<string> ReadSentryProjectDirectoryValues(string assemblyPath)
    {
        var values = new List<string>();
        using var stream = File.OpenRead(assemblyPath);
        using var pe = new PEReader(stream);
        if (!pe.HasMetadata)
        {
            return values;
        }

        var mr = pe.GetMetadataReader();
        foreach (var handle in mr.GetCustomAttributes(EntityHandle.AssemblyDefinition))
        {
            var attr = mr.GetCustomAttribute(handle);
            if (attr.Constructor.Kind != HandleKind.MemberReference)
            {
                continue;
            }

            var ctor = mr.GetMemberReference((MemberReferenceHandle)attr.Constructor);
            if (ctor.Parent.Kind != HandleKind.TypeReference)
            {
                continue;
            }

            var typeRef = mr.GetTypeReference((TypeReferenceHandle)ctor.Parent);
            var typeName = mr.GetString(typeRef.Name);
            if (!string.Equals(typeName, "AssemblyMetadataAttribute", StringComparison.Ordinal))
            {
                continue;
            }

            var blob = mr.GetBlobReader(attr.Value);
            if (blob.Length < 4 || blob.ReadUInt16() != 0x0001)
            {
                continue;
            }

            var key = blob.ReadSerializedString();
            var value = blob.ReadSerializedString();
            if (string.Equals(key, "Sentry.ProjectDirectory", StringComparison.Ordinal))
            {
                values.Add(value ?? string.Empty);
            }
        }

        return values;
    }

    internal static List<string> ScanDirectoryForLeaks(string dir, string repoRoot, bool allowPdb)
    {
        var hits = new List<string>();
        var scanExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".exe", ".dll", ".winmd", ".pri", ".xml", ".json", ".config",
            ".manifest", ".resw", ".txt", ".md", ".ps1", ".bat", ".cmd", ".pdb",
        };

        var ciNeedles = new List<string>
        {
            ".cla" + "ude",
            "anthr" + "opic",
            "chat" + "gpt",
            "Co-Auth"+"ored-By",
            "Cla"+"ude Code",
            @"C:\Dev\Projects",
            "C:/Dev/Projects",
            @"C:\Dev\Projects\Portal",
            "C:/Dev/Projects/Portal",
            @"Portal Apps\",
            "Portal Apps/",
            ".worktrees",
            repoRoot,
            repoRoot.Replace('\\', '/'),
        };
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userProfile))
        {
            ciNeedles.Add(userProfile);
            ciNeedles.Add(userProfile.Replace('\\', '/'));
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            ciNeedles.Add(localAppData);
            ciNeedles.Add(localAppData.Replace('\\', '/'));
        }

        if (Environment.UserName.Length >= 3)
        {
            var user = Environment.UserName;
            var usersDir = "Use" + "rs";
            ciNeedles.Add($@"\{usersDir}\{user}\");
            ciNeedles.Add($@"\{usersDir}\{user}/");
            ciNeedles.Add($"/{usersDir}/{user}/");
            ciNeedles.Add($@"{usersDir}\{user}\");
            ciNeedles.Add($"{usersDir}/{user}/");
        }

        var csNeedles = new[] { "Portal Apps" };
        var latin1 = Encoding.GetEncoding(28591);

        foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
        {
            var ext = Path.GetExtension(file);
            if (!allowPdb && ext.Equals(".pdb", StringComparison.OrdinalIgnoreCase))
            {
                hits.Add($"{Path.GetFileName(file)}: stray PDB");
            }

            if (!scanExts.Contains(ext))
            {
                continue;
            }

            var bytes = File.ReadAllBytes(file);
            if (bytes.Length == 0)
            {
                continue;
            }

            var s1 = latin1.GetString(bytes);
            var s16a = bytes.Length >= 2
                ? Encoding.Unicode.GetString(bytes, 0, bytes.Length - (bytes.Length % 2))
                : string.Empty;
            var s16b = bytes.Length >= 3
                ? Encoding.Unicode.GetString(bytes, 1, (bytes.Length - 1) - ((bytes.Length - 1) % 2))
                : string.Empty;

            foreach (var needle in ciNeedles)
            {
                if (string.IsNullOrEmpty(needle))
                {
                    continue;
                }

                if (LeakScanRules.ContainsLeak(s1, needle) ||
                    LeakScanRules.ContainsLeak(s16a, needle) ||
                    LeakScanRules.ContainsLeak(s16b, needle))
                {
                    hits.Add($"{Path.GetFileName(file)}: matched '{needle}'");
                }
            }

            foreach (var needle in csNeedles)
            {
                if (s1.Contains(needle, StringComparison.Ordinal) ||
                    s16a.Contains(needle, StringComparison.Ordinal) ||
                    s16b.Contains(needle, StringComparison.Ordinal))
                {
                    hits.Add($"{Path.GetFileName(file)}: matched '{needle}'");
                }
            }
        }

        return hits;
    }

    [Fact]
    public void DirectoryBuildProps_Enforces_Deterministic_PathMap_And_NoPdb()
    {
        var propsPath = Path.Combine(RepoRoot(), "Directory.Build.props");
        var raw = File.ReadAllText(propsPath);
        var doc = XDocument.Parse(raw);

        Assert.Equal("true", doc.Descendants("Deterministic").FirstOrDefault()?.Value);
        Assert.Equal("false", doc.Descendants("EnableSourceLink").FirstOrDefault()?.Value);
        Assert.Equal("false", doc.Descendants("EmbedUntrackedSources").FirstOrDefault()?.Value);
        Assert.Equal("false", doc.Descendants("IncludeSourceRevisionInInformationalVersion").FirstOrDefault()?.Value);

        var noPdbEls = doc.Descendants("NoPdb").ToList();
        Assert.True(noPdbEls.Count >= 2);
        Assert.Contains(noPdbEls, el =>
            (el.Attribute("Condition")?.Value.Contains("Release", StringComparison.Ordinal) ?? false) &&
            (el.Attribute("Condition")?.Value.Contains("PublishRelease", StringComparison.Ordinal) ?? false) &&
            el.Value == "true");

        var noPdbGroup = doc.Descendants("PropertyGroup")
            .FirstOrDefault(g => g.Attribute("Condition")?.Value == "'$(NoPdb)' == 'true'");
        Assert.NotNull(noPdbGroup);
        Assert.Equal("embedded", noPdbGroup!.Element("DebugType")?.Value);
        Assert.Equal("true", noPdbGroup.Element("DebugSymbols")?.Value);
        Assert.Equal("false", noPdbGroup.Element("CopyOutputSymbolsToPublishDirectory")?.Value);
        Assert.Equal("false", noPdbGroup.Element("CopyOutputSymbolsToOutputDirectory")?.Value);

        foreach (var token in new[]
        {
            "_RepoRootDir",
            "_RepoRootTail",
            "_RepoRootTailLower",
            "_RepoDriveUpper",
            "_RepoDriveLower",
            "_RepoRootCasings",
            "_PathMapRepo",
            @"C:\Dev\=/_d/",
            @"c:\dev\=/_d/",
            "USERPROFILE",
            @".nuget\packages",
            "NUGET_PACKAGES",
            "LOCALAPPDATA",
            "ToLowerInvariant()",
        })
        {
            Assert.Contains(token, raw, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void DirectoryBuildTargets_Scrubs_Sentry_And_Stray_Release_Pdbs()
    {
        var targetsPath = Path.Combine(RepoRoot(), "Directory.Build.targets");
        var raw = File.ReadAllText(targetsPath);
        var doc = XDocument.Parse(raw);

        var targetNames = doc.Descendants("Target")
            .Select(t => t.Attribute("Name")?.Value)
            .Where(n => n is not null)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Contains("NeutralSentryDirBegin", targetNames);
        Assert.Contains("NeutralEditorConfigDirBegin", targetNames);
        Assert.Contains("_ScrubSentryProjectDirectoryAttribute", targetNames);
        Assert.Contains("_StripReleaseOutputSymbols", targetNames);
        Assert.Contains("_AiHostPathMapOnDiskCasing", targetNames);

        var usingTasks = doc.Descendants("UsingTask")
            .Select(t => t.Attribute("TaskName")?.Value)
            .Where(n => n is not null)
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains("AiHostCanonicalCasePath", usingTasks);

        var casingTarget = doc.Descendants("Target")
            .Single(t => t.Attribute("Name")?.Value == "_AiHostPathMapOnDiskCasing");
        Assert.Equal("CoreCompile", casingTarget.Attribute("BeforeTargets")?.Value);
        Assert.Contains("_RepoRootTail", casingTarget.Attribute("Condition")?.Value, StringComparison.Ordinal);

        var scrubTarget = doc.Descendants("Target")
            .Single(t => t.Attribute("Name")?.Value == "_ScrubSentryProjectDirectoryAttribute");
        Assert.Contains("'$(NoPdb)' == 'true'", scrubTarget.Attribute("Condition")?.Value, StringComparison.Ordinal);

        var stripTarget = doc.Descendants("Target")
            .Single(t => t.Attribute("Name")?.Value == "_StripReleaseOutputSymbols");
        Assert.Equal("'$(NoPdb)' == 'true'", stripTarget.Attribute("Condition")?.Value);
    }

    [Fact]
    public void Packaging_Scripts_Parse_Cleanly_Via_PowerShell_AST_And_Do_Not_Override_PathMap()
    {
        var shell = FindPowerShell();
        Assert.SkipWhen(shell is null, "PowerShell is not on PATH.");

        var root = RepoRoot();
        var scripts = new[]
        {
            Path.Combine(root, "scripts", "lib", "Test-PackageCleanliness.ps1"),
            Path.Combine(root, "scripts", "lib", "Test-StoreHelpers.ps1"),
            Path.Combine(root, "scripts", "build-msix.ps1"),
            Path.Combine(root, "scripts", "build-portable.ps1"),
            Path.Combine(root, "scripts", "pack-shared.ps1"),
            Path.Combine(root, "scripts", "build-upscale.ps1"),
            Path.Combine(root, "scripts", "build-vision.ps1"),
            Path.Combine(root, "scripts", "build-voice.ps1"),
        };

        foreach (var script in scripts)
        {
            Assert.True(File.Exists(script), $"Missing script: {script}");
            var psCommand = $$"""
                $errors = $null
                $tokens = $null
                $ast = [System.Management.Automation.Language.Parser]::ParseFile('{{script.Replace("'", "''", StringComparison.Ordinal)}}', [ref]$tokens, [ref]$errors)
                $errList = @($errors | ForEach-Object { $_.Message })
                $params = if ($ast.ParamBlock) { @($ast.ParamBlock.Parameters | ForEach-Object { $_.Name.VariablePath.UserPath }) } else { @() }
                [pscustomobject]@{ errors = $errList; params = $params } | ConvertTo-Json -Compress
                """;
            var (code, output) = RunPowerShellCommand(shell!, psCommand);
            Assert.True(code == 0, $"AST parse failed for {Path.GetFileName(script)}: {output}");

            using var doc = JsonDocument.Parse(output.Trim());
            Assert.Equal(0, doc.RootElement.GetProperty("errors").GetArrayLength());

            var name = Path.GetFileName(script);
            if (name is "build-msix.ps1" or "build-portable.ps1" or "pack-shared.ps1")
            {
                var paramSet = doc.RootElement.GetProperty("params").EnumerateArray()
                    .Select(e => e.GetString()!)
                    .ToHashSet(StringComparer.Ordinal);
                Assert.Contains("DryRun", paramSet);
                Assert.Contains("OutputDir", paramSet);
            }
        }

        foreach (var packScript in new[] { "build-msix.ps1", "build-portable.ps1" })
        {
            var src = File.ReadAllText(Path.Combine(root, "scripts", packScript));
            Assert.DoesNotContain("-p:PathMap", src, StringComparison.Ordinal);
            Assert.Contains("Assert-PackageCleanliness", src, StringComparison.Ordinal);
            Assert.Contains("-p:NoPdb=true", src, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Packaging_Scripts_DryRun_Succeed_Without_Creating_Builds_Output()
    {
        var shell = FindPowerShell();
        Assert.SkipWhen(shell is null, "PowerShell is not on PATH.");

        var root = RepoRoot();
        var cases = new (string Script, string[] Args)[]
        {
            ("build-msix.ps1", new[] { "-DryRun" }),
            ("build-msix.ps1", new[] { "-Store", "-PlaceholderIdentity", "-AllowMissingHelpers", "-DryRun" }),
            ("build-portable.ps1", new[] { "-DryRun" }),
            ("pack-shared.ps1", new[] { "-DryRun" }),
            ("Measure-UmaSpillRatio.ps1", new[] { "-DryRun" }),
        };

        foreach (var (script, args) in cases)
        {
            var (code, output) = RunScriptArgs(shell!, Path.Combine(root, "scripts", script), args);
            Assert.True(code == 0, $"{script} {string.Join(' ', args)} failed ({code}): {output}");
            Assert.Contains("DryRun OK:", output, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void PackageManifest_Resw_And_RepoJson_Are_Valid_And_In_Parity()
    {
        var root = RepoRoot();
        var appDir = Path.Combine(root, "src", "PortalAIHost.App");
        var manifest = XDocument.Load(Path.Combine(appDir, "Package.appxmanifest"));
        XNamespace f = "http://schemas.microsoft.com/appx/manifest/foundation/windows10";

        var identity = manifest.Root!.Element(f + "Identity");
        Assert.NotNull(identity);
        Assert.Matches(@"^\d+\.\d+\.\d+\.\d+$", identity!.Attribute("Version")?.Value ?? string.Empty);

        var locales = manifest.Root.Element(f + "Resources")!
            .Elements(f + "Resource")
            .Select(e => e.Attribute("Language")?.Value)
            .Where(v => !string.IsNullOrEmpty(v))
            .Cast<string>()
            .ToList();
        Assert.Equal(20, locales.Count);
        Assert.Equal(20, locales.Distinct(StringComparer.Ordinal).Count());

        var stringsDir = Path.Combine(appDir, "Strings");
        static Dictionary<string, string> ReadResw(string path)
        {
            var doc = XDocument.Load(path);
            return doc.Root!.Elements("data").ToDictionary(
                d => d.Attribute("name")!.Value,
                d => d.Element("value")?.Value ?? string.Empty,
                StringComparer.Ordinal);
        }

        static string Placeholders(string s) =>
            string.Join(",", Regex.Matches(s, @"\{\d+\}").Select(m => m.Value).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal));

        var en = ReadResw(Path.Combine(stringsDir, "en-US", "Resources.resw"));
        Assert.NotEmpty(en);

        foreach (var locale in locales)
        {
            var reswPath = Path.Combine(stringsDir, locale, "Resources.resw");
            Assert.True(File.Exists(reswPath), $"Missing Resources.resw for {locale}");
            var map = ReadResw(reswPath);
            Assert.Equal(en.Keys.OrderBy(k => k, StringComparer.Ordinal), map.Keys.OrderBy(k => k, StringComparer.Ordinal));
            foreach (var (k, v) in map)
            {
                Assert.False(string.IsNullOrWhiteSpace(v), $"Empty resw value for {locale}/{k}");
                Assert.Equal(Placeholders(en[k]), Placeholders(v));
            }
        }

        var jsonFiles = new List<string>();
        foreach (var dirRel in new[] { "engine", "catalogue" })
        {
            var dir = Path.Combine(root, dirRel);
            if (Directory.Exists(dir))
            {
                jsonFiles.AddRange(Directory.EnumerateFiles(dir, "*.json"));
            }
        }

        foreach (var rel in new[] { @"src\Portal.AppDirectory\suite-apps.json", @"addons\best-upscale\models.json" })
        {
            var p = Path.Combine(root, rel);
            if (File.Exists(p))
            {
                jsonFiles.Add(p);
            }
        }

        Assert.NotEmpty(jsonFiles);
        foreach (var file in jsonFiles)
        {
            using var _ = JsonDocument.Parse(File.ReadAllText(file, Encoding.UTF8));
        }
    }

    [Fact]
    public void BinaryLeakGuard_Detects_Pdb_Path_Ai_And_Sentry_Leaks_And_Passes_Clean_Dir()
    {
        var shell = FindPowerShell();
        Assert.SkipWhen(shell is null, "PowerShell is not on PATH.");

        var lib = Path.Combine(RepoRoot(), "scripts", "lib", "Test-PackageCleanliness.ps1");
        var cleanDir = Path.Combine(_tempDir, "clean");
        Directory.CreateDirectory(cleanDir);
        File.WriteAllText(Path.Combine(cleanDir, "Portal.Sample.txt"), "Companion Portal apps build clean.");
        File.WriteAllText(Path.Combine(cleanDir, "Sample.Token.txt"), $"Clean runtime token ({Environment.UserName}).");

        var (cleanCode, cleanOut) = RunPowerShellCommand(
            shell!,
            $"$ErrorActionPreference='Stop'; . '{lib}'; Assert-PackageCleanliness -Layout '{cleanDir}'");
        Assert.True(cleanCode == 0, cleanOut);

        if (Environment.UserName.Length >= 3)
        {
            var userPathDir = Path.Combine(_tempDir, "with-user-path");
            Directory.CreateDirectory(userPathDir);
            var usersDir = "Use" + "rs";
            File.WriteAllBytes(Path.Combine(userPathDir, "leaked.dll"),
                Encoding.ASCII.GetBytes($@"C:\{usersDir}\{Environment.UserName}\source\repo\file.cs"));
            var (userCode, _) = RunPowerShellCommand(
                shell!,
                $"$ErrorActionPreference='Stop'; . '{lib}'; Assert-PackageCleanliness -Layout '{userPathDir}'");
            Assert.NotEqual(0, userCode);
        }

        var pdbDir = Path.Combine(_tempDir, "with-pdb");
        Directory.CreateDirectory(pdbDir);
        File.WriteAllText(Path.Combine(pdbDir, "leaked.pdb"), "pdb");
        var (pdbCode, _) = RunPowerShellCommand(
            shell!,
            $"$ErrorActionPreference='Stop'; . '{lib}'; Assert-PackageCleanliness -Layout '{pdbDir}'");
        Assert.NotEqual(0, pdbCode);

        var aiDir = Path.Combine(_tempDir, "with-ai");
        Directory.CreateDirectory(aiDir);
        File.WriteAllBytes(Path.Combine(aiDir, "leaked.dll"), Encoding.Unicode.GetBytes("path\\.cla" + "ude\\skills"));
        var (aiCode, _) = RunPowerShellCommand(
            shell!,
            $"$ErrorActionPreference='Stop'; . '{lib}'; Assert-PackageCleanliness -Layout '{aiDir}'");
        Assert.NotEqual(0, aiCode);

        var sentryDir = Path.Combine(_tempDir, "with-sentry-attr");
        Directory.CreateDirectory(sentryDir);
        File.WriteAllBytes(Path.Combine(sentryDir, "Portal.Test.dll"), Encoding.ASCII.GetBytes("Sentry.ProjectDirectory"));
        var (sentryCode, _) = RunPowerShellCommand(
            shell!,
            $"$ErrorActionPreference='Stop'; . '{lib}'; Assert-PackageCleanliness -Layout '{sentryDir}'");
        Assert.NotEqual(0, sentryCode);
    }

    [Fact]
    public void StorePackageScript_BuildsTheUpscaleAndVisionHelpers_WhenTheyAreMissing()
    {
        var script = File.ReadAllText(Path.Combine(RepoRoot(), "scripts", "build-msix.ps1"));
        Assert.Matches(@"portal-upscale\.exe'\)\)\) \{[^}]*build-upscale\.ps1", script);
        Assert.Matches(@"portal-vision\.exe'\)\)\) \{[^}]*build-vision\.ps1", script);
        // The early check must not demand helpers the script builds itself; they are checked after the build step.
        Assert.DoesNotContain("-Check @('upscale', 'vision', 'ffmpeg')", script);
        Assert.Contains("-Check @('upscale', 'vision')", script);
    }

    [Fact]
    public void BinaryLeakGuard_SdCppLibraryAllowList_IsByHash_NotByName()
    {
        var shell = FindPowerShell();
        Assert.SkipWhen(shell is null, "PowerShell is not on PATH.");

        var lib = Path.Combine(RepoRoot(), "scripts", "lib", "Test-PackageCleanliness.ps1");
        var vocab = Encoding.ASCII.GetBytes("word list: " + "chat" + "gpt");

        int Run(string dir) => RunPowerShellCommand(
            shell!,
            $"$ErrorActionPreference='Stop'; . '{lib}'; Assert-PackageCleanliness -Layout '{dir}'").Code;

        // The right name in the right place, but not the pinned build (different bytes): scanned in full.
        var otherBuild = Path.Combine(_tempDir, "sdcpp-other-build");
        Directory.CreateDirectory(Path.Combine(otherBuild, "engine", "sdcpp", "vulkan"));
        File.WriteAllBytes(Path.Combine(otherBuild, "engine", "sdcpp", "vulkan", "stable-diffusion.dll"), vocab);
        Assert.NotEqual(0, Run(otherBuild));

        // The same name outside engine\sdcpp\ is scanned in full too.
        var elsewhere = Path.Combine(_tempDir, "sdcpp-elsewhere");
        Directory.CreateDirectory(Path.Combine(elsewhere, "engine", "vulkan"));
        File.WriteAllBytes(Path.Combine(elsewhere, "engine", "vulkan", "stable-diffusion.dll"), vocab);
        Assert.NotEqual(0, Run(elsewhere));
    }

    [Fact]
    public void BinaryLeakGuard_Exempts_Only_Vendor_Engine_Binaries_From_The_Vendor_Api_Needle()
    {
        var shell = FindPowerShell();
        Assert.SkipWhen(shell is null, "PowerShell is not on PATH.");

        var lib = Path.Combine(RepoRoot(), "scripts", "lib", "Test-PackageCleanliness.ps1");
        var vendorText = Encoding.ASCII.GetBytes("vendor api: " + "anthr" + "opic");

        int Run(string dir) => RunPowerShellCommand(
            shell!,
            $"$ErrorActionPreference='Stop'; . '{lib}'; Assert-PackageCleanliness -Layout '{dir}'").Code;

        // A fake vendor engine DLL under engine\ or tidy app\engine\ may carry the string.
        var okDir = Path.Combine(_tempDir, "vendor-ok");
        Directory.CreateDirectory(Path.Combine(okDir, "engine", "vulkan"));
        File.WriteAllBytes(Path.Combine(okDir, "engine", "vulkan", "llama-fake-impl.dll"), vendorText);
        File.WriteAllText(Path.Combine(okDir, "Portal.Own.txt"), "clean");
        Assert.Equal(0, Run(okDir));

        var tidyOkDir = Path.Combine(_tempDir, "vendor-tidy-ok");
        Directory.CreateDirectory(Path.Combine(tidyOkDir, "app", "engine", "vulkan"));
        Directory.CreateDirectory(Path.Combine(tidyOkDir, "app", "engine", "vision-models"));
        Directory.CreateDirectory(Path.Combine(tidyOkDir, "app", "engine", "voice", "models", "fixed"));
        File.WriteAllBytes(Path.Combine(tidyOkDir, "app", "engine", "vulkan", "llama-fake-impl.dll"), vendorText);
        File.WriteAllText(Path.Combine(tidyOkDir, "app", "engine", "vision-models", "siglip2-base-p16-224.tokenizer.json"), "philanth" + "ropic chat" + "gpt");
        File.WriteAllText(Path.Combine(tidyOkDir, "app", "engine", "voice", "models", "fixed", "lexicon-gb-en.txt"), "anthr" + "opical");
        File.WriteAllText(Path.Combine(tidyOkDir, "README.txt"), "clean");
        Assert.Equal(0, Run(tidyOkDir));

        // Any other JSON/text file inside engine\ still fails on the vendor needle, and pinned vocab still fails on other AI needles.
        var otherJsonDir = Path.Combine(_tempDir, "vendor-other-json");
        Directory.CreateDirectory(Path.Combine(otherJsonDir, "engine", "vision-models"));
        File.WriteAllBytes(Path.Combine(otherJsonDir, "engine", "vision-models", "other.json"), vendorText);
        Assert.NotEqual(0, Run(otherJsonDir));

        var vocabAiDir = Path.Combine(_tempDir, "vendor-vocab-ai");
        Directory.CreateDirectory(Path.Combine(vocabAiDir, "engine", "vision-models"));
        File.WriteAllText(Path.Combine(vocabAiDir, "engine", "vision-models", "siglip2-base-p16-224.tokenizer.json"), "path\\.cla" + "ude\\skills");
        Assert.NotEqual(0, Run(vocabAiDir));

        // Our own helper binary even inside engine\ still fails.
        var ownHelperDir = Path.Combine(_tempDir, "vendor-own-helper");
        Directory.CreateDirectory(Path.Combine(ownHelperDir, "engine", "voice"));
        File.WriteAllBytes(Path.Combine(ownHelperDir, "engine", "voice", "portal-voice-server.dll"), vendorText);
        Assert.NotEqual(0, Run(ownHelperDir));

        // The same string in our own DLL, outside engine\, still fails.
        var ownDir = Path.Combine(_tempDir, "vendor-own-dll");
        Directory.CreateDirectory(ownDir);
        File.WriteAllBytes(Path.Combine(ownDir, "Portal.Own.dll"), vendorText);
        Assert.NotEqual(0, Run(ownDir));

        // A non-binary file under engine\ still fails.
        var textDir = Path.Combine(_tempDir, "vendor-engine-text");
        Directory.CreateDirectory(Path.Combine(textDir, "engine", "vulkan"));
        File.WriteAllBytes(Path.Combine(textDir, "engine", "vulkan", "notes.txt"), vendorText);
        Assert.NotEqual(0, Run(textDir));

        // Other needles still fail inside engine\ (an AI tool folder name, a Sentry project path, a .pdb).
        var aiDir = Path.Combine(_tempDir, "vendor-engine-other-needle");
        Directory.CreateDirectory(Path.Combine(aiDir, "engine", "cpu"));
        File.WriteAllBytes(Path.Combine(aiDir, "engine", "cpu", "llama-fake-impl.dll"), Encoding.ASCII.GetBytes("path\\.cla" + "ude\\skills"));
        Assert.NotEqual(0, Run(aiDir));

        var sentryDir = Path.Combine(_tempDir, "vendor-engine-sentry");
        Directory.CreateDirectory(Path.Combine(sentryDir, "engine", "cpu"));
        File.WriteAllBytes(Path.Combine(sentryDir, "engine", "cpu", "llama-fake-impl.dll"), Encoding.ASCII.GetBytes("Sentry.ProjectDirectory"));
        Assert.NotEqual(0, Run(sentryDir));

        var pdbDir = Path.Combine(_tempDir, "vendor-engine-pdb");
        Directory.CreateDirectory(Path.Combine(pdbDir, "engine", "cpu"));
        File.WriteAllText(Path.Combine(pdbDir, "engine", "cpu", "x.pdb"), "pdb");
        Assert.NotEqual(0, Run(pdbDir));
    }

    [Fact]
    public void Scratch_Release_Publish_Has_Zero_Pdbs_Zero_Leaks_And_Scrubs_SentryProjectDirectory()
    {
        var root = RepoRoot();
        var pubDir = Path.Combine(_tempDir, "release-pub");
        Directory.CreateDirectory(pubDir);

        foreach (var projRel in new[]
        {
            @"src\Portal.AiHost.CrashReports\Portal.AiHost.CrashReports.csproj",
            @"src\Portal.AiHost.Server\Portal.AiHost.Server.csproj",
            @"src\Portal.AiHost.UpscaleHelper\Portal.AiHost.UpscaleHelper.csproj",
        })
        {
            var projName = Path.GetFileNameWithoutExtension(projRel);
            var targetOut = Path.Combine(pubDir, projName);
            var (code, output) = RunDotnet(
                root,
                "publish",
                Path.Combine(root, projRel),
                "-c", "Release",
                "-r", "win-x64",
                "--self-contained",
                "-p:PublishSingleFile=false",
                "-m:1",
                "-nr:false",
                "-o", targetOut,
                "--nologo",
                "-v", "q");
            Assert.True(code == 0, $"Release publish failed for {projName} ({code}): {output}");
        }

        Assert.Empty(Directory.EnumerateFiles(pubDir, "*.pdb", SearchOption.AllDirectories));
        var leaks = ScanDirectoryForLeaks(pubDir, root, allowPdb: false);
        Assert.True(leaks.Count == 0, "Leaks found in Release publish:\n" + string.Join('\n', leaks));

        var crashDll = Path.Combine(pubDir, "Portal.AiHost.CrashReports", "Portal.AiHost.CrashReports.dll");
        Assert.True(File.Exists(crashDll));
        Assert.Empty(ReadSentryProjectDirectoryValues(crashDll));

        var serverDll = Path.Combine(pubDir, "Portal.AiHost.Server", "Portal.AiHost.Server.dll");
        Assert.True(File.Exists(serverDll));
        Assert.Empty(ReadSentryProjectDirectoryValues(serverDll));

        var coreDll = Path.Combine(pubDir, "Portal.AiHost.Server", "Portal.AiHost.Core.dll");
        Assert.True(File.Exists(coreDll));
        Assert.Empty(ReadSentryProjectDirectoryValues(coreDll));

        var contractsDll = Path.Combine(pubDir, "Portal.AiHost.Server", "Portal.AiHost.Contracts.dll");
        Assert.True(File.Exists(contractsDll));
        Assert.Empty(ReadSentryProjectDirectoryValues(contractsDll));
    }

    [Fact]
    public void Scratch_Debug_Build_Preserves_Pdbs_With_Zero_Path_Leaks()
    {
        var root = RepoRoot();
        var dbgDir = Path.Combine(_tempDir, "debug-build");
        Directory.CreateDirectory(dbgDir);

        var (code, output) = RunDotnet(
            root,
            "build",
            Path.Combine(root, @"src\Portal.AiHost.CrashReports\Portal.AiHost.CrashReports.csproj"),
            "-c", "Debug",
            "-m:1",
            "-nr:false",
            "-o", dbgDir,
            "--nologo",
            "-v", "q");
        Assert.True(code == 0, $"Debug build failed ({code}): {output}");

        var pdb = Path.Combine(dbgDir, "Portal.AiHost.CrashReports.pdb");
        Assert.True(File.Exists(pdb), "Expected Debug PDB to be preserved.");
        Assert.True(new FileInfo(pdb).Length > 0);

        var (coreCode, coreOutput) = RunDotnet(
            root,
            "build",
            Path.Combine(root, @"src\Portal.AiHost.Core\Portal.AiHost.Core.csproj"),
            "-c", "Debug",
            "-m:1",
            "-nr:false",
            "-o", dbgDir,
            "--nologo",
            "-v", "q");
        Assert.True(coreCode == 0, $"Core Debug build failed ({coreCode}): {coreOutput}");

        var corePdb = Path.Combine(dbgDir, "Portal.AiHost.Core.pdb");
        Assert.True(File.Exists(corePdb), "Expected Core Debug PDB to be preserved.");
        Assert.True(new FileInfo(corePdb).Length > 0);

        var leaks = ScanDirectoryForLeaks(dbgDir, root, allowPdb: true);
        Assert.True(leaks.Count == 0, "Path leaks found in Debug build/PDB:\n" + string.Join('\n', leaks));

        var crashDll = Path.Combine(dbgDir, "Portal.AiHost.CrashReports.dll");
        var sentryDirs = ReadSentryProjectDirectoryValues(crashDll);
        foreach (var dir in sentryDirs)
        {
            Assert.Equal("/_/", dir);
        }
    }

    [Fact]
    public void Scratch_Release_Publish_App_Has_Zero_Leaks_When_Repo_Path_Casing_Changes_Between_Builds()
    {
        var root = RepoRoot();
        var variants = IsUnderDevRoot(root)
            ? new[] { @"C:\DEV\", @"C:\dev\", "all-lowercase", @"C:\Dev\" }
            : new[] { "all-lowercase", "exact" };

        var problems = new List<string>();
        var first = true;
        foreach (var variant in variants)
        {
            var spelled = RespellRoot(root, variant);
            Assert.True(Directory.Exists(spelled), $"Respelled root does not exist: {spelled}");
            var hits = RunScratchAppReleasePublishLeakScan(spelled, rebuild: first);
            first = false;
            if (hits.Count > 0)
            {
                problems.Add($"[{variant}] {string.Join(" | ", hits.Take(3))}");
            }
        }

        Assert.True(problems.Count == 0, "Release App publish leak(s): " + string.Join(" || ", problems));
    }

    private static bool IsUnderDevRoot(string root)
    {
        const string devMarker = @"\Dev\";
        return root.IndexOf(devMarker, StringComparison.OrdinalIgnoreCase) == 2;
    }

    private static string RespellRoot(string root, string variant)
    {
        if (variant == "exact")
        {
            return root;
        }

        if (variant == "all-lowercase")
        {
            return root.ToLowerInvariant();
        }

        const string devMarker = @"\Dev\";
        var idx = root.IndexOf(devMarker, StringComparison.OrdinalIgnoreCase);
        Assert.True(idx == 2, $"Repo root is not under <drive>:\\Dev\\: {root}");
        var rest = root[(idx + devMarker.Length)..];
        return variant switch
        {
            @"C:\Dev\" => @"C:\Dev\" + rest,
            @"C:\dev\" => @"C:\dev\" + rest,
            @"C:\DEV\" => @"C:\DEV\" + rest,
            _ => throw new ArgumentOutOfRangeException(nameof(variant), variant, null),
        };
    }

    private List<string> RunScratchAppReleasePublishLeakScan(string root, bool rebuild)
    {
        var scratch = Path.Combine(_tempDir, "app-rel-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);

        var appCsproj = Path.Combine(root, "src", "PortalAIHost.App", "PortalAIHost.App.csproj");
        var args = !rebuild
            ? new[]
            {
                "publish",
                appCsproj,
                "-c", "Release",
                "-r", "win-x64",
                "-p:Platform=x64",
                "-p:NoPdb=true",
                "-p:Deterministic=true",
                "-o", scratch,
                "-m:1",
                "-nr:false",
                "-v", "q",
                "--nologo",
            }
            : new[]
            {
                "msbuild",
                appCsproj,
                "-restore",
                "-t:Rebuild;Publish",
                "-p:Configuration=Release",
                "-p:RuntimeIdentifier=win-x64",
                "-p:_IsPublishing=true",
                "-p:Platform=x64",
                "-p:NoPdb=true",
                "-p:Deterministic=true",
                $"-p:PublishDir={scratch}\\",
                "-m:1",
                "-nr:false",
                "-v", "q",
                "-nologo",
            };

        var (code, output) = RunDotnet(root, args);
        Assert.True(code == 0, $"Release App publish failed ({root}, code {code}): {output}");
        return ScanDirectoryForLeaks(scratch, root, allowPdb: false);
    }

    [Fact]
    public void PackageManifest_Declares_PrivateOnly_Desktop2_FirewallRules_And_Docs()
    {
        var root = RepoRoot();
        var manifest = XDocument.Load(Path.Combine(root, "src", "PortalAIHost.App", "Package.appxmanifest"));
        XNamespace desktop2 = "http://schemas.microsoft.com/appx/manifest/desktop/windows10/2";
        var firewallExts = manifest.Descendants(desktop2 + "FirewallRules").ToList();
        var ruleGroup = Assert.Single(firewallExts);
        Assert.Equal("PortalAIHost.Service.exe", ruleGroup.Attribute("Executable")?.Value);

        var rules = ruleGroup.Elements(desktop2 + "Rule").ToList();
        var rule = Assert.Single(rules);
        Assert.Equal("in", rule.Attribute("Direction")?.Value);
        Assert.Equal("TCP", rule.Attribute("IPProtocol")?.Value);
        Assert.Equal("private", rule.Attribute("Profile")?.Value);
        Assert.False(string.IsNullOrWhiteSpace(rule.Attribute("LocalPortMin")?.Value));
        Assert.False(string.IsNullOrWhiteSpace(rule.Attribute("LocalPortMax")?.Value));

        var privacy = File.ReadAllText(Path.Combine(root, "docs", "store", "privacy-policy.md"));
        var listing = File.ReadAllText(Path.Combine(root, "docs", "store", "listing-en.md"));
        const string expectedNote = "Allows connections from your home (Private) network only, for sharing with your own devices.";
        Assert.Contains(expectedNote, privacy, StringComparison.Ordinal);
        Assert.Contains(expectedNote, listing, StringComparison.Ordinal);
    }

    [Fact]
    public void Source_Never_Modifies_Firewall_Or_Network_Profile()
    {
        var root = RepoRoot();
        var srcDir = Path.Combine(root, "src");
        var scriptsDir = Path.Combine(root, "scripts");
        var bannedPatterns = new[]
        {
            @"\bnetsh\b",
            @"INetFwPolicy2",
            @"HNetCfg\.FwPolicy2",
            @"Set-NetConnectionProfile",
            @"New-NetFirewallRule",
            @"Enable-NetFirewallRule",
        };
        var regex = new Regex(string.Join("|", bannedPatterns), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        var files = Directory.EnumerateFiles(srcDir, "*.*", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(scriptsDir, "*.*", SearchOption.AllDirectories))
            .Where(p => !p.EndsWith("Package.appxmanifest", StringComparison.OrdinalIgnoreCase))
            .Where(p => p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                || p.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase)
                || p.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase))
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase));

        var hits = new List<string>();
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            var match = regex.Match(text);
            if (match.Success)
            {
                hits.Add($"{Path.GetRelativePath(root, file)}: matched '{match.Value}'");
            }
        }

        Assert.True(hits.Count == 0, "Banned firewall/network-profile write reference found:\n" + string.Join('\n', hits));
    }
}
