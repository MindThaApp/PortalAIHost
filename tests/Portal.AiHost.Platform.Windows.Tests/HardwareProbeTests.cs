using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Platform.Windows.Hardware;
using Portal.AiHost.Platform.Windows.Power;

namespace Portal.AiHost.Platform.Windows.Tests;

public class HardwareProbeTests
{
    [Fact]
    public async Task ProbeReportsRamCoresAndDrives()
    {
        var probe = new WindowsHardwareProbe();
        var hw = await probe.ProbeAsync(CancellationToken.None);

        Assert.Equal("windows", hw.Os);
        Assert.True(hw.RamBytes > 1L << 30);
        Assert.True(hw.CpuCores >= 1);
        Assert.NotEmpty(hw.Drives);
        Assert.All(hw.Gpus, g => Assert.NotEqual("microsoft", g.Vendor));
        Assert.Equal(16, hw.Fingerprint.Length);
    }

    [Fact]
    public async Task FingerprintIsStableAcrossProbes()
    {
        var probe = new WindowsHardwareProbe();
        var a = await probe.ProbeAsync(CancellationToken.None);
        var b = await probe.ProbeAsync(CancellationToken.None);
        Assert.Equal(a.Fingerprint, b.Fingerprint);
    }

    [Fact]
    public void FingerprintChangesWithVramOrDriver()
    {
        var gpu = new GpuProfile("Radeon RX 6600", "amd", "0x1", "31.0.1", 8L << 30, 7L << 30);
        var baseFp = WindowsHardwareProbe.Fingerprint(64L << 30, 16, "x64", [gpu]);
        Assert.NotEqual(baseFp, WindowsHardwareProbe.Fingerprint(64L << 30, 16, "x64", [gpu with { Driver = "32.0.1" }]));
        Assert.NotEqual(baseFp, WindowsHardwareProbe.Fingerprint(128L << 30, 16, "x64", [gpu]));
        Assert.Equal(baseFp, WindowsHardwareProbe.Fingerprint((64L << 30) - (100L << 20), 16, "x64", [gpu]));
    }

    [Fact]
    public async Task LiveMemoryMatchesGpuList()
    {
        var probe = new WindowsHardwareProbe();
        var hw = await probe.ProbeAsync(CancellationToken.None);
        var mem = probe.GetMemory();
        Assert.InRange(mem.AvailableRamBytes, 1, mem.TotalRamBytes);
        Assert.Equal(hw.Gpus.Count, mem.FreeVramBytesPerGpu.Length);
    }

    [Fact]
    public void PowerCallsWork()
    {
        _ = PowerStatus.IsOnBattery();
        var pct = PowerStatus.BatteryPercent();
        Assert.True(pct is null or >= 0 and <= 100);

        var blocker = new PowerRequestSleepBlocker();
        var request = blocker.Acquire("Portal AI Host test");
        Assert.True(PowerRequestSleepBlocker.IsActive(request));
        request.Dispose();
        Assert.False(PowerRequestSleepBlocker.IsActive(request));
    }

    [Fact]
    public void BuildGpuProfiles_merges_dxgi_and_vulkan_budget_ignoring_4gb_dxgi_cap()
    {
        const long giB = 1L << 30;
        var adapters = new[]
        {
            new DxgiAdapter(
                Name: "AMD Radeon(TM) 8060S Graphics",
                VendorId: 0x1002,
                Luid: 12345,
                DedicatedVideoMemory: 4 * giB,
                SharedSystemMemory: 15 * giB,
                BudgetBytes: 4 * giB,
                CurrentUsageBytes: 0,
                Driver: "25.3.1",
                SharedBudgetBytes: 15 * giB),
        };
        var vulkan = new[]
        {
            new VulkanDeviceProbe("AMD Radeon(TM) 8060S Graphics", 96 * giB, 94 * giB),
        };

        var profiles = WindowsHardwareProbe.BuildGpuProfiles(adapters, vulkan);
        var gpu = Assert.Single(profiles);
        Assert.True(gpu.IsUnifiedMemory);
        Assert.Equal(96 * giB, gpu.VulkanVramBytes);
        Assert.Equal(94 * giB, gpu.VulkanFreeBytes);
        Assert.True(gpu.EffectiveVramBytes >= 96 * giB);
    }

    [Fact]
    public void BuildGpuProfiles_uses_real_dxgi_dedicated_and_shared_without_hardcoding_50_percent()
    {
        const long giB = 1L << 30;
        var dedicated = (long)(95.8 * giB);
        var shared = (long)(12.4 * giB); // deliberately not 50% of RAM
        var adapters = new[]
        {
            new DxgiAdapter(
                Name: "AMD Radeon(TM) 8060S Graphics",
                VendorId: 0x1002,
                Luid: 999,
                DedicatedVideoMemory: dedicated,
                SharedSystemMemory: shared,
                BudgetBytes: dedicated,
                CurrentUsageBytes: 0,
                Driver: "25.3.1",
                SharedBudgetBytes: shared),
        };
        var vulkan = new[]
        {
            new VulkanDeviceProbe("AMD Radeon(TM) 8060S Graphics", (long)(127.4 * giB), (long)(125.0 * giB)),
        };

        var gpu = Assert.Single(WindowsHardwareProbe.BuildGpuProfiles(adapters, vulkan));
        Assert.True(gpu.IsUnifiedMemory);
        Assert.Equal(dedicated, gpu.DedicatedVramBytes);
        Assert.Equal(shared, gpu.EffectiveSharedMemoryBytes);
        Assert.Equal(dedicated + shared, gpu.EffectiveVramBytes);
    }
}
