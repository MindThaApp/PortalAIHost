using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Planning;
using Portal.AiHost.Core.Store;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>One model in the list, with its download progress.</summary>
public sealed partial class ModelRowViewModel : ObservableObject
{
    private readonly ModelsViewModel _owner;
    private readonly IStrings _s;
    private readonly long _freeDiskBytes;

    public ModelRowViewModel(ModelsViewModel owner, IStrings strings, CatalogueModelSummary m, bool existingCopy, long freeDiskBytes = -1, bool isStoreBuild = false, bool lightningEnabled = false)
    {
        _owner = owner;
        _s = strings;
        _freeDiskBytes = freeDiskBytes;
        Id = m.Id;
        Kind = m.Kind;
        Category = ModelCategories.Resolve(m.Category, m.Kind);
        ComingSoon = m.ComingSoon;
        ReadOnlyDiscovery = m.ReadOnlyDiscovery;
        BaseModelFamily = m.BaseModelFamily;
        CommercialOk = m.CommercialOk;
        var baseFamilyForPreset = m.Kind is ModelKinds.Image or ModelKinds.Video
            ? LoraBaseFamilies.Normalize(m.BaseModelFamily, m.Id + " " + m.DisplayName)
            : null;
        if (baseFamilyForPreset is not null && LightningPresets.TryGet(baseFamilyForPreset, out var preset, isStoreBuild) && preset is not null)
        {
            SupportsLightningPreset = true;
            LightningPreset = preset;
            LightningPresetLabel = strings.Get("Vm_FastLightningLabel");
            LightningPresetTooltip = strings.Format("Vm_FastLightningTip", preset.Steps, preset.CfgScale.ToString("0.#", CultureInfo.InvariantCulture));
            LightningPresetAutoName = strings.Format("Vm_FastLightningAuto", m.DisplayName);
            _lightningPresetEnabled = lightningEnabled;
        }
        VramText = VramLine(strings, m);
        NeedsHighVram = m.MinVramGb is >= 12;
        VramHintText = NeedsHighVram ? strings.Get("Vm_VramNeeds12Plus") : "";
        Name = m.DisplayName;
        SizeBytes = m.SizeBytes;
        SplitPartCount = m.SplitPartCount;
        MissingParts = m.MissingParts ?? [];
        HasMissingParts = MissingParts.Count > 0;
        MissingPartsText = HasMissingParts
            ? strings.Format("Vm_PartsMissing", string.Join(", ", MissingParts), SplitPartCount > 0 ? SplitPartCount : MissingParts[^1])
            : "";
        RequiredDiskBytes = m.SizeBytes > 0 ? m.SizeBytes + (long)(m.SizeBytes * 0.02) + (2L << 30) : 0;
        SizeText = m.SplitPartCount > 1
            ? strings.Format("Vm_SplitPartsSize", m.SplitPartCount, Fmt.Bytes(m.SizeBytes))
            : Fmt.Bytes(m.SizeBytes);
        var stars = Fmt.StarScale(m.Quality);
        QualityScore = m.Quality;
        QualityText = Fmt.Stars(stars);
        QualityName = strings.Format("Vm_QualityName", Math.Round(stars, 1));
        Reason = m.StoreFolder is { } oldFolder ? strings.Format("Vm_OldFolderRow", Fmt.PrivatePath(oldFolder))
            : m.ReadOnlyDiscovery && m.BaseModelFamily is { Length: > 0 } fam ? strings.Format("Vm_LoraFamilyLine", LoraBaseFamilies.DisplayName(fam))
            : m.ReadOnlyDiscovery ? strings.Get("Vm_LoraDiscoveredReason")
            : m.UserAdded ? strings.Get("Vm_UserAddedReason") : m.Reason ?? "";
        Recommended = m.Recommended;
        Installed = m.Installed;
        Active = m.Active;
        FitsThisPc = m.FitsThisPc;
        FitLevel = m.FitsThisPcLevel ?? FitLevels.Unknown;
        FitReason = m.FitsThisPcReason;
        UsesSharedMemory = m.UsesSharedMemory;
        SharedSpillBytes = m.SharedSpillBytes;
        var memStatus = owner.CurrentMemoryStatus;
        if (m.UsesSharedMemory || m.SharedSpillBytes > 0)
        {
            var isUnified = memStatus?.IsUnifiedMemory ?? true;
            var spillGuidance = SpillSpeedModel.Evaluate(isUnified,
                memStatus?.UmaSpillSlowdownFactor ?? SpillSpeedModel.DefaultMeasuredUmaSlowdownFactor,
                m.SharedSpillBytes > 0 ? m.SharedSpillBytes : 1L << 30);
            SharedMemoryWarningText = _s.Get("Vm_UsesSharedMemoryWarning");
            FitBadgeTooltip = m.SharedSpillBytes > 0
                ? spillGuidance.BadgeTooltip
                : SharedMemoryWarningText;
        }
        else
        {
            SharedMemoryWarningText = "";
            FitBadgeTooltip = "";
        }
        ExistingCopy = existingCopy;
        UserAdded = m.UserAdded;
        StoreFolder = m.StoreFolder;
        FilePath = m.FilePath;
        LocationText = m.FilePath is { Length: > 0 } fp ? Fmt.PrivatePath(Path.GetDirectoryName(fp) ?? fp) : "";
        State = m.Installed ? "done" : m.DownloadState ?? "none";
        QueuePosition = m.QueuePosition;
        DownloadError = m.DownloadError;
        SpeedBytesPerSecond = m.SpeedBytesPerSecond;
        EtaSeconds = m.EtaSeconds;
        BytesDone = m.Installed ? 0 : m.BytesDone;
        if (!m.Installed && m.DownloadState is not null && m.SizeBytes > 0)
        {
            Percent = 100.0 * m.BytesDone / m.SizeBytes;
            ProgressText = m.DownloadState == "paused" ? _s.Format("Vm_Paused", (int)Percent)
                : m.DownloadState == "failed" ? _s.Format("Vm_DownloadFailed", m.DownloadError ?? "")
                : m.DownloadState == "queued" ? _s.Get("Vm_Queued")
                : "";
        }

        LastUsedText = !m.Installed || m.StoreFolder is not null ? ""
            : m.LastUsedAt is { } t ? AgoText(t, _owner.Now()) : _s.Get("Vm_NeverUsed");
        Damaged = m.Installed && m.Damaged;
        if (Damaged) CheckText = _s.Format("Vm_CheckDamaged", m.DamagedReason ?? "");
        var details = new List<string>();
        if (!string.IsNullOrWhiteSpace(m.AdviceSummary)) details.Add(m.AdviceSummary);
        if (m.GoodFor is { Count: > 0 }) details.Add(_s.Format("Vm_GoodFor", string.Join(", ", m.GoodFor)));
        if (m.Caveats is { Count: > 0 }) details.Add(_s.Format("Vm_Caveats", string.Join(", ", m.Caveats)));
        UnsupportedTooltip = FormatUnsupportedTooltip(strings, m.Missing, m.UnsupportedReason);
        if (!m.Missing && !string.IsNullOrEmpty(UnsupportedTooltip)) details.Add(UnsupportedTooltip);
        AdviceText = string.Join("\n", details);
        MemoryText = m.MemoryNeededBytes > 0 ? _s.Format("Vm_MemoryNeeded", Fmt.Bytes(m.MemoryNeededBytes)) : "";
        LicenceName = m.LicenceName ?? "";
        LicenceUri = Uri.TryCreate(m.LicenceUrl, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps ? u : null;
        SourceApp = m.SourceApp;
        SourceBadge = FormatSourceBadge(strings, m.SourceApp);
        Missing = m.Missing;
        UnsupportedReason = m.UnsupportedReason;
        Refresh();
    }

    public string Id { get; }
    public string Kind { get; }

    /// <summary>Use-case category id (from the model list, or derived from the kind).</summary>
    public string Category { get; }

    /// <summary>The host has no engine for this model yet: shown, never downloadable.</summary>
    public bool ComingSoon { get; }

    /// <summary>True for read-only in-place discovered LoRA files that are never copied or deleted.</summary>
    public bool ReadOnlyDiscovery { get; }

    /// <summary>Target base-model family for LoRA entries (e.g. sdxl, wan2.2), or null.</summary>
    public string? BaseModelFamily { get; }

    /// <summary>True when the licence permits commercial use (required for Store builds).</summary>
    public bool CommercialOk { get; }

    /// <summary>True when this image/video model has a verified Fast (Lightning) speed preset.</summary>
    public bool SupportsLightningPreset { get; }

    /// <summary>The verified Lightning preset for this model, or null.</summary>
    public LightningPreset? LightningPreset { get; }

    public string LightningPresetLabel { get; } = "";
    public string LightningPresetTooltip { get; } = "";
    public string LightningPresetAutoName { get; } = "";

    [ObservableProperty] private bool _lightningPresetEnabled;

    partial void OnLightningPresetEnabledChanged(bool value) => _owner.SetLightningPreset(Id, value);

    /// <summary>"Needs 8 GB graphics memory with CPU offload; 12 GB recommended". Empty when the list gives none.</summary>
    public string VramText { get; }
    public bool HasVram => VramText.Length > 0;

    /// <summary>True when the model requires 12 GB or more of graphics memory.</summary>
    public bool NeedsHighVram { get; }

    /// <summary>Localized "Needs 12 GB+ VRAM" hint for heavy video models. Empty otherwise.</summary>
    public string VramHintText { get; }

    /// <summary>Download size plus the downloader's headroom (2% + 2 GiB).</summary>
    public long RequiredDiskBytes { get; }

    /// <summary>True when the storage drive does not have enough free space for this download.</summary>
    public bool NotEnoughDiskSpace => !InOldFolder && !Installed && !ComingSoon && RequiredDiskBytes > 0 && _freeDiskBytes > 0 && _freeDiskBytes < RequiredDiskBytes;

    /// <summary>Localized disk space warning shown when <see cref="NotEnoughDiskSpace"/> is true.</summary>
    public string DiskSpaceHint => NotEnoughDiskSpace ? _s.Format("Vm_NotEnoughDiskSpace", Fmt.Bytes(RequiredDiskBytes), Fmt.Bytes(_freeDiskBytes)) : "";

    private static string VramLine(IStrings s, CatalogueModelSummary m) =>
        m.MinVramGb is { } min && m.RecommendedVramGb is { } rec ? s.Format("Vm_VramBoth", min, rec)
        : m.MinVramGb is { } only ? s.Format("Vm_VramMin", only)
        : m.RecommendedVramGb is { } r ? s.Format("Vm_VramRec", r) : "";
    public string Name { get; }
    public long SizeBytes { get; }
    public string SizeText { get; }
    public int SplitPartCount { get; }
    public IReadOnlyList<int> MissingParts { get; }
    public bool HasMissingParts { get; }
    public string MissingPartsText { get; }
    public double QualityScore { get; }

    /// <summary>"Last used 3 days ago" or "Not used yet". Empty for models that are not installed.</summary>
    public string LastUsedText { get; }

    /// <summary>What the model is good at, from the model list's advice. Empty when the list has none.</summary>
    public string AdviceText { get; }
    public bool HasAdvice => AdviceText.Length > 0;

    /// <summary>Memory the planner says the model needs on this PC. Empty when unknown.</summary>
    public string MemoryText { get; }
    public bool HasMemory => MemoryText.Length > 0;
    public string LicenceName { get; }
    public Uri? LicenceUri { get; }
    public bool HasLicence => LicenceName.Length > 0;
    public string? SourceApp { get; }
    public string SourceBadge { get; }
    public bool HasSourceBadge => SourceBadge.Length > 0;
    public bool Missing { get; }
    public string? UnsupportedReason { get; }
    public bool IsUnsupported => !string.IsNullOrEmpty(UnsupportedReason);
    public double RowOpacity => IsUnsupported || Missing ? 0.55 : 1.0;
    public string? UnsupportedTooltip { get; }

    private static string FormatSourceBadge(IStrings s, string? sourceApp) => sourceApp switch
    {
        DiscoverySources.Ollama => s.Get("Vm_Source_Ollama"),
        DiscoverySources.LmStudio => s.Get("Vm_Source_LmStudio"),
        DiscoverySources.HuggingFace => s.Get("Vm_Source_HuggingFace"),
        DiscoverySources.Jan => s.Get("Vm_Source_Jan"),
        DiscoverySources.Gpt4All => s.Get("Vm_Source_Gpt4All"),
        DiscoverySources.ComfyUi => s.Get("Vm_Source_ComfyUi"),
        DiscoverySources.Watched => s.Get("Vm_Source_Watched"),
        DiscoverySources.DriveScan => s.Get("Vm_Source_DriveScan"),
        DiscoverySources.PortalStore => s.Get("Vm_Source_PortalStore"),
        DiscoverySources.PortalPortable => s.Get("Vm_Source_PortalPortable"),
        _ => "",
    };

    private static string? FormatUnsupportedTooltip(IStrings s, bool missing, string? reason)
    {
        if (missing) return s.Get("Vm_MissingTooltip");
        return reason switch
        {
            null or "" => null,
            DiscoveryUnsupportedReasons.Safetensors => s.Get("Vm_Unsupported_Safetensors"),
            DiscoveryUnsupportedReasons.CorruptGguf => s.Get("Vm_Unsupported_CorruptGguf"),
            DiscoveryUnsupportedReasons.DiffusionGguf => s.Get("Vm_Unsupported_DiffusionGguf"),
            DiscoveryUnsupportedReasons.UnsupportedFormat => s.Get("Vm_Unsupported_Format"),
            DiscoveryUnsupportedReasons.SplitIncomplete => s.Get("Vm_Unsupported_SplitIncomplete"),
            DiscoveryUnsupportedReasons.SplitInvalid => s.Get("Vm_Unsupported_SplitInvalid"),
            _ => reason,
        };
    }

    /// <summary>The licence name shown as the link text.</summary>
    public string LicenceText => _s.Format("Vm_Licence", LicenceName);

    /// <summary>"This frees 4.2 GB." from the listing's file size. Empty for a model added in place, a missing model, or when unknown.</summary>
    public string FreesText => ExistingCopy || Missing || SizeBytes <= 0 ? "" : _s.Format("Vm_RemoveFrees", Fmt.Bytes(SizeBytes));

    /// <summary>Body of the remove confirmation: what is removed (and that the model in use is unloaded first), then the space it frees.</summary>
    public string RemoveBody
    {
        get
        {
            if (ExistingCopy) return _s.Format("Vm_StopUsingBody", Name, FilePath ?? "");
            if (Missing) return _s.Format("Vm_RemoveMissingBody", Name);
            var body = _s.Format(UserAdded ? "Vm_RemoveUserBody" : Active ? "Vm_RemoveActiveBody" : "Vm_RemoveBody", Name);
            body += "\n\n" + _s.Get("Vm_RemoveRecycleNote");
            return FreesText.Length == 0 ? body : body + "\n\n" + FreesText;
        }
    }

    /// <summary>The confirm button names what happens: "Remove Name (4.2 GB)".</summary>
    public string RemoveVerb => ExistingCopy ? _s.Get("Vm_StopUsingVerb") : FreesText.Length == 0 ? _s.Format("Vm_RemoveVerbNoSize", Name) : _s.Format("Vm_RemoveVerb", Name, SizeText);

    public string QualityText { get; }
    public string QualityName { get; }
    public string Reason { get; }
    public bool Recommended { get; }
    public bool FitsThisPc { get; }

    /// <summary>yes, tight, no or unknown (<see cref="FitLevels"/>); unknown from a host that does not send it.</summary>
    public string FitLevel { get; }

    /// <summary>Fixed reason code (<see cref="FitReasons"/>), or null when the model fits.</summary>
    public string? FitReason { get; }
    public bool UsesSharedMemory { get; }
    public long SharedSpillBytes { get; }
    public string SharedMemoryWarningText { get; }
    public string FitBadgeTooltip { get; }
    public bool HasFitBadgeTooltip => FitBadgeTooltip.Length > 0;
    public bool ExistingCopy { get; }
    public bool IsLinked => ExistingCopy && !InOldFolder && !Missing && !ReadOnlyDiscovery;
    public string LinkedBadgeText => _s.Get("Vm_LinkedBadge");
    public string CopyIntoHostText => SizeBytes > 0 ? _s.Format("Vm_CopyIntoHostFormat", SizeText) : _s.Get("Vm_CopyIntoHost");
    public string CopyIntoHostTip => _s.Get("Vm_CopyIntoHostTip");
    internal bool HasEnoughSpaceForCopy => _freeDiskBytes <= 0 || RequiredDiskBytes <= 0 || _freeDiskBytes >= RequiredDiskBytes;
    internal long FreeDiskBytes => _freeDiskBytes;

    /// <summary>A model file the user added ("Add your own model"): the host holds its own copy; fit is not estimated.</summary>
    public bool UserAdded { get; }

    /// <summary>Set for a model left in an earlier models folder: it can only be removed.</summary>
    public string? StoreFolder { get; }

    public bool InOldFolder => StoreFolder is not null;

    /// <summary>Full path of the model's file, from the host. Null when nothing is on disk.</summary>
    public string? FilePath { get; }

    /// <summary>The folder that holds the model file, shown privacy-safe.</summary>
    public string LocationText { get; }
    public bool HasLocation => FilePath is { Length: > 0 };
    public string AutoShowInFolder => _s.Format("Vm_AutoShowInFolder", Name);
    public string AutoStopUsing => _s.Format("Vm_AutoStopUsing", Name);
    public string AutoDownload => _s.Format("Vm_AutoDownload", Name);
    public string AutoPause => _s.Format("Vm_AutoPause", Name);
    public string AutoResume => _s.Format("Vm_AutoResume", Name);
    public string AutoCancel => _s.Format("Vm_AutoCancel", Name);
    public string AutoUse => _s.Format("Vm_AutoUse", Name);
    public string AutoRemove => _s.Format("Vm_AutoRemove", Name);
    public string AutoCheck => _s.Format("Vm_AutoCheck", Name);
    public string AutoRedownload => _s.Format("Vm_AutoRedownload", Name);
    public string AutoRelink => _s.Format("Vm_AutoRelink", Name);
    public string AutoFindIt => _s.Format("Vm_AutoFindIt", Name);

    [ObservableProperty] private bool _installed;
    [ObservableProperty] private bool _active;
    [ObservableProperty] private string _state = "none";
    [ObservableProperty] private long _bytesDone;
    [ObservableProperty] private double _percent;
    [ObservableProperty] private string _progressText = "";
    [ObservableProperty] private string _badge = "";
    public int? QueuePosition { get; set; }
    public string? DownloadError { get; set; }
    public double? SpeedBytesPerSecond { get; set; }
    public double? EtaSeconds { get; set; }
    [ObservableProperty] private bool _canDownload;
    [ObservableProperty] private bool _canPause;
    [ObservableProperty] private bool _canResume;
    [ObservableProperty] private bool _canCancel;
    [ObservableProperty] private bool _canActivate;
    [ObservableProperty] private bool _canRemove;
    [ObservableProperty] private bool _canStopUsing;
    [ObservableProperty] private bool _canShowInFolder;
    [ObservableProperty] private bool _showProgress;
    [ObservableProperty] private bool _tooBig;

    /// <summary>True from the click until the host answers: the row says "Removing..." at once.</summary>
    [ObservableProperty] private bool _removing;
    [ObservableProperty] private bool _checking;
    [ObservableProperty] private double _checkPercent;
    [ObservableProperty] private string _checkText = "";
    [ObservableProperty] private bool _damaged;
    [ObservableProperty] private bool _canCheck;
    [ObservableProperty] private bool _canRedownload;
    [ObservableProperty] private bool _canRelink;
    [ObservableProperty] private bool _canFindMissingParts;
    [ObservableProperty] private bool _canRemoveMissing;
    [ObservableProperty] private bool _canRelinkFromFolder;
    [ObservableProperty] private bool _canCopyIntoStore;
    [ObservableProperty] private bool _hasSecondaryActions;

    public bool HasCheckText => CheckText.Length > 0;

    public void Apply(DownloadProgressEvent e)
    {
        if (e.State == "removing") { Removing = true; Refresh(); return; }
        if (e.State == "remove_failed") { Removing = false; Refresh(); return; }
        if (e.State == "cancelled")
        {
            State = e.PartialKept ? "cancelled" : "none";
            BytesDone = e.PartialKept ? e.BytesDone : 0;
            Percent = e.PartialKept && e.BytesTotal > 0 ? 100.0 * e.BytesDone / e.BytesTotal : 0;
            SpeedBytesPerSecond = null;
            EtaSeconds = null;
            QueuePosition = null;
            DownloadError = null;
            ProgressText = "";
            Refresh();
            return;
        }

        State = e.State;
        BytesDone = e.BytesDone;
        SpeedBytesPerSecond = e.SpeedBytesPerSecond;
        EtaSeconds = e.EtaSeconds;
        QueuePosition = e.QueuePosition;
        if (e.State == "failed") DownloadError = e.Message;
        else if (e.State is "downloading" or "done") DownloadError = null;
        Percent = e.BytesTotal > 0 ? 100.0 * e.BytesDone / e.BytesTotal : 0;
        if (e.State == "done") { Installed = true; QueuePosition = null; SpeedBytesPerSecond = null; EtaSeconds = null; }
        if (e.State == "removed") { Installed = false; State = "none"; BytesDone = 0; Percent = 0; Removing = false; }
        ProgressText = e.State switch
        {
            "downloading" => e.EtaSeconds is { } eta
                ? _s.Format("Vm_DownloadEta", Fmt.Bytes(e.BytesDone), Fmt.Bytes(e.BytesTotal), Math.Max(1, (int)Math.Ceiling(eta / 60)))
                : _s.Format("Vm_DownloadProgress", Fmt.Bytes(e.BytesDone), Fmt.Bytes(e.BytesTotal)),
            "paused" => _s.Format("Vm_Paused", (int)Percent),
            "verifying" => _s.Get("Vm_Verifying"),
            "queued" => _s.Get("Vm_Queued"),
            "failed" => _s.Format("Vm_DownloadFailed", e.Message ?? ""),
            _ => "",
        };
        Refresh();
    }

    /// <summary>Shows the progress or result of a file check.</summary>
    public void ApplyCheck(StoreProgressEvent e)
    {
        switch (e.State)
        {
            case StoreStates.Running:
                Checking = true;
                CheckPercent = 100 * e.Fraction;
                CheckText = _s.Format("Vm_Checking", (int)CheckPercent);
                break;
            case StoreStates.Done:
                Checking = false;
                Damaged = false;
                CheckPercent = 100;
                CheckText = _s.Get("Vm_CheckOk");
                break;
            case StoreStates.Damaged:
                Checking = false;
                Damaged = true;
                CheckText = _s.Format("Vm_CheckDamaged", e.Message ?? "");
                break;
            case StoreStates.Failed:
                Checking = false;
                CheckText = _s.Format("Vm_CheckFailed", e.Message ?? "");
                break;
            default: // cancelled
                Checking = false;
                CheckText = Damaged ? CheckText : "";
                break;
        }

        Refresh();
    }

    public void Refresh()
    {
        var busy = State is "downloading" or "queued" or "verifying";
        ShowProgress = busy || State == "paused";
        CanPause = State is "downloading" or "queued";
        CanResume = State is "paused" or "failed" or "cancelled";
        CanCancel = State is "downloading" or "paused" or "queued" or "failed";
        CanDownload = !InOldFolder && !Installed && !ComingSoon && !NotEnoughDiskSpace && State is "none" or "cancelled";
        CanActivate = !InOldFolder && Installed && !Active && !Removing && !Damaged && !Missing && !IsUnsupported;
        // The model in use can be removed too: the host unloads it first.
        CanRemove = InOldFolder || (Installed && !ExistingCopy && !busy && !Removing && !Checking);
        // A copy the host found in another place is never deleted: the host only stops using it.
        CanStopUsing = !InOldFolder && Installed && ExistingCopy && !busy && !Removing && !Checking;
        CanShowInFolder = FilePath is { Length: > 0 } fp && !Missing && File.Exists(fp);
        CanCheck = !InOldFolder && Installed && !ExistingCopy && !UserAdded && !Checking && !Removing;
        CanRedownload = !InOldFolder && Installed && Damaged && !Checking && !Removing && !ExistingCopy && !UserAdded;
        CanRelink = !InOldFolder && Missing && !HasMissingParts && !Removing && !Checking && !ReadOnlyDiscovery;
        CanFindMissingParts = !InOldFolder && HasMissingParts && !Removing && !Checking && !ReadOnlyDiscovery;
        CanRemoveMissing = CanRelink || CanFindMissingParts;
        CanRelinkFromFolder = !InOldFolder && (Missing || HasMissingParts) && !Removing && !Checking && !ReadOnlyDiscovery;
        CanCopyIntoStore = !InOldFolder && Installed && ExistingCopy && !Missing && !IsUnsupported && !ReadOnlyDiscovery && !Removing && !Checking
            && FilePath is { Length: > 0 } fpCopy && fpCopy.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase);
        HasSecondaryActions = CanCheck || (HasLocation && !Missing) || CanCopyIntoStore || CanStopUsing || CanRemove || CanRelinkFromFolder;
        if (ReadOnlyDiscovery)
        {
            CanDownload = CanPause = CanResume = CanCancel = CanActivate = CanRemove = CanStopUsing = CanCheck = CanRedownload = CanRelink = CanFindMissingParts = CanRemoveMissing = CanRelinkFromFolder = CanCopyIntoStore = ShowProgress = false;
            CanShowInFolder = FilePath is { Length: > 0 } fp2 && File.Exists(fp2);
            HasSecondaryActions = HasLocation;
            TooBig = false;
            Badge = _s.Get("Vm_LoraReadOnlyBadge");
            return;
        }

        if (InOldFolder)
        {
            CanPause = CanResume = CanCancel = ShowProgress = false;
        }

        if (Removing)
        {
            ShowProgress = true;
            ProgressText = _s.Get("Vm_Removing");
            CanPause = CanResume = CanCancel = CanDownload = CanRelink = CanFindMissingParts = CanRemoveMissing = CanRelinkFromFolder = CanCopyIntoStore = false;
        }

        TooBig = !FitsThisPc && !Installed && !ComingSoon;
        Badge = InOldFolder ? _s.Get("Vm_OldFolderBadge")
            : Removing ? _s.Get("Vm_RemovingBadge")
            : Missing ? _s.Get("Vm_MissingBadge")
            : IsUnsupported ? _s.Get("Vm_UnsupportedBadge")
            : Damaged ? _s.Get("Vm_DamagedBadge")
            : Active ? FormatActiveStateBadge()
            : ExistingCopy ? ""
            : Installed ? _s.Get(UserAdded ? "Vm_UserAddedBadge" : "Vm_Installed") : ComingSoon && !Installed ? _s.Get("Vm_ComingSoon") : Recommended ? _s.Get("Vm_BestForYou") : "";
    }

