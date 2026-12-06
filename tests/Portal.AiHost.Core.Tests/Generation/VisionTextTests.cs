using Portal.AiHost.Core.Vision;

namespace Portal.AiHost.Core.Tests.Generation;

public sealed class VisionTextTests
{
    [Fact]
    public void Controls_direction_marks_and_zero_width_characters_are_dropped()
    {
        Assert.Equal("A dog[31m", VisionText.Clean("\u0000A\u0007 dog\u001B[31m‮​⁦", 100, false));
    }

    [Fact]
    public void Blanks_and_line_breaks_become_one_space_or_stay_as_line_feeds_and_no_leading_blanks_count()
    {
        Assert.Equal("a b c d", VisionText.Clean("  \ta\r\nb\tc\nd  ", 100, false));
        Assert.Equal("a\nb c", VisionText.Clean("\n a\r\nb\tc", 100, true));
    }

    [Fact]
    public void A_broken_surrogate_becomes_the_replacement_character()
    {
        Assert.Equal("x � y", VisionText.Clean("x \uD800 y", 100, false));
        Assert.Equal("x�", VisionText.Clean("x\uDC00", 100, false));
    }

    [Fact]
    public void The_cap_counts_characters_and_never_cuts_a_pair()
    {
        Assert.Equal(10, VisionText.Clean(new string('x', 50), 10, false).Length);
        Assert.Equal(4000, VisionText.Clean("a \uD800 " + new string('x', 9000), 4000, false).Length);
        var pairs = VisionText.Clean(string.Concat(Enumerable.Repeat("\U0001F600", 10)), 5, false); // 2 chars each
        Assert.Equal(4, pairs.Length);
        Assert.True(char.IsSurrogatePair(pairs[0], pairs[1]) && char.IsSurrogatePair(pairs[2], pairs[3]));
    }

    [Fact]
    public void Null_and_empty_are_empty()
    {
        Assert.Equal("", VisionText.Clean(null, 10, false));
        Assert.Equal("", VisionText.Clean("\u0000\u0001", 10, true));
    }
}
