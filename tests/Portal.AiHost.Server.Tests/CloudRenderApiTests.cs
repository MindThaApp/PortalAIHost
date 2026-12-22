using System.Net;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Backends;
using Portal.AiHost.Core.Cloud;
using Portal.AiHost.Core.Generation;
using Portal.AiHost.Core.Remote.Client;
using Portal.AiHost.Core.Tests.Remote;
using Portal.AiHost.FakeEngine;

namespace Portal.AiHost.Server.Tests;

/// <summary>Cloud video backend over the loopback API, with the in-process <c>cloud:fake</c> provider only (no network, no cost).</summary>
public sealed class CloudRenderApiTests : IAsyncLifetime
{
    private TestHost _host = null!;
    private FakeCloudOptions _fakeOptions = null!;
    private FakeGenerationEngine _engine = null!;
    private FakeGenerationModels _models = null!;
    private GenerationOutputFolder _output = null!;
    private GenerationService _service = null!;
    private UploadService _uploads = null!;
    private CloudRenderStore _store = null!;
    private CloudSpendStore _spend = null!;
    private CloudRenderService _cloud = null!;

    private const string SmallVideo = """{ "prompt": "a small clip", "width": 512, "height": 512, "steps": 8, "frames": 33, "seed": 7, "backend": "cloud" }""";
    private const string BigVideo = """{ "prompt": "a big clip", "width": 1280, "height": 704, "steps": 30, "frames": 241, "seed": 7, "backend": "cloud" }""";

    public async ValueTask InitializeAsync() => await StartAsync(personalBuild: true);

    private async Task StartAsync(bool personalBuild, TimeSpan? confirmWindow = null, IHardwareProbe? hardware = null)
    {
        _host = await TestHost.StartAsync(withModels: false, hardware: hardware);
        _engine = new FakeGenerationEngine();
        _models = new FakeGenerationModels(Path.Combine(_host.RootPath, "models"));
        _output = new GenerationOutputFolder(Path.Combine(_host.RootPath, "generated"));
        _uploads = new UploadService(new UploadServiceOptions
        {
            Folder = Path.Combine(_host.RootPath, "uploads"),
            Media = new UploadProbeTools(),
            SweepInterval = TimeSpan.Zero,
        });
        _uploads.MapRoutes(_host.Runtime.Pipeline);
        var data = Path.Combine(_host.RootPath, "cloud-data");
        Directory.CreateDirectory(data);
        _store = new CloudRenderStore(data);
        _spend = new CloudSpendStore(data);
        _cloud = new CloudRenderService(_store, _spend, new BackendStore(data, new TestProtector()), new HttpClient(), FindFfmpeg,
            new CloudRenderOptions
            {
                PersonalBuild = () => personalBuild,
                FakeFromEnvironment = () => true,
                PollInterval = TimeSpan.FromMilliseconds(20),
                Fake = _fakeOptions = new FakeCloudOptions { QueueDelay = TimeSpan.FromMilliseconds(50), RunDelay = TimeSpan.FromMilliseconds(100) },
            });
        _service = new GenerationService(new GenerationServiceOptions
        {
            Uploads = _uploads,
            Runtime = _host.Runtime,
            Scheduler = _host.Scheduler,
            Engine = _engine,
            Models = _models,
            Output = _output,
            Cloud = _cloud,
            CancelWait = TimeSpan.FromSeconds(5),
            CloudConfirmationWindow = confirmWindow ?? TimeSpan.FromMinutes(15),
        });
        _service.MapRoutes(_host.Runtime.Pipeline);
    }

    public async ValueTask DisposeAsync() => await StopAsync();

    private async Task StopAsync()
    {
        _engine.Gate?.TrySetResult();
        await _service.DisposeAsync();
        _uploads.Dispose();
        await _host.DisposeAsync();
    }

    private sealed class TestProtector : ISecretProtector
    {
        public byte[] Protect(byte[] plaintext) => plaintext.Select(b => (byte)(b ^ 0x5A)).ToArray();

        public byte[] Unprotect(byte[] protectedData) => protectedData.Select(b => (byte)(b ^ 0x5A)).ToArray();
    }

