using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Backends.ComfyUi;

namespace Portal.AiHost.Core.Cloud;

/// <summary>Timing and failure settings of <see cref="FakeCloudProvider"/>.</summary>
public sealed class FakeCloudOptions
{
    /// <summary>How long a job reports IN_QUEUE.</summary>
    public TimeSpan QueueDelay { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>How long a job reports IN_PROGRESS before it completes or fails.</summary>
    public TimeSpan RunDelay { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>The made-up price per GPU second, so the cost paths of the Host and its apps get exercised. Nothing is ever charged.</summary>
    public double PricePerGpuSecondUsd { get; set; } = 0.0005;

    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>The longest side of the made clip, to keep it quick to make.</summary>
    public int MaxSide { get; init; } = 640;
}

/// <summary>
/// The in-process stand-in for a cloud provider (<c>cloud:fake</c>): it walks the same state machine as the real one
/// (queued, running, completed or failed) and returns a short ffmpeg <c>testsrc</c> MP4 with the requested frame count. It
/// costs nothing and never leaves the PC. A failure is injected with a prompt word:
/// <c>[cloud-fail:failed]</c>, <c>[cloud-fail:timeout]</c>, <c>[cloud-fail:no_output]</c> or <c>[cloud-fail:unreachable]</c>,
/// and <c>[cloud-slow]</c> makes the run last a minute so a cancel or an idle cancel can be tried.
/// </summary>
public sealed class FakeCloudProvider(Func<string?> ffmpegPath, FakeCloudOptions? options = null) : ICloudRenderProvider
{
    private readonly FakeCloudOptions _o = options ?? new FakeCloudOptions();
    private readonly ConcurrentDictionary<string, FakeJob> _jobs = new();
    private int _next;

    public string Id => CloudBackendIds.Fake;

    public string DisplayName => "Test provider";

    public double? PricePerGpuSecondUsd => _o.PricePerGpuSecondUsd;

    /// <summary>The mode to inject into the next submitted job (then cleared); a prompt word wins over it.</summary>
    public string? FailNext
    {
        get => Volatile.Read(ref _failNext);
        set => Volatile.Write(ref _failNext, value);
    }

    private string? _failNext;

    /// <summary>Tests: called before each status answer; it may throw like a broken connection.</summary>
    internal Action? BeforeStatus { get; set; }
    internal Action? BeforeCancel { get; set; }

    /// <summary>Tests: the clip to give back, so none has to be made, and how often it was fetched.</summary>
    internal byte[]? Clip { get; set; }
    internal int Fetched => Volatile.Read(ref _fetched);
    private int _fetched;

    public int Submitted => Volatile.Read(ref _next);

    public Task<string> SubmitAsync(CloudRenderRequest request, CancellationToken ct)
    {
        var mode = FailureIn(request.Prompt) ?? Interlocked.Exchange(ref _failNext, null);
        if (mode == "unreachable")
        {
            // Models a provider that cannot be reached at all (connection refused): nothing was sent, no job exists.
            throw new CloudProviderException(CloudFailureReasons.ProviderFailed, "The provider did not answer.") { NotAccepted = true };
        }

        var id = "fake-" + Interlocked.Increment(ref _next).ToString(CultureInfo.InvariantCulture);
        var slow = request.Prompt.Contains("[cloud-slow]", StringComparison.OrdinalIgnoreCase);
        _jobs[id] = new FakeJob(request, _o.Time.GetUtcNow(), mode, slow);
        return Task.FromResult(id);
    }

    public async Task<CloudRenderStatus> GetStatusAsync(string remoteId, CancellationToken ct)
    {
        BeforeStatus?.Invoke();
        if (!_jobs.TryGetValue(remoteId, out var job))
        {
            throw new CloudProviderException(CloudFailureReasons.ProviderFailed, "The provider does not know that job.");
        }

        if (job.Cancelled)
        {
            return new CloudRenderStatus(CloudJobState.Cancelled, "CANCELLED", null, null, null);
        }

        var elapsed = _o.Time.GetUtcNow() - job.Created;
        var run = job.Slow ? TimeSpan.FromMinutes(1) : _o.RunDelay;
        if (elapsed < _o.QueueDelay)
        {
            return new CloudRenderStatus(CloudJobState.Queued, "IN_QUEUE", null, null, null);
        }

        var running = elapsed - _o.QueueDelay;
        if (running < run)
        {
            return new CloudRenderStatus(CloudJobState.Running, "IN_PROGRESS", running.TotalSeconds, null, null);
        }

        var seconds = run.TotalSeconds;
        switch (job.Mode)
        {
            case "failed":
                return new CloudRenderStatus(CloudJobState.Failed, "FAILED", seconds, null, "The test provider was told to fail.");
            case "timeout":
                return new CloudRenderStatus(CloudJobState.TimedOut, "TIMED_OUT", seconds, null, null);
            case "no_output":
                return new CloudRenderStatus(CloudJobState.Failed, "COMPLETED", seconds, null, "The provider finished but sent no video.");
        }

        job.Bytes ??= Clip ?? await MakeClipAsync(job.Request, ct).ConfigureAwait(false);
        return new CloudRenderStatus(CloudJobState.Completed, "COMPLETED", seconds, new CloudOutput(job.Bytes, null, ".mp4"), null);
    }

    public Task CancelAsync(string remoteId, CancellationToken ct)
    {
        BeforeCancel?.Invoke();
        if (_jobs.TryGetValue(remoteId, out var job))
        {
            job.Cancelled = true;
        }

        return Task.CompletedTask;
    }

    public Task<ComfyUiOutputFile> FetchOutputAsync(CloudOutput output, CancellationToken ct)
    {
        Interlocked.Increment(ref _fetched);
        return Task.FromResult(new ComfyUiOutputFile(output.Bytes ?? [], output.Extension, "video/mp4"));
    }

    private static string? FailureIn(string prompt)
    {
        const string tag = "[cloud-fail:";
        var i = prompt.IndexOf(tag, StringComparison.OrdinalIgnoreCase);
        if (i < 0)
        {
            return null;
        }

        var end = prompt.IndexOf(']', i);
        return end < 0 ? null : prompt[(i + tag.Length)..end].Trim().ToLowerInvariant();
    }

    private async Task<byte[]> MakeClipAsync(CloudRenderRequest r, CancellationToken ct)
    {
        var exe = ffmpegPath();
        if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
        {
            throw new CloudProviderException(CloudFailureReasons.ProviderFailed, "The test provider needs ffmpeg, and it is not installed.");
        }

        var side = Math.Max(r.Width, r.Height);
        var scale = side > _o.MaxSide ? (double)_o.MaxSide / side : 1;
        var w = Math.Max(64, (int)(r.Width * scale) / 2 * 2);
        var h = Math.Max(64, (int)(r.Height * scale) / 2 * 2);
        var fps = Math.Clamp(r.Fps, 1, 60);
        var frames = Math.Clamp(r.Frames, 1, 600);
        var temp = Path.Combine(Path.GetTempPath(), "portal-ai-host-fake-cloud-" + Guid.NewGuid().ToString("N") + ".mp4");
        try
        {
            var psi = new ProcessStartInfo(exe)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            };
            foreach (var a in new[]
                     {
                         "-hide_banner", "-loglevel", "error", "-y", "-f", "lavfi", "-i",
                         $"testsrc=size={w}x{h}:rate={fps}", "-frames:v", frames.ToString(CultureInfo.InvariantCulture),
                         "-pix_fmt", "yuv420p", "-c:v", "libx264", "-preset", "ultrafast", "-movflags", "+faststart", temp,
                     })
            {
                psi.ArgumentList.Add(a);
            }

            using var p = Process.Start(psi) ?? throw new CloudProviderException(CloudFailureReasons.ProviderFailed, "ffmpeg did not start.");
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromMinutes(2));
            _ = p.StandardOutput.ReadToEndAsync(cts.Token);
            _ = p.StandardError.ReadToEndAsync(cts.Token);
            try
            {
                await p.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    p.Kill(true);
                }
                catch (InvalidOperationException)
                {
                }

                throw;
            }

            if (p.ExitCode != 0 || !File.Exists(temp))
            {
                throw new CloudProviderException(CloudFailureReasons.ProviderFailed, "The test provider could not make the clip.");
            }

            return await File.ReadAllBytesAsync(temp, ct).ConfigureAwait(false);
        }
        finally
        {
            try
            {
                File.Delete(temp); // the file this method just made in the temp folder
            }
            catch (IOException)
            {
            }
        }
    }

    private sealed class FakeJob(CloudRenderRequest request, DateTimeOffset created, string? mode, bool slow)
    {
        public CloudRenderRequest Request { get; } = request;
        public DateTimeOffset Created { get; } = created;
        public string? Mode { get; } = mode;
        public bool Slow { get; } = slow;
        public volatile bool Cancelled;
        public byte[]? Bytes;
    }
}
