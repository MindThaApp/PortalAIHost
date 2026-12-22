using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

/// <summary>The sentences, pills and "Changed" marks of the live Settings home.</summary>
public class SettingsHomeTests
{
    private static readonly KeyStrings S = new();

    private static SettingsFacts Reachable() => new() { Host = HostReach.Reachable };

    // ---- sentences: every state of every card

    [Fact]
    public void Host_cards_show_a_placeholder_until_the_host_has_answered()
    {
        foreach (var page in new[] { "ai", "speed", "models", "devices", "tools", "works-with" })
        {
            var t = SettingsCardText.For(page, new SettingsFacts(), S);
            Assert.Equal(SettingsCardText.Placeholder, t.Sentence);
            Assert.True(t.IsPlaceholder);
            Assert.Null(t.Pill);
        }
    }

    [Fact]
    public void Host_cards_say_so_when_the_host_cannot_be_reached_but_Look_and_Privacy_still_work()
    {
        var f = new SettingsFacts { Host = HostReach.Unreachable };
        foreach (var page in new[] { "ai", "speed", "models", "devices", "tools", "works-with" })
        {
            var t = SettingsCardText.For(page, f, S);
            Assert.Equal("Vm_Home_Unreachable", t.Sentence);
            Assert.False(t.IsPlaceholder);
            Assert.Equal(PillKind.None, t.Kind);
        }

        Assert.Equal("Vm_Home_Look:Vm_Home_ThemeSystem|Vm_Home_MaterialMica", SettingsCardText.For("look", f, S).Sentence);
        Assert.Equal("Vm_Home_PrivacyOn", SettingsCardText.For("privacy", f, S).Sentence);
    }

    [Fact]
    public void The_AI_card_covers_running_with_and_without_a_model_stopped_and_a_home_PC()
    {
        var running = SettingsCardText.For("ai", Reachable() with { HostRunning = true, LoadedModel = "Qwen 3 8B" }, S);
        Assert.Equal("Vm_Home_AiRunning:Qwen 3 8B", running.Sentence);
        Assert.Equal(("Vm_Home_PillRunning", PillKind.On), (running.Pill, running.Kind));

        Assert.Equal("Vm_Home_AiRunningNoModel", SettingsCardText.For("ai", Reachable() with { HostRunning = true }, S).Sentence);

        var stopped = SettingsCardText.For("ai", Reachable() with { HostRunning = false }, S);
        Assert.Equal("Vm_Home_AiStopped", stopped.Sentence);
        Assert.Equal(("Vm_Home_PillStopped", PillKind.Off), (stopped.Pill, stopped.Kind));

        var client = SettingsCardText.For("ai", Reachable() with { HostRunning = true, HomePcName = "Studio PC" }, S);
        Assert.Equal("Vm_Home_AiClient:Studio PC", client.Sentence);

        Assert.True(SettingsCardText.For("ai", Reachable(), S).IsPlaceholder);
    }

    [Fact]
    public void The_speed_card_names_the_preset_the_memory_and_the_ease_off_for_games()
    {
        var f = Reachable() with { PresetName = "Balanced", MemoryGb = 12 };
        Assert.Equal("Vm_Home_Speed:Balanced|Vm_Perf_Gb:12", SettingsCardText.For("speed", f, S).Sentence);
        Assert.Equal("Vm_Home_SpeedEase:Balanced|Vm_Perf_Gb:12", SettingsCardText.For("speed", f with { EaseOffForGames = true }, S).Sentence);
        Assert.Equal("Vm_Home_SpeedAuto:Balanced", SettingsCardText.For("speed", Reachable() with { PresetName = "Balanced" }, S).Sentence);
        Assert.Equal("Vm_Home_SpeedAutoEase:Fast", SettingsCardText.For("speed", Reachable() with { PresetName = "Fast", EaseOffForGames = true }, S).Sentence);
        Assert.True(SettingsCardText.For("speed", Reachable(), S).IsPlaceholder);
    }

