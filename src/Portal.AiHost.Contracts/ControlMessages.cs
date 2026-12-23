using System.Text.Json;
using System.Text.Json.Serialization;

namespace Portal.AiHost.Contracts.Control;

// Admin messages between the window and the host over the per-user named pipe
// (\\.\pipe\PortalAIHost.Control.<UserSID>). There is no admin route on HTTP.
// Framing: one UTF-8 JSON ControlEnvelope per line.

/// <summary>Message type names.</summary>
public static class ControlTypes
{
    // UI -> host requests (each is answered by one envelope with the same Id).
    public const string Show = "show";
    public const string GetStatus = "status.get";
    public const string ListApprovals = "approvals.list";
    public const string Approve = "approvals.approve";

    /// <summary>
    /// The owner confirms the shown price of a cloud video job (payload <see cref="CloudJobConfirm"/>). Sent by the Host
    /// window over this pipe only; the HTTP route of the same name always answers 403, so no API token can spend money.
    /// </summary>
    public const string ConfirmCloudJob = "cloud.job.confirm";

    /// <summary>The owner declines a cloud job that waits for confirmation: the job is cancelled and nothing is sent (payload <see cref="CloudJobConfirm"/>, price ignored).</summary>
    public const string DeclineCloudJob = "cloud.job.decline";

    /// <summary>The cloud jobs waiting for the owner right now; answered with <see cref="CloudConfirmList"/>.</summary>
    public const string ListCloudConfirmations = "cloud.confirmations.list";
    public const string Deny = "approvals.deny";
    public const string ListClients = "clients.list";
    public const string RevokeClient = "clients.revoke";

    /// <summary>Pauses, resumes or ranks one approved app. Payload <see cref="AppControlCommand"/>. Approval is kept.</summary>
    public const string SetAppControl = "apps.set_control";
    public const string ListModels = "models.list";
    public const string StartDownload = "downloads.start";
    public const string PauseDownload = "downloads.pause";
    public const string CancelDownload = "downloads.cancel";

    /// <summary>Continues a paused or failed download from the partial file. downloads.start does the same for a paused model.</summary>
    public const string ResumeDownload = "downloads.resume";

    /// <summary>Pauses all active and queued downloads, keeping partial files for resume.</summary>
    public const string PauseAllDownloads = "downloads.pause_all";

    /// <summary>Resumes all paused or failed downloads in the queue.</summary>
    public const string ResumeAllDownloads = "downloads.resume_all";

    /// <summary>Moves a download to a new 0-based position in the queue. Payload <see cref="ReorderDownloadCommand"/>.</summary>
    public const string ReorderDownload = "downloads.reorder";

    /// <summary>Removes an installed or unfinished model through the model store rules (host-created files only; external models are only forgotten).</summary>
    public const string RemoveModel = "models.remove";
    public const string ActivateModel = "models.activate";

    /// <summary>Re-hashes an installed model against the model list. Payload <see cref="VerifyModelCommand"/>; progress arrives as <see cref="EventStoreProgress"/>. Nothing is deleted.</summary>
    public const string VerifyModel = "models.verify";

    /// <summary>
    /// "Add your own model": by default links a GGUF file in place without copying (<see cref="ImportModelCommand.CopyIntoStore"/> = false);
    /// when <c>CopyIntoStore</c> is true, copies the file into the host's models folder. Payload <see cref="ImportModelCommand"/>;
    /// progress and the result arrive as <see cref="EventStoreProgress"/> (operation "import"). The original file is only read.
    /// Cancel with <see cref="CancelStoreOperation"/>.
    /// </summary>
    public const string ImportModel = "models.import";

    /// <summary>Merges broken orphan split-GGUF records in store.json into single model records without deleting any files.</summary>
    public const string GroupSplitModels = "models.group_splits";

    /// <summary>Updates the file path of a missing external/linked model in place without copying or deleting files. Payload <see cref="RelinkModelCommand"/>.</summary>
    public const string RelinkModel = "models.relink";

    /// <summary>Answers <see cref="StoreFolderInfo"/>: the models folder the window may open in Explorer. The host changes nothing.</summary>
    public const string OpenStoreFolder = "store.open_folder";

    /// <summary>Moves the models to another drive or folder. Payload <see cref="MoveStoreCommand"/>; progress arrives as <see cref="EventStoreProgress"/>.</summary>
    public const string MoveStore = "store.move";

    /// <summary>Cancels the running move or check. A cancelled move leaves the old models folder as it was.</summary>
    public const string CancelStoreOperation = "store.cancel";

    /// <summary>Answers <see cref="CleanupScan"/>: what the host itself left behind and could remove. Reads only; nothing is deleted.</summary>
    public const string ScanCleanup = "store.cleanup_scan";

    /// <summary>Removes the items of an earlier scan the user confirmed (<see cref="CleanupCommand"/>); answers <see cref="CleanupResult"/>. Every item is checked again right before it is deleted.</summary>
    public const string RunCleanup = "store.cleanup";

    /// <summary>Answers <see cref="EngineListing"/>: each engine download with its state. Read-only.</summary>
    public const string ListEngines = "engines.list";

    /// <summary>Downloads one engine into the host's own engines folder. Payload <see cref="DownloadEngineCommand"/>; progress arrives as <see cref="EventEngineDownload"/>.</summary>
    public const string DownloadEngine = "engines.download";

    /// <summary>ComfyUI generation backend: get config, save URL/switch, test connection, import or remove workflow.</summary>
    public const string ComfyUiGet = "comfyui.get";
    public const string ComfyUiSave = "comfyui.save";
    public const string ComfyUiTest = "comfyui.test";
    public const string ComfyUiImport = "comfyui.import";
    public const string ComfyUiRemove = "comfyui.remove";

    /// <summary>Automatic1111 / Forge generation backend: get config, save URL/switch, test connection / refresh models.</summary>
    public const string A1111Get = "a1111.get";
    public const string A1111Save = "a1111.save";
    public const string A1111Test = "a1111.test";
    public const string GetSettings = "settings.get";

    /// <summary>
    /// Answers <see cref="PerformanceView"/>: the limits in force, hardware ranges and the fit preview. An optional
    /// <see cref="HostSettings"/> payload previews those values without saving them.
    /// </summary>
    public const string GetPerformance = "performance.get";

    /// <summary>Answers <see cref="HealthReport"/>: the health checks. Read-only.</summary>
    public const string GetHealth = "health.get";

    /// <summary>Answers <see cref="HardwareView"/>: detected GPUs, downloadable engine flavours, SAC state and probed encoders.</summary>
    public const string GetHardware = "hardware.get";

    /// <summary>Re-probes hardware and encoders, then answers <see cref="HardwareView"/>.</summary>
    public const string ReprobeHardware = "hardware.reprobe";

    /// <summary>Starts downloading an optional engine flavour. Payload <see cref="FlavourCommand"/>.</summary>
    public const string DownloadFlavour = "flavours.download";

    /// <summary>Cancels an in-progress engine flavour download. Payload <see cref="FlavourCommand"/>.</summary>
    public const string CancelFlavourDownload = "flavours.cancel";

    /// <summary>Removes an installed optional engine flavour. Payload <see cref="FlavourCommand"/>.</summary>
    public const string RemoveFlavour = "flavours.remove";
    public const string SetSettings = "settings.set";
    public const string TryItChat = "tryit.chat";
    public const string TryItCancel = "tryit.cancel";

    /// <summary>
    /// Streaming "Try it". Payload <see cref="TryItRequest"/> (with a run id). The answer, <see cref="TryItDone"/>, comes when
    /// the reply has finished; meanwhile the reply arrives as <see cref="EventTryItChunk"/> pushes carrying the same run id.
    /// </summary>
    public const string TryItStream = "tryit.stream";
    public const string Quit = "quit";

    /// <summary>Per-app activity today and which apps generate now. Answers <see cref="ActivityReport"/>.</summary>
    public const string GetActivity = "activity.get";

    /// <summary>Titles-only recent jobs feed and interactive GPU pause state. Answers <see cref="EventsFeedReport"/>.</summary>
    public const string GetEventsFeed = "events.feed";

    // Overnight queue. Every message answers OvernightQueueReport (the queue, schedule, morning report and status).

    /// <summary>The overnight queue, its schedule and the last morning report. Answers <see cref="OvernightQueueReport"/>.</summary>
    public const string OvernightGet = "overnight.get";

    /// <summary>Adds a job. Payload <see cref="OvernightEnqueueCommand"/>; validated (kind, short title, matching inputs).</summary>
    public const string OvernightEnqueue = "overnight.enqueue";

    /// <summary>Moves a waiting job. Payload <see cref="OvernightReorderCommand"/>.</summary>
    public const string OvernightReorder = "overnight.reorder";

    /// <summary>Removes a job; a running job is cancelled first. Payload <see cref="OvernightItemCommand"/>.</summary>
    public const string OvernightRemove = "overnight.remove";

    /// <summary>Removes every finished job (completed, failed, skipped, cancelled) from the list.</summary>
    public const string OvernightClearFinished = "overnight.clear_finished";

    /// <summary>Stops starting new jobs. Payload <see cref="OvernightPauseCommand"/> (optional).</summary>
    public const string OvernightPause = "overnight.pause";

    /// <summary>Goes back to the saved schedule after a pause.</summary>
    public const string OvernightResume = "overnight.resume";

    /// <summary>Drains the queue now; the ease-off rules still apply.</summary>
    public const string OvernightRunNow = "overnight.run_now";

    /// <summary>Saves the schedule. Payload <see cref="OvernightSchedule"/>.</summary>
    public const string OvernightSaveSchedule = "overnight.save_schedule";

    /// <summary>Marks the last morning report as read.</summary>
    public const string OvernightMarkReportRead = "overnight.mark_report_read";

    // Dashboard (docs/specs/host-dashboard.md): local metrics, admin pipe only (no HTTP route in v1).

    /// <summary>The dashboard for a range. Payload <see cref="DashboardGetRequest"/> (optional). Answers <see cref="DashboardSnapshot"/>.</summary>
    public const string DashboardGet = "dashboard.get";

    /// <summary>Writes a CSV or JSON export to a new file (never replaces a file). Payload <see cref="DashboardExportRequest"/>. Answers <see cref="DashboardExportResult"/>.</summary>
    public const string DashboardExport = "dashboard.export";

    /// <summary>Deletes the dashboard's own daily stats files and resets today's numbers. Answers <see cref="DashboardClearResult"/>.</summary>
    public const string DashboardClear = "dashboard.clear";

    /// <summary>Whether the user's cloud price file exists and is valid. Answers <see cref="DashboardPricesStatus"/>.</summary>
    public const string DashboardPricesStatus = "dashboard.prices.status";

