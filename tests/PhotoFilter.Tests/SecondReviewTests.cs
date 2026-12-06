using System.Diagnostics;
using System.Net;
using Portal.AiHost.Contracts;

namespace PhotoFilter.Tests;

/// <summary>Tests for the second independent review.</summary>
public class SecondReviewTests
{
    // ---- face models: references, stale records, model mismatch -----------------------------------------------------

    [Fact]
    public async Task Match_analyses_the_references_again_when_their_model_is_not_the_one_of_the_photos()
    {
        using var fx = Fixture.Family();
        using var host = new FakeHost();
        Assert.Equal(0, (await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache)).Code);

        // The Host now only has another face model: the references are made with it, the photos still have the old one.
        host.FaceModelId = "other-face";
        var (code, text) = await Harness.RunHostAsync(host, "match", "--cache", fx.Cache, "--people", fx.People, "--out", Path.Combine(fx.Root, "out1"));
        Assert.Equal(0, code);
        Assert.Contains("several face models", text);
        Assert.Empty(Harness.ReadCsv(Harness.CsvFiles(Path.Combine(fx.Root, "out1"), "matches")[0]));

        // The Host has the photos' model again: the references of the other model are stale and are made again with it.
        host.ExtraFaceModels.Add(("sface-2021dec", "1"));
        var before = host.AnalyseCalls;
        (code, text) = await Harness.RunHostAsync(host, "match", "--cache", fx.Cache, "--people", fx.People, "--out", Path.Combine(fx.Root, "out2"));

