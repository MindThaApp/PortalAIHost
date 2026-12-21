using System.Globalization;
using Portal.AiHost.Core.Dashboard;

namespace Portal.AiHost.Core.Routing;

public enum RouteTarget { Local, Cloud, None }

/// <summary>Why a request goes where it goes. Each reason has its own status line.</summary>
public enum RouteReason
{
    LocalFirstLocalOk,
    LocalOnlyLocalOk,
    LocalOnlyNoLocal,
    CloudChosen,
    CloudFallbackFromLocal,
    CloudBlockedNoKey,
    CloudBlockedPricesMissing,
    CloudBlockedCapPaused,
    CloudBlockedWouldExceedCap,
    NoLocalNoCloud,
    /// <summary>The policy, cap and spend record cannot be read, so no cloud call may run.</summary>
    CloudBlockedLedgerUnreadable,
}

/// <summary>The one button that fixes the current state.</summary>
public enum RouteAction { None, AddCloudKey, SetPrices, RaiseCap, ChangePolicy, StartLocalModel, CheckLedgerAgain }

/// <summary>
/// The one source of text for a spend record that cannot be used (<c>UnusableReason</c> of either spend store). One
/// sentence per cause, shared by the cloud video card (<see cref="CauseLine"/>) and cloud routing
/// (<see cref="StatusLine"/>, the same sentence plus what that means for requests). The fix is always "Check again".
/// </summary>
public static class CloudLedgerText
{
    /// <summary>The <c>param</c> of a <c>cloud_routing_blocked</c> error caused by the spend record.</summary>
    public const string ErrorParam = "cloud_spend_record";

    public const string CheckAgainLabel = "Check again";

    public const string CheckAgainTooltip =
        "Read the cloud spend record again, after closing the program that holds it or moving a damaged file out of the data folder. Local models keep working.";

    private const string RoutingSuffix = " Until then cloud requests are refused. Local requests are not affected.";

    /// <summary>The cause and its fix. <paramref name="file"/> is the file name of the record (named for a damaged file).</summary>
    public static string CauseLine(string? reason, string? file = null)
    {
        var name = string.IsNullOrEmpty(file) ? "cloud-spend.json or cloud-routing.json" : file;
        return reason switch
        {
            "newer version" => "The cloud spend record was written by a newer version of the Host, so the spending caps cannot be enforced. Update the Host; cloud jobs wait until then.",
            "damaged" => $"The cloud spend record ({name}) is damaged, so the spending caps cannot be enforced. Check the provider's dashboard for running jobs first: anything recorded in that file is no longer counted. Then move the file out of the Host's data folder and choose Check again.",
            "too large" => $"The cloud spend record ({name}) is too large to read safely, so the spending caps cannot be enforced. Check the provider's dashboard for running jobs first: anything recorded in that file is no longer counted. Then move the file out of the Host's data folder and choose Check again.",
            _ => "The cloud spend record cannot be read or saved, so the spending caps cannot be enforced. Cloud jobs wait until it can: close any program that has the Host's data folder open.",
        };
    }

    /// <summary>The routing status line and error message: the cause line plus what it means for requests.</summary>
    public static string StatusLine(string? reason, string? file = CloudSpendStore.FileName) => CauseLine(reason, file) + RoutingSuffix;
}

/// <summary>A cloud account that could take the request, with the use it would cost.</summary>
public sealed record CloudCandidate(string ProviderId, CloudUsage Usage);

public sealed record RouteRequest(bool LocalAvailable, bool LocalFailed, IReadOnlyList<CloudCandidate> Candidates);

public sealed record RouteDecision(
    RouteTarget Target,
    RouteReason Reason,
    string? ProviderId,
    decimal? Estimate,
    SpendLevel Level,
    string StatusLine,
    RouteAction PrimaryAction)
{
    /// <summary>True when the spend is at 80% or more of the cap (and the call is still allowed).</summary>
    public bool Warn => Level == SpendLevel.Warning;
}

