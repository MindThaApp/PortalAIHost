using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Cloud;
using Xunit;

namespace Portal.AiHost.Core.Tests.Cloud;

public sealed class CloudSpendMonthTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pah-spend-" + Guid.NewGuid().ToString("N"));
    private readonly SettableTime _time = new(new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero));

    public CloudSpendMonthTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        // The test's own temp folder.
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, true);
        }
    }

    [Fact]
    public void APendingJobWithoutAnIdDoesNotStopTheStart_AndItsEstimateStillCounts()
    {
        File.WriteAllText(Path.Combine(_dir, CloudSpendStore.FileName),
            """{"schema_version":1,"settings":{"days":{"2026-12-03":1},"pending_jobs":[null],"unresolved_cancels":[null],"pending_estimates":{"job-1":2}}}""");
        var spend = new CloudSpendStore(_dir, _time);
        Assert.Equal(3, spend.SpentThisMonth(), 6);
        spend.Reload();
        Assert.Equal(3, spend.SpentThisMonth(), 6);
    }

    [Fact]
    public void ANullPendingListCountsEveryEstimate()
    {
        File.WriteAllText(Path.Combine(_dir, CloudSpendStore.FileName),
            """{"schema_version":1,"settings":{"days":{"2026-12-03":1},"pending_jobs":null,"pending_estimates":{"job-1":2}}}""");
        Assert.Equal(3, new CloudSpendStore(_dir, _time).SpentThisMonth(), 6);
    }

    [Theory]
    [InlineData("""{"schema_version":1,"settings":{"days":{},"unresolved_cancels":null}}""")]
    [InlineData("""{"schema_version":1,"settings":{"days":{},"unresolved_cancels":[null]}}""")]
    [InlineData("""{"schema_version":1,"settings":{"days":{},"pending_jobs":[null]}}""")]
    public void AJobThatLostItsNameStillHoldsNewCloudJobs(string json)
    {
        File.WriteAllText(Path.Combine(_dir, CloudSpendStore.FileName), json);
        var spend = new CloudSpendStore(_dir, _time);
        Assert.Single(spend.UnresolvedCancels());
        spend.Reload();
        Assert.Single(spend.UnresolvedCancels());
    }

    [Theory]
    [InlineData("""{"schema_version":1,"settings":{"days":null}}""")]
    [InlineData("""{"schema_version":1,"settings":{"days":{},"pending_jobs":["job-1"],"pending_estimates":null}}""")]
    [InlineData("""{"schema_version":1,"settings":{"days":{"2026-12-03":9},"days":{"2026-12-03":1}}}""")]
    [InlineData("""{"schema_version":1,"settings":{"days":{"2026-12-03":9,"2026-12-03":1}}}""")]
    public void ARecordThatHidesSpendIsDamagedAndNeverReplaced(string json)
    {
        var path = Path.Combine(_dir, CloudSpendStore.FileName);
        File.WriteAllText(path, json);
        var spend = new CloudSpendStore(_dir, _time);
        Assert.Equal("damaged", spend.LedgerProblem);
        spend.Add(1);
        spend.Reload();
        Assert.Equal("damaged", spend.LedgerProblem);
        Assert.Equal(json, File.ReadAllText(path));
    }

    [Fact]
    public void SpentThisMonth_SumsTheMonthsDays_AndLeavesTheLastMonthOut()
    {
        var spend = new CloudSpendStore(_dir, _time);
        _time.Now = new DateTimeOffset(2026, 11, 30, 23, 0, 0, TimeSpan.Zero);
        spend.Add(4.00);                       // November
        _time.Now = new DateTimeOffset(2026, 12, 1, 0, 5, 0, TimeSpan.Zero);
        spend.Add(0.25);
        _time.Now = new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);
        spend.Add(1.50);
        spend.Add(0.10);

        Assert.Equal(1.85, spend.SpentThisMonth(), 6);
        Assert.Equal(1.60, spend.SpentToday(), 6);
        Assert.Equal("2026-12-01", spend.MonthStart);
    }

    [Fact]
    public void SpentThisMonth_IsZeroForAFreshLedger_AndSurvivesARestart()
    {
        Assert.Equal(0, new CloudSpendStore(_dir, _time).SpentThisMonth());
        new CloudSpendStore(_dir, _time).Add(2.5);
        Assert.Equal(2.5, new CloudSpendStore(_dir, _time).SpentThisMonth(), 6);
    }

    [Fact]
    public void VideoCapabilities_CarryTheMonthTotal_OnlyWhenSet()
    {
        var with = new VideoCapabilities { SpentThisMonthUsd = 1.84, MonthStart = "2026-12-01" };
        var json = System.Text.Json.JsonSerializer.Serialize(with, AiHostJsonContext.Default.VideoCapabilities);
        Assert.Contains("\"spent_this_month_usd\":1.84", json);
        Assert.Contains("\"month_start\":\"2026-12-01\"", json);
        var without = System.Text.Json.JsonSerializer.Serialize(new VideoCapabilities(), AiHostJsonContext.Default.VideoCapabilities);
        Assert.DoesNotContain("spent_this_month_usd", without);
    }

    private sealed class SettableTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