    [Fact]
    public void The_models_card_covers_none_one_and_many()
    {
        var folder = @"D:\AI\Models";
        Assert.Equal("Vm_Home_ModelsNone:" + folder, SettingsCardText.For("models", Reachable() with { ModelCount = 0, ModelFolder = folder }, S).Sentence);
        Assert.Equal("Vm_Home_Models1:5 GB|" + folder, SettingsCardText.For("models", Reachable() with { ModelCount = 1, ModelBytes = 5L << 30, ModelFolder = folder }, S).Sentence);
        Assert.Equal("Vm_Home_ModelsN:3|18 GB|" + folder, SettingsCardText.For("models", Reachable() with { ModelCount = 3, ModelBytes = 18L << 30, ModelFolder = folder }, S).Sentence);
        Assert.True(SettingsCardText.For("models", Reachable() with { ModelCount = 2 }, S).IsPlaceholder);
    }

    [Fact]
    public void The_devices_card_covers_off_and_on_with_none_one_and_many()
    {
        var off = SettingsCardText.For("devices", Reachable() with { RemoteEnabled = false }, S);
        Assert.Equal(("Vm_Home_DevicesOff", "Vm_Home_PillOff", PillKind.Off), (off.Sentence, off.Pill, off.Kind));
        Assert.Equal("Vm_Home_DevicesOnNone", SettingsCardText.For("devices", Reachable() with { RemoteEnabled = true }, S).Sentence);
        Assert.Equal("Vm_Home_DevicesOn1", SettingsCardText.For("devices", Reachable() with { RemoteEnabled = true, DeviceCount = 1 }, S).Sentence);
        var many = SettingsCardText.For("devices", Reachable() with { RemoteEnabled = true, DeviceCount = 4 }, S);
        Assert.Equal(("Vm_Home_DevicesOnN:4", "Vm_Home_PillOn", PillKind.On), (many.Sentence, many.Pill, many.Kind));
    }

    [Theory]
    [InlineData(0, 1, 2, 3)]
    public void The_Look_card_names_theme_and_material_and_stays_inside_the_known_choices(int a, int b, int c, int d)
    {
        Assert.Equal("Vm_Home_Look:Vm_Home_ThemeSystem|Vm_Home_MaterialMica", SettingsCardText.For("look", new SettingsFacts { ThemeIndex = a, MaterialIndex = a }, S).Sentence);
        Assert.Equal("Vm_Home_Look:Vm_Theme_Light|Vm_Material_Acrylic", SettingsCardText.For("look", new SettingsFacts { ThemeIndex = b, MaterialIndex = b }, S).Sentence);
        Assert.Equal("Vm_Home_Look:Vm_Theme_Dark|Vm_Material_Solid", SettingsCardText.For("look", new SettingsFacts { ThemeIndex = c, MaterialIndex = c }, S).Sentence);
        Assert.Equal("Vm_Home_Look:Vm_Theme_Dark|Vm_Material_Solid", SettingsCardText.For("look", new SettingsFacts { ThemeIndex = d, MaterialIndex = d }, S).Sentence);
        Assert.Equal("Vm_Home_Look:Vm_Home_ThemeSystem|Vm_Home_MaterialMica", SettingsCardText.For("look", new SettingsFacts { ThemeIndex = -1, MaterialIndex = -1 }, S).Sentence);
    }

    [Fact]
    public void The_privacy_card_says_whether_crash_reports_are_on()
    {
        Assert.Equal("Vm_Home_PrivacyOn", SettingsCardText.For("privacy", new SettingsFacts { CrashReports = true }, S).Sentence);
        Assert.Equal("Vm_Home_PrivacyOff", SettingsCardText.For("privacy", new SettingsFacts { CrashReports = false }, S).Sentence);
        Assert.Equal("Vm_CrashReportsUnreadable", SettingsCardText.For("privacy", new SettingsFacts { CrashReports = false, CrashReportsReadFailed = true }, S).Sentence);
    }

