using Portal.AiHost.Contracts;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Catalogue;
using Portal.AiHost.Core.Planning;

namespace Portal.AiHost.Core.Tests.Models;

public class ModelFitCheckTests
{
    private const long GiB = 1L << 30;

    private static readonly IReadOnlyList<CatalogueEntry> Seed = CatalogueValidator.Parse(TestData.SeedCatalogueBytes()).Catalogue!.Models;

    private static FitModel Of(CatalogueEntry e) => new(e.Kind, e.TotalBytes, e, e.MinVramGb);

    [Fact]
    public void NoHardwareInfoIsUnknownNeverAGuess()
    {
        var r = ModelFitCheck.Evaluate(new FitModel("chat", 4 * GiB), null, null);
        Assert.Equal(FitLevels.Unknown, r.Level);
        Assert.Equal(FitReasons.NoHardwareInfo, r.Reason);
    }

    [Fact]
    public void UnknownSizeIsUnknown()
    {
        var r = ModelFitCheck.Evaluate(new FitModel("image", 0), PlanningTests.Rx6600With64.Hw, PlanningTests.Rx6600With64.Mem);
        Assert.Equal(FitLevels.Unknown, r.Level);
        Assert.Equal(FitReasons.SizeUnknown, r.Reason);
    }

    [Fact]
    public void SmallModelOnBigMachineIsYesWithoutAReason()
    {
        var small = Seed.First(e => e.Kind == "chat" && CatalogueValidator.IsSupported(e) && e.TotalBytes < 3 * GiB);
        var r = ModelFitCheck.Evaluate(Of(small), PlanningTests.Rtx5090With128.Hw, PlanningTests.Rtx5090With128.Mem);
        Assert.Equal(FitLevels.Yes, r.Level);
        Assert.Null(r.Reason);
    }

    [Fact]
    public void HugeModelOnSmallLaptopIsNo()
    {
        var huge = Seed.Where(e => e.Kind == "chat" && CatalogueValidator.IsSupported(e)).OrderByDescending(e => e.TotalBytes).First();
        var r = ModelFitCheck.Evaluate(Of(huge), PlanningTests.Laptop8.Hw, PlanningTests.Laptop8.Mem);
        Assert.Equal(FitLevels.No, r.Level);
        Assert.Equal(FitReasons.RamShort, r.Reason);
    }

    [Fact]
    public void PartialOffloadIsTight()
    {
        // A model that needs the processor to help the 8 GB card: fits, but only with offload.
        var machine = PlanningTests.Rx6600With64;
        var settings = new PlannerSettings();
        var budget = MemoryBudget.From(machine.Hw, Recommender.Typical(machine.Hw, machine.Mem, settings), settings);
        var offload = Seed.Where(e => e.Kind == "chat" && CatalogueValidator.IsSupported(e))
            .Select(e => (Entry: e, Plan: PlacementPlanner.Plan(e, budget, settings)))
            .First(x => x.Plan.Fits && x.Plan.Placement is { } p && p.Backend != "cpu" && p.GpuLayers < p.TotalLayers);
        var r = ModelFitCheck.Evaluate(Of(offload.Entry), machine.Hw, machine.Mem);
        Assert.Equal(FitLevels.Tight, r.Level);
        Assert.Equal(FitReasons.VramShort, r.Reason);
    }

    /// <summary>The level <c>no</c> and the load refusal come from the same planner and must agree for every catalogue model.</summary>
    [Theory]
    [MemberData(nameof(Machines))]
    public void NoMeansTheLoadWouldBeRefused(PlanningTests.Machine machine)
    {
        var settings = new PlannerSettings();
        var budget = MemoryBudget.From(machine.Hw, Recommender.Typical(machine.Hw, machine.Mem, settings), settings);
        foreach (var e in Seed.Where(e => CatalogueValidator.IsSupported(e) && e.Memory.NLayers > 0 && e.Memory.WeightsBytes > 0))
        {
            var refused = !PlacementPlanner.Plan(e, budget, settings).Fits;
            var level = ModelFitCheck.Evaluate(Of(e), machine.Hw, machine.Mem, settings).Level;
            Assert.Equal(refused, level == FitLevels.No);
        }
    }

    public static TheoryData<PlanningTests.Machine> Machines => new()
    {
        PlanningTests.Rx6600With64, PlanningTests.MacBook24, PlanningTests.Rtx5090With64, PlanningTests.Laptop8,
    };

    [Fact]
    public void SizeOnlyModelsUseTheBudgets()
    {
        var m = PlanningTests.Rx6600With64;
        Assert.Equal(FitLevels.Yes, ModelFitCheck.Evaluate(new FitModel("voice", 1 * GiB), m.Hw, m.Mem).Level);
        Assert.Equal(FitLevels.No, ModelFitCheck.Evaluate(new FitModel("image", 200 * GiB), m.Hw, m.Mem).Level);
        var needsGpu = ModelFitCheck.Evaluate(new FitModel("video", 5 * GiB, null, 24), PlanningTests.Laptop8.Hw, PlanningTests.Laptop8.Mem);
        Assert.Equal(FitLevels.No, needsGpu.Level);
    }
}
