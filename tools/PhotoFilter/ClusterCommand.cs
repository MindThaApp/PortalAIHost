using System.Globalization;
using System.Text;

namespace PhotoFilter;

internal static class ClusterCommand
{
    private const int RepresentativesPerCluster = 5;

    public static async Task<int> RunAsync(ParsedArgs args, TextWriter log, CancellationToken ct)
    {
        var cacheFolder = PathGuard.Normalise(args.Required("cache"));
        var outFolder = PathGuard.Normalise(args.Required("out"));
        var mode = args.One("mode") ?? "list";
        if (mode is not ("list" or "copy"))
        {
            throw new UsageException("--mode must be list or copy.");
        }

        var threshold = args.Float("threshold", 0.45f, -1f, 1f);
        var minFaces = (int)args.Long("min-faces", 5, 1, 1_000_000);
        var minQuality = args.Float("min-quality", 0.3f, 0f, 1f);
        var maxCopyClusters = (int)args.Long("max-copy-clusters", 300, 1, 100_000);

        using var cache = FaceCache.Open(cacheFolder, forWrite: false);
        PathGuard.RequireSafeResultFolder("output", outFolder, cache.ProtectedFolders, [cacheFolder]);

        var withFaces = cache.Files.Where(f => f.Error is null && f.Faces.Count > 0).ToList();
        var primary = ModelKeys.Primary(withFaces);
        var faces = new List<FaceRef>();
        foreach (var photo in withFaces.Where(f => string.Equals(ModelKeys.Key(f.Model), primary, StringComparison.Ordinal)))
        {
            foreach (var face in photo.Faces)
            {
                if (face.Quality >= minQuality)
                {
                    faces.Add(new FaceRef(photo, face));
                }
            }
        }

        var leftOut = withFaces.Count(f => !string.Equals(ModelKeys.Key(f.Model), primary, StringComparison.Ordinal));
        if (leftOut > 0)
        {
            await log.WriteLineAsync(
                $"WARNING: the cache holds results of several face models: {ModelKeys.Describe(withFaces)}. Only the most common one is grouped; {leftOut:N0} pictures are left out. Run \"photofilter index\" again to analyse them with the Host's current model.")
                .ConfigureAwait(false);
        }

        await log.WriteLineAsync($"Grouping {faces.Count:N0} faces from {withFaces.Count:N0} photos (quality at least {minQuality:0.##})...").ConfigureAwait(false);
        var clusters = await Task.Run(() => Clusterer.Cluster(faces, threshold, ct), ct).ConfigureAwait(false);
        var big = clusters.Where(c => c.Members.Count >= minFaces).ToList();
        var rare = clusters.Count - big.Count;
        await log.WriteLineAsync($"{big.Count:N0} groups with at least {minFaces} faces; {rare:N0} smaller (rare) groups.").ConfigureAwait(false);

        // Each run gets its own folder, so nothing from an earlier run is mixed with this one.
        var runFolder = MakeRunFolder(outFolder);
        await log.WriteLineAsync($"Results go to {runFolder}").ConfigureAwait(false);
        outFolder = runFolder;
        var csv = new StringBuilder("cluster_id,kind,faces,photos,mean_quality");
        for (var i = 1; i <= RepresentativesPerCluster; i++)
        {
            csv.Append(CultureInfo.InvariantCulture, $",rep{i}_path,rep{i}_face_box");
        }

        csv.Append("\r\n");
        foreach (var cluster in clusters)
        {
            var reps = cluster.Representatives(RepresentativesPerCluster);
            var fields = new List<string?>
            {
                cluster.Id.ToString(CultureInfo.InvariantCulture),
                cluster.Members.Count >= minFaces ? "cluster" : "rare",
                cluster.Members.Count.ToString(CultureInfo.InvariantCulture),
                cluster.PhotoCount.ToString(CultureInfo.InvariantCulture),
                Csv.Number(cluster.MeanQuality),
            };
            for (var i = 0; i < RepresentativesPerCluster; i++)
            {
                if (i < reps.Count)
                {
                    var f = reps[i].Face;
                    fields.Add(reps[i].Photo.Path);
                    fields.Add(string.Create(CultureInfo.InvariantCulture, $"{f.X:0} {f.Y:0} {f.W:0} {f.H:0}"));
                }
                else
                {
                    fields.Add("");
                    fields.Add("");
                }
            }

            csv.Append(Csv.Row([.. fields])).Append("\r\n");
        }

        var files = new List<string> { SafeFiles.WriteNewText(outFolder, "clusters", ".csv", csv.ToString()) };

        var copied = 0;
        var failed = 0;
        var cancelled = false;
        if (mode == "copy")
        {
            var log2 = new StringBuilder("cluster_id,source,destination,status,message\r\n");
            using var copier = new Copier(outFolder);
            foreach (var cluster in big.Take(maxCopyClusters))
            {
                if (ct.IsCancellationRequested)
                {
                    cancelled = true;
                    break;
                }

                var folder = Path.Combine(outFolder, $"cluster-{cluster.Id:D4}");
                foreach (var rep in cluster.Representatives(RepresentativesPerCluster))
                {
                    var result = copier.Copy(rep.Photo.Path, folder,
                        new ScanItem(rep.Photo.Path, rep.Photo.Size, rep.Photo.MtimeTicks));
                    if (result.Status is CopyStatus.Failed or CopyStatus.Skipped)
                    {
                        failed++;
                    }
                    else if (result.Status == CopyStatus.Copied)
                    {
                        copied++;
                    }

                    log2.Append(Csv.Row(cluster.Id.ToString(CultureInfo.InvariantCulture), rep.Photo.Path, result.Destination,
                        result.Status.ToString(), result.Message)).Append("\r\n");
                }
            }

            files.Add(SafeFiles.WriteNewText(outFolder, "cluster-copy-log", ".csv", log2.ToString()));
            await log.WriteLineAsync($"Copied {copied:N0} example photos into cluster-0001, cluster-0002, ... (largest groups first). Failed: {failed:N0}.").ConfigureAwait(false);
        }
        else
        {
            await log.WriteLineAsync("List mode: nothing was copied. Run again with --mode copy to get example photos per group.").ConfigureAwait(false);
        }

        foreach (var file in files)
        {
            await log.WriteLineAsync("  wrote " + file).ConfigureAwait(false);
        }

        if (cancelled)
        {
            await log.WriteLineAsync("Stopped while copying. The lists above cover what was done.").ConfigureAwait(false);
            return ExitCodes.Interrupted;
        }

        return failed > 0 ? ExitCodes.RunFailed : ExitCodes.Ok;
    }

    /// <summary>A new folder <c>run-YYYYMMDD-HHmmss</c> (with <c>-2</c>, <c>-3</c> ... if that name is taken) inside the output folder.</summary>
    private static string MakeRunFolder(string outFolder)
    {
        Directory.CreateDirectory(outFolder);
        var stamp = "run-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        for (var n = 1; ; n++)
        {
            var path = Path.Combine(outFolder, n == 1 ? stamp : $"{stamp}-{n}");
            if (!Directory.Exists(path) && !File.Exists(path))
            {
                Directory.CreateDirectory(path);
                return path;
            }
        }
    }
}
