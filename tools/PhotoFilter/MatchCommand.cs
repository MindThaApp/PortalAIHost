using System.Globalization;
using System.Text;

namespace PhotoFilter;

internal static class MatchCommand
{
    /// <summary>Reference photos may be small crops, so they use a much lower size floor than the photos.</summary>
    private const long ReferenceMinBytes = 1024;

    public static async Task<int> RunAsync(ParsedArgs args, TextWriter log, CancellationToken ct, HostAnalyserOptions? analyserOptions)
    {
        var cacheFolder = PathGuard.Normalise(args.Required("cache"));
        var peopleFolder = PathGuard.Normalise(args.Required("people"));
        var outFolder = PathGuard.Normalise(args.Required("out"));
        var mode = args.One("mode") ?? "list";
        if (mode is not ("list" or "copy"))
        {
            throw new UsageException("--mode must be list or copy.");
        }

        var settings = new MatchSettings
        {
            Threshold = args.Float("threshold", 0.363f, -1f, 1f),
            MinQuality = args.Float("min-quality", 0.3f, 0f, 1f),
            TieMargin = args.Float("tie-margin", 0.05f, 0f, 2f),
        };
        var photoFilters = args.Many("photos").Select(PathGuard.Normalise).ToList();
        if (!Directory.Exists(peopleFolder))
        {
            throw new UsageException($"The people folder does not exist: {peopleFolder}");
        }

        foreach (var filter in photoFilters)
        {
            if (!Directory.Exists(filter))
            {
                throw new UsageException($"The photos folder does not exist: {filter}");
            }
        }

        var connect = Cli.ConnectSettingsFrom(args, analyserOptions);
        using var cache = FaceCache.Open(cacheFolder, forWrite: true);

        // Result folders stay away from every photos folder the cache knows about, and from the people and cache folders.
        var protectedFolders = cache.Roots.Concat(photoFilters).Append(peopleFolder).ToList();
        PathGuard.RequireSafeResultFolder("output", outFolder, protectedFolders, [cacheFolder]);

        // 1. Make sure the reference photos are analysed (through the same cache as the photos).
        await log.WriteLineAsync("Reading the reference photos...").ConfigureAwait(false);
        var reference = Scanner.Scan([peopleFolder], ReferenceMinBytes, Scanner.DefaultMaxBytes, ct);
        if (reference.Items.Count == 0)
        {
            throw new UsageException($"No pictures found in the people folder: {peopleFolder}. Make one folder per person with a few clear photos in it.");
        }

        using (var host = new LazyHost(connect, log))
        {
            await Indexer.RunAsync(reference.Items, cache, host.GetAsync, log, ct,
                new IndexOptions { Concurrency = 3, ProgressEvery = 50, RecordRun = false }).ConfigureAwait(false);
        }

        var people = Matcher.BuildPeople(peopleFolder, cache, log);
        if (people.Count == 0)
        {
            throw new UsageException("None of the people has a usable reference face. Use clear, front-facing photos (3 to 5 per person).");
        }

        // 2. Match every analysed photo (not the reference photos themselves).
        var photos = cache.Files
            .Where(f => f.Error is null && f.Faces.Count > 0 && !PathGuard.IsInside(f.Path, peopleFolder))
            .Where(f => photoFilters.Count == 0 || photoFilters.Any(p => PathGuard.IsInside(f.Path, p)))
            .ToList();
        var skippedModel = photos.Count(f => !people.Any(p => string.Equals(p.Model, f.Model, StringComparison.Ordinal)));
        if (skippedModel > 0)
        {
            await log.WriteLineAsync($"Note: {skippedModel:N0} pictures were analysed with another face model and are not compared. Run index again after a model change.").ConfigureAwait(false);
        }

        var matches = Matcher.Match(photos, people, settings);
        await log.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
            $"{matches.Count:N0} of {photos.Count:N0} photos with faces contain someone you named (threshold {settings.Threshold:0.###}, minimum face quality {settings.MinQuality:0.##})."))
            .ConfigureAwait(false);

        Directory.CreateDirectory(outFolder);
        var copyRows = new StringBuilder("person,source,destination,status,message\r\n");
        var copied = 0;
        var already = 0;
        var failed = 0;
        if (mode == "copy")
        {
            foreach (var match in matches)
            {
                ct.ThrowIfCancellationRequested();
                foreach (var hit in match.Hits)
                {
                    var result = Copier.CopyUnique(match.Photo.Path, Path.Combine(outFolder, SafeFolderName(hit.Person.Name)));
                    switch (result.Status)
                    {
                        case CopyStatus.Copied:
                            copied++;
                            break;
                        case CopyStatus.AlreadyThere:
                            already++;
                            break;
                        default:
                            failed++;
                            break;
                    }

                    copyRows.Append(Csv.Row(hit.Person.Name, match.Photo.Path, result.Destination, result.Status.ToString(), result.Message)).Append("\r\n");
                }
            }
        }

        var files = WriteResults(outFolder, matches, people, photos.Count, settings, mode, copied, already, failed, copyRows.ToString());
        await log.WriteLineAsync(mode == "copy"
            ? $"Copied {copied:N0} photos ({already:N0} were already there, {failed:N0} could not be copied). Your originals were not touched."
            : "List mode: nothing was copied. Look at matches.csv, then run again with --mode copy.").ConfigureAwait(false);
        foreach (var file in files)
        {
            await log.WriteLineAsync("  wrote " + file).ConfigureAwait(false);
        }

        return failed > 0 ? ExitCodes.RunFailed : ExitCodes.Ok;
    }

    private static List<string> WriteResults(string outFolder, List<PhotoMatch> matches, List<Person> people, int photosWithFaces,
        MatchSettings settings, string mode, int copied, int already, int failed, string copyLog)
    {
        var files = new List<string>();

        var csv = new StringBuilder("path,person,best_score,face_count,width,height,size,mtime_utc\r\n");
        foreach (var m in matches)
        {
            foreach (var hit in m.Hits)
            {
                csv.Append(Csv.Row(m.Photo.Path, hit.Person.Name, Csv.Number(hit.BestScore), m.Photo.Faces.Count.ToString(CultureInfo.InvariantCulture),
                    m.Photo.Width.ToString(CultureInfo.InvariantCulture), m.Photo.Height.ToString(CultureInfo.InvariantCulture),
                    m.Photo.Size.ToString(CultureInfo.InvariantCulture), m.Photo.MtimeUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)))
                    .Append("\r\n");
            }
        }

        files.Add(SafeFiles.WriteNewText(outFolder, "matches", ".csv", csv.ToString()));

        var unknown = new StringBuilder("path,matched_faces,unknown_faces,low_quality_faces\r\n");
        foreach (var m in matches.Where(m => m.UnknownFaces > 0 || m.LowQualityFaces > 0))
        {
            unknown.Append(Csv.Row(m.Photo.Path, m.MatchedFaces.ToString(CultureInfo.InvariantCulture),
                m.UnknownFaces.ToString(CultureInfo.InvariantCulture), m.LowQualityFaces.ToString(CultureInfo.InvariantCulture))).Append("\r\n");
        }

        files.Add(SafeFiles.WriteNewText(outFolder, "unknown-faces", ".csv", unknown.ToString()));

        var summary = new StringBuilder();
        summary.AppendLine(CultureInfo.InvariantCulture, $"Mode: {mode}");
        summary.AppendLine(CultureInfo.InvariantCulture, $"Threshold: {settings.Threshold:0.###}   Minimum face quality: {settings.MinQuality:0.##}   Tie margin: {settings.TieMargin:0.###}");
        summary.AppendLine(CultureInfo.InvariantCulture, $"Photos with faces looked at: {photosWithFaces:N0}");
        summary.AppendLine(CultureInfo.InvariantCulture, $"Photos with at least one match: {matches.Count:N0}");
        summary.AppendLine(CultureInfo.InvariantCulture, $"Photos with matches that also show other, unknown faces: {matches.Count(m => m.UnknownFaces > 0):N0}");
        foreach (var person in people)
        {
            var n = matches.Count(m => m.Hits.Any(h => ReferenceEquals(h.Person, person)));
            summary.AppendLine(CultureInfo.InvariantCulture, $"  {person.Name}: {n:N0} photos ({person.References.Count} reference faces)");
        }

        if (mode == "copy")
        {
            summary.AppendLine(CultureInfo.InvariantCulture, $"Copied: {copied:N0}   Already there: {already:N0}   Failed: {failed:N0}");
        }

        files.Add(SafeFiles.WriteNewText(outFolder, "summary", ".txt", summary.ToString()));
        if (mode == "copy")
        {
            files.Add(SafeFiles.WriteNewText(outFolder, "copy-log", ".csv", copyLog));
        }

        return files;
    }

    /// <summary>A person's folder name is already a folder name; this only guards against a name that is not usable under the output folder.</summary>
    private static string SafeFolderName(string name)
    {
        var cleaned = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim().TrimEnd('.');
        return cleaned.Length == 0 ? "person" : cleaned;
    }
}
