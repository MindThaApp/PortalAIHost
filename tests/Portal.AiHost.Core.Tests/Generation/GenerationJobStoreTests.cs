using System.Text.Json.Nodes;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Generation;
using Portal.AiHost.Core.Settings;
using Portal.AiHost.Core.Tests.Support;

namespace Portal.AiHost.Core.Tests.Generation;

/// <summary>The job store file: atomic writes, an unreadable file set aside, retention and caps, and no prompt text at rest.</summary>
public sealed class GenerationJobStoreTests : IDisposable
{
    private readonly TempDir _root = new();
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
    private readonly List<string> _log = [];

    public void Dispose() => _root.Dispose();

    private string StorePath => Path.Combine(_root.Path, "jobs", GenerationJobStore.FileName);

    private GenerationJobStore Store(int maxRecords = 1000, int maxFileBytes = 4 << 20) => new(StorePath)
    {
        Time = _time, Log = _log.Add, MaxRecords = maxRecords, MaxFileBytes = maxFileBytes,
    };

    private StoredJob Job(string id, string state, JsonNode? rerun = null) => new()
    {
        Id = id,
        Kind = GenerationJobStore.KindImage,
        AppId = "com.test.app",
        DeviceId = "local",
        State = state,
        CreatedAt = _time.GetUtcNow(),
        UpdatedAt = _time.GetUtcNow(),
        Snapshot = new JsonObject { ["id"] = id, ["state"] = state },
        Rerun = rerun,
    };

    private string[] OtherFiles() => [.. Directory.GetFiles(Path.GetDirectoryName(StorePath)!).Where(f => f != StorePath).Select(Path.GetFileName)!];

    [Fact]
    public void RecordsSurviveANewStoreOnTheSameFile()
    {
        var store = Store();
        store.Put(Job("gen_1", GenerationJobStates.Queued, new JsonObject { ["prompt"] = "p" }));
        store.Put(Job("gen_2", GenerationJobStates.Succeeded));

        var loaded = Store().Load();
        Assert.Equal(["gen_1", "gen_2"], loaded.Select(j => j.Id).Order());
        Assert.Equal("p", (string?)loaded.Single(j => j.Id == "gen_1").Rerun!["prompt"]);
    }

    [Fact]
    public void ACorruptFileIsSetAsideAndTheStoreStartsEmpty()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
        File.WriteAllText(StorePath, "{ not json");

        var store = Store();
        Assert.Empty(store.Load());
        Assert.Empty(store.Load()); // Read once: no second rename, no second log line.
        Assert.False(File.Exists(StorePath));
        var aside = Assert.Single(OtherFiles());
        Assert.StartsWith("generation-jobs.unreadable-", aside, StringComparison.Ordinal);
        Assert.Equal("{ not json", File.ReadAllText(Path.Combine(Path.GetDirectoryName(StorePath)!, aside)));
        Assert.Single(_log);

