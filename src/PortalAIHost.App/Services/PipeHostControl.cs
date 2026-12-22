using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.CloudSettings;

namespace PortalAIHost.App.Services;

/// <summary>
/// The real host connection over the per-user control pipe. Connects lazily: every call (and the shell's status
/// poll) tries to connect when no connection is open, so a host that starts later is picked up on the next poll.
/// When the connection ends the window gets a "host not running" snapshot straight away.
/// </summary>
public sealed class PipeHostControl : IHostControl, IAsyncDisposable
{
    private readonly IControlChannelFactory _factory;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _connectGate = new(1, 1);
    private IControlChannel? _channel;
    private IControlChannel? _succeededChannel;
    private int _consecutiveImmediateDrops;
    private long _backoffUntilUtcTicks;
    private bool _disposed;
    private volatile bool _hostStoppingExit;

    private static readonly TimeSpan MinImmediateDropBackoff = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan MaxImmediateDropBackoff = TimeSpan.FromSeconds(5);

    public PipeHostControl(IControlChannelFactory factory, TimeProvider? time = null)
    {
        _factory = factory;
        _time = time ?? TimeProvider.System;
    }

    public event Action<HostSnapshot>? StatusChanged;
    public event Action<PendingApproval>? ApprovalPending;
    public event Action<CloudConfirmRequest>? CloudConfirmPending;
    public event Action<DownloadProgressEvent>? DownloadProgress;
    public event Action<EngineStateEvent>? EngineStateChanged;
    public event Action<TrayPopupEvent>? TrayPopup;
    public event Action<bool>? HostStopping;
    public event Action<string?>? ShowWindowRequested;
    public event Action<StoreProgressEvent>? StoreProgress;
    public event Action<EngineDownloadEvent>? EngineDownload;
    public event Action? RemoteChanged;
    public event Action<DeviceAlert>? DeviceAlerted;
    public event Action<DiscoveryProgressEvent>? DiscoveryProgress;

    /// <summary>True while a connection is open.</summary>
    public bool IsConnected => Volatile.Read(ref _channel) is not null;

    public Task SetTrayLabelsAsync(TrayLabelsCommand labels, CancellationToken ct = default) =>
        SendAsync(ControlTypes.SetTrayLabels, labels, AiHostJsonContext.Default.TrayLabelsCommand, ct);

    public async Task<HostSnapshot> GetStatusAsync(CancellationToken ct = default)
    {
        try
        {
            return ToSnapshot(await RequestAsync(ControlTypes.GetStatus, AiHostJsonContext.Default.ControlStatus, ct)
                .ConfigureAwait(false));
        }
        catch (HostUnavailableException)
        {
            return HostSnapshot.NoHost;
        }
    }

    public async Task<IReadOnlyList<AppActivity>> GetActivityAsync(CancellationToken ct = default) =>
        (await RequestAsync(ControlTypes.GetActivity, AiHostJsonContext.Default.ActivityReport, ct).ConfigureAwait(false)).Apps;

    public Task LoadEngineAsync(CancellationToken ct = default) =>
        SendAsync(ControlTypes.LoadEngine, new EngineCommand { Kind = ModelKinds.Chat }, AiHostJsonContext.Default.EngineCommand, ct);

    public Task CancelLoadEngineAsync(CancellationToken ct = default) =>
        SendAsync(ControlTypes.CancelLoadEngine, new EngineCommand { Kind = ModelKinds.Chat }, AiHostJsonContext.Default.EngineCommand, ct);

    public Task UnloadEngineAsync(CancellationToken ct = default) =>
        SendAsync(ControlTypes.UnloadEngine, new EngineCommand { Kind = ModelKinds.Chat }, AiHostJsonContext.Default.EngineCommand, ct);

    public async Task<IReadOnlyList<PendingApproval>> ListApprovalsAsync(CancellationToken ct = default) =>
        (await RequestAsync(ControlTypes.ListApprovals, AiHostJsonContext.Default.ApprovalList, ct).ConfigureAwait(false)).Pending;

    public Task ApproveAsync(string requestId, CancellationToken ct = default) =>
        SendAsync(ControlTypes.Approve, new ApprovalDecision { RequestId = requestId }, AiHostJsonContext.Default.ApprovalDecision, ct);

    public async Task<IReadOnlyList<CloudConfirmRequest>> ListCloudConfirmationsAsync(CancellationToken ct = default) =>
        (await RequestAsync(ControlTypes.ListCloudConfirmations, AiHostJsonContext.Default.CloudConfirmList, ct).ConfigureAwait(false)).Pending;

    public Task ConfirmCloudJobAsync(string jobId, double estimateUsd, double maxCostUsd, string backend, CancellationToken ct = default) =>
        SendAsync(ControlTypes.ConfirmCloudJob, new CloudJobConfirm { JobId = jobId, EstimateUsd = estimateUsd, MaxCostUsd = maxCostUsd, Backend = backend }, AiHostJsonContext.Default.CloudJobConfirm, ct);

    public Task DeclineCloudJobAsync(string jobId, CancellationToken ct = default) =>
        SendAsync(ControlTypes.DeclineCloudJob, new CloudJobConfirm { JobId = jobId }, AiHostJsonContext.Default.CloudJobConfirm, ct);

    public Task DenyAsync(string requestId, CancellationToken ct = default) =>
        SendAsync(ControlTypes.Deny, new ApprovalDecision { RequestId = requestId }, AiHostJsonContext.Default.ApprovalDecision, ct);

    public async Task<IReadOnlyList<ClientSummary>> ListClientsAsync(CancellationToken ct = default) =>
        (await RequestAsync(ControlTypes.ListClients, AiHostJsonContext.Default.ClientList, ct).ConfigureAwait(false)).Clients;

    public Task SetAppControlAsync(string appId, bool? paused, string? priority, CancellationToken ct = default) =>
        SendAsync(ControlTypes.SetAppControl, new AppControlCommand { AppId = appId, Paused = paused, Priority = priority },
            AiHostJsonContext.Default.AppControlCommand, ct);

    public Task RevokeClientAsync(string tokenId, CancellationToken ct = default) =>
        SendAsync(ControlTypes.RevokeClient, new ClientRevoke { TokenId = tokenId }, AiHostJsonContext.Default.ClientRevoke, ct);

