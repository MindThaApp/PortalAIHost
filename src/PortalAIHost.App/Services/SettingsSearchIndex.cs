using System.Globalization;
using System.Text;

namespace PortalAIHost.App.Services;

/// <summary>
/// One searchable thing on the Settings pages: the resource that names it, the page it lives on and the anchor of the
/// control on that page. An anchor is the name of an element, written <c>Anchor_&lt;anchor&gt;</c> in the page's XAML.
/// </summary>
/// <param name="TitleUid">Resource name of the text that names the setting (its Header, Content or Text).</param>
/// <param name="Page">One of <see cref="SettingsSections.Pages"/>.</param>
/// <param name="Anchor">The part of the page to open, or null for the page itself.</param>
/// <param name="HelpKey">Resource name of the longer help text, also searched, or null.</param>
/// <param name="PersonalOnly">True for a setting the Store build does not have; search leaves it out there.</param>
public sealed record SettingsSearchEntry(string TitleUid, string Page, string? Anchor, string? HelpKey = null, bool PersonalOnly = false);

/// <summary>A setting that matched a search, with the words to show for it.</summary>
public sealed record SettingsSearchHit(string Title, string PageTitle, string Page, string? Anchor)
{
    /// <summary>The page link that opens it: "speed/memory", or just "speed" for a page.</summary>
    public string Link => Anchor is null ? Page : Page + "/" + Anchor;
}

