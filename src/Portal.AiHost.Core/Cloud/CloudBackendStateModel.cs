using System.Globalization;

namespace Portal.AiHost.Core.Cloud;

/// <summary>The states of the cloud video backend, one per cause.</summary>
public enum CloudBackendState
{
    DisabledInStoreBuild,
    Off,
    NoKey,
    NoEndpoint,
    CapReached,
    LedgerUnavailable,
    LedgerNotSaved,
    CancelFailed,
    ProviderFailing,
    Ready,
}

/// <summary>The one action that fixes a state.</summary>
public enum CloudPrimaryAction
{
    None,
    TurnOn,
    EnterKey,
    EnterEndpoint,
    RaiseCap,
    RaiseMonthlyCap,
    TestConnection,
    AcknowledgeCancel,
    RecheckLedger,
    SaveLedgerAgain,
}

/// <summary>What the model needs to know. No secrets: only whether a key exists.</summary>
public sealed record CloudBackendFacts(
    bool PersonalBuild,
    bool Enabled,
    bool UsesFake,
    bool HasKey,
    bool HasEndpoint,
    double SpentTodayUsd,
    double MaxDayUsd,
    int RecentFailures,
    string? LastFailure,
    double SpentMonthUsd = 0,
    double MaxMonthUsd = 0,
    int UnresolvedCancels = 0,
    bool LedgerUsable = true,
    string? LedgerProblem = null,
    string? LedgerFile = null,
    IReadOnlyList<string>? UnresolvedIds = null,
    bool LedgerSaveFailed = false);

/// <summary>One control of the Settings card: on or off, and why when off (it becomes the tooltip).</summary>
public sealed record CloudControl(bool Enabled, string? DisabledReason)
{
    public static CloudControl On { get; } = new(true, null);

    public static CloudControl Off(string reason) => new(false, reason);
}

/// <summary>What the Settings card shows in one state.</summary>
public sealed record CloudBackendView(
    CloudBackendState State,
    string StatusLine,
    CloudPrimaryAction PrimaryAction,
    string PrimaryLabel,
    bool Available,
    string? UnavailableReason,
    CloudControl EnableSwitch,
    CloudControl KeyBox,
    CloudControl EndpointBox,
    CloudControl CapBoxes,
    CloudControl TestButton);

/// <summary>
/// The pure state model of the cloud video backend. Every state has its own honest status line, one primary action and
/// controls that work right now (the rest are off, each with a reason).
/// </summary>
public static class CloudBackendStateModel
{
    /// <summary>The number of provider failures in a row after which the backend counts as failing.</summary>
    public const int FailingAfter = 3;

