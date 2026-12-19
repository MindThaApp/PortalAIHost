namespace Portal.Gpu;

/// <summary>Sizes how much of a model goes on the graphics card, from the runner the GPU detection chose.</summary>
public static class OffloadSizing
{
    private const long Gib = 1024L * 1024 * 1024;

    /// <summary>Video memory kept free for the display, the context cache and the driver.</summary>
    public const long VramReserveBytes = 3L * Gib / 2;

    /// <summary>
    /// Layers to put on the GPU: all of them when the model fits in the video memory left after the reserve, otherwise
    /// the share that fits, rounded down. Zero on the processor runner, with no adapter, or when a size is not positive.
    /// </summary>
    public static int GpuLayers(GpuRunnerChoice choice, int totalLayers, long modelBytes)
    {
        ArgumentNullException.ThrowIfNull(choice);
        if (choice.Runner == GpuRunner.Cpu || choice.Adapter is null || totalLayers <= 0 || modelBytes <= 0)
        {
            return 0;
        }

        var budget = choice.Adapter.DedicatedVramBytes - VramReserveBytes;
        if (budget <= 0)
        {
            return 0;
        }

        if (budget >= modelBytes)
        {
            return totalLayers;
        }

        return (int)Math.Clamp((long)Math.Floor(totalLayers * (budget / (double)modelBytes)), 0, totalLayers);
    }
}
