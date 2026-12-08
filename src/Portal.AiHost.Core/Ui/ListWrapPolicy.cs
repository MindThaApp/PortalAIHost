namespace Portal.AiHost.Core.Ui;

/// <summary>
/// Arrow key direction evaluated by <see cref="ListWrapPolicy"/>.
/// </summary>
public enum ListNavDirection
{
    Up,
    Down,
    Left,
    Right,
}

/// <summary>
/// Layout geometry of the host list or grid surface.
/// </summary>
public enum ListNavLayout
{
    VerticalList,
    HorizontalList,
    Grid,
}

/// <summary>
/// Resulting navigation action at a list/grid edge.
/// </summary>
public enum ListNavActionKind
{
    /// <summary>Not at a boundary (or navigation is a no-op / pass-through to the host control).</summary>
    None,

    /// <summary>Fresh edge press: wrap around to <see cref="ListNavDecision.TargetIndex"/>.</summary>
    WrapToIndex,

    /// <summary>Held key, Shift range select, or single-item edge with motion enabled: elastic bump.</summary>
    EdgeBump,

    /// <summary>Held key, Shift range select, or single-item edge with Reduce Motion enabled: subtle edge tint/fade.</summary>
    EdgeTint,
}

/// <summary>
/// Inputs for an O(1) wrap-around / edge-bump decision.
/// </summary>
public readonly record struct ListNavRequest(
    int CurrentIndex,
    int ItemCount,
    ListNavDirection Direction,
    bool IsAutoRepeat,
    bool IsShiftPressed,
    bool IsControlPressed = false,
    bool ReduceMotion = false,
    ListNavLayout Layout = ListNavLayout.VerticalList,
    int ColumnCount = 1,
    bool IsRightToLeft = false);

/// <summary>
/// Pure O(1) decision returned by <see cref="ListWrapPolicy.Evaluate"/>.
/// </summary>
public readonly record struct ListNavDecision(
    ListNavActionKind Action,
    int TargetIndex,
    ListNavDirection EdgeDirection,
    bool UseAnimatedScroll,
    bool UsePulseHighlight)
{
    public static ListNavDecision PassThrough { get; } =
        new(ListNavActionKind.None, -1, ListNavDirection.Up, false, false);
}

/// <summary>
/// Pure O(1) keyboard arrow wrap-around policy shared across lists and grids.
/// </summary>
public static class ListWrapPolicy
{
    public static ListNavDecision Evaluate(in ListNavRequest request)
    {
        if (request.ItemCount <= 0
            || request.CurrentIndex < 0
            || request.CurrentIndex >= request.ItemCount
            || request.IsControlPressed)
        {
            return ListNavDecision.PassThrough;
        }

        var edgeAction = request.ReduceMotion ? ListNavActionKind.EdgeTint : ListNavActionKind.EdgeBump;
        var suppressWrap = request.IsAutoRepeat || request.IsShiftPressed;

        return request.Layout switch
        {
            ListNavLayout.HorizontalList => EvaluateHorizontal(in request, edgeAction, suppressWrap),
            ListNavLayout.Grid when request.ColumnCount > 1 => EvaluateGrid(in request, edgeAction, suppressWrap),
            _ => EvaluateVertical(in request, edgeAction, suppressWrap),
        };
    }

    private static ListNavDecision EvaluateVertical(
        in ListNavRequest request,
        ListNavActionKind edgeAction,
        bool suppressWrap)
    {
        if (request.Direction is not (ListNavDirection.Up or ListNavDirection.Down))
        {
            return ListNavDecision.PassThrough;
        }

        if (request.ItemCount == 1)
        {
            return Edge(edgeAction, request.Direction);
        }

        if (request.Direction == ListNavDirection.Up && request.CurrentIndex == 0)
        {
            return suppressWrap
                ? Edge(edgeAction, ListNavDirection.Up)
                : Wrap(request.ItemCount - 1, ListNavDirection.Up, request.ReduceMotion);
        }

        if (request.Direction == ListNavDirection.Down && request.CurrentIndex == request.ItemCount - 1)
        {
            return suppressWrap
                ? Edge(edgeAction, ListNavDirection.Down)
                : Wrap(0, ListNavDirection.Down, request.ReduceMotion);
        }

        return ListNavDecision.PassThrough;
    }