/// <summary>
/// Every setting on the Settings pages with its page and anchor. A test reads the page files and fails when a setting
/// header is missing here, so a new setting cannot be forgotten. The words people search for come from the resources of
/// the current language, so search works in every language.
/// </summary>
public static class SettingsSearchIndex
{
    /// <summary>Every header and main setting. Page entries come first (their title also matches the page's own words).</summary>
    public static readonly IReadOnlyList<SettingsSearchEntry> Entries =
    [
        new("SettingsPageAiTitle", SettingsSections.Ai, null),
        new("SettingsPageSpeedTitle", SettingsSections.Speed, null),
        new("SettingsPageModelsTitle", SettingsSections.Models, null),
        new("SettingsPageWorksWithTitle", SettingsSections.WorksWith, null),
        new("SettingsPageDevicesTitle", SettingsSections.Devices, null),
        new("SettingsPageLookTitle", SettingsSections.Look, null),
        new("SettingsPagePrivacyTitle", SettingsSections.Privacy, null),
        new("SettingsPageToolsTitle", SettingsSections.Tools, null),

        // This PC's AI
        new("SettingsGeneralHeader", SettingsSections.Ai, "general"),
        new("SettingsStartWithWindows", SettingsSections.Ai, "startup"),
        new("SettingsIdle", SettingsSections.Ai, "idle", "SettingsIdleHelp"),
        new("SettingsNotificationsHeader", SettingsSections.Ai, "notifications", "SettingsNotificationsHelp"),
        new("SettingsHomePcHeader", SettingsSections.Ai, "homepc", "SettingsHomePcHelp"),

        // Speed and memory
        new("SettingsPerformanceHeader", SettingsSections.Speed, "performance"),
        new("SettingsPreset", SettingsSections.Speed, "preset"),
        new("SettingsEaseOffHeader", SettingsSections.Speed, "easeoff", "SettingsEaseOffHelp"),
        new("SettingsGamingPause", SettingsSections.Speed, "gamingpause", "SettingsGamingPauseHelp"),
        new("SettingsHardwareHeader", SettingsSections.Speed, "hardware", "SettingsHardwareHelp"),
        new("SettingsDetectedCardsHeader", SettingsSections.Speed, "cards"),
        new("SettingsEngineDownloadsHeader", SettingsSections.Speed, "flavours"),
        new("SettingsEnginesHeader", SettingsSections.Speed, "engines", "SettingsEnginesHelp"),
        new("SettingsLlamaFeaturesHeader", SettingsSections.Speed, "llamafeatures", "SettingsLlamaFeaturesHelp"),
        new("SettingsLlamaVision", SettingsSections.Speed, "llamavision", "SettingsLlamaVisionHelp"),
        new("SettingsLlamaToolsGrammar", SettingsSections.Speed, "llamatools", "SettingsLlamaToolsGrammarHelp"),
        new("SettingsLlamaEmbeddingsRerank", SettingsSections.Speed, "llamaembeddings", "SettingsLlamaEmbeddingsRerankHelp"),
        new("SettingsLlamaRouterMode", SettingsSections.Speed, "llamarouter", "SettingsLlamaRouterModeHelp"),
        new("SettingsLlamaSpeculative", SettingsSections.Speed, "llamaspeculative", "SettingsLlamaSpeculativeHelp"),
        new("SettingsLlamaDraftModel", SettingsSections.Speed, "llamadraft"),
        new("SettingsMemory", SettingsSections.Speed, "memory", "SettingsMemoryHelp"),
        new("SettingsKeepFree", SettingsSections.Speed, "keepfree", "SettingsKeepFreeHelp"),
        new("SettingsRunOn", SettingsSections.Speed, "runon"),
        new("SettingsGpuMemory", SettingsSections.Speed, "gpumemory"),
        new("SettingsContextLength", SettingsSections.Speed, "context", "SettingsContextLengthHelp"),
        new("SettingsParallelRequests", SettingsSections.Speed, "parallel", "SettingsParallelRequestsHelp"),
        new("SettingsCores", SettingsSections.Speed, "cores", "SettingsCoresHelp"),
        new("SettingsPriority", SettingsSections.Speed, "priority"),
        new("SettingsCeiling", SettingsSections.Speed, "ceiling", "SettingsCeilingHelp"),
        new("SettingsBatchHeader", SettingsSections.Speed, "batch", "SettingsBatchHelp"),
        new("SettingsChatBackend", SettingsSections.Speed, "chatbackend"),
        new("SettingsGenerationBackend", SettingsSections.Speed, "generationbackend"),

        // Models and storage
        new("SettingsModelsHeader", SettingsSections.Models, "storage"),
        new("SettingsFolder", SettingsSections.Models, "folder", "SettingsFolderHelp"),
        new("SettingsOtherFoldersHeader", SettingsSections.Models, "watched", "SettingsOtherFoldersHelp"),
        new("SettingsMediaHeader", SettingsSections.Models, "media", "SettingsMediaHelp"),
        new("SettingsAppModelsHeader", SettingsSections.Models, "appmodels", "SettingsAppModelsHelp"),
        new("SettingsMusicHeader", SettingsSections.Models, "music", "SettingsMusicHelp"),

        // Other devices
        new("SettingsRemoteHeader", SettingsSections.Devices, "remote"),
        new("SettingsRemoteEnabled", SettingsSections.Devices, "enable", "SettingsRemoteHelp"),
        new("SettingsPairDeviceText", SettingsSections.Devices, "pair"),
        new("SettingsDevicesHeader", SettingsSections.Devices, "list"),
        new("SettingsRemoteRelay", SettingsSections.Devices, "relay", "SettingsRemoteRelayHelp"),
        new("SettingsRelayAdmission", SettingsSections.Devices, "relaykey", "SettingsRelayAdmissionHelp"),
        new("SettingsAllowReplace", SettingsSections.Devices, "allowreplace", "SettingsAllowReplaceHelp"),

        // Look and feel
        new("SettingsAppearanceHeader", SettingsSections.Look, "appearance", "SettingsAppearanceHelp"),
        new("SettingsTheme", SettingsSections.Look, "theme"),
        new("SettingsMaterial", SettingsSections.Look, "material"),
        new("SettingsCorners", SettingsSections.Look, "corners"),
        new("SettingsDensity", SettingsSections.Look, "density"),
        new("SettingsTextSize", SettingsSections.Look, "textsize"),
        new("SettingsMotion", SettingsSections.Look, "motion"),

        // Privacy
        new("SettingsPrivacyHeader", SettingsSections.Privacy, "privacy"),
        new("SettingsCrashReports", SettingsSections.Privacy, "crash", "SettingsCrashReportsHelp"),

        // Tool access
        new("SettingsToolsHeader", SettingsSections.Tools, "access"),
        new("SettingsToolsEnable", SettingsSections.Tools, "enable"),
        new("SettingsToolsListHeader", SettingsSections.Tools, "list"),
        new("SettingsMcpHeader", SettingsSections.Tools, "mcp", "SettingsMcpHelp", PersonalOnly: true),

        // Works with
        new("SettingsWwEnable", SettingsSections.WorksWith, "enable"),
        new("SettingsWwDetectedHeader", SettingsSections.WorksWith, "detected"),
        new("SettingsWwListHeader", SettingsSections.WorksWith, "list"),
        new("SettingsPeerHostsHeader", SettingsSections.WorksWith, "peerhosts", "SettingsPeerHostsHelp"),
        new("SettingsComfyWorkflowsHeader", SettingsSections.WorksWith, "comfyui"),
        new("SettingsA1111Header", SettingsSections.WorksWith, "a1111", "SettingsA1111Description"),
        new("SettingsCloudTitle", SettingsSections.WorksWith, "cloud", "SettingsCloudDescription"),
    ];

