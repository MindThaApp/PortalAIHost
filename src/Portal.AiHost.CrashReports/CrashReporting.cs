using System.Reflection;
using Sentry;

namespace Portal.AiHost.CrashReports;

/// <summary>
/// Crash reports for the window and the host. Off when the build has no address; otherwise on until the user turns
/// it off. Turning it off takes effect at once (nothing more is sent) and the user is never asked again.
/// Test runs, data-root runs, and headless/smoke runs never send events to production Sentry.
/// </summary>
public static class CrashReporting
{
    public const string NoCrashReportsVariable = "NO_CRASH_REPORTS";
    public const string PortalNoCrashReportsVariable = "PORTALAIHOST_NO_CRASH_REPORTS";
    public const string OfflineVariable = "PORTALAIHOST_OFFLINE";
    public const string TestRootVariable = "PORTALAIHOST_TEST_DATA_ROOT";
    public const string TestTrayVariable = "PORTALAIHOST_TEST_TRAY";
    public const string EnvironmentOverrideVariable = "PORTALAIHOST_SENTRY_ENVIRONMENT";

    private static readonly Lock Gate = new();
    private static volatile bool _enabled;
    private static IDisposable? _sdk;
    private static string _role = "app";
    private static string _version = "0.0.0";

    /// <summary>True when this build carries a crash-report address and is not suppressed by test/harness settings.</summary>
    public static bool IsAvailable => CrashBuildInfo.Dsn.Length > 0 && !IsSuppressed();

    /// <summary>True while reports are being sent.</summary>
    public static bool IsEnabled => _enabled;

    /// <summary>
    /// True when crash reporting must stay off: explicit NO_CRASH_REPORTS opt-out, test data-root isolation,
    /// headless/UI-smoke harness switches, or running inside a test/smoke/soak runner process.
    /// </summary>
    internal static bool IsSuppressed(
        Func<string, string?>? env = null,
        IReadOnlyList<string>? args = null,
        string? entryAssemblyName = null)
    {
        var getEnv = env ?? Environment.GetEnvironmentVariable;
        if (IsTruthy(getEnv(NoCrashReportsVariable))
            || IsTruthy(getEnv(PortalNoCrashReportsVariable))
            || IsTruthy(getEnv(OfflineVariable)))
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(getEnv(TestRootVariable)) || !string.IsNullOrWhiteSpace(getEnv(TestTrayVariable)))
        {
            return true;
        }

        var cmdArgs = args ?? Environment.GetCommandLineArgs();
        foreach (var raw in cmdArgs)
        {
            if (IsHarnessFlag(raw))
            {
                return true;
            }
        }

        var entry = entryAssemblyName ?? Assembly.GetEntryAssembly()?.GetName().Name;
        if (!string.IsNullOrEmpty(entry) &&
            (entry.EndsWith(".Tests", StringComparison.OrdinalIgnoreCase)
             || entry.EndsWith(".Smoke", StringComparison.OrdinalIgnoreCase)
             || entry.EndsWith(".Soak", StringComparison.OrdinalIgnoreCase)
             || entry.Equals("testhost", StringComparison.OrdinalIgnoreCase)
             || entry.StartsWith("xunit.", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// Resolves the Sentry environment name: explicit <c>PORTALAIHOST_SENTRY_ENVIRONMENT</c> if set,
    /// <c>"test"</c> under test/harness contexts, otherwise the build's configured environment (<c>dev</c> or <c>store</c>).
    /// </summary>
    internal static string ResolveEnvironment(
        Func<string, string?>? env = null,
        IReadOnlyList<string>? args = null,
        string? entryAssemblyName = null)
    {
        var getEnv = env ?? Environment.GetEnvironmentVariable;
        if (getEnv(EnvironmentOverrideVariable) is { Length: > 0 } explicitEnv)
        {
            return explicitEnv.Trim();
        }

        return IsSuppressed(getEnv, args, entryAssemblyName) ? "test" : CrashBuildInfo.Environment;
    }

    private static bool IsTruthy(string? value) =>
        string.Equals(value?.Trim(), "1", StringComparison.Ordinal)
        || string.Equals(value?.Trim(), "true", StringComparison.OrdinalIgnoreCase);

    private static bool IsHarnessFlag(string? arg)
    {
        if (string.IsNullOrWhiteSpace(arg))
        {
            return false;
        }

        var a = arg.Trim();
        return a.Equals("--data-root", StringComparison.OrdinalIgnoreCase)
               || a.StartsWith("--data-root=", StringComparison.OrdinalIgnoreCase)
               || a.Equals("--fake", StringComparison.OrdinalIgnoreCase)
               || a.StartsWith("--fake=", StringComparison.OrdinalIgnoreCase)
               || a.Equals("--skip-first-run", StringComparison.OrdinalIgnoreCase)
               || a.Equals("--offscreen", StringComparison.OrdinalIgnoreCase)
               || a.Equals("--no-activate", StringComparison.OrdinalIgnoreCase)
               || a.Equals("--no-crash-reports", StringComparison.OrdinalIgnoreCase)
               || a.Equals("--offline", StringComparison.OrdinalIgnoreCase)
               || a.Equals("--shot-dir", StringComparison.OrdinalIgnoreCase)
               || a.StartsWith("--shot-dir=", StringComparison.OrdinalIgnoreCase)
               || a.Equals("--state-dir", StringComparison.OrdinalIgnoreCase)
               || a.StartsWith("--state-dir=", StringComparison.OrdinalIgnoreCase);
    }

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
        o.Debug = false;
        o.Release = _version;
        o.Environment = ResolveEnvironment();
        o.SendDefaultPii = false;
        o.IsEnvironmentUser = false;
        o.ServerName = null;
        o.AutoSessionTracking = false;
        o.SendClientReports = false;
        o.ReportAssembliesMode = ReportAssembliesMode.None;
        o.MaxBreadcrumbs = 25;
        o.MaxAttachmentSize = 0;
        o.TracesSampleRate = 0;
        o.ProfilesSampleRate = 0;
        o.CaptureFailedRequests = false;
        o.DisableSentryHttpMessageHandler = true;
        o.EnableLogs = false;
        o.EnableSpotlight = false;
        o.EnableScopeSync = false;
        o.EnableBackpressureHandling = false;
        o.PropagateTraceparent = false;
        o.AttachStacktrace = true;
        o.IsGlobalModeEnabled = true;
        o.StackTraceMode = StackTraceMode.Original;
        o.CacheDirectoryPath = null;
        o.DisableFileWrite = true;
        o.DisableUnobservedTaskExceptionCapture();
        o.AddInAppInclude("Portal.AiHost");
        o.AddInAppInclude("PortalAIHost");
        o.SetBeforeSend(BeforeSend);
        o.SetBeforeBreadcrumb(BeforeBreadcrumb);
        o.SetBeforeSendTransaction(static _ => null);
        o.SetBeforeSendFeedback(static _ => null);
        o.SetBeforeSendLog(static _ => null);
        o.SetBeforeSendMetric(static _ => null);
    }

    internal static SentryEvent? BeforeSend(SentryEvent e, SentryHint hint)
    {
        hint.Attachments.Clear();
        if (!_enabled)
        {
            return null;
        }

        try
        {
            return CrashScrubber.Scrub(Tag(e));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    internal static Breadcrumb? BeforeBreadcrumb(Breadcrumb b, SentryHint _)
    {
        if (!_enabled)
        {
            return null;
        }

        try
        {
            return CrashScrubber.ScrubBreadcrumb(b);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    private static SentryEvent Tag(SentryEvent e)
    {
        e.SetTag("role", _role);
        return e;
    }
}
