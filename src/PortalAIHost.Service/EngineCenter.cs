using System.Collections.Concurrent;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Engine.Flavours;
using Portal.AiHost.Engine.Hardware;
using Portal.AiHost.Platform.Windows.Pipes;
using SmartAppControlState = Portal.AiHost.Engine.Hardware.SmartAppControlState;

namespace PortalAIHost.Service;

/// <summary>
/// The Engine downloads list: which pinned engine flavours are installed, available, blocked by Windows or not
/// published yet, and one-at-a-time downloads into the host's own engines folder. Downloads never touch existing
/// files: the store downloads to a .part name, checks size and hash, extracts into a new staging folder and only
/// then renames it into place.
/// </summary>
internal sealed class EngineCenter
{
    private readonly IReadOnlyList<FlavourEntry> _manifest;
    private readonly FlavourStore _store;
    private readonly FlavourDownloader _downloader;
    private readonly Func<SmartAppControlState> _sac;
    private readonly Func<EngineDownloadEvent, Task> _push;
    private readonly ConcurrentDictionary<string, string> _busy = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _failed = new(StringComparer.Ordinal);
    private readonly IHardwareProbe? _probe;
    private readonly TimeSpan _probeEvery;
    private readonly Func<DateTime> _now;
    private readonly SemaphoreSlim _probeGate = new(1, 1);
    private DateTime _probedAt = DateTime.MinValue;
    private volatile string? _fingerprint;
    private volatile bool _nvidia;

    public EngineCenter(IReadOnlyList<FlavourEntry> manifest, FlavourStore store, FlavourDownloader downloader,
        Func<SmartAppControlState> smartAppControl, Func<EngineDownloadEvent, Task> push,
        IHardwareProbe? probe = null, TimeSpan? probeEvery = null, Func<DateTime>? now = null)
    {
        _probe = probe;
        _probeEvery = probeEvery ?? TimeSpan.FromSeconds(30);
        _now = now ?? (() => DateTime.UtcNow);
        _manifest = manifest;
        _store = store;
        _downloader = downloader;
        _sac = smartAppControl;
        _push = push;
    }

    public string Folder => _store.Root;

    /// <summary>True for flavours that load unsigned CUDA libraries, which Smart App Control can stop.</summary>
    private static bool NeedsCuda(FlavourEntry e) => e.Id.Contains("cuda", StringComparison.OrdinalIgnoreCase);

    private bool IsInstalled(FlavourEntry e)
    {
        try
        {
            return File.Exists(Path.Combine(_store.VersionFolder(e), FlavourStore.MarkerFileName));
        }
        catch (IOException)
        {
            return false;
        }
    }

    private string? BlockedReason(FlavourEntry e) =>
        NeedsCuda(e) && _sac() == SmartAppControlState.On ? BackendSelector.BlockedByWindows : null;

    /// <summary>
    /// Probes the hardware again (at most once per interval unless <paramref name="force"/> is true). When the fingerprint
    /// differs from the last one, which means a GPU or driver change, the failure notes are cleared so the list is made
    /// afresh for the new hardware.
    /// </summary>
    public async Task RefreshHardwareAsync(CancellationToken ct, bool force = false)
    {
        if (_probe is null) return;
        await _probeGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!force && _now() - _probedAt < _probeEvery) return;
            HardwareProfile profile;
            try
            {
                profile = await _probe.ProbeAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return; // Keep the last answer; try again next time.
            }

            _probedAt = _now();
            if (_fingerprint is not null && _fingerprint != profile.Fingerprint) _failed.Clear();
            _fingerprint = profile.Fingerprint;
            _nvidia = profile.Gpus.Any(g => string.Equals(g.Vendor, "nvidia", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            _probeGate.Release();
        }
    }

