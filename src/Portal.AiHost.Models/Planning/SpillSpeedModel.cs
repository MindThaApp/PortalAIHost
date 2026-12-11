using System.Globalization;

namespace Portal.AiHost.Core.Planning;

/// <summary>Hardware interconnect class for shared-memory spill speed estimation.</summary>
public enum SpillDeviceClass
{
    DiscretePcie,
    Uma,
}

/// <summary>UI severity for shared-memory spill guidance.</summary>
public enum SpillWarningSeverity
{
    Info,
    Warning,
}

/// <summary>Per-device-class speed guidance when a model spills into host/shared memory.</summary>
public sealed record SpillGuidance(
    SpillDeviceClass DeviceClass,
    double? SlowdownFactor,
    bool IsMeasured,
    SpillWarningSeverity Severity,
    string SlownessPhrase,
    string Title,
    string Body,
    string BadgeTooltip);

/// <summary>
/// Per-device-class shared-memory slowdown wording and classification.
/// Discrete PCIe devices always warn "will be much slower", while UMA devices default to the measured partial-spill
/// baseline (<see cref="DefaultMeasuredUmaSlowdownFactor"/> = 1.89x -> "will be about 1.9x slower") or use a stored
/// measured ratio (&gt;1.5x, &lt;=1.5x, or &lt;10% info note), falling back to an unmeasured notice if explicitly null.
/// </summary>
public static class SpillSpeedModel
{
    public const double DefaultMeasuredUmaSlowdownFactor = 1.89;
    public const double SignificantSlowdownThreshold = 1.5;
    public const double NoticeableSlowdownThreshold = 1.10;

    public static SpillGuidance Evaluate(bool isUnifiedMemory, double? umaMeasuredFactor, long spillBytes)
    {
        var spillGb = Math.Max(0.1, spillBytes / (double)(1L << 30));
        var spillText = spillGb.ToString("0.#", CultureInfo.InvariantCulture);

        if (!isUnifiedMemory)
        {
            const string phrase = "will be much slower";
            var body = $"About {spillText} GB will run from shared memory, so replies {phrase}. Choose a smaller model or a shorter context to keep it fast.";
            return new SpillGuidance(
                SpillDeviceClass.DiscretePcie,
                SlowdownFactor: null,
                IsMeasured: true,
                SpillWarningSeverity.Warning,
                phrase,
                "This model won't fit in GPU memory",
                body,
                body);
        }

        if (umaMeasuredFactor is not { } factor || double.IsNaN(factor) || double.IsInfinity(factor) || factor <= 0)
        {
            const string phrase = "may be slower depending on device class (unmeasured)";
            var body = $"About {spillText} GB will run from shared memory, so replies {phrase}. Choose a smaller model or a shorter context to keep it fast.";
            return new SpillGuidance(
                SpillDeviceClass.Uma,
                SlowdownFactor: null,
                IsMeasured: false,
                SpillWarningSeverity.Warning,
                phrase,
                "This model won't fit in GPU memory",
                body,
                body);
        }

        if (factor > SignificantSlowdownThreshold)
        {
            var mult = FormatMultiplier(factor);
            var phrase = $"will be about {mult}× slower";
            var body = $"About {spillText} GB will run from shared memory, so replies {phrase}. Choose a smaller model or a shorter context to keep it fast.";
            return new SpillGuidance(
                SpillDeviceClass.Uma,
                SlowdownFactor: factor,
                IsMeasured: true,
                SpillWarningSeverity.Warning,
                phrase,
                "This model won't fit in GPU memory",
                body,
                body);
        }

        if (factor >= NoticeableSlowdownThreshold)
        {
            const string phrase = "may be slightly slower";
            var body = $"About {spillText} GB will run from shared memory, so replies {phrase}. Choose a smaller model or a shorter context to keep it fast.";
            return new SpillGuidance(
                SpillDeviceClass.Uma,
                SlowdownFactor: factor,
                IsMeasured: true,
                SpillWarningSeverity.Warning,
                phrase,
                "This model won't fit in GPU memory",
                body,
                body);
        }

        const string minorPhrase = "has under 10% speed difference on this UMA device";
        var infoBody = $"About {spillText} GB will run from shared memory (measured: under 10% speed difference on this UMA device).";
        return new SpillGuidance(
            SpillDeviceClass.Uma,
            SlowdownFactor: factor,
            IsMeasured: true,
            SpillWarningSeverity.Info,
            minorPhrase,
            "Uses shared memory",
            infoBody,
            infoBody);
    }

    private static string FormatMultiplier(double factor)
    {
        var rounded = Math.Round(factor, 1);
        return Math.Abs(rounded - Math.Round(rounded)) < 0.05
            ? Math.Round(rounded).ToString("0", CultureInfo.InvariantCulture)
            : rounded.ToString("0.0", CultureInfo.InvariantCulture);
    }
}