        // Writing again creates a new store file; the set-aside copy is left as it was.
        store.Put(Job("gen_3", GenerationJobStates.Queued));
        Assert.True(File.Exists(StorePath));
        Assert.Single(OtherFiles());
    }

    [Fact]
    public void AnUnknownFormatIsSetAsideUnderAUniqueName()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
        File.WriteAllText(StorePath, """{ "version": 99, "jobs": [] }""");
        Assert.Empty(Store().Load());

        File.WriteAllText(StorePath, """[1, 2, 3]""");
        Assert.Empty(Store().Load());

        Assert.Equal(2, OtherFiles().Length); // The second never replaced the first.
    }

    [Fact]
    public void RecordsOfOtherShapesAreSkippedNotActedOn()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StorePath)!);
        File.WriteAllText(StorePath, """
            { "version": 1, "jobs": [
              { "id": "gen_ok", "kind": "image", "app_id": "a", "device_id": "local", "state": "queued", "created_at": "2026-12-01T12:00:00+00:00" },
              { "id": "vup_x", "kind": "video_upscale", "app_id": "a", "device_id": "local", "state": "queued", "created_at": "2026-12-01T12:00:00+00:00" },
              { "kind": "image", "state": "queued" }
            ] }
            """);
        Assert.Equal("gen_ok", Assert.Single(Store().Load()).Id);
    }

    [Fact]
    public void AFailedWriteLeavesThePreviousFileWhole()
    {
        var store = Store();
        store.Put(Job("gen_1", GenerationJobStates.Queued));
        var before = File.ReadAllBytes(StorePath);

        store.WriteFault = () => throw new IOException("disk full");
        store.Put(Job("gen_2", GenerationJobStates.Queued)); // Logged, not thrown.
        Assert.Equal(before, File.ReadAllBytes(StorePath));
        Assert.DoesNotContain(Directory.GetFiles(Path.GetDirectoryName(StorePath)!), f => f.EndsWith(AtomicFile.TempSuffix, StringComparison.Ordinal));
        Assert.Contains(_log, l => l.Contains("not written", StringComparison.Ordinal));

        store.WriteFault = null;
        store.Put(Job("gen_3", GenerationJobStates.Queued));
        Assert.Equal(3, Store().Load().Count); // The next write carries everything.
    }

    [Fact]
    public void ARefIsFoundAfterARestartForItsOwnAppAndDeviceOnly()
    {
        var job = Job("gen_1", GenerationJobStates.Running);
        (job.ClientRef, job.ClientRefHash, job.Cloud) = ("ref-0123456789abc", "HASH", new JsonObject { ["remote_id"] = "r1" });
        Assert.True(Store().Put(job));

        var store = Store();
        var found = store.FindClientRef("com.test.app", "local", "ref-0123456789abc")!;
        Assert.Equal(("gen_1", "HASH"), (found.JobId, found.Hash));
        Assert.Equal("r1", (string?)store.Get("gen_1")!.Cloud!["remote_id"]);
        Assert.Null(store.FindClientRef("com.test.other", "local", "ref-0123456789abc"));
        Assert.Null(store.FindClientRef("com.test.app", "dev_2", "ref-0123456789abc"));
        Assert.Null(store.FindClientRef("com.test.app", "local", "REF-0123456789ABC"));
    }

    private StoredJob Named(string id, string state)
    {
        var job = Job(id, state);
        (job.ClientRef, job.ClientRefHash) = ("ref-0123456789-" + id, "HASH");
        return job;
    }

    [Fact]
    public void ARefIsKnownForThirtyDaysAlsoWhenItsJobIsGone()
    {
        Store().Put(Named("gen_1", GenerationJobStates.Succeeded));
        _time.Advance(TimeSpan.FromDays(29));
        var store = Store();
        store.Put(Job("gen_other", GenerationJobStates.Succeeded));
        Assert.Null(store.Get("gen_1"));
        Assert.Equal("gen_1", Store().FindClientRef("com.test.app", "local", "ref-0123456789-gen_1")!.JobId);

        _time.Advance(TimeSpan.FromDays(2));
        store.Put(Job("gen_last", GenerationJobStates.Succeeded));
        Assert.Null(Store().FindClientRef("com.test.app", "local", "ref-0123456789-gen_1"));
    }

    [Fact]
    public void ARefFromAFileThatIsReadLateStaysWithItsFirstJob()
    {
        var first = Named("gen_1", GenerationJobStates.Succeeded);
        Store().Put(first);
        var store = Store();
        using (new FileStream(StorePath, FileMode.Open, FileAccess.Read, FileShare.Delete))
        {
            Assert.Null(store.FindClientRef("com.test.app", "local", first.ClientRef!));
            Assert.False(store.IsLoaded);
        }

        var second = Job("gen_2", GenerationJobStates.Queued);
        (second.ClientRef, second.ClientRefHash) = (first.ClientRef, "HASH");
        Assert.False(store.Put(second));
        Assert.True(store.IsLoaded);
        Assert.Null(store.Get("gen_2"));
        Assert.Equal("gen_1", store.FindClientRef("com.test.app", "local", first.ClientRef!)!.JobId);
    }

    [Fact]
    public void AFullListTakesNoNewRefAndForgetsNone()
    {
        var store = new GenerationJobStore(StorePath) { Time = _time, MaxRefsPerApp = 1 };
        Assert.True(store.HasRoomForClientRef("com.test.app", "local"));
        store.Put(Named("gen_1", GenerationJobStates.Succeeded));
        Assert.False(store.HasRoomForClientRef("com.test.app", "local"));
        Assert.True(store.HasRoomForClientRef("com.test.other", "local"));
        Assert.NotNull(store.FindClientRef("com.test.app", "local", "ref-0123456789-gen_1"));
    }

    [Fact]
    public void AJobWithAnUnknownEndStaysUntilItIsSettled()
    {
        var store = Store(maxRecords: 1);
        var job = Named("gen_1", GenerationJobStates.Failed);
        job.ErrorCode = ErrorCodes.CloudJobUnknown;
        store.Put(job);
        _time.Advance(TimeSpan.FromDays(60));
        store.Put(Job("gen_2", GenerationJobStates.Succeeded));
        Assert.NotNull(Store().Load().SingleOrDefault(j => j.Id == "gen_1"));
        Assert.NotNull(store.FindClientRef("com.test.app", "local", "ref-0123456789-gen_1"));

        job.Settled = true;
        job.UpdatedAt = _time.GetUtcNow();
        store.Put(job);
        _time.Advance(TimeSpan.FromDays(2));
        store.Put(Job("gen_3", GenerationJobStates.Succeeded));
        Assert.Null(store.Get("gen_1"));
        Assert.NotNull(Store().FindClientRef("com.test.app", "local", "ref-0123456789-gen_1"));
    }

    [Fact]
    public void AFileInUseIsNeverReplacedByAStoreThatCouldNotReadIt()
    {
        Store().Put(Job("gen_old", GenerationJobStates.Succeeded));
        var store = Store();
        using (new FileStream(StorePath, FileMode.Open, FileAccess.Read, FileShare.Delete))
        {
            Assert.Empty(store.Load());
            Assert.False(store.Put(Job("gen_new", GenerationJobStates.Queued)));
        }

        Assert.Equal("gen_old", Assert.Single(Store().Load()).Id);
        Assert.True(store.Put(Job("gen_newer", GenerationJobStates.Queued)));
        Assert.Equal(["gen_new", "gen_newer", "gen_old"], Store().Load().Select(j => j.Id).Order());
    }

    [Fact]
    public void JobsWithARefAreDroppedLastWhenTheStoreIsFull()
    {
        var store = Store(maxRecords: 2);
        var named = Job("gen_ref", GenerationJobStates.Succeeded);
        named.ClientRef = "ref-0123456789abc";
        store.Put(named);
        for (var i = 0; i < 3; i++)
        {
            _time.Advance(TimeSpan.FromMinutes(1));
            store.Put(Job("gen_f" + i, GenerationJobStates.Succeeded));
        }

        Assert.Equal(["gen_f2", "gen_ref"], Store().Load().Select(j => j.Id).Order());
    }

    [Fact]
    public void FinishedRecordsAreForgottenAfterTheRetentionButOpenOnesStay()
    {
        var store = Store();
        store.Put(Job("gen_done", GenerationJobStates.Succeeded));
        store.Put(Job("gen_wait", GenerationJobStates.Queued));
        _time.Advance(TimeSpan.FromHours(23));
        store.Put(Job("gen_new", GenerationJobStates.Failed));
        Assert.Equal(3, Store().Load().Count);

        _time.Advance(TimeSpan.FromHours(2));
        store.Put(Job("gen_newer", GenerationJobStates.Cancelled));
        Assert.Equal(["gen_new", "gen_newer", "gen_wait"], Store().Load().Select(j => j.Id).Order());
    }

    [Fact]
    public void TheCountAndSizeCapsDropTheOldestFinishedRecordsFirst()
    {
        var store = Store(maxRecords: 3);
        store.Put(Job("gen_open", GenerationJobStates.Queued));
        for (var i = 0; i < 5; i++)
        {
            _time.Advance(TimeSpan.FromMinutes(1));
            store.Put(Job("gen_f" + i, GenerationJobStates.Succeeded));
        }

        Assert.Equal(["gen_f3", "gen_f4", "gen_open"], Store().Load().Select(j => j.Id).Order());

        var small = Store(maxFileBytes: 900);
        Assert.True(new FileInfo(StorePath).Length > 0);
        small.Put(Job("gen_open2", GenerationJobStates.Queued));
        Assert.True(new FileInfo(StorePath).Length <= 900);
        Assert.Contains(Store().Load(), j => j.Id == "gen_open2");
    }

    [Fact]
    public void TheRequestIsKeptOnlyWhileQueuedAndOnlyWhenSmall()
    {
        const string Prompt = "a very private prompt";
        var store = new GenerationJobStore(StorePath) { Time = _time, MaxRerunBytes = 200 };
        store.Put(Job("gen_1", GenerationJobStates.Queued, new JsonObject { ["prompt"] = Prompt }));
        Assert.Contains(Prompt, File.ReadAllText(StorePath), StringComparison.Ordinal);

        store.Put(Job("gen_1", GenerationJobStates.Running, new JsonObject { ["prompt"] = Prompt }));
        Assert.DoesNotContain(Prompt, File.ReadAllText(StorePath), StringComparison.Ordinal);
        Assert.Null(Store().Load().Single().Rerun);

        store.Put(Job("gen_2", GenerationJobStates.Queued, new JsonObject { ["init_image"] = new string('A', 500) }));
        Assert.Null(Store().Load().Single(j => j.Id == "gen_2").Rerun); // Too large: that job cannot be queued again.
    }
}
