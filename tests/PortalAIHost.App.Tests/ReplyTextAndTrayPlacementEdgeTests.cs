using PortalAIHost.App.Services;

namespace PortalAIHost.App.Tests;

public class MiniMarkdownEdgeTests
{
    [Fact]
    public void Null_text_is_one_empty_line()
    {
        var lines = MiniMarkdown.Parse(null);
        Assert.Single(lines);
        Assert.Empty(lines[0]);
    }

    [Fact]
    public void Windows_and_unix_line_endings_both_split()
    {
        Assert.Equal(2, MiniMarkdown.Parse("a\r\nb").Count);
        Assert.Equal(3, MiniMarkdown.Parse("a\nb\nc").Count);
    }

    [Fact]
    public void Trailing_spaces_are_dropped()
    {
        var run = Assert.Single(Assert.Single(MiniMarkdown.Parse("hi   ")));
        Assert.Equal("hi", run.Text);
    }

    [Fact]
    public void Seven_hashes_is_not_a_heading()
    {
        var run = Assert.Single(Assert.Single(MiniMarkdown.Parse("####### x")));
        Assert.Equal(MdKind.Text, run.Kind);
        Assert.Equal("####### x", run.Text);
    }

    [Fact]
    public void Hash_without_a_space_is_not_a_heading()
    {
        var run = Assert.Single(Assert.Single(MiniMarkdown.Parse("#tag")));
        Assert.Equal(MdKind.Text, run.Kind);
    }

    [Fact]
    public void Six_hashes_is_still_a_heading()
    {
        var run = Assert.Single(Assert.Single(MiniMarkdown.Parse("###### deep")));
        Assert.Equal(MdKind.Bold, run.Kind);
        Assert.Equal("deep", run.Text);
    }

    [Fact]
    public void Heading_text_loses_its_inline_markers()
    {
        var run = Assert.Single(Assert.Single(MiniMarkdown.Parse("# **Hi** `there`")));
        Assert.Equal(MdKind.Bold, run.Kind);
        Assert.Equal("Hi there", run.Text);
    }

    [Fact]
    public void Unclosed_backtick_stays_as_typed()
    {
        var run = Assert.Single(Assert.Single(MiniMarkdown.Parse("a `b")));
        Assert.Equal("a `b", run.Text);
    }

    [Fact]
    public void Unclosed_bold_stays_as_typed()
    {
        Assert.Equal("say **hello", MiniMarkdown.StripMarkers("say **hello"));
    }

    [Fact]
    public void Empty_bold_markers_stay_as_typed()
    {
        Assert.Equal("****", MiniMarkdown.StripMarkers("****"));
    }

    [Fact]
    public void Italic_that_ends_after_a_space_is_not_italic()
    {
        var runs = Assert.Single(MiniMarkdown.Parse("*a *"));
        Assert.All(runs, r => Assert.Equal(MdKind.Text, r.Kind));
        Assert.Equal("*a *", string.Concat(runs.Select(r => r.Text)));
    }

    [Fact]
    public void Asterisks_inside_code_are_not_styled()
    {
        var run = Assert.Single(Assert.Single(MiniMarkdown.Parse("`*a*`")));
        Assert.Equal(MdKind.Code, run.Kind);
        Assert.Equal("*a*", run.Text);
    }

    [Fact]
    public void Bold_and_italic_next_to_each_other_keep_their_order()
    {
        var runs = Assert.Single(MiniMarkdown.Parse("**b** *i*"));
        Assert.Equal(new[] { MdKind.Bold, MdKind.Text, MdKind.Italic }, runs.Select(r => r.Kind).ToArray());
        Assert.Equal(new[] { "b", " ", "i" }, runs.Select(r => r.Text).ToArray());
    }

    [Theory]
    [InlineData("- item")]
    [InlineData("* item")]
    [InlineData("+ item")]
    public void Bullet_markers_become_a_bullet_run(string line)
    {
        var runs = Assert.Single(MiniMarkdown.Parse(line));
        Assert.Equal("item", runs[^1].Text);
        Assert.Equal(MdKind.Text, runs[0].Kind);
        Assert.DoesNotContain(runs, r => r.Text.Contains('-') || r.Text.Contains('+') || r.Text.Contains('*'));
    }

