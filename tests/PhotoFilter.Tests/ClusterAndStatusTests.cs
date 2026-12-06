namespace PhotoFilter.Tests;

public class ClusterAndStatusTests
{
    private static async Task<(Fixture Fx, FakeHost Host)> IndexedGroupsAsync()
    {
        var fx = new Fixture();
        for (var i = 0; i < 6; i++)
        {
            fx.AddPhoto($"photos/mum{i}.jpg", "PF:Mum;");
            fx.AddPhoto($"photos/dad{i}.jpg", "PF:Dad;");
        }

        fx.AddPhoto("photos/rare1.jpg", "PF:Aunt;");
        fx.AddPhoto("photos/rare2.jpg", "PF:Aunt;");
        fx.AddPhoto("photos/group.jpg", "PF:Mum,Dad,Stranger;");
        var host = new FakeHost();
        var (code, _) = await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache);
        Assert.Equal(0, code);
        return (fx, host);
    }

    [Fact]
    public async Task Clusters_find_the_people_and_list_the_rare_ones()
    {
        var (fx, host) = await IndexedGroupsAsync();
        using (fx)
        using (host)
        {
            var (code, text) = await Harness.RunAsync(CancellationToken.None, "cluster", "--cache", fx.Cache, "--out", fx.Out);

            Assert.Equal(0, code);
            Assert.Contains("2 groups with at least 5 faces", text);
            var run = Assert.Single(Directory.GetDirectories(fx.Out));
            Assert.StartsWith("run-", Path.GetFileName(run), StringComparison.Ordinal);
            var rows = Harness.ReadCsv(Harness.CsvFiles(run, "clusters")[0]);
            Assert.Equal(["cluster", "cluster", "rare", "rare"], rows.Select(r => r[1]).ToArray());
            Assert.Equal(["7", "7", "2", "1"], rows.Select(r => r[2]).ToArray()); // Mum and Dad: 6 + the group photo
            Assert.All(rows.Take(2), r => Assert.False(string.IsNullOrEmpty(r[5])));
            Assert.Empty(Directory.GetDirectories(run)); // list mode copies nothing

            // a second run gets a folder of its own, so runs are never mixed
            await Harness.RunAsync(CancellationToken.None, "cluster", "--cache", fx.Cache, "--out", fx.Out);
            Assert.Equal(2, Directory.GetDirectories(fx.Out).Length);
        }
    }

    [Fact]
    public async Task Cluster_copy_mode_copies_examples_of_the_big_groups_only()
    {
        var (fx, host) = await IndexedGroupsAsync();
        using (fx)
        using (host)
        {
            var before = Fixture.Snapshot(fx.Photos);
            var (code, _) = await Harness.RunAsync(CancellationToken.None, "cluster", "--cache", fx.Cache, "--out", fx.Out, "--mode", "copy");

            Assert.Equal(0, code);
            var run = Assert.Single(Directory.GetDirectories(fx.Out));
            var folders = Directory.GetDirectories(run).Select(d => Path.GetFileName(d)!).Order().ToArray();
            Assert.Equal(["cluster-0001", "cluster-0002"], folders);
            Assert.All(folders, f => Assert.Equal(5, Directory.GetFiles(Path.Combine(run, f)).Length));
            Assert.Equal(before, Fixture.Snapshot(fx.Photos));
        }
    }

    [Fact]
    public async Task Status_reports_counts_failures_and_progress()
    {
        using var fx = Fixture.Family();
        using var host = new FakeHost();
        await Harness.RunHostAsync(host, "index", "--photos", fx.Photos, "--cache", fx.Cache);

        var (code, text) = await Harness.RunAsync(CancellationToken.None, "status", "--cache", fx.Cache);

        Assert.Equal(0, code);
        Assert.Contains("Pictures in the cache: 11", text);
        Assert.Contains("with faces: 8", text);
        Assert.Contains("failed: 2", text);
        Assert.Contains("decode_failed: 1", text);
        Assert.Contains("not_an_image: 1", text);
        Assert.Contains("sface-2021dec", text);
        Assert.Contains("Everything found in that run is analysed", text);
    }

    [Fact]
    public async Task Status_of_a_missing_cache_is_a_usage_error()
    {
        var (code, text) = await Harness.RunAsync(CancellationToken.None, "status", "--cache", Path.Combine(Path.GetTempPath(), "pf-none-" + Guid.NewGuid().ToString("N")));
        Assert.Equal(ExitCodes.Usage, code);
        Assert.Contains("does not exist", text);
    }

    [Fact]
    public void The_clusterer_stays_correct_when_it_runs_on_several_cores()
    {
        // more than 4096 groups, so the search over the centroids is split across threads
        var rnd = new Random(7);
        var faces = new List<FaceRef>();
        float[] RandomUnit()
        {
            var v = new float[128];
            for (var i = 0; i < v.Length; i++)
            {
                v[i] = (float)(rnd.NextDouble() - 0.5);
            }

            return Embeddings.Normalise(v)!;
        }

        FileRecord Photo(int i) => new() { Path = $"x{i}.jpg" };
        for (var i = 0; i < 4600; i++)
        {
            faces.Add(new FaceRef(Photo(i), new FaceRecord { Embedding = RandomUnit(), Quality = 0.9f - (i * 1e-5f) }));
        }

        // near-copies of the first face come last (lowest quality), so they must find their group among 4,600
        var target = faces[0].Face.Embedding;
        for (var k = 0; k < 20; k++)
        {
            var near = new float[128];
            for (var i = 0; i < near.Length; i++)
            {
                near[i] = target[i] + (float)((rnd.NextDouble() - 0.5) * 0.02);
            }

            faces.Add(new FaceRef(Photo(5000 + k), new FaceRecord { Embedding = Embeddings.Normalise(near)!, Quality = 0.31f }));
        }

        var clusters = Clusterer.Cluster(faces, threshold: 0.9f);

        Assert.Equal(faces.Count, clusters.Sum(c => c.Members.Count));
        Assert.Equal(4600, clusters.Count);
        Assert.Equal(21, clusters[0].Members.Count);
        Assert.Equal("x0.jpg", clusters[0].Representatives(1)[0].Photo.Path);
    }
}