    private static ListNavDecision EvaluateHorizontal(
        in ListNavRequest request,
        ListNavActionKind edgeAction,
        bool suppressWrap)
    {
        if (request.Direction is not (ListNavDirection.Left or ListNavDirection.Right))
        {
            return ListNavDecision.PassThrough;
        }

        if (request.ItemCount == 1)
        {
            return Edge(edgeAction, request.Direction);
        }

        var isBackward = request.IsRightToLeft
            ? request.Direction == ListNavDirection.Right
            : request.Direction == ListNavDirection.Left;

        if (isBackward && request.CurrentIndex == 0)
        {
            return suppressWrap
                ? Edge(edgeAction, request.Direction)
                : Wrap(request.ItemCount - 1, request.Direction, request.ReduceMotion);
        }

        if (!isBackward && request.CurrentIndex == request.ItemCount - 1)
        {
            return suppressWrap
                ? Edge(edgeAction, request.Direction)
                : Wrap(0, request.Direction, request.ReduceMotion);
        }

        return ListNavDecision.PassThrough;
    }

    private static ListNavDecision EvaluateGrid(
        in ListNavRequest request,
        ListNavActionKind edgeAction,
        bool suppressWrap)
    {
        if (request.ItemCount == 1)
        {
            return Edge(edgeAction, request.Direction);
        }

        var cols = Math.Max(1, request.ColumnCount);
        var row = request.CurrentIndex / cols;
        var col = request.CurrentIndex % cols;
        var lastRow = (request.ItemCount - 1) / cols;

        switch (request.Direction)
        {
            case ListNavDirection.Up:
                if (row == 0)
                {
                    if (lastRow == 0 || suppressWrap)
                    {
                        return Edge(edgeAction, ListNavDirection.Up);
                    }

                    var target = Math.Min(lastRow * cols + col, request.ItemCount - 1);
                    return Wrap(target, ListNavDirection.Up, request.ReduceMotion);
                }

                return ListNavDecision.PassThrough;

            case ListNavDirection.Down:
                if (row == lastRow)
                {
                    if (lastRow == 0 || suppressWrap)
                    {
                        return Edge(edgeAction, ListNavDirection.Down);
                    }

                    return Wrap(col, ListNavDirection.Down, request.ReduceMotion);
                }

                return ListNavDecision.PassThrough;

            case ListNavDirection.Left:
            case ListNavDirection.Right:
            {
                // Wrap across horizontal row ends ONLY at the very first item or very last item of the grid.
                var isBackward = request.IsRightToLeft
                    ? request.Direction == ListNavDirection.Right
                    : request.Direction == ListNavDirection.Left;

                if (isBackward && request.CurrentIndex == 0)
                {
                    return suppressWrap
                        ? Edge(edgeAction, request.Direction)
                        : Wrap(request.ItemCount - 1, request.Direction, request.ReduceMotion);
                }

                if (!isBackward && request.CurrentIndex == request.ItemCount - 1)
                {
                    return suppressWrap
                        ? Edge(edgeAction, request.Direction)
                        : Wrap(0, request.Direction, request.ReduceMotion);
                }

                return ListNavDecision.PassThrough;
            }

            default:
                return ListNavDecision.PassThrough;
        }
    }

    private static ListNavDecision Wrap(int targetIndex, ListNavDirection direction, bool reduceMotion) =>
        new(
            ListNavActionKind.WrapToIndex,
            targetIndex,
            direction,
            UseAnimatedScroll: !reduceMotion,
            UsePulseHighlight: !reduceMotion);

    private static ListNavDecision Edge(ListNavActionKind action, ListNavDirection direction) =>
        new(
            action,
            -1,
            direction,
            UseAnimatedScroll: false,
            UsePulseHighlight: false);
}
