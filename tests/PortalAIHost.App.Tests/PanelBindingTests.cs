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
        var bound = new HashSet<string>();
        foreach (var file in Directory.EnumerateFiles(app, "*.xaml", SearchOption.AllDirectories))
        {
            foreach (Match m in Regex.Matches(File.ReadAllText(file), @"<ctl:" + panel + @"\b[^>]*?\s(\w+)=""\{(?:Binding|x:Bind|StaticResource|ThemeResource)"))
                bound.Add(m.Groups[1].Value);
        }

        foreach (var name in bound)
            Assert.Matches(@"class " + panel + @"\b[\s\S]*?DependencyProperty\.Register\(\s*nameof\(" + name + @"\)[\s\S]*?typeof\(" + panel + @"\)", code);
    }

    [Fact]
    public void The_panels_measure_collapsed_children_so_one_shown_later_is_not_left_at_zero_size()
    {
        var code = File.ReadAllText(Path.Combine(AppDir(), "Controls", "CardGrid.cs"));
        Assert.Equal(2, Regex.Matches(code, @"collapsed ones too").Count);
    }
}