    private string FormatActiveStateBadge()
    {
        var live = _owner.HostModelStatus(Id, Kind);
        if (live is null)
        {
            return _s.Get("Vm_ModelState_Selected");
        }

        return live.State switch
        {
            ModelStates.Loaded => _s.Get("Vm_ModelState_Loaded"),
            ModelStates.Loading => _s.Get("Vm_ModelState_Loading"),
            ModelStates.Failed => HostErrorLocalizer.FormatLoadFailure(_s, live.Error, "Vm_ModelState_Failed"),
            _ => _s.Get("Vm_ModelState_Selected"),
        };
    }

    partial void OnActiveChanged(bool value) => Refresh();
    partial void OnInstalledChanged(bool value) => Refresh();
    partial void OnRemovingChanged(bool value) => Refresh();
    partial void OnCheckingChanged(bool value) => Refresh();
    partial void OnCheckTextChanged(string value) => OnPropertyChanged(nameof(HasCheckText));

    /// <summary>"today", "yesterday" or "N days ago" style text.</summary>
    internal string AgoText(DateTimeOffset when, DateTimeOffset now)
    {
        var days = (int)Math.Floor((now - when).TotalDays);
        return days switch
        {
            <= 0 => _s.Get("Vm_UsedToday"),
            1 => _s.Get("Vm_UsedYesterday"),
            < 60 => _s.Format("Vm_UsedDays", days),
            _ => _s.Format("Vm_UsedMonths", days / 30),
        };
    }

