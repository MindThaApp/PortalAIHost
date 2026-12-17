using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>
/// Settings > Performance. Visual first: every control and label changes at once; then, after a short pause, the host
/// previews the fit and applies the limits, and an InfoBar tells what happened. There is no Apply button.
/// Moving any slider or choice switches the preset to Custom.
/// </summary>
public sealed partial class SettingsViewModel
{
    public const int QuietIndex = 0;
    public const int BalancedIndex = 1;
    public const int FastIndex = 2;
    public const int CustomIndex = 3;

    private const long Gb = 1L << 30;
    private static readonly string[] PresetNames = [PerformancePresets.Quiet, PerformancePresets.Balanced, PerformancePresets.Fast, PerformancePresets.Custom];
    private static readonly string[] ComputeNames = ["auto", "gpu", "cpu"];
    private static readonly int?[] ContextOverrideValues = [null, 8192, 16384, 32768, 65536, 131072, 262144];
    private static readonly int?[] ParallelOverrideValues = [null, 1, 2, 4];

    /// <summary>How long the controls rest before the host is asked (milliseconds).</summary>
    public int PerformanceApplyDelayMs { get; set; } = 400;

    private PerformanceView? _perf;
    private bool _perfLoading;
    private bool _perfTouched;
    private int _perfVersion;

    public IReadOnlyList<string> PresetChoices { get; private set; } = [];
    public IReadOnlyList<string> RunOnChoices { get; private set; } = [];
    public IReadOnlyList<string> PriorityChoices { get; private set; } = [];
    public IReadOnlyList<string> ContextChoices { get; private set; } = [];
    public IReadOnlyList<string> ParallelChoices { get; private set; } = [];

    [ObservableProperty] private int _contextChoiceIndex;
    [ObservableProperty] private int _parallelChoiceIndex;
    [ObservableProperty] private string _contextMemoryCostText = "";
    [ObservableProperty] private bool _hasDesktopReserveWarning;
    [ObservableProperty] private string _desktopReserveWarningText = "";

    [ObservableProperty] private bool _performanceAvailable;
    [ObservableProperty] private int _presetIndex = BalancedIndex;
    [ObservableProperty] private string _presetHelp = "";
    [ObservableProperty] private double _memoryGb = 51;
    [ObservableProperty] private double _memoryMinGb = 2;
    [ObservableProperty] private double _memoryMaxGb = 56;
    [ObservableProperty] private string _memoryLabel = "";
    [ObservableProperty] private string _memoryRangeText = "";
    [ObservableProperty] private double _keepFreeGb = 8;
    [ObservableProperty] private double _keepFreeMinGb = 2;
    [ObservableProperty] private double _keepFreeMaxGb = 32;
    [ObservableProperty] private string _keepFreeLabel = "";
    [ObservableProperty] private int _runOnIndex;
    [ObservableProperty] private bool _runOnEnabled;
    [ObservableProperty] private string _runOnHelp = "";
    [ObservableProperty] private string _gpuNote = "";
    [ObservableProperty] private bool _hasGpuNote;
    [ObservableProperty] private bool _hasGpuBusyNote;
    [ObservableProperty] private bool _gpuMemoryVisible;
    [ObservableProperty] private double _gpuMemoryGb = 7.5;
    [ObservableProperty] private double _gpuMemoryMinGb = 1;
    [ObservableProperty] private double _gpuMemoryMaxGb = 7.5;
    [ObservableProperty] private string _gpuMemoryLabel = "";
    [ObservableProperty] private double _coresValue = 10;
    [ObservableProperty] private double _coresMin = 1;
    [ObservableProperty] private double _coresMax = 11;
    [ObservableProperty] private string _coresLabel = "";
    [ObservableProperty] private int _priorityIndex;
    [ObservableProperty] private string _priorityHelp = "";
    [ObservableProperty] private double _ceilingValue = 100;
    [ObservableProperty] private string _ceilingLabel = "";
    [ObservableProperty] private bool _easeOffFullscreen = true;
    [ObservableProperty] private bool _easeOffBattery = true;
    [ObservableProperty] private bool _easeOffAppBusy = true;
    // gpu_busy has no reliable reading yet, so the page does not offer it; the saved flag is kept as it is.
    private bool _easeOffGpuBusy;
    [ObservableProperty] private bool _batchPauseOnBattery = true;
    [ObservableProperty] private bool _batchPauseWhenGpuBusy = true;
    [ObservableProperty] private bool _batchOvernightOnly;
    [ObservableProperty] private bool _pauseMediaWhileGaming;
    [ObservableProperty] private int _batchOvernightStartHour = 22;
    [ObservableProperty] private int _batchOvernightEndHour = 7;

