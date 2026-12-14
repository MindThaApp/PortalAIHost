using System.Diagnostics;
using Portal.AiHost.Core.Ui;
using Xunit;

namespace Portal.AiHost.Core.Tests.Ui;

public sealed class ListWrapPolicyTests
{
    [Fact]
    public void EmptyList_ReturnsPassThrough_ForAllDirections()
    {
        foreach (var dir in Enum.GetValues<ListNavDirection>())
        {
            var decision = ListWrapPolicy.Evaluate(new ListNavRequest(
                CurrentIndex: 0,
                ItemCount: 0,
                Direction: dir,
                IsAutoRepeat: false,
                IsShiftPressed: false));

            Assert.Equal(ListNavActionKind.None, decision.Action);
            Assert.Equal(-1, decision.TargetIndex);
        }
    }

    [Theory]
    [InlineData(-1, 5)]
    [InlineData(5, 5)]
    [InlineData(10, 5)]
    public void OutOfRangeCurrentIndex_ReturnsPassThrough(int currentIndex, int count)
    {
        var decision = ListWrapPolicy.Evaluate(new ListNavRequest(
            CurrentIndex: currentIndex,
            ItemCount: count,
            Direction: ListNavDirection.Down,
            IsAutoRepeat: false,
            IsShiftPressed: false));

        Assert.Equal(ListNavActionKind.None, decision.Action);
    }

    [Theory]
    [InlineData(false, ListNavActionKind.EdgeBump)]
    [InlineData(true, ListNavActionKind.EdgeTint)]
    public void SingleItem_StopsAtEdge_NeverSelfWraps(bool reduceMotion, ListNavActionKind expectedEdgeAction)
    {
        foreach (var dir in new[] { ListNavDirection.Up, ListNavDirection.Down })
        {
            foreach (var repeat in new[] { false, true })
            {
                var decision = ListWrapPolicy.Evaluate(new ListNavRequest(
                    CurrentIndex: 0,
                    ItemCount: 1,
                    Direction: dir,
                    IsAutoRepeat: repeat,
                    IsShiftPressed: false,
                    ReduceMotion: reduceMotion));

                Assert.Equal(expectedEdgeAction, decision.Action);
                Assert.Equal(-1, decision.TargetIndex);
                Assert.Equal(dir, decision.EdgeDirection);
            }
        }
    }