    private static string? FindFfmpeg()
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim().Trim('"'), "ffmpeg.exe");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch (ArgumentException)
            {
            }
        }

        return null;
    }

    private async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(HttpMethod method, string path, string token, string? json = null)
    {
        using var response = await _host.Http.SendAsync(_host.Authed(method, path, token, json));
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone());
    }

    private Task<(HttpStatusCode Status, JsonElement Body)> PostVideoAsync(string token, string body, bool dryRun = false) =>
        SendAsync(HttpMethod.Post, Routes.VideoJobs + (dryRun ? "?dry_run=true" : ""), token, body);

    /// <summary>Creates a job; a cloud job is confirmed the way the owner does it (in the Host window), so it runs.</summary>
    private async Task<string> CreateAsync(string token, string body)
    {
        var id = await CreateWaitingAsync(token, body);
        var job = await GetJobAsync(token, id);
        if (job.TryGetProperty("backend", out var backend) && backend.GetString()!.StartsWith("cloud", StringComparison.Ordinal))
        {
            await WaitForAsync(token, id, GenerationJobStates.AwaitingConfirmation);
            _service.ConfirmCloudJob(id, (await GetJobAsync(token, id)).GetProperty("estimate_usd").GetDouble());
        }

        return id;
    }

    /// <summary>Creates a job and leaves it as it is (a cloud job waits for its confirmation).</summary>
    private async Task<string> CreateWaitingAsync(string token, string body)
    {
        var (status, job) = await PostVideoAsync(token, body);
        Assert.True(status == HttpStatusCode.Accepted, job.ToString());
        return job.GetProperty("id").GetString()!;
    }

    private async Task<JsonElement> GetJobAsync(string token, string id) =>
        (await SendAsync(HttpMethod.Get, $"{Routes.VideoJobs}/{id}", token)).Body;

    private async Task<JsonElement> WaitForAsync(string token, string id, params string[] states)
    {
        JsonElement job = default;
        for (var i = 0; i < 400; i++)
        {
            (_, job) = await SendAsync(HttpMethod.Get, $"{Routes.VideoJobs}/{id}", token);
            if (states.Contains(job.GetProperty("state").GetString()))
            {
                return job;
            }

            await Task.Delay(25);
        }

        Assert.Fail($"Job {id} never reached {string.Join("/", states)}: {job}");
        return job;
    }

    private static void AssertError(HttpStatusCode status, JsonElement body, HttpStatusCode expected, string code)
    {
        Assert.Equal(expected, status);
        Assert.Equal(code, body.GetProperty("error").GetProperty("code").GetString());
    }

    private async Task<int> JobCountAsync(string token)
    {
        var (_, list) = await SendAsync(HttpMethod.Get, Routes.VideoJobs, token);
        return list.GetProperty("data").GetArrayLength();
    }

    private static string Prompt(string text) =>
        $$"""{ "prompt": "{{text}}", "width": 512, "height": 512, "steps": 8, "frames": 33, "seed": 7, "backend": "cloud" }""";

    [Fact]
    public async Task Capabilities_list_the_local_and_the_fake_cloud_backend()
    {
        _models.Empty = true;
        await _service.RefreshAvailabilityAsync();
        var token = await _host.GetTokenAsync();
        var (status, caps) = await SendAsync(HttpMethod.Get, Routes.Capabilities, token);
        Assert.Equal(HttpStatusCode.OK, status);

        var backends = caps.GetProperty("video").GetProperty("backends").EnumerateArray().ToDictionary(b => b.GetProperty("id").GetString()!);
        Assert.True(backends.ContainsKey("local"));
        Assert.True(backends.ContainsKey("cloud:fake"));

        var fake = backends["cloud:fake"];
        Assert.True(fake.GetProperty("available").GetBoolean());
        Assert.Equal(0.0005, fake.GetProperty("price_per_gpu_second_usd").GetDouble(), 6);
        Assert.Equal(241, fake.GetProperty("max_frames").GetInt32());
        Assert.Equal(1280, fake.GetProperty("max_side").GetInt32());

        var local = backends["local"];
        Assert.False(local.GetProperty("available").GetBoolean());
        Assert.Equal("no_model", local.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task Dry_run_on_cloud_estimates_the_cost_and_queues_nothing()
    {
        var token = await _host.GetTokenAsync();
        var (status, estimate) = await PostVideoAsync(token, SmallVideo, dryRun: true);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("cloud:fake", estimate.GetProperty("backend").GetString());
        Assert.True(estimate.GetProperty("estimated_cost_usd").GetDouble() > 0);
        Assert.Equal("built_in_rate", estimate.GetProperty("cost_basis").GetString());

        Assert.Equal(0, await JobCountAsync(token));
        Assert.Empty(_engine.Launches);
        Assert.Equal(0, _cloud.Fake.Submitted);
    }

    [Fact]
    public async Task Dry_run_on_local_has_no_cost()
    {
        var token = await _host.GetTokenAsync();
        var (status, estimate) = await PostVideoAsync(token, SmallVideo.Replace("\"cloud\"", "\"local\""), dryRun: true);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("local", estimate.GetProperty("backend").GetString());
        Assert.False(estimate.TryGetProperty("estimated_cost_usd", out _));
        Assert.Equal(0, await JobCountAsync(token));
        Assert.Empty(_engine.Launches);
    }

    [Fact]
    public async Task Auto_without_a_local_model_runs_on_the_fake_cloud()
    {
        _models.Empty = true;
        var token = await _host.GetTokenAsync();
        var id = await CreateAsync(token, SmallVideo.Replace("\"cloud\"", "\"auto\""));

        if (FindFfmpeg() is null)
        {
            var failed = await WaitForAsync(token, id, GenerationJobStates.Failed);
            Assert.Equal("provider_failed", failed.GetProperty("reason").GetString());
            Assert.Contains("ffmpeg", failed.GetProperty("error").GetProperty("message").GetString()!, StringComparison.OrdinalIgnoreCase);
            return;
        }

        var job = await WaitForAsync(token, id, GenerationJobStates.Succeeded, GenerationJobStates.Failed);
        Assert.True(job.GetProperty("state").GetString() == GenerationJobStates.Succeeded, job.ToString());
        Assert.Equal("cloud:fake", job.GetProperty("backend").GetString());
        Assert.True(job.GetProperty("cost_so_far_usd").GetDouble() > 0);
        Assert.Equal("COMPLETED", job.GetProperty("cloud_state").GetString());
        Assert.Equal("video/mp4", job.GetProperty("result").GetProperty("content_type").GetString());
        Assert.Empty(_engine.Launches);
    }

    [Fact]
    public async Task A_failing_provider_fails_the_job_with_provider_failed()
    {
        var token = await _host.GetTokenAsync();
        var id = await CreateAsync(token, Prompt("x [cloud-fail:failed]"));
        var job = await WaitForAsync(token, id, GenerationJobStates.Failed, GenerationJobStates.Succeeded);
        Assert.Equal(GenerationJobStates.Failed, job.GetProperty("state").GetString());
        Assert.Equal("provider_failed", job.GetProperty("reason").GetString());
        Assert.Equal(ErrorCodes.BackendUnavailable, job.GetProperty("error").GetProperty("code").GetString());
        Assert.Equal("cloud:fake", job.GetProperty("backend").GetString());
    }

    [Fact]
    public async Task A_provider_timeout_fails_the_job_with_timed_out()
    {
        var token = await _host.GetTokenAsync();
        var id = await CreateAsync(token, Prompt("x [cloud-fail:timeout]"));
        var job = await WaitForAsync(token, id, GenerationJobStates.Failed, GenerationJobStates.Succeeded);
        Assert.Equal(GenerationJobStates.Failed, job.GetProperty("state").GetString());
        Assert.Equal("timed_out", job.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task A_job_over_the_per_job_cap_is_refused_at_submit()
    {
        _store.Update(s => s.MaxJobUsd = 0.01);
        var token = await _host.GetTokenAsync();
        var (status, body) = await PostVideoAsync(token, BigVideo);
        AssertError(status, body, HttpStatusCode.TooManyRequests, ErrorCodes.CloudCapReached);
        Assert.Equal("cap", body.GetProperty("error").GetProperty("details").GetProperty("reason").GetString());
        Assert.Equal(0, await JobCountAsync(token));
        Assert.Equal(0, _cloud.Fake.Submitted);
    }

    [Fact]
    public async Task A_request_cost_limit_below_the_estimate_is_refused()
    {
        var token = await _host.GetTokenAsync();
        var body = BigVideo.Replace("\"backend\": \"cloud\"", "\"backend\": \"cloud\", \"max_cost_usd\": 0.0001");
        var (status, error) = await PostVideoAsync(token, body);
        AssertError(status, error, HttpStatusCode.TooManyRequests, ErrorCodes.CloudCapReached);
        Assert.Equal("cap", error.GetProperty("error").GetProperty("details").GetProperty("reason").GetString());
        Assert.Equal(0, await JobCountAsync(token));
    }

    [Fact]
    public async Task Cloud_in_a_build_without_cloud_is_feature_disabled_and_auto_keeps_the_local_error()
    {
        await StopAsync();
        await StartAsync(personalBuild: false);
        _models.Empty = true;
        var token = await _host.GetTokenAsync();

        var (status, body) = await PostVideoAsync(token, SmallVideo);
        AssertError(status, body, HttpStatusCode.NotFound, ErrorCodes.FeatureDisabled);

        (status, body) = await PostVideoAsync(token, SmallVideo.Replace("\"cloud\"", "\"auto\""));
        AssertError(status, body, HttpStatusCode.NotFound, ErrorCodes.ModelNotInstalled);
        Assert.Equal(0, await JobCountAsync(token));
    }

    [Fact]
    public async Task An_unknown_backend_and_a_backend_on_an_image_job_are_invalid()
    {
        var token = await _host.GetTokenAsync();
        var (status, body) = await PostVideoAsync(token, SmallVideo.Replace("\"cloud\"", "\"moon\""));
        AssertError(status, body, HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest);
        Assert.Equal("backend", body.GetProperty("error").GetProperty("param").GetString());

        (status, body) = await SendAsync(HttpMethod.Post, Routes.ImageJobs, token,
            """{ "prompt": "a lighthouse", "width": 512, "height": 512, "steps": 4, "backend": "cloud" }""");
        AssertError(status, body, HttpStatusCode.BadRequest, ErrorCodes.InvalidRequest);
        Assert.Equal("backend", body.GetProperty("error").GetProperty("param").GetString());
    }

    [Fact]
    public async Task Cancelling_a_running_cloud_job_cancels_it_at_the_provider()
    {
        var token = await _host.GetTokenAsync();
        var id = await CreateAsync(token, Prompt("slow [cloud-slow]"));
        for (var i = 0; i < 400 && _cloud.Fake.Submitted == 0; i++)
        {
            await Task.Delay(25);
        }

        Assert.Equal(1, _cloud.Fake.Submitted);
        var (status, job) = await SendAsync(HttpMethod.Delete, $"{Routes.VideoJobs}/{id}", token);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(GenerationJobStates.Cancelled, job.GetProperty("state").GetString());

        CloudJobState remote = CloudJobState.Running;
        for (var i = 0; i < 200 && remote != CloudJobState.Cancelled; i++)
        {
            remote = (await _cloud.Fake.GetStatusAsync("fake-1", CancellationToken.None)).State;
            await Task.Delay(25);
        }

        Assert.Equal(CloudJobState.Cancelled, remote);
        Assert.True(_spend.SpentToday() >= 0);
    }

    [Fact]
    public async Task A_used_up_day_cap_refuses_cloud_and_never_lets_auto_spend()
    {
        _spend.Add(100);
        _models.Empty = true;
        var token = await _host.GetTokenAsync();

        var (status, body) = await PostVideoAsync(token, SmallVideo);
        AssertError(status, body, HttpStatusCode.TooManyRequests, ErrorCodes.CloudCapReached);

        (status, body) = await PostVideoAsync(token, SmallVideo.Replace("\"cloud\"", "\"auto\""));
        AssertError(status, body, HttpStatusCode.NotFound, ErrorCodes.ModelNotInstalled);
        Assert.Equal(0, await JobCountAsync(token));
        Assert.Equal(0, _cloud.Fake.Submitted);
    }

    [Fact]
    public async Task A_cloud_job_waits_for_the_owner_and_sends_nothing_until_confirmed()
    {
        var token = await _host.GetTokenAsync();
        var id = await CreateWaitingAsync(token, SmallVideo);
        var job = await WaitForAsync(token, id, GenerationJobStates.AwaitingConfirmation);
        Assert.True(job.GetProperty("estimate_usd").GetDouble() > 0);
        Assert.Equal(JsonValueKind.String, job.GetProperty("confirm_expires_at").ValueKind);
        Assert.Equal("cloud:fake", job.GetProperty("backend").GetString());
        await Task.Delay(300);
        Assert.Equal(0, _cloud.Fake.Submitted);
        Assert.Equal(0.0, _spend.SpentToday());

        _service.ConfirmCloudJob(id, job.GetProperty("estimate_usd").GetDouble());
        for (var i = 0; i < 400 && _cloud.Fake.Submitted == 0; i++)
        {
            await Task.Delay(25);
        }

        Assert.Equal(1, _cloud.Fake.Submitted);
    }

    [Fact]
    public async Task A_paired_clients_token_cannot_confirm_a_cloud_job()
    {
        var token = await _host.GetTokenAsync();
        var id = await CreateWaitingAsync(token, SmallVideo);
        var job = await WaitForAsync(token, id, GenerationJobStates.AwaitingConfirmation);
        var body = $$"""{ "estimate_usd": {{job.GetProperty("estimate_usd").GetDouble().ToString(System.Globalization.CultureInfo.InvariantCulture)}} }""";

        var (status, error) = await SendAsync(HttpMethod.Post, $"{Routes.VideoJobs}/{id}/confirm", token, body);
        AssertError(status, error, HttpStatusCode.Forbidden, ErrorCodes.ConfirmationRequiredInHost);

        await Task.Delay(300);
        Assert.Equal(GenerationJobStates.AwaitingConfirmation, (await GetJobAsync(token, id)).GetProperty("state").GetString());
        Assert.Equal(0, _cloud.Fake.Submitted);
    }

    [Fact]
    public async Task A_changed_price_asks_again_and_a_job_not_waiting_cannot_be_confirmed()
    {
        var token = await _host.GetTokenAsync();
        var id = await CreateWaitingAsync(token, SmallVideo);
        var job = await WaitForAsync(token, id, GenerationJobStates.AwaitingConfirmation);
        var shown = job.GetProperty("estimate_usd").GetDouble();

        _fakeOptions.PricePerGpuSecondUsd *= 2;
        var changed = Assert.Throws<ApiException>(() => _service.ConfirmCloudJob(id, shown));
        Assert.Equal(ErrorCodes.PriceChanged, changed.Code);
        var now = (await GetJobAsync(token, id)).GetProperty("estimate_usd").GetDouble();
        Assert.True(now > shown);
        Assert.Equal(0, _cloud.Fake.Submitted);

        _service.ConfirmCloudJob(id, now);
        var again = Assert.Throws<ApiException>(() => _service.ConfirmCloudJob(id, now));
        Assert.Equal(ErrorCodes.JobNotAwaitingConfirmation, again.Code);
    }

    [Fact]
    public async Task The_caps_are_checked_again_when_the_owner_confirms()
    {
        var token = await _host.GetTokenAsync();
        var id = await CreateWaitingAsync(token, SmallVideo);
        var job = await WaitForAsync(token, id, GenerationJobStates.AwaitingConfirmation);

        _spend.Add(100);
        var refused = Assert.Throws<ApiException>(() => _service.ConfirmCloudJob(id, job.GetProperty("estimate_usd").GetDouble()));
        Assert.Equal(ErrorCodes.CloudCapReached, refused.Code);
        Assert.Equal(0, _cloud.Fake.Submitted);
    }

    [Fact]
    public async Task An_unconfirmed_cloud_job_expires_and_costs_nothing()
    {
        await StopAsync();
        await StartAsync(personalBuild: true, confirmWindow: TimeSpan.FromMilliseconds(300));
        var token = await _host.GetTokenAsync();
        var id = await CreateWaitingAsync(token, SmallVideo);
        var job = await WaitForAsync(token, id, GenerationJobStates.Failed);
        Assert.Equal("confirmation_expired", job.GetProperty("reason").GetString());
        Assert.Equal(0, _cloud.Fake.Submitted);
        Assert.Equal(0.0, _spend.SpentToday());
    }

    [Fact]
    public async Task Cancelling_a_job_that_waits_for_confirmation_sends_nothing()
    {
        var token = await _host.GetTokenAsync();
        var id = await CreateWaitingAsync(token, SmallVideo);
        await WaitForAsync(token, id, GenerationJobStates.AwaitingConfirmation);
        var (status, job) = await SendAsync(HttpMethod.Delete, $"{Routes.VideoJobs}/{id}", token);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(GenerationJobStates.Cancelled, job.GetProperty("state").GetString());
        Assert.Equal(0, _cloud.Fake.Submitted);
    }

    [Fact]
    public async Task A_price_that_changes_after_the_confirmation_stops_the_job_before_anything_is_sent()
    {
        var token = await _host.GetTokenAsync();
        // Another job holds the slot, so the confirmed job waits in the queue for a while.
        await using var blocker = await _host.Scheduler.AcquireAsync(new SchedulingRequest
        {
            AppId = "blocker", Kind = GenerationService.SchedulerKind, Priority = RequestPriority.Interactive, Deadline = DateTimeOffset.UtcNow.AddHours(1),
        }, null, CancellationToken.None);
        var id = await CreateWaitingAsync(token, SmallVideo);
        var job = await WaitForAsync(token, id, GenerationJobStates.AwaitingConfirmation);
        _service.ConfirmCloudJob(id, job.GetProperty("estimate_usd").GetDouble());

        _fakeOptions.PricePerGpuSecondUsd *= 3;
        await blocker.DisposeAsync();
        var failed = await WaitForAsync(token, id, GenerationJobStates.Failed);

        Assert.Equal(CloudFailureReasons.ConfirmationStale, failed.GetProperty("reason").GetString());
        Assert.Equal(0, _cloud.Fake.Submitted);
        Assert.Equal(0.0, _spend.SpentToday());
    }

    [Fact]
    public async Task A_job_cancelled_while_it_waits_cannot_be_brought_back_by_a_late_confirm()
    {
        var token = await _host.GetTokenAsync();
        var id = await CreateWaitingAsync(token, SmallVideo);
        var shown = (await WaitForAsync(token, id, GenerationJobStates.AwaitingConfirmation)).GetProperty("estimate_usd").GetDouble();
        var (status, _) = await SendAsync(HttpMethod.Delete, $"{Routes.VideoJobs}/{id}", token);
        Assert.Equal(HttpStatusCode.OK, status);

        var late = Assert.Throws<ApiException>(() => _service.ConfirmCloudJob(id, shown));
        Assert.Equal(ErrorCodes.JobNotAwaitingConfirmation, late.Code);
        await Task.Delay(300);
        Assert.Equal(GenerationJobStates.Cancelled, (await GetJobAsync(token, id)).GetProperty("state").GetString());
        Assert.Equal(0, _cloud.Fake.Submitted);
    }

    [Fact]
    public async Task A_confirm_for_a_ceiling_other_than_the_one_shown_is_refused()
    {
        var token = await _host.GetTokenAsync();
        var id = await CreateWaitingAsync(token, SmallVideo);
        var job = await WaitForAsync(token, id, GenerationJobStates.AwaitingConfirmation);
        var shown = job.GetProperty("estimate_usd").GetDouble();
        var ceiling = _cloud.EffectiveJobCapUsd(null);

        var refused = Assert.Throws<ApiException>(() => _service.ConfirmCloudJob(id, shown, ceiling + 5));
        Assert.Equal(ErrorCodes.PriceChanged, refused.Code);
        Assert.Equal(0, _cloud.Fake.Submitted);

        _service.ConfirmCloudJob(id, shown, ceiling);
        for (var i = 0; i < 400 && _cloud.Fake.Submitted == 0; i++)
        {
            await Task.Delay(25);
        }

        Assert.Equal(1, _cloud.Fake.Submitted);
    }

    [Fact]
    public async Task A_confirm_for_another_provider_than_the_one_shown_is_refused_and_a_closed_wait_stays_closed()
    {
        var token = await _host.GetTokenAsync();
        var id = await CreateWaitingAsync(token, SmallVideo);
        var job = await WaitForAsync(token, id, GenerationJobStates.AwaitingConfirmation);
        var shown = job.GetProperty("estimate_usd").GetDouble();
        var ceiling = _cloud.EffectiveJobCapUsd(null);

        var wrong = Assert.Throws<ApiException>(() => _service.ConfirmCloudJob(id, shown, ceiling, "cloud:runpod"));
        Assert.Equal(ErrorCodes.PriceChanged, wrong.Code);
        Assert.Equal(0, _cloud.Fake.Submitted);

        _service.ConfirmCloudJob(id, shown, ceiling, "cloud:fake");
        for (var i = 0; i < 400 && _cloud.Fake.Submitted == 0; i++)
        {
            await Task.Delay(25);
        }

        Assert.Equal(1, _cloud.Fake.Submitted);
    }

    [Fact]
    public async Task Explicit_model_on_cloud_or_auto_is_refused_instead_of_falling_back_to_cloud_workflow()
    {
        var token = await _host.GetTokenAsync();

        // 1. Explicit non-ComfyUI model on cloud must be refused (never silently switch to cloud-test-clip / ComfyUI workflow).
        var (cloudStatus, cloudErr) = await PostVideoAsync(token,
            """{ "model": "wan-1.3b", "prompt": "explicit model on cloud", "width": 512, "height": 512, "steps": 8, "frames": 33, "backend": "cloud" }""");
        AssertError(cloudStatus, cloudErr, HttpStatusCode.NotFound, ErrorCodes.ModelNotInstalled);

        // 2. Explicit local model on auto when missing locally must keep ModelNotInstalled instead of falling back to paid cloud.
        _models.Empty = true;
        var (missingStatus, missingErr) = await PostVideoAsync(token,
            """{ "model": "wan-1.3b", "prompt": "missing local model on auto", "width": 512, "height": 512, "steps": 8, "frames": 33, "backend": "auto" }""");
        AssertError(missingStatus, missingErr, HttpStatusCode.NotFound, ErrorCodes.ModelNotInstalled);

        // 3. Explicit local model on auto when local overflows VRAM must refuse with InsufficientMemory instead of falling back to paid cloud.
        await StopAsync();
        await StartAsync(personalBuild: true, hardware: new GenerationProbe());
        token = await _host.GetTokenAsync();
        _models.VideoDiffusionBytes = 64L << 30;
        _models.VideoEncoderBytes = 64L << 30;
        var (vramStatus, vramErr) = await PostVideoAsync(token,
            """{ "model": "wan-1.3b", "prompt": "explicit vram overflow on auto", "width": 512, "height": 512, "steps": 8, "frames": 33, "backend": "auto" }""");
        AssertError(vramStatus, vramErr, HttpStatusCode.ServiceUnavailable, ErrorCodes.InsufficientMemory);

        // 4. Omitted model on auto when local overflows VRAM chooses cloud AND updates job.Model to the cloud model (not stale local model).
        var (autoStatus, autoJob) = await PostVideoAsync(token,
            """{ "prompt": "auto overflow switches model", "width": 512, "height": 512, "steps": 8, "frames": 33, "backend": "auto" }""");
        Assert.Equal(HttpStatusCode.Accepted, autoStatus);
        Assert.Equal("cloud:fake", autoJob.GetProperty("backend").GetString());
        Assert.Equal("cloud-test-clip", autoJob.GetProperty("model").GetString());
        Assert.Equal("wan-1.3b", autoJob.GetProperty("fallback_from_model").GetString());
        Assert.Equal(UnavailableReasons.InsufficientMemory, autoJob.GetProperty("fallback_reason").GetString());
    }
}
