using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;

namespace PortalAIHost.App.Services;

/// <summary>What the window knows about the host right now. Connected is false when the host is not running.</summary>
/// <param name="Connected">True when the control pipe answered.</param>
/// <param name="Status">Latest host status, or null when not connected.</param>
/// <param name="SafeMode">True when the host started in safe mode after repeated unclean exits.</param>
public sealed record HostSnapshot(bool Connected, HostStatus? Status, bool SafeMode)
{
    public static HostSnapshot NoHost { get; } = new(false, null, false);

    /// <summary>Catalogue id of a recommended upgrade over the active chat model, or null.</summary>
    public string? UpgradeModelId { get; init; }

    /// <summary>Unclean exits in a row that led to safe mode.</summary>
    public int UncleanExits { get; init; }

    /// <summary>Why the host could not open its models folder (left untouched), or null.</summary>
    public string? StoreProblem { get; init; }

    /// <summary>True when host settings could not be read and crash reporting fell back to off.</summary>
    public bool SettingsReadFailed { get; init; }
}

/// <summary>The model list plus the storage facts the Models page shows.</summary>
/// <param name="Models">Catalogue entries with install state.</param>
/// <param name="ExistingCopyIds">Models the host found already on this PC and reuses instead of downloading again.</param>
/// <param name="StorageFolder">Folder the host keeps models in.</param>
/// <param name="FreeBytes">Free space on that drive.</param>
/// <param name="UpgradeModelId">Catalogue id of a newer recommended model, if any.</param>
public sealed record ModelCatalogView(
    IReadOnlyList<CatalogueModelSummary> Models,
    IReadOnlySet<string> ExistingCopyIds,
    string StorageFolder,
    long FreeBytes,
    string? UpgradeModelId)
{
    /// <summary>Disk space the models in the current folder use.</summary>
    public long ModelsBytes { get; init; }

    /// <summary>Disk space used by linked (external/in-place) models outside the host's downloaded store.</summary>
    public long LinkedModelsBytes { get; init; }

    /// <summary>False when the host has no trusted model list: only installed models are shown.</summary>
    public bool CatalogueAvailable { get; init; } = true;

    /// <summary>Number of split-GGUF sequences registered as separate orphan entries in store.json.</summary>
    public int OrphanSplitCount { get; init; }
}

/// <summary>Raised by a host control when the host cannot be reached.</summary>
public sealed class HostUnavailableException : Exception
{
    public HostUnavailableException() : base("The host is not running.") { }
}

/// <summary>Titles-only recent jobs feed and interactive GPU pause state from the running host.</summary>
public sealed record EventsFeedSnapshot(bool PausedForGpu, IReadOnlyList<string> Titles);

/// <summary>Everything the window asks of the host. Admin requests only: the window never touches model files itself.</summary>
public interface IHostControl
{
    event Action<HostSnapshot>? StatusChanged;
    event Action<PendingApproval>? ApprovalPending;
    event Action<DownloadProgressEvent>? DownloadProgress;
    event Action<EngineStateEvent>? EngineStateChanged;

    /// <summary>Progress of an engine download started with <see cref="DownloadEngineAsync"/>.</summary>
    event Action<EngineDownloadEvent>? EngineDownload;

    /// <summary>Progress of a models-folder move or a file check.</summary>
    event Action<StoreProgressEvent>? StoreProgress;

    /// <summary>The host says the tray icon was clicked: show the small status pop-up.</summary>
    event Action<TrayPopupEvent>? TrayPopup;

    /// <summary>The host is stopping from the tray menu (true = Exit all, false = Stop host and keep window open).</summary>
    event Action<bool>? HostStopping;

    /// <summary>The host asks the connected window to show and bring itself forward (optional page tag).</summary>
    event Action<string?>? ShowWindowRequested;

    /// <summary>Sends localized tray menu labels to the host.</summary>
    Task SetTrayLabelsAsync(TrayLabelsCommand labels, CancellationToken ct = default) => Task.CompletedTask;

