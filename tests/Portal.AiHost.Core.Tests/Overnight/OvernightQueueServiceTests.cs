using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Overnight;
using Portal.AiHost.Core.Tests.Support;

namespace Portal.AiHost.Core.Tests.Overnight;

public sealed class OvernightQueueServiceTests
{
    internal const string SecretPrompt = "a hidden lighthouse painted in violet storm light";

    internal static OvernightEnqueueCommand Render(string title, string prompt = SecretPrompt) => new()
    {
        Kind = OvernightJobKinds.ImageRender,
        Title = title,
        Payload = new OvernightJobPayload { Generation = new GenerationJobRequest { Prompt = prompt, Steps = 4 } },
    };

    private static OvernightQueueService Open(TempDir dir, TimeProvider? time = null, int maxItems = 200) => new(new OvernightQueueOptions
    {
        Path = dir.File(OvernightQueueOptions.FileName),
        Time = time ?? new ManualTimeProvider(),
        MaxItems = maxItems,
    });

    [Fact]
    public void RoundTrip_KeepsItemsScheduleAndPayloads()
    {
        using var dir = new TempDir();
        var q = Open(dir);
        var a = q.Enqueue(Render("Render #1"));
        var b = q.Enqueue(new OvernightEnqueueCommand
        {
            Kind = OvernightJobKinds.ImageUpscale,
            Title = "Upscale IMG_4021.png (2x)",
            Payload = new OvernightJobPayload { Upscale = new UpscaleRequest { Source = new UpscaleSource { Upload = "upl_1" }, Scale = 2 } },
        });
        q.SaveSchedule(new OvernightSchedule { Mode = OvernightScheduleModes.QuietOnly, QuietStartLocal = "22:30", QuietEndLocal = "06:15", IdleMinutes = 15 });

        var again = Open(dir);
        Assert.Equal([a.Id, b.Id], again.Items().Select(i => i.Id));
        Assert.Equal("Upscale IMG_4021.png (2x)", again.Find(b.Id)!.Title);
        Assert.Equal(SecretPrompt, again.PayloadOf(a.Id)!.Generation!.Prompt);
        Assert.Equal("upl_1", again.PayloadOf(b.Id)!.Upscale!.Source!.Upload);
        var s = again.Schedule();
        Assert.Equal(OvernightScheduleModes.QuietOnly, s.Mode);
        Assert.Equal("22:30", s.QuietStartLocal);
        Assert.Equal(15, s.IdleMinutes);
        Assert.Contains("\"schema_version\":1", File.ReadAllText(dir.File(OvernightQueueOptions.FileName)));
    }

    [Fact]
    public void FailedWrite_KeepsTheOldFile()
    {
        using var dir = new TempDir();
        var q = Open(dir);
        q.Enqueue(Render("Render #1"));
        var path = dir.File(OvernightQueueOptions.FileName);
        var before = File.ReadAllBytes(path);

        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            q.Enqueue(Render("Render #2"));
            Assert.NotNull(q.LastSaveError);
        }

        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Empty(Directory.GetFiles(dir.Path, "*.pah-tmp"));
        Assert.Single(Open(dir).Items());

