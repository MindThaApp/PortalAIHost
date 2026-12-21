using System.Text.RegularExpressions;
using PortalAIHost.App.Controls;
using Xunit;

namespace PortalAIHost.App.Tests;

/// <summary>
/// Ensures code-built brushes in PortalAIHost.App resolve through <c>ThemeBrush</c> against the
/// element's own theme and High Contrast rather than reading <c>Application.Current.Resources</c>
/// against the Windows theme or going stale on theme/accent changes.
/// </summary>
public sealed class ThemeBrushAuditTests
{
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

        throw new DirectoryNotFoundException("PortalAIHost.App folder not found above the test output.");
    }

    private static string ReadAppFile(params string[] parts) =>
        File.ReadAllText(Path.Combine([AppDir(), .. parts]));

    [Fact]
    public void Code_never_reads_a_brush_straight_from_application_resources()
    {
        var appDir = AppDir();
        // Matches both literal brush keys ("...Brush") and ternary/dynamic brush lookups (e.g. plain ? "...Brush" : ...).
        var brushLookup = new Regex(
            @"Application\.Current\s*\??\.\s*Resources\s*\[[^\]]*Brush[^\]]*\]",
            RegexOptions.CultureInvariant);

        var offenders = Directory.EnumerateFiles(appDir, "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Split(Path.DirectorySeparatorChar).Any(s => s is "obj" or "bin"))
            .Where(p => Path.GetFileName(p) != "ThemeBrush.cs")
            .Where(p => brushLookup.IsMatch(File.ReadAllText(p)))
            .Select(p => Path.GetRelativePath(appDir, p).Replace('\\', '/'))
            .ToArray();

        Assert.Empty(offenders);
    }

    [Fact]
    public void MainWindow_binds_Root_and_PaletteCard_backgrounds_with_ThemeBrush()
    {
        var source = ReadAppFile("MainWindow.xaml.cs");
        Assert.Contains("ThemeBrush.Bind(Root,", source, StringComparison.Ordinal);
        Assert.Contains("ThemeBrush.Unbind(Root,", source, StringComparison.Ordinal);
        Assert.Contains("ThemeBrush.Bind(PaletteCard,", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Application.Current.Resources[\"SolidBackgroundFillColorBaseBrush\"]", source, StringComparison.Ordinal);
    }

    [Fact]
    public void TrayPopupWindow_binds_Root_background_with_ThemeBrush()
    {
        var source = ReadAppFile("TrayPopupWindow.xaml.cs");
        Assert.Contains("ThemeBrush.Bind(Root,", source, StringComparison.Ordinal);
        Assert.Contains("ThemeBrush.Unbind(Root,", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Application.Current.Resources[\"SolidBackgroundFillColorBaseBrush\"]", source, StringComparison.Ordinal);
    }

    [Fact]
    public void WelcomeWindow_binds_Root_background_with_ThemeBrush_and_tracks_system_color_changes()
    {
        var source = ReadAppFile("WelcomeWindow.xaml.cs");
        Assert.Contains("ThemeBrush.Bind(Root,", source, StringComparison.Ordinal);
        Assert.Contains("ThemeBrush.Unbind(Root,", source, StringComparison.Ordinal);
        Assert.Contains("ColorValuesChanged", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Application.Current.Resources[\"SolidBackgroundFillColorBaseBrush\"]", source, StringComparison.Ordinal);
    }

    [Fact]
    public void WinUiDialogService_Client_binds_error_foreground_with_ThemeBrush()
    {
        var source = ReadAppFile("Services", "WinUiDialogService.Client.cs");
        Assert.Contains("ThemeBrush.Bind(", source, StringComparison.Ordinal);
        Assert.Contains("\"SystemFillColorCriticalBrush\"", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Application.Current.Resources[\"SystemFillColorCriticalBrush\"]", source, StringComparison.Ordinal);
    }

    [Fact]
    public void WinUiDialogService_NonModal_binds_popup_card_and_side_pane_brushes_with_ThemeBrush()
    {
        var source = ReadAppFile("Services", "WinUiDialogService.NonModal.cs");
        Assert.Equal(2, Regex.Matches(source, @"ThemeBrush\.Bind\(card,\s*Border\.BackgroundProperty,\s*""SolidBackgroundFillColorBaseBrush""\)").Count);
        Assert.Equal(2, Regex.Matches(source, @"ThemeBrush\.Bind\(card,\s*Border\.BorderBrushProperty,\s*""AppCardStrokeBrush""\)").Count);
        Assert.DoesNotContain("Application.Current.Resources[\"SolidBackgroundFillColorBaseBrush\"]", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Application.Current.Resources[\"AppCardStrokeBrush\"]", source, StringComparison.Ordinal);
    }

    [Fact]
    public void WinUiDialogService_Tools_binds_summary_card_problem_and_copied_brushes_with_ThemeBrush()
    {
        var source = ReadAppFile("Services", "WinUiDialogService.Tools.cs");
        Assert.Contains("ThemeBrush.Bind(summaryCard, Border.BackgroundProperty, \"CardBackgroundFillColorDefaultBrush\")", source, StringComparison.Ordinal);
        Assert.Contains("ThemeBrush.Bind(summaryCard, Border.BorderBrushProperty, \"CardStrokeColorDefaultBrush\")", source, StringComparison.Ordinal);
        Assert.Matches(@"var problem = ThemeBrush\.Bind\(new TextBlock[\s\S]*?TextBlock\.ForegroundProperty,\s*""SystemFillColorCriticalBrush""\)", source);
        Assert.Matches(@"var copied = ThemeBrush\.Bind\(new TextBlock[\s\S]*?TextBlock\.ForegroundProperty,\s*""SystemFillColorSuccessBrush""\)", source);
        Assert.Contains("ThemeBrush.Bind(copied, TextBlock.ForegroundProperty, ok ? \"SystemFillColorSuccessBrush\" : \"SystemFillColorCriticalBrush\")", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Application.Current.Resources[", source, StringComparison.Ordinal);
    }

    [Fact]
    public void WinUiDialogService_WorksWith_binds_note_and_problem_foregrounds_with_ThemeBrush()
    {
        var source = ReadAppFile("Services", "WinUiDialogService.WorksWith.cs");
        Assert.Matches(@"var note = ThemeBrush\.Bind\(new TextBlock[\s\S]*?TextBlock\.ForegroundProperty,\s*""TextFillColorSecondaryBrush""\)", source);
        Assert.Equal(2, Regex.Matches(source, @"var problem = ThemeBrush\.Bind\(new TextBlock[\s\S]*?TextBlock\.ForegroundProperty,\s*""SystemFillColorCriticalBrush""\)").Count);
        Assert.DoesNotContain("Application.Current.Resources[", source, StringComparison.Ordinal);
    }

    [Fact]
    public void AppServices_BuildCloudConfirmPreview_binds_background_with_ThemeBrush_instead_of_hardcoded_rgb()
    {
        var source = ReadAppFile("Services", "AppServices.cs");
        Assert.Contains("ThemeBrush.Bind(", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Color.FromArgb(255, 43, 43, 43)", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Color.FromArgb(255, 243, 243, 243)", source, StringComparison.Ordinal);
    }

    [Fact]
    public void ListWrapNavigation_ResolveAccentColor_uses_live_UISettings_and_HighContrast()
    {
        var source = ReadAppFile("Controls", "ListWrapNavigation.cs");
        Assert.Contains("HighContrast", source, StringComparison.Ordinal);
        Assert.Contains("UIColorType.Accent", source, StringComparison.Ordinal);
        Assert.Contains("UIElementType.Highlight", source, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false, "Light")]
    [InlineData(false, true, "Dark")]
    [InlineData(true, false, "HighContrast")]
    [InlineData(true, true, "HighContrast")]
    public void ResolveThemeKey_covers_Light_Dark_and_HighContrast(bool highContrast, bool isDark, string expected)
    {
        Assert.Equal(expected, ThemeBrushPolicy.ResolveThemeKey(highContrast, isDark));
    }

    [Fact]
    public void ResolveEffectiveIsDark_honours_app_Dark_when_Windows_is_Light_and_vice_versa()
    {
        // App explicitly Dark while Windows (ActualTheme before Load) is Light -> Dark wins.
        Assert.True(ThemeBrushPolicy.ResolveEffectiveIsDark(requestedIsDark: true, actualIsDark: false));
        // App explicitly Light while Windows is Dark -> Light wins.
        Assert.False(ThemeBrushPolicy.ResolveEffectiveIsDark(requestedIsDark: false, actualIsDark: true));
        // App follows Default -> follows ActualTheme.
        Assert.True(ThemeBrushPolicy.ResolveEffectiveIsDark(requestedIsDark: null, actualIsDark: true));
        Assert.False(ThemeBrushPolicy.ResolveEffectiveIsDark(requestedIsDark: null, actualIsDark: false));
    }

    [Fact]
    public void ResolveResource_picks_Light_Dark_HighContrast_and_AppDark_WindowsLight_correctly()
    {
        var xamlControls = new FakeDict
        {
            ThemeDictionaries =
            {
                ["Light"] = new FakeDict { Direct = { ["SolidBackgroundFillColorBaseBrush"] = "light-bg", ["SystemFillColorCriticalBrush"] = "light-err" } },
                ["Dark"] = new FakeDict { Direct = { ["SolidBackgroundFillColorBaseBrush"] = "dark-bg", ["SystemFillColorCriticalBrush"] = "dark-err" } },
                ["HighContrast"] = new FakeDict { Direct = { ["SolidBackgroundFillColorBaseBrush"] = "hc-bg", ["SystemFillColorCriticalBrush"] = "hc-err" } },
            },
        };
        var appResources = new FakeDict
        {
            MergedDictionaries = { xamlControls },
            ThemeDictionaries =
            {
                ["Default"] = new FakeDict { Direct = { ["AppCardStrokeBrush"] = "default-stroke" } },
                ["HighContrast"] = new FakeDict { Direct = { ["AppCardStrokeBrush"] = "hc-stroke" } },
            },
        };

        // Light
        Assert.Equal("light-bg", Resolve(appResources, "SolidBackgroundFillColorBaseBrush", highContrast: false, requestedIsDark: false, windowsIsDark: false));
        // Dark
        Assert.Equal("dark-bg", Resolve(appResources, "SolidBackgroundFillColorBaseBrush", highContrast: false, requestedIsDark: true, windowsIsDark: true));
        // App Dark on Windows Light
        Assert.Equal("dark-err", Resolve(appResources, "SystemFillColorCriticalBrush", highContrast: false, requestedIsDark: true, windowsIsDark: false));
        // High Contrast overrides both Light and Dark, including merged dictionaries even when root has Default
        Assert.Equal("hc-bg", Resolve(appResources, "SolidBackgroundFillColorBaseBrush", highContrast: true, requestedIsDark: false, windowsIsDark: false));
        Assert.Equal("hc-stroke", Resolve(appResources, "AppCardStrokeBrush", highContrast: true, requestedIsDark: true, windowsIsDark: false));
        // Default fallback when Dark/Light dictionary does not define AppCardStrokeBrush
        Assert.Equal("default-stroke", Resolve(appResources, "AppCardStrokeBrush", highContrast: false, requestedIsDark: true, windowsIsDark: false));
    }

    [Fact]
    public void ResolveResource_prefers_later_merged_dictionary_overrides()
    {
        var baseDict = new FakeDict
        {
            ThemeDictionaries = { ["Dark"] = new FakeDict { Direct = { ["AccentBrush"] = "base-dark" } } },
        };
        var overrideDict = new FakeDict
        {
            ThemeDictionaries = { ["Dark"] = new FakeDict { Direct = { ["AccentBrush"] = "override-dark" } } },
        };
        var root = new FakeDict { MergedDictionaries = { baseDict, overrideDict } };

        Assert.Equal("override-dark", Resolve(root, "AccentBrush", highContrast: false, requestedIsDark: true, windowsIsDark: false));
    }

    [Fact]
    public void ThemeBrushBindings_updates_on_theme_and_accent_switches_and_replaces_keys_cleanly()
    {
        var palette = new Dictionary<(string Theme, string Key), string>
        {
            [("Light", "SuccessBrush")] = "light-green",
            [("Dark", "SuccessBrush")] = "dark-green",
            [("HighContrast", "SuccessBrush")] = "hc-green",
            [("Light", "CriticalBrush")] = "light-red",
            [("Dark", "CriticalBrush")] = "dark-red",
            [("HighContrast", "CriticalBrush")] = "hc-red",
            [("Dark", "AccentBrush")] = "dark-accent-1",
        };

        var applied = new Dictionary<string, string?>();
        var bindings = new ThemeBrushBindings<string>();

        void Refresh(string theme)
        {
            foreach (var pair in bindings.Snapshot())
            {
                applied[pair.Key] = palette[(theme, pair.Value)];
            }
        }

        // Initial bind in Dark on Windows Light
        bindings.Set("Foreground", "SuccessBrush");
        Refresh("Dark");
        Assert.Equal("dark-green", applied["Foreground"]);

        // Rebind same property to CriticalBrush (e.g. copy failed)
        bindings.Set("Foreground", "CriticalBrush");
        Refresh("Dark");
        Assert.Equal("dark-red", applied["Foreground"]);

        // Theme switch Dark -> Light -> HighContrast: only CriticalBrush is re-applied
        Refresh("Light");
        Assert.Equal("light-red", applied["Foreground"]);
        Refresh("HighContrast");
        Assert.Equal("hc-red", applied["Foreground"]);

        // Accent switch (palette mutates without theme name changing)
        bindings.Set("Background", "AccentBrush");
        Refresh("Dark");
        Assert.Equal("dark-accent-1", applied["Background"]);
        palette[("Dark", "AccentBrush")] = "dark-accent-2";
        Refresh("Dark");
        Assert.Equal("dark-accent-2", applied["Background"]);

        // Unbind stops overwriting cleared property on future refreshes
        Assert.True(bindings.Remove("Background"));
        applied["Background"] = null;
        palette[("Dark", "AccentBrush")] = "dark-accent-3";
        Refresh("Dark");
        Assert.Null(applied["Background"]);
        Assert.Equal("dark-red", applied["Foreground"]);
    }

    private static object? Resolve(FakeDict root, string key, bool highContrast, bool? requestedIsDark, bool windowsIsDark)
    {
        var isDark = ThemeBrushPolicy.ResolveEffectiveIsDark(requestedIsDark, windowsIsDark);
        var theme = ThemeBrushPolicy.ResolveThemeKey(highContrast, isDark);
        return ThemeBrushPolicy.ResolveResource(
            root,
            key,
            theme,
            static (d, t) => d.ThemeDictionaries.GetValueOrDefault(t),
            static d => d.MergedDictionaries,
            static (d, k) => d.Direct.GetValueOrDefault(k));
    }

    private sealed class FakeDict
    {
        public Dictionary<string, FakeDict> ThemeDictionaries { get; } = new(StringComparer.Ordinal);
        public List<FakeDict> MergedDictionaries { get; } = new();
        public Dictionary<string, object> Direct { get; } = new(StringComparer.Ordinal);
    }
}
