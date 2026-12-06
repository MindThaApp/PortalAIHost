using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Portal.AiHost.Contracts;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace PhotoFilter.Tests;

/// <summary>
/// A stand-in for Portal AI Host on a loopback port. It answers discovery, access approval, capabilities, uploads and face
/// analysis. Test pictures name their faces in the file bytes (<c>PF:Mum,Dad*40;</c>), so no models are needed.
/// </summary>
internal sealed class FakeHost : IDisposable
{
    public const string Token = "pah_fake_token_0123456789";
    private readonly HttpListener _listener = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentDictionary<string, byte[]> _uploads = new();
    private readonly ConcurrentDictionary<string, int> _flakyDone = new();
    private int _uploadSeq;
    private int _inFlightUploads;
    private int _analyseCalls;
    private int _completed;

    public FakeHost()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        Port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        _listener.Prefixes.Add($"http://127.0.0.1:{Port}/");
        _listener.Start();
        _ = Task.Run(AcceptLoop);
    }

    public int Port { get; }

    public string Url => $"http://127.0.0.1:{Port}";

    /// <summary>Capabilities list faces.analyse.</summary>
    public bool FacesAvailable { get; set; } = true;

    /// <summary>How many polls answer "pending" before the access request is approved.</summary>
    public int PendingPolls { get; set; } = 1;

    public bool Deny { get; set; }

    /// <summary>Every request this fake received, of any kind (a Host that must never be contacted should stay at 0).</summary>
    public int TotalRequests => Volatile.Read(ref _totalRequests);

    private int _totalRequests;

    /// <summary>Answer ping as this service instead of a Portal AI Host.</summary>
    public string? PingService { get; set; }

    /// <summary>The version the ping answer reports.</summary>
    public string HostVersion { get; set; } = "9.9.9";

    /// <summary>Answer an access request as the Host does when one from the same app is already waiting.</summary>
    public bool AlreadyPending { get; set; }

    /// <summary>Answer an access request with a server error.</summary>
    public bool AuthFails { get; set; }

    /// <summary>After this many analyse calls every call is answered 401 token_revoked. Zero: never.</summary>
    public int RevokeAfterAnalyses { get; set; }

    /// <summary>Called with the running number of each analyse call, before it is answered.</summary>
    public Action<int>? OnAnalyse { get; set; }

    /// <summary>Answer every analyse call with this error code.</summary>
    public string? AlwaysError { get; set; }

    public string FaceModelId { get; set; } = "sface-2021dec";

    public string FaceModelVersion { get; set; } = "1";

    /// <summary>More face models the Host has installed besides <see cref="FaceModelId"/> (listed after it).</summary>
    public List<(string Id, string Version)> ExtraFaceModels { get; } = [];

    /// <summary>Answer analyse calls with this model version instead of the listed one (a Host that disagrees with itself).</summary>
    public string? AnswerWithVersion { get; set; }

    public int DeleteCalls => Volatile.Read(ref _deleteCalls);

    private int _deleteCalls;

    /// <summary>The Host lists no face model.</summary>
    public bool NoFaceModel { get; set; }

    /// <summary>Describe every face with an embedding that cannot be read.</summary>
    public bool BadEmbedding { get; set; }

    /// <summary>Time every analysis takes, in milliseconds.</summary>
    public int AnalyseDelayMs { get; set; }

    /// <summary>Analyses that were answered (not cancelled halfway).</summary>
    public int CompletedAnalyses => Volatile.Read(ref _completed);

    public int AnalyseCalls => Volatile.Read(ref _analyseCalls);

    private int _uploadCalls;

    public int UploadCalls => Volatile.Read(ref _uploadCalls);

    public int OpenUploads => _uploads.Count;

    public int MaxOpenUploads { get; private set; }

    public int AuthRequests { get; private set; }

    public ConcurrentQueue<string> AnalysedUploadNames { get; } = new();

    public int UploadsOverLimit { get; private set; }

    public void Dispose()
    {
        _stop.Cancel();
        try
        {
            _listener.Close();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <summary>Bytes of a test picture: a real file signature, the face markers and filler so every file is different.</summary>
    public static byte[] MakePicture(string marker, string seed, int size = 25_000, string kind = "jpg")
    {
        var bytes = new byte[size];
        new Random(seed.GetHashCode(StringComparison.Ordinal) ^ 0x5eed).NextBytes(bytes.AsSpan(64));
        // keep the filler free of ';' and 'P' so it cannot look like a marker
        for (var i = 64; i < bytes.Length; i++)
        {
            bytes[i] = (byte)(0x80 | (bytes[i] & 0x3F));
        }

        byte[] head = kind switch
        {
            "png" => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A],
            "webp" => [.. "RIFF"u8, 0, 0, 0, 0, .. "WEBP"u8],
            _ => [0xFF, 0xD8, 0xFF, 0xE0],
        };
        head.CopyTo(bytes, 0);
        var text = Encoding.ASCII.GetBytes(marker);
        text.CopyTo(bytes, 16);
        return bytes;
    }

    /// <summary>The embedding the fake host gives a person's face in a given picture: the person's base vector plus a little noise.</summary>
    public static float[] Embed(string person, byte[] file)
    {
        var baseVector = Gaussian(Seed(person), 128, 1.0);
        var noise = Gaussian(Seed(Convert.ToHexString(SHA256.HashData(file)) + person), 128, 0.03);
        var v = new float[128];
        for (var i = 0; i < v.Length; i++)
        {
            v[i] = baseVector[i] + noise[i];
        }

        return Embeddings.Normalise(v)!;
    }

    private static int Seed(string text) => BitConverter.ToInt32(SHA256.HashData(Encoding.UTF8.GetBytes(text)), 0);

    private static float[] Gaussian(int seed, int n, double sd)
    {
        var rnd = new Random(seed);
        var v = new float[n];
        for (var i = 0; i < n; i++)
        {
            var u1 = 1.0 - rnd.NextDouble();
            var u2 = rnd.NextDouble();
            v[i] = (float)(sd * Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2));
        }

        return v;
    }

    private async Task AcceptLoop()
    {
        while (!_stop.IsCancellationRequested)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await _listener.GetContextAsync();
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                return;
            }

            _ = Task.Run(() => HandleAsync(ctx));
        }
    }

    private async Task HandleAsync(HttpListenerContext ctx)
    {
        try
        {
            Interlocked.Increment(ref _totalRequests);
            var path = ctx.Request.Url!.AbsolutePath;
            var method = ctx.Request.HttpMethod;
            if (method == "GET" && path == "/host/ping")
            {
                await Json(ctx, 200, AiHostJson.Serialize(new PingResponse { InstanceId = "fake-1", HostVersion = HostVersion, Service = PingService ?? ApiInfo.ServiceName }, AiHostJsonContext.Default.PingResponse));
            }
            else if (method == "POST" && path == "/host/auth/requests")
            {
                AuthRequests++;
                if (AlreadyPending)
                {
                    await Json(ctx, 429, AiHostJson.Serialize(ErrorCatalog.Create(ErrorCodes.RateLimited, "An access request for this app is already waiting for the user.", retryAfterMs: 1000), AiHostJsonContext.Default.ApiError));
                    return;
                }

                if (AuthFails)
                {
                    await Error(ctx, ErrorCodes.InternalError);
                    return;
                }

                if (Deny)
                {
                    await Error(ctx, ErrorCodes.AccessDenied);
                    return;
                }

                await Json(ctx, 202, AiHostJson.Serialize(new AuthRequestCreated { RequestId = "ar_1", ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(10), PollWaitMs = 100 },
                    AiHostJsonContext.Default.AuthRequestCreated));
            }
            else if (method == "GET" && path.StartsWith("/host/auth/requests/", StringComparison.Ordinal))
            {
                var pending = PendingPolls-- > 0;
                var status = pending
                    ? new AuthRequestStatus { Status = AuthStatuses.Pending }
                    : new AuthRequestStatus { Status = AuthStatuses.Approved, Token = Token, TokenId = "tk_1", AppId = "x" };
                await Json(ctx, 200, AiHostJson.Serialize(status, AiHostJsonContext.Default.AuthRequestStatus));
            }
            else if (!Authorised(ctx))
            {
                await Error(ctx, ErrorCodes.TokenInvalid);
            }
            else if (method == "GET" && path == "/host/status")
            {
                await Json(ctx, 200, AiHostJson.Serialize(new HostStatus { State = HostStates.Ready, InstanceId = "fake-1" }, AiHostJsonContext.Default.HostStatus));
            }
            else if (method == "GET" && path == "/host/vision/models")
            {
                var models = new List<VisionModelInfo>();
                if (!NoFaceModel)
                {
                    models.Add(new() { Id = "yunet-detect", Version = "1", Task = VisionTasks.FaceDetect, LicenceClass = "commercial_ok", Source = "catalogue" });
                    models.Add(new() { Id = FaceModelId, Version = FaceModelVersion, Task = VisionTasks.Face, Dim = 128, LicenceClass = "commercial_ok", Source = "catalogue" });
                    models.AddRange(ExtraFaceModels.Select(m => new VisionModelInfo { Id = m.Id, Version = m.Version, Task = VisionTasks.Face, Dim = 128, LicenceClass = "commercial_ok", Source = "catalogue" }));
                }

                await Json(ctx, 200, AiHostJson.Serialize(models, AiHostJsonContext.Default.ListVisionModelInfo));
            }
            else if (method == "GET" && path == "/host/capabilities")
            {
                var caps = new HostCapabilities { Endpoints = FacesAvailable ? [EndpointNames.Uploads, EndpointNames.FacesAnalyse] : [EndpointNames.Uploads] };
                await Json(ctx, 200, AiHostJson.Serialize(caps, AiHostJsonContext.Default.HostCapabilities));
            }
            else if (method == "POST" && path == "/host/uploads")
            {
                await HandleUploadAsync(ctx);
            }
            else if (method == "DELETE" && path.StartsWith("/host/uploads/", StringComparison.Ordinal))
            {
                Interlocked.Increment(ref _deleteCalls);
                _uploads.TryRemove(path["/host/uploads/".Length..], out _);
                ctx.Response.StatusCode = 204;
                ctx.Response.Close();
            }
            else if (method == "POST" && path == "/host/faces/analyse")
            {
                await HandleAnalyseAsync(ctx);
            }
            else
            {
                await Error(ctx, ErrorCodes.NotFound);
            }
        }
        catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or IOException)
        {
            // the client went away
        }
    }

    private bool Authorised(HttpListenerContext ctx) =>
        ctx.Request.Headers["Authorization"] == "Bearer " + Token;

    private async Task HandleUploadAsync(HttpListenerContext ctx)
    {
        Interlocked.Increment(ref _uploadCalls);
        var type = ctx.Request.ContentType ?? "";
        using var ms = new MemoryStream();
        await ctx.Request.InputStream.CopyToAsync(ms);
        if (_uploads.Count >= 4)
        {
            UploadsOverLimit++;
            await Error(ctx, ErrorCodes.QueueFull, 20);
            return;
        }

        if (type is not ("image/jpeg" or "image/png" or "image/webp"))
        {
            await Error(ctx, ErrorCodes.UnsupportedMedia);
            return;
        }

        var id = "upl_" + Interlocked.Increment(ref _uploadSeq).ToString("x32");
        _uploads[id] = ms.ToArray();
        MaxOpenUploads = Math.Max(MaxOpenUploads, _uploads.Count);
        var info = new UploadInfo { Id = id, Bytes = ms.Length, ContentType = type, ExpiresAt = DateTimeOffset.UtcNow.AddHours(24) };
        await Json(ctx, 201, AiHostJson.Serialize(info, AiHostJsonContext.Default.UploadInfo));
    }

    private async Task HandleAnalyseAsync(HttpListenerContext ctx)
    {
        var n = Interlocked.Increment(ref _analyseCalls);
        OnAnalyse?.Invoke(n);
        if (RevokeAfterAnalyses > 0 && n > RevokeAfterAnalyses)
        {
            await Error(ctx, ErrorCodes.TokenRevoked);
            return;
        }

        if (AlwaysError is not null)
        {
            await Error(ctx, AlwaysError);
            return;
        }

        using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
        var request = AiHostJson.Deserialize(await reader.ReadToEndAsync(), AiHostJsonContext.Default.FaceAnalyseRequest);
        if (request?.UploadId is not { } id || !_uploads.TryGetValue(id, out var file))
        {
            await Error(ctx, ErrorCodes.NotFound);
            return;
        }

        var modelId = request.Model ?? FaceModelId;
        var modelVersion = modelId == FaceModelId ? FaceModelVersion : ExtraFaceModels.FirstOrDefault(m => m.Id == modelId).Version;
        if (modelVersion is null)
        {
            await Error(ctx, ErrorCodes.ModelNotInstalled);
            return;
        }

        Interlocked.Increment(ref _inFlightUploads);
        try
        {
            await Task.Delay(Math.Max(3, AnalyseDelayMs));
            var text = Encoding.ASCII.GetString(file, 0, Math.Min(file.Length, 400));
            var hash = Convert.ToHexString(SHA256.HashData(file));
            if (text.Contains("BAD", StringComparison.Ordinal))
            {
                await Error(ctx, ErrorCodes.DecodeFailed);
                return;
            }

            if (text.Contains("FLAKY", StringComparison.Ordinal) && _flakyDone.TryAdd(hash, 1))
            {
                await Error(ctx, ErrorCodes.EngineError);
                return;
            }

            if (text.Contains("QFULL", StringComparison.Ordinal) && _flakyDone.TryAdd("q" + hash, 1))
            {
                await Error(ctx, ErrorCodes.QueueFull, 10);
                return;
            }

            AnalysedUploadNames.Enqueue(hash);
            var faces = new List<FaceInfo>();
            var start = text.IndexOf("PF:", StringComparison.Ordinal);
            if (start >= 0)
            {
                var end = text.IndexOf(';', start);
                var list = text[(start + 3)..end].Split(',', StringSplitOptions.RemoveEmptyEntries);
                var x = 10f;
                foreach (var entry in list)
                {
                    var quality = 0.9f;
                    var at = entry.IndexOf('@', StringComparison.Ordinal);
                    var entryText = entry;
                    if (at >= 0)
                    {
                        quality = float.Parse(entry[(at + 1)..], System.Globalization.CultureInfo.InvariantCulture);
                        entryText = entry[..at];
                    }

                    var parts = entryText.Split('*');
                    var size = parts.Length > 1 ? float.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture) : 50f;
                    var vector = Embed(parts[0], file);
                    faces.Add(new FaceInfo
                    {
                        Box = [x, 10, size, size],
                        Score = 0.95f,
                        Landmarks = [[0, 0], [0, 0], [0, 0], [0, 0], [0, 0]],
                        Quality = quality,
                        Embedding = BadEmbedding ? "AAAA" : Convert.ToBase64String(MemoryMarshal.AsBytes<float>(vector)),
                    });
                    x += size + 5;
                }
            }

            var response = new FaceAnalyseResponse
            {
                Model = new FaceModelRef { Id = modelId, Version = AnswerWithVersion ?? modelVersion, Dim = 128 },
                Faces = faces,
                Width = 800,
                Height = 600,
            };
            Interlocked.Increment(ref _completed);
            await Json(ctx, 200, AiHostJson.Serialize(response, AiHostJsonContext.Default.FaceAnalyseResponse));
        }
        finally
        {
            Interlocked.Decrement(ref _inFlightUploads);
        }
    }

    private static async Task Json(HttpListenerContext ctx, int status, string json)
    {
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/json";
        var bytes = Encoding.UTF8.GetBytes(json);
        await ctx.Response.OutputStream.WriteAsync(bytes);
        ctx.Response.Close();
    }

    private static Task Error(HttpListenerContext ctx, string code, int? retryAfterMs = null)
    {
        var info = ErrorCatalog.Get(code);
        var json = AiHostJson.Serialize(ErrorCatalog.Create(code, "fake " + code, retryAfterMs: retryAfterMs), AiHostJsonContext.Default.ApiError);
        return Json(ctx, info.HttpStatus, json);
    }
}
