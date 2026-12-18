namespace Portal.AiHost.Core.Backends.Media;

/// <summary>Aggregate health summary produced by one <see cref="BackendRegistryHealthRunner"/> poll cycle.</summary>
public sealed record BackendRegistryHealthSummary(
    IReadOnlyList<MediaBackendHealthSnapshot> Snapshots,
    bool AllReady,
    bool HasOffline,
    bool HasAuthFailure,
    bool HasDegraded,
    bool TimedOut,
    DateTimeOffset CompletedAt);

/// <summary>
/// End-to-end health-probe orchestrator over <see cref="MediaBackendRegistry"/>.
/// Runs serialized health check cycles across ComfyUI, Speech Server, and LM Studio / llama-server
/// with bounded cycle timeout and cancellation, feeding <see cref="MediaBackendStateModel"/> snapshots.
/// </summary>
public sealed class BackendRegistryHealthRunner : IDisposable
{
    private readonly MediaBackendRegistry _registry;
    private readonly TimeSpan _cycleTimeout;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _disposed;

    public BackendRegistryHealthRunner(
        MediaBackendRegistry registry,
        TimeSpan? cycleTimeout = null,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _registry = registry;
        _cycleTimeout = cycleTimeout is { } t && t > TimeSpan.Zero ? t : TimeSpan.FromSeconds(10);
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Raised after each health poll cycle completes.</summary>
    public event EventHandler<BackendRegistryHealthSummary>? PollCompleted;

    /// <summary>Most recent aggregate summary, or null before the first poll.</summary>
    public BackendRegistryHealthSummary? LastSummary { get; private set; }

    /// <summary>
    /// Probes all registered backends in <see cref="MediaBackendRegistry"/> under the configured cycle timeout.
    /// </summary>
    public async Task<BackendRegistryHealthSummary> PollOnceAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(_cycleTimeout);

            var timedOut = false;
            IReadOnlyList<MediaBackendHealthSnapshot> snapshots;
            try
            {
                snapshots = await _registry.CheckAllAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                timedOut = true;
                snapshots =
                [
                    _registry.GetSnapshot(MediaBackendKind.ComfyUi),
                    _registry.GetSnapshot(MediaBackendKind.SpeechServer),
                    _registry.GetSnapshot(MediaBackendKind.LmStudioOrLlamaServer),
                ];
            }

            var configured = snapshots.Where(s => s.State != MediaBackendState.Unconfigured).ToList();
            var allReady = configured.Count > 0 && configured.All(s => s.State == MediaBackendState.Ready);
            var hasOffline = configured.Any(s => s.State == MediaBackendState.Offline);
            var hasAuthFailure = configured.Any(s => s.State == MediaBackendState.AuthFailed);
            var hasDegraded = configured.Any(s => s.State is MediaBackendState.VersionMismatch or MediaBackendState.Busy);

            var summary = new BackendRegistryHealthSummary(
                Snapshots: snapshots,
                AllReady: allReady && !timedOut,
                HasOffline: hasOffline || timedOut,
                HasAuthFailure: hasAuthFailure,
                HasDegraded: hasDegraded,
                TimedOut: timedOut,
                CompletedAt: _time.GetUtcNow());

            LastSummary = summary;
            PollCompleted?.Invoke(this, summary);
            return summary;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _gate.Dispose();
    }
}
