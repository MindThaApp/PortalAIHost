using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>The capabilities a user can tick by hand for a model whose app does not report them.</summary>
public enum BackendCapability
{
    Tools,
    JsonSchema,
    Vision,
    Reasoning,
    Embeddings,
}

/// <summary>An app that answered the probe: one chip in the "Found on this PC" strip.</summary>
public sealed record DetectedAppRow(string ProfileId, string Name, string Address, string StatusText, bool CanAdd, string AddAutomation);

/// <summary>One capability line of a model: its words, and the user's own tick when the app does not report it.</summary>
public sealed partial class CapabilityRowViewModel : ObservableObject
{
    private readonly BackendModelRowViewModel _owner;
    private bool _applying;

    internal CapabilityRowViewModel(BackendModelRowViewModel owner, BackendCapability capability, IStrings s)
    {
        _owner = owner;
        Capability = capability;
        Label = s.Get("Vm_WwCap" + capability);
        _s = s;
    }

    private readonly IStrings _s;

    public BackendCapability Capability { get; }
    public string Label { get; }

    [ObservableProperty] private string _stateText = "";
    [ObservableProperty] private bool _canTick;
    [ObservableProperty] private bool _ticked;
    [ObservableProperty] private string _tickAutomation = "";

    partial void OnTickedChanged(bool value)
    {
        if (!_applying) _ = _owner.SetTickAsync(this, value);
    }

    internal void Apply(string features, string reported, bool manual, string modelName)
    {
        _applying = true;
        StateText = features == FeatureSupport.Yes
            ? _s.Get(manual && reported != FeatureSupport.Yes ? "Vm_WwStateYesByYou" : "Vm_WwStateYes")
            : features == FeatureSupport.No ? _s.Get("Vm_WwStateNo") : _s.Get("Vm_WwStateUnknown");
        CanTick = reported != FeatureSupport.Yes;
        Ticked = manual;
        TickAutomation = _s.Format("Vm_WwAutoTick", Label, modelName);
        _applying = false;
    }
}

/// <summary>One model of an app: its raw id, kind, whether apps see it, and its capabilities.</summary>
public sealed partial class BackendModelRowViewModel : ObservableObject
{
    private readonly BackendRowViewModel _owner;
    private readonly IStrings _s;
    private bool _applying;

    internal BackendModelRowViewModel(BackendRowViewModel owner, IStrings s, BackendModelSummary m)
    {
        _owner = owner;
        _s = s;
        RawId = m.RawId;
        foreach (var c in Enum.GetValues<BackendCapability>()) Capabilities.Add(new CapabilityRowViewModel(this, c, s));
        Apply(m);
    }

    /// <summary>The app's own id, as the app calls the model. This is also what goes back to the host.</summary>
    public string RawId { get; }

    public ObservableCollection<CapabilityRowViewModel> Capabilities { get; } = [];

    [ObservableProperty] private string _displayId = "";
    [ObservableProperty] private string _kindText = "";
    [ObservableProperty] private bool _showToApps = true;
    [ObservableProperty] private string _showAutomation = "";
    [ObservableProperty] private bool _isOffline;
    [ObservableProperty] private string _offlineChipText = "";

    public double ModelOpacity => IsOffline ? 0.5 : 1.0;

    partial void OnIsOfflineChanged(bool value) => OnPropertyChanged(nameof(ModelOpacity));

    partial void OnShowToAppsChanged(bool value)
    {
        if (!_applying) _ = _owner.SetModelFlagsAsync(new BackendModelFlagsCommand { Model = RawId, Hidden = !value });
    }

    internal Task SetTickAsync(CapabilityRowViewModel row, bool on)
    {
        var command = new BackendModelFlagsCommand { Model = RawId };
        switch (row.Capability)
        {
            case BackendCapability.Tools: command.Tools = on; break;
            case BackendCapability.JsonSchema: command.JsonSchema = on; break;
            case BackendCapability.Vision: command.Vision = on; break;
            case BackendCapability.Reasoning: command.Reasoning = on; break;
            default: command.Embeddings = on; break;
        }

        return _owner.SetModelFlagsAsync(command);
    }

