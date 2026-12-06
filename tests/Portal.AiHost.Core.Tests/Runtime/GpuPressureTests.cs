using System.Text.Json;
using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Remote;
using Portal.AiHost.Core.Runtime;

namespace Portal.AiHost.Core.Tests.Runtime;

public class GpuPressureTests
{
    private const long GiB = 1L << 30;
    private const int Other = 4242;
    private const int Engine = 7001;

    private static GpuPressureTracker Tracker() => new() { EngineOwn = pid => pid == Engine };

    private static GpuPressureReading Quiet() => new([new GpuProcessLoad(Engine, 5)], new Dictionary<int, long> { [Engine] = 3 * GiB }, 5 * GiB, 8 * GiB);

    private static GpuPressureReading OtherBusy(double percent = 80) =>
        new([new GpuProcessLoad(Other, percent), new GpuProcessLoad(Engine, 5)],
            new Dictionary<int, long> { [Other] = 2 * GiB, [Engine] = 3 * GiB }, 3 * GiB, 8 * GiB);

    private static void Feed(GpuPressureTracker t, GpuPressureReading? r, int times)
    {
        for (var i = 0; i < times; i++)
        {
            t.Update(r);
        }
    }

    [Fact]
    public void StartsUnknownWithAFixedReason()
    {
        var c = Tracker().Current;
        Assert.Equal(GpuPressureStates.Unknown, c.State);
        Assert.Equal(GpuPressureReasons.NoSample, c.Reason);
    }

    [Fact]
    public void QuietCardBecomesNoneAfterThreeSamples()
    {
        var t = Tracker();
        Feed(t, Quiet(), 2);
        Assert.Equal(GpuPressureStates.Unknown, t.Current.State);
        Feed(t, Quiet(), 1);
        var c = t.Current;
        Assert.Equal(GpuPressureStates.None, c.State);
        Assert.Null(c.Reason);
        Assert.Equal(0, c.OtherProcessesVramBytes);
    }

    [Fact]
    public void AnotherProgramsLoadIsBusyOnlyAfterThreeSamplesAndClearsAfterFive()
    {
        var t = Tracker();
        Feed(t, Quiet(), 3);
        Feed(t, OtherBusy(), 2);
        Assert.Equal(GpuPressureStates.None, t.Current.State);
        Feed(t, OtherBusy(), 1);
        var busy = t.Current;
        Assert.Equal(GpuPressureStates.Busy, busy.State);
        Assert.Equal(GpuPressureReasons.OtherAppLoad, busy.Reason);
        Assert.Equal(2 * GiB, busy.OtherProcessesVramBytes);
        Assert.Equal(85, busy.GpuUtilisationPercent);

        Feed(t, Quiet(), 4);
        Assert.Equal(GpuPressureStates.Busy, t.Current.State);
        Feed(t, Quiet(), 1);
        Assert.Equal(GpuPressureStates.None, t.Current.State);
    }

    [Fact]
    public void ABriefSpikeOrDipDoesNotFlap()
    {
        var t = Tracker();
        Feed(t, Quiet(), 3);
        for (var i = 0; i < 5; i++)
        {
            Feed(t, OtherBusy(), 2);
            Feed(t, Quiet(), 1);
        }

        Assert.Equal(GpuPressureStates.None, t.Current.State);

        Feed(t, OtherBusy(), 3);
        for (var i = 0; i < 4; i++)
        {
            Feed(t, Quiet(), 4);
            Feed(t, OtherBusy(), 1);
        }

        Assert.Equal(GpuPressureStates.Busy, t.Current.State);
    }

    [Fact]
    public void TheHostsOwnLoadAndMemoryNeverCountAsAnotherProgram()
    {
        var t = Tracker();
        // The engine alone uses 95 % of the engines and 7 of 8 GB: busy card, but all of it is ours.
        var own = new GpuPressureReading([new GpuProcessLoad(Engine, 95)], new Dictionary<int, long> { [Engine] = 7 * GiB }, 1 * GiB, 8 * GiB);
        Feed(t, own, 10);
        var c = t.Current;
        Assert.Equal(GpuPressureStates.None, c.State);
        Assert.Equal(0, c.OtherProcessesVramBytes);
        Assert.Equal(95, c.GpuUtilisationPercent);

        var self = new GpuPressureReading([new GpuProcessLoad(Environment.ProcessId, 95)], new Dictionary<int, long>(), 4 * GiB, 8 * GiB);
        var t2 = Tracker();
        Feed(t2, self, 5);
        Assert.Equal(GpuPressureStates.None, t2.Current.State);
    }

