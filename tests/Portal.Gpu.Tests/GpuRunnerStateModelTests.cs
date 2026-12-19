namespace Portal.Gpu.Tests;

public sealed class GpuRunnerStateModelTests
{
    private static GpuRunnerView View(string scenario, GpuRunnerOverride ov = GpuRunnerOverride.Auto)
    {
        var s = GpuTestData.All.Single(x => x.Name == scenario);
        return GpuRunnerStateModel.From(new GpuRunnerFacts(s.Listed, s.Availability, ov));
    }

    [Fact]
    public void EveryState_IsReachedAndItsLineIsDistinct()
    {
        var lines = new HashSet<string>();
        foreach (var (state, facts) in GpuTestData.OnePerState)
        {
            var v = GpuRunnerStateModel.From(facts);
            Assert.Equal(state, v.State);
            Assert.False(string.IsNullOrWhiteSpace(v.StatusLine));
            Assert.True(lines.Add(v.StatusLine), $"duplicate line for {state}");
        }

        Assert.Equal(Enum.GetValues<GpuRunnerState>().Length, GpuTestData.OnePerState.Length);
    }

    [Fact]
    public void NoGpu_SaysTheCpuRunsTheModel()
    {
        var v = View("none");
        Assert.Equal(GpuRunnerState.NoGpu, v.State);
        Assert.Equal("No usable graphics card found; the CPU runs the model.", v.StatusLine);
        Assert.Equal(GpuRunner.Cpu, v.Choice.Runner);
        Assert.Equal(GpuPrimaryAction.ChooseModel, v.PrimaryAction);
        Assert.Equal(4, v.Sizing.MaxParamsBillions);
    }

    [Fact]
    public void SoftwareOnly_NamesTheAdapter()
    {
        var v = View("software-only");
        Assert.Equal(GpuRunnerState.SoftwareOnly, v.State);
        Assert.Contains("Microsoft Basic Render Driver", v.StatusLine);
    }

    [Fact]
    public void NvidiaCuda_StatusNamesCardAndVram()
    {
        var v = View("nvidia24");
        Assert.Equal(GpuRunnerState.NvidiaCuda, v.State);
        Assert.Contains("NVIDIA GeForce RTX 4090", v.StatusLine);
        Assert.Contains("24 GB", v.StatusLine);
        Assert.Contains("CUDA", v.StatusLine);
        Assert.Equal(GpuPrimaryAction.ChooseModel, v.PrimaryAction);
        Assert.False(v.PrimaryActionNeedsConsent);
        Assert.Equal(32, v.Sizing.MaxParamsBillions);
    }

    [Fact]
    public void NvidiaNeedsRuntime_OffersDownloadOnlyWithConsent()
    {
        var v = View("nvidia8-cuda-downloadable");
        Assert.Equal(GpuRunnerState.NvidiaNeedsRuntime, v.State);
        Assert.Equal(GpuPrimaryAction.DownloadCuda, v.PrimaryAction);
        Assert.Equal("Download CUDA runtime", v.PrimaryActionLabel);
        Assert.True(v.PrimaryActionNeedsConsent);
        Assert.Contains("8 GB", v.StatusLine);
        Assert.Contains("Vulkan", v.StatusLine);
    }

    [Fact]
    public void OnlyTheDownloadActionNeedsConsent()
    {
        foreach (var (_, facts) in GpuTestData.OnePerState)
        {
            var v = GpuRunnerStateModel.From(facts);
            Assert.Equal(v.PrimaryAction == GpuPrimaryAction.DownloadCuda, v.PrimaryActionNeedsConsent);
            Assert.NotNull(v.PrimaryActionLabel);
            Assert.NotNull(v.PrimaryActionTooltip);
        }
    }

    [Fact]
    public void AmdAndIntel_AreVulkanStates()
    {
        var amd = View("amd-rx6600");
        Assert.Equal(GpuRunnerState.AmdVulkan, amd.State);
        Assert.Contains("Radeon RX 6600", amd.StatusLine);
        Assert.Contains("8 GB", amd.StatusLine);
        Assert.Equal(GpuRunnerState.IntelVulkan, View("intel-arc").State);
        Assert.Equal(GpuRunnerState.IntelVulkan, View("intel-integrated-only").State);
        Assert.Contains("shared memory", View("intel-integrated-only").StatusLine);
    }