    /// <summary>Paired devices, the pairing code or the network listener changed on the host: read <see cref="GetRemoteAsync"/> again.</summary>
    event Action? RemoteChanged;

    /// <summary>A new device paired, or a device connected from away (the host also shows a Windows notification unless that kind is muted).</summary>
    event Action<DeviceAlert>? DeviceAlerted;

    /// <summary>Progress or completion of a model discovery scan on this PC.</summary>
    event Action<DiscoveryProgressEvent>? DiscoveryProgress;

    /// <summary>The Engine downloads list: installed, available, blocked by Windows or not published yet.</summary>
    Task<EngineListing> ListEnginesAsync(CancellationToken ct = default);

    /// <summary>Starts one engine download in the host; progress arrives as <see cref="EngineDownload"/> events.</summary>
    Task DownloadEngineAsync(string id, CancellationToken ct = default);

    Task<HostSnapshot> GetStatusAsync(CancellationToken ct = default);

    /// <summary>Today's per-app counts and which apps are generating now (counts and times only).</summary>
    Task<IReadOnlyList<AppActivity>> GetActivityAsync(CancellationToken ct = default);

    /// <summary>Titles-only recent jobs and whether background jobs are paused for interactive GPU use.</summary>
    Task<EventsFeedSnapshot> GetEventsFeedAsync(CancellationToken ct = default) => Task.FromResult(new EventsFeedSnapshot(false, []));

    /// <summary>Loads the active chat model now.</summary>
    Task LoadEngineAsync(CancellationToken ct = default);

    /// <summary>Cancels an in-progress chat model load and terminates the loading engine process cleanly.</summary>
    Task CancelLoadEngineAsync(CancellationToken ct = default) => UnloadEngineAsync(ct);

    /// <summary>Unloads the chat model now (stops the engine; model files are never touched).</summary>
    Task UnloadEngineAsync(CancellationToken ct = default);
    Task<IReadOnlyList<PendingApproval>> ListApprovalsAsync(CancellationToken ct = default);
    Task ApproveAsync(string requestId, CancellationToken ct = default);
    Task DenyAsync(string requestId, CancellationToken ct = default);

    /// <summary>A cloud video job started waiting for the owner to confirm its price (personal build).</summary>
    event Action<CloudConfirmRequest>? CloudConfirmPending { add { } remove { } }

    /// <summary>The cloud jobs waiting for the owner now.</summary>
    Task<IReadOnlyList<CloudConfirmRequest>> ListCloudConfirmationsAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<CloudConfirmRequest>>([]);

    /// <summary>The owner confirms the price they were shown; the host sends the job. Refused when the price changed meanwhile.</summary>
    Task ConfirmCloudJobAsync(string jobId, double estimateUsd, double maxCostUsd, string backend, CancellationToken ct = default) => Task.CompletedTask;

    /// <summary>The owner declines: the job is cancelled and nothing is sent or charged.</summary>
    Task DeclineCloudJobAsync(string jobId, CancellationToken ct = default) => Task.CompletedTask;
    Task<IReadOnlyList<ClientSummary>> ListClientsAsync(CancellationToken ct = default);
    Task RevokeClientAsync(string tokenId, CancellationToken ct = default);

