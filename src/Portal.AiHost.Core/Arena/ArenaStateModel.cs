namespace Portal.AiHost.Core.Arena;

/// <summary>Explicit page states for the Arena comparison surface.</summary>
public enum ArenaPageState
{
    NoModels,
    SingleModelOnly,
    Ready,
    Running,
    PausedForGame,
    AwaitingVote,
    Voted,
    Cancelled,
    Error,
}

/// <summary>Inputs evaluated by <see cref="ArenaStateModel"/> to derive UI state.</summary>
public sealed record ArenaStateInput(
    int EligibleModelCount,
    ArenaTarget? LeftModel,
    ArenaTarget? RightModel,
    bool BlindMode,
    bool Revealed,
    bool IsRunning,
    bool IsPausedForGame,
    bool BothSidesSucceeded,
    bool IsCancelled,
    bool HasVoted,
    string? ErrorMessage,
    ArenaExecutionMode ExecutionMode,
    ArenaDefaultSuggestion? ActiveSuggestion);

/// <summary>
/// Derived UI state for the Arena surface. Every state has one honest status key,
/// one primary action key, and explicit enable/disable flags with reason tooltip keys.
/// </summary>
public sealed record ArenaStateSnapshot(
    ArenaPageState State,
    string StatusKey,
    string PrimaryActionKey,
    bool CanRun,
    string? RunDisabledReasonKey,
    bool CanStop,
    bool CanVote,
    string? VoteDisabledReasonKey,
    bool CanReveal,
    string LeftHeader,
    string RightHeader,
    bool ShowBackendBadges,
    bool ShowSequentialBadge,
    bool ShowSuggestionBanner);

/// <summary>
/// Pure, unit-tested state model for Arena (Principle 12: every control works in the state it is shown in).
/// Guarantees blind-mode identity masking until reveal or vote.
/// </summary>
public static class ArenaStateModel
{
    public const string BlindLeftLabel = "Model A";
    public const string BlindRightLabel = "Model B";

    public static ArenaStateSnapshot Evaluate(ArenaStateInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var state = ResolveState(input);
        var statusKey = ResolveStatusKey(state);
        var primaryActionKey = ResolvePrimaryActionKey(state);

        var hasTwoSelected = input.LeftModel is not null && input.RightModel is not null;
        var canRun = state is ArenaPageState.Ready or ArenaPageState.AwaitingVote or ArenaPageState.Voted or ArenaPageState.Cancelled or ArenaPageState.Error
                     && hasTwoSelected;

        string? runDisabledReasonKey = canRun
            ? null
            : state switch
            {
                ArenaPageState.NoModels => "ArenaStatusNoModels",
                ArenaPageState.SingleModelOnly => "ArenaStatusSingleModel",
                ArenaPageState.Running => "ArenaStatusRunning",
                ArenaPageState.PausedForGame => "ArenaStatusPausedForGame",
                _ => "ArenaRunDisabledSelectTwo",
            };

        var canStop = state == ArenaPageState.Running;
        var canVote = state == ArenaPageState.AwaitingVote;

        string? voteDisabledReasonKey = canVote
            ? null
            : state switch
            {
                ArenaPageState.Running => "ArenaVoteDisabledRunning",
                ArenaPageState.Voted => "ArenaVoteDisabledAlreadyVoted",
                ArenaPageState.Cancelled => "ArenaVoteDisabledCancelled",
                ArenaPageState.Error => "ArenaVoteDisabledError",
                _ => "ArenaVoteDisabledNotRun",
            };

        var isMasked = input.BlindMode && !input.Revealed && !input.HasVoted;
        var canReveal = isMasked && state is ArenaPageState.AwaitingVote or ArenaPageState.Cancelled or ArenaPageState.Error;

        var leftHeader = isMasked
            ? BlindLeftLabel
            : input.LeftModel?.DisplayName ?? BlindLeftLabel;

        var rightHeader = isMasked
            ? BlindRightLabel
            : input.RightModel?.DisplayName ?? BlindRightLabel;

        var showBackendBadges = !isMasked && hasTwoSelected;
        var showSequentialBadge = input.ExecutionMode == ArenaExecutionMode.Sequential && hasTwoSelected;
        var showSuggestionBanner = input.ActiveSuggestion is not null;

        return new ArenaStateSnapshot(
            State: state,
            StatusKey: statusKey,
            PrimaryActionKey: primaryActionKey,
            CanRun: canRun,
            RunDisabledReasonKey: runDisabledReasonKey,
            CanStop: canStop,
            CanVote: canVote,
            VoteDisabledReasonKey: voteDisabledReasonKey,
            CanReveal: canReveal,
            LeftHeader: leftHeader,
            RightHeader: rightHeader,
            ShowBackendBadges: showBackendBadges,
            ShowSequentialBadge: showSequentialBadge,
            ShowSuggestionBanner: showSuggestionBanner);
    }

    private static ArenaPageState ResolveState(ArenaStateInput input)
    {
        if (input.EligibleModelCount <= 0)
        {
            return ArenaPageState.NoModels;
        }

        if (input.EligibleModelCount == 1)
        {
            return ArenaPageState.SingleModelOnly;
        }

        if (input.IsPausedForGame)
        {
            return ArenaPageState.PausedForGame;
        }

        if (input.IsRunning)
        {
            return ArenaPageState.Running;
        }

        if (input.IsCancelled)
        {
            return ArenaPageState.Cancelled;
        }

        if (!string.IsNullOrWhiteSpace(input.ErrorMessage))
        {
            return ArenaPageState.Error;
        }

        if (input.HasVoted)
        {
            return ArenaPageState.Voted;
        }

        if (input.BothSidesSucceeded)
        {
            return ArenaPageState.AwaitingVote;
        }

        return ArenaPageState.Ready;
    }

    private static string ResolveStatusKey(ArenaPageState state) => state switch
    {
        ArenaPageState.NoModels => "ArenaStatusNoModels",
        ArenaPageState.SingleModelOnly => "ArenaStatusSingleModel",
        ArenaPageState.Ready => "ArenaStatusReady",
        ArenaPageState.Running => "ArenaStatusRunning",
        ArenaPageState.PausedForGame => "ArenaStatusPausedForGame",
        ArenaPageState.AwaitingVote => "ArenaStatusAwaitingVote",
        ArenaPageState.Voted => "ArenaStatusVoted",
        ArenaPageState.Cancelled => "ArenaStatusCancelled",
        ArenaPageState.Error => "ArenaStatusError",
        _ => "ArenaStatusReady",
    };

    private static string ResolvePrimaryActionKey(ArenaPageState state) => state switch
    {
        ArenaPageState.NoModels => "ArenaActionGetModels",
        ArenaPageState.SingleModelOnly => "ArenaActionAddSecondModel",
        ArenaPageState.Running => "ArenaActionStop",
        ArenaPageState.PausedForGame => "ArenaActionResumeWhenReady",
        ArenaPageState.AwaitingVote => "ArenaActionVote",
        _ => "ArenaActionCompare",
    };
}