    [Fact]
    public void AnotherProgramHoldingMostMemoryIsBusyEvenWhenIdle()
    {
        var t = Tracker();
        var r = new GpuPressureReading([new GpuProcessLoad(Other, 1)], new Dictionary<int, long> { [Other] = 6 * GiB }, 1 * GiB, 8 * GiB);
        Feed(t, r, 3);
        Assert.Equal(GpuPressureStates.Busy, t.Current.State);
        Assert.Equal(GpuPressureReasons.OtherAppMemory, t.Current.Reason);
    }

    [Fact]
    public void WithoutPerProcessDataItIsUnknownNeverBusyOrNone()
    {
        var t = Tracker();
        Feed(t, new GpuPressureReading(null, null, null, null), 6);
        Assert.Equal(GpuPressureStates.Unknown, t.Current.State);
        Assert.Equal(GpuPressureReasons.NoCounters, t.Current.Reason);

        // Engine load is readable but per-process memory is not: quiet cannot be proved.
        var t2 = Tracker();
        Feed(t2, new GpuPressureReading([new GpuProcessLoad(Other, 5)], null, null, 8 * GiB), 6);
        Assert.Equal(GpuPressureStates.Unknown, t2.Current.State);
        Assert.Equal(GpuPressureReasons.NoPerProcessMemory, t2.Current.Reason);
        Assert.Null(t2.Current.OtherProcessesVramBytes);

        // A card total that is not known (several cards) also stays unknown.
        var t3 = Tracker();
        Feed(t3, new GpuPressureReading([new GpuProcessLoad(Other, 5)], new Dictionary<int, long> { [Other] = GiB }, null, null), 6);
        Assert.Equal(GpuPressureStates.Unknown, t3.Current.State);
    }

    [Fact]
    public void LoadFromAnotherProgramStillShowsBusyWhenMemoryIsNotMeasured()
    {
        var t = Tracker();
        Feed(t, new GpuPressureReading([new GpuProcessLoad(Other, 90)], null, null, null), 3);
        Assert.Equal(GpuPressureStates.Busy, t.Current.State);
        Assert.Null(t.Current.OtherProcessesVramBytes);
    }

    [Fact]
    public void OutputHasCountsAndFixedCodesOnly()
    {
        var t = Tracker();
        Feed(t, OtherBusy(), 3);
        var json = JsonSerializer.Serialize(t.Current, AiHostJsonContext.Default.GpuPressureInfo);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(["gpu_utilisation_percent", "other_processes_vram_bytes", "reason", "state"],
            doc.RootElement.EnumerateObject().Select(p => p.Name).Order().ToArray());
        Assert.DoesNotContain(Other.ToString(), json);
        Assert.DoesNotContain(".exe", json);
    }

    [Fact]
    public void SingleGpuTotalNeedsExactlyOneRealCard()
    {
        HardwareProfileHelper(out var one, out var two);
        Assert.Equal(8 * GiB, GpuPressureTracker.SingleGpuTotal(one));
        Assert.Null(GpuPressureTracker.SingleGpuTotal(two));
    }

    private static void HardwareProfileHelper(out Core.Abstractions.HardwareProfile one, out Core.Abstractions.HardwareProfile two)
    {
        var a = new Core.Abstractions.GpuProfile("A", "nvidia", "1", "1", 8 * GiB, 8 * GiB);
        var b = new Core.Abstractions.GpuProfile("B", "amd", "2", "1", 12 * GiB, 12 * GiB);
        var igpu = new Core.Abstractions.GpuProfile("I", "intel", "3", "1", 128L << 20, 128L << 20);
        one = new("windows", "x64", 8, 16 * GiB, [a, igpu], [], "f");
        two = new("windows", "x64", 8, 16 * GiB, [a, b], [], "f");
    }
}
