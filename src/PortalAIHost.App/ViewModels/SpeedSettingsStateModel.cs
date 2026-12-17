namespace PortalAIHost.App.ViewModels;

/// <summary>Explicit state model for the Speed &amp; memory settings page so every state has an honest status and valid controls.</summary>
public enum SpeedSettingsPageState
{
    Loading,
    HostUnavailable,
    SmartAppControlBlocked,
    NoGpu,
    Ready,
}

/// <summary>Single primary action offered for the current Speed &amp; memory settings page state.</summary>
public enum SpeedSettingsPrimaryAction
{
    None,
    Retry,
    CheckHardware,
}

public sealed record SpeedSettingsStateView(
    SpeedSettingsPageState State,
    string StatusKey,
    string DefaultStatusText,
    SpeedSettingsPrimaryAction PrimaryAction,
    string? PrimaryActionKey,
    string? DefaultPrimaryActionText,
    string? PrimaryActionTooltipKey,
    string? DefaultPrimaryActionTooltip,
    bool ShowStatusBar,
    bool IsStatusError,
    bool IsStatusWarning,
    bool CanEditPerformance,
    string PerformanceTooltipKey,
    string DefaultPerformanceTooltip,
    bool CanCheckHardware,
    string CheckHardwareTooltipKey,
    string DefaultCheckHardwareTooltip,
    bool CanEditHardware,
    string HardwareTooltipKey,
    string DefaultHardwareTooltip)
{
    public bool HasPrimaryAction => PrimaryAction != SpeedSettingsPrimaryAction.None;
}