    [Fact]
    public void Hybrid_PicksDiscreteAndSaysIntegratedIsIgnored()
    {
        var v = View("hybrid-laptop");
        Assert.Equal(GpuRunnerState.NvidiaCuda, v.State);
        Assert.Contains("RTX 4060", v.StatusLine);
        Assert.Contains("integrated Intel(R) UHD Graphics 770 is ignored", v.StatusLine);
        Assert.DoesNotContain("integrated", View("intel-integrated-only").StatusLine);
        Assert.DoesNotContain("ignored", View("nvidia24").StatusLine);
    }

    [Fact]
    public void RunnerMissing_AsksForRepair()
    {
        var v = View("amd-no-vulkan-build");
        Assert.Equal(GpuRunnerState.RunnerMissing, v.State);
        Assert.Equal(GpuPrimaryAction.RepairInstall, v.PrimaryAction);
    }

    [Fact]
    public void OverrideApplied_AndImpossible_StateAndAction()
    {
        var ok = View("nvidia24", GpuRunnerOverride.Cpu);
        Assert.Equal(GpuRunnerState.OverrideApplied, ok.State);
        Assert.Equal(GpuRunnerOverride.Cpu, ok.SelectedOverride);
        Assert.Equal(4, ok.Sizing.MaxParamsBillions);

        var bad = View("amd-rx6600", GpuRunnerOverride.Cuda);
        Assert.Equal(GpuRunnerState.OverrideImpossible, bad.State);
        Assert.Contains("No NVIDIA card was found", bad.StatusLine);
        Assert.Equal(GpuPrimaryAction.ClearOverride, bad.PrimaryAction);
        Assert.Equal(GpuRunner.Vulkan, bad.Choice.Runner);
    }

    [Fact]
    public void OverrideCuda_WhenDownloadNeeded_OffersDownload()
    {
        var v = View("nvidia8-cuda-downloadable", GpuRunnerOverride.Cuda);
        Assert.Equal(GpuRunnerState.OverrideApplied, v.State);
        Assert.Equal(GpuPrimaryAction.DownloadCuda, v.PrimaryAction);
        Assert.True(v.PrimaryActionNeedsConsent);
    }

    [Fact]
    public void Options_DisabledOnesCarryAReason_AndMatchTheSelector()
    {
        foreach (var s in GpuTestData.All)
        {
            var v = GpuRunnerStateModel.From(new GpuRunnerFacts(s.Listed, s.Availability));
            Assert.Equal(4, v.OverrideOptions.Count);
            Assert.True(v.OverrideOptions.Single(o => o.Value == GpuRunnerOverride.Auto).Enabled);
            foreach (var o in v.OverrideOptions)
            {
                Assert.Equal(!o.Enabled, !string.IsNullOrEmpty(o.DisabledReason));
                var rejected = GpuRunnerSelector.Choose(s.Listed, s.Availability, o.Value).OverrideRejected;
                Assert.Equal(rejected, !o.Enabled);
            }
        }
    }

    [Fact]
    public void Options_ReasonTexts()
    {
        string? Reason(string scenario, GpuRunnerOverride ov) =>
            View(scenario).OverrideOptions.Single(o => o.Value == ov).DisabledReason;

        Assert.Equal("No NVIDIA card was found", Reason("amd-rx6600", GpuRunnerOverride.Cuda));
        Assert.Equal("No usable graphics card was found", Reason("none", GpuRunnerOverride.Vulkan));
        Assert.Equal("Only a software graphics adapter was found", Reason("software-only", GpuRunnerOverride.Vulkan));
        Assert.Null(Reason("nvidia24", GpuRunnerOverride.Cuda));
        Assert.Null(Reason("nvidia8-cuda-downloadable", GpuRunnerOverride.Cuda));
        Assert.NotNull(Reason("nvidia8-no-cuda", GpuRunnerOverride.Cuda));
        Assert.Equal("The Vulkan runner is not installed", Reason("amd-no-vulkan-build", GpuRunnerOverride.Vulkan));
    }

    [Fact]
    public void EveryScenarioAndOverride_ProducesAnHonestNonEmptyView()
    {
        foreach (var s in GpuTestData.All)
        {
            foreach (var ov in Enum.GetValues<GpuRunnerOverride>())
            {
                var v = GpuRunnerStateModel.From(new GpuRunnerFacts(s.Listed, s.Availability, ov));
                var tag = $"{s.Name}/{ov}";
                Assert.False(string.IsNullOrWhiteSpace(v.StatusLine), tag);
                Assert.Equal(ov, v.SelectedOverride);
                if (v.State != GpuRunnerState.OverrideImpossible && v.Choice.Adapter != null && v.Choice.Runner != GpuRunner.Cpu)
                {
                    Assert.Contains(v.Choice.Adapter.Name, v.StatusLine);
                }
            }
        }
    }
}
