using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>
/// Asks the owner, one cloud job at a time, to confirm the price of a cloud video job before it is sent. A job the owner
/// confirms goes to the provider; one they decline is cancelled; closing the prompt leaves it waiting until it expires.
/// Nothing here sends a job on its own: without an answer from the owner the job is never sent.
/// </summary>
public sealed class CloudConfirmCoordinator
{
    private readonly IHostControl _host;
    private readonly TimeProvider _time;
    private readonly CancellationToken _ct;
    private readonly object _gate = new();
    private readonly Queue<CloudConfirmRequest> _queue = new();
    private bool _pumping;

    public CloudConfirmCoordinator(IHostControl host, CancellationToken ct, TimeProvider? time = null)
    {
        _host = host;
        _ct = ct;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Shows the price and asks: true confirms, false declines, null decides later (the job keeps waiting until it expires).</summary>
    public Func<CloudConfirmRequest, Task<bool?>>? Presenter { get; set; }

    /// <summary>The request on screen now, or null.</summary>
    public CloudConfirmRequest? Current { get; private set; }

    public int PendingCount
    {
        get { lock (_gate) return _queue.Count + (Current is null ? 0 : 1); }
    }

    public void Enqueue(CloudConfirmRequest request)
    {
        lock (_gate)
        {
            if (_queue.Any(q => q.JobId == request.JobId) || Current?.JobId == request.JobId) return;
            _queue.Enqueue(request);
        }

        _ = PumpAsync();
    }

    /// <summary>Asks the host for the jobs already waiting (a window that opened after the job was made).</summary>
    public async Task LoadPendingAsync()
    {
        try
        {
            foreach (var r in await _host.ListCloudConfirmationsAsync(_ct).ConfigureAwait(false)) Enqueue(r);
        }
        catch (Exception ex) when (ex is HostUnavailableException or HostRequestException or OperationCanceledException or IOException)
        {
        }
    }

    public async Task PumpAsync()
    {
        lock (_gate)
        {
            if (_pumping || Presenter is null) return;
            _pumping = true;
        }

        try
        {
            while (true)
            {
                CloudConfirmRequest next;
                lock (_gate)
                {
                    if (_queue.Count == 0) break;
                    next = _queue.Dequeue();
                    Current = next;
                }

                if (next.ExpiresAt != default && next.ExpiresAt < _time.GetUtcNow()) continue;
                var answer = await Presenter!(next).ConfigureAwait(false);
                try
                {
                    if (answer == true) await _host.ConfirmCloudJobAsync(next.JobId, next.EstimateUsd, _ct).ConfigureAwait(false);
                    else if (answer == false) await _host.DeclineCloudJobAsync(next.JobId, _ct).ConfigureAwait(false);
                }
                catch (HostRequestException ex) when (ex.Code == ErrorCodes.PriceChanged)
                {
                    // The price moved after it was shown: ask again with the new figure, never confirm a price the owner has not seen.
                    await ReaskAsync(next.JobId).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is HostUnavailableException or HostRequestException or OperationCanceledException or IOException)
                {
                    // The job expired, was cancelled or the host is gone: nothing was sent, so nothing more to do.
                }
            }
        }
        finally
        {
            lock (_gate)
            {
                Current = null;
                _pumping = false;
            }
        }
    }

    private async Task ReaskAsync(string jobId)
    {
        try
        {
            var again = (await _host.ListCloudConfirmationsAsync(_ct).ConfigureAwait(false)).FirstOrDefault(r => r.JobId == jobId);
            if (again is not null) lock (_gate) _queue.Enqueue(again);
        }
        catch (Exception ex) when (ex is HostUnavailableException or HostRequestException or OperationCanceledException or IOException)
        {
        }
    }
}
