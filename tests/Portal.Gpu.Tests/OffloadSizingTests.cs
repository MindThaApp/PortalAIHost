
using Portal.Gpu;
using Xunit;

namespace Portal.Gpu.Tests;

public class OffloadSizingTests
{
    private const long G = 1024L * 1024 * 1024;

    private static GpuRunnerChoice Choice(long vram, bool cpu = false)
    {
        var adapters = new[] { GpuAdapterClassifier.Create(0x1002, "AMD Radeon RX 6600", vram, false) };
        return GpuRunnerSelector.Choose(adapters, new GpuRunnerAvailability(false, false, true, true), cpu ? GpuRunnerOverride.Cpu : GpuRunnerOverride.Auto);
    }

    [Fact] public void Model_that_fits_goes_fully_on_the_gpu() => Assert.Equal(32, OffloadSizing.GpuLayers(Choice(8 * G), 32, 4L * G));

    [Fact]
    public void Model_too_big_for_vram_is_split_with_the_rest_in_system_ram()
    {
        var layers = OffloadSizing.GpuLayers(Choice(8 * G), 40, 12L * G);
        Assert.InRange(layers, 1, 39);
        Assert.True(layers * (12.0 * G / 40) <= 8 * G - OffloadSizing.VramReserveBytes + 1);
    }

    [Fact] public void Cpu_runner_offloads_nothing() => Assert.Equal(0, OffloadSizing.GpuLayers(Choice(8 * G, cpu: true), 32, 4L * G));
    [Fact] public void Tiny_vram_offloads_nothing() => Assert.Equal(0, OffloadSizing.GpuLayers(Choice(1 * G), 32, 4L * G));
    [Fact] public void No_gpu_offloads_nothing() => Assert.Equal(0, OffloadSizing.GpuLayers(GpuRunnerSelector.Choose([], new GpuRunnerAvailability(false, false, true, true), GpuRunnerOverride.Auto), 32, 4L * G));

    [Fact]
    public void Rx6600_gets_vulkan_and_an_8b_model()
    {
        var view = GpuRunnerStateModel.From(new GpuRunnerFacts([GpuAdapterClassifier.Create(0x1002, "AMD Radeon RX 6600", 8 * G, false)], new GpuRunnerAvailability(false, false, true, true)));
        Assert.Equal(GpuRunner.Vulkan, view.Choice.Runner);
        Assert.Equal(8, view.Sizing.MaxParamsBillions);
    }
}
