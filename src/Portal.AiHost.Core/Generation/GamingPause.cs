namespace Portal.AiHost.Core.Generation;

/// <summary>
/// Whether video jobs should hold while a game runs. Only video generation and video upscale ask; chat, embeddings and
/// every other request never do.
/// </summary>
public interface IMediaPause
{
    /// <summary>True while video jobs should wait.</summary>
    bool IsPaused { get; }

    /// <summary>Raised when <see cref="IsPaused"/> changes (on the thread that noticed it).</summary>
    event Action? Changed;

    /// <summary>Completes at once when not paused; otherwise when the pause ends.</summary>
    Task WaitUntilClearAsync(CancellationToken ct);
}

/// <summary>The pause used when none is given: never paused.</summary>
public sealed class NoMediaPause : IMediaPause
{
    public static NoMediaPause Instance { get; } = new();

    public bool IsPaused => false;

    public event Action? Changed
    {
        add { }
        remove { }
    }

    public Task WaitUntilClearAsync(CancellationToken ct) => Task.CompletedTask;
}

/// <summary>
/// The "pause video jobs while gaming" decision with hysteresis: a full-screen program must be seen for
/// <see cref="EngageAfter"/> before the pause starts and be gone for <see cref="ReleaseAfter"/> before it ends, so
/// switching windows does not flap. Turning the setting off ends the pause at once. Call <see cref="Poll"/> about once a
/// second; it reads the detector only while the setting is on. Memory only: nothing is saved, nothing is stopped here.
/// </summary>
public sealed class GamingPause : IMediaPause
{
    public static readonly TimeSpan DefaultEngageAfter = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan DefaultReleaseAfter = TimeSpan.FromSeconds(10);

    private readonly Func<bool> _enabled;
    private readonly Func<bool> _gameRunning;
    private readonly TimeProvider _time;
    private readonly Lock _lock = new();
    private DateTimeOffset? _seenSince;
    private DateTimeOffset? _goneSince;
    private bool _paused;
    private TaskCompletionSource _clear = Done();

    public GamingPause(Func<bool> enabled, Func<bool> gameRunning, TimeProvider? time = null,
        TimeSpan? engageAfter = null, TimeSpan? releaseAfter = null)
    {
        _enabled = enabled ?? throw new ArgumentNullException(nameof(enabled));
        _gameRunning = gameRunning ?? throw new ArgumentNullException(nameof(gameRunning));
        _time = time ?? TimeProvider.System;
        EngageAfter = engageAfter ?? DefaultEngageAfter;
        ReleaseAfter = releaseAfter ?? DefaultReleaseAfter;
    }

    public TimeSpan EngageAfter { get; }

    public TimeSpan ReleaseAfter { get; }

    public event Action? Changed;

    public bool IsPaused
    {
        get
        {
            lock (_lock)
            {
                return _paused;
            }
        }
    }

    public Task WaitUntilClearAsync(CancellationToken ct)
    {
        Task wait;
        lock (_lock)
        {
            wait = _clear.Task;
        }

        return wait.IsCompleted ? Task.CompletedTask : wait.WaitAsync(ct);
    }

    /// <summary>Reads the setting and the detector and moves the state on. Safe to call from any thread.</summary>
    public void Poll()
    {
        var on = Safe(_enabled);
        var game = on && Safe(_gameRunning);
        var now = _time.GetUtcNow();
        bool changed;
        lock (_lock)
        {
            var before = _paused;
            if (!on)
            {
                _seenSince = null;
                _goneSince = null;
                _paused = false;
            }
            else if (game)
            {
                _goneSince = null;
                _seenSince ??= now;
                if (!_paused && now - _seenSince.Value >= EngageAfter)
                {
                    _paused = true;
                }
            }
            else
            {
                _seenSince = null;
                _goneSince ??= now;
                if (_paused && now - _goneSince.Value >= ReleaseAfter)
                {
                    _paused = false;
                }
            }

            changed = before != _paused;
            if (changed)
            {
                if (_paused)
                {
                    _clear = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                }
                else
                {
                    _clear.TrySetResult();
                }
            }
        }

        if (changed)
        {
            Changed?.Invoke();
        }
    }

    private static bool Safe(Func<bool> read)
    {
        try
        {
            return read();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return false;
        }
    }

    private static TaskCompletionSource Done()
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        tcs.SetResult();
        return tcs;
    }
}
