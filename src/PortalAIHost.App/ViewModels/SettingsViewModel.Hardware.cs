using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Settings;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>One detected graphics card shown in Settings > Hardware.</summary>
public sealed record GpuRow(string Name, string Detail, string Vendor);

/// <summary>One downloadable engine flavour shown in Settings > Hardware > Engine downloads.</summary>
public sealed record EngineFlavourRow(
    string Id,
    string DisplayName,
    string StatusText,
    string ActionLabel,
    string ActionGlyph,
    string ActionTooltip,
    string ActionAutomation,
    bool CanAct,
    bool Downloading,
    double ProgressPercent,
    bool Installed,
    bool RequiresNotice,
    string? NoticeTitle);

/// <summary>
/// Settings > Hardware (detected cards, per-engine backend overrides, Smart App Control status, NVIDIA CUDA offer,
/// Engine downloads list) and Settings > Media (probed encoders, codec, preset, quality/bitrate).
/// </summary>
public sealed partial class SettingsViewModel
{
    private static readonly string[] EngineBackendValues = ["auto", "cuda", "vulkan", "cpu"];
    private static readonly string[] MediaCodecValues = [EncodeValues.H264, EncodeValues.Hevc, EncodeValues.Av1, EncodeValues.Vp9];
    private static readonly string[] MediaPresetValues = [EncodeValues.Fast, EncodeValues.Balanced, EncodeValues.Best];
    private static readonly string[] MediaModeValues = [EncodeValues.Quality, EncodeValues.Bitrate];

    private bool _hwLoading;
    private bool _hwTouched;
    private bool _hardwareLoaded;
    private bool _hardwareHostUnreachable;
    private bool _hardwareLoadFailed;
    private bool _hasNvidiaCudaOffer;
    private bool _mediaLoading;
    private bool _mediaLoaded;
    private readonly HashSet<MediaField> _mediaDirty = [];
    private MediaEncodePreferences _savedMedia = new();
    private bool _nvidiaOfferDismissed;
    private HardwareView? _hardware;
    private readonly List<string> _encoderIds = [EncodeValues.Auto];

    private enum MediaField { Encoder, Codec, Preset, Mode, Quality, BitrateKbps }

    public IReadOnlyList<string> EngineBackendChoices { get; private set; } = [];
    public IReadOnlyList<string> MediaCodecChoices { get; private set; } = [];
    public IReadOnlyList<string> MediaPresetChoices { get; private set; } = [];
    public IReadOnlyList<string> MediaModeChoices { get; private set; } = [];

    public ObservableCollection<GpuRow> DetectedGpus { get; } = [];
    public ObservableCollection<EngineFlavourRow> EngineFlavours { get; } = [];
    public ObservableCollection<string> MediaEncoderChoices { get; } = [];

    [ObservableProperty]
    private HardwareReadinessStatus _hardwareStatus = HardwareReadinessStateModel.Evaluate(
        hostUnreachable: false,
        checking: false,
        loadFailed: false,
        hardwareLoaded: false,
        settingsLoaded: false,
        detectedGpuCount: 0,
        hasNvidiaCudaOffer: false,
        mediaMissing: false);

    [ObservableProperty] private bool _hardwareAvailable;
    [ObservableProperty] private bool _hardwareControlsEnabled;
    [ObservableProperty] private bool _canCheckHardware;
    [ObservableProperty] private string? _hardwareDisabledReason;
    [ObservableProperty] private bool _llamaFeaturesEnabled;
    [ObservableProperty] private string? _mediaDisabledReason;
    [ObservableProperty] private bool _checkingHardware;
    [ObservableProperty] private bool _hasDetectedGpus;
    [ObservableProperty] private bool _noDetectedGpus;
    [ObservableProperty] private bool _hasEngineFlavours;
    [ObservableProperty] private bool _nvidiaOfferOpen;
    [ObservableProperty] private string _nvidiaOfferMessage = "";
    [ObservableProperty] private bool _smartAppControlBlocked;
    [ObservableProperty] private string _smartAppControlMessage = "";
    [ObservableProperty] private int _chatBackendIndex;
    [ObservableProperty] private int _generationBackendIndex;
    [ObservableProperty] private string _hardwareMessage = "";
    [ObservableProperty] private bool _hasHardwareMessage;

    [ObservableProperty] private bool _mediaAvailable;