    /// <summary>Pauses or resumes an approved app and/or sets its queue priority ("high", "normal", "low"). Null keeps the value. Approval is kept.</summary>
    Task SetAppControlAsync(string appId, bool? paused, string? priority, CancellationToken ct = default);
    Task<ModelCatalogView> ListModelsAsync(CancellationToken ct = default);
    Task StartDownloadAsync(string catalogueId, CancellationToken ct = default);
    Task PauseDownloadAsync(string catalogueId, CancellationToken ct = default);
    /// <summary>Continues a paused or failed download from its partial file.</summary>
    Task ResumeDownloadAsync(string catalogueId, CancellationToken ct = default);
    /// <summary>Stops a download and has the host remove the partial files it made.</summary>
    Task CancelDownloadAsync(string catalogueId, CancellationToken ct = default);
    /// <summary>Stops a download and optionally deletes or keeps the partial files it made.</summary>
    Task CancelDownloadAsync(string catalogueId, bool deletePartial, CancellationToken ct = default) => CancelDownloadAsync(catalogueId, ct);
    /// <summary>Pauses all active and queued downloads, keeping partial files.</summary>
    Task PauseAllDownloadsAsync(CancellationToken ct = default) => Task.CompletedTask;
    /// <summary>Resumes all paused or failed downloads in the queue.</summary>
    Task ResumeAllDownloadsAsync(CancellationToken ct = default) => Task.CompletedTask;
    /// <summary>Moves an active or queued download to <paramref name="targetIndex"/> (0-based).</summary>
    Task ReorderDownloadAsync(string catalogueId, int targetIndex, CancellationToken ct = default) => Task.CompletedTask;
    /// <summary>Has the host remove a model (its own files only; a file added in place is only forgotten).</summary>
    Task RemoveModelAsync(string catalogueId, CancellationToken ct = default);
    /// <summary>
    /// Has the host remove a model, including the one in use: the host unloads it first and, with
    /// <paramref name="switchToId"/>, switches to that installed model; without it the host has no model afterwards.
    /// </summary>
    Task RemoveModelAsync(string catalogueId, string? switchToId, CancellationToken ct = default);
    /// <summary>
    /// After the user confirmed: removes a model a check found damaged, also when its file changed size. Only that
    /// model's own files go, through the same store rules; nothing else is skipped.
    /// </summary>
    Task RemoveDamagedModelAsync(string catalogueId, CancellationToken ct = default);
    /// <summary>Has the host re-hash an installed model against the model list. Read-only; progress arrives as <see cref="StoreProgress"/>.</summary>
    Task VerifyModelAsync(string catalogueId, CancellationToken ct = default);
    /// <summary>
    /// "Add your own model": by default links a .gguf file in place without copying (<see cref="ImportModelAsync(string, bool, CancellationToken)"/> with <c>copyIntoStore = false</c>);
    /// when <c>copyIntoStore</c> is true, copies it into the host's models folder. Progress and the result arrive as <see cref="StoreProgress"/> (operation import). The original is only read.
    /// </summary>
    Task ImportModelAsync(string path, CancellationToken ct = default);
    Task ImportModelAsync(string path, bool copyIntoStore, CancellationToken ct = default) => ImportModelAsync(path, ct);
    Task ImportModelAsync(IReadOnlyList<string> paths, bool copyIntoStore, CancellationToken ct = default) =>
        paths.Count > 0 ? ImportModelAsync(paths[0], copyIntoStore, ct) : Task.CompletedTask;

    /// <summary>Updates the file path(s) of a missing linked model in place without copying or deleting files.</summary>
    Task RelinkModelAsync(string catalogueId, string newPath, CancellationToken ct = default) => Task.CompletedTask;
    Task RelinkModelAsync(string catalogueId, IReadOnlyList<string> paths, CancellationToken ct = default) =>
        paths.Count > 0 ? RelinkModelAsync(catalogueId, paths[0], ct) : Task.CompletedTask;
    /// <summary>The models folder, to open in Explorer. The host changes nothing.</summary>
    Task<string> GetStoreFolderAsync(CancellationToken ct = default);
    /// <summary>Moves the models to a folder (the host adds its own "Portal AI Host Models" subfolder); progress arrives as <see cref="StoreProgress"/>.</summary>
    Task MoveStoreAsync(string parentFolder, CancellationToken ct = default);
    /// <summary>Cancels a running move or check.</summary>
    Task CancelStoreOperationAsync(CancellationToken ct = default);
    /// <summary>Reads only: what the host itself left behind and could remove (old unfinished downloads, old copies after a move, models a check found damaged).</summary>
    Task<CleanupScan> ScanCleanupAsync(CancellationToken ct = default);
    /// <summary>After the user confirmed: removes the scanned items with these ids. The host checks each item again right before deleting it.</summary>
    Task<CleanupResult> CleanupAsync(IReadOnlyCollection<string> itemIds, CancellationToken ct = default);
    /// <summary>Has the host remove a model left in an earlier models folder, with the same store rules.</summary>
    Task RemoveOldModelAsync(string catalogueId, string storeFolder, CancellationToken ct = default);
    Task ActivateModelAsync(string catalogueId, CancellationToken ct = default);
    Task<HostSettings> GetSettingsAsync(CancellationToken ct = default);
    /// <summary>Saves settings. A new models folder never moves or deletes the models already downloaded.</summary>
    Task<SettingsSaved> SetSettingsAsync(HostSettings settings, CancellationToken ct = default);