    /// <summary>Calm note shown only while another program is using the graphics card.</summary>
    public string GpuBusyNote => _s.Get("Vm_Perf_GpuBusy");

    public IReadOnlyList<string> BatchHourChoices { get; } =
        Enumerable.Range(0, 24).Select(h => $"{h:D2}:00").ToArray();
    [ObservableProperty] private string _fitText = "";
    [ObservableProperty] private bool _hasFit;
    [ObservableProperty] private string _performanceMessage = "";
    [ObservableProperty] private int _performanceMessageKind;
    [ObservableProperty] private bool _hasPerformanceMessage;

    partial void OnPerformanceMessageChanged(string value) => HasPerformanceMessage = value.Length > 0;
    partial void OnGpuNoteChanged(string value) => HasGpuNote = value.Length > 0;
    partial void OnFitTextChanged(string value) => HasFit = value.Length > 0;

    private void InitPerformance()
    {
        PresetChoices = Names("Vm_Perf_", "Quiet", "Balanced", "Fast", "Custom");
        RunOnChoices = Names("Vm_Perf_Run_", "Auto", "Gpu", "Cpu");
        PriorityChoices = Names("Vm_Perf_Prio_", "Low", "Normal");
        ContextChoices =
        [
            _s.Get("Vm_Perf_Ctx_Auto"),
            _s.Format("Vm_Perf_Ctx_Tokens", "8k", "8,192"),
            _s.Format("Vm_Perf_Ctx_Tokens", "16k", "16,384"),
            _s.Format("Vm_Perf_Ctx_Tokens", "32k", "32,768"),
            _s.Format("Vm_Perf_Ctx_Tokens", "64k", "65,536"),
            _s.Format("Vm_Perf_Ctx_Tokens", "128k", "131,072"),
            _s.Format("Vm_Perf_Ctx_Tokens", "256k", "262,144"),
        ];
        ParallelChoices =
        [
            _s.Get("Vm_Perf_Par_Auto"),
            _s.Format("Vm_Perf_Par_Slots", 1),
            _s.Format("Vm_Perf_Par_Slots", 2),
            _s.Format("Vm_Perf_Par_Slots", 4),
        ];
        RefreshPerformanceLabels();
        RefreshSpeedState();
    }

    // ---- loading ------------------------------------------------------------------------------

    private async Task LoadPerformanceAsync()
    {
        try
        {
            var view = await _shell.Host.GetPerformanceAsync().ConfigureAwait(false);
            _ui.Post(() => ShowPerformance(view));
        }
        catch (Exception ex) when (ex is HostUnavailableException or HostRequestException)
        {
            _ui.Post(() => PerformanceAvailable = false);
        }
    }

