using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Portal.AppDirectory;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>One live companion app card row for the Apps page, Home card, or contextual suggestion strip.</summary>
public sealed partial class SuiteAppRowViewModel : ObservableObject
{
    private readonly SuiteAppService _service;
    private readonly IUiDispatcher _ui;
    private readonly IStrings _s;
    private readonly Action<string>? _onError;

    public SuiteAppRowViewModel(
        PortalAppEntry entry,
        SuiteAppService service,
        IUiDispatcher ui,
        IStrings strings,
        bool showDescription = true,
        Action<string>? onError = null)
    {
        Entry = entry;
        _service = service;
        _ui = ui;
        _s = strings;
        _onError = onError;
        Id = entry.Id;
        Name = entry.Name;
        var localizedTagline = strings.Get(entry.TaglineKey);
        Tagline = !string.IsNullOrEmpty(localizedTagline) && !string.Equals(localizedTagline, entry.TaglineKey, StringComparison.Ordinal)
            ? localizedTagline
            : entry.Tagline;
        IconGlyph = entry.IconGlyph;
        StoreProductId = entry.StoreProductId;
        ShowDescription = showDescription;
        SyncState();
    }

    public PortalAppEntry Entry { get; }
    public string Id { get; }
    public string Name { get; }
    public string Tagline { get; }
    public string IconGlyph { get; }
    public string StoreProductId { get; }
    public bool ShowDescription { get; }

    [ObservableProperty] private bool _isInstalled;
    [ObservableProperty] private bool _isChecking;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _actionLabel = "";
    [ObservableProperty] private string _actionAutomationName = "";
    [ObservableProperty] private string _actionTooltip = "";

    public bool CanActivate => !IsChecking && !IsBusy;
    public string DismissLabel => _s.Get("Vm_SuiteAppDismiss");
    public string DismissAutomationName => _s.Format("Vm_SuiteAppAutoDismiss", Name);

    partial void OnIsCheckingChanged(bool value) => OnPropertyChanged(nameof(CanActivate));
    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(CanActivate));

    /// <summary>Updates status and CTA text from <see cref="SuiteAppService"/> without flashing stale status.</summary>
    public void SyncState()
    {
        var checking = !_service.HasDetected && _service.IsDetecting;
        var installed = _service.HasDetected && _service.IsInstalled(Id);
        IsChecking = checking;
        IsInstalled = installed;
        if (checking)
        {
            ActionLabel = _s.Get("Vm_SuiteAppChecking");
            ActionAutomationName = _s.Format("Vm_SuiteAppAutoChecking", Name);
            ActionTooltip = Tagline;
        }
        else if (installed)
        {
            ActionLabel = _s.Get("Vm_SuiteAppInstalledOpen");
            ActionAutomationName = _s.Format("Vm_SuiteAppAutoOpen", Name);
            ActionTooltip = _s.Format("Vm_SuiteAppTipOpen", Name, Tagline);
        }
        else
        {
            ActionLabel = _s.Get("Vm_SuiteAppGetInStore");
            ActionAutomationName = _s.Format("Vm_SuiteAppAutoGet", Name);
            ActionTooltip = _s.Format("Vm_SuiteAppTipGet", Name, Tagline);
        }
    }

    [RelayCommand]
    private async Task ActivateAsync()
    {
        if (!CanActivate) return;
        IsBusy = true;
        try
        {
            var ok = await _service.ActivateAppAsync(Entry).ConfigureAwait(false);
            if (!ok)
            {
                _ui.Post(() => _onError?.Invoke(_s.Format("Vm_SuiteAppLaunchFailed", Name)));
            }
        }
        finally
        {
            _ui.Post(() => IsBusy = false);
        }
    }

    [RelayCommand]
    private void Dismiss() => _service.DismissSuggestion(Id);
}

/// <summary>Dedicated "Apps" page showing all live Portal suite apps (excluding self and all live=false apps).</summary>
public sealed partial class SuiteAppsViewModel : ObservableObject, IDisposable
{
    private readonly SuiteAppService _service;
    private readonly IUiDispatcher _ui;
    private readonly IStrings _s;

    public SuiteAppsViewModel(SuiteAppService service, IUiDispatcher ui, IStrings strings)
    {
        _service = service;
        _ui = ui;
        _s = strings;
        _service.StateChanged += OnServiceStateChanged;
        RebuildRows();
        UpdatePageState();
    }

    public ObservableCollection<SuiteAppRowViewModel> Apps { get; } = [];

    [ObservableProperty] private bool _isDetecting;
    [ObservableProperty] private bool _hasError;
    [ObservableProperty] private string _errorMessage = "";
    [ObservableProperty] private bool _hasDismissedSuggestions;

    public bool HasApps => Apps.Count > 0;
    public SuiteAppsStateView PageState { get; private set; } = SuiteAppsStateModel.Evaluate(false, null, 0, 0, false);
    public string StateStatusText => PageState.State == SuiteAppsPageState.LaunchError
        ? PageState.DefaultStatusText
        : ResolveText(PageState.StatusKey, PageState.DefaultStatusText);
    public bool ShowStatusBar => PageState.ShowStatusBar;
    public bool IsStatusError => PageState.IsStatusError;
    public bool CanRefresh => PageState.CanRefresh;
    public string RefreshTooltip => ResolveText(PageState.RefreshTooltipKey, PageState.DefaultRefreshTooltip);
    public bool ShowAppsList => PageState.ShowAppsList;
    public bool ShowEmptyState => PageState.ShowEmptyState;
    public bool ShowResetDismissals => PageState.ShowResetDismissals;
    public bool HasPrimaryAction => PageState.HasPrimaryAction;
    public string PrimaryActionLabel => PageState.PrimaryActionKey is { } key
        ? ResolveText(key, PageState.DefaultPrimaryActionText ?? "")
        : "";

