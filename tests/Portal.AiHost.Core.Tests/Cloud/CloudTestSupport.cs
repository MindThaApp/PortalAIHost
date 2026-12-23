using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Portal.AiHost.Core.Cloud;
using Portal.AiHost.Core.Tests.Backends;
using Portal.AiHost.Core.Backends;

namespace Portal.AiHost.Core.Tests.Cloud;

/// <summary>A scripted RunPod: no network. Records every request (path, method, body) and never sees a real key.</summary>
internal sealed class ScriptedRunPod : HttpMessageHandler
{
    public ConcurrentQueue<string> Statuses { get; } = new();
    public string FinalStatus { get; set; } = "COMPLETED";
    public double ExecutionMsPerStatus { get; set; } = 1000;
    /// <summary>False: a job that still works does not name its work time.</summary>
    public bool NamesTimeWhileWorking { get; set; } = true;
    /// <summary>Called when a status request arrives, before it is answered.</summary>
    public Func<string, CancellationToken, Task>? OnStatus { get; set; }
    public string? OutputJson { get; set; }
    /// <summary>Called when the result file is downloaded (a request to a host other than the API).</summary>
    public Action? OnDownload { get; set; }
    /// <summary>Called when a cancel request arrives, before it is answered.</summary>
    public Action? OnCancel { get; set; }
    public HttpStatusCode RunStatus { get; set; } = HttpStatusCode.OK;
    public HttpStatusCode StatusStatus { get; set; } = HttpStatusCode.OK;
    public HttpStatusCode CancelStatus { get; set; } = HttpStatusCode.OK;
    public List<(HttpMethod Method, string Path, string Body, string? Auth)> Calls { get; } = [];
    public List<Uri> RequestUris { get; } = [];
    public Queue<HttpResponseMessage> DownloadResponses { get; } = new();
    private int _polls;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        lock (Calls)
        {
            Calls.Add((request.Method, request.RequestUri!.AbsolutePath, body, request.Headers.Authorization?.ToString()));
            RequestUris.Add(request.RequestUri!);
        }

        var path = request.RequestUri!.AbsolutePath;
        if (!string.Equals(request.RequestUri.Host, RunPodServerlessProvider.ApiHost, StringComparison.OrdinalIgnoreCase))
        {
            OnDownload?.Invoke();
            if (DownloadResponses.TryDequeue(out var scripted))
            {
                return scripted;
            }

            var mp4 = new byte[64];
            Encoding.ASCII.GetBytes("ftypisom").CopyTo(mp4, 4);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(mp4) };
        }

        if (path.EndsWith("/run", StringComparison.Ordinal))
        {
            return Json(RunStatus, """{"id":"job-1","status":"IN_QUEUE"}""");
        }

        if (path.Contains("/cancel/", StringComparison.Ordinal))
        {
            OnCancel?.Invoke();
            return Json(CancelStatus, CancelStatus == HttpStatusCode.OK ? """{"id":"job-1","status":"CANCELLED"}""" : "{}");
        }

        if (path.Contains("/status/", StringComparison.Ordinal))
        {
            if (StatusStatus != HttpStatusCode.OK)
            {
                return Json(StatusStatus, "{}");
            }

            var n = Interlocked.Increment(ref _polls);
            var status = Statuses.TryDequeue(out var s) ? s : FinalStatus;
            var exec = status == "IN_QUEUE" ? 0 : ExecutionMsPerStatus * n;
            if (OnStatus is { } onStatus)
            {
                await onStatus(status, ct);
            }

            var output = status == "COMPLETED" ? OutputJson ?? "null" : "null";
            var time = status == "IN_PROGRESS" && !NamesTimeWhileWorking ? "" : $"\"executionTime\":{exec.ToString(System.Globalization.CultureInfo.InvariantCulture)},";
            return Json(HttpStatusCode.OK, $$"""{"id":"job-1","status":"{{status}}",{{time}}"output":{{output}}}""");
        }

        return Json(HttpStatusCode.NotFound, "{}");
    }

    public int CallsTo(string part) { lock (Calls) { return Calls.Count(c => c.Path.Contains(part, StringComparison.Ordinal)); } }

    private static HttpResponseMessage Json(HttpStatusCode code, string json) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}

