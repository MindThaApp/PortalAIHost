using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace PortalAIHost.App.Tests;

/// <summary>
/// Source checks for High Contrast accent mapping, backplate suppression, and safe accent/ThemeDictionaries usage.
/// </summary>
public sealed class HighContrastAccentTests
{
    private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static string AppDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "PortalAIHost.App");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("PortalAIHost.App folder not found above test output.");
    }

    private static IEnumerable<(string File, string Text)> CsFiles() =>
        Directory.EnumerateFiles(AppDir(), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(p => p is "obj" or "bin"))
            .Select(f => (Path.GetRelativePath(AppDir(), f).Replace('\\', '/'), File.ReadAllText(f)));

    [Fact]
    public void High_contrast_dictionary_maps_accent_fill_and_on_accent_text_to_system_highlight_colours()
    {
        var doc = XDocument.Load(Path.Combine(AppDir(), "App.xaml"));
        var hc = doc.Descendants(Presentation + "ResourceDictionary")
            .FirstOrDefault(d => (string?)d.Attribute(Xaml + "Key") == "HighContrast");
        Assert.NotNull(hc);

        var brushes = hc!.Elements(Presentation + "SolidColorBrush")
            .ToDictionary(e => (string?)e.Attribute(Xaml + "Key") ?? "", e => (string?)e.Attribute("Color") ?? "");

        Assert.Equal("{ThemeResource SystemColorHighlightColor}", brushes.GetValueOrDefault("AccentFillColorDefaultBrush"));
        Assert.Equal("{ThemeResource SystemColorHighlightTextColor}", brushes.GetValueOrDefault("TextOnAccentFillColorPrimaryBrush"));
    }

    [Fact]
    public void Text_backplate_is_off_for_the_whole_app()
    {
        var appCs = File.ReadAllText(Path.Combine(AppDir(), "App.xaml.cs"));
        Assert.Contains("HighContrastAdjustment = ApplicationHighContrastAdjustment.None;", appCs, StringComparison.Ordinal);
    }

    [Fact]
    public void Live_accent_derivation_does_not_read_winui_theme_resource_entries()
    {
        var readPattern = new Regex(
            @"Resources(?:\.TryGetValue\(|\[)\s*""(?:SystemAccentColor[^""]*|AccentFillColor[^""]*|AccentTextFillColor[^""]*|TextOnAccentFillColor[^""]*)""",
            RegexOptions.CultureInvariant);

        var hits = CsFiles()
            .Where(f => readPattern.IsMatch(f.Text))
            .Select(f => f.File)
            .ToList();

        Assert.True(hits.Count == 0, "Do not read WinUI accent theme resources to derive colours: " + string.Join(", ", hits));
    }

    [Fact]
    public void Accent_brushes_are_not_set_at_top_level_of_app_resources()
    {
        var doc = XDocument.Load(Path.Combine(AppDir(), "App.xaml"));
        var appResources = doc.Descendants(Presentation + "Application.Resources").First();
        var topDict = appResources.Element(Presentation + "ResourceDictionary")!;
        var topLevelKeys = topDict.Elements()
            .Where(e => e.Name.LocalName != "ResourceDictionary.MergedDictionaries" && e.Name.LocalName != "ResourceDictionary.ThemeDictionaries")
            .Select(e => (string?)e.Attribute(Xaml + "Key"))
            .Where(k => k is not null && (k.Contains("AccentFillColor", StringComparison.Ordinal) || k.Contains("TextOnAccentFillColor", StringComparison.Ordinal) || k.Contains("AccentTextFillColor", StringComparison.Ordinal)))
            .ToList();

        Assert.True(topLevelKeys.Count == 0, "Accent brushes must live inside ThemeDictionaries only: " + string.Join(", ", topLevelKeys));

        var writePattern = new Regex(
            @"Application\.Current(?:\?)?\.Resources\s*\[\s*""(?:AccentFillColor[^""]*|TextOnAccentFillColor[^""]*|AccentTextFillColor[^""]*)""\s*\]\s*=",
            RegexOptions.CultureInvariant);
        var codeHits = CsFiles().Where(f => writePattern.IsMatch(f.Text)).Select(f => f.File).ToList();
        Assert.True(codeHits.Count == 0, "Do not assign accent brushes at top level of App.Resources: " + string.Join(", ", codeHits));
    }
}
