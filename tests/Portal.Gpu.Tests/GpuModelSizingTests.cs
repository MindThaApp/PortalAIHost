namespace Portal.Gpu.Tests;

public sealed class GpuModelSizingTests
{
    private const long Gb = GpuTestData.Gb;

    private static GpuModelSize Gpu(double gb) => GpuModelSizing.Recommend(GpuRunner.Vulkan, (long)(gb * Gb));

    [Fact]
    public void FourGb_IsSmallClass()
    {
        var s = Gpu(4);
        Assert.Equal(3, s.MaxParamsBillions);
        Assert.Equal("Q4_K_M", s.QuantHint);
        Assert.True(s.FullOffload);
    }

    [Fact]
    public void SharedMemoryCard_IsSmallClassWithoutFullOffload()
    {
        var s = Gpu(0);
        Assert.Equal(3, s.MaxParamsBillions);
        Assert.False(s.FullOffload);
    }

    [Fact]
    public void EightGb_Runs8BFullyOnGpu()
    {
        var s = Gpu(8);
        Assert.Equal(8, s.MaxParamsBillions);
        Assert.Equal("Q4_K_M", s.QuantHint);
        Assert.True(s.FullOffload);
    }

    [Fact]
    public void CardReportingSlightlyUnderEight_StillCountsAsEight()
    {
        Assert.Equal(8, Gpu(7.9).MaxParamsBillions);
        Assert.Equal(3, Gpu(6).MaxParamsBillions);
    }

    [Fact]
    public void TwelveGb_Runs14BQ4()
    {
        var s = Gpu(12);
        Assert.Equal(14, s.MaxParamsBillions);
        Assert.Equal("Q4_K_M", s.QuantHint);
    }

    [Fact]
    public void SixteenGb_Runs14BHigherQuantWithLargeContext()
    {
        var s = Gpu(16);
        Assert.Equal(14, s.MaxParamsBillions);
        Assert.Contains("Q5", s.QuantHint);
        Assert.Contains("Q6", s.QuantHint);
        Assert.True(s.SuggestedContext > Gpu(12).SuggestedContext);
    }

    [Fact]
    public void TwentyFourGb_Runs32B_And48GbRuns70B()
    {
        Assert.Equal(32, Gpu(24).MaxParamsBillions);
        Assert.Equal(70, Gpu(48).MaxParamsBillions);
        Assert.True(Gpu(48).FullOffload);
    }

    [Fact]
    public void Cpu_Runs4B_IgnoringAnyCard()
    {
        var s = GpuModelSizing.Recommend(GpuRunner.Cpu, 24 * Gb);
        Assert.Equal(4, s.MaxParamsBillions);
        Assert.False(s.FullOffload);
        Assert.Equal(s, GpuModelSizing.Recommend(GpuRunner.Cpu, 0));
    }

    [Fact]
    public void Sizes_NeverShrinkAsMemoryGrows()
    {
        var last = 0;
        foreach (var gb in new[] { 0.0, 2, 4, 8, 12, 16, 24, 48, 96 })
        {
            var p = Gpu(gb).MaxParamsBillions;
            Assert.True(p >= last, $"{gb} GB");
            last = p;
        }
    }
}