    public EngineListing List()
    {
        var engines = new List<EngineFlavourInfo>();
        foreach (var e in _manifest)
        {
            string state;
            string? reason = null;
            if (IsInstalled(e))
            {
                state = EngineFlavourStates.Installed;
            }
            else if (_busy.ContainsKey(e.Id))
            {
                state = EngineFlavourStates.Downloading;
            }
            else if (BlockedReason(e) is { } blocked)
            {
                state = EngineFlavourStates.Blocked;
                reason = blocked;
            }
            else if (FlavourManifest.Problem(e) is not null)
            {
                state = EngineFlavourStates.Unavailable;
                reason = "This engine is not published yet.";
            }
            else if (_failed.TryGetValue(e.Id, out var why))
            {
                state = EngineFlavourStates.Failed;
                reason = why;
            }
            else
            {
                state = EngineFlavourStates.Available;
            }

            engines.Add(new EngineFlavourInfo { Id = e.Id, Engine = e.Engine, Size = e.Size, State = state, Reason = reason, Requires = [.. e.Requires] });
        }

        var suggested = _nvidia
            ? engines.FirstOrDefault(e => e.Engine == "llama" && e.Id.Contains("cuda", StringComparison.OrdinalIgnoreCase)
                && e.State == EngineFlavourStates.Available)?.Id
            : null;
        return new EngineListing { Engines = engines, Folder = _store.Root, Fingerprint = _fingerprint, NvidiaFound = _nvidia, SuggestedEngine = suggested };
    }

    /// <summary>The hardware block's flavour lists: installed flavours, and the ones this PC could still download.</summary>
    public HardwareCapabilities Capabilities() => new()
    {
        AvailableFlavours = [.. _manifest.Where(IsInstalled).Select(e => e.Id)],
        DownloadableFlavours = [.. _manifest.Where(e => !IsInstalled(e) && BlockedReason(e) is null && FlavourManifest.Problem(e) is null).Select(e => e.Id)],
    };

    /// <summary>Starts the download in the background and returns at once; progress is pushed as events.</summary>
    public void Start(string id)
    {
        var entry = _manifest.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.Ordinal))
            ?? throw new ControlPipeException(ErrorCodes.NotFound, "Unknown engine.");
        IReadOnlyList<FlavourEntry> order;
        try
        {
            order = FlavourManifest.InstallOrder(_manifest, id);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new ControlPipeException(ErrorCodes.InvalidRequest, "This engine cannot be installed: " + ex.Message);
        }

        if (order.FirstOrDefault(e => !IsInstalled(e) && BlockedReason(e) is not null) is { } blocked)
        {
            throw new ControlPipeException(ErrorCodes.FeatureDisabled, BlockedReason(blocked)!);
        }

        if (order.Any(e => !IsInstalled(e) && FlavourManifest.Problem(e) is not null))
        {
            throw new ControlPipeException(ErrorCodes.FeatureDisabled, "This engine is not published yet.");
        }

        if (!_busy.TryAdd(id, id))
        {
            return; // Already running.
        }

        _failed.TryRemove(id, out _);
        _ = Task.Run(() => RunAsync(entry, order));
    }

    private async Task RunAsync(FlavourEntry target, IReadOnlyList<FlavourEntry> order)
    {
        try
        {
            await PushAsync(target.Id, EngineFlavourStates.Downloading, "checking", 0, target.Size, null).ConfigureAwait(false);
            foreach (var e in order)
            {
                if (IsInstalled(e))
                {
                    continue;
                }

                var progress = new Progress<FlavourProgress>(p =>
                    _ = PushAsync(target.Id, EngineFlavourStates.Downloading, p.State, p.BytesDone, p.BytesTotal, null));
                await _downloader.InstallAsync(e, progress, CancellationToken.None).ConfigureAwait(false);
            }

            _busy.TryRemove(target.Id, out _);
            await PushAsync(target.Id, EngineFlavourStates.Installed, null, target.Size, target.Size, null).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var message = ex is FlavourInstallException f && f.Code == "disk_space"
                ? "There is not enough free space for this download."
                : "The download did not finish. Nothing was changed; try again.";
            _failed[target.Id] = message;
            _busy.TryRemove(target.Id, out _);
            await PushAsync(target.Id, EngineFlavourStates.Failed, null, 0, target.Size, message).ConfigureAwait(false);
        }
    }

    private async Task PushAsync(string id, string state, string? step, long done, long total, string? message)
    {
        try
        {
            await _push(new EngineDownloadEvent { Id = id, State = state, Step = step, BytesDone = done, BytesTotal = total, Message = message })
                .ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
        }
    }
}
