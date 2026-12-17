namespace Portal.AiHost.Core.Arena;

/// <summary>
/// Deterministic Elo and win-rate calculator plus suggestion gating for Arena comparisons.
/// Replaying votes in UTC order always produces identical ratings.
/// </summary>
public static class ArenaRatingEngine
{
    public const double InitialElo = 1500.0;
    public const double KFactor = 32.0;
    public const int MinVotesForSuggestion = 5;
    public const double MinPreferenceRateForSuggestion = 0.65;
    public const double MaxBothBadRateForSuggestion = 0.30;

    /// <summary>Replays all votes in UTC timestamp order and computes overall and per-category ratings.</summary>
    public static ArenaRatingsSnapshot Compute(IEnumerable<ArenaVoteRecord> votes)
    {
        ArgumentNullException.ThrowIfNull(votes);

        var ordered = votes
            .OrderBy(v => v.Utc)
            .ThenBy(v => v.VoteId, StringComparer.Ordinal)
            .ToList();

        var overall = new Dictionary<string, Dictionary<string, MutableRating>>(StringComparer.OrdinalIgnoreCase);
        var byCategory = new Dictionary<string, Dictionary<string, MutableRating>>(StringComparer.OrdinalIgnoreCase);

        foreach (var vote in ordered)
        {
            var modalityKey = vote.Modality.ToString();
            var categoryKey = vote.Category.ToString();

            ApplyVote(GetBucket(overall, modalityKey), vote);
            ApplyVote(GetBucket(byCategory, categoryKey), vote);
        }

        return new ArenaRatingsSnapshot(
            SchemaVersion: 1,
            OverallByModality: FinalizeBuckets(overall),
            ByCategory: FinalizeBuckets(byCategory));
    }

    /// <summary>
    /// Evaluates whether the top-ranked model in <paramref name="category"/> qualifies for a
    /// "set as default?" suggestion banner. Never mutates any default model.
    /// </summary>
    public static ArenaDefaultSuggestion? EvaluateSuggestion(
        ArenaRatingsSnapshot ratings,
        ArenaCategory category,
        ArenaModality modality,
        string? currentDefaultModelId,
        IReadOnlyDictionary<string, string> availableModelsById,
        ArenaPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(ratings);
        ArgumentNullException.ThrowIfNull(availableModelsById);
        ArgumentNullException.ThrowIfNull(preferences);

        var categoryKey = category.ToString();
        if (!ratings.ByCategory.TryGetValue(categoryKey, out var ranked) || ranked.Count == 0)
        {
            return null;
        }

        var leader = ranked[0];
        if (leader.ValidComparisons < MinVotesForSuggestion)
        {
            return null;
        }

        if (leader.PreferenceRate < MinPreferenceRateForSuggestion)
        {
            return null;
        }

        if (leader.BothBadRate >= MaxBothBadRateForSuggestion)
        {
            return null;
        }

        if (!availableModelsById.TryGetValue(leader.ModelId, out var displayName))
        {
            return null;
        }

        if (!string.IsNullOrEmpty(currentDefaultModelId) &&
            string.Equals(currentDefaultModelId, leader.ModelId, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (preferences.IsDismissed(category, leader.ModelId))
        {
            return null;
        }

        return new ArenaDefaultSuggestion(
            Category: category,
            Modality: modality,
            ModelId: leader.ModelId,
            DisplayName: displayName,
            PreferencePercent: leader.RoundedPreferencePercent,
            ValidComparisons: leader.ValidComparisons);
    }

    private static Dictionary<string, MutableRating> GetBucket(
        Dictionary<string, Dictionary<string, MutableRating>> map,
        string key)
    {
        if (!map.TryGetValue(key, out var bucket))
        {
            bucket = new Dictionary<string, MutableRating>(StringComparer.OrdinalIgnoreCase);
            map[key] = bucket;
        }

        return bucket;
    }

    private static MutableRating GetOrCreate(Dictionary<string, MutableRating> bucket, string modelId)
    {
        if (!bucket.TryGetValue(modelId, out var rating))
        {
            rating = new MutableRating(modelId, InitialElo);
            bucket[modelId] = rating;
        }

        return rating;
    }

    private static void ApplyVote(Dictionary<string, MutableRating> bucket, ArenaVoteRecord vote)
    {
        var left = GetOrCreate(bucket, vote.Left.ModelId);
        var right = GetOrCreate(bucket, vote.Right.ModelId);

        if (vote.Outcome == ArenaOutcome.BothBad)
        {
            left.BothBad++;
            right.BothBad++;
            return;
        }

        var expectedLeft = 1.0 / (1.0 + Math.Pow(10.0, (right.Elo - left.Elo) / 400.0));
        var expectedRight = 1.0 - expectedLeft;

        double scoreLeft;
        double scoreRight;
        switch (vote.Outcome)
        {
            case ArenaOutcome.LeftBetter:
                scoreLeft = 1.0;
                scoreRight = 0.0;
                left.Wins++;
                right.Losses++;
                break;
            case ArenaOutcome.RightBetter:
                scoreLeft = 0.0;
                scoreRight = 1.0;
                left.Losses++;
                right.Wins++;
                break;
            case ArenaOutcome.Tie:
                scoreLeft = 0.5;
                scoreRight = 0.5;
                left.Ties++;
                right.Ties++;
                break;
            default:
                return;
        }

        left.Elo += KFactor * (scoreLeft - expectedLeft);
        right.Elo += KFactor * (scoreRight - expectedRight);
    }

    private static Dictionary<string, List<ArenaModelRating>> FinalizeBuckets(
        Dictionary<string, Dictionary<string, MutableRating>> map)
    {
        var result = new Dictionary<string, List<ArenaModelRating>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, bucket) in map)
        {
            var list = bucket.Values
                .Select(r => new ArenaModelRating(r.ModelId, r.Elo, r.Wins, r.Losses, r.Ties, r.BothBad))
                .OrderByDescending(r => r.Elo)
                .ThenByDescending(r => r.ValidComparisons)
                .ThenBy(r => r.ModelId, StringComparer.OrdinalIgnoreCase)
                .ToList();
            result[key] = list;
        }

        return result;
    }

    private sealed class MutableRating(string modelId, double elo)
    {
        public string ModelId { get; } = modelId;
        public double Elo { get; set; } = elo;
        public int Wins { get; set; }
        public int Losses { get; set; }
        public int Ties { get; set; }
        public int BothBad { get; set; }
    }
}
