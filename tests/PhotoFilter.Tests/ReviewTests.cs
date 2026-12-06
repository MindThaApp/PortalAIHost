using System.Diagnostics;
using System.Net;
using Portal.AiHost.Contracts;

namespace PhotoFilter.Tests;

/// <summary>Tests for the points of the independent review.</summary>
public class ReviewTests
{
    // ---- folder checks: cache, people folder, real paths -----------------------------------------------------------

    [Fact]
    public async Task Match_refuses_a_cache_inside_the_people_or_photos_folder_before_creating_it()
    {
        using var fx = Fixture.Family();
        using var host = new FakeHost();
        var inPeople = Path.Combine(fx.People, "cache");
        var inPhotos = Path.Combine(fx.Photos, "cache");

        var (code, text) = await Harness.RunHostAsync(host, "match", "--cache", inPeople, "--people", fx.People, "--out", fx.Out);
        Assert.Equal(ExitCodes.Usage, code);
        Assert.Contains("must not be inside a photos or people folder", text);
        Assert.False(Directory.Exists(inPeople));

        (code, _) = await Harness.RunHostAsync(host, "match", "--cache", inPhotos, "--people", fx.People, "--out", fx.Out, "--photos", fx.Photos);
        Assert.Equal(ExitCodes.Usage, code);
        Assert.False(Directory.Exists(inPhotos));
        Assert.Equal(0, host.UploadCalls);
    }

    [Fact]
    public async Task The_people_folder_is_remembered_and_protected_in_later_commands()
    {
        using var fx = Fixture.Family();
        using var host = new FakeHost();
        Assert.Equal(0, (await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache)).Code);
        Assert.Equal(0, (await Harness.RunHostAsync(host, "match", "--cache", fx.Cache, "--people", fx.People, "--out", fx.Out)).Code);

        var inside = Path.Combine(fx.People, "clusters");
        var (code, text) = await Harness.RunAsync(CancellationToken.None, "cluster", "--cache", fx.Cache, "--out", inside);

