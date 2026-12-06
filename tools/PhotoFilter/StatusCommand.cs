using System.Globalization;

namespace PhotoFilter;

internal static class StatusCommand
{
    public static async Task<int> RunAsync(ParsedArgs args, TextWriter log)
    {
        var cacheFolder = PathGuard.Normalise(args.Required("cache"));
        using var cache = FaceCache.Open(cacheFolder, forWrite: false);
        var files = cache.Files;
        var analysed = files.Where(f => f.Error is null).ToList();
        var withFaces = analysed.Count(f => f.Faces.Count > 0);
        var failures = files.Where(f => f.Error is not null).ToList();
        var permanent = failures.Count(f => Failures.IsPermanent(f.Error!));
        var faceCount = analysed.Sum(f => f.Faces.Count);

        await log.WriteLineAsync($"Cache: {cache.Directory}").ConfigureAwait(false);
        await log.WriteLineAsync($"Pictures in the cache: {files.Count:N0} ({cache.SegmentCount:N0} files)").ConfigureAwait(false);
        await log.WriteLineAsync($"  analysed: {analysed.Count:N0}  with faces: {withFaces:N0}  no face: {analysed.Count - withFaces:N0}  faces in total: {faceCount:N0}").ConfigureAwait(false);
        await log.WriteLineAsync($"  failed: {failures.Count:N0} ({permanent:N0} final, {failures.Count - permanent:N0} will be tried again)").ConfigureAwait(false);
        foreach (var group in failures.GroupBy(f => f.Error!).OrderByDescending(g => g.Count()).Take(10))
        {
            await log.WriteLineAsync($"    {group.Key}: {group.Count():N0}").ConfigureAwait(false);
        }

        var models = analysed.Where(f => f.Model is not null).GroupBy(f => f.Model!).ToList();
        if (models.Count > 0)
        {
            await log.WriteLineAsync("Face model: " + string.Join(", ", models.Select(g => $"{g.Key.Replace('|', ' ')} ({g.Count():N0})"))).ConfigureAwait(false);
        }

        if (cache.BadLines > 0)
        {
            await log.WriteLineAsync($"Unreadable lines ignored: {cache.BadLines:N0}").ConfigureAwait(false);
        }

        foreach (var root in cache.Roots.Order(StringComparer.OrdinalIgnoreCase))
        {
            var inside = files.Count(f => PathGuard.IsInside(f.Path, root));
            await log.WriteLineAsync($"Photos folder: {root} ({inside:N0} pictures analysed)").ConfigureAwait(false);
        }

        if (cache.LastRun is { } run)
        {
            var roots = cache.Roots.ToList();
            var done = roots.Count == 0 ? files.Count : files.Count(f => roots.Any(r => PathGuard.IsInside(f.Path, r)) && (f.Error is null || Failures.IsPermanent(f.Error)));
            var remaining = Math.Max(0, run.Candidates - done);
            var rate = run.Seconds > 0 ? run.Done / run.Seconds : 0;
            var local = run.AtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            if (remaining == 0)
            {
                await log.WriteLineAsync($"Last run: {local}. Everything found in that run is analysed.").ConfigureAwait(false);
            }
            else if (rate > 0)
            {
                await log.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
                    $"Last run: {local}, {rate:0.0} pictures/s. About {remaining:N0} pictures left, roughly {Indexer.FormatSpan(TimeSpan.FromSeconds(remaining / rate))}.")).ConfigureAwait(false);
            }
            else
            {
                await log.WriteLineAsync($"Last run: {local}. About {remaining:N0} pictures left.").ConfigureAwait(false);
            }
        }
        else
        {
            await log.WriteLineAsync("No index run recorded yet.").ConfigureAwait(false);
        }

        return ExitCodes.Ok;
    }
}
