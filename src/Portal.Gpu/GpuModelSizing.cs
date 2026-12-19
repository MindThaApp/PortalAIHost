namespace Portal.Gpu;

/// <summary>A chat model class that fits the card: biggest size, quantisation, whether all layers go on the card, and a context length.</summary>
public sealed record GpuModelSize(int MaxParamsBillions, string QuantHint, bool FullOffload, int SuggestedContext);

/// <summary>
/// Recommends a chat model class from dedicated video memory. Thresholds are in GiB and a card may fall 0.25 GiB short of one
/// (a card sold as 8 GB can report slightly less).
/// <list type="bullet">
/// <item>Up to 4 GB: about 3B at Q4.</item>
/// <item>8 GB: about 8B at Q4, fully on the card.</item>
/// <item>12 GB: about 14B at Q4.</item>
/// <item>16 GB: about 14B at Q5 or Q6 with a large context.</item>
/// <item>24 GB: up to about 32B at Q4.</item>
/// <item>48 GB and up: up to about 70B at Q4.</item>
/// <item>CPU only: about 4B at Q4.</item>
/// </list>
/// </summary>
public static class GpuModelSizing
{
    public const long Gib = 1024L * 1024 * 1024;
    public const long SlackBytes = Gib / 4;

    public const int Tier8Gb = 8;
    public const int Tier12Gb = 12;
    public const int Tier16Gb = 16;
    public const int Tier24Gb = 24;
    public const int Tier48Gb = 48;

    /// <summary>The small class fits entirely on the card only from this much memory (a 3B Q4 model is about 2 GB plus context).</summary>
    public const int SmallFullOffloadMinGb = 3;

    public const int SmallParamsBillions = 3;
    public const int CpuParamsBillions = 4;
    public const int Params8Billions = 8;
    public const int Params14Billions = 14;
    public const int Params32Billions = 32;
    public const int Params70Billions = 70;

    public const int ContextSmall = 4096;
    public const int ContextMid = 8192;
    public const int ContextLarge = 32768;
    public const int ContextBig = 16384;

    public static GpuModelSize Recommend(GpuRunner runner, long dedicatedVramBytes)
    {
        if (runner == GpuRunner.Cpu)
        {
            return new GpuModelSize(CpuParamsBillions, "Q4_K_M", false, ContextSmall);
        }

        if (Reaches(dedicatedVramBytes, Tier48Gb))
        {
            return new GpuModelSize(Params70Billions, "Q4_K_M", true, ContextBig);
        }

        if (Reaches(dedicatedVramBytes, Tier24Gb))
        {
            return new GpuModelSize(Params32Billions, "Q4_K_M", true, ContextBig);
        }

        if (Reaches(dedicatedVramBytes, Tier16Gb))
        {
            return new GpuModelSize(Params14Billions, "Q5_K_M or Q6_K", true, ContextLarge);
        }

        if (Reaches(dedicatedVramBytes, Tier12Gb))
        {
            return new GpuModelSize(Params14Billions, "Q4_K_M", true, ContextMid);
        }

        if (Reaches(dedicatedVramBytes, Tier8Gb))
        {
            return new GpuModelSize(Params8Billions, "Q4_K_M", true, ContextMid);
        }

        return new GpuModelSize(SmallParamsBillions, "Q4_K_M", Reaches(dedicatedVramBytes, SmallFullOffloadMinGb), ContextSmall);
    }

    private static bool Reaches(long bytes, int gb) => bytes + SlackBytes >= gb * Gib;
}