    public async Task<ModelCatalogView> ListModelsAsync(CancellationToken ct = default)
    {
        var listing = await RequestAsync(ControlTypes.ListModels, AiHostJsonContext.Default.ModelListing, ct).ConfigureAwait(false);
        return ToView(listing);
    }

    internal static ModelCatalogView ToView(ModelListing listing) => new(
        listing.Models,
        listing.Models.Where(m => m.ExistingCopy).Select(m => m.Id).ToHashSet(StringComparer.Ordinal),
        listing.ModelsFolder ?? "",
        listing.FreeBytes,
        listing.UpgradeModelId)
    {
        ModelsBytes = listing.ModelsBytes,
        LinkedModelsBytes = listing.LinkedModelsBytes,
        CatalogueAvailable = listing.CatalogueAvailable,
        OrphanSplitCount = listing.OrphanSplitCount,
    };

    public Task StartDownloadAsync(string catalogueId, CancellationToken ct = default) => Download(ControlTypes.StartDownload, catalogueId, ct);

    public Task PauseDownloadAsync(string catalogueId, CancellationToken ct = default) => Download(ControlTypes.PauseDownload, catalogueId, ct);

    public Task ResumeDownloadAsync(string catalogueId, CancellationToken ct = default) => Download(ControlTypes.ResumeDownload, catalogueId, ct);

    public Task CancelDownloadAsync(string catalogueId, CancellationToken ct = default) => Download(ControlTypes.CancelDownload, catalogueId, ct);

    public Task CancelDownloadAsync(string catalogueId, bool deletePartial, CancellationToken ct = default) =>
        SendAsync(ControlTypes.CancelDownload, new DownloadCommand { CatalogueId = catalogueId, DeletePartial = deletePartial },
            AiHostJsonContext.Default.DownloadCommand, ct);

    public Task PauseAllDownloadsAsync(CancellationToken ct = default) =>
        CallAsync(ControlTypes.PauseAllDownloads, null, ct);

    public Task ResumeAllDownloadsAsync(CancellationToken ct = default) =>
        CallAsync(ControlTypes.ResumeAllDownloads, null, ct);

    public Task ReorderDownloadAsync(string catalogueId, int targetIndex, CancellationToken ct = default) =>
        SendAsync(ControlTypes.ReorderDownload, new ReorderDownloadCommand { CatalogueId = catalogueId, TargetIndex = targetIndex },
            AiHostJsonContext.Default.ReorderDownloadCommand, ct);

    public Task RemoveModelAsync(string catalogueId, CancellationToken ct = default) =>
        SendAsync(ControlTypes.RemoveModel, new RemoveModelCommand { CatalogueId = catalogueId }, AiHostJsonContext.Default.RemoveModelCommand, ct);

    public Task RemoveModelAsync(string catalogueId, string? switchToId, CancellationToken ct = default) =>
        SendAsync(ControlTypes.RemoveModel, new RemoveModelCommand { CatalogueId = catalogueId, SwitchToId = switchToId },
            AiHostJsonContext.Default.RemoveModelCommand, ct);

    public Task RemoveDamagedModelAsync(string catalogueId, CancellationToken ct = default) =>
        SendAsync(ControlTypes.RemoveModel, new RemoveModelCommand { CatalogueId = catalogueId, RemoveDamaged = true },
            AiHostJsonContext.Default.RemoveModelCommand, ct);

    public Task VerifyModelAsync(string catalogueId, CancellationToken ct = default) =>
        SendAsync(ControlTypes.VerifyModel, new VerifyModelCommand { CatalogueId = catalogueId }, AiHostJsonContext.Default.VerifyModelCommand, ct);

    public Task ImportModelAsync(string path, CancellationToken ct = default) =>
        ImportModelAsync(path, copyIntoStore: false, ct);

    public Task ImportModelAsync(string path, bool copyIntoStore, CancellationToken ct = default) =>
        SendAsync(ControlTypes.ImportModel, new ImportModelCommand { Path = path, CopyIntoStore = copyIntoStore }, AiHostJsonContext.Default.ImportModelCommand, ct);

    public Task ImportModelAsync(IReadOnlyList<string> paths, bool copyIntoStore, CancellationToken ct = default) =>
        paths.Count == 0
            ? Task.CompletedTask
            : SendAsync(ControlTypes.ImportModel, new ImportModelCommand
            {
                Path = paths[0],
                Paths = paths.ToList(),
                CopyIntoStore = copyIntoStore,
                AllowIncomplete = !copyIntoStore,
            }, AiHostJsonContext.Default.ImportModelCommand, ct);

    public Task RelinkModelAsync(string catalogueId, string newPath, CancellationToken ct = default) =>
        SendAsync(ControlTypes.RelinkModel, new RelinkModelCommand { CatalogueId = catalogueId, Path = newPath }, AiHostJsonContext.Default.RelinkModelCommand, ct);

    public Task RelinkModelAsync(string catalogueId, IReadOnlyList<string> paths, CancellationToken ct = default) =>
        paths.Count == 0
            ? Task.CompletedTask
            : SendAsync(ControlTypes.RelinkModel, new RelinkModelCommand
            {
                CatalogueId = catalogueId,
                Path = paths[0],
                Paths = paths.ToList(),
            }, AiHostJsonContext.Default.RelinkModelCommand, ct);

    public Task<GroupSplitModelsResult> GroupSplitModelsAsync(CancellationToken ct = default) =>
        RequestAsync(ControlTypes.GroupSplitModels, AiHostJsonContext.Default.GroupSplitModelsResult, ct);

    public async Task<string> GetStoreFolderAsync(CancellationToken ct = default) =>
        (await RequestAsync(ControlTypes.OpenStoreFolder, AiHostJsonContext.Default.StoreFolderInfo, ct).ConfigureAwait(false)).Path;

    public async Task<EventsFeedSnapshot> GetEventsFeedAsync(CancellationToken ct = default)
    {
        var report = await RequestAsync(ControlTypes.GetEventsFeed, AiHostJsonContext.Default.EventsFeedReport, ct)
            .ConfigureAwait(false);
        return new EventsFeedSnapshot(report.PausedForGpu, report.Titles);
    }