    /// <summary>Creates the starter price file with zero rates, only when none exists. Answers <see cref="DashboardPricesStatus"/>.</summary>
    public const string DashboardPricesCreateTemplate = "dashboard.prices.create_template";

    /// <summary>Loads the active model of a kind now. Payload <see cref="EngineCommand"/>.</summary>
    public const string LoadEngine = "engine.load";

    /// <summary>Cancels an in-progress model load and terminates the loading engine process cleanly. Payload <see cref="EngineCommand"/>.</summary>
    public const string CancelLoadEngine = "engine.cancel_load";

    /// <summary>Unloads the engine of a kind now (stops the engine process; model files are never touched).</summary>
    public const string UnloadEngine = "engine.unload";

    /// <summary>Answers <see cref="ResidencyStatus"/>: the GPU budget and the models resident now. No payload.</summary>
    public const string GetResidency = "models.residency";

    /// <summary>
    /// Unloads one resident model by slot or model id (stops the engine process; model files are never touched). Payload
    /// <see cref="UnloadModelCommand"/>. A model with running requests answers model_conflict unless force is set.
    /// </summary>
    public const string UnloadModel = "models.unload";

    /// <summary>
    /// Sets the GPU residency budget in percent (clamped to 25..90), saves it with the derived byte limit, unloads idle
    /// models that no longer fit and applies the limits. Payload <see cref="SetMemoryBudgetPercentCommand"/>; answers
    /// <see cref="MemoryBudgetUpdatedResult"/>.
    /// </summary>
    public const string SetMemoryBudgetPercent = "memory.set_budget_percent";

    /// <summary>Answers <see cref="NegotiationSnapshot"/>: open app model negotiations (ids and names only). No payload.</summary>
    public const string NegotiationList = "negotiation.list";

    /// <summary>
    /// Cancels an app's negotiation and the download it started (the downloader's own cancel; installed models are never
    /// touched). Payload <see cref="CancelNegotiationCommand"/>.
    /// </summary>
    public const string NegotiationCancel = "negotiation.cancel";

    /// <summary>Answers <see cref="ModelLeaseList"/>: every model lease held now, with the app holding it. No payload.</summary>
    public const string LeasesList = "leases.list";

    /// <summary>Ends an app's model lease now (the model then follows the normal idle and eviction rules). Payload <see cref="ForceReleaseLeaseCommand"/>.</summary>
    public const string LeasesForceRelease = "leases.force_release";

    /// <summary>Answers <see cref="RemoteStatus"/>: the "Other devices" state, paired devices and the open pairing code.</summary>
    public const string RemoteGet = "remote.get";

    /// <summary>Opens a pairing code (valid 5 minutes) and answers <see cref="PairingOfferInfo"/>. Needs remote access turned on.</summary>
    public const string RemotePairStart = "remote.pair_start";

    /// <summary>Voids the open pairing code.</summary>
    public const string RemotePairCancel = "remote.pair_cancel";

    /// <summary>Removes a paired device and revokes its tokens at once. Payload <see cref="RemoveDeviceCommand"/>.</summary>
    public const string RemoteRemoveDevice = "remote.device_remove";

    /// <summary>
    /// Makes a new relay access key (the old file is kept as .bad). Devices paired with the old key must pair again to use
    /// the relay. Answers ok, or an error when the key could not be saved.
    /// </summary>
    public const string RemoteRotateRelayKey = "remote.relay_key_rotate";

    /// <summary>Turns Model control on or off for a paired device (takes effect at once). Payload <see cref="SetModelControlCommand"/>; answers <see cref="RemoteStatus"/>.</summary>
    public const string RemoteSetModelControl = "remote.model_control";

    /// <summary>Turns per-paired-device external model access on or off (takes effect at once). Payload <see cref="SetModelControlCommand"/>; answers <see cref="RemoteStatus"/>.</summary>
    public const string RemoteSetUseExternalModels = "remote.use_external_models";

    /// <summary>Allows or refuses one capability for a paired device (takes effect at once). Payload <see cref="SetDeviceCapabilityCommand"/>; answers <see cref="RemoteStatus"/>.</summary>
    public const string RemoteSetDeviceCapability = "remote.device_capability";

    /// <summary>Unloads a model a device loaded and gives the PC's own choice back. Payload <see cref="TakeBackCommand"/>; answers <see cref="RemoteStatus"/>.</summary>
    public const string RemoteTakeBack = "remote.take_back";

    /// <summary>Pauses or resumes a device or one of its apps. Payload <see cref="PauseDeviceCommand"/>; answers <see cref="RemoteStatus"/>.</summary>
    public const string RemoteDevicePause = "remote.device_pause";

    /// <summary>Sets priority, limits, quiet hours and allowed models of a device. Payload <see cref="SetDeviceSettingsCommand"/>; answers <see cref="RemoteStatus"/>.</summary>
    public const string RemoteDeviceSettings = "remote.device_settings";

    /// <summary>Renames a paired device. Payload <see cref="RenameDeviceCommand"/>; answers <see cref="RemoteStatus"/>.</summary>
    public const string RemoteDeviceRename = "remote.device_rename";

    /// <summary>Answers <see cref="ClientModeStatus"/>: the host mode and, in client mode, the state of the link to the PC.</summary>
    public const string ClientStatus = "client.status";

    /// <summary>Switches between <c>server</c> and <c>client</c> mode. Payload <see cref="SetModeCommand"/>; answers <see cref="ClientModeStatus"/>.</summary>
    public const string ClientSetMode = "client.setmode";

    /// <summary>Sets <c>client_fallback</c>. Payload <see cref="SetFallbackCommand"/>; answers <see cref="ClientModeStatus"/>.</summary>
    public const string ClientSetFallback = "client.setfallback";

    /// <summary>Sets <c>relay_mode</c>. Payload <see cref="SetRelayModeCommand"/>; answers <see cref="ClientModeStatus"/>.</summary>
    public const string ClientSetRelayMode = "client.setrelaymode";

    /// <summary>Turns the relay on or off for this session. Payload <see cref="UseRelayCommand"/>; answers <see cref="ClientModeStatus"/>.</summary>
    public const string ClientUseRelay = "client.userelay";

    /// <summary>The one-time unreachable prompt was shown: it is not raised again. No payload; answers <see cref="ClientModeStatus"/>.</summary>
    public const string ClientPromptShown = "client.promptshown";

    /// <summary>Pairs this laptop with a PC from a pairing link, or a typed address and code, and then switches to client mode. Payload <see cref="PairCommand"/>; answers <see cref="PairResult"/>. A failure is an answer with <c>ok: false</c>, not a pipe error.</summary>
    public const string ClientPair = "client.pair";

    /// <summary>Leaves client mode and forgets the paired PC (only this app's own pairing files). No payload; answers <see cref="ClientModeStatus"/>.</summary>
    public const string ClientUnpair = "client.unpair";

    /// <summary>
    /// Lists the PC's installed models for this laptop (Model control). No payload; answers <see cref="RemoteModelsAnswer"/>.
    /// A refusal (no grant, PC unreachable) is an answer with <c>ok: false</c>, not a pipe error.
    /// </summary>
    public const string ClientRemoteModels = "client.remote_models";

    /// <summary>Loads a model on the PC. Payload <see cref="DeviceLoadRequest"/>; answers <see cref="RemoteModelsAnswer"/>.</summary>
    public const string ClientRemoteLoad = "client.remote_load";

    /// <summary>Unloads a model this laptop loaded on the PC. Payload <see cref="DeviceUnloadRequest"/>; answers <see cref="RemoteModelsAnswer"/>.</summary>
    public const string ClientRemoteUnload = "client.remote_unload";

    /// <summary>Reads or sets the placement of a model this laptop loaded. Payload <see cref="RemotePlacementCommand"/>; answers <see cref="RemoteModelsAnswer"/>.</summary>
    public const string ClientRemotePlacement = "client.remote_placement";

    /// <summary>Reads or sets which PC model a local app asks for. Payload <see cref="AppModelCommand"/>; answers <see cref="AppModelList"/>.</summary>
    public const string ClientAppModel = "client.appmodel";

    // Tool tokens (docs/design/tool-tokens.md). There is no HTTP route to mint or revoke them: only these messages.

    /// <summary>Answers <see cref="ToolTokenListing"/>: the tool access switch and every tool token (never the token text).</summary>
    public const string ToolsGet = "tools.get";

    /// <summary>Turns tool access on or off. Payload <see cref="ToolAccessCommand"/>; answers <see cref="ToolTokenListing"/>.</summary>
    public const string ToolsSetEnabled = "tools.set_enabled";

    /// <summary>
    /// The user approved a new tool token with these limits. Payload <see cref="ToolTokenCreate"/>; answers
    /// <see cref="ToolTokenCreated"/>, the only place the token text ever appears. feature_disabled while tool access is off.
    /// </summary>
    public const string ToolsCreate = "tools.create";

    /// <summary>Revokes one tool token at once. Payload <see cref="ClientRevoke"/>; answers <see cref="ToolTokenListing"/>.</summary>
    public const string ToolsRevoke = "tools.revoke";

    // HomeLab tab (docs/design/homelab-tab.md): a read-only status board of the services the owner runs at home.

    /// <summary>Answers <see cref="HomeLabListing"/>: the saved services and their last known state. No network call.</summary>
    public const string HomeLabGet = "homelab.get";

    /// <summary>Saves the whole list. Payload <see cref="HomeLabSaveCommand"/>; answers <see cref="HomeLabListing"/>. invalid_request when a service is not valid.</summary>
    public const string HomeLabSave = "homelab.save";

    /// <summary>Checks every service now. Answers <see cref="HomeLabListing"/>.</summary>
    public const string HomeLabProbeNow = "homelab.probe_now";

    // "Works with": models of other local apps (docs/design/external-backends.md). No HTTP route adds or changes a
    // backend: only these messages. A saved API key is never sent back.

    /// <summary>Answers <see cref="BackendListing"/>: the switch, the saved backends with their last known models, and the profiles. No network call.</summary>
    public const string BackendsGet = "backends.get";

    /// <summary>How many music and stem result files the host holds and their size. Answers <see cref="MusicResultsInfo"/>. Deletes nothing.</summary>
    public const string MusicResultsInfoGet = "music.results_info";

    /// <summary>Deletes the host's own music and stem result files (by its name pattern, nothing else). Answers <see cref="MusicResultsInfo"/> with what went.</summary>
    public const string MusicClearResults = "music.clear_results";

    /// <summary>Checks the known apps on their own ports on 127.0.0.1 only (no scan). Answers <see cref="BackendProbeListing"/>. Nothing is saved.</summary>
    public const string BackendsProbe = "backends.probe";

