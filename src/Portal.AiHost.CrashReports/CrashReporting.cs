using Sentry;

namespace Portal.AiHost.CrashReports;

/// <summary>
/// Crash reports for the window and the host. Off when the build has no address; otherwise on until the user turns
/// it off. Turning it off takes effect at once (nothing more is sent) and the user is never asked again.
/// </summary>
public static class CrashReporting
{
    private static readonly Lock Gate = new();
    private static volatile bool _enabled;
    private static IDisposable? _sdk;
    private static string _role = "app";
    private static string _version = "0.0.0";

    /// <summary>True when this build carries a crash-report address.</summary>
    public static bool IsAvailable => CrashBuildInfo.Dsn.Length > 0;

    /// <summary>True while reports are being sent.</summary>
    public static bool IsEnabled => _enabled;

    /// <summary>Starts (or leaves off) crash reports for this process. <paramref name="role"/> is "app" or "host".</summary>
    public static void Start(string role, string version, bool enabled)
    {
        lock (Gate)
        {
            _role = role;
            _version = version;
        }

        SetEnabled(enabled);
    }

    /// <summary>Follows the user's choice at once: closes the connection when off, opens it when on.</summary>
    public static void SetEnabled(bool enabled)
    {
        lock (Gate)
        {
            _enabled = enabled && IsAvailable;
            if (_enabled && _sdk is null)
            {
                _sdk = SentrySdk.Init(Configure);
            }
            else if (!_enabled && _sdk is not null)
            {
                var sdk = _sdk;
                _sdk = null;
                try
                {
                    sdk.Dispose();
                }
                catch (Exception)
                {
                    // Closing must never throw into the app.
                }
            }
        }
    }

    /// <summary>Adds an operation-name breadcrumb (no file paths or PII). No-op when off.</summary>
    public static void AddOperationBreadcrumb(string operation, string category = "host.op")
    {
        if (!_enabled || string.IsNullOrWhiteSpace(operation))
        {
            return;
        }

        var safe = CrashScrubber.ScrubOperationName(operation);
        if (safe is null)
        {
            return;
        }

        SentrySdk.AddBreadcrumb(safe, category, level: BreadcrumbLevel.Info);
    }

    /// <summary>Sends one handled error (for example a failure the app recovers from). No-op when off.</summary>
    public static void Report(Exception ex)
    {
        if (_enabled)
        {
            SentrySdk.CaptureException(ex);
        }
    }

    /// <summary>Sends one unhandled error and waits briefly for delivery before the process may exit. No-op when off.</summary>
    public static void CaptureAndFlush(Exception? ex, TimeSpan? timeout = null)
    {
        if (!_enabled || ex is null)
        {
            return;
        }

        try
        {
            SentrySdk.CaptureException(ex);
            SentrySdk.Flush(timeout ?? TimeSpan.FromSeconds(2));
        }
        catch (Exception)
        {
            // Reporting on a crash path must never throw back into the runtime.
        }
    }

    /// <summary>Sends one diagnostic message and waits briefly for delivery. No-op when off.</summary>
    public static void CaptureMessageAndFlush(string? message, SentryLevel level = SentryLevel.Error, TimeSpan? timeout = null)
    {
        if (!_enabled || string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        try
        {
            SentrySdk.CaptureMessage(message, level);
            SentrySdk.Flush(timeout ?? TimeSpan.FromSeconds(2));
        }
        catch (Exception)
        {
            // Reporting on a crash path must never throw back into the runtime.
        }
    }

    /// <summary>
    /// Records an unhandled XAML exception to the local crash log and flushes it synchronously to Sentry.
    /// Returns true when the process is shutting down so leftover UI callbacks do not crash a normal exit.
    /// </summary>
    public static bool HandleXamlUnhandledException(Exception? exception, string? message, bool isShuttingDown) =>
        RouteXamlUnhandledException(
            exception,
            message,
            isShuttingDown,
            static (src, ex, msg) => CrashLog.Write(src, ex, msg),
            static ex => CaptureAndFlush(ex),
            static msg => CaptureMessageAndFlush(msg));

    /// <summary>Records an AppDomain unhandled exception to the local crash log and flushes it synchronously to Sentry.</summary>
    public static void HandleAppDomainUnhandledException(object? exceptionObject, bool isTerminating) =>
        RouteAppDomainUnhandledException(
            exceptionObject,
            isTerminating,
            static (src, ex, msg) => CrashLog.Write(src, ex, msg),
            static ex => CaptureAndFlush(ex),
            static msg => CaptureMessageAndFlush(msg));

    /// <summary>Records an unobserved task exception to the local crash log and adds a safe operation breadcrumb.</summary>
    public static void HandleUnobservedTaskException(AggregateException? exception) =>
        RouteUnobservedTaskException(
            exception,
            static (src, ex, msg) => CrashLog.Write(src, ex, msg),
            static op => AddOperationBreadcrumb(op));

    internal static bool RouteXamlUnhandledException(
        Exception? exception,
        string? message,
        bool isShuttingDown,
        Action<string, Exception?, string?> writeLog,
        Action<Exception?> captureAndFlush,
        Action<string> captureMessageAndFlush)
    {
        writeLog("xaml-unhandled", exception, message);
        if (exception is not null)
        {
            captureAndFlush(exception);
        }
        else if (!string.IsNullOrWhiteSpace(message))
        {
            captureMessageAndFlush(message);
        }

        return isShuttingDown;
    }

    internal static void RouteAppDomainUnhandledException(
        object? exceptionObject,
        bool isTerminating,
        Action<string, Exception?, string?> writeLog,
        Action<Exception?> captureAndFlush,
        Action<string> captureMessageAndFlush)
    {
        var ex = exceptionObject as Exception;
        writeLog("appdomain-unhandled", ex, $"terminating={isTerminating}");
        if (ex is not null)
        {
            captureAndFlush(ex);
        }
        else if (exceptionObject is { } obj)
        {
            captureMessageAndFlush($"AppDomain unhandled {obj.GetType().Name} (terminating={isTerminating})");
        }
    }

    internal static void RouteUnobservedTaskException(
        AggregateException? exception,
        Action<string, Exception?, string?> writeLog,
        Action<string> addBreadcrumb)
    {
        if (exception is null)
        {
            return;
        }

        var inner = exception.Flatten().InnerException ?? exception;
        writeLog("unobserved-task", inner, null);
        addBreadcrumb("unobserved_task:" + inner.GetType().Name);
    }

    internal static void Configure(SentryOptions o)
    {
        o.Dsn = CrashBuildInfo.Dsn;
        o.Release = _version;
        o.Environment = CrashBuildInfo.Environment;
        o.SendDefaultPii = false;
        o.ServerName = null;
        o.AutoSessionTracking = false;
        o.MaxBreadcrumbs = 25;
        o.TracesSampleRate = 0;
        o.AttachStacktrace = true;
        o.IsGlobalModeEnabled = true;
        o.StackTraceMode = StackTraceMode.Original;
        o.AddInAppInclude("Portal.AiHost");
        o.AddInAppInclude("PortalAIHost");
        o.SetBeforeSend((e, _) => _enabled ? CrashScrubber.Scrub(Tag(e)) : null);
        o.SetBeforeBreadcrumb((b, _) => CrashScrubber.ScrubBreadcrumb(b));
    }

    private static SentryEvent Tag(SentryEvent e)
    {
        e.SetTag("role", _role);
        return e;
    }
}
