using System.Net;
using System.Net.Http.Headers;
using Portal.AiHost.Contracts;

namespace PhotoFilter;

/// <summary>Tuning for <see cref="HostFaceAnalyser"/>. Tests shorten the waits.</summary>
internal sealed class HostAnalyserOptions
{
    /// <summary>Tries per file for transient failures: the first plus three retries.</summary>
    public int MaxAttempts { get; init; } = 4;

    public TimeSpan BackoffStep { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>How long one file may wait in total for a free upload or analysis slot (429 queue_full).</summary>
    public TimeSpan QueueWaitLimit { get; init; } = TimeSpan.FromMinutes(10);

    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>Connection failures in a row before the run is stopped.</summary>
    public int MaxConsecutiveNetworkFailures { get; init; } = 10;

    public Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = Task.Delay;

    /// <summary>Opens a picture for reading. Tests replace it to make reads fail.</summary>
    public Func<string, Stream> OpenSource { get; init; } = SafeFiles.OpenRead;
}

/// <summary>Reading the picture file failed (not the Host). The file is skipped, not retried, and the Host is not blamed.</summary>
internal sealed class SourceReadException(Exception inner) : Exception("Could not read the picture file.", inner);

/// <summary>An error answer of the host.</summary>
internal sealed class HostApiException(string code, int status, int? retryAfterMs, string message) : Exception(message)
{
    public string Code { get; } = code;
    public int Status { get; } = status;
    public int? RetryAfterMs { get; } = retryAfterMs;
}

/// <summary>
/// Uploads one picture (read-only) to Portal AI Host, asks for its faces, and deletes the upload again. It deletes only
/// upload ids it created itself. The address must be on this PC.
/// </summary>
internal sealed class HostFaceAnalyser : IFaceAnalyser, IDisposable
{
    private readonly HttpClient _http;
    private readonly Uri _base;
    private readonly Func<string?> _token;
    private readonly HostAnalyserOptions _options;
    private int _networkFailuresInARow;
    private string? _modelId;
    private string _modelKey = "";

    public HostFaceAnalyser(Uri baseAddress, Func<string?> token, HostAnalyserOptions? options = null, HttpMessageHandler? handler = null)
    {
        if (!IsLoopback(baseAddress))
        {
            throw new UsageException("Only a Portal AI Host on this PC (127.0.0.1) can be used.");
        }

        _base = baseAddress;
        _token = token;
        _options = options ?? new HostAnalyserOptions();
        _http = new HttpClient(handler ?? new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(3),
        })
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
    }

    /// <summary>The face model used, as <c>id|version</c>. Empty until <see cref="ResolveModelAsync"/> has run.</summary>
    public string ModelKey => _modelKey;

    /// <summary>
    /// Asks the Host which face models it has and picks one: the one asked for, else the one the cache was made with if it is
    /// still installed, else the Host's first. Every analyse call then names that model.
    /// </summary>
    public async Task ResolveModelAsync(string? wantedId, string? cacheKey, CancellationToken ct)
    {
        List<VisionModelInfo> list;
        try
        {
            using var request = NewRequest(HttpMethod.Get, Routes.VisionModels);
            using var response = await SendAsync(request, ct).ConfigureAwait(false);
            list = AiHostJson.Deserialize(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false),
                AiHostJsonContext.Default.ListVisionModelInfo) ?? [];
        }
        catch (HostApiException ex)
        {
            throw new RunAbortedException($"Could not ask Portal AI Host for its face models ({ex.Code}).", ExitCodes.HostUnavailable);
        }

        var faceModels = list.Where(m => m.Task == VisionTasks.Face).ToList();
        if (faceModels.Count == 0)
        {
            throw new RunAbortedException("Portal AI Host has no face model installed yet. Install the face models in the Host, then run again.",
                ExitCodes.FacesUnavailable);
        }

        VisionModelInfo? chosen;
        if (wantedId is not null)
        {
            chosen = faceModels.FirstOrDefault(m => string.Equals(m.Id, wantedId, StringComparison.Ordinal))
                ?? throw new UsageException($"The Host has no face model \"{wantedId}\". It has: {string.Join(", ", faceModels.Select(m => m.Id))}.");
        }
        else
        {
            chosen = faceModels.FirstOrDefault(m => string.Equals(m.Id + "|" + m.Version, cacheKey, StringComparison.Ordinal)) ?? faceModels[0];
        }

