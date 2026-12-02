using Portal.AiHost.Contracts;

namespace Portal.AiHost.Client;

/// <summary>Image upscale jobs and estimates (<c>/host/image/upscales</c>). None of these calls has a fallback.</summary>
public sealed partial class AiHostClient
{
    private static readonly string ImageUpscalesPath = Routes.ImageUpscales.TrimStart('/');

    /// <summary>
    /// Whether this host can upscale pictures and which tiers are ready, from <c>GET /host/capabilities</c>.
    /// Null when the host does not report generation capabilities.
    /// </summary>
    public async Task<UpscaleAvailability?> GetUpscaleAvailabilityAsync(CancellationToken cancellationToken = default) =>
        (await GetCapabilitiesAsync(cancellationToken).ConfigureAwait(false)).Generation?.Upscale;

    /// <summary>
    /// True when the host advertises <see cref="EndpointNames.ImageUpscales"/> in <c>GET /host/capabilities</c>
    /// (both the upscale helper and at least one upscale model are present).
    /// </summary>
    public async Task<bool> HasImageUpscalesAsync(CancellationToken cancellationToken = default)
    {
        var caps = await GetCapabilitiesAsync(cancellationToken).ConfigureAwait(false);
        return caps.Endpoints.Contains(EndpointNames.ImageUpscales, StringComparer.Ordinal);
    }

    /// <summary>
    /// Estimates an image upscale without queueing (<c>POST /host/image/upscales/estimate</c>): seconds per image,
    /// warning level (<see cref="UpscaleWarnings"/>), and whether the host can run it now.
    /// </summary>
    public async Task<UpscaleEstimate> EstimateImageUpscaleAsync(UpscaleRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var body = AiHostJson.SerializeToUtf8(request, AiHostJsonContext.Default.UpscaleRequest);
        using var resp = await SendCoreAsync(HttpMethod.Post, ImageUpscalesPath + "/estimate", body, null, true, false,
            cancellationToken).ConfigureAwait(false);
        return await ReadJsonAsync(resp, AiHostJsonContext.Default.UpscaleEstimate, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Queues an image upscale (<c>POST /host/image/upscales</c>) and returns the job at once, usually still
    /// <c>queued</c>. Poll it with <see cref="GetImageUpscaleAsync"/> or <see cref="WaitForImageUpscaleAsync"/>.
    /// </summary>
    public async Task<GenerationJob> CreateImageUpscaleAsync(UpscaleRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var body = AiHostJson.SerializeToUtf8(request, AiHostJsonContext.Default.UpscaleRequest);
        using var resp = await SendCoreAsync(HttpMethod.Post, ImageUpscalesPath, body, null, true, false,
            cancellationToken).ConfigureAwait(false);
        return await ReadJsonAsync(resp, AiHostJsonContext.Default.GenerationJob, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads an upscale job's state, progress and result (<c>GET /host/image/upscales/{id}</c>).</summary>
    public async Task<GenerationJob> GetImageUpscaleAsync(string upscaleId, CancellationToken cancellationToken = default)
    {
        using var resp = await SendCoreAsync(HttpMethod.Get, UpscalePath(upscaleId), null, null, true, false,
            cancellationToken).ConfigureAwait(false);
        return await ReadJsonAsync(resp, AiHostJsonContext.Default.GenerationJob, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Lists this app's image upscales, newest first (<c>GET /host/image/upscales</c>).</summary>
    public async Task<GenerationJobList> ListImageUpscalesAsync(CancellationToken cancellationToken = default)
    {
        using var resp = await SendCoreAsync(HttpMethod.Get, ImageUpscalesPath, null, null, true, false,
            cancellationToken).ConfigureAwait(false);
        return await ReadJsonAsync(resp, AiHostJsonContext.Default.GenerationJobList, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Cancels a queued or running image upscale (<c>DELETE /host/image/upscales/{id}</c>) and returns its state afterwards.</summary>
    public async Task<GenerationJob> CancelImageUpscaleAsync(string upscaleId, CancellationToken cancellationToken = default)
    {
        using var resp = await SendCoreAsync(HttpMethod.Delete, UpscalePath(upscaleId), null, null, true, false,
            cancellationToken).ConfigureAwait(false);
        return await ReadJsonAsync(resp, AiHostJsonContext.Default.GenerationJob, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Copies a finished image upscale's PNG into <paramref name="destination"/> and returns the byte count.
    /// The stream is written as the file arrives; the caller owns and closes it.
    /// </summary>
    public async Task<long> DownloadImageUpscaleResultAsync(string upscaleId, Stream destination,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        using var resp = await SendCoreAsync(HttpMethod.Get, UpscalePath(upscaleId) + "/result", null, null, true, true,
            cancellationToken).ConfigureAwait(false);
        await using var body = await resp.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await body.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            total += read;
        }

        return total;
    }

    /// <summary>
    /// Polls an image upscale until it is succeeded, failed or cancelled and returns it. <paramref name="progress"/> gets
    /// every polled state. Cancelling the token stops waiting; it does not cancel the job (use <see cref="CancelImageUpscaleAsync"/>).
    /// </summary>
    public async Task<GenerationJob> WaitForImageUpscaleAsync(string upscaleId, TimeSpan? pollInterval = null,
        IProgress<GenerationJob>? progress = null, CancellationToken cancellationToken = default)
    {
        var interval = pollInterval is { } p && p > TimeSpan.Zero ? p : TimeSpan.FromSeconds(1);
        while (true)
        {
            var job = await GetImageUpscaleAsync(upscaleId, cancellationToken).ConfigureAwait(false);
            progress?.Report(job);
            if (GenerationJobStates.IsFinal(job.State))
            {
                return job;
            }

            await Task.Delay(interval, cancellationToken).ConfigureAwait(false);
        }
    }

    private static string UpscalePath(string upscaleId)
    {
        ArgumentException.ThrowIfNullOrEmpty(upscaleId);
        if (upscaleId.Length > 64 || !upscaleId.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
        {
            throw new ArgumentException("Not a job id.", nameof(upscaleId));
        }

        return ImageUpscalesPath + "/" + upscaleId;
    }
}
