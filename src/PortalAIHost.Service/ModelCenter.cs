using System.Collections.Concurrent;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Catalogue;
using Portal.AiHost.Core.Download;
using Portal.AiHost.Core.Planning;
using Portal.AiHost.Core.Store;
using Portal.AiHost.Platform.Windows.Pipes;

namespace PortalAIHost.Service;

/// <summary>What the model center needs from the rest of the host for removing the active model and for moves. All optional.</summary>
internal sealed class ModelCenterHooks
{
    /// <summary>Stops the engine of a kind and clears its active model ("no model"). Never touches files.</summary>
    public Func<string, CancellationToken, Task>? ClearActive { get; init; }

    /// <summary>Makes another installed model the active one (the old engine stops).</summary>
    public Func<string, CancellationToken, Task>? Activate { get; init; }

    /// <summary>Stops every engine and waits until the store no longer marks a model as in use.</summary>
    public Func<CancellationToken, Task>? StopEngines { get; init; }

    /// <summary>Points the active models at the current store after a move.</summary>
    public Func<CancellationToken, Task>? RefreshActive { get; init; }

    /// <summary>Re-points active models (and active-models.json) after startup reconcile or split grouping merges/renames IDs.</summary>
    public Func<IReadOnlyDictionary<string, string>, CancellationToken, Task>? ReconcileActive { get; init; }

    /// <summary>After a move: saves the new models folder and forgets the old store folder in settings.</summary>
    public Action<string, string?>? ApplyMovedFolder { get; init; }

    /// <summary>Free bytes on the drive that holds a folder; defaults to the real drive.</summary>
    public Func<string, long>? FreeBytesOf { get; init; }

    public Func<StoreProgressEvent, Task>? PushStore { get; init; }

    /// <summary>While set, requests that need a model fail with this message instead of loading files that are being copied. Null clears it.</summary>
    public Action<string?>? SetMaintenance { get; init; }

    /// <summary>Records a folder in settings (the earlier-folders list) before anything is written there, so it is never an orphan.</summary>
    public Action<string>? RememberFolder { get; init; }

    /// <summary>Drops a folder from the earlier-folders list once nothing is left in it.</summary>
    public Action<string>? ForgetFolder { get; init; }

    public ModelNotes? Notes { get; init; }

    /// <summary>How long removing the active model waits for the engine to let go of the files.</summary>
    public TimeSpan UnloadWait { get; init; } = TimeSpan.FromSeconds(30);
}

/// <summary>
/// The models page behind the control pipe: catalogue plus installed models, downloads (start, pause, resume,
/// cancel) and remove. Files are only ever changed through the model store and the downloader, which keep to the
/// store rules (marker folder, recorded files only, external files only forgotten).
/// </summary>
internal sealed partial class ModelCenter : IAsyncDisposable
{
    private readonly IModelStore? _store;
    private readonly IReadOnlyList<CatalogueEntry>? _catalogue;
    private readonly ModelDownloader? _downloader;
    private readonly IHardwareProbe? _hardware;
    private readonly Func<HostSettings> _settings;
    private readonly Func<string, string?> _activeId;
    private readonly Func<string, bool> _isLoaded;
    private readonly List<IModelStore> _previous;
    private readonly Func<string, IModelStore> _openPrevious;
    private readonly Func<DownloadProgressEvent, Task> _push;
    private readonly ConcurrentDictionary<string, Running> _running = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _lastState = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _lastErrors = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (double? Speed, double? Eta)> _lastTelemetry = new(StringComparer.Ordinal);
    private readonly List<string> _queued = new();
    private readonly object _queueSync = new();
    private string? _activeDownloadId;
    private readonly object _profileSync = new();
    private readonly object _opSync = new();
    private CancellationTokenSource? _op;
    private string? _opName;
    private IReadOnlyList<StoredModel>? _lastStored;
    private Task<HardwareProfile>? _profile;
    private volatile bool _disposed;

    /// <param name="isLoaded">True while an engine still runs with that model (for example while it stops after a switch).</param>
    public ModelCenter(IModelStore? store, IReadOnlyList<CatalogueEntry>? catalogue, ModelDownloader? downloader,
        IHardwareProbe? hardware, Func<HostSettings> settings, Func<string, string?> activeId, Func<DownloadProgressEvent, Task> push,
        Func<string, bool>? isLoaded = null, IReadOnlyList<IModelStore>? previousStores = null,
        Func<string, IModelStore>? openPrevious = null)
    {
        _previous = previousStores?.ToList() ?? [];
        _openPrevious = openPrevious ?? (path => Portal.AiHost.Core.Store.ModelStore.Open(path));
        _store = store;
        _catalogue = catalogue;
        _downloader = downloader;
        _hardware = hardware;
        _settings = settings;
        _activeId = activeId;
        _isLoaded = isLoaded ?? (_ => false);
        _push = push;
    }

    /// <summary>Throws "models are being moved/checked" while a move or a check runs, so nothing changes the store meanwhile.</summary>
    public void AssertIdle()
    {
        lock (_opSync)
        {
            if (_op is not null)
            {
                throw new ControlPipeException(ErrorCodes.InvalidRequest,
                    BusyMessage());
            }
        }
    }

    private int _activating;

    /// <summary>
    /// Held while a model is being switched on: checks for a running move, check or clean and marks the activation in one
    /// step, so a clean cannot start (and remove that model) until it is done.
    /// </summary>
    public IDisposable EnterActivation()
    {
        lock (_opSync)
        {
            AssertIdle();
            _activating++;
        }

        return new ActivationGuard(this);
    }