    /// <summary>
    /// The performance limits in force, the hardware ranges and the fit preview. With <paramref name="candidate"/> the
    /// preview is for those settings; nothing is saved.
    /// </summary>
    Task<PerformanceView> GetPerformanceAsync(HostSettings? candidate = null, CancellationToken ct = default);

    /// <summary>The health checks: whether the host works, and a fix for what does not. Read-only.</summary>
    Task<HealthReport> GetHealthAsync(CancellationToken ct = default);

    /// <summary>Detected graphics cards, downloadable engine flavours, Smart App Control state, and probed media encoders.</summary>
    Task<HardwareView> GetHardwareAsync(bool reprobe = false, CancellationToken ct = default);

    /// <summary>Starts downloading an optional engine flavour (for example NVIDIA CUDA).</summary>
    Task StartFlavourDownloadAsync(string flavourId, CancellationToken ct = default);

    /// <summary>Cancels an in-progress engine flavour download.</summary>
    Task CancelFlavourDownloadAsync(string flavourId, CancellationToken ct = default);

    /// <summary>Removes an installed optional engine flavour.</summary>
    Task RemoveFlavourAsync(string flavourId, CancellationToken ct = default);

    /// <summary>
    /// Streams the reply to the conversation so far (oldest turn first, last turn from the user) in pieces. Thinking text and
    /// answer text come as separate pieces; the last piece has no text and carries the timing.
    /// </summary>
    IAsyncEnumerable<TryItPiece> TryItAsync(IReadOnlyList<TryItTurn> turns, CancellationToken ct = default);

    /// <summary>Has the host stop the running "Try it" request so it stops using the processor.</summary>
    Task CancelTryItAsync();

    /// <summary>"Other devices": whether it is on, the paired devices and the open pairing code.</summary>
    Task<RemoteStatus> GetRemoteAsync(CancellationToken ct = default);

    /// <summary>Opens a pairing code (valid 5 minutes). Needs "other devices" turned on.</summary>
    Task<PairingOfferInfo> StartPairingAsync(CancellationToken ct = default);

    Task CancelPairingAsync(CancellationToken ct = default);

    /// <summary>Makes a new relay access key. Devices paired with the old one must pair again to use the relay.</summary>
    Task RotateRelayKeyAsync(CancellationToken ct = default);

    /// <summary>Removes a paired device; its access stops at once.</summary>
    Task RemoveDeviceAsync(string deviceId, CancellationToken ct = default);

    /// <summary>Turns Model control on or off for a paired device (takes effect at once).</summary>
    Task SetModelControlAsync(string deviceId, bool enabled, CancellationToken ct = default);
    Task SetDeviceUseExternalModelsAsync(string deviceId, bool enabled, CancellationToken ct = default);

    /// <summary>Unloads the model a device loaded for this kind (memory only) and gives the PC's own choice back.</summary>
    Task TakeBackAsync(string kind, CancellationToken ct = default);

    /// <summary>Pauses or resumes a device (<paramref name="app"/> null) or one of its apps.</summary>
    Task PauseDeviceAsync(string deviceId, string? app, bool paused, CancellationToken ct = default);

    /// <summary>Replaces priority, limits, quiet hours and allowed models of a device.</summary>
    Task SetDeviceSettingsAsync(SetDeviceSettingsCommand settings, CancellationToken ct = default);