    public Task MoveStoreAsync(string parentFolder, CancellationToken ct = default) =>
        SendAsync(ControlTypes.MoveStore, new MoveStoreCommand { ParentFolder = parentFolder }, AiHostJsonContext.Default.MoveStoreCommand, ct);

    public Task<CleanupScan> ScanCleanupAsync(CancellationToken ct = default) =>
        RequestAsync(ControlTypes.ScanCleanup, AiHostJsonContext.Default.CleanupScan, ct);

    public async Task<CleanupResult> CleanupAsync(IReadOnlyCollection<string> itemIds, CancellationToken ct = default) =>
        Read(await CallAsync(ControlTypes.RunCleanup,
            JsonSerializer.SerializeToElement(new CleanupCommand { ItemIds = [.. itemIds] }, AiHostJsonContext.Default.CleanupCommand), ct).ConfigureAwait(false),
            AiHostJsonContext.Default.CleanupResult);

    public Task CancelStoreOperationAsync(CancellationToken ct = default) => CallAsync(ControlTypes.CancelStoreOperation, null, ct);

    public Task RemoveOldModelAsync(string catalogueId, string storeFolder, CancellationToken ct = default) =>
        SendAsync(ControlTypes.RemoveModel, new RemoveModelCommand { CatalogueId = catalogueId, StoreFolder = storeFolder },
            AiHostJsonContext.Default.RemoveModelCommand, ct);

    public Task ActivateModelAsync(string catalogueId, CancellationToken ct = default) =>
        SendAsync(ControlTypes.ActivateModel, new ActivateModelCommand { CatalogueId = catalogueId }, AiHostJsonContext.Default.ActivateModelCommand, ct);

    public Task<EngineListing> ListEnginesAsync(CancellationToken ct = default) =>
        RequestAsync(ControlTypes.ListEngines, AiHostJsonContext.Default.EngineListing, ct);

    public Task DownloadEngineAsync(string id, CancellationToken ct = default) =>
        SendAsync(ControlTypes.DownloadEngine, new DownloadEngineCommand { Id = id }, AiHostJsonContext.Default.DownloadEngineCommand, ct);

    public Task<HostSettings> GetSettingsAsync(CancellationToken ct = default) =>
        RequestAsync(ControlTypes.GetSettings, AiHostJsonContext.Default.HostSettings, ct);

    public async Task<PerformanceView> GetPerformanceAsync(HostSettings? candidate = null, CancellationToken ct = default)
    {
        var answer = await CallAsync(ControlTypes.GetPerformance,
            candidate is null ? null : JsonSerializer.SerializeToElement(candidate, AiHostJsonContext.Default.HostSettings), ct)
            .ConfigureAwait(false);
        return answer.Payload is { ValueKind: JsonValueKind.Object } p
            ? p.Deserialize(AiHostJsonContext.Default.PerformanceView) ?? new PerformanceView()
            : new PerformanceView();
    }

    public Task<HealthReport> GetHealthAsync(CancellationToken ct = default) =>
        RequestAsync(ControlTypes.GetHealth, AiHostJsonContext.Default.HealthReport, ct);

    public Task<HardwareView> GetHardwareAsync(bool reprobe = false, CancellationToken ct = default) =>
        RequestAsync(reprobe ? ControlTypes.ReprobeHardware : ControlTypes.GetHardware, AiHostJsonContext.Default.HardwareView, ct);

    public Task StartFlavourDownloadAsync(string flavourId, CancellationToken ct = default) =>
        SendAsync(ControlTypes.DownloadFlavour, new FlavourCommand { FlavourId = flavourId }, AiHostJsonContext.Default.FlavourCommand, ct);

    public Task CancelFlavourDownloadAsync(string flavourId, CancellationToken ct = default) =>
        SendAsync(ControlTypes.CancelFlavourDownload, new FlavourCommand { FlavourId = flavourId }, AiHostJsonContext.Default.FlavourCommand, ct);

    public Task RemoveFlavourAsync(string flavourId, CancellationToken ct = default) =>
        SendAsync(ControlTypes.RemoveFlavour, new FlavourCommand { FlavourId = flavourId }, AiHostJsonContext.Default.FlavourCommand, ct);

    public async Task<SettingsSaved> SetSettingsAsync(HostSettings settings, CancellationToken ct = default)
    {
        var answer = await CallAsync(ControlTypes.SetSettings, JsonSerializer.SerializeToElement(settings, AiHostJsonContext.Default.HostSettings), ct)
            .ConfigureAwait(false);
        return answer.Payload is { ValueKind: JsonValueKind.Object } p
            ? p.Deserialize(AiHostJsonContext.Default.SettingsSaved) ?? new SettingsSaved()
            : new SettingsSaved();
    }

    private readonly object _tryItGate = new();
    private string? _tryItRun;
    private Action<TryItChunkEvent>? _tryItSink;

    public async IAsyncEnumerable<TryItPiece> TryItAsync(IReadOnlyList<TryItTurn> turns,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        var runId = Guid.NewGuid().ToString("N");
        var request = new TryItRequest
        {
            RunId = runId,
            Request = new ChatCompletionRequest
            {
                Messages = turns.Select(t => new ChatMessage { Role = t.IsUser ? ChatRoles.User : ChatRoles.Assistant, Content = t.Text }).ToList(),
            },
        };
        var pieces = System.Threading.Channels.Channel.CreateUnbounded<TryItPiece>(new() { SingleReader = true });
        var received = 0;
        void Sink(TryItChunkEvent c)
        {
            if (c.Reasoning is { Length: > 0 } r) pieces.Writer.TryWrite(new TryItPiece(r, true));
            if (c.Content is { Length: > 0 } t) pieces.Writer.TryWrite(new TryItPiece(t));
            Interlocked.Increment(ref received);
        }

        lock (_tryItGate)
        {
            _tryItRun = runId;
            _tryItSink = Sink;
        }

        // The exchange is not tied to ct: Stop asks the host to cancel, and the host answers with what ran.
        var call = CallAsync(ControlTypes.TryItStream, JsonSerializer.SerializeToElement(request, AiHostJsonContext.Default.TryItRequest),
            CancellationToken.None);
        _ = PumpTryItAsync(call, pieces.Writer, () => Volatile.Read(ref received));
        try
        {
            while (await pieces.Reader.WaitToReadAsync(ct).ConfigureAwait(false))
            {
                while (pieces.Reader.TryRead(out var piece))
                {
                    yield return piece;
                }
            }
        }
        finally
        {
            lock (_tryItGate)
            {
                if (_tryItRun == runId)
                {
                    _tryItRun = null;
                    _tryItSink = null;
                }
            }
        }
    }

