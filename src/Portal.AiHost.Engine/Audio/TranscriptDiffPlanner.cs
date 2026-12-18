using System.Globalization;

namespace Portal.AiHost.Engine;

/// <summary>A single word in a transcript together with its start and end timestamps in seconds.</summary>
public sealed record TimedWord(string Text, double StartSeconds, double EndSeconds);

/// <summary>The kind of edit between an original timed transcript and an edited transcript.</summary>
public enum TranscriptEditKind
{
    Insert,
    Delete,
    Replace,
}

/// <summary>
/// One contiguous edit span derived from diffing an original timed transcript against edited text.
/// For <see cref="TranscriptEditKind.Insert"/>, <see cref="StartSeconds"/> equals <see cref="EndSeconds"/>
/// and <see cref="OriginalWords"/> is empty.
/// For <see cref="TranscriptEditKind.Delete"/>, <see cref="EditedWords"/> is empty.
/// </summary>
public sealed record TranscriptEditSpan(
    TranscriptEditKind Kind,
    double StartSeconds,
    double EndSeconds,
    IReadOnlyList<TimedWord> OriginalWords,
    IReadOnlyList<string> EditedWords,
    int OriginalStartIndex,
    int OriginalEndIndex);

/// <summary>The ordered list of edit spans between an original transcript and an edited transcript.</summary>
public sealed record TranscriptDiffPlan(IReadOnlyList<TranscriptEditSpan> Spans, bool HasChanges);

/// <summary>
/// Pure-logic word-level diff planner that maps edits between a timed transcript and revised text
/// onto timestamped insert, delete, and replace spans.
/// </summary>
public static class TranscriptDiffPlanner
{
    /// <summary>Splits transcript text into whitespace-delimited tokens.</summary>
    public static IReadOnlyList<string> Tokenize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>
    /// Normalizes a word token for diff matching by trimming outer punctuation and lowercasing
    /// with invariant culture. Pure-punctuation tokens retain their trimmed form.
    /// </summary>
    public static string NormalizeWord(string word)
    {
        ArgumentNullException.ThrowIfNull(word);
        var trimmed = word.Trim();
        if (trimmed.Length == 0)
        {
            return string.Empty;
        }

        var start = 0;
        var end = trimmed.Length - 1;
        while (start <= end && char.IsPunctuation(trimmed[start]))
        {
            start++;
        }

        while (end >= start && char.IsPunctuation(trimmed[end]))
        {
            end--;
        }

        var core = start <= end ? trimmed[start..(end + 1)] : trimmed;
        return core.ToLowerInvariant();
    }

    /// <summary>Plans timestamped edit spans between <paramref name="originalWords"/> and <paramref name="editedText"/>.</summary>
    public static TranscriptDiffPlan Plan(
        IReadOnlyList<TimedWord> originalWords,
        string editedText,
        double? totalDurationSeconds = null)
    {
        ArgumentNullException.ThrowIfNull(editedText);
        return Plan(originalWords, Tokenize(editedText), totalDurationSeconds);
    }