    /// <summary>Shows what the host reports, without sending anything back.</summary>
    private void ShowPerformance(PerformanceView view)
    {
        _perfLoading = true;
        _perf = view;
        var info = view.Info;
        var r = info.Ranges;
        MemoryMinGb = r.MemoryLimitBytes.Min / (double)Gb;
        MemoryMaxGb = r.MemoryLimitBytes.Max / (double)Gb;
        KeepFreeMinGb = r.KeepFreeBytes.Min / (double)Gb;
        KeepFreeMaxGb = r.KeepFreeBytes.Max / (double)Gb;
        CoresMin = r.CpuThreads.Min;
        CoresMax = r.CpuThreads.Max;
        if (r.GpuMemoryLimitBytes is { } g)
        {
            GpuMemoryMinGb = g.Min / (double)Gb;
            GpuMemoryMaxGb = g.Max / (double)Gb;
        }

        MemoryGb = info.MemoryLimitBytes / (double)Gb;
        KeepFreeGb = info.KeepFreeBytes / (double)Gb;
        GpuMemoryGb = (info.GpuMemoryLimitBytes ?? r.GpuMemoryLimitBytes?.Max ?? 0) / (double)Gb;
        CoresValue = info.CpuThreads;
        PresetIndex = Math.Max(0, Array.IndexOf(PresetNames, info.Preset));
        RunOnIndex = Math.Max(0, Array.IndexOf(ComputeNames, info.Compute));
        PriorityIndex = info.Priority == PerformancePriorities.Normal ? 1 : 0;
        CeilingValue = Math.Clamp(info.CpuCeilingPercent, 20, 100);
        EaseOffFullscreen = info.EaseOff.Contains(EaseOffReasons.Fullscreen);
        EaseOffBattery = info.EaseOff.Contains(EaseOffReasons.Battery);
        EaseOffAppBusy = info.EaseOff.Contains(EaseOffReasons.AppBusy);
        _easeOffGpuBusy = info.EaseOff.Contains(EaseOffReasons.GpuBusy);
        ContextChoiceIndex = Math.Max(0, Array.IndexOf(ContextOverrideValues, info.ContextTokensOverride));
        ParallelChoiceIndex = Math.Max(0, Array.IndexOf(ParallelOverrideValues, info.ParallelSlotsOverride));
        RunOnEnabled = r.GpuAvailable;
        HasGpuBusyNote = info.GpuPressure?.State == GpuPressureStates.Busy;
        GpuNote = r.GpuAvailable ? "" : view.GpuUnavailableReason ?? _s.Get("Vm_Perf_NoGpu");
        PerformanceAvailable = true;
        _perfTouched = false;
        _perfLoading = false;
        RefreshPerformanceLabels();
        ShowFit(view);
    }

    // ---- visual first: labels follow the controls at once -------------------------------------

    private void RefreshPerformanceLabels()
    {
        PresetHelp = _s.Get("Vm_Perf_Help_" + PresetNames[Math.Clamp(PresetIndex, 0, 3)]);
        MemoryLabel = MemoryLabelFor(MemoryGb);
        MemoryRangeText = _perf is null ? "" : _s.Format("Vm_Perf_MemoryRange", Fmt.Gb(MemoryMinGb), Fmt.Gb(MemoryMaxGb));
        KeepFreeLabel = _s.Format("Vm_Perf_Gb", Fmt.Gb(KeepFreeGb));
        GpuMemoryLabel = _s.Format("Vm_Perf_Gb", Fmt.Gb(GpuMemoryGb));
        CoresLabel = _s.Format("Vm_Perf_Cores", (int)Math.Round(CoresValue), _perf?.LogicalCores ?? (int)CoresMax + 1);
        RunOnHelp = _s.Get("Vm_Perf_RunHelp_" + ComputeNames[Math.Clamp(RunOnIndex, 0, 2)]);
        PriorityHelp = _s.Get(PriorityIndex == 1 ? "Vm_Perf_PrioHelp_Normal" : "Vm_Perf_PrioHelp_Low");
        CeilingLabel = CeilingValue >= 100 ? _s.Get("Vm_Perf_CeilingNone") : _s.Format("Vm_Perf_Percent", (int)Math.Round(CeilingValue));
        GpuMemoryVisible = (_perf?.Info.Ranges.GpuAvailable ?? false) && RunOnIndex != 2;
        RefreshContextCostLabel(_perf);
    }

    /// <summary>
    /// Computes the live estimated GPU memory cost (bytes) for the given <paramref name="ctxOverride"/> and
    /// <paramref name="parallelOverride"/> using the active model's weights and per-1k KV cache rate.
    /// </summary>
    public static long EstimateGpuBytesFor(PerformanceView view, int? ctxOverride, int? parallelOverride)
    {
        if (view.EstimatedWeightsAndOverheadBytes <= 0 || view.EstimatedKvBytesPer1kCtx <= 0)
        {
            return view.EstimatedPlanGpuBytes;
        }

        var perSlotCtx = ctxOverride ?? 32_768;
        var slots = parallelOverride ?? 1;
        var totalTokens = perSlotCtx * slots;
        var q8Threshold = view.Q8KvAboveTokens > 0 ? view.Q8KvAboveTokens : 16_384;
        var q8 = perSlotCtx > q8Threshold;
        var kvBytes = (long)(view.EstimatedKvBytesPer1kCtx * (totalTokens / 1024.0) * (q8 ? 8.5 / 16 : 1));
        return view.EstimatedWeightsAndOverheadBytes + kvBytes;
    }

