using System.Diagnostics;
using System.Net;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Backends;
using Portal.AiHost.Core.Cloud;
using Portal.AiHost.Core.CloudSettings;
using Portal.AiHost.Core.Tests.Backends;
using Xunit;

namespace Portal.AiHost.Core.Tests.Cloud;

/// <summary>
/// Crash points on the money path: whatever moment the Host dies at, the record on disk may count too much, never too little.
/// </summary>
public sealed class CloudMoneyPathTests
{
    private static CloudRunInput Input() => new(CloudRig.Request(), 0.01, null);

    private static readonly Action<CloudRunUpdate> Ignore = _ => { };

    /// <summary>What the next start would count today if the Host died right now (read from a copy, so the running record is not touched).</summary>
    private static double SpentTodayAfterACrash(CloudRig rig)
    {
        var copy = Path.Combine(rig.Root, "restart-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(copy);
        var file = Path.Combine(rig.Root, CloudSpendStore.FileName);
        if (File.Exists(file))
        {
            File.Copy(file, Path.Combine(copy, CloudSpendStore.FileName));
        }

        return new CloudSpendStore(copy, rig.Time).SpentToday();
    }

    [Fact]
    public async Task A_cap_cancel_has_the_cost_so_far_on_disk_before_the_cancel_is_sent()
    {
        // The job passes its own ceiling between two polls: the cost so far is above the ceiling a restart would count.
        using var rig = new CloudRig(tweak: s => { s.MaxJobUsd = 0.01; s.PricePerGpuSecondUsd = 0.01; });
        rig.Handler.FinalStatus = "IN_PROGRESS";
        var lastCost = 0.0;
        var atCancel = -1.0;
        rig.Handler.OnCancel = () => atCancel = SpentTodayAfterACrash(rig);

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(), u => lastCost = u.CostSoFarUsd, CancellationToken.None));

        Assert.Equal(CloudFailureReasons.Cap, ex.Reason);
        Assert.True(lastCost > 0.01);
        Assert.True(atCancel >= lastCost - 1e-9, $"a kill during the cancel would count {atCancel}, less than the {lastCost} already spent");
        Assert.Equal(lastCost, rig.Spend.SpentToday(), 6); // the cancel worked: counted once
        Assert.Empty(rig.Spend.UnresolvedCancels());
    }

    [Fact]
    public async Task A_failed_cancel_after_some_cost_never_leaves_less_than_the_ceiling_on_disk()
    {
        // The day cap stops the job after some cost, below its ceiling of 2; the cancel then fails.
        using var rig = new CloudRig(tweak: s => { s.MaxJobUsd = 2; s.MaxDayUsd = 0.025; s.PricePerGpuSecondUsd = 0.01; });
        rig.Handler.FinalStatus = "IN_PROGRESS";
        rig.Handler.CancelStatus = HttpStatusCode.BadGateway;
        var onDisk = new List<double>();
        rig.Budget.OnRecord = () => onDisk.Add(SpentTodayAfterACrash(rig));
        rig.Handler.OnCancel = () => onDisk.Add(SpentTodayAfterACrash(rig));

        var ex = await Assert.ThrowsAsync<CloudProviderException>(() => rig.Service.RunAsync(Input(), Ignore, CancellationToken.None));

        Assert.Equal(CloudFailureReasons.CancelFailed, ex.Reason);
        Assert.NotEmpty(onDisk);
        Assert.All(onDisk, usd => Assert.True(usd >= 2 - 1e-9, $"a kill at this point would count {usd}, less than the job ceiling of 2"));
        Assert.Equal(2, rig.Spend.SpentToday(), 6); // the cost so far plus what it may still cost: the ceiling, once
        Assert.Equal(2m, rig.Budget.Recorded.Sum(r => r.Usd));
        Assert.Contains("job-1", rig.Spend.UnresolvedCancels());
    }

    [Fact]
    public async Task A_monthly_budget_that_throws_while_settling_does_not_count_the_day_cost_twice()
    {
        using var rig = new CloudRig();
        rig.Handler.OutputJson = """{"video":"https://bucket.s3.amazonaws.com/out.mp4"}""";
        rig.Budget.OnRecord = () => throw new ArgumentException("budget refused");

        await Assert.ThrowsAsync<ArgumentException>(() => rig.Service.RunAsync(Input(), Ignore, CancellationToken.None));

        Assert.Equal(0.0008, rig.Spend.SpentToday(), 6); // one poll, one second at the saved price: counted once
        Assert.Equal(0.0008, rig.Spend.OwedToMonth(), 6); // still owed to the month, so the next settle passes it on
    }

    [Fact]
    public async Task The_card_counts_a_finished_job_once_while_its_output_downloads()
    {
        using var rig = new CloudRig();
        rig.Handler.OutputJson = """{"video":"https://bucket.s3.amazonaws.com/out.mp4"}""";
        CloudBackendFacts? during = null;
        rig.Handler.OnDownload = () => during = rig.Service.Facts();

        await rig.Service.RunAsync(Input(), Ignore, CancellationToken.None);

        Assert.NotNull(during);
        Assert.Equal(0.0008, during!.SpentTodayUsd, 6);
        Assert.Equal(0.0008, during.SpentMonthUsd, 6);
        Assert.Equal(0.0008, rig.Service.Facts().SpentTodayUsd, 6);
    }
}
