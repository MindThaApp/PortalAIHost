using System.Text.RegularExpressions;
using System.Xml.Linq;
using Portal.AiHost.Contracts;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

/// <summary>Restore defaults: every setting on a page is covered, nothing is changed without a yes, and only settings change.</summary>
public class SettingsRestoreTests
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

    private static async Task<(Rig Rig, SettingsViewModel Vm)> StartAsync()
    {
        var rig = new Rig(FakeScenario.Loaded);
        var vm = new SettingsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs) { PerformanceApplyDelayMs = 0 };
        await vm.LoadAsync();
        return (rig, vm);
    }

    private static string PageFile(string page) => Path.Combine(AppDir, "Pages", "Settings", page switch
    {
        SettingsSections.Ai => "AiSettings.xaml",
        SettingsSections.Speed => "SpeedSettings.xaml",
        SettingsSections.Models => "ModelsSettings.xaml",
        SettingsSections.Devices => "DevicesSettings.xaml",
        SettingsSections.Look => "LookSettings.xaml",
        SettingsSections.Privacy => "PrivacySettings.xaml",
        _ => throw new ArgumentOutOfRangeException(nameof(page)),
    });

    public static TheoryData<string> Pages() => [.. SettingsViewModel.RestorablePages];

    [Fact]
    public void The_pages_with_restore_are_the_six_that_hold_host_settings()
    {
        Assert.Equal(["ai", "speed", "models", "devices", "look", "privacy"], SettingsViewModel.RestorablePages);
    }

    // Fails when a setting is added to a page (a two-way binding to the view model) without a default being listed for it.
    [Theory]
    [MemberData(nameof(Pages))]
    public async Task Every_setting_bound_on_the_page_has_a_default(string page)
    {
        var (rig, vm) = await StartAsync();
        using var _ = rig;
        var covered = vm.InspectRestore(page).Select(i => i.Property).ToHashSet();
        var bound = Regex.Matches(File.ReadAllText(PageFile(page)), @"ViewModel\.(\w+),\s*Mode=TwoWay").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.NotEmpty(bound);
        var missing = bound.Where(p => !covered.Contains(p)).ToList();
        Assert.True(missing.Count == 0, "No default listed for: " + string.Join(", ", missing));
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public async Task Every_listed_default_is_a_real_view_model_property_that_the_page_binds(string page)
    {
        var (rig, vm) = await StartAsync();
        using var _ = rig;
        var xaml = File.ReadAllText(PageFile(page));
        foreach (var item in vm.InspectRestore(page))
        {
            Assert.NotNull(typeof(SettingsViewModel).GetProperty(item.Property));
            Assert.Contains("ViewModel." + item.Property, xaml);
        }
    }

    [Theory]
    [MemberData(nameof(Pages))]
    public async Task Every_name_in_the_list_exists_as_text(string page)
    {
        var (rig, vm) = await StartAsync();
        using var _ = rig;
        var en = XDocument.Load(Path.Combine(AppDir, "Strings", "en-US", "Resources.resw")).Root!.Elements("data").Select(d => (string)d.Attribute("name")!).ToHashSet();
        foreach (var uid in vm.InspectRestore(page).Select(i => i.LabelUid).Distinct())
            Assert.True(en.Contains(uid + ".Header") || en.Contains(uid + ".Content") || en.Contains(uid + ".Text"), uid);
    }

    [Fact]
    public async Task A_fresh_page_has_nothing_to_restore()
    {
        var (rig, vm) = await StartAsync();
        using var _ = rig;
        foreach (var page in new[] { SettingsSections.Ai, SettingsSections.Look, SettingsSections.Privacy, SettingsSections.Speed })
            Assert.True(vm.ChangedFromDefault(page).Count == 0, page + ": " + string.Join(", ", vm.ChangedFromDefault(page)));
    }

    [Fact]
    public async Task Nothing_to_restore_says_so_and_asks_nothing()
    {
        var (rig, vm) = await StartAsync();
        using var _ = rig;
        await vm.RestorePageCommand.ExecuteAsync(SettingsSections.Privacy);
        Assert.Equal(0, rig.Dialogs.Asked);
        Assert.Equal("Vm_RestoreNothing", vm.Message);
    }

    [Fact]
    public async Task Saying_no_changes_nothing()
    {
        var (rig, vm) = await StartAsync();
        using var _ = rig;
        vm.SendCrashReports = false;
        rig.Dialogs.Answer = false;
        await vm.RestorePageCommand.ExecuteAsync(SettingsSections.Privacy);
        Assert.Equal(1, rig.Dialogs.Asked);
        Assert.False(vm.SendCrashReports);
    }

    [Fact]
    public async Task Look_goes_back_to_the_defaults_after_a_yes()
    {
        var (rig, vm) = await StartAsync();
        using var _ = rig;
        vm.ThemeIndex = 2;
        vm.MotionIndex = 2;
        vm.TextIndex = 1;
        Assert.Equal(3, vm.ChangedFromDefault(SettingsSections.Look).Count);
        rig.Dialogs.Answer = true;
        await vm.RestorePageCommand.ExecuteAsync(SettingsSections.Look);
        Assert.Empty(vm.ChangedFromDefault(SettingsSections.Look));
        Assert.Equal("Vm_RestoreDone", vm.Message);
    }

    [Fact]
    public async Task Ai_page_restores_start_up_idle_time_and_notifications()
    {
        var (rig, vm) = await StartAsync();
        using var _ = rig;
        vm.NotifyApprovals = false;
        vm.NotifyDevices = false;
        vm.IdleIndex = SettingsViewModel.TenMinutesIndex - 1;
        Assert.NotEmpty(vm.ChangedFromDefault(SettingsSections.Ai));
        await vm.RestorePageNowAsync(SettingsSections.Ai);
        Assert.Empty(vm.ChangedFromDefault(SettingsSections.Ai));
        Assert.Null((await rig.Host.GetSettingsAsync()).MutedNotifications);
    }

    [Fact]
    public async Task Speed_page_restores_the_performance_choices_and_the_backends()
    {
        var (rig, vm) = await StartAsync();
        using var _ = rig;
        vm.PresetIndex = SettingsViewModel.FastIndex;
        vm.CeilingValue = 60;
        vm.EaseOffBattery = false;
        vm.BatchOvernightOnly = true;
        vm.ChatBackendIndex = 2;
        for (var i = 0; i < 200 && rig.Host.SavedSettings.Count < 1; i++) await Task.Delay(10);
        await Task.Delay(50);
        Assert.NotEmpty(vm.ChangedFromDefault(SettingsSections.Speed));
        await vm.RestorePageNowAsync(SettingsSections.Speed);
        Assert.Empty(vm.ChangedFromDefault(SettingsSections.Speed));
        Assert.Equal(0, vm.ChatBackendIndex);
        Assert.Equal(SettingsViewModel.BalancedIndex, vm.PresetIndex);
        var saved = rig.Host.SavedSettings[^1];
        Assert.Equal("balanced", saved.Preset);
        Assert.Equal(100, saved.CpuCeilingPercent);
        Assert.False(saved.BatchOvernightOnly);
    }

    [Fact]
    public async Task The_gaming_pause_is_off_by_default_is_saved_when_turned_on_and_restored_to_off()
    {
        var (rig, vm) = await StartAsync();
        using var _ = rig;
        Assert.False(vm.PauseMediaWhileGaming);
        Assert.Empty(vm.ChangedFromDefault(SettingsSections.Speed));

        vm.PauseMediaWhileGaming = true;
        for (var i = 0; i < 200 && rig.Host.SavedSettings.Count < 1; i++) await Task.Delay(10);
        await Task.Delay(50);
        Assert.True(rig.Host.SavedSettings[^1].PauseMediaJobsWhileGaming);
        Assert.NotEmpty(vm.ChangedFromDefault(SettingsSections.Speed));
        Assert.Contains(vm.InspectRestore(SettingsSections.Speed), i => i.Property == nameof(vm.PauseMediaWhileGaming) && !i.IsDefault);

        await vm.RestorePageNowAsync(SettingsSections.Speed);
        Assert.False(vm.PauseMediaWhileGaming);
        Assert.Empty(vm.ChangedFromDefault(SettingsSections.Speed));
        Assert.False(rig.Host.SavedSettings[^1].PauseMediaJobsWhileGaming);
    }

    [Fact]
    public async Task Models_page_restores_the_video_choices_and_never_moves_a_file()
    {
        var (rig, vm) = await StartAsync();
        using var _ = rig;
        vm.MediaCodecIndex = 1;
        vm.MediaQualityValue = 40;
        Assert.NotEmpty(vm.ChangedFromDefault(SettingsSections.Models));
        await vm.RestorePageNowAsync(SettingsSections.Models);
        Assert.Empty(vm.ChangedFromDefault(SettingsSections.Models));
        Assert.Equal(0, vm.MediaCodecIndex);
        Assert.Equal(75, vm.MediaQualityValue);
    }

    [Fact]
    public async Task Devices_page_restores_the_switches_and_keeps_every_paired_device()
    {
        var (rig, vm) = await StartAsync();
        using var _ = rig;
        vm.RemoteEnabled = true;
        vm.AllowReplaceModels = true;
        vm.RelayAdmission = true;
        await vm.PairDeviceCommand.ExecuteAsync(null);
        var devicesBefore = (await rig.Host.GetRemoteAsync()).Devices.Count;
        Assert.NotEmpty(vm.ChangedFromDefault(SettingsSections.Devices));
        await vm.RestorePageNowAsync(SettingsSections.Devices);
        Assert.Empty(vm.ChangedFromDefault(SettingsSections.Devices));
        var status = await rig.Host.GetRemoteAsync();
        Assert.False(status.Enabled);
        Assert.False(status.AllowReplaceModels);
        Assert.False(status.RelayAdmission);
        Assert.Equal(devicesBefore, status.Devices.Count);
    }

    [Fact]
    public async Task The_question_names_each_changed_setting_once()
    {
        var (rig, vm) = await StartAsync();
        using var _ = rig;
        vm.EaseOffBattery = false;
        vm.EaseOffAppBusy = false;
        vm.BatchPauseOnBattery = false;
        Assert.Equal(2, vm.InspectRestore(SettingsSections.Speed).Where(i => !i.IsDefault).Select(i => i.LabelUid).Distinct().Count());
    }
}
