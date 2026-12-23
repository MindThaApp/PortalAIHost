using System.Net.Http.Headers;
using Portal.AiHost.Contracts;

namespace Portal.AiHost.Client;

/// <summary>Audio uploads, music creation, song remake and stem separation (<c>/host/music/*</c>, <c>/host/stems/*</c>).</summary>
public sealed partial class AiHostClient
{
    private static readonly string MusicJobsPath = Routes.MusicJobs.TrimStart('/');
    private static readonly string StemsJobsPath = Routes.StemsJobs.TrimStart('/');
    private static readonly string UploadsPath = Routes.Uploads.TrimStart('/');

    /// <summary>
    /// Whether this host can create or remake music, from <c>GET /host/capabilities</c>. Null when the host does not
    /// report music capabilities (older hosts or paired devices).
    /// </summary>
    public async Task<MusicCapability?> GetMusicCapabilityAsync(CancellationToken cancellationToken = default) =>
        (await GetCapabilitiesAsync(cancellationToken).ConfigureAwait(false)).Generation?.Music;

    /// <summary>
    /// Whether this host can separate stems, from <c>GET /host/capabilities</c>. Null when the host does not report
    /// stems capabilities (older hosts or paired devices).
    /// </summary>
    public async Task<MusicCapability?> GetStemsCapabilityAsync(CancellationToken cancellationToken = default) =>
        (await GetCapabilitiesAsync(cancellationToken).ConfigureAwait(false)).Generation?.Stems;

