using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace PhotoFilter;

internal sealed class IndexOptions
{
    /// <summary>Pictures being analysed at the same time.</summary>
    public int Concurrency { get; init; } = 3;

    public int ProgressEvery { get; init; } = 200;

    /// <summary>Write run progress into the cache so <c>status</c> can show an estimate.</summary>
    public bool RecordRun { get; init; } = true;

    /// <summary>
    /// Connect first and treat results of another face model as stale. Off for the reference photos of <c>match</c>, which
    /// only need the Host when a photo is really missing.
    /// </summary>
    public bool CheckModel { get; init; }

    /// <summary>Also analyse again the pictures that failed for good (damaged, not a picture).</summary>
    public bool RetryFailed { get; init; }

    /// <summary>After the first Ctrl+C, how long running requests may finish before they are cancelled.</summary>
    public TimeSpan StopGrace { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Picture names that cannot be stored (unpaired surrogates), listed in the failures file.</summary>
    public IReadOnlyList<string> SkippedNames { get; init; } = [];
}

internal sealed record IndexSummary(
    int Candidates, int Unchanged, int Processed, int WithFaces, int NoFaces, int Failed, bool Cancelled, string? FailuresFile);

/// <summary>Sends the pictures that are not in the cache yet to the analyser and stores the results.</summary>
internal static class Indexer
{
    /// <summary>Failures of this kind in a row (not decode errors) stop the run: something is wrong, not the pictures.</summary>
    private const int MaxOddFailuresInARow = 25;

    public static async Task<IndexSummary> RunAsync(
        IReadOnlyList<ScanItem> items,
        FaceCache cache,
        Func<CancellationToken, Task<IFaceAnalyser>> analyserFactory,
        TextWriter log,
        CancellationToken ct,
        IndexOptions? options = null)
    {
        options ??= new IndexOptions();
        IFaceAnalyser? analyser = null;
        if (options.CheckModel && items.Count > 0)
        {
            analyser = await analyserFactory(ct).ConfigureAwait(false);
        }

        var modelKey = analyser?.ModelKey;
        var todo = items.Where(i => !cache.IsCurrent(i, modelKey, options.RetryFailed)).ToList();
        var unchanged = items.Count - todo.Count;
        var stale = modelKey is null ? 0 : todo.Count(i => cache.Get(i.Path) is { Error: null, Size: var sz, MtimeTicks: var mt } r
            && sz == i.Size && mt == i.MtimeTicks && r.Model is not null && ModelKeys.Key(r.Model) != modelKey);
        if (stale > 0)
        {
            await log.WriteLineAsync(
                $"{stale:N0} pictures in the cache were analysed with another face model than the Host uses now ({modelKey!.Replace('|', ' ')}). They are analysed again, because faces of different models cannot be compared.")
                .ConfigureAwait(false);
        }

        if (todo.Count == 0)
        {
            await log.WriteLineAsync($"Nothing new to analyse ({unchanged:N0} pictures are already in the cache).").ConfigureAwait(false);
            await ReportSkippedNamesAsync(options.SkippedNames, log).ConfigureAwait(false);
            return new IndexSummary(items.Count, unchanged, 0, 0, 0, 0, false, null);
        }

        await log.WriteLineAsync(
            $"{todo.Count:N0} pictures to analyse ({unchanged:N0} already in the cache). Press Ctrl+C to stop; run the same command again to continue.")
            .ConfigureAwait(false);
        analyser ??= await analyserFactory(ct).ConfigureAwait(false);

        var clock = Stopwatch.StartNew();
        var done = 0;
        var withFaces = 0;
        var noFaces = 0;
        var failed = 0;
        RunAbortedException? fatal = null;
        var oddFailuresInARow = 0;
        var printLock = new object();
        var keptOld = new System.Collections.Concurrent.ConcurrentBag<(string Path, string Error)>();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct); // stops handing out new pictures
        using var hard = new CancellationTokenSource(); // cancels the requests that are running
        using var graceTimer = ct.Register(() => hard.CancelAfter(options.StopGrace));

