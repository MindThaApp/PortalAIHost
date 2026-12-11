using System.Reflection;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;

namespace Portal.AiHost.PlatformGuard.Tests;

/// <summary>
/// Keeps the libraries both hosts share free of Windows-only code. They must build for plain net10.0, must not reference the
/// Windows projects, and any Windows-only API in their source must sit behind an operating system check.
/// </summary>
public sealed partial class SharedLibraryGuardTests
{
    /// <summary>The libraries the Linux and the Windows host both load.</summary>
    private static readonly string[] Shared =
    [
        "Portal.AiHost.Contracts", "Portal.AiHost.Models", "Portal.AiHost.Core", "Portal.AiHost.Server",
        "Portal.AiHost.Engine", "Portal.AiHost.Client",
    ];

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PortalAIHost.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    public static TheoryData<string> Libraries => [.. Shared];

    [Theory]
    [MemberData(nameof(Libraries))]
    public void Project_targets_plain_net10_and_references_no_windows_project(string library)
    {
        var csproj = File.ReadAllText(Path.Combine(Root(), "src", library, library + ".csproj"));
        Assert.DoesNotContain("-windows", csproj, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("UseWinUI", csproj, StringComparison.Ordinal);
        Assert.DoesNotContain("UseWPF", csproj, StringComparison.Ordinal);
        Assert.DoesNotContain("UseWindowsForms", csproj, StringComparison.Ordinal);
        Assert.DoesNotContain(".Windows", csproj.Replace("Portal.AiHost.Platform.Windows.Tests", ""), StringComparison.Ordinal);
        Assert.DoesNotContain("Microsoft.Windows.", csproj, StringComparison.Ordinal);
        var tfm = TargetFrameworkOf(csproj);
        Assert.True(tfm is null || tfm == "net10.0", $"{library} targets {tfm}.");
    }

    [Theory]
    [MemberData(nameof(Libraries))]
    public void Built_assembly_has_no_target_platform(string library)
    {
        var assembly = Assembly.Load(library);
        Assert.Null(assembly.GetCustomAttribute<TargetPlatformAttribute>());
        Assert.Null(assembly.GetCustomAttribute<SupportedOSPlatformAttribute>());
        var tfm = assembly.GetCustomAttribute<TargetFrameworkAttribute>()?.FrameworkName;
        Assert.Equal(".NETCoreApp,Version=v10.0", tfm);
    }

    /// <summary>APIs that exist only on Windows (or tie the code to it).</summary>
    [GeneratedRegex(@"DllImport\s*\(\s*""(kernel32|user32|advapi32|ole32|shell32|ntdll|dxgi|pdh|iphlpapi|crypt32|ws2_32|userenv|wtsapi32|gdi32|dwmapi|winmm|psapi)|LibraryImport\s*\(\s*""(kernel32|user32|advapi32|ole32|shell32|ntdll|dxgi|pdh|iphlpapi|crypt32|ws2_32|userenv|wtsapi32|gdi32|dwmapi|winmm|psapi)|Microsoft\.Win32\.Registry|System\.Management\b|ProtectedData\b|WindowsIdentity|WindowsPrincipal|System\.Security\.AccessControl|Windows\.Storage|Windows\.UI|Microsoft\.UI|\bSetupApi\b|ManagementObjectSearcher", RegexOptions.CultureInvariant)]
    private static partial Regex Banned();

    [GeneratedRegex(@"OperatingSystem\.IsWindows\(\)|RuntimeInformation\.IsOSPlatform\(OSPlatform\.Windows\)|\[SupportedOSPlatform\(""windows", RegexOptions.CultureInvariant)]
    private static partial Regex Guard();

    [Theory]
    [MemberData(nameof(Libraries))]
    public void Windows_only_apis_in_shared_source_sit_behind_an_os_check(string library)
    {
        var unguarded = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Root(), "src", library), "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ||
                file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            {
                continue;
            }

            var text = File.ReadAllText(file);
            if (Banned().IsMatch(text) && !Guard().IsMatch(text))
            {
                unguarded.Add(Path.GetRelativePath(Root(), file));
            }
        }

        Assert.True(unguarded.Count == 0, "Windows-only API without an OS check in: " + string.Join(", ", unguarded));
    }

    [Fact]
    public void The_banned_pattern_catches_what_it_should()
    {
        Assert.Matches(Banned(), "[DllImport(\"kernel32.dll\")] static extern int X();");
        Assert.Matches(Banned(), "using Microsoft.Win32.Registry;");
        Assert.Matches(Banned(), "ProtectedData.Protect(a, b, scope)");
        Assert.DoesNotMatch(Banned(), "using System.Security.Cryptography; AesGcm");
    }

    [Fact]
    public void The_windows_only_projects_are_not_part_of_the_linux_host()
    {
        foreach (var project in new[] { "PortalAIHost.LinuxService", "Portal.AiHost.Platform.Linux" })
        {
            var csproj = File.ReadAllText(Path.Combine(Root(), "src", project, project + ".csproj"));
            // Only the build instructions count, not the comments around them.
            var lines = csproj.Split('\n').Where(l => !l.TrimStart().StartsWith("<!--", StringComparison.Ordinal)).ToList();
            Assert.DoesNotContain(lines, l => l.Contains("Include=", StringComparison.Ordinal) &&
                (l.Contains("Platform.Windows", StringComparison.Ordinal) || l.Contains("Models.Windows", StringComparison.Ordinal)));
            Assert.DoesNotContain(lines, l => l.Contains("-windows", StringComparison.Ordinal));
        }
    }

    private static string? TargetFrameworkOf(string csproj) =>
        TfmRegex().Match(csproj) is { Success: true } m ? m.Groups[1].Value : null;

    [GeneratedRegex(@"<TargetFramework>([^<]+)</TargetFramework>")]
    private static partial Regex TfmRegex();
}
