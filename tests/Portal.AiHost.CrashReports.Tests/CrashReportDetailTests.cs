using CrashPrivacy;
using Sentry;
using Sentry.Protocol;

namespace Portal.AiHost.CrashReports.Tests;

public sealed class CrashReportDetailTests
{
    private static readonly CrashReportRedactor Redactor = new("AliceOwner", "TEST-PC", "CONTOSO", @"C:\Users\AliceOwner");

    /// <summary>The event the SDK itself makes of an exception, after our filter. Nothing is sent.</summary>
    private static SentryEvent? Build(Exception ex, CrashRepeatLimiter? limiter = null)
    {
        SentryEvent? result = null;
        var options = new SentryOptions();
        CrashSentryScrubber.ConfigureOptions(
            options,
            "https://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa@localhost.invalid/1",
            "1.0.0",
            "test",
            null,
            (e, h) =>
            {
                result = CrashSentryScrubber.FilterBeforeSend(e, h, enabled: true, Redactor, limiter);
                return null;
            },
            (b, _) => b);
        using var client = new SentryClient(options);
        client.CaptureException(ex);
        return result;
    }

    private static Exception Thrown(Func<Exception> make)
    {
        try
        {
            throw make();
        }
        catch (Exception ex)
        {
            return ex;
        }
    }

    [Fact]
    public void A_thrown_exception_goes_with_type_code_and_stack_but_without_its_text()
    {
        var e = Build(Thrown(static () => new IOException("Helena's file is in use", unchecked((int)0x80070020))));

        var ex = Assert.Single(e!.SentryExceptions!);
        Assert.Equal("System.IO.IOException", ex.Type);
        Assert.Equal("0x80070020 " + CrashReportRedactor.RemovedToken, ex.Value);
        Assert.Equal("0x80070020", ex.Mechanism!.Data["HResult"]);
        Assert.NotEmpty(ex.Stacktrace!.Frames);
    }

    [Fact]
    public void An_exception_that_was_never_thrown_goes_with_its_code_and_the_stack_of_the_reporting_place()
    {
        var e = Build(new AggregateException("Helena", new IOException("Helena")));

        Assert.Equal(2, e!.SentryExceptions!.Count());
        Assert.All(e.SentryExceptions!, static ex => Assert.Matches("^0x[0-9A-F]{8} <removed>$", ex.Value));
        Assert.Contains(e.SentryThreads!, static t => t.Stacktrace?.Frames.Count > 0);
    }

    [Theory]
    [InlineData("Helena")]
    [InlineData("0xHelena12")]
    [InlineData("0x8007002")]
    [InlineData("0x80070020 Helena")]
    public void Anything_but_an_error_code_in_the_mechanism_data_is_removed(string value)
    {
        var ex = new SentryException { Type = "System.IO.IOException", Value = "Helena", Mechanism = new Mechanism() };
        ex.Mechanism.Data["HResult"] = value;
        ex.Mechanism.Data["owner"] = "Helena";
        CrashSentryScrubber.Scrub(new SentryEvent { SentryExceptions = [ex] }, Redactor);

        Assert.Equal(CrashReportRedactor.RemovedToken, ex.Value);
        Assert.Empty(ex.Mechanism.Data);
    }

    [Fact]
    public void The_same_fault_goes_once_per_interval_and_then_tells_how_often_it_was_held_back()
    {
        var time = new ManualTime();
        var limiter = new CrashRepeatLimiter(TimeSpan.FromHours(1), 30, time);
        // The text differs, the fault does not.
        var reports = Enumerable.Range(0, 5).Select(i => Build(Thrown(() => new IOException("try " + i)), limiter)).ToList();

        Assert.NotNull(reports[0]);
        Assert.All(reports.Skip(1), Assert.Null);
        Assert.NotNull(Build(Thrown(static () => new TimeoutException()), limiter));

        time.Now += TimeSpan.FromHours(1);
        var next = Build(Thrown(() => new IOException("later")), limiter);
        Assert.Equal("4", next!.Tags[CrashSentryScrubber.RepeatsTag]);
    }

    [Fact]
    public void The_total_is_limited_per_interval_and_opens_again()
    {
        var time = new ManualTime();
        var limiter = new CrashRepeatLimiter(TimeSpan.FromHours(1), 2, time);

        Assert.True(limiter.TryAcquire("a", out _));
        Assert.True(limiter.TryAcquire("b", out _));
        Assert.False(limiter.TryAcquire("c", out _));

        time.Now += TimeSpan.FromHours(1);
        Assert.True(limiter.TryAcquire("c", out var skipped));
        Assert.Equal(0, skipped);
    }

    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