    /// <summary>Renames a paired device.</summary>
    Task RenameDeviceAsync(string deviceId, string name, CancellationToken ct = default);

    /// <summary>The host mode and, in client mode, the link to the PC, whether this laptop has Model control and what it loaded there.</summary>
    Task<ClientModeStatus> GetClientStatusAsync(CancellationToken ct = default);

    /// <summary>Switches this PC between running the AI itself (<see cref="HostModes.Server"/>) and using the paired PC (<see cref="HostModes.Client"/>).</summary>
    Task<ClientModeStatus> SetClientModeAsync(string mode, CancellationToken ct = default);

    /// <summary>Saves what happens while the home PC is unreachable: <see cref="ClientFallbackModes.None"/> or <see cref="ClientFallbackModes.Local"/>.</summary>
    Task<ClientModeStatus> SetClientFallbackAsync(string fallback, CancellationToken ct = default);

    /// <summary>Saves the relay policy: <see cref="RelayModes.Auto"/> or <see cref="RelayModes.Manual"/>.</summary>
    Task<ClientModeStatus> SetRelayModeAsync(string relayMode, CancellationToken ct = default);

    /// <summary>Turns the relay on or off for this session only.</summary>
    Task<ClientModeStatus> SetUseRelayAsync(bool enabled, CancellationToken ct = default);

    /// <summary>Tells the host the one-time "home PC unreachable" prompt was shown, so it is never raised again.</summary>
    Task<ClientModeStatus> MarkFallbackPromptShownAsync(CancellationToken ct = default);

    /// <summary>Pairs with a PC and switches to client mode. A failure comes back as an answer with <c>Ok = false</c>.</summary>
    Task<PairResult> PairClientAsync(PairCommand command, CancellationToken ct = default);

    /// <summary>Leaves client mode and forgets the paired PC (the app's own pairing files only).</summary>
    Task<ClientModeStatus> UnpairClientAsync(CancellationToken ct = default);

    /// <summary>The PC's installed models (client mode with Model control). A refusal comes back as an answer with a plain message.</summary>
    Task<RemoteModelsAnswer> ListRemoteModelsAsync(CancellationToken ct = default);

    /// <summary>Loads a model on the PC. <paramref name="placement"/> is auto, gpu or cpu (null: auto).</summary>
    Task<RemoteModelsAnswer> LoadRemoteModelAsync(string modelId, string? placement, CancellationToken ct = default);

    /// <summary>Unloads a model this laptop loaded on the PC. Never touches a model file.</summary>
    Task<RemoteModelsAnswer> UnloadRemoteModelAsync(string modelId, CancellationToken ct = default);

    /// <summary>The PC model each local app asks for.</summary>
    Task<AppModelList> GetAppModelsAsync(CancellationToken ct = default);

    /// <summary>Chooses the PC model an app asks for; null clears the choice (the PC's choice).</summary>
    Task<AppModelList> SetAppModelAsync(string appId, string? modelId, CancellationToken ct = default);

    /// <summary>HomeLab: the saved services and what the last checks found. No network call.</summary>
    Task<HomeLabListing> GetHomeLabAsync(CancellationToken ct = default);

    /// <summary>HomeLab: saves the whole list. A service that breaks a rule is refused with a plain sentence.</summary>
    Task<HomeLabListing> SaveHomeLabAsync(IReadOnlyList<HomeLabServiceInfo> services, CancellationToken ct = default);

    /// <summary>HomeLab: checks every service now.</summary>
    Task<HomeLabListing> ProbeHomeLabNowAsync(CancellationToken ct = default);

    /// <summary>Tool access: the switch and every tool token (never the token text).</summary>
    Task<ToolTokenListing> GetToolAccessAsync(CancellationToken ct = default);

    /// <summary>Turns tool access on or off. Tokens are kept while it is off.</summary>
    Task<ToolTokenListing> SetToolAccessAsync(bool enabled, CancellationToken ct = default);