/// <summary>A scripted Replicate API: no network. Records every request (path, method, body, auth) and never sees a real key.</summary>
internal sealed class ScriptedReplicate : HttpMessageHandler
{
    public ConcurrentQueue<string> Statuses { get; } = new();
    public string FinalStatus { get; set; } = "succeeded";
    public double? PredictTimeSeconds { get; set; }
    public string? OutputJson { get; set; }
    public string? ErrorText { get; set; }
    public Action? OnDownload { get; set; }
    public Action? OnCancel { get; set; }
    public HttpStatusCode CreateStatus { get; set; } = HttpStatusCode.Created;
    public HttpStatusCode GetStatus { get; set; } = HttpStatusCode.OK;
    public HttpStatusCode CancelStatus { get; set; } = HttpStatusCode.OK;
    public HttpStatusCode DownloadStatus { get; set; } = HttpStatusCode.OK;
    public byte[]? DownloadBytes { get; set; }
    public string DownloadContentType { get; set; } = "video/mp4";
    public string PredictionId { get; set; } = "pred-1";
    public List<(HttpMethod Method, string Path, string Body, string? Auth)> Calls { get; } = [];
    public List<Uri> RequestUris { get; } = [];
    public Queue<HttpResponseMessage> DownloadResponses { get; } = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        lock (Calls)
        {
            Calls.Add((request.Method, request.RequestUri!.AbsolutePath, body, request.Headers.Authorization?.ToString()));
            RequestUris.Add(request.RequestUri!);
        }

        var host = request.RequestUri!.Host;
        var path = request.RequestUri.AbsolutePath;

        if (request.Method == HttpMethod.Get && !path.StartsWith("/v1/predictions", StringComparison.Ordinal))
        {
            if (DownloadResponses.TryDequeue(out var scripted))
            {
                OnDownload?.Invoke();
                return scripted;
            }
        }

        if (string.Equals(host, "replicate.delivery", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".replicate.delivery", StringComparison.OrdinalIgnoreCase))
        {
            OnDownload?.Invoke();

            var payload = DownloadBytes;
            if (payload is null)
            {
                payload = new byte[64];
                Encoding.ASCII.GetBytes("ftypisom").CopyTo(payload, 4);
            }

            var content = new ByteArrayContent(payload);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(DownloadContentType);
            return new HttpResponseMessage(DownloadStatus) { Content = content };
        }

        if (request.Method == HttpMethod.Post &&
            (path == "/v1/predictions" || (path.StartsWith("/v1/models/", StringComparison.Ordinal) && path.EndsWith("/predictions", StringComparison.Ordinal))))
        {
            return Json(CreateStatus, CreateStatus is HttpStatusCode.OK or HttpStatusCode.Created
                ? $$"""{"id":"{{PredictionId}}","status":"starting"}"""
                : "{}");
        }

        if (request.Method == HttpMethod.Post && path.StartsWith("/v1/predictions/", StringComparison.Ordinal) && path.EndsWith("/cancel", StringComparison.Ordinal))
        {
            OnCancel?.Invoke();
            return Json(CancelStatus, CancelStatus == HttpStatusCode.OK
                ? $$"""{"id":"{{PredictionId}}","status":"canceled"}"""
                : "{}");
        }

        if (request.Method == HttpMethod.Get && path.StartsWith("/v1/predictions/", StringComparison.Ordinal))
        {
            if (GetStatus != HttpStatusCode.OK)
            {
                return Json(GetStatus, "{}");
            }

            var status = Statuses.TryDequeue(out var s) ? s : FinalStatus;
            var metrics = PredictTimeSeconds is { } sec
                ? $$"""{"predict_time":{{sec.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}"""
                : "null";
            var output = status == "succeeded" ? OutputJson ?? "null" : "null";
            var error = ErrorText is null ? "null" : JsonSerializer.Serialize(ErrorText);
            return Json(HttpStatusCode.OK,
                $$"""{"id":"{{PredictionId}}","status":"{{status}}","metrics":{{metrics}},"output":{{output}},"error":{{error}}}""");
        }

        return Json(HttpStatusCode.NotFound, "{}");
    }

    public int CallsTo(string part) { lock (Calls) { return Calls.Count(c => c.Path.Contains(part, StringComparison.Ordinal)); } }

    private static HttpResponseMessage Json(HttpStatusCode code, string json) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}

