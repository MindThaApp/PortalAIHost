using CommunityToolkit.Mvvm.Input;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>One setting on a topic page: which property holds it, the text that names it, and whether it has its default value now.</summary>
/// <param name="Property">The view-model property the page binds to.</param>
/// <param name="LabelUid">The resource name of the control (its Header, Content or Text names the setting in the list).</param>
/// <param name="IsDefault">True when the value already is the default.</param>
public sealed record RestoreItem(string Property, string LabelUid, bool IsDefault);

/// <summary>
/// Settings > "Restore defaults" for one topic page. It reads what differs from the defaults (so the question can list
/// it), then puts every setting of that page back through the same paths the controls use. It changes Host settings only:
/// no model, file, pairing or key is deleted or moved.
/// </summary>
public sealed partial class SettingsViewModel
{
    /// <summary>The topic pages that have a Restore defaults button. Tool access and Works with keep their own on/off grants.</summary>
    public static readonly string[] RestorablePages =
        [SettingsSections.Ai, SettingsSections.Speed, SettingsSections.Models, SettingsSections.Devices, SettingsSections.Look, SettingsSections.Privacy];

    /// <summary>Every setting on the page, each with its default check. A new setting on a page must be added here (a test checks it).</summary>
    public IReadOnlyList<RestoreItem> InspectRestore(string page)
    {
        switch (page)
        {
            case SettingsSections.Ai:
                var ai = new List<RestoreItem>
                {
                    new(nameof(StartWithWindows), "SettingsStartWithWindows", !StartWithWindows),
                    new(nameof(IdleIndex), "SettingsIdle", IdleIndex == TenMinutesIndex),
                    new(nameof(NotifyDownloads), "SettingsNotifyDownloads", NotifyDownloads),
                    new(nameof(NotifyApprovals), "SettingsNotifyApprovals", NotifyApprovals),
                    new(nameof(NotifyProblems), "SettingsNotifyProblems", NotifyProblems),
                    new(nameof(NotifyDevices), "SettingsNotifyDevices", NotifyDevices),
                };
                // The home PC choices only mean something once a PC is paired; until then they are not offered.
                var paired = HomePaired;
                ai.Add(new(nameof(ModeIndex), "SettingsHomeMode", !paired || ModeIndex == ModeThisPc));
                ai.Add(new(nameof(FallbackIndex), "SettingsHomeFallback", !paired || FallbackIndex == 0));
                ai.Add(new(nameof(RelayModeIndex), "SettingsHomeRelayMode", !paired || RelayModeIndex == 0));
                ai.Add(new(nameof(UseRelay), "SettingsHomeUseRelay", !paired || !UseRelay));
                return ai;

            case SettingsSections.Speed:
                var s = Build();
                return
                [
                    new(nameof(PresetIndex), "SettingsPreset", string.Equals(s.Preset ?? PerformancePresets.Balanced, PerformancePresets.Balanced, StringComparison.OrdinalIgnoreCase)),
                    new(nameof(MemoryGb), "SettingsMemory", IsAutomatic(s.MemoryLimitBytes, MemoryGb, _autoMemoryGb)),
                    new(nameof(KeepFreeGb), "SettingsKeepFree", IsAutomatic(s.KeepFreeBytes, KeepFreeGb, _autoKeepFreeGb)),
                    new(nameof(RunOnIndex), "SettingsRunOn", string.Equals(s.Compute ?? "auto", "auto", StringComparison.OrdinalIgnoreCase)),
                    new(nameof(GpuMemoryGb), "SettingsGpuMemory", IsAutomatic(s.GpuMemoryLimitBytes, GpuMemoryGb, _autoGpuMemoryGb)),
                    new(nameof(CoresValue), "SettingsCores", IsAutomatic(s.CpuThreads, CoresValue, _autoCores)),
                    new(nameof(PriorityIndex), "SettingsPriority", string.Equals(s.Priority ?? PerformancePriorities.Low, PerformancePriorities.Low, StringComparison.OrdinalIgnoreCase)),
                    new(nameof(CeilingValue), "SettingsCeiling", s.CpuCeilingPercent >= 100),
                    new(nameof(EaseOffFullscreen), "SettingsEaseOffHeader", EaseOffIsDefault(s)),
                    new(nameof(EaseOffBattery), "SettingsEaseOffHeader", EaseOffIsDefault(s)),
                    new(nameof(EaseOffAppBusy), "SettingsEaseOffHeader", EaseOffIsDefault(s)),
                    new(nameof(BatchPauseOnBattery), "SettingsBatchHeader", s.BatchPauseOnBattery),
                    new(nameof(BatchPauseWhenGpuBusy), "SettingsBatchHeader", s.BatchPauseWhenGpuBusy),
                    new(nameof(BatchOvernightOnly), "SettingsBatchHeader", !s.BatchOvernightOnly),
                    new(nameof(PauseMediaWhileGaming), "SettingsGamingPause", !s.PauseMediaJobsWhileGaming),
                    new(nameof(BatchOvernightStartHour), "SettingsBatchHeader", s.BatchOvernightStartHour == 22),
                    new(nameof(BatchOvernightEndHour), "SettingsBatchHeader", s.BatchOvernightEndHour == 7),
                    new(nameof(ChatBackendIndex), "SettingsChatBackend", ChatBackendIndex == 0),
                    new(nameof(GenerationBackendIndex), "SettingsGenerationBackend", GenerationBackendIndex == 0),
                    new(nameof(ContextChoiceIndex), "SettingsContextLength", s.ContextTokensOverride is null),
                    new(nameof(ParallelChoiceIndex), "SettingsParallelRequests", s.ParallelSlotsOverride is null),
                    new(nameof(LlamaVisionEnabled), "SettingsLlamaVision", LlamaVisionEnabled),
                    new(nameof(LlamaToolsGrammarEnabled), "SettingsLlamaToolsGrammar", LlamaToolsGrammarEnabled),
                    new(nameof(LlamaEmbeddingsRerankEnabled), "SettingsLlamaEmbeddingsRerank", LlamaEmbeddingsRerankEnabled),
                    new(nameof(LlamaRouterModeEnabled), "SettingsLlamaRouterMode", !LlamaRouterModeEnabled),
                    new(nameof(LlamaSpeculativeEnabled), "SettingsLlamaSpeculative", !LlamaSpeculativeEnabled),
                    new(nameof(DraftModelIndex), "SettingsLlamaDraftModel", DraftModelIndex == 0),
                ];

            case SettingsSections.Models:
                return
                [
                    new(nameof(ModelsFolder), "SettingsFolder", string.IsNullOrEmpty(_current.ModelsFolder) && ModelsFolder.Length == 0),
                    new(nameof(MediaEncoderIndex), "SettingsMediaHeader", MediaEncoderIndex == 0),
                    new(nameof(MediaCodecIndex), "SettingsMediaHeader", MediaCodecIndex == 0),
                    new(nameof(MediaPresetIndex), "SettingsMediaHeader", MediaPresetIndex == 1),
                    new(nameof(MediaRateModeIndex), "SettingsMediaHeader", MediaRateModeIndex == 0),
                    new(nameof(MediaQualityValue), "SettingsMediaHeader", Math.Abs(MediaQualityValue - 75) < 0.5),
                    new(nameof(MediaBitrateKbps), "SettingsMediaHeader", Math.Abs(MediaBitrateKbps - 12000) < 0.5),
                ];

            case SettingsSections.Devices:
                return
                [
                    new(nameof(RemoteEnabled), "SettingsRemoteEnabled", !RemoteEnabled),
                    new(nameof(RemoteRelay), "SettingsRemoteRelay", RemoteRelay),
                    new(nameof(RelayAdmission), "SettingsRelayAdmission", !RelayAdmission),
                    new(nameof(AllowReplaceModels), "SettingsAllowReplace", !AllowReplaceModels),
                ];

            case SettingsSections.Look:
                var d = AppearancePrefs.Default;
                return
                [
                    new(nameof(ThemeIndex), "SettingsTheme", ThemeIndex == (int)d.Theme),
                    new(nameof(MaterialIndex), "SettingsMaterial", MaterialIndex == (int)d.Material),
                    new(nameof(CornersIndex), "SettingsCorners", CornersIndex == (int)d.Corners),
                    new(nameof(DensityIndex), "SettingsDensity", DensityIndex == (int)d.Density),
                    new(nameof(TextIndex), "SettingsTextSize", TextIndex == d.TextStep),
                    new(nameof(MotionIndex), "SettingsMotion", MotionIndex == (int)d.Motion),
                ];

            case SettingsSections.Privacy:
                return [new(nameof(SendCrashReports), "SettingsCrashReports", SendCrashReports && !CrashReportsReadFailed)];

            default:
                return [];
        }
    }

