using System.Text;
using CrashPrivacy;
using Sentry;
using Sentry.Extensibility;
using Sentry.Protocol;
using Sentry.Protocol.Envelopes;

namespace Portal.AiHost.CrashReports.Tests;

public class CrashScrubberTests
{
    private const string PlantedUser = "AliceOwner";

    private static CrashReportRedactor MakeRedactor() =>
        new(PlantedUser, "TEST-PC", "CONTOSO", @"C:\Users\" + PlantedUser);

    private static SentryEvent Event(string message)
    {
        var e = new SentryEvent
        {
            ServerName = Environment.MachineName,
            Message = new SentryMessage { Message = "user typed: secret prompt" },
            User = new SentryUser { Username = Environment.UserName, IpAddress = "203.0.113.9", Email = "a@b.com", Id = "1" },
            Request = new SentryRequest { Url = "http://127.0.0.1:5000/v1/chat", Data = "{\"messages\":[\"hello\"]}", QueryString = "q=1" },
        };
        e.SentryExceptions =
        [
            new SentryException
            {
                Type = "IOException",
                Value = message,
                Stacktrace = new SentryStackTrace
                {
                    Frames =
                    [
                        new SentryStackFrame
                        {
                            Function = "Run",
                            AbsolutePath = @"C:\Users\someone\src\X.cs",
                            FileName = @"C:\Users\someone\src\X.cs",
                            ContextLine = "var prompt = \"hi\";",
                        },
                    ],
                },
            },
        ];
        e.Contexts.Device.Name = Environment.MachineName;
        return e;
    }

    private static SentryEvent Scrub(SentryEvent e, CrashReportRedactor? redactor = null)
    {
        CrashSentryScrubber.Scrub(e, redactor ?? MakeRedactor());
        return e;
    }

    private static IDisposable StartSdk(string cacheFolder, ITransport transport, bool enabled = true) => SentrySdk.Init(options =>
    {
        CrashSentryScrubber.ConfigureOptions(
            options,
            "https://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa@localhost.invalid/1",
            "1.0.15",
            "test",
            cacheFolder,
            (e, h) => CrashSentryScrubber.FilterBeforeSend(e, h, enabled, MakeRedactor()),
            (b, _) => CrashSentryScrubber.ScrubBreadcrumb(b, MakeRedactor()));
        options.Transport = transport;
    });

    [Fact]
    public void Removes_user_machine_ip_request_and_exception_event_message()
    {
        var e = Scrub(Event("boom"));
        Assert.Null(e.ServerName);
        Assert.Null(e.Message);
        Assert.Null(e.User.Username);
        Assert.Null(e.User.IpAddress);
        Assert.Null(e.User.Email);
        Assert.Null(e.User.Id);
        Assert.Null(e.Request.Url);
        Assert.Null(e.Request.Data);
        Assert.Null(e.Request.QueryString);
        Assert.False(e.Contexts.ContainsKey("device"));
    }

    [Fact]
    public void Scrubs_paths_on_frames_without_leaking_local_files()
    {
        var e = Scrub(Event("boom"));
        var f = e.SentryExceptions!.Single().Stacktrace!.Frames.Single();
        Assert.Null(f.AbsolutePath);
        Assert.Equal(CrashReportRedactor.PathToken, f.FileName);
        Assert.Null(f.ContextLine);
        Assert.Equal("Run", f.Function);
    }

    [Fact]
    public void Drops_exception_message_in_the_event()
    {
        var e = Scrub(Event(@"No access to C:\Users\Jane\a.txt"));
        var v = e.SentryExceptions!.Single().Value!;
        Assert.Equal(CrashReportRedactor.RemovedToken, v);
        Assert.Equal("IOException", e.SentryExceptions!.Single().Type);
    }

    [Fact]
    public void Sends_no_word_of_a_prompt_sentence_in_any_exception_including_inner_ones()
    {
        const string prompt = "please summarise my confidential salary negotiation with Helena tomorrow";
        var e = new SentryEvent
        {
            SentryExceptions =
            [
                new SentryException { Type = "AggregateException", Value = prompt, Module = "System.Private.CoreLib" },
                new SentryException { Type = "JsonException", Value = "bad body: " + prompt },
            ],
        };
        Scrub(e);
        foreach (var ex in e.SentryExceptions!)
        {
            Assert.Equal(CrashReportRedactor.RemovedToken, ex.Value);
            Assert.DoesNotContain("salary", ex.Value);
            Assert.DoesNotContain("Helena", ex.Value);
        }

        Assert.Equal("JsonException", e.SentryExceptions!.Last().Type);
        Assert.Equal("System.Private.CoreLib", e.SentryExceptions!.First().Module);
    }

    [Fact]
    public void Without_a_build_address_nothing_is_sent()
    {
        CrashReporting.SetEnabled(false);
        Assert.False(CrashReporting.IsEnabled);
        CrashReporting.Report(new InvalidOperationException("x"));
    }

    [Fact]
    public void ScrubBreadcrumb_redacts_messages_and_data_keys_and_drops_crash_lines()
    {
        var redactor = MakeRedactor();
        var clean = CrashSentryScrubber.ScrubBreadcrumb(
            new Breadcrumb("model.startup_discovery", "default", new Dictionary<string, string> { ["path"] = @"C:\Secret", [PlantedUser] = PlantedUser }, "host.op", BreadcrumbLevel.Info),
            redactor);
        Assert.NotNull(clean);
        Assert.Equal("model.startup_discovery", clean!.Message);
        Assert.Equal(CrashReportRedactor.PathToken, clean.Data!["path"]);
        Assert.Equal(CrashReportRedactor.UserToken, clean.Data!["removed"]);
        Assert.False(clean.Data!.ContainsKey(PlantedUser));

        var pathCrumb = CrashSentryScrubber.ScrubBreadcrumb(new Breadcrumb(@"C:\Users\Jane\model.gguf", "default", category: "host.op"), redactor);
        Assert.NotNull(pathCrumb);
        Assert.Equal(CrashReportRedactor.PathToken, pathCrumb!.Message);
        Assert.DoesNotContain("Jane", pathCrumb.Message);

        Assert.Null(CrashSentryScrubber.ScrubBreadcrumb(new Breadcrumb("CRASH happened", "default"), redactor));
        Assert.Null(CrashSentryScrubber.ScrubBreadcrumb(null, redactor));
    }

    [Fact]
    public void Configure_enables_stacktrace_without_pii_and_preserves_clean_frames()
    {
        var opts = new SentryOptions();
        CrashReporting.Configure(opts);

        Assert.True(opts.AttachStacktrace);
        Assert.False(opts.SendDefaultPii);
        Assert.False(opts.AutoSessionTracking);
        Assert.Equal(StackTraceMode.Original, opts.StackTraceMode);

        var ev = Event(@"failed at C:\Users\owner\secret.gguf");
        ev.SentryExceptions!.Single().Module = "Portal.AiHost.Core";
        var scrubbed = Scrub(ev);
        var ex = Assert.Single(scrubbed.SentryExceptions!);
        Assert.Equal("Portal.AiHost.Core", ex.Module);
        var frame = Assert.Single(ex.Stacktrace!.Frames);
        Assert.Equal("Run", frame.Function);
        Assert.Null(frame.AbsolutePath);
        Assert.Equal(CrashReportRedactor.PathToken, frame.FileName);
    }

    [Fact]
    public void Test_and_harness_flags_suppress_sentry_and_resolve_test_environment()
    {
        static string? NoEnv(string _) => null;
        string[] prodArgs = ["PortalAIHost.App.exe"];

        Assert.False(CrashReporting.IsSuppressed(NoEnv, prodArgs, "PortalAIHost.App"));
        Assert.Equal(CrashBuildInfo.Environment, CrashReporting.ResolveEnvironment(NoEnv, prodArgs, "PortalAIHost.App"));

        Assert.True(CrashReporting.IsSuppressed(n => n == CrashReporting.NoCrashReportsVariable ? "1" : null, prodArgs, "PortalAIHost.App"));
        Assert.True(CrashReporting.IsSuppressed(n => n == CrashReporting.PortalNoCrashReportsVariable ? "true" : null, prodArgs, "PortalAIHost.App"));
        Assert.True(CrashReporting.IsSuppressed(n => n == CrashReporting.TestRootVariable ? @"C:\temp\root" : null, prodArgs, "PortalAIHost.App"));
        Assert.Equal("test", CrashReporting.ResolveEnvironment(n => n == CrashReporting.TestRootVariable ? @"C:\temp\root" : null, prodArgs, "PortalAIHost.App"));

        foreach (var flag in new[] { "--data-root=C:\\temp", "--fake=loaded", "--skip-first-run", "--offscreen", "--no-activate", "--shot-dir=C:\\s", "--state-dir=C:\\d", "--no-crash-reports" })
        {
            Assert.True(CrashReporting.IsSuppressed(NoEnv, ["PortalAIHost.App.exe", flag], "PortalAIHost.App"));
            Assert.Equal("test", CrashReporting.ResolveEnvironment(NoEnv, ["PortalAIHost.App.exe", flag], "PortalAIHost.App"));
        }

        Assert.True(CrashReporting.IsSuppressed(NoEnv, prodArgs, "PortalAIHost.App.Tests"));
        Assert.True(CrashReporting.IsSuppressed(NoEnv, prodArgs, "PortalAIHost.Smoke"));
        Assert.Equal("test", CrashReporting.ResolveEnvironment(
            n => n == CrashReporting.EnvironmentOverrideVariable ? "test" : null, prodArgs, "PortalAIHost.App"));
    }

    [Fact]
    public void Start_under_test_runner_never_enables_crash_reporting()
    {
        CrashReporting.Start("app", "1.0.11", enabled: true);
        Assert.False(CrashReporting.IsAvailable);
        Assert.False(CrashReporting.IsEnabled);
    }

    [Fact]
    public async Task InMemoryTransport_ScrubsUserNameFromMessageTagBreadcrumbHelpLinkAndAttachment()
    {
        var root = Path.Combine(Path.GetTempPath(), "pah-sentry-mem-" + Guid.NewGuid().ToString("N"));
        try
        {
            var transport = new MemoryTransport();
            // AutoSessionTracking = false: start and exit send nothing.
            using (StartSdk(CrashReportCache.Folder(root), transport))
            {
                await SentrySdk.FlushAsync(TimeSpan.FromSeconds(3));
            }

            Assert.Empty(transport.Sent);

            using (StartSdk(CrashReportCache.Folder(root), transport))
            {
                SentrySdk.AddBreadcrumb(
                    $"Opened workspace for {PlantedUser}",
                    category: "host.op",
                    data: new Dictionary<string, string> { [PlantedUser] = $@"C:\Users\{PlantedUser}\file.txt" });

                SentrySdk.CaptureMessage($"Startup note for {PlantedUser}", scope =>
                {
                    scope.SetTag(PlantedUser, PlantedUser);
                    scope.SetTag("user_tag", PlantedUser);
                    scope.AddAttachment(
                        Encoding.UTF8.GetBytes($"2026-12-22 failed for {PlantedUser} at C:\\Users\\{PlantedUser}\\secret.log\n"),
                        CrashSentryScrubber.LogTailName,
                        AttachmentType.Default,
                        "text/plain");
                    scope.AddAttachment(
                        Encoding.UTF8.GetBytes($"arbitrary attachment {PlantedUser}"),
                        "screenshot.png",
                        AttachmentType.Default,
                        "image/png");
                });

                var inner = new IOException($@"Cannot open C:\Users\{PlantedUser}\x.pdf")
                {
                    HelpLink = $"file:///C:/Users/{PlantedUser}/help.htm",
                };
                SentrySdk.CaptureException(new AggregateException($@"Failed for {PlantedUser}", inner), scope =>
                {
                    scope.SetTag("owner", PlantedUser);
                    scope.AddAttachment(
                        Encoding.UTF8.GetBytes($"exception log for {PlantedUser}\n"),
                        CrashSentryScrubber.LogTailName,
                        AttachmentType.Default,
                        "text/plain");
                });

                await SentrySdk.FlushAsync(TimeSpan.FromSeconds(3));
            }

            Assert.Equal(2, transport.Sent.Count);
            foreach (var report in transport.Sent)
            {
                Assert.DoesNotContain(PlantedUser, report, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("help.htm", report, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("screenshot.png", report, StringComparison.OrdinalIgnoreCase);
                Assert.Contains(CrashSentryScrubber.LogTailName, report, StringComparison.Ordinal);
            }

            Assert.Contains("System.IO.IOException", transport.Sent[1], StringComparison.Ordinal);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task OldCachedReportsAreRemovedNotSent()
    {
        var root = Path.Combine(Path.GetTempPath(), "pah-sentry-cache-" + Guid.NewGuid().ToString("N"));
        try
        {
            var offline = new MemoryTransport { Offline = true };
            var oldFolder = Path.Combine(root, "CrashReports", "Outbox");
            using (SentrySdk.Init(o =>
            {
                o.Dsn = "https://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa@localhost.invalid/1";
                o.CacheDirectoryPath = oldFolder;
                o.AutoSessionTracking = false;
                o.Transport = offline;
            }))
            {
                SentrySdk.CaptureException(new IOException($@"Cannot open C:\Users\{PlantedUser}\x.pdf"));
                await SentrySdk.FlushAsync(TimeSpan.FromSeconds(1));
            }

            Assert.NotEmpty(Directory.EnumerateFiles(oldFolder, "*.envelope", SearchOption.AllDirectories));

            var transport = new MemoryTransport();
            CrashReportCache.RemoveOlder(root);
            using (StartSdk(CrashReportCache.Folder(root), transport))
            {
                await Task.Delay(1000);
                await SentrySdk.FlushAsync(TimeSpan.FromSeconds(3));
            }

            Assert.Empty(transport.Sent);
            Assert.False(Directory.Exists(oldFolder));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void CrashReportCache_RemoveAll_deletes_only_its_own_cache_folders()
    {
        var root = Path.Combine(Path.GetTempPath(), "pah-cache-clean-" + Guid.NewGuid().ToString("N"));
        try
        {
            var oldFolder = Path.Combine(root, "CrashReports", "Outbox");
            var currentFolder = CrashReportCache.Folder(root);
            var siblingFile = Path.Combine(root, "CrashReports", "keep.txt");
            Directory.CreateDirectory(oldFolder);
            Directory.CreateDirectory(currentFolder);
            File.WriteAllText(Path.Combine(oldFolder, "a.envelope"), "old");
            File.WriteAllText(Path.Combine(currentFolder, "b.envelope"), "cur");
            File.WriteAllText(siblingFile, "keep");

            CrashReportCache.RemoveOlder(root);
            Assert.False(Directory.Exists(oldFolder));
            Assert.True(Directory.Exists(currentFolder));
            Assert.True(File.Exists(siblingFile));

            CrashReportCache.RemoveAll(root);
            Assert.False(Directory.Exists(currentFolder));
            Assert.True(File.Exists(siblingFile));
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static void TryDelete(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private sealed class MemoryTransport : ITransport
    {
        private readonly List<string> _sent = [];
        public bool Offline { get; init; }
        public List<string> Sent { get { lock (_sent) return [.. _sent]; } }

        public async Task SendEnvelopeAsync(Envelope envelope, CancellationToken cancellationToken = default)
        {
            if (Offline)
            {
                throw new HttpRequestException("offline");
            }

            using var stream = new MemoryStream();
            await envelope.SerializeAsync(stream, null, cancellationToken);
            lock (_sent)
            {
                _sent.Add(Encoding.UTF8.GetString(stream.ToArray()));
            }
        }
    }
}