        Assert.Equal(ExitCodes.Usage, code);
        Assert.Contains("people folder", text);
        Assert.False(Directory.Exists(inside));
        using var cache = FaceCache.Open(fx.Cache, forWrite: false);
        Assert.Contains(fx.People, cache.ProtectedFolders, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_junction_or_a_prefixed_path_does_not_get_around_the_folder_checks()
    {
        using var fx = Fixture.Family();
        var link = Path.Combine(fx.Root, "link");
        MakeJunction(link, fx.Photos);
        try
        {
            Assert.Equal(PathGuard.Normalise(fx.Photos), PathGuard.Real(link), ignoreCase: true);
            Assert.Throws<UsageException>(() => PathGuard.RequireSafeResultFolder("output", Path.Combine(link, "found"), [fx.Photos]));
            Assert.Throws<UsageException>(() => PathGuard.RequireSafeResultFolder("output", @"\\?\" + Path.Combine(fx.Photos, "found"), [fx.Photos]));
            Assert.Throws<UsageException>(() => PathGuard.RequireSafeResultFolder("output", Path.Combine(fx.Photos, "a", "..", "found"), [fx.Photos]));
            PathGuard.RequireSafeResultFolder("output", Path.Combine(fx.Root, "elsewhere"), [fx.Photos]);
        }
        finally
        {
            Directory.Delete(link); // removes the link only
        }
    }

    [Fact]
    public void Other_spellings_of_the_same_folder_are_understood()
    {
        Assert.Equal(@"C:\Users\x", PathGuard.MapLocalShare(@"\\localhost\C$\Users\x"));
        Assert.Equal(@"D:\", PathGuard.MapLocalShare(@"\\127.0.0.1\d$"));
        Assert.Equal(@"\\server\share\x", PathGuard.MapLocalShare(@"\\server\share\x"));
        Assert.Equal(@"\\server\share\x", PathGuard.StripPrefix(@"\\?\UNC\server\share\x"));
        Assert.Equal(@"C:\a", PathGuard.StripPrefix(@"\\?\C:\a"));
    }

    [Fact]
    public void Copies_are_never_written_through_a_link_in_the_output_folder()
    {
        using var fx = new Fixture();
        var source = fx.AddPhoto("src/pic.jpg", "PF:Mum;");
        Directory.CreateDirectory(fx.Out);
        var elsewhere = Path.Combine(fx.Root, "elsewhere");
        Directory.CreateDirectory(elsewhere);
        var mum = Path.Combine(fx.Out, "Mum");
        MakeJunction(mum, elsewhere);
        try
        {
            var result = Copier.CopyUnique(source, mum, fx.Out);

            Assert.Equal(CopyStatus.Skipped, result.Status);
            Assert.Contains("link", result.Message);
            Assert.Empty(Directory.GetFileSystemEntries(elsewhere));
        }
        finally
        {
            Directory.Delete(mum);
        }
    }

    // ---- face model, retry-failed, bad face data --------------------------------------------------------------------

    [Fact]
    public async Task Results_of_another_face_model_are_stale_and_retry_failed_tries_final_failures_again()
    {
        using var fx = Fixture.Family();
        using var host = new FakeHost();
        Assert.Equal(0, (await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache)).Code);
        var first = host.AnalyseCalls;

        host.FaceModelVersion = "2";
        var (code, text) = await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache);
        Assert.Equal(0, code);
        Assert.Contains("another face model", text);
        Assert.Equal(first - 1, host.AnalyseCalls - first); // the 9 good pictures again; the damaged one stays final
        using (var cache = FaceCache.Open(fx.Cache, forWrite: false))
        {
            Assert.All(cache.Files.Where(f => f.Error is null), f => Assert.Equal("sface-2021dec|2", ModelKeys.Key(f.Model)));
        }

        var before = host.AnalyseCalls;
        Assert.Equal(0, (await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache)).Code);
        Assert.Equal(before, host.AnalyseCalls);

        Assert.Equal(0, (await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache, "--retry-failed")).Code);
        Assert.Equal(before + 1, host.AnalyseCalls); // only bad.jpg; "not a picture" is decided without the Host

        (code, text) = await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache, "--face-model", "nope");
        Assert.Equal(ExitCodes.Usage, code);
        Assert.Contains("no face model \"nope\"", text);
    }

    [Fact]
    public async Task Cluster_and_match_say_so_when_the_cache_holds_several_models()
    {
        using var fx = Fixture.Family();
        using var host = new FakeHost();
        Assert.Equal(0, (await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache)).Code);
        host.FaceModelVersion = "2";
        Assert.Equal(0, (await Harness.RunHostAsync(host, "index", "--photos", Path.Combine(fx.Photos, "b"), "--cache", fx.Cache)).Code);

        var (code, text) = await Harness.RunAsync(CancellationToken.None, "cluster", "--cache", fx.Cache, "--out", fx.Out);
        Assert.Equal(0, code);
        Assert.Contains("several face models", text);

        (code, text) = await Harness.RunHostAsync(host, "match", "--cache", fx.Cache, "--people", fx.People, "--out", fx.Out);
        Assert.Equal(0, code);
        Assert.Contains("several face models", text);
    }

    [Fact]
    public async Task A_face_the_host_describes_badly_is_a_failure_to_retry_not_a_picture_without_faces()
    {
        using var fx = new Fixture();
        fx.AddPhoto("photos/a.jpg", "PF:Mum;");
        fx.AddPhoto("photos/b.jpg", "PF:Dad;");
        using var host = new FakeHost { BadEmbedding = true };

        var (code, _) = await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache);

        Assert.Equal(0, code);
        using var cache = FaceCache.Open(fx.Cache, forWrite: false);
        Assert.All(cache.Files, f =>
        {
            Assert.Equal("bad_embedding", f.Error);
            Assert.Empty(f.Faces);
            Assert.False(cache.IsCurrent(new ScanItem(f.Path, f.Size, f.MtimeTicks)));
        });
        Assert.Throws<HostApiException>(() => HostFaceAnalyser.ToOutcome(new FaceAnalyseResponse
        {
            Model = new FaceModelRef { Id = "m", Version = "1", Dim = 128 },
            Faces = [new FaceInfo { Box = [0, 0, 1, 1], Landmarks = [], Embedding = "AAAA" }],
        }, "m|1"));
    }

    // ---- copy checks ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_photo_that_changed_since_indexing_is_not_copied()
    {
        using var fx = Fixture.Family();
        using var host = new FakeHost();
        Assert.Equal(0, (await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache)).Code);
        fx.AddPhoto("photos/a/m2.jpg", "PF:Mum;", size: 26_000, mtimeDays: 99); // replaced after it was indexed

        var (code, text) = await Harness.RunHostAsync(host, "match", "--cache", fx.Cache, "--people", fx.People, "--out", fx.Out, "--mode", "copy");

        Assert.Equal(0, code);
        Assert.Contains("1 skipped", text);
        Assert.DoesNotContain("m2.jpg", Directory.GetFiles(Path.Combine(fx.Out, "Mum")).Select(Path.GetFileName));
        var log = File.ReadAllText(Harness.CsvFiles(fx.Out, "copy-log")[0]);
        Assert.Contains("Skipped", log);
        Assert.Contains("m2.jpg", log);
    }

    [Fact]
    public void An_earlier_copy_is_recognised_in_any_numbered_variant_and_with_a_two_second_time_tolerance()
    {
        using var fx = new Fixture();
        var source = fx.AddPhoto("src/pic.jpg", "PF:Mum;");
        var lastWrite = File.GetLastWriteTimeUtc(source);
        var folder = Path.Combine(fx.Out, "Mum");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "pic.jpg"), "other");
        File.WriteAllText(Path.Combine(folder, "pic (2).jpg"), "another");
        var third = Path.Combine(folder, "pic (3).jpg");
        File.Copy(source, third);
        File.SetLastWriteTimeUtc(third, lastWrite.AddSeconds(1.5)); // FAT and exFAT keep 2 s

        var result = Copier.CopyUnique(source, folder, fx.Out);
        Assert.Equal(CopyStatus.AlreadyThere, result.Status);
        Assert.Equal(third, result.Destination);

        File.SetLastWriteTimeUtc(third, lastWrite.AddSeconds(5)); // too far apart: a different file
        result = Copier.CopyUnique(source, folder, fx.Out);
        Assert.Equal(CopyStatus.Copied, result.Status);
        Assert.Equal(Path.Combine(folder, "pic (4).jpg"), result.Destination);
    }

    [Fact]
    public async Task Cancelling_during_the_copy_still_writes_the_lists()
    {
        using var fx = Fixture.Family();
        using var host = new FakeHost();
        Assert.Equal(0, (await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache)).Code);
        using var cts = new CancellationTokenSource();
        var writer = new TriggerWriter("contain someone you named", cts.Cancel);

        var code = await Cli.RunAsync(["match", "--cache", fx.Cache, "--people", fx.People, "--out", fx.Out, "--mode", "copy",
            "--host-url", host.Url, "--no-token-file", "--no-start"], writer, cts.Token, Harness.Fast);

        Assert.Equal(ExitCodes.Interrupted, code);
        Assert.Equal(7, Harness.ReadCsv(Harness.CsvFiles(fx.Out, "matches")[0]).Count);
        Assert.Single(Harness.CsvFiles(fx.Out, "copy-log"));
        Assert.Contains("Stopped while copying", writer.ToString());
    }

    // ---- reference quality ------------------------------------------------------------------------------------------

    [Fact]
    public async Task Weak_references_are_ignored_unless_they_are_all_a_person_has()
    {
        using var fx = Fixture.Family();
        fx.AddPhoto("people/Mum/weak.jpg", "PF:Mum@0.1;");
        fx.AddPhoto("people/Zed/only-weak.jpg", "PF:Zed@0.1;");
        using var host = new FakeHost();
        Assert.Equal(0, (await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache)).Code);

        var (code, text) = await Harness.RunHostAsync(host, "match", "--cache", fx.Cache, "--people", fx.People, "--out", fx.Out);

        Assert.Equal(0, code);
        Assert.Contains("WARNING Mum: the face in weak.jpg", text);
        Assert.Contains("no reference reaches the minimum quality", text);
        var summary = File.ReadAllText(Path.Combine(fx.Out, "summary.txt"));
        Assert.Contains("Mum: 4 photos (3 reference faces)", summary);
        Assert.Contains("Zed: 0 photos (1 reference faces)", summary);

        // with a lower minimum the weak photo counts again
        var other = Path.Combine(fx.Root, "out2");
        (code, _) = await Harness.RunHostAsync(host, "match", "--cache", fx.Cache, "--people", fx.People, "--out", other, "--min-quality", "0.05");
        Assert.Equal(0, code);
        Assert.Contains("(4 reference faces)", File.ReadAllText(Path.Combine(other, "summary.txt")));
    }

    // ---- reading, cloud files, odd names ----------------------------------------------------------------------------

    [Fact]
    public async Task A_read_error_while_uploading_is_read_failed_and_is_not_retried()
    {
        using var fx = new Fixture();
        var path = fx.AddPhoto("photos/a.jpg", "PF:Mum;");
        var handler = new ReadingHandler();
        var options = new HostAnalyserOptions
        {
            BackoffStep = TimeSpan.FromMilliseconds(1),
            Delay = (_, ct) => Task.Delay(1, ct),
            OpenSource = p => new FailingStream(File.OpenRead(p), 100),
        };
        using var analyser = new HostFaceAnalyser(new Uri("http://127.0.0.1:1/"), () => "t", options, handler);

        var outcome = await analyser.AnalyseAsync(new ScanItem(path, 25_000, 1), CancellationToken.None);

        Assert.Equal("read_failed", outcome.Error);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task Online_only_cloud_files_are_counted_and_never_read()
    {
        using var fx = new Fixture();
        fx.AddPhoto("photos/local.jpg", "PF:Mum;");
        var cloud = fx.AddPhoto("photos/cloud.jpg", "PF:Dad;");
        File.SetAttributes(cloud, File.GetAttributes(cloud) | FileAttributes.Offline);
        using var host = new FakeHost();

        var (code, text) = await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache);

        Assert.Equal(0, code);
        Assert.Contains("1 online-only cloud files", text);
        Assert.Equal(1, host.UploadCalls);
        using var cache = FaceCache.Open(fx.Cache, forWrite: false);
        Assert.Single(cache.Files);

        var result = Copier.CopyUnique(cloud, Path.Combine(fx.Out, "Dad"), fx.Out);
        Assert.Equal(CopyStatus.Skipped, result.Status);
        Assert.Contains("online-only", result.Message);
    }

    [Fact]
    public async Task A_file_name_with_an_unpaired_surrogate_is_skipped_and_reported_without_stalling_or_corrupting_the_cache()
    {
        using var fx = new Fixture();
        fx.AddPhoto("photos/fine.jpg", "PF:Mum;");
        var odd = Path.Combine(fx.Photos, "odd\uD800name.jpg");
        try
        {
            File.WriteAllBytes(odd, FakeHost.MakePicture("PF:Dad;", "odd"));
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            Assert.Skip("This file system cannot create a name with an unpaired surrogate: " + ex.GetType().Name);
        }

        using var host = new FakeHost();
        var (code, text) = await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache);

        Assert.Equal(0, code);
        Assert.Contains("1 with invalid names", text);
        Assert.Equal(1, host.UploadCalls);
        var failures = File.ReadAllText(Harness.CsvFiles(fx.Cache, "failures")[0]);
        Assert.Contains("invalid_name", failures);
        Assert.Contains("odd\\uD800name.jpg", failures);
        using var cache = FaceCache.Open(fx.Cache, forWrite: false);
        Assert.Equal(0, cache.BadLines);
        Assert.Single(cache.Files);

        // the same on the next run: consistent, nothing stalls, nothing is analysed
        (code, text) = await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache);
        Assert.Equal(0, code);
        Assert.Equal(1, host.UploadCalls);
        Assert.Contains("not valid text", text);
    }

    // ---- stop, cache, small things ----------------------------------------------------------------------------------

    [Fact]
    public async Task The_first_Ctrl_C_lets_running_requests_finish_and_stores_their_results()
    {
        using var fx = new Fixture();
        for (var i = 0; i < 40; i++)
        {
            fx.AddPhoto($"photos/p{i:D2}.jpg", "PF:Mum;");
        }

        using var host = new FakeHost { AnalyseDelayMs = 80 };
        using var cts = new CancellationTokenSource();
        host.OnAnalyse = n =>
        {
            if (n == 6)
            {
                cts.Cancel();
            }
        };

        var (code, _) = await Harness.RunHostAsync(host, cts.Token, "index", "--photos", fx.Photos, "--cache", fx.Cache);

        Assert.Equal(ExitCodes.Interrupted, code);
        using var cache = FaceCache.Open(fx.Cache, forWrite: false);
        Assert.InRange(cache.Files.Count, 6, 39);
        Assert.Equal(host.CompletedAnalyses, cache.Files.Count); // nothing the Host answered was thrown away
        Assert.Equal(0, host.OpenUploads);
    }

    [Fact]
    public void The_cache_skips_a_line_with_null_fields_and_goes_on()
    {
        using var fx = new Fixture();
        Directory.CreateDirectory(fx.Cache);
        File.WriteAllText(Path.Combine(fx.Cache, "segment-000001.jsonl"),
            "{\"p\":\"C:\\\\a.jpg\",\"s\":1,\"f\":[null]}\n" +
            "{\"p\":\"C:\\\\b.jpg\",\"s\":1,\"f\":[{\"b\":null,\"e\":null}]}\n" +
            "{\"p\":\"C:\\\\c.jpg\",\"s\":1,\"m\":2,\"e\":\"decode_failed\"}\n" +
            "{\"k\":\"root\",\"r\":null}\n");

        using var cache = FaceCache.Open(fx.Cache, forWrite: true);

        Assert.Equal(3, cache.BadLines);
        Assert.Single(cache.Files);
    }

    [Fact]
    public void Only_temporary_files_can_be_given_a_time()
    {
        using var fx = new Fixture();
        var path = fx.AddPhoto("photos/a.jpg", "PF:Mum;");
        var before = File.GetLastWriteTimeUtc(path);

        Assert.Throws<InvalidOperationException>(() => SafeFiles.SetLastWrite(path, DateTime.UtcNow));

        Assert.Equal(before, File.GetLastWriteTimeUtc(path));
    }

    [Fact]
    public void A_csv_cell_that_looks_like_a_formula_is_defused()
    {
        Assert.Equal("'=1+1", Csv.Field("=1+1"));
        Assert.Equal("'+cmd", Csv.Field("+cmd"));
        Assert.Equal("'-1+1", Csv.Field("-1+1"));
        Assert.Equal("'@sum", Csv.Field("@sum"));
        Assert.Equal("'\tx", Csv.Field("\tx"));
        Assert.Equal("-0.25", Csv.Field("-0.25")); // a plain number stays a number
        Assert.Equal("\"a,b\"", Csv.Field("a,b"));
    }

    [Fact]
    public async Task A_host_address_outside_this_pc_is_refused_before_any_request()
    {
        using var host = new FakeHost();
        using var fx = new Fixture();
        fx.AddPhoto("photos/a.jpg", "PF:Mum;");
        var old = Environment.GetEnvironmentVariable(ApiInfo.UrlOverrideEnvironmentVariable);
        Environment.SetEnvironmentVariable(ApiInfo.UrlOverrideEnvironmentVariable, "http://192.0.2.7:41870");
        try
        {
            var (code, text) = await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache);

            Assert.Equal(ExitCodes.Usage, code);
            Assert.Contains("does not point to this PC", text);
            Assert.Equal(0, host.UploadCalls);
            Assert.Equal(0, host.AuthRequests);
        }
        finally
        {
            Environment.SetEnvironmentVariable(ApiInfo.UrlOverrideEnvironmentVariable, old);
        }
    }

    // ---- helpers ------------------------------------------------------------------------------------------------------

    private static void MakeJunction(string link, string target)
    {
        var info = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var process = Process.Start(info)!;
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    private sealed class TriggerWriter(string marker, Action trigger) : StringWriter
    {
        public override Task WriteLineAsync(string? value)
        {
            if (value is not null && value.Contains(marker, StringComparison.Ordinal))
            {
                trigger();
            }

            return base.WriteLineAsync(value);
        }
    }

    private sealed class ReadingHandler : HttpMessageHandler
    {
        public int Calls;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            try
            {
                if (request.Content is not null)
                {
                    await request.Content.ReadAsByteArrayAsync(cancellationToken);
                }
            }
            catch (IOException ex)
            {
                throw new HttpRequestException("Error while copying content to a stream.", ex); // as the real handler reports it
            }

            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        }
    }

    private sealed class FailingStream(Stream inner, int failAfter) : Stream
    {
        private long _read;

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => inner.Length;

        public override long Position
        {
            get => inner.Position;
            set => inner.Position = value;
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            if (_read >= failAfter)
            {
                throw new IOException("The disk reported an error.");
            }

            var n = inner.Read(buffer[..Math.Min(buffer.Length, (int)(failAfter - _read) + 1)]);
            _read += n;
            return n;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Read(buffer.Span));

        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
