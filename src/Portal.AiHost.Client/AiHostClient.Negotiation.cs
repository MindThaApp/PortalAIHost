using System.Text.Json;
using Portal.AiHost.Contracts;

namespace Portal.AiHost.Client;

public sealed partial class AiHostClient
{
    private static readonly TimeSpan DefaultNegotiationPoll = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Asks the host for a model by capability (<c>POST /host/models/negotiate</c>): what the task needs, not which model.
    /// The answer's <see cref="ModelNegotiateResponse.State"/> says what happens next (<see cref="NegotiationStates"/>):
    /// ready (with a lease), loading or queued (wait with <see cref="AcquireNegotiatedLeaseAsync"/>), needs-download or
    /// needs-consent (ask the user in the app, then <see cref="ConfirmDownloadAndWaitAsync"/>), or refused. An older host
    /// without negotiation answers refused with reason <see cref="NegotiationRefusalReasons.NotSupported"/>.
    /// </summary>
    public async Task<ModelNegotiateResponse> NegotiateAsync(ModelNegotiateRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var body = JsonSerializer.SerializeToUtf8Bytes(request, AiHostJsonContext.Default.ModelNegotiateRequest);
        var ro = request.Priority == PriorityValues.Batch ? new RequestOptions { Priority = AiPriority.Batch } : null;
        try
        {
            using var resp = await SendCoreAsync(HttpMethod.Post, "host/models/negotiate", body, ro, true, false, cancellationToken)
                .ConfigureAwait(false);
            return await ReadJsonAsync(resp, AiHostJsonContext.Default.ModelNegotiateResponse, cancellationToken).ConfigureAwait(false);
        }
        catch (AiHostException ex) when (ex.Code == ErrorCodes.NotFound)
        {
            Log("negotiation not supported by this host");
            return new ModelNegotiateResponse
            {
                State = NegotiationStates.Refused,
                Refusal = new NegotiationRefusal
                {
                    Reason = NegotiationRefusalReasons.NotSupported,
                    Message = "This version of Portal AI Host cannot choose models by capability.",
                },
            };
        }
    }

