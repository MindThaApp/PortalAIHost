using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using Portal.AiHost.Core.Abstractions;
using Portal.AiHost.Core.Api;
using Portal.AiHost.Core.Dashboard;
using Portal.AiHost.Core.Runtime;

namespace Portal.AiHost.Core.Routing;

/// <summary>
/// The host's one entry point for cloud routing: the saved policy and cap (<see cref="CloudSpendStore"/>), the panel
/// state, and the backend composition. <paramref name="cloud"/> is the narrow seam to a cloud connection. While it
/// is null (this host has no cloud connection yet) <see cref="Wrap"/> returns the local backend unchanged, so
/// behaviour does not change until a cloud connection exists.
/// </summary>
public sealed class CloudRoutingService(
    CloudSpendStore store,
    ICloudKeyAvailability keys,
    Func<CloudPriceLoad> prices,
    IInferenceBackend? cloud = null)
{
    private readonly object _gate = new();
    private IInferenceBackend? _wrappedFor;
    private PolicyRoutingBackend? _wrapped;

    public CloudSpendStore Store => store;

    /// <summary>True when a cloud connection is plugged in.</summary>
    public bool CloudConnected => cloud is not null;

    /// <summary>The latest routing decision, for the status screen; null before the first chat request.</summary>
    public RouteDecision? LastDecision => _wrapped?.Last;

    public CloudAccountsState GetState() => CloudAccountsStateBuilder.Build(store, keys, prices() is { Valid: true, Configured: true });

    public bool SetPolicy(RoutingPolicy policy) => store.SetPolicy(policy);

    /// <summary>The per-cause line for an unusable spend record, for errors that refuse a change; null when usable.</summary>
    public string? LedgerBlockedLine => store.LedgerUsable ? null : CloudLedgerText.StatusLine(store.UnusableReason);

    /// <summary>
    /// Saves the cap. Zero, negative and absurd amounts are refused with <c>invalid_request</c>; any change is refused
    /// with <c>cloud_routing_blocked</c> while the spend record cannot be read. A write that fails is <c>internal_error</c>,
    /// and the old cap stays in force.
    /// </summary>
    public void SetMonthlyCap(decimal cap)
    {
        ThrowIfLedgerUnreadable();
        if (cap <= 0m || cap > 1_000_000m)
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "The monthly cap must be above zero.", "monthly_cap");
        }

        if (!store.SetMonthlyCap(cap))
        {
            ThrowIfLedgerUnreadable(); // the record became unreadable meanwhile: that cause, with its own fix
            throw new ApiException(ErrorCodes.InternalError,
                "The monthly cap could not be saved, so the previous cap stays in force. Close any program that has the Host's data folder open and try again.",
                "monthly_cap");
        }
    }

    /// <summary>The "Check again" action: reads the spend record again. A repaired or restored file is used at once.</summary>
    public CloudRoutingInfo CheckLedgerAgain()
    {
        if (!store.ReloadIfIdle())
        {
            throw new ApiException(ErrorCodes.InvalidRequest, "A cloud job is running, so the spend record is not read again now. Check again when it has finished.");
        }

        return GetInfo();
    }

    private void ThrowIfLedgerUnreadable()
    {
        if (!store.LedgerUsable)
        {
            throw new ApiException(ErrorCodes.CloudRoutingBlocked, LedgerBlockedLine!, CloudLedgerText.ErrorParam);
        }
    }

    public static bool TryParsePolicy(string? text, out RoutingPolicy policy)
    {
        switch (text)
        {
            case "local_first": policy = RoutingPolicy.LocalFirst; return true;
            case "cloud_first": policy = RoutingPolicy.CloudFirst; return true;
            case "local_only": policy = RoutingPolicy.LocalOnly; return true;
            default: policy = RoutingPolicy.LocalFirst; return false;
        }
    }

    public static string PolicyName(RoutingPolicy p) => p switch
    {
        RoutingPolicy.CloudFirst => "cloud_first",
        RoutingPolicy.LocalOnly => "local_only",
        _ => "local_first",
    };

    /// <summary>Puts the policy in front of <paramref name="local"/>; without a cloud connection returns it as is.</summary>
    public IInferenceBackend Wrap(IInferenceBackend local, Func<bool> localAvailable)
    {
        if (cloud is null)
        {
            return local;
        }

        lock (_gate)
        {
            if (_wrapped is null || !ReferenceEquals(_wrappedFor, local))
            {
                _wrappedFor = local;
                _wrapped = new PolicyRoutingBackend(local, cloud, new CloudRoutePlanner(store, keys, prices), store,
                    CloudRequestDescriber.Create(localAvailable));
            }

            return _wrapped;
        }
    }

    /// <summary>The panel as the control pipe carries it.</summary>
    public CloudRoutingInfo GetInfo()
    {
        var s = GetState();
        return new CloudRoutingInfo
        {
            Policy = PolicyName(store.Policy),
            MonthlyCap = store.MonthlyCap,
            SpentThisMonth = store.SpentThisMonth(),
            State = s.Kind switch
            {
                CloudAccountsStateKind.LocalOnly => "local_only",
                CloudAccountsStateKind.NoKeys => "no_keys",
                CloudAccountsStateKind.PricesMissing => "prices_missing",
                CloudAccountsStateKind.Paused => "paused",
                CloudAccountsStateKind.Warning => "warning",
                CloudAccountsStateKind.LedgerUnreadable => "ledger_unreadable",
                _ => "ready",
            },
            LedgerProblem = store.UnusableReason,
            StatusLine = s.StatusLine,
            PrimaryAction = s.PrimaryAction switch
            {
                RouteAction.AddCloudKey => "add_cloud_key",
                RouteAction.SetPrices => "set_prices",
                RouteAction.RaiseCap => "raise_cap",
                RouteAction.ChangePolicy => "change_policy",
                RouteAction.StartLocalModel => "start_local_model",
                RouteAction.CheckLedgerAgain => "check_ledger_again",
                _ => "none",
            },
            PrimaryActionLabel = s.PrimaryActionLabel,
            PrimaryActionTooltip = s.PrimaryActionTooltip,
            PolicyPickerEnabled = s.PolicyPickerEnabled,
            CapEditorEnabled = s.CapEditorEnabled,
            CloudConnected = CloudConnected,
            Providers = [.. s.Providers.Select(r => new CloudRoutingProviderInfo
            {
                ProviderId = r.ProviderId, HasKey = r.HasKey, SpentThisMonth = r.SpentThisMonth,
            })],
        };
    }
}
