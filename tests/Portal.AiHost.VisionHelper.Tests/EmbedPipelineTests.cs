using System.Text.RegularExpressions;
using Portal.AiHost.Engine.Vision;

namespace Portal.AiHost.VisionHelper.Tests;

/// <summary>
/// The picture preprocessing of SigLIP (checked byte for byte against Pillow) and the BPE tokenizer (checked on a small
/// vocabulary, and on the real tokenizer.json against a naive reference implementation when the file is at hand).
/// </summary>
public sealed class EmbedPipelineTests
{
    /// <summary>The test picture the Pillow references were made from: byte (x*37 + y*91 + c*53 + ((x*y) mod 7)*11) mod 256.</summary>
    private static RgbImage Pattern(int w, int h)
    {
        var img = RgbImage.Create(w, h);
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                for (var c = 0; c < 3; c++)
                {
                    img.Rgb[(y * w + x) * 3 + c] = (byte)((x * 37 + y * 91 + c * 53 + (x * y) % 7 * 11) % 256);
                }
            }
        }

        return img;
    }

    /// <summary>Pillow's <c>Image.resize((w, h), Image.BILINEAR)</c> of <see cref="Pattern"/>, as base64 of the RGB bytes.</summary>
    private static readonly (string Name, string Expected)[] PillowReferences =
    [
        ("7x5->4x3", "PXKhfpSQfJKqnoZ9lY1ygYp0enabj1+Ua6CKjsM3alFna2yh"),
        ("3x2->5x4", "ADVqD0R5JVqPO3ClSn+0F0yBJ1yRP3SpVouaZpuQRHmuVovAcqfcjcKDn9RJW5DFbqPYi8D1qN14u/Al"),
        ("37x23->8x8", "e4iMf4COgYSGg4qGhYWDh4t+iZB3gYd7eZVoe491foZxf5FwgYt1g4txhoZ0g3x7hpBng4dyintqinlwiXZ4indvin53gXl3d3OAgXN/gG94f3J/h3FwgXRvgXhzhnVza4l+eIKFcIqHb4yBd4iCdZB7dZF6fouDeoOIgYiLe4aSfIqIfoCMf4SIgYqFhIKEc5FrdZFyeIpxeZdqe5Jyfoltf5JwgYZ5f4pqgIBzhIJyhY1qhoZyintqinRxinJ6"),
        ("40x30->10x10", "eYmLf32PgoiEgYKLh4l9hImJiYl6iZB3hYl6gJN9eJpofYl0e5Vrf4h5gIxrgZJ3hYlxhId1hn94fnFuhZBqg35wjIdog3B6kXBqiHl8h29win54gnR3lnNpdnSDgHOAeXZ7hXF9fnh5hndrgXhtgn5vhnlwhH9wZ4d9eIWQbYyHcIaIb5CRboqCdpCFbpGAfJGMcIqAfYaAfoaJf4eJfo6Ff4CGgoWCgn6Hhox+hn95ho9/c5dneYtoeZNmeZdvf45gep9yg4Zmf45vhYhxgpBreXl0fHCCf3p4fnWFhXprgHx6h2hwhXF4iGZ2jHdybXl8eW6PcH2HfXKNdX6Nfnp+fHt9fIJ+hXp4e41lZn9/dYCKbISJeoGJcYmSeYSJcIyWZ4mNcoyWa42E"),
    ];

    [Theory]
    [InlineData("7x5->4x3")]
    [InlineData("3x2->5x4")]
    [InlineData("37x23->8x8")]
    [InlineData("40x30->10x10")]
    public void The_bilinear_resize_equals_pillows_byte_for_byte(string name)
    {
        var expected = PillowReferences.Single(r => r.Name == name).Expected;
        var m = Regex.Match(name, @"^(\d+)x(\d+)->(\d+)x(\d+)$");
        var (w, h, ow, oh) = (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value), int.Parse(m.Groups[4].Value));
        var got = SigLipPreprocess.ResizeBilinear(Pattern(w, h), ow, oh);
        Assert.Equal((ow, oh), (got.Width, got.Height));
        Assert.Equal(Convert.FromBase64String(expected), got.Rgb);
    }

    [Fact]
    public void An_unchanged_size_is_not_resampled_and_a_flat_picture_stays_flat()
    {
        var img = Pattern(5, 5);
        Assert.Same(img, SigLipPreprocess.ResizeBilinear(img, 5, 5));
        var flat = RgbImage.Create(1920, 1080);
        Array.Fill(flat.Rgb, (byte)200);
        var small = SigLipPreprocess.ResizeBilinear(flat, 224, 224);
        Assert.All(small.Rgb, b => Assert.Equal(200, b));
    }

    [Fact]
    public void The_model_input_is_planar_and_runs_from_minus_one_to_one()
    {
        var img = RgbImage.Create(2, 2);
        for (var i = 0; i < 4; i++)
        {
            img.Rgb[i * 3] = 255; // The red plane is white.
            img.Rgb[i * 3 + 1] = 0; // The green plane is black.
            img.Rgb[i * 3 + 2] = 51; // Blue 0.2 becomes -0.6.
        }

        var input = SigLipPreprocess.ToInput(img, 2);
        Assert.Equal(12, input.Length);
        Assert.All(input[..4], v => Assert.Equal(1f, v));
        Assert.All(input[4..8], v => Assert.Equal(-1f, v));
        Assert.All(input[8..], v => Assert.Equal(-0.6f, v, 5));
        Assert.Equal(3 * 224 * 224, SigLipPreprocess.ToInput(Pattern(300, 100)).Length);
        Assert.Equal(0f, SigLipPreprocess.Normalise(0) + SigLipPreprocess.Normalise(255), 6); // (v / 255 - 0.5) / 0.5 is symmetric.
    }

    // ---- tokenizer

    private static GemmaBpeTokenizer Small()
    {
        // Pieces: specials, the space mark, three letters, two byte pieces, and merges that make "▁a", "▁ab", "▁abc", "cc", "bc".
        var vocab = new Dictionary<string, int>
        {
            ["<pad>"] = 0, ["<eos>"] = 1, ["<bos>"] = 2, ["<unk>"] = 3,
            ["\u2581"] = 4, ["a"] = 5, ["b"] = 6, ["c"] = 7, ["<0xC3>"] = 8, ["<0xA9>"] = 9,
            ["\u2581a"] = 10, ["\u2581ab"] = 11, ["\u2581abc"] = 12, ["cc"] = 13, ["bc"] = 14,
        };
        return GemmaBpeTokenizer.FromVocabulary(vocab,
            [("\u2581", "a"), ("\u2581a", "b"), ("c", "c"), ("b", "c"), ("\u2581ab", "c")],
            new Dictionary<string, int> { ["<tag>"] = 20, ["<t>"] = 21 }, padId: 0, eosId: 1, unkId: 3);
    }

    [Fact]
    public void Merges_apply_by_rank_and_then_leftmost_first()
    {
        var t = Small();
        Assert.Equal(new[] { 10 }, t.EncodePieces("\u2581a"));
        Assert.Equal(new[] { 11 }, t.EncodePieces("\u2581ab"));
        Assert.Equal(new[] { 12 }, t.EncodePieces("\u2581abc"));
        Assert.Equal(new[] { 13, 13 }, t.EncodePieces("cccc"));
        Assert.Equal(new[] { 13, 7 }, t.EncodePieces("ccc")); // The leftmost "cc" wins.
        Assert.Equal(new[] { 4, 14 }, t.EncodePieces("\u2581bc"));
        Assert.Equal(new[] { 6, 13 }, t.EncodePieces("bcc")); // (c,c) has the lower rank than (b,c).
        Assert.Empty(t.EncodePieces(""));
    }

    [Fact]
    public void Unknown_characters_fall_back_to_bytes_and_otherwise_to_one_unknown_piece()
    {
        var t = Small();
        Assert.Equal(new[] { 5, 8, 9, 6 }, t.EncodePieces("a\u00e9b")); // é is the bytes C3 A9: both pieces exist.
        Assert.Equal(new[] { 5, 3, 6 }, t.EncodePieces("a\u00e8b")); // è is C3 A8 and <0xA8> is missing.
        Assert.Equal(new[] { 5, 3, 6 }, t.EncodePieces("a\u00e8\u00e8\u00e8b")); // A run of unknown characters is one piece.
    }

    [Fact]
    public void Encode_replaces_spaces_adds_the_end_token_pads_and_cuts_so_that_the_end_token_fits()
    {
        var t = Small();
        Assert.Equal(new[] { 5, 4, 6, 1, 0, 0 }, t.Encode("a b", 6));
        Assert.Equal(new[] { 1, 0, 0 }, t.Encode("", 3));
        Assert.Equal(new[] { 13, 13, 1 }, t.Encode("cccccccc", 3)); // Four pieces, room for two and the end token.
        Assert.Equal(new[] { 5, 3, 6, 1 }, t.Encode("a<b", 4)); // "<" alone is not an added token.
    }

    [Fact]
    public void Added_tokens_in_the_text_become_their_ids_and_the_longest_wins()
    {
        var t = Small();
        Assert.Equal(new[] { 5, 20, 6, 1, 0, 0 }, t.Encode("a<tag>b", 6));
        Assert.Equal(new[] { 20, 21, 1, 0 }, t.Encode("<tag><t>", 4));
        Assert.Equal(new[] { 3, 1, 0, 0 }, t.Encode("<eos>", 4)); // Not given as an added token here, so plain (unknown) text.
    }

    private static string? TokenizerFile()
    {
        var tmp = Path.GetTempPath();
        foreach (var p in new[] { Path.Combine(tmp, "vis-embed", "tokenizer.json"), Path.Combine(tmp, "fetch-test-vis", "siglip2-base-p16-224.tokenizer.json") })
        {
            if (File.Exists(p))
            {
                return p;
            }
        }

        return null;
    }

    /// <summary>Ids of the real tokenizer for texts as the naive reference (Python, straight from tokenizer.json) gives them, up to and including the end token.</summary>
    private static readonly (string Text, int[] Ids)[] Known =
    [
        ("a dog", [235250, 5929, 1]),
        ("a photo of a dog", [235250, 2686, 576, 476, 5929, 1]),
        ("a car", [235250, 1226, 1]),
        ("hello world", [17534, 2134, 1]),
        ("ein Hund im Garten", [27477, 63438, 1485, 53955, 1]),
        ("un chien sur la plage", [549, 53470, 1320, 683, 51745, 1]),
        ("\u4e00\u53ea\u72d7\u5728\u6d77\u6ee9\u4e0a", [88015, 237411, 235473, 235878, 239946, 235502, 1]),
        ("\u72ac\u304c\u30d3\u30fc\u30c1\u306b\u3044\u308b", [237689, 235425, 111511, 143216, 1]),
        ("a  double  space", [235250, 139, 4576, 139, 11035, 1]),
        ("  leading and trailing  ", [139, 26650, 578, 60732, 139, 1]),
        ("Hello World", [4521, 3855, 1]),
        ("red", [854, 1]),
        ("emoji \ud83d\udc36 time", [62400, 235248, 241878, 1069, 1]),
        ("tab\there\nnewline", [1189, 226, 1828, 108, 64739, 1]),
        ("caf\u00e9 na\u00efve", [81453, 155245, 1]),
        ("", [1]),
    ];

    [Fact]
    public void The_real_tokenizer_gives_the_reference_ids()
    {
        var file = TokenizerFile();
        Assert.SkipWhen(file is null, "tokenizer.json is not in %TEMP%\\vis-embed.");
        var t = GemmaBpeTokenizer.Load(file!);
        Assert.Equal(256000, t.VocabSize);
        Assert.Equal((0, 1, 3), (t.PadId, t.EosId, t.UnkId));
        foreach (var (text, ids) in Known)
        {
            var got = t.Encode(text, 64);
            Assert.Equal(ids, got[..ids.Length]);
            Assert.All(got[ids.Length..], id => Assert.Equal(0, id)); // Padding.
            Assert.Equal(64, got.Length);
        }

        // Added tokens inside a text, a cut text and the lower-casing the pipeline does before the tokenizer.
        Assert.Equal(new[] { 235250, 1, 235268, 1, 0, 0, 0, 0, 0, 0, 0, 0 }, t.Encode("a<eos>b", 12));
        Assert.Equal(new[] { 185, 2563, 192, 1, 0, 0, 0, 0, 0, 0, 0, 0 }, t.Encode("<h1>title</h1>", 12));
        Assert.Equal(new[] { 235250, 518, 1, 0 }, t.Encode("a\u2581b", 4));
        var cut = t.Encode(string.Concat(Enumerable.Repeat("the quick brown fox jumps over the lazy dog ", 8)), 64);
        Assert.Equal(new[] { 27894, 5929, 1 }, cut[^3..]); // 63 pieces and the end token.
        Assert.Equal(t.Encode("hello world", 64), t.Encode(VisionEmbedder.PrepareText("  Hello World "), 64));
        Assert.Equal(new[] { 17534, 2134 }, t.EncodePieces("hello\u2581world"));
    }

    [Fact]
    public void A_file_that_is_not_the_expected_tokenizer_is_refused()
    {
        var dir = Path.Combine(Path.GetTempPath(), "portal-tok-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var f = Path.Combine(dir, "t.json");
            File.WriteAllText(f, "{\"model\":{\"type\":\"Unigram\",\"vocab\":[]}}");
            Assert.Throws<InvalidDataException>(() => GemmaBpeTokenizer.Load(f));
            File.WriteAllText(f, "not json");
            Assert.Throws<InvalidDataException>(() => GemmaBpeTokenizer.Load(f));
            // A BPE file with another normaliser (here none) must not be read as if it had the space mark.
            File.WriteAllText(f, "{\"added_tokens\":[],\"model\":{\"type\":\"BPE\",\"byte_fallback\":true,\"vocab\":{\"a\":0},\"merges\":[[\"a\",\"a\"]]}}");
            Assert.Throws<InvalidDataException>(() => GemmaBpeTokenizer.Load(f));
        }
        finally
        {
            if (dir.Contains("portal-tok-tests-", StringComparison.Ordinal) && Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true); // Only this test's own folder.
            }
        }
    }
}