    /// <summary>Plans timestamped edit spans between <paramref name="originalWords"/> and <paramref name="editedWords"/>.</summary>
    public static TranscriptDiffPlan Plan(
        IReadOnlyList<TimedWord> originalWords,
        IReadOnlyList<string> editedWords,
        double? totalDurationSeconds = null)
    {
        ArgumentNullException.ThrowIfNull(originalWords);
        ArgumentNullException.ThrowIfNull(editedWords);

        for (var i = 0; i < originalWords.Count; i++)
        {
            var w = originalWords[i];
            if (!double.IsFinite(w.StartSeconds) || !double.IsFinite(w.EndSeconds) || w.StartSeconds < 0 || w.EndSeconds < w.StartSeconds)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(originalWords),
                    $"Word at index {i.ToString(CultureInfo.InvariantCulture)} has invalid timestamps.");
            }
        }

        if (totalDurationSeconds is { } total && (!double.IsFinite(total) || total < 0))
        {
            throw new ArgumentOutOfRangeException(nameof(totalDurationSeconds), "Total duration must be finite and non-negative.");
        }

        var n = originalWords.Count;
        var m = editedWords.Count;

        var origNorm = new string[n];
        for (var i = 0; i < n; i++)
        {
            origNorm[i] = NormalizeWord(originalWords[i].Text);
        }

        var editNorm = new string[m];
        for (var j = 0; j < m; j++)
        {
            editNorm[j] = NormalizeWord(editedWords[j]);
        }

        // Longest Common Subsequence table (suffix DP so forward walk is deterministic).
        var lcs = new int[n + 1, m + 1];
        for (var i = n - 1; i >= 0; i--)
        {
            for (var j = m - 1; j >= 0; j--)
            {
                if (string.Equals(origNorm[i], editNorm[j], StringComparison.Ordinal))
                {
                    lcs[i, j] = lcs[i + 1, j + 1] + 1;
                }
                else
                {
                    lcs[i, j] = Math.Max(lcs[i + 1, j], lcs[i, j + 1]);
                }
            }
        }

        var matches = new List<(int OrigIndex, int EditIndex)>();
        var oi = 0;
        var ej = 0;
        while (oi < n && ej < m)
        {
            if (string.Equals(origNorm[oi], editNorm[ej], StringComparison.Ordinal))
            {
                matches.Add((oi, ej));
                oi++;
                ej++;
            }
            else if (lcs[oi + 1, ej] >= lcs[oi, ej + 1])
            {
                oi++;
            }
            else
            {
                ej++;
            }
        }

        // Sentinel match at the end closes any trailing edit hunk.
        matches.Add((n, m));

        var spans = new List<TranscriptEditSpan>();
        var prevOrig = 0;
        var prevEdit = 0;

        foreach (var (matchOrig, matchEdit) in matches)
        {
            var origCount = matchOrig - prevOrig;
            var editCount = matchEdit - prevEdit;

            if (origCount > 0 || editCount > 0)
            {
                var origSlice = origCount > 0 ? SliceOriginal(originalWords, prevOrig, matchOrig) : [];
                var editSlice = editCount > 0 ? SliceEdited(editedWords, prevEdit, matchEdit) : [];

                if (origCount == 0)
                {
                    var point = InsertionTimestamp(originalWords, prevOrig, totalDurationSeconds);
                    spans.Add(new TranscriptEditSpan(
                        TranscriptEditKind.Insert,
                        point,
                        point,
                        origSlice,
                        editSlice,
                        prevOrig,
                        matchOrig));
                }
                else
                {
                    var start = originalWords[prevOrig].StartSeconds;
                    var end = originalWords[matchOrig - 1].EndSeconds;
                    if (end < start)
                    {
                        end = start;
                    }

                    var kind = editCount == 0 ? TranscriptEditKind.Delete : TranscriptEditKind.Replace;
                    spans.Add(new TranscriptEditSpan(
                        kind,
                        start,
                        end,
                        origSlice,
                        editSlice,
                        prevOrig,
                        matchOrig));
                }
            }

            prevOrig = matchOrig + 1;
            prevEdit = matchEdit + 1;
        }

        return new TranscriptDiffPlan(spans, spans.Count > 0);
    }

    private static List<TimedWord> SliceOriginal(IReadOnlyList<TimedWord> words, int start, int end)
    {
        var list = new List<TimedWord>(end - start);
        for (var i = start; i < end; i++)
        {
            list.Add(words[i]);
        }

        return list;
    }

    private static List<string> SliceEdited(IReadOnlyList<string> words, int start, int end)
    {
        var list = new List<string>(end - start);
        for (var i = start; i < end; i++)
        {
            list.Add(words[i]);
        }

        return list;
    }

    private static double InsertionTimestamp(IReadOnlyList<TimedWord> originalWords, int insertBeforeIndex, double? totalDurationSeconds)
    {
        if (originalWords.Count == 0)
        {
            return 0;
        }

        if (insertBeforeIndex <= 0)
        {
            return originalWords[0].StartSeconds;
        }

        if (insertBeforeIndex >= originalWords.Count)
        {
            var lastEnd = originalWords[^1].EndSeconds;
            return totalDurationSeconds is { } total && total < lastEnd ? total : lastEnd;
        }

        var prevEnd = originalWords[insertBeforeIndex - 1].EndSeconds;
        var nextStart = originalWords[insertBeforeIndex].StartSeconds;
        return nextStart >= prevEnd ? (prevEnd + nextStart) / 2.0 : prevEnd;
    }
}
