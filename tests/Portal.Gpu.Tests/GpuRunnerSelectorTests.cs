namespace Portal.Gpu.Tests;

public sealed class GpuRunnerSelectorTests
{
    private static GpuRunnerChoice Auto(Scenario s) =>
        GpuRunnerSelector.Choose(s.Listed, s.Availability, GpuRunnerOverride.Auto);

    private static Scenario Find(string name) => GpuTestData.All.Single(s => s.Name == name);

    [Fact]
    public void Auto_Nvidia24_UsesCuda()
    {
        var c = Auto(Find("nvidia24"));
        Assert.Equal(GpuRunner.Cuda, c.Runner);
        Assert.Equal(GpuChoiceReason.NvidiaCuda, c.Reason);
        Assert.False(c.NeedsDownload);
        Assert.Equal("NVIDIA GeForce RTX 4090", c.Adapter!.Name);
    }

    [Fact]
    public void Auto_Nvidia8_CudaDownloadable_ChoosesCudaButNeedsDownload()
    {
        var c = Auto(Find("nvidia8-cuda-downloadable"));
        Assert.Equal(GpuRunner.Cuda, c.Runner);
        Assert.True(c.NeedsDownload);
        Assert.Equal(GpuChoiceReason.NvidiaCudaNeedsDownload, c.Reason);
    }

    [Fact]
    public void Auto_Nvidia8_NoCudaBuild_FallsBackToVulkan()
    {
        var c = Auto(Find("nvidia8-no-cuda"));
        Assert.Equal(GpuRunner.Vulkan, c.Runner);
        Assert.Equal(GpuChoiceReason.NvidiaVulkanFallback, c.Reason);
    }

    [Fact]
    public void Auto_AmdAndIntel_UseVulkan()
    {
        Assert.Equal(GpuChoiceReason.AmdVulkan, Auto(Find("amd-rx6600")).Reason);
        Assert.Equal(GpuRunner.Vulkan, Auto(Find("amd-rx6600")).Runner);
        Assert.Equal(GpuChoiceReason.IntelVulkan, Auto(Find("intel-arc")).Reason);
        Assert.Equal(GpuRunner.Vulkan, Auto(Find("intel-integrated-only")).Runner);
        Assert.Equal(GpuRunner.Vulkan, Auto(Find("other-vendor")).Runner);
    }

    [Fact]
    public void Auto_NoUsableGpu_UsesCpu()
    {
        var none = Auto(Find("none"));
        Assert.Equal(GpuRunner.Cpu, none.Runner);
        Assert.Equal(GpuChoiceReason.NoAdapter, none.Reason);
        Assert.Null(none.Adapter);

        var soft = Auto(Find("software-only"));
        Assert.Equal(GpuRunner.Cpu, soft.Runner);
        Assert.Equal(GpuChoiceReason.SoftwareOnly, soft.Reason);
        Assert.Null(soft.Adapter);
    }

    [Fact]
    public void Auto_RunnerMissing_UsesCpuAndSaysWhy()
    {
        var c = Auto(Find("amd-no-vulkan-build"));
        Assert.Equal(GpuRunner.Cpu, c.Runner);
        Assert.Equal(GpuChoiceReason.VulkanBuildMissing, c.Reason);
        Assert.NotNull(c.Adapter);
        Assert.Equal(GpuRunner.Cpu, Auto(Find("nvidia-nothing-installed")).Runner);
    }

    [Fact]
    public void Auto_Hybrid_PicksDiscreteCard()
    {
        var c = Auto(Find("hybrid-laptop"));
        Assert.Equal(GpuRunner.Cuda, c.Runner);
        Assert.Equal(GpuVendor.Nvidia, c.Adapter!.Vendor);
    }

    [Fact]
    public void Auto_TwoDiscreteCards_PicksMoreMemory()
    {
        var c = GpuRunnerSelector.Choose([GpuTestData.Rtx3070, GpuTestData.ArcA770], GpuTestData.AllBuilds, GpuRunnerOverride.Auto);
        Assert.Equal(GpuVendor.Intel, c.Adapter!.Vendor);
        Assert.Equal(GpuRunner.Vulkan, c.Runner);
    }

