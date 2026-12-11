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

    private sealed class EnUsFormatStrings : IStrings
    {
        public string Get(string key) => key switch
        {
            "Vm_MemRam" => "RAM",
            "Vm_MemVram" => "Graphics memory",
            "Vm_MemVgmHint" => "You can raise Variable Graphics Memory in AMD Adrenalin or your PC's BIOS to let larger models run on the GPU.",
            "Vm_UsesSharedMemoryWarning" => "Uses shared memory; leaves less RAM for Windows/apps",
            _ => key,
        };

        public string Format(string key, params object[] args) => key switch
        {
            "Vm_MemGpuSummaryUma" => string.Format(System.Globalization.CultureInfo.InvariantCulture, "GPU memory {0} ({1} free) + shared {2} (slower)", args),
            "Vm_MemGpuSummaryDiscrete" => string.Format(System.Globalization.CultureInfo.InvariantCulture, "GPU memory {0} ({1} free)", args),
            "Vm_MemLine" => string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}: {1} used, {2} reserved while loading, {3} free of {4}", args),
            _ => args.Length == 0 ? key : key + ":" + string.Join("|", args),
        };
    }

    [Fact]
    public async Task Unified_memory_gpu_displays_per_heap_summary_and_spill_warning()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        await rig.Shell.InitializeAsync();
        var enStrings = new EnUsFormatStrings();
        using var vm = new MemoryBudgetViewModel(rig.Shell, rig.Ui, enStrings);
        using var live = new LiveViewModel(rig.Host, rig.Ui, enStrings);

        var ded = 96 * GiB;
        var dedFree = (long)(91.20 * GiB);
        var shared = (long)(15.82 * GiB);
        var sharedFree = (long)(15.03 * GiB);
        var memStatus = new MemoryBudgetStatus
        {
            RamLimitBytes = 24 * GiB,
            RamFreeBytes = 20 * GiB,
            VramTotalBytes = ded,
            VramPlannedBytes = 0,
            VramFreeBytes = dedFree,
            IsUnifiedMemory = true,
            VariableGraphicsMemoryBytes = ded,
            DedicatedVramBytes = ded,
            DedicatedVramFreeBytes = dedFree,
            SharedVramBytes = shared,
            SharedVramFreeBytes = sharedFree,
            UsesSharedMemory = true,
        };
        vm.Apply(memStatus);

        Assert.True(vm.ShowVariableGraphicsMemory);
        Assert.False(vm.ShowDiscreteGpuSummary);
        Assert.Equal("GPU memory 96 GB (91 free) + shared 16 GB (slower)", vm.VariableGraphicsMemoryText);
        Assert.Equal("GPU memory 96 GB (91 free) + shared 16 GB (slower)", vm.GpuSummaryText);
        Assert.True(vm.ShowSharedMemoryWarning);
        Assert.Equal("Uses shared memory; leaves less RAM for Windows/apps", vm.SharedMemoryWarningText);

        live.Apply(new HostStatus { Memory = memStatus }, []);
        Assert.True(live.HasGpuMemorySummary);
        Assert.Equal("GPU memory 96 GB (91 free) + shared 16 GB (slower)", live.GpuMemorySummary);
    }

    [Fact]
    public async Task One_heap_discrete_gpu_displays_clean_gpu_summary_on_models_and_home()
    {
        using var rig = new Rig(FakeScenario.Loaded);
        await rig.Shell.InitializeAsync();
        var enStrings = new EnUsFormatStrings();
        using var vm = new MemoryBudgetViewModel(rig.Shell, rig.Ui, enStrings);
        using var live = new LiveViewModel(rig.Host, rig.Ui, enStrings);

        var ded = 8 * GiB;
        var dedFree = (long)(7.20 * GiB);
        var memStatus = new MemoryBudgetStatus
        {
            RamLimitBytes = 24 * GiB,
            RamFreeBytes = 20 * GiB,
            VramTotalBytes = ded,
            VramPlannedBytes = 0,
            VramFreeBytes = dedFree,
            IsUnifiedMemory = false,
            DedicatedVramBytes = ded,
            DedicatedVramFreeBytes = dedFree,
        };
        vm.Apply(memStatus);

        Assert.False(vm.ShowVariableGraphicsMemory);
        Assert.True(vm.ShowDiscreteGpuSummary);
        Assert.Equal("GPU memory 8 GB (7 free)", vm.GpuSummaryText);

        live.Apply(new HostStatus { Memory = memStatus }, []);
        Assert.True(live.HasGpuMemorySummary);
        Assert.Equal("GPU memory 8 GB (7 free)", live.GpuMemorySummary);

        // When DedicatedVramFreeBytes is omitted (e.g. legacy status with VramPlannedBytes > 0), fallback uses VramFreeBytes.
        vm.Apply(new MemoryBudgetStatus
        {
            RamLimitBytes = 24 * GiB,
            RamFreeBytes = 20 * GiB,
            VramTotalBytes = 8 * GiB,
            VramPlannedBytes = 5 * GiB,
            VramFreeBytes = 3 * GiB,
        });
        Assert.Equal("GPU memory 8 GB (3 free)", vm.GpuSummaryText);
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