    /// <summary>Saves a backend the user confirmed. Payload <see cref="BackendAddCommand"/>; answers <see cref="BackendListing"/>.</summary>
    public const string BackendsAdd = "backends.add";

    /// <summary>Forgets a saved backend (and its key). Payload <see cref="BackendIdCommand"/>; answers <see cref="BackendListing"/>.</summary>
    public const string BackendsRemove = "backends.remove";

    /// <summary>
    /// Turns one backend on or off, or (without an id) the "Use apps I already have" switch. Payload
    /// <see cref="BackendEnableCommand"/>; answers <see cref="BackendListing"/>.
    /// </summary>
    public const string BackendsSetEnabled = "backends.set_enabled";
    public const string BackendsSetFallback = "backends.set_fallback";

    /// <summary>Asks one backend (or every enabled one, without an id) for its models now. Payload <see cref="BackendIdCommand"/> (optional); answers <see cref="BackendListing"/>.</summary>
    public const string BackendsRefresh = "backends.refresh";

    /// <summary>Saves or clears a backend's API key (DPAPI). Payload <see cref="BackendKeyCommand"/>; answers <see cref="BackendListing"/>, which never carries the key.</summary>
    public const string BackendsSetKey = "backends.set_key";

    /// <summary>Hides a model from apps or ticks capabilities its app does not report. Payload <see cref="BackendModelFlagsCommand"/>; answers <see cref="BackendListing"/>.</summary>
    public const string BackendsSetModelFlags = "backends.set_model_flags";

    // Discovered models on this PC (read-only, used in place).
    public const string DiscoverScan = "models.discover_scan";
    public const string DiscoverCancel = "models.discover_cancel";
    public const string DiscoverAddFolder = "models.discover_add_folder";
    public const string DiscoverRemoveFolder = "models.discover_remove_folder";
    // Paired Peer Host backends (all job types over paired E2E channel).
    // Cloud routing policy, monthly cap and the state of the Cloud accounts panel.
    /// <summary>Reads the Cloud accounts panel. Answers <see cref="CloudRoutingInfo"/>.</summary>
    public const string CloudRoutingGet = "cloud_routing.get";
    /// <summary>Sets the routing policy. Payload <see cref="CloudRoutingPolicyCommand"/>; answers <see cref="CloudRoutingInfo"/>.</summary>
    public const string CloudRoutingSetPolicy = "cloud_routing.set_policy";
    /// <summary>Sets the monthly cap (must be above zero). Payload <see cref="CloudRoutingCapCommand"/>; answers <see cref="CloudRoutingInfo"/>.</summary>
    public const string CloudRoutingSetCap = "cloud_routing.set_cap";
    /// <summary>The "Check again" action: reads the cloud spend record again. No payload; answers <see cref="CloudRoutingInfo"/>.</summary>
    public const string CloudRoutingCheckLedger = "cloud_routing.check_ledger";
    public const string PeerHostsGet = "peers.get";
    public const string PeerHostsPair = "peers.pair";
    public const string PeerHostsRemove = "peers.remove";
    public const string PeerHostsSetEnabled = "peers.set_enabled";
    public const string PeerHostsTest = "peers.test";

    // Host -> UI answers.
    public const string Ok = "ok";
    public const string Error = "error";

    // Host -> UI pushes (no request Id).
    public const string EventEngineState = "event.engine_state";
    public const string EventApprovalPending = "event.approval_pending";

    /// <summary>Pushed when a cloud job starts waiting for the owner's confirmation; payload <see cref="CloudConfirmRequest"/>.</summary>
    public const string EventCloudConfirmPending = "event.cloud_confirm_pending";
    public const string EventDownloadProgress = "event.download_progress";
    public const string EventStatusChanged = "event.status_changed";

    /// <summary>A piece of a streaming "Try it" reply. Payload <see cref="TryItChunkEvent"/>.</summary>
    public const string EventTryItChunk = "event.tryit_chunk";

    /// <summary>Progress of a move or a check. Payload <see cref="StoreProgressEvent"/>.</summary>
    public const string EventStoreProgress = "event.store_progress";

    /// <summary>Progress of an engine download. Payload <see cref="EngineDownloadEvent"/>.</summary>
    public const string EventEngineDownload = "event.engine_download";

    /// <summary>The tray icon was clicked: show the small pop-up. Payload <see cref="TrayPopupEvent"/>.</summary>
    public const string EventTrayPopup = "event.tray_popup";

    /// <summary>Updates the tray menu labels from the window's active language. Payload <see cref="TrayLabelsCommand"/>.</summary>
    public const string SetTrayLabels = "tray.labels";

    /// <summary>Asks a connected window to show and bring itself forward. Payload <see cref="ShowRequest"/>.</summary>
    public const string EventShowWindow = "event.show_window";

    /// <summary>The host is stopping from the tray menu. Payload <see cref="HostStoppingEvent"/>.</summary>
    public const string EventHostStopping = "event.host_stopping";

    /// <summary>Paired devices, the pairing code or the listener changed: ask <see cref="RemoteGet"/> again. No payload.</summary>
    public const string EventRemoteChanged = "event.remote_changed";

    /// <summary>A new pairing, or a device connecting through the relay from away: the tray shows a notification. Payload <see cref="DeviceAlert"/>.</summary>
    public const string EventDeviceAlert = "event.device_alert";

    /// <summary>Progress or completion of a model discovery scan. Payload <see cref="DiscoveryProgressEvent"/>.</summary>
    public const string EventDiscoveryProgress = "event.discovery_progress";
}

/// <summary>Wire envelope. Payload is a JSON object whose type depends on Type.</summary>
public sealed class ControlEnvelope
{
    public string? Id { get; init; }
    public string Type { get; set; } = "";
    public JsonElement? Payload { get; init; }
}

public sealed class ShowRequest
{
    /// <summary>Optional page to open: home, models, apps, settings, tryit.</summary>
    public string? Page { get; init; }
}

public sealed class ControlError
{
    public string Code { get; set; } = ErrorCodes.InternalError;
    public string Message { get; set; } = "";
}

public sealed class PendingApproval
{
    public string RequestId { get; set; } = "";
    public string AppId { get; set; } = "";
    public string AppName { get; set; } = "";
    public string? AppVersion { get; init; }

    /// <summary>Publisher of the calling app (package publisher or file signer), when Windows can tell; null otherwise.</summary>
    public string? Publisher { get; init; }
    public string? Reason { get; init; }

    /// <summary>Verified package name, or an exe path with an "unverified" mark.</summary>
    public string CallerIdentity { get; set; } = "";

    /// <summary>Windows reported a package identity for the caller. Says nothing about who made the app.</summary>
    public bool CallerVerified { get; init; }

    /// <summary>
    /// The caller is a Store-installed package of the Portal publisher. Only this may be shown as a Portal app;
    /// a missing value (older host) reads as false.
    /// </summary>
    public bool CallerPortalApp { get; init; }

    /// <summary>Name of the paired device the request came from; null for this PC.</summary>
    public string? DeviceName { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
}

public sealed class ApprovalList
{
    public List<PendingApproval> Pending { get; set; } = new();
}

public sealed class ApprovalDecision
{
    public string RequestId { get; set; } = "";
}

/// <summary>Payload of <see cref="ControlTypes.ConfirmCloudJob"/>: the job and the price the owner was shown.</summary>
public sealed class CloudJobConfirm
{
    public string JobId { get; set; } = "";
    public double EstimateUsd { get; set; }

    /// <summary>The ceiling the owner was shown (<see cref="CloudConfirmRequest.MaxCostUsd"/>). Required to confirm: a different current ceiling is refused.</summary>
    public double? MaxCostUsd { get; set; }

    /// <summary>The provider the owner was shown (<see cref="CloudConfirmRequest.Backend"/>). Required to confirm.</summary>
    public string? Backend { get; set; }
}

/// <summary>A cloud video job waiting for the owner: what it is, where it would run and the price the owner must confirm.</summary>
public sealed class CloudConfirmRequest
{
    public string JobId { get; set; } = "";
    public string AppId { get; set; } = "";

    /// <summary>The backend id, such as <c>cloud:runpod</c>.</summary>
    public string Backend { get; set; } = "";

    /// <summary>The price shown, in US dollars. Confirming sends this figure back; a different current price is refused.</summary>
    public double EstimateUsd { get; set; }

    /// <summary>The most this job can cost, in US dollars: the job is stopped at this figure whatever the run time turns out to be.</summary>
    public double? MaxCostUsd { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }
}

public sealed class CloudConfirmList
{
    public List<CloudConfirmRequest> Pending { get; set; } = new();
}

public sealed class ClientSummary
{
    public string TokenId { get; set; } = "";
    public string AppId { get; set; } = "";
    public string AppName { get; set; } = "";
    public string DeviceId { get; set; } = "local";

    /// <summary>Name of the paired device; null for this PC.</summary>
    public string? DeviceName { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? LastUsedAt { get; init; }
    public bool Revoked { get; init; }

    /// <summary>True while the user has paused this app. Its new requests get app_paused.</summary>
    public bool Paused { get; init; }

    /// <summary>"high", "normal" or "low" (<see cref="AppPriorities"/>).</summary>
    public string Priority { get; init; } = AppPriorities.Normal;

    /// <summary>The user let this app use models from other local apps ("Works with"). Off by default; a missing value reads as false.</summary>
    public bool UseExternalModels { get; init; }
}

/// <summary>Values of the per-app priority.</summary>
public static class AppPriorities
{
    public const string High = "high";
    public const string Normal = "normal";
    public const string Low = "low";

    public static bool IsValid(string? value) => value is High or Normal or Low;
}

/// <summary>Payload of apps.set_control. A null field keeps its current value.</summary>
public sealed class AppControlCommand
{
    public string AppId { get; set; } = "";
    public bool? Paused { get; set; }
    public string? Priority { get; set; }

    /// <summary>Allows (true) or stops (false) this app's use of models from other local apps. Null keeps the current value.</summary>
    public bool? UseExternalModels { get; set; }
}

public sealed class ClientList
{
    public List<ClientSummary> Clients { get; set; } = new();
}

public sealed class ClientRevoke
{
    public string TokenId { get; set; } = "";
}

/// <summary>Payload of tools.set_enabled.</summary>
public sealed class ToolAccessCommand
{
    public bool Enabled { get; set; }
}

/// <summary>Payload of tools.create: the limits the user saw and approved.</summary>
public sealed class ToolTokenCreate
{
    /// <summary>The user's label for the tool, 1-64 characters, shown in the list.</summary>
    public string Name { get; set; } = "";

    /// <summary>At least one of <see cref="ToolScopes"/>.</summary>
    public List<string> Scopes { get; set; } = new();

    /// <summary>1-600.</summary>
    public int RequestsPerMinute { get; set; } = 30;