    private async Task PumpTryItAsync(Task<ControlEnvelope> call,
        System.Threading.Channels.ChannelWriter<TryItPiece> writer, Func<int> getReceived)
    {
        try
        {
            var result = await call.ConfigureAwait(false);
            var done = Read(result, AiHostJsonContext.Default.TryItDone);
            // The answer can overtake the last chunk pushes; give them a moment to arrive.
            for (var i = 0; i < 600 && getReceived() < done.Chunks; i++)
            {
                await Task.Delay(5).ConfigureAwait(false);
            }

            writer.TryWrite(new TryItPiece("", false,
                new TryItStats(done.FirstTokenMs, done.TotalMs, done.Tokens, done.TokensPerSecond, done.Cancelled)));
            writer.TryComplete();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            writer.TryComplete(ex);
        }
    }

    public async Task CancelTryItAsync()
    {
        try
        {
            await CallAsync(ControlTypes.TryItCancel, null, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception e) when (e is HostUnavailableException or IOException or HostRequestException)
        {
        }
    }

    public Task<RemoteStatus> GetRemoteAsync(CancellationToken ct = default) =>
        RequestAsync(ControlTypes.RemoteGet, AiHostJsonContext.Default.RemoteStatus, ct);

    public Task<PairingOfferInfo> StartPairingAsync(CancellationToken ct = default) =>
        RequestAsync(ControlTypes.RemotePairStart, AiHostJsonContext.Default.PairingOfferInfo, ct);

    public async Task CancelPairingAsync(CancellationToken ct = default) =>
        await CallAsync(ControlTypes.RemotePairCancel, null, ct).ConfigureAwait(false);

    public async Task RotateRelayKeyAsync(CancellationToken ct = default) =>
        await CallAsync(ControlTypes.RemoteRotateRelayKey, null, ct).ConfigureAwait(false);

    public Task RemoveDeviceAsync(string deviceId, CancellationToken ct = default) =>
        SendAsync(ControlTypes.RemoteRemoveDevice, new RemoveDeviceCommand { DeviceId = deviceId },
            AiHostJsonContext.Default.RemoveDeviceCommand, ct);

    public Task SetModelControlAsync(string deviceId, bool enabled, CancellationToken ct = default) =>
        SendAsync(ControlTypes.RemoteSetModelControl, new SetModelControlCommand { DeviceId = deviceId, Enabled = enabled },
            AiHostJsonContext.Default.SetModelControlCommand, ct);

    public Task SetDeviceUseExternalModelsAsync(string deviceId, bool enabled, CancellationToken ct = default) =>
        SendAsync(ControlTypes.RemoteSetUseExternalModels, new SetModelControlCommand { DeviceId = deviceId, Enabled = enabled },
            AiHostJsonContext.Default.SetModelControlCommand, ct);

    public Task TakeBackAsync(string kind, CancellationToken ct = default) =>
        SendAsync(ControlTypes.RemoteTakeBack, new TakeBackCommand { Kind = kind },
            AiHostJsonContext.Default.TakeBackCommand, ct);

    public Task PauseDeviceAsync(string deviceId, string? app, bool paused, CancellationToken ct = default) =>
        SendAsync(ControlTypes.RemoteDevicePause, new PauseDeviceCommand { DeviceId = deviceId, App = app, Paused = paused },
            AiHostJsonContext.Default.PauseDeviceCommand, ct);

    public Task SetDeviceSettingsAsync(SetDeviceSettingsCommand settings, CancellationToken ct = default) =>
        SendAsync(ControlTypes.RemoteDeviceSettings, settings, AiHostJsonContext.Default.SetDeviceSettingsCommand, ct);

    public Task RenameDeviceAsync(string deviceId, string name, CancellationToken ct = default) =>
        SendAsync(ControlTypes.RemoteDeviceRename, new RenameDeviceCommand { DeviceId = deviceId, Name = name },
            AiHostJsonContext.Default.RenameDeviceCommand, ct);

    private Task Download(string type, string id, CancellationToken ct) =>
        SendAsync(type, new DownloadCommand { CatalogueId = id }, AiHostJsonContext.Default.DownloadCommand, ct);

    internal static HostSnapshot ToSnapshot(ControlStatus s) => new(true, s.Status, s.SafeMode)
    {
        UpgradeModelId = s.UpgradeModelId,
        UncleanExits = s.UncleanExits,
        StoreProblem = s.StoreProblem,
        SettingsReadFailed = s.SettingsReadFailed,
    };

    // ---- plumbing -------------------------------------------------------------------------------

    public Task<ClientModeStatus> GetClientStatusAsync(CancellationToken ct = default) =>
        RequestAsync(ControlTypes.ClientStatus, AiHostJsonContext.Default.ClientModeStatus, ct);

    public async Task<ClientModeStatus> SetClientModeAsync(string mode, CancellationToken ct = default) =>
        Read(await CallAsync(ControlTypes.ClientSetMode, JsonSerializer.SerializeToElement(
            new SetModeCommand { Mode = mode }, AiHostJsonContext.Default.SetModeCommand), ct).ConfigureAwait(false),
            AiHostJsonContext.Default.ClientModeStatus);

    public async Task<ClientModeStatus> SetClientFallbackAsync(string fallback, CancellationToken ct = default) =>
        Read(await CallAsync(ControlTypes.ClientSetFallback, JsonSerializer.SerializeToElement(
            new SetFallbackCommand { Fallback = fallback }, AiHostJsonContext.Default.SetFallbackCommand), ct).ConfigureAwait(false),
            AiHostJsonContext.Default.ClientModeStatus);

    public async Task<ClientModeStatus> SetRelayModeAsync(string relayMode, CancellationToken ct = default) =>
        Read(await CallAsync(ControlTypes.ClientSetRelayMode, JsonSerializer.SerializeToElement(
            new SetRelayModeCommand { RelayMode = relayMode }, AiHostJsonContext.Default.SetRelayModeCommand), ct).ConfigureAwait(false),
            AiHostJsonContext.Default.ClientModeStatus);

    public async Task<ClientModeStatus> SetUseRelayAsync(bool enabled, CancellationToken ct = default) =>
        Read(await CallAsync(ControlTypes.ClientUseRelay, JsonSerializer.SerializeToElement(
            new UseRelayCommand { Enabled = enabled }, AiHostJsonContext.Default.UseRelayCommand), ct).ConfigureAwait(false),
            AiHostJsonContext.Default.ClientModeStatus);

    public async Task<ClientModeStatus> MarkFallbackPromptShownAsync(CancellationToken ct = default) =>
        Read(await CallAsync(ControlTypes.ClientPromptShown, null, ct).ConfigureAwait(false), AiHostJsonContext.Default.ClientModeStatus);

    public async Task<PairResult> PairClientAsync(PairCommand command, CancellationToken ct = default) =>
        Read(await CallAsync(ControlTypes.ClientPair, JsonSerializer.SerializeToElement(
            command, AiHostJsonContext.Default.PairCommand), ct).ConfigureAwait(false), AiHostJsonContext.Default.PairResult);

    public async Task<ClientModeStatus> UnpairClientAsync(CancellationToken ct = default) =>
        Read(await CallAsync(ControlTypes.ClientUnpair, null, ct).ConfigureAwait(false), AiHostJsonContext.Default.ClientModeStatus);

    public Task<RemoteModelsAnswer> ListRemoteModelsAsync(CancellationToken ct = default) =>
        RequestAsync(ControlTypes.ClientRemoteModels, AiHostJsonContext.Default.RemoteModelsAnswer, ct);

    public async Task<RemoteModelsAnswer> LoadRemoteModelAsync(string modelId, string? placement, CancellationToken ct = default) =>
        Read(await CallAsync(ControlTypes.ClientRemoteLoad, JsonSerializer.SerializeToElement(
            new DeviceLoadRequest { ModelId = modelId, Placement = placement }, AiHostJsonContext.Default.DeviceLoadRequest), ct)
            .ConfigureAwait(false), AiHostJsonContext.Default.RemoteModelsAnswer);

    public async Task<RemoteModelsAnswer> UnloadRemoteModelAsync(string modelId, CancellationToken ct = default) =>
        Read(await CallAsync(ControlTypes.ClientRemoteUnload, JsonSerializer.SerializeToElement(
            new DeviceUnloadRequest { ModelId = modelId }, AiHostJsonContext.Default.DeviceUnloadRequest), ct)
            .ConfigureAwait(false), AiHostJsonContext.Default.RemoteModelsAnswer);

    public Task<AppModelList> GetAppModelsAsync(CancellationToken ct = default) =>
        RequestAsync(ControlTypes.ClientAppModel, AiHostJsonContext.Default.AppModelList, ct);

    public async Task<AppModelList> SetAppModelAsync(string appId, string? modelId, CancellationToken ct = default) =>
        Read(await CallAsync(ControlTypes.ClientAppModel, JsonSerializer.SerializeToElement(
            new AppModelCommand { AppId = appId, ModelId = modelId }, AiHostJsonContext.Default.AppModelCommand), ct)
            .ConfigureAwait(false), AiHostJsonContext.Default.AppModelList);

    public Task<HomeLabListing> GetHomeLabAsync(CancellationToken ct = default) =>
        RequestAsync(ControlTypes.HomeLabGet, AiHostJsonContext.Default.HomeLabListing, ct);

    public async Task<HomeLabListing> SaveHomeLabAsync(IReadOnlyList<HomeLabServiceInfo> services, CancellationToken ct = default) =>
        Read(await CallAsync(ControlTypes.HomeLabSave, JsonSerializer.SerializeToElement(
            new HomeLabSaveCommand { Services = [.. services] }, AiHostJsonContext.Default.HomeLabSaveCommand), ct)
            .ConfigureAwait(false), AiHostJsonContext.Default.HomeLabListing);

    public Task<HomeLabListing> ProbeHomeLabNowAsync(CancellationToken ct = default) =>
        RequestAsync(ControlTypes.HomeLabProbeNow, AiHostJsonContext.Default.HomeLabListing, ct);

    public Task<ToolTokenListing> GetToolAccessAsync(CancellationToken ct = default) =>
        RequestAsync(ControlTypes.ToolsGet, AiHostJsonContext.Default.ToolTokenListing, ct);

    public async Task<ToolTokenListing> SetToolAccessAsync(bool enabled, CancellationToken ct = default) =>
        Read(await CallAsync(ControlTypes.ToolsSetEnabled, JsonSerializer.SerializeToElement(
            new ToolAccessCommand { Enabled = enabled }, AiHostJsonContext.Default.ToolAccessCommand), ct)
            .ConfigureAwait(false), AiHostJsonContext.Default.ToolTokenListing);

    public async Task<ToolTokenCreated> CreateToolTokenAsync(ToolTokenCreate request, CancellationToken ct = default) =>
        Read(await CallAsync(ControlTypes.ToolsCreate, JsonSerializer.SerializeToElement(
            request, AiHostJsonContext.Default.ToolTokenCreate), ct)
            .ConfigureAwait(false), AiHostJsonContext.Default.ToolTokenCreated);

    public async Task<ToolTokenListing> RevokeToolTokenAsync(string tokenId, CancellationToken ct = default) =>
        Read(await CallAsync(ControlTypes.ToolsRevoke, JsonSerializer.SerializeToElement(
            new ClientRevoke { TokenId = tokenId }, AiHostJsonContext.Default.ClientRevoke), ct)
            .ConfigureAwait(false), AiHostJsonContext.Default.ToolTokenListing);

    public Task<BackendListing> GetBackendsAsync(CancellationToken ct = default) =>
        RequestAsync(ControlTypes.BackendsGet, AiHostJsonContext.Default.BackendListing, ct);

    public Task<ComfyUiConfig> GetComfyUiAsync(CancellationToken ct = default) =>
        RequestAsync(ControlTypes.ComfyUiGet, AiHostJsonContext.Default.ComfyUiConfig, ct);

    public async Task<ComfyUiConfig> SaveComfyUiAsync(ComfyUiSaveCommand command, CancellationToken ct = default) =>
        Read(await CallAsync(ControlTypes.ComfyUiSave, JsonSerializer.SerializeToElement(command, AiHostJsonContext.Default.ComfyUiSaveCommand), ct)
            .ConfigureAwait(false), AiHostJsonContext.Default.ComfyUiConfig);

    public async Task<ComfyUiTestResult> TestComfyUiAsync(string? url = null, CancellationToken ct = default) =>
        Read(await CallAsync(ControlTypes.ComfyUiTest, JsonSerializer.SerializeToElement(new ComfyUiTestCommand { Url = url }, AiHostJsonContext.Default.ComfyUiTestCommand), ct)
            .ConfigureAwait(false), AiHostJsonContext.Default.ComfyUiTestResult);

    public async Task<ComfyUiConfig> ImportComfyUiWorkflowAsync(ComfyUiImportCommand command, CancellationToken ct = default) =>
        Read(await CallAsync(ControlTypes.ComfyUiImport, JsonSerializer.SerializeToElement(command, AiHostJsonContext.Default.ComfyUiImportCommand), ct)
            .ConfigureAwait(false), AiHostJsonContext.Default.ComfyUiConfig);

    public async Task<ComfyUiConfig> RemoveComfyUiWorkflowAsync(string id, CancellationToken ct = default) =>
        Read(await CallAsync(ControlTypes.ComfyUiRemove, JsonSerializer.SerializeToElement(new ComfyUiRemoveCommand { Id = id }, AiHostJsonContext.Default.ComfyUiRemoveCommand), ct)
            .ConfigureAwait(false), AiHostJsonContext.Default.ComfyUiConfig);

    public Task<A1111Config> GetA1111Async(CancellationToken ct = default) =>
        RequestAsync(ControlTypes.A1111Get, AiHostJsonContext.Default.A1111Config, ct);

    public async Task<A1111Config> SaveA1111Async(A1111SaveCommand command, CancellationToken ct = default) =>
        Read(await CallAsync(ControlTypes.A1111Save, JsonSerializer.SerializeToElement(command, AiHostJsonContext.Default.A1111SaveCommand), ct)
            .ConfigureAwait(false), AiHostJsonContext.Default.A1111Config);

    public async Task<A1111TestResult> TestA1111Async(string? url = null, CancellationToken ct = default) =>
        Read(await CallAsync(ControlTypes.A1111Test, JsonSerializer.SerializeToElement(new A1111TestCommand { Url = url }, AiHostJsonContext.Default.A1111TestCommand), ct)
            .ConfigureAwait(false), AiHostJsonContext.Default.A1111TestResult);

    public Task<CloudSettingsAnswer> GetCloudSettingsAsync(CancellationToken ct = default) =>
        RequestAsync(CloudSettingsMessageTypes.Get, CloudSettingsJsonContext.Default.CloudSettingsAnswer, ct);

    public async Task<CloudSettingsAnswer> SaveCloudSettingsAsync(CloudSettingsSaveCommand command, CancellationToken ct = default) =>
        Read(await CallAsync(CloudSettingsMessageTypes.Save, JsonSerializer.SerializeToElement(command, CloudSettingsJsonContext.Default.CloudSettingsSaveCommand), ct)
            .ConfigureAwait(false), CloudSettingsJsonContext.Default.CloudSettingsAnswer);

    public async Task<CloudSettingsAnswer> SaveCloudKeyAsync(string key, CancellationToken ct = default) =>
        Read(await CallAsync(CloudSettingsMessageTypes.SaveKey, JsonSerializer.SerializeToElement(new CloudKeyCommand { Key = key }, CloudSettingsJsonContext.Default.CloudKeyCommand), ct)
            .ConfigureAwait(false), CloudSettingsJsonContext.Default.CloudSettingsAnswer);

    public Task<CloudSettingsAnswer> ClearCloudKeyAsync(CancellationToken ct = default) =>
        RequestAsync(CloudSettingsMessageTypes.ClearKey, CloudSettingsJsonContext.Default.CloudSettingsAnswer, ct);

    public Task<CloudSettingsAnswer> TestCloudAsync(CancellationToken ct = default) =>
        RequestAsync(CloudSettingsMessageTypes.Test, CloudSettingsJsonContext.Default.CloudSettingsAnswer, ct);

    public Task<MusicResultsInfo> GetMusicResultsAsync(CancellationToken ct = default) =>
        RequestAsync(ControlTypes.MusicResultsInfoGet, AiHostJsonContext.Default.MusicResultsInfo, ct);

    public Task<MusicResultsInfo> ClearMusicResultsAsync(CancellationToken ct = default) =>
        RequestAsync(ControlTypes.MusicClearResults, AiHostJsonContext.Default.MusicResultsInfo, ct);

    public Task<BackendProbeListing> ProbeBackendsAsync(CancellationToken ct = default) =>
        RequestAsync(ControlTypes.BackendsProbe, AiHostJsonContext.Default.BackendProbeListing, ct);

    public Task<BackendListing> AddBackendAsync(BackendAddCommand command, CancellationToken ct = default) =>
        BackendCallAsync(ControlTypes.BackendsAdd, command, AiHostJsonContext.Default.BackendAddCommand, ct);

    public Task<BackendListing> RemoveBackendAsync(string id, CancellationToken ct = default) =>
        BackendCallAsync(ControlTypes.BackendsRemove, new BackendIdCommand { Id = id }, AiHostJsonContext.Default.BackendIdCommand, ct);

    public Task<BackendListing> SetBackendEnabledAsync(string? id, bool enabled, CancellationToken ct = default) =>
        BackendCallAsync(ControlTypes.BackendsSetEnabled, new BackendEnableCommand { Id = id, Enabled = enabled },
            AiHostJsonContext.Default.BackendEnableCommand, ct);

    public Task<BackendListing> SetBackendFallbackAsync(bool enabled, CancellationToken ct = default) =>
        BackendCallAsync(ControlTypes.BackendsSetFallback, new BackendFallbackCommand { Enabled = enabled },
            AiHostJsonContext.Default.BackendFallbackCommand, ct);

    public Task<BackendListing> RefreshBackendsAsync(string? id, CancellationToken ct = default) =>
        BackendCallAsync(ControlTypes.BackendsRefresh, new BackendIdCommand { Id = id }, AiHostJsonContext.Default.BackendIdCommand, ct);

    public Task<BackendListing> SetBackendKeyAsync(string id, string? key, CancellationToken ct = default) =>
        BackendCallAsync(ControlTypes.BackendsSetKey, new BackendKeyCommand { Id = id, Key = key },
            AiHostJsonContext.Default.BackendKeyCommand, ct);

    public Task<BackendListing> SetBackendModelFlagsAsync(BackendModelFlagsCommand command, CancellationToken ct = default) =>
        BackendCallAsync(ControlTypes.BackendsSetModelFlags, command, AiHostJsonContext.Default.BackendModelFlagsCommand, ct);

    public Task SetUseExternalModelsAsync(string appId, bool allowed, CancellationToken ct = default) =>
        SendAsync(ControlTypes.SetAppControl, new AppControlCommand { AppId = appId, UseExternalModels = allowed },
            AiHostJsonContext.Default.AppControlCommand, ct);

    public Task StartDiscoveryScanAsync(bool deepDriveScan = true, string? folder = null, CancellationToken ct = default) =>
        SendAsync(ControlTypes.DiscoverScan, new DiscoveryScanCommand { DeepDriveScan = deepDriveScan, Folder = folder },
            AiHostJsonContext.Default.DiscoveryScanCommand, ct);

    public Task CancelDiscoveryScanAsync(CancellationToken ct = default) =>
        CallAsync(ControlTypes.DiscoverCancel, null, ct);

    public async Task<IReadOnlyList<string>> AddWatchedFolderAsync(string path, CancellationToken ct = default) =>
        Read(await CallAsync(ControlTypes.DiscoverAddFolder,
                JsonSerializer.SerializeToElement(new DiscoveryFolderCommand { Path = path }, AiHostJsonContext.Default.DiscoveryFolderCommand), ct)
            .ConfigureAwait(false), AiHostJsonContext.Default.WatchedFoldersResult).Folders;

    public async Task<IReadOnlyList<string>> RemoveWatchedFolderAsync(string path, CancellationToken ct = default) =>
        Read(await CallAsync(ControlTypes.DiscoverRemoveFolder,
                JsonSerializer.SerializeToElement(new DiscoveryFolderCommand { Path = path }, AiHostJsonContext.Default.DiscoveryFolderCommand), ct)
            .ConfigureAwait(false), AiHostJsonContext.Default.WatchedFoldersResult).Folders;
    public Task<PeerHostListing> GetPeerHostsAsync(CancellationToken ct = default) =>
        RequestAsync(ControlTypes.PeerHostsGet, AiHostJsonContext.Default.PeerHostListing, ct);

    public Task<PeerHostListing> PairPeerHostAsync(PeerPairCommand command, CancellationToken ct = default) =>
        PeerCallAsync(ControlTypes.PeerHostsPair, command, AiHostJsonContext.Default.PeerPairCommand, ct);

    public Task<PeerHostListing> RemovePeerHostAsync(string id, CancellationToken ct = default) =>
        PeerCallAsync(ControlTypes.PeerHostsRemove, new PeerHostIdCommand { Id = id }, AiHostJsonContext.Default.PeerHostIdCommand, ct);

    public Task<PeerHostListing> SetPeerHostEnabledAsync(string id, bool enabled, CancellationToken ct = default) =>
        PeerCallAsync(ControlTypes.PeerHostsSetEnabled, new PeerHostEnableCommand { Id = id, Enabled = enabled },
            AiHostJsonContext.Default.PeerHostEnableCommand, ct);

    public Task<PeerHostListing> TestPeerHostAsync(string id, CancellationToken ct = default) =>
        PeerCallAsync(ControlTypes.PeerHostsTest, new PeerHostIdCommand { Id = id }, AiHostJsonContext.Default.PeerHostIdCommand, ct);

    private async Task<PeerHostListing> PeerCallAsync<T>(string type, T payload, JsonTypeInfo<T> info, CancellationToken ct) =>
        Read(await CallAsync(type, JsonSerializer.SerializeToElement(payload, info), ct).ConfigureAwait(false),
            AiHostJsonContext.Default.PeerHostListing);

    private async Task<BackendListing> BackendCallAsync<T>(string type, T payload, JsonTypeInfo<T> info, CancellationToken ct) =>
        Read(await CallAsync(type, JsonSerializer.SerializeToElement(payload, info), ct).ConfigureAwait(false),
            AiHostJsonContext.Default.BackendListing);

    private async Task SendAsync<T>(string type, T payload, JsonTypeInfo<T> info, CancellationToken ct) =>
        await CallAsync(type, JsonSerializer.SerializeToElement(payload, info), ct).ConfigureAwait(false);

    private async Task<T> RequestAsync<T>(string type, JsonTypeInfo<T> info, CancellationToken ct)
        where T : class =>
        Read(await CallAsync(type, null, ct).ConfigureAwait(false), info);

    private static T Read<T>(ControlEnvelope answer, JsonTypeInfo<T> info)
        where T : class
    {
        try
        {
            return answer.Payload is { ValueKind: JsonValueKind.Object } p && p.Deserialize(info) is { } value
                ? value
                : throw new HostRequestException(ErrorCodes.InternalError, "The host sent an empty answer.");
        }
        catch (JsonException)
        {
            throw new HostRequestException(ErrorCodes.InternalError, "The host sent an answer this window cannot read.");
        }
    }

    private async Task<ControlEnvelope> CallAsync(string type, JsonElement? payload, CancellationToken ct)
    {
        var channel = await GetChannelAsync(ct).ConfigureAwait(false) ?? throw new HostUnavailableException();
        try
        {
            var answer = await channel.ExchangeAsync(type, payload, ct).ConfigureAwait(false);
            Volatile.Write(ref _succeededChannel, channel);
            Volatile.Write(ref _consecutiveImmediateDrops, 0);
            Interlocked.Exchange(ref _backoffUntilUtcTicks, 0);
            return answer;
        }
        catch (HostUnavailableException)
        {
            Drop(channel);
            throw;
        }
        catch (HostRequestException)
        {
            Volatile.Write(ref _succeededChannel, channel);
            Volatile.Write(ref _consecutiveImmediateDrops, 0);
            Interlocked.Exchange(ref _backoffUntilUtcTicks, 0);
            throw;
        }
    }

    private async Task<IControlChannel?> GetChannelAsync(CancellationToken ct)
    {
        if (Volatile.Read(ref _channel) is { } open)
        {
            return open;
        }

        if (_time.GetUtcNow().UtcTicks < Volatile.Read(ref _backoffUntilUtcTicks))
        {
            return null;
        }

        await _connectGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_disposed || _time.GetUtcNow().UtcTicks < Volatile.Read(ref _backoffUntilUtcTicks))
            {
                return null;
            }

            if (_channel is null && await _factory.TryConnectAsync(ct).ConfigureAwait(false) is { } fresh)
            {
                fresh.EventReceived += OnEvent;
                Volatile.Write(ref _channel, fresh);
                // After the channel is stored, so a connection that already ended is dropped at once (Drop matches it).
                fresh.Disconnected += () => Drop(fresh);
            }

            return _channel;
        }
        finally
        {
            _connectGate.Release();
        }
    }

    private void Drop(IControlChannel channel)
    {
        if (!ReferenceEquals(Interlocked.CompareExchange(ref _channel, null, channel), channel))
        {
            return;
        }

        if (!ReferenceEquals(Volatile.Read(ref _succeededChannel), channel))
        {
            var drops = Interlocked.Increment(ref _consecutiveImmediateDrops);
            var shift = Math.Min(drops - 1, 5);
            var delayMs = Math.Min(MaxImmediateDropBackoff.TotalMilliseconds, MinImmediateDropBackoff.TotalMilliseconds * (1 << shift));
            Interlocked.Exchange(ref _backoffUntilUtcTicks, _time.GetUtcNow().UtcTicks + TimeSpan.FromMilliseconds(delayMs).Ticks);
            if (drops == 1)
            {
                System.Diagnostics.Trace.WriteLine("PortalAIHost.App: control pipe disconnected before completing a request; backing off reconnects.");
            }
        }

        channel.EventReceived -= OnEvent;
        Task.Run(async () =>
        {
            try
            {
                await channel.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException or OperationCanceledException)
            {
            }
        }).Observe("pipe.drop_channel");
        if (!_hostStoppingExit)
        {
            StatusChanged?.Invoke(HostSnapshot.NoHost);
        }
    }

    private void OnEvent(ControlEnvelope e)
    {
        if (e.Type == ControlTypes.EventRemoteChanged)
        {
            RemoteChanged?.Invoke();
            return;
        }

        if (e.Payload is not { ValueKind: JsonValueKind.Object } p)
        {
            return;
        }

        try
        {
            switch (e.Type)
            {
                case ControlTypes.EventStatusChanged when p.Deserialize(AiHostJsonContext.Default.ControlStatus) is { } s:
                    StatusChanged?.Invoke(ToSnapshot(s));
                    break;
                case ControlTypes.EventApprovalPending when p.Deserialize(AiHostJsonContext.Default.PendingApproval) is { } a:
                    ApprovalPending?.Invoke(a);
                    break;
                case ControlTypes.EventCloudConfirmPending when p.Deserialize(AiHostJsonContext.Default.CloudConfirmRequest) is { } cc:
                    CloudConfirmPending?.Invoke(cc);
                    break;
                case ControlTypes.EventDownloadProgress when p.Deserialize(AiHostJsonContext.Default.DownloadProgressEvent) is { } d:
                    DownloadProgress?.Invoke(d);
                    break;
                case ControlTypes.EventEngineDownload when p.Deserialize(AiHostJsonContext.Default.EngineDownloadEvent) is { } ed:
                    EngineDownload?.Invoke(ed);
                    break;
                case ControlTypes.EventStoreProgress when p.Deserialize(AiHostJsonContext.Default.StoreProgressEvent) is { } sp:
                    StoreProgress?.Invoke(sp);
                    break;
                case ControlTypes.EventTrayPopup when p.Deserialize(AiHostJsonContext.Default.TrayPopupEvent) is { } tp:
                    TrayPopup?.Invoke(tp);
                    break;
                case ControlTypes.EventShowWindow when p.Deserialize(AiHostJsonContext.Default.ShowRequest) is { } sw:
                    ShowWindowRequested?.Invoke(sw.Page);
                    break;
                case ControlTypes.EventHostStopping when p.Deserialize(AiHostJsonContext.Default.HostStoppingEvent) is { } hs:
                    if (hs.CloseApp) _hostStoppingExit = true;
                    HostStopping?.Invoke(hs.CloseApp);
                    break;
                case ControlTypes.EventDeviceAlert when p.Deserialize(AiHostJsonContext.Default.DeviceAlert) is { } alert:
                    DeviceAlerted?.Invoke(alert);
                    break;
                case ControlTypes.EventDiscoveryProgress when p.Deserialize(AiHostJsonContext.Default.DiscoveryProgressEvent) is { } dp:
                    DiscoveryProgress?.Invoke(dp);
                    break;
                case ControlTypes.EventTryItChunk when p.Deserialize(AiHostJsonContext.Default.TryItChunkEvent) is { } chunk:
                    Action<TryItChunkEvent>? sink;
                    lock (_tryItGate) sink = chunk.RunId == _tryItRun ? _tryItSink : null;
                    sink?.Invoke(chunk);
                    break;
                case ControlTypes.EventEngineState when p.Deserialize(AiHostJsonContext.Default.EngineStateEvent) is { } en:
                    EngineStateChanged?.Invoke(en);
                    break;
            }
        }
        catch (JsonException)
        {
            // A newer host may send shapes this window does not know; ignore them.
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _connectGate.WaitAsync().ConfigureAwait(false);
        IControlChannel? channel;
        try
        {
            _disposed = true;
            channel = Interlocked.Exchange(ref _channel, null);
        }
        finally
        {
            _connectGate.Release();
        }

        if (channel is not null)
        {
            channel.EventReceived -= OnEvent;
            await channel.DisposeAsync().ConfigureAwait(false);
        }
    }
}
