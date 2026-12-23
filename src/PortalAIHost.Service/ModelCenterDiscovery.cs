using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Discovery;
using Portal.AiHost.Core.Settings;
using Portal.AiHost.Core.Store;
using Portal.AiHost.Platform.Windows.Pipes;

namespace PortalAIHost.Service;

internal sealed partial class ModelCenter
{
    private readonly object _discoverySync = new();
    private readonly CancellationTokenSource _discoveryLifetime = new();
    private readonly HashSet<string> _dismissedPaths = new(StringComparer.OrdinalIgnoreCase);
    private CancellationTokenSource? _userDiscoveryCts;
    private Task _startupDiscoveryTask = Task.CompletedTask;
    private Task _userDiscoveryTask = Task.CompletedTask;

    /// <summary>Push sink for discovery progress events (set by <see cref="HostShell"/>).</summary>
    public Func<DiscoveryProgressEvent, Task>? PushDiscovery { get; init; }

    /// <summary>Optional path to persist dismissed external model paths so startup auto-detect does not re-add removed items.</summary>
    public string? DismissedPathsFile { get; init; }

    /// <summary>Startup discovery options passed by HostShell, used to bound split-set search roots (and test overrides).</summary>
    public DiscoveryOptions? StartupDiscoveryOptions { get; set; }

    internal IReadOnlyList<string> SearchRootsForSplitDiscovery(DiscoveryOptions? options = null)
    {
        var effective = options ?? StartupDiscoveryOptions;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var roots = new List<string>();
        void Add(string? p)
        {
            if (string.IsNullOrWhiteSpace(p))
            {
                return;
            }

            try
            {
                var full = Path.GetFullPath(p);
                if (seen.Add(full) && Directory.Exists(full))
                {
                    roots.Add(full);
                }
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
            }
        }

        // Prefer user-watched folders first, then our own models folder, then other known locations.
        foreach (var w in _settings().WatchedModelFolders ?? [])
        {
            Add(w);
        }

        if (effective is not null)
        {
            foreach (var w in effective.WatchedFolders)
            {
                Add(w);
            }
        }

        Add(_store?.Location.Path);
        Add(effective?.ExcludeStoreRoot);

        if (effective?.KnownLocationsOverride is { } overrides)
        {
            foreach (var loc in overrides)
            {
                Add(loc.Path);
            }
        }
        else
        {
            foreach (var loc in ModelDiscoveryScanner.DefaultKnownLocations())
            {
                Add(loc.Path);
            }
        }

        return roots;
    }

    private bool _dismissedUnread;

