using Portal.AiHost.Core.Arena;
using Xunit;

namespace Portal.AiHost.Core.Tests.Arena;

public sealed class ArenaTests
{
    private static readonly ArenaTarget LocalModelA = new("qwen2.5-coder-7b", "Qwen 2.5 Coder 7B", ArenaBackendSource.Local);
    private static readonly ArenaTarget LocalModelB = new("llama-3.1-8b", "Llama 3.1 8B", ArenaBackendSource.Local);
    private static readonly ArenaTarget ExternalModel = new("ollama/mistral-7b", "Mistral 7B (Ollama)", ArenaBackendSource.External);

    private static ArenaVoteRecord MakeVote(
        string id,
        string leftId,
        string rightId,
        ArenaOutcome outcome,
        ArenaCategory category = ArenaCategory.Coding,
        ArenaModality modality = ArenaModality.Chat,
        bool blind = true,
        int minuteOffset = 0,
        params string[] reasons) =>
        new(
            SchemaVersion: 1,
            VoteId: id,
            Utc: new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero).AddMinutes(minuteOffset),
            Modality: modality,
            Category: category,
            Blind: blind,
            Left: new ArenaSideMetrics(leftId, ArenaBackendSource.Local, 520, 46.5, 2400, 4_000_000_000, 400_000_000),
            Right: new ArenaSideMetrics(rightId, ArenaBackendSource.Local, 680, 39.2, 2900, 4_500_000_000, 450_000_000),
            Outcome: outcome,
            Reasons: reasons);

    [Fact]
    public void Elo_FreshPair_LeftWin_ConservesRatingSumAndUsesK32()
    {
        var votes = new[]
        {
            MakeVote("v1", LocalModelA.ModelId, LocalModelB.ModelId, ArenaOutcome.LeftBetter),
        };

        var snapshot = ArenaRatingEngine.Compute(votes);
        var coding = snapshot.ByCategory[nameof(ArenaCategory.Coding)];

        var a = coding.Single(r => r.ModelId == LocalModelA.ModelId);
        var b = coding.Single(r => r.ModelId == LocalModelB.ModelId);

        Assert.Equal(1516.0, a.Elo, precision: 6);
        Assert.Equal(1484.0, b.Elo, precision: 6);
        Assert.Equal(3000.0, a.Elo + b.Elo, precision: 6);
        Assert.Equal(1, a.Wins);
        Assert.Equal(1, b.Losses);
        Assert.Equal(1.0, a.PreferenceRate, precision: 6);
        Assert.Equal(0.0, b.PreferenceRate, precision: 6);
    }

    [Fact]
    public void Elo_TieAndBothBad_HandleRatingsAndRatesAccurately()
    {
        var votes = new[]
        {
            MakeVote("v1", LocalModelA.ModelId, LocalModelB.ModelId, ArenaOutcome.Tie, minuteOffset: 0),
            MakeVote("v2", LocalModelA.ModelId, LocalModelB.ModelId, ArenaOutcome.BothBad, minuteOffset: 1),
        };

        var snapshot = ArenaRatingEngine.Compute(votes);
        var coding = snapshot.ByCategory[nameof(ArenaCategory.Coding)];

        var a = coding.Single(r => r.ModelId == LocalModelA.ModelId);
        var b = coding.Single(r => r.ModelId == LocalModelB.ModelId);

        Assert.Equal(1500.0, a.Elo, precision: 6);
        Assert.Equal(1500.0, b.Elo, precision: 6);
        Assert.Equal(1, a.Ties);
        Assert.Equal(1, a.BothBad);
        Assert.Equal(1, a.ValidComparisons);
        Assert.Equal(2, a.TotalComparisons);
        Assert.Equal(0.5, a.PreferenceRate, precision: 6);
        Assert.Equal(0.5, a.BothBadRate, precision: 6);
    }

    [Fact]
    public void Elo_CategoriesAreIsolated_WhileModalityAggregatesAll()
    {
        var votes = new[]
        {
            MakeVote("v1", LocalModelA.ModelId, LocalModelB.ModelId, ArenaOutcome.LeftBetter, ArenaCategory.Coding, minuteOffset: 0),
            MakeVote("v2", LocalModelA.ModelId, LocalModelB.ModelId, ArenaOutcome.RightBetter, ArenaCategory.Writing, minuteOffset: 1),
        };

        var snapshot = ArenaRatingEngine.Compute(votes);
        var codingA = snapshot.ByCategory[nameof(ArenaCategory.Coding)].Single(r => r.ModelId == LocalModelA.ModelId);
        var writingA = snapshot.ByCategory[nameof(ArenaCategory.Writing)].Single(r => r.ModelId == LocalModelA.ModelId);
        var chatA = snapshot.OverallByModality[nameof(ArenaModality.Chat)].Single(r => r.ModelId == LocalModelA.ModelId);

        Assert.Equal(1, codingA.Wins);
        Assert.Equal(0, codingA.Losses);
        Assert.Equal(0, writingA.Wins);
        Assert.Equal(1, writingA.Losses);
        Assert.Equal(1, chatA.Wins);
        Assert.Equal(1, chatA.Losses);
    }

    [Fact]
    public void Suggestion_RequiresAtLeastFiveValidComparisons()
    {
        var votes = Enumerable.Range(0, 4)
            .Select(i => MakeVote($"v{i}", LocalModelA.ModelId, LocalModelB.ModelId, ArenaOutcome.LeftBetter, minuteOffset: i))
            .ToList();

        var ratings = ArenaRatingEngine.Compute(votes);
        var available = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [LocalModelA.ModelId] = LocalModelA.DisplayName,
            [LocalModelB.ModelId] = LocalModelB.DisplayName,
        };

        var suggestion = ArenaRatingEngine.EvaluateSuggestion(
            ratings, ArenaCategory.Coding, ArenaModality.Chat, LocalModelB.ModelId, available, ArenaPreferences.Default());

        Assert.Null(suggestion);
    }

    [Fact]
    public void Suggestion_GatingChecksMarginBothBadDefaultAvailabilityAndDismissal()
    {
        var votes = Enumerable.Range(0, 5)
            .Select(i => MakeVote($"v{i}", LocalModelA.ModelId, LocalModelB.ModelId, ArenaOutcome.LeftBetter, minuteOffset: i))
            .ToList();

        var ratings = ArenaRatingEngine.Compute(votes);
        var available = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [LocalModelA.ModelId] = LocalModelA.DisplayName,
            [LocalModelB.ModelId] = LocalModelB.DisplayName,
        };

        // Already default -> no suggestion
        Assert.Null(ArenaRatingEngine.EvaluateSuggestion(
            ratings, ArenaCategory.Coding, ArenaModality.Chat, LocalModelA.ModelId, available, ArenaPreferences.Default()));

        // Unavailable model -> no suggestion
        Assert.Null(ArenaRatingEngine.EvaluateSuggestion(
            ratings, ArenaCategory.Coding, ArenaModality.Chat, LocalModelB.ModelId,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), ArenaPreferences.Default()));

        // Dismissed for (Coding, LocalModelA) -> no suggestion
        var dismissed = ArenaPreferences.Default();
        dismissed.DismissedSuggestions.Add(ArenaPreferences.DismissalKey(ArenaCategory.Coding, LocalModelA.ModelId));
        Assert.Null(ArenaRatingEngine.EvaluateSuggestion(
            ratings, ArenaCategory.Coding, ArenaModality.Chat, LocalModelB.ModelId, available, dismissed));

        // All conditions met -> returns suggestion
        var suggestion = ArenaRatingEngine.EvaluateSuggestion(
            ratings, ArenaCategory.Coding, ArenaModality.Chat, LocalModelB.ModelId, available, ArenaPreferences.Default());

        Assert.NotNull(suggestion);
        Assert.Equal(LocalModelA.ModelId, suggestion.ModelId);
        Assert.Equal(LocalModelA.DisplayName, suggestion.DisplayName);
        Assert.Equal(100, suggestion.PreferencePercent);
        Assert.Equal(5, suggestion.ValidComparisons);

        // High both-bad rate (>= 30%) -> suppresses suggestion
        var withBothBad = votes
            .Concat(Enumerable.Range(5, 3).Select(i => MakeVote($"v{i}", LocalModelA.ModelId, LocalModelB.ModelId, ArenaOutcome.BothBad, minuteOffset: i)))
            .ToList();
        var highBadRatings = ArenaRatingEngine.Compute(withBothBad);
        Assert.Null(ArenaRatingEngine.EvaluateSuggestion(
            highBadRatings, ArenaCategory.Coding, ArenaModality.Chat, LocalModelB.ModelId, available, ArenaPreferences.Default()));
    }

    [Fact]
    public void Scheduler_SelectsParallelOrSequentialAndRandomizesBlindMode()
    {
        // Local + External -> always Parallel
        var hybrid = ArenaScheduler.PlanExecution(LocalModelA, ExternalModel, bothLocalFitInMemory: false, blindMode: false);
        Assert.Equal(ArenaExecutionMode.Parallel, hybrid.Mode);

        // Local + Local fits -> Parallel
        var fits = ArenaScheduler.PlanExecution(LocalModelA, LocalModelB, bothLocalFitInMemory: true, blindMode: false);
        Assert.Equal(ArenaExecutionMode.Parallel, fits.Mode);

        // Local + Local does not fit -> Sequential
        var seq = ArenaScheduler.PlanExecution(LocalModelA, LocalModelB, bothLocalFitInMemory: false, blindMode: false);
        Assert.Equal(ArenaExecutionMode.Sequential, seq.Mode);

        // Blind mode deterministic RNG verifies both side swap and execution-order randomization
        var seqValues = new Queue<int>([1, 1]);
        var swapped = ArenaScheduler.PlanExecution(LocalModelA, LocalModelB, bothLocalFitInMemory: false, blindMode: true, _ => seqValues.Dequeue());
        Assert.Equal(LocalModelB.ModelId, swapped.LeftAssigned.ModelId);
        Assert.Equal(LocalModelA.ModelId, swapped.RightAssigned.ModelId);
        Assert.False(swapped.RunLeftFirst);

        var keepValues = new Queue<int>([0, 0]);
        var kept = ArenaScheduler.PlanExecution(LocalModelA, LocalModelB, bothLocalFitInMemory: false, blindMode: true, _ => keepValues.Dequeue());
        Assert.Equal(LocalModelA.ModelId, kept.LeftAssigned.ModelId);
        Assert.Equal(LocalModelB.ModelId, kept.RightAssigned.ModelId);
        Assert.True(kept.RunLeftFirst);
    }

    [Fact]
    public void Store_PersistsRebuildsExportsAndClearsSafelyInsideDataRoot()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "pah-arena-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ArenaStore(tempRoot);
            var vote = MakeVote("v1", LocalModelA.ModelId, LocalModelB.ModelId, ArenaOutcome.LeftBetter, reasons: ["faster", "more, \"accurate\""]);
            store.AppendVote(vote);

            var readBack = store.ReadVotes();
            Assert.Single(readBack);
            Assert.Equal("v1", readBack[0].VoteId);

            // Rebuild ratings deterministically
            var rebuilt = store.RebuildAndSaveRatings();
            var loaded = store.LoadRatings();
            Assert.Equal(rebuilt.ByCategory[nameof(ArenaCategory.Coding)][0].RoundedElo,
                         loaded.ByCategory[nameof(ArenaCategory.Coding)][0].RoundedElo);

            // Preferences round-trip
            var prefs = ArenaPreferences.Default() with { BlindMode = true };
            store.SavePreferences(prefs);
            Assert.True(store.LoadPreferences().BlindMode);

            // Export JSON & CSV
            var json = ArenaStore.ExportJson(readBack);
            Assert.Contains(LocalModelA.ModelId, json, StringComparison.Ordinal);
            var csv = ArenaStore.ExportCsv(readBack);
            Assert.Contains("\"faster;more, \"\"accurate\"\"\"", csv, StringComparison.Ordinal);

            // Path traversal guard rejects paths outside arena/
            Assert.Throws<InvalidOperationException>(() =>
                store.EnsureStrictlyInsideArenaDirectory(Path.Combine(tempRoot, "other.json")));

            // ClearHistory removes only votes.jsonl and ratings.json, leaving preferences.json intact
            var removed = store.ClearHistory();
            Assert.Equal(2, removed);
            Assert.False(File.Exists(store.VotesPath));
            Assert.False(File.Exists(store.RatingsPath));
            Assert.True(File.Exists(store.PreferencesPath));
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void StateModel_CoversEveryStateWithHonestDistinctStatusAndControls()
    {
        var states = new[]
        {
            ArenaStateModel.Evaluate(new ArenaStateInput(0, null, null, false, false, false, false, false, false, false, null, ArenaExecutionMode.Parallel, null)),
            ArenaStateModel.Evaluate(new ArenaStateInput(1, LocalModelA, null, false, false, false, false, false, false, false, null, ArenaExecutionMode.Parallel, null)),
            ArenaStateModel.Evaluate(new ArenaStateInput(2, LocalModelA, LocalModelB, false, false, false, false, false, false, false, null, ArenaExecutionMode.Parallel, null)),
            ArenaStateModel.Evaluate(new ArenaStateInput(2, LocalModelA, LocalModelB, true, false, true, false, false, false, false, null, ArenaExecutionMode.Sequential, null)),
            ArenaStateModel.Evaluate(new ArenaStateInput(2, LocalModelA, LocalModelB, false, false, false, true, false, false, false, null, ArenaExecutionMode.Parallel, null)),
            ArenaStateModel.Evaluate(new ArenaStateInput(2, LocalModelA, LocalModelB, true, false, false, false, true, false, false, null, ArenaExecutionMode.Parallel, null)),
            ArenaStateModel.Evaluate(new ArenaStateInput(2, LocalModelA, LocalModelB, true, true, false, false, true, false, true, null, ArenaExecutionMode.Parallel, null)),
            ArenaStateModel.Evaluate(new ArenaStateInput(2, LocalModelA, LocalModelB, false, false, false, false, false, true, false, null, ArenaExecutionMode.Parallel, null)),
            ArenaStateModel.Evaluate(new ArenaStateInput(2, LocalModelA, LocalModelB, false, false, false, false, false, false, false, "Engine error", ArenaExecutionMode.Parallel, null)),
        };

        // Every state has a distinct honest status key
        var uniqueStatusKeys = states.Select(s => s.StatusKey).Distinct(StringComparer.Ordinal).Count();
        Assert.Equal(states.Length, uniqueStatusKeys);

        // Blind mode masks identities until reveal or vote
        var awaitingVoteBlind = states[5];
        Assert.Equal(ArenaPageState.AwaitingVote, awaitingVoteBlind.State);
        Assert.Equal(ArenaStateModel.BlindLeftLabel, awaitingVoteBlind.LeftHeader);
        Assert.Equal(ArenaStateModel.BlindRightLabel, awaitingVoteBlind.RightHeader);
        Assert.False(awaitingVoteBlind.ShowBackendBadges);
        Assert.True(awaitingVoteBlind.CanVote);
        Assert.True(awaitingVoteBlind.CanReveal);

        // After voting, identities are revealed and voting is disabled with reason
        var voted = states[6];
        Assert.Equal(ArenaPageState.Voted, voted.State);
        Assert.Equal(LocalModelA.DisplayName, voted.LeftHeader);
        Assert.Equal(LocalModelB.DisplayName, voted.RightHeader);
        Assert.True(voted.ShowBackendBadges);
        Assert.False(voted.CanVote);
        Assert.Equal("ArenaVoteDisabledAlreadyVoted", voted.VoteDisabledReasonKey);
    }
}
