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
    [InlineData("Pages", "AppsPage.xaml", false)]
    [InlineData("Pages", "HomePage.xaml", false)]
    [InlineData("TrayPopupWindow.xaml", "", false)]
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
}
