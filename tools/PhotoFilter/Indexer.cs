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
        var todo = items.Where(i => !cache.IsCurrent(i)).ToList();
        var unchanged = items.Count - todo.Count;
        if (todo.Count == 0)
        {
            await log.WriteLineAsync($"Nothing new to analyse ({unchanged:N0} pictures are already in the cache).").ConfigureAwait(false);
            return new IndexSummary(items.Count, unchanged, 0, 0, 0, 0, false, null);
        }

        await log.WriteLineAsync(
            $"{todo.Count:N0} pictures to analyse ({unchanged:N0} already in the cache). Press Ctrl+C to stop; run the same command again to continue.")
            .ConfigureAwait(false);
        var analyser = await analyserFactory(ct).ConfigureAwait(false);

        var clock = Stopwatch.StartNew();
        var done = 0;
        var withFaces = 0;
        var noFaces = 0;
        var failed = 0;
        RunAbortedException? fatal = null;
        var oddFailuresInARow = 0;
        var printLock = new object();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);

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
                async (item, token) =>
                {
                    AnalyseOutcome outcome;
                    try
                    {
                        outcome = await analyser.AnalyseAsync(item, token).ConfigureAwait(false);
                    }
                    catch (RunAbortedException ex)
                    {
                        Interlocked.CompareExchange(ref fatal, ex, null);
                        await linked.CancelAsync().ConfigureAwait(false);
                        return;
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        return;
                    }
                    catch (Exception ex)
                    {
                        // one odd file must not stop the run
                        outcome = AnalyseOutcome.Fail("error_" + ex.GetType().Name);
                    }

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

        var failuresFile = FailuresFileFor(items, cache, log);
        if (fatal is not null)
        {
            throw fatal;
        }

        return new IndexSummary(items.Count, unchanged, processed, withFaces, noFaces, failed, ct.IsCancellationRequested, failuresFile);
    }

    public static string FormatSpan(TimeSpan span) =>
        span.TotalHours >= 1
            ? string.Create(CultureInfo.InvariantCulture, $"{(int)span.TotalHours}h {span.Minutes:D2}m")
            : string.Create(CultureInfo.InvariantCulture, $"{span.Minutes}m {span.Seconds:D2}s");

    /// <summary>Writes <c>failures.csv</c> into the cache folder when any of these pictures failed. Returns its path.</summary>
    private static string? FailuresFileFor(IReadOnlyList<ScanItem> items, FaceCache cache, TextWriter log)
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

        if (count == 0)
        {
            return null;
        }

        var path = SafeFiles.WriteNewText(cache.Directory, "failures", ".csv", rows.ToString());
        log.WriteLine($"{count:N0} pictures could not be analysed (damaged files are normal on a recovered disk): {path}");
        return path;
    }
}
