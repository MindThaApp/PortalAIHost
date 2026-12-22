using System.Text.RegularExpressions;

namespace PortalAIHost.App.Tests;

/// <summary>XAML binds properties of the custom panels; the test projects never run the XAML compiler, so a plain CLR property there only fails when the page loads.</summary>
public class PanelBindingTests
{
    private static string AppDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "PortalAIHost.App");
            if (Directory.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("src/PortalAIHost.App");
    }

    [Theory]
    [InlineData("CardGrid")]
    [InlineData("ChipWrap")]
    public void A_panel_property_that_xaml_binds_is_a_dependency_property(string panel)
    {
        var app = AppDir();
        var code = File.ReadAllText(Path.Combine(app, "Controls", "CardGrid.cs"));
        var start = code.IndexOf("class " + panel, StringComparison.Ordinal);
        Assert.True(start >= 0, panel + " not found");
        var next = code.IndexOf("\npublic ", start + 10, StringComparison.Ordinal);
        var body = next < 0 ? code[start..] : code[start..next];

        // Properties the panel declares itself (inherited ones such as Margin are already dependency properties).
        var declared = Regex.Matches(body, @"public\s+(?!static)[\w<>?]+\s+(\w+)\s*(?:\{|=>)").Select(m => m.Groups[1].Value).ToHashSet();
        var bound = new HashSet<string>();
        foreach (var file in Directory.EnumerateFiles(app, "*.xaml", SearchOption.AllDirectories))
        {
            foreach (Match element in Regex.Matches(File.ReadAllText(file), @"<ctl:" + panel + @"\b[^>]*>"))
                foreach (Match attr in Regex.Matches(element.Value, @"\s(\w+)=""\{(?:Binding|x:Bind|StaticResource|ThemeResource)"))
                    bound.Add(attr.Groups[1].Value);
        }

        foreach (var name in bound.Where(declared.Contains))
            Assert.Matches(@"DependencyProperty\.Register\(\s*nameof\(" + name + @"\)", body);
        Assert.Contains("Spacing", declared); // the property the pages bind: keeps this test honest if the scan finds nothing
    }
}
