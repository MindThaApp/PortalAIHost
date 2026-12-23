using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

public sealed class StartupReadinessTests
{
    [Fact]
    public async Task HomeViewModel_shows_connecting_state_and_disables_start_while_shell_initializes()
    {
        using var rig = new Rig(FakeScenario.NoHost, launcherSucceeds: false);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var slowHost = new GatedStatusHostControl(rig.Host, gate.Task);
        var shell = new ShellViewModel(slowHost, rig.Launcher, rig.Ui, rig.Strings, rig.State);
        var home = new HomeViewModel(shell, rig.Ui, rig.Strings);

        var initTask = Task.Run(shell.InitializeAsync);
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!shell.Connecting && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }

        Assert.True(shell.Connecting);
        Assert.Equal(HomePageState.HostStarting, home.PageStatus.State);
        Assert.False(home.CanStart);
        Assert.Equal(ShellState.Starting, shell.ShellStatus.State);
        Assert.False(shell.ShellStatus.CanStartHost);

        gate.SetResult();
        await initTask;

        Assert.False(shell.Connecting);
        Assert.Equal(HomePageState.HostStopped, home.PageStatus.State);
        Assert.True(home.CanStart);
    }

    [Fact]
    public async Task HomeViewModel_does_not_show_profile_route_badge_until_models_finish_loading()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        await rig.Shell.InitializeAsync();
        var home = new HomeViewModel(rig.Shell, rig.Ui, rig.Strings);

        Assert.True(home.ShowInstalled);
        Assert.False(home.HasProfileRouteBadge);
        Assert.Equal("Vm_HomeLoading", home.AppsLine);

        await home.LoadAsync();
        Assert.True(home.HasProfileRouteBadge);
        Assert.Equal("Vm_HomeApps:2", home.AppsLine);
    }

    [Fact]
    public async Task SettingsViewModel_keeps_hardware_controls_disabled_while_initial_probe_or_reprobe_runs()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Host.HardwareGate = gate.Task;
        using var vm = new SettingsViewModel(rig.Shell, rig.Ui, rig.Strings, rig.Dialogs) { PerformanceApplyDelayMs = 0 };

        // Initial construction: never claims "No GPU detected" or ready before loading.
        Assert.False(vm.HardwareControlsEnabled);
        Assert.False(vm.NoDetectedGpus);
        Assert.False(vm.MediaAvailable);

        var loadTask = Task.Run(vm.LoadAsync);
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!vm.CheckingHardware && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }

        Assert.True(vm.CheckingHardware);
        Assert.False(vm.HardwareControlsEnabled);
        Assert.False(vm.CanCheckHardware);
        Assert.False(vm.NoDetectedGpus);
        Assert.False(vm.LlamaFeaturesEnabled);
        Assert.False(vm.MediaAvailable);
        Assert.False(string.IsNullOrWhiteSpace(vm.HardwareDisabledReason));

        gate.SetResult();
        await loadTask;

        Assert.False(vm.CheckingHardware);
        Assert.True(vm.HardwareControlsEnabled);
        Assert.True(vm.CanCheckHardware);
        Assert.True(vm.LlamaFeaturesEnabled);
        Assert.True(vm.MediaAvailable);
        Assert.Null(vm.HardwareDisabledReason);

        // Reprobe must also disable ready/check controls until the fresh hardware check completes.
        var reprobeGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Host.HardwareGate = reprobeGate.Task;
        var reprobeTask = vm.CheckHardwareCommand.ExecuteAsync(null);
        deadline = DateTime.UtcNow.AddSeconds(5);
        while (!vm.CheckingHardware && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }

        Assert.True(vm.CheckingHardware);
        Assert.False(vm.HardwareControlsEnabled);
        Assert.False(vm.CanCheckHardware);
        Assert.False(vm.NvidiaOfferOpen);
        Assert.False(vm.NoDetectedGpus);

        reprobeGate.SetResult();
        await reprobeTask;

        Assert.False(vm.CheckingHardware);
        Assert.True(vm.HardwareControlsEnabled);
        Assert.True(vm.CanCheckHardware);
    }

    [Fact]
    public async Task SettingsViewModel_never_shows_no_gpu_detected_when_hardware_probe_fails()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var failing = new FailingHardwareHostControl(rig.Host, new HostRequestException("error", "probe failed"));
        var shell = new ShellViewModel(failing, rig.Launcher, rig.Ui, rig.Strings, rig.State);
        await shell.InitializeAsync();
        using var vm = new SettingsViewModel(shell, rig.Ui, rig.Strings, rig.Dialogs) { PerformanceApplyDelayMs = 0 };

        await vm.LoadAsync();

        Assert.Equal(HardwareReadinessState.LoadFailed, vm.HardwareStatus.State);
        Assert.False(vm.HardwareControlsEnabled);
        Assert.True(vm.CanCheckHardware);
        Assert.False(vm.NoDetectedGpus);
        Assert.False(vm.MediaAvailable);
    }

    private sealed class GatedStatusHostControl(FakeHostControl inner, Task gate) : IHostControl
    {
        public event Action<HostSnapshot>? StatusChanged { add => inner.StatusChanged += value; remove => inner.StatusChanged -= value; }
        public event Action<PendingApproval>? ApprovalPending { add => inner.ApprovalPending += value; remove => inner.ApprovalPending -= value; }
        public event Action<CloudConfirmRequest>? CloudConfirmPending { add => inner.CloudConfirmPending += value; remove => inner.CloudConfirmPending -= value; }
        public event Action<DownloadProgressEvent>? DownloadProgress { add => inner.DownloadProgress += value; remove => inner.DownloadProgress -= value; }
        public event Action<EngineStateEvent>? EngineStateChanged { add => inner.EngineStateChanged += value; remove => inner.EngineStateChanged -= value; }
        public event Action<TrayPopupEvent>? TrayPopup { add => inner.TrayPopup += value; remove => inner.TrayPopup -= value; }
        public event Action<bool>? HostStopping { add => inner.HostStopping += value; remove => inner.HostStopping -= value; }
        public event Action<string?>? ShowWindowRequested { add => inner.ShowWindowRequested += value; remove => inner.ShowWindowRequested -= value; }
        public event Action<StoreProgressEvent>? StoreProgress { add => inner.StoreProgress += value; remove => inner.StoreProgress -= value; }
        public event Action<EngineDownloadEvent>? EngineDownload { add => inner.EngineDownload += value; remove => inner.EngineDownload -= value; }
        public event Action? RemoteChanged { add => inner.RemoteChanged += value; remove => inner.RemoteChanged -= value; }
        public event Action<DeviceAlert>? DeviceAlerted { add => inner.DeviceAlerted += value; remove => inner.DeviceAlerted -= value; }
        public event Action<DiscoveryProgressEvent>? DiscoveryProgress { add => inner.DiscoveryProgress += value; remove => inner.DiscoveryProgress -= value; }

        public async Task<HostSnapshot> GetStatusAsync(CancellationToken ct = default)
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            return await inner.GetStatusAsync(ct).ConfigureAwait(false);
        }

        public Task SetTrayLabelsAsync(TrayLabelsCommand labels, CancellationToken ct = default) => inner.SetTrayLabelsAsync(labels, ct);
        public Task<IReadOnlyList<AppActivity>> GetActivityAsync(CancellationToken ct = default) => inner.GetActivityAsync(ct);
        public Task LoadEngineAsync(CancellationToken ct = default) => inner.LoadEngineAsync(ct);
        public Task CancelLoadEngineAsync(CancellationToken ct = default) => inner.CancelLoadEngineAsync(ct);
        public Task UnloadEngineAsync(CancellationToken ct = default) => inner.UnloadEngineAsync(ct);
        public Task<IReadOnlyList<PendingApproval>> ListApprovalsAsync(CancellationToken ct = default) => inner.ListApprovalsAsync(ct);
        public Task ApproveAsync(string requestId, CancellationToken ct = default) => inner.ApproveAsync(requestId, ct);
        public Task DenyAsync(string requestId, CancellationToken ct = default) => inner.DenyAsync(requestId, ct);
        public Task<IReadOnlyList<CloudConfirmRequest>> ListCloudConfirmationsAsync(CancellationToken ct = default) => inner.ListCloudConfirmationsAsync(ct);
        public Task ConfirmCloudJobAsync(string jobId, double estimateUsd, double maxCostUsd, string backend, CancellationToken ct = default) => inner.ConfirmCloudJobAsync(jobId, estimateUsd, maxCostUsd, backend, ct);
        public Task DeclineCloudJobAsync(string jobId, CancellationToken ct = default) => inner.DeclineCloudJobAsync(jobId, ct);
        public Task<IReadOnlyList<ClientSummary>> ListClientsAsync(CancellationToken ct = default) => inner.ListClientsAsync(ct);
        public Task SetAppControlAsync(string appId, bool? paused, string? priority, CancellationToken ct = default) => inner.SetAppControlAsync(appId, paused, priority, ct);
        public Task SetUseExternalModelsAsync(string appId, bool allowed, CancellationToken ct = default) => inner.SetUseExternalModelsAsync(appId, allowed, ct);
        public Task RevokeClientAsync(string tokenId, CancellationToken ct = default) => inner.RevokeClientAsync(tokenId, ct);
        public Task<ModelCatalogView> ListModelsAsync(CancellationToken ct = default) => inner.ListModelsAsync(ct);
        public Task StartDownloadAsync(string catalogueId, CancellationToken ct = default) => inner.StartDownloadAsync(catalogueId, ct);
        public Task PauseDownloadAsync(string catalogueId, CancellationToken ct = default) => inner.PauseDownloadAsync(catalogueId, ct);
        public Task ResumeDownloadAsync(string catalogueId, CancellationToken ct = default) => inner.ResumeDownloadAsync(catalogueId, ct);
        public Task CancelDownloadAsync(string catalogueId, CancellationToken ct = default) => inner.CancelDownloadAsync(catalogueId, ct);
        public Task CancelDownloadAsync(string catalogueId, bool deletePartial, CancellationToken ct = default) => inner.CancelDownloadAsync(catalogueId, deletePartial, ct);
        public Task PauseAllDownloadsAsync(CancellationToken ct = default) => inner.PauseAllDownloadsAsync(ct);
        public Task ResumeAllDownloadsAsync(CancellationToken ct = default) => inner.ResumeAllDownloadsAsync(ct);
        public Task ReorderDownloadAsync(string catalogueId, int targetIndex, CancellationToken ct = default) => inner.ReorderDownloadAsync(catalogueId, targetIndex, ct);
        public Task RemoveModelAsync(string catalogueId, CancellationToken ct = default) => inner.RemoveModelAsync(catalogueId, ct);
        public Task RemoveModelAsync(string catalogueId, string? switchToId, CancellationToken ct = default) => inner.RemoveModelAsync(catalogueId, switchToId, ct);
        public Task RemoveDamagedModelAsync(string catalogueId, CancellationToken ct = default) => inner.RemoveDamagedModelAsync(catalogueId, ct);
        public Task VerifyModelAsync(string catalogueId, CancellationToken ct = default) => inner.VerifyModelAsync(catalogueId, ct);
        public Task ImportModelAsync(string path, CancellationToken ct = default) => inner.ImportModelAsync(path, ct);
        public Task ImportModelAsync(string path, bool copyIntoStore, CancellationToken ct = default) => inner.ImportModelAsync(path, copyIntoStore, ct);
        public Task ImportModelAsync(IReadOnlyList<string> paths, bool copyIntoStore, CancellationToken ct = default) => inner.ImportModelAsync(paths, copyIntoStore, ct);
        public Task RelinkModelAsync(string catalogueId, string newPath, CancellationToken ct = default) => inner.RelinkModelAsync(catalogueId, newPath, ct);
        public Task RelinkModelAsync(string catalogueId, IReadOnlyList<string> paths, CancellationToken ct = default) => inner.RelinkModelAsync(catalogueId, paths, ct);
        public Task<GroupSplitModelsResult> GroupSplitModelsAsync(CancellationToken ct = default) => inner.GroupSplitModelsAsync(ct);
        public Task<string> GetStoreFolderAsync(CancellationToken ct = default) => inner.GetStoreFolderAsync(ct);
        public Task<EventsFeedSnapshot> GetEventsFeedAsync(CancellationToken ct = default) => inner.GetEventsFeedAsync(ct);
        public Task MoveStoreAsync(string parentFolder, CancellationToken ct = default) => inner.MoveStoreAsync(parentFolder, ct);
        public Task<CleanupScan> ScanCleanupAsync(CancellationToken ct = default) => inner.ScanCleanupAsync(ct);
        public Task<CleanupResult> CleanupAsync(IReadOnlyCollection<string> itemIds, CancellationToken ct = default) => inner.CleanupAsync(itemIds, ct);
        public Task CancelStoreOperationAsync(CancellationToken ct = default) => inner.CancelStoreOperationAsync(ct);
        public Task RemoveOldModelAsync(string catalogueId, string storeFolder, CancellationToken ct = default) => inner.RemoveOldModelAsync(catalogueId, storeFolder, ct);
        public Task ActivateModelAsync(string catalogueId, CancellationToken ct = default) => inner.ActivateModelAsync(catalogueId, ct);
        public Task<EngineListing> ListEnginesAsync(CancellationToken ct = default) => inner.ListEnginesAsync(ct);
        public Task DownloadEngineAsync(string id, CancellationToken ct = default) => inner.DownloadEngineAsync(id, ct);
        public Task<HostSettings> GetSettingsAsync(CancellationToken ct = default) => inner.GetSettingsAsync(ct);
        public Task<SettingsSaved> SetSettingsAsync(HostSettings settings, CancellationToken ct = default) => inner.SetSettingsAsync(settings, ct);
        public Task<PerformanceView> GetPerformanceAsync(HostSettings? candidate = null, CancellationToken ct = default) => inner.GetPerformanceAsync(candidate, ct);
        public Task<HealthReport> GetHealthAsync(CancellationToken ct = default) => inner.GetHealthAsync(ct);
        public Task<HardwareView> GetHardwareAsync(bool reprobe = false, CancellationToken ct = default) => inner.GetHardwareAsync(reprobe, ct);
        public Task StartFlavourDownloadAsync(string flavourId, CancellationToken ct = default) => inner.StartFlavourDownloadAsync(flavourId, ct);
        public Task CancelFlavourDownloadAsync(string flavourId, CancellationToken ct = default) => inner.CancelFlavourDownloadAsync(flavourId, ct);
        public Task RemoveFlavourAsync(string flavourId, CancellationToken ct = default) => inner.RemoveFlavourAsync(flavourId, ct);
        public IAsyncEnumerable<TryItPiece> TryItAsync(IReadOnlyList<TryItTurn> turns, CancellationToken ct = default) => inner.TryItAsync(turns, ct);
        public Task CancelTryItAsync() => inner.CancelTryItAsync();
        public Task<RemoteStatus> GetRemoteAsync(CancellationToken ct = default) => inner.GetRemoteAsync(ct);
        public Task<PairingOfferInfo> StartPairingAsync(CancellationToken ct = default) => inner.StartPairingAsync(ct);
        public Task CancelPairingAsync(CancellationToken ct = default) => inner.CancelPairingAsync(ct);
        public Task RotateRelayKeyAsync(CancellationToken ct = default) => inner.RotateRelayKeyAsync(ct);
        public Task RemoveDeviceAsync(string deviceId, CancellationToken ct = default) => inner.RemoveDeviceAsync(deviceId, ct);
        public Task SetModelControlAsync(string deviceId, bool enabled, CancellationToken ct = default) => inner.SetModelControlAsync(deviceId, enabled, ct);
        public Task SetDeviceUseExternalModelsAsync(string deviceId, bool enabled, CancellationToken ct = default) => inner.SetDeviceUseExternalModelsAsync(deviceId, enabled, ct);
        public Task TakeBackAsync(string kind, CancellationToken ct = default) => inner.TakeBackAsync(kind, ct);
        public Task PauseDeviceAsync(string deviceId, string? app, bool paused, CancellationToken ct = default) => inner.PauseDeviceAsync(deviceId, app, paused, ct);
        public Task SetDeviceSettingsAsync(SetDeviceSettingsCommand settings, CancellationToken ct = default) => inner.SetDeviceSettingsAsync(settings, ct);
        public Task RenameDeviceAsync(string deviceId, string name, CancellationToken ct = default) => inner.RenameDeviceAsync(deviceId, name, ct);
        public Task<ClientModeStatus> GetClientStatusAsync(CancellationToken ct = default) => inner.GetClientStatusAsync(ct);
        public Task<ClientModeStatus> SetClientModeAsync(string mode, CancellationToken ct = default) => inner.SetClientModeAsync(mode, ct);
        public Task<ClientModeStatus> SetClientFallbackAsync(string fallback, CancellationToken ct = default) => inner.SetClientFallbackAsync(fallback, ct);
        public Task<ClientModeStatus> SetRelayModeAsync(string relayMode, CancellationToken ct = default) => inner.SetRelayModeAsync(relayMode, ct);
        public Task<ClientModeStatus> SetUseRelayAsync(bool enabled, CancellationToken ct = default) => inner.SetUseRelayAsync(enabled, ct);
        public Task<ClientModeStatus> MarkFallbackPromptShownAsync(CancellationToken ct = default) => inner.MarkFallbackPromptShownAsync(ct);
        public Task<PairResult> PairClientAsync(PairCommand command, CancellationToken ct = default) => inner.PairClientAsync(command, ct);
        public Task<ClientModeStatus> UnpairClientAsync(CancellationToken ct = default) => inner.UnpairClientAsync(ct);
        public Task<RemoteModelsAnswer> ListRemoteModelsAsync(CancellationToken ct = default) => inner.ListRemoteModelsAsync(ct);
        public Task<RemoteModelsAnswer> LoadRemoteModelAsync(string modelId, string? placement, CancellationToken ct = default) => inner.LoadRemoteModelAsync(modelId, placement, ct);
        public Task<RemoteModelsAnswer> UnloadRemoteModelAsync(string modelId, CancellationToken ct = default) => inner.UnloadRemoteModelAsync(modelId, ct);
        public Task<AppModelList> GetAppModelsAsync(CancellationToken ct = default) => inner.GetAppModelsAsync(ct);
        public Task<AppModelList> SetAppModelAsync(string appId, string? modelId, CancellationToken ct = default) => inner.SetAppModelAsync(appId, modelId, ct);
        public Task<HomeLabListing> GetHomeLabAsync(CancellationToken ct = default) => inner.GetHomeLabAsync(ct);
        public Task<HomeLabListing> SaveHomeLabAsync(IReadOnlyList<HomeLabServiceInfo> services, CancellationToken ct = default) => inner.SaveHomeLabAsync(services, ct);
        public Task<HomeLabListing> ProbeHomeLabNowAsync(CancellationToken ct = default) => inner.ProbeHomeLabNowAsync(ct);
        public Task<ToolTokenListing> GetToolAccessAsync(CancellationToken ct = default) => inner.GetToolAccessAsync(ct);
        public Task<ToolTokenListing> SetToolAccessAsync(bool enabled, CancellationToken ct = default) => inner.SetToolAccessAsync(enabled, ct);
        public Task<ToolTokenCreated> CreateToolTokenAsync(ToolTokenCreate request, CancellationToken ct = default) => inner.CreateToolTokenAsync(request, ct);
        public Task<ToolTokenListing> RevokeToolTokenAsync(string tokenId, CancellationToken ct = default) => inner.RevokeToolTokenAsync(tokenId, ct);
        public Task<BackendListing> GetBackendsAsync(CancellationToken ct = default) => inner.GetBackendsAsync(ct);
        public Task<BackendProbeListing> ProbeBackendsAsync(CancellationToken ct = default) => inner.ProbeBackendsAsync(ct);
        public Task<BackendListing> AddBackendAsync(BackendAddCommand command, CancellationToken ct = default) => inner.AddBackendAsync(command, ct);
        public Task<BackendListing> RemoveBackendAsync(string id, CancellationToken ct = default) => inner.RemoveBackendAsync(id, ct);
        public Task<BackendListing> SetBackendEnabledAsync(string? id, bool enabled, CancellationToken ct = default) => inner.SetBackendEnabledAsync(id, enabled, ct);
        public Task<BackendListing> SetBackendFallbackAsync(bool enabled, CancellationToken ct = default) => inner.SetBackendFallbackAsync(enabled, ct);
        public Task<BackendListing> RefreshBackendsAsync(string? id, CancellationToken ct = default) => inner.RefreshBackendsAsync(id, ct);
        public Task<BackendListing> SetBackendKeyAsync(string id, string? key, CancellationToken ct = default) => inner.SetBackendKeyAsync(id, key, ct);
        public Task<BackendListing> SetBackendModelFlagsAsync(BackendModelFlagsCommand command, CancellationToken ct = default) => inner.SetBackendModelFlagsAsync(command, ct);
        public Task<ComfyUiConfig> GetComfyUiAsync(CancellationToken ct = default) => inner.GetComfyUiAsync(ct);
        public Task<ComfyUiConfig> SaveComfyUiAsync(ComfyUiSaveCommand command, CancellationToken ct = default) => inner.SaveComfyUiAsync(command, ct);
        public Task<ComfyUiTestResult> TestComfyUiAsync(string? url = null, CancellationToken ct = default) => inner.TestComfyUiAsync(url, ct);
        public Task<ComfyUiConfig> ImportComfyUiWorkflowAsync(ComfyUiImportCommand command, CancellationToken ct = default) => inner.ImportComfyUiWorkflowAsync(command, ct);
        public Task<ComfyUiConfig> RemoveComfyUiWorkflowAsync(string id, CancellationToken ct = default) => inner.RemoveComfyUiWorkflowAsync(id, ct);
        public Task<A1111Config> GetA1111Async(CancellationToken ct = default) => inner.GetA1111Async(ct);
        public Task<A1111Config> SaveA1111Async(A1111SaveCommand command, CancellationToken ct = default) => inner.SaveA1111Async(command, ct);
        public Task<A1111TestResult> TestA1111Async(string? url = null, CancellationToken ct = default) => inner.TestA1111Async(url, ct);
        public Task<CloudSettingsAnswer> GetCloudSettingsAsync(CancellationToken ct = default) => inner.GetCloudSettingsAsync(ct);
        public Task<CloudSettingsAnswer> SaveCloudSettingsAsync(CloudSettingsSaveCommand command, CancellationToken ct = default) => inner.SaveCloudSettingsAsync(command, ct);
        public Task<CloudSettingsAnswer> SaveCloudKeyAsync(string key, CancellationToken ct = default) => inner.SaveCloudKeyAsync(key, ct);
        public Task<CloudSettingsAnswer> ClearCloudKeyAsync(CancellationToken ct = default) => inner.ClearCloudKeyAsync(ct);
        public Task<CloudSettingsAnswer> TestCloudAsync(CancellationToken ct = default) => inner.TestCloudAsync(ct);
        public Task<MusicResultsInfo> GetMusicResultsAsync(CancellationToken ct = default) => inner.GetMusicResultsAsync(ct);
        public Task<MusicResultsInfo> ClearMusicResultsAsync(CancellationToken ct = default) => inner.ClearMusicResultsAsync(ct);
        public Task StartDiscoveryScanAsync(bool deepDriveScan = true, string? folder = null, CancellationToken ct = default) => inner.StartDiscoveryScanAsync(deepDriveScan, folder, ct);
        public Task CancelDiscoveryScanAsync(CancellationToken ct = default) => inner.CancelDiscoveryScanAsync(ct);
        public Task<IReadOnlyList<string>> AddWatchedFolderAsync(string path, CancellationToken ct = default) => inner.AddWatchedFolderAsync(path, ct);
        public Task<IReadOnlyList<string>> RemoveWatchedFolderAsync(string path, CancellationToken ct = default) => inner.RemoveWatchedFolderAsync(path, ct);
        public Task<PeerHostListing> GetPeerHostsAsync(CancellationToken ct = default) => inner.GetPeerHostsAsync(ct);
        public Task<PeerHostListing> PairPeerHostAsync(PeerPairCommand command, CancellationToken ct = default) => inner.PairPeerHostAsync(command, ct);
        public Task<PeerHostListing> RemovePeerHostAsync(string id, CancellationToken ct = default) => inner.RemovePeerHostAsync(id, ct);
        public Task<PeerHostListing> SetPeerHostEnabledAsync(string id, bool enabled, CancellationToken ct = default) => inner.SetPeerHostEnabledAsync(id, enabled, ct);
        public Task<PeerHostListing> TestPeerHostAsync(string id, CancellationToken ct = default) => inner.TestPeerHostAsync(id, ct);
    }

    private sealed class FailingHardwareHostControl(FakeHostControl inner, Exception error) : IHostControl
    {
        public event Action<HostSnapshot>? StatusChanged { add => inner.StatusChanged += value; remove => inner.StatusChanged -= value; }
        public event Action<PendingApproval>? ApprovalPending { add => inner.ApprovalPending += value; remove => inner.ApprovalPending -= value; }
        public event Action<CloudConfirmRequest>? CloudConfirmPending { add => inner.CloudConfirmPending += value; remove => inner.CloudConfirmPending -= value; }
        public event Action<DownloadProgressEvent>? DownloadProgress { add => inner.DownloadProgress += value; remove => inner.DownloadProgress -= value; }
        public event Action<EngineStateEvent>? EngineStateChanged { add => inner.EngineStateChanged += value; remove => inner.EngineStateChanged -= value; }
        public event Action<TrayPopupEvent>? TrayPopup { add => inner.TrayPopup += value; remove => inner.TrayPopup -= value; }
        public event Action<bool>? HostStopping { add => inner.HostStopping += value; remove => inner.HostStopping -= value; }
        public event Action<string?>? ShowWindowRequested { add => inner.ShowWindowRequested += value; remove => inner.ShowWindowRequested -= value; }
        public event Action<StoreProgressEvent>? StoreProgress { add => inner.StoreProgress += value; remove => inner.StoreProgress -= value; }
        public event Action<EngineDownloadEvent>? EngineDownload { add => inner.EngineDownload += value; remove => inner.EngineDownload -= value; }
        public event Action? RemoteChanged { add => inner.RemoteChanged += value; remove => inner.RemoteChanged -= value; }
        public event Action<DeviceAlert>? DeviceAlerted { add => inner.DeviceAlerted += value; remove => inner.DeviceAlerted -= value; }
        public event Action<DiscoveryProgressEvent>? DiscoveryProgress { add => inner.DiscoveryProgress += value; remove => inner.DiscoveryProgress -= value; }

        public Task<HardwareView> GetHardwareAsync(bool reprobe = false, CancellationToken ct = default) => Task.FromException<HardwareView>(error);
        public Task SetTrayLabelsAsync(TrayLabelsCommand labels, CancellationToken ct = default) => inner.SetTrayLabelsAsync(labels, ct);
        public Task<HostSnapshot> GetStatusAsync(CancellationToken ct = default) => inner.GetStatusAsync(ct);
        public Task<IReadOnlyList<AppActivity>> GetActivityAsync(CancellationToken ct = default) => inner.GetActivityAsync(ct);
        public Task LoadEngineAsync(CancellationToken ct = default) => inner.LoadEngineAsync(ct);
        public Task CancelLoadEngineAsync(CancellationToken ct = default) => inner.CancelLoadEngineAsync(ct);
        public Task UnloadEngineAsync(CancellationToken ct = default) => inner.UnloadEngineAsync(ct);
        public Task<IReadOnlyList<PendingApproval>> ListApprovalsAsync(CancellationToken ct = default) => inner.ListApprovalsAsync(ct);
        public Task ApproveAsync(string requestId, CancellationToken ct = default) => inner.ApproveAsync(requestId, ct);
        public Task DenyAsync(string requestId, CancellationToken ct = default) => inner.DenyAsync(requestId, ct);
        public Task<IReadOnlyList<CloudConfirmRequest>> ListCloudConfirmationsAsync(CancellationToken ct = default) => inner.ListCloudConfirmationsAsync(ct);
        public Task ConfirmCloudJobAsync(string jobId, double estimateUsd, double maxCostUsd, string backend, CancellationToken ct = default) => inner.ConfirmCloudJobAsync(jobId, estimateUsd, maxCostUsd, backend, ct);
        public Task DeclineCloudJobAsync(string jobId, CancellationToken ct = default) => inner.DeclineCloudJobAsync(jobId, ct);
        public Task<IReadOnlyList<ClientSummary>> ListClientsAsync(CancellationToken ct = default) => inner.ListClientsAsync(ct);
        public Task SetAppControlAsync(string appId, bool? paused, string? priority, CancellationToken ct = default) => inner.SetAppControlAsync(appId, paused, priority, ct);
        public Task SetUseExternalModelsAsync(string appId, bool allowed, CancellationToken ct = default) => inner.SetUseExternalModelsAsync(appId, allowed, ct);
        public Task RevokeClientAsync(string tokenId, CancellationToken ct = default) => inner.RevokeClientAsync(tokenId, ct);
        public Task<ModelCatalogView> ListModelsAsync(CancellationToken ct = default) => inner.ListModelsAsync(ct);
        public Task StartDownloadAsync(string catalogueId, CancellationToken ct = default) => inner.StartDownloadAsync(catalogueId, ct);
        public Task PauseDownloadAsync(string catalogueId, CancellationToken ct = default) => inner.PauseDownloadAsync(catalogueId, ct);
        public Task ResumeDownloadAsync(string catalogueId, CancellationToken ct = default) => inner.ResumeDownloadAsync(catalogueId, ct);
        public Task CancelDownloadAsync(string catalogueId, CancellationToken ct = default) => inner.CancelDownloadAsync(catalogueId, ct);
        public Task CancelDownloadAsync(string catalogueId, bool deletePartial, CancellationToken ct = default) => inner.CancelDownloadAsync(catalogueId, deletePartial, ct);
        public Task PauseAllDownloadsAsync(CancellationToken ct = default) => inner.PauseAllDownloadsAsync(ct);
        public Task ResumeAllDownloadsAsync(CancellationToken ct = default) => inner.ResumeAllDownloadsAsync(ct);
        public Task ReorderDownloadAsync(string catalogueId, int targetIndex, CancellationToken ct = default) => inner.ReorderDownloadAsync(catalogueId, targetIndex, ct);
        public Task RemoveModelAsync(string catalogueId, CancellationToken ct = default) => inner.RemoveModelAsync(catalogueId, ct);
        public Task RemoveModelAsync(string catalogueId, string? switchToId, CancellationToken ct = default) => inner.RemoveModelAsync(catalogueId, switchToId, ct);
        public Task RemoveDamagedModelAsync(string catalogueId, CancellationToken ct = default) => inner.RemoveDamagedModelAsync(catalogueId, ct);
        public Task VerifyModelAsync(string catalogueId, CancellationToken ct = default) => inner.VerifyModelAsync(catalogueId, ct);
        public Task ImportModelAsync(string path, CancellationToken ct = default) => inner.ImportModelAsync(path, ct);
        public Task ImportModelAsync(string path, bool copyIntoStore, CancellationToken ct = default) => inner.ImportModelAsync(path, copyIntoStore, ct);
        public Task ImportModelAsync(IReadOnlyList<string> paths, bool copyIntoStore, CancellationToken ct = default) => inner.ImportModelAsync(paths, copyIntoStore, ct);
        public Task RelinkModelAsync(string catalogueId, string newPath, CancellationToken ct = default) => inner.RelinkModelAsync(catalogueId, newPath, ct);
        public Task RelinkModelAsync(string catalogueId, IReadOnlyList<string> paths, CancellationToken ct = default) => inner.RelinkModelAsync(catalogueId, paths, ct);
        public Task<GroupSplitModelsResult> GroupSplitModelsAsync(CancellationToken ct = default) => inner.GroupSplitModelsAsync(ct);
        public Task<string> GetStoreFolderAsync(CancellationToken ct = default) => inner.GetStoreFolderAsync(ct);
        public Task<EventsFeedSnapshot> GetEventsFeedAsync(CancellationToken ct = default) => inner.GetEventsFeedAsync(ct);
        public Task MoveStoreAsync(string parentFolder, CancellationToken ct = default) => inner.MoveStoreAsync(parentFolder, ct);
        public Task<CleanupScan> ScanCleanupAsync(CancellationToken ct = default) => inner.ScanCleanupAsync(ct);
        public Task<CleanupResult> CleanupAsync(IReadOnlyCollection<string> itemIds, CancellationToken ct = default) => inner.CleanupAsync(itemIds, ct);
        public Task CancelStoreOperationAsync(CancellationToken ct = default) => inner.CancelStoreOperationAsync(ct);
        public Task RemoveOldModelAsync(string catalogueId, string storeFolder, CancellationToken ct = default) => inner.RemoveOldModelAsync(catalogueId, storeFolder, ct);
        public Task ActivateModelAsync(string catalogueId, CancellationToken ct = default) => inner.ActivateModelAsync(catalogueId, ct);
        public Task<EngineListing> ListEnginesAsync(CancellationToken ct = default) => inner.ListEnginesAsync(ct);
        public Task DownloadEngineAsync(string id, CancellationToken ct = default) => inner.DownloadEngineAsync(id, ct);
        public Task<HostSettings> GetSettingsAsync(CancellationToken ct = default) => inner.GetSettingsAsync(ct);
        public Task<SettingsSaved> SetSettingsAsync(HostSettings settings, CancellationToken ct = default) => inner.SetSettingsAsync(settings, ct);
        public Task<PerformanceView> GetPerformanceAsync(HostSettings? candidate = null, CancellationToken ct = default) => inner.GetPerformanceAsync(candidate, ct);
        public Task<HealthReport> GetHealthAsync(CancellationToken ct = default) => inner.GetHealthAsync(ct);
        public Task StartFlavourDownloadAsync(string flavourId, CancellationToken ct = default) => inner.StartFlavourDownloadAsync(flavourId, ct);
        public Task CancelFlavourDownloadAsync(string flavourId, CancellationToken ct = default) => inner.CancelFlavourDownloadAsync(flavourId, ct);
        public Task RemoveFlavourAsync(string flavourId, CancellationToken ct = default) => inner.RemoveFlavourAsync(flavourId, ct);
        public IAsyncEnumerable<TryItPiece> TryItAsync(IReadOnlyList<TryItTurn> turns, CancellationToken ct = default) => inner.TryItAsync(turns, ct);
        public Task CancelTryItAsync() => inner.CancelTryItAsync();
        public Task<RemoteStatus> GetRemoteAsync(CancellationToken ct = default) => inner.GetRemoteAsync(ct);
        public Task<PairingOfferInfo> StartPairingAsync(CancellationToken ct = default) => inner.StartPairingAsync(ct);
        public Task CancelPairingAsync(CancellationToken ct = default) => inner.CancelPairingAsync(ct);
        public Task RotateRelayKeyAsync(CancellationToken ct = default) => inner.RotateRelayKeyAsync(ct);
        public Task RemoveDeviceAsync(string deviceId, CancellationToken ct = default) => inner.RemoveDeviceAsync(deviceId, ct);
        public Task SetModelControlAsync(string deviceId, bool enabled, CancellationToken ct = default) => inner.SetModelControlAsync(deviceId, enabled, ct);
        public Task SetDeviceUseExternalModelsAsync(string deviceId, bool enabled, CancellationToken ct = default) => inner.SetDeviceUseExternalModelsAsync(deviceId, enabled, ct);
        public Task TakeBackAsync(string kind, CancellationToken ct = default) => inner.TakeBackAsync(kind, ct);
        public Task PauseDeviceAsync(string deviceId, string? app, bool paused, CancellationToken ct = default) => inner.PauseDeviceAsync(deviceId, app, paused, ct);
        public Task SetDeviceSettingsAsync(SetDeviceSettingsCommand settings, CancellationToken ct = default) => inner.SetDeviceSettingsAsync(settings, ct);
        public Task RenameDeviceAsync(string deviceId, string name, CancellationToken ct = default) => inner.RenameDeviceAsync(deviceId, name, ct);
        public Task<ClientModeStatus> GetClientStatusAsync(CancellationToken ct = default) => inner.GetClientStatusAsync(ct);
        public Task<ClientModeStatus> SetClientModeAsync(string mode, CancellationToken ct = default) => inner.SetClientModeAsync(mode, ct);
        public Task<ClientModeStatus> SetClientFallbackAsync(string fallback, CancellationToken ct = default) => inner.SetClientFallbackAsync(fallback, ct);
        public Task<ClientModeStatus> SetRelayModeAsync(string relayMode, CancellationToken ct = default) => inner.SetRelayModeAsync(relayMode, ct);
        public Task<ClientModeStatus> SetUseRelayAsync(bool enabled, CancellationToken ct = default) => inner.SetUseRelayAsync(enabled, ct);
        public Task<ClientModeStatus> MarkFallbackPromptShownAsync(CancellationToken ct = default) => inner.MarkFallbackPromptShownAsync(ct);
        public Task<PairResult> PairClientAsync(PairCommand command, CancellationToken ct = default) => inner.PairClientAsync(command, ct);
        public Task<ClientModeStatus> UnpairClientAsync(CancellationToken ct = default) => inner.UnpairClientAsync(ct);
        public Task<RemoteModelsAnswer> ListRemoteModelsAsync(CancellationToken ct = default) => inner.ListRemoteModelsAsync(ct);
        public Task<RemoteModelsAnswer> LoadRemoteModelAsync(string modelId, string? placement, CancellationToken ct = default) => inner.LoadRemoteModelAsync(modelId, placement, ct);
        public Task<RemoteModelsAnswer> UnloadRemoteModelAsync(string modelId, CancellationToken ct = default) => inner.UnloadRemoteModelAsync(modelId, ct);
        public Task<AppModelList> GetAppModelsAsync(CancellationToken ct = default) => inner.GetAppModelsAsync(ct);
        public Task<AppModelList> SetAppModelAsync(string appId, string? modelId, CancellationToken ct = default) => inner.SetAppModelAsync(appId, modelId, ct);
        public Task<HomeLabListing> GetHomeLabAsync(CancellationToken ct = default) => inner.GetHomeLabAsync(ct);
        public Task<HomeLabListing> SaveHomeLabAsync(IReadOnlyList<HomeLabServiceInfo> services, CancellationToken ct = default) => inner.SaveHomeLabAsync(services, ct);
        public Task<HomeLabListing> ProbeHomeLabNowAsync(CancellationToken ct = default) => inner.ProbeHomeLabNowAsync(ct);
        public Task<ToolTokenListing> GetToolAccessAsync(CancellationToken ct = default) => inner.GetToolAccessAsync(ct);
        public Task<ToolTokenListing> SetToolAccessAsync(bool enabled, CancellationToken ct = default) => inner.SetToolAccessAsync(enabled, ct);
        public Task<ToolTokenCreated> CreateToolTokenAsync(ToolTokenCreate request, CancellationToken ct = default) => inner.CreateToolTokenAsync(request, ct);
        public Task<ToolTokenListing> RevokeToolTokenAsync(string tokenId, CancellationToken ct = default) => inner.RevokeToolTokenAsync(tokenId, ct);
        public Task<BackendListing> GetBackendsAsync(CancellationToken ct = default) => inner.GetBackendsAsync(ct);
        public Task<BackendProbeListing> ProbeBackendsAsync(CancellationToken ct = default) => inner.ProbeBackendsAsync(ct);
        public Task<BackendListing> AddBackendAsync(BackendAddCommand command, CancellationToken ct = default) => inner.AddBackendAsync(command, ct);
        public Task<BackendListing> RemoveBackendAsync(string id, CancellationToken ct = default) => inner.RemoveBackendAsync(id, ct);
        public Task<BackendListing> SetBackendEnabledAsync(string? id, bool enabled, CancellationToken ct = default) => inner.SetBackendEnabledAsync(id, enabled, ct);
        public Task<BackendListing> SetBackendFallbackAsync(bool enabled, CancellationToken ct = default) => inner.SetBackendFallbackAsync(enabled, ct);
        public Task<BackendListing> RefreshBackendsAsync(string? id, CancellationToken ct = default) => inner.RefreshBackendsAsync(id, ct);
        public Task<BackendListing> SetBackendKeyAsync(string id, string? key, CancellationToken ct = default) => inner.SetBackendKeyAsync(id, key, ct);
        public Task<BackendListing> SetBackendModelFlagsAsync(BackendModelFlagsCommand command, CancellationToken ct = default) => inner.SetBackendModelFlagsAsync(command, ct);
        public Task<ComfyUiConfig> GetComfyUiAsync(CancellationToken ct = default) => inner.GetComfyUiAsync(ct);
        public Task<ComfyUiConfig> SaveComfyUiAsync(ComfyUiSaveCommand command, CancellationToken ct = default) => inner.SaveComfyUiAsync(command, ct);
        public Task<ComfyUiTestResult> TestComfyUiAsync(string? url = null, CancellationToken ct = default) => inner.TestComfyUiAsync(url, ct);
        public Task<ComfyUiConfig> ImportComfyUiWorkflowAsync(ComfyUiImportCommand command, CancellationToken ct = default) => inner.ImportComfyUiWorkflowAsync(command, ct);
        public Task<ComfyUiConfig> RemoveComfyUiWorkflowAsync(string id, CancellationToken ct = default) => inner.RemoveComfyUiWorkflowAsync(id, ct);
        public Task<A1111Config> GetA1111Async(CancellationToken ct = default) => inner.GetA1111Async(ct);
        public Task<A1111Config> SaveA1111Async(A1111SaveCommand command, CancellationToken ct = default) => inner.SaveA1111Async(command, ct);
        public Task<A1111TestResult> TestA1111Async(string? url = null, CancellationToken ct = default) => inner.TestA1111Async(url, ct);
        public Task<CloudSettingsAnswer> GetCloudSettingsAsync(CancellationToken ct = default) => inner.GetCloudSettingsAsync(ct);
        public Task<CloudSettingsAnswer> SaveCloudSettingsAsync(CloudSettingsSaveCommand command, CancellationToken ct = default) => inner.SaveCloudSettingsAsync(command, ct);
        public Task<CloudSettingsAnswer> SaveCloudKeyAsync(string key, CancellationToken ct = default) => inner.SaveCloudKeyAsync(key, ct);
        public Task<CloudSettingsAnswer> ClearCloudKeyAsync(CancellationToken ct = default) => inner.ClearCloudKeyAsync(ct);
        public Task<CloudSettingsAnswer> TestCloudAsync(CancellationToken ct = default) => inner.TestCloudAsync(ct);
        public Task<MusicResultsInfo> GetMusicResultsAsync(CancellationToken ct = default) => inner.GetMusicResultsAsync(ct);
        public Task<MusicResultsInfo> ClearMusicResultsAsync(CancellationToken ct = default) => inner.ClearMusicResultsAsync(ct);
        public Task StartDiscoveryScanAsync(bool deepDriveScan = true, string? folder = null, CancellationToken ct = default) => inner.StartDiscoveryScanAsync(deepDriveScan, folder, ct);
        public Task CancelDiscoveryScanAsync(CancellationToken ct = default) => inner.CancelDiscoveryScanAsync(ct);
        public Task<IReadOnlyList<string>> AddWatchedFolderAsync(string path, CancellationToken ct = default) => inner.AddWatchedFolderAsync(path, ct);
        public Task<IReadOnlyList<string>> RemoveWatchedFolderAsync(string path, CancellationToken ct = default) => inner.RemoveWatchedFolderAsync(path, ct);
        public Task<PeerHostListing> GetPeerHostsAsync(CancellationToken ct = default) => inner.GetPeerHostsAsync(ct);
        public Task<PeerHostListing> PairPeerHostAsync(PeerPairCommand command, CancellationToken ct = default) => inner.PairPeerHostAsync(command, ct);
        public Task<PeerHostListing> RemovePeerHostAsync(string id, CancellationToken ct = default) => inner.RemovePeerHostAsync(id, ct);
        public Task<PeerHostListing> SetPeerHostEnabledAsync(string id, bool enabled, CancellationToken ct = default) => inner.SetPeerHostEnabledAsync(id, enabled, ct);
        public Task<PeerHostListing> TestPeerHostAsync(string id, CancellationToken ct = default) => inner.TestPeerHostAsync(id, ct);
    }
}