    [Fact]
    public void Dash_without_a_space_is_not_a_bullet()
    {
        var run = Assert.Single(Assert.Single(MiniMarkdown.Parse("-x")));
        Assert.Equal("-x", run.Text);
    }

    [Fact]
    public void Bullet_indent_is_capped_at_eight_spaces()
    {
        var runs = Assert.Single(MiniMarkdown.Parse(new string(' ', 12) + "- x"));
        var lead = runs[0].Text;
        Assert.StartsWith(new string(' ', 8), lead);
        Assert.False(lead.StartsWith(new string(' ', 9), StringComparison.Ordinal));
    }

    [Fact]
    public void Indented_plain_line_keeps_a_leading_run()
    {
        var runs = Assert.Single(MiniMarkdown.Parse("  text"));
        Assert.Equal("  ", runs[0].Text);
        Assert.Equal("text", runs[1].Text);
    }

    [Fact]
    public void StripMarkers_removes_every_kind()
    {
        Assert.Equal("a b c", MiniMarkdown.StripMarkers("**a** `b` *c*"));
    }
}

public class TryItTextEdgeTests
{
    [Fact]
    public void Nothing_in_gives_nothing_out()
    {
        Assert.Equal(("", ""), TryItText.Split(null, null));
    }

    [Fact]
    public void Reasoning_and_content_are_trimmed()
    {
        Assert.Equal(("why", "answer"), TryItText.Split("  why \n", "\n answer  "));
    }

    [Fact]
    public void Several_think_blocks_are_joined_by_newlines()
    {
        var (thinking, answer) = TryItText.Split(null, "<think>one</think>A<think>two</think>B");
        Assert.Equal("one\ntwo", thinking);
        Assert.Equal("AB", answer);
    }

    [Fact]
    public void Engine_reasoning_comes_before_tag_thinking()
    {
        var (thinking, answer) = TryItText.Split("first", "<think>second</think>done");
        Assert.Equal("first\nsecond", thinking);
        Assert.Equal("done", answer);
    }

    [Fact]
    public void Lone_close_tag_is_added_to_existing_reasoning()
    {
        var (thinking, answer) = TryItText.Split("r", "t</think>a");
        Assert.Equal("r\nt", thinking);
        Assert.Equal("a", answer);
    }

    [Fact]
    public void Empty_think_block_adds_no_thinking()
    {
        var (thinking, answer) = TryItText.Split("r", "<think></think>hi");
        Assert.Equal("r", thinking);
        Assert.Equal("hi", answer);
    }

    [Fact]
    public void Unclosed_think_tag_cuts_the_answer_at_the_tag()
    {
        var (thinking, answer) = TryItText.Split(null, "Hello <think>pondering");
        Assert.Equal("pondering", thinking);
        Assert.Equal("Hello", answer);
    }

    [Fact]
    public void Text_without_tags_is_all_answer()
    {
        Assert.Equal(("", "plain"), TryItText.Split(null, "plain"));
    }
}