/// <summary>
/// Decides local or cloud for one request from the policy, keys, price file and monthly spend. Pure: reads the
/// <see cref="CloudSpendStore"/> and key availability, changes nothing. Cost comes from the existing
/// <see cref="CloudPriceEstimates"/> maths; no prices are shipped.
/// </summary>
public sealed class CloudRoutePlanner(CloudSpendStore store, ICloudKeyAvailability keys, Func<CloudPriceLoad> prices)
{
    public RouteDecision Decide(RouteRequest r)
    {
        var policy = store.Policy;
        var level = store.Level;
        var localOk = r.LocalAvailable && !r.LocalFailed;

        if (policy == RoutingPolicy.LocalOnly)
        {
            return localOk
                ? Local(RouteReason.LocalOnlyLocalOk, level, "Local only: this request runs on this network.")
                : new RouteDecision(RouteTarget.None, RouteReason.LocalOnlyNoLocal, null, null, level,
                    "Local only is on and no local model can take this request.", RouteAction.StartLocalModel);
        }

        if (policy == RoutingPolicy.LocalFirst && localOk)
        {
            return Local(RouteReason.LocalFirstLocalOk, level, "Local first: running on a local model.");
        }

        var cloud = TryCloud(r, level, policy == RoutingPolicy.LocalFirst ? RouteReason.CloudFallbackFromLocal : RouteReason.CloudChosen);
        if (cloud.Target == RouteTarget.Cloud) return cloud;

        // Cloud was wanted but is blocked: use a local model if there is one, saying why cloud was skipped.
        if (policy == RoutingPolicy.CloudFirst && localOk)
        {
            return cloud with { Target = RouteTarget.Local, ProviderId = null, Estimate = null };
        }

        return cloud;
    }

    private RouteDecision Local(RouteReason reason, SpendLevel level, string line) =>
        new(RouteTarget.Local, reason, null, null, level, line, RouteAction.None);

    private RouteDecision TryCloud(RouteRequest r, SpendLevel level, RouteReason ok)
    {
        // Money first: without a trustworthy cap and spend record no cloud call may run, whatever else is set.
        if (!store.LedgerUsable)
        {
            return Blocked(RouteReason.CloudBlockedLedgerUnreadable, level, RouteAction.CheckLedgerAgain,
                CloudLedgerText.StatusLine(store.UnusableReason));
        }

        var withKey = r.Candidates.Where(c => keys.HasKey(c.ProviderId)).ToList();
        if (withKey.Count == 0)
        {
            return Blocked(RouteReason.CloudBlockedNoKey, level, RouteAction.AddCloudKey,
                "No cloud account has a key, so cloud cannot take this request.");
        }

        var load = prices();
        if (load is not { Valid: true, Configured: true, File: { } file })
        {
            return Blocked(RouteReason.CloudBlockedPricesMissing, level, RouteAction.SetPrices,
                "Cloud prices are not set, so the cost cannot be estimated before the call.");
        }

        if (level == SpendLevel.Paused)
        {
            return Blocked(RouteReason.CloudBlockedCapPaused, level, RouteAction.RaiseCap,
                $"Cloud is paused: this month's spend reached the cap of {Money(file, store.MonthlyCap)}.");
        }

        var best = withKey
            .Select(c => (c.ProviderId, Cost: CloudPriceEstimates.GrossFor(file, c.Usage)))
            .OrderBy(x => x.Cost).ThenBy(x => x.ProviderId, StringComparer.Ordinal)
            .First();

        if (!SpendCapMath.Fits(store.SpentThisMonth(), best.Cost, store.MonthlyCap))
        {
            return Blocked(RouteReason.CloudBlockedWouldExceedCap, level, RouteAction.RaiseCap,
                $"This call (about {Money(file, best.Cost)}) would go over the monthly cap of {Money(file, store.MonthlyCap)}.");
        }

        var line = level == SpendLevel.Warning
            ? $"Cloud via {best.ProviderId}, about {Money(file, best.Cost)}. Spend is at 80% or more of the monthly cap."
            : $"Cloud via {best.ProviderId}, about {Money(file, best.Cost)}.";
        return new RouteDecision(RouteTarget.Cloud, ok, best.ProviderId, best.Cost, level, line, RouteAction.None);
    }

    private static RouteDecision Blocked(RouteReason reason, SpendLevel level, RouteAction action, string line) =>
        new(RouteTarget.None, reason, null, null, level, line, action);

    internal static string Money(CloudPriceFile f, decimal v) =>
        (string.IsNullOrEmpty(f.CurrencySymbol) ? "" : f.CurrencySymbol) + v.ToString("0.00", CultureInfo.InvariantCulture);
}
