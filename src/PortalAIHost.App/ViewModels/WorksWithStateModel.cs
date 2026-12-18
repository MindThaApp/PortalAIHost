using Portal.AiHost.Contracts.Control;

namespace PortalAIHost.App.ViewModels;

/// <summary>Explicit page-level state for the Works with settings page.</summary>
public enum WorksWithPageState
{
    Loading,
    Unavailable,
    Off,
    Empty,
    Ready,
}

/// <summary>Primary action suggested for the current Works with page state.</summary>
public enum WorksWithPrimaryAction
{
    None,
    Enable,
    LookForApps,
}

public sealed record WorksWithPageStatus(
    WorksWithPageState State,
    bool IsReady,
    bool CanEditSettings,
    bool CanProbe,
    bool ShowEmpty,
    WorksWithPrimaryAction PrimaryAction);

/// <summary>Explicit row-level state for a saved external backend card.</summary>
public enum BackendRowState
{
    Checking,
    Disabled,
    OfflineRemote,
    Running,
    NotRunning,
    NeedsKey,
    Error,
    Unknown,
}

public sealed record BackendRowStatus(
    BackendRowState State,
    string StatusKey,
    bool StatusIsGood,
    bool StatusNeedsAttention,
    bool StatusIsQuiet,
    bool IsOffline,
    bool CanCheck,
    string CheckDisabledReasonKey);

/// <summary>
/// Pure, unit-tested state model for the Works with page and its backend cards.
/// Every state has one honest status key, explicit control enablement, and a reason when a control is disabled.
/// </summary>
public static class WorksWithStateModel
{
    public static WorksWithPageStatus EvaluatePage(
        bool isLoading,
        bool available,
        bool enabled,
        bool probing,
        int backendCount)
    {
        if (isLoading)
        {
            return new WorksWithPageStatus(
                WorksWithPageState.Loading,
                IsReady: false,
                CanEditSettings: false,
                CanProbe: false,
                ShowEmpty: false,
                PrimaryAction: WorksWithPrimaryAction.None);
        }

        if (!available)
        {
            return new WorksWithPageStatus(
                WorksWithPageState.Unavailable,
                IsReady: true,
                CanEditSettings: false,
                CanProbe: false,
                ShowEmpty: false,
                PrimaryAction: WorksWithPrimaryAction.None);
        }

        var showEmpty = backendCount == 0;
        var canProbe = !probing;

        if (!enabled)
        {
            return new WorksWithPageStatus(
                WorksWithPageState.Off,
                IsReady: true,
                CanEditSettings: true,
                CanProbe: canProbe,
                ShowEmpty: showEmpty,
                PrimaryAction: WorksWithPrimaryAction.Enable);
        }

        if (showEmpty)
        {
            return new WorksWithPageStatus(
                WorksWithPageState.Empty,
                IsReady: true,
                CanEditSettings: true,
                CanProbe: canProbe,
                ShowEmpty: true,
                PrimaryAction: WorksWithPrimaryAction.LookForApps);
        }

        return new WorksWithPageStatus(
            WorksWithPageState.Ready,
            IsReady: true,
            CanEditSettings: true,
            CanProbe: canProbe,
            ShowEmpty: false,
            PrimaryAction: WorksWithPrimaryAction.None);
    }

    public static BackendRowStatus EvaluateRow(string status, bool enabled, bool isRemote, bool busy)
    {
        var isOffline = isRemote && enabled && status is BackendStatuses.NotRunning or BackendStatuses.Error;

        var (state, key, good, attention, quiet) = isOffline
            ? (BackendRowState.OfflineRemote, "Vm_WwStatusOffline", false, false, true)
            : status switch
            {
                BackendStatuses.Running => (BackendRowState.Running, "Vm_WwStatusRunning", true, false, false),
                BackendStatuses.NotRunning => (BackendRowState.NotRunning, "Vm_WwStatusNotRunning", false, false, true),
                BackendStatuses.Disabled => (BackendRowState.Disabled, "Vm_WwStatusOff", false, false, true),
                BackendStatuses.NeedsKey => (BackendRowState.NeedsKey, "Vm_WwStatusNeedsKey", false, true, false),
                BackendStatuses.Error => (BackendRowState.Error, "Vm_WwStatusError", false, true, false),
                _ => (BackendRowState.Unknown, "Vm_WwStatusUnknown", false, false, true),
            };

        if (busy)
        {
            return new BackendRowStatus(
                BackendRowState.Checking,
                key,
                good,
                attention,
                quiet,
                isOffline,
                CanCheck: false,
                CheckDisabledReasonKey: key);
        }

        if (!enabled || state == BackendRowState.Disabled)
        {
            return new BackendRowStatus(
                BackendRowState.Disabled,
                key,
                good,
                attention,
                quiet,
                isOffline,
                CanCheck: false,
                CheckDisabledReasonKey: "Vm_WwStatusOff");
        }

        return new BackendRowStatus(
            state,
            key,
            good,
            attention,
            quiet,
            isOffline,
            CanCheck: true,
            CheckDisabledReasonKey: "");
    }
}
