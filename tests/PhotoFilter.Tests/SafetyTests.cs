using System.Text;
using System.Text.RegularExpressions;

namespace PhotoFilter.Tests;

public class SafetyTests
{
    [Fact]
    public async Task The_photos_and_people_folders_are_byte_identical_after_index_cluster_and_match()
    {
        using var fx = Fixture.Family();
        using var host = new FakeHost();
        var photosBefore = Fixture.Snapshot(fx.Photos);
        var peopleBefore = Fixture.Snapshot(fx.People);
        Assert.NotEmpty(photosBefore);

        Assert.Equal(0, (await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache)).Code);
        Assert.Equal(0, (await Harness.RunAsync(CancellationToken.None, "cluster", "--cache", fx.Cache, "--out", Path.Combine(fx.Out, "clusters"), "--mode", "copy", "--min-faces", "1")).Code);
        Assert.Equal(0, (await Harness.RunHostAsync(host, "match", "--cache", fx.Cache, "--people", fx.People, "--out", Path.Combine(fx.Out, "people"), "--mode", "copy")).Code);
        Assert.Equal(0, (await Harness.RunHostAsync(host, "match", "--cache", fx.Cache, "--people", fx.People, "--out", Path.Combine(fx.Out, "people"), "--mode", "copy")).Code);