    /// <summary>1-8.</summary>
    public int MaxConcurrent { get; set; } = 1;

    /// <summary>1-365 days; null means the token does not expire.</summary>
    public int? ExpiresInDays { get; set; } = 30;
}

/// <summary>One tool token as listed: its limits and use, never the token text.</summary>
public sealed class ToolTokenSummary
{
    public string TokenId { get; set; } = "";
    public string Name { get; set; } = "";
    public List<string> Scopes { get; set; } = new();
    public int RequestsPerMinute { get; init; }
    public int MaxConcurrent { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? ExpiresAt { get; init; }
    public DateTimeOffset? LastUsedAt { get; init; }
    public bool Revoked { get; init; }
    public bool Expired { get; init; }
}

/// <summary>Answer of tools.get, tools.set_enabled and tools.revoke.</summary>
public sealed class ToolTokenListing
{
    /// <summary>The tool access switch. Off by default.</summary>
    public bool Enabled { get; init; }
    public List<ToolTokenSummary> Tokens { get; set; } = new();
}

/// <summary>Answer of tools.create. <see cref="Token"/> is shown to the user once and never again.</summary>
public sealed class ToolTokenCreated
{
    public string Token { get; set; } = "";
    public ToolTokenSummary Summary { get; set; } = new();

    /// <summary>Never prints the token.</summary>
    public override string ToString() => $"ToolTokenCreated {{ TokenId = {Summary.TokenId}, Token = [redacted] }}";
}

// ---- "Works with" (external backends) ----------------------------------------

/// <summary>Values of <see cref="BackendSummary.Status"/> and <see cref="BackendProbeResult.Status"/>.</summary>
public static class BackendStatuses
{
    /// <summary>Not checked yet in this session.</summary>
    public const string Unknown = "unknown";

    public const string Running = "running";

    /// <summary>Nothing answers on the address (the app is closed, or its server is not started).</summary>
    public const string NotRunning = "not_running";

    /// <summary>The app answered 401 or 403: it needs an API key, or the saved key is wrong.</summary>
    public const string NeedsKey = "needs_key";

    /// <summary>Something answers, but not in the expected shape (wrong app on that port, an error page, a redirect).</summary>
    public const string Error = "error";

    /// <summary>The user turned this backend off.</summary>
    public const string Disabled = "disabled";
}

/// <summary>Values of <see cref="BackendProfileSummary.Auth"/>.</summary>
public static class BackendAuthKinds
{
    public const string None = "none";

    /// <summary>An optional API key, sent as <c>Authorization: Bearer</c>.</summary>
    public const string Bearer = "bearer";
}

/// <summary>Answer of backends.get and of every backends.* change.</summary>
public sealed class BackendListing
{
    /// <summary>The "Use apps I already have" switch. Off by default; while off no external model is listed or used.</summary>
    public bool Enabled { get; init; }

    /// <summary>When true, jobs targeting an offline remote backend fall back to this PC's local engine.</summary>
    public bool FallbackToLocal { get; init; }

    public List<BackendSummary> Backends { get; set; } = new();

    /// <summary>The apps the host knows how to recognise, plus the generic "OpenAI-compatible server".</summary>
    public List<BackendProfileSummary> Profiles { get; set; } = new();
}

/// <summary>One saved backend. Never carries the API key: only whether one is saved.</summary>
public sealed class BackendSummary
{
    /// <summary>Stable id, the prefix of its model ids (for example <c>ollama</c>).</summary>
    public string Id { get; set; } = "";

    /// <summary>Display name, already cleaned of control characters.</summary>
    public string Name { get; set; } = "";
    public string ProfileId { get; set; } = "";

    /// <summary><c>http://127.0.0.1:&lt;port&gt;</c> (loopback only).</summary>
    public string Address { get; set; } = "";
    public bool Enabled { get; set; }
    public bool HasKey { get; set; }

    /// <summary>A <see cref="BackendStatuses"/> value from the last check.</summary>
    public string Status { get; set; } = BackendStatuses.Unknown;
    public DateTimeOffset? CheckedAt { get; set; }

    /// <summary>The app's version when it reports one (cleaned, at most 40 characters).</summary>
    public string? Version { get; init; }

    /// <summary>True for a gateway app that may forward requests to online services.</summary>
    public bool Gateway { get; init; }

    /// <summary>True when the backend address points to another machine on the LAN rather than this PC.</summary>
    public bool IsRemote { get; init; }

    public List<BackendModelSummary> Models { get; set; } = new();
}

/// <summary>One model of a backend as the Settings page lists it.</summary>
public sealed class BackendModelSummary
{
    /// <summary>The id apps send: <c>&lt;backend&gt;/&lt;raw id&gt;</c>.</summary>
    public string Id { get; set; } = "";

    /// <summary>The app's own id, for display (control characters replaced, at most 120 characters).</summary>
    public string DisplayId { get; set; } = "";

    /// <summary>The exact id in the app, to send back in backends.set_model_flags.</summary>
    public string RawId { get; set; } = "";
    public string Kind { get; set; } = ModelKinds.Chat;
    public bool Hidden { get; set; }

    /// <summary>True or false when the app reports whether the model is loaded; null when it does not.</summary>
    public bool? Loaded { get; init; }
    public int? ContextTokens { get; init; }

    /// <summary>What apps are told, after the user's own ticks: <see cref="FeatureSupport"/> values.</summary>
    public ExternalModelFeatures Features { get; set; } = new();

    /// <summary>What the app itself reported, before the user's ticks.</summary>
    public ExternalModelFeatures Reported { get; set; } = new();

    /// <summary>The user's own ticks.</summary>
    public BackendModelFlags Manual { get; set; } = new();
}

/// <summary>Capabilities the user ticked by hand for a model whose app does not report them.</summary>
public sealed class BackendModelFlags
{
    public bool Tools { get; set; }
    public bool JsonSchema { get; set; }
    public bool Vision { get; set; }
    public bool Reasoning { get; set; }
    public bool Embeddings { get; set; }
}

/// <summary>A known app (or the generic server) as offered in the add dialog.</summary>
public sealed class BackendProfileSummary
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>The ports a probe tries on 127.0.0.1; empty for the generic profile (manual add only).</summary>
    public List<int> Ports { get; set; } = new();

    /// <summary>A <see cref="BackendAuthKinds"/> value.</summary>
    public string Auth { get; set; } = BackendAuthKinds.None;
    public bool Embeddings { get; init; }
    public string? Notes { get; init; }

    /// <summary>True for a gateway app (for example Open WebUI) that may forward requests to online services.</summary>
    public bool Gateway { get; init; }
}

/// <summary>Answer of music.results_info (what is held) and music.clear_results (what was deleted).</summary>
public sealed class MusicResultsInfo
{
    public int Files { get; set; }
    public long Bytes { get; set; }
}

/// <summary>Answer of backends.probe.</summary>
public sealed class BackendProbeListing
{
    public List<BackendProbeResult> Results { get; set; } = new();
}

/// <summary>What answered on one known port. Found only when the answer matched the app's fingerprint.</summary>
public sealed class BackendProbeResult
{
    public string ProfileId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    public bool Found { get; init; }

    /// <summary>A <see cref="BackendStatuses"/> value: running, needs_key, not_running or error.</summary>
    public string Status { get; set; } = BackendStatuses.NotRunning;
    public string? Version { get; init; }
    public int? ModelCount { get; init; }

    /// <summary>A saved backend already uses this address.</summary>
    public bool AlreadyAdded { get; init; }
}

/// <summary>Payload of backends.add. Address defaults to the profile's first port on 127.0.0.1.</summary>
public sealed class BackendAddCommand
{
    public string ProfileId { get; set; } = "";
    public string? Name { get; set; }
    public string? Address { get; set; }

    /// <summary>Optional API key. Stored with DPAPI and never sent back.</summary>
    public string? Key { get; set; }

    /// <summary>Never prints the key.</summary>
    public override string ToString() =>
        $"BackendAddCommand {{ ProfileId = {ProfileId}, Address = {Address}, Key = {(string.IsNullOrEmpty(Key) ? "none" : "[redacted]")} }}";
}

/// <summary>Payload of backends.remove and backends.refresh.</summary>
public sealed class BackendIdCommand
{
    public string? Id { get; set; }
}

/// <summary>Payload of backends.set_enabled: one backend, or the main switch when <see cref="Id"/> is null.</summary>
public sealed class BackendEnableCommand
{
    public string? Id { get; set; }
    public bool Enabled { get; set; }
}

/// <summary>Payload of backends.set_fallback: whether jobs targeting an offline remote backend fall back to this PC.</summary>
public sealed class BackendFallbackCommand
{
    public bool Enabled { get; set; }
}

/// <summary>Payload of backends.set_key. A null or empty key removes the saved one.</summary>
public sealed class BackendKeyCommand
{
    public string Id { get; set; } = "";
    public string? Key { get; set; }

    /// <summary>Never prints the key.</summary>
    public override string ToString() => $"BackendKeyCommand {{ Id = {Id}, Key = [redacted] }}";
}

/// <summary>Payload of backends.set_model_flags. A null field keeps its value.</summary>
public sealed class BackendModelFlagsCommand
{
    public string Id { get; set; } = "";

