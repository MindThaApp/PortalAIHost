using System.Security.Cryptography;

namespace Portal.AiHost.Core.Arena;

/// <summary>Planned execution topology and blind-mode side/order assignment for an Arena round.</summary>
public sealed record ArenaExecutionPlan(
    ArenaExecutionMode Mode,
    ArenaTarget LeftAssigned,
    ArenaTarget RightAssigned,
    bool RunLeftFirst);

/// <summary>
/// Chooses parallel vs. sequential execution and performs cryptographic blind-mode
/// side and execution-order randomization.
/// </summary>
public static class ArenaScheduler
{
    public static ArenaExecutionPlan PlanExecution(
        ArenaTarget first,
        ArenaTarget second,
        bool bothLocalFitInMemory,
        bool blindMode,
        Func<int, int>? randomInt = null)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);

        var rng = randomInt ?? RandomNumberGenerator.GetInt32;

        var bothLocal = first.Source == ArenaBackendSource.Local &&
                        second.Source == ArenaBackendSource.Local;

        var mode = !bothLocal || bothLocalFitInMemory
            ? ArenaExecutionMode.Parallel
            : ArenaExecutionMode.Sequential;

        var left = first;
        var right = second;
        if (blindMode && rng(2) == 1)
        {
            left = second;
            right = first;
        }

        var runLeftFirst = mode == ArenaExecutionMode.Parallel || !blindMode || rng(2) == 0;

        return new ArenaExecutionPlan(
            Mode: mode,
            LeftAssigned: left,
            RightAssigned: right,
            RunLeftFirst: runLeftFirst);
    }
}
