using Portal.AiHost.CrashReports;
using Sentry;
using Sentry.Protocol;

namespace Portal.AiHost.CrashReports.Tests;

public class CrashScrubberTests
{
    private static SentryEvent Event(string message)
    {
        var e = new SentryEvent
        {
            ServerName = Environment.MachineName,
            Message = new SentryMessage { Message = "user typed: secret prompt" },
            User = new SentryUser { Username = Environment.UserName, IpAddress = "203.0.113.9", Email = "a@b.com", Id = "1" },
            Request = new SentryRequest { Url = "http://127.0.0.1:5000/v1/chat", Data = "{\"messages\":[\"hello\"]}", QueryString = "q=1" },
        };
        e.SentryExceptions = [new SentryException
        {
            Type = "IOException",
            Value = message,
            Stacktrace = new SentryStackTrace
            {
                Frames = [new SentryStackFrame
                {
                    Function = "Run",
                    AbsolutePath = @"C:\Users\someone\src\X.cs",
                    FileName = @"C:\Users\someone\src\X.cs",
                    ContextLine = "var prompt = \"hi\";",
                }],
            },
        }];
        e.Contexts.Device.Name = Environment.MachineName;
        return e;
    }

    [Fact]
    public void Removes_user_machine_ip_request_and_exception_event_message()
    {
        var e = CrashScrubber.Scrub(Event("boom"))!;
        Assert.Null(e.ServerName);
        Assert.Null(e.Message);
        Assert.Null(e.User.Username);
        Assert.Null(e.User.IpAddress);
        Assert.Null(e.User.Email);
        Assert.Null(e.User.Id);
        Assert.Null(e.Request.Url);
        Assert.Null(e.Request.Data);
        Assert.Null(e.Request.QueryString);
        Assert.Null(e.Contexts.Device.Name);
    }

    [Fact]
    public void Scrubs_paths_and_preserves_leaf_filename_on_frames()
    {
        var e = CrashScrubber.Scrub(Event("boom"))!;
        var f = e.SentryExceptions!.Single().Stacktrace!.Frames.Single();
        Assert.Null(f.AbsolutePath);
        Assert.Equal("X.cs", f.FileName);
        Assert.Null(f.ContextLine);
        Assert.Equal("Run", f.Function);
    }

    [Theory]
    [InlineData(@"Could not find file 'C:\Users\Jane Doe\Documents\notes.txt'.")]
    [InlineData(@"Access denied D:\Models\llama\model.gguf now")]
    [InlineData("Bad path "+@"\\server\share\folder\a.gguf")]
    [InlineData("Missing /home/jane/models/a.gguf")]
    public void Replaces_drive_unc_and_rooted_paths(string text)
    {
        var s = CrashScrubber.ScrubText(text)!;
        Assert.Contains(CrashScrubber.PathMark, s);
        Assert.DoesNotContain("Jane", s);
        Assert.DoesNotContain("Models", s);
        Assert.DoesNotContain("share", s);
        Assert.DoesNotContain("jane", s);
        Assert.DoesNotContain("gguf", s);
    }

