namespace PhotoFilter.Tests;

public class IndexTests
{
    [Fact]
    public async Task Index_stores_results_and_a_second_run_does_nothing()
    {
        using var fx = Fixture.Family();
        using var host = new FakeHost();

        var (code, text) = await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache);
        Assert.Equal(0, code);
        Assert.Contains(".txt 1", text);
        Assert.Contains(".mp4 1", text);
        Assert.Contains("1 under 20 KB", text);

        using (var cache = FaceCache.Open(fx.Cache, forWrite: false))
        {
            Assert.Equal(0, cache.BadLines);
            Assert.Equal(11, cache.Files.Count);
            Assert.Equal(8, cache.Files.Count(f => f.Error is null && f.Faces.Count > 0));
            Assert.Equal("decode_failed", cache.Get(Path.Combine(fx.Photos, "b", "bad.jpg"))!.Error);
            Assert.Equal("not_an_image", cache.Get(Path.Combine(fx.Photos, "b", "notimage.jpg"))!.Error);
            var none = cache.Get(Path.Combine(fx.Photos, "b", "none.jpg"))!;
            Assert.Null(none.Error);
            Assert.Empty(none.Faces);
            var two = cache.Get(Path.Combine(fx.Photos, "b", "x2.JPG"))!;
            Assert.Equal(2, two.Faces.Count);
            Assert.Equal(800, two.Width);
            Assert.All(two.Faces, f => Assert.InRange(Embeddings.Dot(f.Embedding, f.Embedding), 0.999f, 1.001f));
            Assert.Contains(fx.Photos, cache.Roots, StringComparer.OrdinalIgnoreCase);
        }

        Assert.Single(Harness.CsvFiles(fx.Cache, "failures"));
        Assert.Contains("decode_failed", File.ReadAllText(Harness.CsvFiles(fx.Cache, "failures")[0]));
        Assert.Equal(10, host.UploadCalls); // the file that is not a picture is never uploaded
        Assert.Equal(10, host.AnalyseCalls);
        Assert.Equal(0, host.OpenUploads);
        Assert.InRange(host.MaxOpenUploads, 1, 3);
        Assert.Equal(0, host.UploadsOverLimit);