    /// <summary>The resource that names a page ("SettingsPageSpeedTitle").</summary>
    public static string PageTitleUid(string page) => page switch
    {
        SettingsSections.Ai => "SettingsPageAiTitle",
        SettingsSections.Speed => "SettingsPageSpeedTitle",
        SettingsSections.Models => "SettingsPageModelsTitle",
        SettingsSections.Devices => "SettingsPageDevicesTitle",
        SettingsSections.Look => "SettingsPageLookTitle",
        SettingsSections.Tools => "SettingsPageToolsTitle",
        SettingsSections.WorksWith => "SettingsPageWorksWithTitle",
        _ => "SettingsPagePrivacyTitle",
    };

    /// <summary>The resource with the everyday words for a page ("faster", "phone", "space"), separated by spaces.</summary>
    public static string SynonymKey(string page) => "Vm_Syn_" + page.Replace('-', '_');

    /// <summary>
    /// Lower case, no accents, no width variants: the form used to compare a typed word with a setting's words.
    /// Done with a table, not string normalization, because the app runs with invariant globalization.
    /// </summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(text.Length);
        foreach (var raw in text)
        {
            var ch = raw;
            // Full-width letters and digits (common in Japanese and Chinese input) become plain ones.
            if (ch is >= (char)0xFF01 and <= (char)0xFF5E) ch = (char)(ch - 0xFEE0);
            // Combining accents and Arabic vowel marks carry no meaning for a search.
            if (ch is >= (char)0x0300 and <= (char)0x036F or >= (char)0x064B and <= (char)0x065F or (char)0x0670) continue;
            if (ch == (char)0x0130) ch = 'i'; // the Turkish capital I with a dot
            ch = char.ToLowerInvariant(ch);
            if (FoldTable.TryGetValue(ch, out var plain)) sb.Append(plain);
            else sb.Append(ch);
        }