    /// <summary>True when the host found no video tools on this PC (for example on an Arm PC): the card says so instead of showing dead controls.</summary>
    [ObservableProperty] private bool _mediaMissing;
    [ObservableProperty] private int _mediaEncoderIndex;
    [ObservableProperty] private int _mediaCodecIndex;
    [ObservableProperty] private int _mediaPresetIndex = 1;
    [ObservableProperty] private int _mediaRateModeIndex;
    [ObservableProperty] private double _mediaQualityValue = 75;
    [ObservableProperty] private string _mediaQualityLabel = "75";
    [ObservableProperty] private double _mediaBitrateKbps = 12000;
    [ObservableProperty] private string _mediaBitrateLabel = "12,000 kbps";
    [ObservableProperty] private bool _mediaQualityVisible = true;
    [ObservableProperty] private bool _mediaBitrateVisible;

    partial void OnHardwareMessageChanged(string value) => HasHardwareMessage = value.Length > 0;

    private void InitHardwareAndMedia()
    {
        EngineBackendChoices = Names("Vm_Hw_Backend_", "Auto", "Cuda", "Vulkan", "Cpu");
        MediaCodecChoices = Names("Vm_Media_Codec_", "H264", "Hevc", "Av1", "Vp9");
        MediaPresetChoices = Names("Vm_Media_Preset_", "Fast", "Balanced", "Best");
        MediaModeChoices = Names("Vm_Media_Mode_", "Quality", "Bitrate");
        MediaEncoderChoices.Clear();
        MediaEncoderChoices.Add(_s.Get("Vm_Media_Encoder_Auto"));
        RefreshMediaLabels();
        RefreshHardwareReadiness();
    }

    private void RefreshHardwareReadiness()
    {
        var status = HardwareReadinessStateModel.Evaluate(
            hostUnreachable: _hardwareHostUnreachable,
            checking: CheckingHardware,
            loadFailed: _hardwareLoadFailed,
            hardwareLoaded: _hardwareLoaded,
            settingsLoaded: _settingsLoaded,
            detectedGpuCount: DetectedGpus.Count,
            hasNvidiaCudaOffer: _hasNvidiaCudaOffer,
            mediaMissing: MediaMissing);

        HardwareStatus = status;
        HardwareAvailable = _hardwareLoaded && !_hardwareHostUnreachable && !_hardwareLoadFailed;
        HardwareControlsEnabled = status.HardwareControlsEnabled;
        CanCheckHardware = status.CanCheckAgain;
        LlamaFeaturesEnabled = status.LlamaFeaturesEnabled;
        HasDetectedGpus = status.ShowDetectedGpus;
        NoDetectedGpus = status.ShowNoGpuMessage;
        NvidiaOfferOpen = status.ShowNvidiaOffer;
        MediaAvailable = status.MediaControlsEnabled;
        HardwareDisabledReason = string.IsNullOrEmpty(status.HardwareDisabledReasonKey)
            ? null
            : _s.Get(status.HardwareDisabledReasonKey);
        MediaDisabledReason = string.IsNullOrEmpty(status.MediaControlsDisabledReasonKey)
            ? null
            : (status.MediaControlsDisabledReasonKey == "SettingsMediaUnavailable"
                ? _s.Get("SettingsMediaUnavailable/Text")
                : _s.Get(status.MediaControlsDisabledReasonKey));
    }