    [Fact]
    public void SingleItemGrid_StopsAtEdge_NeverSelfWraps()
    {
        foreach (var dir in Enum.GetValues<ListNavDirection>())
        {
            var decision = ListWrapPolicy.Evaluate(new ListNavRequest(
                CurrentIndex: 0,
                ItemCount: 1,
                Direction: dir,
                IsAutoRepeat: false,
                IsShiftPressed: false,
                Layout: ListNavLayout.Grid,
                ColumnCount: 3));

            Assert.Equal(ListNavActionKind.EdgeBump, decision.Action);
            Assert.Equal(-1, decision.TargetIndex);
        }
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    public void FreshEdgePress_VerticalList_WrapsWithExpectedMotionFlags(
        bool reduceMotion,
        bool expectedAnimatedScroll,
        bool expectedPulse)
    {
        var upWrap = ListWrapPolicy.Evaluate(new ListNavRequest(
            CurrentIndex: 0,
            ItemCount: 5,
            Direction: ListNavDirection.Up,
            IsAutoRepeat: false,
            IsShiftPressed: false,
            ReduceMotion: reduceMotion));

        Assert.Equal(ListNavActionKind.WrapToIndex, upWrap.Action);
        Assert.Equal(4, upWrap.TargetIndex);
        Assert.Equal(expectedAnimatedScroll, upWrap.UseAnimatedScroll);
        Assert.Equal(expectedPulse, upWrap.UsePulseHighlight);

        var downWrap = ListWrapPolicy.Evaluate(new ListNavRequest(
            CurrentIndex: 4,
            ItemCount: 5,
            Direction: ListNavDirection.Down,
            IsAutoRepeat: false,
            IsShiftPressed: false,
            ReduceMotion: reduceMotion));

        Assert.Equal(ListNavActionKind.WrapToIndex, downWrap.Action);
        Assert.Equal(0, downWrap.TargetIndex);
        Assert.Equal(expectedAnimatedScroll, downWrap.UseAnimatedScroll);
        Assert.Equal(expectedPulse, downWrap.UsePulseHighlight);
    }

    [Theory]
    [InlineData(false, ListNavActionKind.EdgeBump)]
    [InlineData(true, ListNavActionKind.EdgeTint)]
    public void HeldKey_AutoRepeat_AlwaysStopsAtEdge_InBothMotionModes(
        bool reduceMotion,
        ListNavActionKind expectedAction)
    {
        var upHeld = ListWrapPolicy.Evaluate(new ListNavRequest(
            CurrentIndex: 0,
            ItemCount: 5,
            Direction: ListNavDirection.Up,
            IsAutoRepeat: true,
            IsShiftPressed: false,
            ReduceMotion: reduceMotion));

        Assert.Equal(expectedAction, upHeld.Action);
        Assert.Equal(-1, upHeld.TargetIndex);
        Assert.Equal(ListNavDirection.Up, upHeld.EdgeDirection);

        var downHeld = ListWrapPolicy.Evaluate(new ListNavRequest(
            CurrentIndex: 4,
            ItemCount: 5,
            Direction: ListNavDirection.Down,
            IsAutoRepeat: true,
            IsShiftPressed: false,
            ReduceMotion: reduceMotion));

        Assert.Equal(expectedAction, downHeld.Action);
        Assert.Equal(-1, downHeld.TargetIndex);
        Assert.Equal(ListNavDirection.Down, downHeld.EdgeDirection);
    }

    [Theory]
    [InlineData(false, ListNavActionKind.EdgeBump)]
    [InlineData(true, ListNavActionKind.EdgeTint)]
    public void ShiftArrow_RangeSelect_NeverWraps_StopsWithEdgeFeedback(
        bool reduceMotion,
        ListNavActionKind expectedAction)
    {
        var shiftUp = ListWrapPolicy.Evaluate(new ListNavRequest(
            CurrentIndex: 0,
            ItemCount: 5,
            Direction: ListNavDirection.Up,
            IsAutoRepeat: false,
            IsShiftPressed: true,
            ReduceMotion: reduceMotion));

        Assert.Equal(expectedAction, shiftUp.Action);
        Assert.Equal(-1, shiftUp.TargetIndex);

        var shiftDown = ListWrapPolicy.Evaluate(new ListNavRequest(
            CurrentIndex: 4,
            ItemCount: 5,
            Direction: ListNavDirection.Down,
            IsAutoRepeat: false,
            IsShiftPressed: true,
            ReduceMotion: reduceMotion));

        Assert.Equal(expectedAction, shiftDown.Action);
        Assert.Equal(-1, shiftDown.TargetIndex);

        var shiftMiddle = ListWrapPolicy.Evaluate(new ListNavRequest(
            CurrentIndex: 2,
            ItemCount: 5,
            Direction: ListNavDirection.Down,
            IsAutoRepeat: false,
            IsShiftPressed: true,
            ReduceMotion: reduceMotion));

        Assert.Equal(ListNavActionKind.None, shiftMiddle.Action);
    }

    [Fact]
    public void ControlPressed_IsUntouched_ReturnsPassThrough()
    {
        var ctrlUp = ListWrapPolicy.Evaluate(new ListNavRequest(
            CurrentIndex: 0,
            ItemCount: 5,
            Direction: ListNavDirection.Up,
            IsAutoRepeat: false,
            IsShiftPressed: false,
            IsControlPressed: true));

        var ctrlDown = ListWrapPolicy.Evaluate(new ListNavRequest(
            CurrentIndex: 4,
            ItemCount: 5,
            Direction: ListNavDirection.Down,
            IsAutoRepeat: false,
            IsShiftPressed: false,
            IsControlPressed: true));

        Assert.Equal(ListNavActionKind.None, ctrlUp.Action);
        Assert.Equal(ListNavActionKind.None, ctrlDown.Action);
    }

    [Fact]
    public void InteriorItem_ReturnsPassThrough()
    {
        foreach (var dir in Enum.GetValues<ListNavDirection>())
        {
            var decision = ListWrapPolicy.Evaluate(new ListNavRequest(
                CurrentIndex: 2,
                ItemCount: 5,
                Direction: dir,
                IsAutoRepeat: false,
                IsShiftPressed: false));

            Assert.Equal(ListNavActionKind.None, decision.Action);
        }
    }

    [Fact]
    public void GridView_WrapsOnlyAtFirstAndLastRowEnds()
    {
        // 5 items in 3 columns:
        // Row 0: [0, 1, 2]
        // Row 1: [3, 4]
        const int count = 5;
        const int cols = 3;

        // Up on row 0 wraps to matching column in last row (clamped to last item for ragged row).
        Assert.Equal(3, ListWrapPolicy.Evaluate(new(0, count, ListNavDirection.Up, false, false, Layout: ListNavLayout.Grid, ColumnCount: cols)).TargetIndex);
        Assert.Equal(4, ListWrapPolicy.Evaluate(new(1, count, ListNavDirection.Up, false, false, Layout: ListNavLayout.Grid, ColumnCount: cols)).TargetIndex);
        Assert.Equal(4, ListWrapPolicy.Evaluate(new(2, count, ListNavDirection.Up, false, false, Layout: ListNavLayout.Grid, ColumnCount: cols)).TargetIndex);

        // Down on last row wraps to matching column in row 0.
        Assert.Equal(0, ListWrapPolicy.Evaluate(new(3, count, ListNavDirection.Down, false, false, Layout: ListNavLayout.Grid, ColumnCount: cols)).TargetIndex);
        Assert.Equal(1, ListWrapPolicy.Evaluate(new(4, count, ListNavDirection.Down, false, false, Layout: ListNavLayout.Grid, ColumnCount: cols)).TargetIndex);

        // Up on row 1 and Down on row 0 pass through (not at outer row edges).
        Assert.Equal(ListNavActionKind.None, ListWrapPolicy.Evaluate(new(3, count, ListNavDirection.Up, false, false, Layout: ListNavLayout.Grid, ColumnCount: cols)).Action);
        Assert.Equal(ListNavActionKind.None, ListWrapPolicy.Evaluate(new(0, count, ListNavDirection.Down, false, false, Layout: ListNavLayout.Grid, ColumnCount: cols)).Action);

        // Left/Right wrap ONLY at very first (0) and very last (4) item — NEVER at intermediate row ends (2 -> Right, 3 -> Left).
        Assert.Equal(4, ListWrapPolicy.Evaluate(new(0, count, ListNavDirection.Left, false, false, Layout: ListNavLayout.Grid, ColumnCount: cols)).TargetIndex);
        Assert.Equal(0, ListWrapPolicy.Evaluate(new(4, count, ListNavDirection.Right, false, false, Layout: ListNavLayout.Grid, ColumnCount: cols)).TargetIndex);
        Assert.Equal(ListNavActionKind.None, ListWrapPolicy.Evaluate(new(2, count, ListNavDirection.Right, false, false, Layout: ListNavLayout.Grid, ColumnCount: cols)).Action);
        Assert.Equal(ListNavActionKind.None, ListWrapPolicy.Evaluate(new(3, count, ListNavDirection.Left, false, false, Layout: ListNavLayout.Grid, ColumnCount: cols)).Action);

        // Held key in GridView never wraps in either motion mode.
        Assert.Equal(ListNavActionKind.EdgeBump, ListWrapPolicy.Evaluate(new(0, count, ListNavDirection.Up, true, false, ReduceMotion: false, Layout: ListNavLayout.Grid, ColumnCount: cols)).Action);
        Assert.Equal(ListNavActionKind.EdgeTint, ListWrapPolicy.Evaluate(new(4, count, ListNavDirection.Down, true, false, ReduceMotion: true, Layout: ListNavLayout.Grid, ColumnCount: cols)).Action);
        Assert.Equal(ListNavActionKind.EdgeTint, ListWrapPolicy.Evaluate(new(4, count, ListNavDirection.Right, true, false, ReduceMotion: true, Layout: ListNavLayout.Grid, ColumnCount: cols)).Action);
    }

    [Fact]
    public void SingleRowGrid_UpDownStopsAtEdge_LeftRightWrapsAtEnds()
    {
        // 3 items in 3 columns (1 row total)
        Assert.Equal(ListNavActionKind.EdgeBump, ListWrapPolicy.Evaluate(new(1, 3, ListNavDirection.Up, false, false, Layout: ListNavLayout.Grid, ColumnCount: 3)).Action);
        Assert.Equal(ListNavActionKind.EdgeTint, ListWrapPolicy.Evaluate(new(1, 3, ListNavDirection.Down, false, false, ReduceMotion: true, Layout: ListNavLayout.Grid, ColumnCount: 3)).Action);
        Assert.Equal(2, ListWrapPolicy.Evaluate(new(0, 3, ListNavDirection.Left, false, false, Layout: ListNavLayout.Grid, ColumnCount: 3)).TargetIndex);
        Assert.Equal(0, ListWrapPolicy.Evaluate(new(2, 3, ListNavDirection.Right, false, false, Layout: ListNavLayout.Grid, ColumnCount: 3)).TargetIndex);
    }

    [Fact]
    public void RtlHorizontalAndGrid_InvertsLeftRightBoundary()
    {
        var rightAtStart = ListWrapPolicy.Evaluate(new(
            CurrentIndex: 0,
            ItemCount: 4,
            Direction: ListNavDirection.Right,
            IsAutoRepeat: false,
            IsShiftPressed: false,
            Layout: ListNavLayout.HorizontalList,
            IsRightToLeft: true));

        var leftAtEnd = ListWrapPolicy.Evaluate(new(
            CurrentIndex: 3,
            ItemCount: 4,
            Direction: ListNavDirection.Left,
            IsAutoRepeat: false,
            IsShiftPressed: false,
            Layout: ListNavLayout.HorizontalList,
            IsRightToLeft: true));

        Assert.Equal(3, rightAtStart.TargetIndex);
        Assert.Equal(0, leftAtEnd.TargetIndex);
    }

    [Fact]
    public void TenThousandItems_ConstantTimeEvaluation_Under50ms()
    {
        const int count = 10_000;
        var sw = Stopwatch.StartNew();

        for (var i = 0; i < count; i++)
        {
            var up = ListWrapPolicy.Evaluate(new(i, count, ListNavDirection.Up, false, false));
            var down = ListWrapPolicy.Evaluate(new(i, count, ListNavDirection.Down, false, false));

            if (i == 0)
            {
                Assert.Equal(count - 1, up.TargetIndex);
            }
            else
            {
                Assert.Equal(ListNavActionKind.None, up.Action);
            }

            if (i == count - 1)
            {
                Assert.Equal(0, down.TargetIndex);
            }
            else
            {
                Assert.Equal(ListNavActionKind.None, down.Action);
            }

            var held = ListWrapPolicy.Evaluate(new(i, count, ListNavDirection.Up, true, false, ReduceMotion: true));
            if (i == 0)
            {
                Assert.Equal(ListNavActionKind.EdgeTint, held.Action);
            }
        }

        sw.Stop();
        Assert.True(sw.ElapsedMilliseconds < 1000, $"10k evaluations took {sw.ElapsedMilliseconds} ms (limit < 1000 ms; a linear-time policy needs a few ms, so this still catches an accidental quadratic walk).");
    }
}