        return sb.ToString();
    }

    private static readonly Dictionary<char, string> FoldTable = ReadFold();

    private static Dictionary<char, string> ReadFold()
    {
        var table = new Dictionary<char, string>();
        foreach (var pair in Fold.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            table[pair[0]] = pair[(eq + 1)..];
        }

        return table;
    }

    // One accented letter (written as a code point) and what it becomes: e-acute is "e", and so on.
    private const string Fold =
        "\u00e0=a;\u00e1=a;\u00e2=a;\u00e3=a;\u00e4=a;\u00e5=a;\u00e7=c;\u00e8=e;\u00e9=e;\u00ea=e;\u00eb=e;" +
        "\u00ec=i;\u00ed=i;\u00ee=i;\u00ef=i;\u00f1=n;\u00f2=o;\u00f3=o;\u00f4=o;\u00f5=o;\u00f6=o;\u00f9=u;" +
        "\u00fa=u;\u00fb=u;\u00fc=u;\u00fd=y;\u00ff=y;\u0101=a;\u0103=a;\u0105=a;\u0107=c;\u0109=c;\u010b=c;" +
        "\u010d=c;\u010f=d;\u0113=e;\u0115=e;\u0117=e;\u0119=e;\u011b=e;\u011d=g;\u011f=g;\u0121=g;\u0123=g;" +
        "\u0125=h;\u0129=i;\u012b=i;\u012d=i;\u012f=i;\u0133=ij;\u0135=j;\u0137=k;\u013a=l;\u013c=l;\u013e=l;" +
        "\u0144=n;\u0146=n;\u0148=n;\u014d=o;\u014f=o;\u0151=o;\u0155=r;\u0157=r;\u0159=r;\u015b=s;\u015d=s;" +
        "\u015f=s;\u0161=s;\u0163=t;\u0165=t;\u0169=u;\u016b=u;\u016d=u;\u016f=u;\u0171=u;\u0173=u;\u0175=w;" +
        "\u0177=y;\u017a=z;\u017c=z;\u017e=z;\u017f=s;\u01a1=o;\u01b0=u;\u01c6=dz;\u01c9=lj;\u01cc=nj;" +
        "\u01ce=a;\u01d0=i;\u01d2=o;\u01d4=u;\u01d6=u;\u01d8=u;\u01da=u;\u01dc=u;\u01df=a;\u01e1=a;\u01e7=g;" +
        "\u01e9=k;\u01eb=o;\u01ed=o;\u01f0=j;\u01f3=dz;\u01f5=g;\u01f9=n;\u01fb=a;\u0201=a;\u0203=a;\u0205=e;" +
        "\u0207=e;\u0209=i;\u020b=i;\u020d=o;\u020f=o;\u0211=r;\u0213=r;\u0215=u;\u0217=u;\u0219=s;\u021b=t;" +
        "\u021f=h;\u0227=a;\u0229=e;\u022b=o;\u022d=o;\u022f=o;\u0231=o;\u0233=y;\u1e01=a;\u1e03=b;\u1e05=b;" +
        "\u1e07=b;\u1e09=c;\u1e0b=d;\u1e0d=d;\u1e0f=d;\u1e11=d;\u1e13=d;\u1e15=e;\u1e17=e;\u1e19=e;\u1e1b=e;" +
        "\u1e1d=e;\u1e1f=f;\u1e21=g;\u1e23=h;\u1e25=h;\u1e27=h;\u1e29=h;\u1e2b=h;\u1e2d=i;\u1e2f=i;\u1e31=k;" +
        "\u1e33=k;\u1e35=k;\u1e37=l;\u1e39=l;\u1e3b=l;\u1e3d=l;\u1e3f=m;\u1e41=m;\u1e43=m;\u1e45=n;\u1e47=n;" +
        "\u1e49=n;\u1e4b=n;\u1e4d=o;\u1e4f=o;\u1e51=o;\u1e53=o;\u1e55=p;\u1e57=p;\u1e59=r;\u1e5b=r;\u1e5d=r;" +
        "\u1e5f=r;\u1e61=s;\u1e63=s;\u1e65=s;\u1e67=s;\u1e69=s;\u1e6b=t;\u1e6d=t;\u1e6f=t;\u1e71=t;\u1e73=u;" +
        "\u1e75=u;\u1e77=u;\u1e79=u;\u1e7b=u;\u1e7d=v;\u1e7f=v;\u1e81=w;\u1e83=w;\u1e85=w;\u1e87=w;\u1e89=w;" +
        "\u1e8b=x;\u1e8d=x;\u1e8f=y;\u1e91=z;\u1e93=z;\u1e95=z;\u1e96=h;\u1e97=t;\u1e98=w;\u1e99=y;\u1e9b=s;" +
        "\u1ea1=a;\u1ea3=a;\u1ea5=a;\u1ea7=a;\u1ea9=a;\u1eab=a;\u1ead=a;\u1eaf=a;\u1eb1=a;\u1eb3=a;\u1eb5=a;" +
        "\u1eb7=a;\u1eb9=e;\u1ebb=e;\u1ebd=e;\u1ebf=e;\u1ec1=e;\u1ec3=e;\u1ec5=e;\u1ec7=e;\u1ec9=i;\u1ecb=i;" +
        "\u1ecd=o;\u1ecf=o;\u1ed1=o;\u1ed3=o;\u1ed5=o;\u1ed7=o;\u1ed9=o;\u1edb=o;\u1edd=o;\u1edf=o;\u1ee1=o;" +
        "\u1ee3=o;\u1ee5=u;\u1ee7=u;\u1ee9=u;\u1eeb=u;\u1eed=u;\u1eef=u;\u1ef1=u;\u1ef3=y;\u1ef5=y;\u1ef7=y;" +
        "\u1ef9=y;\u00df=ss;\u0131=i;\u0142=l;\u00f8=o;\u0111=d;\u00e6=ae;\u0153=oe;\u00fe=th;\u00f0=d;" +
        "\u0451=\u0435;";
}

