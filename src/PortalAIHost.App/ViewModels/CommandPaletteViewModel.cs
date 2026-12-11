using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>One selectable row in the Ctrl+K command palette.</summary>
public sealed record CommandPaletteItem(
    string Id,
    string Title,
    string Group,
    string Glyph,
    string? Shortcut,
    string Kind,
    string Keywords,
    Func<Task> Execute)
{
    public bool HasShortcut => !string.IsNullOrEmpty(Shortcut);
    public override string ToString() => Title;
}

/// <summary>
/// Ctrl+K / Ctrl+Shift+P command palette (portal-design.md 4.9).
/// Supports plain search, ">" for commands/profiles, and "@" for pages; shows up to 8 matches, recent first.
/// </summary>
public sealed partial class CommandPaletteViewModel : ObservableObject
{
    public const int MaxVisible = 8;

    private readonly IStrings _s;
    private readonly Func<IReadOnlyList<CommandPaletteItem>> _itemsProvider;
    private readonly List<string> _recentIds = [];
    private IReadOnlyList<CommandPaletteItem> _allItems = [];

    public CommandPaletteViewModel(IStrings strings, Func<IReadOnlyList<CommandPaletteItem>> itemsProvider)
    {
        _s = strings;
        _itemsProvider = itemsProvider;
        FooterTip = strings.Get("Vm_PaletteFooterTip");
    }

    public ObservableCollection<CommandPaletteItem> FilteredItems { get; } = new();

    [ObservableProperty] private bool _isOpen;
    [ObservableProperty] private string _query = "";
    [ObservableProperty] private int _selectedIndex = -1;
    [ObservableProperty] private bool _hasNoMatch;
    [ObservableProperty] private string _noMatchText = "";
    [ObservableProperty] private string _footerTip = "";

    public event Action? Closed;

    public void Open()
    {
        _allItems = _itemsProvider();
        Query = "";
        Rebuild();
        IsOpen = true;
    }

    public void Close()
    {
        if (!IsOpen) return;
        IsOpen = false;
        Query = "";
        Closed?.Invoke();
    }

    public void Toggle()
    {
        if (IsOpen) Close();
        else Open();
    }

    partial void OnQueryChanged(string value) => Rebuild();

    public void MoveSelection(int delta)
    {
        if (FilteredItems.Count == 0)
        {
            SelectedIndex = -1;
            return;
        }

        if (SelectedIndex < 0)
        {
            SelectedIndex = delta >= 0 ? 0 : FilteredItems.Count - 1;
            return;
        }

        SelectedIndex = (SelectedIndex + delta + FilteredItems.Count) % FilteredItems.Count;
    }

    [RelayCommand]
    public async Task RunSelectedAsync()
    {
        if (SelectedIndex < 0 || SelectedIndex >= FilteredItems.Count)
        {
            return;
        }

        await RunItemAsync(FilteredItems[SelectedIndex]).ConfigureAwait(false);
    }

    public async Task RunItemAsync(CommandPaletteItem? item)
    {
        if (item is null)
        {
            return;
        }

        RecordRecent(item.Id);
        Close();
        await item.Execute().ConfigureAwait(false);
    }

    private void RecordRecent(string id)
    {
        _recentIds.Remove(id);
        _recentIds.Insert(0, id);
        if (_recentIds.Count > 16)
        {
            _recentIds.RemoveAt(_recentIds.Count - 1);
        }
    }

    private void Rebuild()
    {
        var raw = (Query ?? "").Trim();
        string? requiredKind = null;
        if (raw.StartsWith('>'))
        {
            requiredKind = "command";
            raw = raw[1..].Trim();
        }
        else if (raw.StartsWith('@'))
        {
            requiredKind = "page";
            raw = raw[1..].Trim();
        }

        IEnumerable<CommandPaletteItem> candidates = _allItems;
        if (requiredKind == "command")
        {
            candidates = candidates.Where(i => i.Kind is "command" or "profile");
        }
        else if (requiredKind == "page")
        {
            candidates = candidates.Where(i => i.Kind == "page");
        }

        List<CommandPaletteItem> ordered;
        if (raw.Length == 0)
        {
            ordered = candidates
                .OrderBy(i => RecentRank(i.Id))
                .ThenBy(i => i.Kind == "page" ? 0 : 1)
                .Take(MaxVisible)
                .ToList();
        }
        else
        {
            ordered = candidates
                .Select(i => (Item: i, Score: ScoreMatch(i, raw)))
                .Where(x => x.Score > 0)
                .OrderByDescending(x => x.Score)
                .ThenBy(x => RecentRank(x.Item.Id))
                .Select(x => x.Item)
                .Take(MaxVisible)
                .ToList();
        }

        FilteredItems.Clear();
        foreach (var item in ordered)
        {
            FilteredItems.Add(item);
        }

        SelectedIndex = FilteredItems.Count > 0 ? 0 : -1;
        HasNoMatch = FilteredItems.Count == 0;
        NoMatchText = HasNoMatch
            ? _s.Format("Vm_PaletteNoMatch", raw.Length > 0 ? raw : Query ?? "")
            : "";
    }