public static class SpeedSettingsStateModel
{
    public static SpeedSettingsStateView Evaluate(
        bool isLoading,
        bool checkingHardware,
        bool performanceAvailable,
        bool hardwareAvailable,
        bool smartAppControlBlocked,
        bool hasDetectedGpus)
    {
        if (isLoading || checkingHardware)
        {
            return new SpeedSettingsStateView(
                SpeedSettingsPageState.Loading,
                "SpeedState_Loading",
                "Checking performance and graphics hardware...",
                SpeedSettingsPrimaryAction.None,
                PrimaryActionKey: null,
                DefaultPrimaryActionText: null,
                PrimaryActionTooltipKey: null,
                DefaultPrimaryActionTooltip: null,
                ShowStatusBar: true,
                IsStatusError: false,
                IsStatusWarning: false,
                CanEditPerformance: false,
                PerformanceTooltipKey: "SpeedState_PerfLoadingTip",
                DefaultPerformanceTooltip: "Checking performance settings with the host.",
                CanCheckHardware: false,
                CheckHardwareTooltipKey: "SpeedState_HwLoadingTip",
                DefaultCheckHardwareTooltip: "Checking graphics cards and engines.",
                CanEditHardware: false,
                HardwareTooltipKey: "SpeedState_HwLoadingTip",
                DefaultHardwareTooltip: "Checking graphics cards and engines.");
        }

        if (!performanceAvailable && !hardwareAvailable)
        {
            return new SpeedSettingsStateView(
                SpeedSettingsPageState.HostUnavailable,
                "SpeedState_HostUnavailable",
                "AI Host is not running. Start the host to change speed, memory and hardware settings.",
                SpeedSettingsPrimaryAction.Retry,
                PrimaryActionKey: "SpeedState_Retry",
                DefaultPrimaryActionText: "Try again",
                PrimaryActionTooltipKey: "SpeedState_RetryTip",
                DefaultPrimaryActionTooltip: "Check again whether AI Host is running.",
                ShowStatusBar: true,
                IsStatusError: true,
                IsStatusWarning: false,
                CanEditPerformance: false,
                PerformanceTooltipKey: "SpeedState_PerfNoHostTip",
                DefaultPerformanceTooltip: "Start AI Host before changing performance settings.",
                CanCheckHardware: false,
                CheckHardwareTooltipKey: "SpeedState_HwNoHostTip",
                DefaultCheckHardwareTooltip: "Start AI Host before checking hardware.",
                CanEditHardware: false,
                HardwareTooltipKey: "SpeedState_HwNoHostTip",
                DefaultHardwareTooltip: "Start AI Host before changing hardware settings.");
        }

        if (hardwareAvailable && smartAppControlBlocked)
        {
            return new SpeedSettingsStateView(
                SpeedSettingsPageState.SmartAppControlBlocked,
                "SpeedState_SacBlocked",
                "Windows Smart App Control is blocking unsigned GPU engines. Models will run on CPU until it is turned off.",
                SpeedSettingsPrimaryAction.CheckHardware,
                PrimaryActionKey: "SpeedState_CheckAgain",
                DefaultPrimaryActionText: "Check again",
                PrimaryActionTooltipKey: "SpeedState_CheckAgainTip",
                DefaultPrimaryActionTooltip: "Re-scan graphics cards and engine availability.",
                ShowStatusBar: true,
                IsStatusError: false,
                IsStatusWarning: true,
                CanEditPerformance: performanceAvailable,
                PerformanceTooltipKey: performanceAvailable ? "SpeedState_PerfReadyTip" : "SpeedState_PerfNoHostTip",
                DefaultPerformanceTooltip: performanceAvailable
                    ? "Adjust speed, memory and ease-off limits."
                    : "Start AI Host before changing performance settings.",
                CanCheckHardware: true,
                CheckHardwareTooltipKey: "SpeedState_CheckAgainTip",
                DefaultCheckHardwareTooltip: "Re-scan graphics cards and engine availability.",
                CanEditHardware: true,
                HardwareTooltipKey: "SpeedState_HwReadyTip",
                DefaultHardwareTooltip: "Manage graphics cards and engine settings.");
        }

        if (hardwareAvailable && !hasDetectedGpus)
        {
            return new SpeedSettingsStateView(
                SpeedSettingsPageState.NoGpu,
                "SpeedState_NoGpu",
                "No supported graphics card was detected. Models will run on your CPU.",
                SpeedSettingsPrimaryAction.CheckHardware,
                PrimaryActionKey: "SpeedState_CheckAgain",
                DefaultPrimaryActionText: "Check again",
                PrimaryActionTooltipKey: "SpeedState_CheckAgainTip",
                DefaultPrimaryActionTooltip: "Re-scan graphics cards and engine availability.",
                ShowStatusBar: true,
                IsStatusError: false,
                IsStatusWarning: false,
                CanEditPerformance: performanceAvailable,
                PerformanceTooltipKey: performanceAvailable ? "SpeedState_PerfReadyTip" : "SpeedState_PerfNoHostTip",
                DefaultPerformanceTooltip: performanceAvailable
                    ? "Adjust speed, memory and ease-off limits."
                    : "Start AI Host before changing performance settings.",
                CanCheckHardware: true,
                CheckHardwareTooltipKey: "SpeedState_CheckAgainTip",
                DefaultCheckHardwareTooltip: "Re-scan graphics cards and engine availability.",
                CanEditHardware: true,
                HardwareTooltipKey: "SpeedState_HwReadyTip",
                DefaultHardwareTooltip: "Manage graphics cards and engine settings.");
        }

        return new SpeedSettingsStateView(
            SpeedSettingsPageState.Ready,
            "SpeedState_Ready",
            "Speed, memory and hardware settings are ready.",
            SpeedSettingsPrimaryAction.None,
            PrimaryActionKey: null,
            DefaultPrimaryActionText: null,
            PrimaryActionTooltipKey: null,
            DefaultPrimaryActionTooltip: null,
            ShowStatusBar: false,
            IsStatusError: false,
            IsStatusWarning: false,
            CanEditPerformance: performanceAvailable,
            PerformanceTooltipKey: performanceAvailable ? "SpeedState_PerfReadyTip" : "SpeedState_PerfNoHostTip",
            DefaultPerformanceTooltip: performanceAvailable
                ? "Adjust speed, memory and ease-off limits."
                : "Start AI Host before changing performance settings.",
            CanCheckHardware: hardwareAvailable,
            CheckHardwareTooltipKey: hardwareAvailable ? "SpeedState_CheckAgainTip" : "SpeedState_HwNoHostTip",
            DefaultCheckHardwareTooltip: hardwareAvailable
                ? "Re-scan graphics cards and engine availability."
                : "Start AI Host before checking hardware.",
            CanEditHardware: hardwareAvailable,
            HardwareTooltipKey: hardwareAvailable ? "SpeedState_HwReadyTip" : "SpeedState_HwNoHostTip",
            DefaultHardwareTooltip: hardwareAvailable
                ? "Manage graphics cards and engine settings."
                : "Start AI Host before changing hardware settings.");
    }
}