    /// <summary>The model's raw id in that app (<see cref="BackendModelSummary.RawId"/>).</summary>
    public string Model { get; set; } = "";
    public bool? Hidden { get; set; }
    public bool? Tools { get; set; }
    public bool? JsonSchema { get; set; }
    public bool? Vision { get; set; }
    public bool? Reasoning { get; set; }
    public bool? Embeddings { get; set; }
}

public sealed class CatalogueModelSummary
{
    public string Id { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Kind { get; set; } = ModelKinds.Chat;
    public string Engine { get; set; } = EngineKinds.LlamaServer;
    public long SizeBytes { get; init; }
    public double Quality { get; init; }
    public bool Recommended { get; init; }
    public bool Installed { get; init; }
    public bool Active { get; init; }
    public bool FitsThisPc { get; init; }

    /// <summary><see cref="FitLevels"/> value for this model on this PC; null from an older host.</summary>
    public string? FitsThisPcLevel { get; init; }

    /// <summary><see cref="FitReasons"/> code for <see cref="FitsThisPcLevel"/>; null when it fits.</summary>
    public string? FitsThisPcReason { get; init; }

    /// <summary>True when fitting this model on a unified-memory GPU spills into shared system memory.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool UsesSharedMemory { get; init; }

    /// <summary>Bytes that would spill into shared system memory on a unified-memory GPU when loaded; 0 when none.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long SharedSpillBytes { get; init; }

    /// <summary>Use-case category id (see ModelCategories). Null from an older host: the window derives it from the kind.</summary>
    public string? Category { get; init; }

    /// <summary>True when the host has no engine for this model yet. It is listed but cannot be downloaded.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ComingSoon { get; init; }

    /// <summary>Minimum graphics memory in GB (with CPU offload) for models that need a graphics card, or null.</summary>
    public double? MinVramGb { get; init; }

    /// <summary>Recommended graphics memory in GB, or null.</summary>
    public double? RecommendedVramGb { get; init; }

    /// <summary>True when the host found this model already on the PC (a file added in place) instead of downloading it.</summary>
    public bool ExistingCopy { get; init; }

    /// <summary>True for a model file the user added ("Add your own model"). The host holds its own copy; the memory fit is not estimated.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool UserAdded { get; init; }

    /// <summary>Download state when not finished: "downloading", "queued", "paused", "cancelled", "failed", or null when there is no partial download.</summary>
    public string? DownloadState { get; init; }

    /// <summary>0-based queue position for active/queued downloads, or null when not in the active queue.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? QueuePosition { get; init; }

    /// <summary>Last error message for a failed download, or null.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DownloadError { get; init; }

    /// <summary>Current transfer speed in bytes/sec while downloading, or null.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? SpeedBytesPerSecond { get; init; }

    /// <summary>Estimated remaining time in seconds while downloading, or null.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? EtaSeconds { get; init; }

    /// <summary>Bytes already on disk for an unfinished download (resume continues from here).</summary>
    public long BytesDone { get; init; }

    /// <summary>Plain-language reason from the recommender.</summary>
    public string? Reason { get; init; }

    /// <summary>
    /// Null for the current models folder. Set for a model left in an earlier models folder after a folder change:
    /// it can only be removed (send this folder with models.remove), not used or downloaded.
    /// </summary>
    public string? StoreFolder { get; init; }

    /// <summary>Full path of the model's main file on this PC, for "Show in folder"; null when nothing is on disk.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FilePath { get; init; }

    /// <summary>When the model was last loaded by the host (UTC), or null when never or not tracked.</summary>
    public DateTimeOffset? LastUsedAt { get; init; }

    /// <summary>True after a check found a file that does not match the model list. Nothing was deleted.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Damaged { get; init; }

    /// <summary>Why the check marked it damaged, or null.</summary>
    public string? DamagedReason { get; init; }

    /// <summary>One sentence on what the model is good at (model list advice), or null.</summary>
    public string? AdviceSummary { get; init; }

    /// <summary>Short tasks it suits (model list advice).</summary>
    public List<string>? GoodFor { get; init; }

    /// <summary>Short honest limits (model list advice).</summary>
    public List<string>? Caveats { get; init; }

    /// <summary>Rough hardware guidance (model list advice), or null.</summary>
    public string? AdviceHardware { get; init; }

    /// <summary>Memory (RAM plus graphics memory) the model needs on this PC according to the planner, or 0 when unknown.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long MemoryNeededBytes { get; init; }

    public string? LicenceName { get; init; }
    public string? LicenceUrl { get; init; }

    /// <summary>Source app id (<see cref="DiscoverySources"/>) for models found in place on this PC.</summary>
    public string? SourceApp { get; init; }

    /// <summary>True when a registered external model file is no longer present on disk.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Missing { get; init; }

    /// <summary>Reason code (<see cref="DiscoveryUnsupportedReasons"/>) when a discovered model format is not supported.</summary>
    public string? UnsupportedReason { get; init; }
    /// <summary>True when the licence permits commercial use (required for Store builds). Defaults to true for legacy hosts.</summary>
    public bool CommercialOk { get; set; } = true; // set, not init: generated readers would reset an init default

    /// <summary>Base-model family targeted by a LoRA entry (e.g. sdxl, qwen-image, wan2.1, wan2.2), or null.</summary>
    public string? BaseModelFamily { get; init; }

    /// <summary>True for read-only in-place discovered files (e.g. LoRAs in ComfyUI/watched folders) that the host never copies or deletes.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ReadOnlyDiscovery { get; init; }

    /// <summary>Total part count for split GGUF models (for example 3 for *-00001-of-00003.gguf), or 0/1 for single-file models.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int SplitPartCount { get; init; }

    /// <summary>1-based missing part numbers when a split GGUF model is incomplete (for example [3] of 3).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<int>? MissingParts { get; init; }
}

public sealed class ModelListing
{
    public List<CatalogueModelSummary> Models { get; set; } = new();

    /// <summary>Folder the host keeps its models in.</summary>
    public string? ModelsFolder { get; init; }

    /// <summary>Free bytes on the drive of <see cref="ModelsFolder"/>.</summary>
    public long FreeBytes { get; init; }

    /// <summary>Disk space the installed and partial models use in the current models folder.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long ModelsBytes { get; init; }

    /// <summary>Disk space used by linked (external/in-place) models outside the host's downloaded store.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long LinkedModelsBytes { get; init; }

    /// <summary>Catalogue id of the recommended upgrade over the active chat model, or null.</summary>
    public string? UpgradeModelId { get; init; }

    /// <summary>
    /// False when no trusted, signed model list could be loaded: only installed models are listed. True when the
    /// field is missing (an older host), so the window never shows a false "list unavailable".
    /// </summary>
    public bool CatalogueAvailable { get; set; } = true; // set, not init: generated readers would reset an init default

    /// <summary>Number of split-GGUF sets registered as separate/incomplete orphan records in store.json.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int OrphanSplitCount { get; set; }
}

public sealed class DownloadCommand
{
    public string CatalogueId { get; set; } = "";

    /// <summary>For downloads.cancel: true (or null) deletes the partial file; false stops the download and keeps the partial file.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? DeletePartial { get; set; }
}

public sealed class ReorderDownloadCommand
{
    public string CatalogueId { get; set; } = "";
    public int TargetIndex { get; set; }
}

public sealed class RemoveModelCommand
{
    public string CatalogueId { get; set; } = "";

    /// <summary>Earlier models folder to remove from (a listing's store_folder); null for the current folder.</summary>
    public string? StoreFolder { get; init; }

    /// <summary>
    /// When the removed model is in use: the installed model of the same kind to switch to first. Null: the host goes
    /// to "no model" for that kind. Ignored when the model is not in use.
    /// </summary>
    public string? SwitchToId { get; init; }

    /// <summary>
    /// The user confirmed removing a model a file check marked damaged. Only then does the store skip its size and
    /// file-ID checks (a truncated file still gets removed); all other store checks stay. Ignored for a model that is not marked damaged.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RemoveDamaged { get; init; }
}

/// <summary>Payload of models.verify.</summary>
public sealed class VerifyModelCommand
{
    public string CatalogueId { get; set; } = "";
}

/// <summary>Payload of models.import: the full path(s) of .gguf file(s) on this PC.</summary>
public sealed class ImportModelCommand
{
    public string Path { get; set; } = "";

    /// <summary>Optional multi-file selection (for example multiple shards of a split GGUF).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Paths { get; set; }

    /// <summary>When true and linking in place, registers an incomplete split set so missing parts can be shown and located.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AllowIncomplete { get; set; }

    /// <summary>
    /// False (default): register the external file in place without copying bytes.
    /// True: explicitly copy the GGUF file into the host's own models folder.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CopyIntoStore { get; set; }
}

/// <summary>Payload of models.relink: updates the file path(s) of a missing linked model in place.</summary>
public sealed class RelinkModelCommand
{
    public string CatalogueId { get; set; } = "";
    public string Path { get; set; } = "";

    /// <summary>Optional multi-file or folder selection when relinking or locating missing split parts.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Paths { get; set; }
}

/// <summary>Payload of store.move: the folder that will hold the host's own "Portal AI Host Models" subfolder.</summary>
public sealed class MoveStoreCommand
{
    public string ParentFolder { get; set; } = "";
}

/// <summary>Answer to store.open_folder: the path only. The window opens it in Explorer itself.</summary>
public sealed class StoreFolderInfo
{
    public string Path { get; init; } = "";
}

/// <summary>One thing "Free up space" could remove.</summary>
public sealed class CleanupItemInfo
{
    /// <summary>Opaque; sent back unchanged in <see cref="CleanupCommand"/>.</summary>
    public string Id { get; init; } = "";

    /// <summary><see cref="CleanupKinds"/> value.</summary>
    public string Kind { get; init; } = CleanupKinds.Partial;

    public string Label { get; init; } = "";
    public string? Detail { get; init; }
    public long Bytes { get; init; }
    public int FileCount { get; init; }
}

/// <summary>Group names of <see cref="CleanupItemInfo.Kind"/>.</summary>
public static class CleanupKinds
{
    /// <summary>An unfinished download nothing is resuming (older than the keep-for-resume age).</summary>
    public const string Partial = "partial";

    /// <summary>Old copies left in the earlier folder after a move, whose new copies are recorded as checked.</summary>
    public const string OldCopies = "old_copies";

    /// <summary>A model a check found damaged.</summary>
    public const string Damaged = "damaged";
}

/// <summary>Answer to store.cleanup_scan.</summary>
public sealed class CleanupScan
{
    public List<CleanupItemInfo> Items { get; init; } = new();
    public long TotalBytes { get; init; }

    /// <summary>Why nothing can be cleaned right now (a move, check or download is running); null otherwise.</summary>
    public string? BusyReason { get; init; }
}

/// <summary>Payload of store.cleanup: the ids from the scan the user ticked.</summary>
public sealed class CleanupCommand
{
    public List<string> ItemIds { get; set; } = new();
}

/// <summary>An item the clean left in place, with the plain-language reason.</summary>
public sealed class CleanupSkipped
{
    public string Label { get; init; } = "";
    public string Reason { get; init; } = "";
}

/// <summary>Answer to store.cleanup.</summary>
public sealed class CleanupResult
{
    public long FreedBytes { get; init; }
    public List<string> Removed { get; init; } = new();
    public List<CleanupSkipped> Skipped { get; init; } = new();
}

/// <summary>Answer to models.group_splits.</summary>
public sealed class GroupSplitModelsResult
{
    public int GroupedModelsCount { get; init; }
    public int RemovedDuplicateRecordsCount { get; init; }
}

/// <summary>Operation names of <see cref="StoreProgressEvent"/>.</summary>
public static class StoreOperations
{
    public const string Move = "move";
    public const string Verify = "verify";
    public const string Cleanup = "cleanup";

    /// <summary>"Add your own model": copying a GGUF file into the store. The finished event carries the new model id in CatalogueId.</summary>
    public const string Import = "import";
}

/// <summary>State names of <see cref="StoreProgressEvent"/>.</summary>
public static class StoreStates
{
    public const string Running = "running";

