using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Store;
using Portal.AiHost.Core.Runtime;
using Portal.AiHost.Platform.Windows.Pipes;

namespace PortalAIHost.Service;

/// <summary>Sends the pieces of a streaming "Try it" reply to the windows, a few at a time so the pipe is not flooded.</summary>
internal sealed class TryItBatcher(ControlPipeServer pipe, string runId, TimeProvider time)
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(40);
    private readonly System.Text.StringBuilder _content = new();
    private readonly System.Text.StringBuilder _reasoning = new();
    private long _last = time.GetTimestamp();

    public int Sent { get; private set; }

    public void Add(string? content, string? reasoning)
    {
        if (content is not null) _content.Append(content);
        if (reasoning is not null) _reasoning.Append(reasoning);
        if (time.GetElapsedTime(_last) >= Interval)
        {
            Flush();
        }
    }

    public void Flush()
    {
        _last = time.GetTimestamp();
        if (_content.Length == 0 && _reasoning.Length == 0)
        {
            return;
        }

        var piece = new TryItChunkEvent
        {
            RunId = runId,
            Seq = ++Sent,
            Content = _content.Length > 0 ? _content.ToString() : null,
            Reasoning = _reasoning.Length > 0 ? _reasoning.ToString() : null,
        };
        _content.Clear();
        _reasoning.Clear();
        _ = pipe.BroadcastAsync(ControlTypes.EventTryItChunk,
            JsonSerializer.SerializeToElement(piece, AiHostJsonContext.Default.TryItChunkEvent));
    }
}

/// <summary>Answers admin pipe requests. This is the only place admin actions exist; HTTP has none.</summary>
internal sealed class ControlHandler(HostShell shell)
{
    private CancellationTokenSource? _tryIt;

