using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;

namespace PortalAIHost.App.Services;

/// <summary>Scripted situations the fake host can start in. Lets every page run without a real host.</summary>
public enum FakeScenario
{
    NoHost,
    Fresh,
    Downloading,
    Loaded,
    SafeMode,
    ApprovalPending,
    NoCatalogue,
    LowDisk,
    DownloadsQueue,
    Linked,
    PausedForGpu,
    LoraLightning,
}

/// <summary>A host stand-in with scripted state. Nothing here touches disk or the network.</summary>
public sealed class FakeHostControl : IHostControl, IDisposable
{
    private readonly object _gate = new();
    private readonly List<CatalogueModelSummary> _models;
    private readonly List<ClientSummary> _clients = new();
    private readonly List<PendingApproval> _pending = new();
    private readonly Dictionary<string, DownloadProgressEvent> _downloads = new();
    private readonly List<string> _downloadOrder = new();
    private readonly Dictionary<string, string> _downloadErrors = new();
    private readonly Timer? _timer;
    private HostSettings _settings = new()
    {
        Kinds = new() { [ModelKinds.Chat] = new KindSettings { KeepLoaded = false, IdleUnloadSeconds = 600 } },
        ModelsFolder = @"C:\Users\You\AppData\Local\PortalAIHost\models",
    };
    private bool _connected;
    private bool _safeMode;
    private string? _activeId;
    private bool? _loadedNow;

    public FakeHostControl(FakeScenario scenario, bool autoTick = true)
    {
        _models = new()
        {
            Model("qwen3-30b", "Qwen3 30B (large)", 18_000_000_000, 90, fits: false, "Needs more memory than this PC has free."),
            Model("chat-14b", "14B model (medium)", 9_000_000_000, 80, fits: true, "Runs well on your graphics card and memory, about 14 words a second.", recommended: true),
            Model("chat-8b", "8B model (small)", 5_000_000_000, 60, fits: true, "Quick and light. A good choice if you also play games."),
            Model("chat-3b", "3B model (tiny)", 2_500_000_000, 40, fits: true, "Works on any PC, but answers are simpler."),
        };
        Scenario = scenario;
        _connected = scenario != FakeScenario.NoHost;
        _safeMode = scenario == FakeScenario.SafeMode;
        CatalogueAvailable = scenario != FakeScenario.NoCatalogue;
        if (scenario == FakeScenario.LowDisk) FreeBytes = 3_400_000_000;
        switch (scenario)
        {
            case FakeScenario.Downloading:
                SetDownload("chat-14b", "downloading", 3_150_000_000, 9_000_000_000);
                _downloadOrder.Add("chat-14b");
                break;
            case FakeScenario.DownloadsQueue:
                _models.Add(new CatalogueModelSummary
                {
                    Id = "ext-ollama-llama3",
                    DisplayName = "llama3.2:latest (external)",
                    Kind = ModelKinds.Chat,
                    SizeBytes = 2_200_000_000,
                    Quality = 70,
                    Installed = true,
                    ExistingCopy = true,
                    FitsThisPc = true,
                    SourceApp = DiscoverySources.Ollama,
                    FilePath = @"C:\Users\You\.ollama\models\blobs\sha256-sample",
                });
                Install("chat-3b");
                _activeId = "chat-3b";
                SetDownload("chat-14b", "downloading", 4_050_000_000, 9_000_000_000, queuePosition: 0);
                _downloadOrder.Add("chat-14b");
                SetDownload("chat-8b", "queued", 1_000_000_000, 5_000_000_000, queuePosition: 1);
                _downloadOrder.Add("chat-8b");
                SetDownload("qwen3-30b", "paused", 6_000_000_000, 18_000_000_000);
                _models.Add(Model("embed-small", "Embedding model (small)", 1_200_000_000, 50, fits: true, "Compact embeddings model."));
                SetDownload("embed-small", "failed", 400_000_000, 1_200_000_000, message: "Connection timed out.");
                _downloadErrors["embed-small"] = "Connection timed out.";
                _models.Add(Model("vision-7b", "Vision 7B", 4_500_000_000, 75, fits: true, "Captions and OCR."));
                SetDownload("vision-7b", "cancelled", 1_500_000_000, 4_500_000_000);
                break;
            case FakeScenario.Loaded:
            case FakeScenario.SafeMode:
            case FakeScenario.ApprovalPending:
            case FakeScenario.PausedForGpu:
                Install("chat-14b");
                _activeId = "chat-14b";
                _clients.Add(new ClientSummary { TokenId = "t1", AppId = "voice-portal", AppName = "Voice Portal", DeviceId = "local", CreatedAt = DateTimeOffset.Now.AddDays(-3), LastUsedAt = DateTimeOffset.Now.AddMinutes(-12), Priority = AppPriorities.High });
                _clients.Add(new ClientSummary { TokenId = "t2", AppId = "pdf-portal", AppName = "PDF Portal Editor", DeviceId = "local", CreatedAt = DateTimeOffset.Now.AddDays(-1), Paused = true });
                if (scenario == FakeScenario.PausedForGpu)
                    EventsFeed = new EventsFeedSnapshot(true, ["chat engine", "Voice Portal job"]);
                break;
            case FakeScenario.Linked:
                _models.Add(new CatalogueModelSummary
                {
                    Id = "ext-store-qwen-72b",
                    DisplayName = "Qwen 2.5 72B Linked",
                    Kind = ModelKinds.Chat,
                    Engine = EngineKinds.LlamaServer,
                    SizeBytes = 42_800_000_000,
                    Installed = true,
                    ExistingCopy = true,
                    FitsThisPc = true,
                    SourceApp = DiscoverySources.PortalStore,
                    FilePath = @"C:\Users\Demo\AppData\Local\Packages\34458MindtheApp.PortalAIHost_24e29cj9741rt\LocalState\models\qwen2.5-72b.gguf",
                });
                _models.Add(new CatalogueModelSummary
                {
                    Id = "ext-jan-missing",
                    DisplayName = "Missing Linked Model",
                    Kind = ModelKinds.Chat,
                    Engine = EngineKinds.LlamaServer,
                    SizeBytes = 4_500_000_000,
                    Installed = true,
                    ExistingCopy = true,
                    FitsThisPc = false,
                    SourceApp = DiscoverySources.Jan,
                    Missing = true,
                    FilePath = @"C:\Users\Demo\jan\models\vanished.gguf",
                });
                break;
            case FakeScenario.LoraLightning:
                Install("chat-14b");
                _activeId = "chat-14b";
                _models.Add(new CatalogueModelSummary
                {
                    Id = "sdxl-base",
                    DisplayName = "SDXL Base 1.0",
                    Kind = ModelKinds.Image,
                    Category = ModelCategories.Image,
                    Engine = EngineKinds.StableDiffusionCpp,
                    SizeBytes = 6_900_000_000,
                    Quality = 82,
                    Installed = true,
                    FitsThisPc = true,
                    BaseModelFamily = "sdxl",
                    CommercialOk = true,
                });
                _models.Add(new CatalogueModelSummary
                {
                    Id = "wan2.2-a14b-q4",
                    DisplayName = "Wan 2.2 A14B (Q4)",
                    Kind = ModelKinds.Video,
                    Category = ModelCategories.Video,
                    Engine = EngineKinds.StableDiffusionCpp,
                    SizeBytes = 12_500_000_000,
                    Quality = 88,
                    FitsThisPc = true,
                    MinVramGb = 12,
                    BaseModelFamily = "wan2.2",
                    CommercialOk = true,
                });
                _models.Add(new CatalogueModelSummary
                {
                    Id = "lora:sdxl-lightning",
                    DisplayName = "sdxl_lightning_4step_lora",
                    Kind = ModelKinds.Lora,
                    Category = ModelCategories.Lora,
                    Engine = EngineKinds.StableDiffusionCpp,
                    SizeBytes = 393_855_608,
                    Quality = 70,
                    Installed = true,
                    ExistingCopy = true,
                    ReadOnlyDiscovery = true,
                    FitsThisPc = true,
                    FilePath = @"C:\ComfyUI\models\loras\sdxl_lightning_4step_lora.safetensors",
                    BaseModelFamily = "sdxl",
                    CommercialOk = true,
                });
                _models.Add(new CatalogueModelSummary
                {
                    Id = "qwen-image-lightning-4step-lora",
                    DisplayName = "Qwen-Image Lightning 4-Step LoRA",
                    Kind = ModelKinds.Lora,
                    Category = ModelCategories.Lora,
                    Engine = EngineKinds.StableDiffusionCpp,
                    SizeBytes = 410_000_000,
                    Quality = 72,
                    FitsThisPc = true,
                    LicenceName = "Qwen-Research",
                    LicenceUrl = "https://huggingface.co/lightx2v/Qwen-Image-Lightning",
                    BaseModelFamily = "qwen-image",
                    CommercialOk = false,
                });
                break;
        }
        if (scenario == FakeScenario.ApprovalPending)
            _pending.Add(NewApproval());
        if (autoTick)
            _timer = new Timer(_ => Tick(), null, 700, 700);
    }

    public FakeScenario Scenario { get; }

    /// <summary>What the host reports for music creation (generation.music). Null: an older host that leaves it out.</summary>
    public MusicCapability? Music { get; set; } = new() { Available = false, Detail = GenerationDetailStates.NoModel };

    /// <summary>What the host reports for stem separation (generation.stems). Null: an older host that leaves it out.</summary>
    public MusicCapability? Stems { get; set; } = new() { Available = false, Detail = GenerationDetailStates.NoModel };

    /// <summary>When false the model list has only installed models, like a host with no trusted catalogue.</summary>
    public bool CatalogueAvailable { get; set; } = true;

    /// <summary>Free space reported for the models folder.</summary>
    public long FreeBytes { get; set; } = 212_000_000_000;

    public event Action<HostSnapshot>? StatusChanged;
    public event Action<PendingApproval>? ApprovalPending;
    public event Action<DownloadProgressEvent>? DownloadProgress;
#pragma warning disable CS0067 // the fake never reports engine state changes
    public event Action<EngineStateEvent>? EngineStateChanged;
    public event Action<TrayPopupEvent>? TrayPopup;
    public event Action<bool>? HostStopping;
    public event Action<string?>? ShowWindowRequested;
#pragma warning restore CS0067
    public event Action<StoreProgressEvent>? StoreProgress;
    public event Action<EngineDownloadEvent>? EngineDownload;
    public event Action<DiscoveryProgressEvent>? DiscoveryProgress;

    /// <summary>Engines the fake lists, by id (the state changes when a download finishes).</summary>
    public List<EngineFlavourInfo> Engines { get; } =
    [
        new() { Id = "llama-vulkan", Engine = "llama", Size = 60L << 20, State = EngineFlavourStates.Installed },
        new() { Id = "llama-cuda", Engine = "llama", Size = 220L << 20, State = EngineFlavourStates.Blocked, Reason = "Blocked by Windows (Smart App Control)." },
        new() { Id = "sdcpp-vulkan", Engine = "sdcpp", Size = 45L << 20, State = EngineFlavourStates.Available },
        new() { Id = "upscale", Engine = "upscale", Size = 30L << 20, State = EngineFlavourStates.Unavailable, Reason = "This engine is not published yet." },
    ];

    /// <summary>Hardware fingerprint the fake engine list reports.</summary>
    public string EngineFingerprint { get; set; } = "fp-1";

    /// <summary>Engine id the fake list suggests for an NVIDIA card, or null for none.</summary>
    public string? EngineSuggested { get; set; }

    /// <summary>Ids sent to <see cref="DownloadEngineAsync"/>.</summary>
    public List<string> EngineDownloads { get; } = new();

    public Task<EngineListing> ListEnginesAsync(CancellationToken ct = default)
    {
        Require();
        lock (_gate) return Task.FromResult(new EngineListing { Engines = [.. Engines], Folder = "engines", Fingerprint = EngineFingerprint, NvidiaFound = EngineSuggested is not null, SuggestedEngine = EngineSuggested });
    }

    public Task DownloadEngineAsync(string id, CancellationToken ct = default)
    {
        Require();
        EngineDownloads.Add(id);
        EngineDownload?.Invoke(new EngineDownloadEvent { Id = id, State = EngineFlavourStates.Downloading, Step = "downloading", BytesDone = 10, BytesTotal = 100 });
        lock (_gate)
        {
            var i = Engines.FindIndex(e => e.Id == id);
            if (i >= 0) Engines[i] = new EngineFlavourInfo { Id = id, Engine = Engines[i].Engine, Size = Engines[i].Size, State = EngineFlavourStates.Installed };
        }
        EngineDownload?.Invoke(new EngineDownloadEvent { Id = id, State = EngineFlavourStates.Installed, BytesDone = 100, BytesTotal = 100 });
        return Task.CompletedTask;
    }

    /// <summary>When set, the next remove is refused with this reason (after "removing" was announced).</summary>
    public string? RefuseNextRemove { get; set; }

    /// <summary>What a check of an installed model finds: "ok" or "damaged".</summary>
    public string VerifyOutcome { get; set; } = "ok";

    /// <summary>When set, a move is refused up front with this reason.</summary>
    public string? RefuseMove { get; set; }

    /// <summary>True: a move stays "running" until cancelled (so tests can cancel it).</summary>
    public bool HoldMove { get; set; }

    /// <summary>Adds a model to the list (tests).</summary>
    public void AddModel(CatalogueModelSummary model)
    {
        lock (_gate) _models.Add(model);
    }

    /// <summary>Replaces the fake model catalogue list (tests).</summary>
    public void SeedModels(IEnumerable<CatalogueModelSummary> models)
    {
        lock (_gate)
        {
            _models.Clear();
            _models.AddRange(models);
        }
    }

    /// <summary>Marks a model as installed without a download (tests).</summary>
    public void MarkInstalled(string id)
    {
        lock (_gate) Install(id);
    }

    public List<string> Moves { get; } = new();
    public List<(string Id, string? SwitchTo)> Removals { get; } = new();
    public List<string> Verifies { get; } = new();
    public int CancelStoreCalls { get; private set; }

    /// <summary>Ids the fake reports as damaged after a failed check.</summary>
    public HashSet<string> DamagedIds { get; } = new();

    /// <summary>Called by the fake launcher: the host "starts" and shows a fresh install.</summary>
    public void HostStarted()
    {
        lock (_gate) _connected = true;
        StatusChanged?.Invoke(Snapshot());
    }