/// <summary>The search over the index, built from the texts of the current language.</summary>
public sealed class SettingsSearch
{
    private sealed record Item(SettingsSearchHit Hit, string Title, string Rest);

    private readonly List<Item> _items = [];

    public SettingsSearch(IStrings strings, bool storeBuild = BuildFlavour.IsStoreBuild)
    {
        foreach (var entry in SettingsSearchIndex.Entries)
        {
            if (storeBuild && entry.PersonalOnly) continue;
            var title = TitleOf(strings, entry.TitleUid);
            var pageTitle = TitleOf(strings, SettingsSearchIndex.PageTitleUid(entry.Page));
            var words = pageTitle;
            if (entry.Anchor is null) words += " " + Text(strings, SettingsSearchIndex.SynonymKey(entry.Page));
            if (entry.HelpKey is not null) words += " " + Text(strings, entry.HelpKey + "/Text");
            _items.Add(new Item(new SettingsSearchHit(title, pageTitle, entry.Page, entry.Anchor),
                SettingsSearchIndex.Normalize(title), SettingsSearchIndex.Normalize(words)));
        }
    }

    /// <summary>Every entry, for tests and lists.</summary>
    public IReadOnlyList<SettingsSearchHit> All => [.. _items.Select(i => i.Hit)];

    /// <summary>
    /// The settings that match every word typed (any order, any case, accents ignored), best first: a name that starts
    /// with the words, then a name that contains them, then a match in the page name, the everyday words or the help text.
    /// </summary>
    public IReadOnlyList<SettingsSearchHit> Find(string? query, int max = 8)
    {
        var words = SettingsSearchIndex.Normalize(query).Split([' ', '\t', ',', ';'], StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return [];
        var scored = new List<(int Score, int Order, SettingsSearchHit Hit)>();
        for (var i = 0; i < _items.Count; i++)
        {
            var item = _items[i];
            var inTitle = words.All(w => item.Title.Contains(w, StringComparison.Ordinal));
            var inAny = inTitle || words.All(w => item.Title.Contains(w, StringComparison.Ordinal) || item.Rest.Contains(w, StringComparison.Ordinal));
            if (!inAny) continue;
            var score = inTitle ? (item.Title.StartsWith(words[0], StringComparison.Ordinal) ? 0 : 1) : 2;
            scored.Add((score, i, item.Hit));
        }

        return [.. scored.OrderBy(s => s.Score).ThenBy(s => s.Order).Take(max).Select(s => s.Hit)];
    }

    private static string TitleOf(IStrings strings, string uid)
    {
        foreach (var part in new[] { "Header", "Content", "Text" })
        {
            var text = Text(strings, uid + "/" + part);
            if (text.Length > 0) return text;
        }

        return uid;
    }

    // A missing resource comes back as its own name; that is not text to match against.
    private static string Text(IStrings strings, string key)
    {
        var text = strings.Get(key);
        return text == key ? "" : text;
    }
}
