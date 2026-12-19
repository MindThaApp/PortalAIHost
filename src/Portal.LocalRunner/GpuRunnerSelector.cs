using System.Collections.Generic;
using System.Linq;

namespace Portal.Gpu;

/// <summary>The engine build that runs the chat model.</summary>
public enum GpuRunner
{
    Cuda,
    Vulkan,
    Cpu,
}

/// <summary>The Settings choice. Auto lets the selector pick.</summary>
public enum GpuRunnerOverride
{
    Auto,
    Cuda,
    Vulkan,
    Cpu,
}

/// <summary>Which runner builds exist on this PC.</summary>
public sealed record GpuRunnerAvailability(
    bool CudaPresent,
    bool CudaFetchable,
    bool VulkanPresent,
    bool CpuPresent)
{
    /// <summary>The CUDA build is installed or could be downloaded.</summary>
    public bool CudaAvailable => CudaPresent || CudaFetchable;

    /// <summary>CUDA can be used only after the user agrees to a download.</summary>
    public bool CudaNeedsDownload => !CudaPresent && CudaFetchable;
}

/// <summary>Why the selector chose what it chose. One code per cause.</summary>
public enum GpuChoiceReason
{
    NoAdapter,
    SoftwareOnly,
    NvidiaCuda,
    NvidiaCudaNeedsDownload,
    NvidiaVulkanFallback,
    AmdVulkan,
    IntelVulkan,
    OtherVulkan,
    VulkanBuildMissing,
    OverrideCuda,
    OverrideVulkan,
    OverrideCpu,
    OverrideCudaNoNvidia,
    OverrideCudaNoBuild,
    OverrideVulkanNoGpu,
    OverrideVulkanSoftwareOnly,
    OverrideVulkanNoBuild,
    OverrideCpuNoBuild,
}

/// <summary>The outcome. For a rejected override the runner and adapter are what Auto would pick and the reason names the cause.</summary>
public sealed record GpuRunnerChoice(
    GpuRunner Runner,
    GpuAdapter? Adapter,
    GpuChoiceReason Reason,
    bool NeedsDownload = false,
    bool OverrideRejected = false);

/// <summary>Picks a runner from the adapter list and the builds on hand. It reuses no probe of its own.</summary>
public static class GpuRunnerSelector
{
    public static GpuRunnerChoice Choose(
        IReadOnlyList<GpuAdapter> adapters,
        GpuRunnerAvailability availability,
        GpuRunnerOverride runnerOverride)
    {
        var auto = ChooseAuto(adapters, availability);
        if (runnerOverride == GpuRunnerOverride.Auto)
        {
            return auto;
        }

        var block = OverrideBlock(runnerOverride, adapters, availability);
        if (block is { } why)
        {
            return auto with { Reason = why, OverrideRejected = true };
        }

        switch (runnerOverride)
        {
            case GpuRunnerOverride.Cuda:
                return new GpuRunnerChoice(
                    GpuRunner.Cuda, BestOf(adapters.Where(a => IsUsable(a) && a.Vendor == GpuVendor.Nvidia)),
                    GpuChoiceReason.OverrideCuda, availability.CudaNeedsDownload);
            case GpuRunnerOverride.Vulkan:
                return new GpuRunnerChoice(GpuRunner.Vulkan, BestUsable(adapters), GpuChoiceReason.OverrideVulkan);
            default:
                return new GpuRunnerChoice(GpuRunner.Cpu, null, GpuChoiceReason.OverrideCpu);
        }
    }

    /// <summary>Null when the override can work on this PC; otherwise the reason it cannot.</summary>
    public static GpuChoiceReason? OverrideBlock(
        GpuRunnerOverride runnerOverride,
        IReadOnlyList<GpuAdapter> adapters,
        GpuRunnerAvailability availability)
    {
        switch (runnerOverride)
        {
            case GpuRunnerOverride.Cuda:
                if (!adapters.Any(a => IsUsable(a) && a.Vendor == GpuVendor.Nvidia))
                {
                    return GpuChoiceReason.OverrideCudaNoNvidia;
                }

                return availability.CudaAvailable ? null : GpuChoiceReason.OverrideCudaNoBuild;
            case GpuRunnerOverride.Vulkan:
                if (BestUsable(adapters) == null)
                {
                    return adapters.Any(a => a.IsSoftware)
                        ? GpuChoiceReason.OverrideVulkanSoftwareOnly
                        : GpuChoiceReason.OverrideVulkanNoGpu;
                }

                return availability.VulkanPresent ? null : GpuChoiceReason.OverrideVulkanNoBuild;
            case GpuRunnerOverride.Cpu:
                return availability.CpuPresent ? null : GpuChoiceReason.OverrideCpuNoBuild;
            default:
                return null;
        }
    }

    /// <summary>A software adapter (WARP, Basic Render) is never used for the model.</summary>
    public static bool IsUsable(GpuAdapter a) => !a.IsSoftware;

    /// <summary>Best usable adapter: a discrete card beats an integrated one, then more dedicated memory wins.</summary>
    public static GpuAdapter? BestUsable(IReadOnlyList<GpuAdapter> adapters) => BestOf(adapters.Where(IsUsable));

    private static GpuAdapter? BestOf(IEnumerable<GpuAdapter> adapters) =>
        adapters.OrderBy(a => a.IsIntegrated)
            .ThenByDescending(a => a.DedicatedVramBytes)
            .ThenBy(a => a.Name, System.StringComparer.Ordinal)
            .FirstOrDefault();

    private static GpuRunnerChoice ChooseAuto(IReadOnlyList<GpuAdapter> adapters, GpuRunnerAvailability availability)
    {
        var best = BestUsable(adapters);
        if (best == null)
        {
            var why = adapters.Any(a => a.IsSoftware) ? GpuChoiceReason.SoftwareOnly : GpuChoiceReason.NoAdapter;
            return new GpuRunnerChoice(GpuRunner.Cpu, null, why);
        }

        if (best.Vendor == GpuVendor.Nvidia)
        {
            if (availability.CudaAvailable)
            {
                return availability.CudaNeedsDownload
                    ? new GpuRunnerChoice(GpuRunner.Cuda, best, GpuChoiceReason.NvidiaCudaNeedsDownload, true)
                    : new GpuRunnerChoice(GpuRunner.Cuda, best, GpuChoiceReason.NvidiaCuda);
            }

            return availability.VulkanPresent
                ? new GpuRunnerChoice(GpuRunner.Vulkan, best, GpuChoiceReason.NvidiaVulkanFallback)
                : new GpuRunnerChoice(GpuRunner.Cpu, best, GpuChoiceReason.VulkanBuildMissing);
        }

        if (!availability.VulkanPresent)
        {
            return new GpuRunnerChoice(GpuRunner.Cpu, best, GpuChoiceReason.VulkanBuildMissing);
        }

        var reason = best.Vendor switch
        {
            GpuVendor.Amd => GpuChoiceReason.AmdVulkan,
            GpuVendor.Intel => GpuChoiceReason.IntelVulkan,
            _ => GpuChoiceReason.OtherVulkan,
        };
        return new GpuRunnerChoice(GpuRunner.Vulkan, best, reason);
    }
}
