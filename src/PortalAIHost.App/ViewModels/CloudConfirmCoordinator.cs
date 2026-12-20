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

    /// <summary>How long a prompt the owner postponed ("Decide later") or that could not be shown waits before it is asked again.</summary>
    public TimeSpan ReaskDelay { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>Raised when an answer did not reach a job (expired, cancelled, cap reached, host gone): the owner must not believe it was sent. Argument: the reason in the host's words.</summary>
    public event Action<string>? ConfirmFailed;

    /// <summary>Raised when the connection to the Host dropped after the answer was sent: the job may or may not have been confirmed.</summary>
    public event Action? ConfirmUncertain;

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
                bool? answer;
                try
                {
                    answer = await Presenter!(next).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    answer = null; // Could not be shown: treated as "decide later", never as a confirmation.
                }

                if (answer is null) _ = ReaskLaterAsync(next);
                try
                {
                    if (answer == true) await _host.ConfirmCloudJobAsync(next.JobId, next.EstimateUsd, next.MaxCostUsd ?? 0, next.Backend, _ct).ConfigureAwait(false);
                    else if (answer == false) await _host.DeclineCloudJobAsync(next.JobId, _ct).ConfigureAwait(false);
                }
                catch (HostRequestException ex) when (ex.Code == ErrorCodes.PriceChanged)
                {
                    // The price moved after it was shown: ask again with the new figure, never confirm a price the owner has not seen.
                    await ReaskAsync(next.JobId).ConfigureAwait(false);
                }
                catch (HostRequestException ex)
                {
                    // Expired, cancelled, or over a cap now: nothing was sent. Say so, so the answer is not taken for a send.
                    ConfirmFailed?.Invoke(ex.Message);
                }
                catch (Exception ex) when (ex is HostUnavailableException or IOException)
                {
                    ConfirmUncertain?.Invoke();
                }
                catch (OperationCanceledException)
                {
                    // The window is closing.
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

    private async Task ReaskLaterAsync(CloudConfirmRequest r)
    {
        try
        {
            await Task.Delay(ReaskDelay, _time, _ct).ConfigureAwait(false);
            if (r.ExpiresAt != default && r.ExpiresAt < _time.GetUtcNow()) return;
            var waiting = (await _host.ListCloudConfirmationsAsync(_ct).ConfigureAwait(false)).FirstOrDefault(x => x.JobId == r.JobId);
            if (waiting is not null) Enqueue(waiting);
        }
        catch (Exception ex) when (ex is HostUnavailableException or HostRequestException or OperationCanceledException or IOException)
        {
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
