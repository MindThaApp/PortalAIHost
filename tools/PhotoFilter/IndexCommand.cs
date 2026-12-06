namespace PhotoFilter;

internal static class IndexCommand
{
    public static async Task<int> RunAsync(ParsedArgs args, TextWriter log, CancellationToken ct, HostAnalyserOptions? analyserOptions)
    {
        var photoFolders = args.Many("photos").Select(PathGuard.Normalise).ToList();
        if (photoFolders.Count == 0)
        {
            throw new UsageException("Missing --photos <folder>. Run \"photofilter help\".");
        }

        foreach (var folder in photoFolders)
        {
            if (!Directory.Exists(folder))
            {
                throw new UsageException($"The photos folder does not exist: {folder}");
            }
        }

        var cacheFolder = PathGuard.Normalise(args.Required("cache"));
        PathGuard.RequireSafeResultFolder("cache", cacheFolder, photoFolders);
        var minBytes = args.Long("min-bytes", Scanner.DefaultMinBytes, 0, long.MaxValue);
        var maxBytes = args.Long("max-bytes", Scanner.DefaultMaxBytes, 1, long.MaxValue);
        var concurrency = (int)args.Long("concurrency", 3, 1, 8);
        var settings = Cli.ConnectSettingsFrom(args, analyserOptions);

        using var cache = FaceCache.Open(cacheFolder, forWrite: true);
        if (cache.BadLines > 0)
        {
            await log.WriteLineAsync($"Note: {cache.BadLines:N0} unreadable lines in the cache were ignored.").ConfigureAwait(false);
        }

        foreach (var folder in photoFolders)
        {
            cache.AddRoot(folder);
        }

        await log.WriteLineAsync("Looking for pictures...").ConfigureAwait(false);
        var scan = await Task.Run(() => Scanner.Scan(photoFolders, minBytes, maxBytes, ct), ct).ConfigureAwait(false);
        await log.WriteLineAsync(
            $"Found {scan.Items.Count:N0} pictures to use. Skipped: {scan.TooSmall:N0} under {minBytes / 1024:N0} KB, {scan.TooLarge:N0} over {maxBytes / (1024 * 1024):N0} MB. Other file types: {Cli.FormatOtherExtensions(scan)}.")
            .ConfigureAwait(false);

        using var host = new LazyHost(settings, log);
        var summary = await Indexer.RunAsync(scan.Items, cache, host.GetAsync, log, ct, new IndexOptions { Concurrency = concurrency })
            .ConfigureAwait(false);

        if (summary.Cancelled)
        {
            await log.WriteLineAsync("Stopped. Everything analysed so far is saved. Run the same command again to continue.").ConfigureAwait(false);
            return ExitCodes.Interrupted;
        }

        await log.WriteLineAsync("Done. Next: photofilter cluster --cache <cache> --out <folder>, then photofilter match.").ConfigureAwait(false);
        return ExitCodes.Ok;
    }
}