    private static void CancelQuietly(CancellationTokenSource? cts)
    {
        try
        {
            cts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public async Task<ControlEnvelope> HandleAsync(ControlEnvelope request, CancellationToken ct)
    {
        try
        {
            return await DispatchAsync(request, ct).ConfigureAwait(false);
        }
        catch (ControlPipeException ex)
        {
            return ControlPipe.Error(request.Id, ex.Code, ex.Message);
        }
        catch (EngineException ex)
        {
            return ControlPipe.Error(request.Id, ex.ErrorCode, ex.Message);
        }
        catch (ApiException ex)
        {
            return ControlPipe.Error(request.Id, ex.Code, ex.Message);
        }
        catch (JsonException)
        {
            return ControlPipe.Error(request.Id, ErrorCodes.InvalidRequest, "The payload is not valid for this message.");
        }
        catch (KeyNotFoundException)
        {
            return ControlPipe.Error(request.Id, ErrorCodes.NotFound, "Unknown id.");
        }
    }

    private async Task<ControlEnvelope> DispatchAsync(ControlEnvelope r, CancellationToken ct)
    {
        var id = r.Id;
        var runtime = shell.Runtime;
        switch (r.Type)
        {
            case ControlTypes.Show:
                shell.RequestShow(Payload(r, AiHostJsonContext.Default.ShowRequest, optional: true)?.Page);
                return ControlPipe.Ok(id);

            case ControlTypes.GetStatus:
                return Ok(id, shell.BuildControlStatus(), AiHostJsonContext.Default.ControlStatus);

            case ControlTypes.ListApprovals:
                return Ok(id, new ApprovalList { Pending = runtime.Registry.PendingRequests.Select(ToPending).ToList() },
                    AiHostJsonContext.Default.ApprovalList);

            case ControlTypes.Approve:
                await runtime.Registry.ApproveAsync(Payload(r, AiHostJsonContext.Default.ApprovalDecision)!.RequestId, ct)
                    .ConfigureAwait(false);
                return ControlPipe.Ok(id);

            case ControlTypes.ConfirmCloudJob:
            {
                var confirm = Payload(r, AiHostJsonContext.Default.CloudJobConfirm)!;
                var gen = shell.Generation ?? throw new ApiException(ErrorCodes.FeatureDisabled, "Cloud rendering is not part of this version.");
                if (confirm.MaxCostUsd is null || string.IsNullOrEmpty(confirm.Backend))
                {
                    throw new ApiException(ErrorCodes.InvalidRequest, "A confirmation names the price, the ceiling and the provider the owner was shown.");
                }

                return Ok(id, gen.ConfirmCloudJob(confirm.JobId, confirm.EstimateUsd, confirm.MaxCostUsd, confirm.Backend), AiHostJsonContext.Default.GenerationJob);
            }

            case ControlTypes.DeclineCloudJob:
            {
                var decline = Payload(r, AiHostJsonContext.Default.CloudJobConfirm)!;
                var gen = shell.Generation ?? throw new ApiException(ErrorCodes.FeatureDisabled, "Cloud rendering is not part of this version.");
                return Ok(id, gen.DeclineCloudJob(decline.JobId), AiHostJsonContext.Default.GenerationJob);
            }

            case ControlTypes.ListCloudConfirmations:
                return Ok(id, new CloudConfirmList { Pending = (shell.Generation?.PendingCloudConfirmations() ?? []).ToList() },
                    AiHostJsonContext.Default.CloudConfirmList);

            case ControlTypes.Deny:
                await runtime.Registry.DenyAsync(Payload(r, AiHostJsonContext.Default.ApprovalDecision)!.RequestId, ct)
                    .ConfigureAwait(false);
                return ControlPipe.Ok(id);

            case ControlTypes.ListClients:
                var clients = await runtime.Registry.ListAsync(ct).ConfigureAwait(false);
                return Ok(id, new ClientList
                {
                    Clients = clients.Select(c => new ClientSummary
                    {
                        TokenId = c.TokenId, AppId = c.AppId, AppName = c.AppName, DeviceId = c.DeviceId,
                        DeviceName = shell.Remote.Devices.Find(c.DeviceId)?.Name,
                        CreatedAt = c.CreatedAt, LastUsedAt = c.LastUsedAt, Revoked = c.Revoked,
                        Paused = ControlOf(runtime, c.AppId).Paused,
                        Priority = ControlOf(runtime, c.AppId).Priority.ToWire(),
                        UseExternalModels = ControlOf(runtime, c.AppId).UseExternalModels,
                    }).ToList(),
                }, AiHostJsonContext.Default.ClientList);

            case ControlTypes.SetAppControl:
            {
                var cmd = Payload(r, AiHostJsonContext.Default.AppControlCommand)!;
                if (runtime.AppControls is not { } controls)
                {
                    return ControlPipe.Error(id, ErrorCodes.NotFound, "App controls are not available.");
                }

                if (cmd.Priority is not null && AppPriorityWire.Parse(cmd.Priority) is null)
                {
                    return ControlPipe.Error(id, ErrorCodes.InvalidRequest, "priority must be high, normal or low.");
                }

                if (cmd.Paused is not null || cmd.Priority is not null || cmd.UseExternalModels is null)
                {
                    await controls.SetAsync(cmd.AppId, cmd.Paused, AppPriorityWire.Parse(cmd.Priority), ct).ConfigureAwait(false);
                }

                if (cmd.UseExternalModels is { } useExternal)
                {
                    await controls.SetUseExternalModelsAsync(cmd.AppId, useExternal, ct).ConfigureAwait(false);
                }

                return ControlPipe.Ok(id);
            }

            // "Works with": backends are added and changed only here (the host window), never over HTTP.
            case ControlTypes.BackendsGet:
                return Ok(id, Backends(runtime).GetListing(), AiHostJsonContext.Default.BackendListing);

            case ControlTypes.MusicResultsInfoGet:
            {
                var (files, bytes) = shell.Music?.CountResults() ?? (0, 0L);
                return Ok(id, new MusicResultsInfo { Files = files, Bytes = bytes }, AiHostJsonContext.Default.MusicResultsInfo);
            }

            case ControlTypes.MusicClearResults:
            {
                var (files, bytes) = shell.Music?.ClearResults() ?? (0, 0L);
                return Ok(id, new MusicResultsInfo { Files = files, Bytes = bytes }, AiHostJsonContext.Default.MusicResultsInfo);
            }

            case ControlTypes.BackendsProbe:
                return Ok(id, await Backends(runtime).ProbeAsync(ct).ConfigureAwait(false), AiHostJsonContext.Default.BackendProbeListing);

            case ControlTypes.BackendsAdd:
                return Ok(id, await Backends(runtime).AddAsync(Payload(r, AiHostJsonContext.Default.BackendAddCommand)!, ct)
                    .ConfigureAwait(false), AiHostJsonContext.Default.BackendListing);

            case ControlTypes.BackendsRemove:
                return Ok(id, Backends(runtime).Remove(Payload(r, AiHostJsonContext.Default.BackendIdCommand)!.Id),
                    AiHostJsonContext.Default.BackendListing);

            case ControlTypes.BackendsSetEnabled:
                return Ok(id, await Backends(runtime).SetEnabledAsync(Payload(r, AiHostJsonContext.Default.BackendEnableCommand)!, ct)
                    .ConfigureAwait(false), AiHostJsonContext.Default.BackendListing);

            case ControlTypes.BackendsSetFallback:
                return Ok(id, Backends(runtime).SetFallbackToLocal(Payload(r, AiHostJsonContext.Default.BackendFallbackCommand)!.Enabled),
                    AiHostJsonContext.Default.BackendListing);

            case ControlTypes.BackendsRefresh:
                return Ok(id, await Backends(runtime).RefreshAsync(
                        Payload(r, AiHostJsonContext.Default.BackendIdCommand, optional: true)?.Id, ct).ConfigureAwait(false),
                    AiHostJsonContext.Default.BackendListing);

            case ControlTypes.BackendsSetKey:
                return Ok(id, await Backends(runtime).SetKeyAsync(Payload(r, AiHostJsonContext.Default.BackendKeyCommand)!, ct)
                    .ConfigureAwait(false), AiHostJsonContext.Default.BackendListing);

            case ControlTypes.BackendsSetModelFlags:
                return Ok(id, Backends(runtime).SetModelFlags(Payload(r, AiHostJsonContext.Default.BackendModelFlagsCommand)!),
                    AiHostJsonContext.Default.BackendListing);

            case ControlTypes.CloudRoutingGet:
                return Ok(id, CloudRouting(runtime).GetInfo(), AiHostJsonContext.Default.CloudRoutingInfo);

            case ControlTypes.CloudRoutingSetPolicy:
            {
                var routing = CloudRouting(runtime);
                var command = Payload(r, AiHostJsonContext.Default.CloudRoutingPolicyCommand)!;
                if (!Portal.AiHost.Core.Routing.CloudRoutingService.TryParsePolicy(command.Policy, out var policy))
                {
                    throw new ApiException(ErrorCodes.InvalidRequest, "The routing policy must be local_first, cloud_first or local_only.", "policy");
                }

                if (!routing.SetPolicy(policy))
                {
                    throw new ApiException(ErrorCodes.CloudRoutingBlocked,
                        "The routing policy was not changed. " + (routing.LedgerBlockedLine ?? "The cloud spend record could not be saved. Close any program that has the Host's data folder open and try again."),
                        Portal.AiHost.Core.Routing.CloudLedgerText.ErrorParam);
                }
                return Ok(id, routing.GetInfo(), AiHostJsonContext.Default.CloudRoutingInfo);
            }

            case ControlTypes.CloudRoutingSetCap:
            {
                var routing = CloudRouting(runtime);
                routing.SetMonthlyCap(Payload(r, AiHostJsonContext.Default.CloudRoutingCapCommand)!.MonthlyCap);
                return Ok(id, routing.GetInfo(), AiHostJsonContext.Default.CloudRoutingInfo);
            }

            case ControlTypes.CloudRoutingCheckLedger:
                return Ok(id, CloudRouting(runtime).CheckLedgerAgain(), AiHostJsonContext.Default.CloudRoutingInfo);

            case ControlTypes.PeerHostsGet:
                return Ok(id, PeerHosts(runtime).GetListing(), AiHostJsonContext.Default.PeerHostListing);

            case ControlTypes.PeerHostsPair:
                return Ok(id, await PeerHosts(runtime).PairAsync(Payload(r, AiHostJsonContext.Default.PeerPairCommand)!, ct)
                    .ConfigureAwait(false), AiHostJsonContext.Default.PeerHostListing);

            case ControlTypes.PeerHostsRemove:
                return Ok(id, PeerHosts(runtime).Remove(Payload(r, AiHostJsonContext.Default.PeerHostIdCommand)!.Id),
                    AiHostJsonContext.Default.PeerHostListing);

            case ControlTypes.PeerHostsSetEnabled:
            {
                var cmd = Payload(r, AiHostJsonContext.Default.PeerHostEnableCommand)!;
                return Ok(id, await PeerHosts(runtime).SetEnabledAsync(cmd.Id, cmd.Enabled, ct).ConfigureAwait(false),
                    AiHostJsonContext.Default.PeerHostListing);
            }

            case ControlTypes.PeerHostsTest:
                return Ok(id, await PeerHosts(runtime).TestAsync(Payload(r, AiHostJsonContext.Default.PeerHostIdCommand)!.Id, ct)
                    .ConfigureAwait(false), AiHostJsonContext.Default.PeerHostListing);

            case ControlTypes.ComfyUiGet:
                return Ok(id, ComfyUiBackend().GetConfig(), AiHostJsonContext.Default.ComfyUiConfig);

            case ControlTypes.ComfyUiSave:
                return Ok(id, await ComfyUiBackend().SaveConfigAsync(Payload(r, AiHostJsonContext.Default.ComfyUiSaveCommand)!, ct)
                    .ConfigureAwait(false), AiHostJsonContext.Default.ComfyUiConfig);

            case ControlTypes.ComfyUiTest:
                return Ok(id, await ComfyUiBackend().TestConnectionAsync(
                    Payload(r, AiHostJsonContext.Default.ComfyUiTestCommand, optional: true)?.Url, ct).ConfigureAwait(false),
                    AiHostJsonContext.Default.ComfyUiTestResult);

            case ControlTypes.ComfyUiImport:
                return Ok(id, ComfyUiBackend().ImportWorkflow(Payload(r, AiHostJsonContext.Default.ComfyUiImportCommand)!),
                    AiHostJsonContext.Default.ComfyUiConfig);

            case ControlTypes.ComfyUiRemove:
                return Ok(id, ComfyUiBackend().RemoveWorkflow(Payload(r, AiHostJsonContext.Default.ComfyUiRemoveCommand)!.Id),
                    AiHostJsonContext.Default.ComfyUiConfig);

            case ControlTypes.A1111Get:
                return Ok(id, A1111Backend().GetConfig(), AiHostJsonContext.Default.A1111Config);

            case ControlTypes.A1111Save:
                return Ok(id, await A1111Backend().SaveConfigAsync(Payload(r, AiHostJsonContext.Default.A1111SaveCommand)!, ct)
                    .ConfigureAwait(false), AiHostJsonContext.Default.A1111Config);

            case ControlTypes.A1111Test:
                return Ok(id, await A1111Backend().TestConnectionAsync(
                    Payload(r, AiHostJsonContext.Default.A1111TestCommand, optional: true)?.Url, ct).ConfigureAwait(false),
                    AiHostJsonContext.Default.A1111TestResult);

            case ControlTypes.RevokeClient:
                await runtime.Registry.RevokeAsync(Payload(r, AiHostJsonContext.Default.ClientRevoke)!.TokenId, ct)
                    .ConfigureAwait(false);
                return ControlPipe.Ok(id);

            // Tool tokens: minted and revoked only here (the host window), never over HTTP.
            case ControlTypes.ToolsGet:
                return Ok(id, Tools(runtime).ListToolTokens(), AiHostJsonContext.Default.ToolTokenListing);

            case ControlTypes.ToolsSetEnabled:
                await Tools(runtime).SetToolAccessAsync(Payload(r, AiHostJsonContext.Default.ToolAccessCommand)!.Enabled, ct)
                    .ConfigureAwait(false);
                return Ok(id, Tools(runtime).ListToolTokens(), AiHostJsonContext.Default.ToolTokenListing);

            case ControlTypes.ToolsCreate:
                return Ok(id, await Tools(runtime).CreateToolTokenAsync(Payload(r, AiHostJsonContext.Default.ToolTokenCreate)!, ct)
                    .ConfigureAwait(false), AiHostJsonContext.Default.ToolTokenCreated);

            case ControlTypes.ToolsRevoke:
                await Tools(runtime).RevokeToolTokenAsync(Payload(r, AiHostJsonContext.Default.ClientRevoke)!.TokenId, ct)
                    .ConfigureAwait(false);
                return Ok(id, Tools(runtime).ListToolTokens(), AiHostJsonContext.Default.ToolTokenListing);

            // HomeLab: a read-only status board. The list is saved by the host; the window only edits it.
            case ControlTypes.HomeLabGet:
                return Ok(id, HomeLab().List(), AiHostJsonContext.Default.HomeLabListing);

            case ControlTypes.HomeLabSave:
                try
                {
                    return Ok(id, HomeLab().Save(Payload(r, AiHostJsonContext.Default.HomeLabSaveCommand)!.Services),
                        AiHostJsonContext.Default.HomeLabListing);
                }
                catch (Portal.AiHost.Core.HomeLab.HomeLabException ex)
                {
                    return ControlPipe.Error(id, ErrorCodes.InvalidRequest, ex.Message);
                }

            case ControlTypes.HomeLabProbeNow:
                return Ok(id, await HomeLab().ProbeNowAsync(ct).ConfigureAwait(false), AiHostJsonContext.Default.HomeLabListing);

            case ControlTypes.ListModels:
                return Ok(id, await shell.Models.ListAsync(ct).ConfigureAwait(false), AiHostJsonContext.Default.ModelListing);

            case ControlTypes.StartDownload or ControlTypes.ResumeDownload:
                // Start on a paused model resumes from its partial file, exactly like resume.
                await shell.Models.StartAsync(Payload(r, AiHostJsonContext.Default.DownloadCommand)!.CatalogueId, ct).ConfigureAwait(false);
                return ControlPipe.Ok(id);

            case ControlTypes.PauseDownload:
                await shell.Models.PauseAsync(Payload(r, AiHostJsonContext.Default.DownloadCommand)!.CatalogueId).ConfigureAwait(false);
                return ControlPipe.Ok(id);

            case ControlTypes.CancelDownload:
            {
                var cmd = Payload(r, AiHostJsonContext.Default.DownloadCommand)!;
                await shell.Models.CancelAsync(cmd.CatalogueId, ct, cmd.DeletePartial ?? true).ConfigureAwait(false);
                return ControlPipe.Ok(id);
            }

            case ControlTypes.PauseAllDownloads:
                await shell.Models.PauseAllAsync().ConfigureAwait(false);
                return ControlPipe.Ok(id);

            case ControlTypes.ResumeAllDownloads:
                await shell.Models.ResumeAllAsync(ct).ConfigureAwait(false);
                return ControlPipe.Ok(id);

            case ControlTypes.ReorderDownload:
            {
                var cmd = Payload(r, AiHostJsonContext.Default.ReorderDownloadCommand)!;
                await shell.Models.ReorderDownloadAsync(cmd.CatalogueId, cmd.TargetIndex, ct).ConfigureAwait(false);
                return ControlPipe.Ok(id);
            }

            case ControlTypes.RemoveModel:
                var remove = Payload(r, AiHostJsonContext.Default.RemoveModelCommand)!;
                if (remove.StoreFolder is { Length: > 0 } oldFolder)
                {
                    await shell.Models.RemoveFromPreviousAsync(remove.CatalogueId, oldFolder, ct).ConfigureAwait(false);
                }
                else
                {
                    await shell.Models.RemoveAsync(remove.CatalogueId, ct, remove.SwitchToId, remove.RemoveDamaged).ConfigureAwait(false);
                    await shell.PushStatusAsync().ConfigureAwait(false);
                }
                return ControlPipe.Ok(id);

            case ControlTypes.VerifyModel:
                // Answers once the check has started; progress and the result arrive as event.store_progress.
                (await shell.Models.StartVerifyAsync(Payload(r, AiHostJsonContext.Default.VerifyModelCommand)!.CatalogueId, ct)
                    .ConfigureAwait(false)).Observe("model.verify");
                return ControlPipe.Ok(id);

            case ControlTypes.ImportModel:
            {
                // By default links the file(s) in place; copies into the store only when CopyIntoStore is true.
                var cmd = Payload(r, AiHostJsonContext.Default.ImportModelCommand)!;
                IReadOnlyList<string> paths = cmd.Paths is { Count: > 0 }
                    ? cmd.Paths
                    : string.IsNullOrWhiteSpace(cmd.Path) ? [] : [cmd.Path];
                var allowIncomplete = cmd.AllowIncomplete || (cmd.Paths is { Count: > 0 });
                (await shell.Models.StartImportAsync(paths, ct, cmd.CopyIntoStore, allowIncomplete)
                    .ConfigureAwait(false)).Observe("model.import");
                return ControlPipe.Ok(id);
            }

            case ControlTypes.RelinkModel:
            {
                var cmd = Payload(r, AiHostJsonContext.Default.RelinkModelCommand)!;
                IReadOnlyList<string> paths = cmd.Paths is { Count: > 0 }
                    ? cmd.Paths
                    : string.IsNullOrWhiteSpace(cmd.Path) ? [] : [cmd.Path];
                await shell.Models.RelinkAsync(cmd.CatalogueId, paths, ct).ConfigureAwait(false);
                await shell.PushStatusAsync().ConfigureAwait(false);
                return ControlPipe.Ok(id);
            }

            case ControlTypes.GroupSplitModels:
            {
                var grouped = await shell.Models.GroupSplitModelsAsync(ct).ConfigureAwait(false);
                await shell.PushStatusAsync().ConfigureAwait(false);
                return Ok(id, grouped, AiHostJsonContext.Default.GroupSplitModelsResult);
            }

            case ControlTypes.OpenStoreFolder:
                return Ok(id, new StoreFolderInfo { Path = shell.Models.StoreFolder() }, AiHostJsonContext.Default.StoreFolderInfo);

            case ControlTypes.ScanCleanup:
                return Ok(id, await shell.Models.ScanCleanupAsync(ct).ConfigureAwait(false), AiHostJsonContext.Default.CleanupScan);

            case ControlTypes.RunCleanup:
            {
                var cleaned = await shell.Models.CleanupAsync(Payload(r, AiHostJsonContext.Default.CleanupCommand)!.ItemIds, ct)
                    .ConfigureAwait(false);
                await shell.PushStatusAsync().ConfigureAwait(false);
                return Ok(id, cleaned, AiHostJsonContext.Default.CleanupResult);
            }

            case ControlTypes.MoveStore:
                (await shell.Models.StartMoveAsync(Payload(r, AiHostJsonContext.Default.MoveStoreCommand)!.ParentFolder, ct)
                    .ConfigureAwait(false)).Observe("model.move_store");
                return ControlPipe.Ok(id);

            case ControlTypes.CancelStoreOperation:
                shell.Models.CancelOperation();
                return ControlPipe.Ok(id);

            case ControlTypes.DiscoverScan:
            {
                var cmd = Payload(r, AiHostJsonContext.Default.DiscoveryScanCommand, optional: true);
                await shell.StartDiscoveryScanAsync(cmd?.DeepDriveScan ?? true, cmd?.Folder).ConfigureAwait(false);
                return ControlPipe.Ok(id);
            }

            case ControlTypes.DiscoverCancel:
                shell.Models.CancelDiscovery();
                return ControlPipe.Ok(id);

            case ControlTypes.DiscoverAddFolder:
            {
                var cmd = Payload(r, AiHostJsonContext.Default.DiscoveryFolderCommand)!;
                var folders = await shell.AddWatchedFolderAsync(cmd.Path, ct).ConfigureAwait(false);
                return Ok(id, new WatchedFoldersResult { Folders = folders }, AiHostJsonContext.Default.WatchedFoldersResult);
            }

            case ControlTypes.DiscoverRemoveFolder:
            {
                var cmd = Payload(r, AiHostJsonContext.Default.DiscoveryFolderCommand)!;
                var folders = shell.RemoveWatchedFolder(cmd.Path);
                return Ok(id, new WatchedFoldersResult { Folders = folders }, AiHostJsonContext.Default.WatchedFoldersResult);
            }

            case ControlTypes.ActivateModel:
                await shell.ActivateAsync(Payload(r, AiHostJsonContext.Default.ActivateModelCommand)!.CatalogueId, ct)
                    .ConfigureAwait(false);
                return ControlPipe.Ok(id);

            case ControlTypes.GetSettings:
                return Ok(id, shell.Settings.Current, AiHostJsonContext.Default.HostSettings);

            case ControlTypes.SetSettings:
            {
                var next = Payload(r, AiHostJsonContext.Default.HostSettings)!;
                var saved = SaveSettings(next);
                runtime.BumpRevision();
                await shell.Remote.ApplyAsync(next.Remote, ct).ConfigureAwait(false);
                // Performance limits apply at once: the planner re-plans and a loaded model reloads if it must.
                var applied = await runtime.ApplyPerformanceAsync(ct).ConfigureAwait(false);
                saved.PerformanceReloaded = applied.Reloaded.Count > 0 || applied.Unloaded.Count > 0
                    ? new PerformanceReloadInfo { Reloaded = applied.Reloaded.ToList(), Unloaded = applied.Unloaded.ToList() }
                    : null;
                return Ok(id, saved, AiHostJsonContext.Default.SettingsSaved);
            }

            case ControlTypes.GetPerformance:
            {
                var candidate = Payload(r, AiHostJsonContext.Default.HostSettings, optional: true);
                var view = await runtime.BuildPerformanceViewAsync(candidate, withStops: true, ct).ConfigureAwait(false);
                return Ok(id, view, AiHostJsonContext.Default.PerformanceView);
            }

            case ControlTypes.GetHealth:
                return Ok(id, await runtime.BuildHealthAsync(shell.Server is not null, ct).ConfigureAwait(false),
                    AiHostJsonContext.Default.HealthReport);

            case ControlTypes.ListEngines:
                if (shell.Engines is { } listed) await listed.RefreshHardwareAsync(ct).ConfigureAwait(false);
                return Ok(id, shell.Engines?.List() ?? new EngineListing(), AiHostJsonContext.Default.EngineListing);

            case ControlTypes.DownloadEngine:
            {
                var engines = shell.Engines
                    ?? throw new ControlPipeException(ErrorCodes.FeatureDisabled, "Engine downloads are not available.");
                var command = Payload(r, AiHostJsonContext.Default.DownloadEngineCommand)!;
                engines.Start(command.Id);
                return ControlPipe.Ok(id);
            }

            case ControlTypes.GetHardware or ControlTypes.ReprobeHardware:
            {
                if (r.Type == ControlTypes.ReprobeHardware)
                {
                    await shell.ReprobeHardwareAsync(ct).ConfigureAwait(false);
                }

                var status = shell.BuildControlStatus().Status;
                var hwCaps = runtime.HardwareInfo?.Invoke();
                var sacState = new Portal.AiHost.Platform.Windows.Security.WindowsSmartAppControlProbe().GetState();
                var encoders = shell.Generation is { } gen
                    ? await gen.ListEncodersAsync(ct).ConfigureAwait(false)
                    : new MediaEncoderList();
                var gpus = hwCaps?.Gpus is { Count: > 0 } capsGpus
                    ? capsGpus
                    : status.Hardware.Gpus.Select(g => new HardwareGpu
                    {
                        Name = g.Name,
                        Vendor = g.Vendor,
                        VramBytes = g.VramBytes,
                        DedicatedVramBytes = g.DedicatedVramBytes,
                        DedicatedVramFreeBytes = g.DedicatedVramFreeBytes,
                        SharedVramBytes = g.SharedVramBytes,
                        SharedVramFreeBytes = g.SharedVramFreeBytes,
                        IsUnifiedMemory = g.IsUnifiedMemory,
                    }).ToList();
                var hasNvidia = gpus.Any(g => string.Equals(g.Vendor, "nvidia", StringComparison.OrdinalIgnoreCase));
                var hasCudaInstalled = hwCaps?.AvailableFlavours.Any(f => f.Contains("cuda", StringComparison.OrdinalIgnoreCase)) == true;
                var sacEnforced = sacState == SmartAppControlState.Enforced;
                var view = new HardwareView
                {
                    Gpus = gpus,
                    Backends = hwCaps?.Backends ?? new Dictionary<string, string>(),
                    NvidiaCudaOffer = hasNvidia && !hasCudaInstalled && !sacEnforced,
                    SmartAppControlState = sacState.ToString().ToLowerInvariant(),
                    BlockedByWindowsReason = sacEnforced ? SmartAppControlPolicy.ShortBlockedReason : null,
                    Encoders = encoders,
                    LlamaFeatures = shell.GetLlamaFeatureCapabilities(),
                };
                return Ok(id, view, AiHostJsonContext.Default.HardwareView);
            }

            case ControlTypes.DownloadFlavour or ControlTypes.CancelFlavourDownload or ControlTypes.RemoveFlavour:
                return ControlPipe.Error(id, ErrorCodes.FeatureDisabled, "Optional engine downloads are not yet available in this build.");
            case ControlTypes.TryItChat:
            {
                var tryIt = Payload(r, AiHostJsonContext.Default.TryItRequest)!;
                using var mine = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var previous = Interlocked.Exchange(ref _tryIt, mine);
                CancelQuietly(previous);
                try
                {
                    var answer = await runtime.TryItChatAsync(tryIt.Request, mine.Token).ConfigureAwait(false);
                    return Ok(id, answer, AiHostJsonContext.Default.ChatCompletionResponse);
                }
                finally
                {
                    Interlocked.CompareExchange(ref _tryIt, null, mine);
                }
            }

            case ControlTypes.TryItStream:
            {
                var tryIt = Payload(r, AiHostJsonContext.Default.TryItRequest)!;
                var runId = tryIt.RunId ?? "";
                using var mine = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var previous = Interlocked.Exchange(ref _tryIt, mine);
                CancelQuietly(previous);
                var batch = new TryItBatcher(shell.Pipe, runId, TimeProvider.System);
                try
                {
                    var done = await runtime.TryItStreamAsync(tryIt.Request, runId, batch.Add, mine.Token).ConfigureAwait(false);
                    batch.Flush();
                    done.Chunks = batch.Sent;
                    return Ok(id, done, AiHostJsonContext.Default.TryItDone);
                }
                finally
                {
                    Interlocked.CompareExchange(ref _tryIt, null, mine);
                }
            }

            case ControlTypes.TryItCancel:
                CancelQuietly(Volatile.Read(ref _tryIt));
                return ControlPipe.Ok(id);

            case ControlTypes.GetActivity:
            {
                var known = (await runtime.Registry.ListAsync(ct).ConfigureAwait(false))
                    .GroupBy(c => c.AppId).ToDictionary(g => g.Key, g => g.First().AppName);
                known[Portal.AiHost.Core.Runtime.AiHostRuntime.TryItAppId] = "Try it";
                var apps = runtime.Activity.Snapshot(a => known.GetValueOrDefault(a));
                return Ok(id, new ActivityReport { Apps = apps }, AiHostJsonContext.Default.ActivityReport);
            }

            case ControlTypes.GetEventsFeed:
            {
                var items = runtime.BatchScheduler.GetReadOnlyFeed(50);
                return Ok(id, new EventsFeedReport
                {
                    PausedForGpu = runtime.BatchScheduler.IsPausedForInteractiveGpu,
                    Titles = items.Select(e => e.Title).ToList(),
                }, AiHostJsonContext.Default.EventsFeedReport);
            }

            case ControlTypes.DashboardGet:
                return Ok(id, Dashboard().Get(Payload(r, AiHostJsonContext.Default.DashboardGetRequest, optional: true)),
                    AiHostJsonContext.Default.DashboardSnapshot);

            case ControlTypes.DashboardExport:
                return Ok(id, Dashboard().Export(Payload(r, AiHostJsonContext.Default.DashboardExportRequest, optional: true)),
                    AiHostJsonContext.Default.DashboardExportResult);

            case ControlTypes.DashboardClear:
                return Ok(id, Dashboard().Clear(), AiHostJsonContext.Default.DashboardClearResult);

            case ControlTypes.DashboardPricesStatus:
                return Ok(id, Dashboard().PricesStatus(), AiHostJsonContext.Default.DashboardPricesStatus);

            case ControlTypes.DashboardPricesCreateTemplate:
                return Ok(id, Dashboard().CreatePricesTemplate(), AiHostJsonContext.Default.DashboardPricesStatus);

            case ControlTypes.OvernightGet:
                return OvernightReport(id);

            case ControlTypes.OvernightEnqueue:
                OvernightRunner().Enqueue(Payload(r, AiHostJsonContext.Default.OvernightEnqueueCommand)!);
                return OvernightReport(id);

            case ControlTypes.OvernightReorder:
            {
                var move = Payload(r, AiHostJsonContext.Default.OvernightReorderCommand)!;
                OvernightQueue().Reorder(move.Id, move.ToIndex);
                return OvernightReport(id);
            }

            case ControlTypes.OvernightRemove:
                await OvernightRunner().RemoveAsync(Payload(r, AiHostJsonContext.Default.OvernightItemCommand)!.Id).ConfigureAwait(false);
                return OvernightReport(id);

            case ControlTypes.OvernightClearFinished:
                OvernightQueue().ClearFinished();
                return OvernightReport(id);

            case ControlTypes.OvernightPause:
                OvernightRunner().Pause(Payload(r, AiHostJsonContext.Default.OvernightPauseCommand, optional: true)?.StopCurrent == true);
                return OvernightReport(id);

            case ControlTypes.OvernightResume:
                OvernightRunner().Resume();
                return OvernightReport(id);

            case ControlTypes.OvernightRunNow:
                OvernightRunner().RunNow();
                return OvernightReport(id);

            case ControlTypes.OvernightSaveSchedule:
                OvernightQueue().SaveSchedule(Payload(r, AiHostJsonContext.Default.OvernightSchedule)!);
                return OvernightReport(id);

            case ControlTypes.OvernightMarkReportRead:
                OvernightQueue().MarkReportRead();
                return OvernightReport(id);

            case ControlTypes.LoadEngine:
            {
                var kind = Payload(r, AiHostJsonContext.Default.EngineCommand, optional: true)?.Kind ?? ModelKinds.Chat;
                try
                {
                    await runtime.EnsureLoadedAsync(kind, ct, userInitiated: true).ConfigureAwait(false);
                    runtime.Residency.MarkOwnerChoice(kind);
                }
                finally
                {
                    await shell.PushStatusAsync().ConfigureAwait(false);
                }

                return ControlPipe.Ok(id);
            }

            case ControlTypes.CancelLoadEngine:
            {
                var kind = Payload(r, AiHostJsonContext.Default.EngineCommand, optional: true)?.Kind ?? ModelKinds.Chat;
                try
                {
                    await runtime.CancelLoadAsync(kind, ct).ConfigureAwait(false);
                }
                finally
                {
                    await shell.PushStatusAsync().ConfigureAwait(false);
                }

                return ControlPipe.Ok(id);
            }

            case ControlTypes.UnloadEngine:
            {
                // Stops the engine process only. Model files are never touched.
                var kind = Payload(r, AiHostJsonContext.Default.EngineCommand, optional: true)?.Kind ?? ModelKinds.Chat;
                await shell.Remote.ModelControl.OwnerChangedAsync(kind, ct).ConfigureAwait(false); // the owner's action wins
                await runtime.UnloadAsync(kind, ct).ConfigureAwait(false);
                await shell.PushStatusAsync().ConfigureAwait(false);
                return ControlPipe.Ok(id);
            }

            case ControlTypes.GetResidency:
                return Ok(id, runtime.BuildResidency(), AiHostJsonContext.Default.ResidencyStatus);

            case ControlTypes.NegotiationList:
                return Ok(id, shell.Negotiation?.Snapshot() ?? new NegotiationSnapshot(), AiHostJsonContext.Default.NegotiationSnapshot);

            case ControlTypes.NegotiationCancel:
            {
                // Pauses a download the negotiation started (its parts are kept); installed models are never touched.
                var cmd = Payload(r, AiHostJsonContext.Default.CancelNegotiationCommand)!;
                if (shell.Negotiation is not { } negotiation || !await negotiation.CancelByOwnerAsync(cmd.NegotiationId, ct).ConfigureAwait(false))
                {
                    return ControlPipe.Error(id, ErrorCodes.NotFound, "Unknown or finished negotiation.");
                }

                return ControlPipe.Ok(id);
            }

            case ControlTypes.LeasesList:
                return Ok(id, new ModelLeaseList { Leases = shell.Negotiation?.Leases.ListAll() ?? [] }, AiHostJsonContext.Default.ModelLeaseList);

            case ControlTypes.LeasesForceRelease:
            {
                var cmd = Payload(r, AiHostJsonContext.Default.ForceReleaseLeaseCommand)!;
                return shell.Negotiation?.ForceReleaseLease(cmd.LeaseId) == true
                    ? ControlPipe.Ok(id)
                    : ControlPipe.Error(id, ErrorCodes.NotFound, "Unknown or expired lease.");
            }

            case ControlTypes.UnloadModel:
            {
                // Stops one engine process only. Model files are never touched; a busy model needs force.
                var cmd = Payload(r, AiHostJsonContext.Default.UnloadModelCommand)!;
                var slot = !string.IsNullOrWhiteSpace(cmd.Slot) ? cmd.Slot
                    : runtime.BuildLoadedModels().FirstOrDefault(m => m.Slot != AiHostRuntime.GenerationSlot &&
                        string.Equals(m.ModelId, cmd.ModelId, StringComparison.Ordinal))?.Slot;
                if (slot is not null && !cmd.Force && runtime.Residency.ActiveRequests(slot) > 0)
                {
                    // Checked before the device's claim is touched, so a refusal changes nothing.
                    return ControlPipe.Error(id, ErrorCodes.ModelConflict, "The model is answering a request now. Try again when it is done.");
                }

                if (slot is not null)
                {
                    await shell.Remote.ModelControl.OwnerChangedAsync(slot, ct).ConfigureAwait(false); // the owner's action wins
                    shell.Negotiation?.OnSlotUnloadedByOwner(slot); // and ends apps' leases on it
                }

                await runtime.UnloadModelAsync(slot, cmd.ModelId, cmd.Force, ct).ConfigureAwait(false);
                await shell.PushStatusAsync().ConfigureAwait(false);
                return ControlPipe.Ok(id);
            }

            case ControlTypes.SetMemoryBudgetPercent:
            {
                var percent = GpuResidencyBudget.ClampPercent(Payload(r, AiHostJsonContext.Default.SetMemoryBudgetPercentCommand)!.Percent);
                var bytes = runtime.GpuBudgetBytesFor(percent);
                var next = JsonSerializer.Deserialize(
                    JsonSerializer.SerializeToUtf8Bytes(shell.Settings.Current, AiHostJsonContext.Default.HostSettings),
                    AiHostJsonContext.Default.HostSettings)!;
                next.GpuMemoryBudgetPercent = percent;
                if (bytes > 0)
                {
                    next.GpuMemoryLimitBytes = bytes; // the planner and GET /host/performance read the same cap
                }

                shell.Settings.Save(next);
                runtime.BumpRevision();
                var evicted = await runtime.EnforceGpuBudgetAsync(bytes, ct).ConfigureAwait(false);
                await runtime.ApplyPerformanceAsync(ct).ConfigureAwait(false);
                await shell.PushStatusAsync().ConfigureAwait(false);
                return Ok(id, new MemoryBudgetUpdatedResult { Percent = percent, BudgetBytes = bytes, EvictedModelIds = [.. evicted] },
                    AiHostJsonContext.Default.MemoryBudgetUpdatedResult);
            }

            case ControlTypes.RemoteGet:
                return Ok(id, shell.Remote.Snapshot(), AiHostJsonContext.Default.RemoteStatus);

            case ControlTypes.RemotePairStart:
                try
                {
                    return Ok(id, shell.Remote.StartPairing(), AiHostJsonContext.Default.PairingOfferInfo);
                }
                catch (InvalidOperationException ex)
                {
                    return ControlPipe.Error(id, ErrorCodes.FeatureDisabled, ex.Message);
                }

            case ControlTypes.RemotePairCancel:
                shell.Remote.CancelPairing();
                return ControlPipe.Ok(id);

            case ControlTypes.RemoteRotateRelayKey:
                return await shell.Remote.RotateRelayKeyAsync(ct).ConfigureAwait(false)
                    ? ControlPipe.Ok(id)
                    : ControlPipe.Error(id, ErrorCodes.InternalError, "The new relay access key could not be saved. Nothing was changed.");

            case ControlTypes.RemoteRemoveDevice:
                if (!shell.Remote.RemoveDevice(Payload(r, AiHostJsonContext.Default.RemoveDeviceCommand)!.DeviceId))
                {
                    return ControlPipe.Error(id, ErrorCodes.NotFound, "Unknown device.");
                }

                return ControlPipe.Ok(id);

            case ControlTypes.RemoteSetModelControl:
            {
                var cmd = Payload(r, AiHostJsonContext.Default.SetModelControlCommand)!;
                if (!shell.Remote.SetModelControl(cmd.DeviceId, cmd.Enabled))
                {
                    return ControlPipe.Error(id, ErrorCodes.NotFound, "Unknown device.");
                }

                return Ok(id, shell.Remote.Snapshot(), AiHostJsonContext.Default.RemoteStatus);
            }

            case ControlTypes.RemoteSetUseExternalModels:
            {
                var cmd = Payload(r, AiHostJsonContext.Default.SetModelControlCommand)!;
                if (!shell.Remote.Devices.SetUseExternalModels(cmd.DeviceId, cmd.Enabled))
                {
                    return ControlPipe.Error(id, ErrorCodes.NotFound, "Unknown device.");
                }

                return Ok(id, shell.Remote.Snapshot(), AiHostJsonContext.Default.RemoteStatus);
            }

            case ControlTypes.RemoteSetDeviceCapability:
            {
                var cmd = Payload(r, AiHostJsonContext.Default.SetDeviceCapabilityCommand)!;
                if (!DeviceCapabilities.IsValid(cmd.Capability))
                {
                    return ControlPipe.Error(id, ErrorCodes.InvalidRequest,
                        "capability must be chat, embeddings, images, video or voice.");
                }

                if (!shell.Remote.SetDeviceCapability(cmd.DeviceId, cmd.Capability, cmd.Allowed))
                {
                    return ControlPipe.Error(id, ErrorCodes.NotFound, "Unknown device.");
                }

                return Ok(id, shell.Remote.Snapshot(), AiHostJsonContext.Default.RemoteStatus);
            }

            case ControlTypes.RemoteTakeBack:
            {
                var kind = Payload(r, AiHostJsonContext.Default.TakeBackCommand)!.Kind;
                if (kind is not (ModelKinds.Chat or ModelKinds.Embedding))
                {
                    return ControlPipe.Error(id, ErrorCodes.InvalidRequest, "kind must be chat or embedding.");
                }

                await shell.Remote.ModelControl.TakeBackAsync(kind, ct).ConfigureAwait(false);
                return Ok(id, shell.Remote.Snapshot(), AiHostJsonContext.Default.RemoteStatus);
            }

            case ControlTypes.RemoteDevicePause:
            {
                var cmd = Payload(r, AiHostJsonContext.Default.PauseDeviceCommand)!;
                if (!shell.Remote.SetPaused(cmd.DeviceId, cmd.App, cmd.Paused))
                {
                    return ControlPipe.Error(id, ErrorCodes.NotFound, "Unknown device.");
                }

                return Ok(id, shell.Remote.Snapshot(), AiHostJsonContext.Default.RemoteStatus);
            }

            case ControlTypes.RemoteDeviceSettings:
            {
                var cmd = Payload(r, AiHostJsonContext.Default.SetDeviceSettingsCommand)!;
                if (!shell.Remote.SetDeviceSettings(cmd))
                {
                    return ControlPipe.Error(id, ErrorCodes.NotFound, "Unknown device.");
                }

                return Ok(id, shell.Remote.Snapshot(), AiHostJsonContext.Default.RemoteStatus);
            }

            case ControlTypes.RemoteDeviceRename:
            {
                var cmd = Payload(r, AiHostJsonContext.Default.RenameDeviceCommand)!;
                if (!shell.Remote.RenameDevice(cmd.DeviceId, cmd.Name))
                {
                    return ControlPipe.Error(id, ErrorCodes.NotFound, "Unknown device, or the name is empty.");
                }

                return Ok(id, shell.Remote.Snapshot(), AiHostJsonContext.Default.RemoteStatus);
            }

            case ControlTypes.ClientStatus:
                return Ok(id, shell.ClientMode.Snapshot(), AiHostJsonContext.Default.ClientModeStatus);

            case ControlTypes.ClientSetMode:
            {
                var mode = Payload(r, AiHostJsonContext.Default.SetModeCommand)!.Mode;
                if (mode is not (HostModes.Server or HostModes.Client))
                {
                    return ControlPipe.Error(id, ErrorCodes.InvalidRequest, "mode must be server or client.");
                }

                var status = await shell.ClientMode.SetModeAsync(mode, ct).ConfigureAwait(false);
                await shell.PushStatusAsync().ConfigureAwait(false);
                return Ok(id, status, AiHostJsonContext.Default.ClientModeStatus);
            }

            case ControlTypes.ClientSetFallback:
            {
                var fallback = Payload(r, AiHostJsonContext.Default.SetFallbackCommand)!.Fallback;
                if (fallback is not (ClientFallbackModes.None or ClientFallbackModes.Local))
                {
                    return ControlPipe.Error(id, ErrorCodes.InvalidRequest, "fallback must be none or local.");
                }

                shell.ClientMode.SetFallback(fallback);
                await shell.PushStatusAsync().ConfigureAwait(false);
                return Ok(id, shell.ClientMode.Snapshot(), AiHostJsonContext.Default.ClientModeStatus);
            }

            case ControlTypes.ClientSetRelayMode:
            {
                var relayMode = Payload(r, AiHostJsonContext.Default.SetRelayModeCommand)!.RelayMode;
                if (relayMode is not (RelayModes.Auto or RelayModes.Manual))
                {
                    return ControlPipe.Error(id, ErrorCodes.InvalidRequest, "relay mode must be auto or manual.");
                }

                shell.ClientMode.SetRelayMode(relayMode);
                return Ok(id, shell.ClientMode.Snapshot(), AiHostJsonContext.Default.ClientModeStatus);
            }

            case ControlTypes.ClientUseRelay:
                shell.ClientMode.SetUseRelay(Payload(r, AiHostJsonContext.Default.UseRelayCommand)!.Enabled);
                return Ok(id, shell.ClientMode.Snapshot(), AiHostJsonContext.Default.ClientModeStatus);

            case ControlTypes.ClientPromptShown:
                shell.ClientMode.MarkPromptShown();
                return Ok(id, shell.ClientMode.Snapshot(), AiHostJsonContext.Default.ClientModeStatus);

            case ControlTypes.ClientPair:
            {
                var cmd = Payload(r, AiHostJsonContext.Default.PairCommand)!;
                var result = await shell.ClientMode.PairAsync(cmd, ct).ConfigureAwait(false);
                if (result.Ok)
                {
                    await shell.PushStatusAsync().ConfigureAwait(false);
                }

                return Ok(id, result, AiHostJsonContext.Default.PairResult);
            }

            case ControlTypes.ClientUnpair:
            {
                var status = await shell.ClientMode.UnpairAsync(ct).ConfigureAwait(false);
                await shell.PushStatusAsync().ConfigureAwait(false);
                return Ok(id, status, AiHostJsonContext.Default.ClientModeStatus);
            }

            case ControlTypes.ClientRemoteModels:
            {
                var models = shell.ClientMode.Models;
                if (models is null)
                {
                    return Ok(id, NotClient(), AiHostJsonContext.Default.RemoteModelsAnswer);
                }

                return Ok(id, await models.ListAsync(ct).ConfigureAwait(false), AiHostJsonContext.Default.RemoteModelsAnswer);
            }

            case ControlTypes.ClientRemoteLoad:
            {
                var cmd = Payload(r, AiHostJsonContext.Default.DeviceLoadRequest)!;
                var models = shell.ClientMode.Models;
                return Ok(id, models is null ? NotClient() : await models.LoadAsync(cmd.ModelId, cmd.Placement, ct).ConfigureAwait(false),
                    AiHostJsonContext.Default.RemoteModelsAnswer);
            }

            case ControlTypes.ClientRemoteUnload:
            {
                var cmd = Payload(r, AiHostJsonContext.Default.DeviceUnloadRequest)!;
                var models = shell.ClientMode.Models;
                return Ok(id, models is null ? NotClient() : await models.UnloadAsync(cmd.ModelId, ct).ConfigureAwait(false),
                    AiHostJsonContext.Default.RemoteModelsAnswer);
            }

            case ControlTypes.ClientRemotePlacement:
            {
                var cmd = Payload(r, AiHostJsonContext.Default.RemotePlacementCommand, optional: true);
                var models = shell.ClientMode.Models;
                RemoteModelsAnswer answer;
                if (models is null)
                {
                    answer = NotClient();
                }
                else if (cmd?.Set is { } set)
                {
                    answer = await models.SetPlacementAsync(set, ct).ConfigureAwait(false);
                }
                else
                {
                    answer = await models.GetPlacementsAsync(ct).ConfigureAwait(false);
                }

                return Ok(id, answer, AiHostJsonContext.Default.RemoteModelsAnswer);
            }

            case ControlTypes.ClientAppModel:
            {
                var cmd = Payload(r, AiHostJsonContext.Default.AppModelCommand, optional: true);
                var store = shell.ClientMode.AppModels;
                if (store is null)
                {
                    return ControlPipe.Error(id, ErrorCodes.InvalidRequest, "App models are not available.");
                }

                if (!string.IsNullOrEmpty(cmd?.AppId) && !store.Set(cmd.AppId, cmd.ModelId))
                {
                    return ControlPipe.Error(id, ErrorCodes.InvalidRequest, "That app or model id is not valid.");
                }

                return Ok(id, new AppModelList
                {
                    Apps = store.All().OrderBy(p => p.Key, StringComparer.Ordinal)
                        .Select(p => new AppModelEntry { AppId = p.Key, ModelId = p.Value }).ToList(),
                }, AiHostJsonContext.Default.AppModelList);
            }

            // Settings > Works with > Cloud rendering. The key goes in once and never comes back.
            case Portal.AiHost.Core.CloudSettings.CloudSettingsMessageTypes.Get:
                return Ok(id, Portal.AiHost.Core.CloudSettings.CloudSettingsApi.Answer(CloudRender()),
                    Portal.AiHost.Core.CloudSettings.CloudSettingsJsonContext.Default.CloudSettingsAnswer);

            case Portal.AiHost.Core.CloudSettings.CloudSettingsMessageTypes.Save:
                return Ok(id, Portal.AiHost.Core.CloudSettings.CloudSettingsApi.Save(CloudRender(),
                    Payload(r, Portal.AiHost.Core.CloudSettings.CloudSettingsJsonContext.Default.CloudSettingsSaveCommand)!,
                    cap => CloudRouting(runtime).SetMonthlyCap(cap)),
                    Portal.AiHost.Core.CloudSettings.CloudSettingsJsonContext.Default.CloudSettingsAnswer);

            case Portal.AiHost.Core.CloudSettings.CloudSettingsMessageTypes.SaveKey:
                return Ok(id, Portal.AiHost.Core.CloudSettings.CloudSettingsApi.SaveKey(CloudRender(),
                    Payload(r, Portal.AiHost.Core.CloudSettings.CloudSettingsJsonContext.Default.CloudKeyCommand)!),
                    Portal.AiHost.Core.CloudSettings.CloudSettingsJsonContext.Default.CloudSettingsAnswer);

            case Portal.AiHost.Core.CloudSettings.CloudSettingsMessageTypes.ClearKey:
                return Ok(id, Portal.AiHost.Core.CloudSettings.CloudSettingsApi.ClearKey(CloudRender()),
                    Portal.AiHost.Core.CloudSettings.CloudSettingsJsonContext.Default.CloudSettingsAnswer);

            case Portal.AiHost.Core.CloudSettings.CloudSettingsMessageTypes.Test:
                return Ok(id, await Portal.AiHost.Core.CloudSettings.CloudSettingsApi.TestAsync(CloudRender(), ct).ConfigureAwait(false),
                    Portal.AiHost.Core.CloudSettings.CloudSettingsJsonContext.Default.CloudSettingsAnswer);

            case ControlTypes.SetTrayLabels:
                shell.UpdateTrayLabels(Payload(r, AiHostJsonContext.Default.TrayLabelsCommand)!);
                return ControlPipe.Ok(id);

            case ControlTypes.Quit:
                // Answer first, then quit, so the window sees the acknowledgement.
                Task.Run(async () =>
                {
                    await Task.Delay(50, CancellationToken.None).ConfigureAwait(false);
                    shell.RequestQuit();
                }, CancellationToken.None).Observe("host.quit");
                return ControlPipe.Ok(id);

            default:
                return ControlPipe.Error(id, ErrorCodes.NotFound, "Unknown control message.");
        }
    }

    /// <summary>
    /// Saves settings. Idle unload and the performance limits apply at once; a new models folder at the next host start.
    /// A new models folder never moves or deletes the models already downloaded: they stay where they are.
    /// </summary>
    internal SettingsSaved SaveSettings(HostSettings next)
    {
        var old = shell.Settings.Current;
        next.Mode = old.Mode; // Host-owned: only client.setmode changes the mode.
        next.ClientFallback = old.ClientFallback; // Host-owned: client.setfallback.
        next.FallbackPromptShown = old.FallbackPromptShown;
        next.RelayMode = old.RelayMode; // Host-owned: client.setrelaymode.
        next.BatchOvernightStartHour = Math.Clamp(next.BatchOvernightStartHour, 0, 23);
        next.BatchOvernightEndHour = Math.Clamp(next.BatchOvernightEndHour, 0, 23);
        next.Llama ??= new LlamaFeatureSettings();
        next.Llama.RouterMaxModels = Math.Clamp(next.Llama.RouterMaxModels, 1, 8);
        var folderChanged = !string.Equals(old.ModelsFolder ?? "", next.ModelsFolder ?? "", StringComparison.OrdinalIgnoreCase);
        var refused = folderChanged ? CheckModelsFolder(next.ModelsFolder, shell.Store?.Location.Path) : null;
        if (refused is not null)
        {
            next.ModelsFolder = old.ModelsFolder; // the other settings still save
            folderChanged = false;
        }

        // Host-owned: earlier store folders stay listed (and removable) after a change; nothing is moved or deleted.
        var previous = new List<string>(old.PreviousStoreFolders ?? []);
        if (folderChanged && shell.Store?.Location.Path is { } currentRoot
            && !previous.Contains(currentRoot, StringComparer.OrdinalIgnoreCase))
        {
            previous.Insert(0, currentRoot);
        }

        next.PreviousStoreFolders = previous.Count == 0 ? null : previous.Take(MaxPreviousStoreFolders).ToList();
        next.WatchedModelFolders = old.WatchedModelFolders;
        shell.Settings.Save(next);
        var restart = folderChanged;
        return new SettingsSaved
        {
            ModelsFolderChanged = folderChanged,
            AppliesAtRestart = restart,
            FolderRefused = refused,
            Note = folderChanged
                ? $"New downloads go to the '{ModelStore.UserFolderName}' folder inside the new folder after the host restarts. "
                  + "Models already downloaded are not moved or deleted; they stay listed so you can remove them."
                : null,
        };
    }

    private static RemoteModelsAnswer NotClient() => new()
    {
        Ok = false,
        ErrorCode = "not_client",
        Message = "This computer is not using another PC.",
    };

    /// <summary>Earlier models folders kept in settings.</summary>
    internal const int MaxPreviousStoreFolders = 5;

    /// <summary>Why a chosen models folder cannot be used, or null. Reads only; nothing is created.</summary>
    internal static string? CheckModelsFolder(string? chosen, string? currentStoreRoot)
    {
        if (string.IsNullOrEmpty(chosen))
        {
            return null; // back to the default folder
        }

        if (!Path.IsPathFullyQualified(chosen))
        {
            return "Pick a full folder path, for example D:\\Models.";
        }

        if (ModelStore.CheckParentFolder(chosen) is { } reason)
        {
            return reason;
        }

        if (currentStoreRoot is not null)
        {
            var full = Path.GetFullPath(chosen).TrimEnd(Path.DirectorySeparatorChar);
            var current = Path.GetFullPath(currentStoreRoot).TrimEnd(Path.DirectorySeparatorChar);
            if (full.Equals(current, StringComparison.OrdinalIgnoreCase)
                || full.StartsWith(current + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                return "That folder is inside the current models folder. Pick a folder outside it.";
            }
        }

        return null;
    }

    /// <summary>
    /// Publisher shown in the approval prompt: the display name from a Store or Inbox package, set by the identity
    /// resolver. Never taken from the caller's own file version info, which any exe can fill in.
    /// </summary>
    internal static string? PublisherOf(CallerIdentity caller) =>
        caller.Verified && !string.IsNullOrWhiteSpace(caller.PackagePublisher) ? caller.PackagePublisher : null;

    internal static PendingApproval ToPending(AccessRequestInfo info) => new()
    {
        Publisher = PublisherOf(info.Caller),
        RequestId = info.RequestId,
        AppId = info.AppId,
        AppName = info.AppName,
        AppVersion = info.AppVersion,
        Reason = info.Reason,
        CallerIdentity = info.Caller.Remote is { } remote
            ? "unverified: an app on the paired device " + remote.Name
            : info.Caller.PackageFamilyName ?? info.Caller.ExePath ?? "process " + info.Caller.ProcessId,
        DeviceName = info.Caller.Remote?.Name,
        CallerVerified = info.Caller.Verified,
        CallerPortalApp = info.Caller.Verified && info.Caller.PortalApp,
        ExpiresAt = info.ExpiresAt,
    };

    private static ControlEnvelope Ok<T>(string? id, T value, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> info) =>
        ControlPipe.Ok(id, JsonSerializer.SerializeToElement(value, info));

    private Portal.AiHost.Core.Dashboard.DashboardService Dashboard() =>
        shell.Dashboard ?? throw new ApiException(ErrorCodes.FeatureDisabled, "The dashboard is not available.");

    private Portal.AiHost.Core.Overnight.OvernightQueueService OvernightQueue() =>
        shell.OvernightQueue ?? throw new ApiException(ErrorCodes.FeatureDisabled, "The overnight queue is not available.");

    private Portal.AiHost.Core.Overnight.OvernightQueueRunner OvernightRunner() =>
        shell.Overnight ?? throw new ApiException(ErrorCodes.FeatureDisabled, "The overnight queue is not available.");

    private ControlEnvelope OvernightReport(string? id) =>
        Ok(id, OvernightRunner().Report(), AiHostJsonContext.Default.OvernightQueueReport);

    private Portal.AiHost.Core.HomeLab.HomeLabCenter HomeLab() =>
        shell.HomeLab ?? throw new ControlPipeException(ErrorCodes.FeatureDisabled, "HomeLab is not available yet.");

    private static Portal.AiHost.Core.Auth.IToolTokens Tools(Portal.AiHost.Core.Runtime.AiHostRuntime runtime) =>
        runtime.Registry as Portal.AiHost.Core.Auth.IToolTokens ??
        throw new ApiException(ErrorCodes.FeatureDisabled, "Tool tokens are not available.");

    private static Portal.AiHost.Core.Backends.ExternalBackendHub Backends(Portal.AiHost.Core.Runtime.AiHostRuntime runtime) =>
        runtime.ExternalBackends ?? throw new ApiException(ErrorCodes.FeatureDisabled, "Working with other apps is not available.");

    private static Portal.AiHost.Core.Routing.CloudRoutingService CloudRouting(Portal.AiHost.Core.Runtime.AiHostRuntime runtime) =>
        runtime.CloudRouting ?? throw new ApiException(ErrorCodes.FeatureDisabled, "Cloud routing is not available.");

    private static Portal.AiHost.Core.Remote.Peers.PeerHostHub PeerHosts(Portal.AiHost.Core.Runtime.AiHostRuntime runtime) =>
        runtime.PeerHosts ?? throw new ApiException(ErrorCodes.FeatureDisabled, "Paired peer host backends are not available.");

    private Portal.AiHost.Core.Backends.ComfyUi.ComfyUiBackend ComfyUiBackend() =>
        shell.ComfyUi ?? throw new ApiException(ErrorCodes.FeatureDisabled, "ComfyUI backend is not available.");

    private Portal.AiHost.Core.Cloud.CloudRenderService CloudRender() =>
        shell.CloudRender ?? throw new ApiException(ErrorCodes.FeatureDisabled, "Cloud rendering is not available.");

    private Portal.AiHost.Core.Backends.A1111.A1111Backend A1111Backend() =>
        shell.A1111 ?? throw new ApiException(ErrorCodes.FeatureDisabled, "Automatic1111 / Forge backend is not available.");

    private static T? Payload<T>(ControlEnvelope r, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> info, bool optional = false)
        where T : class
    {
        if (r.Payload is not { ValueKind: JsonValueKind.Object } p)
        {
            return optional ? null : throw new ControlPipeException(ErrorCodes.InvalidRequest, "This message needs a payload.");
        }

        return p.Deserialize(info) ?? throw new ControlPipeException(ErrorCodes.InvalidRequest, "This message needs a payload.");
    }

    private static AppControl ControlOf(Portal.AiHost.Core.Runtime.AiHostRuntime runtime, string appId) =>
        runtime.AppControls?.Get(appId) ?? AppControl.Default;
}