    internal void LoadDismissedPaths()
    {
        if (string.IsNullOrEmpty(DismissedPathsFile) || !File.Exists(DismissedPathsFile))
        {
            return;
        }

        try
        {
            var list = JsonSerializer.Deserialize(File.ReadAllBytes(DismissedPathsFile), ServiceJsonContext.Default.ListString);
            lock (_discoverySync)
            {
                _dismissedPaths.Clear();
                foreach (var p in list ?? [])
                {
                    // A null character is valid in JSON but not in a path. Skipped here: this runs while the host starts.
                    if (!string.IsNullOrWhiteSpace(p) && !p.Contains('\0'))
                    {
                        _dismissedPaths.Add(Path.GetFullPath(p));
                    }
                    else
                    {
                        _dismissedUnread = true;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _dismissedUnread = true;
        }

        if (_dismissedUnread)
        {
            System.Diagnostics.Trace.WriteLine("Portal AI Host: the list of removed models could not be read in full.");
        }
    }

    private void RememberDismissedExternal(StoredModel model)
    {
        var paths = model.Files.Select(f => f.Path).Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        if (paths.Count == 0)
        {
            return;
        }

        List<string> snapshot;
        lock (_discoverySync)
        {
            foreach (var p in paths)
            {
                _dismissedPaths.Add(Path.GetFullPath(p));
            }

            snapshot = [.. _dismissedPaths];
        }

        SaveDismissedPaths(snapshot);
    }

    private void ClearDismissedPath(string filePath)
    {
        List<string>? snapshot = null;
        var full = Path.GetFullPath(filePath);
        lock (_discoverySync)
        {
            if (_dismissedPaths.Remove(full))
            {
                snapshot = [.. _dismissedPaths];
            }
        }

        if (snapshot is not null)
        {
            SaveDismissedPaths(snapshot);
        }
    }

    internal void ClearDismissedUnder(string? folder)
    {
        List<string>? snapshot = null;
        lock (_discoverySync)
        {
            if (string.IsNullOrWhiteSpace(folder))
            {
                if (_dismissedPaths.Count > 0)
                {
                    _dismissedPaths.Clear();
                    snapshot = [];
                }
            }
            else
            {
                var root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar);
                var removed = _dismissedPaths.RemoveWhere(p =>
                    string.Equals(p, root, StringComparison.OrdinalIgnoreCase)
                    || p.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
                if (removed > 0)
                {
                    snapshot = [.. _dismissedPaths];
                }
            }
        }

        if (snapshot is not null)
        {
            SaveDismissedPaths(snapshot);
        }
    }

    private void SaveDismissedPaths(List<string> snapshot)
    {
        if (string.IsNullOrEmpty(DismissedPathsFile))
        {
            return;
        }

        try
        {
            // A file that could not be read in full is kept as a copy before the first save replaces it. No copy: no save.
            if (_dismissedUnread && File.Exists(DismissedPathsFile))
            {
                AtomicFile.CopyToUniqueBackupOnce(DismissedPathsFile,
                    Path.GetFileNameWithoutExtension(DismissedPathsFile) + ".unreadable.bak");
            }

            AtomicFile.WriteAllBytes(DismissedPathsFile,
                JsonSerializer.SerializeToUtf8Bytes(snapshot, ServiceJsonContext.Default.ListString));
            _dismissedUnread = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.WriteLine("Portal AI Host: the list of removed models could not be saved.");
        }
    }

    private IReadOnlyList<DiscoveredModelEntry> FilterDismissed(IReadOnlyList<DiscoveredModelEntry> found)
    {
        lock (_discoverySync)
        {
            if (_dismissedPaths.Count == 0)
            {
                return found;
            }

            return found.Where(e => !_dismissedPaths.Contains(Path.GetFullPath(e.FilePath))).ToList();
        }
    }

    /// <summary>
    /// Runs the startup background auto-detect of known app locations (hard 3 s limit total).
    /// Never blocks startup or the UI; cancels cleanly at the limit and surfaces what was found so far.
    /// </summary>
    public Task StartStartupDiscoveryAsync(DiscoveryOptions? options = null)
    {
        if (_disposed || _store is not IModelStoreDiscovery)
        {
            return Task.CompletedTask;
        }

        LoadDismissedPaths();
        var effective = BuildOptions(options);
        StartupDiscoveryOptions = effective;
        var token = _discoveryLifetime.Token;
        var task = Task.Run(() => RunStartupDiscoveryAsync(effective, token), CancellationToken.None);
        task.Observe("model.startup_discovery");
        lock (_discoverySync)
        {
            _startupDiscoveryTask = task;
        }

        return task;
    }

    private async Task RunStartupDiscoveryAsync(DiscoveryOptions options, CancellationToken ct)
    {
        try
        {
            var searchRoots = SearchRootsForSplitDiscovery(options);
            var watchedFolders = (_settings().WatchedModelFolders ?? [])
                .Concat(options.WatchedFolders)
                .Where(w => !string.IsNullOrWhiteSpace(w))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (_store is IModelStoreDiscovery reconcile)
            {
                var reconciled = await reconcile.ReconcileStartupAsync(searchRoots, watchedFolders, ct).ConfigureAwait(false);
                if (reconciled.ChangedModels.Count > 0 || reconciled.IdRedirects.Count > 0)
                {
                    _lastStored = null;
                    if (Hooks?.ReconcileActive is { } reconcileActive)
                    {
                        await reconcileActive(reconciled.IdRedirects, ct).ConfigureAwait(false);
                    }
                    else if (Hooks?.RefreshActive is { } refreshActive)
                    {
                        await refreshActive(ct).ConfigureAwait(false);
                    }

                    await PushDiscoveryAsync(new DiscoveryProgressEvent
                    {
                        State = StoreStates.Done,
                        Fraction = 1,
                        FoundCount = reconciled.ChangedModels.Count,
                    }).ConfigureAwait(false);
                }
            }

            if (_store is IModelStoreDiscovery revalidate)
            {
                // Entries marked unsupported by an older, stricter check may be usable now; no user action needed.
                var fixedModels = await revalidate.RevalidateUnsupportedAsync(ct).ConfigureAwait(false);
                if (fixedModels.Count > 0)
                {
                    _lastStored = null;
                    await PushDiscoveryAsync(new DiscoveryProgressEvent
                    {
                        State = StoreStates.Done,
                        Fraction = 1,
                        FoundCount = fixedModels.Count,
                    }).ConfigureAwait(false);
                }
            }

            var result = await ModelDiscoveryScanner.ScanKnownLocationsAsync(options, progress: null, ct).ConfigureAwait(false);
            if (_disposed || ct.IsCancellationRequested)
            {
                return;
            }

            var filtered = FilterDismissed(result.Models);
            if (_store is IModelStoreDiscovery discovery && filtered.Count > 0)
            {
                var registered = await discovery.RegisterDiscoveredAsync(filtered, ct).ConfigureAwait(false);
                if (registered.Count > 0)
                {
                    // Run reconciliation once more in case a freshly discovered entry can complete/merge an existing set.
                    var postReconcile = await discovery.ReconcileStartupAsync(searchRoots, watchedFolders, ct).ConfigureAwait(false);
                    if (Hooks?.ReconcileActive is { } reconcileActive)
                    {
                        await reconcileActive(postReconcile.IdRedirects, ct).ConfigureAwait(false);
                    }
                    else if (Hooks?.RefreshActive is { } refreshActive
                        && (postReconcile.IdRedirects.Count > 0 || postReconcile.ChangedModels.Count > 0))
                    {
                        await refreshActive(ct).ConfigureAwait(false);
                    }

                    _lastStored = null;
                    await PushDiscoveryAsync(new DiscoveryProgressEvent
                    {
                        State = StoreStates.Done,
                        Fraction = 1,
                        FoundCount = registered.Count,
                    }).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            BackgroundTasks.Breadcrumb("model.startup_discovery_error");
        }
    }

    /// <summary>
    /// Starts a 60 s deep drive scan or a single-folder scan in the background.
    /// Progress and completion arrive via <see cref="ControlTypes.EventDiscoveryProgress"/>.
    /// </summary>
    public async Task<Task> StartUserDiscoveryAsync(bool deepDriveScan, string? folder, DiscoveryOptions? options = null, IReadOnlyList<string>? rootsOverride = null)
    {
        if (_disposed)
        {
            throw new ControlPipeException(ErrorCodes.HostStopping, "The host is shutting down.");
        }

        if (_store is not IModelStoreDiscovery discovery)
        {
            throw new ControlPipeException(ErrorCodes.FeatureDisabled, "The models folder is not available.");
        }

        CancellationTokenSource cts;
        lock (_discoverySync)
        {
            if (_userDiscoveryCts is not null)
            {
                throw new ControlPipeException(ErrorCodes.InvalidRequest, "A model search is already running.");
            }

            cts = CancellationTokenSource.CreateLinkedTokenSource(_discoveryLifetime.Token);
            _userDiscoveryCts = cts;
        }

        ClearDismissedUnder(deepDriveScan ? null : folder);
        var effective = BuildOptions(options);
        try
        {
            await PushDiscoveryAsync(new DiscoveryProgressEvent
            {
                State = StoreStates.Running,
                Fraction = 0,
                CurrentLocation = folder,
            }).ConfigureAwait(false);
        }
        catch
        {
            EndUserDiscovery(cts);
            throw;
        }

        var task = Task.Run(() => RunUserDiscoveryAsync(discovery, deepDriveScan, folder, effective, rootsOverride, cts), CancellationToken.None);
        lock (_discoverySync)
        {
            _userDiscoveryTask = task;
        }

        return task;
    }

    private async Task RunUserDiscoveryAsync(
        IModelStoreDiscovery discovery,
        bool deepDriveScan,
        string? folder,
        DiscoveryOptions options,
        IReadOnlyList<string>? rootsOverride,
        CancellationTokenSource cts)
    {
        try
        {
            var progress = new SyncDiscoveryProgress(p => PushDiscoveryAsync(new DiscoveryProgressEvent
            {
                State = StoreStates.Running,
                Fraction = p.Fraction,
                ScannedDirectories = p.ScannedDirectories,
                FoundCount = p.FoundCount,
                CurrentLocation = p.CurrentLocation,
            }).Observe("model.discovery_progress"));

            var result = deepDriveScan
                ? await ModelDiscoveryScanner.ScanDrivesAsync(options, rootsOverride, progress, cts.Token).ConfigureAwait(false)
                : await ModelDiscoveryScanner.ScanFolderAsync(folder ?? "", DiscoverySources.Watched, options.ExcludeStoreRoot, progress, cts.Token).ConfigureAwait(false);

            if (result.Models.Count > 0 && !_disposed)
            {
                await discovery.RegisterDiscoveredAsync(result.Models, CancellationToken.None).ConfigureAwait(false);
                _lastStored = null;
            }

            await PushDiscoveryAsync(new DiscoveryProgressEvent
            {
                State = result.Cancelled ? StoreStates.Cancelled : StoreStates.Done,
                Fraction = 1,
                FoundCount = result.Models.Count,
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await PushDiscoveryAsync(new DiscoveryProgressEvent
            {
                State = StoreStates.Cancelled,
                Fraction = 1,
            }).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            await PushDiscoveryAsync(new DiscoveryProgressEvent
            {
                State = StoreStates.Failed,
                Message = ex.Message,
            }).ConfigureAwait(false);
        }
        finally
        {
            EndUserDiscovery(cts);
        }
    }

    public void CancelDiscovery()
    {
        lock (_discoverySync)
        {
            try
            {
                _userDiscoveryCts?.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    private void EndUserDiscovery(CancellationTokenSource cts)
    {
        lock (_discoverySync)
        {
            if (ReferenceEquals(_userDiscoveryCts, cts))
            {
                _userDiscoveryCts = null;
            }
        }

        cts.Dispose();
    }

    private DiscoveryOptions BuildOptions(DiscoveryOptions? overrideOptions)
    {
        var watched = _settings().WatchedModelFolders ?? [];
        if (overrideOptions is null)
        {
            return new DiscoveryOptions
            {
                ExcludeStoreRoot = _store?.Location.Path,
                WatchedFolders = watched,
            };
        }

        return new DiscoveryOptions
        {
            StartupTimeout = overrideOptions.StartupTimeout,
            DeepScanTimeout = overrideOptions.DeepScanTimeout,
            DeepScanMinBytes = overrideOptions.DeepScanMinBytes,
            ExcludeStoreRoot = overrideOptions.ExcludeStoreRoot ?? _store?.Location.Path,
            WatchedFolders = overrideOptions.WatchedFolders.Count > 0 ? overrideOptions.WatchedFolders : watched,
            KnownLocationsOverride = overrideOptions.KnownLocationsOverride,
        };
    }

    private Task PushDiscoveryAsync(DiscoveryProgressEvent e)
    {
        if (PushDiscovery is not { } sink)
        {
            return Task.CompletedTask;
        }

        try
        {
            return sink(e);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return Task.CompletedTask;
        }
    }

    private async Task DisposeDiscoveryAsync()
    {
        try
        {
            _discoveryLifetime.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        Task startup;
        Task user;
        lock (_discoverySync)
        {
            startup = _startupDiscoveryTask;
            user = _userDiscoveryTask;
        }

        try
        {
            await Task.WhenAll(startup, user).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
        }

        _discoveryLifetime.Dispose();
    }

    private sealed class SyncDiscoveryProgress(Action<DiscoveryScanProgress> report) : IProgress<DiscoveryScanProgress>
    {
        public void Report(DiscoveryScanProgress value) => report(value);
    }
}
