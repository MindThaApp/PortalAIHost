namespace PortalAIHost.App.ViewModels;

/// <summary>
/// Explicit state model for the Settings &gt; Hardware, Llama features, and Media cards.
/// Ensures nothing shown as ready is still waiting for a hardware probe or settings load.
/// </summary>
public enum HardwareReadinessState
{
    HostUnreachable,
    Checking,
    LoadFailed,
    ReadyNoGpu,
    Ready,
}

public enum HardwarePrimaryAction
{
    None,
    CheckAgain,
}

public sealed record HardwareReadinessStatus(
    HardwareReadinessState State,
    string StatusKey,
    string DefaultStatusText,
    HardwarePrimaryAction PrimaryAction,
    bool ShowCheckingProgress,
    bool CanCheckAgain,
    bool HardwareControlsEnabled,
    string HardwareDisabledReasonKey,
    string DefaultHardwareDisabledReason,
    bool ShowDetectedGpus,
    bool ShowNoGpuMessage,
    bool ShowNvidiaOffer,
    bool LlamaFeaturesEnabled,
    string LlamaFeaturesDisabledReasonKey,
    string DefaultLlamaFeaturesDisabledReason,
    bool MediaControlsEnabled,
    string MediaControlsDisabledReasonKey,
    string DefaultMediaControlsDisabledReason);

public static class HardwareReadinessStateModel
{
    private const string HostUnreachableKey = "Vm_NoHostTitle";
    private const string HostUnreachableDefault = "Portal AI Host is not running.";

    private const string CheckingKey = "Vm_HwChecking";
    private const string CheckingDefault = "Checking your graphics card and hardware capabilities.";

    private const string LoadFailedKey = "Vm_SaveFailed";
    private const string LoadFailedDefault = "Could not read hardware details from the host.";

    private const string WaitingSettingsKey = "Vm_HomeLoading";
    private const string WaitingSettingsDefault = "Waiting for settings to finish loading.";

    private const string MediaMissingKey = "SettingsMediaUnavailable";
    private const string MediaMissingDefault = "Video tools are not available on this device.";