    [Fact]
    public void The_tool_access_card_says_off_or_how_many_tools_are_allowed()
    {
        var off = SettingsCardText.For("tools", Reachable() with { ToolsEnabled = false }, S);
        Assert.Equal(("Vm_Home_ToolsOff", PillKind.Off), (off.Sentence, off.Kind));
        Assert.Equal("Vm_Home_ToolsOnNone", SettingsCardText.For("tools", Reachable() with { ToolsEnabled = true }, S).Sentence);
        Assert.Equal("Vm_Home_ToolsOn1", SettingsCardText.For("tools", Reachable() with { ToolsEnabled = true, ToolCount = 1 }, S).Sentence);
        Assert.Equal("Vm_Home_ToolsOnN:5", SettingsCardText.For("tools", Reachable() with { ToolsEnabled = true, ToolCount = 5 }, S).Sentence);
    }

    [Fact]
    public void The_works_with_card_says_off_no_apps_or_which_apps()
    {
        Assert.Equal("Vm_Home_WwOff", SettingsCardText.For("works-with", Reachable() with { WorksWithEnabled = false }, S).Sentence);
        Assert.Equal("Vm_Home_WwNone", SettingsCardText.For("works-with", Reachable() with { WorksWithEnabled = true }, S).Sentence);
        Assert.Equal("Vm_Home_Ww1:Ollama", SettingsCardText.For("works-with", Reachable() with { WorksWithEnabled = true, WorksWithNames = ["Ollama"] }, S).Sentence);
        Assert.Equal("Vm_Home_Ww2:Ollama|Jan", SettingsCardText.For("works-with", Reachable() with { WorksWithEnabled = true, WorksWithNames = ["Ollama", "Jan"] }, S).Sentence);
        Assert.Equal("Vm_Home_WwMany:Ollama|Jan|2", SettingsCardText.For("works-with", Reachable() with { WorksWithEnabled = true, WorksWithNames = ["Ollama", "Jan", "LM Studio", "Msty"] }, S).Sentence);
    }

    // ---- the view model: placeholders, off-thread reads, unreachable, changed chip

    private static async Task<(Rig Rig, SettingsViewModel Settings, SettingsHomeViewModel Home)> StartAsync(FakeScenario scenario, bool load = true)
    {
        var rig = new Rig(scenario);
        await rig.Shell.RefreshAsync();
        var settings = new SettingsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs) { PerformanceApplyDelayMs = 0 };
        var home = new SettingsHomeViewModel(rig.Shell, rig.Ui, rig.Strings, settings);
        if (load)
        {
            await settings.LoadAsync();
            await home.RefreshAsync();
        }

