using System.Net;
using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Backends;
using Portal.AiHost.Core.Cloud;
using Portal.AiHost.Core.Generation;
using Portal.AiHost.Core.Overnight;
using Portal.AiHost.Core.Remote.Client;
using Portal.AiHost.FakeEngine;

namespace Portal.AiHost.Server.Tests;

/// <summary>
/// The app's own id for a job (docs/api-v1.md, "client_ref"): a repeat finds the job, and a cloud job that was sent is never
/// sent again. Only the in-process <c>cloud:fake</c> provider (no network, no cost). A crash is a second service on a job
/// store whose record still says running.
/// </summary>
public sealed class ClientRefTests : IAsyncLifetime
{
    private const string AppId = "com.mindthaapp.voiceportal";
    private const string Ref = "ref-0123456789_ABCDEF";
    private static readonly (string AppId, string DeviceId) Owner = (AppId, ClientPrincipal.LocalDevice);

    private TestHost _host = null!;
    private CloudRenderService _cloud = null!;
    private GenerationJobStore _store = null!;
    private GenerationService _service = null!;
    private readonly List<GenerationService> _services = [];

    public async ValueTask InitializeAsync()
    {
        _host = await TestHost.StartAsync(withModels: false);
        var data = Path.Combine(_host.RootPath, "cloud-data");
        Directory.CreateDirectory(data);
        _cloud = new CloudRenderService(new CloudRenderStore(data), new CloudSpendStore(data), new BackendStore(data, new PlainProtector()),
            new HttpClient(), () => null, new CloudRenderOptions
            {
                PersonalBuild = () => true,
                FakeFromEnvironment = () => true,
                PollInterval = TimeSpan.FromMilliseconds(20),
                Fake = new FakeCloudOptions { QueueDelay = TimeSpan.FromMilliseconds(20), RunDelay = TimeSpan.FromMilliseconds(40) },
            });
        _cloud.Fake.Clip = [0, 0, 0, 24, .. "ftypisom"u8, 1, 2, 3, 4];
        _store = new GenerationJobStore(StorePath("first")) { MaxRefsPerApp = 3 };
        _service = Start(_store);
        _service.MapRoutes(_host.Runtime.Pipeline);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var s in _services)
        {
            await s.DisposeAsync();
        }

