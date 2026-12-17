namespace PortalAIHost.App.ViewModels;

/// <summary>Explicit state model for the Health panel so every state has an honest status and valid controls.</summary>
public enum HealthPanelState
{
    Checking,
    HostUnavailable,
    FixError,
    NotChecked,
    Failing,
    Warning,
    AllGood,
}

/// <summary>Single primary action offered for the current Health panel state.</summary>
public enum HealthPrimaryAction
{
    None,
    CheckAgain,
    RunFix,
}

public sealed record HealthStateView(
    HealthPanelState State,
    string StatusKey,
    string DefaultStatusText,
    HealthPrimaryAction PrimaryAction,
    string? PrimaryActionKey,
    string? DefaultPrimaryActionText,
    bool ShowCard,
    bool ShowErrorBar,
    bool IsStatusError,
    bool CanCheck,
    bool CanRunFix,
    bool ShowRows)
{
    public bool HasPrimaryAction => PrimaryAction != HealthPrimaryAction.None;
}

public static class HealthStateModel
{
    public static HealthStateView Evaluate(
        bool isBusy,
        bool hostUnavailable,
        bool hasReport,
        string? errorMessage,
        int failCount,
        int warnCount,
        int fixableCount)
    {
        var safeFail = Math.Max(0, failCount);
        var safeWarn = Math.Max(0, warnCount);
        var safeFixable = Math.Max(0, fixableCount);

        if (isBusy)
        {
            return new HealthStateView(
                HealthPanelState.Checking,
                "HealthState_Checking",
                "Running health checks...",
                HealthPrimaryAction.None,
                PrimaryActionKey: null,
                DefaultPrimaryActionText: null,
                ShowCard: hasReport,
                ShowErrorBar: false,
                IsStatusError: false,
                CanCheck: false,
                CanRunFix: false,
                ShowRows: hasReport);
        }

        if (hostUnavailable)
        {
            return new HealthStateView(
                HealthPanelState.HostUnavailable,
                "HealthState_HostUnavailable",
                "Host service is not running. Start the host, then check again.",
                HealthPrimaryAction.CheckAgain,
                PrimaryActionKey: "HealthState_CheckAgain",
                DefaultPrimaryActionText: "Check again",
                ShowCard: false,
                ShowErrorBar: true,
                IsStatusError: true,
                CanCheck: true,
                CanRunFix: false,
                ShowRows: false);
        }

        if (!string.IsNullOrWhiteSpace(errorMessage))
        {
            return new HealthStateView(
                HealthPanelState.FixError,
                "HealthState_FixError",
                errorMessage.Trim(),
                HealthPrimaryAction.CheckAgain,
                PrimaryActionKey: "HealthState_CheckAgain",
                DefaultPrimaryActionText: "Check again",
                ShowCard: hasReport,
                ShowErrorBar: true,
                IsStatusError: true,
                CanCheck: true,
                CanRunFix: hasReport && safeFixable > 0,
                ShowRows: hasReport);
        }

        if (!hasReport)
        {
            return new HealthStateView(
                HealthPanelState.NotChecked,
                "HealthState_NotChecked",
                "Health checks have not run yet.",
                HealthPrimaryAction.CheckAgain,
                PrimaryActionKey: "HealthState_CheckNow",
                DefaultPrimaryActionText: "Check now",
                ShowCard: false,
                ShowErrorBar: false,
                IsStatusError: false,
                CanCheck: true,
                CanRunFix: false,
                ShowRows: false);
        }

        if (safeFail > 0)
        {
            var canFix = safeFixable > 0;
            return new HealthStateView(
                HealthPanelState.Failing,
                "HealthState_Failing",
                "One or more checks failed and need attention.",
                canFix ? HealthPrimaryAction.RunFix : HealthPrimaryAction.CheckAgain,
                PrimaryActionKey: canFix ? "HealthState_RunFix" : "HealthState_CheckAgain",
                DefaultPrimaryActionText: canFix ? "Fix issue" : "Check again",
                ShowCard: true,
                ShowErrorBar: false,
                IsStatusError: true,
                CanCheck: true,
                CanRunFix: canFix,
                ShowRows: true);
        }

        if (safeWarn > 0)
        {
            var canFix = safeFixable > 0;
            return new HealthStateView(
                HealthPanelState.Warning,
                "HealthState_Warning",
                "Some checks have warnings.",
                canFix ? HealthPrimaryAction.RunFix : HealthPrimaryAction.CheckAgain,
                PrimaryActionKey: canFix ? "HealthState_RunFix" : "HealthState_CheckAgain",
                DefaultPrimaryActionText: canFix ? "Fix issue" : "Check again",
                ShowCard: true,
                ShowErrorBar: false,
                IsStatusError: false,
                CanCheck: true,
                CanRunFix: canFix,
                ShowRows: true);
        }

        return new HealthStateView(
            HealthPanelState.AllGood,
            "HealthState_AllGood",
            "All health checks passed.",
            HealthPrimaryAction.CheckAgain,
            PrimaryActionKey: "HealthState_CheckAgain",
            DefaultPrimaryActionText: "Check again",
            ShowCard: true,
            ShowErrorBar: false,
            IsStatusError: false,
            CanCheck: true,
            CanRunFix: false,
            ShowRows: true);
    }
}