/// <summary>A clock that moves forward by exactly the delay each timer asks for, so waits cost no real time.</summary>
internal sealed class AutoAdvanceTime : TimeProvider
{
    private long _ticks = new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero).UtcTicks;

    private long _wall;
    private long _sleep;

    /// <summary>The PC sleeps this long during the next wait.</summary>
    public void SleepInNextWait(TimeSpan by) => Interlocked.Exchange(ref _sleep, by.Ticks);

    public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref _ticks) + Interlocked.Read(ref _wall), TimeSpan.Zero);

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => Interlocked.Read(ref _ticks);

    /// <summary>Someone sets the clock of the PC: the time that really passed does not change.</summary>
    public void SetWallClock(TimeSpan by) => Interlocked.Add(ref _wall, by.Ticks);

    public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        Interlocked.Add(ref _ticks, dueTime.Ticks + Interlocked.Exchange(ref _sleep, 0));
        _ = Task.Run(() => callback(state));
        return new NullTimer();
    }

    private sealed class NullTimer : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) => true;

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

/// <summary>A temp data folder, a store pair and a service wired to a scripted RunPod.</summary>
/// <summary>A shared monthly budget the tests move by hand. Cap 0 here means no monthly limit is tested.</summary>
internal sealed class TestBudget : IMonthlyCloudBudget
{
    public decimal MonthlyCap { get; set; } = 1_000_000m;
    public bool LedgerUsable { get; set; } = true;
    public string? UnusableReason { get; set; }
    public Action? OnReload { get; set; }
    public void Reload() => OnReload?.Invoke();
    public decimal Spent { get; set; }
    public List<(string Provider, decimal Usd)> Recorded { get; } = [];
    public decimal SpentThisMonth() => Spent + Recorded.Sum(r => r.Usd);
    public decimal SpentThisMonthRecorded() => SpentThisMonth();
    /// <summary>Called before an amount is recorded (a test can look at the disk then, or throw).</summary>
    public Action? OnRecord { get; set; }

    public bool TryRecord(string providerId, decimal usd)
    {
        OnRecord?.Invoke();
        Recorded.Add((providerId, usd));
        return true;
    }
}

internal sealed class CloudRig : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "cloud-rig-" + Guid.NewGuid().ToString("N"));
    public ScriptedRunPod Handler { get; } = new();
    public TestBudget Budget { get; } = new();
    public CloudRenderStore Store { get; }
    public CloudSpendStore Spend { get; }
    public CloudRenderService Service { get; }
    public AutoAdvanceTime Time { get; } = new();
    public HttpClient Http { get; }

    public CloudRig(bool personal = true, bool fakeEnv = false, bool enable = true, string key = "rpa_TESTKEY_1234", string endpoint = "ep123",
        Action<CloudRenderSettings>? tweak = null, TimeSpan? startAllowance = null, TimeSpan? stopAllowance = null, TimeSpan? idleAllowance = null)
    {
        Directory.CreateDirectory(Root);
        Store = new CloudRenderStore(Root);
        Spend = new CloudSpendStore(Root, Time);
        Http = new HttpClient(Handler);
        var keys = new BackendStore(Root, new XorKeyProtector());
        Service = new CloudRenderService(Store, Spend, keys, Http, () => FindFfmpeg(), new CloudRenderOptions
        {
            Budget = Budget,
            PersonalBuild = () => personal,
            FakeFromEnvironment = () => fakeEnv,
            PollInterval = TimeSpan.FromSeconds(1),
            StartAllowance = startAllowance ?? TimeSpan.Zero, // most tests count exact seconds; the margin has its own tests
            StopAllowance = stopAllowance ?? TimeSpan.Zero,
            IdleAllowance = idleAllowance ?? TimeSpan.Zero,
            Time = Time,
            Fake = new FakeCloudOptions { QueueDelay = TimeSpan.FromSeconds(2), RunDelay = TimeSpan.FromSeconds(2), Time = Time },
        });
        if (key.Length > 0)
        {
            Service.SaveKey(key);
        }

        Store.Update(s =>
        {
            s.Enabled = enable;
            s.EndpointId = endpoint;
            tweak?.Invoke(s);
        });
    }

    public static string? FindFfmpeg()
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            try
            {
                var p = Path.Combine(dir, "ffmpeg.exe");
                if (File.Exists(p))
                {
                    return p;
                }
            }
            catch (ArgumentException)
            {
            }
        }

        return null;
    }

    public static CloudRenderRequest Request(string prompt = "a lighthouse", int frames = 33) =>
        new(new System.Text.Json.Nodes.JsonObject { ["1"] = new System.Text.Json.Nodes.JsonObject { ["class_type"] = "KSampler" } }, [], prompt, 512, 320, frames, 16, 8);

    public void Dispose()
    {
        Http.Dispose();
        try
        {
            Directory.Delete(Root, true); // this test's own temp folder
        }
        catch (IOException)
        {
        }
    }
}
