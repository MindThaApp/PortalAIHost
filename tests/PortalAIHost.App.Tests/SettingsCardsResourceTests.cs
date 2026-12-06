using System.Text.RegularExpressions;
using System.Xml.Linq;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.Tests;

/// <summary>Guards the card language of the Settings pages: tips, Fine-tune, Restore defaults and the texts behind them.</summary>
public class SettingsCardsResourceTests
{
    private static readonly string AppDir = FindAppDir();

    private static string FindAppDir()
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

    private static Dictionary<string, string> Load(string lang) =>
        XDocument.Load(Path.Combine(AppDir, "Strings", lang, "Resources.resw")).Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("value") ?? "");

    private static IEnumerable<string> Languages() =>
        Directory.GetDirectories(Path.Combine(AppDir, "Strings")).Select(d => Path.GetFileName(d)!)
            .Where(l => !l.StartsWith("qps", StringComparison.OrdinalIgnoreCase));

    private static string Page(string name) => File.ReadAllText(Path.Combine(AppDir, "Pages", "Settings", name + "Settings.xaml"));

    private static readonly string[] TextKeys =
    [
        "SettingsFineTuneText.Text",
        "SettingsFineTune.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name",
        "SettingsFineTune.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText",
        "SettingsRestoreDefaultsText.Text",
        "SettingsRestoreDefaults.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.Name",
        "SettingsRestoreDefaults.[using:Microsoft.UI.Xaml.Automation]AutomationProperties.HelpText",
        "SettingsRestoreDefaults.[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip",
        "SettingsInfoTipName.Text",
        "Vm_RestoreTitle",
        "Vm_RestoreBody",
        "Vm_RestoreConfirm",
        "Vm_RestoreNothing",
        "Vm_RestoreDone",
        "SettingsPairDeviceText.Text",
        "SettingsPairingCancelText.Text",
        "SettingsRemoveDeviceText.Text",
        "SettingsMoveButtonText.Text",
        "SettingsMoveCancelText.Text",
        "SettingsNvidiaNotNowText.Text",
    ];

    [Fact]
    public void The_new_texts_exist_in_all_twenty_languages()
    {
        var langs = Languages().ToList();
        Assert.Equal(20, langs.Count);
        var missing = new List<string>();
        foreach (var lang in langs)
        {
            var strings = Load(lang);
            foreach (var key in TextKeys)
                if (!strings.TryGetValue(key, out var v) || string.IsNullOrWhiteSpace(v)) missing.Add(lang + ": " + key);
        }

        Assert.Empty(missing);
    }

    [Fact]
    public void The_new_texts_are_translated_not_copied_from_English()
    {
        var en = Load("en-US");
        var copied = new List<string>();
        // These can legitimately match English in a language that borrows the word; the longer sentences never should.
        var sentences = TextKeys.Where(k => k is not ("SettingsFineTuneText.Text" or "SettingsRestoreDefaultsText.Text")
            && !k.Contains("AutomationProperties.Name") && !k.EndsWith("Text.Text", StringComparison.Ordinal)).ToList();
        foreach (var lang in Languages().Where(l => l != "en-US"))
        {
            var strings = Load(lang);
            foreach (var key in sentences)
                if (strings[key] == en[key]) copied.Add(lang + ": " + key);
        }

        Assert.Empty(copied);
    }

    [Fact]
    public void The_placeholders_survive_translation()
    {
        foreach (var lang in Languages())
        {
            var strings = Load(lang);
            Assert.Contains("{0}", strings["SettingsInfoTipName.Text"]);
            Assert.Contains("{0}", strings["Vm_RestoreBody"]);
        }
    }

    [Fact]
    public void The_old_reset_links_are_gone_from_the_pages_and_the_texts()
    {
        foreach (var name in new[] { "Ai", "Speed", "Models", "Devices", "Look", "Privacy" })
            Assert.DoesNotContain("SettingsReset", Page(name));
        foreach (var lang in Languages())
            Assert.DoesNotContain(Load(lang).Keys, k => k.StartsWith("SettingsReset", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Ai", "ai")]
    [InlineData("Speed", "speed")]
    [InlineData("Models", "models")]
    [InlineData("Devices", "devices")]
    [InlineData("Look", "look")]
    [InlineData("Privacy", "privacy")]
    public void Each_page_that_holds_settings_ends_with_one_restore_button_for_itself(string name, string page)
    {
        var xaml = Page(name);
        Assert.Single(Regex.Matches(xaml, "x:Uid=\"SettingsRestoreDefaults\""));
        Assert.Contains($"CommandParameter=\"{page}\"", xaml);
        Assert.Contains("ViewModel.RestorePageCommand", xaml);
    }

    [Fact]
    public void The_grant_pages_keep_their_own_switches_and_have_no_restore_button()
    {
        Assert.DoesNotContain("SettingsRestoreDefaults", Page("Tools"));
        Assert.DoesNotContain("SettingsRestoreDefaults", Page("WorksWith"));
    }

    [Theory]
    [InlineData("Speed")]
    [InlineData("Models")]
    [InlineData("Devices")]
    public void Fine_tune_is_a_collapsed_expander_with_a_name_for_screen_readers(string name)
    {
        var xaml = Page(name);
        Assert.Contains("<Expander", xaml);
        Assert.DoesNotContain("IsExpanded=\"True\"", xaml);
        Assert.Contains("x:Uid=\"SettingsFineTune\"", xaml);
        Assert.Contains("Style=\"{StaticResource FineTuneExpander}\"", xaml);
    }

    [Fact]
    public void The_fine_tune_style_starts_collapsed()
    {
        var app = File.ReadAllText(Path.Combine(AppDir, "App.xaml"));
        var style = Regex.Match(app, "<Style x:Key=\"FineTuneExpander\".*?</Style>", RegexOptions.Singleline).Value;
        Assert.Contains("Property=\"IsExpanded\" Value=\"False\"", style);
    }

    [Fact]
    public void Every_tip_points_at_texts_that_exist_in_every_language()
    {
        var files = Directory.GetFiles(Path.Combine(AppDir, "Pages", "Settings"), "*.xaml");
        var tips = files.SelectMany(f => Regex.Matches(File.ReadAllText(f), "HelpKey=\"([^\"]+)\"(?:\\s+SubjectKey=\"([^\"]+)\")?"))
            .Select(m => (Help: m.Groups[1].Value, Subject: m.Groups[2].Value)).ToList();
        Assert.True(tips.Count >= 20, "expected the long help texts to sit behind (i) tips");
        foreach (var lang in Languages())
        {
            var strings = Load(lang);
            foreach (var (help, subject) in tips)
            {
                Assert.True(strings.TryGetValue(help + ".Text", out var text) && text.Length > 0, lang + ": " + help);
                Assert.True(subject.Length > 0 && new[] { ".Header", ".Content", ".Text" }.Any(s => strings.TryGetValue(subject + s, out var v) && v.Length > 0), lang + ": " + subject);
            }
        }
    }

    [Fact]
    public void Help_paragraphs_no_longer_sit_under_the_controls()
    {
        // The long help texts live behind the (i) tips; only short, dynamic lines stay as card descriptions.
        var moved = new[] { "SettingsMemoryHelp", "SettingsKeepFreeHelp", "SettingsCoresHelp", "SettingsCeilingHelp", "SettingsEaseOffHelp", "SettingsBatchHelp",
            "SettingsRemoteHelp", "SettingsRemoteRelayHelp", "SettingsRelayAdmissionHelp", "SettingsAllowReplaceHelp", "SettingsIdleHelp", "SettingsNotificationsHelp" };
        foreach (var file in Directory.GetFiles(Path.Combine(AppDir, "Pages", "Settings"), "*.xaml"))
        {
            var xaml = File.ReadAllText(file);
            foreach (var key in moved) Assert.DoesNotContain($"<TextBlock x:Uid=\"{key}\"", xaml);
        }
    }

    [Fact]
    public void The_cards_use_theme_resources_and_no_fixed_colours()
    {
        var files = Directory.GetFiles(Path.Combine(AppDir, "Pages", "Settings"), "*.xaml").Append(Path.Combine(AppDir, "App.xaml"));
        foreach (var file in files)
        {
            var xaml = File.ReadAllText(file);
            Assert.DoesNotMatch("(Background|Foreground|BorderBrush|Fill|Stroke)=\"#", xaml);
            Assert.DoesNotMatch("Color=\"#", xaml);
        }
    }
}