    /// <summary>Lists installed music and stems models (<c>GET /host/music/models</c>).</summary>
    public async Task<List<MusicModelInfo>> ListMusicModelsAsync(CancellationToken cancellationToken = default)
    {
        using var resp = await SendCoreAsync(HttpMethod.Get, Routes.MusicModels.TrimStart('/'), null, null, true, false,
            cancellationToken).ConfigureAwait(false);
        return await ReadJsonAsync(resp, AiHostJsonContext.Default.ListMusicModelInfo, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Uploads raw audio bytes to <c>POST /host/uploads</c> and returns the upload record (<see cref="UploadInfo.Id"/>).
    /// Does not close or dispose <paramref name="content"/>.
    /// </summary>
    public async Task<UploadInfo> UploadAudioAsync(Stream content, string contentType = "audio/wav",
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        var mediaType = ParseMediaType(contentType);
        var canSeek = content.CanSeek;
        var startPosition = canSeek ? content.Position : 0;
        using var resp = await SendCoreAsync(HttpMethod.Post, UploadsPath, () =>
        {
            if (canSeek)
            {
                content.Position = startPosition;
            }

            var body = new StreamContent(new NonClosingStream(content));
            body.Headers.ContentType = mediaType;
            return body;
        }, canRetryBody: canSeek, ro: null, auth: true, stream: false, cancellationToken).ConfigureAwait(false);
        return await ReadJsonAsync(resp, AiHostJsonContext.Default.UploadInfo, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Uploads audio bytes to <c>POST /host/uploads</c> and returns the upload record (<see cref="UploadInfo.Id"/>).</summary>
    public async Task<UploadInfo> UploadAudioAsync(byte[] content, string contentType = "audio/wav",
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        var mediaType = ParseMediaType(contentType);
        using var resp = await SendCoreAsync(HttpMethod.Post, UploadsPath, () =>
        {
            var body = new ByteArrayContent(content);
            body.Headers.ContentType = mediaType;
            return body;
        }, canRetryBody: true, ro: null, auth: true, stream: false, cancellationToken).ConfigureAwait(false);
        return await ReadJsonAsync(resp, AiHostJsonContext.Default.UploadInfo, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Deletes an upload (<c>DELETE /host/uploads/{id}</c>).</summary>
    public async Task DeleteUploadAsync(string uploadId, CancellationToken cancellationToken = default)
    {
        using var resp = await SendCoreAsync(HttpMethod.Delete, JobResourcePath(UploadsPath, uploadId), null, null, true,
            false, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Checks and estimates a music job without queueing (<c>POST /host/music/jobs/estimate</c>).</summary>
    public async Task<MusicEstimate> EstimateMusicJobAsync(MusicJobRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var body = AiHostJson.SerializeToUtf8(request, AiHostJsonContext.Default.MusicJobRequest);
        using var resp = await SendCoreAsync(HttpMethod.Post, Routes.MusicEstimate.TrimStart('/'), body, null, true, false,
            cancellationToken).ConfigureAwait(false);
        return await ReadJsonAsync(resp, AiHostJsonContext.Default.MusicEstimate, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Queues a music job (<c>POST /host/music/jobs</c>, including <see cref="MusicJobKinds.Remake"/>) and returns it at
    /// once, usually still <c>queued</c>. Poll it with <see cref="GetMusicJobAsync"/> or <see cref="WaitForMusicJobAsync"/>.
    /// </summary>
    public async Task<MusicJob> CreateMusicJobAsync(MusicJobRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var body = AiHostJson.SerializeToUtf8(request, AiHostJsonContext.Default.MusicJobRequest);
        using var resp = await SendCoreAsync(HttpMethod.Post, MusicJobsPath, body, null, true, false, cancellationToken)
            .ConfigureAwait(false);
        return await ReadJsonAsync(resp, AiHostJsonContext.Default.MusicJob, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads a music job's state, stage, progress and result (<c>GET /host/music/jobs/{id}</c>).</summary>
    public Task<MusicJob> GetMusicJobAsync(string jobId, CancellationToken cancellationToken = default) =>
        GetMusicOrStemsJobAsync(MusicJobsPath, jobId, cancellationToken);

    /// <summary>Lists this app's music jobs, newest first (<c>GET /host/music/jobs</c>).</summary>
    public Task<MusicJobList> ListMusicJobsAsync(CancellationToken cancellationToken = default) =>
        ListMusicOrStemsJobsAsync(MusicJobsPath, cancellationToken);

    /// <summary>Cancels a queued or running music job (<c>DELETE /host/music/jobs/{id}</c>) and returns its state afterwards.</summary>
    public Task<MusicJob> CancelMusicJobAsync(string jobId, CancellationToken cancellationToken = default) =>
        CancelMusicOrStemsJobAsync(MusicJobsPath, jobId, cancellationToken);

    /// <summary>Polls a music job until it is succeeded, failed or cancelled and returns it.</summary>
    public Task<MusicJob> WaitForMusicJobAsync(string jobId, TimeSpan? pollInterval = null, IProgress<MusicJob>? progress = null,
        CancellationToken cancellationToken = default) =>
        WaitForMusicOrStemsJobAsync(MusicJobsPath, jobId, pollInterval, progress, cancellationToken);

    /// <summary>
    /// Copies a finished music job's output into <paramref name="destination"/> and returns the byte count.
    /// Pass <paramref name="outputId"/> (such as <c>out_1</c>) or null for the first output.
    /// </summary>
    public Task<long> DownloadMusicResultAsync(string jobId, Stream destination, string? outputId = null,
        CancellationToken cancellationToken = default) =>
        DownloadMusicOrStemsResultAsync(MusicJobsPath, jobId, destination, outputId, cancellationToken);

    /// <summary>Queues a stems job (<c>POST /host/stems/jobs</c>).</summary>
    public async Task<MusicJob> CreateStemsJobAsync(StemsJobRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var body = AiHostJson.SerializeToUtf8(request, AiHostJsonContext.Default.StemsJobRequest);
        using var resp = await SendCoreAsync(HttpMethod.Post, StemsJobsPath, body, null, true, false, cancellationToken)
            .ConfigureAwait(false);
        return await ReadJsonAsync(resp, AiHostJsonContext.Default.MusicJob, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads a stems job's state, stage, progress and result (<c>GET /host/stems/jobs/{id}</c>).</summary>
    public Task<MusicJob> GetStemsJobAsync(string jobId, CancellationToken cancellationToken = default) =>
        GetMusicOrStemsJobAsync(StemsJobsPath, jobId, cancellationToken);

    /// <summary>Lists this app's stems jobs, newest first (<c>GET /host/stems/jobs</c>).</summary>
    public Task<MusicJobList> ListStemsJobsAsync(CancellationToken cancellationToken = default) =>
        ListMusicOrStemsJobsAsync(StemsJobsPath, cancellationToken);

    /// <summary>Cancels a queued or running stems job (<c>DELETE /host/stems/jobs/{id}</c>).</summary>
    public Task<MusicJob> CancelStemsJobAsync(string jobId, CancellationToken cancellationToken = default) =>
        CancelMusicOrStemsJobAsync(StemsJobsPath, jobId, cancellationToken);

    /// <summary>Polls a stems job until it is succeeded, failed or cancelled and returns it.</summary>
    public Task<MusicJob> WaitForStemsJobAsync(string jobId, TimeSpan? pollInterval = null, IProgress<MusicJob>? progress = null,
        CancellationToken cancellationToken = default) =>
        WaitForMusicOrStemsJobAsync(StemsJobsPath, jobId, pollInterval, progress, cancellationToken);

    /// <summary>Copies a finished stems output into <paramref name="destination"/> and returns the byte count.</summary>
    public Task<long> DownloadStemsResultAsync(string jobId, Stream destination, string? outputId = null,
        CancellationToken cancellationToken = default) =>
        DownloadMusicOrStemsResultAsync(StemsJobsPath, jobId, destination, outputId, cancellationToken);

    private async Task<MusicJob> GetMusicOrStemsJobAsync(string basePath, string jobId, CancellationToken ct)
    {
        using var resp = await SendCoreAsync(HttpMethod.Get, JobResourcePath(basePath, jobId), null, null, true, false, ct)
            .ConfigureAwait(false);
        return await ReadJsonAsync(resp, AiHostJsonContext.Default.MusicJob, ct).ConfigureAwait(false);
    }

    private async Task<MusicJobList> ListMusicOrStemsJobsAsync(string basePath, CancellationToken ct)
    {
        using var resp = await SendCoreAsync(HttpMethod.Get, basePath, null, null, true, false, ct).ConfigureAwait(false);
        return await ReadJsonAsync(resp, AiHostJsonContext.Default.MusicJobList, ct).ConfigureAwait(false);
    }

    private async Task<MusicJob> CancelMusicOrStemsJobAsync(string basePath, string jobId, CancellationToken ct)
    {
        using var resp = await SendCoreAsync(HttpMethod.Delete, JobResourcePath(basePath, jobId), null, null, true, false, ct)
            .ConfigureAwait(false);
        return await ReadJsonAsync(resp, AiHostJsonContext.Default.MusicJob, ct).ConfigureAwait(false);
    }

    private async Task<MusicJob> WaitForMusicOrStemsJobAsync(string basePath, string jobId, TimeSpan? pollInterval,
        IProgress<MusicJob>? progress, CancellationToken ct)
    {
        var interval = pollInterval is { } p && p > TimeSpan.Zero ? p : TimeSpan.FromSeconds(1);
        while (true)
        {
            var job = await GetMusicOrStemsJobAsync(basePath, jobId, ct).ConfigureAwait(false);
            progress?.Report(job);
            if (GenerationJobStates.IsFinal(job.State))
            {
                return job;
            }

            await Task.Delay(interval, ct).ConfigureAwait(false);
        }
    }

    private Task<long> DownloadMusicOrStemsResultAsync(string basePath, string jobId, Stream destination, string? outputId,
        CancellationToken ct)
    {
        var path = JobResourcePath(basePath, jobId) + "/result";
        if (outputId is not null)
        {
            path = JobResourcePath(path, outputId);
        }

        return DownloadResultStreamAsync(path, destination, ct);
    }

    private static MediaTypeHeaderValue ParseMediaType(string contentType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        return MediaTypeHeaderValue.TryParse(contentType, out var parsed)
            ? parsed
            : throw new ArgumentException("Not a valid media type.", nameof(contentType));
    }

    private sealed class NonClosingStream(Stream inner) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => inner.Read(buffer);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            inner.ReadAsync(buffer, offset, count, cancellationToken);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            inner.ReadAsync(buffer, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
