namespace Portal.AiHost.Core.Routing;

public enum ComputeTarget
{
    Auto,
    GpuOnly,
    DdrOnly,
}

public enum OverrideStep
{
    Off,
    WarningShown,
    Confirmed,
}

public sealed record ComputeOverrideStateView(
    ComputeTarget EffectiveTarget,
    OverrideStep Step,
    string StatusText,
    string PrimaryActionLabel,
    string? GpuBusyNote,
    bool CanApplyOverride,
    bool CanRouteClientToExternal);

/// <summary>
/// Explicit state model for per-app GPU/DDR compute override, "another app is using the GPU" notice,
/// and client-mode external model routing (Ledgers 114 and 115).
/// </summary>
public static class PerAppComputeOverridePolicy
{
    public static ComputeOverrideStateView Evaluate(
        ComputeTarget requested,
        OverrideStep step,
        string? busyAppName,
        bool clientMode,
        bool externalModelsAllowed)
    {
        var busyNote = string.IsNullOrWhiteSpace(busyAppName)
            ? null
            : $"Another app ({busyAppName.Trim()}) is using the GPU.";
        var canRouteExternal = clientMode && externalModelsAllowed;

        if (requested == ComputeTarget.Auto)
        {
            return new ComputeOverrideStateView(
                EffectiveTarget: ComputeTarget.Auto,
                Step: OverrideStep.Off,
                StatusText: "Automatic placement (Host chooses GPU or system RAM per model).",
                PrimaryActionLabel: "Override compute target",
                GpuBusyNote: busyNote,
                CanApplyOverride: false,
                CanRouteClientToExternal: canRouteExternal);
        }

        var targetLabel = requested == ComputeTarget.GpuOnly ? "GPU only" : "System RAM (DDR) only";
        return step switch
        {
            OverrideStep.Off => new ComputeOverrideStateView(
                EffectiveTarget: ComputeTarget.Auto,
                Step: OverrideStep.Off,
                StatusText: $"Manual override to {targetLabel} requires reviewing the performance and memory warning first.",
                PrimaryActionLabel: "Review warning",
                GpuBusyNote: busyNote,
                CanApplyOverride: false,
                CanRouteClientToExternal: canRouteExternal),

            OverrideStep.WarningShown => new ComputeOverrideStateView(
                EffectiveTarget: ComputeTarget.Auto,
                Step: OverrideStep.WarningShown,
                StatusText: requested == ComputeTarget.GpuOnly
                    ? "Warning: forcing GPU only may fail if VRAM is full or another app is using the GPU."
                    : "Warning: forcing System RAM (DDR) only will run significantly slower than GPU.",
                PrimaryActionLabel: $"Confirm {targetLabel}",
                GpuBusyNote: busyNote,
                CanApplyOverride: true,
                CanRouteClientToExternal: canRouteExternal),

            OverrideStep.Confirmed => new ComputeOverrideStateView(
                EffectiveTarget: requested,
                Step: OverrideStep.Confirmed,
                StatusText: $"Manual override active: {targetLabel}.",
                PrimaryActionLabel: "Reset to Automatic",
                GpuBusyNote: busyNote,
                CanApplyOverride: true,
                CanRouteClientToExternal: canRouteExternal),

            _ => throw new ArgumentOutOfRangeException(nameof(step)),
        };
    }
}