    /// <summary>Seeds a download state for tests.</summary>
    public void SeedDownload(string id, string state, long bytesDone, long totalBytes, string? error = null)
    {
        lock (_gate)
        {
            if (state is "downloading" or "queued")
            {
                if (!_downloadOrder.Contains(id)) _downloadOrder.Add(id);
            }
            else
            {
                _downloadOrder.Remove(id);
            }

            if (error is { Length: > 0 }) _downloadErrors[id] = error;
            else _downloadErrors.Remove(id);

            var pos = _downloadOrder.IndexOf(id);
            _downloads[id] = Make(id, state, bytesDone, totalBytes, pos >= 0 ? pos : null, error);
        }
    }

    /// <summary>Advances every running download by one step. Public so tests can drive time.</summary>
    public void Tick()
    {
        List<DownloadProgressEvent> events = new();
        bool finished = false;
        lock (_gate)
        {
            foreach (var key in _downloads.Keys.ToList())
            {
                var d = _downloads[key];
                if (d.State != "downloading") continue;
                var done = Math.Min(d.BytesTotal, d.BytesDone + d.BytesTotal / 20);
                var next = done >= d.BytesTotal ? Done(key, d.BytesTotal) : Make(key, "downloading", done, d.BytesTotal, 0);
                if (next.State == "done")
                {
                    finished = true;
                    _downloadOrder.Remove(key);
                    if (_downloadOrder.Count > 0)
                    {
                        var nextId = _downloadOrder[0];
                        if (_downloads.TryGetValue(nextId, out var qd))
                        {
                            var promoted = Make(nextId, "downloading", qd.BytesDone, qd.BytesTotal, 0);
                            _downloads[nextId] = promoted;
                            events.Add(promoted);
                        }
                    }
                }
                _downloads[key] = next;
                events.Add(next);
            }
        }
        foreach (var e in events) DownloadProgress?.Invoke(e);
        if (finished) StatusChanged?.Invoke(Snapshot());
    }

    // ---- cloud price confirmation (personal build) --------------------------------------------------------------------

    public event Action<CloudConfirmRequest>? CloudConfirmPending;

    /// <summary>The cloud jobs this fake holds as waiting for the owner.</summary>
    public List<CloudConfirmRequest> CloudWaiting { get; } = new();

    /// <summary>Jobs the owner confirmed (job id and the price sent) and declined, in order.</summary>
    public List<(string JobId, double Usd)> CloudConfirmed { get; } = new();
    public List<string> CloudDeclined { get; } = new();

    /// <summary>When set, the next confirm is refused with price_changed and the waiting job gets this new price.</summary>
    public double? CloudPriceChangesTo { get; set; }

    public CloudConfirmRequest RaiseCloudConfirm(string jobId, double usd)
    {
        var r = new CloudConfirmRequest { JobId = jobId, AppId = "demo.app", Backend = "cloud:fake", EstimateUsd = usd, ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(15) };
        lock (_gate) CloudWaiting.Add(r);
        CloudConfirmPending?.Invoke(r);
        return r;
    }

    public Task<IReadOnlyList<CloudConfirmRequest>> ListCloudConfirmationsAsync(CancellationToken ct = default)
    {
        lock (_gate) return Task.FromResult<IReadOnlyList<CloudConfirmRequest>>(CloudWaiting.ToList());
    }

    public Task ConfirmCloudJobAsync(string jobId, double estimateUsd, double maxCostUsd, string backend, CancellationToken ct = default)
    {
        lock (_gate)
        {
            var w = CloudWaiting.FirstOrDefault(x => x.JobId == jobId) ?? throw new HostRequestException(ErrorCodes.JobNotAwaitingConfirmation, "not waiting");
            if (CloudPriceChangesTo is { } now)
            {
                CloudPriceChangesTo = null;
                w.EstimateUsd = now;
                throw new HostRequestException(ErrorCodes.PriceChanged, "The price changed.");
            }

            CloudWaiting.Remove(w);
            CloudConfirmed.Add((jobId, estimateUsd));
        }

        return Task.CompletedTask;
    }

    public Task DeclineCloudJobAsync(string jobId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            CloudWaiting.RemoveAll(x => x.JobId == jobId);
            CloudDeclined.Add(jobId);
        }