    [RelayCommand] private Task DownloadAsync() => _owner.StartAsync(this);
    [RelayCommand] private Task PauseAsync() => _owner.PauseAsync(this);
    [RelayCommand] private Task ResumeAsync() => _owner.ResumeAsync(this);
    [RelayCommand] private Task RemoveAsync() => _owner.RemoveAsync(this);
    [RelayCommand] private Task CancelAsync() => _owner.CancelAsync(this);
    [RelayCommand] private Task ShowInFolderAsync() => _owner.ShowInFolderAsync(this);
    [RelayCommand] private Task ActivateAsync() => _owner.ActivateAsync(this);
    [RelayCommand] private Task CheckAsync() => _owner.CheckAsync(this);
    [RelayCommand] private Task CancelCheckAsync() => _owner.CancelStoreOperationAsync();
    [RelayCommand] private Task RedownloadAsync() => _owner.RedownloadAsync(this);
    [RelayCommand] private Task RelinkAsync() => _owner.RelinkAsync(this);
    [RelayCommand] private Task RelinkFromFolderAsync() => _owner.RelinkFromFolderAsync(this);
    [RelayCommand] private Task CopyIntoHostAsync() => _owner.CopyIntoHostAsync(this);
}

/// <summary>Models page: what suits this PC, downloads, where files go.</summary>
public sealed partial class ModelsViewModel : ObservableObject, IDisposable
{
    private readonly ShellViewModel _shell;
    private readonly IUiDispatcher _ui;
    private readonly IStrings _s;
    private readonly IDialogService _dialogs;
    private readonly IFolderOpener? _folders;
    private readonly IModelFilePicker? _picker;
    private readonly Func<DateTimeOffset> _clock;
    private readonly bool _isStoreBuild;
    private readonly HashSet<string> _lightningPresetModels = new(StringComparer.Ordinal);