    private sealed class ActivationGuard(ModelCenter owner) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0)
            {
                lock (owner._opSync)
                {
                    owner._activating--;
                }
            }
        }
    }

    /// <summary>Optional links to the rest of the host. Set once, right after construction.</summary>
    public ModelCenterHooks Hooks { get; init; } = new();

    /// <summary>
    /// Says whether the image and video engine (stable-diffusion.cpp) is installed. When it is not (an Arm PC, for example),
    /// its models are listed as not available instead of offering a download that could never run. Null: not checked.
    /// </summary>
    public Func<bool>? ImageVideoEnginePresent { get; init; }

    /// <summary>False when no trusted model list was loaded (fail closed): only installed models are listed.</summary>
    /// <summary>Image and video models for the stable-diffusion.cpp engine: they download like any other model.</summary>
    private static bool IsGenerationModel(CatalogueEntry e) =>
        (e.Engine == EngineKinds.StableDiffusionCpp && (e.Kind == ModelKinds.Image || e.Kind == ModelKinds.Video))
        || (e.Engine == "portal-upscale" && e.Kind == "upscale");

    public bool CatalogueAvailable => _catalogue is not null;

    /// <summary>Recommended upgrade over the active chat model, from the last listing or status check.</summary>
    public string? UpgradeModelId { get; private set; }

    public CatalogueEntry? Find(string id) => _catalogue?.FirstOrDefault(e => e.Id == id);

    public async Task<ModelListing> ListAsync(CancellationToken ct)
    {
        // A move holds the store's inventory for its whole run; the page keeps showing the last list meanwhile.
        var stored = _store is null ? []
            : _opName == StoreOperations.Move && _lastStored is { } cached ? cached
            : _lastStored = await _store.ListAsync(ct).ConfigureAwait(false);
        var byId = stored.ToDictionary(m => m.Id, StringComparer.Ordinal);
        var models = new List<CatalogueModelSummary>();
        var plans = await RecommendAsync(stored, ct).ConfigureAwait(false);

        var imageVideoEngine = ImageVideoEnginePresent?.Invoke() ?? true;
        // Catalogue entries, and any installed external copy matching the id.
        foreach (var e in _catalogue ?? [])
        {
            byId.TryGetValue(e.Id, out var s);
            plans.TryGetValue(e.Id, out var c);
            var installed = s is { IsComplete: true };
            var mainFile = MainFile(s);
            var missing = IsMissingModelFiles(s, mainFile);
            var splitInfo = s is null ? null : SplitGguf.SummarizeFiles(s.Files.Select(f => f.Path).ToList());
            var fit = FitOf(e.Kind, e.TotalBytes, e, e.MinVramGb);
            models.Add(new CatalogueModelSummary
            {
                FitsThisPcLevel = fit.Level, FitsThisPcReason = fit.Reason,
                UsesSharedMemory = fit.UsesSharedMemory || (c.Candidate?.Plan.UsesSharedMemory ?? false) || (c.Candidate?.Plan.RequiresSharedMemoryOptIn ?? false),
                SharedSpillBytes = Math.Max(fit.SharedSpillBytes, c.Candidate?.Plan.SharedSpillBytes ?? 0),
                Id = e.Id, DisplayName = e.DisplayName, Kind = e.Kind, Engine = e.Engine, SizeBytes = e.TotalBytes,
                Quality = e.Quality, Installed = installed, Active = _activeId(e.Kind) == e.Id,
                Category = e.EffectiveCategory, ComingSoon = !e.Available || !(CatalogueValidator.IsSupported(e) || IsGenerationModel(e))
                    || (!imageVideoEngine && e.Engine == EngineKinds.StableDiffusionCpp),
                MinVramGb = e.MinVramGb, RecommendedVramGb = e.RecommendedVramGb,
                Recommended = c.Best, FitsThisPc = c.Candidate?.Plan.Fits ?? (fit.Level != FitLevels.No), Reason = c.Candidate?.Reason,
                ExistingCopy = s is { Origin: ModelOrigin.External }, UserAdded = s is { UserAdded: true },
                DownloadState = installed ? null : DownloadStateFor(e.Id, s),
                QueuePosition = installed ? null : QueuePositionFor(e.Id),
                DownloadError = !installed && _lastErrors.TryGetValue(e.Id, out var dlErr) ? dlErr : null,
                SpeedBytesPerSecond = !installed && _running.ContainsKey(e.Id) && _lastTelemetry.TryGetValue(e.Id, out var tel) ? tel.Speed : null,
                EtaSeconds = !installed && _running.ContainsKey(e.Id) && _lastTelemetry.TryGetValue(e.Id, out var tel2) ? tel2.Eta : null,
                BytesDone = installed || s is null ? 0 : s.Files.Sum(f => f.SizeBytes),
                LastUsedAt = Hooks.Notes?.LastUsed(e.Id), FilePath = installed ? mainFile : null,
                Damaged = installed && Hooks.Notes?.DamagedReason(e.Id) is not null,
                DamagedReason = installed ? Hooks.Notes?.DamagedReason(e.Id) : null,
                AdviceSummary = e.Advice?.Summary,
                GoodFor = e.Advice is { GoodFor.Count: > 0 } a1 ? a1.GoodFor : null,
                Caveats = e.Advice is { Caveats.Count: > 0 } a2 ? a2.Caveats : null,
                AdviceHardware = e.Advice?.Hardware,
                MemoryNeededBytes = c.Candidate is { } cand
                    ? (cand.Plan.GpuBytes + cand.Plan.CpuBytes > 0 ? cand.Plan.GpuBytes + cand.Plan.CpuBytes : cand.NeededBytes)
                    : 0,
                LicenceName = string.IsNullOrEmpty(e.Licence?.Spdx) ? null : e.Licence.Spdx,
                LicenceUrl = string.IsNullOrEmpty(e.Licence?.Url) ? null : e.Licence.Url,
                SourceApp = s?.SourceApp,
                Missing = missing,
                UnsupportedReason = s?.UnsupportedReason,
                CommercialOk = e.Licence?.CommercialOk ?? false,
                BaseModelFamily = e.BaseModelFamily,
                SplitPartCount = splitInfo?.TotalParts ?? 0,
                MissingParts = splitInfo is { MissingParts.Count: > 0 } ? [.. splitInfo.MissingParts] : null,
            });
        }

        // Installed models that are not (or no longer) in the catalogue, for example files the user added in place.
        foreach (var s in stored.Where(s => _catalogue?.Any(e => e.Id == s.Id) != true))
        {
            var mainFile = MainFile(s);
            var missing = IsMissingModelFiles(s, mainFile);
            var splitInfo = SplitGguf.SummarizeFiles(s.Files.Select(f => f.Path).ToList());
            var fit = FitOf(s.Kind, s.TotalBytes);
            models.Add(new CatalogueModelSummary
            {
                FitsThisPcLevel = fit.Level, FitsThisPcReason = fit.Reason,
                UsesSharedMemory = fit.UsesSharedMemory,
                SharedSpillBytes = fit.SharedSpillBytes,
                Id = s.Id, DisplayName = s.DisplayName, Kind = s.Kind, Engine = s.Engine, SizeBytes = s.TotalBytes, Category = ModelCategories.FromKind(s.Kind),
                Installed = s.IsComplete, Active = _activeId(s.Kind) == s.Id, FitsThisPc = !missing && s.UnsupportedReason is null,
                ExistingCopy = s.Origin == ModelOrigin.External, UserAdded = s.UserAdded,
                DownloadState = s.IsComplete ? null : DownloadStateFor(s.Id, s),
                QueuePosition = s.IsComplete ? null : QueuePositionFor(s.Id),
                DownloadError = !s.IsComplete && _lastErrors.TryGetValue(s.Id, out var sDlErr) ? sDlErr : null,
                BytesDone = s.IsComplete ? 0 : s.Files.Sum(f => f.SizeBytes),
                LastUsedAt = Hooks.Notes?.LastUsed(s.Id), FilePath = s.IsComplete ? mainFile : null,
                SourceApp = s.SourceApp,
                Missing = missing,
                UnsupportedReason = s.UnsupportedReason,
                SplitPartCount = splitInfo?.TotalParts ?? 0,
                MissingParts = splitInfo is { MissingParts.Count: > 0 } ? [.. splitInfo.MissingParts] : null,
            });
        }

        // Models left in earlier models folders: listed so their space can be freed; remove only.
        IModelStore[] previousNow;
        lock (_previous)
        {
            previousNow = [.. _previous];
        }

        foreach (var old in previousNow)
        {
            IReadOnlyList<StoredModel> oldModels;
            try
            {
                oldModels = await old.ListAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var s in oldModels)
            {
                var fit = FitOf(s.Kind, s.TotalBytes);
                models.Add(new CatalogueModelSummary
                {
                    FitsThisPcLevel = fit.Level, FitsThisPcReason = fit.Reason,
                    Id = s.Id, DisplayName = s.DisplayName, Kind = s.Kind, Engine = s.Engine, SizeBytes = s.TotalBytes, Category = ModelCategories.FromKind(s.Kind),
                    Installed = s.IsComplete, FitsThisPc = true, ExistingCopy = s.Origin == ModelOrigin.External,
                    StoreFolder = old.Location.Path, FilePath = s.IsComplete ? MainFile(s) : null,
                });
            }
        }

        // Read-only in-place discovered LoRA files (e.g. ComfyUI loras / watched folders). Never copied or modified.
        var knownPaths = models.Where(m => m.FilePath is { Length: > 0 }).Select(m => m.FilePath!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var lora in Portal.AiHost.Core.Generation.LoraFolderScanner.Scan(
                     Portal.AiHost.Core.Generation.LoraFolderScanner.DefaultCandidateFolders(_store?.Location.Path)))
        {
            if (!knownPaths.Add(lora.FullPath))
            {
                continue;
            }

            models.Add(new CatalogueModelSummary
            {
                Id = lora.Id,
                DisplayName = lora.DisplayName,
                Kind = ModelKinds.Lora,
                Engine = EngineKinds.StableDiffusionCpp,
                Category = ModelCategories.Lora,
                SizeBytes = lora.SizeBytes,
                Installed = true,
                FitsThisPc = true,
                FitsThisPcLevel = FitLevels.Yes,
                ExistingCopy = true,
                ReadOnlyDiscovery = true,
                FilePath = lora.FullPath,
                BaseModelFamily = lora.BaseModelFamily,
                CommercialOk = true,
            });
        }

        var orphanSplitCount = _store is IModelStoreSplitMigration splitMig
            ? await splitMig.CountOrphanSplitGroupsAsync(ct).ConfigureAwait(false)
            : 0;

        var catalogueBytes = stored.Where(m => m.Origin == ModelOrigin.Catalogue).Sum(m => m.Files.Sum(f => f.SizeBytes));
        var linkedBytes = stored.Where(m => m.Origin == ModelOrigin.External).Sum(m => m.Files.Sum(f => f.SizeBytes))
            + models.Where(m => m.Installed && m.ExistingCopy && m.ReadOnlyDiscovery).Sum(m => m.SizeBytes);

        return new ModelListing
        {
            Models = models,
            ModelsFolder = _store?.Location.Path,
            FreeBytes = FreeBytes(),
            ModelsBytes = catalogueBytes,
            LinkedModelsBytes = linkedBytes,
            UpgradeModelId = UpgradeModelId,
            CatalogueAvailable = CatalogueAvailable,
            OrphanSplitCount = orphanSplitCount,
        };
    }

    public async Task<GroupSplitModelsResult> GroupSplitModelsAsync(CancellationToken ct)
    {
        if (_store is not IModelStoreSplitMigration migration)
        {
            return new GroupSplitModelsResult();
        }

        var result = await migration.GroupOrphanSplitModelsAsync(ct).ConfigureAwait(false);
        _lastStored = null;
        if (result.GroupedModelsCount > 0)
        {
            if (Hooks.ReconcileActive is not null)
            {
                await Hooks.ReconcileActive(result.IdRedirects, ct).ConfigureAwait(false);
            }
            else if (Hooks.RefreshActive is not null)
            {
                await Hooks.RefreshActive(ct).ConfigureAwait(false);
            }
        }

        return new GroupSplitModelsResult
        {
            GroupedModelsCount = result.GroupedModelsCount,
            RemovedDuplicateRecordsCount = result.RemovedDuplicateRecordsCount,
        };
    }

    private string? DownloadStateFor(string id, StoredModel? s)
    {
        if (_running.ContainsKey(id))
        {
            return "downloading";
        }

        lock (_queueSync)
        {
            if (_queued.Contains(id))
            {
                return "queued";
            }
        }

        if (s is null)
        {
            return _lastState.TryGetValue(id, out var cached) && cached is "failed" or "paused" or "cancelled" ? cached : null;
        }

        return _lastState.TryGetValue(id, out var last) && last is "failed" or "paused" or "cancelled"
            ? last
            : "paused"; // a partial download left from an earlier run resumes from its .part files
    }

    private int? QueuePositionFor(string id)
    {
        lock (_queueSync)
        {
            if (string.Equals(_activeDownloadId, id, StringComparison.Ordinal))
            {
                return 0;
            }

            var idx = _queued.IndexOf(id);
            if (idx >= 0)
            {
                return _activeDownloadId is not null ? idx + 1 : idx;
            }

            return null;
        }
    }

    private long FreeBytes()
    {
        if (_store is null)
        {
            return 0;
        }

        try
        {
            return new DriveInfo(Path.GetPathRoot(_store.Location.Path)!).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return _store.Location.FreeBytes;
        }
    }

    /// <summary>Starts the hardware check if it has not run yet and returns its result once it is ready, else null.</summary>
    public HardwareProfile? ProfileIfReady()
    {
        if (_hardware is null)
        {
            return null;
        }

        lock (_profileSync)
        {
            var hardware = _hardware;
            if (_profile is null)
            {
                var task = Task.Run(() => hardware.ProbeAsync(CancellationToken.None));
                task.Observe("hardware_probe");
                _profile = task;
            }

            return _profile.IsCompletedSuccessfully ? _profile.Result : null;
        }
    }

    /// <summary>Hardware, memory and planner limits of the last listing; null while the hardware is not known.</summary>
    private (HardwareProfile Hw, MemorySnapshot Mem, PlannerSettings Settings)? _fit;

    private FitResult FitOf(string kind, long sizeBytes, CatalogueEntry? entry = null, double? minVramGb = null) =>
        ModelFitCheck.Evaluate(new FitModel(kind, sizeBytes, entry, minVramGb), _fit?.Hw, _fit?.Mem, _fit?.Settings);

    private async Task<Dictionary<string, (bool Best, Candidate? Candidate)>> RecommendAsync(IReadOnlyList<StoredModel> stored, CancellationToken ct)
    {
        var result = new Dictionary<string, (bool, Candidate?)>(StringComparer.Ordinal);
        if (_catalogue is null || _hardware is null)
        {
            return result;
        }

        HardwareProfile hw;
        Task<HardwareProfile> probe;
        lock (_profileSync)
        {
            var hardware = _hardware;
            if (_profile is null)
            {
                var task = Task.Run(() => hardware.ProbeAsync(CancellationToken.None));
                task.Observe("hardware_probe");
                _profile = task;
            }

            probe = _profile;
        }

        try
        {
            hw = await probe.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            lock (_profileSync)
            {
                if (ReferenceEquals(_profile, probe))
                {
                    _profile = null; // a later listing probes again
                }
            }

            return result;
        }

        var s = _settings();
        _fit = (hw, _hardware.GetMemory(), PerformanceModel.PlannerFor(s, hw));
        var ctx = new RecommendContext(
            stored.Where(m => m.IsComplete).Select(m => m.Id).ToHashSet(StringComparer.Ordinal),
            FreeBytes(),
            Settings: PerformanceModel.PlannerFor(s, hw));
        var mem = _hardware.GetMemory();
        foreach (var kind in new[] { ModelKinds.Chat, ModelKinds.Embedding, ModelKinds.Image, ModelKinds.Video })
        {
            var rec = Recommender.Recommend(_catalogue, kind, hw, mem, ctx);
            foreach (var c in rec.Candidates)
            {
                result[c.Entry.Id] = (rec.Best?.Entry.Id == c.Entry.Id, c);
            }

            if (kind == ModelKinds.Chat)
            {
                // An upgrade only makes sense when a model is in use now; with none, the plain recommendation applies.
                var current = _activeId(kind);
                UpgradeModelId = current is null
                    ? null
                    : HardwareRecheck.Run(null, hw, mem, _catalogue, kind, current, ctx).Upgrade?.ToModelId;
            }
        }

        return result;
    }

    // ---- downloads ------------------------------------------------------------------------------

    /// <summary>
    /// Starts a download (or adds it to the download queue), or resumes a paused, cancelled or failed one from its
    /// partial file. Problems known up front (no model list, not downloadable, a file the user added, not enough space)
    /// are answered as pipe errors.
    /// </summary>
    public async Task StartAsync(string id, CancellationToken ct = default)
    {
        AssertIdle();
        if (_disposed)
        {
            throw new ControlPipeException(ErrorCodes.HostStopping, "The host is shutting down.");
        }

        if (!CatalogueAvailable)
        {
            throw new ControlPipeException(ErrorCodes.FeatureDisabled, "The model list is unavailable, so nothing can be downloaded.");
        }

        var entry = Find(id) ?? throw new ControlPipeException(ErrorCodes.NotFound, "That model is not in the model list.");
        var downloader = _downloader ?? throw new ControlPipeException(ErrorCodes.FeatureDisabled, "The models folder is not available.");
        if (_running.ContainsKey(id))
        {
            return; // already downloading
        }

        lock (_queueSync)
        {
            if (_queued.Contains(id))
            {
                return; // already queued
            }
        }

        if (!entry.IsDownloadable)
        {
            throw new ControlPipeException(ErrorCodes.InvalidRequest, "This model cannot be downloaded: the model list has no verified files for it.");
        }

        var stored = _store is not null ? await _store.GetAsync(id, ct).ConfigureAwait(false) : null;
        if (stored is { Origin: ModelOrigin.External })
        {
            throw new ControlPipeException(ErrorCodes.InvalidRequest, "This model is a file you added on this PC; it is not downloaded.");
        }

        try
        {
            await downloader.CheckSpaceAsync(entry, ct).ConfigureAwait(false);
        }
        catch (InsufficientDiskSpaceException ex)
        {
            throw new ControlPipeException(ErrorCodes.InvalidRequest, ex.Message);
        }

        var enqueued = false;
        var queuePos = 0;
        Running? startedRun = null;
        lock (_opSync)
        {
            // Taking the download slot and checking for a running move, check or clean is one step, so a clean cannot slip in between.
            if (_op is not null)
            {
                AssertIdle();
            }

            if (_disposed)
            {
                return;
            }

            lock (_queueSync)
            {
                if (_running.ContainsKey(id) || _queued.Contains(id))
                {
                    return;
                }

                _lastState.TryRemove(id, out _);
                _lastErrors.TryRemove(id, out _);
                if (_activeDownloadId is null)
                {
                    startedRun = StartDownloadLocked(entry, downloader);
                }
                else
                {
                    _queued.Add(id);
                    enqueued = true;
                    queuePos = _queued.Count; // 1-based after active at 0
                }
            }
        }

        if (enqueued)
        {
            var done = stored is null ? 0 : stored.Files.Sum(f => f.SizeBytes);
            await _push(new DownloadProgressEvent
            {
                CatalogueId = id, State = "queued", BytesDone = done, BytesTotal = entry.TotalBytes, QueuePosition = queuePos,
            }).ConfigureAwait(false);
        }
        else if (startedRun is not null)
        {
            LaunchRunTask(entry, downloader, startedRun);
        }
    }

    private Running StartDownloadLocked(CatalogueEntry entry, ModelDownloader downloader)
    {
        var run = new Running();
        if (!_running.TryAdd(entry.Id, run))
        {
            run.Dispose();
            throw new InvalidOperationException($"'{entry.Id}' is already downloading.");
        }

        _activeDownloadId = entry.Id;
        return run;
    }

    private void LaunchRunTask(CatalogueEntry entry, ModelDownloader downloader, Running run)
    {
        var id = entry.Id;
        var progress = new Progress(this);
        var token = run.Token;
        run.Task = Task.Run(async () =>
        {
            try
            {
                await downloader.DownloadAsync(entry, progress, token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // The downloader normally reports paused or failed itself (the partial files stay for a resume).
                // Some refusals happen before it reports anything; say so here, so no failure is silent.
                if (!progress.TerminalSent)
                {
                    var state = ex is OperationCanceledException or InsufficientDiskSpaceException or DiskFullException ? "paused" : "failed";
                    progress.Report(new DownloadProgress(id, state, 0, entry.TotalBytes, null,
                        ex is OperationCanceledException ? null : ex.Message));
                }
            }
            finally
            {
                _running.TryRemove(new KeyValuePair<string, Running>(id, run));
                var suppress = run.SuppressPump;
                lock (_queueSync)
                {
                    if (string.Equals(_activeDownloadId, id, StringComparison.Ordinal))
                    {
                        _activeDownloadId = null;
                    }
                }

                run.Dispose();
                if (!suppress && !_disposed)
                {
                    await PumpQueueAsync().ConfigureAwait(false);
                }
            }
        }, CancellationToken.None);
    }

    private async Task PumpQueueAsync()
    {
        if (_disposed || _downloader is not { } downloader)
        {
            return;
        }

        List<(CatalogueEntry Entry, Running Run)> toStart = new();
        List<DownloadProgressEvent> queuedUpdates = new();
        lock (_opSync)
        {
            if (_op is not null || _disposed)
            {
                return;
            }

            lock (_queueSync)
            {
                while (_activeDownloadId is null && _queued.Count > 0)
                {
                    var nextId = _queued[0];
                    _queued.RemoveAt(0);
                    var entry = Find(nextId);
                    if (entry is null || !entry.IsDownloadable || _running.ContainsKey(nextId))
                    {
                        continue;
                    }

                    _lastState.TryRemove(nextId, out _);
                    _lastErrors.TryRemove(nextId, out _);
                    toStart.Add((entry, StartDownloadLocked(entry, downloader)));
                    for (var i = 0; i < _queued.Count; i++)
                    {
                        var qid = _queued[i];
                        var qEntry = Find(qid);
                        queuedUpdates.Add(new DownloadProgressEvent
                        {
                            CatalogueId = qid, State = "queued", BytesTotal = qEntry?.TotalBytes ?? 0, QueuePosition = i + 1,
                        });
                    }
                }
            }
        }

        foreach (var ev in queuedUpdates)
        {
            Push(ev);
        }

        foreach (var (entry, run) in toStart)
        {
            LaunchRunTask(entry, downloader, run);
        }

        await Task.CompletedTask;
    }

    /// <summary>Stops a download (or removes it from the queue) and keeps its partial file, so a resume continues from there.</summary>
    public Task PauseAsync(string id) => PauseCoreAsync(id, suppressPump: false);

    private async Task PauseCoreAsync(string id, bool suppressPump)
    {
        var removedFromQueue = false;
        lock (_queueSync)
        {
            removedFromQueue = _queued.Remove(id);
        }

        if (removedFromQueue)
        {
            _lastState[id] = "paused";
            var entry = Find(id);
            var stored = _store is not null ? await _store.GetAsync(id, CancellationToken.None).ConfigureAwait(false) : null;
            var done = stored is null ? 0 : stored.Files.Sum(f => f.SizeBytes);
            await _push(new DownloadProgressEvent
            {
                CatalogueId = id, State = "paused", BytesDone = done, BytesTotal = entry?.TotalBytes ?? stored?.TotalBytes ?? 0,
            }).ConfigureAwait(false);
            return;
        }

        if (!_running.TryGetValue(id, out var run))
        {
            return;
        }

        if (suppressPump)
        {
            run.SuppressPump = true;
        }

        run.Cancel();
        await run.Task.ConfigureAwait(false);
        _lastState[id] = "paused";
    }

    /// <summary>Pauses all active and queued downloads, keeping partial files for later resume.</summary>
    public async Task PauseAllAsync()
    {
        List<string> pausedQueued;
        string? activeId;
        lock (_queueSync)
        {
            pausedQueued = [.. _queued];
            _queued.Clear();
            activeId = _activeDownloadId;
        }

        foreach (var qid in pausedQueued)
        {
            _lastState[qid] = "paused";
            var entry = Find(qid);
            var stored = _store is not null ? await _store.GetAsync(qid, CancellationToken.None).ConfigureAwait(false) : null;
            var done = stored is null ? 0 : stored.Files.Sum(f => f.SizeBytes);
            await _push(new DownloadProgressEvent
            {
                CatalogueId = qid, State = "paused", BytesDone = done, BytesTotal = entry?.TotalBytes ?? stored?.TotalBytes ?? 0,
            }).ConfigureAwait(false);
        }

        if (activeId is not null)
        {
            await PauseCoreAsync(activeId, suppressPump: true).ConfigureAwait(false);
        }
    }

    /// <summary>Resumes all paused or failed downloads in the queue.</summary>
    public async Task ResumeAllAsync(CancellationToken ct = default)
    {
        var ids = new List<string>();
        if (_store is not null)
        {
            foreach (var m in await _store.ListAsync(ct).ConfigureAwait(false))
            {
                if (m.Origin == ModelOrigin.Catalogue && !m.IsComplete
                    && (!_lastState.TryGetValue(m.Id, out var st) || st is "paused" or "failed"))
                {
                    ids.Add(m.Id);
                }
            }
        }

        foreach (var kvp in _lastState)
        {
            if (kvp.Value is "paused" or "failed" && !ids.Contains(kvp.Key))
            {
                ids.Add(kvp.Key);
            }
        }

        foreach (var id in ids)
        {
            await StartAsync(id, ct).ConfigureAwait(false);
        }
    }

    /// <summary>Moves an active or queued download to <paramref name="targetIndex"/> (0-based).</summary>
    public async Task ReorderDownloadAsync(string id, int targetIndex, CancellationToken ct = default)
    {
        AssertIdle();
        List<string> order;
        string? currentActive;
        lock (_queueSync)
        {
            order = new List<string>();
            currentActive = _activeDownloadId;
            if (currentActive is not null)
            {
                order.Add(currentActive);
            }

            order.AddRange(_queued);
        }

        var oldIndex = order.IndexOf(id);
        if (oldIndex < 0)
        {
            return;
        }

        targetIndex = Math.Clamp(targetIndex, 0, order.Count - 1);
        if (oldIndex == targetIndex)
        {
            return;
        }

        // If the active item stays at index 0, we only reorder _queued.
        if (currentActive is not null && oldIndex > 0 && targetIndex > 0)
        {
            lock (_queueSync)
            {
                var qOld = _queued.IndexOf(id);
                var qTarget = Math.Clamp(targetIndex - 1, 0, _queued.Count - 1);
                if (qOld >= 0 && qOld != qTarget)
                {
                    _queued.RemoveAt(qOld);
                    _queued.Insert(qTarget, id);
                }

                for (var i = 0; i < _queued.Count; i++)
                {
                    var qid = _queued[i];
                    var entry = Find(qid);
                    Push(new DownloadProgressEvent { CatalogueId = qid, State = "queued", BytesTotal = entry?.TotalBytes ?? 0, QueuePosition = i + 1 });
                }
            }

            return;
        }

        // Active item is changing: pause current active cleanly, rebuild queue in new order, and pump.
        if (currentActive is not null)
        {
            await PauseCoreAsync(currentActive, suppressPump: true).ConfigureAwait(false);
        }

        lock (_queueSync)
        {
            order.RemoveAt(oldIndex);
            order.Insert(targetIndex, id);
            _queued.Clear();
            foreach (var item in order)
            {
                _lastState.TryRemove(item, out _);
                _queued.Add(item);
            }
        }

        await PumpQueueAsync().ConfigureAwait(false);
    }

    /// <summary>Stops a download and optionally discards or keeps its unfinished files (finished/external models are refused).</summary>
    public async Task CancelAsync(string id, CancellationToken ct, bool deletePartial = true)
    {
        lock (_queueSync)
        {
            _queued.Remove(id);
        }

        await PauseCoreAsync(id, suppressPump: true).ConfigureAwait(false);
        if (_downloader is null)
        {
            return;
        }

        var entry = Find(id);
        var stored = _store is not null ? await _store.GetAsync(id, ct).ConfigureAwait(false) : null;
        if (deletePartial)
        {
            try
            {
                await _downloader.CancelAsync(id, ct).ConfigureAwait(false);
            }
            catch (InvalidOperationException ex)
            {
                throw new ControlPipeException(ErrorCodes.InvalidRequest, ex.Message);
            }

            _lastState.TryRemove(id, out _);
            _lastErrors.TryRemove(id, out _);
            await _push(new DownloadProgressEvent
            {
                CatalogueId = id, State = "cancelled", PartialKept = false, BytesDone = 0, BytesTotal = entry?.TotalBytes ?? 0,
            }).ConfigureAwait(false);
        }
        else
        {
            if (stored is { IsComplete: true } || stored is { Origin: ModelOrigin.External })
            {
                throw new ControlPipeException(ErrorCodes.InvalidRequest, $"'{id}' is not an unfinished download; use Remove.");
            }

            var bytesDone = stored is null ? 0 : stored.Files.Sum(f => f.SizeBytes);
            var hasPartial = stored is { Origin: ModelOrigin.Catalogue, IsComplete: false };
            if (hasPartial)
            {
                _lastState[id] = "cancelled";
                _lastErrors.TryRemove(id, out _);
            }
            else
            {
                _lastState.TryRemove(id, out _);
                _lastErrors.TryRemove(id, out _);
            }

            await _push(new DownloadProgressEvent
            {
                CatalogueId = id, State = "cancelled", PartialKept = hasPartial, BytesDone = bytesDone,
                BytesTotal = entry?.TotalBytes ?? stored?.TotalBytes ?? 0,
            }).ConfigureAwait(false);
        }

        await PumpQueueAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Removes a model from an earlier models folder, through that folder's own store rules (marker, recorded
    /// files only, external files only forgotten). The folder itself is never deleted.
    /// </summary>
    public async Task RemoveFromPreviousAsync(string id, string storeFolder, CancellationToken ct)
    {
        AssertIdle();
        IModelStore? known;
        lock (_previous)
        {
            known = _previous.FirstOrDefault(s => string.Equals(s.Location.Path, storeFolder, StringComparison.OrdinalIgnoreCase));
        }

        if (known is null)
        {
            throw new ControlPipeException(ErrorCodes.NotFound, "That folder is not an earlier models folder of this host.");
        }

        // Opened only for this removal and closed again straight away, so the drive can be ejected afterwards.
        IModelStore old;
        try
        {
            old = _openPrevious(known.Location.Path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ControlPipeException(ErrorCodes.InvalidRequest, "That models folder could not be opened: " + ex.Message);
        }

        using (old as IDisposable)
        {
            if (await old.GetAsync(id, ct).ConfigureAwait(false) is null)
            {
                throw new ControlPipeException(ErrorCodes.NotFound, "That model is not in that folder.");
            }

            try
            {
                await old.RemoveAsync(id, ct).ConfigureAwait(false);
            }
            catch (InvalidOperationException ex)
            {
                throw new ControlPipeException(ErrorCodes.InvalidRequest, ex.Message);
            }
            catch (KeyNotFoundException)
            {
                throw new ControlPipeException(ErrorCodes.NotFound, "That model is not in that folder.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new ControlPipeException(ErrorCodes.InvalidRequest, "The model could not be removed: " + ex.Message);
            }

            var fresh = PreviousStoreSnapshot.Capture(old);
            lock (_previous)
            {
                var i = _previous.FindIndex(x => ReferenceEquals(x, known));
                if (i >= 0)
                {
                    _previous[i] = fresh;
                }
            }
        }
    }

    /// <summary>
    /// Removes a model through the store: host-created files only; an external model is only forgotten. The model in
    /// use may be removed too: the host first switches to <paramref name="switchToId"/> (another installed model of
    /// the same kind) or, with none, goes to "no model"; the engine is stopped and the removal waits until it let go
    /// of the files. Only <see cref="IModelStore.RemoveAsync"/> deletes anything.
    /// </summary>
    public async Task RemoveAsync(string id, CancellationToken ct, string? switchToId = null, bool removeDamaged = false)
    {
        AssertIdle();
        if (_store is null || await _store.GetAsync(id, ct).ConfigureAwait(false) is not { } model)
        {
            throw new ControlPipeException(ErrorCodes.NotFound, "That model is not on this PC.");
        }

        if (_running.ContainsKey(id))
        {
            throw new ControlPipeException(ErrorCodes.InvalidRequest, "Pause or cancel the download first.");
        }

        var steppedAway = false;
        if (_activeId(model.Kind) == id)
        {
            steppedAway = true;
            await StepAwayFromActiveAsync(model, switchToId, ct).ConfigureAwait(false);
        }
        else if (_isLoaded(id))
        {
            // After a switch the old engine can still be stopping with this model's file open.
            throw new ControlPipeException(ErrorCodes.InvalidRequest, "This model is still loaded. Try again in a few seconds.");
        }

        await _push(new DownloadProgressEvent { CatalogueId = id, State = "removing" }).ConfigureAwait(false);
        var filesDeleted = false;
        try
        {
            var isDamaged = removeDamaged && Hooks.Notes?.DamagedReason(id) is not null;
            if (_store is ModelStore concreteStore)
            {
                filesDeleted = await concreteStore.RemoveReportingAsync(id, skipIdentity: isDamaged, ct).ConfigureAwait(false);
            }
            else if (isDamaged && _store is IModelStoreRepair repair)
            {
                filesDeleted = model.Origin == ModelOrigin.Catalogue && model.Files.Any(f => File.Exists(f.Path));
                // A check found this copy damaged and the user confirmed: size and file-ID checks are skipped, all others stay.
                await repair.RemoveDamagedAsync(id, ct).ConfigureAwait(false);
            }
            else
            {
                filesDeleted = model.Origin == ModelOrigin.Catalogue && model.Files.Any(f => File.Exists(f.Path));
                await _store.RemoveAsync(id, ct).ConfigureAwait(false);
            }
        }
        catch (InvalidOperationException ex)
        {
            await RestoreActiveAsync(id, steppedAway).ConfigureAwait(false);
            await PushRolledBackAsync(id, ex.Message).ConfigureAwait(false);
            throw new ControlPipeException(ErrorCodes.InvalidRequest, ex.Message);
        }
        catch (KeyNotFoundException)
        {
            await RestoreActiveAsync(id, steppedAway).ConfigureAwait(false);
            throw new ControlPipeException(ErrorCodes.NotFound, "That model is not on this PC.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Includes the store's safety refusals: nothing that failed a check was deleted.
            await RestoreActiveAsync(id, steppedAway).ConfigureAwait(false);
            await PushRolledBackAsync(id, ex.Message).ConfigureAwait(false);
            throw new ControlPipeException(ErrorCodes.InvalidRequest, "The model could not be removed: " + ex.Message);
        }

        _lastStored = null;
        _lastState.TryRemove(id, out _);
        Hooks.Notes?.ClearDamaged(id, forgetUsage: true);
        if (model.Origin == ModelOrigin.External)
        {
            RememberDismissedExternal(model);
        }
        await _push(new DownloadProgressEvent
        {
            CatalogueId = id,
            State = "removed",
            Message = filesDeleted ? null : "Removed from list (no files deleted).",
        }).ConfigureAwait(false);
    }

    /// <summary>A removal that failed after the model in use was set aside puts it back as the active model.</summary>
    private async Task RestoreActiveAsync(string id, bool steppedAway)
    {
        if (!steppedAway || Hooks.Activate is not { } activate)
        {
            return;
        }

        try
        {
            await activate(id, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is ControlPipeException or IOException or InvalidOperationException or KeyNotFoundException)
        {
            // The removal error is the one the user needs to see.
        }
    }

    private Task PushRolledBackAsync(string id, string message) =>
        _push(new DownloadProgressEvent { CatalogueId = id, State = "remove_failed", Message = message });

    /// <summary>Moves the active slot off a model that is about to be removed, then waits until no engine holds its files.</summary>
    private async Task StepAwayFromActiveAsync(StoredModel model, string? switchToId, CancellationToken ct)
    {
        if (switchToId is { Length: > 0 })
        {
            var next = await _store!.GetAsync(switchToId, ct).ConfigureAwait(false);
            if (next is not { IsComplete: true } || next.Kind != model.Kind || next.Id == model.Id)
            {
                throw new ControlPipeException(ErrorCodes.InvalidRequest, "That model cannot take over: it is not installed.");
            }

            if (Hooks.Activate is null)
            {
                throw new ControlPipeException(ErrorCodes.InvalidRequest, "This model is in use. Pick another model first.");
            }

            await Hooks.Activate(switchToId, ct).ConfigureAwait(false);
        }
        else
        {
            if (Hooks.ClearActive is null)
            {
                throw new ControlPipeException(ErrorCodes.InvalidRequest, "This model is in use. Pick another model first.");
            }

            await Hooks.ClearActive(model.Kind, ct).ConfigureAwait(false);
        }

        var deadline = DateTime.UtcNow + Hooks.UnloadWait;
        while (true)
        {
            var now = await _store!.GetAsync(model.Id, ct).ConfigureAwait(false);
            if (now is null || (!_isLoaded(model.Id) && now.Files.All(f => f.State != StoredFileState.InUse)))
            {
                return;
            }

            if (DateTime.UtcNow > deadline)
            {
                throw new ControlPipeException(ErrorCodes.InvalidRequest, "The model is still in use. Try again in a few seconds.");
            }

            await Task.Delay(25, ct).ConfigureAwait(false);
        }
    }

    // ---- storage: open folder, move, check ------------------------------------------------------

    /// <summary>The models folder, for the window to open in Explorer. Reads only.</summary>
    public string StoreFolder()
    {
        if (_store is null)
        {
            throw new ControlPipeException(ErrorCodes.FeatureDisabled, "The models folder is not available.");
        }

        var path = _store.Location.Path;
        if (!Directory.Exists(path))
        {
            throw new ControlPipeException(ErrorCodes.NotFound, "The models folder does not exist (yet).");
        }

        return path;
    }

    /// <summary>Cancels the running move or check, if any. A cancelled move leaves the old models folder as it was.</summary>
    public void CancelOperation()
    {
        lock (_opSync)
        {
            try
            {
                _op?.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    private string BusyMessage() =>
        _opName == StoreOperations.Move ? "Your models are being moved. Wait until that finishes."
        : _opName == StoreOperations.Cleanup ? "Space is being freed up. Wait until that finishes."
        : _opName == StoreOperations.Import ? "A model is being added. Wait until that finishes."
        : "A model is being checked. Wait until that finishes.";

    private CancellationTokenSource BeginOperation(string name)
    {
        lock (_opSync)
        {
            if (_op is not null)
            {
                throw new ControlPipeException(ErrorCodes.InvalidRequest,
                    BusyMessage());
            }

            _opName = name;
            return _op = new CancellationTokenSource();
        }
    }

    private void EndOperation(CancellationTokenSource cts)
    {
        lock (_opSync)
        {
            if (ReferenceEquals(_op, cts))
            {
                _op = null;
                _opName = null;
            }
        }

        cts.Dispose();
    }

    private Task PushStoreAsync(StoreProgressEvent e) => Hooks.PushStore?.Invoke(e) ?? Task.CompletedTask;

    /// <summary>
    /// Starts moving the models to another folder or drive and returns the running work (the pipe handler ignores it;
    /// progress arrives as events). Problems known up front are pipe errors, including "not enough space" with the
    /// amount needed. Copy, verify, switch, and only then the old copies are removed (see <see cref="ModelStore"/>).
    /// </summary>
    public async Task<Task> StartMoveAsync(string parentFolder, CancellationToken ct)
    {
        if (_store is not IModelStoreMover mover)
        {
            throw new ControlPipeException(ErrorCodes.FeatureDisabled, "The models folder is not available.");
        }

        if (_disposed)
        {
            throw new ControlPipeException(ErrorCodes.HostStopping, "The host is shutting down.");
        }

        if (!Path.IsPathFullyQualified(parentFolder))
        {
            throw new ControlPipeException(ErrorCodes.InvalidRequest, "Pick a full folder path, for example D:\\Models.");
        }

        if (!_running.IsEmpty)
        {
            throw new ControlPipeException(ErrorCodes.InvalidRequest, "Pause or finish the downloads before moving your models.");
        }

        var why = ControlHandler.CheckModelsFolder(parentFolder, mover.Location.Path) ?? mover.CheckMoveTarget(parentFolder);
        if (why is not null)
        {
            throw new ControlPipeException(ErrorCodes.InvalidRequest, why);
        }

        var needed = mover.MoveBytesNeeded;
        var free = FreeBytesOfFolder(parentFolder);
        if (free < needed)
        {
            throw new ControlPipeException(ErrorCodes.InvalidRequest,
                $"Not enough space on that drive: moving needs {needed / 1e9:0.0} GB and it has {free / 1e9:0.0} GB free.");
        }

        await FinishPreviousMoveAsync(mover, ct).ConfigureAwait(false);
        if (mover.PreviousLocation is { } pendingOld)
        {
            throw new ControlPipeException(ErrorCodes.InvalidRequest,
                $"Your last move left old copies in '{pendingOld}'. Open Models and remove them under the earlier folder, or delete that folder yourself, then try again.");
        }

        var cts = BeginOperation(StoreOperations.Move);
        try
        {
            _lastStored = await _store.ListAsync(ct).ConfigureAwait(false);
            await PushStoreAsync(new StoreProgressEvent { Operation = StoreOperations.Move, State = StoreStates.Running }).ConfigureAwait(false);
        }
        catch
        {
            EndOperation(cts);
            throw;
        }

        return Task.Run(() => MoveCoreAsync(mover, parentFolder, cts), CancellationToken.None);
    }

    private long FreeBytesOfFolder(string folder)
    {
        if (Hooks.FreeBytesOf is { } f)
        {
            return f(folder);
        }

        try
        {
            return new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>
    /// If an earlier move left old copies behind (a crash, a locked file, an unplugged drive), tries to finish removing
    /// them, or forgets the pointer when that folder is gone. Runs at start and before a new move. Never blocks a move
    /// forever: what cannot be finished is named for the user.
    /// </summary>
    public async Task ReconcilePreviousMoveAsync(CancellationToken ct)
    {
        if (_store is not IModelStoreMover mover || mover.PreviousLocation is null)
        {
            return;
        }

        CancellationTokenSource cts;
        try
        {
            cts = BeginOperation(StoreOperations.Move);
        }
        catch (ControlPipeException)
        {
            return;
        }

        try
        {
            await FinishPreviousMoveAsync(mover, ct).ConfigureAwait(false);
            _lastStored = null;
        }
        finally
        {
            EndOperation(cts);
        }
    }

    private async Task FinishPreviousMoveAsync(IModelStoreMover mover, CancellationToken ct)
    {
        if (mover.PreviousLocation is not { } previous)
        {
            return;
        }

        Hooks.RememberFolder?.Invoke(previous); // stays listed (and removable) until nothing is left in it
        try
        {
            var left = await mover.RemoveOldCopiesAsync(ct).ConfigureAwait(false);
            if (left.Count == 0)
            {
                Hooks.ForgetFolder?.Invoke(previous);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Marker or store.json gone: nothing left to remove, so the pointer is dropped. A drive that is only
            // unplugged, or a file in use, keeps the pointer and the folder stays listed.
            if (await mover.ClearStalePreviousStoreAsync(ct).ConfigureAwait(false))
            {
                Hooks.ForgetFolder?.Invoke(previous);
            }
        }
    }

    private bool TryApplyMovedFolder(string parent, string? oldRoot)
    {
        if (Hooks.ApplyMovedFolder is not { } apply)
        {
            return true;
        }

        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                apply(parent, oldRoot);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                // retried once
            }
        }

        return false;
    }

    private async Task MoveCoreAsync(IModelStoreMover mover, string parent, CancellationTokenSource cts)
    {
        var switched = false;
        var target = ModelStore.StoreFolderIn(parent);
        Hooks.SetMaintenance?.Invoke("Your models are being moved. Try again in a minute.");
        try
        {
            if (Hooks.StopEngines is { } stop)
            {
                await stop(cts.Token).ConfigureAwait(false);
            }

            // Persisted before anything is written there: a crash or a lost drive leaves a listed folder, never an orphan.
            Hooks.RememberFolder?.Invoke(target);
            var progress = new SyncProgress(f => PushStoreAsync(new StoreProgressEvent
            {
                Operation = StoreOperations.Move, State = StoreStates.Running, Fraction = f,
            }).Observe("move_progress"));
            await mover.MoveStoreAsync(parent, progress, cts.Token).ConfigureAwait(false);
            switched = true;
            var oldRoot = mover.PreviousLocation;
            var applied = TryApplyMovedFolder(parent, oldRoot);
            if (Hooks.RefreshActive is { } refresh)
            {
                await refresh(CancellationToken.None).ConfigureAwait(false);
            }

            _lastStored = await mover.ListAsync(CancellationToken.None).ConfigureAwait(false);
            if (!applied)
            {
                // The old copies are kept: settings still name the old folder, and the next start opens it.
                await PushStoreAsync(new StoreProgressEvent
                {
                    Operation = StoreOperations.Move, State = StoreStates.Done, Fraction = 1,
                    Message = "Your models were copied to the new folder, but the settings could not be saved and still point at the old folder. "
                        + "The old copies were kept. Pick the new folder in Settings again after fixing the problem.",
                }).ConfigureAwait(false);
                return;
            }

            await PushStoreAsync(new StoreProgressEvent
            {
                Operation = StoreOperations.Move, State = StoreStates.RemovingOld, Fraction = 1,
                Message = "Your models are in the new folder. Removing the old copies.",
            }).ConfigureAwait(false);
            IReadOnlyList<string> left = [];
            string? note = null;
            try
            {
                left = await mover.RemoveOldCopiesAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                note = "Your models were moved, but the old copies could not be removed and stay where they were: " + ex.Message;
            }

            if (note is null && left.Count == 0 && oldRoot is not null)
            {
                Hooks.ForgetFolder?.Invoke(oldRoot); // nothing left there; otherwise it stays listed
            }

            await PushStoreAsync(new StoreProgressEvent
            {
                Operation = StoreOperations.Move, State = StoreStates.Done, Fraction = 1,
                Message = note ?? (left.Count == 0 ? "Your models were moved." : "Your models were moved. Some old files were left in place."),
                LeftBehind = left.Count == 0 ? null : [.. left],
            }).ConfigureAwait(false);
        }
        catch (StoreCleanupIncompleteException ex) when (!switched)
        {
            // The folder stays remembered: its leftovers are listed under earlier folders and can be removed there.
            await PushStoreAsync(new StoreProgressEvent
            {
                Operation = StoreOperations.Move, State = StoreStates.Failed, Message = ex.Message,
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!switched)
        {
            ForgetIfGone(target);
            await PushStoreAsync(new StoreProgressEvent
            {
                Operation = StoreOperations.Move, State = StoreStates.Cancelled,
                Message = "The move was cancelled. Your models are where they were.",
            }).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!switched)
            {
                ForgetIfGone(target);
            }

            await PushStoreAsync(new StoreProgressEvent
            {
                Operation = StoreOperations.Move, State = StoreStates.Failed,
                Message = switched ? "Your models were moved, but a step after that failed: " + ex.Message
                    : "The move did not finish and was undone. Your models are where they were. " + ex.Message,
            }).ConfigureAwait(false);
        }
        finally
        {
            Hooks.SetMaintenance?.Invoke(null);
            EndOperation(cts);
        }
    }

    /// <summary>The model's first finished file (part 1 for split GGUFs): the path "Show in folder" selects in Explorer.</summary>
    private static string? MainFile(StoredModel? s)
    {
        if (s is null)
        {
            return null;
        }

        var completePaths = s.Files
            .Where(f => f.State != StoredFileState.Partial)
            .Select(f => f.Path)
            .ToList();
        return completePaths.Count == 0 ? null : SplitGguf.SelectPrimaryModelFile(completePaths);
    }

    private static bool IsMissingModelFiles(StoredModel? s, string? mainFile)
    {
        if (s is null)
        {
            return false;
        }

        var paths = s.Files.Select(f => f.Path).ToList();
        if (s.Origin == ModelOrigin.External)
        {
            if (string.IsNullOrEmpty(mainFile) || paths.Any(p => !File.Exists(p)))
            {
                return true;
            }
        }

        return paths.Count > 0 && !SplitGguf.VerifyShardsComplete(paths).IsComplete;
    }

    private void ForgetIfGone(string folder)
    {
        if (!Directory.Exists(folder))
        {
            Hooks.ForgetFolder?.Invoke(folder);
        }
    }

    /// <summary>
    /// Re-hashes the files of an installed model against the model list's SHA-256 values and returns the running work.
    /// A mismatch marks the model damaged and offers nothing automatic: no file is deleted or changed.
    /// </summary>
    public async Task<Task> StartVerifyAsync(string id, CancellationToken ct)
    {
        if (_store is null || await _store.GetAsync(id, ct).ConfigureAwait(false) is not { } model)
        {
            throw new ControlPipeException(ErrorCodes.NotFound, "That model is not on this PC.");
        }

        if (!model.IsComplete)
        {
            throw new ControlPipeException(ErrorCodes.InvalidRequest, "That model is not completely downloaded.");
        }

        if (model.Origin == ModelOrigin.External || model.UserAdded)
        {
            throw new ControlPipeException(ErrorCodes.InvalidRequest, "A file you added yourself has no checksum in the model list, so it cannot be checked.");
        }

        var entry = Find(id) ?? throw new ControlPipeException(ErrorCodes.InvalidRequest, "That model is not in the model list, so there is nothing to check it against.");
        if (!entry.IsDownloadable)
        {
            throw new ControlPipeException(ErrorCodes.InvalidRequest, "The model list has no verified checksums for this model.");
        }

        var cts = BeginOperation(StoreOperations.Verify);
        try
        {
            await PushStoreAsync(new StoreProgressEvent { Operation = StoreOperations.Verify, State = StoreStates.Running, CatalogueId = id, BytesTotal = model.TotalBytes }).ConfigureAwait(false);
        }
        catch
        {
            EndOperation(cts);
            throw;
        }

        return Task.Run(() => VerifyCoreAsync(model, entry, cts), CancellationToken.None);
    }

    private async Task VerifyCoreAsync(StoredModel model, CatalogueEntry entry, CancellationTokenSource cts)
    {
        var id = model.Id;
        var total = Math.Max(1, model.TotalBytes);
        long done = 0;
        var problems = new List<string>();
        try
        {
            foreach (var expected in entry.Files)
            {
                var stored = model.Files.FirstOrDefault(f => f.Name == expected.Name);
                if (stored is null || !File.Exists(stored.Path))
                {
                    problems.Add($"{expected.Name} is missing.");
                    continue;
                }

                var baseDone = done;
                var hash = await HashAsync(stored.Path, read =>
                {
                    PushStoreAsync(new StoreProgressEvent
                    {
                        Operation = StoreOperations.Verify, State = StoreStates.Running, CatalogueId = id,
                        Fraction = Math.Min(1.0, (double)(baseDone + read) / total), BytesDone = baseDone + read, BytesTotal = model.TotalBytes,
                    }).Observe("verify_progress");
                }, cts.Token).ConfigureAwait(false);
                done = baseDone + stored.SizeBytes;
                if (!string.Equals(hash, expected.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    problems.Add($"{expected.Name} does not match the model list.");
                }
            }

            if (problems.Count == 0)
            {
                Hooks.Notes?.ClearDamaged(id);
                await PushStoreAsync(new StoreProgressEvent
                {
                    Operation = StoreOperations.Verify, State = StoreStates.Done, CatalogueId = id, Fraction = 1,
                    BytesDone = model.TotalBytes, BytesTotal = model.TotalBytes, Message = "All files are intact.",
                }).ConfigureAwait(false);
            }
            else
            {
                var reason = string.Join(" ", problems);
                if (_store is not null && await _store.GetAsync(id, CancellationToken.None).ConfigureAwait(false) is null)
                {
                    // Removed while it was being checked: nothing to mark.
                    await PushStoreAsync(new StoreProgressEvent
                    {
                        Operation = StoreOperations.Verify, State = StoreStates.Cancelled, CatalogueId = id, Message = "The model was removed.",
                    }).ConfigureAwait(false);
                    return;
                }

                Hooks.Notes?.MarkDamaged(id, reason);
                await PushStoreAsync(new StoreProgressEvent
                {
                    Operation = StoreOperations.Verify, State = StoreStates.Damaged, CatalogueId = id, Fraction = 1,
                    BytesDone = model.TotalBytes, BytesTotal = model.TotalBytes, Message = reason,
                }).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            await PushStoreAsync(new StoreProgressEvent
            {
                Operation = StoreOperations.Verify, State = StoreStates.Cancelled, CatalogueId = id, Message = "The check was cancelled.",
            }).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            BackgroundTasks.Breadcrumb("verify_model:" + ex.GetType().Name);
            await PushStoreSafeAsync(new StoreProgressEvent
            {
                Operation = StoreOperations.Verify, State = StoreStates.Failed, CatalogueId = id,
                Message = "The check could not read the file: " + ex.Message,
            }).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            BackgroundTasks.Breadcrumb("verify_model:" + ex.GetType().Name);
            await PushStoreSafeAsync(new StoreProgressEvent
            {
                Operation = StoreOperations.Verify, State = StoreStates.Failed, CatalogueId = id,
                Message = "The check could not complete.",
            }).ConfigureAwait(false);
        }
        finally
        {
            EndOperation(cts);
        }
    }

    private async Task PushStoreSafeAsync(StoreProgressEvent e)
    {
        try
        {
            await PushStoreAsync(e).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
        }
    }

    /// <summary>Read-only SHA-256 of a file with a byte counter. Shares the file with an engine that has it open.</summary>
    private static async Task<string> HashAsync(string path, Action<long> onRead, CancellationToken ct)
    {
        using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20, useAsync: true);
        var buffer = new byte[1 << 20];
        long read = 0;
        var lastReport = Environment.TickCount64;
        int n;
        while ((n = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            sha.AppendData(buffer, 0, n);
            read += n;
            if (Environment.TickCount64 - lastReport > 150)
            {
                lastReport = Environment.TickCount64;
                onRead(read);
            }
        }

        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }

    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        await DisposeDiscoveryAsync().ConfigureAwait(false);
        lock (_queueSync)
        {
            _queued.Clear();
        }
        foreach (var id in _running.Keys.ToList())
        {
            await PauseCoreAsync(id, suppressPump: true).ConfigureAwait(false);
        }
    }

    /// <summary>Fire-and-forget push whose failure (for example a closed pipe) is observed, never left unobserved.</summary>
    private void Push(DownloadProgressEvent e)
    {
        Task push;
        try
        {
            push = _push(e);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return;
        }

        _ = push.ContinueWith(static t => _ = t.Exception, CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private sealed class Running : IDisposable
    {
        private readonly CancellationTokenSource _cts = new();
        private readonly object _sync = new();
        private bool _disposed;

        public Running() => Token = _cts.Token;

        public CancellationToken Token { get; }

        public Task Task { get; set; } = Task.CompletedTask;

        public volatile bool SuppressPump;

        public void Cancel()
        {
            lock (_sync)
            {
                if (!_disposed)
                {
                    _cts.Cancel();
                }
            }
        }

        public void Dispose()
        {
            lock (_sync)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
            }

            _cts.Dispose();
        }
    }

    private sealed class Progress(ModelCenter owner) : IProgress<DownloadProgress>
    {
        private volatile bool _terminal;

        /// <summary>True once done, paused or failed was reported for this run.</summary>
        public bool TerminalSent => _terminal;

        public void Report(DownloadProgress p)
        {
            if (p.State is "done" or "failed" or "paused")
            {
                _terminal = true;
            }

            if (p.State is "failed" or "paused")
            {
                owner._lastState[p.ModelId] = p.State;
            }

            if (p.State == "failed" && p.Message is { Length: > 0 } msg)
            {
                owner._lastErrors[p.ModelId] = msg;
            }
            else if (p.State is "downloading" or "done")
            {
                owner._lastErrors.TryRemove(p.ModelId, out _);
            }

            if (p.State is "downloading" or "verifying")
            {
                owner._lastTelemetry[p.ModelId] = (p.SpeedBytesPerSecond, p.EtaSeconds);
            }
            else
            {
                owner._lastTelemetry.TryRemove(p.ModelId, out _);
            }

            if (p.State == "done")
            {
                owner.Hooks.Notes?.ClearDamaged(p.ModelId); // a fresh download replaces a damaged copy
            }

            owner.Push(new DownloadProgressEvent
            {
                CatalogueId = p.ModelId, State = p.State, BytesDone = p.BytesDone, BytesTotal = p.BytesTotal,
                EtaSeconds = p.EtaSeconds, SpeedBytesPerSecond = p.SpeedBytesPerSecond,
                QueuePosition = p.State is "downloading" or "verifying" ? 0 : null,
                Message = p.Message,
            });
        }
    }
}
