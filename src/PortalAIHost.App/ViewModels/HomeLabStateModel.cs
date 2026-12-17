namespace PortalAIHost.App.ViewModels;

/// <summary>Explicit state model for the HomeLab status board page.</summary>
public enum HomeLabPageState
{
    HostUnavailable,
    FileRejected,
    LoadFailed,
    Checking,
    Empty,
    Ready,
}

/// <summary>The single primary action offered in the current HomeLab state.</summary>
public enum HomeLabPrimaryAction
{
    Retry,
    AddService,
}

/// <summary>Evaluated UI state for the HomeLab page: honest status key, one primary action, and valid controls.</summary>
public sealed record HomeLabPageStatus(
    HomeLabPageState State,
    HomeLabPrimaryAction PrimaryAction,
    string StatusKey,
    bool CanAdd,
    bool CanCheckNow,
    bool ShowCheckNow,
    bool ShowRetry,
    bool ShowEmpty,
    bool ShowGroups);

/// <summary>Pure state-machine evaluator for <see cref="HomeLabViewModel"/>.</summary>
public static class HomeLabStateModel
{
    public static HomeLabPageStatus Evaluate(
        bool hostUnavailable,
        bool fileRejected,
        bool loadFailed,
        bool hasServices,
        bool isChecking)
    {
        if (hostUnavailable)
        {
            return new HomeLabPageStatus(
                HomeLabPageState.HostUnavailable,
                HomeLabPrimaryAction.Retry,
                "Vm_NoHostTitle",
                CanAdd: false,
                CanCheckNow: false,
                ShowCheckNow: false,
                ShowRetry: true,
                ShowEmpty: false,
                ShowGroups: false);
        }

        if (fileRejected)
        {
            return new HomeLabPageStatus(
                HomeLabPageState.FileRejected,
                HomeLabPrimaryAction.Retry,
                "Vm_HomeLabFileRejected",
                CanAdd: false,
                CanCheckNow: false,
                ShowCheckNow: false,
                ShowRetry: true,
                ShowEmpty: false,
                ShowGroups: false);
        }

        if (loadFailed)
        {
            return new HomeLabPageStatus(
                HomeLabPageState.LoadFailed,
                HomeLabPrimaryAction.Retry,
                "Vm_HomeLabLoadFailed",
                CanAdd: false,
                CanCheckNow: false,
                ShowCheckNow: false,
                ShowRetry: true,
                ShowEmpty: false,
                ShowGroups: false);
        }

        if (isChecking)
        {
            return new HomeLabPageStatus(
                HomeLabPageState.Checking,
                HomeLabPrimaryAction.AddService,
                "Vm_HomeLabSummaryChecking",
                CanAdd: true,
                CanCheckNow: false,
                ShowCheckNow: hasServices,
                ShowRetry: false,
                ShowEmpty: !hasServices,
                ShowGroups: hasServices);
        }

        if (!hasServices)
        {
            return new HomeLabPageStatus(
                HomeLabPageState.Empty,
                HomeLabPrimaryAction.AddService,
                "",
                CanAdd: true,
                CanCheckNow: false,
                ShowCheckNow: false,
                ShowRetry: false,
                ShowEmpty: true,
                ShowGroups: false);
        }

        return new HomeLabPageStatus(
            HomeLabPageState.Ready,
            HomeLabPrimaryAction.AddService,
            "",
            CanAdd: true,
            CanCheckNow: true,
            ShowCheckNow: true,
            ShowRetry: false,
            ShowEmpty: false,
            ShowGroups: true);
    }
}
