using Portal.AiHost.Contracts;
using PortalAIHost.App.Services;
using PortalAIHost.App.ViewModels;

namespace PortalAIHost.App.Tests;

public class UnifiedMemoryVgmTests
{
    private const long GiB = 1L << 30;

    [Fact]
    public async Task Discrete_gpu_hides_variable_graphics_memory_hint()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        await rig.Shell.InitializeAsync();
        using var vm = new MemoryBudgetViewModel(rig.Shell, rig.Ui, rig.Strings);

        vm.Apply(new MemoryBudgetStatus
        {
            RamLimitBytes = 24 * GiB,
            RamFreeBytes = 20 * GiB,
            VramTotalBytes = 8 * GiB,
            VramFreeBytes = 8 * GiB,
            IsUnifiedMemory = false,
            VariableGraphicsMemoryBytes = 0,
        });

        Assert.True(vm.HasData);
        Assert.False(vm.ShowVariableGraphicsMemory);
        Assert.Equal("", vm.VariableGraphicsMemoryText);
        Assert.Equal("", vm.VariableGraphicsMemoryHint);
    }

    [Fact]
    public async Task Unified_memory_gpu_shows_variable_graphics_memory_amount_and_hint()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        await rig.Shell.InitializeAsync();
        using var vm = new MemoryBudgetViewModel(rig.Shell, rig.Ui, rig.Strings);

        vm.Apply(new MemoryBudgetStatus
        {
            RamLimitBytes = 96 * GiB,
            RamFreeBytes = 80 * GiB,
            VramTotalBytes = 96 * GiB,
            VramFreeBytes = 80 * GiB,
            IsUnifiedMemory = true,
            VariableGraphicsMemoryBytes = 16 * GiB,
        });

        Assert.True(vm.HasData);
        Assert.True(vm.ShowVariableGraphicsMemory);
        Assert.Contains("Vm_MemVgm", vm.VariableGraphicsMemoryText);
        Assert.Contains("16", vm.VariableGraphicsMemoryText);
        Assert.Equal("Vm_MemVgmHint", vm.VariableGraphicsMemoryHint);
    }

    [Fact]
    public async Task Null_memory_status_clears_variable_graphics_memory_display()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        await rig.Shell.InitializeAsync();
        using var vm = new MemoryBudgetViewModel(rig.Shell, rig.Ui, rig.Strings);

        vm.Apply(new MemoryBudgetStatus
        {
            RamLimitBytes = 96 * GiB,
            VramTotalBytes = 96 * GiB,
            IsUnifiedMemory = true,
            VariableGraphicsMemoryBytes = 16 * GiB,
        });
        Assert.True(vm.ShowVariableGraphicsMemory);

        vm.Apply(null);
        Assert.False(vm.HasData);
        Assert.False(vm.ShowVariableGraphicsMemory);
        Assert.Equal("", vm.VariableGraphicsMemoryText);
        Assert.Equal("", vm.VariableGraphicsMemoryHint);
        Assert.False(vm.ShowSharedMemoryWarning);
        Assert.Equal("", vm.SharedMemoryWarningText);
    }

    [Fact]
    public async Task Unified_memory_gpu_displays_dedicated_shared_usable_breakdown_and_spill_warning()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        await rig.Shell.InitializeAsync();
        using var vm = new MemoryBudgetViewModel(rig.Shell, rig.Ui, rig.Strings);

        var ded = (long)(95.8 * GiB);
        var shared = (long)(15.8 * GiB);
        vm.Apply(new MemoryBudgetStatus
        {
            RamLimitBytes = 24 * GiB,
            RamFreeBytes = 20 * GiB,
            VramTotalBytes = ded + shared,
            VramPlannedBytes = 98 * GiB,
            VramFreeBytes = ded + shared - (98L << 30),
            IsUnifiedMemory = true,
            VariableGraphicsMemoryBytes = ded,
            DedicatedVramBytes = ded,
            SharedVramBytes = shared,
            UsesSharedMemory = true,
        });

        Assert.True(vm.ShowVariableGraphicsMemory);
        Assert.Contains("Vm_MemGraphicsBreakdown", vm.VariableGraphicsMemoryText);
        Assert.Contains("95.8 GB", vm.VariableGraphicsMemoryText);
        Assert.Contains("15.8 GB", vm.VariableGraphicsMemoryText);
        Assert.Contains("111.6 GB", vm.VariableGraphicsMemoryText);
        Assert.True(vm.ShowSharedMemoryWarning);
        Assert.Equal("Vm_UsesSharedMemoryWarning", vm.SharedMemoryWarningText);
    }

    [Fact]
    public void HostErrorLocalizer_preserves_invalid_argument_and_stderr_reasons()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        var invalidArg = HostErrorLocalizer.FormatLoadFailure(rig.Strings, "Invalid engine argument: --no-mmap");
        Assert.Contains("Vm_EngineInvalidArgument", invalidArg);
        Assert.Contains("--no-mmap", invalidArg);

        var reason = HostErrorLocalizer.FormatLoadFailure(rig.Strings, "Engine error: failed to initialize Vulkan");
        Assert.Contains("Vm_EngineErrorReason", reason);
        Assert.Contains("failed to initialize Vulkan", reason);
    }
}
