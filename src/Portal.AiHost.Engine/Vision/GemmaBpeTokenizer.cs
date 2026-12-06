using System.Text.Json;

namespace Portal.AiHost.Engine.Vision;

/// <summary>
/// The text tokenizer of SigLIP 2: the byte-fallback BPE of a <c>tokenizer.json</c> in the Hugging Face "tokenizers" format
/// (the Gemma vocabulary of 256 000 pieces), written here without Python or SentencePiece. It reads only the parts it
/// knows and refuses a file that asks for anything else (another normaliser, another model type), so a wrong file fails
/// loudly instead of giving wrong ids. How a text becomes ids:
/// <list type="number">
/// <item>Added tokens (such as <c>&lt;eos&gt;</c> or <c>&lt;table&gt;</c>) found in the raw text become their ids; the longest wins.</item>
/// <item>The text between them gets every space replaced by U+2581 (the "lower one eighth block"), with no space added in front.</item>
/// <item>Each such stretch is one BPE word: every character is one symbol (a character that is not in the vocabulary
/// becomes its UTF-8 bytes as the pieces <c>&lt;0xXX&gt;</c>, or the unknown piece when a byte piece is missing), and the
/// adjacent pair of the lowest merge rank is merged again and again, leftmost first.</item>
/// <item><c>&lt;eos&gt;</c> ends the list. The list is cut to the length asked for (keeping room for <c>&lt;eos&gt;</c>) and padded
/// with the pad id.</item>
/// </list>
/// This class does not change case: SigLIP 2 was trained on lower-case text, and the caller lower-cases it.
/// Immutable after loading; safe for concurrent use.
/// </summary>
public sealed class GemmaBpeTokenizer
{
    private readonly Dictionary<string, int> _vocab;
    private readonly Dictionary<long, int> _rank;       // (left id << 32 | right id) -> merge rank.
    private readonly int[] _mergedId;                   // merge rank -> id of the merged piece.
    private readonly Dictionary<char, string[]> _addedByFirst; // Added token texts by first character, longest first.
    private readonly Dictionary<string, int> _added;
    private readonly int[] _byteIds;                    // <0x00>..<0xFF> -> id, or -1.