    // What the sliders show when the host works the value out itself ("automatic"). Moving another control writes every
    // slider value down, so a value that still equals the automatic one counts as the default.
    private double? _autoMemoryGb, _autoKeepFreeGb, _autoGpuMemoryGb, _autoCores;

    private void CaptureAutoBaseline()
    {
        _autoMemoryGb = _current.MemoryLimitBytes is null ? MemoryGb : null;
        _autoKeepFreeGb = _current.KeepFreeBytes is null ? KeepFreeGb : null;
        _autoGpuMemoryGb = _current.GpuMemoryLimitBytes is null ? GpuMemoryGb : null;
        _autoCores = _current.CpuThreads is null ? CoresValue : null;
    }

    private static bool IsAutomatic(object? stored, double shown, double? baseline) =>
        stored is null || (baseline is { } b && Math.Abs(shown - b) < 0.26);

    private static bool EaseOffIsDefault(HostSettings s) =>
        EaseOffReasons.Normalize(s.EaseOff ?? []).Order().SequenceEqual(EaseOffReasons.Normalize([.. EaseOffReasons.Defaults]).Order());

    /// <summary>The names of the settings on the page that are not at their default, once each, in page order.</summary>
    public IReadOnlyList<string> ChangedFromDefault(string page) =>
        [.. InspectRestore(page).Where(i => !i.IsDefault).Select(i => i.LabelUid).Distinct().Select(NameOf)];

