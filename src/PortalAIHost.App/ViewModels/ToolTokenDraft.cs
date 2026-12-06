using Portal.AiHost.Contracts;
using Portal.AiHost.Contracts.Control;
using PortalAIHost.App.Services;

namespace PortalAIHost.App.ViewModels;

/// <summary>
/// What the user fills in to make a tool token. The create dialog edits it; nothing is sent until the user confirms
/// the summary. Ranges match the host's (docs/design/tool-tokens.md).
/// </summary>
public sealed class ToolTokenDraft
{
    public const int MaxNameLength = 64;
    public const int MinRate = 1, MaxRate = 600, DefaultRate = 30;
    public const int MinConcurrent = 1, MaxConcurrentLimit = 8, DefaultConcurrent = 1;
    public const int MinDays = 1, MaxDays = 365, DefaultDays = 30;

    public string Name { get; set; } = "";

    /// <summary>The scopes ticked. Chat only, like the host's default.</summary>
    public HashSet<string> Scopes { get; } = new(StringComparer.Ordinal) { ToolScopes.Chat };

    /// <summary>Numbers come from a number box, so they are doubles (NaN while the box is empty).</summary>
    public double RequestsPerMinute { get; set; } = DefaultRate;

    public double MaxConcurrent { get; set; } = DefaultConcurrent;
    public bool NeverExpires { get; set; }
    public double ExpiryDays { get; set; } = DefaultDays;

    /// <summary>The first thing wrong, in the user's language, or null when the token can be made.</summary>
    public string? Problem(IStrings s)
    {
        if (Name.Trim().Length is < 1 or > MaxNameLength) return s.Get("Vm_ToolErrName");
        if (Scopes.Count == 0) return s.Get("Vm_ToolErrScopes");
        if (!InRange(RequestsPerMinute, MinRate, MaxRate)) return s.Format("Vm_ToolErrRate", MinRate, MaxRate);
        if (!InRange(MaxConcurrent, MinConcurrent, MaxConcurrentLimit)) return s.Format("Vm_ToolErrConcurrent", MinConcurrent, MaxConcurrentLimit);
        if (!NeverExpires && !InRange(ExpiryDays, MinDays, MaxDays)) return s.Format("Vm_ToolErrDays", MinDays, MaxDays);
        return null;
    }

    private static bool InRange(double value, int min, int max) => !double.IsNaN(value) && Math.Round(value) >= min && Math.Round(value) <= max;

    /// <summary>The request for the host. Only call when <see cref="Problem"/> is null.</summary>
    public ToolTokenCreate ToRequest() => new()
    {
        Name = Name.Trim(),
        Scopes = ToolScopes.All.Where(Scopes.Contains).ToList(),
        RequestsPerMinute = (int)Math.Round(RequestsPerMinute),
        MaxConcurrent = (int)Math.Round(MaxConcurrent),
        ExpiresInDays = NeverExpires ? null : (int)Math.Round(ExpiryDays),
    };

    /// <summary>What this token would allow, in words. Shown in the dialog right above the Create button.</summary>
    public string Summary(IStrings s, DateTimeOffset now)
    {
        if (Problem(s) is not null) return s.Get("Vm_ToolSummaryIncomplete");
        var request = ToRequest();
        var expiry = request.ExpiresInDays is { } days
            ? s.Format("Vm_ToolExpiresOn", now.AddDays(days).LocalDateTime.ToString("d"))
            : s.Get("Vm_ToolNeverExpires");
        return s.Format("Vm_ToolSummary", request.Name, ScopeWords(request.Scopes, s), request.RequestsPerMinute, request.MaxConcurrent, expiry);
    }

    /// <summary>"Chat, Images" in the user's language.</summary>
    public static string ScopeWords(IEnumerable<string> scopes, IStrings s) =>
        string.Join(s.Get("Vm_ToolListSeparator"), scopes.Select(x => s.Get("Vm_ToolScope_" + x)));
}