        return (rig, settings, home);
    }

    [Fact]
    public async Task Before_anything_is_read_every_host_card_shows_a_placeholder_and_nothing_is_marked()
    {
        var (rig, _, home) = await StartAsync(FakeScenario.Loaded, load: false);
        using var _r = rig;
        foreach (var card in home.Cards.Where(c => SettingsCardText.NeedsHost(c.Page)))
        {
            Assert.Equal(SettingsCardText.Placeholder, card.Sentence);
            Assert.True(card.IsPlaceholder);
            Assert.False(card.Changed);
        }

        Assert.False(home.Unreachable);
        Assert.Equal(SettingsSections.Pages, home.Cards.Select(c => c.Page));
    }

    [Fact]
    public async Task After_the_read_the_cards_hold_the_live_sentences()
    {
        var (rig, _, home) = await StartAsync(FakeScenario.Loaded);
        using var _r = rig;
        Assert.False(home.Unreachable);
        Assert.StartsWith("Vm_Home_AiRunning:", home.Card("ai").Sentence);
        Assert.StartsWith("Vm_Home_Speed", home.Card("speed").Sentence);
        Assert.StartsWith("Vm_Home_Models", home.Card("models").Sentence);
        Assert.Equal("Vm_Home_DevicesOff", home.Card("devices").Sentence);
        Assert.Equal("Vm_Home_ToolsOff", home.Card("tools").Sentence);
        Assert.Equal("Vm_Home_WwOff", home.Card("works-with").Sentence);
        Assert.StartsWith("Vm_Home_Look", home.Card("look").Sentence);
        Assert.Equal("Vm_Home_PrivacyOn", home.Card("privacy").Sentence);
        Assert.True(home.Card("ai").HasPill);
        Assert.Equal("\uE73E", home.Card("ai").PillGlyph);
        Assert.Equal("\uE769", home.Card("devices").PillGlyph);
    }

    [Fact]
    public async Task A_host_that_is_not_running_gives_the_cant_reach_state_and_retry_asks_again()
    {
        var (rig, _, home) = await StartAsync(FakeScenario.NoHost);
        using var _r = rig;
        Assert.True(home.Unreachable);
        Assert.Equal("Vm_Home_Unreachable", home.UnreachableTitle);
        Assert.Equal("Vm_Home_Unreachable", home.Card("devices").Sentence);
        Assert.Equal("Vm_Home_Unreachable", home.Card("models").Sentence);
        // This window's own settings still show.
        Assert.Equal("Vm_Home_PrivacyOn", home.Card("privacy").Sentence);
        Assert.False(home.Card("look").IsPlaceholder);

        await home.RetryCommand.ExecuteAsync(null);
        Assert.True(home.Unreachable);
    }

    [Fact]
    public async Task The_changed_chip_follows_the_restore_snapshot_per_page()
    {
        var (rig, settings, home) = await StartAsync(FakeScenario.Loaded);
        using var _r = rig;
        // The fake host starts with its own models folder, which is a change from the default.
        Assert.True(home.Card("models").Changed);
        Assert.All(home.Cards.Where(c => c.Page != "models"), c => Assert.False(c.Changed));

        settings.SendCrashReports = false;
        Assert.True(home.Card("privacy").Changed);
        Assert.Equal("Vm_Home_Changed", home.Card("privacy").ChangedText);
        Assert.Contains("Vm_Home_ChangedHelp", home.Card("privacy").AutomationHelp);
        Assert.False(home.Card("look").Changed);

        settings.NotifyDownloads = false;
        Assert.True(home.Card("ai").Changed);

        settings.SendCrashReports = true;
        Assert.False(home.Card("privacy").Changed);
        Assert.DoesNotContain("Vm_Home_ChangedHelp", home.Card("privacy").AutomationHelp);
    }

    [Fact]
    public async Task The_tool_access_and_works_with_cards_never_carry_a_changed_chip()
    {
        var (rig, _, home) = await StartAsync(FakeScenario.Loaded);
        using var _r = rig;
        Assert.False(home.Card("tools").Changed);
        Assert.False(home.Card("works-with").Changed);
    }

    [Fact]
    public async Task A_card_is_named_by_its_title_and_described_by_its_sentence()
    {
        var (rig, _, home) = await StartAsync(FakeScenario.Loaded);
        using var _r = rig;
        foreach (var card in home.Cards)
        {
            Assert.Equal(card.IsNew ? "Vm_NewBadgeName:" + card.Title : card.Title, card.AutomationName);
            Assert.StartsWith(card.Sentence, card.AutomationHelp);
        }
    }

    [Fact]
    public async Task The_search_count_is_announced_as_none_one_or_many()
    {
        var (rig, _, home) = await StartAsync(FakeScenario.Loaded);
        using var _r = rig;
        home.AnnounceResults(0, "zzz");
        Assert.Equal("Vm_Search_NoMatch:zzz", home.Announcement);
        home.AnnounceResults(1, "x");
        Assert.Equal("Vm_Search_Count1", home.Announcement);
        home.AnnounceResults(5, "x");
        Assert.Equal("Vm_Search_CountN:5", home.Announcement);
    }

    [Fact]
    public async Task Disposing_the_home_stops_it_listening()
    {
        var (rig, settings, home) = await StartAsync(FakeScenario.Loaded);
        using var _r = rig;
        home.Dispose();
        settings.SendCrashReports = false;
        Assert.False(home.Card("privacy").Changed);
    }
}