    partial void OnIsDetectingChanged(bool value) => UpdatePageState();
    partial void OnHasErrorChanged(bool value) => UpdatePageState();
    partial void OnErrorMessageChanged(string value) => UpdatePageState();
    partial void OnHasDismissedSuggestionsChanged(bool value) => UpdatePageState();

    public async Task LoadAsync()
    {
        _ui.Post(() => IsDetecting = !_service.HasDetected || _service.IsDetecting);
        await _service.EnsureDetectedAsync().ConfigureAwait(false);
        _ui.Post(RebuildRows);
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        if (!CanRefresh) return;
        _ui.Post(() =>
        {
            ErrorMessage = "";
            HasError = false;
            IsDetecting = true;
        });
        await _service.EnsureDetectedAsync(force: true).ConfigureAwait(false);
        _ui.Post(RebuildRows);
    }

    [RelayCommand]
    private void ResetDismissals() => _service.ResetDismissals();

    private void OnServiceStateChanged() => _ui.Post(RebuildRows);

    private void RebuildRows()
    {
        IsDetecting = _service.IsDetecting;
        HasDismissedSuggestions = _service.HasDismissedSuggestions;
        var entries = _service.GetLiveCompanionApps();
        if (Apps.Count != entries.Count || !Apps.Select(a => a.Id).SequenceEqual(entries.Select(e => e.Id), StringComparer.OrdinalIgnoreCase))
        {
            Apps.Clear();
            foreach (var entry in entries)
            {
                Apps.Add(new SuiteAppRowViewModel(entry, _service, _ui, _s, showDescription: true, SetError));
            }
            OnPropertyChanged(nameof(HasApps));
        }
        else
        {
            foreach (var row in Apps)
            {
                row.SyncState();
            }
        }
        UpdatePageState();
    }

    private void UpdatePageState()
    {
        var installedCount = Apps.Count(a => a.IsInstalled);
        PageState = SuiteAppsStateModel.Evaluate(
            isDetecting: IsDetecting,
            errorMessage: HasError ? ErrorMessage : null,
            appCount: Apps.Count,
            installedCount: installedCount,
            hasDismissedSuggestions: HasDismissedSuggestions);
        OnPropertyChanged(nameof(PageState));
        OnPropertyChanged(nameof(StateStatusText));
        OnPropertyChanged(nameof(ShowStatusBar));
        OnPropertyChanged(nameof(IsStatusError));
        OnPropertyChanged(nameof(CanRefresh));
        OnPropertyChanged(nameof(RefreshTooltip));
        OnPropertyChanged(nameof(ShowAppsList));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(ShowResetDismissals));
        OnPropertyChanged(nameof(HasPrimaryAction));
        OnPropertyChanged(nameof(PrimaryActionLabel));
    }

    private string ResolveText(string key, string fallback)
    {
        var value = _s.Get(key);
        return !string.IsNullOrEmpty(value) && !string.Equals(value, key, StringComparison.Ordinal) ? value : fallback;
    }

    private void SetError(string message)
    {
        ErrorMessage = message;
        HasError = !string.IsNullOrEmpty(message);
    }

    public void Dispose() => _service.StateChanged -= OnServiceStateChanged;
}

/// <summary>Contextual dismissible companion app suggestions placed gently on relevant pages.</summary>
public sealed partial class ContextualSuggestionsViewModel : ObservableObject, IDisposable
{
    private readonly SuiteAppService _service;
    private readonly IAppState _state;
    private readonly IUiDispatcher _ui;
    private readonly IStrings _s;
    private string? _trigger;

    public ContextualSuggestionsViewModel(SuiteAppService service, IAppState state, IUiDispatcher ui, IStrings strings, string? initialTrigger = null)
    {
        _service = service;
        _state = state;
        _ui = ui;
        _s = strings;
        _trigger = initialTrigger;
        _service.StateChanged += OnServiceChanged;
        Refresh();
    }

    public ObservableCollection<SuiteAppRowViewModel> Items { get; } = [];

    [ObservableProperty] private bool _hasSuggestions;
    [ObservableProperty] private bool _showDescription = true;
    [ObservableProperty] private bool _hasError;
    [ObservableProperty] private string _errorMessage = "";

    public void SetTrigger(string? trigger)
    {
        _trigger = trigger;
        Refresh();
    }

    public void Refresh()
    {
        var appearance = _state.Appearance;
        ShowDescription = SuiteAppService.ShowContextualDescription(appearance);
        var entries = _service.GetContextualSuggestions(_trigger, appearance);
        Items.Clear();
        foreach (var entry in entries)
        {
            Items.Add(new SuiteAppRowViewModel(entry, _service, _ui, _s, ShowDescription, SetError));
        }
        HasSuggestions = Items.Count > 0;
    }

    public void Dismiss(string appId) => _service.DismissSuggestion(appId);

    private void OnServiceChanged() => _ui.Post(Refresh);

    private void SetError(string message)
    {
        ErrorMessage = message;
        HasError = !string.IsNullOrEmpty(message);
    }

    public void Dispose() => _service.StateChanged -= OnServiceChanged;
}
