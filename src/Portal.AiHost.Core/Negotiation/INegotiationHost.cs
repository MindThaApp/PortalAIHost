using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Runtime;

namespace Portal.AiHost.Core.Negotiation;

/// <summary>Who negotiates: the app's id, and the paired device when a device asks (null for an app on this PC).</summary>
public sealed record NegotiationCaller(string AppId, string? DeviceId)
{
    public bool IsRemote => DeviceId is not null;
}

/// <summary>The policy facts of one negotiation, read fresh each time.</summary>
public sealed record NegotiationHostState
{
    /// <summary>Display name of the app (for the PC owner's lists only), or null.</summary>
    public string? AppName { get; init; }

    public bool AppPaused { get; init; }

    /// <summary>A game or full-screen program holds new graphics loads.</summary>
    public bool GamingPaused { get; init; }

    /// <summary>For a device: it holds Model control now.</summary>
    public bool RemoteGranted { get; init; }

    /// <summary>For a device: its allowed-models list (empty: all).</summary>
    public IReadOnlyCollection<string>? AllowedModels { get; init; }

    /// <summary>For a device: the capabilities the owner switched off (<see cref="DeviceCapabilities"/>).</summary>
    public IReadOnlyCollection<string>? DeniedCapabilities { get; init; }

    public bool IsStoreBuild { get; init; }

    public HostSettings Settings { get; init; } = new();
}

/// <summary>What the host has and can offer for one kind.</summary>
public sealed record NegotiationInventory
{
    /// <summary>Resident, installed and (when the signed list loaded) catalogue models of the kind.</summary>
    public IReadOnlyList<NegotiationCandidate> Candidates { get; init; } = [];

    public bool CatalogueAvailable { get; init; } = true;

    /// <summary>Free bytes on the models drive, or null when unknown.</summary>
    public long? FreeDiskBytes { get; init; }

    /// <summary>The host's resident engines, as the eviction logic sees them.</summary>
    public IReadOnlyList<ResidentModel> Residents { get; init; } = [];

    /// <summary>The GPU budget in bytes, or null without a graphics card.</summary>
    public long? GpuBudgetBytes { get; init; }

    public long VramPlannedBytes { get; init; }

    /// <summary>The memory limit in bytes, or null when unknown.</summary>
    public long? RamLimitBytes { get; init; }

    public long RamPlannedBytes { get; init; }
}

/// <summary>A download as the negotiation sees it.</summary>
public sealed record NegotiationDownloadStatus(bool Installed, string? State, long BytesDone, long BytesTotal)
{
    public bool Failed => State is "failed";

    public bool Stopped => State is "cancelled" or "paused";

    public bool Active => State is "downloading" or "queued";
}

/// <summary>
/// The host's side of negotiation (implemented by the service shell). Loads use the existing load paths, downloads the
/// existing downloader. Nothing here deletes, moves or overwrites a file.
/// </summary>
public interface INegotiationHost
{
    NegotiationHostState State(NegotiationCaller caller);

    Task<NegotiationInventory> InventoryAsync(NegotiationCaller caller, string kind, CancellationToken ct);

    /// <summary>
    /// Loads an installed model for the caller and returns its slot once ready. <paramref name="rank"/> is the caller's
    /// fairness rank (<see cref="NegotiationFairness"/>). Throws <see cref="Abstractions.ApiException"/>: model_conflict
    /// or insufficient_memory when memory or the slot is held by others now (the negotiation then waits).
    /// </summary>
    Task<string> LoadAsync(NegotiationCaller caller, string modelId, int rank, CancellationToken ct);

    /// <summary>Starts (or queues) a catalogue download with the existing downloader. Throws on refusal.</summary>
    Task StartDownloadAsync(string modelId, CancellationToken ct);

    Task<NegotiationDownloadStatus?> DownloadStatusAsync(string modelId, CancellationToken ct);

    /// <summary>Pauses a download this negotiation started (partial files are kept for a later resume; nothing is deleted).</summary>
    Task PauseDownloadAsync(string modelId, CancellationToken ct);
}
