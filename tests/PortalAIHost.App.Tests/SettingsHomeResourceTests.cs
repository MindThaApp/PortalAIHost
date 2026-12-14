using System.Text.RegularExpressions;
using System.Xml.Linq;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

/// <summary>Guards the texts of the live Settings home in all twenty languages, and that search works in each of them.</summary>
public class SettingsHomeResourceTests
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

    public static TheoryData<string> AllLanguages() => [.. Languages()];

    /// <summary>Reads texts the way the app does: "Uid/Header" is the resource "Uid.Header".</summary>
    private sealed class ResxStrings(Dictionary<string, string> texts) : IStrings
    {
        public string Get(string key) => texts.TryGetValue(key.Replace('/', '.'), out var v) && v.Length > 0 ? v : (texts.TryGetValue(key, out var w) && w.Length > 0 ? w : key);
        public string Format(string key, params object[] args) => string.Format(Get(key), args);
    }

    private const string Auto = "[using:Microsoft.UI.Xaml.Automation]AutomationProperties.";
    private const string Tool = "[using:Microsoft.UI.Xaml.Controls]ToolTipService.ToolTip";

    // Keys the home reads from code, found in the sources so a new one cannot be forgotten.
    private static IEnumerable<string> CodeKeys() =>
        new[] { "ViewModels/SettingsCardText.cs", "ViewModels/SettingsHomeViewModel.cs", "Services/SettingsSearchIndex.cs" }
            .SelectMany(f => Regex.Matches(File.ReadAllText(Path.Combine(AppDir, f)), "\"((?:Vm_Home_|Vm_Search_)[A-Za-z0-9]+)\"").Select(m => m.Groups[1].Value))
            .Concat(SettingsSections.Pages.Select(SettingsSearchIndex.SynonymKey))
            .Distinct();

    private static readonly string[] XamlKeys =
    [
        "SettingsSearchBox.PlaceholderText", "SettingsSearchBox." + Auto + "Name", "SettingsSearchBox." + Auto + "HelpText",
        "SettingsChipFasterText.Text", "SettingsChipFaster." + Auto + "HelpText", "SettingsChipFaster." + Tool,
        "SettingsChipPhoneText.Text", "SettingsChipPhone." + Auto + "HelpText", "SettingsChipPhone." + Tool,
        "SettingsChipAppsText.Text", "SettingsChipApps." + Auto + "HelpText", "SettingsChipApps." + Tool,
        "SettingsChipSpaceText.Text", "SettingsChipSpace." + Auto + "HelpText", "SettingsChipSpace." + Tool,
        "SettingsHomeRetryText.Text", "SettingsHomeRetry." + Auto + "HelpText", "SettingsHomeRetry." + Tool,
        "SettingsHomeAbout.Content",
    ];

    private static IEnumerable<string> AllKeys() => CodeKeys().Concat(XamlKeys);

    [Fact]
    public void The_code_reads_a_known_set_of_home_texts()
    {
        var keys = CodeKeys().ToList();
        Assert.True(keys.Count >= 45, "found only " + keys.Count);
        Assert.Contains("Vm_Home_AiRunning", keys);
        Assert.Contains("Vm_Search_NoMatch", keys);
        Assert.Contains("Vm_Syn_works_with", keys);
    }

    [Theory]
    [MemberData(nameof(AllLanguages))]
    public void Every_home_text_exists_and_is_not_empty(string lang)
    {
        var strings = Load(lang);
        var missing = AllKeys().Where(k => !strings.TryGetValue(k, out var v) || string.IsNullOrWhiteSpace(v)).ToList();
        Assert.Empty(missing);
    }

    [Fact]
    public void The_home_texts_are_translated_not_copied_from_English()
    {
        var en = Load("en-US");
        // Proper names and one-word technical terms may stay the same in a language that uses them as they are.
        var allowed = new HashSet<string> { "Vm_Home_MaterialMica", "Vm_Home_ThemeSystem", "Vm_Home_Look", "Vm_Search_ResultName" };
        // Dutch writes "1 model, {0} in {1}." exactly as English does.
        var same = new HashSet<string> { "nl-NL: Vm_Home_Models1" };
        var copied = new List<string>();
        foreach (var lang in Languages().Where(l => l != "en-US"))
        {
            var strings = Load(lang);
            foreach (var key in AllKeys().Where(k => !allowed.Contains(k)))
                if (strings[key] == en[key] && !same.Contains(lang + ": " + key)) copied.Add(lang + ": " + key);
        }

        Assert.Empty(copied);
    }

    [Fact]
    public void The_placeholders_survive_translation_with_the_same_numbers()
    {
        var en = Load("en-US");
        var bad = new List<string>();
        foreach (var lang in Languages())
        {
            var strings = Load(lang);
            foreach (var key in AllKeys())
            {
                var want = Regex.Matches(en[key], @"\{\d+\}").Select(m => m.Value).Order().ToList();
                var got = Regex.Matches(strings[key], @"\{\d+\}").Select(m => m.Value).Order().ToList();
                if (!want.SequenceEqual(got)) bad.Add(lang + ": " + key);
            }
        }

        Assert.Empty(bad);
    }

    [Fact]
    public void Every_sentence_formats_with_the_arguments_the_code_passes()
    {
        // One text per state, formatted with the real argument count, so a stray brace in a translation fails here.
        var args = new Dictionary<string, object[]>
        {
            ["Vm_Home_AiRunning"] = ["M"], ["Vm_Home_AiClient"] = ["PC"], ["Vm_Home_Speed"] = ["B", "12 GB"], ["Vm_Home_SpeedEase"] = ["B", "12 GB"],
            ["Vm_Home_SpeedAuto"] = ["B"], ["Vm_Home_SpeedAutoEase"] = ["B"], ["Vm_Home_Models1"] = ["5 GB", "D:\\M"], ["Vm_Home_ModelsN"] = [3, "5 GB", "D:\\M"],
            ["Vm_Home_ModelsNone"] = ["D:\\M"], ["Vm_Home_DevicesOnN"] = [2], ["Vm_Home_Look"] = ["T", "M"], ["Vm_Home_ToolsOnN"] = [2], ["Vm_Home_Ww1"] = ["A"],
            ["Vm_Home_Ww2"] = ["A", "B"], ["Vm_Home_WwMany"] = ["A", "B", 2], ["Vm_Search_NoMatch"] = ["x"], ["Vm_Search_CountN"] = [4], ["Vm_Search_ResultName"] = ["S", "P"],
        };
        foreach (var lang in Languages())
        {
            var strings = Load(lang);
            foreach (var (key, a) in args)
                Assert.Contains(a[0].ToString()!, string.Format(strings[key], a));
        }
    }

    [Fact]
    public void The_shortcut_sheet_lists_the_search_shortcut_in_every_language()
    {
        foreach (var lang in Languages())
            // French puts a space before the colon ("Ctrl+F : ").
            Assert.Matches(System.Text.RegularExpressions.Regex.Escape(ShellShortcuts.SettingsSearchKeyLabel) + " ?: ", Load(lang)["Vm_ShortcutsBody"]);
    }

    // ---- search over the real texts of every language

    [Theory]
    [MemberData(nameof(AllLanguages))]
    public void Every_index_entry_has_a_title_in_every_language(string lang)
    {
        var strings = new ResxStrings(Load(lang));
        var search = new SettingsSearch(strings);
        var all = search.All;
        Assert.Equal(SettingsSearchIndex.Entries.Count, all.Count);
        for (var i = 0; i < all.Count; i++)
        {
            Assert.NotEqual(SettingsSearchIndex.Entries[i].TitleUid, all[i].Title);
            Assert.NotEqual(SettingsSearchIndex.PageTitleUid(all[i].Page), all[i].PageTitle);
        }
    }

    [Theory]
    [MemberData(nameof(AllLanguages))]
    public void Searching_a_settings_own_name_finds_it_in_every_language(string lang)
    {
        var search = new SettingsSearch(new ResxStrings(Load(lang)));
        foreach (var hit in search.All)
            Assert.Contains(search.Find(hit.Title, max: 200), h => h.Link == hit.Link);
    }

    [Theory]
    [MemberData(nameof(AllLanguages))]
    public void Every_page_has_everyday_words_that_find_it(string lang)
    {
        var strings = new ResxStrings(Load(lang));
        var search = new SettingsSearch(strings);
        foreach (var page in SettingsSections.Pages)
        {
            var words = strings.Get(SettingsSearchIndex.SynonymKey(page));
            Assert.NotEqual(SettingsSearchIndex.SynonymKey(page), words);
            var first = words.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
            Assert.Contains(search.Find(first, max: 200), h => h.Page == page && h.Anchor is null);
        }
    }

    [Fact]
    public void English_everyday_words_open_the_page_the_chips_and_the_design_name()
    {
        var search = new SettingsSearch(new ResxStrings(Load("en-US")));
        Assert.Contains(search.Find("faster"), h => h.Page == "speed" && h.Anchor is null);
        Assert.Contains(search.Find("phone"), h => h.Page == "devices" && h.Anchor is null);
        Assert.Contains(search.Find("space"), h => h.Page == "models" && h.Anchor is null);
        Assert.Contains(search.Find("RELAY"), h => h.Link == "devices/relay");
        Assert.Contains(search.Find("relay key"), h => h.Link == "devices/relaykey");
        Assert.Equal("devices/relaykey", search.Find("relay key")[0].Link);
    }

    [Fact]
    public void Accented_queries_find_accent_free_names_and_the_other_way_round()
    {
        var fr = new SettingsSearch(new ResxStrings(Load("fr-FR")));
        Assert.Contains(fr.Find("memoire"), h => h.Page == "speed");
        Assert.Contains(fr.Find("MÉMOIRE"), h => h.Page == "speed");
        var de = new SettingsSearch(new ResxStrings(Load("de-DE")));
        Assert.Contains(de.Find("geraete".Replace("ae", "a")), h => h.Page == "devices");
    }

    [Fact]
    public void The_chips_open_pages_and_settings_that_exist()
    {
        foreach (var link in new[] { "speed/preset", "devices/pair", "works-with/enable", "models/folder" })
        {
            var (page, anchor) = SettingsSections.Parse(link);
            Assert.NotNull(page);
            Assert.Contains(SettingsSearchIndex.Entries, e => e.Page == page && e.Anchor == anchor);
        }

        var xaml = File.ReadAllText(Path.Combine(AppDir, "Pages", "Settings", "SettingsHome.xaml"));
        foreach (Match m in Regex.Matches(xaml, "x:Uid=\"SettingsChip[A-Za-z]+\" Tag=\"([^\"]+)\""))
        {
            var (page, anchor) = SettingsSections.Parse(m.Groups[1].Value);
            Assert.Contains(SettingsSearchIndex.Entries, e => e.Page == page && e.Anchor == anchor);
        }
    }

    [Fact]
    public void The_home_page_follows_the_card_rules()
    {
        var files = new[] { "Pages/Settings/SettingsHome.xaml", "Controls/SettingsStatusCard.xaml", "Pages/SettingsPage.xaml" };
        foreach (var f in files)
        {
            var xaml = File.ReadAllText(Path.Combine(AppDir, f));
            Assert.DoesNotMatch("(Background|Foreground|BorderBrush|Fill|Stroke)=\"#", xaml);
            Assert.DoesNotMatch("Color=\"#", xaml);
            // No fixed widths for text, so large text and narrow windows reflow instead of clipping.
            Assert.DoesNotMatch("TextBlock[^>]*\\bWidth=\"", xaml);
        }

        var card = File.ReadAllText(Path.Combine(AppDir, "Controls/SettingsStatusCard.xaml"));
        Assert.Contains("AutomationProperties.Name=\"{x:Bind Card.AutomationName", card);
        Assert.Contains("AutomationProperties.HelpText=\"{x:Bind Card.AutomationHelp", card);
        var page = File.ReadAllText(Path.Combine(AppDir, "Pages/SettingsPage.xaml"));
        Assert.Contains("AutomationProperties.LiveSetting=\"Polite\"", page);
        Assert.Contains("Key=\"F\" Modifiers=\"Control\"", page);
    }

    [Fact]
    public void The_home_never_polls_with_a_timer()
    {
        foreach (var f in new[] { "ViewModels/SettingsHomeViewModel.cs", "Pages/Settings/SettingsHome.xaml.cs", "Controls/SettingsStatusCard.xaml.cs" })
        {
            var code = File.ReadAllText(Path.Combine(AppDir, f));
            Assert.DoesNotContain("Timer", code);
            Assert.DoesNotContain("Task.Delay", code);
        }
    }
}