    internal void Apply(BackendModelSummary m, bool backendOffline = false)
    {
        _applying = true;
        DisplayId = m.DisplayId.Length > 0 ? m.DisplayId : m.RawId;
        KindText = _s.Get(m.Kind == ModelKinds.Embedding ? "Vm_WwKindEmbedding" : "Vm_WwKindChat");
        ShowToApps = !m.Hidden;
        ShowAutomation = _s.Format("Vm_WwAutoShow", DisplayId);
        IsOffline = backendOffline;
        OfflineChipText = _s.Get("Vm_WwStatusOffline");
        foreach (var row in Capabilities)
        {
            var (features, reported, manual) = row.Capability switch
            {
                BackendCapability.Tools => (m.Features.Tools, m.Reported.Tools, m.Manual.Tools),
                BackendCapability.JsonSchema => (m.Features.JsonSchema, m.Reported.JsonSchema, m.Manual.JsonSchema),
                BackendCapability.Vision => (m.Features.Vision, m.Reported.Vision, m.Manual.Vision),
                BackendCapability.Reasoning => (m.Features.Reasoning, m.Reported.Reasoning, m.Manual.Reasoning),
                _ => (m.Features.Embeddings, m.Reported.Embeddings, m.Manual.Embeddings),
            };
            row.Apply(features, reported, manual, DisplayId);
        }

        _applying = false;
    }
}

/// <summary>One saved app: its card on the page.</summary>
public sealed partial class BackendRowViewModel : ObservableObject
{
    private readonly WorksWithViewModel _owner;
    private readonly IStrings _s;
    private bool _applying;

    internal BackendRowViewModel(WorksWithViewModel owner, IStrings s, BackendSummary b)
    {
        _owner = owner;
        _s = s;
        Id = b.Id;
        Apply(b);
    }

    public string Id { get; }
    public ObservableCollection<BackendModelRowViewModel> Models { get; } = [];

    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _address = "";
    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private bool _statusIsGood;
    [ObservableProperty] private bool _statusNeedsAttention;
    [ObservableProperty] private bool _statusIsQuiet;
    [ObservableProperty] private bool _isRemote;
    [ObservableProperty] private bool _isOffline;
    /// <summary>"3 models", or "3 models, version 0.5.1" when the app reports its version.</summary>
    [ObservableProperty] private string _modelCountText = "";
    [ObservableProperty] private string _detailText = "";
    [ObservableProperty] private bool _hasVersion;
    [ObservableProperty] private bool _isOn;
    [ObservableProperty] private bool _hasKey;
    [ObservableProperty] private string _keyStateText = "";
    [ObservableProperty] private bool _modelsExpanded;
    [ObservableProperty] private bool _busy;
    [ObservableProperty] private string _modelsToggleText = "";
    [ObservableProperty] private string _noModelsText = "";
    [ObservableProperty] private bool _hasModels;
    [ObservableProperty] private string _autoTest = "";
    [ObservableProperty] private string _autoRefresh = "";
    [ObservableProperty] private string _autoRemove = "";
    [ObservableProperty] private string _autoSwitch = "";
    [ObservableProperty] private string _autoKey = "";
    [ObservableProperty] private string _autoSaveKey = "";
    [ObservableProperty] private string _autoRemoveKey = "";
    [ObservableProperty] private string _autoModels = "";

    private string _rawStatus = "";

    /// <summary>The empty line of an open Models list (no model found).</summary>
    public bool ShowNoModels => ModelsExpanded && !HasModels;

    /// <summary>False while a check of this app runs, so a second one cannot start.</summary>
    public bool NotBusy => !Busy;

    /// <summary>Explicit row-level state from <see cref="WorksWithStateModel"/>.</summary>
    public BackendRowStatus RowState => WorksWithStateModel.EvaluateRow(_rawStatus, IsOn, IsRemote, Busy);

    /// <summary>True only when the backend is enabled and not currently checking.</summary>
    public bool CanCheck => RowState.CanCheck;

    /// <summary>Tooltip for the check/refresh action: explains why it is disabled when <see cref="CanCheck"/> is false.</summary>
    public string CheckTooltip => RowState.CheckDisabledReasonKey.Length > 0 ? _s.Get(RowState.CheckDisabledReasonKey) : AutoRefresh;