        // The next change saves the whole queue.
        q.MarkReportRead();
        q.SaveSchedule(new OvernightSchedule());
        Assert.Null(q.LastSaveError);
        Assert.Equal(2, Open(dir).Items().Count);
    }

    [Fact]
    public void CorruptFile_IsSetAsideUnderAUniqueName_AndTheQueueStartsEmpty()
    {
        using var dir = new TempDir();
        var path = dir.File(OvernightQueueOptions.FileName);
        File.WriteAllText(path, "{ not json");
        var time = new ManualTimeProvider();

        var q = Open(dir, time);
        Assert.Empty(q.Items());
        Assert.NotNull(q.SetAsidePath);
        Assert.Equal("{ not json", File.ReadAllText(q.SetAsidePath!));
        Assert.False(File.Exists(path));

        // A second unreadable file at the same moment gets " (2)"; the first stays as it was.
        File.WriteAllText(path, "[1,2");
        var q2 = Open(dir, time);
        Assert.NotEqual(q.SetAsidePath, q2.SetAsidePath);
        Assert.EndsWith(" (2).json", q2.SetAsidePath);
        Assert.Equal("{ not json", File.ReadAllText(q.SetAsidePath!));
        Assert.Equal("[1,2", File.ReadAllText(q2.SetAsidePath!));
    }

    [Fact]
    public void NewerSchemaVersion_IsSetAside_NotOverwritten()
    {
        using var dir = new TempDir();
        var path = dir.File(OvernightQueueOptions.FileName);
        File.WriteAllText(path, """{"schema_version":2,"items":[]}""");
        var q = Open(dir);
        Assert.Empty(q.Items());
        Assert.Contains("\"schema_version\":2", File.ReadAllText(q.SetAsidePath!));
    }

    [Theory]
    [InlineData("nope", "Render", "kind")]
    [InlineData(OvernightJobKinds.ImageRender, "", "title")]
    [InlineData(OvernightJobKinds.ImageRender, "line\nbreak", "title")]
    [InlineData(OvernightJobKinds.ImageRender, SecretPrompt, "title")]
    [InlineData(OvernightJobKinds.ImageRender, "violet storm light", "title")]
    public void Enqueue_Validates(string kind, string title, string param)
    {
        using var dir = new TempDir();
        var q = Open(dir);
        var cmd = Render(title);
        cmd.Kind = kind;
        var e = Assert.Throws<ApiException>(() => q.Enqueue(cmd));
        Assert.Equal(ErrorCodes.InvalidRequest, e.Code);
        Assert.Equal(param, e.Param);
    }

    [Fact]
    public void Enqueue_ValidatesPayloadPerKind_AndQueueSize()
    {
        using var dir = new TempDir();
        var q = Open(dir, maxItems: 2);
        Assert.Throws<ApiException>(() => q.Enqueue(new OvernightEnqueueCommand { Kind = OvernightJobKinds.ImageRender, Title = "R" }));
        Assert.Throws<ApiException>(() => q.Enqueue(new OvernightEnqueueCommand
        {
            Kind = OvernightJobKinds.ImageUpscale,
            Title = "U",
            Payload = new OvernightJobPayload { Upscale = new UpscaleRequest { Source = new UpscaleSource { Upload = "a", Job = "b" } } },
        }));
        Assert.Throws<ApiException>(() => q.Enqueue(new OvernightEnqueueCommand
        {
            Kind = OvernightJobKinds.VideoUpscale,
            Title = "V",
            Payload = new OvernightJobPayload(),
        }));
        Assert.Throws<ApiException>(() => q.Enqueue(new OvernightEnqueueCommand { Kind = OvernightJobKinds.Transcription, Title = "T" }));
        Assert.Throws<ApiException>(() => q.Enqueue(Render(new string('x', 81))));

        q.Enqueue(Render("One"));
        q.Enqueue(new OvernightEnqueueCommand
        {
            Kind = OvernightJobKinds.Transcription,
            Title = "Lecture",
            Payload = new OvernightJobPayload { AudioPath = @"C:\audio\lecture.wav" },
        });
        Assert.Equal(ErrorCodes.QueueFull, Assert.Throws<ApiException>(() => q.Enqueue(Render("Three"))).Code);
    }

    [Fact]
    public void Enqueue_KindNotAllowedInThisBuild_IsRefused()
    {
        using var dir = new TempDir();
        var q = new OvernightQueueService(new OvernightQueueOptions
        {
            Path = dir.File(OvernightQueueOptions.FileName),
            KindAllowed = k => k != OvernightJobKinds.VideoRender,
        });
        var cmd = Render("Clip");
        cmd.Kind = OvernightJobKinds.VideoRender;
        Assert.Equal(ErrorCodes.FeatureDisabled, Assert.Throws<ApiException>(() => q.Enqueue(cmd)).Code);
    }

    [Fact]
    public void Reorder_MovesAWaitingItem_AndSurvivesReload()
    {
        using var dir = new TempDir();
        var q = Open(dir);
        var a = q.Enqueue(Render("A"));
        var b = q.Enqueue(Render("B"));
        var c = q.Enqueue(Render("C"));

        q.Reorder(c.Id, 0);
        Assert.Equal(["C", "A", "B"], q.Items().Select(i => i.Title));
        q.Reorder(c.Id, 99);
        Assert.Equal(["A", "B", "C"], q.Items().Select(i => i.Title));
        q.Reorder(a.Id, 1);
        Assert.Equal(["B", "A", "C"], Open(dir).Items().Select(i => i.Title));
        Assert.Equal(b.Id, q.NextQueued()!.Id);

        q.MarkRunning(b.Id);
        Assert.Throws<ApiException>(() => q.Reorder(b.Id, 2));
        Assert.Throws<ApiException>(() => q.Remove(b.Id));
        Assert.Equal(ErrorCodes.NotFound, Assert.Throws<ApiException>(() => q.Reorder("ovn_missing", 0)).Code);
    }

    [Fact]
    public void Finish_PurgesThePrivatePayload_FromMemoryAndFile()
    {
        using var dir = new TempDir();
        var q = Open(dir);
        var a = q.Enqueue(Render("Render #1"));
        Assert.Contains(SecretPrompt, File.ReadAllText(dir.File(OvernightQueueOptions.FileName)));

        q.MarkRunning(a.Id);
        q.Finish(a.Id, OvernightItemStatuses.Completed, @"C:\out\x.png", null);
        Assert.Null(q.PayloadOf(a.Id));
        Assert.DoesNotContain(SecretPrompt, File.ReadAllText(dir.File(OvernightQueueOptions.FileName)));
    }

    [Fact]
    public void Schedule_IsValidated_AndPauseResumeKeepTheTriggerMode()
    {
        using var dir = new TempDir();
        var q = Open(dir);
        Assert.Throws<ApiException>(() => q.SaveSchedule(new OvernightSchedule { Mode = "sometimes" }));
        Assert.Throws<ApiException>(() => q.SaveSchedule(new OvernightSchedule { QuietStartLocal = "25:00" }));
        Assert.Throws<ApiException>(() => q.SaveSchedule(new OvernightSchedule { IdleMinutes = 4 }));
        Assert.Throws<ApiException>(() => q.SaveSchedule(new OvernightSchedule { IdleMinutes = 61 }));

        q.SaveSchedule(new OvernightSchedule { Mode = OvernightScheduleModes.IdleOnly });
        q.SetMode(OvernightScheduleModes.Paused);
        Assert.Equal(OvernightScheduleModes.Paused, q.Schedule().Mode);
        q.SetMode(OvernightScheduleModes.QuietOrIdle); // resume
        Assert.Equal(OvernightScheduleModes.IdleOnly, q.Schedule().Mode);
        q.SetMode(OvernightScheduleModes.RunNow);
        q.EndRunNow();
        Assert.Equal(OvernightScheduleModes.IdleOnly, q.Schedule().Mode);
    }

    [Fact]
    public async Task CrashRecovery_ReconcilesRunningItems()
    {
        using var dir = new TempDir();
        var q = Open(dir);
        var published = q.Enqueue(Render("Published by sweep"));
        var succeeded = q.Enqueue(Render("Succeeded in service"));
        var kept = q.Enqueue(Render("Kept by service"));
        var retry = q.Enqueue(Render("Retry"));
        var exhausted = q.Enqueue(Render("Exhausted"));
        var waiting = q.Enqueue(Render("Waiting"));
        foreach (var i in new[] { published, succeeded, kept, retry, exhausted })
        {
            q.MarkRunning(i.Id);
            q.SetServiceJobId(i.Id, "job" + i.Title.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + i.Id[^4..]);
        }

        q.MarkRunning(exhausted.Id); // second attempt
        var pubJob = q.Find(published.Id)!.ServiceJobId!;
        var okJob = q.Find(succeeded.Id)!.ServiceJobId!;
        var keptJob = q.Find(kept.Id)!.ServiceJobId!;

        // Start-up: a fresh service over the same file.
        var after = Open(dir);
        var sweep = new[] { $@"C:\gen\images\20261211-021500-{pubJob} (2).png" };
        var probes = new Dictionary<string, OvernightJobProbe?>
        {
            [okJob] = new(GenerationJobStates.Succeeded, @"C:\gen\images\ok.png"),
            [keptJob] = new(GenerationJobStates.Running, null),
        };
        var changed = await after.RecoverAfterCrashAsync(sweep,
            i => Task.FromResult(i.ServiceJobId is { } id && probes.TryGetValue(id, out var p) ? p : null));

        Assert.Equal(5, changed.Count);
        Assert.Equal(OvernightItemStatuses.Completed, after.Find(published.Id)!.Status);
        Assert.Equal(sweep[0], after.Find(published.Id)!.OutputPath);
        Assert.Equal(@"C:\gen\images\ok.png", after.Find(succeeded.Id)!.OutputPath);

        var k = after.Find(kept.Id)!;
        Assert.Equal(OvernightItemStatuses.Queued, k.Status);
        Assert.Equal(keptJob, k.ServiceJobId); // re-attached later, not submitted twice
        Assert.Equal(1, k.AttemptCount);

        var r = after.Find(retry.Id)!;
        Assert.Equal(OvernightItemStatuses.Queued, r.Status);
        Assert.Null(r.ServiceJobId);
        Assert.NotNull(after.PayloadOf(retry.Id));

        var x = after.Find(exhausted.Id)!;
        Assert.Equal(OvernightItemStatuses.Skipped, x.Status);
        Assert.Equal(OvernightErrorCodes.InterruptedByCrash, x.ErrorCode);
        Assert.Null(after.PayloadOf(exhausted.Id));

        Assert.Equal(OvernightItemStatuses.Queued, after.Find(waiting.Id)!.Status);
        Assert.Equal(OvernightItemStatuses.Completed, Open(dir).Find(published.Id)!.Status);
    }

    [Theory]
    [InlineData(@"C:\g\images\20261211-021500-abc123.png", "abc123", true)]
    [InlineData(@"C:\g\images\20261211-021500-abc123 (3).png", "abc123", true)]
    [InlineData(@"C:\g\images\20261211-021500-xabc123.png", "abc123", false)]
    [InlineData(@"C:\g\images\20261211-021500-abc1234.png", "abc123", false)]
    public void PublishedFor_MatchesTheSweepNaming(string path, string jobId, bool expected) =>
        Assert.Equal(expected, OvernightQueueService.PublishedFor(path, jobId));
}