    [Fact]
    public void Removes_user_and_machine_names_wherever_they_appear()
    {
        var s = CrashScrubber.ScrubText($"hello {Environment.UserName.ToUpperInvariant()} on {Environment.MachineName}")!;
        if (Environment.UserName.Length >= 3) Assert.DoesNotContain(Environment.UserName, s, StringComparison.OrdinalIgnoreCase);
        if (Environment.MachineName.Length >= 3) Assert.DoesNotContain(Environment.MachineName, s, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Removes_addresses_emails_urls_and_long_quoted_text()
    {
        var s = CrashScrubber.ScrubText("from 192.168.4.4 mail me@example.com see https://x.test/a?b=1 said \"tell me a very long story about my dog Rex\" ok")!;
        Assert.DoesNotContain("192.168", s);
        Assert.DoesNotContain("example.com", s);
        Assert.DoesNotContain("x.test", s);
        Assert.DoesNotContain("dog Rex", s);
        Assert.Contains(CrashScrubber.TextMark, s);
    }

    [Fact]
    public void Keeps_short_plain_messages_and_caps_length()
    {
        Assert.Equal("The pipe was closed", CrashScrubber.ScrubText("The pipe was closed"));
        var long_ = new string('x', 500);
        Assert.True(CrashScrubber.ScrubText(long_)!.Length <= CrashScrubber.MaxMessageLength + 3);
    }

    [Fact]
    public void Drops_exception_message_in_the_event()
    {
        var e = CrashScrubber.Scrub(Event(@"No access to C:\Users\Jane\a.txt"))!;
        var v = e.SentryExceptions!.Single().Value!;
        Assert.Equal(CrashScrubber.RemovedText, v);
        Assert.Equal("IOException", e.SentryExceptions!.Single().Type);
    }

    [Fact]
    public void Sends_no_word_of_a_prompt_sentence_in_any_exception_including_inner_ones()
    {
        const string prompt = "please summarise my confidential salary negotiation with Helena tomorrow";
        var e = new SentryEvent();
        e.SentryExceptions =
        [
            new SentryException { Type = "AggregateException", Value = prompt, Module = "System.Private.CoreLib" },
            new SentryException { Type = "JsonException", Value = "bad body: " + prompt },
        ];
        CrashScrubber.Scrub(e);
        foreach (var ex in e.SentryExceptions!)
        {
            Assert.Equal(CrashScrubber.RemovedText, ex.Value);
            Assert.DoesNotContain("salary", ex.Value);
            Assert.DoesNotContain("Helena", ex.Value);
        }

        Assert.Equal("JsonException", e.SentryExceptions!.Last().Type);
        Assert.Equal("System.Private.CoreLib", e.SentryExceptions!.First().Module);
    }

    [Fact]
    public void Null_event_stays_null()
    {
        Assert.Null(CrashScrubber.Scrub(null));
    }

    [Fact]
    public void Without_a_build_address_nothing_is_sent()
    {
        // A test build has no key file here unless the machine has one; either way turning it off stops it.
        CrashReporting.SetEnabled(false);
        Assert.False(CrashReporting.IsEnabled);
        CrashReporting.Report(new InvalidOperationException("x"));
    }

    [Fact]
    public void ScrubBreadcrumb_AllowsSafeOperationNamesAndStripsPathsOrNonOpCategories()
    {
        var safe = CrashScrubber.ScrubBreadcrumb(new Breadcrumb(
            "model.startup_discovery", "default", new Dictionary<string, string> { ["path"] = @"C:\Secret" }, "host.op", BreadcrumbLevel.Info));
        Assert.NotNull(safe);
        Assert.Equal("model.startup_discovery", safe!.Message);
        Assert.True(safe.Data is null or { Count: 0 });

        Assert.Null(CrashScrubber.ScrubBreadcrumb(new Breadcrumb("opened", "ui", category: "ui.lifecycle")));
        Assert.Null(CrashScrubber.ScrubBreadcrumb(new Breadcrumb(@"C:\Users\Jane\model.gguf", "default", category: "host.op")));
    }

    [Fact]
    public void Configure_enables_stacktrace_without_pii_and_preserves_clean_frames()
    {
        var opts = new SentryOptions();
        CrashReporting.Configure(opts);

        Assert.True(opts.AttachStacktrace);
        Assert.False(opts.SendDefaultPii);
        Assert.Equal(StackTraceMode.Original, opts.StackTraceMode);

        var ev = Event("failed at C:\\Users\\owner\\secret.gguf");
        ev.SentryExceptions!.Single().Module = "Portal.AiHost.Core";
        var scrubbed = CrashScrubber.Scrub(ev)!;
        var ex = Assert.Single(scrubbed.SentryExceptions!);
        Assert.Equal("Portal.AiHost.Core", ex.Module);
        var frame = Assert.Single(ex.Stacktrace!.Frames);
        Assert.Equal("Run", frame.Function);
        Assert.Null(frame.AbsolutePath);
        Assert.Equal("X.cs", frame.FileName);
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
}