    private void RefreshContextCostLabel(PerformanceView? view)
    {
        var ctx = ContextOverrideValues[Math.Clamp(ContextChoiceIndex, 0, ContextOverrideValues.Length - 1)];
        var slots = ParallelOverrideValues[Math.Clamp(ParallelChoiceIndex, 0, ParallelOverrideValues.Length - 1)];
        if (view is null)
        {
            ContextMemoryCostText = _s.Get("Vm_Perf_CtxCostAuto");
            return;
        }

        var reserveText = view.DesktopReserveBytes > 0 ? Fmt.Bytes(view.DesktopReserveBytes) : Fmt.Bytes(0);
        var estimatedGpu = EstimateGpuBytesFor(view, ctx, slots);
        var serverMatchesCurrent = ctx == view.Info.ContextTokensOverride && slots == view.Info.ParallelSlotsOverride;
        if (serverMatchesCurrent && view.EstimatedPlanGpuBytes > 0)
        {
            estimatedGpu = view.EstimatedPlanGpuBytes;
        }

        if (!serverMatchesCurrent && view.DedicatedVramBytes > 0 && view.DesktopReserveBytes > 0)
        {
            var safeLimit = Math.Max(0, view.DedicatedVramBytes - view.DesktopReserveBytes);
            var wouldExceed = estimatedGpu > safeLimit;
            HasDesktopReserveWarning = wouldExceed;
            DesktopReserveWarningText = wouldExceed
                ? _s.Format("Vm_DesktopReserveWarning", reserveText)
                : "";
        }

        if (ctx is null && slots is null)
        {
            ContextMemoryCostText = estimatedGpu > 0
                ? _s.Format("Vm_Perf_CtxCostEstimate", Fmt.Bytes(estimatedGpu), reserveText)
                : _s.Format("Vm_Perf_CtxCostReserveOnly", reserveText);
        }
        else
        {
            var effectiveCtx = ctx ?? 32_768;
            var effectiveSlots = slots ?? 1;
            var totalTokens = effectiveCtx * effectiveSlots;
            ContextMemoryCostText = estimatedGpu > 0
                ? _s.Format("Vm_Perf_CtxCostExplicit", totalTokens.ToString("N0"), Fmt.Bytes(estimatedGpu), reserveText)
                : _s.Format("Vm_Perf_CtxCostExplicitNoEst", totalTokens.ToString("N0"), reserveText);
        }
    }

    /// <summary>"16 GB · fits Qwen3 14B fully", from the stop the host worked out for this size.</summary>
    private string MemoryLabelFor(double gb)
    {
        var shown = Fmt.Gb(gb);
        var stops = _perf?.MemoryStops;
        if (stops is not { Count: > 0 }) return _s.Format("Vm_Perf_Gb", shown);
        var stop = stops.OrderBy(s => Math.Abs(s.Bytes / (double)Gb - gb)).First();
        if (stop.FitsModel is null) return _s.Format("Vm_Perf_StopNone", shown);
        return stop.Fit switch
        {
            PerformanceFits.FitsFully => _s.Format("Vm_Perf_StopFull", shown, stop.FitsModel),
            PerformanceFits.CpuOnly => _s.Format("Vm_Perf_StopCpu", shown, stop.FitsModel),
            _ => _s.Format("Vm_Perf_StopPartial", shown, stop.FitsModel),
        };
    }