public class TrayPlacementEdgeTests
{
    private static readonly Box Monitor = new(0, 0, 1920, 1080);

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(0.0)]
    [InlineData(-2.0)]
    [InlineData(double.PositiveInfinity)]
    public void Bad_dpi_scale_falls_back_to_one(double dpi)
    {
        var (w, h, margin) = TrayPlacement.ComputeSize(300, dpi, Monitor);
        Assert.Equal((420, 300, 8), (w, h, margin));
    }

    [Fact]
    public void Dpi_scale_is_capped_at_four()
    {
        var (w, _, margin) = TrayPlacement.ComputeSize(300, 9, new Box(0, 0, 10000, 10000));
        Assert.Equal(420 * 4, w);
        Assert.Equal(32, margin);
    }

    [Fact]
    public void Dpi_scale_below_one_is_raised_to_one()
    {
        var (w, _, margin) = TrayPlacement.ComputeSize(300, 0.5, Monitor);
        Assert.Equal(420, w);
        Assert.Equal(8, margin);
    }

    [Theory]
    [InlineData(10, 180)]
    [InlineData(9999, 560)]
    [InlineData(double.NaN, 180)]
    [InlineData(-5, 180)]
    public void Height_is_clamped_to_the_allowed_range(double desired, int expected)
    {
        Assert.Equal(expected, TrayPlacement.ComputeSize(desired, 1.0, Monitor).Height);
    }

    [Fact]
    public void Small_work_area_shrinks_the_window_inside_the_margins()
    {
        var (w, h, margin) = TrayPlacement.ComputeSize(500, 1.0, new Box(0, 0, 300, 200));
        Assert.Equal(8, margin);
        Assert.Equal(300 - 16, w);
        Assert.Equal(200 - 16, h);
    }

    [Fact]
    public void Degenerate_work_area_still_gives_a_one_pixel_window()
    {
        var (w, h, _) = TrayPlacement.ComputeSize(500, 1.0, new Box(0, 0, 0, 0));
        Assert.Equal((1, 1), (w, h));
    }

    [Fact]
    public void Bottom_taskbar_opens_above_it_and_stays_inside_the_right_edge()
    {
        var work = new Box(0, 0, 1920, 1040);
        var (x, y) = TrayPlacement.Place((1800, 1060), Monitor, work, 420, 300, 8);
        Assert.Equal(1920 - 420 - 8, x);
        Assert.Equal(1040 - 300 - 8, y);
    }

    [Fact]
    public void Bottom_taskbar_centres_on_the_icon_when_there_is_room()
    {
        var work = new Box(0, 0, 1920, 1040);
        var (x, _) = TrayPlacement.Place((960, 1060), Monitor, work, 400, 300, 8);
        Assert.Equal(760, x);
    }

    [Fact]
    public void Top_taskbar_opens_below_it()
    {
        var work = new Box(0, 40, 1920, 1040);
        var (_, y) = TrayPlacement.Place((960, 10), Monitor, work, 420, 300, 8);
        Assert.Equal(48, y);
    }

    [Fact]
    public void Left_taskbar_opens_to_its_right()
    {
        var work = new Box(60, 0, 1860, 1080);
        var (x, y) = TrayPlacement.Place((20, 500), Monitor, work, 420, 300, 8);
        Assert.Equal(68, x);
        Assert.Equal(350, y);
    }

    [Fact]
    public void Right_taskbar_opens_to_its_left()
    {
        var work = new Box(0, 0, 1860, 1080);
        var (x, y) = TrayPlacement.Place((1900, 500), Monitor, work, 420, 300, 8);
        Assert.Equal(1860 - 420 - 8, x);
        Assert.Equal(350, y);
    }

    [Fact]
    public void Side_taskbar_icon_near_the_top_is_clamped_to_the_margin()
    {
        var work = new Box(60, 0, 1860, 1080);
        var (_, y) = TrayPlacement.Place((20, 5), Monitor, work, 420, 300, 8);
        Assert.Equal(8, y);
    }

    [Fact]
    public void Hidden_taskbar_opens_at_the_bottom_edge()
    {
        var (_, y) = TrayPlacement.Place((960, 1075), Monitor, Monitor, 420, 300, 8);
        Assert.Equal(1080 - 300 - 8, y);
    }

    [Fact]
    public void Window_larger_than_the_work_area_is_pinned_to_the_margin()
    {
        var work = new Box(0, 0, 400, 300);
        var (x, y) = TrayPlacement.Place((200, 290), new Box(0, 0, 400, 340), work, 900, 900, 8);
        Assert.Equal(8, x);
        Assert.Equal(8, y);
    }

    [Fact]
    public void Monitor_left_of_the_primary_uses_negative_coordinates()
    {
        var monitor = new Box(-1920, 0, 1920, 1080);
        var work = new Box(-1920, 0, 1920, 1040);
        var (x, y) = TrayPlacement.Place((-100, 1060), monitor, work, 420, 300, 8);
        Assert.Equal(-428, x);
        Assert.Equal(732, y);
    }

    [Fact]
    public void Icon_far_left_of_a_bottom_taskbar_is_clamped_to_the_left_margin()
    {
        var work = new Box(0, 0, 1920, 1040);
        var (x, _) = TrayPlacement.Place((5, 1060), Monitor, work, 420, 300, 8);
        Assert.Equal(8, x);
    }
}
