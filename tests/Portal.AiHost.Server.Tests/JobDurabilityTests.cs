using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Generation;
using Portal.AiHost.Core.Overnight;
using Portal.AiHost.FakeEngine;

namespace Portal.AiHost.Server.Tests;

/// <summary>
/// Image, video and image upscale jobs across a Host restart (docs/api-v1.md, "Jobs across a restart"). A restart is a
/// second service on the same job store file; a crash is a store file whose records still say queued or running.
/// </summary>
public sealed class JobDurabilityTests : IAsyncLifetime
{
    private const string Prompt = "a lighthouse at dusk, private words";
    private static readonly (string AppId, string DeviceId) Owner = ("com.test.durable", ClientPrincipal.LocalDevice);

    private TestHost _host = null!;
    private FakeGenerationEngine _engine = null!;
    private FakeUpscaleHelper _helper = null!;
    private readonly List<GenerationService> _services = [];

    private string StorePath => Path.Combine(_host.RootPath, "jobs", GenerationJobStore.FileName);
    private string ModelFolder => Path.Combine(_host.RootPath, "models", "upscale");

    public async ValueTask InitializeAsync()
    {
        _host = await TestHost.StartAsync(withModels: false);
        _engine = new FakeGenerationEngine();
        _helper = new FakeUpscaleHelper();
        Directory.CreateDirectory(ModelFolder);
        await File.WriteAllBytesAsync(Path.Combine(ModelFolder, "x4.onnx"), [1, 2, 3]);
    }

    public async ValueTask DisposeAsync()
    {
        _engine.Gate?.TrySetResult();
        foreach (var s in _services)
        {
            await s.DisposeAsync();
        }

        await _host.DisposeAsync();
    }

    /// <summary>A Host start: the sweep of leftovers first (as HostShell does), then the service on the store.</summary>
    private GenerationService Start(bool mapRoutes = false)
    {
        var output = new GenerationOutputFolder(Path.Combine(_host.RootPath, "generated"));
        output.SweepStaleWork();
        var service = new GenerationService(new GenerationServiceOptions
        {
            Runtime = _host.Runtime,
            Scheduler = _host.Scheduler,
            Engine = _engine,
            Models = new FakeGenerationModels(Path.Combine(_host.RootPath, "models")),
            Output = output,
            Upscaler = _helper,
            UpscaleModelFolder = ModelFolder,
            UpscaleRate = (_, _) => 1,
            CancelWait = TimeSpan.FromSeconds(5),
            JobStore = new GenerationJobStore(StorePath),
            LostJobPoll = TimeSpan.FromMilliseconds(20),
        });
        if (mapRoutes)
        {
            service.MapRoutes(_host.Runtime.Pipeline);
        }

        _services.Add(service);
        return service;
    }

    private static async Task<GenerationJob> WaitAsync(Func<GenerationJob> get, string state)
    {
        var job = get();
        for (var i = 0; i < 400 && job.State != state; i++)
        {
            await Task.Delay(25);
            job = get();
        }

        Assert.True(job.State == state, $"Job {job.Id} is {job.State}, not {state}: {job.Error?.Code}");
        return job;
    }

    /// <summary>Writes a store as a crashed Host left it.</summary>
    private void WriteStore(params JsonObject[] jobs)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
        var array = new JsonArray();
        foreach (var j in jobs)
        {
            array.Add((JsonNode)j);
        }