    private void ShowFit(PerformanceView view)
    {
        FitText = view.Info.Fit switch
        {
            PerformanceFits.FitsFully => _s.Get("Vm_Perf_Fit_Full"),
            PerformanceFits.FitsPartial => _s.Get("Vm_Perf_Fit_Partial"),
            PerformanceFits.CpuOnly => _s.Get("Vm_Perf_Fit_Cpu"),
            PerformanceFits.NeedsSmallerModel => view.SmallerModel is null
                ? _s.Format("Vm_Perf_Fit_LittleMemory", view.FitModel ?? "")
                : _s.Format("Vm_Perf_Fit_Smaller", view.FitModel ?? "", view.SmallerModel),
            PerformanceFits.TooBig => _s.Get("Vm_Perf_Fit_TooBig"),
            _ => "",
        };
        HasDesktopReserveWarning = view.WouldExceedDesktopReserve;
        DesktopReserveWarningText = view.WouldExceedDesktopReserve
            ? _s.Format("Vm_DesktopReserveWarning", Fmt.Bytes(view.DesktopReserveBytes))
            : "";
        RefreshContextCostLabel(view);
    }

    // ---- edits --------------------------------------------------------------------------------

    private void PerformanceEdited(bool toCustom = true)
    {
        if (_perfLoading || _perf is null) return;
        _perfTouched = true;
        if (toCustom && PresetIndex != CustomIndex)
        {
            _perfLoading = true;
            PresetIndex = CustomIndex;
            _perfLoading = false;
        }

        RefreshPerformanceLabels();
        _ = ApplyPerformanceSoonAsync();
    }

    partial void OnMemoryGbChanged(double value) => PerformanceEdited();
    partial void OnGpuMemoryGbChanged(double value) => PerformanceEdited();
    partial void OnCoresValueChanged(double value) => PerformanceEdited();
    partial void OnPriorityIndexChanged(int value) => PerformanceEdited();
    partial void OnContextChoiceIndexChanged(int value) => PerformanceEdited(toCustom: false);
    partial void OnParallelChoiceIndexChanged(int value) => PerformanceEdited(toCustom: false);

    // The ceiling and the ease-off rules are not part of any preset, so they do not switch it to Custom.
    partial void OnCeilingValueChanged(double value) => PerformanceEdited(toCustom: false);
    partial void OnEaseOffFullscreenChanged(bool value) => PerformanceEdited(toCustom: false);
    partial void OnEaseOffBatteryChanged(bool value) => PerformanceEdited(toCustom: false);
    partial void OnEaseOffAppBusyChanged(bool value) => PerformanceEdited(toCustom: false);
    partial void OnBatchPauseOnBatteryChanged(bool value) { if (!_loading) PerformanceEdited(toCustom: false); }
    partial void OnBatchPauseWhenGpuBusyChanged(bool value) { if (!_loading) PerformanceEdited(toCustom: false); }
    partial void OnBatchOvernightOnlyChanged(bool value) { if (!_loading) PerformanceEdited(toCustom: false); }
    partial void OnPauseMediaWhileGamingChanged(bool value) { if (!_loading) PerformanceEdited(toCustom: false); }
    partial void OnBatchOvernightStartHourChanged(int value)
    {
        if (!_loading && value >= 0) PerformanceEdited(toCustom: false);
    }
    partial void OnBatchOvernightEndHourChanged(int value)
    {
        if (!_loading && value >= 0) PerformanceEdited(toCustom: false);
    }
    partial void OnRunOnIndexChanged(int value) => PerformanceEdited();

    partial void OnKeepFreeGbChanged(double value)
    {
        if (_perfLoading || _perf is null) return;
        // The memory range follows: it ends where "always leave free" begins.
        var ram = _perf.RamBytes / (double)Gb;
        _perfLoading = true;
        MemoryMaxGb = Math.Max(MemoryMinGb, ram - value);
        if (MemoryGb > MemoryMaxGb) MemoryGb = MemoryMaxGb;
        _perfLoading = false;
        PerformanceEdited();
    }

    partial void OnPresetIndexChanged(int value)
    {
        if (_perfLoading || _perf is null) return;
        _perfTouched = true;
        if (value is >= QuietIndex and <= FastIndex && _perf.Presets.TryGetValue(PresetNames[value], out var p))
        {
            _perfLoading = true;
            MemoryGb = p.MemoryLimitBytes / (double)Gb;
            CoresValue = p.CpuThreads;
            PriorityIndex = p.Priority == PerformancePriorities.Normal ? 1 : 0;
            RunOnIndex = 0;
            _perfLoading = false;
        }

        RefreshPerformanceLabels();
        _ = ApplyPerformanceSoonAsync();
    }

