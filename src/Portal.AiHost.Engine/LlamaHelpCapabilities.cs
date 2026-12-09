using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Portal.AiHost.Engine;

/// <summary>
/// CLI flags and loading-mode values supported by a specific <c>llama-server</c> binary,
/// discovered by parsing <c>llama-server --help</c> once per binary build.
/// </summary>
public sealed class LlamaEngineCapabilities
{
    public LlamaEngineCapabilities(
        IReadOnlySet<string> supportedFlags,
        IReadOnlySet<string> supportedLoadModes)
    {
        SupportedFlags = supportedFlags;
        SupportedLoadModes = supportedLoadModes;
    }

    public IReadOnlySet<string> SupportedFlags { get; }
    public IReadOnlySet<string> SupportedLoadModes { get; }

    public bool Supports(string flag) =>
        !string.IsNullOrEmpty(flag) && SupportedFlags.Contains(flag);

    public bool SupportsAny(params string[] flags)
    {
        foreach (var flag in flags)
        {
            if (Supports(flag))
            {
                return true;
            }
        }

        return false;
    }

    public string? FirstSupported(params string[] flags)
    {
        foreach (var flag in flags)
        {
            if (Supports(flag))
            {
                return flag;
            }
        }

        return null;
    }

    public bool SupportsLoadMode(string mode) =>
        Supports("--load-mode")
        && (SupportedLoadModes.Count == 0 || SupportedLoadModes.Contains(mode));

    public bool SupportsVisionMmproj => SupportsAny("--mmproj", "-mm");
    public bool SupportsJinja => Supports("--jinja");
    public bool SupportsGrammar => SupportsAny("--grammar", "--grammar-file");
    public bool SupportsJsonSchema => SupportsAny("--json-schema", "-j");
    public bool SupportsToolCallingAndGrammar => SupportsJinja && (SupportsGrammar || SupportsJsonSchema);
    public bool SupportsEmbeddings => SupportsAny("--embeddings", "--embedding");
    public bool SupportsRerank => SupportsAny("--rerank", "--reranking");
    public bool SupportsRouterMode => Supports("--models-dir") && Supports("--models-max");
    public bool SupportsSpeculativeDraft => SupportsAny("--model-draft", "--spec-draft-model", "-md");

    public Portal.AiHost.Contracts.LlamaEngineFeatureCapabilities ToFeatureCapabilities() => new()
    {
        Probed = SupportedFlags.Count > 0,
        VisionMmproj = SupportsVisionMmproj,
        ToolCallingAndGrammar = SupportsToolCallingAndGrammar,
        Embeddings = SupportsEmbeddings,
        Rerank = SupportsRerank,
        EmbeddingsAndRerank = SupportsEmbeddings && SupportsRerank,
        RouterMode = SupportsRouterMode,
        SpeculativeDecoding = SupportsSpeculativeDraft,
    };

    /// <summary>
    /// Selects the <c>--load-mode</c> value to pass to <c>llama-server</c>.
    /// Defaults to <c>dio</c> -> <c>none</c> -> <c>mmap</c> -> <c>auto</c> (skipping <c>dio</c> when <paramref name="allowDirectIo"/> is false),
    /// while honouring an explicit non-default <paramref name="requestedMode"/> (such as <c>mmap</c>) when supported.
    /// </summary>
    public string? SelectLoadMode(string? requestedMode, bool allowDirectIo = true)
    {
        if (!Supports("--load-mode"))
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(requestedMode)
            && !string.Equals(requestedMode, "dio", StringComparison.OrdinalIgnoreCase)
            && SupportsLoadMode(requestedMode))
        {
            return requestedMode;
        }

        if (allowDirectIo && SupportsLoadMode("dio"))
        {
            return "dio";
        }

        if (SupportsLoadMode("none"))
        {
            return "none";
        }

        if (SupportsLoadMode("mmap"))
        {
            return "mmap";
        }

        return SupportsLoadMode("auto") ? "auto" : null;
    }
}

/// <summary>Parses <c>llama-server --help</c> output into <see cref="LlamaEngineCapabilities"/>.</summary>
public static partial class LlamaHelpParser
{
    [GeneratedRegex(@"^(?<flag>--?[A-Za-z0-9][A-Za-z0-9\-]*)(?:,|$)")]
    private static partial Regex FlagTokenRegex();

    [GeneratedRegex(@"^\s{10,}-\s+(?<mode>[a-z0-9+_-]+)\s*:")]
    private static partial Regex LoadModeValueRegex();