        Assert.Equal(0, code);
        Assert.Equal(6, host.AnalyseCalls - before); // the 6 reference photos, nothing else
        Assert.DoesNotContain("several face models", text);
        Assert.Equal(7, Harness.ReadCsv(Harness.CsvFiles(Path.Combine(fx.Root, "out2"), "matches")[0]).Count);
        using var cache = FaceCache.Open(fx.Cache, forWrite: false);
        Assert.All(cache.Files.Where(f => f.Error is null), f => Assert.Equal("sface-2021dec|1", ModelKeys.Key(f.Model)));
    }

    [Fact]
    public async Task A_host_that_answers_with_another_model_than_it_listed_stops_the_run_and_stores_nothing()
    {
        using var fx = Fixture.Family();
        using var host = new FakeHost { AnswerWithVersion = "9" };

        var (code, text) = await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache);

        Assert.Equal(ExitCodes.RunFailed, code);
        Assert.Contains("different face model", text);
        Assert.True(host.AnalyseCalls <= 4, "the run must not go on through all the pictures");
        using var cache = FaceCache.Open(fx.Cache, forWrite: false);
        Assert.DoesNotContain(cache.Files, f => f.Error is not null);
        Assert.DoesNotContain(cache.Files, f => f.Faces.Count > 0);
    }

    [Fact]
    public async Task When_analysing_a_stale_picture_again_fails_the_old_result_is_kept()
    {
        using var fx = Fixture.Family();
        using var host = new FakeHost();
        Assert.Equal(0, (await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache)).Code);
        int good;
        using (var cache = FaceCache.Open(fx.Cache, forWrite: false))
        {
            good = cache.Files.Count(f => f.Error is null);
        }

        host.FaceModelVersion = "2";
        host.AlwaysError = ErrorCodes.DecodeFailed; // every picture now fails to analyse
        var (code, text) = await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache);

        Assert.Equal(0, code);
        Assert.Contains("could not be analysed", text);
        using (var cache = FaceCache.Open(fx.Cache, forWrite: false))
        {
            Assert.Equal(good, cache.Files.Count(f => f.Error is null));
            Assert.All(cache.Files.Where(f => f.Error is null), f => Assert.Equal("sface-2021dec|1", ModelKeys.Key(f.Model)));
            Assert.Contains(cache.Files, f => f.Faces.Count > 0);
        }

        var failures = string.Concat(Directory.GetFiles(fx.Cache, "failures*.csv").Select(File.ReadAllText));
        Assert.Contains("earlier result of the other face model was kept", failures);
    }

    // ---- copying: no repeated directory scans, content, links, temporary files ---------------------------------------

    [Fact]
    public void A_destination_folder_is_listed_once_and_thousands_of_copies_into_it_stay_fast()
    {
        using var fx = new Fixture();
        var mum = Path.Combine(fx.Out, "Mum");
        Directory.CreateDirectory(mum);
        for (var i = 0; i < 20_000; i++)
        {
            File.WriteAllBytes(Path.Combine(mum, $"img_{i:D5}.jpg"), [1]);
        }

        // 300 photos whose names collide with the files that are there
        var sources = new List<string>();
        for (var i = 0; i < 300; i++)
        {
            sources.Add(fx.AddPhoto($"src/img_{i:D5}.jpg", "PF:Mum;", size: 2_000));
        }

        using var copier = new Copier(fx.Out);
        var clock = Stopwatch.StartNew();
        foreach (var source in sources)
        {
            Assert.Equal(CopyStatus.Copied, copier.Copy(source, mum).Status);
        }

        Assert.Equal(1, copier.FoldersListed);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(30), $"300 copies took {clock.Elapsed}");
        Assert.Equal(20_300, Directory.GetFiles(mum).Length);
    }

    [Fact]
    public void Many_different_photos_with_the_same_name_get_their_own_numbered_names_without_scanning_for_each_one()
    {
        using var fx = new Fixture();
        var mum = Path.Combine(fx.Out, "Mum");
        using var copier = new Copier(fx.Out);
        var clock = Stopwatch.StartNew();
        const int count = 1_200;
        for (var i = 0; i < count; i++)
        {
            var source = fx.AddPhoto($"src/{i}/IMG_0001.jpg", "PF:Mum;", size: 2_000); // the same size and time, different content
            var result = copier.Copy(source, mum);
            Assert.Equal(CopyStatus.Copied, result.Status);
        }

        Assert.Equal(1, copier.FoldersListed);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(60), $"{count} copies took {clock.Elapsed}");
        var names = Directory.GetFiles(mum).Select(f => Path.GetFileName(f)!).ToList();
        Assert.Equal(count, names.Count);
        Assert.Contains("IMG_0001.jpg", names);
        Assert.Contains($"IMG_0001 ({count}).jpg", names);
    }

    [Fact]
    public void A_file_with_the_same_size_and_time_but_other_content_is_not_an_earlier_copy()
    {
        using var fx = new Fixture();
        var source = fx.AddPhoto("src/pic.jpg", "PF:Mum;", size: 3_000);
        var lastWrite = File.GetLastWriteTimeUtc(source);
        var folder = Path.Combine(fx.Out, "Mum");
        Directory.CreateDirectory(folder);

        // same name, same size, same time: another photo
        var other = Path.Combine(folder, "pic.jpg");
        File.WriteAllBytes(other, FakeHost.MakePicture("PF:Dad;", "something else", 3_000));
        File.SetLastWriteTimeUtc(other, lastWrite);
        // same name and time but another size
        var longer = Path.Combine(folder, "pic (2).jpg");
        File.WriteAllBytes(longer, FakeHost.MakePicture("PF:Dad;", "longer", 3_001));
        File.SetLastWriteTimeUtc(longer, lastWrite);

        var result = Copier.CopyUnique(source, folder, fx.Out);
        Assert.Equal(CopyStatus.Copied, result.Status);
        Assert.Equal(Path.Combine(folder, "pic (3).jpg"), result.Destination);
        Assert.Equal(File.ReadAllBytes(source), File.ReadAllBytes(result.Destination!));
        Assert.NotEqual(File.ReadAllBytes(source), File.ReadAllBytes(other)); // the other photo was left alone

        // and the real copy is recognised from then on
        var again = Copier.CopyUnique(source, folder, fx.Out);
        Assert.Equal(CopyStatus.AlreadyThere, again.Status);
        Assert.Equal(result.Destination, again.Destination);
    }

    [Fact]
    public void Only_junctions_and_symbolic_links_count_as_links_not_cloud_folders()
    {
        Assert.False(Copier.IsLink(FileAttributes.Directory | FileAttributes.ReparsePoint, null)); // a cloud folder
        Assert.True(Copier.IsLink(FileAttributes.Directory | FileAttributes.ReparsePoint, @"C:\somewhere"));
        Assert.False(Copier.IsLink(FileAttributes.Directory, null));
    }

    [Fact]
    public void A_cloud_style_reparse_folder_in_the_output_does_not_stop_the_copies()
    {
        using var fx = new Fixture();
        var source = fx.AddPhoto("src/pic.jpg", "PF:Mum;");
        var mum = Path.Combine(fx.Out, "Mum");
        Directory.CreateDirectory(mum);
        var normal = Copier.Inspect;
        Copier.Inspect = info => string.Equals(info.Name, "Mum", StringComparison.Ordinal)
            ? (FileAttributes.Directory | FileAttributes.ReparsePoint, null)
            : normal(info);
        try
        {
            var result = Copier.CopyUnique(source, mum, fx.Out);

            Assert.Equal(CopyStatus.Copied, result.Status);
            Assert.True(File.Exists(Path.Combine(mum, "pic.jpg")));
        }
        finally
        {
            Copier.Inspect = normal;
        }
    }

    [Fact]
    public void A_junction_in_the_output_is_still_refused_and_the_message_says_why()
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
            Assert.Contains("junction or symbolic link to", result.Message);
            Assert.Contains(mum, result.Message);
            Assert.Contains("elsewhere", result.Message);
            Assert.Empty(Directory.GetFileSystemEntries(elsewhere));
        }
        finally
        {
            Directory.Delete(mum);
        }
    }

    [Fact]
    public void Temporary_files_a_crashed_run_left_are_removed_by_the_next_copy_run_and_nothing_else()
    {
        using var fx = new Fixture();
        var mum = Path.Combine(fx.Out, "Mum");
        Directory.CreateDirectory(mum);
        var old = Path.Combine(mum, ".pf-tmp-aaaa.tmp");
        var young = Path.Combine(mum, ".pf-tmp-bbbb.tmp");
        var unlisted = Path.Combine(mum, ".pf-tmp-cccc.tmp");
        var precious = Path.Combine(mum, "precious.jpg");
        var outside = Path.Combine(fx.Root, ".pf-tmp-outside.tmp");
        foreach (var file in new[] { old, young, unlisted, precious, outside })
        {
            File.WriteAllText(file, "x");
        }

        foreach (var file in new[] { old, unlisted, precious, outside })
        {
            File.SetCreationTimeUtc(file, DateTime.UtcNow.AddHours(-3));
        }

        var manifest = Path.Combine(fx.Out, SafeFiles.ManifestPrefix + "1.txt");
        File.WriteAllLines(manifest, [@"Mum\.pf-tmp-aaaa.tmp", @"Mum\.pf-tmp-bbbb.tmp", @"Mum\precious.jpg", @"..\.pf-tmp-outside.tmp"]);

        using (var copier = new Copier(fx.Out))
        {
            Assert.Equal(1, copier.StaleTempsRemoved);
        }

        Assert.False(File.Exists(old));
        Assert.True(File.Exists(young)); // younger than an hour: it may belong to a run that is still going
        Assert.True(File.Exists(unlisted)); // not in a manifest, so not ours to judge
        Assert.True(File.Exists(precious)); // listed, but not a temporary file name
        Assert.True(File.Exists(outside)); // listed, but outside the output folder
        Assert.True(File.Exists(manifest)); // something is still listed in it
    }

    [Fact]
    public void A_killed_copy_run_leaves_a_manifest_that_the_next_run_uses_to_clean_up()
    {
        using var fx = new Fixture();
        var mum = Path.Combine(fx.Out, "Mum");
        Directory.CreateDirectory(mum);
        var temp = SafeFiles.NewTempPath(mum);
        string manifestPath;
        using (var manifest = new TempManifest(fx.Out))
        {
            manifest.Record(temp);
            using (SafeFiles.CreateTemp(temp))
            {
            }

            // the process dies here: the temporary file is never resolved
        }

        manifestPath = Directory.GetFiles(fx.Out, SafeFiles.ManifestPrefix + "*").Single();
        Assert.True(File.Exists(temp));
        File.SetCreationTimeUtc(temp, DateTime.UtcNow.AddHours(-2));
        File.SetLastWriteTimeUtc(manifestPath, DateTime.UtcNow.AddHours(-2));

        using (var copier = new Copier(fx.Out))
        {
            Assert.Equal(1, copier.StaleTempsRemoved);
        }

        Assert.False(File.Exists(temp));
        Assert.False(File.Exists(manifestPath));
    }

    [Fact]
    public void A_finished_copy_run_leaves_no_temporary_file_and_no_manifest()
    {
        using var fx = new Fixture();
        var source = fx.AddPhoto("src/pic.jpg", "PF:Mum;");
        using (var copier = new Copier(fx.Out))
        {
            Assert.Equal(CopyStatus.Copied, copier.Copy(source, Path.Combine(fx.Out, "Mum")).Status);
            Assert.Equal(CopyStatus.AlreadyThere, copier.Copy(source, Path.Combine(fx.Out, "Mum")).Status);
        }

        Assert.Empty(Directory.GetFiles(fx.Out, SafeFiles.TempPrefix + "*", SearchOption.AllDirectories));
        Assert.Single(Directory.GetFiles(fx.Out, "*", SearchOption.AllDirectories));
    }

    // ---- real paths: failing closed, shares of this PC, the cache lock ----------------------------------------------

    [Fact]
    public void A_folder_whose_real_location_cannot_be_found_is_refused()
    {
        using var fx = new Fixture();
        var old = PathGuard.FinalPathResolver;
        PathGuard.FinalPathResolver = _ => null;
        try
        {
            var ex = Assert.Throws<UsageException>(() => PathGuard.Real(fx.Photos));
            Assert.Contains("cannot work out where this folder really is", ex.Message);
            Assert.Throws<UsageException>(() => PathGuard.Real(Path.Combine(fx.Photos, "not", "yet", "there")));
            Assert.Throws<UsageException>(() => PathGuard.RequireSafeResultFolder("output", fx.Out, [fx.Photos]));
        }
        finally
        {
            PathGuard.FinalPathResolver = old;
        }
    }

    [Fact]
    public void Network_paths_to_this_pc_are_traced_back_by_name_address_and_share_and_other_servers_are_left_alone()
    {
        using var fx = new Fixture();
        var shared = Path.Combine(fx.Root, "shared");
        Directory.CreateDirectory(Path.Combine(shared, "photos"));
        var old = PathGuard.Machine;
        PathGuard.Machine = new LocalMachine(
            ["thispc", "thispc.corp.example"],
            [IPAddress.Parse("192.168.1.50"), IPAddress.Parse("fe80::1%5")],
            share => share.Equals("data", StringComparison.OrdinalIgnoreCase) ? shared : null);
        try
        {
            var expected = PathGuard.Real(Path.Combine(shared, "photos", "found"));
            foreach (var spelling in new[]
            {
                @"\\192.168.1.50\data\photos\found",
                @"\\THISPC\Data\photos\found",
                @"\\thispc.corp.example\data\photos\found",
                @"\\fe80--1.ipv6-literal.net\data\photos\found",
                @"\\?\UNC\192.168.1.50\data\photos\found",
            })
            {
                Assert.Equal(expected, PathGuard.Real(spelling), ignoreCase: true);
                Assert.Throws<UsageException>(() =>
                    PathGuard.RequireSafeResultFolder("output", spelling, [Path.Combine(shared, "photos")]));
            }

            Assert.Equal(@"C:\Users\x", PathGuard.MapLocalShare(@"\\127.0.0.2\c$\Users\x"));
            Assert.Equal(@"D:\", PathGuard.MapLocalShare(@"\\192.168.1.50\D$"));
            Assert.Equal(@"\\192.168.1.51\data\x", PathGuard.MapLocalShare(@"\\192.168.1.51\data\x")); // another PC
            Assert.Equal(@"\\otherserver\share\x", PathGuard.MapLocalShare(@"\\otherserver\share\x"));
            var unknown = Assert.Throws<UsageException>(() => PathGuard.MapLocalShare(@"\\thispc\mystery\x"));
            Assert.Contains("network share on this PC", unknown.Message);
        }
        finally
        {
            PathGuard.Machine = old;
        }
    }

    [Fact]
    public void The_real_pc_knows_itself_by_loopback_and_by_its_own_name()
    {
        var machine = LocalMachine.Detect();

        Assert.True(machine.IsThisPc("localhost"));
        Assert.True(machine.IsThisPc("127.0.0.1"));
        Assert.True(machine.IsThisPc("127.1.2.3"));
        Assert.True(machine.IsThisPc("[::1]"));
        Assert.True(machine.IsThisPc(Environment.MachineName.ToLowerInvariant()));
        Assert.False(machine.IsThisPc("192.0.2.7"));
    }

    [Fact]
    public void The_cache_lock_belongs_to_the_real_folder_so_a_junction_does_not_give_a_second_writer()
    {
        using var fx = new Fixture();
        Directory.CreateDirectory(fx.Cache);
        var link = Path.Combine(fx.Root, "cache-link");
        MakeJunction(link, fx.Cache);
        try
        {
            using var first = FaceCache.Open(fx.Cache, forWrite: true);

            var ex = Assert.Throws<UsageException>(() => FaceCache.Open(link, forWrite: true));
            Assert.Contains("Another photofilter run", ex.Message);
        }
        finally
        {
            Directory.Delete(link);
        }
    }

    // ---- stopping ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task When_the_grace_runs_out_requests_are_cancelled_and_their_uploads_are_deleted()
    {
        using var fx = new Fixture();
        for (var i = 0; i < 12; i++)
        {
            fx.AddPhoto($"photos/p{i:D2}.jpg", "PF:Mum;");
        }

        using var host = new FakeHost { AnalyseDelayMs = 8_000 };
        using var analyser = new HostFaceAnalyser(new Uri(host.Url), () => FakeHost.Token, Harness.Fast);
        await analyser.ResolveModelAsync(null, null, CancellationToken.None);
        var scan = Scanner.Scan([fx.Photos], 0, long.MaxValue, CancellationToken.None);
        using var cache = FaceCache.Open(fx.Cache, forWrite: true);
        using var cts = new CancellationTokenSource();
        host.OnAnalyse = n =>
        {
            if (n == 1)
            {
                cts.Cancel();
            }
        };

        var clock = Stopwatch.StartNew();
        var summary = await Indexer.RunAsync(scan.Items, cache, _ => Task.FromResult<IFaceAnalyser>(analyser), TextWriter.Null, cts.Token,
            new IndexOptions { Concurrency = 3, StopGrace = TimeSpan.FromMilliseconds(300), RecordRun = false, CheckModel = true });
        clock.Stop();

        Assert.True(summary.Cancelled);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"took {clock.Elapsed}"); // the Host would have needed 8 s
        Assert.Empty(cache.Files);
        Assert.InRange(host.UploadCalls, 1, 3); // nothing new was uploaded after the stop
        var wait = Stopwatch.StartNew();
        while (host.OpenUploads > 0 && wait.Elapsed < TimeSpan.FromSeconds(5))
        {
            await Task.Delay(50);
        }

        Assert.Equal(0, host.OpenUploads);
        Assert.Equal(host.UploadCalls, host.DeleteCalls);
    }

    [Fact]
    public async Task After_Ctrl_C_a_retry_of_a_failed_request_is_not_started()
    {
        using var fx = new Fixture();
        fx.AddPhoto("photos/one.jpg", "PF:Mum;FLAKY"); // the Host fails the first try with a retryable error
        using var host = new FakeHost();
        using var analyser = new HostFaceAnalyser(new Uri(host.Url), () => FakeHost.Token, Harness.Fast);
        await analyser.ResolveModelAsync(null, null, CancellationToken.None);
        var scan = Scanner.Scan([fx.Photos], 0, long.MaxValue, CancellationToken.None);
        using var cache = FaceCache.Open(fx.Cache, forWrite: true);
        using var cts = new CancellationTokenSource();
        host.OnAnalyse = n =>
        {
            if (n == 1)
            {
                cts.Cancel();
            }
        };

        var summary = await Indexer.RunAsync(scan.Items, cache, _ => Task.FromResult<IFaceAnalyser>(analyser), TextWriter.Null, cts.Token,
            new IndexOptions { Concurrency = 1, RecordRun = false, CheckModel = true });

        Assert.True(summary.Cancelled);
        Assert.Equal(1, host.UploadCalls);
        Assert.Empty(cache.Files); // not recorded as failed: it is simply tried again next run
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
}