    /// <summary>Settings for the values on screen: the current ones with only the performance fields replaced.</summary>
    private void WritePerformance(HostSettings s)
    {
        if (!_perfTouched || _perf is null) return;
        var r = _perf.Info.Ranges;
        var compute = ComputeNames[Math.Clamp(RunOnIndex, 0, 2)];
        s.Preset = PresetNames[Math.Clamp(PresetIndex, 0, 3)];
        s.MemoryLimitBytes = BytesFor(MemoryGb, r.MemoryLimitBytes);
        s.KeepFreeBytes = BytesFor(KeepFreeGb, r.KeepFreeBytes);
        s.Compute = compute;
        s.Backend = compute; // the older setting follows, so the two never disagree
        s.GpuMemoryLimitBytes = r.GpuMemoryLimitBytes is { } g ? BytesFor(GpuMemoryGb, g) : null;
        s.CpuThreads = (int)Math.Round(CoresValue);
        s.Priority = PriorityIndex == 1 ? PerformancePriorities.Normal : PerformancePriorities.Low;
        s.CpuCeilingPercent = (int)Math.Clamp(Math.Round(CeilingValue / 5) * 5, 20, 100);
        s.EaseOff = EaseOffFlagsOnScreen();
        s.BatchPauseOnBattery = BatchPauseOnBattery;
        s.BatchPauseWhenGpuBusy = BatchPauseWhenGpuBusy;
        s.BatchOvernightOnly = BatchOvernightOnly;
        s.PauseMediaJobsWhileGaming = PauseMediaWhileGaming;
        s.BatchOvernightStartHour = Math.Clamp(BatchOvernightStartHour, 0, 23);
        s.BatchOvernightEndHour = Math.Clamp(BatchOvernightEndHour, 0, 23);
        s.ContextTokensOverride = ContextOverrideValues[Math.Clamp(ContextChoiceIndex, 0, ContextOverrideValues.Length - 1)];
        s.ParallelSlotsOverride = ParallelOverrideValues[Math.Clamp(ParallelChoiceIndex, 0, ParallelOverrideValues.Length - 1)];
    }

    private List<string> EaseOffFlagsOnScreen()
    {
        var on = new List<string>();
        if (EaseOffFullscreen) on.Add(EaseOffReasons.Fullscreen);
        if (_easeOffGpuBusy) on.Add(EaseOffReasons.GpuBusy);
        if (EaseOffBattery) on.Add(EaseOffReasons.Battery);
        if (EaseOffAppBusy) on.Add(EaseOffReasons.AppBusy);
        return EaseOffReasons.Normalize(on);
    }

    private static long BytesFor(double gb, NumberRange range)
    {
        var bytes = (long)Math.Round(gb * 2) * (Gb / 2);
        return Math.Clamp(bytes, range.Min, range.Max);
    }

    // ---- apply --------------------------------------------------------------------------------

