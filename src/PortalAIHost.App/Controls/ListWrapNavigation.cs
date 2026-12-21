using System.Numerics;
using System.Runtime.CompilerServices;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Portal.AiHost.Core.Ui;
using PortalAIHost.App.Services;
using Windows.System;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.ViewManagement;

namespace PortalAIHost.App.Controls;

/// <summary>
/// Attached keyboard arrow wrap-around behavior for <see cref="ListViewBase"/>, <see cref="ItemsRepeater"/>,
/// and <see cref="ItemsControl"/> surfaces. Delegates boundary math to <see cref="ListWrapPolicy"/>.
/// </summary>
public static class ListWrapNavigation
{
    private static readonly UISettings UiSettings = new();
    private static readonly ConditionalWeakTable<FrameworkElement, HostState> States = new();

    private static readonly TimeSpan BumpPeriod = TimeSpan.FromMilliseconds(75);
    private static readonly TimeSpan BumpCooldown = TimeSpan.FromMilliseconds(130);
    private static readonly TimeSpan EdgeTintDuration = TimeSpan.FromMilliseconds(160);
    private static readonly TimeSpan HighlightPulseDuration = TimeSpan.FromMilliseconds(220);
    private static readonly TimeSpan HighlightFadeDuration = TimeSpan.FromMilliseconds(140);

    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsEnabled",
            typeof(bool),
            typeof(ListWrapNavigation),
            new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(DependencyObject obj) => (bool)obj.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject obj, bool value) => obj.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement host)
        {
            return;
        }

        var state = States.GetOrCreateValue(host);
        var enabled = e.NewValue is true;

        if (enabled && !state.Attached)
        {
            state.Attached = true;
            host.PreviewKeyDown += OnHostPreviewKeyDown;
            host.Loaded += OnHostLoaded;
            host.Unloaded += OnHostUnloaded;

            if ((host is not ListViewBase || host is ListViewBase { SelectionMode: ListViewSelectionMode.None })
                && host.XYFocusKeyboardNavigation == XYFocusKeyboardNavigationMode.Auto)
            {
                host.XYFocusKeyboardNavigation = XYFocusKeyboardNavigationMode.Enabled;
            }

            if (host.IsLoaded)
            {
                EnsureTranslationEnabled(host);
            }
        }
        else if (!enabled && state.Attached)
        {
            state.Attached = false;
            host.PreviewKeyDown -= OnHostPreviewKeyDown;
            host.Loaded -= OnHostLoaded;
            host.Unloaded -= OnHostUnloaded;
            ClearHostOverlay(host, state);
        }
    }

    private static void OnHostLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement host)
        {
            EnsureTranslationEnabled(host);
        }
    }

    private static void OnHostUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement host && States.TryGetValue(host, out var state))
        {
            ClearHostOverlay(host, state);
        }
    }

    private static void EnsureTranslationEnabled(UIElement element)
    {
        try
        {
            ElementCompositionPreview.SetIsTranslationEnabled(element, true);
            var visual = ElementCompositionPreview.GetElementVisual(element);
            visual.Properties.InsertVector3("Translation", Vector3.Zero);
        }
        catch
        {
        }
    }

    private static void OnHostPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Handled || sender is not FrameworkElement host)
        {
            return;
        }

        if (!TryMapDirection(e.Key, out var direction, out var focusDirection))
        {
            return;
        }

        // Alt+Arrow is reserved for system/page navigation (e.g., Alt+Left Back).
        if (IsKeyDown(VirtualKey.Menu))
        {
            return;
        }

        var itemCount = GetItemCount(host);
        if (itemCount <= 0)
        {
            return;
        }

        var source = e.OriginalSource as DependencyObject
            ?? (host.XamlRoot is not null ? FocusManager.GetFocusedElement(host.XamlRoot) as DependencyObject : null);

        if (!TryFindCurrentItem(host, source, out var currentIndex, out var currentContainer))
        {
            return;
        }

        // Do not intercept arrow keys while an inner text/range/dropdown editor owns them.
        if (IsInsideArrowConsumingEditor(source, currentContainer))
        {
            return;
        }

        var isControl = IsKeyDown(VirtualKey.Control);
        if (isControl)
        {
            return;
        }

        // For card/panel repeaters (or SelectionMode=None lists) with inner focusable controls,
        // let intra-card navigation run first.
        if ((host is not ListViewBase || host is ListViewBase { SelectionMode: ListViewSelectionMode.None })
            && currentContainer is not null
            && HasInnerFocusableCandidate(currentContainer, source, focusDirection))
        {
            return;
        }

        var (layout, columnCount) = ResolveLayout(host, currentContainer);
        var isRtl = host.FlowDirection == FlowDirection.RightToLeft;
        var isAutoRepeat = e.KeyStatus.WasKeyDown;
        var isShift = IsKeyDown(VirtualKey.Shift);
        var reduceMotion = IsReduceMotionEnabled();

        var request = new ListNavRequest(
            CurrentIndex: currentIndex,
            ItemCount: itemCount,
            Direction: direction,
            IsAutoRepeat: isAutoRepeat,
            IsShiftPressed: isShift,
            IsControlPressed: false,
            ReduceMotion: reduceMotion,
            Layout: layout,
            ColumnCount: columnCount,
            IsRightToLeft: isRtl);

        var decision = ListWrapPolicy.Evaluate(in request);

        if (decision.Action == ListNavActionKind.None)
        {
            // For ItemsControl/ItemsRepeater (or SelectionMode=None lists) inside a ScrollViewer, ensure vertical/horizontal
            // list navigation moves to the adjacent item when XYFocus cannot locate an off-screen or unaligned next card.
            if ((host is not ListViewBase || host is ListViewBase { SelectionMode: ListViewSelectionMode.None })
                && !isShift
                && layout != ListNavLayout.Grid)
            {
                TryStepAdjacentNonListView(host, direction, focusDirection, currentIndex, itemCount, isRtl, reduceMotion, e);
            }

            return;
        }

        e.Handled = true;

        switch (decision.Action)
        {
            case ListNavActionKind.WrapToIndex:
                NavigateToIndex(host, decision.TargetIndex, direction, decision.UseAnimatedScroll, decision.UsePulseHighlight);
                break;

            case ListNavActionKind.EdgeBump:
                PlayEdgeBump(host, decision.EdgeDirection);
                break;

            case ListNavActionKind.EdgeTint:
                PlayEdgeTint(host, decision.EdgeDirection);
                break;
        }
    }

    private static void TryStepAdjacentNonListView(
        FrameworkElement host,
        ListNavDirection direction,
        FocusNavigationDirection focusDirection,
        int currentIndex,
        int itemCount,
        bool isRtl,
        bool reduceMotion,
        KeyRoutedEventArgs e)
    {
        if (!IsAxisDirection(direction, host, isRtl))
        {
            return;
        }

        var nextInHost = FocusManager.FindNextElement(
            focusDirection,
            new FindNextElementOptions { SearchRoot = host });
        if (nextInHost is not null)
        {
            return;
        }

        var step = IsForwardDirection(direction, isRtl) ? 1 : -1;
        var targetIndex = currentIndex + step;
        if (targetIndex < 0 || targetIndex >= itemCount)
        {
            return;
        }

        e.Handled = true;
        NavigateToIndex(host, targetIndex, direction, useAnimatedScroll: !reduceMotion, usePulseHighlight: false, highlight: false);
    }

    private static bool IsAxisDirection(ListNavDirection direction, FrameworkElement host, bool isRtl)
    {
        var (layout, _) = ResolveLayout(host, null);
        return layout switch
        {
            ListNavLayout.HorizontalList => direction is ListNavDirection.Left or ListNavDirection.Right,
            ListNavLayout.Grid => true,
            _ => direction is ListNavDirection.Up or ListNavDirection.Down,
        };
    }

    private static bool IsForwardDirection(ListNavDirection direction, bool isRtl) => direction switch
    {
        ListNavDirection.Down => true,
        ListNavDirection.Up => false,
        ListNavDirection.Right => !isRtl,
        ListNavDirection.Left => isRtl,
        _ => true,
    };

    private static void NavigateToIndex(
        FrameworkElement host,
        int targetIndex,
        ListNavDirection direction,
        bool useAnimatedScroll,
        bool usePulseHighlight,
        bool highlight = true)
    {
        var preferLastInner = direction is ListNavDirection.Up || (direction is ListNavDirection.Left && host.FlowDirection != FlowDirection.RightToLeft)
            || (direction is ListNavDirection.Right && host.FlowDirection == FlowDirection.RightToLeft);

        var container = GetOrRealizeContainer(host, targetIndex);
        if (container is not null)
        {
            CompleteNavigation(host, container, targetIndex, preferLastInner, useAnimatedScroll, usePulseHighlight, highlight);
            return;
        }

        // Virtualized ListViewBase: scroll item into view first so its container realizes in O(1), then focus + highlight.
        if (host is ListViewBase lvb && targetIndex >= 0 && targetIndex < lvb.Items.Count)
        {
            lvb.ScrollIntoView(lvb.Items[targetIndex]);
            host.DispatcherQueue?.TryEnqueue(() =>
            {
                var realized = lvb.ContainerFromIndex(targetIndex) as UIElement;
                if (realized is not null)
                {
                    CompleteNavigation(host, realized, targetIndex, preferLastInner, useAnimatedScroll, usePulseHighlight, highlight);
                }
            });
        }
    }

    private static void CompleteNavigation(
        FrameworkElement host,
        UIElement container,
        int targetIndex,
        bool preferLastInner,
        bool useAnimatedScroll,
        bool usePulseHighlight,
        bool highlight)
    {
        try
        {
            container.StartBringIntoView(new BringIntoViewOptions
            {
                AnimationDesired = useAnimatedScroll,
            });
        }
        catch
        {
        }

        if (host is ListViewBase lvb && lvb.SelectionMode != ListViewSelectionMode.None)
        {
            lvb.SelectedIndex = targetIndex;
        }

        var preferChildOverItemContainer = host is ListViewBase { SelectionMode: ListViewSelectionMode.None };
        FocusContainerOrChild(container, preferLastInner, preferChildOverItemContainer);

        if (highlight)
        {
            PlayLandedHighlight(host, container, usePulseHighlight);
        }
    }

    private static void FocusContainerOrChild(UIElement container, bool preferLast, bool preferChildOverItemContainer)
    {
        if (!preferChildOverItemContainer
            && container is Control ctrl
            && IsFocusableControl(ctrl)
            && ctrl.Focus(FocusState.Keyboard))
        {
            return;
        }

        var target = FindFocusableControl(container, preferLast);
        if (target is not null && target.Focus(FocusState.Keyboard))
        {
            return;
        }

        if (container is Control fallbackCtrl && IsFocusableControl(fallbackCtrl))
        {
            fallbackCtrl.Focus(FocusState.Keyboard);
        }
    }

    private static Control? FindFocusableControl(DependencyObject root, bool preferLast)
    {
        Control? candidate = null;
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(root);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (current is UIElement ui && ui.Visibility != Visibility.Visible)
            {
                continue;
            }

            if (!ReferenceEquals(current, root) && current is Control ctrl && IsFocusableControl(ctrl))
            {
                if (!preferLast)
                {
                    return ctrl;
                }

                candidate = ctrl;
            }

            var childCount = VisualTreeHelper.GetChildrenCount(current);
            for (var i = 0; i < childCount; i++)
            {
                queue.Enqueue(VisualTreeHelper.GetChild(current, i));
            }
        }

        return candidate;
    }

    private static bool IsFocusableControl(Control ctrl) =>
        ctrl.IsEnabled && ctrl.Visibility == Visibility.Visible && ctrl.IsTabStop;

    private static bool HasInnerFocusableCandidate(
        UIElement container,
        DependencyObject? focused,
        FocusNavigationDirection direction)
    {
        if (container is ListViewItem or GridViewItem)
        {
            if (VisualTreeHelper.GetParent(container) is DependencyObject parent)
            {
                // Keep ListViewItem/GridViewItem row-level unless SelectionMode=None has stacked controls.
                var grandParent = VisualTreeHelper.GetParent(parent);
                if (grandParent is not ListViewBase { SelectionMode: ListViewSelectionMode.None })
                {
                    return false;
                }
            }
            else
            {
                return false;
            }
        }

        try
        {
            var next = FocusManager.FindNextElement(
                direction,
                new FindNextElementOptions { SearchRoot = container });
            return next is not null
                && !ReferenceEquals(next, focused)
                && IsDescendantOf(next, container);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsDescendantOf(DependencyObject node, DependencyObject ancestor)
    {
        var current = node;
        while (current is not null)
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return false;
    }

    private static UIElement? GetOrRealizeContainer(FrameworkElement host, int index)
    {
        if (host is ItemsRepeater rep)
        {
            var existing = rep.TryGetElement(index);
            if (existing is not null)
            {
                return existing;
            }

            var created = rep.GetOrCreateElement(index);
            rep.UpdateLayout();
            return created;
        }

        if (host is ItemsControl ic)
        {
            return ic.ContainerFromIndex(index) as UIElement;
        }

        return null;
    }

    private static int GetItemCount(FrameworkElement host) => host switch
    {
        ItemsRepeater rep => rep.ItemsSourceView?.Count ?? 0,
        ItemsControl ic => ic.Items.Count,
        _ => 0,
    };

    private static bool TryFindCurrentItem(
        FrameworkElement host,
        DependencyObject? source,
        out int index,
        out UIElement? container)
    {
        index = -1;
        container = null;

        if (source is null)
        {
            return false;
        }

        if (host is ItemsRepeater rep)
        {
            var current = source;
            while (current is not null && !ReferenceEquals(current, rep))
            {
                if (current is UIElement ui)
                {
                    var idx = rep.GetElementIndex(ui);
                    if (idx >= 0)
                    {
                        index = idx;
                        container = ui;
                        return true;
                    }
                }

                current = VisualTreeHelper.GetParent(current);
            }

            return false;
        }

        if (host is ItemsControl ic)
        {
            var current = source;
            while (current is not null && !ReferenceEquals(current, ic))
            {
                var idx = ic.IndexFromContainer(current);
                if (idx >= 0 && current is UIElement ui)
                {
                    index = idx;
                    container = ui;
                    return true;
                }

                current = VisualTreeHelper.GetParent(current);
            }

            if (ic is ListViewBase lvb && lvb.SelectedIndex >= 0 && lvb.SelectedIndex < lvb.Items.Count)
            {
                index = lvb.SelectedIndex;
                container = lvb.ContainerFromIndex(index) as UIElement;
                return true;
            }
        }

        return false;
    }

    private static (ListNavLayout Layout, int ColumnCount) ResolveLayout(FrameworkElement host, UIElement? currentContainer)
    {
        if (host is ItemsRepeater rep)
        {
            if (rep.Layout is UniformGridLayout ugl)
            {
                var cols = ComputeUniformGridColumns(rep, ugl, currentContainer);
                return (ListNavLayout.Grid, cols);
            }

            if (rep.Layout is StackLayout sl)
            {
                return sl.Orientation == Orientation.Horizontal
                    ? (ListNavLayout.HorizontalList, 1)
                    : (ListNavLayout.VerticalList, 1);
            }

            return (ListNavLayout.VerticalList, 1);
        }

        if (host is GridView gv)
        {
            var cols = ComputeItemsControlGridColumns(gv, gv.ItemsPanelRoot as ItemsWrapGrid, currentContainer);
            return (ListNavLayout.Grid, cols);
        }

        if (host is ItemsControl ic)
        {
            var panel = ic.ItemsPanelRoot;
            if (panel is ItemsWrapGrid wrapGrid)
            {
                if (wrapGrid.Orientation == Orientation.Horizontal)
                {
                    var cols = ComputeItemsControlGridColumns(ic, wrapGrid, currentContainer);
                    return (ListNavLayout.Grid, cols);
                }

                return (ListNavLayout.HorizontalList, 1);
            }

            if (panel is StackPanel sp && sp.Orientation == Orientation.Horizontal)
            {
                return (ListNavLayout.HorizontalList, 1);
            }

            if (panel is CardGrid cg)
            {
                var width = cg.ActualWidth > 0 ? cg.ActualWidth : ic.ActualWidth;
                if (width > 0 && cg.MinColumnWidth > 0)
                {
                    var fit = (int)Math.Floor((width + cg.Spacing) / (cg.MinColumnWidth + cg.Spacing));
                    return (ListNavLayout.Grid, Math.Clamp(fit, 1, Math.Max(1, cg.MaxColumns)));
                }
            }
        }

        return (ListNavLayout.VerticalList, 1);
    }

    private static int ComputeUniformGridColumns(ItemsRepeater rep, UniformGridLayout ugl, UIElement? currentContainer)
    {
        var count = rep.ItemsSourceView?.Count ?? 0;
        var colsFromRow0 = CountRowZeroColumns(i => rep.TryGetElement(i), count);
        if (colsFromRow0 > 0)
        {
            return ugl.MaximumRowsOrColumns > 0
                ? Math.Min(colsFromRow0, ugl.MaximumRowsOrColumns)
                : colsFromRow0;
        }

        var itemWidth = ugl.MinItemWidth > 0
            ? ugl.MinItemWidth
            : (currentContainer is FrameworkElement fe && fe.ActualWidth > 0 ? fe.ActualWidth : 0);
        if (itemWidth > 0 && rep.ActualWidth > 0)
        {
            var spacing = Math.Max(0, ugl.MinColumnSpacing);
            var fit = Math.Max(1, (int)Math.Floor((rep.ActualWidth + spacing + 0.5) / (itemWidth + spacing)));
            return ugl.MaximumRowsOrColumns > 0
                ? Math.Min(fit, ugl.MaximumRowsOrColumns)
                : fit;
        }

        return 1;
    }

    private static int ComputeItemsControlGridColumns(ItemsControl ic, ItemsWrapGrid? wrapGrid, UIElement? currentContainer)
    {
        var count = ic.Items.Count;
        var colsFromRow0 = CountRowZeroColumns(i => ic.ContainerFromIndex(i) as UIElement, count);
        if (colsFromRow0 > 0)
        {
            return wrapGrid is not null && wrapGrid.MaximumRowsOrColumns > 0
                ? Math.Min(colsFromRow0, wrapGrid.MaximumRowsOrColumns)
                : colsFromRow0;
        }

        var panelWidth = wrapGrid?.ActualWidth > 0 ? wrapGrid.ActualWidth : ic.ActualWidth;
        var itemWidth = wrapGrid?.ItemWidth > 0
            ? wrapGrid.ItemWidth
            : (currentContainer is FrameworkElement fe && fe.ActualWidth > 0 ? fe.ActualWidth : 0);

        if (itemWidth > 0 && panelWidth > 0)
        {
            var fit = Math.Max(1, (int)Math.Floor((panelWidth + 0.5) / itemWidth));
            return wrapGrid is not null && wrapGrid.MaximumRowsOrColumns > 0
                ? Math.Min(fit, wrapGrid.MaximumRowsOrColumns)
                : fit;
        }

        return 1;
    }

    private static int CountRowZeroColumns(Func<int, UIElement?> getElement, int itemCount)
    {
        if (itemCount <= 1)
        {
            return itemCount;
        }

        if (getElement(0) is not FrameworkElement first || first.ActualWidth <= 0)
        {
            return 0;
        }

        var firstY = first.ActualOffset.Y;
        var limit = Math.Min(itemCount, 64);
        var cols = 1;
        for (var i = 1; i < limit; i++)
        {
            if (getElement(i) is not FrameworkElement el || el.ActualWidth <= 0)
            {
                break;
            }

            if (Math.Abs(el.ActualOffset.Y - firstY) <= 2.0f)
            {
                cols++;
            }
            else
            {
                break;
            }
        }

        return cols;
    }

    private static void PlayEdgeBump(FrameworkElement host, ListNavDirection direction)
    {
        var state = States.GetOrCreateValue(host);
        var now = DateTime.UtcNow;
        if (now - state.LastBumpUtc < BumpCooldown)
        {
            return;
        }

        state.LastBumpUtc = now;

        try
        {
            EnsureTranslationEnabled(host);
            var visual = ElementCompositionPreview.GetElementVisual(host);
            var compositor = visual.Compositor;

            var (vx, vy) = direction switch
            {
                ListNavDirection.Up => (0f, -155f),
                ListNavDirection.Down => (0f, 155f),
                ListNavDirection.Left => (-155f, 0f),
                ListNavDirection.Right => (155f, 0f),
                _ => (0f, 0f),
            };

            var spring = compositor.CreateSpringVector3Animation();
            spring.Target = "Translation";
            spring.InitialValue = Vector3.Zero;
            spring.FinalValue = Vector3.Zero;
            spring.InitialVelocity = new Vector3(vx, vy, 0f);
            spring.DampingRatio = 0.55f;
            spring.Period = BumpPeriod;

            var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
            visual.StartAnimation("Translation", spring);
            batch.End();
            batch.Completed += (_, _) =>
            {
                try
                {
                    visual.Properties.InsertVector3("Translation", Vector3.Zero);
                }
                catch
                {
                }
            };
        }
        catch
        {
        }
    }

    private static void PlayEdgeTint(FrameworkElement host, ListNavDirection direction)
    {
        var state = States.GetOrCreateValue(host);
        var now = DateTime.UtcNow;
        if (now - state.LastTintUtc < EdgeTintDuration)
        {
            return;
        }

        state.LastTintUtc = now;

        var width = (float)host.ActualWidth;
        var height = (float)host.ActualHeight;
        if (width <= 2f || height <= 2f)
        {
            return;
        }

        try
        {
            var hostVisual = ElementCompositionPreview.GetElementVisual(host);
            var compositor = hostVisual.Compositor;
            var accent = ResolveAccentColor();
            var startColor = Color.FromArgb(64, accent.R, accent.G, accent.B);
            var endColor = Color.FromArgb(0, accent.R, accent.G, accent.B);

            var thickness = 18f;
            var gradient = compositor.CreateLinearGradientBrush();
            gradient.ColorStops.Add(compositor.CreateColorGradientStop(0f, startColor));
            gradient.ColorStops.Add(compositor.CreateColorGradientStop(1f, endColor));

            Vector2 size;
            Vector3 offset;
            switch (direction)
            {
                case ListNavDirection.Up:
                    size = new Vector2(width, Math.Min(thickness, height));
                    offset = Vector3.Zero;
                    gradient.StartPoint = new Vector2(0.5f, 0f);
                    gradient.EndPoint = new Vector2(0.5f, 1f);
                    break;
                case ListNavDirection.Down:
                    var h = Math.Min(thickness, height);
                    size = new Vector2(width, h);
                    offset = new Vector3(0f, height - h, 0f);
                    gradient.StartPoint = new Vector2(0.5f, 1f);
                    gradient.EndPoint = new Vector2(0.5f, 0f);
                    break;
                case ListNavDirection.Left:
                    size = new Vector2(Math.Min(thickness, width), height);
                    offset = Vector3.Zero;
                    gradient.StartPoint = new Vector2(0f, 0.5f);
                    gradient.EndPoint = new Vector2(1f, 0.5f);
                    break;
                default:
                    var w = Math.Min(thickness, width);
                    size = new Vector2(w, height);
                    offset = new Vector3(width - w, 0f, 0f);
                    gradient.StartPoint = new Vector2(1f, 0.5f);
                    gradient.EndPoint = new Vector2(0f, 0.5f);
                    break;
            }

            var sprite = compositor.CreateSpriteVisual();
            sprite.Size = size;
            sprite.Offset = offset;
            sprite.Brush = gradient;
            sprite.Opacity = 1f;

            state.ActiveOverlay = sprite;
            ElementCompositionPreview.SetElementChildVisual(host, sprite);

            var fade = compositor.CreateScalarKeyFrameAnimation();
            fade.Duration = EdgeTintDuration;
            fade.InsertKeyFrame(0f, 1f);
            fade.InsertKeyFrame(1f, 0f, compositor.CreateLinearEasingFunction());

            var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
            sprite.StartAnimation(nameof(SpriteVisual.Opacity), fade);
            batch.End();
            batch.Completed += (_, _) =>
            {
                if (ReferenceEquals(state.ActiveOverlay, sprite))
                {
                    state.ActiveOverlay = null;
                    try
                    {
                        ElementCompositionPreview.SetElementChildVisual(host, null);
                    }
                    catch
                    {
                    }
                }
            };
        }
        catch
        {
        }
    }

    private static void PlayLandedHighlight(FrameworkElement host, UIElement container, bool usePulse)
    {
        if (container is not FrameworkElement fe)
        {
            return;
        }

        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(fe);
            var compositor = visual.Compositor;
            var accent = ResolveAccentColor();
            var width = (float)Math.Max(1.0, fe.ActualWidth);
            var height = (float)Math.Max(1.0, fe.ActualHeight);

            var overlay = compositor.CreateSpriteVisual();
            overlay.Size = new Vector2(width, height);
            overlay.Brush = compositor.CreateColorBrush(Color.FromArgb(48, accent.R, accent.G, accent.B));
            overlay.Opacity = 1f;

            ElementCompositionPreview.SetElementChildVisual(fe, overlay);

            var duration = usePulse ? HighlightPulseDuration : HighlightFadeDuration;
            var fade = compositor.CreateScalarKeyFrameAnimation();
            fade.Duration = duration;
            fade.InsertKeyFrame(0f, 1f);
            fade.InsertKeyFrame(1f, 0f, compositor.CreateLinearEasingFunction());

            var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
            overlay.StartAnimation(nameof(SpriteVisual.Opacity), fade);

            if (usePulse)
            {
                visual.CenterPoint = new Vector3(width * 0.5f, height * 0.5f, 0f);
                var scale = compositor.CreateVector3KeyFrameAnimation();
                scale.Duration = duration;
                scale.InsertKeyFrame(0f, Vector3.One);
                scale.InsertKeyFrame(0.35f, new Vector3(1.015f, 1.015f, 1f));
                scale.InsertKeyFrame(1f, Vector3.One);
                visual.StartAnimation(nameof(Visual.Scale), scale);
            }

            batch.End();
            batch.Completed += (_, _) =>
            {
                try
                {
                    if (ReferenceEquals(ElementCompositionPreview.GetElementChildVisual(fe), overlay))
                    {
                        ElementCompositionPreview.SetElementChildVisual(fe, null);
                    }

                    if (usePulse)
                    {
                        visual.Scale = Vector3.One;
                    }
                }
                catch
                {
                }
            };
        }
        catch
        {
        }
    }

    private static void ClearHostOverlay(FrameworkElement host, HostState state)
    {
        state.ActiveOverlay = null;
        try
        {
            ElementCompositionPreview.SetElementChildVisual(host, null);
        }
        catch
        {
        }
    }

    private static Color ResolveAccentColor()
    {
        try
        {
            if (new AccessibilitySettings().HighContrast)
            {
                return UiSettings.UIElementColor(UIElementType.Highlight);
            }

            return UiSettings.GetColorValue(UIColorType.Accent);
        }
        catch
        {
        }

        try
        {
            if (Application.Current?.Resources.TryGetValue("SystemAccentColor", out var value) == true
                && value is Color accent)
            {
                return accent;
            }
        }
        catch
        {
        }

        return Colors.DodgerBlue;
    }

    private static bool IsReduceMotionEnabled()
    {
        var windowsAnimations = true;
        try
        {
            windowsAnimations = UiSettings.AnimationsEnabled;
        }
        catch
        {
        }

        if (!windowsAnimations)
        {
            return true;
        }

        try
        {
            return AppearanceMath.ReducedMotion(AppServices.Shell.State.Appearance.Motion, windowsAnimations);
        }
        catch
        {
            return !windowsAnimations;
        }
    }

    private static bool IsInsideArrowConsumingEditor(DependencyObject? source, UIElement? container)
    {
        var current = source;
        while (current is not null)
        {
            if (current is TextBox or PasswordBox or RichEditBox or AutoSuggestBox or NumberBox or ComboBox or Slider or TimePicker or DatePicker)
            {
                return true;
            }

            if (ReferenceEquals(current, container))
            {
                break;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return false;
    }

    private static bool IsKeyDown(VirtualKey key)
    {
        try
        {
            var state = InputKeyboardSource.GetKeyStateForCurrentThread(key);
            return (state & CoreVirtualKeyStates.Down) == CoreVirtualKeyStates.Down;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryMapDirection(
        VirtualKey key,
        out ListNavDirection direction,
        out FocusNavigationDirection focusDirection)
    {
        switch (key)
        {
            case VirtualKey.Up:
                direction = ListNavDirection.Up;
                focusDirection = FocusNavigationDirection.Up;
                return true;
            case VirtualKey.Down:
                direction = ListNavDirection.Down;
                focusDirection = FocusNavigationDirection.Down;
                return true;
            case VirtualKey.Left:
                direction = ListNavDirection.Left;
                focusDirection = FocusNavigationDirection.Left;
                return true;
            case VirtualKey.Right:
                direction = ListNavDirection.Right;
                focusDirection = FocusNavigationDirection.Right;
                return true;
            default:
                direction = default;
                focusDirection = default;
                return false;
        }
    }

    private sealed class HostState
    {
        public bool Attached { get; set; }
        public DateTime LastBumpUtc { get; set; }
        public DateTime LastTintUtc { get; set; }
        public SpriteVisual? ActiveOverlay { get; set; }
    }
}
