using Portal.AiHost.Contracts;

namespace Portal.AiHost.Core.Negotiation;

/// <summary>
/// Who wins when negotiated loads compete for memory (docs/specs/model-negotiation.md 3.1 and 3.2). Lower rank wins.
/// Pure functions.
/// </summary>
public static class NegotiationFairness
{
    /// <summary>The PC owner's own action in Portal AI Host. Never limited by the cooldown.</summary>
    public const int OwnerRank = 1;

    /// <summary>An interactive app on this PC.</summary>
    public const int ForegroundRank = 2;

    /// <summary>An interactive request from a paired device.</summary>
    public const int BackgroundRank = 3;

    /// <summary>A batch job (from this PC or a device).</summary>
    public const int BatchRank = 4;

    /// <summary>
    /// After a negotiated load, the model stays for this long against callers of the same or a lower priority, even when
    /// its lease ended (generalises the old one-automatic-load-a-minute rule).
    /// </summary>
    public static readonly TimeSpan SwapCooldown = TimeSpan.FromSeconds(60);

    /// <summary>The rank of a caller: batch is always last; an interactive device ranks below an interactive local app.</summary>
    public static int RankOf(string? priority, bool remote) =>
        priority == PriorityValues.Batch ? BatchRank : remote ? BackgroundRank : ForegroundRank;

    /// <summary>
    /// True when a model a negotiation loaded for <paramref name="holderRank"/> at <paramref name="loadedAt"/> may not be
    /// evicted for <paramref name="requesterRank"/> now: inside the cooldown and the requester is not strictly higher. A
    /// null requester (the owner, or a load that is not a negotiation) is never held back.
    /// </summary>
    public static bool IsCooldownProtected(int holderRank, DateTimeOffset loadedAt, int? requesterRank, DateTimeOffset now, TimeSpan? cooldown = null)
    {
        if (requesterRank is not { } requester || requester <= OwnerRank)
        {
            return false;
        }

        if (now - loadedAt >= (cooldown ?? SwapCooldown))
        {
            return false;
        }

        return requester >= holderRank;
    }
}