    public static HardwareReadinessStatus Evaluate(
        bool hostUnreachable,
        bool checking,
        bool loadFailed,
        bool hardwareLoaded,
        bool settingsLoaded,
        int detectedGpuCount,
        bool hasNvidiaCudaOffer,
        bool mediaMissing)
    {
        if (hostUnreachable)
        {
            return new HardwareReadinessStatus(
                State: HardwareReadinessState.HostUnreachable,
                StatusKey: "Hardware_State_HostUnreachable",
                DefaultStatusText: HostUnreachableDefault,
                PrimaryAction: HardwarePrimaryAction.None,
                ShowCheckingProgress: false,
                CanCheckAgain: false,
                HardwareControlsEnabled: false,
                HardwareDisabledReasonKey: HostUnreachableKey,
                DefaultHardwareDisabledReason: HostUnreachableDefault,
                ShowDetectedGpus: false,
                ShowNoGpuMessage: false,
                ShowNvidiaOffer: false,
                LlamaFeaturesEnabled: false,
                LlamaFeaturesDisabledReasonKey: HostUnreachableKey,
                DefaultLlamaFeaturesDisabledReason: HostUnreachableDefault,
                MediaControlsEnabled: false,
                MediaControlsDisabledReasonKey: HostUnreachableKey,
                DefaultMediaControlsDisabledReason: HostUnreachableDefault);
        }

        if (checking || !hardwareLoaded)
        {
            if (loadFailed && !checking)
            {
                return new HardwareReadinessStatus(
                    State: HardwareReadinessState.LoadFailed,
                    StatusKey: "Hardware_State_LoadFailed",
                    DefaultStatusText: LoadFailedDefault,
                    PrimaryAction: HardwarePrimaryAction.CheckAgain,
                    ShowCheckingProgress: false,
                    CanCheckAgain: true,
                    HardwareControlsEnabled: false,
                    HardwareDisabledReasonKey: LoadFailedKey,
                    DefaultHardwareDisabledReason: LoadFailedDefault,
                    ShowDetectedGpus: false,
                    ShowNoGpuMessage: false,
                    ShowNvidiaOffer: false,
                    LlamaFeaturesEnabled: false,
                    LlamaFeaturesDisabledReasonKey: LoadFailedKey,
                    DefaultLlamaFeaturesDisabledReason: LoadFailedDefault,
                    MediaControlsEnabled: false,
                    MediaControlsDisabledReasonKey: LoadFailedKey,
                    DefaultMediaControlsDisabledReason: LoadFailedDefault);
            }

            return new HardwareReadinessStatus(
                State: HardwareReadinessState.Checking,
                StatusKey: "Hardware_State_Checking",
                DefaultStatusText: CheckingDefault,
                PrimaryAction: HardwarePrimaryAction.None,
                ShowCheckingProgress: true,
                CanCheckAgain: false,
                HardwareControlsEnabled: false,
                HardwareDisabledReasonKey: CheckingKey,
                DefaultHardwareDisabledReason: CheckingDefault,
                ShowDetectedGpus: false,
                ShowNoGpuMessage: false,
                ShowNvidiaOffer: false,
                LlamaFeaturesEnabled: false,
                LlamaFeaturesDisabledReasonKey: CheckingKey,
                DefaultLlamaFeaturesDisabledReason: CheckingDefault,
                MediaControlsEnabled: false,
                MediaControlsDisabledReasonKey: CheckingKey,
                DefaultMediaControlsDisabledReason: CheckingDefault);
        }

        var controlsEnabled = settingsLoaded;
        var controlsReasonKey = controlsEnabled ? "" : WaitingSettingsKey;
        var controlsReasonDefault = controlsEnabled ? "" : WaitingSettingsDefault;

        var mediaEnabled = controlsEnabled && !mediaMissing;
        var mediaReasonKey = !controlsEnabled
            ? WaitingSettingsKey
            : mediaMissing
                ? MediaMissingKey
                : "";
        var mediaReasonDefault = !controlsEnabled
            ? WaitingSettingsDefault
            : mediaMissing
                ? MediaMissingDefault
                : "";

        if (detectedGpuCount <= 0)
        {
            return new HardwareReadinessStatus(
                State: HardwareReadinessState.ReadyNoGpu,
                StatusKey: "Hardware_State_ReadyNoGpu",
                DefaultStatusText: "No supported graphics card was detected.",
                PrimaryAction: HardwarePrimaryAction.None,
                ShowCheckingProgress: false,
                CanCheckAgain: true,
                HardwareControlsEnabled: controlsEnabled,
                HardwareDisabledReasonKey: controlsReasonKey,
                DefaultHardwareDisabledReason: controlsReasonDefault,
                ShowDetectedGpus: false,
                ShowNoGpuMessage: true,
                ShowNvidiaOffer: false,
                LlamaFeaturesEnabled: controlsEnabled,
                LlamaFeaturesDisabledReasonKey: controlsReasonKey,
                DefaultLlamaFeaturesDisabledReason: controlsReasonDefault,
                MediaControlsEnabled: mediaEnabled,
                MediaControlsDisabledReasonKey: mediaReasonKey,
                DefaultMediaControlsDisabledReason: mediaReasonDefault);
        }

        return new HardwareReadinessStatus(
            State: HardwareReadinessState.Ready,
            StatusKey: "Hardware_State_Ready",
            DefaultStatusText: "Hardware details and capabilities are ready.",
            PrimaryAction: HardwarePrimaryAction.None,
            ShowCheckingProgress: false,
            CanCheckAgain: true,
            HardwareControlsEnabled: controlsEnabled,
            HardwareDisabledReasonKey: controlsReasonKey,
            DefaultHardwareDisabledReason: controlsReasonDefault,
            ShowDetectedGpus: true,
            ShowNoGpuMessage: false,
            ShowNvidiaOffer: hasNvidiaCudaOffer && controlsEnabled,
            LlamaFeaturesEnabled: controlsEnabled,
            LlamaFeaturesDisabledReasonKey: controlsReasonKey,
            DefaultLlamaFeaturesDisabledReason: controlsReasonDefault,
            MediaControlsEnabled: mediaEnabled,
            MediaControlsDisabledReasonKey: mediaReasonKey,
            DefaultMediaControlsDisabledReason: mediaReasonDefault);
    }
}
