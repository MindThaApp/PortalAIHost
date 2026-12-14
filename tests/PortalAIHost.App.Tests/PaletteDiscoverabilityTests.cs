using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

/// <summary>The command palette reaches every Settings topic and the main actions through the Settings deep links.</summary>
public class PaletteDiscoverabilityTests
{
    private static IReadOnlyList<CommandPaletteItem> Build(Rig rig, List<string> navigated, bool mcp) =>
        CommandPaletteViewModel.BuildDefaultItems(rig.Strings, rig.State, rig.Host, navigated.Add, () => Task.CompletedTask, mcp);

    [Fact]
    public async Task Every_settings_topic_has_a_palette_row_that_opens_it()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var navigated = new List<string>();
        var items = Build(rig, navigated, mcp: true);
        foreach (var page in SettingsSections.Pages)
        {
            var item = Assert.Single(items, i => i.Id == "settings." + page);
            Assert.Equal("setting", item.Kind);
            await item.Execute();
        }

        Assert.Equal(SettingsSections.Pages.Select(p => "settings/" + p), navigated);
        // Each link is one the Settings page understands.
        foreach (var link in navigated) Assert.NotNull(SettingsSections.Parse(link["settings/".Length..]).Page);
    }

    [Theory]
    [InlineData("cmd.pair", "settings/devices/pair")]
    [InlineData("cmd.token", "settings/tools/create")]
    [InlineData("cmd.workswith", "settings/works-with/detected")]
    [InlineData("cmd.mcp", "settings/tools/mcp")]
    public async Task Action_rows_open_the_right_settings_anchor(string id, string expected)
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var navigated = new List<string>();
        var item = Assert.Single(Build(rig, navigated, mcp: true), i => i.Id == id);
        Assert.Equal("command", item.Kind);
        await item.Execute();
        Assert.Equal([expected], navigated);
        var (page, anchor) = SettingsSections.Parse(expected["settings/".Length..]);
        Assert.NotNull(page);
        Assert.NotNull(anchor);
    }

    [Fact]
    public void The_mcp_row_is_left_out_when_the_build_has_no_mcp()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var items = Build(rig, [], mcp: false);
        Assert.DoesNotContain(items, i => i.Id == "cmd.mcp");
        Assert.Contains(items, i => i.Id == "cmd.pair");
    }

    [Fact]
    public void Settings_rows_are_found_by_plain_search_but_not_by_the_pages_prefix()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var items = Build(rig, [], mcp: true);
        var palette = new CommandPaletteViewModel(rig.Strings, () => items);
        palette.Open();
        palette.Query = "SettingsPageSpeedTitle/Text";
        Assert.Contains(palette.FilteredItems, i => i.Id == "settings.speed");
        palette.Query = "@SettingsPageSpeedTitle";
        Assert.Empty(palette.FilteredItems);
    }

    [Fact]
    public void The_palette_button_tooltip_names_the_shortcut()
    {
        var resw = File.ReadAllText(Path.Combine(AppDir(), "Strings", "en-US", "Resources.resw"));
        Assert.Matches(@"PaletteTriggerButton\.\[using:Microsoft\.UI\.Xaml\.Controls\]ToolTipService\.ToolTip"" xml:space=""preserve""><value>[^<]*Ctrl\+K", resw);
    }

    // ---- empty states with a call to action

    [Theory]
    [InlineData("Pages/DevicesPage.xaml", "DevicesPair")]
    [InlineData("Pages/AppsPage.xaml", "AppsCreateToken")]
    [InlineData("Pages/AppsPage.xaml", "AppsGuide")]
    public void Empty_state_buttons_have_a_tooltip_and_help_text(string page, string uid)
    {
        Assert.Contains($"x:Uid=\"{uid}\"", File.ReadAllText(Path.Combine(AppDir(), page)));
        var resw = File.ReadAllText(Path.Combine(AppDir(), "Strings", "en-US", "Resources.resw"));
        Assert.Contains($"name=\"{uid}.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip\"", resw);
        Assert.Contains($"name=\"{uid}.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText\"", resw);
    }

    [Theory]
    [InlineData("settings/devices/pair")]
    [InlineData("settings/tools/create")]
    public void Empty_state_buttons_open_a_settings_anchor_that_exists(string link)
    {
        var (page, anchor) = SettingsSections.Parse(link["settings/".Length..]);
        Assert.NotNull(page);
        var file = page == SettingsSections.Devices ? "DevicesSettings.xaml" : "ToolsSettings.xaml";
        Assert.Contains($"x:Name=\"Anchor_{anchor}\"", File.ReadAllText(Path.Combine(AppDir(), "Pages", "Settings", file)));
    }

    [Fact]
    public void The_user_guide_link_is_a_secure_address()
    {
        Assert.StartsWith("https://", Links.UserGuideUrl, StringComparison.Ordinal);
    }

    // ---- every page is one click from the menu and one search from the palette

    [Fact]
    public async Task Every_navigation_page_has_a_palette_row_and_a_page_that_opens()
    {
        var xaml = File.ReadAllText(Path.Combine(AppDir(), "MainWindow.xaml"));
        var code = File.ReadAllText(Path.Combine(AppDir(), "MainWindow.xaml.cs"));
        var tags = System.Text.RegularExpressions.Regex.Matches(xaml, "<NavigationViewItem [^>]*Tag=\"([a-z]+)\"")
            .Select(m => m.Groups[1].Value).ToList();
        Assert.NotEmpty(tags);
        // What's new is outside the side menu; the app menu reaches it.
        tags.Add("whatsnew");
        Assert.Contains("Tag=\"whatsnew\"", xaml);

        using var rig = new Rig(FakeScenario.Loaded);
        var navigated = new List<string>();
        var items = Build(rig, navigated, mcp: true);
        foreach (var tag in tags)
        {
            if (tag != "home") Assert.Contains($"\"{tag}\" => typeof(", code);
            var item = Assert.Single(items, i => i.Id == "page." + tag);
            await item.Execute();
        }

        Assert.Equal(tags, navigated);
    }

    private static string AppDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "PortalAIHost.App");
            if (Directory.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("App folder not found above the test output.");
    }
}