    private string NameOf(string uid)
    {
        foreach (var part in new[] { "Header", "Content", "Text" })
        {
            var text = _s.Get(uid + "/" + part);
            if (text.Length > 0 && text != uid + "/" + part) return text;
        }

        return uid;
    }

    /// <summary>Asks first (listing what will change), then puts every setting of the page back to its default.</summary>
    [RelayCommand]
    private async Task RestorePageAsync(string? page)
    {
        if (page is null || !RestorablePages.Contains(page)) return;
        var changed = ChangedFromDefault(page);
        if (changed.Count == 0)
        {
            Say(_s.Get("Vm_RestoreNothing"), MessageSuccess);
            return;
        }

        var list = string.Join("\n", changed.Select(n => "\u2022 " + n));
        var ok = await _dialogs.ConfirmAsync(_s.Get("Vm_RestoreTitle"), _s.Format("Vm_RestoreBody", list), _s.Get("Vm_RestoreConfirm"), _s.Get("Vm_Cancel"));
        if (!ok) return;
        await RestorePageNowAsync(page);
        Say(_s.Get("Vm_RestoreDone"), MessageSuccess);
    }

    /// <summary>Puts the page's settings back to their defaults without asking.</summary>
    public async Task RestorePageNowAsync(string page)
    {
        switch (page)
        {
            case SettingsSections.Ai:
                ResetGeneral();
                ResetNotifications();
                if (HomePaired)
                {
                    UseRelay = false;
                    RelayModeIndex = 0;
                    FallbackIndex = 0;
                    ModeIndex = ModeThisPc;
                }

                break;
            case SettingsSections.Speed:
                await ResetPerformanceAsync();
                if (ChatBackendIndex != 0 || GenerationBackendIndex != 0)
                {
                    ChatBackendIndex = 0;
                    GenerationBackendIndex = 0;
                }

                await ResetLlamaFeaturesAsync();
                break;
            case SettingsSections.Models:
                await ResetFolderAsync();
                await ResetMediaAsync();
                break;
            case SettingsSections.Devices:
                _loading = true;
                RemoteEnabled = false;
                RemoteRelay = true;
                RelayAdmission = false;
                AllowReplaceModels = false;
                _loading = false;
                await SetRemoteEnabledAsync();
                break;
            case SettingsSections.Look:
                ResetAppearance();
                break;
            case SettingsSections.Privacy:
                ResetPrivacy();
                break;
        }
    }
}
