using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Catalogue;
using Portal.AiHost.Core.Negotiation;
using Portal.AiHost.Core.Runtime;
using Portal.AiHost.Platform.Windows.Pipes;

namespace PortalAIHost.Service;

/// <summary>
/// The host's side of model negotiation. Reads the model listing, the signed list and the residency pool; loads through
/// the existing load paths (Model control for devices, the runtime for apps on this PC); downloads through the existing
/// downloader. Nothing here deletes, moves or overwrites a file: a cancel only pauses a download, keeping its parts.
/// </summary>
internal sealed class ShellNegotiationHost(HostShell shell, Func<bool> isStoreBuild) : INegotiationHost
{
    /// <summary>Rough read speed for the load-time estimate of the "fast" ranking (bytes per second).</summary>
    private const double LoadBytesPerSecond = 1.5e9;

    public NegotiationHostState State(NegotiationCaller caller)
    {
        var settings = shell.Settings.Current;
        var device = caller.DeviceId is { } id ? shell.Remote?.Devices.Find(id) : null;
        return new NegotiationHostState
        {
            AppName = shell.AppNameOf(caller.AppId),
            AppPaused = shell.AppControls?.Get(caller.AppId).Paused == true,
            GamingPaused = shell.Runtime.GamingPaused?.Invoke() == true,
            RemoteGranted = device?.ModelControl == true,
            AllowedModels = device?.AllowedModels,
            DeniedCapabilities = device?.DeniedCapabilities,
            IsStoreBuild = isStoreBuild(),
            Settings = settings,
        };
    }

    public async Task<NegotiationInventory> InventoryAsync(NegotiationCaller caller, string kind, CancellationToken ct)
    {
        var listing = await shell.Models.ListAsync(ct).ConfigureAwait(false);
        var runtime = shell.Runtime;
        var residency = runtime.BuildResidency();
        var ready = residency.LoadedModels
            .Where(m => m.ModelId is not null && m.State is LoadedModelStates.Ready or LoadedModelStates.Busy && m.Slot != AiHostRuntime.GenerationSlot)
            .GroupBy(m => m.ModelId!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.OrderBy(m => m.Slot, StringComparer.Ordinal).First(), StringComparer.Ordinal);
        var engineOk = kind is not (ModelKinds.Image or ModelKinds.Video) || shell.Models.ImageVideoEnginePresent?.Invoke() != false;

        var candidates = new List<NegotiationCandidate>();
        foreach (var m in listing.Models)
        {
            if (!string.Equals(m.Kind, kind, StringComparison.Ordinal) || m.ComingSoon || m.Missing || m.Damaged ||
                m.UnsupportedReason is not null || m.StoreFolder is not null)
            {
                continue;
            }

            var entry = shell.CatalogueEntry(m.Id);
            CandidateAvailability availability;
            string? slot = null;
            if (m.Installed)
            {
                if (ready.TryGetValue(m.Id, out var loaded))
                {
                    availability = CandidateAvailability.Resident;
                    slot = loaded.Slot;
                }
                else
                {
                    availability = CandidateAvailability.Installed;
                }
            }
            else if (entry is not null && listing.CatalogueAvailable)
            {
                availability = CandidateAvailability.Catalogue;
            }
            else
            {
                continue;
            }

            var memory = m.MemoryNeededBytes > 0 ? m.MemoryNeededBytes : m.SizeBytes;
            candidates.Add(new NegotiationCandidate
            {
                ModelId = m.Id,
                DisplayName = m.DisplayName,
                Kind = m.Kind,
                Availability = availability,
                Slot = slot,
                Quality = entry?.Quality ?? m.Quality,
                ContextMax = entry?.ContextMax ?? 0,
                Capabilities = CapabilitiesOf(entry),
                FitsHardware = m.FitsThisPc,
                EstimatedReadySec = availability == CandidateAvailability.Resident ? 0 : 2 + memory / LoadBytesPerSecond,
                BytesTotal = entry?.TotalBytes ?? m.SizeBytes,
                MemoryBytes = memory,
                LicenceSpdx = entry?.Licence.Spdx is { Length: > 0 } spdx ? spdx : m.LicenceName,
                LicenceUrl = entry?.Licence.Url is { Length: > 0 } url ? url : m.LicenceUrl,
                CommercialOk = entry?.Licence.CommercialOk ?? m.CommercialOk,
                StoreAllowed = entry?.IsStoreAllowed ?? false,
                ClickThroughRequired = entry?.Licence.ClickThroughRequired == true,
                Downloadable = entry?.IsDownloadable == true,
                EngineAvailable = engineOk,
            });
        }

        return new NegotiationInventory
        {
            Candidates = candidates,
            CatalogueAvailable = listing.CatalogueAvailable,
            FreeDiskBytes = listing.FreeBytes > 0 ? listing.FreeBytes : null,
            Residents = runtime.ResidentsSnapshot(),
            GpuBudgetBytes = residency.VramBudgetBytes,
            VramPlannedBytes = residency.VramPlannedBytes,
            RamLimitBytes = residency.RamLimitBytes > 0 ? residency.RamLimitBytes : null,
            RamPlannedBytes = residency.RamPlannedBytes,
        };
    }

