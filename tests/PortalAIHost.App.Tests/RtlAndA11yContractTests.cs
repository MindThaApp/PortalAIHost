using System.Xml.Linq;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;
using Xunit;

namespace PortalAIHost.App.Tests;

public sealed class RtlAndA11yContractTests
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

        throw new DirectoryNotFoundException("PortalAIHost.App folder not found above test output.");
    }

    private static string ReadAppFile(params string[] relativeParts) =>
        File.ReadAllText(Path.Combine([AppDir(), .. relativeParts]));

    [Theory]
    [InlineData("Pages", "AboutPage.xaml", true)]
    [InlineData("Pages", "DevicesPage.xaml", true)]
    [InlineData("Pages", "ModelsPage.xaml", true)]
    [InlineData("Pages", "SettingsPage.xaml", true)]
    [InlineData("Pages", "SuiteAppsPage.xaml", true)]
    [InlineData("Pages", "TryItPage.xaml", true)]
    [InlineData("Pages", "WhatsNewPage.xaml", true)]
    [InlineData("Pages", "AppsPage.xaml", true)]
    [InlineData("Pages", "HomePage.xaml", true)]
    [InlineData("TrayPopupWindow.xaml", "", true)]
    public void Outer_ScrollViewer_IsTabStop_matches_conditional_focusable_contract(
        string folderOrFile,
        string file,
        bool expectedNoTabStop)
    {
        var raw = string.IsNullOrEmpty(file)
            ? ReadAppFile(folderOrFile)
            : ReadAppFile(folderOrFile, file);
        var doc = XDocument.Parse(raw);
        var outerScroller = doc.Descendants()
            .First(e => e.Name.LocalName == "ScrollViewer");
        var isTabStop = outerScroller.Attribute("IsTabStop")?.Value;

        if (expectedNoTabStop)
        {
            Assert.Equal("False", isTabStop);
        }
        else
        {
            Assert.Null(isTabStop);
        }
    }

    [Theory]
    [InlineData("MainWindow.xaml", "Palette.FooterTip", false)]
    [InlineData("Pages\\HomePage.xaml", "HomeTitle", true)]
    [InlineData("Pages\\ModelsPage.xaml", "ModelsTitle", true)]
    [InlineData("Pages\\AppsPage.xaml", "AppsTitle", true)]
    [InlineData("Pages\\DevicesPage.xaml", "DevicesTitle", true)]
    [InlineData("Pages\\TryItPage.xaml", "TryItTitle", true)]
    [InlineData("Pages\\SuiteAppsPage.xaml", "SuiteAppsTitle", true)]
    [InlineData("Pages\\SettingsPage.xaml", "SettingsTitle", true)]
    [InlineData("Pages\\AboutPage.xaml", "AboutTitle", true)]
    [InlineData("Pages\\WhatsNewPage.xaml", "ViewModel.Heading", true)]
    [InlineData("TrayPopupWindow.xaml", "HeaderText", true)]
    [InlineData("WelcomeWindow.xaml", "WelcomeTitle", true)]
    public void Top_level_pages_and_windows_declare_HeadingLevel_1(string relPath, string marker, bool requireLevel1)
    {
        var raw = ReadAppFile(relPath.Split('\\'));
        Assert.Contains(marker, raw, StringComparison.Ordinal);
        if (requireLevel1)
        {
            Assert.Contains("AutomationProperties.HeadingLevel=\"Level1\"", raw, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Directional_glyphs_mirror_when_rtl_and_checkmarks_never_mirror()
    {
        var xamlFiles = Directory.EnumerateFiles(AppDir(), "*.xaml", SearchOption.AllDirectories)
            .Where(p => !p.Contains("\\bin\\", StringComparison.OrdinalIgnoreCase)
                     && !p.Contains("\\obj\\", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.NotEmpty(xamlFiles);

        foreach (var path in xamlFiles)
        {
            var doc = XDocument.Load(path);
            foreach (var icon in doc.Descendants().Where(e => e.Name.LocalName == "FontIcon"))
            {
                var glyph = icon.Attribute("Glyph")?.Value ?? "";
                var mirrored = icon.Attribute("MirroredWhenRightToLeft")?.Value;

                if (glyph is "\uE72B" or "\uE76C" or "\uE8A7" or "\uE8DE" or "\uE7A7")
                {
                    Assert.True(
                        string.Equals(mirrored, "True", StringComparison.Ordinal),
                        $"Directional glyph 0x{(int)glyph[0]:X4} in {Path.GetFileName(path)} must set MirroredWhenRightToLeft=\"True\".");
                }

                if (glyph == "\uE73E")
                {
                    Assert.NotEqual("True", mirrored);
                }
            }
        }
    }

    [Fact]
    public void Decorative_move_arrows_and_app_logo_are_marked_AccessibilityView_Raw()
    {
        var main = ReadAppFile("MainWindow.xaml");
        Assert.Contains("Square44x44Logo.targetsize-24.png", main, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.AccessibilityView=\"Raw\"", main, StringComparison.Ordinal);

        var models = ReadAppFile("Pages", "ModelsPage.xaml");
        Assert.Contains("<TextBlock Text=\"▲\" FontSize=\"11\" AutomationProperties.AccessibilityView=\"Raw\" />", models, StringComparison.Ordinal);
        Assert.Contains("<TextBlock Text=\"▼\" FontSize=\"11\" AutomationProperties.AccessibilityView=\"Raw\" />", models, StringComparison.Ordinal);
    }

    [Fact]
    public void Technical_fields_stay_LeftToRight_for_rtl_clarity()
    {
        Assert.Contains("FlowDirection=\"LeftToRight\"", ReadAppFile("MainWindow.xaml"), StringComparison.Ordinal);
        Assert.Contains("FlowDirection=\"LeftToRight\"", ReadAppFile("TrayPopupWindow.xaml"), StringComparison.Ordinal);
        Assert.Contains("FlowDirection=\"LeftToRight\"", ReadAppFile("Pages", "HomePage.xaml"), StringComparison.Ordinal);
        Assert.Contains("FlowDirection=\"LeftToRight\"", ReadAppFile("Pages", "ModelsPage.xaml"), StringComparison.Ordinal);
        Assert.Contains("FlowDirection=\"LeftToRight\"", ReadAppFile("Pages", "Settings", "DevicesSettings.xaml"), StringComparison.Ordinal);
        Assert.Contains("FlowDirection=\"LeftToRight\"", ReadAppFile("Pages", "Settings", "ModelsSettings.xaml"), StringComparison.Ordinal);
        Assert.Contains("FlowDirection=\"LeftToRight\"", ReadAppFile("Pages", "Settings", "WorksWithSettings.xaml"), StringComparison.Ordinal);
        Assert.Contains("FlowDirection = FlowDirection.LeftToRight", ReadAppFile("Services", "WinUiDialogService.Client.cs"), StringComparison.Ordinal);
        Assert.Contains("FlowDirection = FlowDirection.LeftToRight", ReadAppFile("Services", "WinUiDialogService.Tools.cs"), StringComparison.Ordinal);
        Assert.Contains("FlowDirection = FlowDirection.LeftToRight", ReadAppFile("Services", "WinUiDialogService.WorksWith.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void Dialogs_and_windows_propagate_UiDirection()
    {
        Assert.Contains("UiDirection.Apply(this);", ReadAppFile("MainWindow.xaml.cs"), StringComparison.Ordinal);
        Assert.Contains("UiDirection.Apply(Root);", ReadAppFile("TrayPopupWindow.xaml.cs"), StringComparison.Ordinal);
        Assert.Contains("UiDirection.Apply(this);", ReadAppFile("WelcomeWindow.xaml.cs"), StringComparison.Ordinal);
        Assert.Contains("FlowDirection = UiDirection.Current", ReadAppFile("Services", "AppServices.cs"), StringComparison.Ordinal);
        Assert.Contains("FlowDirection = UiDirection.Current", ReadAppFile("Services", "WinUiDialogService.Client.cs"), StringComparison.Ordinal);
        Assert.Contains("FlowDirection = UiDirection.Current", ReadAppFile("Services", "WinUiDialogService.Tools.cs"), StringComparison.Ordinal);
        Assert.Contains("FlowDirection = UiDirection.Current", ReadAppFile("Services", "WinUiDialogService.WorksWith.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void HighContrast_resources_define_solid_focus_and_border_brushes()
    {
        var appXaml = ReadAppFile("App.xaml");
        Assert.Contains("x:Key=\"HighContrast\"", appXaml, StringComparison.Ordinal);
        Assert.Contains("x:Key=\"FocusVisualPrimaryBrush\"", appXaml, StringComparison.Ordinal);
        Assert.Contains("x:Key=\"FocusVisualSecondaryBrush\"", appXaml, StringComparison.Ordinal);
        Assert.Contains("SystemColorWindowTextColor", appXaml, StringComparison.Ordinal);
        Assert.Contains("SystemColorWindowColor", appXaml, StringComparison.Ordinal);

        var worksWith = ReadAppFile("Pages", "Settings", "WorksWithSettings.xaml");
        Assert.Contains("AutomationProperties.LabeledBy=\"{x:Bind ComfyTitleText}\"", worksWith, StringComparison.Ordinal);
        Assert.Contains("BorderBrush=\"{ThemeResource ControlStrokeColorDefaultBrush}\" BorderThickness=\"1\"", worksWith, StringComparison.Ordinal);
    }

    [Fact]
    public void Uia_item_records_format_readable_ToString_labels()
    {
        var paletteItem = new CommandPaletteItem("id", "Open Settings", "Pages", "\uE713", "Ctrl+,", "page", "settings", () => Task.CompletedTask);
        Assert.Equal("Open Settings", paletteItem.ToString());

        var langOption = LanguageCatalog.For("ar-SA");
        Assert.Contains("Arabic", langOption.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("LanguageOption {", langOption.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void InfoBars_never_use_non_selectable_Message_attribute_and_wrap_selectable_text()
    {
        var xamlFiles = Directory.EnumerateFiles(AppDir(), "*.xaml", SearchOption.AllDirectories)
            .Where(p => !p.Contains("\\bin\\", StringComparison.OrdinalIgnoreCase)
                     && !p.Contains("\\obj\\", StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (var path in xamlFiles)
        {
            var doc = XDocument.Load(path);
            foreach (var bar in doc.Descendants().Where(e => e.Name.LocalName == "InfoBar"))
            {
                Assert.Null(bar.Attribute("Message"));
                var uid = bar.Attributes().FirstOrDefault(a => a.Name.LocalName == "Uid")?.Value;
                if (uid == "UpdateBar") continue;

                var hasSelectableText = bar.Descendants()
                    .Any(e => e.Name.LocalName == "TextBlock"
                           && string.Equals(e.Attribute("IsTextSelectionEnabled")?.Value, "True", StringComparison.Ordinal));
                Assert.True(hasSelectableText, $"InfoBar in {Path.GetFileName(path)} must contain a selectable TextBlock.");
            }
        }
    }

    [Fact]
    public void Overlays_trap_Tab_and_restore_opener_focus()
    {
        var mainXaml = ReadAppFile("MainWindow.xaml");
        var doc = XDocument.Parse(mainXaml);
        foreach (var id in new[] { "SidePaneHost", "InfoFlyoutHost", "PaletteCard" })
        {
            var el = doc.Descendants().First(e => e.Attributes().Any(a => a.Name.LocalName == "Name" && a.Value == id));
            Assert.Equal("Cycle", el.Attribute("TabFocusNavigation")?.Value);
        }

        var nonModalCs = ReadAppFile("MainWindow.NonModal.cs");
        Assert.Contains("CaptureFocusOpener", nonModalCs, StringComparison.Ordinal);
        Assert.Contains("RestoreFocusOpener", nonModalCs, StringComparison.Ordinal);
        Assert.Contains("SetButtonA11y(", nonModalCs, StringComparison.Ordinal);

        var mainCs = ReadAppFile("MainWindow.xaml.cs");
        Assert.Contains("RestoreFocusOpener(ref _paletteOpener", mainCs, StringComparison.Ordinal);
    }

    [Fact]
    public void Landmark_controls_progress_indicators_and_lists_satisfy_uia_contracts()
    {
        var mainXaml = ReadAppFile("MainWindow.xaml");
        Assert.Contains("x:Uid=\"MainNav\"", mainXaml, StringComparison.Ordinal);

        var suggestionBar = ReadAppFile("Controls", "ContextualAppSuggestionBar.xaml");
        Assert.Contains("AutomationProperties.HelpText=\"{x:Bind DismissLabel}\"", suggestionBar, StringComparison.Ordinal);

        var appsXaml = ReadAppFile("Pages", "AppsPage.xaml");
        Assert.Contains("x:Uid=\"AppComputeTarget\"", appsXaml, StringComparison.Ordinal);
        Assert.DoesNotContain("AutomationProperties.Name=\"Compute target\"", appsXaml, StringComparison.Ordinal);

        var devicesXaml = ReadAppFile("Pages", "DevicesPage.xaml");
        Assert.Contains("x:Uid=\"DevicesLoadingRing\"", devicesXaml, StringComparison.Ordinal);
        Assert.Contains("x:Uid=\"DevicesAllowVoice\"", devicesXaml, StringComparison.Ordinal);
        Assert.Contains("x:Uid=\"DevicesAllowImages\"", devicesXaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Header=\"Allow speech", devicesXaml, StringComparison.Ordinal);
        Assert.DoesNotContain("Header=\"Allow image", devicesXaml, StringComparison.Ordinal);

        var modelsXaml = ReadAppFile("Pages", "ModelsPage.xaml");
        Assert.Contains("AutomationProperties.Name=\"{x:Bind ProgressText, Mode=OneWay}\"", modelsXaml, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.Name=\"{x:Bind CheckText, Mode=OneWay}\"", modelsXaml, StringComparison.Ordinal);

        var tryItXaml = ReadAppFile("Pages", "TryItPage.xaml");
        Assert.Contains("<ProgressRing IsActive=\"{x:Bind ViewModel.IsBusy, Mode=OneWay}\" Width=\"20\" Height=\"20\" AutomationProperties.AccessibilityView=\"Raw\"", tryItXaml, StringComparison.Ordinal);

        var toolsXaml = ReadAppFile("Pages", "Settings", "ToolsSettings.xaml");
        Assert.Contains("x:Name=\"TokenList\" ItemsSource=\"{x:Bind Tools.Tokens}\" IsTabStop=\"False\" ctl:ListWrapNavigation.IsEnabled=\"True\"", toolsXaml, StringComparison.Ordinal);

        var worksWithXaml = ReadAppFile("Pages", "Settings", "WorksWithSettings.xaml");
        Assert.Contains("x:Name=\"BackendList\" ItemsSource=\"{x:Bind WorksWith.Backends}\" IsTabStop=\"False\" ctl:ListWrapNavigation.IsEnabled=\"True\"", worksWithXaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"PeerHostList\" ItemsSource=\"{x:Bind WorksWith.PeerHosts}\" IsTabStop=\"False\" ctl:ListWrapNavigation.IsEnabled=\"True\"", worksWithXaml, StringComparison.Ordinal);

        var devicesSettingsXaml = ReadAppFile("Pages", "Settings", "DevicesSettings.xaml");
        Assert.DoesNotContain("TextFillColorTertiaryBrush", devicesSettingsXaml, StringComparison.Ordinal);

        var welcomeXaml = ReadAppFile("WelcomeWindow.xaml");
        Assert.DoesNotContain("Opacity=\"0.6\"", welcomeXaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"Dot0\" Width=\"8\" Height=\"8\" AutomationProperties.AccessibilityView=\"Raw\"", welcomeXaml, StringComparison.Ordinal);
        Assert.Contains("ProgressRing IsActive=\"{x:Bind ViewModel.Checking, Mode=OneWay}\" Width=\"20\" Height=\"20\" AutomationProperties.AccessibilityView=\"Raw\"", welcomeXaml, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, 0xF3, 0xF3, 0xF3)]
    [InlineData(true, 0x20, 0x20, 0x20)]
    public void Inactive_titlebar_caption_foreground_meets_aa_contrast(bool dark, byte bgR, byte bgG, byte bgB)
    {
        var (fgR, fgG, fgB) = AppearanceMath.InactiveCaptionForegroundRgb(dark);
        var ratio = ContrastRatio((fgR, fgG, fgB), (bgR, bgG, bgB));
        Assert.True(ratio >= 4.5, $"Expected >= 4.5:1 contrast in {(dark ? "Dark" : "Light")} theme, got {ratio:0.00}:1.");
    }

    private static double ContrastRatio((byte R, byte G, byte B) a, (byte R, byte G, byte B) b)
    {
        var l1 = RelativeLuminance(a);
        var l2 = RelativeLuminance(b);
        var hi = Math.Max(l1, l2);
        var lo = Math.Min(l1, l2);
        return (hi + 0.05) / (lo + 0.05);
    }

    private static double RelativeLuminance((byte R, byte G, byte B) c)
    {
        static double Channel(byte v)
        {
            var s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }
}
