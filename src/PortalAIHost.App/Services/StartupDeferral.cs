namespace PortalAIHost.App.Services;

/// <summary>
/// Runs post-paint startup tasks once off the UI thread, cancelling cleanly if the window closes before they run
/// or while they are in progress.
/// </summary>
public sealed class StartupDeferral : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly Func<Func<CancellationToken, Task>, Task> _runner;
    private int _started;
    private int _disposed;

    public StartupDeferral(Func<Func<CancellationToken, Task>, Task>? runner = null)
    {
        _runner = runner ?? (work => Task.Run(() => work(_cts.Token), _cts.Token));
    }

    public CancellationToken Token => _cts.Token;

    public bool IsStarted => Volatile.Read(ref _started) != 0;

    /// <summary>Schedules <paramref name="work"/> once on the background runner; no-op after the first call or disposal.</summary>
    public Task ScheduleOnceAsync(Func<CancellationToken, Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        if (Volatile.Read(ref _disposed) != 0 || _cts.IsCancellationRequested)
        {
            return Task.CompletedTask;
        }

        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            return Task.CompletedTask;
        }

        return RunGuardedAsync(work);
    }

    private async Task RunGuardedAsync(Func<CancellationToken, Task> work)
    {
        try
        {
            if (_cts.IsCancellationRequested)
            {
                return;
            }

            await _runner(work).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            _cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        _cts.Dispose();
    }
}