    [Fact]
    public void Override_EveryValueInEveryScenario_WorksOrSaysWhy()
    {
        foreach (var s in GpuTestData.All)
        {
            var auto = Auto(s);
            var hasNvidia = s.Adapters.Any(a => !a.IsSoftware && a.Vendor == GpuVendor.Nvidia);
            var hasGpu = s.Adapters.Any(a => !a.IsSoftware);
            var a = s.Availability;
            foreach (var ov in new[] { GpuRunnerOverride.Auto, GpuRunnerOverride.Cuda, GpuRunnerOverride.Vulkan, GpuRunnerOverride.Cpu })
            {
                var c = GpuRunnerSelector.Choose(s.Listed, a, ov);
                var tag = $"{s.Name}/{ov}";
                if (ov == GpuRunnerOverride.Auto)
                {
                    Assert.Equal(auto, c);
                    continue;
                }

                var possible = ov switch
                {
                    GpuRunnerOverride.Cuda => hasNvidia && a.CudaAvailable,
                    GpuRunnerOverride.Vulkan => hasGpu && a.VulkanPresent,
                    _ => a.CpuPresent,
                };
                if (possible)
                {
                    Assert.False(c.OverrideRejected, tag);
                    Assert.Equal(Enum.Parse<GpuRunner>(ov.ToString()), c.Runner);
                    Assert.Equal(ov == GpuRunnerOverride.Cpu, c.Adapter == null);
                    if (ov == GpuRunnerOverride.Cuda)
                    {
                        Assert.Equal(GpuVendor.Nvidia, c.Adapter!.Vendor);
                        Assert.Equal(a.CudaNeedsDownload, c.NeedsDownload);
                    }
                }
                else
                {
                    Assert.True(c.OverrideRejected, tag);
                    Assert.Equal(auto.Runner, c.Runner);
                    Assert.Equal(auto.Adapter, c.Adapter);
                    Assert.Contains(c.Reason, new[]
                    {
                        GpuChoiceReason.OverrideCudaNoNvidia, GpuChoiceReason.OverrideCudaNoBuild,
                        GpuChoiceReason.OverrideVulkanNoGpu, GpuChoiceReason.OverrideVulkanSoftwareOnly,
                        GpuChoiceReason.OverrideVulkanNoBuild, GpuChoiceReason.OverrideCpuNoBuild,
                    });
                }
            }
        }
    }

    [Fact]
    public void Override_ImpossibleCases_NameTheCause()
    {
        Assert.Equal(GpuChoiceReason.OverrideCudaNoNvidia,
            GpuRunnerSelector.Choose(Find("amd-rx6600").Listed, GpuTestData.AllBuilds, GpuRunnerOverride.Cuda).Reason);
        Assert.Equal(GpuChoiceReason.OverrideCudaNoBuild,
            GpuRunnerSelector.Choose(Find("nvidia8-no-cuda").Listed, GpuTestData.NoCudaAtAll, GpuRunnerOverride.Cuda).Reason);
        Assert.Equal(GpuChoiceReason.OverrideVulkanNoGpu,
            GpuRunnerSelector.Choose(Find("none").Listed, GpuTestData.AllBuilds, GpuRunnerOverride.Vulkan).Reason);
        Assert.Equal(GpuChoiceReason.OverrideVulkanSoftwareOnly,
            GpuRunnerSelector.Choose(Find("software-only").Listed, GpuTestData.AllBuilds, GpuRunnerOverride.Vulkan).Reason);
        Assert.Equal(GpuChoiceReason.OverrideVulkanNoBuild,
            GpuRunnerSelector.Choose(Find("amd-no-vulkan-build").Listed, GpuTestData.NoVulkan, GpuRunnerOverride.Vulkan).Reason);
        Assert.Equal(GpuChoiceReason.OverrideCpuNoBuild,
            GpuRunnerSelector.Choose(Find("amd-rx6600").Listed, GpuTestData.NothingInstalled, GpuRunnerOverride.Cpu).Reason);
    }

    [Fact]
    public void Override_VulkanOnNvidia_UsesVulkanWithThatCard()
    {
        var c = GpuRunnerSelector.Choose(Find("nvidia24").Listed, GpuTestData.AllBuilds, GpuRunnerOverride.Vulkan);
        Assert.Equal(GpuRunner.Vulkan, c.Runner);
        Assert.Equal(GpuChoiceReason.OverrideVulkan, c.Reason);
        Assert.Equal(GpuVendor.Nvidia, c.Adapter!.Vendor);
    }

    [Fact]
    public void Override_CpuOnBigCard_UsesCpu()
    {
        var c = GpuRunnerSelector.Choose(Find("nvidia24").Listed, GpuTestData.AllBuilds, GpuRunnerOverride.Cpu);
        Assert.Equal(GpuRunner.Cpu, c.Runner);
        Assert.Equal(GpuChoiceReason.OverrideCpu, c.Reason);
    }
}
