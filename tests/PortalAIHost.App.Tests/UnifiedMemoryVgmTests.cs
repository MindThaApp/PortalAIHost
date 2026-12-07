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
    }
}
