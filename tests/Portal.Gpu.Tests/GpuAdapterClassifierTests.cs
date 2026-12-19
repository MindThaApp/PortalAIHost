namespace Portal.Gpu.Tests;

public sealed class GpuAdapterClassifierTests
{
    [Fact]
    public void VendorIds_MapToVendors()
    {
        Assert.Equal(GpuVendor.Nvidia, GpuAdapterClassifier.Classify(0x10DE, "x"));
        Assert.Equal(GpuVendor.Amd, GpuAdapterClassifier.Classify(0x1002, "x"));
        Assert.Equal(GpuVendor.Intel, GpuAdapterClassifier.Classify(0x8086, "x"));
        Assert.Equal(GpuVendor.Other, GpuAdapterClassifier.Classify(0x1234, "Contoso"));
    }

    [Fact]
    public void Names_MapToVendorsWhenIdIsUnknown()
    {
        Assert.Equal(GpuVendor.Nvidia, GpuAdapterClassifier.Classify(0, "GeForce GTX 1060"));
        Assert.Equal(GpuVendor.Amd, GpuAdapterClassifier.Classify(0, "Radeon RX 580"));
        Assert.Equal(GpuVendor.Intel, GpuAdapterClassifier.Classify(0, "Intel(R) UHD Graphics"));
    }

    [Fact]
    public void SoftwareAdapters_AreFlagged()
    {
        Assert.True(GpuAdapterClassifier.IsSoftware(0x1414, "anything"));
        Assert.True(GpuAdapterClassifier.IsSoftware(0, "Microsoft Basic Render Driver"));
        Assert.True(GpuAdapterClassifier.IsSoftware(0, "WARP Adapter"));
        Assert.True(GpuAdapterClassifier.IsSoftware(0, "Microsoft Basic Display Adapter"));
        Assert.False(GpuAdapterClassifier.IsSoftware(0x10DE, "NVIDIA GeForce RTX 3070"));
        Assert.True(GpuTestData.Warp.IsSoftware);
        Assert.False(GpuTestData.Warp.IsIntegrated);
    }

    [Fact]
    public void Integrated_GuessFollowsNameAndMemory()
    {
        Assert.True(GpuTestData.IntelUhd.IsIntegrated);
        Assert.False(GpuTestData.ArcA770.IsIntegrated);
        Assert.False(GpuTestData.Rtx4060Laptop.IsIntegrated);
        Assert.False(GpuTestData.Rx6600.IsIntegrated);
        Assert.True(GpuAdapterClassifier.Create(0x1002, "AMD Radeon(TM) Graphics", 512L * 1024 * 1024).IsIntegrated);
        Assert.False(GpuAdapterClassifier.Create(0x1002, "AMD Radeon(TM) Graphics", 512L * 1024 * 1024, isIntegrated: false).IsIntegrated);
    }

    [Fact]
    public void FakeSource_ReturnsItsAdapters()
    {
        IGpuAdapterSource source = new FakeGpuAdapterSource(GpuTestData.Rx6600);
        Assert.Single(source.GetAdapters());
    }
}
