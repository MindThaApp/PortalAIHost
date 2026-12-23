using System.Collections;
using System.Reflection;
using CrashPrivacy;
using Portal.AiHost.CrashReports;
using Sentry;
using Sentry.Protocol;

namespace Portal.AiHost.CrashReports.Tests;

public sealed class CrashReportingTests : IDisposable
{
    private static SentryEvent Scrub(SentryEvent e)
    {
        CrashSentryScrubber.Scrub(e, CrashReportRedactor.ForThisPc());
        return e;
    }
    private readonly string _tempDir = Path.Combine(
        Path.GetTempPath(),
        "portal-crash-reporting-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        CrashLog.Configure(null);
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void Configure_sets_AttachStacktrace_and_InAppInclude_for_Portal_assemblies()
    {
        var opts = new SentryOptions();
        CrashReporting.Configure(opts);

        Assert.True(opts.AttachStacktrace);
        Assert.False(opts.SendDefaultPii);
        Assert.False(opts.AutoSessionTracking);
        Assert.Equal(StackTraceMode.Original, opts.StackTraceMode);

        var prop = typeof(SentryOptions).GetProperty("InAppInclude", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.NotNull(prop);
        var rawIncludes = Assert.IsAssignableFrom<IEnumerable>(prop!.GetValue(opts));
        var includes = rawIncludes.Cast<object>().Select(x => x.ToString() ?? string.Empty).ToList();
        Assert.Contains(includes, s => s.Contains("Portal.AiHost", StringComparison.Ordinal));
        Assert.Contains(includes, s => s.Contains("PortalAIHost", StringComparison.Ordinal));
    }

    [Fact]
    public void Scrub_preserves_PathMap_frame_paths_and_redacts_local_frame_paths()
    {
        var e = new SentryEvent
        {
            SentryExceptions =
            [
                new SentryException
                {
                    Type = "InvalidOperationException",
                    Value = "secret",
                    Stacktrace = new SentryStackTrace
                    {
                        Frames =
                        [
                            new SentryStackFrame
                            {
                                Function = "App.OnUnhandled",
                                AbsolutePath = @"C:\Workspace\SampleRepo\src\PortalAIHost.App\App.xaml.cs",
                                FileName = @"/_/src/PortalAIHost.App/App.xaml.cs",
                                ContextLine = "secret();",
                            },
                            new SentryStackFrame
                            {
                                Function = "Helper.Run",
                                AbsolutePath = @"C:\Users\Alice\repo\src\Helper.cs",
                                FileName = @"C:\Users\Alice\repo\src\Helper.cs",
                                ContextLine = "var x = 1;",
                            },
                        ],
                    },
                },
            ],
        };

        var scrubbed = Scrub(e);
        var frames = scrubbed.SentryExceptions!.Single().Stacktrace!.Frames;

        Assert.Null(frames[0].AbsolutePath);
        Assert.Null(frames[0].ContextLine);
        Assert.Equal("/_/src/PortalAIHost.App/App.xaml.cs", frames[0].FileName);

        Assert.Null(frames[1].AbsolutePath);
        Assert.Null(frames[1].ContextLine);
        Assert.Equal(CrashReportRedactor.PathToken, frames[1].FileName);
    }

    [Fact]
    public void Scrub_preserves_and_redacts_CaptureMessage_payload_and_SentryThreads()
    {
        var e = new SentryEvent
        {
            Message = new SentryMessage
            {
                Message = @"Host startup check failed for me@example.com at 'C:\Users\Alice\AppData\Local\file.txt'",
                Formatted = @"Host startup check failed for me@example.com at 'C:\Users\Alice\AppData\Local\file.txt'",
            },
            SentryThreads =
            [
                new SentryThread
                {
                    Name = @"Worker C:\Users\Alice\work",
                    Stacktrace = new SentryStackTrace
                    {
                        Frames =
                        [
                            new SentryStackFrame
                            {
                                Function = "Worker.Tick",
                                AbsolutePath = @"C:\Users\Alice\src\Worker.cs",
                                FileName = @"/_/src/Portal.AiHost.Core/Worker.cs",
                                ContextLine = "secret",
                            },
                            new SentryStackFrame
                            {
                                Function = "External.Call",
                                AbsolutePath = @"D:\Builds\Vendor\Lib.cs",
                                FileName = @"D:\Builds\Vendor\Lib.cs",
                            },
                        ],
                    },
                },
            ],
            DebugImages =
            [
                new DebugImage
                {
                    CodeFile = @"C:\Users\Alice\bin\PortalAIHost.App.dll",
                    DebugFile = @"C:\Users\Alice\bin\PortalAIHost.App.pdb",
                },
            ],
        };

        var scrubbed = Scrub(e);

        Assert.NotNull(scrubbed.Message);
        Assert.Contains("Host startup check failed for <email> at '<path>", scrubbed.Message!.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Alice", scrubbed.Message.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("me@example.com", scrubbed.Message.Formatted, StringComparison.OrdinalIgnoreCase);

        var thread = Assert.Single(scrubbed.SentryThreads!);
        Assert.DoesNotContain("Alice", thread.Name, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(CrashReportRedactor.PathToken, thread.Name, StringComparison.Ordinal);
        var frames = thread.Stacktrace!.Frames;
        Assert.Null(frames[0].AbsolutePath);
        Assert.Null(frames[0].ContextLine);
        Assert.Equal("/_/src/Portal.AiHost.Core/Worker.cs", frames[0].FileName);
        Assert.Null(frames[1].AbsolutePath);
        Assert.Equal(CrashReportRedactor.PathToken, frames[1].FileName);

        Assert.Empty(scrubbed.DebugImages!);
    }

    [Fact]
    public void CrashLog_writes_synchronously_when_configured_and_noops_when_unconfigured()
    {
        CrashLog.Configure(null);
        Assert.False(CrashLog.Write("xaml-unhandled", new InvalidOperationException("before-config")));

        var logsDir = Path.Combine(_tempDir, "logs");
        CrashLog.Configure(logsDir);
        Assert.True(CrashLog.Write("xaml-unhandled", new InvalidOperationException("boom"), "details"));
        Assert.NotNull(CrashLog.FilePath);
        Assert.True(File.Exists(CrashLog.FilePath));

        var content = File.ReadAllText(CrashLog.FilePath!);
        Assert.Contains("xaml-unhandled | details", content, StringComparison.Ordinal);
        Assert.Contains("InvalidOperationException: boom", content, StringComparison.Ordinal);
    }

    [Fact]
    public void RouteXamlUnhandledException_records_flushes_and_only_marks_handled_during_shutdown()
    {
        var logs = new List<(string Src, Exception? Ex, string? Msg)>();
        var flushed = new List<Exception?>();
        var msgs = new List<string>();
        var boom = new InvalidOperationException("ui crash");

        var handledActive = CrashReporting.RouteXamlUnhandledException(
            boom,
            "ui crash",
            isShuttingDown: false,
            (s, e, m) => logs.Add((s, e, m)),
            ex => flushed.Add(ex),
            msg => msgs.Add(msg));

        Assert.False(handledActive);
        Assert.Single(logs);
        Assert.Equal("xaml-unhandled", logs[0].Src);
        Assert.Same(boom, Assert.Single(flushed));
        Assert.Empty(msgs);

        var handledShutdown = CrashReporting.RouteXamlUnhandledException(
            null,
            "stowed HRESULT 0x80070057 for Helena",
            isShuttingDown: true,
            (s, e, m) => logs.Add((s, e, m)),
            ex => flushed.Add(ex),
            msg => msgs.Add(msg));

        Assert.True(handledShutdown);
        Assert.Equal(2, logs.Count);
        Assert.Single(msgs);
        Assert.Equal("stowed HRESULT 0x80070057 for Helena", logs[1].Msg);
        Assert.Equal("XAML unhandled, no exception object 0x80070057", msgs[0]);
    }

    [Fact]
    public void RouteAppDomainAndUnobservedTask_record_and_flush_cleanly()
    {
        var logs = new List<(string Src, Exception? Ex, string? Msg)>();
        var flushed = new List<Exception?>();
        var msgs = new List<string>();
        var breadcrumbs = new List<string>();

        var domainEx = new ApplicationException("fatal");
        CrashReporting.RouteAppDomainUnhandledException(
            domainEx,
            isTerminating: true,
            (s, e, m) => logs.Add((s, e, m)),
            ex => flushed.Add(ex),
            msg => msgs.Add(msg));

        Assert.Single(logs);
        Assert.Equal("appdomain-unhandled", logs[0].Src);
        Assert.Equal("terminating=True", logs[0].Msg);
        Assert.Same(domainEx, Assert.Single(flushed));
        Assert.Empty(msgs);

        var agg = new AggregateException(new TimeoutException("timed out"));
        CrashReporting.RouteUnobservedTaskException(
            agg,
            (s, e, m) => logs.Add((s, e, m)),
            op => breadcrumbs.Add(op));

        Assert.Equal(2, logs.Count);
        Assert.Equal("unobserved-task", logs[1].Src);
        Assert.IsType<TimeoutException>(logs[1].Ex);
        Assert.Equal("unobserved_task:TimeoutException", Assert.Single(breadcrumbs));
    }

    [Fact]
    public void RouteAppDomainUnhandledException_handles_non_exception_and_null_objects()
    {
        var logs = new List<(string Src, Exception? Ex, string? Msg)>();
        var flushed = new List<Exception?>();
        var msgs = new List<string>();

        CrashReporting.RouteAppDomainUnhandledException(
            "non-cls-error",
            isTerminating: false,
            (s, e, m) => logs.Add((s, e, m)),
            ex => flushed.Add(ex),
            msg => msgs.Add(msg));

        Assert.Single(logs);
        Assert.Null(logs[0].Ex);
        Assert.Equal("terminating=False", logs[0].Msg);
        Assert.Empty(flushed);
        Assert.Equal("AppDomain unhandled String (terminating=False)", Assert.Single(msgs));

        CrashReporting.RouteAppDomainUnhandledException(
            null,
            isTerminating: true,
            (s, e, m) => logs.Add((s, e, m)),
            ex => flushed.Add(ex),
            msg => msgs.Add(msg));

        Assert.Equal(2, logs.Count);
        Assert.Empty(flushed);
        Assert.Single(msgs);
    }

    [Fact]
    public void RouteUnobservedTaskException_null_is_safe_noop()
    {
        var logs = 0;
        var breadcrumbs = 0;

        CrashReporting.RouteUnobservedTaskException(
            null,
            (_, _, _) => logs++,
            _ => breadcrumbs++);

        Assert.Equal(0, logs);
        Assert.Equal(0, breadcrumbs);
    }

    [Fact]
    public void CrashLog_rotates_when_log_exceeds_max_size()
    {
        var logsDir = Path.Combine(_tempDir, "rotate-logs");
        Directory.CreateDirectory(logsDir);
        CrashLog.Configure(logsDir);

        var logPath = CrashLog.FilePath!;
        File.WriteAllText(logPath, new string('x', 513 * 1024));

        Assert.True(CrashLog.Write("xaml-unhandled", new InvalidOperationException("after-rotate"), "fresh"));

        var oldPath = Path.Combine(logsDir, "crash.old.log");
        Assert.True(File.Exists(oldPath));
        Assert.True(new FileInfo(oldPath).Length > 512 * 1024);

        var freshContent = File.ReadAllText(logPath);
        Assert.Contains("xaml-unhandled | fresh", freshContent, StringComparison.Ordinal);
        Assert.Contains("InvalidOperationException: after-rotate", freshContent, StringComparison.Ordinal);
        Assert.True(freshContent.Length < 4096);
    }

    [Fact]
    public void CaptureAndFlush_when_disabled_is_a_safe_noop()
    {
        CrashReporting.SetEnabled(false);
        CrashReporting.CaptureAndFlush(new InvalidOperationException("ignored"), TimeSpan.FromMilliseconds(50));
        CrashReporting.CaptureMessageAndFlush("ignored", timeout: TimeSpan.FromMilliseconds(50));
    }

    [Fact]
    public void ApplyEnabled_does_not_init_sentry_when_disabled_even_if_available()
    {
        var initCalls = 0;
        var disposeCalls = 0;
        try
        {
            CrashReporting.ApplyEnabled(enabled: false, available: true, () => { initCalls++; return new DummySdk(); }, _ => disposeCalls++);

            Assert.False(CrashReporting.IsEnabled);
            Assert.Equal(0, initCalls);

            CrashReporting.ApplyEnabled(enabled: true, available: true, () => { initCalls++; return new DummySdk(); }, _ => disposeCalls++);
            Assert.True(CrashReporting.IsEnabled);
            Assert.Equal(1, initCalls);

            CrashReporting.ApplyEnabled(enabled: false, available: true, () => { initCalls++; return new DummySdk(); }, _ => disposeCalls++);
            Assert.False(CrashReporting.IsEnabled);
            Assert.Equal(1, disposeCalls);
        }
        finally
        {
            CrashReporting.ApplyEnabled(enabled: false, available: false, static () => null, static sdk => sdk?.Dispose());
        }
    }

    private sealed class DummySdk : IDisposable
    {
        public void Dispose() { }
    }
}
