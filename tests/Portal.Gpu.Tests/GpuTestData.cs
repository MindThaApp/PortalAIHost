namespace Portal.Gpu.Tests;

internal sealed class FakeGpuAdapterSource(params GpuAdapter[] adapters) : IGpuAdapterSource
{
    public IReadOnlyList<GpuAdapter> GetAdapters() => adapters;
}

internal sealed record Scenario(string Name, GpuAdapter[] Adapters, GpuRunnerAvailability Availability)
{
    public IReadOnlyList<GpuAdapter> Listed => new FakeGpuAdapterSource(Adapters).GetAdapters();
}

internal static class GpuTestData
{
    public const long Gb = 1024L * 1024 * 1024;

    public static readonly GpuRunnerAvailability AllBuilds = new(true, false, true, true);
    public static readonly GpuRunnerAvailability CudaDownloadable = new(false, true, true, true);
    public static readonly GpuRunnerAvailability NoCudaAtAll = new(false, false, true, true);
    public static readonly GpuRunnerAvailability NoVulkan = new(false, false, false, true);
    public static readonly GpuRunnerAvailability NothingInstalled = new(false, false, false, false);

    public static GpuAdapter Rtx4090 => GpuAdapterClassifier.Create(0x10DE, "NVIDIA GeForce RTX 4090", 24 * Gb);
    public static GpuAdapter Rtx3070 => GpuAdapterClassifier.Create(0x10DE, "NVIDIA GeForce RTX 3070", 8 * Gb);
    public static GpuAdapter Rtx4060Laptop => GpuAdapterClassifier.Create(0x10DE, "NVIDIA GeForce RTX 4060 Laptop GPU", 8 * Gb);
    public static GpuAdapter Rx6600 => GpuAdapterClassifier.Create(0x1002, "AMD Radeon RX 6600", 8 * Gb);
    public static GpuAdapter ArcA770 => GpuAdapterClassifier.Create(0x8086, "Intel(R) Arc(TM) A770 Graphics", 16 * Gb);
    public static GpuAdapter IntelUhd => GpuAdapterClassifier.Create(0x8086, "Intel(R) UHD Graphics 770", 128L * 1024 * 1024);
    public static GpuAdapter Warp => GpuAdapterClassifier.Create(0x1414, "Microsoft Basic Render Driver", 0);
    public static GpuAdapter Mystery => GpuAdapterClassifier.Create(0x1234, "Contoso Graphics X", 6 * Gb);

    public static readonly Scenario[] All =
    [
        new("nvidia24", [Rtx4090], AllBuilds),
        new("nvidia8-cuda-downloadable", [Rtx3070], CudaDownloadable),
        new("nvidia8-no-cuda", [Rtx3070], NoCudaAtAll),
        new("amd-rx6600", [Rx6600], AllBuilds),
        new("intel-arc", [ArcA770], AllBuilds),
        new("intel-integrated-only", [IntelUhd], AllBuilds),
        new("none", [], AllBuilds),
        new("software-only", [Warp], AllBuilds),
        new("hybrid-laptop", [IntelUhd, Rtx4060Laptop], AllBuilds),
        new("hybrid-laptop-cuda-downloadable", [IntelUhd, Rtx4060Laptop], CudaDownloadable),
        new("other-vendor", [Mystery], AllBuilds),
        new("amd-no-vulkan-build", [Rx6600], NoVulkan),
        new("nvidia-nothing-installed", [Rtx3070], NothingInstalled),
    ];

    /// <summary>One fact set per state, so every state's line can be compared.</summary>
    public static readonly (GpuRunnerState State, GpuRunnerFacts Facts)[] OnePerState =
    [
        (GpuRunnerState.NoGpu, new GpuRunnerFacts([], AllBuilds)),
        (GpuRunnerState.SoftwareOnly, new GpuRunnerFacts([Warp], AllBuilds)),
        (GpuRunnerState.NvidiaCuda, new GpuRunnerFacts([Rtx4090], AllBuilds)),
        (GpuRunnerState.NvidiaNeedsRuntime, new GpuRunnerFacts([Rtx3070], CudaDownloadable)),
        (GpuRunnerState.NvidiaVulkan, new GpuRunnerFacts([Rtx3070], NoCudaAtAll)),
        (GpuRunnerState.AmdVulkan, new GpuRunnerFacts([Rx6600], AllBuilds)),
        (GpuRunnerState.IntelVulkan, new GpuRunnerFacts([ArcA770], AllBuilds)),
        (GpuRunnerState.OtherVulkan, new GpuRunnerFacts([Mystery], AllBuilds)),
        (GpuRunnerState.RunnerMissing, new GpuRunnerFacts([Rx6600], NoVulkan)),
        (GpuRunnerState.OverrideApplied, new GpuRunnerFacts([Rtx4090], AllBuilds, GpuRunnerOverride.Vulkan)),
        (GpuRunnerState.OverrideImpossible, new GpuRunnerFacts([Rx6600], AllBuilds, GpuRunnerOverride.Cuda)),
    ];
}
