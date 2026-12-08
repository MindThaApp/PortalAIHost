using System.Globalization;
using System.Text;

namespace Portal.AiHost.CrashReports;

/// <summary>
/// Synchronous local-only crash log (<c>crash.log</c> in the configured logs folder). Written before Sentry flush
/// so fatal crashes leave a local trace even if the process terminates before network delivery finishes. Never throws.
/// </summary>
public static class CrashLog
{
    private const long MaxBytes = 512 * 1024;
    private static readonly Lock Gate = new();
    private static string? _directory;

    /// <summary>Sets the directory where <c>crash.log</c> is written. Null disables local crash logging.</summary>
    public static void Configure(string? logsDirectory)
    {
        lock (Gate)
        {
            _directory = string.IsNullOrWhiteSpace(logsDirectory) ? null : logsDirectory;
        }
    }

    /// <summary>Full path to the active <c>crash.log</c>, or null if unconfigured.</summary>
    public static string? FilePath
    {
        get
        {
            lock (Gate)
            {
                return _directory is null ? null : Path.Combine(_directory, "crash.log");
            }
        }
    }

    /// <summary>Appends one crash entry synchronously. Returns false if unconfigured or writing failed.</summary>
    public static bool Write(string source, Exception? error, string? message = null)
    {
        try
        {
            lock (Gate)
            {
                if (_directory is null)
                {
                    return false;
                }

                Directory.CreateDirectory(_directory);
                var path = Path.Combine(_directory, "crash.log");
                if (File.Exists(path) && new FileInfo(path).Length > MaxBytes)
                {
                    var old = Path.Combine(_directory, "crash.old.log");
                    File.Move(path, old, overwrite: true);
                }

                var sb = new StringBuilder()
                    .Append(DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture))
                    .Append(' ')
                    .Append(source);
                if (!string.IsNullOrWhiteSpace(message))
                {
                    sb.Append(" | ").Append(message);
                }

                sb.AppendLine();
                if (error is not null)
                {
                    sb.AppendLine(error.ToString());
                }

                File.AppendAllText(path, sb.ToString(), Encoding.UTF8);
                return true;
            }
        }
        catch (Exception)
        {
            return false;
        }
    }
}
