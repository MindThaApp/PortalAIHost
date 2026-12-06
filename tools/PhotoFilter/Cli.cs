using System.Globalization;
using Portal.AiHost.Client;

namespace PhotoFilter;

/// <summary>The command line of one command: options with values, repeatable options and on/off flags.</summary>
internal sealed class ParsedArgs
{
    private readonly Dictionary<string, List<string>> _values = new(StringComparer.Ordinal);
    private readonly HashSet<string> _flags = new(StringComparer.Ordinal);

    public required string Command { get; init; }

    public static ParsedArgs Parse(string command, IReadOnlyList<string> args, string[] single, string[] multi, string[] flags)
    {
        var parsed = new ParsedArgs { Command = command };
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal))
            {
                throw new UsageException($"Unexpected text \"{arg}\". Options start with --. Run \"photofilter help\".");
            }

            var name = arg[2..];
            string? inline = null;
            var eq = name.IndexOf('=', StringComparison.Ordinal);
            if (eq >= 0)
            {
                inline = name[(eq + 1)..];
                name = name[..eq];
            }

            if (flags.Contains(name))
            {
                if (inline is not null)
                {
                    throw new UsageException($"--{name} does not take a value.");
                }

                parsed._flags.Add(name);
                continue;
            }

            var isSingle = single.Contains(name);
            if (!isSingle && !multi.Contains(name))
            {
                throw new UsageException($"Unknown option --{name} for \"{command}\". Run \"photofilter help\".");
            }

            var value = inline ?? (i + 1 < args.Count ? args[++i] : throw new UsageException($"--{name} needs a value."));
            if (!parsed._values.TryGetValue(name, out var list))
            {
                parsed._values[name] = list = [];
            }
            else if (isSingle)
            {
                throw new UsageException($"--{name} was given twice.");
            }

            list.Add(value);
        }

        return parsed;
    }

    public bool Flag(string name) => _flags.Contains(name);

    public string? One(string name) => _values.TryGetValue(name, out var l) ? l[0] : null;

    public string Required(string name) =>
        One(name) ?? throw new UsageException($"Missing --{name}. Run \"photofilter help\".");

    public IReadOnlyList<string> Many(string name) => _values.TryGetValue(name, out var l) ? l : [];

    public float Float(string name, float fallback, float min, float max)
    {
        if (One(name) is not { } text)
        {
            return fallback;
        }

        if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || value < min || value > max)
        {
            throw new UsageException($"--{name} must be a number from {min.ToString(CultureInfo.InvariantCulture)} to {max.ToString(CultureInfo.InvariantCulture)} (use a dot for decimals).");
        }

        return value;
    }

    public long Long(string name, long fallback, long min, long max)
    {
        if (One(name) is not { } text)
        {
            return fallback;
        }

        if (!long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value < min || value > max)
        {
            throw new UsageException($"--{name} must be a whole number from {min} to {max}.");
        }

        return value;
    }
}

/// <summary>Reads the command line and runs one command. Returns the exit code.</summary>
internal static class Cli
{
    public const string Usage = """
        photofilter finds the family's photos among many recovered pictures, using Portal AI Host's face analysis on this PC.
        Your photos are only ever read. Results go to the cache folder and to the output folder you choose.

        photofilter index   --photos <folder> [--photos <folder2>] --cache <folder> [--retry-failed] [--face-model <id>]
                            [--min-bytes n] [--max-bytes n] [--concurrency 1-8] [Host options]
            Analyses every .jpg .jpeg .png .webp picture once. Safe to stop (Ctrl+C) and run again.
        photofilter cluster --cache <folder> --out <folder> [--threshold 0.45] [--min-faces 5] [--min-quality 0.3]
                            [--mode list|copy] [--max-copy-clusters 300]
            Results go into a new run-YYYYMMDD-HHmmss folder inside --out.
            Groups all faces into people-like clusters so you can see who is in the photos.
        photofilter match   --cache <folder> --people <folder> --out <folder> [--threshold 0.363] [--min-quality 0.3]
                            [--mode list|copy] [--tie-margin 0.05] [--photos <folder> ...] [--face-model <id>] [Host options]
            --people has one folder per person (Mum, Dad, ...) with 3 to 5 clear photos of that person.
            list (default) writes matches.csv and a summary. copy also copies matching photos into <out>\<Person>\.
        photofilter status  --cache <folder>
            Shows what the cache holds and how long the rest should take.

        Host options (index and match only; cluster and status never contact the Host):
            --host-url <http://127.0.0.1:port>  Use only this Host. If it does not answer the run stops; no other Host is tried.
            --no-token-file                     Keep the access token in memory only.
            --no-start                          Do not open the installed Host if it is not running.
            --approval-wait <seconds>           How long to wait for you to allow the tool in the Host window (default 300).
        """;