    /// <summary>After the user approved the limits: makes a token. The answer holds the token text, shown once and never kept.</summary>
    Task<ToolTokenCreated> CreateToolTokenAsync(ToolTokenCreate request, CancellationToken ct = default);

    /// <summary>Revokes a tool token at once. The record stays in the list, marked revoked.</summary>
    Task<ToolTokenListing> RevokeToolTokenAsync(string tokenId, CancellationToken ct = default);

    /// <summary>Works with: the saved apps, their models and the built-in profiles. No network call.</summary>
    Task<BackendListing> GetBackendsAsync(CancellationToken ct = default);

    Task<ComfyUiConfig> GetComfyUiAsync(CancellationToken ct = default);
    Task<ComfyUiConfig> SaveComfyUiAsync(ComfyUiSaveCommand command, CancellationToken ct = default);
    Task<ComfyUiTestResult> TestComfyUiAsync(string? url = null, CancellationToken ct = default);
    Task<ComfyUiConfig> ImportComfyUiWorkflowAsync(ComfyUiImportCommand command, CancellationToken ct = default);
    Task<ComfyUiConfig> RemoveComfyUiWorkflowAsync(string id, CancellationToken ct = default);

    Task<A1111Config> GetA1111Async(CancellationToken ct = default);
    Task<A1111Config> SaveA1111Async(A1111SaveCommand command, CancellationToken ct = default);
    Task<A1111TestResult> TestA1111Async(string? url = null, CancellationToken ct = default);

    /// <summary>Cloud rendering card: the state, the saved values and whether a key exists (never the key).</summary>
    Task<Portal.AiHost.Core.CloudSettings.CloudSettingsAnswer> GetCloudSettingsAsync(CancellationToken ct = default);

    /// <summary>Saves the switch, endpoint id and caps. A null value stays as it is.</summary>
    Task<Portal.AiHost.Core.CloudSettings.CloudSettingsAnswer> SaveCloudSettingsAsync(Portal.AiHost.Core.CloudSettings.CloudSettingsSaveCommand command, CancellationToken ct = default);

    /// <summary>Hands the provider key to the host, which protects it. It never comes back.</summary>
    Task<Portal.AiHost.Core.CloudSettings.CloudSettingsAnswer> SaveCloudKeyAsync(string key, CancellationToken ct = default);

    Task<Portal.AiHost.Core.CloudSettings.CloudSettingsAnswer> ClearCloudKeyAsync(CancellationToken ct = default);

    /// <summary>One harmless status call to the provider with the saved key and endpoint.</summary>
    Task<Portal.AiHost.Core.CloudSettings.CloudSettingsAnswer> TestCloudAsync(CancellationToken ct = default);

    /// <summary>How many music and stem result files the host holds and their size. Deletes nothing.</summary>
    Task<MusicResultsInfo> GetMusicResultsAsync(CancellationToken ct = default);

    /// <summary>Deletes the host's own music and stem result files; answers what went.</summary>
    Task<MusicResultsInfo> ClearMusicResultsAsync(CancellationToken ct = default);

    /// <summary>Asks each built-in profile's own port on 127.0.0.1 once. Saves nothing.</summary>
    Task<BackendProbeListing> ProbeBackendsAsync(CancellationToken ct = default);

    /// <summary>Saves an app the user confirmed. The key (if any) is protected by the host and never comes back.</summary>
    Task<BackendListing> AddBackendAsync(BackendAddCommand command, CancellationToken ct = default);

    /// <summary>Forgets a saved app and its key.</summary>
    Task<BackendListing> RemoveBackendAsync(string id, CancellationToken ct = default);

    /// <summary>One app on or off, or the main switch when <paramref name="id"/> is null.</summary>
    Task<BackendListing> SetBackendEnabledAsync(string? id, bool enabled, CancellationToken ct = default);
    Task<BackendListing> SetBackendFallbackAsync(bool enabled, CancellationToken ct = default);

    /// <summary>Asks one app (or every enabled one when null) for its models now.</summary>
    Task<BackendListing> RefreshBackendsAsync(string? id, CancellationToken ct = default);

