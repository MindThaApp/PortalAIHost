namespace Portal.AiHost.Core.Backends.ComfyUi;

/// <summary>Explicit readiness state for a lip-sync or talking-head workflow preset.</summary>
public enum LipSyncPresetState
{
    BlockedByStorePolicy,
    ComfyUiOffline,
    MissingWeights,
    InsufficientVram,
    ReadyWithNotice,
    Ready,
}

/// <summary>Single primary action for a lip-sync workflow preset in its current state.</summary>
public enum LipSyncPresetAction
{
    SwitchPreset,
    ReconnectComfyUi,
    InstallWeights,
    UseLighterPreset,
    RunPreset,
}

/// <summary>Inputs for evaluating <see cref="LipSyncPresetStateModel"/>.</summary>
public sealed record LipSyncPresetInput(
    DistributionTrack Track,
    LipSyncWorkflowKind Kind,
    bool ComfyUiReachable,
    bool WeightsInstalled,
    long AvailableVramMb,
    string? MissingWeightsName = null);

/// <summary>
/// Explicit, unit-tested state model for lip-sync workflow presets (MuseTalk, LatentSync, Wan S2V, InfiniteTalk),
/// combining <see cref="MediaTrackPolicy"/> Store vs Personal licence gating, VRAM budget checks, and missing-weights guidance.
/// </summary>
public sealed record LipSyncPresetViewState(
    LipSyncWorkflowKind Kind,
    string DisplayName,
    LipSyncPresetState State,
    string StatusLine,
    LipSyncPresetAction PrimaryAction,
    string PrimaryActionLabel,
    string PrimaryActionTooltip,
    bool CanRun,
    string? RunDisabledReason,
    long MinimumVramMb,
    string? LicenseNotice);

public static class LipSyncPresetStateModel
{
    public static long GetMinimumVramMb(LipSyncWorkflowKind kind) => kind switch
    {
        LipSyncWorkflowKind.MuseTalk => 6_144,
        LipSyncWorkflowKind.LatentSync => 8_192,
        LipSyncWorkflowKind.InfiniteTalk => 12_288,
        LipSyncWorkflowKind.WanS2V => 16_384,
        _ => 8_192,
    };

    public static LipSyncPresetViewState Evaluate(LipSyncPresetInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var descriptor = MediaTrackPolicy.GetDescriptor(input.Kind);
        var decision = MediaTrackPolicy.Evaluate(input.Track, input.Kind);
        var minVramMb = GetMinimumVramMb(input.Kind);

        if (!decision.Allowed)
        {
            var reason = decision.BlockReason ?? $"{descriptor.DisplayName} is not permitted on the {input.Track} track.";
            return new LipSyncPresetViewState(
                input.Kind,
                descriptor.DisplayName,
                LipSyncPresetState.BlockedByStorePolicy,
                $"{descriptor.DisplayName} is unavailable in the Store build: {reason}",
                LipSyncPresetAction.SwitchPreset,
                "Choose preset",
                "Select a Store-permitted lip-sync preset.",
                CanRun: false,
                RunDisabledReason: reason,
                MinimumVramMb: minVramMb,
                LicenseNotice: null);
        }

        if (!input.ComfyUiReachable)
        {
            const string reason = "ComfyUI backend is offline.";
            return new LipSyncPresetViewState(
                input.Kind,
                descriptor.DisplayName,
                LipSyncPresetState.ComfyUiOffline,
                $"ComfyUI is offline; cannot run {descriptor.DisplayName}.",
                LipSyncPresetAction.ReconnectComfyUi,
                "Reconnect",
                "Check or reconnect the external ComfyUI server.",
                CanRun: false,
                RunDisabledReason: reason,
                MinimumVramMb: minVramMb,
                LicenseNotice: decision.NoticeText);
        }

        if (!input.WeightsInstalled)
        {
            var missing = string.IsNullOrWhiteSpace(input.MissingWeightsName)
                ? $"{descriptor.DisplayName} model weights"
                : input.MissingWeightsName;
            var reason = $"Install {missing} in your ComfyUI models folder first.";
            return new LipSyncPresetViewState(
                input.Kind,
                descriptor.DisplayName,
                LipSyncPresetState.MissingWeights,
                $"Missing weights for {descriptor.DisplayName}: {missing}.",
                LipSyncPresetAction.InstallWeights,
                "Setup weights",
                "View where to place the required model weights in ComfyUI.",
                CanRun: false,
                RunDisabledReason: reason,
                MinimumVramMb: minVramMb,
                LicenseNotice: decision.NoticeText);
        }

        if (input.AvailableVramMb > 0 && input.AvailableVramMb < minVramMb)
        {
            var reason = $"{descriptor.DisplayName} requires at least {minVramMb} MB VRAM ({input.AvailableVramMb} MB available).";
            return new LipSyncPresetViewState(
                input.Kind,
                descriptor.DisplayName,
                LipSyncPresetState.InsufficientVram,
                $"Insufficient memory for {descriptor.DisplayName}: needs {minVramMb} MB ({input.AvailableVramMb} MB available).",
                LipSyncPresetAction.UseLighterPreset,
                "Use MuseTalk",
                "Switch to a lighter preset that fits available GPU memory.",
                CanRun: false,
                RunDisabledReason: reason,
                MinimumVramMb: minVramMb,
                LicenseNotice: decision.NoticeText);
        }

        if (decision.RequiresLicenseNotice && !string.IsNullOrWhiteSpace(decision.NoticeText))
        {
            return new LipSyncPresetViewState(
                input.Kind,
                descriptor.DisplayName,
                LipSyncPresetState.ReadyWithNotice,
                $"{descriptor.DisplayName} is ready (upstream licence notice applies).",
                LipSyncPresetAction.RunPreset,
                "Run lip-sync",
                $"Run {descriptor.DisplayName} on the external ComfyUI server.",
                CanRun: true,
                RunDisabledReason: null,
                MinimumVramMb: minVramMb,
                LicenseNotice: decision.NoticeText);
        }

        return new LipSyncPresetViewState(
            input.Kind,
            descriptor.DisplayName,
            LipSyncPresetState.Ready,
            $"{descriptor.DisplayName} is ready to run.",
            LipSyncPresetAction.RunPreset,
            "Run lip-sync",
            $"Run {descriptor.DisplayName} on the external ComfyUI server.",
            CanRun: true,
            RunDisabledReason: null,
            MinimumVramMb: minVramMb,
            LicenseNotice: null);
    }
}