    public static CloudBackendView From(CloudBackendFacts f)
    {
        const string storeText = "Cloud rendering is only in the personal build of Portal AI Host. This version keeps every request on this PC.";
        if (!f.PersonalBuild)
        {
            return View(CloudBackendState.DisabledInStoreBuild, storeText, CloudPrimaryAction.None, "", false, "disabled",
                CloudControl.Off(storeText), CloudControl.Off(storeText), CloudControl.Off(storeText), CloudControl.Off(storeText), CloudControl.Off(storeText));
        }

        const string needOn = "Turn cloud rendering on first.";
        if (!f.LedgerUsable)
        {
            var ledgerKey = f.UsesFake ? CloudControl.Off("The test provider needs no key.") : CloudControl.On;
            var ledgerEndpoint = f.UsesFake ? CloudControl.Off("The test provider needs no endpoint.") : CloudControl.On;
            var line = Portal.AiHost.Core.Routing.CloudLedgerText.CauseLine(f.LedgerProblem, f.LedgerFile);
            return View(CloudBackendState.LedgerUnavailable, line, CloudPrimaryAction.RecheckLedger, "Check again",
                false, "ledger_unavailable", CloudControl.On, ledgerKey, ledgerEndpoint, CloudControl.On, CloudControl.On);
        }

        if (f.LedgerSaveFailed)
        {
            var unsavedKey = f.UsesFake ? CloudControl.Off("The test provider needs no key.") : CloudControl.On;
            var unsavedEndpoint = f.UsesFake ? CloudControl.Off("The test provider needs no endpoint.") : CloudControl.On;
            return View(CloudBackendState.LedgerNotSaved,
                "The spend record could not be written to disk, so cloud jobs are paused. What was spent is still counted while Portal AI Host runs, but a restart would forget it. Free some disk space or check the folder's permissions, then save again.",
                CloudPrimaryAction.SaveLedgerAgain, "Save again", false, "ledger_unavailable", CloudControl.On, unsavedKey, unsavedEndpoint, CloudControl.On, CloudControl.On);
        }

        var ackKey = f.UsesFake ? CloudControl.Off("The test provider needs no key.") : CloudControl.On;
        var ackEndpoint = f.UsesFake ? CloudControl.Off("The test provider needs no endpoint.") : CloudControl.On;
        if (f.UnresolvedCancels > 0)
        {
            return View(CloudBackendState.CancelFailed,
                $"Cancelling {(f.UnresolvedCancels == 1 ? "a cloud job" : f.UnresolvedCancels.ToString(CultureInfo.InvariantCulture) + " cloud jobs")} at the provider failed or was never confirmed. It may still be running and billing: check the provider's dashboard{Listed(f.UnresolvedIds)}, then confirm here. New cloud jobs wait until you do.",
                CloudPrimaryAction.AcknowledgeCancel, "I checked the provider", false, "cancel_failed", CloudControl.On, ackKey, ackEndpoint, CloudControl.On, CloudControl.On);
        }

        var key = f.UsesFake ? CloudControl.Off("The test provider needs no key.") : CloudControl.On;
        var endpoint = f.UsesFake ? CloudControl.Off("The test provider needs no endpoint.") : CloudControl.On;

        if (!f.Enabled && !f.UsesFake)
        {
            return View(CloudBackendState.Off, "Cloud rendering is off. Video jobs run only on this PC.", CloudPrimaryAction.TurnOn, "Turn on",
                false, "disabled", CloudControl.On, key, endpoint, CloudControl.On, CloudControl.Off(needOn));
        }

        if (!f.UsesFake && !f.HasKey)
        {
            return View(CloudBackendState.NoKey, "No RunPod key is saved. Cloud rendering needs one.", CloudPrimaryAction.EnterKey, "Enter key",
                false, "no_key", CloudControl.On, key, endpoint, CloudControl.On, CloudControl.Off("Save a key first."));
        }

        if (!f.UsesFake && !f.HasEndpoint)
        {
            return View(CloudBackendState.NoEndpoint, "No RunPod endpoint id is saved. Cloud rendering needs one.", CloudPrimaryAction.EnterEndpoint,
                "Enter endpoint", false, "no_endpoint", CloudControl.On, key, endpoint, CloudControl.On, CloudControl.Off("Save an endpoint id first."));
        }


        if (f.SpentTodayUsd >= f.MaxDayUsd)
        {
            return View(CloudBackendState.CapReached,
                $"Today's cloud video cap of {Usd(f.MaxDayUsd)} is used up (about {Usd(f.SpentTodayUsd)} spent today on cloud video, estimated). Cloud jobs resume tomorrow, or raise the cap.",
                CloudPrimaryAction.RaiseCap, "Raise cap", false, "cap", CloudControl.On, key, endpoint, CloudControl.On, CloudControl.On);
        }

        if (f.MaxMonthUsd > 0 && f.SpentMonthUsd >= f.MaxMonthUsd)
        {
            return View(CloudBackendState.CapReached,
                $"This month's cloud cap of {Usd(f.MaxMonthUsd)} is used up (about {Usd(f.SpentMonthUsd)} spent this month, estimated, across chat, images and video, all cloud features together). Cloud jobs resume next month, or raise the monthly cap.",
                CloudPrimaryAction.RaiseMonthlyCap, "Raise monthly cap", false, "cap", CloudControl.On, key, endpoint, CloudControl.On, CloudControl.On);
        }

        if (f.RecentFailures >= FailingAfter)
        {
            var why = string.IsNullOrWhiteSpace(f.LastFailure) ? "" : " Last problem: " + f.LastFailure.TrimEnd('.') + ".";
            return View(CloudBackendState.ProviderFailing,
                $"The provider failed the last {f.RecentFailures.ToString(CultureInfo.InvariantCulture)} jobs.{why}",
                CloudPrimaryAction.TestConnection, "Test connection", false, "provider_failing", CloudControl.On, key, endpoint, CloudControl.On, CloudControl.On);
        }

        var name = f.UsesFake ? "The test provider is ready. It costs nothing and makes short test clips." : "Cloud rendering is ready.";
        return View(CloudBackendState.Ready, $"{name} About {Usd(Math.Max(0, f.MaxDayUsd - f.SpentTodayUsd))} left of today's cap (estimated).",
            CloudPrimaryAction.TestConnection, "Test connection", true, null, CloudControl.On, key, endpoint, CloudControl.On, CloudControl.On);
    }

    private static CloudBackendView View(CloudBackendState s, string line, CloudPrimaryAction a, string label, bool available, string? reason,
        CloudControl enable, CloudControl key, CloudControl endpoint, CloudControl caps, CloudControl test) =>
        new(s, line, a, label, available, reason, enable, key, endpoint, caps, test);

    /// <summary>": job a, job b" for the ids the owner is asked to check (the acknowledgement clears exactly these).</summary>
    private static string Listed(IReadOnlyList<string>? ids) =>
        ids is { Count: > 0 } ? " (" + string.Join(", ", ids.Take(5)) + (ids.Count > 5 ? $" and {(ids.Count - 5).ToString(CultureInfo.InvariantCulture)} more" : "") + ")" : "";

    public static string Usd(double v) => "$" + v.ToString("0.00", CultureInfo.InvariantCulture);
}