        Assert.Equal(photosBefore, Fixture.Snapshot(fx.Photos));
        Assert.Equal(peopleBefore, Fixture.Snapshot(fx.People));
        Assert.Equal(0, host.OpenUploads);
    }

    [Fact]
    public void Only_SafeFiles_changes_files()
    {
        var sources = Path.Combine(RepoRoot(), "tools", "PhotoFilter");
        var banned = new[]
        {
            @"File\.(Delete|Move|Replace|Copy|Create|CreateText|Open|OpenWrite|WriteAll\w*|AppendAll\w*|SetAttributes|SetCreationTime\w*|SetLastWriteTime\w*|Encrypt|Decrypt)\b",
            @"Directory\.(Delete|Move|SetLastWriteTime\w*)\b",
            @"\b(FileInfo|DirectoryInfo)\b.*\.(Delete|MoveTo|CopyTo|Replace)\b",
            @"\.(MoveTo|CopyTo\(\s*\w+\s*,\s*true)",
            @"FileMode\.(Create|Truncate|OpenOrCreate|Append)\b",
            @"FileAccess\.(Write|ReadWrite)\b",
            @"overwrite\s*:\s*true",
            @"\bSetLength\b",
            @"new\s+FileStream\(",
            @"File\.OpenHandle|RandomAccess\.Write",
        };
        var hits = new List<string>();
        foreach (var file in Directory.EnumerateFiles(sources, "*.cs", SearchOption.AllDirectories))
        {
            var name = Path.GetFileName(file);
            if (name == "SafeFiles.cs" || file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                continue;
            }

            var lineNo = 0;
            foreach (var line in File.ReadLines(file))
            {
                lineNo++;
                foreach (var pattern in banned)
                {
                    if (Regex.IsMatch(line, pattern))
                    {
                        hits.Add($"{name}:{lineNo}: {line.Trim()}");
                    }
                }
            }
        }

        Assert.Empty(hits);

        // the file that is allowed to change files only ever replaces nothing and removes only its own temporary files
        var safe = File.ReadAllText(Path.Combine(sources, "SafeFiles.cs"));
        Assert.DoesNotContain("overwrite: true", safe, StringComparison.Ordinal);
        Assert.DoesNotContain("FileMode.Create,", safe, StringComparison.Ordinal);
        Assert.DoesNotContain("FileMode.Truncate", safe, StringComparison.Ordinal);
        Assert.DoesNotContain("FileMode.OpenOrCreate", safe, StringComparison.Ordinal);
        Assert.DoesNotContain("Directory.Delete", safe, StringComparison.Ordinal);
    }

    [Fact]
    public void Result_files_get_unique_names_and_never_replace_each_other()
    {
        using var fx = new Fixture();
        var a = SafeFiles.WriteNewText(fx.Out, "matches", ".csv", "one");
        var b = SafeFiles.WriteNewText(fx.Out, "matches", ".csv", "two");
        var c = SafeFiles.WriteNewText(fx.Out, "matches", ".csv", "three");

        Assert.Equal(["matches (2).csv", "matches (3).csv", "matches.csv"], Directory.GetFiles(fx.Out).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal("one", File.ReadAllText(a));
        Assert.Equal("two", File.ReadAllText(b));
        Assert.Equal("three", File.ReadAllText(c));
        Assert.Empty(Directory.GetFiles(fx.Out, SafeFiles.TempPrefix + "*"));
    }

    [Fact]
    public void Copying_never_replaces_a_file_with_the_same_name_but_other_content()
    {
        using var fx = new Fixture();
        var source = fx.AddPhoto("src/pic.jpg", "PF:Mum;");
        var folder = Path.Combine(fx.Out, "Mum");
        Directory.CreateDirectory(folder);
        var existing = Path.Combine(folder, "pic.jpg");
        File.WriteAllText(existing, "somebody else's file");

        var result = Copier.CopyUnique(source, folder);

        Assert.Equal(CopyStatus.Copied, result.Status);
        Assert.Equal(Path.Combine(folder, "pic (2).jpg"), result.Destination);
        Assert.Equal("somebody else's file", File.ReadAllText(existing));
        Assert.Equal(CopyStatus.AlreadyThere, Copier.CopyUnique(source, folder).Status);
        Assert.Equal(2, Directory.GetFiles(folder).Length);
    }

    [Fact]
    public void A_missing_source_is_reported_not_thrown()
    {
        using var fx = new Fixture();
        var result = Copier.CopyUnique(Path.Combine(fx.Root, "gone.jpg"), Path.Combine(fx.Out, "Mum"));
        Assert.Equal(CopyStatus.Failed, result.Status);
        Assert.False(Directory.Exists(Path.Combine(fx.Out, "Mum"))); // nothing is created for a file that is not there
    }

    [Fact]
    public void Only_own_temporary_files_are_ever_removed()
    {
        using var fx = new Fixture();
        var precious = fx.AddPhoto("photos/precious.jpg", "PF:Mum;");

        SafeFiles.DeleteOwnTemp(precious);

        Assert.True(File.Exists(precious));
        Assert.Throws<InvalidOperationException>(() => SafeFiles.CommitTemp(precious, precious + ".x"));
    }

    [Fact]
    public void The_cache_survives_a_cut_off_line_and_leftover_temporary_files()
    {
        using var fx = new Fixture();
        Directory.CreateDirectory(fx.Cache);
        using (var cache = FaceCache.Open(fx.Cache, forWrite: true))
        {
            cache.Add(new FileRecord { Path = @"C:\x\a.jpg", Size = 1, MtimeTicks = 2, Error = "decode_failed" });
            cache.AddRoot(@"C:\x");
        }

        var segment = Directory.GetFiles(fx.Cache, "segment-*.jsonl").Single();
        File.AppendAllText(segment, "{\"p\":\"C:\\\\x\\\\cut-off\",\"s\":");
        File.WriteAllText(Path.Combine(fx.Cache, SafeFiles.TempPrefix + "leftover.tmp"), "half a segment");

        using var reopened = FaceCache.Open(fx.Cache, forWrite: true);
        Assert.Equal(1, reopened.BadLines);
        Assert.Single(reopened.Files);
        Assert.Contains(@"C:\x", reopened.Roots);
        reopened.Add(new FileRecord { Path = @"C:\x\b.jpg", Size = 1, MtimeTicks = 2, Error = "decode_failed" });
        reopened.Flush();
        Assert.Equal(2, Directory.GetFiles(fx.Cache, "segment-*.jsonl").Length); // a new segment, the old one is untouched
    }

    [Fact]
    public void A_transient_failure_is_tried_again_but_a_damaged_picture_is_not()
    {
        using var fx = new Fixture();
        using var cache = FaceCache.Open(fx.Cache, forWrite: true);
        cache.Add(new FileRecord { Path = "a.jpg", Size = 1, MtimeTicks = 2, Error = "decode_failed" });
        cache.Add(new FileRecord { Path = "b.jpg", Size = 1, MtimeTicks = 2, Error = "network" });

        Assert.True(cache.IsCurrent(new ScanItem("a.jpg", 1, 2)));
        Assert.False(cache.IsCurrent(new ScanItem("b.jpg", 1, 2)));
        Assert.False(cache.IsCurrent(new ScanItem("a.jpg", 2, 2)));
        Assert.False(cache.IsCurrent(new ScanItem("a.jpg", 1, 3)));
    }

    [Fact]
    public void Picture_types_are_recognised_by_their_first_bytes()
    {
        Assert.Equal("image/jpeg", HostFaceAnalyser.Sniff([0xFF, 0xD8, 0xFF, 0xE1]));
        Assert.Equal("image/png", HostFaceAnalyser.Sniff([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0]));
        Assert.Equal("image/webp", HostFaceAnalyser.Sniff(Encoding.ASCII.GetBytes("RIFF\0\0\0\0WEBPVP8 ")));
        Assert.Null(HostFaceAnalyser.Sniff(Encoding.ASCII.GetBytes("GIF89a......")));
        Assert.Null(HostFaceAnalyser.Sniff([]));
    }

    [Fact]
    public void Only_a_host_on_this_pc_is_accepted()
    {
        Assert.Throws<UsageException>(() => new HostFaceAnalyser(new Uri("http://192.168.1.20:41870/"), () => "t"));
        Assert.Throws<UsageException>(() => new HostFaceAnalyser(new Uri("http://example.com/"), () => "t"));
        new HostFaceAnalyser(new Uri("http://127.0.0.1:41870/"), () => "t").Dispose();
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PortalAIHost.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
