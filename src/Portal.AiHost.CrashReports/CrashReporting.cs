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
        if (IsTruthy(getEnv(NoCrashReportsVariable)) || IsTruthy(getEnv(PortalNoCrashReportsVariable)))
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

    /// <summary>Sends one handled error (for example a failure the app recovers from). No-op when off.</summary>
    public static void Report(Exception ex)
    {
        if (_enabled)
        {
            SentrySdk.CaptureException(ex);
        }
    }

    internal static void Configure(SentryOptions o)
    {
        o.Dsn = CrashBuildInfo.Dsn;
        o.Release = _version;
        o.Environment = ResolveEnvironment();
        o.SendDefaultPii = false;
        o.ServerName = null;
        o.AutoSessionTracking = false;
        o.MaxBreadcrumbs = 0;
        o.TracesSampleRate = 0;
        o.AttachStacktrace = true;
        o.IsGlobalModeEnabled = true;
        o.StackTraceMode = StackTraceMode.Original;
        o.SetBeforeSend((e, _) => _enabled ? CrashScrubber.Scrub(Tag(e)) : null);
        o.SetBeforeBreadcrumb((_, _) => null);
    }

    private static SentryEvent Tag(SentryEvent e)
    {
        e.SetTag("role", _role);
        return e;
    }
}