    private async Task LoadHardwareAsync(HostSettings settings, bool reprobe = false, IReadOnlyList<CatalogueModelSummary>? catalogModels = null)
    {
        _ui.Post(() =>
        {
            _hardwareHostUnreachable = false;
            _hardwareLoadFailed = false;
            CheckingHardware = true;
            RefreshHardwareReadiness();
        });

        try
        {
            var view = await _shell.Host.GetHardwareAsync(reprobe).ConfigureAwait(false);
            _ui.Post(() => ApplyHardwareView(view, settings, catalogModels));
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() =>
            {
                _hardwareLoaded = false;
                _hardwareHostUnreachable = true;
                _hardwareLoadFailed = false;
                CheckingHardware = false;
                MediaMissing = false;
                RefreshHardwareReadiness();
            });
        }
        catch (HostRequestException ex)
        {
            _ui.Post(() =>
            {
                _hardwareLoaded = false;
                _hardwareHostUnreachable = false;
                _hardwareLoadFailed = true;
                CheckingHardware = false;
                MediaMissing = false;
                HardwareMessage = ex.Message;
                RefreshHardwareReadiness();
            });
        }
    }

    private void ApplyHardwareView(HardwareView view, HostSettings settings, IReadOnlyList<CatalogueModelSummary>? catalogModels = null)
    {
        _hwLoading = true;
        _mediaLoading = true;
        _hardware = view;

        DetectedGpus.Clear();
        foreach (var g in view.Gpus)
        {
            var vram = GpuMemorySummaryFormatter.FormatDetail(_s, g.IsUnifiedMemory, g.VramBytes, g.DedicatedVramBytes, g.DedicatedVramFreeBytes, g.SharedVramBytes);
            var detail = string.IsNullOrWhiteSpace(g.Driver)
                ? vram
                : _s.Format("Vm_Hw_GpuDetail", vram, g.Driver);
            DetectedGpus.Add(new GpuRow(g.Name, detail, g.Vendor));
        }

        HasDetectedGpus = DetectedGpus.Count > 0;
        NoDetectedGpus = !HasDetectedGpus;

        SmartAppControlBlocked = !string.IsNullOrWhiteSpace(view.BlockedByWindowsReason)
            || string.Equals(view.SmartAppControlState, "enforced", StringComparison.OrdinalIgnoreCase);
        SmartAppControlMessage = SmartAppControlBlocked
            ? (string.IsNullOrWhiteSpace(view.BlockedByWindowsReason)
                ? _s.Get("Vm_Hw_SacBlocked")
                : view.BlockedByWindowsReason)
            : "";

        var hasNvidia = view.Gpus.Any(g => string.Equals(g.Vendor, "nvidia", StringComparison.OrdinalIgnoreCase));
        var hasCudaActive = view.Flavours.Any(f =>
            (f.Installed || f.Downloading) && f.Id.Contains("cuda", StringComparison.OrdinalIgnoreCase));
        _hasNvidiaCudaOffer = (view.NvidiaCudaOffer || hasNvidia)
            && !hasCudaActive
            && !SmartAppControlBlocked
            && !_nvidiaOfferDismissed;
        NvidiaOfferMessage = _hasNvidiaCudaOffer ? _s.Get("Vm_Hw_NvidiaOffer") : "";

        RebuildFlavourRows(view.Flavours);

        ChatBackendIndex = Math.Max(0, Array.IndexOf(EngineBackendValues, (settings.ChatBackend ?? "auto").ToLowerInvariant()));
        GenerationBackendIndex = Math.Max(0, Array.IndexOf(EngineBackendValues, (settings.GenerationBackend ?? "auto").ToLowerInvariant()));

        // Media encoders list
        _encoderIds.Clear();
        _encoderIds.Add(EncodeValues.Auto);
        MediaEncoderChoices.Clear();
        MediaEncoderChoices.Add(_s.Get("Vm_Media_Encoder_Auto"));
        foreach (var enc in view.Encoders.Data)
        {
            _encoderIds.Add(enc.Id);
            var label = string.IsNullOrWhiteSpace(enc.Vendor) ? enc.Id : $"{enc.Id} ({enc.Vendor})";
            MediaEncoderChoices.Add(label);
        }

        var media = settings.Media ?? new MediaEncodePreferences();
        var encResolution = SettingsSelectionPolicy.ResolveCustomStringChoice(
            media.Encoder,
            _encoderIds,
            StringComparison.OrdinalIgnoreCase);
        if (encResolution.AddedCustom && !string.IsNullOrWhiteSpace(media.Encoder))
        {
            MediaEncoderChoices.Add($"{media.Encoder} ({_s.Get("Vm_Perf_Custom")})");
        }

        MediaEncoderIndex = encResolution.SelectedIndex;
        MediaCodecIndex = Array.IndexOf(MediaCodecValues, (media.Codec ?? EncodeValues.H264).ToLowerInvariant());
        MediaPresetIndex = Array.IndexOf(MediaPresetValues, (media.Preset ?? EncodeValues.Balanced).ToLowerInvariant());
        MediaRateModeIndex = Array.IndexOf(MediaModeValues, (media.Mode ?? EncodeValues.Quality).ToLowerInvariant());
        MediaQualityValue = Math.Clamp(media.Quality, 1, 100);
        MediaBitrateKbps = Math.Clamp(media.BitrateKbps, 500, EncodeValues.MaxKbps);

        _hardwareLoaded = true;
        _hardwareHostUnreachable = false;
        _hardwareLoadFailed = false;
        MediaMissing = view.Encoders.Data.Count == 0;
        CheckingHardware = false;
        _hwTouched = false;
        _savedMedia = CloneMedia(media);
        _mediaDirty.Clear();
        _mediaLoaded = true;
        _hwLoading = false;
        _mediaLoading = false;
        RefreshMediaLabels();
        ApplyLlamaFeatures(settings, view.LlamaFeatures, catalogModels);
        RefreshHardwareReadiness();
    }

    private void RebuildFlavourRows(IReadOnlyList<EngineFlavourStatus> flavours)
    {
        EngineFlavours.Clear();
        foreach (var f in flavours)
        {
            string status;
            string actionLabel;
            string actionGlyph;
            bool canAct;
            if (f.BlockedByWindows)
            {
                status = _s.Get("Vm_Hw_Flavour_Blocked");
                actionLabel = _s.Get("Vm_Hw_Flavour_Download");
                actionGlyph = "\uE896";
                canAct = false;
            }
            else if (f.Downloading)
            {
                var pct = (int)Math.Clamp(Math.Round(f.Progress * 100), 0, 100);
                status = _s.Format("Vm_Hw_Flavour_Downloading", pct);
                actionLabel = _s.Get("Vm_Hw_Flavour_Cancel");
                actionGlyph = "\uE711";
                canAct = true;
            }
            else if (f.Installed)
            {
                status = _s.Get("Vm_Hw_Flavour_Installed");
                actionLabel = _s.Get("Vm_Hw_Flavour_Remove");
                actionGlyph = "\uE74D";
                canAct = true;
            }
            else if (!f.Available)
            {
                status = string.IsNullOrWhiteSpace(f.UnavailableReason)
                    ? _s.Get("Vm_Hw_Flavour_Unavailable")
                    : f.UnavailableReason;
                actionLabel = _s.Get("Vm_Hw_Flavour_Download");
                actionGlyph = "\uE896";
                canAct = false;
            }
            else
            {
                status = _s.Get("Vm_Hw_Flavour_NotInstalled");
                actionLabel = _s.Get("Vm_Hw_Flavour_Download");
                actionGlyph = "\uE896";
                canAct = true;
            }

            var parts = new List<string>();
            if (f.SizeBytes > 0)
            {
                parts.Add(_s.Format("Vm_Hw_Flavour_Size", Fmt.Bytes(f.SizeBytes)));
            }
            if (!string.IsNullOrWhiteSpace(f.Licence))
            {
                parts.Add(_s.Format("Vm_Hw_Flavour_Licence", f.Licence));
            }
            if (!string.IsNullOrWhiteSpace(f.MinDriver))
            {
                parts.Add(_s.Format("Vm_Hw_Flavour_MinDriver", f.MinDriver));
            }
            if (f.BlockedByWindows)
            {
                parts.Add(_s.Get("Vm_Hw_SacBlocked"));
            }
            else if (!f.Available && !string.IsNullOrWhiteSpace(f.UnavailableReason))
            {
                parts.Add(f.UnavailableReason);
            }

            var tooltip = parts.Count > 0 ? string.Join(" · ", parts) : status;
            var autoName = _s.Format("Vm_Hw_Flavour_ActionAuto", actionLabel, f.DisplayName);
            EngineFlavours.Add(new EngineFlavourRow(
                f.Id,
                f.DisplayName,
                status,
                actionLabel,
                actionGlyph,
                tooltip,
                autoName,
                canAct,
                f.Downloading,
                Math.Clamp(f.Progress * 100, 0, 100),
                f.Installed,
                !f.Installed && !f.Downloading && !string.IsNullOrWhiteSpace(f.Notice),
                f.Notice));
        }

        HasEngineFlavours = EngineFlavours.Count > 0;
    }

    [RelayCommand]
    private async Task CheckHardwareAsync()
    {
        HardwareMessage = "";
        await LoadHardwareAsync(_current, reprobe: true).ConfigureAwait(false);
    }

    [RelayCommand]
    private void DismissNvidiaOffer()
    {
        _nvidiaOfferDismissed = true;
        _hasNvidiaCudaOffer = false;
        RefreshHardwareReadiness();
    }

    [RelayCommand]
    private async Task DownloadNvidiaCudaAsync()
    {
        var target = _hardware?.Flavours.FirstOrDefault(f =>
            f.Id.Contains("cuda", StringComparison.OrdinalIgnoreCase) && !f.Installed && !f.BlockedByWindows);
        var id = target?.Id ?? "llama-cuda12";
        await ActOnFlavourAsync(id).ConfigureAwait(false);
    }

    [RelayCommand]
    private async Task ActOnFlavourAsync(string? flavourId)
    {
        if (string.IsNullOrWhiteSpace(flavourId)) return;
        var row = EngineFlavours.FirstOrDefault(r => string.Equals(r.Id, flavourId, StringComparison.Ordinal));
        try
        {
            if (row is { Downloading: true })
            {
                await _shell.Host.CancelFlavourDownloadAsync(flavourId).ConfigureAwait(false);
            }
            else if (row is { Installed: true })
            {
                var ok = await _dialogs.ConfirmAsync(
                    _s.Get("Vm_Hw_RemoveTitle"),
                    _s.Format("Vm_Hw_RemoveBody", row.DisplayName),
                    _s.Get("Vm_Hw_Flavour_Remove"),
                    _s.Get("Vm_Cancel")).ConfigureAwait(false);
                if (!ok) return;
                await _shell.Host.RemoveFlavourAsync(flavourId).ConfigureAwait(false);
            }
            else
            {
                if (row is { RequiresNotice: true } || flavourId.Contains("cuda", StringComparison.OrdinalIgnoreCase))
                {
                    var ok = await _dialogs.ConfirmAsync(
                        _s.Get("Vm_Hw_CudaNoticeTitle"),
                        _s.Get("Vm_Hw_CudaNoticeBody"),
                        _s.Get("Vm_Hw_Flavour_Download"),
                        _s.Get("Vm_Cancel")).ConfigureAwait(false);
                    if (!ok) return;
                }

                await _shell.Host.StartFlavourDownloadAsync(flavourId).ConfigureAwait(false);
                _ui.Post(() =>
                {
                    _hasNvidiaCudaOffer = false;
                    RefreshHardwareReadiness();
                });
            }

            await LoadHardwareAsync(_current).ConfigureAwait(false);
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() => HardwareMessage = _s.Get("Vm_SaveFailed"));
        }
        catch (HostRequestException ex)
        {
            _ui.Post(() => HardwareMessage = ex.Message);
        }
    }

    partial void OnChatBackendIndexChanged(int value)
    {
        if (_hwLoading || value < 0) return;
        _hwTouched = true;
        _ = SaveAsync();
    }

    partial void OnGenerationBackendIndexChanged(int value)
    {
        if (_hwLoading || value < 0) return;
        _hwTouched = true;
        _ = SaveAsync();
    }

    private bool IsMediaReady => _settingsLoaded && _mediaLoaded && !_mediaLoading && !_loading;

    partial void OnMediaEncoderIndexChanged(int value)
    {
        var decision = SettingsSelectionPolicy.DecideStringChoiceChange(IsMediaReady, _savedMedia.Encoder, EncodeValues.Auto, value, _encoderIds);
        if (!decision.ShouldWrite) return;
        _savedMedia.Encoder = decision.ValueToWrite;
        _mediaDirty.Add(MediaField.Encoder);
        _ = SaveAsync();
    }

    partial void OnMediaCodecIndexChanged(int value)
    {
        var decision = SettingsSelectionPolicy.DecideStringChoiceChange(IsMediaReady, _savedMedia.Codec, EncodeValues.H264, value, MediaCodecValues);
        if (!decision.ShouldWrite) return;
        _savedMedia.Codec = decision.ValueToWrite;
        _mediaDirty.Add(MediaField.Codec);
        _ = SaveAsync();
    }

    partial void OnMediaPresetIndexChanged(int value)
    {
        var decision = SettingsSelectionPolicy.DecideStringChoiceChange(IsMediaReady, _savedMedia.Preset, EncodeValues.Balanced, value, MediaPresetValues);
        if (!decision.ShouldWrite) return;
        _savedMedia.Preset = decision.ValueToWrite;
        _mediaDirty.Add(MediaField.Preset);
        _ = SaveAsync();
    }

    partial void OnMediaRateModeIndexChanged(int value)
    {
        if (value >= 0 && value < MediaModeValues.Length)
        {
            RefreshMediaLabels();
        }

        var decision = SettingsSelectionPolicy.DecideStringChoiceChange(IsMediaReady, _savedMedia.Mode, EncodeValues.Quality, value, MediaModeValues);
        if (!decision.ShouldWrite) return;
        _savedMedia.Mode = decision.ValueToWrite;
        _mediaDirty.Add(MediaField.Mode);
        _ = SaveAsync();
    }

    partial void OnMediaQualityValueChanged(double value)
    {
        if (double.IsFinite(value))
        {
            RefreshMediaLabels();
        }

        var decision = SettingsSelectionPolicy.DecideMediaQualityChange(IsMediaReady, _savedMedia.Quality, value);
        if (!decision.ShouldWrite) return;
        _savedMedia.Quality = decision.ValueToWrite;
        _mediaDirty.Add(MediaField.Quality);
        _ = SaveAsync();
    }

    partial void OnMediaBitrateKbpsChanged(double value)
    {
        RefreshMediaLabels();
        var decision = SettingsSelectionPolicy.DecideMediaBitrateChange(IsMediaReady, _savedMedia.BitrateKbps, value, EncodeValues.MaxKbps);
        if (!decision.ShouldWrite) return;
        _savedMedia.BitrateKbps = decision.ValueToWrite;
        _mediaDirty.Add(MediaField.BitrateKbps);
        _ = SaveAsync();
    }

    private int SafeBitrateKbps(double value)
    {
        var fallback = Math.Clamp(_savedMedia.BitrateKbps, 500, EncodeValues.MaxKbps);
        return double.IsFinite(value)
            ? (int)Math.Round(Math.Clamp(value, 500, EncodeValues.MaxKbps))
            : fallback;
    }

    private void RefreshMediaLabels()
    {
        MediaQualityVisible = MediaRateModeIndex == 0;
        MediaBitrateVisible = MediaRateModeIndex == 1;
        var q = double.IsFinite(MediaQualityValue) ? MediaQualityValue : _savedMedia.Quality;
        MediaQualityLabel = ((int)Math.Round(Math.Clamp(q, 1, 100))).ToString(CultureInfo.InvariantCulture);
        MediaBitrateLabel = _s.Format("Vm_Media_BitrateValue", SafeBitrateKbps(MediaBitrateKbps));
    }

    /// <summary>Restores the Media encoding defaults (Auto encoder, H.264, Balanced, Quality 75).</summary>
    [RelayCommand]
    private async Task ResetMediaAsync()
    {
        _mediaLoading = true;
        MediaEncoderIndex = 0;
        MediaCodecIndex = 0;
        MediaPresetIndex = 1;
        MediaRateModeIndex = 0;
        MediaQualityValue = 75;
        MediaBitrateKbps = 12000;
        _mediaLoading = false;
        _savedMedia = new MediaEncodePreferences();
        _mediaDirty.UnionWith(Enum.GetValues<MediaField>());
        RefreshMediaLabels();
        await SaveAsync().ConfigureAwait(false);
    }

    private static MediaEncodePreferences CloneMedia(MediaEncodePreferences? source)
    {
        var cur = source ?? new MediaEncodePreferences();
        return new MediaEncodePreferences
        {
            Encoder = cur.Encoder,
            Codec = cur.Codec,
            Preset = cur.Preset,
            Mode = cur.Mode,
            Quality = cur.Quality,
            BitrateKbps = cur.BitrateKbps,
        };
    }

    private void WriteHardwareAndMedia(HostSettings next)
    {
        if (_hwTouched)
        {
            next.ChatBackend = EngineBackendValues[Math.Clamp(ChatBackendIndex, 0, EngineBackendValues.Length - 1)];
            next.GenerationBackend = EngineBackendValues[Math.Clamp(GenerationBackendIndex, 0, EngineBackendValues.Length - 1)];
        }
        else
        {
            next.ChatBackend = _current.ChatBackend;
            next.GenerationBackend = _current.GenerationBackend;
        }

        var result = CloneMedia(_current.Media);
        if (_mediaDirty.Contains(MediaField.Encoder)) result.Encoder = _savedMedia.Encoder;
        if (_mediaDirty.Contains(MediaField.Codec)) result.Codec = _savedMedia.Codec;
        if (_mediaDirty.Contains(MediaField.Preset)) result.Preset = _savedMedia.Preset;
        if (_mediaDirty.Contains(MediaField.Mode)) result.Mode = _savedMedia.Mode;
        if (_mediaDirty.Contains(MediaField.Quality)) result.Quality = _savedMedia.Quality;
        if (_mediaDirty.Contains(MediaField.BitrateKbps)) result.BitrateKbps = _savedMedia.BitrateKbps;
        next.Media = result;
    }
}
