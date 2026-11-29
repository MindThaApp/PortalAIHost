using Portal.AiHost.Contracts;

namespace Portal.AiHost.Client;

public sealed partial class AiHostClient
{
    private static readonly string VideoUpscalesPath = Routes.VideoUpscales.TrimStart('/');

    /// <summary>
    /// Queues a video upscale (<c>POST /host/video/upscales</c>) and returns the job at once. Poll it with
    /// <see cref="GetVideoUpscaleAsync"/>. Throws <see cref="AiHostException"/>, for example with <c>engine_missing</c>,
    /// <c>model_not_installed</c>, <c>tier_unavailable</c> or <c>unsupported_parameter</c>. Check
    /// <c>upscale.video</c> in the capabilities first.
    /// </summary>
    public async Task<GenerationJob> CreateVideoUpscaleAsync(VideoUpscaleRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var body = AiHostJson.SerializeToUtf8(request, AiHostJsonContext.Default.VideoUpscaleRequest);
        using var resp = await SendCoreAsync(HttpMethod.Post, VideoUpscalesPath, body, null, true, false, cancellationToken).ConfigureAwait(false);
        return await ReadJsonAsync(resp, AiHostJsonContext.Default.GenerationJob, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Estimates a video upscale without queueing it (<c>POST /host/video/upscales/estimate</c>).</summary>
    public async Task<UpscaleEstimate> EstimateVideoUpscaleAsync(VideoUpscaleRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var body = AiHostJson.SerializeToUtf8(request, AiHostJsonContext.Default.VideoUpscaleRequest);
        using var resp = await SendCoreAsync(HttpMethod.Post, VideoUpscalesPath + "/estimate", body, null, true, false, cancellationToken)
            .ConfigureAwait(false);
        return await ReadJsonAsync(resp, AiHostJsonContext.Default.UpscaleEstimate, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads a video upscale (<c>GET /host/video/upscales/{id}</c>): state, stage, frame and segment counts, result.</summary>
    public async Task<GenerationJob> GetVideoUpscaleAsync(string jobId, CancellationToken cancellationToken = default)
    {
        using var resp = await SendCoreAsync(HttpMethod.Get, VideoUpscalePath(jobId), null, null, true, false, cancellationToken).ConfigureAwait(false);
        return await ReadJsonAsync(resp, AiHostJsonContext.Default.GenerationJob, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Lists this app's video upscales, newest first (<c>GET /host/video/upscales</c>).</summary>
    public async Task<GenerationJobList> ListVideoUpscalesAsync(CancellationToken cancellationToken = default)
    {
        using var resp = await SendCoreAsync(HttpMethod.Get, VideoUpscalesPath, null, null, true, false, cancellationToken).ConfigureAwait(false);
        return await ReadJsonAsync(resp, AiHostJsonContext.Default.GenerationJobList, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Cancels a video upscale and removes its work folder (<c>DELETE /host/video/upscales/{id}</c>).</summary>
    public async Task<GenerationJob> CancelVideoUpscaleAsync(string jobId, CancellationToken cancellationToken = default)
    {
        using var resp = await SendCoreAsync(HttpMethod.Delete, VideoUpscalePath(jobId), null, null, true, false, cancellationToken).ConfigureAwait(false);
        return await ReadJsonAsync(resp, AiHostJsonContext.Default.GenerationJob, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Continues a <c>paused</c> video upscale from its last finished segment (<c>POST /host/video/upscales/{id}/resume</c>).
    /// Throws <see cref="AiHostException"/> with <c>not_paused</c> for a job in any other state.
    /// </summary>
    public async Task<GenerationJob> ResumeVideoUpscaleAsync(string jobId, CancellationToken cancellationToken = default)
    {
        using var resp = await SendCoreAsync(HttpMethod.Post, VideoUpscalePath(jobId) + "/resume", "{}"u8.ToArray(), null, true, false, cancellationToken)
            .ConfigureAwait(false);
        return await ReadJsonAsync(resp, AiHostJsonContext.Default.GenerationJob, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Copies the finished MP4 of a video upscale into <paramref name="destination"/> and returns the byte count. The caller owns the stream.</summary>
    public async Task<long> DownloadVideoUpscaleResultAsync(string jobId, Stream destination, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        using var resp = await SendCoreAsync(HttpMethod.Get, VideoUpscalePath(jobId) + "/result", null, null, true, true, cancellationToken)
            .ConfigureAwait(false);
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

    private static string VideoUpscalePath(string jobId)
    {
        ArgumentException.ThrowIfNullOrEmpty(jobId);
        if (jobId.Length > 64 || !jobId.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
        {
            throw new ArgumentException("Not a job id.", nameof(jobId));
        }

        return VideoUpscalesPath + "/" + jobId;
    }
}
