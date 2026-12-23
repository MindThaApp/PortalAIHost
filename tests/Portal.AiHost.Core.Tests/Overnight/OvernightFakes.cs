using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Download;
using Portal.AiHost.Core.Overnight;

namespace Portal.AiHost.Core.Tests.Overnight;

/// <summary>Counts wake lock acquires and releases; <see cref="Active"/> must be 0 whenever no job runs.</summary>
public sealed class FakeSleepBlocker : ISleepBlocker
{
    private int _active;
    private int _acquired;
    private int _released;

    public int Active => Volatile.Read(ref _active);
    public int Acquired => Volatile.Read(ref _acquired);
    public int Released => Volatile.Read(ref _released);

    public IDisposable Acquire(string reason)
    {
        Interlocked.Increment(ref _acquired);
        Interlocked.Increment(ref _active);
        return new Lease(this);
    }

    private sealed class Lease(FakeSleepBlocker owner) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                Interlocked.Decrement(ref owner._active);
                Interlocked.Increment(ref owner._released);
            }
        }
    }
}

public sealed class FakeIdleTime : IIdleTimeProvider
{
    public TimeSpan Idle { get; set; }

    public TimeSpan GetIdleTime() => Idle;
}

public sealed class FakeSensors : IOvernightSensors
{
    public volatile bool Fullscreen;
    public volatile bool GpuBusy;
    public volatile bool AppBusy;
    public volatile bool OnBattery;

    public bool IsFullscreen() => Fullscreen;
    public bool IsGpuBusy() => GpuBusy;
    public bool IsAppBusy() => AppBusy;
    public bool IsOnBattery() => OnBattery;
}

/// <summary>
/// Scripted executor. By default every run completes with a fake output path. <see cref="Behavior"/> replaces that;
/// <see cref="BlockUntilCancelled"/> makes runs wait for their token.
/// </summary>
public sealed class FakeExecutor(FakeSleepBlocker sleep) : IOvernightJobExecutor
{
    private int _running;

    public List<string> Order { get; } = [];
    public int MaxConcurrent { get; private set; }

    /// <summary>Wake locks seen held while each run was in progress.</summary>
    public List<int> WakeLocksDuringRun { get; } = [];

    public List<OvernightJobPayload> Payloads { get; } = [];

    public Func<OvernightQueueItem, CancellationToken, Task<OvernightJobResult>>? Behavior { get; set; }

    public bool BlockUntilCancelled { get; set; }

    /// <summary>The run waits for its token before it has a job.</summary>
    public bool BlockBeforeSubmit { get; set; }

    public TaskCompletionSource Started { get; private set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Dictionary<string, OvernightJobProbe?> Probes { get; } = new(StringComparer.Ordinal);

    public bool CanRun(string kind) => kind != OvernightJobKinds.Transcription;

    public async Task<OvernightJobResult> RunAsync(OvernightQueueItem item, OvernightJobPayload payload, Action<string> submitted,
        CancellationToken ct)
    {
        var now = Interlocked.Increment(ref _running);
        lock (Order)
        {
            Order.Add(item.Title);
            MaxConcurrent = Math.Max(MaxConcurrent, now);
            WakeLocksDuringRun.Add(sleep.Active);
            Payloads.Add(payload);
        }

        try
        {
            if (BlockBeforeSubmit)
            {
                Started.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
            }

            submitted("job_" + item.Id);
            Started.TrySetResult();
            if (BlockUntilCancelled)
            {
                await Task.Delay(Timeout.Infinite, ct);
            }

            if (Behavior is { } b)
            {
                return await b(item, ct);
            }

            await Task.Yield();
            return OvernightJobResult.Completed(Path.Combine("C:\\out", "images", item.Id + ".png"));
        }
        finally
        {
            Interlocked.Decrement(ref _running);
        }
    }

    public void ResetStarted() => Started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task<OvernightJobProbe?> ProbeAsync(OvernightQueueItem item, string? ownerAppId, CancellationToken ct) =>
        Task.FromResult(item.ServiceJobId is { } id && Probes.TryGetValue(id, out var p) ? p : null);
}