    /// <summary>Models that were in use when "Download again" removed them: chosen again when the download is done.</summary>
    private readonly HashSet<string> _reactivate = new(StringComparer.Ordinal);

    private readonly SuiteAppService _suiteApps;
    private readonly ISystemDriveSpaceProbe _systemDriveSpace;

    public ModelsViewModel(ShellViewModel shell, IUiDispatcher ui, IStrings strings, IDialogService dialogs,
        IFolderOpener? folders = null, Func<DateTimeOffset>? clock = null, IModelFilePicker? picker = null,
        bool? isStoreBuild = null, SuiteAppService? suiteApps = null, ISystemDriveSpaceProbe? systemDriveSpace = null)
    {
        _shell = shell;
        _ui = ui;
        _s = strings;
        _dialogs = dialogs;
        _folders = folders;
        _picker = picker;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _isStoreBuild = isStoreBuild ?? BuildFlavour.IsStoreBuild;
        _suiteApps = suiteApps ?? SuiteAppService.CreateNoOp();
        _systemDriveSpace = systemDriveSpace ?? new WindowsSystemDriveSpaceProbe();
        ContextualApps = new ContextualSuggestionsViewModel(_suiteApps, shell.State, ui, strings, MapCategoryToTrigger(ModelGrouping.All));
        _ = _suiteApps.EnsureDetectedAsync();
        shell.Host.DownloadProgress += OnProgress;
        shell.Host.StoreProgress += OnStoreProgress;
        shell.Host.DiscoveryProgress += OnDiscoveryProgress;
        shell.SnapshotChanged += OnSnapshotChanged;
        InitProfiles();
    }

    /// <summary>Contextual dismissible Portal app suggestion matching the active model category.</summary>
    public ContextualSuggestionsViewModel ContextualApps { get; }

