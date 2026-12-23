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
    public void EnvironmentStamp_invalidates_on_gpu_driver_or_ram_change_and_ignores_luid_or_budget()
    {
        const long giB = 1L << 30;
        var a1 = new DxgiAdapter("NVIDIA GeForce RTX 4070", 0x10DE, 0x1111, 12 * giB, 16 * giB, 10 * giB, 1 * giB, "560.94");
        var baseStamp = WindowsHardwareProbe.BuildEnvironmentStamp(32 * giB, 16, "x64", [a1]);

        // Boot-volatile LUID, BudgetBytes, CurrentUsageBytes changes must keep the stamp identical.
        var rebootedAdapter = a1 with { Luid = 0x9999, BudgetBytes = 7 * giB, CurrentUsageBytes = 4 * giB };
        Assert.True(baseStamp.Matches(WindowsHardwareProbe.BuildEnvironmentStamp(32 * giB, 16, "x64", [rebootedAdapter])));

        // Driver update invalidates stamp.
        Assert.False(baseStamp.Matches(WindowsHardwareProbe.BuildEnvironmentStamp(32 * giB, 16, "x64", [a1 with { Driver = "572.16" }])));

        // GPU swap or second GPU invalidates stamp.
        Assert.False(baseStamp.Matches(WindowsHardwareProbe.BuildEnvironmentStamp(32 * giB, 16, "x64", [a1 with { Name = "NVIDIA GeForce RTX 4090", DedicatedVideoMemory = 24 * giB }])));
        Assert.False(baseStamp.Matches(WindowsHardwareProbe.BuildEnvironmentStamp(32 * giB, 16, "x64", [])));

        // RAM size change invalidates stamp.
        Assert.False(baseStamp.Matches(WindowsHardwareProbe.BuildEnvironmentStamp(64 * giB, 16, "x64", [a1])));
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
    public void BuildGpuProfiles_caps_a_discrete_card_by_dxgi_when_vulkan_flags_a_system_memory_heap_device_local()
    {
        const long giB = 1L << 30;
        var dxgi = (long)(7.96 * giB);
        var adapters = new[]
        {
            new DxgiAdapter("AMD Radeon RX 6600", 0x1002, 777, dxgi, 0, dxgi, 0, "30.0.14023.3004", 0),
        };
        var heaps = new[]
        {
            new VulkanPhysicalDeviceMemory("AMD Radeon RX 6600", 0x1002, 0x73ff, 777, IsIntegrated: false, HasMemoryBudgetExtension: true,
            [
                new VulkanHeapInfo(0, dxgi, IsDeviceLocal: true, BudgetBytes: dxgi, UsageBytes: giB / 2),
                new VulkanHeapInfo(1, (long)(23.9 * giB), IsDeviceLocal: true, BudgetBytes: (long)(23.9 * giB), UsageBytes: 0),
                new VulkanHeapInfo(2, 31 * giB, IsDeviceLocal: false, BudgetBytes: 0, UsageBytes: 0),
            ]),
        };

        var gpu = Assert.Single(WindowsHardwareProbe.BuildGpuProfiles(adapters, [], heaps));
        Assert.False(gpu.IsUnifiedMemory);
        Assert.Equal(dxgi, gpu.DedicatedVramBytes);
        Assert.True(gpu.DedicatedBudgetBytes <= dxgi, "free budget must never exceed the card's own memory");
        Assert.True(gpu.VulkanVramBytes <= dxgi);
    }

    [Fact]
    public void BuildGpuProfiles_keeps_a_small_integrated_gpu_small_when_vulkan_lists_system_memory_as_device_local()
    {
        const long giB = 1L << 30;
        var dxgi = (long)(1.97 * giB);
        var adapters = new[]
        {
            new DxgiAdapter("AMD Radeon(TM) Graphics", 0x1002, 555, dxgi, 16 * giB, dxgi, 0, "32.0.1", 16 * giB),
        };
        var heaps = new[]
        {
            new VulkanPhysicalDeviceMemory("AMD Radeon(TM) Graphics", 0x1002, 0x13c0, 555, IsIntegrated: true, HasMemoryBudgetExtension: true,
            [
                new VulkanHeapInfo(0, (long)(31.85 * giB), IsDeviceLocal: true, BudgetBytes: (long)(31.85 * giB), UsageBytes: 0),
                new VulkanHeapInfo(1, 31 * giB, IsDeviceLocal: false, BudgetBytes: 0, UsageBytes: 0),
            ]),
        };

        var gpu = Assert.Single(WindowsHardwareProbe.BuildGpuProfiles(adapters, [], heaps));
        Assert.True(gpu.IsUnifiedMemory);
        Assert.Equal(dxgi, gpu.DedicatedVramBytes);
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

    [Fact]
    public void BuildGpuProfiles_two_heap_uma_reads_per_heap_vulkan_and_ignores_list_devices_combined_sum()
    {
        const long giB = 1L << 30;
        const long miB = 1L << 20;
        var heap0Size = (long)(15.82 * giB);
        var heap0Budget = (long)(15.03 * giB);
        var heap1Size = 96 * giB;
        var heap1Budget = (long)(91.20 * giB);

        var adapters = new[]
        {
            new DxgiAdapter(
                Name: "AMD Radeon(TM) Graphics",
                VendorId: 0x1002,
                Luid: 0x12345678,
                DedicatedVideoMemory: 4 * giB, // simulated legacy DXGI cap
                SharedSystemMemory: heap0Size,
                BudgetBytes: 4 * giB,
                CurrentUsageBytes: 0,
                Driver: "25.3.1",
                SharedBudgetBytes: heap0Budget),
        };
        // Simulated llama-server --list-devices combined sum (must NOT be used as fit or free number).
        var combinedListDevices = new[]
        {
            new VulkanDeviceProbe("AMD Radeon(TM) Graphics", 114_507 * miB, 108_782 * miB),
        };
        var vulkanHeaps = new[]
        {
            new VulkanPhysicalDeviceMemory(
                Name: "AMD Radeon(TM) Graphics",
                VendorId: 0x1002,
                DeviceId: 0x1586,
                Luid: 0x12345678,
                IsIntegrated: true,
                HasMemoryBudgetExtension: true,
                Heaps:
                [
                    new VulkanHeapInfo(0, heap0Size, IsDeviceLocal: false, BudgetBytes: heap0Budget, UsageBytes: 0),
                    new VulkanHeapInfo(1, heap1Size, IsDeviceLocal: true, BudgetBytes: heap1Budget, UsageBytes: 0),
                ]),
        };

        var gpu = Assert.Single(WindowsHardwareProbe.BuildGpuProfiles(adapters, combinedListDevices, vulkanHeaps));
        Assert.True(gpu.IsUnifiedMemory);
        Assert.Equal(heap1Size, gpu.DedicatedVramBytes);
        Assert.Equal(heap1Budget, gpu.DedicatedBudgetBytes);
        Assert.Equal(heap0Size, gpu.EffectiveSharedMemoryBytes);
        Assert.Equal(heap0Budget, gpu.EffectiveSharedBudgetBytes);
        Assert.NotEqual(114_507 * miB, gpu.DedicatedVramBytes);
        Assert.NotEqual(108_782 * miB, gpu.VramBudgetBytes);
    }

    [Fact]
    public void BuildGpuProfiles_one_heap_discrete_uses_device_local_only_with_zero_shared()
    {
        const long giB = 1L << 30;
        var vramSize = 8 * giB;
        var vramBudget = (long)(7.20 * giB);

        var adapters = new[]
        {
            new DxgiAdapter(
                Name: "NVIDIA GeForce RTX 4060",
                VendorId: 0x10DE,
                Luid: 0x99887766,
                DedicatedVideoMemory: vramSize,
                SharedSystemMemory: 16 * giB,
                BudgetBytes: vramBudget,
                CurrentUsageBytes: 0,
                Driver: "560.94"),
        };
        var vulkanHeaps = new[]
        {
            new VulkanPhysicalDeviceMemory(
                Name: "NVIDIA GeForce RTX 4060",
                VendorId: 0x10DE,
                DeviceId: 0x2882,
                Luid: 0x99887766,
                IsIntegrated: false,
                HasMemoryBudgetExtension: true,
                Heaps:
                [
                    new VulkanHeapInfo(0, vramSize, IsDeviceLocal: true, BudgetBytes: vramBudget, UsageBytes: 0),
                ]),
        };

        var gpu = Assert.Single(WindowsHardwareProbe.BuildGpuProfiles(adapters, [], vulkanHeaps));
        Assert.False(gpu.IsUnifiedMemory);
        Assert.Equal(vramSize, gpu.DedicatedVramBytes);
        Assert.Equal(vramBudget, gpu.DedicatedBudgetBytes);
        Assert.Equal(0, gpu.EffectiveSharedMemoryBytes);
        Assert.Equal(0, gpu.EffectiveSharedBudgetBytes);
    }

    [Fact]
    public void VulkanMemoryReader_probe_does_not_throw_and_heaps_preserve_device_local_split()
    {
        var devices = VulkanMemoryReader.Probe();
        foreach (var d in devices)
        {
            Assert.False(string.IsNullOrWhiteSpace(d.Name));
            Assert.True(d.DeviceLocalTotalBytes >= 0);
            Assert.True(d.SharedTotalBytes >= 0);
        }
    }
}
