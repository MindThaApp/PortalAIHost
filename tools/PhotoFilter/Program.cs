using PhotoFilter;

using var cts = new CancellationTokenSource();
var presses = 0;
Console.CancelKeyPress += (_, e) =>
{
    // First Ctrl+C stops cleanly after the pictures in flight; a second one ends the program at once.
    if (Interlocked.Increment(ref presses) == 1)
    {
        e.Cancel = true;
        Console.Error.WriteLine("Stopping... the cache is saved first. Press Ctrl+C again to quit at once.");
        cts.Cancel();
    }
};

return await Cli.RunAsync(args, Console.Out, cts.Token).ConfigureAwait(false);
