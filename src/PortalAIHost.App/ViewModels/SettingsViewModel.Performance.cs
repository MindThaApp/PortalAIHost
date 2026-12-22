using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Settings;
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
    private static readonly string[] PriorityNames = [PerformancePriorities.Low, PerformancePriorities.Normal];
    private static readonly int?[] DefaultContextOverrideValues = [null, 8192, 16384, 32768, 65536, 131072, 262144];
    private static readonly int?[] DefaultParallelOverrideValues = [null, 1, 2, 4];

    private enum PerfField
    {
        Preset,
        MemoryLimit,
        KeepFree,
        Compute,
        GpuMemoryLimit,
        CpuThreads,
        Priority,
        CpuCeiling,
        EaseOff,
        ContextTokens,
        ParallelSlots,
        BatchPauseOnBattery,
        BatchPauseWhenGpuBusy,
        BatchOvernightOnly,
        PauseMediaWhileGaming,
        BatchOvernightStartHour,
        BatchOvernightEndHour,
    }

    private sealed class SavedPerformanceState
    {
        public string Preset { get; set; } = PerformancePresets.Balanced;
        public long MemoryLimitBytes { get; set; }
        public long KeepFreeBytes { get; set; }
        public string Compute { get; set; } = "auto";
        public long? GpuMemoryLimitBytes { get; set; }
        public int CpuThreads { get; set; }
        public string Priority { get; set; } = PerformancePriorities.Low;
        public int CpuCeilingPercent { get; set; } = 100;
        public List<string> EaseOff { get; set; } = [.. EaseOffReasons.Defaults];
        public int? ContextTokensOverride { get; set; }
        public int? ParallelSlotsOverride { get; set; }
        public bool BatchPauseOnBattery { get; set; } = true;
        public bool BatchPauseWhenGpuBusy { get; set; } = true;
        public bool BatchOvernightOnly { get; set; }
        public bool PauseMediaWhileGaming { get; set; }
        public int BatchOvernightStartHour { get; set; } = 22;
        public int BatchOvernightEndHour { get; set; } = 7;
    }

    /// <summary>How long the controls rest before the host is asked (milliseconds).</summary>
    public int PerformanceApplyDelayMs { get; set; } = 400;

    private PerformanceView? _perf;
    private bool _perfLoading;
    private int _perfVersion;
    private readonly List<int?> _contextOverrideValues = [.. DefaultContextOverrideValues];
    private readonly List<int?> _parallelOverrideValues = [.. DefaultParallelOverrideValues];
    private readonly HashSet<PerfField> _perfDirty = [];
    private readonly SavedPerformanceState _savedPerf = new();

    public IReadOnlyList<string> PresetChoices { get; private set; } = [];
    public IReadOnlyList<string> RunOnChoices { get; private set; } = [];
    public IReadOnlyList<string> PriorityChoices { get; private set; } = [];
    public ObservableCollection<string> ContextChoices { get; } = [];
    public ObservableCollection<string> ParallelChoices { get; } = [];

    [ObservableProperty] private int _contextChoiceIndex;
    [ObservableProperty] private int _parallelChoiceIndex;
    [ObservableProperty] private string _contextMemoryCostText = "";
    [ObservableProperty] private bool _hasDesktopReserveWarning;
    [ObservableProperty] private string _desktopReserveWarningText = "";

    [ObservableProperty] private bool _performanceAvailable;

    /// <summary>The performance controls only work once the host answered both the performance view and the settings; until then a change would be shown but never saved.</summary>
    public bool PerformanceEnabled => PerformanceAvailable && _settingsLoaded;

    /// <summary>Why the performance controls are disabled right now (null when they are not, or when the host is simply unavailable).</summary>
    public string? PerformanceDisabledReason => PerformanceAvailable && !_settingsLoaded ? _s.Get("Vm_HomeLoading") : null;

    partial void OnPerformanceAvailableChanged(bool value) => RefreshPerformanceEnabled();

    private void RefreshPerformanceEnabled()
    {
        OnPropertyChanged(nameof(PerformanceEnabled));
        OnPropertyChanged(nameof(PerformanceDisabledReason));
    }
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
        ResetContextChoices();
        ResetParallelChoices();
        RefreshPerformanceLabels();
    }

    private void ResetContextChoices()
    {
        _contextOverrideValues.Clear();
        _contextOverrideValues.AddRange(DefaultContextOverrideValues);
        ContextChoices.Clear();
        ContextChoices.Add(_s.Get("Vm_Perf_Ctx_Auto"));
        ContextChoices.Add(_s.Format("Vm_Perf_Ctx_Tokens", "8k", "8,192"));
        ContextChoices.Add(_s.Format("Vm_Perf_Ctx_Tokens", "16k", "16,384"));
        ContextChoices.Add(_s.Format("Vm_Perf_Ctx_Tokens", "32k", "32,768"));
        ContextChoices.Add(_s.Format("Vm_Perf_Ctx_Tokens", "64k", "65,536"));
        ContextChoices.Add(_s.Format("Vm_Perf_Ctx_Tokens", "128k", "131,072"));
        ContextChoices.Add(_s.Format("Vm_Perf_Ctx_Tokens", "256k", "262,144"));
    }

    private void ResetParallelChoices()
    {
        _parallelOverrideValues.Clear();
        _parallelOverrideValues.AddRange(DefaultParallelOverrideValues);
        ParallelChoices.Clear();
        ParallelChoices.Add(_s.Get("Vm_Perf_Par_Auto"));
        ParallelChoices.Add(_s.Format("Vm_Perf_Par_Slots", 1));
        ParallelChoices.Add(_s.Format("Vm_Perf_Par_Slots", 2));
        ParallelChoices.Add(_s.Format("Vm_Perf_Par_Slots", 4));
    }

    private void SyncBatchPerformanceBaseline(HostSettings s)
    {
        _savedPerf.BatchPauseOnBattery = s.BatchPauseOnBattery;
        _savedPerf.BatchPauseWhenGpuBusy = s.BatchPauseWhenGpuBusy;
        _savedPerf.BatchOvernightOnly = s.BatchOvernightOnly;
        _savedPerf.PauseMediaWhileGaming = s.PauseMediaJobsWhileGaming;
        _savedPerf.BatchOvernightStartHour = Math.Clamp(s.BatchOvernightStartHour, 0, 23);
        _savedPerf.BatchOvernightEndHour = Math.Clamp(s.BatchOvernightEndHour, 0, 23);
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
        PresetIndex = Array.IndexOf(PresetNames, (info.Preset ?? "").ToLowerInvariant());
        RunOnIndex = Array.IndexOf(ComputeNames, (info.Compute ?? "").ToLowerInvariant());
        PriorityIndex = Array.IndexOf(PriorityNames, (info.Priority ?? "").ToLowerInvariant());
        CeilingValue = Math.Clamp(info.CpuCeilingPercent, 20, 100);
        EaseOffFullscreen = info.EaseOff.Contains(EaseOffReasons.Fullscreen);
        EaseOffBattery = info.EaseOff.Contains(EaseOffReasons.Battery);
        EaseOffAppBusy = info.EaseOff.Contains(EaseOffReasons.AppBusy);
        _easeOffGpuBusy = info.EaseOff.Contains(EaseOffReasons.GpuBusy);

        ResetContextChoices();
        var ctxResolution = SettingsSelectionPolicy.ResolveNullableIntChoiceIndex(info.ContextTokensOverride, _contextOverrideValues);
        if (ctxResolution.AddedCustom && info.ContextTokensOverride is { } customCtx)
        {
            ContextChoices.Add(_s.Format("Vm_Perf_Ctx_Tokens", _s.Get("Vm_Perf_Custom"), customCtx.ToString("N0")));
        }

        ContextChoiceIndex = ctxResolution.SelectedIndex;

        ResetParallelChoices();
        var parResolution = SettingsSelectionPolicy.ResolveNullableIntChoiceIndex(info.ParallelSlotsOverride, _parallelOverrideValues);
        if (parResolution.AddedCustom && info.ParallelSlotsOverride is { } customPar)
        {
            ParallelChoices.Add($"{_s.Get("Vm_Perf_Custom")} ({customPar})");
        }

        ParallelChoiceIndex = parResolution.SelectedIndex;

        _savedPerf.Preset = info.Preset ?? "";
        _savedPerf.MemoryLimitBytes = BytesFor(MemoryGb, r.MemoryLimitBytes);
        _savedPerf.KeepFreeBytes = BytesFor(KeepFreeGb, r.KeepFreeBytes);
        _savedPerf.Compute = info.Compute ?? "";
        _savedPerf.GpuMemoryLimitBytes = r.GpuMemoryLimitBytes is { } gpuRange ? BytesFor(GpuMemoryGb, gpuRange) : null;
        _savedPerf.CpuThreads = (int)Math.Round(CoresValue);
        _savedPerf.Priority = info.Priority ?? "";
        _savedPerf.CpuCeilingPercent = (int)Math.Clamp(Math.Round(CeilingValue / 5) * 5, 20, 100);
        _savedPerf.EaseOff = EaseOffFlagsOnScreen();
        _savedPerf.ContextTokensOverride = info.ContextTokensOverride;
        _savedPerf.ParallelSlotsOverride = info.ParallelSlotsOverride;
        _perfDirty.Clear();

        RunOnEnabled = r.GpuAvailable;
        HasGpuBusyNote = info.GpuPressure?.State == GpuPressureStates.Busy;
        GpuNote = r.GpuAvailable ? "" : view.GpuUnavailableReason ?? _s.Get("Vm_Perf_NoGpu");
        PerformanceAvailable = true;
        _perfLoading = false;
        RefreshPerformanceLabels();
        ShowFit(view);
    }

    // ---- visual first: labels follow the controls at once -------------------------------------

    private void RefreshPerformanceLabels()
    {
        PresetHelp = PresetIndex >= 0 && PresetIndex < PresetNames.Length
            ? _s.Get("Vm_Perf_Help_" + PresetNames[PresetIndex])
            : "";
        var memGb = double.IsFinite(MemoryGb) ? MemoryGb : _savedPerf.MemoryLimitBytes / (double)Gb;
        var freeGb = double.IsFinite(KeepFreeGb) ? KeepFreeGb : _savedPerf.KeepFreeBytes / (double)Gb;
        var gpuGb = double.IsFinite(GpuMemoryGb) ? GpuMemoryGb : (_savedPerf.GpuMemoryLimitBytes ?? 0) / (double)Gb;
        var cores = double.IsFinite(CoresValue) ? CoresValue : _savedPerf.CpuThreads;
        var ceiling = double.IsFinite(CeilingValue) ? CeilingValue : _savedPerf.CpuCeilingPercent;

        MemoryLabel = MemoryLabelFor(memGb);
        MemoryRangeText = _perf is null ? "" : _s.Format("Vm_Perf_MemoryRange", Fmt.Gb(MemoryMinGb), Fmt.Gb(MemoryMaxGb));
        KeepFreeLabel = _s.Format("Vm_Perf_Gb", Fmt.Gb(freeGb));
        GpuMemoryLabel = _s.Format("Vm_Perf_Gb", Fmt.Gb(gpuGb));
        CoresLabel = _s.Format("Vm_Perf_Cores", (int)Math.Round(cores), _perf?.LogicalCores ?? (int)CoresMax + 1);
        RunOnHelp = RunOnIndex >= 0 && RunOnIndex < ComputeNames.Length
            ? _s.Get("Vm_Perf_RunHelp_" + ComputeNames[RunOnIndex])
            : "";
        PriorityHelp = PriorityIndex switch
        {
            0 => _s.Get("Vm_Perf_PrioHelp_Low"),
            1 => _s.Get("Vm_Perf_PrioHelp_Normal"),
            _ => "",
        };
        CeilingLabel = ceiling >= 100 ? _s.Get("Vm_Perf_CeilingNone") : _s.Format("Vm_Perf_Percent", (int)Math.Round(ceiling));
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
        var ctx = ContextChoiceIndex >= 0 && ContextChoiceIndex < _contextOverrideValues.Count
            ? _contextOverrideValues[ContextChoiceIndex]
            : _savedPerf.ContextTokensOverride;
        var slots = ParallelChoiceIndex >= 0 && ParallelChoiceIndex < _parallelOverrideValues.Count
            ? _parallelOverrideValues[ParallelChoiceIndex]
            : _savedPerf.ParallelSlotsOverride;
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

    private bool IsPerfReady => _perf is not null && _settingsLoaded && !_loading && !_perfLoading;

    private void CommitPerformanceEdit(bool toCustom = true)
    {
        if (toCustom)
        {
            _savedPerf.Preset = PerformancePresets.Custom;
            _perfDirty.Add(PerfField.Preset);
            if (PresetIndex != CustomIndex)
            {
                _perfLoading = true;
                PresetIndex = CustomIndex;
                _perfLoading = false;
            }
        }

        RefreshPerformanceLabels();
        _ = ApplyPerformanceSoonAsync();
    }

    partial void OnMemoryGbChanged(double value)
    {
        if (!IsPerfReady) return;
        var decision = SettingsSelectionPolicy.DecideFiniteLongChange(
            IsPerfReady,
            _savedPerf.MemoryLimitBytes,
            value,
            v => BytesFor(v, _perf!.Info.Ranges.MemoryLimitBytes));
        if (!decision.ShouldWrite) return;
        _savedPerf.MemoryLimitBytes = decision.ValueToWrite;
        _perfDirty.Add(PerfField.MemoryLimit);
        CommitPerformanceEdit();
    }

    partial void OnGpuMemoryGbChanged(double value)
    {
        if (!IsPerfReady || _perf!.Info.Ranges.GpuMemoryLimitBytes is not { } g) return;
        var decision = SettingsSelectionPolicy.DecideFiniteLongChange(
            IsPerfReady,
            _savedPerf.GpuMemoryLimitBytes ?? g.Max,
            value,
            v => BytesFor(v, g));
        if (!decision.ShouldWrite) return;
        _savedPerf.GpuMemoryLimitBytes = decision.ValueToWrite;
        _perfDirty.Add(PerfField.GpuMemoryLimit);
        CommitPerformanceEdit();
    }

    partial void OnCoresValueChanged(double value)
    {
        var decision = SettingsSelectionPolicy.DecideFiniteLongChange(
            IsPerfReady,
            _savedPerf.CpuThreads,
            value,
            v => (long)Math.Round(v));
        if (!decision.ShouldWrite) return;
        _savedPerf.CpuThreads = (int)decision.ValueToWrite;
        _perfDirty.Add(PerfField.CpuThreads);
        CommitPerformanceEdit();
    }

    partial void OnPriorityIndexChanged(int value)
    {
        var decision = SettingsSelectionPolicy.DecideStringChoiceChange(
            IsPerfReady,
            _savedPerf.Priority,
            PerformancePriorities.Low,
            value,
            PriorityNames);
        if (!decision.ShouldWrite) return;
        _savedPerf.Priority = decision.ValueToWrite;
        _perfDirty.Add(PerfField.Priority);
        CommitPerformanceEdit();
    }

    partial void OnContextChoiceIndexChanged(int value)
    {
        var decision = SettingsSelectionPolicy.DecideNullableIntChoiceChange(
            IsPerfReady,
            _savedPerf.ContextTokensOverride,
            value,
            _contextOverrideValues);
        if (!decision.ShouldWrite) return;
        _savedPerf.ContextTokensOverride = decision.ValueToWrite;
        _perfDirty.Add(PerfField.ContextTokens);
        CommitPerformanceEdit(toCustom: false);
    }

    partial void OnParallelChoiceIndexChanged(int value)
    {
        var decision = SettingsSelectionPolicy.DecideNullableIntChoiceChange(
            IsPerfReady,
            _savedPerf.ParallelSlotsOverride,
            value,
            _parallelOverrideValues);
        if (!decision.ShouldWrite) return;
        _savedPerf.ParallelSlotsOverride = decision.ValueToWrite;
        _perfDirty.Add(PerfField.ParallelSlots);
        CommitPerformanceEdit(toCustom: false);
    }

    // The ceiling and the ease-off rules are not part of any preset, so they do not switch it to Custom.
    partial void OnCeilingValueChanged(double value)
    {
        var decision = SettingsSelectionPolicy.DecideFiniteLongChange(
            IsPerfReady,
            _savedPerf.CpuCeilingPercent,
            value,
            v => (long)Math.Clamp(Math.Round(v / 5) * 5, 20, 100));
        if (!decision.ShouldWrite) return;
        _savedPerf.CpuCeilingPercent = (int)decision.ValueToWrite;
        _perfDirty.Add(PerfField.CpuCeiling);
        CommitPerformanceEdit(toCustom: false);
    }

    partial void OnEaseOffFullscreenChanged(bool value) => UpdateEaseOff(EaseOffReasons.Fullscreen, value);
    partial void OnEaseOffBatteryChanged(bool value) => UpdateEaseOff(EaseOffReasons.Battery, value);
    partial void OnEaseOffAppBusyChanged(bool value) => UpdateEaseOff(EaseOffReasons.AppBusy, value);

    private void UpdateEaseOff(string reason, bool enabled)
    {
        var current = _savedPerf.EaseOff.Contains(reason);
        var decision = SettingsSelectionPolicy.DecideBoolChange(IsPerfReady, current, enabled);
        if (!decision.ShouldWrite) return;
        _savedPerf.EaseOff = EaseOffFlagsOnScreen();
        _perfDirty.Add(PerfField.EaseOff);
        CommitPerformanceEdit(toCustom: false);
    }

    partial void OnBatchPauseOnBatteryChanged(bool value)
    {
        var decision = SettingsSelectionPolicy.DecideBoolChange(IsPerfReady, _savedPerf.BatchPauseOnBattery, value);
        if (!decision.ShouldWrite) return;
        _savedPerf.BatchPauseOnBattery = decision.ValueToWrite;
        _perfDirty.Add(PerfField.BatchPauseOnBattery);
        CommitPerformanceEdit(toCustom: false);
    }

    partial void OnBatchPauseWhenGpuBusyChanged(bool value)
    {
        var decision = SettingsSelectionPolicy.DecideBoolChange(IsPerfReady, _savedPerf.BatchPauseWhenGpuBusy, value);
        if (!decision.ShouldWrite) return;
        _savedPerf.BatchPauseWhenGpuBusy = decision.ValueToWrite;
        _perfDirty.Add(PerfField.BatchPauseWhenGpuBusy);
        CommitPerformanceEdit(toCustom: false);
    }

    partial void OnBatchOvernightOnlyChanged(bool value)
    {
        var decision = SettingsSelectionPolicy.DecideBoolChange(IsPerfReady, _savedPerf.BatchOvernightOnly, value);
        if (!decision.ShouldWrite) return;
        _savedPerf.BatchOvernightOnly = decision.ValueToWrite;
        _perfDirty.Add(PerfField.BatchOvernightOnly);
        CommitPerformanceEdit(toCustom: false);
    }

    partial void OnPauseMediaWhileGamingChanged(bool value)
    {
        var decision = SettingsSelectionPolicy.DecideBoolChange(IsPerfReady, _savedPerf.PauseMediaWhileGaming, value);
        if (!decision.ShouldWrite) return;
        _savedPerf.PauseMediaWhileGaming = decision.ValueToWrite;
        _perfDirty.Add(PerfField.PauseMediaWhileGaming);
        CommitPerformanceEdit(toCustom: false);
    }

    partial void OnBatchOvernightStartHourChanged(int value)
    {
        var decision = SettingsSelectionPolicy.DecideBoundedIntChange(IsPerfReady, _savedPerf.BatchOvernightStartHour, value, 0, 23);
        if (!decision.ShouldWrite) return;
        _savedPerf.BatchOvernightStartHour = decision.ValueToWrite;
        _perfDirty.Add(PerfField.BatchOvernightStartHour);
        CommitPerformanceEdit(toCustom: false);
    }

    partial void OnBatchOvernightEndHourChanged(int value)
    {
        var decision = SettingsSelectionPolicy.DecideBoundedIntChange(IsPerfReady, _savedPerf.BatchOvernightEndHour, value, 0, 23);
        if (!decision.ShouldWrite) return;
        _savedPerf.BatchOvernightEndHour = decision.ValueToWrite;
        _perfDirty.Add(PerfField.BatchOvernightEndHour);
        CommitPerformanceEdit(toCustom: false);
    }

    partial void OnRunOnIndexChanged(int value)
    {
        var decision = SettingsSelectionPolicy.DecideStringChoiceChange(
            IsPerfReady,
            _savedPerf.Compute,
            "auto",
            value,
            ComputeNames);
        if (!decision.ShouldWrite) return;
        _savedPerf.Compute = decision.ValueToWrite;
        _perfDirty.Add(PerfField.Compute);
        CommitPerformanceEdit();
    }

    partial void OnKeepFreeGbChanged(double value)
    {
        if (!IsPerfReady) return;
        var decision = SettingsSelectionPolicy.DecideFiniteLongChange(
            IsPerfReady,
            _savedPerf.KeepFreeBytes,
            value,
            v => BytesFor(v, _perf!.Info.Ranges.KeepFreeBytes));
        if (!decision.ShouldWrite) return;
        _savedPerf.KeepFreeBytes = decision.ValueToWrite;
        _perfDirty.Add(PerfField.KeepFree);

        // The memory range follows: it ends where "always leave free" begins.
        var ram = _perf!.RamBytes / (double)Gb;
        _perfLoading = true;
        MemoryMaxGb = Math.Max(MemoryMinGb, ram - value);
        if (MemoryGb > MemoryMaxGb)
        {
            MemoryGb = MemoryMaxGb;
            _savedPerf.MemoryLimitBytes = BytesFor(MemoryGb, _perf.Info.Ranges.MemoryLimitBytes);
            _perfDirty.Add(PerfField.MemoryLimit);
        }
        _perfLoading = false;
        CommitPerformanceEdit();
    }

    partial void OnPresetIndexChanged(int value)
    {
        var decision = SettingsSelectionPolicy.DecidePerformancePresetChange(IsPerfReady, _savedPerf.Preset, value, PresetNames);
        if (!decision.ShouldWrite) return;

        _savedPerf.Preset = decision.ValueToWrite;
        _perfDirty.Add(PerfField.Preset);
        if (value is >= QuietIndex and <= FastIndex && _perf!.Presets.TryGetValue(decision.ValueToWrite, out var p))
        {
            _perfLoading = true;
            MemoryGb = p.MemoryLimitBytes / (double)Gb;
            CoresValue = p.CpuThreads;
            PriorityIndex = p.Priority == PerformancePriorities.Normal ? 1 : 0;
            RunOnIndex = 0;
            _perfLoading = false;

            var r = _perf.Info.Ranges;
            _savedPerf.MemoryLimitBytes = BytesFor(MemoryGb, r.MemoryLimitBytes);
            _savedPerf.CpuThreads = (int)Math.Round(CoresValue);
            _savedPerf.Priority = PriorityNames[PriorityIndex];
            _savedPerf.Compute = ComputeNames[0];
            _perfDirty.Add(PerfField.MemoryLimit);
            _perfDirty.Add(PerfField.CpuThreads);
            _perfDirty.Add(PerfField.Priority);
            _perfDirty.Add(PerfField.Compute);
        }

        RefreshPerformanceLabels();
        _ = ApplyPerformanceSoonAsync();
    }

    /// <summary>Settings for the values on screen: the current ones with only the changed performance fields replaced.</summary>
    private void WritePerformance(HostSettings s)
    {
        if (_perfDirty.Count == 0 || _perf is null) return;
        if (_perfDirty.Contains(PerfField.Preset)) s.Preset = _savedPerf.Preset;
        if (_perfDirty.Contains(PerfField.MemoryLimit)) s.MemoryLimitBytes = _savedPerf.MemoryLimitBytes;
        if (_perfDirty.Contains(PerfField.KeepFree)) s.KeepFreeBytes = _savedPerf.KeepFreeBytes;
        if (_perfDirty.Contains(PerfField.Compute))
        {
            s.Compute = _savedPerf.Compute;
            s.Backend = _savedPerf.Compute; // the older setting follows, so the two never disagree
        }
        if (_perfDirty.Contains(PerfField.GpuMemoryLimit)) s.GpuMemoryLimitBytes = _savedPerf.GpuMemoryLimitBytes;
        if (_perfDirty.Contains(PerfField.CpuThreads)) s.CpuThreads = _savedPerf.CpuThreads;
        if (_perfDirty.Contains(PerfField.Priority)) s.Priority = _savedPerf.Priority;
        if (_perfDirty.Contains(PerfField.CpuCeiling)) s.CpuCeilingPercent = _savedPerf.CpuCeilingPercent;
        if (_perfDirty.Contains(PerfField.EaseOff)) s.EaseOff = [.. _savedPerf.EaseOff];
        if (_perfDirty.Contains(PerfField.BatchPauseOnBattery)) s.BatchPauseOnBattery = _savedPerf.BatchPauseOnBattery;
        if (_perfDirty.Contains(PerfField.BatchPauseWhenGpuBusy)) s.BatchPauseWhenGpuBusy = _savedPerf.BatchPauseWhenGpuBusy;
        if (_perfDirty.Contains(PerfField.BatchOvernightOnly)) s.BatchOvernightOnly = _savedPerf.BatchOvernightOnly;
        if (_perfDirty.Contains(PerfField.PauseMediaWhileGaming)) s.PauseMediaJobsWhileGaming = _savedPerf.PauseMediaWhileGaming;
        if (_perfDirty.Contains(PerfField.BatchOvernightStartHour)) s.BatchOvernightStartHour = _savedPerf.BatchOvernightStartHour;
        if (_perfDirty.Contains(PerfField.BatchOvernightEndHour)) s.BatchOvernightEndHour = _savedPerf.BatchOvernightEndHour;
        if (_perfDirty.Contains(PerfField.ContextTokens)) s.ContextTokensOverride = _savedPerf.ContextTokensOverride;
        if (_perfDirty.Contains(PerfField.ParallelSlots)) s.ParallelSlotsOverride = _savedPerf.ParallelSlotsOverride;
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

    private sealed record SaveCandidate(
        long Version,
        HostSettings Settings,
        IReadOnlySet<PerfField> CarriedPerfFields,
        SavedPerformanceState PerfSnapshot);

    private SaveCandidate CaptureSaveCandidate(string? folder = null) =>
        new(
            Interlocked.Increment(ref _saveVersion),
            Build(folder),
            new HashSet<PerfField>(_perfDirty),
            CloneSavedPerf(_savedPerf));

    private void AdoptSaveCandidate(SaveCandidate candidate)
    {
        _current = candidate.Settings;
        foreach (var field in candidate.CarriedPerfFields)
        {
            if (PerfFieldMatches(field, _savedPerf, candidate.PerfSnapshot))
            {
                _perfDirty.Remove(field);
            }
        }
    }

    private Task<T> OnUiAsync<T>(Func<T> func)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ui.Post(() =>
        {
            try { tcs.TrySetResult(func()); }
            catch (Exception ex) { tcs.TrySetException(ex); }
        });
        return tcs.Task;
    }

    private static SavedPerformanceState CloneSavedPerf(SavedPerformanceState s) => new()
    {
        Preset = s.Preset,
        MemoryLimitBytes = s.MemoryLimitBytes,
        KeepFreeBytes = s.KeepFreeBytes,
        Compute = s.Compute,
        GpuMemoryLimitBytes = s.GpuMemoryLimitBytes,
        CpuThreads = s.CpuThreads,
        Priority = s.Priority,
        CpuCeilingPercent = s.CpuCeilingPercent,
        EaseOff = [.. s.EaseOff],
        ContextTokensOverride = s.ContextTokensOverride,
        ParallelSlotsOverride = s.ParallelSlotsOverride,
        BatchPauseOnBattery = s.BatchPauseOnBattery,
        BatchPauseWhenGpuBusy = s.BatchPauseWhenGpuBusy,
        BatchOvernightOnly = s.BatchOvernightOnly,
        PauseMediaWhileGaming = s.PauseMediaWhileGaming,
        BatchOvernightStartHour = s.BatchOvernightStartHour,
        BatchOvernightEndHour = s.BatchOvernightEndHour,
    };

    private static bool PerfFieldMatches(PerfField field, SavedPerformanceState current, SavedPerformanceState snapshot) => field switch
    {
        PerfField.Preset => string.Equals(current.Preset, snapshot.Preset, StringComparison.OrdinalIgnoreCase),
        PerfField.MemoryLimit => current.MemoryLimitBytes == snapshot.MemoryLimitBytes,
        PerfField.KeepFree => current.KeepFreeBytes == snapshot.KeepFreeBytes,
        PerfField.Compute => string.Equals(current.Compute, snapshot.Compute, StringComparison.OrdinalIgnoreCase),
        PerfField.GpuMemoryLimit => current.GpuMemoryLimitBytes == snapshot.GpuMemoryLimitBytes,
        PerfField.CpuThreads => current.CpuThreads == snapshot.CpuThreads,
        PerfField.Priority => string.Equals(current.Priority, snapshot.Priority, StringComparison.OrdinalIgnoreCase),
        PerfField.CpuCeiling => current.CpuCeilingPercent == snapshot.CpuCeilingPercent,
        PerfField.EaseOff => current.EaseOff.SequenceEqual(snapshot.EaseOff, StringComparer.Ordinal),
        PerfField.ContextTokens => current.ContextTokensOverride == snapshot.ContextTokensOverride,
        PerfField.ParallelSlots => current.ParallelSlotsOverride == snapshot.ParallelSlotsOverride,
        PerfField.BatchPauseOnBattery => current.BatchPauseOnBattery == snapshot.BatchPauseOnBattery,
        PerfField.BatchPauseWhenGpuBusy => current.BatchPauseWhenGpuBusy == snapshot.BatchPauseWhenGpuBusy,
        PerfField.BatchOvernightOnly => current.BatchOvernightOnly == snapshot.BatchOvernightOnly,
        PerfField.PauseMediaWhileGaming => current.PauseMediaWhileGaming == snapshot.PauseMediaWhileGaming,
        PerfField.BatchOvernightStartHour => current.BatchOvernightStartHour == snapshot.BatchOvernightStartHour,
        PerfField.BatchOvernightEndHour => current.BatchOvernightEndHour == snapshot.BatchOvernightEndHour,
        _ => false,
    };

    private async Task ApplyPerformanceSoonAsync()
    {
        var perfVersion = Interlocked.Increment(ref _perfVersion);
        SaveCandidate? candidate = PerformanceApplyDelayMs <= 0 ? CaptureSaveCandidate() : null;
        try
        {
            if (PerformanceApplyDelayMs > 0)
            {
                await Task.Delay(PerformanceApplyDelayMs).ConfigureAwait(false);
                if (perfVersion != Volatile.Read(ref _perfVersion)) return; // moved again: the later change wins
                candidate = await OnUiAsync(() => perfVersion == Volatile.Read(ref _perfVersion) ? CaptureSaveCandidate() : null).ConfigureAwait(false);
            }

            if (candidate is null || perfVersion != Volatile.Read(ref _perfVersion)) return;

            // The fit line first, then the same settings are applied.
            var preview = await _shell.Host.GetPerformanceAsync(candidate.Settings).ConfigureAwait(false);
            if (perfVersion != Volatile.Read(ref _perfVersion)) return;
            _ui.Post(() =>
            {
                if (candidate.Version == Volatile.Read(ref _saveVersion))
                {
                    ShowFit(preview);
                }
            });

            var saved = await _shell.Host.SetSettingsAsync(candidate.Settings).ConfigureAwait(false);
            if (perfVersion != Volatile.Read(ref _perfVersion)) return;
            _ui.Post(() =>
            {
                if (candidate.Version != Volatile.Read(ref _saveVersion)) return;
                AdoptSaveCandidate(candidate);
                SayPerformance(ResultText(saved, preview), saved.PerformanceReloaded?.Unloaded.Count > 0 ? MessageWarning : MessageSuccess);
            });
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() =>
            {
                if (candidate is not null && candidate.Version != Volatile.Read(ref _saveVersion)) return;
                SayPerformance(_s.Get("Vm_SaveFailed"), MessageError);
            });
        }
        catch (HostRequestException ex)
        {
            _ui.Post(() =>
            {
                if (candidate is not null && candidate.Version != Volatile.Read(ref _saveVersion)) return;
                SayPerformance(ex.Message, MessageError);
            });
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
        var saveVersion = Interlocked.Increment(ref _saveVersion);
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
                if (saveVersion != Volatile.Read(ref _saveVersion)) return;
                _current = defaults;
                _perfDirty.Clear();
                SyncBatchPerformanceBaseline(defaults);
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
            _ui.Post(() =>
            {
                if (saveVersion != Volatile.Read(ref _saveVersion)) return;
                SayPerformance(_s.Get("Vm_SaveFailed"), MessageError);
            });
        }
        catch (HostRequestException ex)
        {
            _ui.Post(() =>
            {
                if (saveVersion != Volatile.Read(ref _saveVersion)) return;
                SayPerformance(ex.Message, MessageError);
            });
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
        _savedPerf.ContextTokensOverride = null;
        _savedPerf.ParallelSlotsOverride = null;
        _perfDirty.Add(PerfField.ContextTokens);
        _perfDirty.Add(PerfField.ParallelSlots);
        var candidate = CaptureSaveCandidate();
        var next = candidate.Settings;
        try
        {
            var saved = await _shell.Host.SetSettingsAsync(next).ConfigureAwait(false);
            var view = await _shell.Host.GetPerformanceAsync().ConfigureAwait(false);
            _ui.Post(() =>
            {
                if (candidate.Version != Volatile.Read(ref _saveVersion)) return;
                AdoptSaveCandidate(candidate);
                ShowPerformance(view);
                SayPerformance(ResultText(saved, view), MessageSuccess);
            });
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() =>
            {
                if (candidate.Version != Volatile.Read(ref _saveVersion)) return;
                SayPerformance(_s.Get("Vm_SaveFailed"), MessageError);
            });
        }
        catch (HostRequestException ex)
        {
            _ui.Post(() =>
            {
                if (candidate.Version != Volatile.Read(ref _saveVersion)) return;
                SayPerformance(ex.Message, MessageError);
            });
        }
    }
}