    /// <summary>Move only: the copies verified and the host switched; the old copies are being removed.</summary>
    public const string RemovingOld = "removing_old";
    public const string Done = "done";
    public const string Failed = "failed";
    public const string Cancelled = "cancelled";

    /// <summary>Verify only: a file does not match the model list. Nothing was deleted.</summary>
    public const string Damaged = "damaged";
}

/// <summary>Progress of a move or a check (event.store_progress).</summary>
public sealed class StoreProgressEvent
{
    /// <summary><see cref="StoreOperations"/> value.</summary>
    public string Operation { get; set; } = StoreOperations.Move;

    /// <summary><see cref="StoreStates"/> value.</summary>
    public string State { get; set; } = StoreStates.Running;

    /// <summary>Model being checked (verify only).</summary>
    public string? CatalogueId { get; init; }

    /// <summary>0 to 1.</summary>
    public double Fraction { get; init; }

    public long BytesDone { get; init; }
    public long BytesTotal { get; init; }

    /// <summary>Plain-language result or reason.</summary>
    public string? Message { get; init; }

    /// <summary>Move, done: old copies that were left in place because they did not pass the checks.</summary>
    public List<string>? LeftBehind { get; init; }
}

/// <summary>Answer to settings.set.</summary>
public sealed class SettingsSaved
{
    /// <summary>True when the models folder changed. Models already downloaded are not moved or deleted.</summary>
    public bool ModelsFolderChanged { get; init; }

    /// <summary>True when some saved values only apply after the host restarts.</summary>
    public bool AppliesAtRestart { get; init; }

    /// <summary>Plain-language note for the window, for example where the old models stay.</summary>
    public string? Note { get; init; }

    /// <summary>
    /// Set when the new models folder was refused (missing, FAT32, inside the current models folder). The other
    /// settings were saved; the models folder stayed as it was.
    /// </summary>
    public string? FolderRefused { get; init; }

    /// <summary>Set when the new performance limits made the host reload or unload a model.</summary>
    public PerformanceReloadInfo? PerformanceReloaded { get; set; }
}

/// <summary>Which engines the host restarted (<see cref="Reloaded"/>) or stopped (<see cref="Unloaded"/>, no longer fits) after a limit change.</summary>
public sealed class PerformanceReloadInfo
{
    public List<string> Reloaded { get; set; } = new();
    public List<string> Unloaded { get; set; } = new();
}

/// <summary>Start-with-Windows states (Windows StartupTask). The window reads and changes these itself.</summary>
public static class StartupStates
{
    public const string Enabled = "enabled";
    public const string Disabled = "disabled";
    public const string DisabledByUser = "disabled_by_user";
    public const string DisabledByPolicy = "disabled_by_policy";
    public const string EnabledByPolicy = "enabled_by_policy";
    /// <summary>Not a packaged install (for example a development run): start with Windows cannot be set.</summary>
    public const string Unavailable = "unavailable";
}

public sealed class ActivateModelCommand
{
    public string CatalogueId { get; set; } = "";
}

public sealed class DownloadProgressEvent
{
    public string CatalogueId { get; set; } = "";

    /// <summary>queued, downloading, paused, verifying, done, failed, cancelled.</summary>
    public string State { get; set; } = "queued";

    public long BytesDone { get; init; }
    public long BytesTotal { get; init; }
    public double? EtaSeconds { get; init; }
    public double? SpeedBytesPerSecond { get; init; }
    public int? QueuePosition { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool PartialKept { get; init; }
    public string? Message { get; init; }
}

public sealed class EngineStateEvent
{
    public string Kind { get; set; } = ModelKinds.Chat;

    /// <summary>stopped, starting, loading, ready, stopping, failed.</summary>
    public string State { get; set; } = "stopped";