        File.WriteAllText(StorePath, new JsonObject { ["version"] = 1, ["jobs"] = array }.ToJsonString());
    }

    private static JsonObject Record(string id, string kind, string state, JsonNode? rerun = null, string? result = null) => new()
    {
        ["id"] = id,
        ["kind"] = kind,
        ["app_id"] = Owner.AppId,
        ["device_id"] = Owner.DeviceId,
        ["state"] = state,
        ["created_at"] = DateTimeOffset.UtcNow.AddMinutes(-5).ToString("O"),
        ["updated_at"] = DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O"),
        ["result_path"] = result,
        ["snapshot"] = new JsonObject
        {
            ["id"] = id, ["object"] = kind == GenerationJobStore.KindImageUpscale ? "generation.upscale" : "generation.job",
            ["kind"] = kind == GenerationJobStore.KindVideo ? "video" : "image", ["model"] = "m", ["state"] = state,
            ["progress"] = state == "running" ? 0.5 : 0, ["stage"] = state == "running" ? "sampling" : null,
            ["created_at"] = DateTimeOffset.UtcNow.AddMinutes(-5).ToString("O"),
            ["preview_url"] = state == "running" ? "/host/image/jobs/" + id + "/preview" : null,
        },
        ["rerun"] = rerun,
    };

    private static string Id(int n) => "gen_" + n.ToString("x32", System.Globalization.CultureInfo.InvariantCulture);

    private async Task WaitStoredAsync(string id, string state)
    {
        for (var i = 0; i < 400 && (string?)StoredRecord(id)["state"] != state; i++)
        {
            await Task.Delay(25);
        }

        Assert.Equal(state, (string?)StoredRecord(id)["state"]);
    }

    private JsonObject StoredRecord(string id) =>
        JsonNode.Parse(StoreText())!["jobs"]!.AsArray().Select(n => n!.AsObject()).Single(o => (string?)o["id"] == id);

    // Reads the store while the service may be replacing it: shares everything and retries a brief lock.
    private string StoreText()
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(StorePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                return reader.ReadToEnd();
            }
            catch (IOException) when (attempt < 20)
            {
                Thread.Sleep(10);
            }
        }
    }

    [Theory]
    [InlineData(ModelKinds.Image, """{ "prompt": "a lighthouse at dusk, private words", "width": 64, "height": 64, "steps": 2, "seed": 7 }""")]
    [InlineData(ModelKinds.Video, """{ "prompt": "a lighthouse at dusk, private words", "frames": 9, "seed": 7 }""")]
    public async Task AQueuedJobIsQueuedAgainUnderItsOwnIdAfterACrash(string kind, string request)
    {
        WriteStore(Record(Id(1), kind, GenerationJobStates.Queued, JsonNode.Parse(request)));

        var service = Start();
        Assert.NotEqual(GenerationJobStates.Failed, service.Get(kind, Owner, Id(1)).State); // An answer at once, never 404.
        await service.RestoreCompletion;
        var job = await WaitAsync(() => service.Get(kind, Owner, Id(1)), GenerationJobStates.Succeeded);
        Assert.NotNull(job.Result);
        Assert.Equal(7, job.Result!.Seed);
        Assert.Contains(_engine.Launches, l => l.Prompt == Prompt);

        // Once it ran, the store no longer holds the prompt.
        await WaitStoredAsync(Id(1), GenerationJobStates.Succeeded);
        Assert.DoesNotContain(Prompt, StoreText(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(GenerationJobStore.KindImage)]
    [InlineData(GenerationJobStore.KindVideo)]
    [InlineData(GenerationJobStore.KindImageUpscale)]
    public async Task ARunningJobFailsWithInterruptedByRestart(string storeKind)
    {
        WriteStore(Record(Id(2), storeKind, GenerationJobStates.Running));
        var service = Start();
        await service.RestoreCompletion;

        var job = storeKind == GenerationJobStore.KindImageUpscale
            ? service.GetUpscale(Owner, Id(2))
            : service.Get(storeKind, Owner, Id(2));
        Assert.Equal(GenerationJobStates.Failed, job.State);
        Assert.Equal(ErrorCodes.InterruptedByRestart, job.Error!.Code);
        Assert.NotNull(job.FinishedAt);
        Assert.Null(job.PreviewUrl);
        Assert.Null(job.Stage);
        Assert.Equal(GenerationJobStates.Failed, (string?)StoredRecord(Id(2))["state"]);
        Assert.Equal(ErrorCodes.InterruptedByRestart, (string?)StoredRecord(Id(2))["error_code"]);

        // Another app never sees it.
        Assert.Throws<ApiException>(() => service.Get(ModelKinds.Image, ("com.other", ClientPrincipal.LocalDevice), Id(2)));
    }

    [Fact]
    public async Task AQueuedJobWithoutAStoredRequestFails()
    {
        WriteStore(Record(Id(3), GenerationJobStore.KindImage, GenerationJobStates.Queued));
        var service = Start();
        await service.RestoreCompletion;
        Assert.Equal(ErrorCodes.InterruptedByRestart, service.Get(ModelKinds.Image, Owner, Id(3)).Error!.Code);
    }

    [Fact]
    public async Task AQueuedJobThatCannotBeQueuedAgainFailsWithTheReason()
    {
        WriteStore(Record(Id(4), GenerationJobStore.KindImage, GenerationJobStates.Queued,
            JsonNode.Parse("""{ "prompt": "x", "model": "gone-model" }""")));
        var service = Start();
        await service.RestoreCompletion;
        var job = service.Get(ModelKinds.Image, Owner, Id(4));
        Assert.Equal(GenerationJobStates.Failed, job.State);
        Assert.Equal(ErrorCodes.ModelNotInstalled, job.Error!.Code);
    }

    [Fact]
    public async Task AFinishedJobStaysReadableWithItsResultAndCanBeUpscaled()
    {
        var finished = Path.Combine(_host.RootPath, "generated", "images");
        Directory.CreateDirectory(finished);
        var file = Path.Combine(finished, "done.png");
        await File.WriteAllBytesAsync(file, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52, 0, 0, 0, 8, 0, 0, 0, 8, 8, 2]);
        var done = Record(Id(5), GenerationJobStore.KindImage, GenerationJobStates.Succeeded, result: file);
        done["snapshot"]!["result"] = new JsonObject { ["url"] = "/host/image/jobs/" + Id(5) + "/result", ["content_type"] = "image/png", ["file_name"] = "done.png", ["bytes"] = 26 };
        var upscale = Record(Id(6), GenerationJobStore.KindImageUpscale, GenerationJobStates.Queued,
            JsonNode.Parse($$"""{ "source": { "job": "{{Id(5)}}" } }"""));
        WriteStore(done, upscale);

        var service = Start(mapRoutes: true);
        var job = service.Get(ModelKinds.Image, Owner, Id(5));
        Assert.Equal(GenerationJobStates.Succeeded, job.State);
        Assert.Equal("done.png", job.Result!.FileName);
        Assert.Contains(service.List(ModelKinds.Image, Owner).Data, j => j.Id == Id(5));

        // The upscale queued before the restart runs again, reading the finished picture of the earlier job.
        await service.RestoreCompletion;
        var up = await WaitAsync(() => service.GetUpscale(Owner, Id(6)), GenerationJobStates.Succeeded);
        Assert.Equal(file, Assert.Single(_helper.Calls).Input);
        Assert.Equal(26, new FileInfo(file).Length); // The earlier result is only read.
        Assert.NotNull(up.Result);

        // Over HTTP: the result of the earlier job, not a 404.
        var token = await _host.GetTokenAsync(Owner.AppId);
        using var response = await _host.Http.SendAsync(_host.Authed(HttpMethod.Get, $"{Routes.ImageJobs}/{Id(5)}/result", token));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(26, (await response.Content.ReadAsByteArrayAsync()).Length);
    }

    [Fact]
    public async Task ALiveRunningJobIsFailedAfterACrashAndItsPartialIsKept()
    {
        _engine.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = Start();
        var created = await first.CreateAsync(ModelKinds.Image, Owner,
            new GenerationJobRequest { Prompt = Prompt, Width = 64, Height = 64, Steps = 2 }, CancellationToken.None);
        await WaitAsync(() => first.Get(ModelKinds.Image, Owner, created.Id), GenerationJobStates.Running);
        await WaitStoredAsync(created.Id, GenerationJobStates.Running);
        Assert.DoesNotContain(Prompt, StoreText(), StringComparison.Ordinal);

        // A crash: the store and the work folder stay as they are now.
        var crashStore = File.ReadAllBytes(StorePath);
        var work = Path.Combine(_host.RootPath, "generated", GenerationOutputFolder.WorkFolderName, created.Id);
        // The engine writes its partial a moment after the job reports Running; wait for it instead of racing it.
        var partialPath = GenerationOutputFolder.PartialPath(work, ".png");
        for (var attempt = 0; attempt < 200 && !File.Exists(partialPath); attempt++)
        {
            await Task.Delay(25);
        }

        var partial = File.ReadAllBytes(partialPath);
        _engine.Gate.TrySetResult();
        await first.DisposeAsync();
        _services.Remove(first);
        File.WriteAllBytes(StorePath, crashStore);
        Directory.CreateDirectory(work);
        new GenerationOutputFolder(Path.Combine(_host.RootPath, "generated")).MarkState(work, GenerationOutputFolder.StateRunning);
        File.WriteAllBytes(GenerationOutputFolder.PartialPath(work, ".png"), partial);

        var second = Start();
        await second.RestoreCompletion;
        var job = second.Get(ModelKinds.Image, Owner, created.Id);
        Assert.Equal(ErrorCodes.InterruptedByRestart, job.Error!.Code);
        var kept = Path.Combine(_host.RootPath, "generated", GenerationOutputFolder.RecoveredFolderName, created.Id + ".png");
        Assert.Equal(partial, File.ReadAllBytes(kept)); // Moved to recovered by the start sweep, never deleted.
    }

    [Fact]
    public async Task AStoreThatIsReadLateBringsTheOldJobBackAndLeavesTheNewOneAlone()
    {
        WriteStore(Record(Id(8), GenerationJobStore.KindImage, GenerationJobStates.Queued,
            JsonNode.Parse("""{ "prompt": "the old one", "width": 64, "height": 64, "steps": 2, "seed": 7 }""")));
        _engine.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        GenerationService service;
        GenerationJob live;
        Task restored;
        using (new FileStream(StorePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            service = Start();
            restored = service.WhenRestoredAsync();
            live = await service.CreateAsync(ModelKinds.Image, Owner,
                new GenerationJobRequest { Prompt = "the new one", Width = 64, Height = 64, Steps = 2 }, CancellationToken.None);
            await WaitAsync(() => service.Get(ModelKinds.Image, Owner, live.Id), GenerationJobStates.Running);
            Assert.False(restored.IsCompleted);
        }

        await restored.WaitAsync(TimeSpan.FromSeconds(10));
        await WaitStoredAsync(live.Id, GenerationJobStates.Running); // not marked as interrupted
        Assert.Equal(GenerationJobStates.Running, service.Get(ModelKinds.Image, Owner, live.Id).State);
        _engine.Gate.TrySetResult();
        await WaitAsync(() => service.Get(ModelKinds.Image, Owner, live.Id), GenerationJobStates.Succeeded);
        await WaitAsync(() => service.Get(ModelKinds.Image, Owner, Id(8)), GenerationJobStates.Succeeded);
        Assert.Single(_engine.Launches, l => l.Prompt == "the new one");
        Assert.Single(_engine.Launches, l => l.Prompt == "the old one");
    }

    private static OvernightJobPayload OvernightPayload() => new()
    {
        OwnerAppId = Owner.AppId,
        Generation = new GenerationJobRequest { Prompt = "the overnight one", Width = 64, Height = 64, Steps = 2, Seed = 7, ClientRef = "ref-0123456789abcdef" },
    };

    [Fact]
    public async Task AnOvernightJobThatStartsOverRunsAlthoughItsRequestHasAClientRef()
    {
        _engine.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = Start();
        var executor = new GenerationOvernightExecutor(service, pollInterval: TimeSpan.FromMilliseconds(20));
        var item = new OvernightQueueItem { Id = "ovn_1", Kind = OvernightJobKinds.ImageRender };
        var ids = new List<string>();
        using (var preempt = new CancellationTokenSource())
        {
            var first = executor.RunAsync(item, OvernightPayload(), ids.Add, preempt.Token);
            for (var i = 0; i < 400 && _engine.Launches.IsEmpty; i++)
            {
                await Task.Delay(25);
            }

            Assert.Single(_engine.Launches);
            await preempt.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        }

        _engine.Gate = null;
        var result = await executor.RunAsync(item, OvernightPayload(), ids.Add, CancellationToken.None);
        Assert.Equal(OvernightItemStatuses.Completed, result.Status);
        Assert.Equal(2, ids.Distinct().Count());
        Assert.Equal(2, _engine.Launches.Count);
    }

    [Fact]
    public async Task AnOvernightJobIsNotQueuedTwiceWhenTheStoreIsReadLate()
    {
        WriteStore(Record(Id(9), GenerationJobStore.KindImage, GenerationJobStates.Queued,
            JsonNode.Parse("""{ "prompt": "the overnight one", "width": 64, "height": 64, "steps": 2, "seed": 7 }""")));
        _engine.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var queue = new OvernightQueueService(new OvernightQueueOptions { Path = Path.Combine(_host.RootPath, OvernightQueueOptions.FileName) });
        var queued = queue.Enqueue(new OvernightEnqueueCommand { Kind = OvernightJobKinds.ImageRender, Title = "Render #1", Payload = OvernightPayload() });
        queue.MarkRunning(queued.Id);
        queue.SetServiceJobId(queued.Id, Id(9));

        GenerationOvernightExecutor executor;
        Task<IReadOnlyList<OvernightQueueItem>> recovery;
        using (new FileStream(StorePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            executor = new GenerationOvernightExecutor(Start(), pollInterval: TimeSpan.FromMilliseconds(20));
            recovery = queue.RecoverAfterCrashAsync([], i => executor.ProbeAsync(i, Owner.AppId, CancellationToken.None));
            await Task.Delay(200);
            Assert.False(recovery.IsCompleted); // the job is not known to be lost
        }

        await recovery.WaitAsync(TimeSpan.FromSeconds(10));
        var again = queue.Find(queued.Id)!;
        Assert.Equal(OvernightItemStatuses.Queued, again.Status);
        Assert.Equal(Id(9), again.ServiceJobId); // taken up again, not started a second time

        _engine.Gate.TrySetResult();
        var result = await executor.RunAsync(again, queue.PayloadOf(queued.Id)!, _ => { }, CancellationToken.None);
        Assert.Equal(OvernightItemStatuses.Completed, result.Status);
        Assert.Single(_engine.Launches);
    }

    [Fact]
    public async Task AnOvernightJobThatWaitsWithAnEarlierJobIsNotStartedBeforeTheStoreIsRead()
    {
        WriteStore(Record(Id(10), GenerationJobStore.KindImage, GenerationJobStates.Queued,
            JsonNode.Parse("""{ "prompt": "the overnight one", "width": 64, "height": 64, "steps": 2, "seed": 7 }""")));
        var item = new OvernightQueueItem { Id = "ovn_2", Kind = OvernightJobKinds.ImageRender, ServiceJobId = Id(10) };
        var ids = new List<string>();
        Task<OvernightJobResult> run;
        using (new FileStream(StorePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            run = new GenerationOvernightExecutor(Start(), pollInterval: TimeSpan.FromMilliseconds(20))
                .RunAsync(item, OvernightPayload(), ids.Add, CancellationToken.None);
            await Task.Delay(200);
            Assert.Empty(_engine.Launches);
        }

        Assert.Equal(OvernightItemStatuses.Completed, (await run.WaitAsync(TimeSpan.FromSeconds(20))).Status);
        Assert.DoesNotContain(ids, id => id != Id(10));
        Assert.Single(_engine.Launches);
    }

    [Fact]
    public async Task AnOvernightItemDoesNotReplaceAJobThatIsUnknownAtTheProvider()
    {
        var record = Record(Id(11), GenerationJobStore.KindImage, GenerationJobStates.Failed);
        record["error_code"] = ErrorCodes.CloudJobUnknown;
        record["settled"] = true;
        record["snapshot"]!["error"] = new JsonObject { ["code"] = ErrorCodes.CloudJobUnknown, ["message"] = "Unknown." };
        WriteStore(record);
        var item = new OvernightQueueItem { Id = "ovn_3", Kind = OvernightJobKinds.ImageRender, ServiceJobId = Id(11) };

        var result = await new GenerationOvernightExecutor(Start(), pollInterval: TimeSpan.FromMilliseconds(20))
            .RunAsync(item, OvernightPayload(), _ => { }, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Equal(OvernightItemStatuses.Failed, result.Status);
        Assert.Equal(ErrorCodes.CloudJobUnknown, result.ErrorCode);
        Assert.Empty(_engine.Launches);
    }

    [Fact]
    public async Task AfterAQuitTheQueuedJobRunsAgainAndTheStoppedOneStaysReadable()
    {
        _engine.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = Start();
        var running = await first.CreateAsync(ModelKinds.Image, Owner,
            new GenerationJobRequest { Prompt = "one", Width = 64, Height = 64, Steps = 2 }, CancellationToken.None);
        await WaitAsync(() => first.Get(ModelKinds.Image, Owner, running.Id), GenerationJobStates.Running);
        var queued = await first.CreateAsync(ModelKinds.Image, Owner,
            new GenerationJobRequest { Prompt = "two", Width = 64, Height = 64, Steps = 2 }, CancellationToken.None);
        Assert.Equal(GenerationJobStates.Queued, first.Get(ModelKinds.Image, Owner, queued.Id).State);

        await first.DisposeAsync(); // Quit from the tray: the running job is cancelled with host_stopping.
        _services.Remove(first);
        _engine.Gate = null;
        Assert.Equal(GenerationJobStates.Cancelled, (string?)StoredRecord(running.Id)["state"]);
        Assert.Equal(GenerationJobStates.Queued, (string?)StoredRecord(queued.Id)["state"]);

        var second = Start();
        await second.RestoreCompletion;
        Assert.Equal(ErrorCodes.HostStopping, second.Get(ModelKinds.Image, Owner, running.Id).Error!.Code);
        await WaitAsync(() => second.Get(ModelKinds.Image, Owner, queued.Id), GenerationJobStates.Succeeded);
    }

    [Fact]
    public async Task ACancelOfAJobFromBeforeTheRestartIsAnswered()
    {
        WriteStore(Record(Id(7), GenerationJobStore.KindImage, GenerationJobStates.Running));
        var service = Start();
        await service.RestoreCompletion;
        var job = await service.CancelAsync(ModelKinds.Image, Owner, Id(7));
        Assert.Equal(GenerationJobStates.Failed, job.State); // Finished jobs are shown as they are.
    }

    [Fact]
    public async Task ACorruptStoreNeverStopsTheStart()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
        await File.WriteAllTextAsync(StorePath, "\0\0 garbage");
        var service = Start();
        await service.RestoreCompletion;
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(StorePath)!, "generation-jobs.unreadable-*"));

        var job = await service.CreateAsync(ModelKinds.Image, Owner,
            new GenerationJobRequest { Prompt = "x", Width = 64, Height = 64, Steps = 2 }, CancellationToken.None);
        await WaitAsync(() => service.Get(ModelKinds.Image, Owner, job.Id), GenerationJobStates.Succeeded);
        await WaitStoredAsync(job.Id, GenerationJobStates.Succeeded);
    }
}