        return Task.CompletedTask;
    }

    /// <summary>Raises a new approval request, as if an app had just asked.</summary>
    public PendingApproval RaiseApproval()
    {
        var a = NewApproval();
        lock (_gate) _pending.Add(a);
        ApprovalPending?.Invoke(a);
        return a;
    }

    public Task<HostSnapshot> GetStatusAsync(CancellationToken ct = default) => Task.FromResult(Snapshot());

    public EventsFeedSnapshot EventsFeed { get; set; } = new(false, []);

    public Task<EventsFeedSnapshot> GetEventsFeedAsync(CancellationToken ct = default) => Task.FromResult(EventsFeed);

    public Task<IReadOnlyList<PendingApproval>> ListApprovalsAsync(CancellationToken ct = default)
    {
        Require();
        lock (_gate) return Task.FromResult<IReadOnlyList<PendingApproval>>(_pending.ToList());
    }

    public Task ApproveAsync(string requestId, CancellationToken ct = default)
    {
        lock (_gate)
        {
            var p = _pending.FirstOrDefault(x => x.RequestId == requestId);
            if (p is not null)
            {
                _pending.Remove(p);
                _clients.Add(new ClientSummary { TokenId = "t" + (_clients.Count + 1), AppId = p.AppId, AppName = p.AppName, CreatedAt = DateTimeOffset.Now });
            }
        }
        return Task.CompletedTask;
    }

    public Task DenyAsync(string requestId, CancellationToken ct = default)
    {
        lock (_gate) _pending.RemoveAll(x => x.RequestId == requestId);
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<ClientSummary>> ListClientsAsync(CancellationToken ct = default)
    {
        Require();
        lock (_gate) return Task.FromResult<IReadOnlyList<ClientSummary>>(_clients.Where(c => !c.Revoked).ToList());
    }

    /// <summary>Every pause/priority call received, for tests.</summary>
    public List<(string AppId, bool? Paused, string? Priority)> ControlCalls { get; } = new();

    public Task SetAppControlAsync(string appId, bool? paused, string? priority, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            ControlCalls.Add((appId, paused, priority));
            for (var i = 0; i < _clients.Count; i++)
            {
                var c = _clients[i];
                if (c.AppId != appId) continue;
                _clients[i] = new ClientSummary
                {
                    TokenId = c.TokenId, AppId = c.AppId, AppName = c.AppName, DeviceId = c.DeviceId,
                    CreatedAt = c.CreatedAt, LastUsedAt = c.LastUsedAt, Revoked = c.Revoked,
                    Paused = paused ?? c.Paused, Priority = priority ?? c.Priority, UseExternalModels = c.UseExternalModels,
                };
            }
        }
        return Task.CompletedTask;
    }

    public Task RevokeClientAsync(string tokenId, CancellationToken ct = default)
    {
        lock (_gate) _clients.RemoveAll(c => c.TokenId == tokenId);
        return Task.CompletedTask;
    }

    public Task<ModelCatalogView> ListModelsAsync(CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            var existing = _models.Where(m => m.ExistingCopy).Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
            if (Scenario == FakeScenario.Fresh) existing.Add("chat-8b");
            var upgrade = Scenario is FakeScenario.Loaded or FakeScenario.SafeMode ? "qwen3-30b" : null;
            if (!CatalogueAvailable)
                return Task.FromResult(new ModelCatalogView(_models.Where(m => m.Installed).Select(Copy).ToList(), existing, _settings.ModelsFolder ?? "", FreeBytes, upgrade) { CatalogueAvailable = false });
            return Task.FromResult(new ModelCatalogView(_models.Select(Copy).ToList(), existing, _settings.ModelsFolder ?? "", FreeBytes, upgrade)
            {
                ModelsBytes = _models.Where(m => m.Installed && !m.ExistingCopy).Sum(m => m.SizeBytes),
                LinkedModelsBytes = _models.Where(m => m.Installed && m.ExistingCopy).Sum(m => m.SizeBytes),
                OrphanSplitCount = FakeOrphanSplitCount,
            });
        }
    }

    public int FakeOrphanSplitCount { get; set; }

    public Task<GroupSplitModelsResult> GroupSplitModelsAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            var grouped = FakeOrphanSplitCount;
            FakeOrphanSplitCount = 0;
            return Task.FromResult(new GroupSplitModelsResult { GroupedModelsCount = grouped, RemovedDuplicateRecordsCount = grouped });
        }
    }

    public Task StartDownloadAsync(string catalogueId, CancellationToken ct = default)
    {
        DownloadProgressEvent ev;
        lock (_gate)
        {
            var total = _models.First(m => m.Id == catalogueId).SizeBytes;
            var done = _downloads.TryGetValue(catalogueId, out var old) ? old.BytesDone : 0;
            _downloadErrors.Remove(catalogueId);
            if (_downloads.TryGetValue(catalogueId, out var cur) && cur.State is "downloading" or "queued")
            {
                return Task.CompletedTask;
            }

            var hasActive = _downloads.Values.Any(d => d.State == "downloading");
            if (!_downloadOrder.Contains(catalogueId))
            {
                if (hasActive) _downloadOrder.Add(catalogueId);
                else _downloadOrder.Insert(0, catalogueId);
            }

            var state = hasActive ? "queued" : "downloading";
            var pos = _downloadOrder.IndexOf(catalogueId);
            _downloads[catalogueId] = ev = Make(catalogueId, state, done, total, pos);
        }
        DownloadProgress?.Invoke(ev);
        return Task.CompletedTask;
    }

    public Task PauseDownloadAsync(string catalogueId, CancellationToken ct = default)
    {
        List<DownloadProgressEvent> events = new();
        lock (_gate)
        {
            _downloadOrder.Remove(catalogueId);
            if (_downloads.TryGetValue(catalogueId, out var d))
            {
                var ev = Make(catalogueId, "paused", d.BytesDone, d.BytesTotal);
                _downloads[catalogueId] = ev;
                events.Add(ev);
            }

            if (!_downloads.Values.Any(x => x.State == "downloading") && _downloadOrder.Count > 0)
            {
                var nextId = _downloadOrder[0];
                if (_downloads.TryGetValue(nextId, out var next))
                {
                    var promoted = Make(nextId, "downloading", next.BytesDone, next.BytesTotal, 0);
                    _downloads[nextId] = promoted;
                    events.Add(promoted);
                }
            }
        }

        foreach (var ev in events) DownloadProgress?.Invoke(ev);
        return Task.CompletedTask;
    }

    public Task ResumeDownloadAsync(string catalogueId, CancellationToken ct = default) => StartDownloadAsync(catalogueId, ct);

    public int RemoveCalls { get; private set; }

    /// <summary>The fake has no earlier models folders; counts the call like a remove.</summary>
    public Task RemoveOldModelAsync(string catalogueId, string storeFolder, CancellationToken ct = default)
    {
        lock (_gate)
        {
            RemoveCalls++;
        }

        return Task.CompletedTask;
    }

    public Task RemoveModelAsync(string catalogueId, string? switchToId, CancellationToken ct = default)
    {
        DownloadProgress?.Invoke(new DownloadProgressEvent { CatalogueId = catalogueId, State = "removing" });
        if (RefuseNextRemove is { } why)
        {
            RefuseNextRemove = null;
            DownloadProgress?.Invoke(new DownloadProgressEvent { CatalogueId = catalogueId, State = "remove_failed", Message = why });
            throw new HostRequestException(ErrorCodes.InvalidRequest, why);
        }

        lock (_gate)
        {
            Removals.Add((catalogueId, switchToId));
            var wasActive = _activeId == catalogueId;
            RemoveCalls++;
            _downloads.Remove(catalogueId);
            DamagedIds.Remove(catalogueId);
            var i = _models.FindIndex(m => m.Id == catalogueId);
            var wasMissing = i >= 0 && _models[i].Missing;
            if (i >= 0) _models[i] = With(_models[i], installed: false, active: false);
            if (wasActive) _activeId = switchToId;
        }

        StatusChanged?.Invoke(Snapshot());
        DownloadProgress?.Invoke(new DownloadProgressEvent { CatalogueId = catalogueId, State = "removed" });
        return Task.CompletedTask;
    }

    public List<string> DamagedRemovals { get; } = new();

    public Task RemoveDamagedModelAsync(string catalogueId, CancellationToken ct = default)
    {
        DamagedRemovals.Add(catalogueId);
        return RemoveModelAsync(catalogueId, null, ct);
    }

    /// <summary>Health checks the fake answers with. Null: a sample built from the scenario (one warning when loaded).</summary>
    public HealthReport? HealthOverride { get; set; }

    public int HealthCalls { get; private set; }

    /// <summary>
    /// A sample report. Running with a model: everything fine except a graphics card that cannot be used, so the
    /// card shows one warning. Without a model: the model check asks for one.
    /// </summary>
    public Task<HealthReport> GetHealthAsync(CancellationToken ct = default)
    {
        Require();
        HealthCalls++;
        if (HealthOverride is { } fixedReport) return Task.FromResult(fixedReport);
        var hasModel = _activeId is not null;
        var checks = new List<HealthCheck>
        {
            new() { Id = HealthIds.Service, Status = HealthStatuses.Ok, Title = "Host service", Detail = "Portal AI Host is running and apps can connect." },
            new() { Id = HealthIds.Engine, Status = HealthStatuses.Ok, Title = "AI engine", Detail = "The AI engine files are in place." },
            new() { Id = HealthIds.Graphics, Status = HealthStatuses.Warn, Title = "Graphics card", Detail = "No supported graphics card was found, so models run on the processor. That works, but replies are slower." },
            hasModel
                ? new HealthCheck { Id = HealthIds.Model, Status = HealthStatuses.Ok, Title = "Chat model", Detail = "The model is ready and loads when an app asks for it.", FixAction = HealthFixes.LoadModel }
                : new HealthCheck { Id = HealthIds.Model, Status = HealthStatuses.Warn, Title = "Chat model", Detail = "No chat model is chosen yet, so apps cannot ask questions.", FixAction = HealthFixes.OpenModels },
            new() { Id = HealthIds.Disk, Status = Scenario == FakeScenario.LowDisk ? HealthStatuses.Warn : HealthStatuses.Ok, Title = "Disk space", Detail = Scenario == FakeScenario.LowDisk ? "The drive with your models has 1.1 GB free, which is too little to download another model." : "212.4 GB free on the models drive." },
            new() { Id = HealthIds.Memory, Status = HealthStatuses.Ok, Title = "Memory", Detail = "The chat model fits in the memory you allow." },
            new() { Id = HealthIds.EaseOff, Status = HealthStatuses.Ok, Title = "Easing off", Detail = "The AI is running at full speed for your settings." },
            new() { Id = HealthIds.MemoryCap, Status = HealthStatuses.Ok, Title = "Memory cap", Detail = "The memory limit is being kept." },
        };
        var notOk = checks.Count(c => c.Status != HealthStatuses.Ok);
        return Task.FromResult(new HealthReport
        {
            Status = notOk == 0 ? HealthStatuses.Ok : HealthStatuses.Warn,
            NeedsAttention = notOk,
            Checks = checks,
        });
    }

    public Task VerifyModelAsync(string catalogueId, CancellationToken ct = default)
    {
        Verifies.Add(catalogueId);
        StoreProgress?.Invoke(new StoreProgressEvent { Operation = StoreOperations.Verify, State = StoreStates.Running, CatalogueId = catalogueId, Fraction = 0.5 });
        if (VerifyOutcome == "damaged")
        {
            DamagedIds.Add(catalogueId);
            StoreProgress?.Invoke(new StoreProgressEvent { Operation = StoreOperations.Verify, State = StoreStates.Damaged, CatalogueId = catalogueId, Fraction = 1, Message = "x.gguf does not match the model list." });
        }
        else
        {
            DamagedIds.Remove(catalogueId);
            StoreProgress?.Invoke(new StoreProgressEvent { Operation = StoreOperations.Verify, State = StoreStates.Done, CatalogueId = catalogueId, Fraction = 1 });
        }

        return Task.CompletedTask;
    }

    /// <summary>Paths passed to "Add your own model" (path, copyIntoStore).</summary>
    public List<string> Imports { get; } = new();
    public List<(string Path, bool CopyIntoStore)> ImportCalls { get; } = new();
    public List<IReadOnlyList<string>> ImportBatches { get; } = new();
    public List<(string Id, string Path)> Relinks { get; } = new();
    public List<(string Id, IReadOnlyList<string> Paths)> RelinkBatches { get; } = new();

    /// <summary>When set, the next import is refused up front with this message.</summary>
    public string? RefuseImport { get; set; }

    /// <summary>Keeps an import running (no done event) so a test can cancel it.</summary>
    public bool HoldImport { get; set; }

    public Task ImportModelAsync(string path, CancellationToken ct = default) =>
        ImportModelAsync(path, copyIntoStore: false, ct);

    public Task ImportModelAsync(IReadOnlyList<string> paths, bool copyIntoStore, CancellationToken ct = default)
    {
        if (paths.Count == 0) return Task.CompletedTask;
        ImportBatches.Add(paths.ToArray());
        if (!copyIntoStore && Portal.AiHost.Core.Store.SplitGguf.TryParse(paths[0], out var anchor))
        {
            if (RefuseImport is { } why) throw new HostRequestException(ErrorCodes.InvalidRequest, why);
            foreach (var p in paths)
            {
                Imports.Add(p);
                ImportCalls.Add((p, copyIntoStore));
            }

            if (HoldImport)
            {
                StoreProgress?.Invoke(new StoreProgressEvent { Operation = StoreOperations.Import, State = StoreStates.Running, Fraction = 0.5, BytesDone = 50, BytesTotal = 100 });
                return Task.CompletedTask;
            }

            var part1 = Path.Combine(
                anchor.Directory,
                $"{anchor.Prefix}-00001-of-{anchor.TotalParts:00000}{Path.GetExtension(paths[0])}");
            var id = "external-" + Path.GetFileNameWithoutExtension(part1).ToLowerInvariant();
            var presentParts = new HashSet<int>();
            foreach (var p in paths)
            {
                if (Portal.AiHost.Core.Store.SplitGguf.TryParse(p, out var parsed) && string.Equals(parsed.SequenceKey, anchor.SequenceKey, StringComparison.Ordinal))
                {
                    presentParts.Add(parsed.PartIndex);
                }
            }

            var missing = Enumerable.Range(1, anchor.TotalParts).Where(n => !presentParts.Contains(n)).ToList();
            lock (_gate)
            {
                _models.RemoveAll(m => m.Id == id);
                _models.Add(new CatalogueModelSummary
                {
                    Id = id,
                    DisplayName = anchor.Prefix,
                    SizeBytes = 100L * Math.Max(1, presentParts.Count),
                    Installed = true,
                    ExistingCopy = true,
                    FitsThisPc = true,
                    FilePath = part1,
                    SplitPartCount = anchor.TotalParts,
                    MissingParts = missing.Count > 0 ? missing : null,
                });
            }

            StoreProgress?.Invoke(new StoreProgressEvent { Operation = StoreOperations.Import, State = StoreStates.Done, CatalogueId = id, Fraction = 1, BytesDone = 0, BytesTotal = 100, Message = $"Linked {anchor.Prefix} in place." });
            return Task.CompletedTask;
        }

        return ImportModelAsync(paths[0], copyIntoStore, ct);
    }

    public Task ImportModelAsync(string path, bool copyIntoStore, CancellationToken ct = default)
    {
        if (RefuseImport is { } why) throw new HostRequestException(ErrorCodes.InvalidRequest, why);
        Imports.Add(path);
        ImportCalls.Add((path, copyIntoStore));
        if (!copyIntoStore)
        {
            if (HoldImport)
            {
                StoreProgress?.Invoke(new StoreProgressEvent { Operation = StoreOperations.Import, State = StoreStates.Running, Fraction = 0.5, BytesDone = 50, BytesTotal = 100 });
                return Task.CompletedTask;
            }

            var name = Path.GetFileNameWithoutExtension(path);
            var id = "external-" + name.ToLowerInvariant();
            lock (_gate)
            {
                if (_models.All(m => m.Id != id))
                {
                    _models.Add(new CatalogueModelSummary
                    {
                        Id = id,
                        DisplayName = name,
                        SizeBytes = 100,
                        Installed = true,
                        ExistingCopy = true,
                        FitsThisPc = true,
                        FilePath = path,
                    });
                }
            }

            StoreProgress?.Invoke(new StoreProgressEvent { Operation = StoreOperations.Import, State = StoreStates.Done, CatalogueId = id, Fraction = 1, BytesDone = 0, BytesTotal = 100, Message = $"Linked {name} in place." });
            return Task.CompletedTask;
        }

        StoreProgress?.Invoke(new StoreProgressEvent { Operation = StoreOperations.Import, State = StoreStates.Running, Fraction = 0.5, BytesDone = 50, BytesTotal = 100 });
        if (!HoldImport)
        {
            var name = Path.GetFileNameWithoutExtension(path);
            var id = "user-" + name.ToLowerInvariant();
            lock (_gate)
            {
                _models.RemoveAll(m => m.ExistingCopy && string.Equals(m.FilePath, path, StringComparison.OrdinalIgnoreCase));
                _models.Add(new CatalogueModelSummary { Id = id, DisplayName = name, SizeBytes = 100, Installed = true, UserAdded = true, FitsThisPc = true, FilePath = path });
            }
            StoreProgress?.Invoke(new StoreProgressEvent { Operation = StoreOperations.Import, State = StoreStates.Done, CatalogueId = id, Fraction = 1, Message = "Added " + name + "." });
        }
        return Task.CompletedTask;
    }

    public Task RelinkModelAsync(string catalogueId, IReadOnlyList<string> paths, CancellationToken ct = default)
    {
        if (paths.Count == 0) return Task.CompletedTask;
        RelinkBatches.Add((catalogueId, paths.ToArray()));
        return RelinkModelAsync(catalogueId, paths[0], ct);
    }

    public Task RelinkModelAsync(string catalogueId, string newPath, CancellationToken ct = default)
    {
        Require();
        Relinks.Add((catalogueId, newPath));
        lock (_gate)
        {
            var i = _models.FindIndex(m => m.Id == catalogueId);
            if (i >= 0)
            {
                var old = _models[i];
                _models[i] = new CatalogueModelSummary
                {
                    Id = old.Id,
                    DisplayName = old.DisplayName,
                    Kind = old.Kind,
                    Engine = old.Engine,
                    SizeBytes = old.SizeBytes,
                    Installed = true,
                    Active = old.Active,
                    ExistingCopy = old.ExistingCopy,
                    FitsThisPc = true,
                    SourceApp = old.SourceApp,
                    Missing = false,
                    FilePath = newPath,
                };
            }
        }
        return Task.CompletedTask;
    }

    public bool HoldDiscoveryScan { get; set; }
    public List<string> DiscoveryScans { get; } = [];
    public int CancelDiscoveryCalls { get; private set; }

    public Task StartDiscoveryScanAsync(bool deepDriveScan = true, string? folder = null, CancellationToken ct = default)
    {
        Require();
        DiscoveryScans.Add(folder ?? (deepDriveScan ? "<drives>" : "<known>"));
        DiscoveryProgress?.Invoke(new DiscoveryProgressEvent { State = StoreStates.Running, Fraction = 0.5, FoundCount = 1, CurrentLocation = folder });
        if (!HoldDiscoveryScan)
        {
            DiscoveryProgress?.Invoke(new DiscoveryProgressEvent { State = StoreStates.Done, Fraction = 1, FoundCount = 1 });
        }

        return Task.CompletedTask;
    }

    public Task CancelDiscoveryScanAsync(CancellationToken ct = default)
    {
        CancelDiscoveryCalls++;
        DiscoveryProgress?.Invoke(new DiscoveryProgressEvent { State = StoreStates.Cancelled, Fraction = 1 });
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<string>> AddWatchedFolderAsync(string path, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            var list = new List<string>(_settings.WatchedModelFolders ?? []);
            if (!list.Contains(path, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(path);
            }

            _settings.WatchedModelFolders = list;
            return Task.FromResult<IReadOnlyList<string>>([.. list]);
        }
    }

    public Task<IReadOnlyList<string>> RemoveWatchedFolderAsync(string path, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            var list = (_settings.WatchedModelFolders ?? [])
                .Where(p => !string.Equals(p, path, StringComparison.OrdinalIgnoreCase))
                .ToList();
            _settings.WatchedModelFolders = list.Count == 0 ? null : list;
            return Task.FromResult<IReadOnlyList<string>>([.. list]);
        }
    }

    public Task<string> GetStoreFolderAsync(CancellationToken ct = default) => Task.FromResult(_settings.ModelsFolder ?? "");

    public Task MoveStoreAsync(string parentFolder, CancellationToken ct = default)
    {
        if (RefuseMove is { } why) throw new HostRequestException(ErrorCodes.InvalidRequest, why);
        Moves.Add(parentFolder);
        StoreProgress?.Invoke(new StoreProgressEvent { Operation = StoreOperations.Move, State = StoreStates.Running, Fraction = 0.4 });
        if (!HoldMove)
            StoreProgress?.Invoke(new StoreProgressEvent { Operation = StoreOperations.Move, State = StoreStates.Done, Fraction = 1, Message = "Your models were moved." });
        return Task.CompletedTask;
    }

    /// <summary>What the fake host offers to free up; a clean removes the ticked items from it.</summary>
    public List<CleanupItemInfo> CleanupSample { get; } =
    [
        new() { Id = "part|sample-a", Kind = CleanupKinds.Partial, Label = "sample-model-q4.gguf", Detail = "Unfinished download, untouched for 12 days", Bytes = 1_800_000_000, FileCount = 1 },
        new() { Id = "old|sample-b", Kind = CleanupKinds.OldCopies, Label = "Old copies of your models", Detail = "Left in the earlier folder after a move; the new copies are recorded as checked", Bytes = 4_200_000_000, FileCount = 2 },
        new() { Id = "damaged|sample-c|900", Kind = CleanupKinds.Damaged, Label = "Sample damaged model", Detail = "x.gguf does not match the model list.", Bytes = 900_000_000, FileCount = 1 },
    ];

    /// <summary>When set, the next scan reports the host as busy with this reason.</summary>
    public string? CleanupBusy { get; set; }

    public int CleanupCalls { get; private set; }

    public Task<CleanupScan> ScanCleanupAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            return Task.FromResult(CleanupBusy is { } busy
                ? new CleanupScan { BusyReason = busy }
                : new CleanupScan { Items = [.. CleanupSample], TotalBytes = CleanupSample.Sum(i => i.Bytes) });
        }
    }

    public Task<CleanupResult> CleanupAsync(IReadOnlyCollection<string> itemIds, CancellationToken ct = default)
    {
        lock (_gate)
        {
            CleanupCalls++;
            var taken = CleanupSample.Where(i => itemIds.Contains(i.Id)).ToList();
            CleanupSample.RemoveAll(i => itemIds.Contains(i.Id));
            return Task.FromResult(new CleanupResult { FreedBytes = taken.Sum(i => i.Bytes), Removed = [.. taken.Select(i => i.Label)] });
        }
    }

    public Task CancelStoreOperationAsync(CancellationToken ct = default)
    {
        CancelStoreCalls++;
        if (HoldImport)
        {
            HoldImport = false;
            StoreProgress?.Invoke(new StoreProgressEvent { Operation = StoreOperations.Import, State = StoreStates.Cancelled });
            return Task.CompletedTask;
        }
        if (HoldMove)
        {
            HoldMove = false;
            StoreProgress?.Invoke(new StoreProgressEvent { Operation = StoreOperations.Move, State = StoreStates.Cancelled, Message = "The move was cancelled. Your models are where they were." });
        }

        return Task.CompletedTask;
    }

    public Task RemoveModelAsync(string catalogueId, CancellationToken ct = default) => RemoveModelAsync(catalogueId, null, ct);

    private static CatalogueModelSummary With(CatalogueModelSummary m, bool installed, bool active) => new()
    {
        Id = m.Id, DisplayName = m.DisplayName, Kind = m.Kind, Engine = m.Engine, SizeBytes = m.SizeBytes, Quality = m.Quality,
        Recommended = m.Recommended, Installed = installed, Active = active, FitsThisPc = m.FitsThisPc, Reason = m.Reason,
    };

    public Task CancelDownloadAsync(string catalogueId, CancellationToken ct = default) =>
        CancelDownloadAsync(catalogueId, deletePartial: true, ct);

    public Task CancelDownloadAsync(string catalogueId, bool deletePartial, CancellationToken ct = default)
    {
        List<DownloadProgressEvent> events = new();
        lock (_gate)
        {
            _downloadOrder.Remove(catalogueId);
            _downloadErrors.Remove(catalogueId);
            if (deletePartial)
            {
                _downloads.Remove(catalogueId);
                events.Add(new DownloadProgressEvent { CatalogueId = catalogueId, State = "cancelled", PartialKept = false });
            }
            else if (_downloads.TryGetValue(catalogueId, out var cur))
            {
                var kept = cur.BytesDone > 0;
                if (kept)
                {
                    var ev = new DownloadProgressEvent
                    {
                        CatalogueId = catalogueId, State = "cancelled", PartialKept = true,
                        BytesDone = cur.BytesDone, BytesTotal = cur.BytesTotal,
                    };
                    _downloads[catalogueId] = ev;
                    events.Add(ev);
                }
                else
                {
                    _downloads.Remove(catalogueId);
                    events.Add(new DownloadProgressEvent { CatalogueId = catalogueId, State = "cancelled", PartialKept = false });
                }
            }

            if (!_downloads.Values.Any(x => x.State == "downloading") && _downloadOrder.Count > 0)
            {
                var nextId = _downloadOrder[0];
                if (_downloads.TryGetValue(nextId, out var next))
                {
                    var promoted = Make(nextId, "downloading", next.BytesDone, next.BytesTotal, 0);
                    _downloads[nextId] = promoted;
                    events.Add(promoted);
                }
            }
        }

        foreach (var ev in events) DownloadProgress?.Invoke(ev);
        return Task.CompletedTask;
    }

    public Task PauseAllDownloadsAsync(CancellationToken ct = default)
    {
        List<DownloadProgressEvent> events = new();
        lock (_gate)
        {
            foreach (var id in _downloadOrder.ToList())
            {
                if (_downloads.TryGetValue(id, out var d))
                {
                    var ev = Make(id, "paused", d.BytesDone, d.BytesTotal);
                    _downloads[id] = ev;
                    events.Add(ev);
                }
            }

            _downloadOrder.Clear();
        }

        foreach (var ev in events) DownloadProgress?.Invoke(ev);
        return Task.CompletedTask;
    }

    public async Task ResumeAllDownloadsAsync(CancellationToken ct = default)
    {
        List<string> ids;
        lock (_gate)
        {
            ids = _downloads.Where(kv => kv.Value.State is "paused" or "failed").Select(kv => kv.Key).ToList();
        }

        foreach (var id in ids)
        {
            await StartDownloadAsync(id, ct).ConfigureAwait(false);
        }
    }

    public Task ReorderDownloadAsync(string catalogueId, int targetIndex, CancellationToken ct = default)
    {
        List<DownloadProgressEvent> events = new();
        lock (_gate)
        {
            var oldIndex = _downloadOrder.IndexOf(catalogueId);
            if (oldIndex < 0) return Task.CompletedTask;
            targetIndex = Math.Clamp(targetIndex, 0, _downloadOrder.Count - 1);
            if (oldIndex == targetIndex) return Task.CompletedTask;
            _downloadOrder.RemoveAt(oldIndex);
            _downloadOrder.Insert(targetIndex, catalogueId);
            for (var i = 0; i < _downloadOrder.Count; i++)
            {
                var id = _downloadOrder[i];
                if (_downloads.TryGetValue(id, out var d))
                {
                    var state = i == 0 ? "downloading" : "queued";
                    var ev = Make(id, state, d.BytesDone, d.BytesTotal, i);
                    _downloads[id] = ev;
                    events.Add(ev);
                }
            }
        }

        foreach (var ev in events) DownloadProgress?.Invoke(ev);
        return Task.CompletedTask;
    }

    public List<string> Activations { get; } = new();

    public Task ActivateModelAsync(string catalogueId, CancellationToken ct = default)
    {
        Activations.Add(catalogueId);
        lock (_gate) _activeId = catalogueId;
        StatusChanged?.Invoke(Snapshot());
        return Task.CompletedTask;
    }

    public Task<HostSettings> GetSettingsAsync(CancellationToken ct = default)
    {
        Require();
        lock (_gate) return Task.FromResult(_settings);
    }

    /// <summary>Demo graphics card pressure reported by the performance status (none, busy or unknown).</summary>
    public string GpuPressureState { get; set; } = GpuPressureStates.None;

    /// <summary>Settings sent to <see cref="SetSettingsAsync"/>, oldest first (checks read them).</summary>
    public List<HostSettings> SavedSettings { get; } = new();

    /// <summary>A 64 GB, 12 core PC with an 8 GB card, so the page shows realistic ranges.</summary>
    public Task<PerformanceView> GetPerformanceAsync(HostSettings? candidate = null, CancellationToken ct = default)
    {
        Require();
        const long gb = 1L << 30;
        HostSettings s;
        lock (_gate) s = candidate ?? _settings;
        var preset = s.Preset is "quiet" or "fast" or "custom" ? s.Preset : "balanced";
        long memory = s.MemoryLimitBytes ?? (preset == "quiet" ? 32 * gb : preset == "fast" ? 56 * gb : 51 * gb);
        var compute = s.Compute is "gpu" or "cpu" ? s.Compute : "auto";
        var fit = memory < 12 * gb ? "needs_smaller_model" : compute == "cpu" ? "cpu_only" : memory < 20 * gb ? "fits_partial" : "fits_fully";
        var view = new PerformanceView
        {
            Info = new PerformanceInfo
            {
                Preset = preset,
                MemoryLimitBytes = memory,
                KeepFreeBytes = s.KeepFreeBytes ?? 8 * gb,
                Compute = compute,
                ComputeEffective = compute == "cpu" ? "cpu" : "gpu",
                GpuMemoryLimitBytes = s.GpuMemoryLimitBytes ?? 7 * gb + gb / 2,
                CpuThreads = s.CpuThreads ?? (preset == "quiet" ? 6 : preset == "fast" ? 11 : 10),
                Priority = s.Priority == "normal" ? "normal" : "low",
                CpuCeilingPercent = Math.Clamp(s.CpuCeilingPercent, 20, 100),
                EaseOff = EaseOffReasons.Normalize(s.EaseOff),
                Fit = fit,
                Ranges = new PerformanceRanges
                {
                    MemoryLimitBytes = new NumberRange { Min = 2 * gb, Max = 56 * gb, Step = gb },
                    KeepFreeBytes = new NumberRange { Min = 2 * gb, Max = 32 * gb, Step = gb },
                    GpuMemoryLimitBytes = new NumberRange { Min = gb, Max = 7 * gb + gb / 2, Step = gb / 2 },
                    CpuThreads = new NumberRange { Min = 1, Max = 11 },
                    GpuAvailable = true,
                },
            },
            RamBytes = 64 * gb,
            LogicalCores = 12,
            GpuName = "AMD Radeon RX 6600",
            GpuVramBytes = 8 * gb,
            FitModel = "Qwen3 14B",
            SmallerModel = fit == "needs_smaller_model" ? "Qwen3 4B" : null,
            Presets = new()
            {
                ["quiet"] = new PerformancePresetValues { MemoryLimitBytes = 32 * gb, CpuThreads = 6, Priority = "low" },
                ["balanced"] = new PerformancePresetValues { MemoryLimitBytes = 51 * gb, CpuThreads = 10, Priority = "low" },
                ["fast"] = new PerformancePresetValues { MemoryLimitBytes = 56 * gb, CpuThreads = 11, Priority = "normal" },
            },
            DesktopReserveBytes = (long)(1.5 * gb),
            DedicatedVramBytes = 8 * gb,
            EstimatedWeightsAndOverheadBytes = 4 * gb,
            EstimatedKvBytesPer1kCtx = 32L << 20,
            Q8KvAboveTokens = 16_384,
            EstimatedPlanGpuBytes = (s.ContextTokensOverride ?? 32768) >= 131072 ? 8 * gb : 5 * gb,
            WouldExceedDesktopReserve = (s.ContextTokensOverride ?? 0) >= 131072 || (s.ParallelSlotsOverride ?? 0) >= 4,
        };
        view.Info.GpuPressure = new GpuPressureInfo { State = GpuPressureState, Reason = GpuPressureState == GpuPressureStates.Busy ? GpuPressureReasons.OtherAppLoad : null };
        view.Info.ContextTokensOverride = s.ContextTokensOverride;
        view.Info.ParallelSlotsOverride = s.ParallelSlotsOverride;
        view.Info.UmaSpillSlowdownFactor = s.UmaSpillSlowdownFactor ?? HostSettings.DefaultUmaSpillSlowdownFactor;
        for (var b = 2; b <= 56; b++)
        {
            view.MemoryStops.Add(new MemoryStop
            {
                Bytes = b * gb,
                FitsModel = b < 5 ? null : b < 10 ? "Qwen3 8B" : b < 20 ? "Qwen3 14B" : "Qwen3 30B A3B",
                Fit = b < 5 ? null : b < 12 ? "fits_partial" : "fits_fully",
            });
        }

        return Task.FromResult(view);
    }

    /// <summary>Optional test hook wrapping <see cref="SetSettingsAsync"/> so tests can delay or fail specific saves.</summary>
    public Func<HostSettings, Func<Task<SettingsSaved>>, Task<SettingsSaved>>? SetSettingsInterceptor { get; set; }

    public Task<SettingsSaved> SetSettingsAsync(HostSettings settings, CancellationToken ct = default)
    {
        Task<SettingsSaved> Apply()
        {
            lock (_gate) SavedSettings.Add(settings);
            bool moved;
            lock (_gate)
            {
                moved = !string.Equals(_settings.ModelsFolder, settings.ModelsFolder, StringComparison.OrdinalIgnoreCase);
                _settings = settings;
            }
            return Task.FromResult(new SettingsSaved { ModelsFolderChanged = moved, AppliesAtRestart = moved });
        }

        return SetSettingsInterceptor is { } interceptor ? interceptor(settings, Apply) : Apply();
    }

    /// <summary>The turns of the latest "Try it" request (for tests).</summary>
    public IReadOnlyList<TryItTurn> LastTryItTurns { get; private set; } = [];

    public async IAsyncEnumerable<TryItPiece> TryItAsync(IReadOnlyList<TryItTurn> turns, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        Require();
        LastTryItTurns = turns.ToList();
        var prompt = turns.LastOrDefault(t => t.IsUser)?.Text ?? "";
        var first = Environment.TickCount64;
        long firstAt = 0, count = 0;
        if (prompt.Contains("[think]", StringComparison.Ordinal))
        {
            await Task.Delay(40, ct).ConfigureAwait(false);
            firstAt = Environment.TickCount64;
            count++;
            yield return new TryItPiece("Working out what to say. ", true);
        }

        foreach (var word in ("This is a sample reply from the practice host. You asked: " + prompt).Split(' '))
        {
            await Task.Delay(40, ct).ConfigureAwait(false);
            if (firstAt == 0) firstAt = Environment.TickCount64;
            count++;
            yield return new TryItPiece(word + " ");
        }

        var end = Environment.TickCount64;
        yield return new TryItPiece("", false, new TryItStats(firstAt - first, end - first, count, 25.0, false));
    }

    public Task CancelTryItAsync() => Task.CompletedTask;

    public event Action? RemoteChanged;

    /// <summary>The paired devices the fake reports (tests add some).</summary>
    public List<PairedDeviceSummary> Devices { get; } = new();

    /// <summary>The code the fake shows while a pairing is open.</summary>
    public PairingOfferInfo? Pairing { get; private set; }

    public int PairingStarts { get; private set; }

    /// <summary>The models the fake says devices loaded (shown as "Loaded by").</summary>
    public List<LoadedModelInfo> LoadedModels { get; } = new();

    public int TakeBacks { get; private set; }

    /// <summary>Network posture reported by <see cref="GetRemoteAsync"/> in tests.</summary>
    public string RemoteNetworkProfile { get; set; } = NetworkProfileNames.Private;
    public string RemoteNetworkAdapterKind { get; set; } = NetworkAdapterKinds.Ethernet;
    public string RemoteFirewallStatus { get; set; } = FirewallRuleStatuses.Allowed;

    public Task<RemoteStatus> GetRemoteAsync(CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            return Task.FromResult(new RemoteStatus
            {
                Enabled = _settings.Remote.Enabled,
                Listening = _settings.Remote.Enabled,
                Port = _settings.Remote.Port,
                HostName = "Desk PC",
                Addresses = ["192.168.1.20"],
                Fingerprint = "fake-fingerprint",
                Devices = [.. Devices],
                AllowReplaceModels = _settings.Remote.AllowReplaceModels,
                RelayAdmission = _settings.Remote.RelayAdmission,
                LoadedModels = [.. LoadedModels],
                Pairing = _settings.Remote.Enabled ? Pairing : null,
                Relay = _settings.Remote.Enabled && _settings.Remote.Relay ? RelayStates.Connected : RelayStates.Off,
                NetworkProfile = RemoteNetworkProfile,
                NetworkAdapterKind = RemoteNetworkAdapterKind,
                FirewallStatus = RemoteFirewallStatus,
            });
        }
    }

    public Task<PairingOfferInfo> StartPairingAsync(CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            if (!_settings.Remote.Enabled) throw new HostRequestException("feature_disabled", "Turn on other devices first.");
            PairingStarts++;
            Pairing = new PairingOfferInfo
            {
                Code = "ABCD-EFGH-JKMN",
                ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
                HostName = "Desk PC",
                Address = "192.168.1.20",
                Port = _settings.Remote.Port,
                Fingerprint = "fake-fingerprint",
                QrText = "portalai://pair?h=192.168.1.20&p=48123&f=fake-fingerprint&c=ABCDEFGHJKMN&n=Desk%20PC&r=https://portal-relay.portalai.workers.dev",
            };
            return Task.FromResult(Pairing);
        }
    }

    public Task CancelPairingAsync(CancellationToken ct = default)
    {
        Require();
        lock (_gate) Pairing = null;
        RemoteChanged?.Invoke();
        return Task.CompletedTask;
    }

    /// <summary>How many times the relay key was replaced.</summary>
    public int RelayKeyRotations { get; private set; }

    /// <summary>When set, replacing the relay key is refused with this text.</summary>
    public string? RefuseRotate { get; set; }

    public Task RotateRelayKeyAsync(CancellationToken ct = default)
    {
        Require();
        if (RefuseRotate is { } why) throw new HostRequestException(ErrorCodes.InvalidRequest, why);
        RelayKeyRotations++;
        RemoteChanged?.Invoke();
        return Task.CompletedTask;
    }

    public Task RemoveDeviceAsync(string deviceId, CancellationToken ct = default)
    {
        Require();
        lock (_gate) Devices.RemoveAll(d => d.DeviceId == deviceId);
        RemoteChanged?.Invoke();
        return Task.CompletedTask;
    }

    public Task SetModelControlAsync(string deviceId, bool enabled, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            var device = Devices.FirstOrDefault(d => d.DeviceId == deviceId)
                ?? throw new HostRequestException("not_found", "Unknown device.");
            device.ModelControl = enabled;
        }

        RemoteChanged?.Invoke();
        return Task.CompletedTask;
    }

    public Task SetDeviceUseExternalModelsAsync(string deviceId, bool enabled, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            var device = Devices.FirstOrDefault(d => d.DeviceId == deviceId)
                ?? throw new HostRequestException("not_found", "Unknown device.");
            device.UseExternalModels = enabled;
        }

        RemoteChanged?.Invoke();
        return Task.CompletedTask;
    }

    public Task TakeBackAsync(string kind, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            TakeBacks++;
            LoadedModels.RemoveAll(m => m.Kind == kind);
        }

        RemoteChanged?.Invoke();
        return Task.CompletedTask;
    }

    public Task PauseDeviceAsync(string deviceId, string? app, bool paused, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            var d = Devices.FirstOrDefault(x => x.DeviceId == deviceId) ?? throw new HostRequestException("not_found", "Unknown device.");
            if (app is null)
            {
                d.Paused = paused;
            }
            else
            {
                d.PausedApps.RemoveAll(a => a == app);
                if (paused) d.PausedApps.Add(app);
                foreach (var row in d.Apps.Where(a => a.Name == app)) row.Paused = paused;
            }
        }

        RemoteChanged?.Invoke();
        return Task.CompletedTask;
    }

    public SetDeviceSettingsCommand? LastDeviceSettings { get; private set; }

    public Task SetDeviceSettingsAsync(SetDeviceSettingsCommand settings, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            var d = Devices.FirstOrDefault(x => x.DeviceId == settings.DeviceId) ?? throw new HostRequestException("not_found", "Unknown device.");
            LastDeviceSettings = settings;
            d.PriorityEqual = settings.PriorityEqual;
            d.MaxRequestsPerDay = settings.MaxRequestsPerDay;
            d.MaxTokensPerDay = settings.MaxTokensPerDay;
            d.QuietStart = settings.QuietStart;
            d.QuietEnd = settings.QuietEnd;
            d.AllowedModels = [.. settings.AllowedModels];
        }

        RemoteChanged?.Invoke();
        return Task.CompletedTask;
    }

    public Task RenameDeviceAsync(string deviceId, string name, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            var d = Devices.FirstOrDefault(x => x.DeviceId == deviceId) ?? throw new HostRequestException("not_found", "Unknown device.");
            if (string.IsNullOrWhiteSpace(name)) throw new HostRequestException("invalid_request", "The name is empty.");
            d.Name = name.Trim();
        }

        RemoteChanged?.Invoke();
        return Task.CompletedTask;
    }

    /// <summary>Pushes a remote-changed event with nothing new (a burst test).</summary>
    public void CompletePairingNoop() => RemoteChanged?.Invoke();

    // ---- Model control, laptop side (client mode) ----

    /// <summary>The fake is a laptop using another PC.</summary>
    public bool ClientMode { get; set; }

    public string ClientPcName { get; set; } = "Desk PC";

    /// <summary>This laptop has Model control on the PC.</summary>
    public bool ModelControlGranted { get; set; }

    /// <summary>The PC's installed models as the fake PC reports them.</summary>
    public List<DeviceModelState> RemoteModels { get; } =
    [
        new() { Id = "alpha", DisplayName = "Alpha", Kind = ModelKinds.Chat, SizeBytes = 2_000_000_000 },
        new() { Id = "beta", DisplayName = "Beta", Kind = ModelKinds.Chat, SizeBytes = 4_000_000_000 },
    ];

    /// <summary>Makes the next load or unload fail like the PC would (code, reason).</summary>
    public (string Code, string? Reason)? NextRemoteError { get; set; }

    public Dictionary<string, string> AppModelChoices { get; } = new(StringComparer.Ordinal);

    public List<string> RemoteCalls { get; } = [];


    // ---- client mode state, link and settings ----

    /// <summary>A PC is saved while this fake is in server mode (the status still names it).</summary>
    public bool SavedPairing { get; set; }

    /// <summary>Link state while in client mode: connecting, connected, unreachable, revoked, fingerprint_changed, stopped.</summary>
    public string ClientLinkState { get; set; } = "connected";

    public string ClientRoute { get; set; } = "lan";

    public int? ClientRtt { get; set; } = 12;

    public string ClientFallbackValue { get; set; } = ClientFallbackModes.None;

    public bool FallbackUnset { get; set; } = true;

    public bool FallbackPromptPending { get; set; }

    public bool UsingLaptopModel { get; set; }

    public string RelayModeValue { get; set; } = RelayModes.Auto;

    public bool UseRelayValue { get; set; }

    /// <summary>Every client.* call the window made, in order (for example <c>setfallback:local</c>, <c>promptshown</c>).</summary>
    public List<string> ClientCalls { get; } = [];

    public List<PairCommand> PairCalls { get; } = [];

    /// <summary>What the next client.pair answers; null: a success naming <see cref="ClientPcName"/>.</summary>
    public PairResult? NextPairResult { get; set; }

    /// <summary>Runs inside a pairing call (a test holds it open to see the progress state or cancel).</summary>
    public Func<CancellationToken, Task>? PairHook { get; set; }

    /// <summary>Makes the next client.* call throw like a host that went away.</summary>
    public bool ClientStatusFails { get; set; }

    /// <summary>How many times the window read the client status.</summary>
    public int StatusReads { get; private set; }

    public ClientModeStatus ClientStatusNow()
    {
        lock (_gate)
        {
            var link = ClientMode;
            return new ClientModeStatus
            {
                Mode = link ? HostModes.Client : HostModes.Server,
                Paired = link || SavedPairing,
                PcName = link || SavedPairing ? ClientPcName : null,
                State = link ? ClientLinkState : null,
                Route = link ? (ClientLinkState == "connected" ? ClientRoute : "down") : null,
                RttMs = link && ClientLinkState == "connected" ? ClientRtt : null,
                ClientFallback = ClientFallbackValue,
                FallbackUnset = FallbackUnset,
                FallbackPromptPending = FallbackPromptPending,
                UsingLaptopModel = link && UsingLaptopModel,
                RelayMode = RelayModeValue,
                UseRelay = UseRelayValue,
                ModelControl = link ? ModelControlGranted : null,
                LoadedOnPc = RemoteModels.Where(m => m.LoadedBy == "dev_me").Select(m => m.Id).ToList(),
            };
        }
    }

    public Task<ClientModeStatus> GetClientStatusAsync(CancellationToken ct = default)
    {
        Require();
        if (ClientStatusFails) throw new HostUnavailableException();
        lock (_gate) StatusReads++;
        return Task.FromResult(ClientStatusNow());
    }

    public Task<ClientModeStatus> SetClientModeAsync(string mode, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            ClientCalls.Add("setmode:" + mode);
            if (mode == HostModes.Client && !SavedPairing && !ClientMode)
            {
                var refused = ClientStatusNow();
                refused.Refused = "not_paired";
                return Task.FromResult(refused);
            }

            ClientMode = mode == HostModes.Client;
        }

        RemoteChanged?.Invoke();
        return Task.FromResult(ClientStatusNow());
    }

    public Task<ClientModeStatus> SetClientFallbackAsync(string fallback, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            ClientCalls.Add("setfallback:" + fallback);
            ClientFallbackValue = fallback;
            FallbackUnset = false;
        }

        return Task.FromResult(ClientStatusNow());
    }

    public Task<ClientModeStatus> SetRelayModeAsync(string relayMode, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            ClientCalls.Add("setrelaymode:" + relayMode);
            RelayModeValue = relayMode;
        }

        return Task.FromResult(ClientStatusNow());
    }

    public Task<ClientModeStatus> SetUseRelayAsync(bool enabled, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            ClientCalls.Add("userelay:" + enabled);
            UseRelayValue = enabled;
        }

        return Task.FromResult(ClientStatusNow());
    }

    public Task<ClientModeStatus> MarkFallbackPromptShownAsync(CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            ClientCalls.Add("promptshown");
            FallbackPromptPending = false;
        }

        return Task.FromResult(ClientStatusNow());
    }

    public async Task<PairResult> PairClientAsync(PairCommand command, CancellationToken ct = default)
    {
        Require();
        lock (_gate) PairCalls.Add(command);
        if (PairHook is { } hook) await hook(ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            ClientCalls.Add("pair");
            if (NextPairResult is { } fixedResult)
            {
                NextPairResult = null;
                fixedResult.Status = ClientStatusNow();
                return fixedResult;
            }

            SavedPairing = true;
            ClientMode = true;
            ClientLinkState = "connecting";
        }

        RemoteChanged?.Invoke();
        return new PairResult { Ok = true, PcName = ClientPcName, Status = ClientStatusNow() };
    }

    public Task<ClientModeStatus> UnpairClientAsync(CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            ClientCalls.Add("unpair");
            ClientMode = false;
            SavedPairing = false;
            UsingLaptopModel = false;
        }

        RemoteChanged?.Invoke();
        return Task.FromResult(ClientStatusNow());
    }

    public event Action<DeviceAlert>? DeviceAlerted;

    /// <summary>The host announces a new pairing or a device connecting from away.</summary>
    public void RaiseDeviceAlert(string kind, string deviceName) =>
        DeviceAlerted?.Invoke(new DeviceAlert { Kind = kind, DeviceId = "dev_x", DeviceName = deviceName });

    private RemoteModelsAnswer RemoteAnswer(string? code = null, string? reason = null, string? message = null)
    {
        lock (_gate)
        {
            var answer = new RemoteModelsAnswer
            {
                Ok = code is null,
                ModelControl = ModelControlGranted,
                PcName = ClientPcName,
                DeviceId = "dev_me",
                Models = RemoteModels.Select(m => new DeviceModelState
                {
                    Id = m.Id, DisplayName = m.DisplayName, Kind = m.Kind, SizeBytes = m.SizeBytes, FitsThisPc = m.FitsThisPc,
                    State = m.State, Placement = m.Placement, LoadedBy = m.LoadedBy,
                }).ToList(),
                ErrorCode = code,
                Reason = reason,
                Message = message,
            };
            return answer;
        }
    }

    public Task<RemoteModelsAnswer> ListRemoteModelsAsync(CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            RemoteCalls.Add("list");
            return Task.FromResult(ModelControlGranted
                ? RemoteAnswer()
                : RemoteAnswer(ErrorCodes.ModelControlRequired, null, "This laptop does not have Model control. Ask the PC owner."));
        }
    }

    public Task<RemoteModelsAnswer> LoadRemoteModelAsync(string modelId, string? placement, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            RemoteCalls.Add($"load:{modelId}:{placement ?? "auto"}");
            if (!ModelControlGranted)
            {
                return Task.FromResult(RemoteAnswer(ErrorCodes.ModelControlRequired, null, "This laptop does not have Model control. Ask the PC owner."));
            }

            if (NextRemoteError is { } error)
            {
                NextRemoteError = null;
                return Task.FromResult(RemoteAnswer(error.Code, error.Reason, "The PC said no."));
            }

            var model = RemoteModels.FirstOrDefault(m => m.Id == modelId);
            if (model is null)
            {
                return Task.FromResult(RemoteAnswer(ErrorCodes.NotFound, null, "The PC does not have that model."));
            }

            foreach (var other in RemoteModels.Where(m => m.LoadedBy == "dev_me" && m.Kind == model.Kind))
            {
                other.State = "unloaded";
                other.LoadedBy = null;
                other.Placement = null;
            }

            model.State = "loaded";
            model.LoadedBy = "dev_me";
            model.Placement = placement ?? DevicePlacements.Auto;
            return Task.FromResult(RemoteAnswer());
        }
    }

    public Task<RemoteModelsAnswer> UnloadRemoteModelAsync(string modelId, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            RemoteCalls.Add($"unload:{modelId}");
            if (!ModelControlGranted)
            {
                return Task.FromResult(RemoteAnswer(ErrorCodes.ModelControlRequired, null, "This laptop does not have Model control. Ask the PC owner."));
            }

            if (NextRemoteError is { } error)
            {
                NextRemoteError = null;
                return Task.FromResult(RemoteAnswer(error.Code, error.Reason, "The PC said no."));
            }

            var model = RemoteModels.FirstOrDefault(m => m.Id == modelId && m.LoadedBy == "dev_me");
            if (model is null)
            {
                return Task.FromResult(RemoteAnswer(ErrorCodes.ModelConflict, ModelConflictReasons.NotLoadedByDevice,
                    "This laptop did not load that model, so it cannot unload it."));
            }

            model.State = "unloaded";
            model.LoadedBy = null;
            model.Placement = null;
            return Task.FromResult(RemoteAnswer());
        }
    }

    public Task<AppModelList> GetAppModelsAsync(CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            return Task.FromResult(new AppModelList
            {
                Apps = AppModelChoices.Select(p => new AppModelEntry { AppId = p.Key, ModelId = p.Value }).ToList(),
            });
        }
    }

    public Task<AppModelList> SetAppModelAsync(string appId, string? modelId, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            if (string.IsNullOrEmpty(modelId)) AppModelChoices.Remove(appId);
            else AppModelChoices[appId] = modelId;
            RemoteCalls.Add($"appmodel:{appId}:{modelId ?? "-"}");
        }

        return GetAppModelsAsync(ct);
    }


    /// <summary>Pretends a device finished pairing: it appears in the list and the code is used up.</summary>
    public void CompletePairing(string name)
    {
        lock (_gate)
        {
            Devices.Add(new PairedDeviceSummary { DeviceId = "dev_" + (Devices.Count + 1), Name = name, CreatedAt = DateTimeOffset.UtcNow });
            Pairing = null;
        }

        RemoteChanged?.Invoke();
    }

    /// <summary>What the fake reports as live use while the model is loaded.</summary>
    public HostUsage Usage { get; set; } = new()
    {
        RamUsedBytes = 18L * 1024 * 1024 * 1024, VramUsedBytes = 7L * 1024 * 1024 * 1024, CpuPercent = 12,
        GenerationTokensPerSecond = 28, UpdatedAt = DateTimeOffset.UtcNow,
    };

    /// <summary>What the fake reports as today's activity.</summary>
    public List<AppActivity> Activity { get; } = new();

    /// <summary>When set, load and unload wait for it first (tests use it to see the pending state).</summary>
    public Task? EngineGate { get; set; }

    /// <summary>When set, load and unload fail with this reason.</summary>
    public string? EngineFailure { get; set; }

    public int LoadCalls { get; private set; }
    public int UnloadCalls { get; private set; }

    public Task<IReadOnlyList<AppActivity>> GetActivityAsync(CancellationToken ct = default)
    {
        Require();
        return Task.FromResult<IReadOnlyList<AppActivity>>(Activity.ToList());
    }

    public int CancelLoadCalls { get; private set; }
    public bool SimulateTeardownStalledOnCancel { get; set; }

    public Task LoadEngineAsync(CancellationToken ct = default) => EngineAsync(true);

    public Task CancelLoadEngineAsync(CancellationToken ct = default)
    {
        Require();
        CancelLoadCalls++;
        lock (_gate)
        {
            _loadedNow = false;
        }

        if (SimulateTeardownStalledOnCancel)
        {
            EngineFailure = "The graphics driver is still freeing memory; restart Windows if it doesn't clear";
        }

        StatusChanged?.Invoke(Snapshot());
        return Task.CompletedTask;
    }

    public Task UnloadEngineAsync(CancellationToken ct = default) => EngineAsync(false);

    /// <summary>Raises the tray pop-up signal, like a click on the tray icon.</summary>
    public void RaiseTrayPopup(int x, int y) => TrayPopup?.Invoke(new TrayPopupEvent { X = x, Y = y });

    private async Task EngineAsync(bool load)
    {
        Require();
        if (load) LoadCalls++; else UnloadCalls++;
        if (EngineGate is { } gate) await gate.ConfigureAwait(false);
        if (EngineFailure is { } why) throw new HostRequestException("internal_error", why);
        lock (_gate) _loadedNow = load;
        StatusChanged?.Invoke(Snapshot());
    }

    public void Dispose() => _timer?.Dispose();

    // ---- Tool access (scripted; the same rules the host applies) ----

    private bool _toolAccess;
    private readonly List<ToolTokenSummary> _toolTokens = new();

    /// <summary>The token text the last create call answered, for tests that check it is shown once and not kept.</summary>
    public string? LastIssuedToolToken { get; private set; }

    /// <summary>Every create request received, for tests.</summary>
    public List<ToolTokenCreate> ToolCreateCalls { get; } = new();

    /// <summary>Adds a listed tool token without going through create (for tests that start with tokens).</summary>
    public void SeedToolToken(ToolTokenSummary token)
    {
        lock (_gate) _toolTokens.Add(token);
    }

    private readonly List<HomeLabServiceInfo> _homeLab = new();

    /// <summary>The saved HomeLab list, for tests.</summary>
    public IReadOnlyList<HomeLabServiceInfo> HomeLabServices
    {
        get { lock (_gate) return _homeLab.ToList(); }
    }

    /// <summary>When set, the fake refuses the next save with this sentence (for tests).</summary>
    public string? HomeLabSaveError { get; set; }

    public Task<HomeLabListing> GetHomeLabAsync(CancellationToken ct = default)
    {
        Require();
        lock (_gate) return Task.FromResult(HomeLabListingNow());
    }

    public Task<HomeLabListing> SaveHomeLabAsync(IReadOnlyList<HomeLabServiceInfo> services, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            if (HomeLabSaveError is { } error) throw new HostRequestException(ErrorCodes.InvalidRequest, error);
            _homeLab.Clear();
            _homeLab.AddRange(services);
            return Task.FromResult(HomeLabListingNow());
        }
    }

    public Task<HomeLabListing> ProbeHomeLabNowAsync(CancellationToken ct = default)
    {
        Require();
        lock (_gate) return Task.FromResult(HomeLabListingNow());
    }

    // Documentation addresses only (RFC 5737, example.test); nothing is ever probed in a fake run.
    private HomeLabListing HomeLabListingNow() => new()
    {
        Services = _homeLab.Select(s => new HomeLabServiceStatusInfo { Service = s, State = "up", RoundTripMs = 12, LastCheck = DateTimeOffset.UtcNow, LastUp = DateTimeOffset.UtcNow }).ToList(),
    };

    public Task<ToolTokenListing> GetToolAccessAsync(CancellationToken ct = default)
    {
        Require();
        lock (_gate) return Task.FromResult(ToolListing());
    }

    public Task<ToolTokenListing> SetToolAccessAsync(bool enabled, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            _toolAccess = enabled;
            return Task.FromResult(ToolListing());
        }
    }

    public Task<ToolTokenCreated> CreateToolTokenAsync(ToolTokenCreate request, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            ToolCreateCalls.Add(request);
            if (!_toolAccess) throw new HostRequestException(ErrorCodes.FeatureDisabled, "Tool access is off.");
            var name = request.Name?.Trim() ?? "";
            if (name.Length is < 1 or > 64 || request.Scopes.Count == 0 || !request.Scopes.All(ToolScopes.IsValid)
                || request.RequestsPerMinute is < 1 or > 600 || request.MaxConcurrent is < 1 or > 8
                || request.ExpiresInDays is < 1 or > 365
                || _toolTokens.Count(t => !t.Revoked && !t.Expired) >= 16)
                throw new HostRequestException(ErrorCodes.InvalidRequest, "The limits are not valid.");
            var now = DateTimeOffset.Now;
            var summary = new ToolTokenSummary
            {
                TokenId = "tt" + (_toolTokens.Count + 1),
                Name = name,
                Scopes = request.Scopes.Distinct().ToList(),
                RequestsPerMinute = request.RequestsPerMinute,
                MaxConcurrent = request.MaxConcurrent,
                CreatedAt = now,
                ExpiresAt = request.ExpiresInDays is { } d ? now.AddDays(d) : null,
            };
            _toolTokens.Add(summary);
            LastIssuedToolToken = "pah_fake_" + Guid.NewGuid().ToString("N");
            return Task.FromResult(new ToolTokenCreated { Token = LastIssuedToolToken, Summary = summary });
        }
    }

    public Task<ToolTokenListing> RevokeToolTokenAsync(string tokenId, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            var i = _toolTokens.FindIndex(t => t.TokenId == tokenId);
            if (i < 0) throw new HostRequestException(ErrorCodes.InvalidRequest, "No such tool token.");
            var t = _toolTokens[i];
            _toolTokens[i] = new ToolTokenSummary
            {
                TokenId = t.TokenId, Name = t.Name, Scopes = t.Scopes, RequestsPerMinute = t.RequestsPerMinute,
                MaxConcurrent = t.MaxConcurrent, CreatedAt = t.CreatedAt, ExpiresAt = t.ExpiresAt, LastUsedAt = t.LastUsedAt,
                Revoked = true, Expired = t.Expired,
            };
            return Task.FromResult(ToolListing());
        }
    }

    private ToolTokenListing ToolListing() => new() { Enabled = _toolAccess, Tokens = _toolTokens.ToList() };

    // ---- Works with (in memory; keys are only remembered as "has a key", never their text) ----

    private bool _backendsEnabled;
    private readonly List<BackendSummary> _backends = new();

    /// <summary>What a probe finds, for tests (empty by default: nothing is running).</summary>
    public List<BackendProbeResult> ProbeResults { get; } = new();

    /// <summary>Every grant change received, for tests.</summary>
    public List<(string AppId, bool Allowed)> ExternalGrantCalls { get; } = new();

    /// <summary>Adds a saved app with models without going through add (for tests and the design preview).</summary>
    public void SeedBackend(BackendSummary backend)
    {
        lock (_gate) _backends.Add(backend);
    }

    private bool _comfyEnabled;
    private string _comfyUrl = "http://127.0.0.1:8188";
    private string _comfyStatus = BackendStatuses.Disabled;
    private readonly List<ComfyUiWorkflowSummary> _comfyWorkflows = [];

    public bool ComfyUiReachable { get; set; } = true;

    public Task<ComfyUiConfig> GetComfyUiAsync(CancellationToken ct = default)
    {
        Require();
        lock (_gate) return Task.FromResult(ComfyUiConfigNow());
    }

    public Task<ComfyUiConfig> SaveComfyUiAsync(ComfyUiSaveCommand command, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            _comfyEnabled = command.Enabled;
            _comfyUrl = string.IsNullOrWhiteSpace(command.Url) ? "http://127.0.0.1:8188" : command.Url.Trim();
            _comfyStatus = _comfyEnabled ? BackendStatuses.Unknown : BackendStatuses.Disabled;
            return Task.FromResult(ComfyUiConfigNow());
        }
    }

    public Task<ComfyUiTestResult> TestComfyUiAsync(string? url = null, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            _comfyStatus = ComfyUiReachable ? BackendStatuses.Running : BackendStatuses.NotRunning;
            return Task.FromResult(new ComfyUiTestResult { Reachable = ComfyUiReachable, Status = _comfyStatus });
        }
    }

    public Task<ComfyUiConfig> ImportComfyUiWorkflowAsync(ComfyUiImportCommand command, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            if (string.IsNullOrWhiteSpace(command.Name) || string.IsNullOrWhiteSpace(command.WorkflowJson) || !command.WorkflowJson.TrimStart().StartsWith('{'))
            {
                throw new HostRequestException(ErrorCodes.InvalidRequest, "Invalid ComfyUI workflow.");
            }

            var id = "wf-" + (_comfyWorkflows.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            _comfyWorkflows.Add(new ComfyUiWorkflowSummary
            {
                Id = id,
                ModelId = "comfyui/" + id,
                Name = command.Name.Trim(),
                Kind = command.Kind == "video" ? "video" : "image",
                Mapping = command.Mapping ?? new ComfyUiWorkflowMappingDto(),
            });
            return Task.FromResult(ComfyUiConfigNow());
        }
    }

    public Task<ComfyUiConfig> RemoveComfyUiWorkflowAsync(string id, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            if (_comfyWorkflows.RemoveAll(w => w.Id == id) == 0)
            {
                throw new HostRequestException(ErrorCodes.NotFound, "Unknown ComfyUI workflow.");
            }

            return Task.FromResult(ComfyUiConfigNow());
        }
    }

    private ComfyUiConfig ComfyUiConfigNow() => new()
    {
        Enabled = _comfyEnabled,
        Url = _comfyUrl,
        Status = _comfyStatus,
        Workflows = _comfyWorkflows.ToList(),
    };

    private bool _a1111Enabled;
    private string _a1111Url = "http://127.0.0.1:7860";
    private string _a1111Status = BackendStatuses.Disabled;

    public bool A1111Reachable { get; set; } = true;
    public string? A1111TestErrorCode { get; set; }
    public string? A1111TestMessage { get; set; }
    public List<A1111ModelSummary> A1111Models { get; } = [];

    public Task<A1111Config> GetA1111Async(CancellationToken ct = default)
    {
        Require();
        lock (_gate) return Task.FromResult(A1111ConfigNow());
    }

    public Task<A1111Config> SaveA1111Async(A1111SaveCommand command, CancellationToken ct = default)
    {
        Require();
        var raw = string.IsNullOrWhiteSpace(command.Url) ? "http://127.0.0.1:7860" : command.Url.Trim();
        if (!Uri.TryCreate(raw.Contains("://", StringComparison.Ordinal) ? raw : "http://" + raw, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
        {
            throw new HostRequestException(ErrorCodes.InvalidRequest, "Enter the Automatic1111 / Forge address as http://127.0.0.1:7860 or a LAN address.");
        }

        lock (_gate)
        {
            _a1111Enabled = command.Enabled;
            _a1111Url = uri.GetLeftPart(UriPartial.Authority);
            _a1111Status = _a1111Enabled ? BackendStatuses.Unknown : BackendStatuses.Disabled;
            return Task.FromResult(A1111ConfigNow());
        }
    }

    public Task<A1111TestResult> TestA1111Async(string? url = null, CancellationToken ct = default)
    {
        Require();
        var raw = string.IsNullOrWhiteSpace(url) ? _a1111Url : url.Trim();
        if (!Uri.TryCreate(raw.Contains("://", StringComparison.Ordinal) ? raw : "http://" + raw, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(new A1111TestResult
            {
                Reachable = false,
                Status = BackendStatuses.Error,
                ErrorCode = "invalid_url",
                Message = "Enter the Automatic1111 / Forge address as http://127.0.0.1:7860 or a LAN address.",
            });
        }

        lock (_gate)
        {
            _a1111Status = A1111Reachable ? BackendStatuses.Running : BackendStatuses.NotRunning;
            var models = A1111Reachable ? A1111Models.ToList() : [];
            return Task.FromResult(new A1111TestResult
            {
                Reachable = A1111Reachable,
                Status = _a1111Status,
                ModelCount = models.Count,
                ErrorCode = A1111Reachable ? null : (A1111TestErrorCode ?? "offline"),
                Message = A1111Reachable ? null : A1111TestMessage,
                Models = models,
            });
        }
    }

    private A1111Config A1111ConfigNow() => new()
    {
        Enabled = _a1111Enabled,
        Url = _a1111Url,
        Status = _a1111Status,
        ModelCount = _a1111Status == BackendStatuses.Running ? A1111Models.Count : 0,
        Models = _a1111Status == BackendStatuses.Running ? A1111Models.ToList() : [],
    };

    // Cloud rendering card: the real state model over in-memory values, so every state can be scripted.
    private bool _cloudEnabled;
    private bool _cloudHasKey;
    private string _cloudEndpoint = "";
    private double _cloudMaxJob = 2.0;
    private double _cloudMaxDay = 10.0;
    private double _cloudMaxMonth = 10.0;
    private int _cloudIdle = 600;

    public bool CloudPersonalBuild { get; set; } = true;

    /// <summary>Harness only (this scripted host never runs in a shipped build): shows the card as if the spend record could not be written. Set with PORTALAIHOST_FAKE_CLOUD_LEDGER_NOT_SAVED=1; "Save again" clears it.</summary>
    public bool CloudLedgerSaveFailed { get; set; } = Environment.GetEnvironmentVariable("PORTALAIHOST_FAKE_CLOUD_LEDGER_NOT_SAVED") == "1";
    public bool CloudUsesFake { get; set; }
    public double CloudSpentTodayUsd { get; set; }
    public int CloudRecentFailures { get; set; }
    public string? CloudLastFailure { get; set; }
    public bool CloudTestReachable { get; set; } = true;

    private Portal.AiHost.Core.CloudSettings.CloudSettingsAnswer CloudNow(bool? testOk = null, string? message = null) => new()
    {
        View = Portal.AiHost.Core.Cloud.CloudBackendStateModel.From(new Portal.AiHost.Core.Cloud.CloudBackendFacts(
            CloudPersonalBuild, _cloudEnabled, CloudUsesFake, _cloudHasKey, _cloudEndpoint.Length > 0, CloudSpentTodayUsd, _cloudMaxDay,
            CloudRecentFailures, CloudLastFailure, LedgerSaveFailed: CloudLedgerSaveFailed)),
        Enabled = _cloudEnabled,
        HasKey = _cloudHasKey,
        EndpointId = _cloudEndpoint,
        MaxJobUsd = _cloudMaxJob,
        MaxDayUsd = _cloudMaxDay,
        MonthlyCapUsd = _cloudMaxMonth,
        IdleCancelSeconds = _cloudIdle,
        TestOk = testOk,
        Message = message,
    };

    public Task<Portal.AiHost.Core.CloudSettings.CloudSettingsAnswer> GetCloudSettingsAsync(CancellationToken ct = default)
    {
        Require();
        lock (_gate) return Task.FromResult(CloudNow());
    }

    public Task<Portal.AiHost.Core.CloudSettings.CloudSettingsAnswer> SaveCloudSettingsAsync(Portal.AiHost.Core.CloudSettings.CloudSettingsSaveCommand command, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            if (!CloudPersonalBuild) throw new HostRequestException(ErrorCodes.FeatureDisabled, CloudNow().View.StatusLine);
            if (command.RetryLedgerSave == true) CloudLedgerSaveFailed = false;
            if (command.Enabled is { } on) _cloudEnabled = on;
            if (command.EndpointId is { } endpoint) _cloudEndpoint = endpoint.Trim();
            if (command.MaxJobUsd is { } job) _cloudMaxJob = job;
            if (command.MaxDayUsd is { } day) _cloudMaxDay = day;
            if (command.MonthlyCapUsd is { } month) _cloudMaxMonth = month;
            if (command.IdleCancelSeconds is { } idle) _cloudIdle = idle;
            return Task.FromResult(CloudNow());
        }
    }

    public Task<Portal.AiHost.Core.CloudSettings.CloudSettingsAnswer> SaveCloudKeyAsync(string key, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            if (!CloudPersonalBuild) throw new HostRequestException(ErrorCodes.FeatureDisabled, CloudNow().View.StatusLine);
            _cloudHasKey = !string.IsNullOrWhiteSpace(key);
            CloudRecentFailures = 0;
            return Task.FromResult(CloudNow());
        }
    }

    public Task<Portal.AiHost.Core.CloudSettings.CloudSettingsAnswer> ClearCloudKeyAsync(CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            if (!CloudPersonalBuild) throw new HostRequestException(ErrorCodes.FeatureDisabled, CloudNow().View.StatusLine);
            _cloudHasKey = false;
            CloudRecentFailures = 0;
            return Task.FromResult(CloudNow());
        }
    }

    public Task<Portal.AiHost.Core.CloudSettings.CloudSettingsAnswer> TestCloudAsync(CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            var view = CloudNow().View;
            if (view.State is Portal.AiHost.Core.Cloud.CloudBackendState.DisabledInStoreBuild or Portal.AiHost.Core.Cloud.CloudBackendState.Off
                or Portal.AiHost.Core.Cloud.CloudBackendState.NoKey or Portal.AiHost.Core.Cloud.CloudBackendState.NoEndpoint)
            {
                return Task.FromResult(CloudNow(false, view.StatusLine));
            }

            return Task.FromResult(CloudTestReachable
                ? CloudNow(true, "The provider answers.")
                : CloudNow(false, "The provider did not answer."));
        }
    }

    public Task<BackendListing> GetBackendsAsync(CancellationToken ct = default)
    {
        Require();
        lock (_gate) return Task.FromResult(BackendList());
    }

    private int _fakeMusicFiles = 3;

    public Task<MusicResultsInfo> GetMusicResultsAsync(CancellationToken ct = default)
    {
        Require();
        return Task.FromResult(new MusicResultsInfo { Files = _fakeMusicFiles, Bytes = _fakeMusicFiles * 30_000_000L });
    }

    public Task<MusicResultsInfo> ClearMusicResultsAsync(CancellationToken ct = default)
    {
        Require();
        var gone = new MusicResultsInfo { Files = _fakeMusicFiles, Bytes = _fakeMusicFiles * 30_000_000L };
        _fakeMusicFiles = 0;
        return Task.FromResult(gone);
    }

    public Task<BackendProbeListing> ProbeBackendsAsync(CancellationToken ct = default)
    {
        Require();
        lock (_gate) return Task.FromResult(new BackendProbeListing { Results = ProbeResults.ToList() });
    }

    public Task<BackendListing> AddBackendAsync(BackendAddCommand command, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            var profile = BackendProfiles().FirstOrDefault(p => p.Id == command.ProfileId)
                ?? throw new HostRequestException(ErrorCodes.InvalidRequest, "Unknown app type.");
            var address = string.IsNullOrWhiteSpace(command.Address)
                ? profile.Ports.Count > 0 ? "http://127.0.0.1:" + profile.Ports[0].ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : throw new HostRequestException(ErrorCodes.InvalidRequest, "Enter the app's address.")
                : command.Address.Trim().TrimEnd('/');
            if (!address.StartsWith("http://127.0.0.1:", StringComparison.Ordinal) && !address.StartsWith("http://[::1]:", StringComparison.Ordinal))
                throw new HostRequestException(ErrorCodes.InvalidRequest, "Only apps on this PC (127.0.0.1 or ::1) can be added.");
            if (_backends.Any(b => b.Address == address))
                throw new HostRequestException(ErrorCodes.InvalidRequest, "An app with this address is already added.");
            var stem = profile.Id;
            var id = stem;
            for (var n = 2; _backends.Any(b => b.Id == id); n++) id = stem + "-" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            _backends.Add(new BackendSummary
            {
                Id = id, Name = string.IsNullOrWhiteSpace(command.Name) ? profile.Name : command.Name.Trim(), ProfileId = profile.Id,
                Address = address, Enabled = true, HasKey = !string.IsNullOrEmpty(command.Key), Status = BackendStatuses.Running,
                CheckedAt = DateTimeOffset.Now,
            });
            return Task.FromResult(BackendList());
        }
    }

    public Task<BackendListing> RemoveBackendAsync(string id, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            if (_backends.RemoveAll(b => b.Id == id) == 0) throw new HostRequestException(ErrorCodes.NotFound, "Unknown app.");
            return Task.FromResult(BackendList());
        }
    }

    public Task<BackendListing> SetBackendEnabledAsync(string? id, bool enabled, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            if (string.IsNullOrEmpty(id)) _backendsEnabled = enabled;
            else
            {
                var b = FindBackend(id);
                b.Enabled = enabled;
                b.Status = enabled ? BackendStatuses.Running : BackendStatuses.Disabled;
            }

            return Task.FromResult(BackendList());
        }
    }

    private bool _backendsFallbackToLocal;

    public Task<BackendListing> SetBackendFallbackAsync(bool enabled, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            _backendsFallbackToLocal = enabled;
            return Task.FromResult(BackendList());
        }
    }

    public Task<BackendListing> RefreshBackendsAsync(string? id, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            foreach (var b in _backends.Where(b => id is null ? b.Enabled : b.Id == id)) b.CheckedAt = DateTimeOffset.Now;
            if (id is not null) FindBackend(id);
            return Task.FromResult(BackendList());
        }
    }

    public Task<BackendListing> SetBackendKeyAsync(string id, string? key, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            FindBackend(id).HasKey = !string.IsNullOrEmpty(key);
            return Task.FromResult(BackendList());
        }
    }

    public Task<BackendListing> SetBackendModelFlagsAsync(BackendModelFlagsCommand command, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            var model = FindBackend(command.Id).Models.FirstOrDefault(m => m.RawId == command.Model)
                ?? throw new HostRequestException(ErrorCodes.InvalidRequest, "Unknown model.");
            if (command.Hidden is { } hidden) model.Hidden = hidden;
            if (command.Tools is { } tools) model.Manual.Tools = tools;
            if (command.JsonSchema is { } schema) model.Manual.JsonSchema = schema;
            if (command.Vision is { } vision) model.Manual.Vision = vision;
            if (command.Reasoning is { } reasoning) model.Manual.Reasoning = reasoning;
            if (command.Embeddings is { } embeddings) model.Manual.Embeddings = embeddings;
            static string Tick(bool on, string reported) => on ? FeatureSupport.Yes : reported;
            model.Features = new ExternalModelFeatures
            {
                Tools = Tick(model.Manual.Tools, model.Reported.Tools), JsonSchema = Tick(model.Manual.JsonSchema, model.Reported.JsonSchema),
                Vision = Tick(model.Manual.Vision, model.Reported.Vision), Reasoning = Tick(model.Manual.Reasoning, model.Reported.Reasoning),
                Embeddings = Tick(model.Manual.Embeddings, model.Reported.Embeddings),
            };
            return Task.FromResult(BackendList());
        }
    }

    public Task SetUseExternalModelsAsync(string appId, bool allowed, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            ExternalGrantCalls.Add((appId, allowed));
            var found = false;
            for (var i = 0; i < _clients.Count; i++)
            {
                var c = _clients[i];
                if (c.AppId != appId) continue;
                found = true;
                _clients[i] = new ClientSummary
                {
                    TokenId = c.TokenId, AppId = c.AppId, AppName = c.AppName, DeviceId = c.DeviceId,
                    CreatedAt = c.CreatedAt, LastUsedAt = c.LastUsedAt, Revoked = c.Revoked,
                    Paused = c.Paused, Priority = c.Priority, UseExternalModels = allowed,
                };
            }

            if (!found) throw new HostRequestException(ErrorCodes.NotFound, "No approved app with that id.");
        }

        return Task.CompletedTask;
    }

    private BackendSummary FindBackend(string? id) =>
        _backends.FirstOrDefault(b => b.Id == id) ?? throw new HostRequestException(ErrorCodes.NotFound, "Unknown app.");

    private BackendListing BackendList() => new() { Enabled = _backendsEnabled, FallbackToLocal = _backendsFallbackToLocal, Backends = _backends.ToList(), Profiles = BackendProfiles() };

    // ---- Paired Peer Host backends (in memory for tests) ----

    private readonly List<PeerHostSummary> _peerHosts = new();
    public bool PeerHostReachable { get; set; } = true;

    public void SeedPeerHost(PeerHostSummary peer)
    {
        lock (_gate) _peerHosts.Add(peer);
    }

    public Task<PeerHostListing> GetPeerHostsAsync(CancellationToken ct = default)
    {
        Require();
        lock (_gate) return Task.FromResult(PeerList());
    }

    public Task<PeerHostListing> PairPeerHostAsync(PeerPairCommand command, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            if (string.IsNullOrWhiteSpace(command.Link) && (string.IsNullOrWhiteSpace(command.Address) || string.IsNullOrWhiteSpace(command.Code)))
            {
                throw new HostRequestException(ErrorCodes.InvalidRequest, "Enter a pairing link or address and code.");
            }

            var id = "peer-" + (_peerHosts.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            var address = string.IsNullOrWhiteSpace(command.Address) ? "192.168.1.50" : command.Address.Trim();
            var port = command.Port ?? RemoteApi.DefaultPort;
            var name = string.IsNullOrWhiteSpace(command.Name) ? "Peer PC" : command.Name.Trim();
            _peerHosts.Add(new PeerHostSummary
            {
                Id = id,
                Name = name,
                Address = address,
                Port = port,
                DeviceId = "dev_peer_" + (_peerHosts.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture),
                Enabled = true,
                Paired = true,
                HasToken = true,
                Status = PeerHostReachable ? BackendStatuses.Running : BackendStatuses.NotRunning,
                RttMs = PeerHostReachable ? 4 : null,
                CheckedAt = DateTimeOffset.Now,
                SupportsChat = true,
                SupportsImage = true,
                SupportsVideo = true,
                SupportsSpeech = true,
            });
            return Task.FromResult(PeerList());
        }
    }

    public Task<PeerHostListing> RemovePeerHostAsync(string id, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            if (_peerHosts.RemoveAll(p => p.Id == id) == 0) throw new HostRequestException(ErrorCodes.NotFound, "Unknown peer host.");
            return Task.FromResult(PeerList());
        }
    }

    public Task<PeerHostListing> SetPeerHostEnabledAsync(string id, bool enabled, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            var index = _peerHosts.FindIndex(p => p.Id == id);
            if (index < 0) throw new HostRequestException(ErrorCodes.NotFound, "Unknown peer host.");
            var p = _peerHosts[index];
            _peerHosts[index] = CopyPeer(p, enabled: enabled, status: enabled ? (PeerHostReachable ? BackendStatuses.Running : BackendStatuses.NotRunning) : BackendStatuses.Disabled);
            return Task.FromResult(PeerList());
        }
    }

    public Task<PeerHostListing> TestPeerHostAsync(string id, CancellationToken ct = default)
    {
        Require();
        lock (_gate)
        {
            var index = _peerHosts.FindIndex(p => p.Id == id);
            if (index < 0) throw new HostRequestException(ErrorCodes.NotFound, "Unknown peer host.");
            var p = _peerHosts[index];
            var status = !p.Enabled ? BackendStatuses.Disabled : (PeerHostReachable ? BackendStatuses.Running : BackendStatuses.NotRunning);
            _peerHosts[index] = CopyPeer(p, enabled: p.Enabled, status: status, rttMs: PeerHostReachable ? 3 : null, checkedAt: DateTimeOffset.Now);
            return Task.FromResult(PeerList());
        }
    }

    private PeerHostListing PeerList() => new() { FallbackToLocal = _backendsFallbackToLocal, Peers = _peerHosts.ToList() };

    private static PeerHostSummary CopyPeer(PeerHostSummary p, bool enabled, string status, int? rttMs = null, DateTimeOffset? checkedAt = null) => new()
    {
        Id = p.Id, Name = p.Name, Address = p.Address, Port = p.Port, DeviceId = p.DeviceId,
        Enabled = enabled, Paired = p.Paired, HasToken = p.HasToken, Status = status,
        RttMs = rttMs ?? p.RttMs, CheckedAt = checkedAt ?? p.CheckedAt, Problem = p.Problem,
        SupportsChat = p.SupportsChat, SupportsImage = p.SupportsImage, SupportsVideo = p.SupportsVideo, SupportsSpeech = p.SupportsSpeech,
        Models = p.Models,
    };

    private static List<BackendProfileSummary> BackendProfiles() =>
    [
        new() { Id = "ollama", Name = "Ollama", Ports = [11434], Auth = BackendAuthKinds.None, Embeddings = true },
        new() { Id = "lmstudio", Name = "LM Studio", Ports = [1234], Auth = BackendAuthKinds.None, Embeddings = true },
        new() { Id = "jan", Name = "Jan", Ports = [1337], Auth = BackendAuthKinds.Bearer, Embeddings = false },
        new() { Id = "openai", Name = "OpenAI-compatible server", Ports = [], Auth = BackendAuthKinds.Bearer, Embeddings = true },
    ];

    private void Require()
    {
        lock (_gate)
            if (!_connected) throw new HostUnavailableException();
    }

    /// <summary>Custom host status snapshot for UI tests (null builds the default fake status).</summary>
    public HostStatus? StatusOverride { get; set; }

    /// <summary>Simulates unreadable/damaged host settings in UI tests.</summary>
    public bool SettingsReadFailedOverride { get; set; }

    private HostSnapshot Snapshot()
    {
        lock (_gate)
        {
            if (!_connected) return HostSnapshot.NoHost;
            if (StatusOverride is { } statusOverride)
            {
                return new HostSnapshot(true, statusOverride, _safeMode) { SettingsReadFailed = SettingsReadFailedOverride };
            }
            var active = _models.FirstOrDefault(m => m.Id == _activeId);
            var downloading = _downloads.Values.Any(d => d.State == "downloading");
            var loaded = _loadedNow ?? Scenario is FakeScenario.Loaded or FakeScenario.ApprovalPending or FakeScenario.PausedForGpu;
            var chat = new ModelStatus
            {
                Id = active?.Id,
                DisplayName = active?.DisplayName,
                State = active is null ? ModelStates.NotInstalled : (loaded ? ModelStates.Loaded : ModelStates.Unloaded),
                LoadedSince = active is not null && loaded ? DateTimeOffset.Now.AddMinutes(-20) : null,
                IdleUnloadSeconds = 600,
            };
            var status = new HostStatus
            {
                HostVersion = "1.0.0",
                State = active is not null ? (loaded ? HostStates.Ready : HostStates.Idle) : downloading ? HostStates.Downloading : HostStates.NoModel,
                Models = new() { [ModelKinds.Chat] = chat },
                Queue = new QueueStatus { Running = loaded ? 1 : 0, Waiting = loaded ? 2 : 0 },
                Hardware = new HardwareInfo
                {
                    CpuCores = 12,
                    RamBytes = 64L * 1024 * 1024 * 1024,
                    Gpus = new() { new GpuInfo { Name = "AMD Radeon RX 6600", Vendor = "AMD", VramBytes = 8L * 1024 * 1024 * 1024, Backend = "vulkan" } },
                },
                UpgradeAvailable = Scenario is FakeScenario.Loaded or FakeScenario.SafeMode,
                Generation = new GenerationAvailability { Music = Music, Stems = Stems },
                Usage = loaded ? Usage : null,
                Memory = loaded ? new MemoryBudgetStatus
                {
                    RamLimitBytes = 51L << 30, RamPlannedBytes = 19L << 30, RamFreeBytes = 32L << 30,
                    VramTotalBytes = 8L << 30, VramPlannedBytes = 5L << 30, VramFreeBytes = 3L << 30,
                    Engines = [new EngineMemoryStatus { Slot = "chat", RamBytes = 19L << 30, VramBytes = 5L << 30 }],
                } : null,
            };
            return new HostSnapshot(true, status, _safeMode) { SettingsReadFailed = SettingsReadFailedOverride };
        }
    }

    private void SetDownload(string id, string state, long done, long total, int? queuePosition = null, string? message = null) =>
        _downloads[id] = Make(id, state, done, total, queuePosition, message);

    /// <summary>Custom hardware view for Settings tests. Null returns a sample with an AMD RX 6600 and probed encoders.</summary>
    public HardwareView? HardwareOverride { get; set; }

    /// <summary>Probed llama-server capabilities returned in <see cref="GetHardwareAsync"/> when <see cref="HardwareOverride"/> is null.</summary>
    public LlamaEngineFeatureCapabilities? LlamaFeatures { get; set; } = new()
    {
        Probed = true,
        VisionMmproj = true,
        ToolCallingAndGrammar = true,
        Embeddings = true,
        Rerank = true,
        EmbeddingsAndRerank = true,
        RouterMode = true,
        SpeculativeDecoding = true,
    };

    public int HardwareProbeCalls { get; private set; }
    public List<string> FlavourDownloads { get; } = new();
    public List<string> FlavourCancels { get; } = new();
    public List<string> FlavourRemovals { get; } = new();

    /// <summary>When set, the hardware probe waits for it (tests hold the probe open to look at the loading state).</summary>
    public Task? HardwareGate { get; set; }

    public async Task<HardwareView> GetHardwareAsync(bool reprobe = false, CancellationToken ct = default)
    {
        Require();
        if (HardwareGate is { } gate)
        {
            await gate.ConfigureAwait(false);
        }

        HardwareProbeCalls++;
        if (HardwareOverride is { } custom)
        {
            return custom;
        }

        return new HardwareView
        {
            Gpus = [new HardwareGpu { Name = "AMD Radeon RX 6600", Vendor = "amd", VramBytes = 8L << 30, Driver = "31.0.24002.92" }],
            Backends = new Dictionary<string, string> { ["chat"] = "vulkan", ["generation"] = "vulkan", ["upscale"] = "directml" },
            Flavours =
            [
                new EngineFlavourStatus
                {
                    Id = "llama-cuda12",
                    DisplayName = "llama.cpp CUDA 12",
                    Engine = "llama",
                    SizeBytes = 210_000_000,
                    UnpackedBytes = 480_000_000,
                    MinDriver = "570",
                    Licence = "MIT",
                    Notice = "NVIDIA CUDA Runtime",
                    Available = false,
                    UnavailableReason = "No NVIDIA card found.",
                },
            ],
            NvidiaCudaOffer = false,
            SmartAppControlState = "off",
            LlamaFeatures = LlamaFeatures,
            Encoders = new MediaEncoderList
            {
                Data =
                [
                    new MediaEncoder { Id = "h264_amf", Codec = EncodeValues.H264, Hardware = true, Vendor = "AMD", Modes = [EncodeValues.Quality, EncodeValues.Bitrate] },
                    new MediaEncoder { Id = "hevc_amf", Codec = EncodeValues.Hevc, Hardware = true, Vendor = "AMD", Modes = [EncodeValues.Quality, EncodeValues.Bitrate] },
                    new MediaEncoder { Id = "h264_mf", Codec = EncodeValues.H264, Hardware = false, Vendor = "Windows", Modes = [EncodeValues.Quality, EncodeValues.Bitrate] },
                    new MediaEncoder { Id = "libsvtav1", Codec = EncodeValues.Av1, Hardware = false, Vendor = "software", Modes = [EncodeValues.Quality, EncodeValues.Bitrate] },
                ],
                Auto = new Dictionary<string, string>
                {
                    [EncodeValues.H264] = "h264_amf",
                    [EncodeValues.Hevc] = "hevc_amf",
                    [EncodeValues.Av1] = "libsvtav1",
                },
            },
        };
    }

    public Task StartFlavourDownloadAsync(string flavourId, CancellationToken ct = default)
    {
        Require();
        FlavourDownloads.Add(flavourId);
        if (HardwareOverride is { } hw)
        {
            var f = hw.Flavours.FirstOrDefault(x => x.Id == flavourId);
            if (f is not null)
            {
                f.Downloading = true;
                f.Progress = 0.25;
            }
        }

        return Task.CompletedTask;
    }

    public Task CancelFlavourDownloadAsync(string flavourId, CancellationToken ct = default)
    {
        Require();
        FlavourCancels.Add(flavourId);
        if (HardwareOverride is { } hw)
        {
            var f = hw.Flavours.FirstOrDefault(x => x.Id == flavourId);
            if (f is not null)
            {
                f.Downloading = false;
                f.Progress = 0;
            }
        }

        return Task.CompletedTask;
    }

    public Task RemoveFlavourAsync(string flavourId, CancellationToken ct = default)
    {
        Require();
        FlavourRemovals.Add(flavourId);
        if (HardwareOverride is { } hw)
        {
            var f = hw.Flavours.FirstOrDefault(x => x.Id == flavourId);
            if (f is not null)
            {
                f.Installed = false;
                f.Downloading = false;
                f.Progress = 0;
            }
        }

        return Task.CompletedTask;
    }

    private DownloadProgressEvent Done(string id, long total)
    {
        Install(id);
        _activeId ??= id;
        return Make(id, "done", total, total);
    }

    private void Install(string id)
    {
        var i = _models.FindIndex(m => m.Id == id);
        var m = _models[i];
        _models[i] = new CatalogueModelSummary
        {
            Id = m.Id, DisplayName = m.DisplayName, Kind = m.Kind, Engine = m.Engine, SizeBytes = m.SizeBytes,
            Quality = m.Quality, Recommended = m.Recommended, Installed = true, FitsThisPc = m.FitsThisPc, Reason = m.Reason,
            Category = m.Category, ComingSoon = m.ComingSoon, MinVramGb = m.MinVramGb, RecommendedVramGb = m.RecommendedVramGb,
        };
    }

    private CatalogueModelSummary Copy(CatalogueModelSummary m) => new()
    {
        Id = m.Id, DisplayName = m.DisplayName, Kind = m.Kind, Engine = m.Engine, SizeBytes = m.SizeBytes,
        Quality = m.Quality, Recommended = m.Recommended, Installed = m.Installed, Active = m.Id == _activeId,
        FitsThisPc = m.FitsThisPc, Reason = m.Reason, UserAdded = m.UserAdded,
        ExistingCopy = m.ExistingCopy, FilePath = m.FilePath,
        SourceApp = m.SourceApp, Missing = m.Missing, UnsupportedReason = m.UnsupportedReason,
        SplitPartCount = m.SplitPartCount, MissingParts = m.MissingParts,
        Category = m.Category, ComingSoon = m.ComingSoon, MinVramGb = m.MinVramGb, RecommendedVramGb = m.RecommendedVramGb,
        Damaged = m.Installed && DamagedIds.Contains(m.Id),
        LastUsedAt = m.Installed ? DateTimeOffset.UtcNow.AddDays(-2) : null,
        MemoryNeededBytes = m.SizeBytes + 1_000_000_000,
        LicenceName = m.LicenceName ?? "apache-2.0",
        LicenceUrl = m.LicenceUrl ?? "https://www.apache.org/licenses/LICENSE-2.0",
        CommercialOk = m.CommercialOk,
        BaseModelFamily = m.BaseModelFamily,
        ReadOnlyDiscovery = m.ReadOnlyDiscovery,
        AdviceSummary = m.Id == "chat-14b" ? "A good all-rounder for writing and questions." : null,
        GoodFor = m.Id == "chat-14b" ? ["everyday chat", "writing"] : null,
        DownloadState = !m.Installed && _downloads.TryGetValue(m.Id, out var d) && d.State != "done" ? d.State : null,
        QueuePosition = !m.Installed && _downloadOrder.IndexOf(m.Id) is >= 0 and var qp ? qp : null,
        DownloadError = !m.Installed && _downloadErrors.TryGetValue(m.Id, out var derr) ? derr : null,
        SpeedBytesPerSecond = !m.Installed && _downloads.TryGetValue(m.Id, out var dSpd) ? dSpd.SpeedBytesPerSecond : null,
        EtaSeconds = !m.Installed && _downloads.TryGetValue(m.Id, out var dEta) ? dEta.EtaSeconds : null,
        BytesDone = !m.Installed && _downloads.TryGetValue(m.Id, out var d2) ? d2.BytesDone : 0,
    };

    private static DownloadProgressEvent Make(string id, string state, long done, long total, int? queuePosition = null, string? message = null) => new()
    {
        CatalogueId = id, State = state, BytesDone = done, BytesTotal = total,
        QueuePosition = queuePosition,
        SpeedBytesPerSecond = state == "downloading" ? 50_000_000.0 : null,
        EtaSeconds = state == "downloading" ? Math.Max(1, (total - done) / 50_000_000.0) : null,
        Message = message,
    };

    private static CatalogueModelSummary Model(string id, string name, long size, double quality, bool fits, string reason, bool recommended = false) => new()
    {
        Id = id, DisplayName = name, SizeBytes = size, Quality = quality, FitsThisPc = fits, Reason = reason, Recommended = recommended,
    };

    private static PendingApproval NewApproval() => new()
    {
        RequestId = Guid.NewGuid().ToString("N"),
        AppId = "files-portal",
        AppName = "Files Portal",
        Reason = "Summarise documents you select.",
        CallerIdentity = "MindtheApp.FilesPortal_24e29cj9741rt",
        CallerVerified = true,
        CallerPortalApp = true,
        ExpiresAt = DateTimeOffset.Now.AddMinutes(2),
    };
}