    private int RecentRank(string id)
    {
        var idx = _recentIds.IndexOf(id);
        return idx >= 0 ? idx : int.MaxValue;
    }

    internal static int ScoreMatch(CommandPaletteItem item, string query)
    {
        if (item.Title.Equals(query, StringComparison.OrdinalIgnoreCase)) return 100;
        if (item.Title.StartsWith(query, StringComparison.OrdinalIgnoreCase)) return 80;
        if (item.Title.Contains(query, StringComparison.OrdinalIgnoreCase)) return 60;
        if (item.Group.Contains(query, StringComparison.OrdinalIgnoreCase)) return 40;
        if (item.Keywords.Contains(query, StringComparison.OrdinalIgnoreCase)) return 35;

        // Multi-word AND match across title + group + keywords.
        var parts = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 1)
        {
            var haystack = item.Title + " " + item.Group + " " + item.Keywords;
            if (parts.All(p => haystack.Contains(p, StringComparison.OrdinalIgnoreCase)))
            {
                return 50;
            }
        }

        return 0;
    }

    /// <summary>Builds the default set of pages, task-aware model profiles, and host commands.</summary>
    public static IReadOnlyList<CommandPaletteItem> BuildDefaultItems(
        IStrings strings,
        IAppState state,
        IHostControl host,
        Action<string> navigate,
        Func<Task> showShortcuts,
        bool? includeMcp = null)
    {
        var withMcp = includeMcp ?? !BuildFlavour.IsStoreBuild;
        var pagesGroup = strings.Get("Vm_PaletteGroupPages");
        var profilesGroup = strings.Get("Vm_PaletteGroupProfiles");
        var actionsGroup = strings.Get("Vm_PaletteGroupActions");
        var settingsGroup = strings.Get("Vm_PaletteGroupSettings");

        var list = new List<CommandPaletteItem>
        {
            new("page.home", strings.Get("Vm_PalettePageHome"), pagesGroup, "\uE80F", "Ctrl+1", "page", "home status overview", () => { navigate("home"); return Task.CompletedTask; }),
            new("page.models", strings.Get("Vm_PalettePageModels"), pagesGroup, "\uE896", "Ctrl+2", "page", "models download library", () => { navigate("models"); return Task.CompletedTask; }),
            new("page.apps", strings.Get("Vm_PalettePageApps"), pagesGroup, "\uE77B", "Ctrl+3", "page", "apps permissions connected", () => { navigate("apps"); return Task.CompletedTask; }),
            new("page.homelab", strings.Get("Vm_PalettePageHomeLab"), pagesGroup, "\uE968", null, "page", "homelab home lab server nas services status up down", () => { navigate("homelab"); return Task.CompletedTask; }),
            new("page.suiteapps", strings.Get("Vm_PalettePageSuiteApps"), pagesGroup, "\uE71D", null, "page", "apps portal suite companion store", () => { navigate("suiteapps"); return Task.CompletedTask; }),
            new("page.devices", strings.Get("Vm_PalettePageDevices"), pagesGroup, "\uE7F8", "Ctrl+4", "page", "devices paired remote lan", () => { navigate("devices"); return Task.CompletedTask; }),
            new("page.tryit", strings.Get("Vm_PalettePageTryIt"), pagesGroup, "\uE8BD", "Ctrl+5", "page", "try it chat test prompt", () => { navigate("tryit"); return Task.CompletedTask; }),
            new("page.settings", strings.Get("Vm_PalettePageSettings"), pagesGroup, "\uE713", "Ctrl+,", "page", "settings preferences hardware appearance", () => { navigate("settings"); return Task.CompletedTask; }),
            new("page.about", strings.Get("Vm_PalettePageAbout"), pagesGroup, "\uE946", "F1", "page", "about version feedback privacy", () => { navigate("about"); return Task.CompletedTask; }),
            new("page.whatsnew", strings.Get("Vm_PalettePageWhatsNew"), pagesGroup, "\uE789", null, "page", "whats new release notes", () => { navigate("whatsnew"); return Task.CompletedTask; }),

            new("profile.chat.fast", strings.Format("Vm_PaletteSetProfile", strings.Get("Vm_ProfileCapChat"), strings.Get("Vm_ProfileFast")),
                profilesGroup, "\uE945", null, "profile", "profile fast light speed quick chat",
                () => { state.SaveModelProfile(ModelProfiles.Chat, ModelProfileTier.Fast); return Task.CompletedTask; }),
            new("profile.chat.balanced", strings.Format("Vm_PaletteSetProfile", strings.Get("Vm_ProfileCapChat"), strings.Get("Vm_ProfileBalanced")),
                profilesGroup, "\uE9D9", null, "profile", "profile balanced default chat",
                () => { state.SaveModelProfile(ModelProfiles.Chat, ModelProfileTier.Balanced); return Task.CompletedTask; }),
            new("profile.chat.best", strings.Format("Vm_PaletteSetProfile", strings.Get("Vm_ProfileCapChat"), strings.Get("Vm_ProfileBest")),
                profilesGroup, "\uE734", null, "profile", "profile best quality reasoning chat",
                () => { state.SaveModelProfile(ModelProfiles.Chat, ModelProfileTier.Best); return Task.CompletedTask; }),

            new("cmd.load", strings.Get("Vm_PaletteLoadModel"), actionsGroup, "\uE768", null, "command", "load start engine model",
                async () => { try { await host.LoadEngineAsync().ConfigureAwait(false); } catch (Exception ex) when (ex is HostUnavailableException or HostRequestException) { } }),
            new("cmd.unload", strings.Get("Vm_PaletteUnloadModel"), actionsGroup, "\uE71A", null, "command", "unload stop free memory ram vram",
                async () => { try { await host.UnloadEngineAsync().ConfigureAwait(false); } catch (Exception ex) when (ex is HostUnavailableException or HostRequestException) { } }),
            new("cmd.pair", strings.Get("Vm_PalettePairDevice"), actionsGroup, "", null, "command", "pair phone tablet device qr code remote",
                () => { navigate("settings/devices/pair"); return Task.CompletedTask; }),
            new("cmd.token", strings.Get("Vm_PaletteCreateToken"), actionsGroup, "", null, "command", "tool token key script developer access api",
                () => { navigate("settings/tools/create"); return Task.CompletedTask; }),
            new("cmd.workswith", strings.Get("Vm_PaletteLookForApps"), actionsGroup, "", null, "command", "works with apps ollama jan lm studio open webui detect find",
                () => { navigate("settings/works-with/detected"); return Task.CompletedTask; }),
            new("cmd.shortcuts", strings.Get("Vm_PaletteShortcuts"), actionsGroup, "\uE765", null, "command", "keyboard shortcuts keys help", showShortcuts),
            new("cmd.feedback", strings.Get("Vm_PaletteFeedback"), actionsGroup, "\uED15", null, "command", "send feedback report issue suggest",
                () => { navigate("about"); return Task.CompletedTask; }),
        };

        // One row per Settings topic, so every topic is one search away. Plain search only: "@" stays for the main pages.
        foreach (var page in SettingsSections.Pages)
        {
            var title = strings.Get(SettingsSearchIndex.PageTitleUid(page) + "/Text");
            list.Add(new("settings." + page, strings.Format("Vm_PaletteSettingsTopic", title), settingsGroup, SettingsGlyph(page), null, "setting",
                "settings " + strings.Get(SettingsSearchIndex.SynonymKey(page)), () => { navigate("settings/" + page); return Task.CompletedTask; }));
        }

        if (withMcp)
        {
            list.Add(new("cmd.mcp", strings.Get("Vm_PaletteConnectEditor"), actionsGroup, "", null, "command", "mcp editor cursor chat app connect tool server",
                () => { navigate("settings/tools/mcp"); return Task.CompletedTask; }));
        }

        return list;
    }

    private static string SettingsGlyph(string page) => page switch
    {
        SettingsSections.Ai => "",
        SettingsSections.Speed => "",
        SettingsSections.Models => "",
        SettingsSections.WorksWith => "",
        SettingsSections.Devices => "",
        SettingsSections.Look => "",
        SettingsSections.Privacy => "",
        _ => "",
    };
}