    public double? Progress { get; init; }
    public string? Message { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? BytesRead { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? BytesTotal { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool TeardownStalled { get; init; }
}

public sealed class HostSettings
{
    /// <summary>
    /// <c>server</c> (default) or <c>client</c> (docs/client-mode-v1.md section 1.1). Owned by the host: it changes only
    /// through client.setmode, and the value sent with settings.set is ignored.
    /// </summary>
    public string Mode { get; set; } = HostModes.Server;

    /// <summary>
    /// <c>none</c> or <c>local</c>; null until the user picks (reads as <c>none</c>). Owned by the host: it changes only
    /// through client.setfallback, and the value sent with settings.set is ignored.
    /// </summary>
    public string? ClientFallback { get; set; }

    /// <summary>The one-time unreachable prompt was shown, or a fallback was chosen. Host-owned.</summary>
    public bool FallbackPromptShown { get; set; }

    /// <summary><c>auto</c> (default) or <c>manual</c>. Owned by the host: it changes only through client.setrelaymode.</summary>
    public string RelayMode { get; set; } = RelayModes.Auto;

    public bool StartWithWindows { get; init; }

    /// <summary>auto, gpu or cpu.</summary>
    public string Backend { get; set; } = "auto";

    /// <summary>Override for the chat engine: auto, cuda, vulkan or cpu. A choice that cannot load falls back; this value is never rewritten.</summary>
    public string ChatBackend { get; set; } = "auto";

    /// <summary>Override for the image and video engine: auto, cuda, vulkan or cpu.</summary>
    public string GenerationBackend { get; set; } = "auto";

    /// <summary>Folder chosen for models; the host keeps them in its own "Portal AI Host Models" subfolder there.</summary>
    public string? ModelsFolder { get; set; }

    /// <summary>
    /// Earlier models folders (store folders) kept after a folder change, so their models stay listed and can be
    /// removed. Owned by the host: the value sent with settings.set is ignored.
    /// </summary>
    public List<string>? PreviousStoreFolders { get; set; }

    /// <summary>Older memory share. Kept so settings from earlier versions still read; <see cref="MemoryLimitBytes"/> replaces it.</summary>
    public int MaxMemoryPercent { get; set; } = 80;

    /// <summary>Performance preset: quiet, balanced, fast or custom (performance-and-tuning section 2).</summary>
    public string Preset { get; set; } = PerformancePresets.Balanced;

    /// <summary>Most memory the AI may use. Null: derived from <see cref="MaxMemoryPercent"/> (first read saves it).</summary>
    public long? MemoryLimitBytes { get; set; }

    /// <summary>Memory always left free for other programs. Null: 4 GB, or 8 GB on PCs with 32 GB or more.</summary>
    public long? KeepFreeBytes { get; set; }

    /// <summary>auto, gpu or cpu. When auto, the older <see cref="Backend"/> still applies.</summary>
    public string Compute { get; set; } = "auto";

    /// <summary>Most graphics memory the AI may use. Null: all of the card minus 0.5 GB.</summary>
    public long? GpuMemoryLimitBytes { get; set; }

    /// <summary>
    /// GPU residency budget in percent of GPU-visible memory (25 to 90). Null: not chosen; the budget then reads as the
    /// share <see cref="GpuMemoryLimitBytes"/> gives, or 70, for display only. Set through memory.set_budget_percent, which
    /// also updates <see cref="GpuMemoryLimitBytes"/> to the derived bytes.
    /// </summary>
    public int? GpuMemoryBudgetPercent { get; set; }

    /// <summary>
    /// "Let apps download models automatically" (docs/specs/model-negotiation.md 4.2). Off by default: an app's
    /// negotiation then answers needs-download and nothing downloads until the user says yes in the app. Licences that
    /// must be accepted are never accepted automatically, whatever this says.
    /// </summary>
    public bool AutoDownloadModels { get; set; }

    /// <summary>Free space kept on the models drive when an app asks for a download (default 50 GB). Models are never deleted to make room.</summary>
    public long MinFreeDiskBytes { get; set; } = NegotiationDefaults.MinFreeDiskBytes; // set, not init: generated readers would reset an init default

    /// <summary>Largest automatic download, or null for no cap beyond the free-space reserve.</summary>
    public long? MaxAutoDownloadBytes { get; set; }

    /// <summary>Processor cores for generation. Null: logical cores minus 2 (minimum 1).</summary>
    public int? CpuThreads { get; set; }

    /// <summary>low (below normal) or normal.</summary>
    public string Priority { get; set; } = PerformancePriorities.Low;

    /// <summary>Most of the processor the AI may use, 20 to 100 (100 is no limit).</summary>
    public int CpuCeilingPercent { get; set; } = 100;

    /// <summary>When the host eases off: any of fullscreen, gpu_busy, battery, app_busy.</summary>
    public List<string> EaseOff { get; set; } = [.. EaseOffReasons.Defaults];

    /// <summary>Pause background batch jobs while the PC runs on battery power.</summary>
    public bool BatchPauseOnBattery { get; set; } = true;

    /// <summary>Pause background batch jobs while a game or heavy GPU workload is active.</summary>
    public bool BatchPauseWhenGpuBusy { get; set; } = true;

    /// <summary>Run background batch jobs only inside the overnight quiet window.</summary>
    public bool BatchOvernightOnly { get; set; }

    /// <summary>Local hour (0-23) when the overnight batch window starts.</summary>
    public int BatchOvernightStartHour { get; set; } = 22;

    /// <summary>Local hour (0-23) when the overnight batch window ends.</summary>
    public int BatchOvernightEndHour { get; set; } = 7;

    /// <summary>
    /// While a game or another full-screen program runs (seen for 5 seconds, gone for 10), hold queued video jobs and pause
    /// running video upscales at their next segment. Chat and embeddings are never affected. Off by default.
    /// </summary>
    public bool PauseMediaJobsWhileGaming { get; set; }

    public bool PreventSleepWhileDownloading { get; set; } = true;

    /// <summary>Send scrubbed crash reports. On unless the user turns it off; the host follows the window's choice.</summary>
    public bool SendCrashReports { get; set; } = true;
    public long? BandwidthCapBytesPerSecond { get; init; }

    /// <summary>
    /// Notification kinds the user turned off (<see cref="NotificationKinds"/>). Null or empty: every kind is on.
    /// Unknown names are ignored, so a kind added later starts on.
    /// </summary>
    public List<string>? MutedNotifications { get; set; }

    /// <summary>Other devices on the home network (remote.enabled, remote.port).</summary>
    public RemoteSettings Remote { get; set; } = new();

    /// <summary>Default MP4 / video encoding settings (encoder, codec, preset, rate mode, quality/bitrate).</summary>
    public MediaEncodePreferences Media { get; set; } = new();

    /// <summary>Per model kind: keep loaded and idle timeout.</summary>
    public Dictionary<string, KindSettings> Kinds { get; set; } = new();

    /// <summary>Extra user-chosen folders watched for in-place model discovery (Settings &gt; Models &gt; Other model folders).</summary>
    public List<string>? WatchedModelFolders { get; set; }

    /// <summary>Explicit per-slot context override chosen in Settings; null uses safe auto defaults (32k, 64k max).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ContextTokensOverride { get; set; }

    /// <summary>Explicit parallel slots override chosen in Settings; null uses safe auto defaults (1, or 2 with >=20% spare).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ParallelSlotsOverride { get; set; }

    /// <summary>Explicit user opt-in allowing models to spill into shared host memory. Off by default.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AllowSharedMemorySpill { get; set; }

    /// <summary>Catalogue or model ids for which the user explicitly clicked "Load anyway" to allow shared-memory spill.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? SharedMemoryOptInModels { get; set; }

    /// <summary>Default measured UMA shared-memory generation slowdown factor (partial layer spill vs all-in-DEVICE_LOCAL).</summary>
    public const double DefaultUmaSpillSlowdownFactor = 1.89;

    /// <summary>Measured UMA shared-memory slowdown factor override (heap1 tok/s divided by partial-spill tok/s), or null to use <see cref="DefaultUmaSpillSlowdownFactor"/> (1.89x).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? UmaSpillSlowdownFactor { get; set; }

    /// <summary>Capability-gated llama-server engine feature toggles (null uses defaults).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public LlamaFeatureSettings? Llama { get; set; }
}

/// <summary>User toggles for capability-gated llama-server features (vision mmproj, tools/grammar, embeddings/rerank, router, speculative decoding).</summary>
public sealed class LlamaFeatureSettings
{
    /// <summary>Attach companion multimodal vision projector (--mmproj) for vision models.</summary>
    public bool VisionProjector { get; set; } = true;

    /// <summary>Enable Jinja tool calling and JSON schema / GBNF grammar constrained output (--jinja, --grammar).</summary>
    public bool ToolCallingAndGrammar { get; set; } = true;

    /// <summary>Enable embeddings and rerank endpoints (--embeddings, --reranking / /v1/embeddings &amp; /v1/rerank).</summary>
    public bool EmbeddingsAndRerank { get; set; } = true;

    /// <summary>Enable multi-model router mode (--models-dir, --models-max).</summary>
    public bool RouterMode { get; set; }

    /// <summary>Maximum simultaneous models in router mode (--models-max).</summary>
    public int RouterMaxModels { get; set; } = 2;

    /// <summary>Enable speculative decoding with a draft model (--model-draft / -md).</summary>
    public bool SpeculativeDecoding { get; set; }

    /// <summary>Optional installed chat model id used as draft model, or null to auto-pick.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DraftModelId { get; set; }
}

/// <summary>Kinds of Windows notification the host can raise while its window is closed (<see cref="HostSettings.MutedNotifications"/>).</summary>
public static class NotificationKinds
{
    /// <summary>A model download finished or failed.</summary>
    public const string Downloads = "downloads";

    /// <summary>A new app is asking to use the host.</summary>
    public const string Approvals = "approvals";

    /// <summary>The engine stopped and could not restart, or the health check turned to fail.</summary>
    public const string Problems = "problems";

    /// <summary>A new device paired, or a device connected through the relay from away.</summary>
    public const string Devices = "devices";

    public static readonly string[] All = [Downloads, Approvals, Problems, Devices];
}

/// <summary>Values of <see cref="HostSettings.Preset"/>.</summary>
public static class PerformancePresets
{
    public const string Quiet = "quiet";
    public const string Balanced = "balanced";
    public const string Fast = "fast";
    public const string Custom = "custom";
}

/// <summary>Values of <see cref="HostSettings.Priority"/>.</summary>
public static class PerformancePriorities
{
    public const string Low = "low";
    public const string Normal = "normal";
}

/// <summary>Reasons the host eases off (performance-and-tuning section 2).</summary>
public static class EaseOffReasons
{
    public const string Fullscreen = "fullscreen";
    public const string GpuBusy = "gpu_busy";
    public const string Battery = "battery";
    public const string AppBusy = "app_busy";

    /// <summary>The flags that are on by default.</summary>
    public static readonly string[] Defaults = [Fullscreen, Battery, AppBusy];

    /// <summary>Every known flag, in the order they are shown.</summary>
    public static readonly string[] All = [Fullscreen, GpuBusy, Battery, AppBusy];

    /// <summary>Keeps only known flags, once each, in the shown order. Null (never saved) gives the defaults.</summary>
    public static List<string> Normalize(IEnumerable<string>? flags)
    {
        if (flags is null)
        {
            return [.. Defaults];
        }

        var wanted = new HashSet<string>(flags.Select(f => f?.Trim().ToLowerInvariant() ?? ""), StringComparer.Ordinal);
        return [.. All.Where(wanted.Contains)];
    }
}

/// <summary>Values fit in <see cref="PerformanceInfo.Fit"/> (performance-and-tuning section 3).</summary>
public static class PerformanceFits
{
    public const string FitsFully = "fits_fully";
    public const string FitsPartial = "fits_partial";
    public const string CpuOnly = "cpu_only";
    public const string NeedsSmallerModel = "needs_smaller_model";
    public const string TooBig = "too_big";
}

public sealed class KindSettings
{
    public bool KeepLoaded { get; init; }
    public int IdleUnloadSeconds { get; set; } = 600;
}

/// <summary>"Try it" request: a chat request the window sends through the host's own pipeline.</summary>
public sealed class TryItRequest
{
    public ChatCompletionRequest Request { get; set; } = new();

    /// <summary>Chosen by the window; the chunk pushes of this run carry it so a window ignores other runs.</summary>
    public string? RunId { get; set; }
}

/// <summary>A piece of the reply (event.tryit_chunk). Pieces of one run arrive in order and none are dropped.</summary>
public sealed class TryItChunkEvent
{
    public string RunId { get; set; } = "";

    /// <summary>1, 2, 3 ... per run, so the window can tell when it has every piece (the final answer can overtake the last pushes).</summary>
    public int Seq { get; set; }

    /// <summary>Answer text, or null.</summary>
    public string? Content { get; set; }

    /// <summary>Thinking text, or null.</summary>
    public string? Reasoning { get; set; }
}

/// <summary>Result of a streaming "Try it" run (answer to tryit.stream). Counts and timing only, never text.</summary>
public sealed class TryItDone
{
    public string RunId { get; set; } = "";

    /// <summary>True when the run was stopped before the model finished; the numbers are then for what ran.</summary>
    public bool Cancelled { get; set; }

    /// <summary>Why the model stopped (stop, length), or null.</summary>
    public string? FinishReason { get; set; }

    /// <summary>Milliseconds from the start of generation (after waiting in the queue and loading) to the first piece, or null if none came.</summary>
    public long? FirstTokenMs { get; set; }

    /// <summary>Milliseconds from the start of generation to the end.</summary>
    public long TotalMs { get; set; }

    /// <summary>Milliseconds spent waiting in the queue and loading the model before generation began.</summary>
    public long WaitMs { get; set; }

    public long Tokens { get; set; }

    /// <summary>How many chunk pushes this run sent; the window waits for that many before it shows the numbers.</summary>
    public int Chunks { get; set; }

    /// <summary>Tokens per second after the first piece, or null when too short to measure.</summary>
    public double? TokensPerSecond { get; set; }
}

/// <summary>Answer to status.get and payload of event.status_changed: the HTTP status plus host-only state.</summary>
public sealed class ControlStatus
{
    [JsonPropertyName("status")]
    public HostStatus Status { get; set; } = new();

    /// <summary>True after two unclean exits in a row: nothing is loaded automatically.</summary>
    [JsonPropertyName("safe_mode")]
    public bool SafeMode { get; init; }

    /// <summary>Unclean exits in a row before this start.</summary>
    [JsonPropertyName("unclean_exits")]
    public int UncleanExits { get; init; }

    [JsonPropertyName("base_url")]
    public string? BaseUrl { get; init; }

    /// <summary>Catalogue id of the recommended upgrade over the active chat model, or null.</summary>
    [JsonPropertyName("upgrade_model_id")]
    public string? UpgradeModelId { get; init; }

    /// <summary>True while the PC runs on battery (idle unload uses the shorter timeout).</summary>
    [JsonPropertyName("on_battery")]
    public bool OnBattery { get; init; }

    /// <summary>
    /// Plain-language reason the models folder could not be opened (for example a folder without the host's marker
    /// or a damaged store.json, both left untouched), or null. Downloads are off while this is set.
    /// </summary>
    [JsonPropertyName("store_problem")]
    public string? StoreProblem { get; init; }

    /// <summary>True when host settings could not be read and crash reporting fell back to off.</summary>
    [JsonPropertyName("settings_read_failed")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SettingsReadFailed { get; init; }
}

/// <summary>Payload of models.unload. Give <see cref="Slot"/> or <see cref="ModelId"/>; the slot wins when both are set.</summary>
public sealed class UnloadModelCommand
{
    public string? ModelId { get; init; }

    public string? Slot { get; init; }

    /// <summary>Unload even while requests run on it (they end with an error).</summary>
    public bool Force { get; init; }
}

/// <summary>Payload of memory.set_budget_percent.</summary>
public sealed class SetMemoryBudgetPercentCommand
{
    /// <summary>Wanted budget in percent; clamped to 25..90.</summary>
    public int Percent { get; init; }
}

/// <summary>Answer of memory.set_budget_percent.</summary>
public sealed class MemoryBudgetUpdatedResult
{
    /// <summary>The budget in force after clamping.</summary>
    public int Percent { get; init; }

    /// <summary>The budget in bytes (0 when the PC has no supported graphics card).</summary>
    public long BudgetBytes { get; init; }

    /// <summary>Models unloaded because they no longer fit the lower budget (least recently used first).</summary>
    public List<string> EvictedModelIds { get; init; } = [];
}

/// <summary>Payload of engine.load and engine.unload.</summary>
public sealed class EngineCommand
{
    /// <summary>Model kind; chat when missing.</summary>
    public string? Kind { get; init; }
}

/// <summary>One app's activity today. Counts and times only, never content.</summary>
public sealed class AppActivity
{
    public string AppId { get; set; } = "";
    public string AppName { get; set; } = "";
    public int Requests { get; init; }
    public DateTimeOffset? LastSeen { get; init; }
    public long Tokens { get; init; }

    /// <summary>Requests of this app running right now.</summary>
    public int Running { get; init; }
}

/// <summary>Answer to activity.get. Reset at local midnight; not saved.</summary>
public sealed class ActivityReport
{
    public List<AppActivity> Apps { get; set; } = new();
}

/// <summary>Answer to <see cref="ControlTypes.GetEventsFeed"/>. Titles and GPU pause state only; never prompts or content.</summary>
public sealed class EventsFeedReport
{
    [JsonPropertyName("paused_for_gpu")]
    public bool PausedForGpu { get; set; }

    [JsonPropertyName("titles")]
    public List<string> Titles { get; set; } = new();
}

/// <summary>Where the tray icon was clicked, in screen pixels.</summary>
public sealed class TrayPopupEvent
{
    public int X { get; init; }
    public int Y { get; init; }
}

/// <summary>State names of <see cref="EngineFlavourInfo"/> and <see cref="EngineDownloadEvent"/>.</summary>
public static class EngineFlavourStates
{
    public const string Available = "available";
    public const string Downloading = "downloading";
    public const string Installed = "installed";

    /// <summary>Windows stops it from loading here (Smart App Control). <see cref="EngineFlavourInfo.Reason"/> says why.</summary>
    public const string Blocked = "blocked";

    /// <summary>Listed but not downloadable yet (the release is not published).</summary>
    public const string Unavailable = "unavailable";
    public const string Failed = "failed";
}

/// <summary>One engine download in the Engine downloads list.</summary>
public sealed class EngineFlavourInfo
{
    public string Id { get; init; } = "";

    /// <summary>Engine family: llama, sdcpp, cudart, upscale.</summary>
    public string Engine { get; init; } = "";

    /// <summary>Size of the download in bytes.</summary>
    public long Size { get; init; }

    /// <summary><see cref="EngineFlavourStates"/> value.</summary>
    public string State { get; init; } = EngineFlavourStates.Available;

    /// <summary>Plain-language reason for the blocked and unavailable states.</summary>
    public string? Reason { get; init; }

    /// <summary>Other engine downloads this one needs.</summary>
    public List<string> Requires { get; init; } = [];
}

/// <summary>Answer to engines.list.</summary>
public sealed class EngineListing
{
    public List<EngineFlavourInfo> Engines { get; init; } = [];

    /// <summary>The host's own engines folder.</summary>
    public string? Folder { get; init; }

    /// <summary>Fingerprint of the hardware the list was made for; it changes with the GPU or its driver.</summary>
    public string? Fingerprint { get; init; }

    /// <summary>True when an NVIDIA card is present.</summary>
    public bool NvidiaFound { get; init; }

    /// <summary>Id of the faster NVIDIA engine that is ready to download here, or null when there is none to suggest.</summary>
    public string? SuggestedEngine { get; init; }
}

/// <summary>Payload of engines.download.</summary>
public sealed class DownloadEngineCommand
{
    public string Id { get; set; } = "";
}

/// <summary>Progress of an engine download (event.engine_download).</summary>
public sealed class EngineDownloadEvent
{
    public string Id { get; init; } = "";

    /// <summary><see cref="EngineFlavourStates"/> value.</summary>
    public string State { get; init; } = EngineFlavourStates.Downloading;

    /// <summary>checking, downloading, verifying or extracting while downloading.</summary>
    public string? Step { get; init; }
    public long BytesDone { get; init; }
    public long BytesTotal { get; init; }
    public string? Message { get; init; }
}

// ---- ComfyUI generation backend -------------------------------------------------------------------------------

public sealed class ComfyUiWorkflowMappingDto
{
    public string? PromptNodeId { get; set; }
    public string? NegativeNodeId { get; set; }
    public string? SeedNodeId { get; set; }
    public string? SizeNodeId { get; set; }
    public string? StepsNodeId { get; set; }
    public string? InputImageNodeId { get; set; }
}

public sealed class ComfyUiWorkflowSummary
{
    public string Id { get; init; } = "";
    public string ModelId { get; init; } = "";
    public string Name { get; init; } = "";
    public string Kind { get; init; } = "image";
    public ComfyUiWorkflowMappingDto Mapping { get; init; } = new();
}

public sealed class ComfyUiConfig
{
    public bool Enabled { get; init; }
    public string Url { get; init; } = "http://127.0.0.1:8188";
    public string Status { get; init; } = BackendStatuses.Unknown;
    public List<ComfyUiWorkflowSummary> Workflows { get; init; } = [];
}

public sealed class ComfyUiSaveCommand
{
    public bool Enabled { get; set; }
    public string Url { get; set; } = "http://127.0.0.1:8188";
}

public sealed class ComfyUiTestCommand
{
    public string? Url { get; set; }
}

public sealed class ComfyUiTestResult
{
    public bool Reachable { get; init; }
    public string Status { get; init; } = BackendStatuses.Unknown;
    public string? Message { get; init; }
}

public sealed class ComfyUiImportCommand
{
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "image";
    public string WorkflowJson { get; set; } = "";
    public ComfyUiWorkflowMappingDto? Mapping { get; set; }
}

public sealed class ComfyUiRemoveCommand
{
    public string Id { get; set; } = "";
}

// ---- Automatic1111 / Forge generation backend -----------------------------------------------------------------

public sealed class A1111ModelSummary
{
    public string Title { get; init; } = "";
    public string ModelName { get; init; } = "";
    public string EngineId { get; init; } = "";
}

public sealed class A1111Config
{
    public bool Enabled { get; init; }
    public string Url { get; init; } = "http://127.0.0.1:7860";
    public string Status { get; init; } = BackendStatuses.Unknown;
    public int ModelCount { get; init; }
    public bool IsRemote { get; init; }
    public List<A1111ModelSummary> Models { get; init; } = [];
}

public sealed class A1111SaveCommand
{
    public bool Enabled { get; set; }
    public string Url { get; set; } = "http://127.0.0.1:7860";
}

public sealed class A1111TestCommand
{
    public string? Url { get; set; }
}

public sealed class A1111TestResult
{
    public bool Reachable { get; init; }
    public string Status { get; init; } = BackendStatuses.Unknown;
    public int ModelCount { get; init; }
    public string? ErrorCode { get; init; }
    public string? Message { get; init; }
    public List<A1111ModelSummary> Models { get; init; } = [];
}

// ---- Model discovery -----------------------------------------------------------------------------------------

public sealed class DiscoveryScanCommand
{
    public bool DeepDriveScan { get; set; } = true;
    public string? Folder { get; set; }
}

public sealed class DiscoveryFolderCommand
{
    public string Path { get; set; } = "";
}

public sealed class DiscoveryProgressEvent
{
    /// <summary><see cref="StoreStates"/> value: running, done, cancelled, failed.</summary>
    public string State { get; set; } = StoreStates.Running;
    public double Fraction { get; init; }
    public int ScannedDirectories { get; init; }
    public int FoundCount { get; init; }
    public string? CurrentLocation { get; init; }
    public string? Message { get; init; }
}

public sealed class WatchedFoldersResult
{
    public List<string> Folders { get; init; } = [];
}

// ---- Paired Peer Host backends ---------------------------------------------------------------------------------

/// <summary>Payload of cloud_routing.set_policy: "local_first", "cloud_first" or "local_only".</summary>
public sealed class CloudRoutingPolicyCommand
{
    public string Policy { get; set; } = "local_first";
}

/// <summary>Payload of cloud_routing.set_cap: the monthly cap, above zero.</summary>
public sealed class CloudRoutingCapCommand
{
    public decimal MonthlyCap { get; set; }
}

/// <summary>One provider row of the Cloud accounts panel. Never carries a key.</summary>
public sealed class CloudRoutingProviderInfo
{
    public string ProviderId { get; set; } = "";
    public bool HasKey { get; set; }
    public decimal SpentThisMonth { get; set; }
}

/// <summary>The Cloud accounts panel: one state, one status line, one primary action, and which controls work now.</summary>
public sealed class CloudRoutingInfo
{
    public string Policy { get; set; } = "local_first";
    public decimal MonthlyCap { get; set; }
    public decimal SpentThisMonth { get; set; }
    /// <summary>ledger_unreadable, local_only, no_keys, prices_missing, paused, warning or ready.</summary>
    public string State { get; set; } = "no_keys";
    /// <summary>Why the cloud spend record cannot be read ("newer version", "damaged", "too large" or "locked"); null when it can.</summary>
    public string? LedgerProblem { get; set; }
    public string StatusLine { get; set; } = "";
    /// <summary>none, add_cloud_key, set_prices, raise_cap, change_policy, start_local_model or check_ledger_again.</summary>
    public string PrimaryAction { get; set; } = "none";
    public string PrimaryActionLabel { get; set; } = "";
    public string PrimaryActionTooltip { get; set; } = "";
    public bool PolicyPickerEnabled { get; set; }
    public bool CapEditorEnabled { get; set; }
    /// <summary>False when this host has no cloud connection, so the policy is saved but nothing can run in the cloud yet.</summary>
    public bool CloudConnected { get; set; }
    public List<CloudRoutingProviderInfo> Providers { get; set; } = new();
}

/// <summary>Paired Portal AI Host backends configured on this host (admin pipe only).</summary>
public sealed class PeerHostListing
{
    public bool FallbackToLocal { get; init; }
    public List<PeerHostSummary> Peers { get; set; } = new();
}

/// <summary>One paired Portal AI Host backend summary (never carries private keys or tokens).</summary>
public sealed class PeerHostSummary
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Address { get; init; } = "";
    public int Port { get; init; }
    public string DeviceId { get; init; } = "";
    public bool Enabled { get; init; }
    public bool Paired { get; init; }
    public bool HasToken { get; init; }
    public string Status { get; init; } = BackendStatuses.Unknown;
    public int? RttMs { get; init; }
    public DateTimeOffset? CheckedAt { get; init; }
    public string? Problem { get; init; }
    public bool SupportsChat { get; init; }
    public bool SupportsImage { get; init; }
    public bool SupportsVideo { get; init; }
    public bool SupportsSpeech { get; init; }
    public List<BackendModelSummary> Models { get; set; } = new();
}

/// <summary>Payload of peers.pair.</summary>
public sealed class PeerPairCommand
{
    public string? Link { get; set; }
    public string? Address { get; set; }
    public int? Port { get; set; }
    public string? Code { get; set; }
    public string? Name { get; set; }
    public string DeviceName { get; set; } = "Portal AI Host";
}

/// <summary>Payload of peers.remove and peers.test.</summary>
public sealed class PeerHostIdCommand
{
    public string Id { get; set; } = "";
}

/// <summary>Payload of peers.set_enabled.</summary>
public sealed class PeerHostEnableCommand
{
    public string Id { get; set; } = "";
    public bool Enabled { get; set; }
}

/// <summary>Localized labels for the tray right-click menu, sent by the window.</summary>
public sealed class TrayLabelsCommand
{
    public string? Open { get; init; }
    public string? LoadModel { get; init; }
    public string? UnloadModel { get; init; }
    public string? StopHost { get; init; }
    public string? Exit { get; init; }
}

/// <summary>Broadcast to connected windows when the host is stopping from the tray menu.</summary>
public sealed class HostStoppingEvent
{
    [JsonPropertyName("close_app")]
    public bool CloseApp { get; init; }
}
