using System.Text.RegularExpressions;

namespace Portal.AiHost.Core.Tests.HomeLab;

/// <summary>
/// The repository must hold no real homelab address (docs/design/homelab-tab.md section 5). In every HomeLab file
/// the only IPv4 addresses allowed are loopback and the documentation ranges (192.0.2.x, 198.51.100.x, 203.0.113.x).
/// </summary>
public sealed class HomeLabNoRealAddressTests
{
    private static readonly Regex Ipv4 = new(@"\b(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})\b", RegexOptions.Compiled);

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "src", "Portal.AiHost.Core")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Repository root not found above the test output.");
    }

    private static bool Allowed(int a, int b, int c) =>
        a == 127
        || (a == 192 && b == 0 && c == 2)
        || (a == 198 && b == 51 && c == 100)
        || (a == 203 && b == 0 && c == 113);

    private static IEnumerable<string> HomeLabFiles(string root)
    {
        foreach (var top in new[] { "src", "tests", "docs" })
        {
            var dir = Path.Combine(root, top);
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                if (file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)
                    || file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                    || file.Contains(Path.DirectorySeparatorChar + ".claude" + Path.DirectorySeparatorChar))
                {
                    continue;
                }

                var name = Path.GetFileName(file);
                if (name.Contains("homelab", StringComparison.OrdinalIgnoreCase)
                    && Path.GetExtension(file) is ".cs" or ".xaml" or ".md" or ".json")
                {
                    yield return file;
                }
            }
        }
    }

    [Fact]
    public void HomeLab_files_hold_only_documentation_addresses()
    {
        var root = Root();
        var files = HomeLabFiles(root).ToList();
        Assert.NotEmpty(files);
        var bad = new List<string>();
        foreach (var file in files)
        {
            foreach (Match m in Ipv4.Matches(File.ReadAllText(file)))
            {
                if (int.Parse(m.Groups[1].Value) is var a && int.Parse(m.Groups[2].Value) is var b && int.Parse(m.Groups[3].Value) is var c
                    && !Allowed(a, b, c))
                {
                    bad.Add(Path.GetFileName(file) + ": " + m.Value);
                }
            }
        }

        Assert.Empty(bad);
    }

    [Fact]
    public void HomeLab_strings_hold_only_documentation_addresses()
    {
        var strings = Path.Combine(Root(), "src", "PortalAIHost.App", "Strings");
        var bad = new List<string>();
        foreach (var file in Directory.EnumerateFiles(strings, "Resources.resw", SearchOption.AllDirectories))
        {
            foreach (var line in File.ReadLines(file).Where(l => l.Contains("HomeLab", StringComparison.Ordinal)))
            {
                foreach (Match m in Ipv4.Matches(line))
                {
                    if (!Allowed(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value)))
                    {
                        bad.Add(file + ": " + m.Value);
                    }
                }
            }
        }

        Assert.Empty(bad);
    }
}