    private GemmaBpeTokenizer(Dictionary<string, int> vocab, Dictionary<long, int> rank, int[] mergedId, Dictionary<string, int> added,
        int padId, int eosId, int unkId)
    {
        _vocab = vocab;
        _rank = rank;
        _mergedId = mergedId;
        _added = added;
        PadId = padId;
        EosId = eosId;
        UnkId = unkId;
        _addedByFirst = added.Keys.Where(k => k.Length > 0).GroupBy(k => k[0])
            .ToDictionary(g => g.Key, g => g.OrderByDescending(k => k.Length).ThenBy(k => k, StringComparer.Ordinal).ToArray());
        _byteIds = new int[256];
        for (var b = 0; b < 256; b++)
        {
            _byteIds[b] = vocab.TryGetValue(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"<0x{b:X2}>"), out var id) ? id : -1;
        }
    }

    public int PadId { get; }
    public int EosId { get; }
    public int UnkId { get; }

    /// <summary>Number of pieces in the vocabulary.</summary>
    public int VocabSize => _vocab.Count;

    /// <summary>Reads a <c>tokenizer.json</c>. Throws <see cref="InvalidDataException"/> for a file this class does not understand.</summary>
    public static GemmaBpeTokenizer Load(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        return Parse(File.ReadAllBytes(path));
    }

    /// <summary>Builds a tokenizer from a vocabulary and merges (for tests): merges are (left, right) in rank order.</summary>
    public static GemmaBpeTokenizer FromVocabulary(IReadOnlyDictionary<string, int> vocab, IReadOnlyList<(string Left, string Right)> merges,
        IReadOnlyDictionary<string, int>? addedTokens, int padId, int eosId, int unkId)
    {
        ArgumentNullException.ThrowIfNull(vocab);
        ArgumentNullException.ThrowIfNull(merges);
        var v = new Dictionary<string, int>(vocab, StringComparer.Ordinal);
        var added = new Dictionary<string, int>(addedTokens ?? new Dictionary<string, int>(), StringComparer.Ordinal);
        foreach (var (k, id) in added)
        {
            v[k] = id;
        }

        var (rank, merged) = BuildMerges(v, merges.Select(m => (m.Left, m.Right)));
        return new GemmaBpeTokenizer(v, rank, merged, added, padId, eosId, unkId);
    }

    private static (Dictionary<long, int> Rank, int[] Merged) BuildMerges(Dictionary<string, int> vocab, IEnumerable<(string Left, string Right)> merges)
    {
        var rank = new Dictionary<long, int>();
        var merged = new List<int>();
        foreach (var (l, r) in merges)
        {
            // A merge whose parts or result are not pieces cannot happen in a sound file; it is skipped, not guessed.
            if (vocab.TryGetValue(l, out var li) && vocab.TryGetValue(r, out var ri) && vocab.TryGetValue(l + r, out var mi))
            {
                rank.TryAdd(Key(li, ri), merged.Count);
                merged.Add(mi);
            }
        }

        return (rank, [.. merged]);
    }

    private static long Key(int left, int right) => ((long)left << 32) | (uint)right;

    private static GemmaBpeTokenizer Parse(byte[] json)
    {
        var vocab = new Dictionary<string, int>(262_144, StringComparer.Ordinal);
        var mergeText = new List<(string, string)>(600_000);
        var added = new Dictionary<string, int>(StringComparer.Ordinal);
        string? normaliserOk = null, postOk = null, modelType = null;
        var byteFallback = false;

        var r = new Utf8JsonReader(json, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 64 });
        try
        {
            Expect(ref r, JsonTokenType.StartObject);
            while (r.Read() && r.TokenType == JsonTokenType.PropertyName)
            {
                var name = r.GetString();
                switch (name)
                {
                    case "added_tokens":
                        Expect(ref r, JsonTokenType.StartArray);
                        while (r.Read() && r.TokenType == JsonTokenType.StartObject)
                        {
                            using var d = JsonDocument.ParseValue(ref r);
                            var content = d.RootElement.GetProperty("content").GetString()!;
                            var id = d.RootElement.GetProperty("id").GetInt32();
                            added[content] = id;
                        }

                        break;
                    case "normalizer":
                        r.Read();
                        using (var d = JsonDocument.ParseValue(ref r))
                        {
                            var n = d.RootElement;
                            normaliserOk = n.ValueKind == JsonValueKind.Object && n.GetProperty("type").GetString() == "Replace"
                                && n.GetProperty("pattern").GetProperty("String").GetString() == " " && n.GetProperty("content").GetString() == "▁"
                                ? "ok" : null;
                        }

                        break;
                    case "post_processor":
                        r.Read();
                        using (var d = JsonDocument.ParseValue(ref r))
                        {
                            postOk = IsEosTemplate(d.RootElement) ? "ok" : null;
                        }

                        break;
                    case "model":
                        Expect(ref r, JsonTokenType.StartObject);
                        while (r.Read() && r.TokenType == JsonTokenType.PropertyName)
                        {
                            var key = r.GetString();
                            switch (key)
                            {
                                case "type":
                                    r.Read();
                                    modelType = r.GetString();
                                    break;
                                case "byte_fallback":
                                    r.Read();
                                    byteFallback = r.TokenType == JsonTokenType.True;
                                    break;
                                case "vocab":
                                    Expect(ref r, JsonTokenType.StartObject);
                                    while (r.Read() && r.TokenType == JsonTokenType.PropertyName)
                                    {
                                        var piece = r.GetString()!;
                                        r.Read();
                                        vocab[piece] = r.GetInt32();
                                    }

                                    break;
                                case "merges":
                                    Expect(ref r, JsonTokenType.StartArray);
                                    while (r.Read() && r.TokenType == JsonTokenType.StartArray)
                                    {
                                        r.Read();
                                        var left = r.GetString()!;
                                        r.Read();
                                        var right = r.GetString()!;
                                        r.Read(); // End of the pair.
                                        mergeText.Add((left, right));
                                    }

                                    break;
                                default:
                                    r.Read();
                                    r.Skip();
                                    break;
                            }
                        }

                        break;
                    default:
                        r.Read();
                        r.Skip();
                        break;
                }
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            throw new InvalidDataException("The tokenizer file is not the expected format.", e);
        }

        if (modelType != "BPE" || !byteFallback || normaliserOk is null || postOk is null || vocab.Count == 0 || mergeText.Count == 0)
        {
            throw new InvalidDataException("The tokenizer file is not a byte-fallback BPE tokenizer with the space-to-U+2581 normaliser and an end token.");
        }

        foreach (var (k, id) in added)
        {
            vocab[k] = id;
        }

        int Special(string t) => added.TryGetValue(t, out var id) ? id : throw new InvalidDataException("The tokenizer file lacks the " + t + " token.");
        var (rank, merged) = BuildMerges(vocab, mergeText);
        return new GemmaBpeTokenizer(vocab, rank, merged, added, Special("<pad>"), Special("<eos>"), Special("<unk>"));
    }

    private static bool IsEosTemplate(JsonElement p)
    {
        // TemplateProcessing with "single": [ {Sequence A}, {SpecialToken <eos>} ].
        if (p.ValueKind != JsonValueKind.Object || p.GetProperty("type").GetString() != "TemplateProcessing")
        {
            return false;
        }

        var single = p.GetProperty("single");
        return single.GetArrayLength() == 2
            && single[0].TryGetProperty("Sequence", out _)
            && single[1].TryGetProperty("SpecialToken", out var st) && st.GetProperty("id").GetString() == "<eos>";
    }

    private static void Expect(ref Utf8JsonReader r, JsonTokenType type)
    {
        if (!r.Read() || r.TokenType != type)
        {
            throw new InvalidDataException("The tokenizer file is not the expected format.");
        }
    }

    /// <summary>
    /// Token ids of <paramref name="text"/>, exactly <paramref name="length"/> of them: the pieces (cut so that the end
    /// token fits), the end token, then padding.
    /// </summary>
    public int[] Encode(string text, int length)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (length < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(length));
        }

        var ids = new List<int>();
        foreach (var (isAdded, segment, addedId) in SplitAdded(text))
        {
            if (isAdded)
            {
                ids.Add(addedId);
            }
            else if (segment.Length > 0)
            {
                EncodeWord(segment.Replace(' ', '▁'), ids);
            }

            if (ids.Count >= length)
            {
                break; // More than fits: nothing after this can matter.
            }
        }

        var o = new int[length];
        Array.Fill(o, PadId);
        var n = Math.Min(ids.Count, length - 1);
        for (var i = 0; i < n; i++)
        {
            o[i] = ids[i];
        }

        o[n] = EosId;
        return o;
    }

    /// <summary>The pieces of text with no added-token handling, no end token and no padding (for tests).</summary>
    public int[] EncodePieces(string normalised)
    {
        var ids = new List<int>();
        EncodeWord(normalised, ids);
        return [.. ids];
    }

    private IEnumerable<(bool IsAdded, string Segment, int Id)> SplitAdded(string text)
    {
        var start = 0;
        var i = 0;
        while (i < text.Length)
        {
            if (_addedByFirst.TryGetValue(text[i], out var candidates))
            {
                string? hit = null;
                foreach (var c in candidates)
                {
                    if (string.CompareOrdinal(text, i, c, 0, c.Length) == 0)
                    {
                        hit = c;
                        break;
                    }
                }

                if (hit is not null)
                {
                    if (i > start)
                    {
                        yield return (false, text[start..i], 0);
                    }

                    yield return (true, hit, _added[hit]);
                    i += hit.Length;
                    start = i;
                    continue;
                }
            }

            i++;
        }

        if (start < text.Length)
        {
            yield return (false, text[start..], 0);
        }
    }

    private void EncodeWord(string word, List<int> output)
    {
        // Symbols as a doubly linked list over arrays; a merge removes the right symbol.
        var sym = new List<int>(word.Length);
        var unkPending = false;
        var utf8 = new byte[4];
        foreach (var rune in word.EnumerateRunes())
        {
            var s = rune.ToString();
            if (_vocab.TryGetValue(s, out var id))
            {
                sym.Add(id);
                unkPending = false;
                continue;
            }

            var n = rune.EncodeToUtf8(utf8);
            var allBytes = true;
            for (var b = 0; b < n; b++)
            {
                if (_byteIds[utf8[b]] < 0)
                {
                    allBytes = false;
                    break;
                }
            }

            if (allBytes)
            {
                for (var b = 0; b < n; b++)
                {
                    sym.Add(_byteIds[utf8[b]]);
                }

                unkPending = false;
            }
            else if (!unkPending)
            {
                sym.Add(UnkId); // Runs of unknown characters become one unknown piece.
                unkPending = true;
            }
        }

        var count = sym.Count;
        if (count == 0)
        {
            return;
        }

        var ids = sym.ToArray();
        var prev = new int[count];
        var next = new int[count];
        for (var i = 0; i < count; i++)
        {
            prev[i] = i - 1;
            next[i] = i + 1 < count ? i + 1 : -1;
        }

        var queue = new PriorityQueue<(int Pos, int Left, int Right), (int Rank, int Pos)>();
        void Push(int pos)
        {
            var nx = next[pos];
            if (nx >= 0 && _rank.TryGetValue(Key(ids[pos], ids[nx]), out var rk))
            {
                queue.Enqueue((pos, ids[pos], ids[nx]), (rk, pos));
            }
        }

        for (var i = 0; i + 1 < count; i++)
        {
            Push(i);
        }

        var alive = new bool[count];
        Array.Fill(alive, true);
        while (queue.TryDequeue(out var top, out var pri))
        {
            var pos = top.Pos;
            var nx = next[pos];
            // The entry is stale when either symbol changed since it was queued.
            if (!alive[pos] || nx < 0 || ids[pos] != top.Left || ids[nx] != top.Right)
            {
                continue;
            }

            ids[pos] = _mergedId[pri.Rank];
            alive[nx] = false;
            next[pos] = next[nx];
            if (next[nx] >= 0)
            {
                prev[next[nx]] = pos;
            }

            Push(pos);
            if (prev[pos] >= 0)
            {
                Push(prev[pos]);
            }
        }

        for (var i = 0; i >= 0; i = next[i])
        {
            output.Add(ids[i]);
        }
    }

    /// <summary>The text of an id (for tests and messages): the piece with U+2581 shown as a space; byte pieces as they are.</summary>
    public string? PieceOf(int id)
    {
        foreach (var (k, v) in _vocab)
        {
            if (v == id)
            {
                return k.Replace('▁', ' ');
            }
        }

        return null;
    }

    /// <summary>The id of a piece, or null.</summary>
    public int? IdOf(string piece) => _vocab.TryGetValue(piece, out var id) ? id : null;
}
