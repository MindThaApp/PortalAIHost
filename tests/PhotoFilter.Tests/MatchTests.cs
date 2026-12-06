namespace PhotoFilter.Tests;

public class MatchTests
{
    private static async Task<(Fixture Fx, FakeHost Host)> IndexedFamilyAsync()
    {
        var fx = Fixture.Family();
        var host = new FakeHost();
        var (code, _) = await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache);
        Assert.Equal(0, code);
        return (fx, host);
    }

    [Fact]
    public async Task List_mode_writes_the_csv_files_and_copies_nothing()
    {
        var (fx, host) = await IndexedFamilyAsync();
        using (fx)
        using (host)
        {
            var (code, text) = await Harness.RunHostAsync(host, "match", "--cache", fx.Cache, "--people", fx.People, "--out", fx.Out);

            Assert.Equal(0, code);
            Assert.Contains("has 2 faces; using the largest one", text);
            Assert.Contains("6 of 8 photos with faces", text);

            var rows = Harness.ReadCsv(Harness.CsvFiles(fx.Out, "matches")[0]);
            var pairs = rows.Select(r => Path.GetFileName(r[0]) + ":" + r[1]).Order().ToList();
            Assert.Equal(["d1.jpg:Dad", "m1.jpg:Mum", "m1.jpg:Mum", "m2.jpg:Mum", "md.jpg:Dad", "md.jpg:Mum", "s1.png:Sara"], pairs);
            Assert.All(rows, r => Assert.InRange(double.Parse(r[2], System.Globalization.CultureInfo.InvariantCulture), 0.5, 1.0));

            Assert.Single(Harness.CsvFiles(fx.Out, "unknown-faces"));
            Assert.True(File.Exists(Path.Combine(fx.Out, "summary.txt")));
            Assert.Empty(Directory.GetDirectories(fx.Out)); // list mode copies nothing
        }
    }

    [Fact]
    public async Task Copy_mode_copies_every_match_under_unique_names_and_a_rerun_adds_nothing()
    {
        var (fx, host) = await IndexedFamilyAsync();
        using (fx)
        using (host)
        {
            var before = Fixture.Snapshot(fx.Photos);
            var (code, text) = await Harness.RunHostAsync(host, "match", "--cache", fx.Cache, "--people", fx.People, "--out", fx.Out, "--mode", "copy");

            Assert.Equal(0, code);
            Assert.Contains("Copied 7 photos", text);
            Assert.Equal(["m1 (2).jpg", "m1.jpg", "m2.jpg", "md.jpg"], Names(Path.Combine(fx.Out, "Mum")));
            Assert.Equal(["d1.jpg", "md.jpg"], Names(Path.Combine(fx.Out, "Dad")));
            Assert.Equal(["s1.png"], Names(Path.Combine(fx.Out, "Sara")));

            // size and last-write time follow the original
            var copy = new FileInfo(Path.Combine(fx.Out, "Mum", "m2.jpg"));
            var original = new FileInfo(Path.Combine(fx.Photos, "a", "m2.jpg"));
            Assert.Equal(original.Length, copy.Length);
            Assert.Equal(original.LastWriteTimeUtc, copy.LastWriteTimeUtc);
            Assert.Equal(File.ReadAllBytes(original.FullName), File.ReadAllBytes(copy.FullName));
            Assert.Empty(Directory.GetFiles(fx.Out, SafeFiles.TempPrefix + "*", SearchOption.AllDirectories));

            // running it again adds no duplicates and never replaces a file
            (code, text) = await Harness.RunHostAsync(host, "match", "--cache", fx.Cache, "--people", fx.People, "--out", fx.Out, "--mode", "copy");
            Assert.Equal(0, code);
            Assert.Contains("Copied 0 photos (7 were already there", text);
            Assert.Equal(4, Names(Path.Combine(fx.Out, "Mum")).Length);

            Assert.Equal(before, Fixture.Snapshot(fx.Photos));
        }
    }

    [Fact]
    public async Task A_very_high_threshold_finds_nobody()
    {
        var (fx, host) = await IndexedFamilyAsync();
        using (fx)
        using (host)
        {
            var (code, text) = await Harness.RunHostAsync(host, "match", "--cache", fx.Cache, "--people", fx.People, "--out", fx.Out, "--threshold", "0.9999");

            Assert.Equal(0, code);
            Assert.Contains("0 of 8 photos", text);
            Assert.Empty(Harness.ReadCsv(Harness.CsvFiles(fx.Out, "matches")[0]));
        }
    }

    [Fact]
    public async Task The_minimum_quality_hides_poor_faces()
    {
        var (fx, host) = await IndexedFamilyAsync();
        using (fx)
        using (host)
        {
            // the fake host reports quality 0.9 for every face
            var (code, text) = await Harness.RunHostAsync(host, "match", "--cache", fx.Cache, "--people", fx.People, "--out", fx.Out, "--min-quality", "0.95");

            Assert.Equal(0, code);
            Assert.Contains("0 of 8 photos", text);
        }
    }

    [Fact]
    public async Task A_reference_without_a_face_is_reported_and_the_others_still_work()
    {
        var (fx, host) = await IndexedFamilyAsync();
        using (fx)
        using (host)
        {
            fx.AddPhoto("people/Ghost/nobody.jpg", "no face");

            var (code, text) = await Harness.RunHostAsync(host, "match", "--cache", fx.Cache, "--people", fx.People, "--out", fx.Out);

            Assert.Equal(0, code);
            Assert.Contains("no face found in nobody.jpg", text);
            Assert.Contains("Ghost has no usable reference face", text);
            Assert.Equal(7, Harness.ReadCsv(Harness.CsvFiles(fx.Out, "matches")[0]).Count);
        }
    }

    [Fact]
    public async Task An_output_folder_inside_the_photos_is_refused_and_not_created()
    {
        var (fx, host) = await IndexedFamilyAsync();
        using (fx)
        using (host)
        {
            var inside = Path.Combine(fx.Photos, "found");
            var (code, text) = await Harness.RunHostAsync(host, "match", "--cache", fx.Cache, "--people", fx.People, "--out", inside, "--mode", "copy");

            Assert.Equal(ExitCodes.Usage, code);
            Assert.Contains("must not be inside the photos folder", text);
            Assert.False(Directory.Exists(inside));

            (code, text) = await Harness.RunHostAsync(host, "cluster", "--cache", fx.Cache, "--out", Path.Combine(fx.Photos, "found"));
            Assert.Equal(ExitCodes.Usage, code);
            Assert.False(Directory.Exists(inside));
        }
    }

    [Fact]
    public async Task An_output_folder_that_holds_the_photos_is_refused()
    {
        var (fx, host) = await IndexedFamilyAsync();
        using (fx)
        using (host)
        {
            var (code, text) = await Harness.RunHostAsync(host, "match", "--cache", fx.Cache, "--people", fx.People, "--out", fx.Root);

            Assert.Equal(ExitCodes.Usage, code);
            Assert.Contains("must not contain the photos folder", text);
        }
    }

    [Fact]
    public void The_developer_root_and_drive_roots_are_refused()
    {
        Assert.Throws<UsageException>(() => PathGuard.RequireSafeResultFolder("output", @"C:\Dev", []));
        Assert.Throws<UsageException>(() => PathGuard.RequireSafeResultFolder("output", @"c:\dev\", []));
        Assert.Throws<UsageException>(() => PathGuard.RequireSafeResultFolder("output", @"C:\dev\family-out", []));
        Assert.Throws<UsageException>(() => PathGuard.RequireSafeResultFolder("output", @"C:\", []));
        PathGuard.RequireSafeResultFolder("output", @"C:\Dev\Projects\Photos\out", [@"D:\Recovered"]);
        PathGuard.RequireSafeResultFolder("output", @"E:\Family", [@"D:\Recovered"]);
        Assert.Throws<UsageException>(() => PathGuard.RequireSafeResultFolder("output", @"D:\Recovered\Found", [@"D:\recovered"]));
        Assert.Throws<UsageException>(() => PathGuard.RequireSafeResultFolder("output", @"D:\Recovered", [@"D:\Recovered\Sub"]));
    }

    private static string[] Names(string folder) =>
        [.. Directory.GetFiles(folder).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)];
}
