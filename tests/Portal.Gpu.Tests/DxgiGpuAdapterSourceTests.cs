namespace Portal.Gpu.Tests;

public sealed class DxgiGpuAdapterSourceTests
{
    [Fact]
    public void GetAdapters_DoesNotThrow_AndNamesEveryAdapter()
    {
        var list = new DxgiGpuAdapterSource().GetAdapters();
        Assert.NotNull(list);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Empty(list);
            return;
        }

        Assert.All(list, a => Assert.False(string.IsNullOrWhiteSpace(a.Name)));
    }
}
