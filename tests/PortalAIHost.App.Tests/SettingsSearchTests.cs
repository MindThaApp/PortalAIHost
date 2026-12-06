using System.Text.RegularExpressions;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.Tests;

/// <summary>The Settings search: the index covers every setting header, and matching ignores case, accents and word order.</summary>
public class SettingsSearchTests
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

    private sealed class DictStrings(Dictionary<string, string> texts) : IStrings
    {
        public string Get(string key) => texts.TryGetValue(key, out var v) ? v : key;
        public string Format(string key, params object[] args) => string.Format(Get(key), args);
    }

    private static SettingsSearch Build(Dictionary<string, string> texts) => new(new DictStrings(texts));

    private static Dictionary<string, string> Texts() => new()
    {
        ["SettingsPageSpeedTitle/Text"] = "Speed and memory",
        ["SettingsPageDevicesTitle/Text"] = "Other devices",
        ["SettingsPageLookTitle/Text"] = "Look and feel",
        ["SettingsPageAiTitle/Text"] = "This PC's AI",
        ["Vm_Syn_speed"] = "faster quicker slow lag games",
        ["Vm_Syn_devices"] = "phone tablet pair away relay",
        ["SettingsStartWithWindows/Header"] = "Start with Windows",
        ["SettingsMemory/Header"] = "Memory for the AI",
        ["SettingsRemoteRelay/Header"] = "Reach this PC away from home",
        ["SettingsRelayAdmission/Header"] = "Relay access key",
        ["SettingsRemoteRelayHelp/Text"] = "Lets a paired device reach this PC through the Portal relay.",
        ["SettingsCores/Header"] = "Processor cores",
        ["SettingsGpuMemory/Header"] = "Mémoire graphique",
        ["SettingsTheme/Header"] = "Größe und Übersicht",
    };

    // ---- the index guards against drift

    [Fact]
    public void Every_setting_header_on_the_settings_pages_is_in_the_index()
    {
        var indexed = SettingsSearchIndex.Entries.Select(e => e.TitleUid).ToHashSet();
        var missing = new List<string>();
        foreach (var file in Directory.GetFiles(Path.Combine(AppDir, "Pages", "Settings"), "*.xaml"))
            foreach (Match m in Regex.Matches(File.ReadAllText(file), "x:Uid=\"([A-Za-z0-9]*Header)\""))
                if (!indexed.Contains(m.Groups[1].Value)) missing.Add(Path.GetFileName(file) + ": " + m.Groups[1].Value);
        Assert.Empty(missing);
    }

    [Fact]
    public void Every_entry_points_at_a_real_page_and_nothing_is_listed_twice()
    {
        foreach (var e in SettingsSearchIndex.Entries) Assert.Contains(e.Page, SettingsSections.Pages);
        Assert.Equal(SettingsSearchIndex.Entries.Count, SettingsSearchIndex.Entries.Select(e => (e.Page, e.Anchor ?? "")).Distinct().Count());
        // Every topic page is itself an entry, so its everyday words find it.
        foreach (var page in SettingsSections.Pages)
            Assert.Contains(SettingsSearchIndex.Entries, e => e.Page == page && e.Anchor is null);
    }

    [Fact]
    public void Every_entry_title_names_a_control_that_exists_on_its_page()
    {
        foreach (var e in SettingsSearchIndex.Entries.Where(e => e.TitleUid.StartsWith("SettingsPage", StringComparison.Ordinal) == false))
        {
            var xaml = File.ReadAllText(Path.Combine(AppDir, "Pages", "Settings", PageFile(e.Page)));
            Assert.True(xaml.Contains($"x:Uid=\"{e.TitleUid}\"", StringComparison.Ordinal) || xaml.Contains($"x:Uid=\"{e.TitleUid[..^4]}\"", StringComparison.Ordinal),
                e.Page + ": " + e.TitleUid);
        }
    }

    [Fact]
    public void Every_anchor_names_an_element_on_its_page()
    {
        var missing = new List<string>();
        foreach (var e in SettingsSearchIndex.Entries.Where(e => e.Anchor is not null))
        {
            var xaml = File.ReadAllText(Path.Combine(AppDir, "Pages", "Settings", PageFile(e.Page)));
            if (!xaml.Contains($"x:Name=\"Anchor_{e.Anchor}\"", StringComparison.Ordinal)) missing.Add(e.Page + "/" + e.Anchor);
        }

        Assert.Empty(missing);
    }

    private static string PageFile(string page) => page switch
    {
        SettingsSections.Ai => "AiSettings.xaml",
        SettingsSections.Speed => "SpeedSettings.xaml",
        SettingsSections.Models => "ModelsSettings.xaml",
        SettingsSections.Devices => "DevicesSettings.xaml",
        SettingsSections.Look => "LookSettings.xaml",
        SettingsSections.Tools => "ToolsSettings.xaml",
        SettingsSections.WorksWith => "WorksWithSettings.xaml",
        _ => "PrivacySettings.xaml",
    };

    // ---- matching

    [Fact]
    public void A_search_ignores_case()
    {
        var hits = Build(Texts()).Find("START WITH windows");
        Assert.Equal("Start with Windows", Assert.Single(hits).Title);
    }

    [Fact]
    public void A_search_ignores_accents_in_the_setting_and_in_the_query()
    {
        var search = Build(Texts());
        Assert.Contains(search.Find("memoire graphique"), h => h.Title == "Mémoire graphique");
        Assert.Contains(search.Find("mémoire"), h => h.Title == "Mémoire graphique");
        Assert.Contains(search.Find("grosse uebersicht".Replace("ue", "u")), h => h.Title == "Größe und Übersicht");
    }

    [Fact]
    public void Several_words_must_all_match_in_any_order()
    {
        var search = Build(Texts());
        Assert.Contains(search.Find("windows start"), h => h.Title == "Start with Windows");
        Assert.Empty(search.Find("windows banana"));
    }

    [Fact]
    public void Everyday_words_find_the_page_and_help_text_words_find_the_setting()
    {
        var search = Build(Texts());
        var phone = Assert.Single(search.Find("phone"));
        Assert.Equal(("devices", null), (phone.Page, phone.Anchor));
        Assert.Equal("speed", Assert.Single(search.Find("faster")).Page);

        var relay = search.Find("relay");
        Assert.Contains(relay, h => h.Link == "devices/relay");
        Assert.Contains(relay, h => h.Link == "devices/relaykey");
        Assert.Contains(relay, h => h.Link == "devices");
    }

    [Fact]
    public void A_name_that_starts_with_the_word_comes_before_one_that_only_contains_it()
    {
        var hits = Build(Texts()).Find("memory");
        Assert.Equal("Memory for the AI", hits[0].Title);
    }

    [Fact]
    public void Nothing_typed_or_nothing_found_gives_an_empty_list_and_results_are_capped()
    {
        var search = Build(Texts());
        Assert.Empty(search.Find(""));
        Assert.Empty(search.Find("   "));
        Assert.Empty(search.Find(null));
        Assert.Empty(search.Find("zzzzqq"));
        var many = new SettingsSearch(new DictStrings(SettingsSearchIndex.Entries.ToDictionary(e => e.TitleUid + "/Header", _ => "Same word")));
        Assert.Equal(8, many.Find("same").Count);
        Assert.Equal(3, many.Find("same", max: 3).Count);
    }

    [Fact]
    public void Chinese_and_other_scripts_without_spaces_match_inside_a_name()
    {
        var search = Build(new Dictionary<string, string> { ["SettingsMemory/Header"] = "AI \u4f7f\u7528\u7684\u5185\u5b58", ["SettingsPageSpeedTitle/Text"] = "\u901f\u5ea6\u548c\u5185\u5b58" });
        Assert.Contains(search.Find("\u5185\u5b58"), h => h.Link == "speed/memory");
    }

    [Theory]
    [InlineData("Größe", "grosse")]
    [InlineData("Čeština", "cestina")]
    [InlineData("İSTANBUL", "istanbul")]
    [InlineData("Łódź", "lodz")]
    [InlineData("Ｆａｓｔ", "fast")]
    [InlineData("", "")]
    public void Normalize_removes_accents_case_and_width_variants(string input, string expected) =>
        Assert.Equal(expected, SettingsSearchIndex.Normalize(input));

    // ---- deep links

    [Fact]
    public void Every_hit_link_is_read_back_to_its_page_and_anchor()
    {
        foreach (var hit in new SettingsSearch(new DictStrings([])).All)
        {
            var (page, anchor) = SettingsSections.Parse(hit.Link);
            Assert.Equal(hit.Page, page);
            Assert.Equal(hit.Anchor, anchor);
        }
    }
}