        void Progress()
        {
            var d = Volatile.Read(ref done);
            var seconds = Math.Max(clock.Elapsed.TotalSeconds, 0.001);
            var rate = d / seconds;
            var eta = rate > 0 ? TimeSpan.FromSeconds((todo.Count - d) / rate) : TimeSpan.Zero;
            lock (printLock)
            {
                log.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"[{d:N0}/{todo.Count:N0}] {rate:0.0} pictures/s, faces in {withFaces:N0}, failed {failed:N0}, about {FormatSpan(eta)} left"));
                if (options.RecordRun)
                {
                    cache.AddRun(new RunInfo(DateTime.UtcNow, items.Count, todo.Count, d, seconds));
                }
            }

        }

        try
        {
            await Parallel.ForEachAsync(todo,
                new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, options.Concurrency), CancellationToken = linked.Token },
                async (item, _) =>
                {
                    AnalyseOutcome outcome;
                    try
                    {
                        outcome = await analyser.AnalyseAsync(item, hard.Token, linked.Token).ConfigureAwait(false);
                    }
                    catch (RunAbortedException ex)
                    {
                        Interlocked.CompareExchange(ref fatal, ex, null);
                        await linked.CancelAsync().ConfigureAwait(false);
                        await hard.CancelAsync().ConfigureAwait(false);
                        return;
                    }
                    catch (OperationCanceledException) when (hard.IsCancellationRequested || linked.IsCancellationRequested)
                    {
                        return;
                    }
                    catch (Exception ex)
                    {
                        // one odd file must not stop the run
                        outcome = AnalyseOutcome.Fail("error_" + ex.GetType().Name);
                    }

                    // A good result of another model stays in the cache when analysing again fails: an error record must not replace it.
                    if (!outcome.Ok && cache.Get(item.Path) is { Error: null } old && old.Size == item.Size && old.MtimeTicks == item.MtimeTicks)
                    {
                        keptOld.Add((item.Path, outcome.Error!));
                    }
                    else
                    {
                        cache.Add(new FileRecord
                        {
                            Path = item.Path,
                            Size = item.Size,
                            MtimeTicks = item.MtimeTicks,
                            Width = outcome.Width,
                            Height = outcome.Height,
                            Error = outcome.Error,
                            Model = outcome.Model,
                            Faces = outcome.Faces,
                        });
                    }

                    if (!outcome.Ok)
                    {
                        Interlocked.Increment(ref failed);
                        if (Failures.IsExpectedOnDamagedFiles(outcome.Error!))
                        {
                            Volatile.Write(ref oddFailuresInARow, 0);
                        }
                        else if (Interlocked.Increment(ref oddFailuresInARow) >= MaxOddFailuresInARow)
                        {
                            Interlocked.CompareExchange(ref fatal, new RunAbortedException(
                                $"{MaxOddFailuresInARow} pictures in a row failed with \"{outcome.Error}\", which a damaged file does not explain. "
                                + "The Host or this tool is probably not working as expected, so the run was stopped. Everything done so far is saved; "
                                + "those pictures will be tried again next time. Check the Host window, then run the same command again.",
                                ExitCodes.RunFailed), null);
                            await linked.CancelAsync().ConfigureAwait(false);
                            await hard.CancelAsync().ConfigureAwait(false);
                        }
                    }
                    else
                    {
                        Volatile.Write(ref oddFailuresInARow, 0);
                        Interlocked.Increment(ref outcome.Faces.Count > 0 ? ref withFaces : ref noFaces);
                    }

                    var n = Interlocked.Increment(ref done);
                    if (n % options.ProgressEvery == 0)
                    {
                        Progress();
                    }
                }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // stopped by the user or by a fatal error; handled below
        }
        finally
        {
            cache.Flush();
            if (options.RecordRun)
            {
                cache.AddRun(new RunInfo(DateTime.UtcNow, items.Count, todo.Count, Volatile.Read(ref done), Math.Max(clock.Elapsed.TotalSeconds, 0.001)));
                cache.Flush();
            }
        }

        var processed = Volatile.Read(ref done);
        var seconds2 = clock.Elapsed.TotalSeconds;
        await log.WriteLineAsync(string.Create(CultureInfo.InvariantCulture,
            $"Analysed {processed:N0} pictures in {FormatSpan(clock.Elapsed)} ({processed / Math.Max(seconds2, 0.001):0.0}/s): faces in {withFaces:N0}, no face in {noFaces:N0}, failed {failed:N0}."))
            .ConfigureAwait(false);

        var failuresFile = FailuresFileFor(items, cache, log, options.SkippedNames, [.. keptOld]);
        await ReportSkippedNamesAsync(options.SkippedNames, log).ConfigureAwait(false);
        if (fatal is not null)
        {
            throw fatal;
        }

        return new IndexSummary(items.Count, unchanged, processed, withFaces, noFaces, failed, ct.IsCancellationRequested, failuresFile);
    }

    private static async Task ReportSkippedNamesAsync(IReadOnlyList<string> names, TextWriter log)
    {
        if (names.Count == 0)
        {
            return;
        }

        await log.WriteLineAsync($"{names.Count:N0} pictures have file names that are not valid text and were skipped (for example {names[0]}).").ConfigureAwait(false);
    }

    public static string FormatSpan(TimeSpan span) =>
        span.TotalHours >= 1
            ? string.Create(CultureInfo.InvariantCulture, $"{(int)span.TotalHours}h {span.Minutes:D2}m")
            : string.Create(CultureInfo.InvariantCulture, $"{span.Minutes}m {span.Seconds:D2}s");

    /// <summary>Writes <c>failures.csv</c> into the cache folder when any of these pictures failed. Returns its path.</summary>
    private static string? FailuresFileFor(IReadOnlyList<ScanItem> items, FaceCache cache, TextWriter log, IReadOnlyList<string> skippedNames,
        IReadOnlyList<(string Path, string Error)> keptOld)
    {
        var rows = new StringBuilder("path,error,final\r\n");
        var count = 0;
        foreach (var item in items)
        {
            if (cache.Get(item.Path) is { Error: { } error } record && record.Size == item.Size && record.MtimeTicks == item.MtimeTicks)
            {
                count++;
                rows.Append(Csv.Row(item.Path, error, Failures.IsPermanent(error) ? "yes" : "retried next run")).Append("\r\n");
            }
        }

        foreach (var (keptPath, keptError) in keptOld)
        {
            count++;
            rows.Append(Csv.Row(keptPath, keptError, "no: the earlier result of the other face model was kept; tried again next run")).Append("\r\n");
        }

        foreach (var name in skippedNames)
        {
            count++;
            rows.Append(Csv.Row(name, "invalid_name", "yes (skipped: the name is not valid text)")).Append("\r\n");
        }

        if (count == 0)
        {
            return null;
        }

        var path = SafeFiles.WriteNewText(cache.Directory, "failures", ".csv", rows.ToString());
        log.WriteLine($"{count:N0} pictures could not be analysed (damaged files are normal on a recovered disk): {path}");
        return path;
    }
}
