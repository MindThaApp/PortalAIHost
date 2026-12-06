namespace PhotoFilter.Tests;

internal static class Harness
{
    public static HostAnalyserOptions Fast { get; } = new()
    {
        BackoffStep = TimeSpan.FromMilliseconds(1),
        Delay = (_, ct) => Task.Delay(1, ct),
        QueueWaitLimit = TimeSpan.FromMinutes(1),
    };

    /// <summary>Runs a command that does not talk to the Host (cluster, status, help).</summary>
    public static async Task<(int Code, string Text)> RunAsync(CancellationToken ct = default, params string[] args)
    {
        var writer = new StringWriter();
        var code = await Cli.RunAsync(args, writer, ct, Fast);
        return (code, writer.ToString());
    }

    /// <summary>Runs index or match against the fake host, without touching the real token file or starting a real Host.</summary>
    public static async Task<(int Code, string Text)> RunHostAsync(FakeHost host, CancellationToken ct = default, params string[] args)
    {
        string[] all = [.. args, "--host-url", host.Url, "--no-token-file", "--no-start"];
        return await RunAsync(ct, all);
    }

    public static async Task<(int Code, string Text)> RunHostAsync(FakeHost host, params string[] args) =>
        await RunHostAsync(host, CancellationToken.None, args);

    public static List<string[]> ReadCsv(string path) =>
        [.. File.ReadAllLines(path).Skip(1).Where(l => l.Length > 0).Select(l => l.Split(','))];

    public static string[] CsvFiles(string folder, string stem) =>
        [.. Directory.GetFiles(folder, stem + "*.csv").Order(StringComparer.Ordinal)];
}
