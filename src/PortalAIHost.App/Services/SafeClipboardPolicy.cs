using System.Runtime.InteropServices;

namespace PortalAIHost.App.Services;

/// <summary>
/// Non-blocking clipboard retry policy: yields asynchronously between busy-clipboard retries and
/// swallows transient WinRT/COM clipboard failures so the UI thread never blocks or crashes.
/// </summary>
public static class SafeClipboardPolicy
{
    public const int DefaultMaxAttempts = 3;
    public const int DefaultRetryDelayMs = 40;

    /// <summary>Runs a clipboard write action with asynchronous retry on transient busy/access errors.</summary>
    public static async Task<bool> RunWithRetryAsync(
        Func<bool> attempt,
        int maxAttempts = DefaultMaxAttempts,
        int retryDelayMs = DefaultRetryDelayMs,
        Func<int, Task>? delay = null)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        var attempts = Math.Max(1, maxAttempts);
        var wait = delay ?? (ms => Task.Delay(ms));

        for (var i = 0; i < attempts; i++)
        {
            try
            {
                if (attempt()) return true;
            }
            catch (Exception ex) when (IsTransientClipboardException(ex))
            {
            }

            if (i + 1 < attempts && retryDelayMs > 0)
            {
                await wait(retryDelayMs);
            }
        }

        return false;
    }

    /// <summary>Reads clipboard content asynchronously without throwing on busy or restricted clipboards.</summary>
    public static async Task<T?> ReadSafelyAsync<T>(
        Func<Task<T?>> read,
        int maxAttempts = 2,
        int retryDelayMs = 30,
        Func<int, Task>? delay = null) where T : class
    {
        ArgumentNullException.ThrowIfNull(read);
        var attempts = Math.Max(1, maxAttempts);
        var wait = delay ?? (ms => Task.Delay(ms));

        for (var i = 0; i < attempts; i++)
        {
            try
            {
                return await read();
            }
            catch (Exception ex) when (IsTransientClipboardException(ex))
            {
            }

            if (i + 1 < attempts && retryDelayMs > 0)
            {
                await wait(retryDelayMs);
            }
        }

        return null;
    }

    public static bool IsTransientClipboardException(Exception ex) =>
        ex is COMException or InvalidOperationException or UnauthorizedAccessException;
}