    public static LlamaEngineCapabilities Parse(string helpText)
    {
        var flags = new HashSet<string>(StringComparer.Ordinal);
        var loadModes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (string.IsNullOrWhiteSpace(helpText))
        {
            return new LlamaEngineCapabilities(flags, loadModes);
        }

        var inLoadModeBlock = false;
        using var reader = new StringReader(helpText);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            // Description lines in llama-server --help are heavily indented (typically 40 spaces).
            // Option definition lines start at column 0 (or at most 2 spaces in older builds) with '-' followed by a letter/digit.
            if (line.Length == 0)
            {
                inLoadModeBlock = false;
                continue;
            }

            if (inLoadModeBlock && char.IsWhiteSpace(line[0]))
            {
                var modeMatch = LoadModeValueRegex().Match(line);
                if (modeMatch.Success)
                {
                    loadModes.Add(modeMatch.Groups["mode"].Value);
                }

                continue;
            }

            var leadingSpaces = CountLeadingSpaces(line);
            if (leadingSpaces > 2)
            {
                continue;
            }

            var trimmed = line.AsSpan(leadingSpaces).TrimEnd();
            if (trimmed.IsEmpty || trimmed[0] != '-' || (trimmed.Length > 1 && trimmed[1] == ' '))
            {
                inLoadModeBlock = false;
                continue;
            }

            // Section headers like "----- common params -----" start with multiple dashes and spaces.
            if (trimmed.StartsWith("---", StringComparison.Ordinal))
            {
                inLoadModeBlock = false;
                continue;
            }

            var parsedAnyOnLine = false;
            var sawLoadModeOnLine = false;
            var span = trimmed.ToString();
            var idx = 0;
            while (idx < span.Length)
            {
                while (idx < span.Length && char.IsWhiteSpace(span[idx]))
                {
                    idx++;
                }

                if (idx >= span.Length)
                {
                    break;
                }

                var nextWs = idx;
                while (nextWs < span.Length && !char.IsWhiteSpace(span[nextWs]))
                {
                    nextWs++;
                }

                var token = span[idx..nextWs];
                var m = FlagTokenRegex().Match(token);
                if (!m.Success)
                {
                    break;
                }

                var flag = m.Groups["flag"].Value;
                flags.Add(flag);
                parsedAnyOnLine = true;
                if (flag is "--load-mode" or "-lm")
                {
                    sawLoadModeOnLine = true;
                }

                idx = nextWs;
                if (!token.EndsWith(','))
                {
                    // Check if the next non-whitespace token is another comma-joined alias or a value/description.
                    // In llama-server --help, comma-joined aliases always end the preceding token with ','.
                    break;
                }
            }

            inLoadModeBlock = parsedAnyOnLine && sawLoadModeOnLine;
        }

        return new LlamaEngineCapabilities(flags, loadModes);
    }

    private static int CountLeadingSpaces(string s)
    {
        var i = 0;
        while (i < s.Length && s[i] == ' ')
        {
            i++;
        }

        return i;
    }
}

public interface ILlamaCapabilitiesProvider
{
    Task<LlamaEngineCapabilities?> GetCapabilitiesAsync(string exePath, CancellationToken ct);
}

/// <summary>
/// Launches <c>llama-server --help</c> at most once per engine binary build (path + size + UTC mtime)
/// and caches the parsed <see cref="LlamaEngineCapabilities"/>.
/// </summary>
public sealed class LlamaCapabilitiesCache : ILlamaCapabilitiesProvider
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);
    public static LlamaCapabilitiesCache Shared { get; } = new();

    private readonly ConcurrentDictionary<string, LlamaEngineCapabilities> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeSpan _timeout;

    public LlamaCapabilitiesCache(TimeSpan? timeout = null)
    {
        _timeout = timeout ?? DefaultTimeout;
    }

    public static string? BuildKeyForFile(string exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            return null;
        }

        try
        {
            var full = Path.GetFullPath(exePath);
            var info = new FileInfo(full);
            return $"{full}|{info.Length.ToString(CultureInfo.InvariantCulture)}|{info.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture)}";
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    public async Task<LlamaEngineCapabilities?> GetCapabilitiesAsync(string exePath, CancellationToken ct)
    {
        var key = BuildKeyForFile(exePath);
        if (key is null)
        {
            return null;
        }

        if (_cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var gate = _locks.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_cache.TryGetValue(key, out cached))
            {
                return cached;
            }

            var caps = await ProbeHelpAsync(exePath, _timeout, ct).ConfigureAwait(false);
            if (caps is not null && caps.SupportedFlags.Count > 0)
            {
                _cache[key] = caps;
                return caps;
            }

            return null;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Warms the cache at startup for any existing engine binaries.</summary>
    public async Task WarmUpAsync(IEnumerable<string> exePaths, EngineLogWriter? log, CancellationToken ct)
    {
        foreach (var exe in exePaths)
        {
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
            {
                continue;
            }

            try
            {
                var caps = await GetCapabilitiesAsync(exe, ct).ConfigureAwait(false);
                if (caps is not null)
                {
                    var loadMode = caps.SelectLoadMode(null) is { } mode ? $"--load-mode {mode}"
                        : caps.Supports("--no-mmap") ? "--no-mmap"
                        : "default";
                    log?.WriteLine("capabilities",
                        $"exe={Path.GetFileName(Path.GetDirectoryName(exe) ?? "")}/{Path.GetFileName(exe)} flags={caps.SupportedFlags.Count} loadMode={loadMode}");
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                log?.WriteLine("capabilities", $"probe failed for {Path.GetFileName(exe)}: {ex.Message}");
            }
        }
    }

    public static async Task<LlamaEngineCapabilities?> ProbeHelpAsync(string exePath, TimeSpan timeout, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            return null;
        }

        var psi = new ProcessStartInfo(exePath, "--help")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(exePath)!,
        };

        Process? proc = null;
        try
        {
            proc = Process.Start(psi);
            if (proc is null)
            {
                return null;
            }

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            var outTask = proc.StandardOutput.ReadToEndAsync(cts.Token);
            var errTask = proc.StandardError.ReadToEndAsync(cts.Token);
            await proc.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            var stdout = await outTask.ConfigureAwait(false);
            var stderr = await errTask.ConfigureAwait(false);
            if (proc.ExitCode != 0)
            {
                return null;
            }

            var caps = LlamaHelpParser.Parse(stdout + "\n" + stderr);
            return caps.SupportedFlags.Count > 0 ? caps : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or OperationCanceledException)
        {
            return null;
        }
        finally
        {
            if (proc is not null)
            {
                try
                {
                    if (!proc.HasExited)
                    {
                        proc.Kill(true);
                    }
                }
                catch (InvalidOperationException)
                {
                }
                catch (System.ComponentModel.Win32Exception)
                {
                }

                proc.Dispose();
            }
        }
    }
}
