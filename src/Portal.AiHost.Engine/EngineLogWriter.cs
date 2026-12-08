using System.Globalization;
using System.Text;

namespace Portal.AiHost.Engine;

/// <summary>
/// Thread-safe rotating engine log writer under <c>&lt;HostDataRoot&gt;\logs\engine-*.log</c>.
/// Enforces a strict size/count cap (default 10 MB x 5 files) and never writes prompt content or secrets.
/// </summary>
public sealed class EngineLogWriter
{
    public const long DefaultMaxFileBytes = 10L * 1024 * 1024;
    public const int DefaultMaxFiles = 5;

    private readonly string _directory;
    private readonly long _maxFileBytes;
    private readonly int _maxFiles;
    private readonly TimeProvider _time;
    private readonly object _gate = new();

    public EngineLogWriter(
        string logsDirectory,
        long maxFileBytes = DefaultMaxFileBytes,
        int maxFiles = DefaultMaxFiles,
        TimeProvider? time = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(logsDirectory);
        _directory = Path.GetFullPath(logsDirectory);
        _maxFileBytes = Math.Max(1024, maxFileBytes);
        _maxFiles = Math.Clamp(maxFiles, 1, 20);
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Directory containing <c>engine-1.log</c> .. <c>engine-N.log</c>.</summary>
    public string LogsDirectory => _directory;

    /// <summary>Path to the active engine log file (<c>engine-1.log</c>).</summary>
    public string CurrentLogPath => FilePathFor(1);

    /// <summary>Writes a pre-check, launch, exit, or error line with timestamp and category.</summary>
    public void WriteLine(string category, string? line)
    {
        if (string.IsNullOrWhiteSpace(line) || OutputRing.IsSensitive(line))
        {
            return;
        }

        var sanitized = Sanitize(line);
        var entry = string.Create(
            CultureInfo.InvariantCulture,
            $"{_time.GetUtcNow():yyyy-MM-ddTHH:mm:ss.fffZ} [{category}] {sanitized}{Environment.NewLine}");

        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(_directory);
                var current = FilePathFor(1);
                var existingBytes = File.Exists(current) ? new FileInfo(current).Length : 0;
                var entryBytes = Encoding.UTF8.GetByteCount(entry);
                if (existingBytes > 0 && existingBytes + entryBytes > _maxFileBytes)
                {
                    RotateLocked();
                }

                File.AppendAllText(current, entry, Encoding.UTF8);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>Formats and logs an exact process command line while keeping API keys/tokens excluded.</summary>
    public void WriteCommand(string category, string executable, IReadOnlyList<string> args)
    {
        var sb = new StringBuilder();
        sb.Append(QuoteIfNeeded(executable));
        var redactNext = false;
        foreach (var arg in args)
        {
            sb.Append(' ');
            if (redactNext)
            {
                sb.Append("<redacted>");
                redactNext = false;
                continue;
            }

            if (string.Equals(arg, "--api-key", StringComparison.OrdinalIgnoreCase))
            {
                redactNext = true;
            }

            sb.Append(QuoteIfNeeded(arg));
        }

        WriteLine(category, sb.ToString());
    }

    private string FilePathFor(int index) => Path.Combine(_directory, $"engine-{index}.log");

    private void RotateLocked()
    {
        var oldest = FilePathFor(_maxFiles);
        if (File.Exists(oldest))
        {
            File.Delete(oldest);
        }

        for (var i = _maxFiles - 1; i >= 1; i--)
        {
            var src = FilePathFor(i);
            if (!File.Exists(src))
            {
                continue;
            }

            var dst = FilePathFor(i + 1);
            File.Move(src, dst, overwrite: true);
        }
    }

    private static string QuoteIfNeeded(string value) =>
        value.IndexOfAny([' ', '\t', '"']) >= 0
            ? '"' + value.Replace("\"", "\\\"", StringComparison.Ordinal) + '"'
            : value;

    private static string Sanitize(string line) =>
        line.Length > 1000 ? line[..1000] : line;
}