    public static string MapCategoryToTrigger(string? category) => category?.Trim().ToLowerInvariant() switch
    {
        ModelCategories.Image => "image",
        ModelCategories.Video => "video",
        ModelCategories.Search or ModelCategories.Vision => "files",
        _ => "chat",
    };

    internal void SetLightningPreset(string modelId, bool enabled)
    {
        if (enabled) _lightningPresetModels.Add(modelId);
        else _lightningPresetModels.Remove(modelId);
    }

    /// <summary>True when the user has enabled the Fast (Lightning) preset for the given model id.</summary>
    public bool IsLightningPresetEnabled(string modelId) => _lightningPresetModels.Contains(modelId);

    /// <summary>Returns a localized error when a LoRA's base-model family does not match the selected base model.</summary>
    public string FormatLoraMismatchError(string loraName, string? loraBaseFamily, string? baseModelFamily) =>
        _s.Format("Vm_LoraMismatchError",
            loraName,
            LoraBaseFamilies.DisplayName(LoraBaseFamilies.Normalize(loraBaseFamily) ?? loraBaseFamily),
            LoraBaseFamilies.DisplayName(LoraBaseFamilies.Normalize(baseModelFamily) ?? baseModelFamily));

    /// <summary>
    /// Store builds exclude non-commercial or unclear-licence entries; Personal builds show all entries.
    /// </summary>
    public static bool IsAllowedInBuild(CatalogueModelSummary m, bool isStoreBuild)
    {
        if (!isStoreBuild)
        {
            return true;
        }

        if (m.ReadOnlyDiscovery)
        {
            return true;
        }

        if (!m.CommercialOk)
        {
            return false;
        }

        if (m.Kind == ModelKinds.Lora && string.IsNullOrWhiteSpace(m.LicenceName))
        {
            return false;
        }

        return true;
    }

    internal DateTimeOffset Now() => _clock();

    /// <summary>Every row (downloaded, catalogue and earlier folders).</summary>
    public ObservableCollection<ModelRowViewModel> Models { get; } = new();

    /// <summary>Installed models in the current models folder, shown at the top.</summary>
    public ObservableCollection<ModelRowViewModel> Downloaded { get; } = new();

    /// <summary>Everything else: models to download and models left in earlier folders.</summary>
    public ObservableCollection<ModelRowViewModel> Catalogue { get; } = new();

    [ObservableProperty] private ModelRowViewModel? _recommended;
    [ObservableProperty] private string _storageLine = "";
    [ObservableProperty] private string _existingCopyLine = "";
    [ObservableProperty] private string _upgradeLine = "";
    [ObservableProperty] private string _errorLine = "";
    [ObservableProperty] private bool _hasExisting;
    [ObservableProperty] private bool _hasUpgrade;
    [ObservableProperty] private bool _catalogueUnavailable;
    [ObservableProperty] private bool _hasDownloaded;
    [ObservableProperty] private bool _canOpenFolder;
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _isHostUnavailable;

    public ModelsStateView PageState => ModelsStateModel.Evaluate(
        IsLoading,
        IsHostUnavailable,
        string.IsNullOrWhiteSpace(ErrorLine) ? null : ErrorLine,
        CatalogueUnavailable,
        Downloaded.Count,
        Catalogue.Count,
        ProfileRows.Count > 0);

    public string StateStatusText => PageState.State == ModelsPageState.Error
        ? PageState.DefaultStatusText
        : ResolveString(PageState.StatusKey, PageState.DefaultStatusText);

    public string StatePrimaryActionLabel => PageState.PrimaryActionKey is { Length: > 0 } key
        ? ResolveString(key, PageState.DefaultPrimaryActionText ?? "")
        : PageState.DefaultPrimaryActionText ?? "";

    public bool ShowStateStatusBar => PageState.ShowStatusBar;
    public bool CanRetry => PageState.CanRetry;
    public bool ShowStorageCard => PageState.ShowStorageCard;
    public bool ShowProfilesExpander => PageState.ShowProfilesExpander;
    public bool ShowBrowseControls => PageState.ShowBrowseControls;
    public bool ShowMoreHeader => PageState.ShowMoreHeader;

    private string ResolveString(string key, string fallback)
    {
        var value = _s.Get(key);
        return string.IsNullOrWhiteSpace(value) || string.Equals(value, key, StringComparison.Ordinal)
            ? fallback
            : value;
    }

    private void NotifyPageStateChanged()
    {
        OnPropertyChanged(nameof(PageState));
        OnPropertyChanged(nameof(StateStatusText));
        OnPropertyChanged(nameof(StatePrimaryActionLabel));
        OnPropertyChanged(nameof(ShowStateStatusBar));
        OnPropertyChanged(nameof(CanRetry));
        OnPropertyChanged(nameof(ShowStorageCard));
        OnPropertyChanged(nameof(ShowProfilesExpander));
        OnPropertyChanged(nameof(ShowBrowseControls));
        OnPropertyChanged(nameof(ShowMoreHeader));
    }

    partial void OnIsLoadingChanged(bool value) => NotifyPageStateChanged();
    partial void OnIsHostUnavailableChanged(bool value) => NotifyPageStateChanged();
    partial void OnErrorLineChanged(string value) => NotifyPageStateChanged();
    partial void OnCatalogueUnavailableChanged(bool value) => NotifyPageStateChanged();

    [RelayCommand]
    private Task RetryAsync() => LoadAsync();

    /// <summary>Why the last removal failed; the row was put back as it was.</summary>
    [ObservableProperty] private string _removeFailure = "";
    [ObservableProperty] private bool _hasRemoveFailure;
    [ObservableProperty] private string _removeNotice = "";
    [ObservableProperty] private bool _hasRemoveNotice;

    internal MemoryBudgetStatus? CurrentMemoryStatus => _shell.Snapshot.Status?.Memory;

    /// <summary>Active model load failure and diagnostic details (for Copy details).</summary>
    [ObservableProperty] private string _loadFailureMessage = "";
    [ObservableProperty] private bool _hasLoadFailure;
    [ObservableProperty] private string _loadFailureDetails = "";
    [ObservableProperty] private bool _hasLoadFailureDetails;

    /// <summary>Inline Warning InfoBar when a model requires explicit shared-memory spill opt-in.</summary>
    [ObservableProperty] private bool _hasSpillPrompt;
    [ObservableProperty] private string _spillPromptTitle = "";
    [ObservableProperty] private string _spillPromptMessage = "";
    [ObservableProperty] private string _spillPromptModelId = "";

    /// <summary>Inline Warning InfoBar when the Pre-Load Guard refuses a plan below desktop reserve.</summary>
    [ObservableProperty] private bool _hasDesktopReserveWarning;
    [ObservableProperty] private string _desktopReserveWarningMessage = "";

    /// <summary>Non-modal Warning InfoBar when loading a large Vulkan UMA model while system drive has &lt; 20 GiB free (pagefile commit risk).</summary>
    [ObservableProperty] private bool _hasSystemDrivePagefileWarning;
    [ObservableProperty] private string _systemDrivePagefileWarningTitle = "";
    [ObservableProperty] private string _systemDrivePagefileWarningMessage = "";

    public Action<string>? CopyToClipboard { get; set; }

    [RelayCommand]
    private void CopyLoadDetails()
    {
        if (!string.IsNullOrWhiteSpace(LoadFailureDetails))
        {
            CopyToClipboard?.Invoke(LoadFailureDetails);
        }
    }

    internal ModelStatus? HostModelStatus(string modelId, string kind)
    {
        var models = _shell.Snapshot.Status?.Models;
        if (models is null)
        {
            return null;
        }

        if (models.TryGetValue(kind, out var byKind) && string.Equals(byKind.Id, modelId, StringComparison.Ordinal))
        {
            return byKind;
        }

        return models.Values.FirstOrDefault(m => string.Equals(m.Id, modelId, StringComparison.Ordinal));
    }

    private void OnSnapshotChanged() => _ui.Post(SyncHostStates);