    partial void OnBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(NotBusy));
        OnPropertyChanged(nameof(RowState));
        OnPropertyChanged(nameof(CanCheck));
        OnPropertyChanged(nameof(CheckTooltip));
    }

    partial void OnModelsExpandedChanged(bool value) => OnPropertyChanged(nameof(ShowNoModels));

    partial void OnHasModelsChanged(bool value) => OnPropertyChanged(nameof(ShowNoModels));

    partial void OnIsOnChanged(bool value)
    {
        OnPropertyChanged(nameof(RowState));
        OnPropertyChanged(nameof(CanCheck));
        OnPropertyChanged(nameof(CheckTooltip));
        if (!_applying) _ = _owner.SetBackendEnabledAsync(this, value);
    }

    internal void Apply(BackendSummary b)
    {
        _applying = true;
        _rawStatus = b.Status;
        Name = b.Name;
        Address = b.Address;
        IsRemote = b.IsRemote;
        IsOn = b.Enabled;
        var evaluated = WorksWithStateModel.EvaluateRow(b.Status, b.Enabled, b.IsRemote, Busy);
        IsOffline = evaluated.IsOffline;
        StatusText = _s.Get(evaluated.StatusKey);
        StatusIsGood = evaluated.StatusIsGood;
        StatusNeedsAttention = evaluated.StatusNeedsAttention;
        StatusIsQuiet = evaluated.StatusIsQuiet;
        ModelCountText = WorksWithViewModel.CountText(_s, b.Models.Count);
        HasVersion = !string.IsNullOrWhiteSpace(b.Version);
        DetailText = HasVersion ? _s.Format("Vm_WwCountVersion", ModelCountText, b.Version!) : ModelCountText;
        HasKey = b.HasKey;
        KeyStateText = _s.Get(b.HasKey ? "Vm_WwKeySaved" : "Vm_WwKeyNone");
        ModelsToggleText = _s.Format("Vm_WwModelsToggle", b.Models.Count);
        NoModelsText = _s.Get("Vm_WwNoModels");
        HasModels = b.Models.Count > 0;
        AutoTest = _s.Format("Vm_WwAutoTest", b.Name);
        AutoRefresh = _s.Format("Vm_WwAutoRefresh", b.Name);
        AutoRemove = _s.Format("Vm_WwAutoRemove", b.Name);
        AutoSwitch = _s.Format("Vm_WwAutoSwitch", b.Name);
        AutoKey = _s.Format("Vm_WwAutoKey", b.Name);
        AutoSaveKey = _s.Format("Vm_WwAutoSaveKey", b.Name);
        AutoRemoveKey = _s.Format("Vm_WwAutoRemoveKey", b.Name);
        AutoModels = _s.Format("Vm_WwAutoModels", b.Name);
        OnPropertyChanged(nameof(RowState));
        OnPropertyChanged(nameof(CanCheck));
        OnPropertyChanged(nameof(CheckTooltip));
        ApplyModels(b.Models, IsOffline);
        _applying = false;
    }

    private void ApplyModels(List<BackendModelSummary> models, bool backendOffline)
    {
        // Same models in the same order: update in place, so a ticked box keeps the keyboard focus.
        if (Models.Count == models.Count && Models.Select(m => m.RawId).SequenceEqual(models.Select(m => m.RawId)))
        {
            for (var i = 0; i < models.Count; i++) Models[i].Apply(models[i], backendOffline);
            return;
        }

        Models.Clear();
        foreach (var m in models)
        {
            var row = new BackendModelRowViewModel(this, _s, m);
            if (backendOffline) row.Apply(m, backendOffline: true);
            Models.Add(row);
        }
    }

    internal Task SetModelFlagsAsync(BackendModelFlagsCommand command)
    {
        command.Id = Id;
        return _owner.SetModelFlagsAsync(command);
    }

    [RelayCommand] private Task TestAsync() => _owner.TestAsync(this);

    [RelayCommand] private Task RefreshAsync() => _owner.RefreshAsync(this);

    [RelayCommand] private Task RemoveAsync() => _owner.RemoveAsync(this);

    /// <summary>Saves the key typed in the box. The text is passed through and never kept in a property.</summary>
    [RelayCommand] private Task SaveKeyAsync(string? key) => _owner.SetKeyAsync(this, key);

    [RelayCommand] private Task RemoveKeyAsync() => _owner.SetKeyAsync(this, null);
}