    private async Task ApplyPerformanceSoonAsync()
    {
        var version = Interlocked.Increment(ref _perfVersion);
        var candidate = Build();
        try
        {
            if (PerformanceApplyDelayMs > 0) await Task.Delay(PerformanceApplyDelayMs).ConfigureAwait(false);
            if (version != Volatile.Read(ref _perfVersion)) return; // moved again: the later change wins

            // The fit line first, then the same settings are applied.
            var preview = await _shell.Host.GetPerformanceAsync(candidate).ConfigureAwait(false);
            if (version != Volatile.Read(ref _perfVersion)) return;
            _ui.Post(() => ShowFit(preview));

            var saved = await _shell.Host.SetSettingsAsync(candidate).ConfigureAwait(false);
            if (version != Volatile.Read(ref _perfVersion)) return;
            _ui.Post(() =>
            {
                _current = candidate;
                SayPerformance(ResultText(saved, preview), saved.PerformanceReloaded?.Unloaded.Count > 0 ? MessageWarning : MessageSuccess);
            });
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() => SayPerformance(_s.Get("Vm_SaveFailed"), MessageError));
        }
        catch (HostRequestException ex)
        {
            _ui.Post(() => SayPerformance(ex.Message, MessageError));
        }
    }

    private string ResultText(SettingsSaved saved, PerformanceView preview)
    {
        var model = preview.FitModel ?? _s.Get("Vm_Perf_TheModel");
        if (saved.PerformanceReloaded is { Unloaded.Count: > 0 }) return _s.Format("Vm_Perf_Unloaded", model);
        if (saved.PerformanceReloaded is { Reloaded.Count: > 0 }) return _s.Format("Vm_Perf_Reloading", model);
        return _s.Get("Vm_Perf_Applied");
    }

    private void SayPerformance(string text, int kind)
    {
        PerformanceMessageKind = kind;
        PerformanceMessage = text;
    }

    /// <summary>Puts every performance choice back to the defaults for this PC.</summary>
    [RelayCommand]
    private async Task ResetPerformanceAsync()
    {
        if (_perf is null) return;
        Interlocked.Increment(ref _perfVersion); // drop any pending change
        var defaults = Build();
        defaults.Preset = PerformancePresets.Balanced;
        defaults.MemoryLimitBytes = null;
        defaults.KeepFreeBytes = null;
        defaults.Compute = "auto";
        defaults.Backend = "auto";
        defaults.GpuMemoryLimitBytes = null;
        defaults.CpuThreads = null;
        defaults.Priority = PerformancePriorities.Low;
        defaults.MaxMemoryPercent = 80;
        defaults.CpuCeilingPercent = 100;
        defaults.EaseOff = [.. EaseOffReasons.Defaults];
        defaults.BatchPauseOnBattery = true;
        defaults.BatchPauseWhenGpuBusy = true;
        defaults.BatchOvernightOnly = false;
        defaults.PauseMediaJobsWhileGaming = false;
        defaults.BatchOvernightStartHour = 22;
        defaults.BatchOvernightEndHour = 7;
        defaults.ContextTokensOverride = null;
        defaults.ParallelSlotsOverride = null;
        defaults.AllowSharedMemorySpill = false;
        defaults.SharedMemoryOptInModels = null;
        try
        {
            var saved = await _shell.Host.SetSettingsAsync(defaults).ConfigureAwait(false);
            var view = await _shell.Host.GetPerformanceAsync().ConfigureAwait(false);
            _ui.Post(() =>
            {
                _current = defaults;
                _loading = true;
                BatchPauseOnBattery = true;
                BatchPauseWhenGpuBusy = true;
                BatchOvernightOnly = false;
                PauseMediaWhileGaming = false;
                BatchOvernightStartHour = 22;
                BatchOvernightEndHour = 7;
                _loading = false;
                ShowPerformance(view);
                CaptureAutoBaseline();
                SayPerformance(ResultText(saved, view), MessageSuccess);
            });
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() => SayPerformance(_s.Get("Vm_SaveFailed"), MessageError));
        }
        catch (HostRequestException ex)
        {
            _ui.Post(() => SayPerformance(ex.Message, MessageError));
        }
    }

    /// <summary>Resets context size and parallel slots back to safe auto defaults (32k / 1 slot).</summary>
    [RelayCommand]
    public async Task UseSafeSettingsAsync()
    {
        if (_perf is null) return;
        Interlocked.Increment(ref _perfVersion);
        _perfLoading = true;
        ContextChoiceIndex = 0;
        ParallelChoiceIndex = 0;
        _perfLoading = false;
        var next = Build();
        next.ContextTokensOverride = null;
        next.ParallelSlotsOverride = null;
        try
        {
            var saved = await _shell.Host.SetSettingsAsync(next).ConfigureAwait(false);
            var view = await _shell.Host.GetPerformanceAsync().ConfigureAwait(false);
            _ui.Post(() =>
            {
                _current = next;
                ShowPerformance(view);
                SayPerformance(ResultText(saved, view), MessageSuccess);
            });
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() => SayPerformance(_s.Get("Vm_SaveFailed"), MessageError));
        }
        catch (HostRequestException ex)
        {
            _ui.Post(() => SayPerformance(ex.Message, MessageError));
        }
    }
}