    private void SyncHostStates()
    {
        foreach (var row in Models)
        {
            row.Refresh();
        }

        var failed = _shell.Snapshot.Status?.Models.Values
            .FirstOrDefault(m => m.State == ModelStates.Failed && !string.IsNullOrEmpty(m.Id));
        if (failed is not null)
        {
            var isReserveFailure = (failed.Error?.Contains("DWM reserve", StringComparison.OrdinalIgnoreCase) == true)
                || (failed.Error?.Contains("desktop", StringComparison.OrdinalIgnoreCase) == true && failed.Error.Contains("reserve", StringComparison.OrdinalIgnoreCase))
                || (failed.ErrorDetails?.Contains("DWM reserve", StringComparison.OrdinalIgnoreCase) == true);
            if (isReserveFailure)
            {
                DesktopReserveWarningMessage = failed.Error ?? _s.Get("Vm_DesktopReserveWarningGeneric");
                HasDesktopReserveWarning = true;
            }
            else
            {
                HasDesktopReserveWarning = false;
                DesktopReserveWarningMessage = "";
            }

            LoadFailureMessage = HostErrorLocalizer.FormatLoadFailure(_s, failed.Error);
            LoadFailureDetails = !string.IsNullOrWhiteSpace(failed.ErrorDetails)
                ? failed.ErrorDetails
                : LoadFailureMessage;
            HasLoadFailure = !isReserveFailure;
            HasLoadFailureDetails = !string.IsNullOrWhiteSpace(LoadFailureDetails);
        }
        else
        {
            HasDesktopReserveWarning = false;
            DesktopReserveWarningMessage = "";
            LoadFailureMessage = "";
            LoadFailureDetails = "";
            HasLoadFailure = false;
            HasLoadFailureDetails = false;
        }
    }

    /// <summary>A move of the models folder is running (or just ended): progress or result text.</summary>
    [ObservableProperty] private string _storeBusyLine = "";
    [ObservableProperty] private bool _storeBusy;
    [ObservableProperty] private double _storeBusyPercent;

