using System.Globalization;
using System.Text;
using System.Text.Json;
using Portal.AiHost.Core.Settings;

namespace Portal.AiHost.Core.Arena;

/// <summary>
/// Local-first storage for Arena votes, cached Elo ratings, and preferences under
/// <c>&lt;DataRoot&gt;\arena\</c>. Never stores prompt text, replies, or image bytes.
/// </summary>
public sealed class ArenaStore
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public ArenaStore(string dataRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        DataRoot = Path.GetFullPath(dataRoot);
        ArenaDirectory = Path.GetFullPath(Path.Combine(DataRoot, "arena"));
        VotesPath = Path.Combine(ArenaDirectory, "votes.jsonl");
        RatingsPath = Path.Combine(ArenaDirectory, "ratings.json");
        PreferencesPath = Path.Combine(ArenaDirectory, "preferences.json");
    }

    public string DataRoot { get; }
    public string ArenaDirectory { get; }
    public string VotesPath { get; }
    public string RatingsPath { get; }
    public string PreferencesPath { get; }

    /// <summary>Appends a single vote record as one NDJSON line (UTF-8, no BOM).</summary>
    public void AppendVote(ArenaVoteRecord vote)
    {
        ArgumentNullException.ThrowIfNull(vote);
        Directory.CreateDirectory(ArenaDirectory);
        var line = JsonSerializer.Serialize(vote, ArenaJsonContext.Default.ArenaVoteRecord);
        File.AppendAllText(VotesPath, line + "\n", Utf8NoBom);
    }

    /// <summary>Reads all valid vote records from <c>arena/votes.jsonl</c>.</summary>
    public IReadOnlyList<ArenaVoteRecord> ReadVotes()
    {
        if (!File.Exists(VotesPath))
        {
            return [];
        }

        var results = new List<ArenaVoteRecord>();
        foreach (var rawLine in File.ReadLines(VotesPath, Utf8NoBom))
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            try
            {
                var record = JsonSerializer.Deserialize(line, ArenaJsonContext.Default.ArenaVoteRecord);
                if (record is not null)
                {
                    results.Add(record);
                }
            }
            catch (JsonException)
            {
                // Skip truncated or corrupt trailing lines rather than losing prior votes.
            }
        }

        return results;
    }

    /// <summary>Recomputes ratings from <c>votes.jsonl</c> and persists <c>ratings.json</c> atomically.</summary>
    public ArenaRatingsSnapshot RebuildAndSaveRatings()
    {
        var snapshot = ArenaRatingEngine.Compute(ReadVotes());
        SaveRatings(snapshot);
        return snapshot;
    }

    /// <summary>Persists <c>arena/ratings.json</c> atomically.</summary>
    public void SaveRatings(ArenaRatingsSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(snapshot, ArenaJsonContext.Default.ArenaRatingsSnapshot);
        AtomicFile.WriteAllBytes(RatingsPath, bytes);
    }

    /// <summary>Loads cached ratings from <c>arena/ratings.json</c>, or computes them if absent.</summary>
    public ArenaRatingsSnapshot LoadRatings()
    {
        if (File.Exists(RatingsPath))
        {
            try
            {
                var bytes = File.ReadAllBytes(RatingsPath);
                var snapshot = JsonSerializer.Deserialize(bytes, ArenaJsonContext.Default.ArenaRatingsSnapshot);
                if (snapshot is not null && snapshot.SchemaVersion == 1)
                {
                    return snapshot;
                }
            }
            catch (JsonException)
            {
                // Fall through to deterministic rebuild from votes.jsonl.
            }
        }

        return ArenaRatingEngine.Compute(ReadVotes());
    }

    /// <summary>Persists <c>arena/preferences.json</c> atomically.</summary>
    public void SavePreferences(ArenaPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(preferences, ArenaJsonContext.Default.ArenaPreferences);
        AtomicFile.WriteAllBytes(PreferencesPath, bytes);
    }

    /// <summary>Loads <c>arena/preferences.json</c>, returning defaults if absent or invalid.</summary>
    public ArenaPreferences LoadPreferences()
    {
        if (!File.Exists(PreferencesPath))
        {
            return ArenaPreferences.Default();
        }

        try
        {
            var bytes = File.ReadAllBytes(PreferencesPath);
            var prefs = JsonSerializer.Deserialize(bytes, ArenaJsonContext.Default.ArenaPreferences);
            return prefs is { SchemaVersion: 1 } ? prefs : ArenaPreferences.Default();
        }
        catch (JsonException)
        {
            return ArenaPreferences.Default();
        }
    }

    /// <summary>
    /// Removes only <c>arena/votes.jsonl</c> and <c>arena/ratings.json</c> after verifying each
    /// resolved path is strictly inside <see cref="ArenaDirectory"/>.
    /// </summary>
    public int ClearHistory()
    {
        var removed = 0;
        foreach (var target in new[] { VotesPath, RatingsPath })
        {
            EnsureStrictlyInsideArenaDirectory(target);
            if (File.Exists(target))
            {
                File.Delete(target);
                removed++;
            }
        }

        return removed;
    }

    /// <summary>Verifies <paramref name="candidatePath"/> resolves strictly inside <see cref="ArenaDirectory"/>.</summary>
    public void EnsureStrictlyInsideArenaDirectory(string candidatePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(candidatePath);
        var full = Path.GetFullPath(candidatePath);
        var prefix = ArenaDirectory.EndsWith(Path.DirectorySeparatorChar)
            ? ArenaDirectory
            : ArenaDirectory + Path.DirectorySeparatorChar;

        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Path is outside the Arena data directory.");
        }
    }

    /// <summary>Serializes votes to JSON for user export.</summary>
    public static string ExportJson(IReadOnlyList<ArenaVoteRecord> votes)
    {
        ArgumentNullException.ThrowIfNull(votes);
        var list = votes as List<ArenaVoteRecord> ?? [.. votes];
        return JsonSerializer.Serialize(list, ArenaJsonContext.Default.ListArenaVoteRecord);
    }

    /// <summary>Serializes votes to RFC-4180 CSV for user export.</summary>
    public static string ExportCsv(IReadOnlyList<ArenaVoteRecord> votes)
    {
        ArgumentNullException.ThrowIfNull(votes);
        var sb = new StringBuilder();
        sb.AppendLine("vote_id,utc,modality,category,blind,left_model,left_source,left_ttft_ms,left_tok_s,right_model,right_source,right_ttft_ms,right_tok_s,outcome,reasons");

        foreach (var v in votes)
        {
            sb.Append(EscapeCsv(v.VoteId)).Append(',');
            sb.Append(EscapeCsv(v.Utc.ToString("O", CultureInfo.InvariantCulture))).Append(',');
            sb.Append(EscapeCsv(v.Modality.ToString())).Append(',');
            sb.Append(EscapeCsv(v.Category.ToString())).Append(',');
            sb.Append(v.Blind ? "true" : "false").Append(',');
            sb.Append(EscapeCsv(v.Left.ModelId)).Append(',');
            sb.Append(EscapeCsv(v.Left.Source.ToString())).Append(',');
            sb.Append(v.Left.TtftMs.ToString("0.##", CultureInfo.InvariantCulture)).Append(',');
            sb.Append(v.Left.TokensPerSecond.ToString("0.##", CultureInfo.InvariantCulture)).Append(',');
            sb.Append(EscapeCsv(v.Right.ModelId)).Append(',');
            sb.Append(EscapeCsv(v.Right.Source.ToString())).Append(',');
            sb.Append(v.Right.TtftMs.ToString("0.##", CultureInfo.InvariantCulture)).Append(',');
            sb.Append(v.Right.TokensPerSecond.ToString("0.##", CultureInfo.InvariantCulture)).Append(',');
            sb.Append(EscapeCsv(v.Outcome.ToString())).Append(',');
            sb.AppendLine(EscapeCsv(string.Join(';', v.Reasons)));
        }

        return sb.ToString();
    }

    private static string EscapeCsv(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var needsQuotes = value.IndexOfAny([',', '"', '\r', '\n']) >= 0;
        if (!needsQuotes)
        {
            return value;
        }

        return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }
}