        // Second run: nothing to do, and the Host is not even contacted.
        var requests = host.AuthRequests;
        (code, text) = await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache);
        Assert.Equal(0, code);
        Assert.Contains("Nothing new", text);
        Assert.Equal(10, host.AnalyseCalls);
        Assert.Equal(requests, host.AuthRequests);
    }

    [Fact]
    public async Task A_changed_file_is_analysed_again()
    {
        using var fx = Fixture.Family();
        using var host = new FakeHost();
        await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache);
        var before = host.AnalyseCalls;

        fx.AddPhoto("photos/a/m1.jpg", "PF:Dad;", size: 26_000, mtimeDays: 50);
        var (code, _) = await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache);

        Assert.Equal(0, code);
        Assert.Equal(before + 1, host.AnalyseCalls);
        using var cache = FaceCache.Open(fx.Cache, forWrite: false);
        Assert.Equal(26_000, cache.Get(Path.Combine(fx.Photos, "a", "m1.jpg"))!.Size);
    }

    [Fact]
    public async Task Transient_errors_and_a_full_queue_are_retried()
    {
        using var fx = new Fixture();
        fx.AddPhoto("photos/flaky.jpg", "FLAKY PF:Mum;");
        fx.AddPhoto("photos/queue.jpg", "QFULL PF:Dad;");
        fx.AddPhoto("photos/fine.jpg", "PF:Sara;");
        using var host = new FakeHost();

        var (code, _) = await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache);

        Assert.Equal(0, code);
        using var cache = FaceCache.Open(fx.Cache, forWrite: false);
        Assert.Equal(3, cache.Files.Count);
        Assert.All(cache.Files, f => Assert.Null(f.Error));
        Assert.All(cache.Files, f => Assert.Single(f.Faces));
        Assert.Equal(0, host.OpenUploads);
    }

    [Fact]
    public async Task Ctrl_C_leaves_a_consistent_cache_and_the_next_run_continues()
    {
        using var fx = new Fixture();
        for (var i = 0; i < 40; i++)
        {
            fx.AddPhoto($"photos/p{i:D2}.jpg", "PF:Mum;");
        }

        using var host = new FakeHost();
        using var cts = new CancellationTokenSource();
        host.OnAnalyse = n =>
        {
            if (n == 12)
            {
                cts.Cancel();
            }
        };

        var (code, text) = await Harness.RunHostAsync(host, cts.Token, "index", "--photos", fx.Photos, "--cache", fx.Cache);

        Assert.Equal(ExitCodes.Interrupted, code);
        Assert.Contains("Stopped", text);
        Assert.Equal(0, host.OpenUploads);
        Assert.Empty(Directory.GetFiles(fx.Cache, SafeFiles.TempPrefix + "*"));
        int saved;
        using (var cache = FaceCache.Open(fx.Cache, forWrite: false))
        {
            Assert.Equal(0, cache.BadLines);
            saved = cache.Files.Count;
            Assert.InRange(saved, 1, 39);
        }

        host.OnAnalyse = null;
        var before = host.AnalyseCalls;
        (code, _) = await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache);
        Assert.Equal(0, code);
        Assert.Equal(40 - saved, host.AnalyseCalls - before);
        using var finished = FaceCache.Open(fx.Cache, forWrite: false);
        Assert.Equal(40, finished.Files.Count);
    }

    [Fact]
    public async Task A_revoked_token_stops_the_run_with_a_clear_message_and_keeps_the_results()
    {
        using var fx = new Fixture();
        for (var i = 0; i < 12; i++)
        {
            fx.AddPhoto($"photos/p{i:D2}.jpg", "PF:Mum;");
        }

        using var host = new FakeHost { RevokeAfterAnalyses = 4 };
        var (code, text) = await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache);

        Assert.Equal(ExitCodes.HostUnavailable, code);
        Assert.Contains("no longer accepts", text);
        using var cache = FaceCache.Open(fx.Cache, forWrite: false);
        Assert.InRange(cache.Files.Count, 1, 11);
        Assert.Equal(0, host.OpenUploads);
    }

    [Fact]
    public async Task A_long_streak_of_odd_failures_stops_the_run_and_is_not_stored_as_final()
    {
        using var fx = new Fixture();
        for (var i = 0; i < 60; i++)
        {
            fx.AddPhoto($"photos/p{i:D2}.jpg", "PF:Mum;");
        }

        using var host = new FakeHost { AlwaysError = "invalid_request" };
        var (code, text) = await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache);

        Assert.Equal(ExitCodes.RunFailed, code);
        Assert.Contains("in a row failed", text);
        using var cache = FaceCache.Open(fx.Cache, forWrite: false);
        Assert.InRange(cache.Files.Count, 25, 40);
        Assert.All(cache.Files, f => Assert.False(cache.IsCurrent(new ScanItem(f.Path, f.Size, f.MtimeTicks)))); // retried next time
        Assert.Equal(0, host.OpenUploads);
    }

    [Fact]
    public async Task Damaged_pictures_in_a_long_row_do_not_stop_the_run()
    {
        using var fx = new Fixture();
        for (var i = 0; i < 60; i++)
        {
            fx.AddPhoto($"photos/p{i:D2}.jpg", "BAD");
        }

        using var host = new FakeHost();
        var (code, _) = await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache);

        Assert.Equal(0, code);
        using var cache = FaceCache.Open(fx.Cache, forWrite: false);
        Assert.Equal(60, cache.Files.Count);
        Assert.All(cache.Files, f => Assert.Equal("decode_failed", f.Error));
    }

    [Fact]
    public async Task Missing_face_analysis_is_a_clear_message()
    {
        using var fx = Fixture.Family();
        using var host = new FakeHost { FacesAvailable = false };

        var (code, text) = await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache);

        Assert.Equal(ExitCodes.FacesUnavailable, code);
        Assert.Contains("faces.analyse", text);
        Assert.Equal(0, host.UploadCalls);
    }

    [Fact]
    public async Task Waiting_for_the_users_approval_then_going_on()
    {
        using var fx = new Fixture();
        fx.AddPhoto("photos/a.jpg", "PF:Mum;");
        using var host = new FakeHost { PendingPolls = 3 };

        var (code, text) = await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache);

        Assert.Equal(0, code);
        Assert.Equal(1, host.AuthRequests);
        Assert.Contains("allow \"Photo Filter\"", text);
        Assert.Contains("Access allowed", text);
    }

    [Fact]
    public async Task A_denied_request_is_reported_and_nothing_is_uploaded()
    {
        using var fx = new Fixture();
        fx.AddPhoto("photos/a.jpg", "PF:Mum;");
        using var host = new FakeHost { Deny = true };

        var (code, text) = await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache);

        Assert.Equal(ExitCodes.HostUnavailable, code);
        Assert.Contains("denied", text);
        Assert.Equal(0, host.UploadCalls);
    }

    [Fact]
    public async Task Cache_inside_the_photos_folder_is_refused()
    {
        using var fx = Fixture.Family();
        using var host = new FakeHost();

        var (code, text) = await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", Path.Combine(fx.Photos, "cache"));

        Assert.Equal(ExitCodes.Usage, code);
        Assert.Contains("must not be inside the photos folder", text);
        Assert.False(Directory.Exists(Path.Combine(fx.Photos, "cache")));
    }

    [Fact]
    public async Task A_second_run_at_the_same_time_on_the_same_cache_is_refused()
    {
        using var fx = new Fixture();
        fx.AddPhoto("photos/a.jpg", "PF:Mum;");
        using var held = FaceCache.Open(fx.Cache, forWrite: true);
        using var host = new FakeHost();

        var (code, text) = await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache);

        Assert.Equal(ExitCodes.Usage, code);
        Assert.Contains("already using this cache", text);
    }

    [Fact]
    public async Task A_bad_command_line_prints_help_and_changes_nothing()
    {
        var (code, text) = await Harness.RunAsync(CancellationToken.None, "index", "--bogus", "x");
        Assert.Equal(ExitCodes.Usage, code);
        Assert.Contains("Unknown option --bogus", text);

        (code, text) = await Harness.RunAsync(CancellationToken.None, "index", "--photos");
        Assert.Equal(ExitCodes.Usage, code);
        Assert.Contains("needs a value", text);

        (code, _) = await Harness.RunAsync(CancellationToken.None, "help");
        Assert.Equal(0, code);
    }
}