    public async Task LoadAsync()
    {
        _ui.Post(() =>
        {
            IsLoading = true;
            IsHostUnavailable = false;
            ErrorLine = "";
        });
        try
        {
            var view = await _shell.Host.ListModelsAsync().ConfigureAwait(false);
            _ui.Post(() => Fill(view));
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() =>
            {
                Clear();
                IsLoading = false;
                IsHostUnavailable = true;
                ErrorLine = _s.Get("Vm_NoHostTitle");
                NotifyPageStateChanged();
            });
        }
        catch (HostRequestException ex)
        {
            _ui.Post(() =>
            {
                Clear();
                IsLoading = false;
                IsHostUnavailable = false;
                ErrorLine = ex.Message;
                NotifyPageStateChanged();
            });
        }
    }

    private void Clear()
    {
        Models.Clear();
        Downloaded.Clear();
        Catalogue.Clear();
        RefreshDownloadsTab();
        _ = RegroupAsync();
    }

    private void Fill(ModelCatalogView view)
    {
        IsLoading = false;
        IsHostUnavailable = false;
        ErrorLine = "";
        CatalogueUnavailable = !view.CatalogueAvailable;
        Clear();
        foreach (var m in view.Models)
        {
            if (!IsAllowedInBuild(m, _isStoreBuild))
            {
                continue;
            }

            var row = new ModelRowViewModel(this, _s, m, view.ExistingCopyIds.Contains(m.Id), view.FreeBytes, _isStoreBuild, _lightningPresetModels.Contains(m.Id));
            Models.Add(row);
            if (row.Installed && !row.InOldFolder) Downloaded.Add(row); else Catalogue.Add(row);
        }

        HasDownloaded = Downloaded.Count > 0;
        RefreshProfiles(view.Models);
        RefreshDownloadsTab();
        SyncHostStates();
        _ = RegroupAsync();
        CanOpenFolder = view.StorageFolder.Length > 0;
        Recommended = Models.FirstOrDefault(m => m.Recommended && !m.InOldFolder);
        StorageLine = view.LinkedModelsBytes > 0
            ? (view.ModelsBytes > 0
                ? _s.Format("Vm_StorageLineWithLinked", Fmt.PrivatePath(view.StorageFolder), Fmt.Bytes(view.FreeBytes), Fmt.Bytes(view.ModelsBytes), Fmt.Bytes(view.LinkedModelsBytes))
                : _s.Format("Vm_StorageLineLinkedOnly", Fmt.PrivatePath(view.StorageFolder), Fmt.Bytes(view.FreeBytes), Fmt.Bytes(view.LinkedModelsBytes)))
            : _s.Format("Vm_StorageLine", Fmt.PrivatePath(view.StorageFolder), Fmt.Bytes(view.FreeBytes), Fmt.Bytes(view.ModelsBytes));
        var existing = Models.FirstOrDefault(m => m.ExistingCopy);
        ExistingCopyLine = existing is null ? "" : _s.Format("Vm_ExistingCopy", existing.Name);
        var upgrade = view.UpgradeModelId is null ? null : Models.FirstOrDefault(m => m.Id == view.UpgradeModelId);
        UpgradeLine = upgrade is null ? "" : _s.Format("Vm_UpgradeOffer", upgrade.Name);
        HasExisting = ExistingCopyLine.Length > 0;
        HasUpgrade = UpgradeLine.Length > 0;
        ApplyOrphanSplits(view.OrphanSplitCount);
        NotifyPageStateChanged();
    }

    private void OnProgress(DownloadProgressEvent e) => _ui.Post(() =>
    {
        var row = Models.FirstOrDefault(m => m.Id == e.CatalogueId && !m.InOldFolder);
        row?.Apply(e);
        RefreshDownloadsTab();
        // A finished download or a removal moves the row between the two lists.
        if (e.State == "done" && _reactivate.Remove(e.CatalogueId))
        {
            _ = ReactivateAsync(e.CatalogueId);
        }
        else if (e.State is "done" or "removed")
        {
            _ = LoadAsync();
        }
    });

    private async Task ReactivateAsync(string id)
    {
        await Run(() => _shell.Host.ActivateModelAsync(id));
        await LoadAsync();
    }

    private void OnStoreProgress(StoreProgressEvent e) => _ui.Post(() =>
    {
        if (e.Operation == StoreOperations.Cleanup)
        {
            if (e.State == StoreStates.Running && CleanupWorking && e.Message is { Length: > 0 } note) CleanupLine = _s.Get("Vm_CleanupRunning") + " " + note;
            return;
        }

        if (e.Operation == StoreOperations.Verify)
        {
            Models.FirstOrDefault(m => m.Id == e.CatalogueId && !m.InOldFolder)?.ApplyCheck(e);
            return;
        }

        if (e.Operation == StoreOperations.Import)
        {
            StoreBusy = e.State == StoreStates.Running;
            StoreBusyPercent = 100 * e.Fraction;
            StoreBusyLine = e.State switch
            {
                StoreStates.Running => _s.Format("Vm_ImportRunning", (int)StoreBusyPercent),
                StoreStates.Done => e.Message ?? _s.Get("Vm_ImportDone"),
                StoreStates.Cancelled => _s.Get("Vm_ImportCancelled"),
                _ => _s.Format("Vm_ImportFailed", e.Message ?? ""),
            };
            if (!StoreBusy) _ = LoadAsync();
            return;
        }

        StoreBusy = e.State is StoreStates.Running or StoreStates.RemovingOld;
        StoreBusyPercent = 100 * e.Fraction;
        StoreBusyLine = e.State switch
        {
            StoreStates.Running => _s.Format("Vm_MoveRunning", (int)StoreBusyPercent),
            StoreStates.RemovingOld => _s.Get("Vm_MoveRemovingOld"),
            StoreStates.Done => e.Message ?? _s.Get("Vm_MoveDone"),
            StoreStates.Cancelled => _s.Get("Vm_MoveCancelled"),
            _ => _s.Format("Vm_MoveFailed", e.Message ?? ""),
        };
        if (!StoreBusy) _ = LoadAsync();
    });

    public Task StartAsync(ModelRowViewModel row)
    {
        if (row.NotEnoughDiskSpace)
        {
            ErrorLine = row.DiskSpaceHint;
            return Task.CompletedTask;
        }

        return Run(() => _shell.Host.StartDownloadAsync(row.Id));
    }
    public Task PauseAsync(ModelRowViewModel row) => Run(() => _shell.Host.PauseDownloadAsync(row.Id));
    public Task ResumeAsync(ModelRowViewModel row) => Run(() => _shell.Host.ResumeDownloadAsync(row.Id));

    /// <summary>
    /// Asks, then has the host remove the model. The model in use can go too: the host unloads it first and, when
    /// another installed model of the same kind exists, the user may switch to it. The row says "Removing..." at
    /// once; a refusal puts it back and shows the reason in a bar.
    /// </summary>
    public async Task RemoveAsync(ModelRowViewModel row)
    {
        // The host deletes only files it downloaded (store rules); the window only asks, after a confirmation.
        var ok = await _dialogs.ConfirmAsync(_s.Get(row.ExistingCopy ? "Vm_StopUsingTitle" : "Vm_RemoveTitle"), row.RemoveBody, row.RemoveVerb, _s.Get("Vm_Cancel"));
        if (!ok) return;
        string? switchTo = null;
        if (row.Active && !row.InOldFolder && AlternativeFor(row) is { } other)
        {
            var switchAnswer = await _dialogs.ConfirmAsync(_s.Get("Vm_SwitchTitle"), _s.Format("Vm_SwitchBody", row.Name, other.Name),
                _s.Format("Vm_SwitchYes", other.Name), _s.Get("Vm_SwitchNo"));
            if (switchAnswer) switchTo = other.Id;
        }

        await RemoveRowAsync(row, switchTo, damaged: false);
    }

    private async Task<bool> RemoveRowAsync(ModelRowViewModel row, string? switchTo, bool damaged)
    {
        HasRemoveFailure = false;
        RemoveFailure = "";
        HasRemoveNotice = false;
        RemoveNotice = "";
        var wasMissing = row.Missing;
        row.Removing = true; // same frame: "Removing..."
        var error = row.StoreFolder is { } old
            ? await TryAsync(() => _shell.Host.RemoveOldModelAsync(row.Id, old))
            : damaged ? await TryAsync(() => _shell.Host.RemoveDamagedModelAsync(row.Id))
            : await TryAsync(() => _shell.Host.RemoveModelAsync(row.Id, switchTo));
        if (error is not null)
        {
            _ui.Post(() =>
            {
                row.Removing = false; // roll back
                RemoveFailure = _s.Format("Vm_RemoveFailed", row.Name, error);
                HasRemoveFailure = true;
            });
            return false;
        }

        _ui.Post(() =>
        {
            ErrorLine = "";
            if (wasMissing)
            {
                RemoveNotice = _s.Format("Vm_RemovedNoFilesDeleted", row.Name);
                HasRemoveNotice = true;
            }
        });
        await LoadAsync();
        return true;
    }

    /// <summary>Another installed model of the same kind to offer as the replacement, best first.</summary>
    private ModelRowViewModel? AlternativeFor(ModelRowViewModel row) =>
        Models.Where(m => m.Installed && !m.InOldFolder && m.Id != row.Id && m.Kind == row.Kind && !m.Damaged)
            .OrderByDescending(m => m.Recommended).ThenByDescending(m => m.QualityScore).FirstOrDefault();

    public Task CancelAsync(ModelRowViewModel row) =>
        CancelDownloadByIdAsync(row.Id, row.Name, row.BytesDone);

    public async Task ActivateAsync(ModelRowViewModel row)
    {
        EvaluateSystemDrivePagefileWarning(row.SizeBytes);

        if (!row.FitsThisPc && row.UsesSharedMemory && row.SharedSpillBytes > 0)
        {
            var memStatus = CurrentMemoryStatus;
            var isUnified = memStatus?.IsUnifiedMemory ?? true;
            var guidance = SpillSpeedModel.Evaluate(isUnified,
                memStatus?.UmaSpillSlowdownFactor ?? SpillSpeedModel.DefaultMeasuredUmaSlowdownFactor,
                row.SharedSpillBytes);
            SpillPromptModelId = row.Id;
            SpillPromptTitle = _s.Get("Vm_SpillWarnTitle");
            var spillGb = Math.Max(0.1, row.SharedSpillBytes / (double)(1L << 30)).ToString("0.#", CultureInfo.InvariantCulture);
            SpillPromptMessage = _s.Format("Vm_SpillWarnBody", spillGb, guidance.SlownessPhrase);
            HasSpillPrompt = true;
            return;
        }

        HasSpillPrompt = false;
        await Run(() => _shell.Host.ActivateModelAsync(row.Id));
        await LoadAsync();
    }

    /// <summary>
    /// Probes the Windows system drive before loading a large Vulkan UMA model (DEVICE_LOCAL allocation &gt; OS RAM)
    /// and opens a non-modal inline warning InfoBar if free space is below 20 GiB.
    /// </summary>
    public void EvaluateSystemDrivePagefileWarning(long modelSizeBytes)
    {
        var status = _shell.Snapshot.Status;
        var mem = CurrentMemoryStatus;
        var isUnified = mem?.IsUnifiedMemory == true
            || (status?.Hardware?.Gpus.Any(g => g.IsUnifiedMemory) ?? false);
        var osRamBytes = status?.Hardware?.RamBytes ?? 0;
        var isCpuOnly = status?.Hardware?.Gpus is { Count: 0 };
        var space = _systemDriveSpace.TryGetSystemDriveFreeBytes();

        if (SystemDrivePagefileWarningPolicy.ShouldWarn(isUnified, isCpuOnly, osRamBytes, modelSizeBytes, space))
        {
            var freeText = Fmt.Bytes(space!.AvailableFreeBytes);
            SystemDrivePagefileWarningTitle = _s.Get("Vm_SystemDrivePagefileTitle");
            SystemDrivePagefileWarningMessage = _s.Format("Vm_SystemDrivePagefileBody", space.DriveRoot, freeText, "20 GB");
            HasSystemDrivePagefileWarning = true;
        }
        else
        {
            HasSystemDrivePagefileWarning = false;
            SystemDrivePagefileWarningTitle = "";
            SystemDrivePagefileWarningMessage = "";
        }
    }

    /// <summary>Explicit user opt-in ("Load anyway"): opts in to shared-memory spill for the prompted model and activates it.</summary>
    [RelayCommand]
    private async Task LoadWithSpillAnywayAsync()
    {
        var id = SpillPromptModelId;
        if (string.IsNullOrEmpty(id))
        {
            HasSpillPrompt = false;
            return;
        }

        var row = Models.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.Ordinal));
        if (row is not null)
        {
            EvaluateSystemDrivePagefileWarning(row.SizeBytes);
        }

        HasSpillPrompt = false;
        var error = await TryAsync(async () =>
        {
            var settings = await _shell.Host.GetSettingsAsync().ConfigureAwait(false);
            settings.SharedMemoryOptInModels ??= [];
            if (!settings.SharedMemoryOptInModels.Contains(id, StringComparer.Ordinal))
            {
                settings.SharedMemoryOptInModels.Add(id);
                await _shell.Host.SetSettingsAsync(settings).ConfigureAwait(false);
            }

            await _shell.Host.ActivateModelAsync(id).ConfigureAwait(false);
        });
        _ui.Post(() => ErrorLine = error ?? "");
        if (error is null)
        {
            await LoadAsync();
        }
    }

    /// <summary>Dismisses the shared-memory spill prompt and selects a smaller model that fits in GPU memory.</summary>
    [RelayCommand]
    private void PickSmallerOption()
    {
        HasSpillPrompt = false;
        SpillPromptModelId = "";
        var smaller = Models.FirstOrDefault(m => !m.InOldFolder && m.Kind == ModelKinds.Chat && m.FitsThisPc && !m.UsesSharedMemory);
        if (smaller is not null)
        {
            SearchText = smaller.Name;
        }
    }

    /// <summary>Pre-load guard recovery ("Use safe settings"): resets explicit context/parallel overrides to safe auto defaults.</summary>
    [RelayCommand]
    private async Task UseSafeSettingsAsync()
    {
        var error = await TryAsync(async () =>
        {
            var settings = await _shell.Host.GetSettingsAsync().ConfigureAwait(false);
            settings.ContextTokensOverride = null;
            settings.ParallelSlotsOverride = null;
            await _shell.Host.SetSettingsAsync(settings).ConfigureAwait(false);
        });
        _ui.Post(() =>
        {
            if (error is null)
            {
                HasDesktopReserveWarning = false;
                DesktopReserveWarningMessage = "";
                ErrorLine = "";
            }
            else
            {
                ErrorLine = error;
            }
        });
        if (error is null)
        {
            await LoadAsync();
        }
    }

    /// <summary>Has the host re-hash the model against the model list. Progress and the result arrive as events.</summary>
    public async Task CheckAsync(ModelRowViewModel row)
    {
        row.Checking = true;
        row.CheckPercent = 0;
        row.CheckText = _s.Format("Vm_Checking", 0);
        var error = await TryAsync(() => _shell.Host.VerifyModelAsync(row.Id));
        if (error is not null)
        {
            _ui.Post(() =>
            {
                row.Checking = false;
                row.CheckText = _s.Format("Vm_CheckFailed", error);
            });
        }
    }

    /// <summary>
    /// For a damaged model: after a confirmation, removes the damaged copy through the store and downloads it again.
    /// The check itself deletes nothing.
    /// </summary>
    public async Task RedownloadAsync(ModelRowViewModel row)
    {
        var ok = await _dialogs.ConfirmAsync(_s.Get("Vm_RedownloadTitle"),
            _s.Format(row.Active ? "Vm_RedownloadActiveBody" : "Vm_RedownloadBody", row.Name),
            _s.Format("Vm_RedownloadYes", row.Name), _s.Get("Vm_Cancel"));
        if (!ok) return;
        var wasActive = row.Active;
        if (!await RemoveRowAsync(row, null, damaged: true)) return;
        if (wasActive) _reactivate.Add(row.Id);
        if (!await Run(() => _shell.Host.StartDownloadAsync(row.Id))) _reactivate.Remove(row.Id);
    }

    /// <summary>Opens Explorer with the model's file selected. The path comes from the host; off the UI thread.</summary>
    public async Task ShowInFolderAsync(ModelRowViewModel row)
    {
        if (row.FilePath is not { Length: > 0 } file) return;
        try
        {
            await Task.Run(() => _folders?.ShowFile(file)).ConfigureAwait(false);
            _ui.Post(() => ErrorLine = "");
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _ui.Post(() => ErrorLine = FriendlyError.For(ex, _s.Get("Vm_FolderOpenFailed")));
        }
    }

    public Task CancelStoreOperationAsync() => Run(() => _shell.Host.CancelStoreOperationAsync());

    /// <summary>Opens the models folder in Explorer. The host only says where it is.</summary>
    [RelayCommand]
    private async Task OpenFolderAsync()
    {
        try
        {
            var path = await _shell.Host.GetStoreFolderAsync().ConfigureAwait(false);
            _folders?.Open(path);
            _ui.Post(() => ErrorLine = "");
        }
        catch (HostUnavailableException)
        {
            _ui.Post(() => ErrorLine = _s.Get("Vm_NoHostTitle"));
        }
        catch (Exception ex) when (ex is HostRequestException or IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _ui.Post(() => ErrorLine = FriendlyError.For(ex, _s.Get("Vm_FolderOpenFailed")));
        }
    }

    /// <summary>
    /// "Add your own model": picks one or more .gguf files (including any part of a split set) and links in place
    /// by default (zero copy, read-only). Progress and the result arrive as events.
    /// </summary>
    [RelayCommand]
    private async Task AddOwnModelAsync()
    {
        if (_picker is null || StoreBusy) return;
        var picked = await _picker.PickModelFilesAsync();
        if (picked.Count == 0) return;
        var groups = GroupPickedSplitPaths(picked);
        _ui.Post(() => { StoreBusy = true; StoreBusyPercent = 0; StoreBusyLine = _s.Get("Vm_LinkRunning"); });
        foreach (var group in groups)
        {
            var error = await TryAsync(() => _shell.Host.ImportModelAsync(group, copyIntoStore: false));
            if (error is not null)
            {
                _ui.Post(() => { StoreBusy = false; StoreBusyLine = _s.Format("Vm_ImportFailed", error); });
                return;
            }
        }
    }

    private static List<IReadOnlyList<string>> GroupPickedSplitPaths(IReadOnlyList<string> picked)
    {
        var result = new List<IReadOnlyList<string>>();
        var splitBuckets = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in picked)
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            if (SplitGguf.TryParse(path, out var split))
            {
                var key = split.SequenceKey;
                if (!splitBuckets.TryGetValue(key, out var list))
                {
                    list = [];
                    splitBuckets[key] = list;
                    result.Add(list);
                }

                list.Add(path);
            }
            else
            {
                result.Add([path]);
            }
        }

        return result;
    }

    /// <summary>Picks the new location(s) on disk for a missing model or incomplete split set and updates links in place.</summary>
    public async Task RelinkAsync(ModelRowViewModel row)
    {
        if (_picker is null) return;
        var picked = await _picker.PickModelFilesAsync();
        if (picked.Count == 0) return;
        if (await Run(() => _shell.Host.RelinkModelAsync(row.Id, picked)))
        {
            await LoadAsync();
        }
    }

    /// <summary>Picks a folder containing a moved model (or missing split parts) and updates links in place.</summary>
    public async Task RelinkFromFolderAsync(ModelRowViewModel row)
    {
        if (_picker is null) return;
        var folder = await _picker.PickFolderAsync();
        if (string.IsNullOrEmpty(folder)) return;
        if (await Run(() => _shell.Host.RelinkModelAsync(row.Id, [folder])))
        {
            await LoadAsync();
        }
    }

    /// <summary>Explicit opt-in secondary action: copies a linked model file into the host's own models folder.</summary>
    public async Task CopyIntoHostAsync(ModelRowViewModel row)
    {
        if (row.FilePath is not { Length: > 0 } path || StoreBusy) return;
        if (!row.HasEnoughSpaceForCopy)
        {
            _ui.Post(() => ErrorLine = _s.Format("Vm_NotEnoughDiskSpace", Fmt.Bytes(row.RequiredDiskBytes), Fmt.Bytes(row.FreeDiskBytes)));
            return;
        }

        var ok = await _dialogs.ConfirmAsync(_s.Get("Vm_CopyIntoHostTitle"),
            _s.Format("Vm_CopyIntoHostBody", row.Name, row.SizeText),
            row.CopyIntoHostText, _s.Get("Vm_Cancel"));
        if (!ok) return;
        _ui.Post(() => { StoreBusy = true; StoreBusyPercent = 0; StoreBusyLine = _s.Format("Vm_ImportRunning", 0); });
        var error = await TryAsync(() => _shell.Host.ImportModelAsync(path, copyIntoStore: true));
        if (error is not null)
        {
            _ui.Post(() => { StoreBusy = false; StoreBusyLine = _s.Format("Vm_ImportFailed", error); });
        }
    }

    [RelayCommand]
    private Task CancelMoveAsync() => CancelStoreOperationAsync();

    /// <summary>Runs a host call; returns null on success, otherwise the plain-language reason.</summary>
    private async Task<string?> TryAsync(Func<Task> call)
    {
        try
        {
            await call().ConfigureAwait(false);
            return null;
        }
        catch (HostUnavailableException)
        {
            return _s.Get("Vm_NoHostTitle");
        }
        catch (HostRequestException ex)
        {
            return ex.Message;
        }
    }

    private async Task<bool> Run(Func<Task> call)
    {
        var error = await TryAsync(call);
        _ui.Post(() => ErrorLine = error ?? "");
        return error is null;
    }

    public void Dispose()
    {
        _shell.Host.DownloadProgress -= OnProgress;
        _shell.Host.StoreProgress -= OnStoreProgress;
        _shell.Host.DiscoveryProgress -= OnDiscoveryProgress;
        _shell.SnapshotChanged -= OnSnapshotChanged;
        DisposeProfiles();
        ContextualApps.Dispose();
    }
}