    internal static IReadOnlyCollection<string> CapabilitiesOf(CatalogueEntry? entry)
    {
        if (entry is null)
        {
            return [];
        }

        var caps = new List<string>();
        if (entry.Features.Tools)
        {
            caps.Add(NegotiationNeeds.Tools);
        }

        if (entry.Features.JsonSchema)
        {
            caps.Add(NegotiationNeeds.JsonSchema);
        }

        if (entry.Features.Reasoning)
        {
            caps.Add(NegotiationNeeds.Reasoning);
        }

        if (entry.IsVision)
        {
            caps.Add(NegotiationNeeds.Vision);
        }

        return caps;
    }

    public async Task<string> LoadAsync(NegotiationCaller caller, string modelId, int rank, CancellationToken ct)
    {
        var runtime = shell.Runtime;
        var pool = runtime.Residency;
        var resolved = await new ShellModelHost(shell).ResolveAsync(modelId, ct).ConfigureAwait(false)
            ?? throw new ApiException(ErrorCodes.ModelNotInstalled, "That model is not installed.");
        var kind = resolved.Kind;
        var second = ModelSlots.Second(kind);

        if (caller.DeviceId is { } deviceId)
        {
            // A device loads through Model control: its grant, its allowed list and the conflict rules all apply.
            var remote = shell.Remote ?? throw new ApiException(ErrorCodes.ModelControlRequired, "Model control is not available.");
            pool.SetLoadRequester(kind, rank);
            pool.SetLoadRequester(second, rank);
            try
            {
                await remote.ModelControl.LoadAsync(deviceId, new DeviceLoadRequest { ModelId = modelId }, ct).ConfigureAwait(false);
            }
            finally
            {
                pool.SetLoadRequester(kind, null);
                pool.SetLoadRequester(second, null);
            }

            var loadedSlot = runtime.GetActive(second)?.ModelId == modelId ? second : kind;
            pool.MarkLoadedFor(loadedSlot, rank);
            return loadedSlot;
        }

        // An app on this PC: the model already chosen in a slot is simply loaded. Otherwise it goes to the kind's second
        // slot when no device holds it and nothing there is busy, leased or inside the swap cooldown. The PC's own choice
        // in the first slot is never replaced by an app.
        string slot;
        if (runtime.GetActive(kind)?.ModelId == modelId)
        {
            slot = kind;
        }
        else if (runtime.GetActive(second)?.ModelId == modelId)
        {
            slot = second;
        }
        else if (runtime.HasSecondSlot(kind) && shell.Remote?.ModelControl.HasClaim(second) != true &&
            pool.ActiveRequests(second) == 0 && pool.ActiveLeases(second) == 0 &&
            !(pool.HolderOf(second) is { } holder &&
                NegotiationFairness.IsCooldownProtected(holder.Rank, holder.Since, rank, pool.Time.GetUtcNow())))
        {
            if (runtime.GetActive(second) is not null && runtime.EngineStateOf(second) is not (EngineState.Stopped or EngineState.Failed or null))
            {
                await runtime.UnloadAsync(second, ct).ConfigureAwait(false); // engine stop of slot 2 only; files untouched
            }

            pool.ClearHolder(second);
            await runtime.SetActiveAsync(second, resolved, ct).ConfigureAwait(false);
            slot = second;
        }
        else
        {
            throw new ApiException(ErrorCodes.ModelConflict, "Another model is using the slot this model needs.");
        }

        pool.SetLoadRequester(slot, rank);
        try
        {
            await runtime.EnsureLoadedAsync(slot, ct).ConfigureAwait(false);
        }
        finally
        {
            pool.SetLoadRequester(slot, null);
        }

        if (runtime.GetActive(slot)?.ModelId != modelId)
        {
            throw new ApiException(ErrorCodes.ModelConflict, "The model was changed on the PC.");
        }

        pool.MarkLoadedFor(slot, rank);
        await shell.PushStatusAsync().ConfigureAwait(false);
        return slot;
    }

    public async Task StartDownloadAsync(string modelId, CancellationToken ct)
    {
        try
        {
            await shell.Models.StartAsync(modelId, ct).ConfigureAwait(false); // the existing downloader: unique parts, verified, never overwrites
        }
        catch (ControlPipeException ex)
        {
            throw new ApiException(ex.Code, ex.Message);
        }
    }

    public async Task<NegotiationDownloadStatus?> DownloadStatusAsync(string modelId, CancellationToken ct)
    {
        var listing = await shell.Models.ListAsync(ct).ConfigureAwait(false);
        var m = listing.Models.FirstOrDefault(x => x.Id == modelId && x.StoreFolder is null);
        return m is null ? null : new NegotiationDownloadStatus(m.Installed && !m.Damaged, m.DownloadState, m.BytesDone, m.SizeBytes);
    }

    public Task PauseDownloadAsync(string modelId, CancellationToken ct) => shell.Models.PauseAsync(modelId);
}
