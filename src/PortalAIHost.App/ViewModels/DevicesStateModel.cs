namespace PortalAIHost.App.ViewModels;

/// <summary>Explicit state model for the paired Devices page.</summary>
public enum DevicesPageState
{
    Loading,
    HostUnavailable,
    LoadFailed,
    Empty,
    Ready,
}

/// <summary>The single primary action offered in the current Devices page state.</summary>
public enum DevicesPrimaryAction
{
    None,
    Retry,
    PairDevice,
}

/// <summary>Evaluated UI state for the Devices page: honest status key, one primary action, and valid controls.</summary>
public sealed record DevicesPageStatus(
    DevicesPageState State,
    DevicesPrimaryAction PrimaryAction,
    string StatusKey,
    bool ShowGamingCard,
    bool CanToggleGamingMode,
    bool ShowRetry,
    bool ShowEmpty,
    bool ShowCards);

/// <summary>Pure state-machine evaluator for <see cref="DevicesViewModel"/>.</summary>
public static class DevicesStateModel
{
    public static DevicesPageStatus Evaluate(
        bool isLoading,
        bool hostUnavailable,
        bool loadFailed,
        bool hasDevices)
    {
        if (isLoading)
        {
            return new DevicesPageStatus(
                DevicesPageState.Loading,
                DevicesPrimaryAction.None,
                "",
                ShowGamingCard: false,
                CanToggleGamingMode: false,
                ShowRetry: false,
                ShowEmpty: false,
                ShowCards: false);
        }

        if (hostUnavailable)
        {
            return new DevicesPageStatus(
                DevicesPageState.HostUnavailable,
                DevicesPrimaryAction.Retry,
                "Vm_NoHostTitle",
                ShowGamingCard: false,
                CanToggleGamingMode: false,
                ShowRetry: true,
                ShowEmpty: false,
                ShowCards: false);
        }

        if (loadFailed)
        {
            return new DevicesPageStatus(
                DevicesPageState.LoadFailed,
                DevicesPrimaryAction.Retry,
                "",
                ShowGamingCard: false,
                CanToggleGamingMode: false,
                ShowRetry: true,
                ShowEmpty: false,
                ShowCards: false);
        }

        if (!hasDevices)
        {
            return new DevicesPageStatus(
                DevicesPageState.Empty,
                DevicesPrimaryAction.PairDevice,
                "",
                ShowGamingCard: true,
                CanToggleGamingMode: true,
                ShowRetry: false,
                ShowEmpty: true,
                ShowCards: false);
        }

        return new DevicesPageStatus(
            DevicesPageState.Ready,
            DevicesPrimaryAction.PairDevice,
            "",
            ShowGamingCard: true,
            CanToggleGamingMode: true,
            ShowRetry: false,
            ShowEmpty: false,
            ShowCards: true);
    }
}
