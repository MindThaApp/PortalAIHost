using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

public class PerformanceSettingsTests
{
    private const long Gb = 1L << 30;

    private static async Task<(Rig Rig, SettingsViewModel Vm)> StartAsync()
    {
        var rig = new Rig(FakeScenario.Loaded);
        var vm = new SettingsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs) { PerformanceApplyDelayMs = 0 };
        await vm.LoadAsync();
        return (rig, vm);
    }

    private static async Task WaitForSavesAsync(Rig rig, int count)
    {
        for (var i = 0; i < 200 && rig.Host.SavedSettings.Count < count; i++) await Task.Delay(10);
        Assert.True(rig.Host.SavedSettings.Count >= count, "the host was not asked to apply");
        await Task.Delay(30);
    }

    [Fact]
    public async Task Page_shows_what_the_host_reports()
    {
        var (rig, vm) = await StartAsync();
        using var _ = rig;
        Assert.True(vm.PerformanceAvailable);
        Assert.Equal(SettingsViewModel.BalancedIndex, vm.PresetIndex);
        Assert.Equal(51, vm.MemoryGb);
        Assert.Equal(56, vm.MemoryMaxGb);
        Assert.Contains("Vm_Perf_StopFull", vm.MemoryLabel);
        Assert.Contains("Vm_Perf_Cores", vm.CoresLabel);
        Assert.True(vm.RunOnEnabled);
        Assert.True(vm.GpuMemoryVisible);
        Assert.False(vm.HasGpuNote);
        Assert.Equal("Vm_Perf_Fit_Full", vm.FitText);
    }

    [Theory]
    [InlineData("busy", true)]
    [InlineData("none", false)]
    [InlineData("unknown", false)]
    public async Task Graphics_card_note_shows_only_when_busy(string state, bool visible)
    {
        var rig = new Rig(FakeScenario.Loaded);
        using var _ = rig;
        rig.Host.GpuPressureState = state;
        var vm = new SettingsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs) { PerformanceApplyDelayMs = 0 };
        await vm.LoadAsync();
        Assert.Equal(visible, vm.HasGpuBusyNote);
        Assert.Equal("Vm_Perf_GpuBusy", vm.GpuBusyNote);
    }

    [Fact]
    public async Task Moving_a_slider_updates_the_label_at_once_switches_to_custom_then_applies()
    {
        var (rig, vm) = await StartAsync();
        using var _ = rig;
        vm.MemoryGb = 6;

        // Visual first: no wait for the host.
        Assert.Equal(SettingsViewModel.CustomIndex, vm.PresetIndex);
        Assert.Contains("Vm_Perf_StopPartial", vm.MemoryLabel);
        Assert.Equal("Vm_Perf_Help_custom", vm.PresetHelp);

        await WaitForSavesAsync(rig, 1);
        var saved = rig.Host.SavedSettings[^1];
        Assert.Equal("custom", saved.Preset);
        Assert.Equal(6 * Gb, saved.MemoryLimitBytes);
        Assert.Equal(saved.Compute, saved.Backend);
        Assert.True(vm.HasPerformanceMessage);
        Assert.Equal(SettingsViewModel.MessageSuccess, vm.PerformanceMessageKind);
    }

    [Fact]
    public async Task Choosing_a_preset_fills_the_controls_with_its_values()
    {
        var (rig, vm) = await StartAsync();
        using var _ = rig;
        vm.PresetIndex = SettingsViewModel.QuietIndex;
        Assert.Equal(32, vm.MemoryGb);
        Assert.Equal(6, vm.CoresValue);
        Assert.Equal(0, vm.PriorityIndex);
        Assert.Equal(SettingsViewModel.QuietIndex, vm.PresetIndex);
        await WaitForSavesAsync(rig, 1);
        Assert.Equal("quiet", rig.Host.SavedSettings[^1].Preset);

        vm.PresetIndex = SettingsViewModel.FastIndex;
        Assert.Equal(56, vm.MemoryGb);
        Assert.Equal(1, vm.PriorityIndex);
        await WaitForSavesAsync(rig, 2);
        Assert.Equal("normal", rig.Host.SavedSettings[^1].Priority);
    }

    [Fact]
    public async Task Processor_choice_hides_graphics_memory_and_saves_both_settings()
    {
        var (rig, vm) = await StartAsync();
        using var _ = rig;
        vm.RunOnIndex = 2;
        Assert.False(vm.GpuMemoryVisible);
        await WaitForSavesAsync(rig, 1);
        var saved = rig.Host.SavedSettings[^1];
        Assert.Equal("cpu", saved.Compute);
        Assert.Equal("cpu", saved.Backend);
        Assert.Equal("Vm_Perf_Fit_Cpu", vm.FitText);
    }

    [Fact]
    public async Task A_small_limit_shows_the_smaller_model_wording_before_it_applies()
    {
        var (rig, vm) = await StartAsync();
        using var _ = rig;
        vm.MemoryGb = 8;
        await WaitForSavesAsync(rig, 1);
        Assert.Equal("Vm_Perf_Fit_Smaller:Qwen3 14B|Qwen3 4B", vm.FitText);
    }

    [Fact]
    public async Task Reset_sends_the_defaults_and_shows_what_the_host_reports()
    {
        var (rig, vm) = await StartAsync();
        using var _ = rig;
        vm.MemoryGb = 10;
        await WaitForSavesAsync(rig, 1);
        await vm.ResetPerformanceCommand.ExecuteAsync(null);
        var saved = rig.Host.SavedSettings[^1];
        Assert.Equal("balanced", saved.Preset);
        Assert.Null(saved.MemoryLimitBytes);
        Assert.Null(saved.CpuThreads);
        Assert.Equal("auto", saved.Compute);
        Assert.Equal("auto", saved.Backend);
        Assert.Equal("low", saved.Priority);
        Assert.Equal(SettingsViewModel.BalancedIndex, vm.PresetIndex);
    }

    [Fact]
    public async Task Other_settings_keep_the_performance_values_the_page_has_not_touched()
    {
        var (rig, vm) = await StartAsync();
        using var _ = rig;
        vm.IdleIndex = SettingsViewModel.FiveMinutesIndex;
        for (var i = 0; i < 100 && rig.Host.SavedSettings.Count == 0; i++) await Task.Delay(10);
        var saved = rig.Host.SavedSettings[^1];
        Assert.Equal("balanced", saved.Preset);
        Assert.Null(saved.MemoryLimitBytes);
    }

    [Fact]
    public async Task Ceiling_and_ease_off_rows_show_the_defaults_and_are_saved_without_leaving_the_preset()
    {
        var (rig, vm) = await StartAsync();
        using var _ = rig;
        Assert.Equal(100, vm.CeilingValue);
        Assert.Equal("Vm_Perf_CeilingNone", vm.CeilingLabel);
        Assert.True(vm.EaseOffFullscreen);
        Assert.True(vm.EaseOffBattery);
        Assert.True(vm.EaseOffAppBusy);

        vm.CeilingValue = 60;
        Assert.Contains("Vm_Perf_Percent", vm.CeilingLabel);
        Assert.Equal(SettingsViewModel.BalancedIndex, vm.PresetIndex); // not part of any preset
        vm.EaseOffBattery = false;
        await WaitForSavesAsync(rig, 1);
        var saved = rig.Host.SavedSettings[^1];
        Assert.Equal(60, saved.CpuCeilingPercent);
        Assert.Equal(["fullscreen", "app_busy"], saved.EaseOff);
    }

    [Fact]
    public async Task Reset_puts_the_ceiling_and_ease_off_rules_back()
    {
        var (rig, vm) = await StartAsync();
        using var _ = rig;
        vm.CeilingValue = 40;
        vm.EaseOffFullscreen = false;
        await WaitForSavesAsync(rig, 1);
        await vm.ResetPerformanceCommand.ExecuteAsync(null);
        var saved = rig.Host.SavedSettings[^1];
        Assert.Equal(100, saved.CpuCeilingPercent);
        Assert.Equal(["fullscreen", "battery", "app_busy"], saved.EaseOff);
        Assert.Equal(100, vm.CeilingValue);
        Assert.True(vm.EaseOffFullscreen);
    }

    private sealed class HoldableDispatcher : IUiDispatcher
    {
        private readonly object _gate = new();
        private readonly Queue<Action> _queue = new();

        public bool Hold { get; set; }

        public int PendingCount
        {
            get { lock (_gate) return _queue.Count; }
        }

        public void Post(Action action)
        {
            lock (_gate)
            {
                if (Hold)
                {
                    _queue.Enqueue(action);
                    return;
                }
            }
            action();
        }

        public void FlushAll()
        {
            while (true)
            {
                Action next;
                lock (_gate)
                {
                    if (_queue.Count == 0) return;
                    next = _queue.Dequeue();
                }
                next();
            }
        }
    }

    [Fact]
    public async Task Out_of_order_save_completion_keeps_the_newer_cpu_ceiling_on_disk()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var slowSaveStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var slowSaveRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var call = 0;
        rig.Host.SetSettingsInterceptor = async (_, apply) =>
        {
            var n = Interlocked.Increment(ref call);
            var result = await apply().ConfigureAwait(false);
            if (n == 1)
            {
                slowSaveStarted.TrySetResult();
                await slowSaveRelease.Task.ConfigureAwait(false);
            }
            return result;
        };

        using var vm = new SettingsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs) { PerformanceApplyDelayMs = 0 };
        await vm.LoadAsync();

        // 1. Start an unrelated save whose completion returns slowly (carries old CpuCeilingPercent = 100).
        vm.IdleIndex = SettingsViewModel.FiveMinutesIndex;
        await slowSaveStarted.Task;

        // 2. Apply a newer CPU ceiling (60) which completes first and clears _perfDirty.
        vm.CeilingValue = 60;
        await WaitForSavesAsync(rig, 2);
        Assert.Equal(60, (await rig.Host.GetSettingsAsync()).CpuCeilingPercent);

        // 3. Let the older SaveAsync completion post back after the newer apply finished.
        slowSaveRelease.SetResult();
        await Task.Delay(40);

        // 4. Next unrelated save must still keep the newer CPU ceiling (60) on disk, not 100.
        vm.NotifyDownloads = false;
        await WaitForSavesAsync(rig, 3);
        Assert.Equal(60, rig.Host.SavedSettings[^1].CpuCeilingPercent);
        Assert.Equal(60, (await rig.Host.GetSettingsAsync()).CpuCeilingPercent);
    }

    [Fact]
    public async Task Failed_second_apply_keeps_the_newer_field_dirty_and_shows_save_failed_notice()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var ui = new HoldableDispatcher();
        var firstSaved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var call = 0;
        rig.Host.SetSettingsInterceptor = async (_, apply) =>
        {
            var n = Interlocked.Increment(ref call);
            if (n == 1)
            {
                var result = await apply().ConfigureAwait(false);
                ui.Hold = true;
                firstSaved.TrySetResult();
                return result;
            }
            if (n == 2)
            {
                throw new HostUnavailableException();
            }
            return await apply().ConfigureAwait(false);
        };

        using var vm = new SettingsViewModel(rig.Shell, ui, rig.Strings, rig.Dialogs) { PerformanceApplyDelayMs = 0 };
        await vm.LoadAsync();

        // 1. First apply succeeds on the host, then queues its Post on the UI dispatcher.
        vm.CeilingValue = 60;
        await firstSaved.Task;
        for (var i = 0; i < 100 && ui.PendingCount < 2; i++) await Task.Delay(10);

        // 2. Before the first Post executes, user edits a second performance field and that second apply fails.
        vm.EaseOffBattery = false;
        for (var i = 0; i < 100 && ui.PendingCount < 4; i++) await Task.Delay(10);

        // 3. Flush queued UI Posts: the stale first Post must NOT clear EaseOff's dirty flag.
        ui.Hold = false;
        ui.FlushAll();

        Assert.Equal("Vm_SaveFailed", vm.PerformanceMessage);
        Assert.Equal(SettingsViewModel.MessageError, vm.PerformanceMessageKind);
        Assert.DoesNotContain(EaseOffReasons.Battery, vm.Build().EaseOff);

        // 4. Subsequent unrelated save must still persist the dirty EaseOff edit.
        vm.NotifyDownloads = false;
        await WaitForSavesAsync(rig, 2);
        Assert.DoesNotContain(EaseOffReasons.Battery, rig.Host.SavedSettings[^1].EaseOff);
    }

    [Fact]
    public async Task Earlier_unrelated_save_clears_only_fields_it_carried_when_newer_perf_edit_fails_after_delay()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var call = 0;
        var secondAttemptFailed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Host.SetSettingsInterceptor = async (_, apply) =>
        {
            var n = Interlocked.Increment(ref call);
            if (n == 2)
            {
                secondAttemptFailed.TrySetResult();
                throw new HostUnavailableException();
            }
            return await apply().ConfigureAwait(false);
        };

        using var vm = new SettingsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs) { PerformanceApplyDelayMs = 80 };
        await vm.LoadAsync();

        // 1. Unrelated save completes immediately (carries no performance edits).
        vm.IdleIndex = SettingsViewModel.FiveMinutesIndex;
        // 2. Immediately make a performance edit whose apply waits for the debounce delay and then fails.
        vm.CeilingValue = 65;

        await secondAttemptFailed.Task;
        await Task.Delay(30);

        Assert.Equal("Vm_SaveFailed", vm.PerformanceMessage);
        Assert.Equal(SettingsViewModel.MessageError, vm.PerformanceMessageKind);
        Assert.Equal(65, vm.Build().CpuCeilingPercent);

        // 3. Subsequent save must persist the dirty CPU ceiling.
        vm.NotifyDownloads = false;
        await WaitForSavesAsync(rig, 2);
        Assert.Equal(65, rig.Host.SavedSettings[^1].CpuCeilingPercent);
    }

    [Fact]
    public void Settings_notice_bars_keep_text_selectable()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "PortalAIHost.App")))
        {
            dir = dir.Parent;
        }
        Assert.NotNull(dir);

        var speedXaml = File.ReadAllText(Path.Combine(dir.FullName, "src", "PortalAIHost.App", "Pages", "Settings", "SpeedSettings.xaml"));
        var pageXaml = File.ReadAllText(Path.Combine(dir.FullName, "src", "PortalAIHost.App", "Pages", "SettingsPage.xaml"));
        Assert.Contains("x:Name=\"PerformanceResultBar\"", speedXaml, StringComparison.Ordinal);
        Assert.Contains("Text=\"{x:Bind ViewModel.PerformanceMessage, Mode=OneWay}\"", speedXaml, StringComparison.Ordinal);
        Assert.Contains("x:Name=\"ResultBar\"", pageXaml, StringComparison.Ordinal);
        Assert.Contains("Text=\"{x:Bind ViewModel.Message, Mode=OneWay}\"", pageXaml, StringComparison.Ordinal);
        Assert.Contains("IsTextSelectionEnabled=\"True\"", speedXaml, StringComparison.Ordinal);
        Assert.Contains("IsTextSelectionEnabled=\"True\"", pageXaml, StringComparison.Ordinal);
    }
}