    /// <summary>Saves an app's API key, or removes it when <paramref name="key"/> is null or empty.</summary>
    Task<BackendListing> SetBackendKeyAsync(string id, string? key, CancellationToken ct = default);

    /// <summary>Hides a model or ticks features its app does not report.</summary>
    Task<BackendListing> SetBackendModelFlagsAsync(BackendModelFlagsCommand command, CancellationToken ct = default);

    /// <summary>Allows (or stops) one approved app's use of models from other apps. Off by default.</summary>
    Task SetUseExternalModelsAsync(string appId, bool allowed, CancellationToken ct = default);

    /// <summary>Starts a deep drive scan or single-folder scan for existing model files in place.</summary>
    Task StartDiscoveryScanAsync(bool deepDriveScan = true, string? folder = null, CancellationToken ct = default) => Task.CompletedTask;

    /// <summary>Cancels a running model discovery scan; models found so far stay registered.</summary>
    Task CancelDiscoveryScanAsync(CancellationToken ct = default) => Task.CompletedTask;

    /// <summary>Adds a watched model folder (Settings &gt; Models &gt; Other model folders) and scans it in place.</summary>
    Task<IReadOnlyList<string>> AddWatchedFolderAsync(string path, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);

    /// <summary>Removes a watched model folder from Settings without touching any files on disk.</summary>
    Task<IReadOnlyList<string>> RemoveWatchedFolderAsync(string path, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<string>>([]);

    /// <summary>Merges broken orphan split-GGUF records in store.json into single models without deleting any files.</summary>
    Task<GroupSplitModelsResult> GroupSplitModelsAsync(CancellationToken ct = default) =>
        Task.FromResult(new GroupSplitModelsResult());
    /// <summary>Paired Portal AI Host peer backends on the LAN.</summary>
    Task<PeerHostListing> GetPeerHostsAsync(CancellationToken ct = default);

    /// <summary>Pairs with another Portal AI Host on the LAN and saves it as a peer backend.</summary>
    Task<PeerHostListing> PairPeerHostAsync(PeerPairCommand command, CancellationToken ct = default);

    /// <summary>Forgets a paired peer host backend.</summary>
    Task<PeerHostListing> RemovePeerHostAsync(string id, CancellationToken ct = default);

    /// <summary>Enables or disables a paired peer host backend.</summary>
    Task<PeerHostListing> SetPeerHostEnabledAsync(string id, bool enabled, CancellationToken ct = default);

    /// <summary>Tests the connection and capabilities of a paired peer host backend.</summary>
    Task<PeerHostListing> TestPeerHostAsync(string id, CancellationToken ct = default);
}

/// <summary>One piece of a "Try it" reply: the model's thinking text or its answer.</summary>
public sealed record TryItPiece(string Text, bool IsThinking = false, TryItStats? Stats = null);

/// <summary>One turn of the "Try it" conversation (kept in memory only).</summary>
public sealed record TryItTurn(bool IsUser, string Text);

/// <summary>Timing of one finished "Try it" answer. Counts and times only.</summary>
public sealed record TryItStats(long? FirstTokenMs, long TotalMs, long Tokens, double? TokensPerSecond, bool Cancelled);

/// <summary>Lets the user pick a model file. Returns the full path, or null when they cancel.</summary>
public interface IModelFilePicker
{
    Task<string?> PickModelFileAsync();
    async Task<IReadOnlyList<string>> PickModelFilesAsync()
    {
        var single = await PickModelFileAsync().ConfigureAwait(false);
        return string.IsNullOrEmpty(single) ? [] : [single];
    }
    Task<string?> PickFolderAsync() => Task.FromResult<string?>(null);
}

/// <summary>Shows a folder in Explorer. Opening only: nothing is changed.</summary>
public interface IFolderOpener
{
    void Open(string path);

