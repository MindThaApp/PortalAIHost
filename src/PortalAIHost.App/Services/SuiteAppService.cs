using Portal.AppDirectory;

namespace PortalAIHost.App.Services;

/// <summary>
/// Coordinates the Portal suite app catalog, optional silent HTTPS refresh, non-blocking installed-app detection,
/// Store/app launches, contextual suggestions, and persisted per-app dismissal.
/// </summary>
public sealed class SuiteAppService
{
    private readonly ISuiteAppPlatform _platform;
    private readonly IAppSuggestionDismissalStore _dismissals;
    private readonly AppDirectoryRefreshService? _refresher;
    private readonly bool _enableBackgroundRefresh;
    private readonly Lock _gate = new();

    private AppDirectoryCatalog _catalog;
    private IReadOnlyDictionary<string, AppInstallStatus> _installStates = new Dictionary<string, AppInstallStatus>(StringComparer.OrdinalIgnoreCase);
    private Task? _detectTask;
    private int _refreshStarted;

    public SuiteAppService(
        AppDirectoryCatalog catalog,
        ISuiteAppPlatform platform,
        IAppSuggestionDismissalStore dismissals,
        AppDirectoryRefreshService? refresher = null,
        bool enableBackgroundRefresh = false)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(platform);
        ArgumentNullException.ThrowIfNull(dismissals);
        _catalog = catalog;
        _platform = platform;
        _dismissals = dismissals;
        _refresher = refresher;
        _enableBackgroundRefresh = enableBackgroundRefresh;
        _dismissals.Changed += () => StateChanged?.Invoke();
    }

    public AppDirectoryCatalog Catalog
    {
        get
        {
            lock (_gate) return _catalog;
        }
    }

    public IAppSuggestionDismissalStore Dismissals => _dismissals;

    public bool HasDetected { get; private set; }

    public bool IsDetecting { get; private set; }

    public bool HasDismissedSuggestions => _dismissals.DismissedIds.Count > 0;

    public event Action? StateChanged;

    public static SuiteAppService CreateNoOp() =>
        new(AppDirectoryCatalog.LoadEmbedded(), new FakeSuiteAppPlatform(), new MemoryAppSuggestionDismissalStore());

    public IReadOnlyList<PortalAppEntry> GetLiveCompanionApps() =>
        Catalog.GetVisibleApps(AppDirectoryConstants.AiHostId, AppDirectoryConstants.AiHostStoreProductId);

    public bool IsInstalled(string appId)
    {
        lock (_gate)
        {
            return _installStates.TryGetValue(appId, out var status) && status.IsInstalled;
        }
    }

    public IReadOnlyList<PortalAppEntry> GetHomeCompanionApps(AppearancePrefs appearance)
    {
        var max = AppDiscoveryPolicy.MaxHomeCompanionApps(ToDensity(appearance.Density));
        var visible = GetLiveCompanionApps();
        return visible
            .OrderBy(a => IsInstalled(a.Id) ? 1 : 0)
            .ThenBy(a => a.SortOrder)
            .Take(max)
            .ToList();
    }

    public IReadOnlyList<PortalAppEntry> GetContextualSuggestions(string? trigger, AppearancePrefs appearance)
    {
        var density = ToDensity(appearance.Density);
        var max = AppDiscoveryPolicy.MaxContextualSuggestions(density);
        return Catalog.GetContextualSuggestions(
            trigger,
            _dismissals.DismissedIds,
            installedIds: null,
            excludeAppId: AppDirectoryConstants.AiHostId,
            excludeStoreProductId: AppDirectoryConstants.AiHostStoreProductId,
            maxCount: max);
    }

    public static bool ShowContextualDescription(AppearancePrefs appearance) =>
        AppDiscoveryPolicy.ShowContextualDescription(ToDensity(appearance.Density));

    public static AppDiscoveryDensity ToDensity(DensityChoice density) => density switch
    {
        // Four window densities, three discovery levels, in order.
        DensityChoice.Dense or DensityChoice.Compact => AppDiscoveryDensity.Compact,
        DensityChoice.Comfortable => AppDiscoveryDensity.Standard,
        DensityChoice.Spacious => AppDiscoveryDensity.Comfortable,
        _ => AppDiscoveryDensity.Standard,
    };

    /// <summary>Runs installed-app detection off the UI thread, deduplicating concurrent callers.</summary>
    public Task EnsureDetectedAsync(bool force = false, CancellationToken ct = default)
    {
        Task run;
        lock (_gate)
        {
            if (!force && HasDetected)
            {
                TriggerBackgroundRefreshOnce();
                return Task.CompletedTask;
            }

            if (!force && _detectTask is { IsCompleted: false } existing)
            {
                return existing;
            }

            IsDetecting = true;
            run = DetectCoreAsync(ct);
            _detectTask = run;
        }

        TriggerBackgroundRefreshOnce();
        return run;
    }

    private async Task DetectCoreAsync(CancellationToken ct)
    {
        try
        {
            var apps = GetLiveCompanionApps();
            var detected = await _platform.DetectInstalledAsync(apps, ct).ConfigureAwait(false);
            lock (_gate)
            {
                _installStates = new Dictionary<string, AppInstallStatus>(detected, StringComparer.OrdinalIgnoreCase);
                HasDetected = true;
                IsDetecting = false;
            }
        }
        catch (OperationCanceledException)
        {
            lock (_gate)
            {
                IsDetecting = false;
            }
        }
        finally
        {
            StateChanged?.Invoke();
        }
    }

    private void TriggerBackgroundRefreshOnce()
    {
        if (!_enableBackgroundRefresh || _refresher is null)
        {
            return;
        }

        if (Interlocked.Exchange(ref _refreshStarted, 1) != 0)
        {
            return;
        }

        _ = RefreshInBackgroundAsync();
    }

    private async Task RefreshInBackgroundAsync()
    {
        var current = Catalog;
        var updated = await _refresher!.RefreshAsync(current).ConfigureAwait(false);
        if (!ReferenceEquals(updated, current))
        {
            lock (_gate)
            {
                _catalog = updated;
            }

            await EnsureDetectedAsync(force: true).ConfigureAwait(false);
        }
    }

    public async Task<bool> ActivateAppAsync(PortalAppEntry app, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (!app.Live)
        {
            return false;
        }

        if (IsInstalled(app.Id))
        {
            return await _platform.LaunchAppAsync(app, ct).ConfigureAwait(false);
        }

        return await _platform.OpenStorePageAsync(app, ct).ConfigureAwait(false);
    }

    public void DismissSuggestion(string appId) => _dismissals.Dismiss(appId);

    public void ResetDismissals() => _dismissals.Reset();
}
