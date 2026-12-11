using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Portal.AiHost.Core.Services;

public sealed record HostEventFeedItem(string JobId, string Title, string Status, DateTimeOffset Timestamp);

/// <summary>
/// Thread-safe coordinator for unattended batch execution with interactive GPU/game pause
/// and a titles-only read-only event feed (never stores prompt or document content).
/// </summary>
public sealed class UnattendedBatchScheduler
{
    private const int MaxFeedItems = 200;
    private readonly Lock _gate = new();
    private readonly List<HostEventFeedItem> _feed = [];
    private bool _pausedForInteractiveGpu;

    public bool IsPausedForInteractiveGpu
    {
        get { lock (_gate) { return _pausedForInteractiveGpu; } }
    }

    /// <summary>
    /// Raised after <see cref="IsPausedForInteractiveGpu"/> changes, outside the lock and on the thread that changed it.
    /// The host re-checks its held batch queue here, so work resumes as soon as the pause ends.
    /// </summary>
    public event Action? Changed;

    public void UpdateInteractiveGpuState(bool fullscreenOrGameActive)
    {
        bool changed;
        lock (_gate)
        {
            changed = _pausedForInteractiveGpu != fullscreenOrGameActive;
            _pausedForInteractiveGpu = fullscreenOrGameActive;
        }

        if (changed)
        {
            Changed?.Invoke();
        }
    }

    public bool CanRunNextBatchJob()
    {
        lock (_gate)
        {
            return !_pausedForInteractiveGpu;
        }
    }

    public void RecordJobEvent(string jobId, string title, string status)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jobId);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(status);

        var entry = new HostEventFeedItem(jobId, title, status, DateTimeOffset.UtcNow);
        lock (_gate)
        {
            _feed.Add(entry);
            if (_feed.Count > MaxFeedItems)
            {
                _feed.RemoveRange(0, _feed.Count - MaxFeedItems);
            }
        }
    }

    public IReadOnlyList<HostEventFeedItem> GetReadOnlyFeed(int limit = 50)
    {
        int clamped = Math.Clamp(limit, 1, MaxFeedItems);
        lock (_gate)
        {
            return _feed.TakeLast(clamped).Reverse().ToArray();
        }
    }
}