        await _host.DisposeAsync();
    }

    private sealed class PlainProtector : ISecretProtector
    {
        public byte[] Protect(byte[] plaintext) => [.. plaintext];

        public byte[] Unprotect(byte[] protectedData) => [.. protectedData];
    }

    private string StorePath(string name) => Path.Combine(_host.RootPath, "jobs-" + name, GenerationJobStore.FileName);

    private GenerationService Start(GenerationJobStore? store, string output = "generated")
    {
        var service = new GenerationService(new GenerationServiceOptions
        {
            Runtime = _host.Runtime,
            Scheduler = _host.Scheduler,
            Engine = new FakeGenerationEngine(),
            Models = new FakeGenerationModels(Path.Combine(_host.RootPath, "models")),
            Output = new GenerationOutputFolder(Path.Combine(_host.RootPath, output)),
            Cloud = _cloud,
            CancelWait = TimeSpan.FromSeconds(5),
            JobStore = store,
            LostJobPoll = TimeSpan.FromMilliseconds(5),
        });
        _services.Add(service);
        return service;
    }

    private static GenerationJobRequest Request(string prompt = "a small clip", string? clientRef = Ref) => new()
    {
        Prompt = prompt, Width = 512, Height = 512, Steps = 8, Frames = 33, Seed = 7, Backend = "cloud", ClientRef = clientRef,
    };

    private static string Body(string prompt = "a small clip", string clientRef = Ref) =>
        $$"""{ "prompt": "{{prompt}}", "width": 512, "height": 512, "steps": 8, "frames": 33, "seed": 7, "backend": "cloud", "client_ref": "{{clientRef}}" }""";

    private async Task<(HttpStatusCode Status, JsonElement Body)> PostAsync(string token, string body, string query = "")
    {
        using var response = await _host.Http.SendAsync(_host.Authed(HttpMethod.Post, Routes.VideoJobs + query, token, body));
        return (response.StatusCode, JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone());
    }

    private static string IdOf(JsonElement job) => job.GetProperty("id").GetString()!;

    private static string CodeOf(JsonElement body) => body.GetProperty("error").GetProperty("code").GetString()!;

    private static int JobsOf(GenerationService service) => service.List(ModelKinds.Video, Owner).Data.Count;

    private static async Task<GenerationJob> WaitAsync(GenerationService service, string id, Func<GenerationJob, bool> done)
    {
        var job = service.Get(ModelKinds.Video, Owner, id);
        for (var i = 0; i < 400 && !done(job); i++)
        {
            await Task.Delay(25);
            job = service.Get(ModelKinds.Video, Owner, id);
        }

        Assert.True(done(job), $"Job {id} is {job.State}: {job.Error?.Code} {job.Reason}");
        return job;
    }

    private async Task ConfirmAsync(string id)
    {
        var waiting = await WaitAsync(_service, id, j => j.State == GenerationJobStates.AwaitingConfirmation);
        _service.ConfirmCloudJob(id, waiting.EstimateUsd!.Value);
    }

    /// <summary>Sends one job to the provider, waits for its end, and gives back its record as a crash in the middle would have left it.</summary>
    private async Task<StoredJob> SentThenCrashedAsync(string prompt)
    {
        var job = await _service.CreateAsync(ModelKinds.Video, Owner, Request(prompt), default);
        await ConfirmAsync(job.Id);
        await WaitAsync(_service, job.Id, j => GenerationJobStates.IsFinal(j.State));
        var record = _store.Get(job.Id)!;
        Assert.Equal(1, _cloud.Fake.Submitted);
        Assert.NotNull((string?)record.Cloud!["remote_id"]);
        record.State = GenerationJobStates.Running;
        record.ErrorCode = null;
        record.ResultPath = null;
        record.Snapshot!["state"] = GenerationJobStates.Running;
        record.Snapshot.Remove("error");
        record.Snapshot.Remove("reason");
        record.Snapshot.Remove("finished_at");
        return record;
    }

    private GenerationService Restart(StoredJob record, string name, string output = "generated")
    {
        var store = new GenerationJobStore(StorePath(name));
        Assert.True(store.Put(record));
        return Start(new GenerationJobStore(StorePath(name)), output);
    }

    [Fact]
    public async Task The_capabilities_announce_client_ref_only_with_a_job_store()
    {
        var on = _service.Availability();
        Assert.True(on.ClientRef);
        Assert.Equal(24, on.ClientRefHours);
        Assert.Equal(30, on.ClientRefDays);

        var without = Start(null);
        Assert.False(without.Availability().ClientRef);
        Assert.Null(without.Availability().ClientRefHours);
        var refused = await Assert.ThrowsAsync<ApiException>(() => without.CreateAsync(ModelKinds.Video, Owner, Request(), default));
        Assert.Equal(ErrorCodes.UnsupportedParameter, refused.Code);
    }

    [Theory]
    [InlineData("short")]
    [InlineData("0123456789 0123456789")]
    [InlineData("0123456789abcdef/../x")]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef0")]
    public async Task A_ref_of_another_form_is_refused(string clientRef)
    {
        var token = await _host.GetTokenAsync();
        foreach (var query in new[] { "", "?dry_run=true" })
        {
            var (status, body) = await PostAsync(token, Body(clientRef: clientRef), query);
            Assert.Equal(HttpStatusCode.BadRequest, status);
            Assert.Equal(ErrorCodes.InvalidRequest, CodeOf(body));
        }

        Assert.Equal(0, JobsOf(_service));
    }

    [Fact]
    public async Task A_dry_run_does_not_use_up_the_ref()
    {
        var token = await _host.GetTokenAsync();
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(token, Body("one"), "?dry_run=true")).Status);
        Assert.Equal(HttpStatusCode.Accepted, (await PostAsync(token, Body("two"))).Status);
    }

    [Fact]
    public async Task The_same_ref_returns_the_same_job_and_starts_nothing()
    {
        var token = await _host.GetTokenAsync();
        var (first, made) = await PostAsync(token, Body());
        Assert.Equal(HttpStatusCode.Accepted, first);
        Assert.Equal(Ref, made.GetProperty("client_ref").GetString());

        var (again, same) = await PostAsync(token, Body());
        Assert.Equal(HttpStatusCode.OK, again);
        Assert.Equal(IdOf(made), IdOf(same));
        Assert.Equal(Ref, Assert.Single(_service.List(ModelKinds.Video, Owner).Data).ClientRef);

        // Also after it ran: still one job at the provider.
        await ConfirmAsync(IdOf(made));
        await WaitAsync(_service, IdOf(made), j => GenerationJobStates.IsFinal(j.State));
        Assert.Equal(IdOf(made), IdOf((await PostAsync(token, Body())).Body));
        Assert.Equal(1, JobsOf(_service));
        Assert.Equal(1, _cloud.Fake.Submitted);
    }

    [Fact]
    public async Task Requests_that_arrive_together_make_one_job()
    {
        var token = await _host.GetTokenAsync();
        var answers = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => PostAsync(token, Body())));
        Assert.Equal(1, answers.Count(a => a.Status == HttpStatusCode.Accepted));
        Assert.Equal(7, answers.Count(a => a.Status == HttpStatusCode.OK));
        Assert.Single(answers.Select(a => IdOf(a.Body)).Distinct());
        Assert.Equal(1, JobsOf(_service));
    }

    [Fact]
    public async Task The_same_ref_with_other_content_is_a_conflict()
    {
        var token = await _host.GetTokenAsync();
        await PostAsync(token, Body());
        var (status, body) = await PostAsync(token, Body("another clip"));
        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal(ErrorCodes.ClientRefConflict, CodeOf(body));
        Assert.Equal(1, JobsOf(_service));
    }

    [Fact]
    public async Task Another_app_or_device_with_the_same_ref_gets_its_own_job()
    {
        var mine = await _service.CreateAsync(ModelKinds.Video, Owner, Request(), default);
        var app = await _service.CreateAsync(ModelKinds.Video, ("com.test.other", Owner.DeviceId), Request("another clip"), default);
        var device = await _service.CreateAsync(ModelKinds.Video, (AppId, "dev_other"), Request("a third clip"), default);
        Assert.Equal(3, new[] { mine.Id, app.Id, device.Id }.Distinct().Count());
        Assert.Equal(1, JobsOf(_service));
    }

    [Fact]
    public async Task A_job_that_cannot_be_saved_is_not_started_and_can_be_sent_again()
    {
        var token = await _host.GetTokenAsync();
        _store.WriteFault = () => throw new IOException("disk full");
        var (status, body) = await PostAsync(token, Body());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.Equal(ErrorCodes.JobNotSaved, CodeOf(body));
        Assert.Equal(0, JobsOf(_service));
        Assert.Empty(_service.PendingCloudConfirmations());

        _store.WriteFault = null;
        Assert.Equal(HttpStatusCode.Accepted, (await PostAsync(token, Body())).Status);
    }

    [Theory]
    [InlineData(Ref)]
    [InlineData(null)]
    public async Task A_cloud_job_that_cannot_be_marked_as_sent_is_not_sent(string? clientRef)
    {
        var job = await _service.CreateAsync(ModelKinds.Video, Owner, Request(clientRef: clientRef), default);
        await WaitAsync(_service, job.Id, j => j.State == GenerationJobStates.AwaitingConfirmation);
        _store.WriteFault = () => throw new IOException("disk full");
        await ConfirmAsync(job.Id);
        var failed = await WaitAsync(_service, job.Id, j => GenerationJobStates.IsFinal(j.State));
        Assert.Equal(GenerationJobStates.Failed, failed.State);
        Assert.Equal(CloudFailureReasons.LedgerUnavailable, failed.Reason);
        Assert.True(failed.CostIsEstimate);
        Assert.Equal(0, _cloud.Fake.Submitted);
    }

    [Fact]
    public async Task After_a_crash_the_provider_is_asked_and_the_job_is_not_sent_again()
    {
        var record = await SentThenCrashedAsync("x [cloud-fail:failed]");
        var second = Restart(record, "failed");
        await second.LookUpCompletion;

        var job = second.Get(ModelKinds.Video, Owner, record.Id);
        Assert.Equal(GenerationJobStates.Failed, job.State);
        Assert.Equal(CloudFailureReasons.ProviderFailed, job.Reason);
        Assert.Equal(ErrorCodes.BackendUnavailable, job.Error!.Code);

        var (same, existing) = await second.CreateOrFindAsync(ModelKinds.Video, Owner, Request("x [cloud-fail:failed]"), default);
        Assert.True(existing);
        Assert.Equal(record.Id, same.Id);
        Assert.Equal(Ref, same.ClientRef);
        Assert.Equal(1, _cloud.Fake.Submitted);
    }

    [Fact]
    public async Task A_new_ref_above_the_limit_is_refused_and_a_known_one_still_answers()
    {
        var token = await _host.GetTokenAsync();
        var first = await PostAsync(token, Body(clientRef: Ref + "1"));
        Assert.Equal(HttpStatusCode.Accepted, first.Status);
        Assert.Equal(HttpStatusCode.Accepted, (await PostAsync(token, Body(clientRef: Ref + "2"))).Status);
        Assert.Equal(HttpStatusCode.Accepted, (await PostAsync(token, Body(clientRef: Ref + "3"))).Status);

        var (status, body) = await PostAsync(token, Body(clientRef: Ref + "4"));
        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal(ErrorCodes.ClientRefLimit, CodeOf(body));
        Assert.Equal(3, JobsOf(_service));

        var (again, known) = await PostAsync(token, Body(clientRef: Ref + "1"));
        Assert.Equal(HttpStatusCode.OK, again);
        Assert.Equal(IdOf(first.Body), IdOf(known));
        await _service.CreateAsync(ModelKinds.Video, ("com.test.other", Owner.DeviceId), Request(), default); // another app has its own limit
    }

    [Fact]
    public async Task A_result_that_cannot_be_saved_is_kept_and_saved_later_without_a_second_download()
    {
        var record = await SentThenCrashedAsync("a small clip");
        var fetched = _cloud.Fake.Fetched;
        var root = Path.Combine(_host.RootPath, "generated-2");
        Directory.CreateDirectory(root);
        var inTheWay = Path.Combine(root, "videos");
        await File.WriteAllTextAsync(inTheWay, "a file where the folder should be");
        var second = Restart(record, "unsaved", "generated-2");
        for (var i = 0; i < 400 && _cloud.Fake.Fetched == fetched; i++)
        {
            await Task.Delay(5);
        }

        await Task.Delay(50); // a few more tries that fail
        Assert.Equal(GenerationJobStates.Running, second.Get(ModelKinds.Video, Owner, record.Id).State);
        File.Move(inTheWay, inTheWay + "-moved");
        await second.LookUpCompletion;

        var job = second.Get(ModelKinds.Video, Owner, record.Id);
        Assert.Equal(GenerationJobStates.Succeeded, job.State);
        Assert.Equal(_cloud.Fake.Clip!.Length, job.Result!.Bytes);
        Assert.True(File.Exists(Path.Combine(root, "videos", job.Result.FileName)));
        Assert.Equal(fetched + 1, _cloud.Fake.Fetched);
        Assert.Equal(1, _cloud.Fake.Submitted);
    }

    [Fact]
    public async Task A_result_that_can_never_be_saved_ends_with_the_true_cause_and_is_not_sent_again()
    {
        var record = await SentThenCrashedAsync("a small clip");
        var fetched = _cloud.Fake.Fetched;
        var root = Path.Combine(_host.RootPath, "generated-3");
        Directory.CreateDirectory(root);
        await File.WriteAllTextAsync(Path.Combine(root, "videos"), "a file where the folder should be");
        var second = Restart(record, "never", "generated-3");
        await second.LookUpCompletion;

        var (job, existing) = await second.CreateOrFindAsync(ModelKinds.Video, Owner, Request(), default);
        Assert.True(existing);
        Assert.Equal(ErrorCodes.CloudJobUnknown, job.Error!.Code);
        Assert.Contains("could not be fetched or saved", job.Error.Message);
        Assert.Equal(fetched + 1, _cloud.Fake.Fetched);
        Assert.Equal(1, _cloud.Fake.Submitted);
    }

    [Fact]
    public async Task A_job_that_finished_at_the_provider_after_the_crash_gives_its_result()
    {
        var record = await SentThenCrashedAsync("a small clip");
        var second = Restart(record, "done");
        await second.LookUpCompletion;

        var (job, existing) = await second.CreateOrFindAsync(ModelKinds.Video, Owner, Request(), default);
        Assert.True(existing);
        Assert.Equal(GenerationJobStates.Succeeded, job.State);
        Assert.Null(job.Reason);
        Assert.Equal(33, job.Result!.Frames);
        Assert.True(job.Result.Bytes > 0);
        Assert.True(File.Exists(new GenerationJobStore(StorePath("done")).Load().Single().ResultPath));
        Assert.Equal(1, _cloud.Fake.Submitted);
    }

    [Theory]
    [InlineData(null)] // the crash came before the provider's answer
    [InlineData("fake-999")] // the provider no longer knows it
    public async Task A_job_the_provider_cannot_be_asked_about_is_unknown_and_not_sent_again(string? remoteId)
    {
        var record = await SentThenCrashedAsync("x [cloud-fail:failed]");
        record.Cloud!["remote_id"] = remoteId;
        var second = Restart(record, "unknown");
        await second.LookUpCompletion;

        var (job, existing) = await second.CreateOrFindAsync(ModelKinds.Video, Owner, Request("x [cloud-fail:failed]"), default);
        Assert.True(existing);
        Assert.Equal(record.Id, job.Id);
        Assert.Equal(GenerationJobStates.Failed, job.State);
        Assert.Equal(ErrorCodes.CloudJobUnknown, job.Error!.Code);
        Assert.Equal(CloudFailureReasons.UnknownAtProvider, job.Reason);
        Assert.Equal(1, _cloud.Fake.Submitted);

        // A third start changes nothing: the answer was saved.
        var third = Start(new GenerationJobStore(StorePath("unknown")));
        await third.LookUpCompletion;
        Assert.Equal(ErrorCodes.CloudJobUnknown, third.Get(ModelKinds.Video, Owner, record.Id).Error!.Code);
        Assert.Equal(1, _cloud.Fake.Submitted);
    }

    private async Task<ApiException> RefusedAsync(GenerationService service, string prompt) =>
        await Assert.ThrowsAsync<ApiException>(() => service.CreateAsync(ModelKinds.Video, Owner, Request(prompt), default));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_settled_unknown_job_keeps_its_ref_refused(bool byOwner)
    {
        const string prompt = "x [cloud-fail:failed]";
        var record = await SentThenCrashedAsync(prompt);
        record.Cloud!["remote_id"] = "fake-999";
        var second = Restart(record, "settled");
        await second.LookUpCompletion;

        Assert.Contains("fake-999", _cloud.UnresolvedCancelIds()); // the owner is asked to check it
        _cloud.AcknowledgeCancelFailures(["another-job"]); // not this one
        Assert.Equal(record.Id, (await second.CreateAsync(ModelKinds.Video, Owner, Request(prompt), default)).Id);

        if (byOwner)
        {
            _cloud.AcknowledgeCancelFailures(["fake-999"]);
        }
        else
        {
            await second.CancelAsync(ModelKinds.Video, Owner, record.Id);
        }

        var refused = await RefusedAsync(second, prompt);
        Assert.Equal(ErrorCodes.ClientRefExpired, refused.Code);
        Assert.Equal(record.Id, refused.Details!["job_id"].GetString());

        var third = Start(new GenerationJobStore(StorePath("settled")));
        Assert.Equal(ErrorCodes.ClientRefExpired, (await RefusedAsync(third, prompt)).Code);
        Assert.Equal(1, _cloud.Fake.Submitted);
    }

    [Fact]
    public async Task A_ref_whose_job_details_are_gone_is_refused()
    {
        var first = new GenerationJobStore(StorePath("gone")) { Retention = TimeSpan.Zero };
        var record = await SentThenCrashedAsync("x [cloud-fail:failed]");
        record.State = GenerationJobStates.Failed;
        record.UpdatedAt = DateTimeOffset.UtcNow.AddHours(-1);
        first.Put(record);
        Assert.Null(first.Get(record.Id));

        var second = Start(new GenerationJobStore(StorePath("gone")));
        Assert.Equal(ErrorCodes.ClientRefExpired, (await RefusedAsync(second, "x [cloud-fail:failed]")).Code);
        Assert.Equal(ErrorCodes.ClientRefConflict, (await RefusedAsync(second, "another clip")).Code);
        Assert.Equal(1, _cloud.Fake.Submitted);
    }

    [Fact]
    public async Task A_broken_connection_during_the_look_up_is_tried_again()
    {
        var record = await SentThenCrashedAsync("x [cloud-fail:failed]");
        var looks = 0;
        _cloud.Fake.BeforeStatus = () =>
        {
            if (++looks <= 3)
            {
                throw new IOException("connection reset");
            }
        };
        var second = Restart(record, "broken");
        await second.LookUpCompletion;
        Assert.Equal(CloudFailureReasons.ProviderFailed, second.Get(ModelKinds.Video, Owner, record.Id).Reason);
        Assert.Equal(4, looks);
    }

    [Fact]
    public async Task A_store_that_was_locked_at_the_start_still_leads_to_a_look_up()
    {
        const string prompt = "x [cloud-fail:failed]";
        var record = await SentThenCrashedAsync(prompt);
        Assert.True(new GenerationJobStore(StorePath("locked")).Put(record));
        GenerationService second;
        using (new FileStream(StorePath("locked"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            second = Start(new GenerationJobStore(StorePath("locked")));
            Assert.Equal(ErrorCodes.JobNotSaved, (await RefusedAsync(second, prompt)).Code);
        }

        // Nobody has to ask for the job: the record is read as soon as the file is free.
        for (var i = 0; i < 400 && JobsOf(second) == 0; i++)
        {
            await Task.Delay(25);
        }

        Assert.Equal(1, JobsOf(second));
        var (job, existing) = await second.CreateOrFindAsync(ModelKinds.Video, Owner, Request(prompt), default);
        Assert.True(existing);
        Assert.Equal(record.Id, job.Id);
        await second.LookUpCompletion;
        Assert.Equal(CloudFailureReasons.ProviderFailed, second.Get(ModelKinds.Video, Owner, record.Id).Reason);
        Assert.Equal(1, _cloud.Fake.Submitted);
    }

    [Fact]
    public async Task Deleting_a_lost_job_that_still_runs_cancels_it_at_the_provider()
    {
        var made = await _service.CreateAsync(ModelKinds.Video, Owner, Request("x [cloud-slow]"), default);
        await ConfirmAsync(made.Id);
        await WaitAsync(_service, made.Id, _ => (string?)_store.Get(made.Id)!.Cloud?["remote_id"] is not null);
        var second = Restart(_store.Get(made.Id)!, "cancel");
        Assert.Equal(CloudFailureReasons.UnknownAtProvider, second.Get(ModelKinds.Video, Owner, made.Id).Reason);

        await second.CancelAsync(ModelKinds.Video, Owner, made.Id);
        await second.LookUpCompletion;
        var job = second.Get(ModelKinds.Video, Owner, made.Id);
        Assert.Equal(GenerationJobStates.Cancelled, job.State);
        Assert.Null(job.Error);
    }

    [Fact]
    public async Task An_overnight_item_stopped_during_the_look_up_keeps_its_job_and_sends_no_second_one()
    {
        const string prompt = "x [cloud-fail:failed]";
        var record = await SentThenCrashedAsync(prompt);
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _cloud.Fake.BeforeStatus = () =>
        {
            asked.TrySetResult();
            throw new IOException("no network");
        };
        var second = Restart(record, "overnight");
        var executor = new GenerationOvernightExecutor(second, pollInterval: TimeSpan.FromMilliseconds(10));
        var item = new OvernightQueueItem { Id = "ovn_1", Kind = OvernightJobKinds.VideoRender, ServiceJobId = record.Id };
        var payload = new OvernightJobPayload { OwnerAppId = Owner.AppId, Generation = Request(prompt) };
        var fresh = new List<string>();
        using (var stop = new CancellationTokenSource())
        {
            var run = executor.RunAsync(item, payload, fresh.Add, stop.Token);
            await asked.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await stop.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        }

        Assert.Empty(fresh); // so the queue keeps the id it has
        var again = executor.RunAsync(item, payload, fresh.Add, CancellationToken.None); // takes the job up while its look-up still runs
        _cloud.Fake.BeforeStatus = null;
        var result = await again.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.Equal(OvernightItemStatuses.Failed, result.Status);
        Assert.Empty(fresh);
        Assert.Equal(1, JobsOf(second));
        Assert.Equal(1, _cloud.Fake.Submitted);
    }

    [Fact]
    public async Task A_check_by_the_owner_during_the_look_up_is_kept_across_a_restart()
    {
        const string prompt = "x [cloud-fail:failed]";
        var record = await SentThenCrashedAsync(prompt);
        _cloud.Fake.BeforeStatus = () => throw new IOException("no network");
        var second = Restart(record, "checked");
        _cloud.AcknowledgeCancelFailures([(string)record.Cloud!["remote_id"]!]);
        await second.DisposeAsync();

        var third = Start(new GenerationJobStore(StorePath("checked")));
        await third.LookUpCompletion;
        Assert.Equal(ErrorCodes.CloudJobUnknown, third.Get(ModelKinds.Video, Owner, record.Id).Error!.Code);
        Assert.Equal(ErrorCodes.ClientRefExpired, (await RefusedAsync(third, prompt)).Code);
    }

    [Fact]
    public async Task A_refused_cancel_does_not_hide_how_the_job_ended()
    {
        var record = await SentThenCrashedAsync("x [cloud-fail:failed]");
        var open = false;
        _cloud.Fake.BeforeStatus = () =>
        {
            if (!Volatile.Read(ref open))
            {
                throw new IOException("no network");
            }
        };
        var cancels = 0;
        _cloud.Fake.BeforeCancel = () =>
        {
            Interlocked.Increment(ref cancels);
            throw new CloudProviderException(CloudFailureReasons.ProviderFailed, "The job has ended.");
        };
        var second = Restart(record, "refused");
        await second.CancelAsync(ModelKinds.Video, Owner, record.Id);
        for (var i = 0; i < 100 && Volatile.Read(ref cancels) == 0; i++)
        {
            await Task.Delay(5);
        }

        Volatile.Write(ref open, true);
        await second.LookUpCompletion;
        Assert.True(cancels > 0);
        Assert.Equal(CloudFailureReasons.ProviderFailed, second.Get(ModelKinds.Video, Owner, record.Id).Reason);
    }

    [Fact]
    public async Task A_job_that_waited_for_its_confirmation_was_never_sent()
    {
        var job = await _service.CreateAsync(ModelKinds.Video, Owner, Request(), default);
        await WaitAsync(_service, job.Id, j => j.State == GenerationJobStates.AwaitingConfirmation);
        var record = _store.Get(job.Id)!;
        Assert.Null(record.Cloud);
        Assert.DoesNotContain(Ref, record.ClientRefHash!, StringComparison.Ordinal);

        record.State = GenerationJobStates.AwaitingConfirmation;
        var second = Restart(record, "waiting");
        var (same, existing) = await second.CreateOrFindAsync(ModelKinds.Video, Owner, Request(), default);
        Assert.True(existing);
        Assert.Equal(job.Id, same.Id);
        Assert.Equal(ErrorCodes.InterruptedByRestart, same.Error!.Code);
        Assert.Equal(0, _cloud.Fake.Submitted);
    }
}