/// <summary>One paired Portal AI Host peer backend card on the Works with page.</summary>
public sealed partial class PeerHostRowViewModel : ObservableObject
{
    private readonly WorksWithViewModel _owner;
    private readonly IStrings _s;
    private bool _applying;

    internal PeerHostRowViewModel(WorksWithViewModel owner, IStrings s, PeerHostSummary p)
    {
        _owner = owner;
        _s = s;
        Id = p.Id;
        Apply(p);
    }

    public string Id { get; }

    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _address = "";
    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private bool _statusIsGood;
    [ObservableProperty] private bool _statusNeedsAttention;
    [ObservableProperty] private bool _statusIsQuiet;
    [ObservableProperty] private bool _isOffline;
    [ObservableProperty] private string _offlineChipText = "";
    [ObservableProperty] private string _capabilitiesText = "";
    [ObservableProperty] private bool _isOn;
    [ObservableProperty] private bool _busy;
    [ObservableProperty] private string _autoSwitch = "";
    [ObservableProperty] private string _autoTest = "";
    [ObservableProperty] private string _autoRemove = "";

    public double CardOpacity => IsOffline ? 0.5 : 1.0;

    public bool NotBusy => !Busy;

    partial void OnIsOfflineChanged(bool value) => OnPropertyChanged(nameof(CardOpacity));

    partial void OnBusyChanged(bool value) => OnPropertyChanged(nameof(NotBusy));

    partial void OnIsOnChanged(bool value)
    {
        if (!_applying) _ = _owner.SetPeerHostEnabledAsync(this, value);
    }

    internal void Apply(PeerHostSummary p)
    {
        _applying = true;
        Name = p.Name;
        Address = $"{p.Address}:{p.Port}";
        IsOn = p.Enabled;
        IsOffline = p.Enabled && p.Status is BackendStatuses.NotRunning or BackendStatuses.Error;
        OfflineChipText = _s.Get("Vm_WwStatusOffline");
        (StatusText, StatusIsGood, StatusNeedsAttention, StatusIsQuiet) = IsOffline
            ? (_s.Get("Vm_WwStatusOffline"), false, false, true)
            : p.Status switch
            {
                BackendStatuses.Running => (_s.Get("Vm_WwStatusRunning"), true, false, false),
                BackendStatuses.Disabled => (_s.Get("Vm_WwStatusOff"), false, false, true),
                BackendStatuses.NeedsKey => (_s.Get("Vm_WwStatusNeedsKey"), false, true, false),
                BackendStatuses.Error => (_s.Get("Vm_WwStatusError"), false, true, false),
                _ => (_s.Get("Vm_WwStatusUnknown"), false, false, true),
            };

        var caps = new List<string>();
        if (p.SupportsChat) caps.Add(_s.Get("Vm_WwPeerCapChat"));
        if (p.SupportsImage) caps.Add(_s.Get("Vm_WwPeerCapImage"));
        if (p.SupportsVideo) caps.Add(_s.Get("Vm_WwPeerCapVideo"));
        if (p.SupportsSpeech) caps.Add(_s.Get("Vm_WwPeerCapSpeech"));
        CapabilitiesText = string.Join(_s.Get("Vm_WwListSeparator"), caps);
        AutoSwitch = _s.Format("Vm_WwPeerAutoSwitch", p.Name);
        AutoTest = _s.Format("Vm_WwPeerAutoTest", p.Name);
        AutoRemove = _s.Format("Vm_WwPeerAutoRemove", p.Name);
        _applying = false;
    }

    [RelayCommand] private Task TestAsync() => _owner.TestPeerHostAsync(this);

    [RelayCommand] private Task RemoveAsync() => _owner.RemovePeerHostAsync(this);
}
