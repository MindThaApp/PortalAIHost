using System;
using System.Collections.Generic;
using System.Linq;

namespace Portal.AiHost.Core.Services;

public sealed record HostEventFeedItem(string JobId, string Title, string Status, DateTimeOffset Timestamp);

/// <summary>
/// Coordinates unattended batch execution with gaming/idle GPU pause and a titles-only read-only event feed.
/// </summary>
public sealed class UnattendedBatchScheduler
{
    private readonly List<HostEventFeedItem> _feed = [];
    public bool IsPausedForInteractiveGpu { get; private set; }

    public void UpdateInteractiveGpuState(bool fullscreenOrGameActive)
    {
        IsPausedForInteractiveGpu = fullscreenOrGameActive;
    }

    public bool CanRunNextBatchJob() => !IsPausedForInteractiveGpu;

    public void RecordJobEvent(string jobId, string title, string status)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jobId);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        _feed.Add(new HostEventFeedItem(jobId, title, status, DateTimeOffset.UtcNow));
        if (_feed.Count > 200)
        {
            _feed.RemoveRange(0, _feed.Count - 200);
        }
    }

    /// <summary>
    /// Returns titles-only read-only feed items without exposing any prompt or document content.
    /// </summary>
    public IReadOnlyList<HostEventFeedItem> GetReadOnlyFeed(int limit = 50)
        => _feed.TakeLast(Math.Clamp(limit, 1, 200)).Reverse().ToArray();
}