    /// <summary>Opens the folder that holds <paramref name="filePath"/> with that file selected.</summary>
    void ShowFile(string filePath)
    {
        if (!Path.IsPathFullyQualified(filePath) || filePath.StartsWith(@"\\", StringComparison.Ordinal))
        {
            throw new IOException("Only a file on a local drive can be selected.");
        }

        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        // Explorer parses its own command line: /select,"path". ArgumentList would escape the inner quotes, so the
        // line is written as is (a Windows path cannot contain a quote).
        var start = new System.Diagnostics.ProcessStartInfo(explorer, $"/select,\"{filePath}\"") { UseShellExecute = false };
        System.Diagnostics.Process.Start(start)?.Dispose();
    }
}

/// <summary>Starts the host process when the control pipe is absent.</summary>
public interface IHostLauncher
{
    /// <summary>Returns true when a start was requested. The caller retries the connection afterwards.</summary>
    Task<bool> StartHostAsync(CancellationToken ct = default);

    /// <summary>Resource key of a plain-language reason for the last failed start, or null.</summary>
    string? FailureKey { get; }
}

/// <summary>Start with Windows (a Windows StartupTask). States are <see cref="StartupStates"/> values.</summary>
public interface IStartupControl
{
    Task<string> GetStateAsync();

    /// <summary>Asks Windows to turn it on or off and returns the resulting state. Windows may refuse (disabled by the user in Task Manager).</summary>
    Task<string> SetEnabledAsync(bool enabled);
}

/// <summary>Start with Windows for builds that are not packaged: always unavailable.</summary>
public sealed class UnavailableStartupControl : IStartupControl
{
    public Task<string> GetStateAsync() => Task.FromResult(StartupStates.Unavailable);
    public Task<string> SetEnabledAsync(bool enabled) => Task.FromResult(StartupStates.Unavailable);
}

/// <summary>Runs work on the UI thread. View models never touch window types directly.</summary>
public interface IUiDispatcher
{
    void Post(Action action);
}

/// <summary>Looks up user-facing text by resource key.</summary>
public interface IStrings
{
    string Get(string key);
    string Format(string key, params object[] args);
}

/// <summary>Asks the user a yes/no question before anything risky.</summary>
public interface IDialogService
{
    Task<bool> ConfirmAsync(string title, string body, string confirmText, string cancelText);
    Task<bool> ConfirmAsync(string title, string body, string confirmText, string cancelText, bool defaultConfirm) =>
        ConfirmAsync(title, body, confirmText, cancelText);
}

/// <summary>Small values the window remembers between runs (for example that first-run setup is done).</summary>
public interface IAppState
{
    bool FirstRunDone { get; }
    void MarkFirstRunDone();

    /// <summary>How the window looks (theme, material, corners, density, text size, motion).</summary>
    AppearancePrefs Appearance { get; }
    void SaveAppearance(AppearancePrefs prefs);

    /// <summary>Version whose What's new was last shown, or null when none was.</summary>
    string? LastSeenVersion { get; }
    void MarkVersionSeen(string version);

    /// <summary>Send scrubbed crash reports. On unless the person turned it off.</summary>
    bool SendCrashReports { get; }
    void SaveSendCrashReports(bool on);

    /// <summary>True when saved settings could not be read and crash reporting fell back to off.</summary>
    bool CrashReportsReadFailed => false;

    /// <summary>True while the last change could not be saved because the settings file is locked or unreadable.</summary>
    bool SaveRefused => false;

    event Action? SaveRefusedChanged { add { } remove { } }

    /// <summary>Saved Fast / Balanced / Best profile tier per capability (chat, coding, vision, search).</summary>
    IReadOnlyDictionary<string, ModelProfileTier> ModelProfiles => new Dictionary<string, ModelProfileTier>(StringComparer.Ordinal);

    /// <summary>Persists a task-aware model profile choice and raises <see cref="ModelProfilesChanged"/>.</summary>
    void SaveModelProfile(string capability, ModelProfileTier tier) { }

    /// <summary>Raised when a capability's task profile tier changes.</summary>
    event Action? ModelProfilesChanged { add { } remove { } }
}