    /// <summary>Reads a negotiation and moves it on (<c>GET /host/models/negotiate/{id}</c>).</summary>
    public async Task<ModelNegotiateResponse> GetNegotiationAsync(string negotiationId, CancellationToken cancellationToken = default)
    {
        using var resp = await SendCoreAsync(HttpMethod.Get, NegotiationPath(negotiationId), null, null, true, false, cancellationToken)
            .ConfigureAwait(false);
        return await ReadJsonAsync(resp, AiHostJsonContext.Default.ModelNegotiateResponse, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Cancels a negotiation, the download it started and its lease (<c>DELETE /host/models/negotiate/{id}</c>).</summary>
    public async Task<ModelNegotiateResponse> CancelNegotiationAsync(string negotiationId, CancellationToken cancellationToken = default)
    {
        using var resp = await SendCoreAsync(HttpMethod.Delete, NegotiationPath(negotiationId), null, null, true, false, cancellationToken)
            .ConfigureAwait(false);
        return await ReadJsonAsync(resp, AiHostJsonContext.Default.ModelNegotiateResponse, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Sends the user's "yes" for the offer of a needs-download (or, with <paramref name="licenceAccepted"/>, a
    /// needs-consent) answer, for exactly the model it named, then polls until the model is ready, the negotiation ends,
    /// or it asks again. Call this only after the user agreed in the app. The host downloads with its own downloader and
    /// loads the model when the download is complete.
    /// </summary>
    public async Task<ModelNegotiateResponse> ConfirmDownloadAndWaitAsync(ModelNegotiateResponse negotiation, bool licenceAccepted = false,
        IProgress<ModelNegotiateResponse>? progress = null, TimeSpan? pollInterval = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(negotiation);
        var offer = negotiation.Download ?? negotiation.Consent
            ?? throw new InvalidOperationException("This negotiation does not offer a download.");
        var body = JsonSerializer.SerializeToUtf8Bytes(new NegotiationDownloadRequest
        {
            ModelId = offer.ModelId,
            ConsentToken = offer.ConsentToken,
            UserConsented = true,
            LicenceAccepted = licenceAccepted,
        }, AiHostJsonContext.Default.NegotiationDownloadRequest);
        ModelNegotiateResponse current;
        using (var resp = await SendCoreAsync(HttpMethod.Post, NegotiationPath(negotiation.NegotiationId) + "/download", body, null, true, false,
            cancellationToken).ConfigureAwait(false))
        {
            current = await ReadJsonAsync(resp, AiHostJsonContext.Default.ModelNegotiateResponse, cancellationToken).ConfigureAwait(false);
        }

        return await WaitForNegotiationAsync(current, progress, pollInterval, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Polls a negotiation until it is ready, ends (refused, failed, cancelled) or needs the user (needs-download,
    /// needs-consent). Returns the last answer.
    /// </summary>
    public async Task<ModelNegotiateResponse> WaitForNegotiationAsync(ModelNegotiateResponse negotiation,
        IProgress<ModelNegotiateResponse>? progress = null, TimeSpan? pollInterval = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(negotiation);
        var interval = pollInterval is { } p && p > TimeSpan.Zero ? p : DefaultNegotiationPoll;
        var current = negotiation;
        while (current.State is NegotiationStates.Loading or NegotiationStates.Queued or NegotiationStates.Downloading)
        {
            progress?.Report(current);
            await Task.Delay(interval, cancellationToken).ConfigureAwait(false);
            current = await GetNegotiationAsync(current.NegotiationId, cancellationToken).ConfigureAwait(false);
        }

        progress?.Report(current);
        return current;
    }

    /// <summary>
    /// Waits for a loading or queued negotiation to become ready and returns its lease. The lease renews itself in the
    /// background and is released when disposed (<c>await using</c>). Throws <see cref="AiHostException"/> with the
    /// refusal reason as code when the negotiation does not become ready.
    /// </summary>
    public async Task<ModelLease> AcquireNegotiatedLeaseAsync(ModelNegotiateResponse negotiation,
        IProgress<ModelNegotiateResponse>? progress = null, TimeSpan? pollInterval = null, CancellationToken cancellationToken = default)
    {
        var ready = await WaitForNegotiationAsync(negotiation, progress, pollInterval, cancellationToken).ConfigureAwait(false);
        if (ready.State != NegotiationStates.Ready || ready.Lease is not { } lease)
        {
            throw NotReady(ready);
        }

        return new ModelLease(this, lease, ready);
    }

    /// <summary>
    /// The short form: negotiates, asks <paramref name="onDownloadConsent"/> when a download needs the user's yes, waits
    /// for the model and returns its lease. Returns null when the user said no. Throws <see cref="AiHostException"/>
    /// (code = refusal reason) when no model can be had.
    /// </summary>
    /// <remarks>
    /// A click-through licence is a separate yes: when <c>offer.ClickThroughRequired</c> is set, a yes from
    /// <paramref name="onDownloadConsent"/> is not enough. <paramref name="onLicenceConsent"/> is asked next; when it is
    /// null or says no, nothing is downloaded and the call returns null. A licence is never accepted automatically.
    /// The consent prompt MUST show the licence (its name and link) whenever <c>offer.ClickThroughRequired</c> is set.
    /// </remarks>
    public async Task<ModelLease?> NegotiateAndEnsureAsync(ModelNegotiateRequest request,
        Func<NegotiationDownloadOffer, Task<bool>> onDownloadConsent, IProgress<ModelNegotiateResponse>? progress = null,
        TimeSpan? pollInterval = null, CancellationToken cancellationToken = default,
        Func<NegotiationDownloadOffer, Task<bool>>? onLicenceConsent = null)
    {
        ArgumentNullException.ThrowIfNull(onDownloadConsent);
        var current = await NegotiateAsync(request, cancellationToken).ConfigureAwait(false);
        current = await WaitForNegotiationAsync(current, progress, pollInterval, cancellationToken).ConfigureAwait(false);
        if (current.State is NegotiationStates.NeedsDownload or NegotiationStates.NeedsConsent)
        {
            var offer = (current.Download ?? current.Consent)!;
            if (!await onDownloadConsent(offer).ConfigureAwait(false) ||
                (offer.ClickThroughRequired && (onLicenceConsent is null || !await onLicenceConsent(offer).ConfigureAwait(false))))
            {
                await CancelNegotiationQuietlyAsync(current.NegotiationId).ConfigureAwait(false);
                return null;
            }

            current = await ConfirmDownloadAndWaitAsync(current, offer.ClickThroughRequired, progress, pollInterval, cancellationToken)
                .ConfigureAwait(false);
        }

        return await AcquireNegotiatedLeaseAsync(current, progress, pollInterval, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The caller's own live leases (<c>GET /host/models/leases</c>).</summary>
    public async Task<ModelLeaseList> ListModelLeasesAsync(CancellationToken cancellationToken = default)
    {
        using var resp = await SendCoreAsync(HttpMethod.Get, "host/models/leases", null, null, true, false, cancellationToken).ConfigureAwait(false);
        return await ReadJsonAsync(resp, AiHostJsonContext.Default.ModelLeaseList, cancellationToken).ConfigureAwait(false);
    }

    internal async Task<ModelLeaseInfo> HeartbeatLeaseAsync(string leaseId, CancellationToken cancellationToken)
    {
        using var resp = await SendCoreAsync(HttpMethod.Post, LeasePath(leaseId) + "/heartbeat", null, null, true, false, cancellationToken)
            .ConfigureAwait(false);
        return await ReadJsonAsync(resp, AiHostJsonContext.Default.ModelLeaseInfo, cancellationToken).ConfigureAwait(false);
    }

    internal async Task ReleaseLeaseAsync(string leaseId, CancellationToken cancellationToken)
    {
        using var resp = await SendCoreAsync(HttpMethod.Delete, LeasePath(leaseId), null, null, true, false, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task CancelNegotiationQuietlyAsync(string negotiationId)
    {
        try
        {
            await CancelNegotiationAsync(negotiationId).ConfigureAwait(false);
        }
        catch (AiHostException)
        {
            // Forgotten by the host anyway after a while.
        }
    }

    private static AiHostException NotReady(ModelNegotiateResponse r) => new(
        r.Refusal?.Reason is { Length: > 0 } reason ? reason : r.State,
        r.Refusal?.Message is { Length: > 0 } message ? message : "The model is not ready.");

    private static string NegotiationPath(string id) => "host/models/negotiate/" + Uri.EscapeDataString(id);

    private static string LeasePath(string id) => "host/models/leases/" + Uri.EscapeDataString(id);
}

/// <summary>
/// A held model lease: while it lives, the host keeps the model loaded for this app. It renews itself every
/// <see cref="ModelLeaseInfo.HeartbeatIntervalSec"/> seconds and is released on <see cref="DisposeAsync"/>. If the app
/// ends without disposing, the host lets it expire after its lifetime.
/// </summary>
public sealed class ModelLease : IAsyncDisposable
{
    private readonly AiHostClient _client;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _heartbeat;
    private int _disposed;

    internal ModelLease(AiHostClient client, ModelLeaseInfo info, ModelNegotiateResponse negotiation)
    {
        _client = client;
        Info = info;
        Negotiation = negotiation;
        _heartbeat = Task.Run(() => HeartbeatLoopAsync(TimeSpan.FromSeconds(Math.Max(1, info.HeartbeatIntervalSec))));
    }

    /// <summary>Send this as <c>model</c> in requests.</summary>
    public string ModelId => Info.ModelId;

    /// <summary>The host's id of this lease.</summary>
    public string LeaseId => Info.LeaseId;

    /// <summary>The lease as last renewed.</summary>
    public ModelLeaseInfo Info { get; private set; }

    /// <summary>The ready negotiation this lease came from.</summary>
    public ModelNegotiateResponse Negotiation { get; }

    /// <summary>False once a renewal was refused (the host ended the lease); negotiate again then.</summary>
    public bool IsHeld { get; private set; } = true;

    private async Task HeartbeatLoopAsync(TimeSpan interval)
    {
        using var timer = new PeriodicTimer(interval);
        try
        {
            while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false))
            {
                try
                {
                    Info = await _client.HeartbeatLeaseAsync(Info.LeaseId, _stop.Token).ConfigureAwait(false);
                }
                catch (AiHostException ex) when (ex.Code == ErrorCodes.NotFound)
                {
                    IsHeld = false;
                    return;
                }
                catch (AiHostException)
                {
                    // Not reachable right now: try again at the next tick (the lease lasts three intervals).
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Stops the renewals and releases the lease (the host may then unload the model when idle).</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _stop.CancelAsync().ConfigureAwait(false);
        try
        {
            await _heartbeat.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        if (IsHeld)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await _client.ReleaseLeaseAsync(Info.LeaseId, cts.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is AiHostException or OperationCanceledException)
            {
                // The host lets the lease expire by itself.
            }
        }

        _stop.Dispose();
    }
}