    public static async Task<int> RunAsync(string[] args, TextWriter output, CancellationToken ct, HostAnalyserOptions? analyserOptions = null)
    {
        try
        {
            if (args.Length == 0 || args[0] is "help" or "--help" or "-h" or "/?")
            {
                await output.WriteLineAsync(Usage).ConfigureAwait(false);
                return args.Length == 0 ? ExitCodes.Usage : ExitCodes.Ok;
            }

            var rest = args.Skip(1).ToList();
            return args[0].ToLowerInvariant() switch
            {
                "index" => await IndexCommand.RunAsync(
                    ParsedArgs.Parse("index", rest, ["cache", "host-url", "min-bytes", "max-bytes", "concurrency", "face-model", "approval-wait"], ["photos"], ["no-token-file", "no-start", "retry-failed"]),
                    output, ct, analyserOptions).ConfigureAwait(false),
                "match" => await MatchCommand.RunAsync(
                    ParsedArgs.Parse("match", rest, ["cache", "people", "out", "threshold", "min-quality", "mode", "tie-margin", "host-url", "face-model", "approval-wait"], ["photos"], ["no-token-file", "no-start"]),
                    output, ct, analyserOptions).ConfigureAwait(false),
                "cluster" => await ClusterCommand.RunAsync(
                    ParsedArgs.Parse("cluster", rest, ["cache", "out", "threshold", "min-faces", "min-quality", "mode", "max-copy-clusters"], [], []),
                    output, ct).ConfigureAwait(false),
                "status" => await StatusCommand.RunAsync(
                    ParsedArgs.Parse("status", rest, ["cache"], [], []), output).ConfigureAwait(false),
                var other => throw new UsageException($"Unknown command \"{other}\". Run \"photofilter help\"."),
            };
        }
        catch (UsageException ex)
        {
            await output.WriteLineAsync("Error: " + ex.Message).ConfigureAwait(false);
            return ExitCodes.Usage;
        }
        catch (RunAbortedException ex)
        {
            await output.WriteLineAsync(ex.Message).ConfigureAwait(false);
            return ex.ExitCode;
        }
        catch (AiHostException ex)
        {
            await output.WriteLineAsync($"Portal AI Host reported a problem ({ex.Code}). Check the Host window, then run the command again. Everything done so far is saved.").ConfigureAwait(false);
            return ExitCodes.HostUnavailable;
        }
        catch (HttpRequestException)
        {
            await output.WriteLineAsync("Portal AI Host stopped answering. Check that it is running, then run the command again. Everything done so far is saved.").ConfigureAwait(false);
            return ExitCodes.HostUnavailable;
        }
        catch (OperationCanceledException)
        {
            await output.WriteLineAsync("Stopped. What was done so far is saved; run the same command again to continue.").ConfigureAwait(false);
            return ExitCodes.Interrupted;
        }
    }

    public static ConnectSettings ConnectSettingsFrom(ParsedArgs args, HostAnalyserOptions? analyserOptions)
    {
        Uri? url = null;
        if (args.One("host-url") is { } text)
        {
            if (!Uri.TryCreate(text, UriKind.Absolute, out url) || url.Scheme != Uri.UriSchemeHttp || !HostFaceAnalyser.IsLoopback(url))
            {
                throw new UsageException("--host-url must be an http address on this PC, for example http://127.0.0.1:41870");
            }
        }

        return new ConnectSettings
        {
            HostUrl = url,
            PersistToken = !args.Flag("no-token-file"),
            StartHost = !args.Flag("no-start"),
            AnalyserOptions = analyserOptions,
            FaceModelId = args.One("face-model"),
            ApprovalWait = TimeSpan.FromSeconds(args.Long("approval-wait", 300, 1, 3600)),
        };
    }

    /// <summary>The cache holds the faces of your family as numbers. Warn when it sits in a folder that syncs to the cloud.</summary>
    public static void WarnIfSynced(string cacheFolder, TextWriter log)
    {
        foreach (var name in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" })
        {
            if (Environment.GetEnvironmentVariable(name) is { Length: > 0 } root && PathGuard.IsInside(cacheFolder, root))
            {
                log.WriteLine("WARNING: the cache folder is inside OneDrive. It holds face data of your family; keep it in a folder that is not synced to the cloud.");
                return;
            }
        }
    }

    public static string FormatOtherExtensions(ScanResult scan)
    {
        if (scan.OtherExtensions.Count == 0)
        {
            return "none";
        }

        var top = scan.OtherExtensions.OrderByDescending(kv => kv.Value).Take(15).Select(kv => $"{kv.Key} {kv.Value:N0}");
        var more = scan.OtherExtensions.Count - 15;
        return string.Join(", ", top) + (more > 0 ? $", and {more} more types" : "");
    }
}

/// <summary>Connects to the Host the first time a picture really needs analysing, and closes the connection at the end.</summary>
internal sealed class LazyHost(ConnectSettings settings, TextWriter log) : IDisposable
{
    private HostConnection? _connection;

    public async Task<IFaceAnalyser> GetAsync(CancellationToken ct)
    {
        _connection ??= await HostConnector.ConnectAsync(settings, log, ct).ConfigureAwait(false);
        return _connection.Analyser;
    }

    public void Dispose() => _connection?.Dispose();
}