        _modelId = chosen.Id;
        _modelKey = chosen.Id + "|" + chosen.Version;
    }

    public static bool IsLoopback(Uri uri) =>
        uri.IsLoopback || string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase);

    /// <summary>The picture type from the file's first bytes, or null if it is not a PNG, JPEG or WebP.</summary>
    public static string? Sniff(ReadOnlySpan<byte> head)
    {
        if (head.Length >= 3 && head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF)
        {
            return "image/jpeg";
        }

        if (head.Length >= 8 && head[0] == 0x89 && head[1] == 0x50 && head[2] == 0x4E && head[3] == 0x47 &&
            head[4] == 0x0D && head[5] == 0x0A && head[6] == 0x1A && head[7] == 0x0A)
        {
            return "image/png";
        }

        if (head.Length >= 12 && head[..4].SequenceEqual("RIFF"u8) && head[8..12].SequenceEqual("WEBP"u8))
        {
            return "image/webp";
        }

        return null;
    }

    public async Task<AnalyseOutcome> AnalyseAsync(ScanItem item, CancellationToken ct, CancellationToken noNewWork = default)
    {
        string? mime;
        try
        {
            mime = await SniffFileAsync(item.Path, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return AnalyseOutcome.Fail("read_failed");
        }

        if (mime is null)
        {
            return AnalyseOutcome.Fail("not_an_image");
        }

        var last = "unknown";
        for (var attempt = 1; attempt <= _options.MaxAttempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            noNewWork.ThrowIfCancellationRequested(); // after Ctrl+C nothing new is uploaded, not even a retry
            string? uploadId = null;
            try
            {
                uploadId = await UploadAsync(item.Path, mime, ct, noNewWork).ConfigureAwait(false);
                var outcome = await AnalyseUploadAsync(uploadId, ct).ConfigureAwait(false);
                _networkFailuresInARow = 0;
                return outcome;
            }
            catch (SourceReadException)
            {
                return AnalyseOutcome.Fail("read_failed");
            }
            catch (HostApiException ex)
            {
                _networkFailuresInARow = 0;
                last = ex.Code;
                var verdict = Classify(ex.Code);
                if (verdict == Verdict.Permanent)
                {
                    return AnalyseOutcome.Fail(ex.Code);
                }

                if (verdict == Verdict.Fatal)
                {
                    throw new RunAbortedException(FatalMessage(ex), ex.Code switch
                    {
                        ErrorCodes.ModelNotInstalled or ErrorCodes.EngineMissing or ErrorCodes.FeatureDisabled => ExitCodes.FacesUnavailable,
                        ModelMismatch => ExitCodes.RunFailed,
                        _ => ExitCodes.HostUnavailable,
                    });
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or TimeoutException && !ct.IsCancellationRequested)
            {
                last = "network";
                if (++_networkFailuresInARow >= _options.MaxConsecutiveNetworkFailures)
                {
                    throw new RunAbortedException(
                        "Portal AI Host stopped answering. Everything done so far is saved: start the Host and run the same command again.",
                        ExitCodes.HostUnavailable);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return AnalyseOutcome.Fail("read_failed");
            }
            finally
            {
                if (uploadId is not null)
                {
                    await DeleteUploadQuietlyAsync(uploadId).ConfigureAwait(false);
                }
            }

            if (attempt < _options.MaxAttempts)
            {
                await _options.Delay(TimeSpan.FromTicks(_options.BackoffStep.Ticks << (attempt - 1)), ct).ConfigureAwait(false);
            }
        }

        return AnalyseOutcome.Fail(last);
    }

    public void Dispose() => _http.Dispose();

    private enum Verdict
    {
        Transient,
        Permanent,
        Fatal,
    }

    private const string ModelMismatch = "model_mismatch";

    private static Verdict Classify(string code) => code switch
    {
        ErrorCodes.DecodeFailed or ErrorCodes.UnsupportedMedia or ErrorCodes.RequestTooLarge => Verdict.Permanent,
        ModelMismatch or ErrorCodes.TokenInvalid or ErrorCodes.TokenRevoked or ErrorCodes.AuthRequired or ErrorCodes.AccessDenied
            or ErrorCodes.AppPaused or ErrorCodes.ModelNotInstalled or ErrorCodes.EngineMissing or ErrorCodes.FeatureDisabled
            or ErrorCodes.HostStopping or ErrorCodes.InsufficientMemory or ErrorCodes.EngineBlockedByWindows
            or ErrorCodes.ForbiddenOrigin => Verdict.Fatal,
        _ => Verdict.Transient,
    };

    private static string FatalMessage(HostApiException ex) => ex.Code switch
    {
        ErrorCodes.TokenInvalid or ErrorCodes.TokenRevoked or ErrorCodes.AuthRequired =>
            "Portal AI Host no longer accepts this tool's access. Everything done so far is saved. Run the command again to ask for access.",
        ErrorCodes.AccessDenied => "Access was denied in Portal AI Host.",
        ModelMismatch =>
            "Portal AI Host answered with a different face model than the one it listed and this run asked for. Results of different models cannot be compared, so the run was stopped and nothing wrong was stored. "
            + "Everything done so far is saved. Check in the Host window which face model is active (or choose one with --face-model), then run the same command again.",
        ErrorCodes.AppPaused =>
            "Photo Filter is paused in Portal AI Host (Apps page). Resume it there, then run the same command again; nothing is lost.",
        ErrorCodes.ModelNotInstalled =>
            "Portal AI Host has no face model installed yet. Install the face models in the Host, then run again.",
        ErrorCodes.EngineMissing =>
            "Portal AI Host cannot analyse faces on this PC (vision helper or ffmpeg missing).",
        ErrorCodes.FeatureDisabled => "Portal AI Host has switched off face analysis.",
        ErrorCodes.HostStopping => "Portal AI Host is closing. Start it again and rerun the command; nothing is lost.",
        _ => $"Portal AI Host refused the request ({ex.Code}). Everything done so far is saved.",
    };

    private async Task<string?> SniffFileAsync(string path, CancellationToken ct)
    {
        await using var stream = _options.OpenSource(path);
        var head = new byte[16];
        var read = 0;
        while (read < head.Length)
        {
            var n = await stream.ReadAsync(head.AsMemory(read), ct).ConfigureAwait(false);
            if (n == 0)
            {
                break;
            }

            read += n;
        }

        return Sniff(head.AsSpan(0, read));
    }

    private async Task<string> UploadAsync(string path, string mime, CancellationToken ct, CancellationToken noNewWork)
    {
        return await WithQueueWaitAsync(async () =>
        {
            noNewWork.ThrowIfCancellationRequested();
            await using var file = new TrackingStream(_options.OpenSource(path));
            using var request = NewRequest(HttpMethod.Post, Routes.Uploads);
            var content = new StreamContent(file);
            content.Headers.ContentType = new MediaTypeHeaderValue(mime);
            content.Headers.ContentLength = file.Length;
            request.Content = content;
            HttpResponseMessage response;
            try
            {
                // An upload that is already on its way may still arrive for a moment after a hard cancel, so that its id is
                // known and the upload can be deleted again.
                response = await SendAsync(request, ct, UploadFinishGrace).ConfigureAwait(false);
            }
            catch (Exception ex) when (file.ReadFailed && ex is not OperationCanceledException)
            {
                throw new SourceReadException(ex); // the file could not be read: not a Host or network problem
            }

            using var _ = response;
            var info = AiHostJson.Deserialize(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false),
                AiHostJsonContext.Default.UploadInfo);
            return string.IsNullOrEmpty(info?.Id) ? throw new HostApiException(ErrorCodes.InternalError, 502, null, "No upload id.") : info.Id;
        }, ct).ConfigureAwait(false);
    }

    private async Task<AnalyseOutcome> AnalyseUploadAsync(string uploadId, CancellationToken ct)
    {
        return await WithQueueWaitAsync(async () =>
        {
            using var request = NewRequest(HttpMethod.Post, Routes.FacesAnalyse);
            var body = AiHostJson.SerializeToUtf8(new FaceAnalyseRequest { UploadId = uploadId, Model = _modelId },
                AiHostJsonContext.Default.FaceAnalyseRequest);
            request.Content = new ByteArrayContent(body);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            using var response = await SendAsync(request, ct).ConfigureAwait(false);
            var result = AiHostJson.Deserialize(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false),
                AiHostJsonContext.Default.FaceAnalyseResponse)
                ?? throw new HostApiException(ErrorCodes.InternalError, 502, null, "Empty answer.");
            return ToOutcome(result, _modelKey);
        }, ct).ConfigureAwait(false);
    }

    internal static AnalyseOutcome ToOutcome(FaceAnalyseResponse result, string expectedModelKey)
    {
        if (expectedModelKey.Length > 0 && !string.Equals(result.Model.Id + "|" + result.Model.Version, expectedModelKey, StringComparison.Ordinal))
        {
            throw new HostApiException(ModelMismatch, 200, null, "The Host answered with another face model than it listed.");
        }

        var faces = new List<FaceRecord>();
        foreach (var f in result.Faces)
        {
            var embedding = Embeddings.Decode(f.Embedding, result.Model.Dim);
            if (embedding is null || f.Box is not { Length: 4 })
            {
                // Never store "no face" for a picture whose face could not be read: that would hide the family's photo for good.
                throw new HostApiException("bad_embedding", 200, null, "The Host described a face in a way that cannot be read.");
            }

            faces.Add(new FaceRecord
            {
                X = f.Box[0], Y = f.Box[1], W = f.Box[2], H = f.Box[3],
                Score = f.Score, Quality = f.Quality, Embedding = embedding,
            });
        }

        return new AnalyseOutcome
        {
            Width = result.Width,
            Height = result.Height,
            Model = $"{result.Model.Id}|{result.Model.Version}|{result.Model.Dim}",
            Faces = faces,
        };
    }

    /// <summary>Runs a call, waiting and trying again while the host says its queue is full.</summary>
    private async Task<T> WithQueueWaitAsync<T>(Func<Task<T>> call, CancellationToken ct)
    {
        var waited = TimeSpan.Zero;
        while (true)
        {
            try
            {
                return await call().ConfigureAwait(false);
            }
            catch (HostApiException ex) when (ex.Code == ErrorCodes.QueueFull && waited < _options.QueueWaitLimit)
            {
                var wait = TimeSpan.FromMilliseconds(Math.Clamp(ex.RetryAfterMs ?? 500, 100, 10_000));
                waited += wait;
                await _options.Delay(wait, ct).ConfigureAwait(false);
            }
        }
    }

    private HttpRequestMessage NewRequest(HttpMethod method, string route)
    {
        var request = new HttpRequestMessage(method, new Uri(_base, route));
        var token = _token();
        if (!string.IsNullOrEmpty(token))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        request.Headers.TryAddWithoutValidation(HeaderNames.Priority, PriorityValues.Batch);
        return request;
    }

    /// <summary>How long after a hard cancel an upload request may still finish, so that the upload it made can be deleted.</summary>
    private static readonly TimeSpan UploadFinishGrace = TimeSpan.FromSeconds(3);

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct, TimeSpan? cancelGrace = null)
    {
        using var timeout = cancelGrace is null ? CancellationTokenSource.CreateLinkedTokenSource(ct) : new CancellationTokenSource();
        using var graceRegistration = cancelGrace is { } grace ? ct.Register(() => timeout.CancelAfter(grace)) : default;
        timeout.CancelAfter(_options.RequestTimeout);
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException("The Host did not answer in time.");
        }
        catch (OperationCanceledException) when (cancelGrace is not null)
        {
            ct.ThrowIfCancellationRequested(); // the grace after a hard cancel ran out
            throw;
        }

        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        using (response)
        {
            throw await ReadErrorAsync(response, ct).ConfigureAwait(false);
        }
    }

    private static async Task<HostApiException> ReadErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var status = (int)response.StatusCode;
        try
        {
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var error = AiHostJson.Deserialize(text, AiHostJsonContext.Default.ApiError)?.Error;
            if (error is not null && !string.IsNullOrEmpty(error.Code))
            {
                return new HostApiException(error.Code, status, error.RetryAfterMs ?? RetryAfterHeader(response), error.Message);
            }
        }
        catch (System.Text.Json.JsonException)
        {
            // not an error body of the Host; fall through
        }

        var code = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => ErrorCodes.TokenInvalid,
            HttpStatusCode.TooManyRequests => ErrorCodes.QueueFull,
            HttpStatusCode.NotFound => ErrorCodes.NotFound,
            _ => status >= 500 ? ErrorCodes.InternalError : ErrorCodes.InvalidRequest,
        };
        return new HostApiException(code, status, RetryAfterHeader(response), $"HTTP {status}");
    }

    private static int? RetryAfterHeader(HttpResponseMessage response) =>
        response.Headers.RetryAfter?.Delta is { } delta ? (int)Math.Min(delta.TotalMilliseconds, 60_000) : null;

    private async Task DeleteUploadQuietlyAsync(string uploadId)
    {
        // Own timeout, so an upload is still cleaned up when the run is being cancelled.
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            using var request = NewRequest(HttpMethod.Delete, Routes.Uploads + "/" + Uri.EscapeDataString(uploadId));
            using var response = await _http.SendAsync(request, cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            // the Host removes its own uploads after 24 hours anyway
        }
    }
}
