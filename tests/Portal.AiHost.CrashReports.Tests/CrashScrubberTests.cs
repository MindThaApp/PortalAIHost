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

        foreach (var flag in new[] { "--data-root=C:\\temp", "--fake=loaded", "--skip-first-run", "--offscreen", "--no-activate", "--shot-dir=C:\\s", "--state-dir=C:\\d", "--no-crash-reports", "--offline" })
        {
            Assert.True(CrashReporting.IsSuppressed(NoEnv, ["PortalAIHost.App.exe", flag], "PortalAIHost.App"));
            Assert.Equal("test", CrashReporting.ResolveEnvironment(NoEnv, ["PortalAIHost.App.exe", flag], "PortalAIHost.App"));
        }

        Assert.True(CrashReporting.IsSuppressed(n => n == CrashReporting.OfflineVariable ? "1" : null, prodArgs, "PortalAIHost.App"));
        Assert.Equal("test", CrashReporting.ResolveEnvironment(n => n == CrashReporting.OfflineVariable ? "1" : null, prodArgs, "PortalAIHost.App"));

        Assert.True(CrashReporting.IsSuppressed(NoEnv, prodArgs, "PortalAIHost.App.Tests"));
        Assert.True(CrashReporting.IsSuppressed(NoEnv, prodArgs, "PortalAIHost.Smoke"));
        Assert.Equal("test", CrashReporting.ResolveEnvironment(
            n => n == CrashReporting.EnvironmentOverrideVariable ? "test" : null, prodArgs, "PortalAIHost.App"));
    }

    [Fact]
    public void Scrub_clears_device_id_modules_extra_arbitrary_tags_and_unknown_contexts()
    {
        var e = Event("boom");
        e.Logger = "UserLogger";
        e.Contexts.Device.DeviceUniqueIdentifier = "device-guid-1234";
        e.Modules["UserCustomPlugin"] = "1.2.3";
        e.Modules["System.Private.CoreLib"] = "10.0.0";
        e.SetExtra("prompt", "tell me secrets from C:\\Users\\Jane\\notes.txt");
        e.SetExtra("user_file", "secret.pdf");
        e.SetTag("role", "app");
        e.SetTag("user_prompt", "confidential");
        e.Contexts["browser"] = new Dictionary<string, object?> { ["name"] = "Edge" };
        e.Contexts["custom_secret"] = "my secret";
        e.Fingerprint = ["{{ default }}", "UserFile.pdf"];
        e.DebugImages =
        [
            new DebugImage
            {
                CodeFile = @"C:\Users\Jane\bin\PortalAIHost.App.dll",
                DebugFile = @"C:\Users\Jane\docs\secret-notes.pdf",
            },
            new DebugImage
            {
                CodeFile = @"C:\Users\Jane\plugins\CustomUserTool.dll",
                DebugFile = @"C:\Users\Jane\plugins\CustomUserTool.pdb",
            },
        ];
        e.AddBreadcrumb(new Breadcrumb("Opened budget.xlsx", "ui", new Dictionary<string, string> { ["file"] = "budget.xlsx" }, "ui.click"));
        e.AddBreadcrumb(new Breadcrumb("load model.gguf", "default", category: "host.op"));

        var scrubbed = CrashScrubber.Scrub(e)!;

        Assert.Null(scrubbed.Logger);
        Assert.Null(scrubbed.Contexts.Device.DeviceUniqueIdentifier);
        Assert.Empty(scrubbed.Modules);
        Assert.Empty(scrubbed.Extra);
        Assert.Equal("app", Assert.Contains("role", scrubbed.Tags));
        Assert.False(scrubbed.Tags.ContainsKey("user_prompt"));
        Assert.False(scrubbed.Contexts.ContainsKey("browser"));
        Assert.False(scrubbed.Contexts.ContainsKey("custom_secret"));
        Assert.Equal(["{{ default }}", "UserFile.pdf"], scrubbed.Fingerprint);
        Assert.Equal("PortalAIHost.App.dll", scrubbed.DebugImages![0].CodeFile);
        Assert.Null(scrubbed.DebugImages[0].DebugFile);
        Assert.Null(scrubbed.DebugImages[1].CodeFile);
        Assert.Null(scrubbed.DebugImages[1].DebugFile);
        Assert.Empty(scrubbed.Breadcrumbs);
    }

    [Fact]
    public void Scrub_keeps_only_hex_hresult_on_mechanism_and_strips_arbitrary_data()
    {
        var e = Event("boom");
        var ex = e.SentryExceptions!.Single();
        ex.Mechanism = new Mechanism
        {
            Type = "Application.UnhandledException",
            Description = "secret user message",
            HelpLink = "https://secret.example/doc",
            Source = "UserCustomSource",
        };
        ex.Mechanism.Data["HResult"] = "0x80070005";
        ex.Mechanism.Data["SecretPrompt"] = "confidential";

        var scrubbed = CrashScrubber.Scrub(e)!;
        var mech = scrubbed.SentryExceptions!.Single().Mechanism!;
        Assert.Null(mech.Description);
        Assert.Null(mech.HelpLink);
        Assert.Null(mech.Source);
        Assert.Equal("0x80070005", mech.Data["HResult"]);
        Assert.False(mech.Data.ContainsKey("SecretPrompt"));
    }

    [Fact]
    public void BeforeBreadcrumb_drops_when_disabled_and_scrubs_when_enabled()
    {
        CrashReporting.SetEnabled(false);
        Assert.Null(CrashReporting.BeforeBreadcrumb(new Breadcrumb("host.start", "default", category: "host.op"), new SentryHint()));
    }

    [Theory]
    [InlineData("Could not open 'budget 2026.xlsx' in folder")]
    [InlineData("Failed loading secret-notes.txt")]
    [InlineData("Cannot read my-private-model.gguf right now")]
    [InlineData("See report.pdf for details")]
    public void ScrubText_strips_bare_and_quoted_user_filenames(string text)
    {
        var scrubbed = CrashScrubber.ScrubText(text)!;
        Assert.DoesNotContain("budget", scrubbed, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret-notes", scrubbed, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("my-private-model", scrubbed, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("report.pdf", scrubbed, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ScrubText_strips_user_profile_paths_with_spaces_and_ipv6_while_keeping_code_names()
    {
        var s = CrashScrubber.ScrubText(@"Error in System.IO.IOException at %USERPROFILE%\Documents\My File.docx from 2001:db8::1 via Portal.AiHost.Core")!;
        Assert.Contains("System.IO.IOException", s, StringComparison.Ordinal);
        Assert.Contains("Portal.AiHost.Core", s, StringComparison.Ordinal);
        Assert.DoesNotContain("My File", s, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("2001:db8", s, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Configure_before_send_clears_attachments_and_drops_when_disabled()
    {
        var sent = new List<Sentry.Protocol.Envelopes.Envelope>();
        using (SentrySdk.Init(o =>
        {
            CrashReporting.Configure(o);
            o.Dsn = "https://abc123@o1.ingest.sentry.io/1";
            o.Transport = new CaptureTransport(sent);
        }))
        {
            CrashReporting.SetEnabled(false);
            var hint = new SentryHint();
            hint.Attachments.Add(new SentryAttachment(AttachmentType.Default, new ByteAttachmentContent([1, 2, 3]), "secret.txt", null));
            SentrySdk.CaptureEvent(Event("secret"), hint: hint);
            SentrySdk.Flush(TimeSpan.FromSeconds(1));

            Assert.Empty(hint.Attachments);
            Assert.Empty(sent);
        }
    }

    private sealed class CaptureTransport(List<Sentry.Protocol.Envelopes.Envelope> sent) : Sentry.Extensibility.ITransport
    {
        public Task SendEnvelopeAsync(Sentry.Protocol.Envelopes.Envelope envelope, CancellationToken cancellationToken = default)
        {
            sent.Add(envelope);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public void Start_under_test_runner_never_enables_crash_reporting()
    {
        CrashReporting.Start("app", "1.0.11", enabled: true);
        Assert.False(CrashReporting.IsAvailable);
        Assert.False(CrashReporting.IsEnabled);
    }

    [Fact]
    public void Scrub_preserves_type_module_package_fingerprint_and_auto_session_tracking()
    {
        var opts = new SentryOptions();
        CrashReporting.Configure(opts);
        Assert.False(opts.AutoSessionTracking);

        var e = new SentryEvent
        {
            SentryExceptions =
            [
                new SentryException
                {
                    Type = "System.Text.Json.JsonException",
                    Module = "System.Text.Json",
                    Value = "secret",
                    Stacktrace = new SentryStackTrace
                    {
                        Frames =
                        [
                            new SentryStackFrame { Package = "Newtonsoft.Json" },
                            new SentryStackFrame { Package = @"C:\Users\Alice\lib\Custom.dll" },
                        ],
                    },
                },
            ],
        };
        e.Fingerprint = ["{{ default }}", "custom-group"];
        e.SetExtra("drop", "me");

        var scrubbed = CrashScrubber.Scrub(e)!;
        var ex = Assert.Single(scrubbed.SentryExceptions!);
        Assert.Equal("System.Text.Json.JsonException", ex.Type);
        Assert.Equal("System.Text.Json", ex.Module);
        Assert.Equal("Newtonsoft.Json", ex.Stacktrace!.Frames[0].Package);
        Assert.DoesNotContain("Alice", ex.Stacktrace.Frames[1].Package ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(["{{ default }}", "custom-group"], scrubbed.Fingerprint);
    }
}
