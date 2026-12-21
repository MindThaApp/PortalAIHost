using System.Globalization;

namespace Portal.AiHost.Core.Routing;

/// <summary>States of the Cloud accounts panel (Settings and the status screen).</summary>
public enum CloudAccountsStateKind
{
    /// <summary>Policy is Local only: no data leaves the network.</summary>
    LocalOnly,
    /// <summary>No provider has a key.</summary>
    NoKeys,
    /// <summary>Keys exist but prices are not configured, so no estimate can be made.</summary>
    PricesMissing,
    /// <summary>At or above 100% of the cap.</summary>
    Paused,
    /// <summary>At or above 80% of the cap.</summary>
    Warning,
    Ready,
    /// <summary>The policy, cap and spend record cannot be read (newer version, damaged, too large or locked): cloud is refused.</summary>
    LedgerUnreadable,
}

/// <summary>What the panel shows and which controls work right now.</summary>
public sealed record CloudAccountsState(
    CloudAccountsStateKind Kind,
    string StatusLine,
    RouteAction PrimaryAction,
    string PrimaryActionLabel,
    string PrimaryActionTooltip,
    bool PolicyPickerEnabled,
    bool CapEditorEnabled,
    IReadOnlyList<ProviderSpendRow> Providers);

/// <summary>One row of per-provider spend. <paramref name="HasKey"/> false rows show an Add key action only.</summary>
public sealed record ProviderSpendRow(string ProviderId, bool HasKey, decimal SpentThisMonth);

/// <summary>Builds the one state model of the panel. Pure and unit tested for every state.</summary>
public static class CloudAccountsStateBuilder
{
    public static CloudAccountsState Build(CloudSpendStore store, ICloudKeyAvailability keys, bool pricesConfigured, string currencySymbol = "£")
    {
        var spend = store.PerProviderThisMonth();
        var rows = CloudProviderIds.Known
            .Select(id => new ProviderSpendRow(id, keys.HasKey(id), spend.TryGetValue(id, out var v) ? v : 0m))
            .ToList();
        var spent = store.SpentThisMonth();
        var cap = store.MonthlyCap;
        string M(decimal d) => currencySymbol + d.ToString("0.00", CultureInfo.InvariantCulture);
        var anyKey = rows.Any(r => r.HasKey);

        // Checked first: the policy and cap shown would be defaults, not the owner's, so they cannot be edited either
        // (a save would be refused to keep the file on disk untouched).
        if (!store.LedgerUsable)
        {
            return new(CloudAccountsStateKind.LedgerUnreadable, CloudLedgerText.StatusLine(store.UnusableReason),
                RouteAction.CheckLedgerAgain, CloudLedgerText.CheckAgainLabel, CloudLedgerText.CheckAgainTooltip,
                PolicyPickerEnabled: false, CapEditorEnabled: false, rows);
        }

        if (store.Policy == RoutingPolicy.LocalOnly)
        {
            return new(CloudAccountsStateKind.LocalOnly, "Local only: nothing leaves your network. Cloud is off.",
                RouteAction.ChangePolicy, "Allow cloud", "Switch the routing policy to Local first so cloud accounts can be used.",
                PolicyPickerEnabled: true, CapEditorEnabled: false, rows);
        }

        if (!anyKey)
        {
            return new(CloudAccountsStateKind.NoKeys, "No cloud account is set up. Requests run on local models.",
                RouteAction.AddCloudKey, "Add key", "Add an API key for OpenAI, Gemini or Claude. Keys stay in protected storage on this PC.",
                PolicyPickerEnabled: true, CapEditorEnabled: false, rows);
        }

        if (!pricesConfigured)
        {
            return new(CloudAccountsStateKind.PricesMissing, "Prices are not set, so cloud calls are held until a cost can be estimated.",
                RouteAction.SetPrices, "Set prices", "Open the price file and enter your own rates. The cost estimate and the cap need them.",
                PolicyPickerEnabled: true, CapEditorEnabled: true, rows);
        }

        switch (SpendCapMath.Level(spent, cap))
        {
            case SpendLevel.Paused:
                return new(CloudAccountsStateKind.Paused, $"Cloud is paused: {M(spent)} spent of the {M(cap)} monthly cap.",
                    RouteAction.RaiseCap, "Raise cap", "Raise the monthly cap to resume cloud calls. Local models keep working.",
                    PolicyPickerEnabled: true, CapEditorEnabled: true, rows);
            case SpendLevel.Warning:
                return new(CloudAccountsStateKind.Warning, $"Spend is at {M(spent)} of the {M(cap)} monthly cap (80% or more).",
                    RouteAction.RaiseCap, "Raise cap", "Raise the monthly cap before cloud calls pause at 100%.",
                    PolicyPickerEnabled: true, CapEditorEnabled: true, rows);
            default:
                return new(CloudAccountsStateKind.Ready, $"Cloud is ready: {M(spent)} spent of the {M(cap)} monthly cap.",
                    RouteAction.None, "", "", PolicyPickerEnabled: true, CapEditorEnabled: true, rows);
        }
    }
}
