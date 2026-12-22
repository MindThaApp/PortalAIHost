using System.Globalization;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Portal.AiHost.Core.Shell;
using PortalAIHost.App.ViewModels;
using Windows.Foundation;
using Windows.Graphics.Imaging;

namespace PortalAIHost.App.Services;

/// <summary>
/// Check runs only (--contrast-check): draws every page, takes the real pixels of each visible text and icon and writes contrast.txt into the
/// state folder. It repeats this after live switches of theme. The run ends with one line, "CONTRAST PASS" or "CONTRAST FAIL".
/// </summary>
public sealed class ContrastCheck(MainWindow window, FrameworkElement root, ShellViewModel shell)
{
    private const double Scale = 2;

    private static readonly string[] Pages =
    [
        "home",
        "models",
        "models/downloads",
        "apps",
        "devices",
        "tryit",
        "homelab",
        "suiteapps",
        "settings",
        "about",
        "whatsnew",
    ];

    private readonly List<string> _failures = [];
    private readonly List<string> _notes = [];
    private readonly HashSet<string> _seen = [];
    private string _pictures = "";
    private int _pictureCount;
    private int _checked;
    private int _disabled;
    private int _clipped;
    private string _stage = "";
    private bool _dark;

    private uint Base => _dark ? 0x202020u : 0xF3F3F3u;

    public async Task RunAsync(string folder)
    {
        var report = Path.Combine(folder, "contrast.txt");
        _pictures = Directory.CreateDirectory(Path.Combine(folder, "contrast-pictures")).FullName;
        try
        {
            if (!shell.Connected)
            {
                await shell.InitializeAsync();
            }

            var startTheme = shell.State.Appearance.Theme switch
            {
                ThemeChoice.Light => ThemeChoice.Light,
                ThemeChoice.Dark => ThemeChoice.Dark,
                _ => root.ActualTheme == ElementTheme.Dark ? ThemeChoice.Dark : ThemeChoice.Light,
            };
            var other = startTheme == ThemeChoice.Dark ? ThemeChoice.Light : ThemeChoice.Dark;

            await StageAsync("start", startTheme);
            ApplyTheme(other);
            await StageAsync("live theme", other);
            ApplyTheme(startTheme);
            await StageAsync("live back", startTheme);
        }
        catch (Exception ex)
        {
            _failures.Add("CHECK STOPPED: " + ex);
        }

        var lines = new List<string> { "windows=" + Application.Current.RequestedTheme };
        lines.AddRange(_failures);
        lines.AddRange(_notes);
        lines.Add(string.Create(CultureInfo.InvariantCulture, $"checked={_checked} failed={_failures.Count} disabled={_disabled} outOfView={_clipped}"));
        lines.Add(_failures.Count == 0 && _checked > 0 ? "CONTRAST PASS" : "CONTRAST FAIL");
        var part = report + ".part";
        await File.WriteAllLinesAsync(part, lines);
        File.Move(part, report);
    }

    private void ApplyTheme(ThemeChoice theme)
    {
        var updated = shell.State.Appearance with { Theme = theme };
        shell.State.SaveAppearance(updated);
        window.Apply(updated);
    }

    private async Task StageAsync(string name, ThemeChoice theme)
    {
        _dark = theme == ThemeChoice.Dark;
        _stage = $"{name}/{theme}";
        CheckWindowButtons();
        foreach (var tag in Pages)
        {
            try
            {
                window.ShowPageForCheck(tag);
            }
            catch (Exception ex)
            {
                _failures.Add($"FAIL {_stage} {tag}: {ex.GetType().Name}: {ex.Message.ReplaceLineEndings(" ")}");
                continue;
            }

            if (tag == "settings")
            {
                await CheckPageAsync("settings");
                foreach (var topic in SettingsSections.Pages)
                {
                    try
                    {
                        window.ShowPageForCheck("settings/" + topic);
                    }
                    catch (Exception ex)
                    {
                        _failures.Add($"FAIL {_stage} settings-{topic}: {ex.GetType().Name}: {ex.Message.ReplaceLineEndings(" ")}");
                        continue;
                    }

                    await CheckPageAsync("settings-" + topic);
                }
            }
            else
            {
                await CheckPageAsync(tag.Replace('/', '-'));
            }
        }

        await CheckPopupsAsync();
    }

    private void CheckWindowButtons()
    {
        var bar = window.AppWindow.TitleBar;
        _checked++;
        if (bar.ButtonForegroundColor is not { } ink)
        {
            _failures.Add($"FAIL {_stage} window buttons: no colour set");
            return;
        }

        var ratio = PixelContrast.Ratio((uint)(ink.R << 16 | ink.G << 8 | ink.B), Base);
        if (ratio < PixelContrast.TextMinimum)
        {
            _failures.Add(string.Create(CultureInfo.InvariantCulture, $"FAIL {_stage} window buttons #{ink.R:X2}{ink.G:X2}{ink.B:X2} on {PixelReading.Hex(Base)} {ratio:F2}"));
        }
    }

    private async Task CheckPageAsync(string page)
    {
        await Task.Delay(700); // page entrance transitions end first
        root.UpdateLayout();
        await CheckTreeAsync(page, root);
    }

    private async Task CheckPopupsAsync()
    {
        foreach (var (name, open) in window.PopupsForCheck())
        {
            var close = open();
            await Task.Delay(900);
            var popups = VisualTreeHelper.GetOpenPopupsForXamlRoot(root.XamlRoot);
            if (window.OverlayForCheck is { } overlay)
            {
                await CheckTreeAsync(name, overlay);
            }
            else if (popups.Count == 0)
            {
                _failures.Add($"FAIL {_stage} {name}: did not open");
            }

            foreach (var popup in popups)
            {
                if (popup.Child is FrameworkElement child && child.ActualWidth > 0)
                {
                    await CheckTreeAsync(name, child);
                }
            }

            close();
            await Task.Delay(400);
        }
    }

    private sealed record Spot(FrameworkElement Element, FrameworkElement Surface, Rect Box, string Name, double Minimum, bool Enabled, bool JudgeSurface);

    private async Task CheckTreeAsync(string page, FrameworkElement top)
    {
        var spots = new List<Spot>();
        if (top is not Panel && FirstPanel(top) is { } inner)
        {
            top = inner;
        }

        Collect(top, top, new Rect(0, 0, top.ActualWidth, top.ActualHeight), enabled: true, ownScroll: false, judge: true, spots);
        foreach (var group in spots.GroupBy(s => s.Surface))
        {
            var surface = group.Key;
            // A picture covers only what is drawn, so a panel without a background would come out cropped. The page colour behind it keeps the full size.
            var panel = surface as Panel;
            var background = panel?.Background;
            if (panel is not null && background is not SolidColorBrush { Color.A: 255, Opacity: 1 })
            {
                panel.Background = new SolidColorBrush(Colour(0xFF000000 | Base));
            }

            var bitmap = new RenderTargetBitmap();
            await bitmap.RenderAsync(surface, (int)Math.Ceiling(surface.ActualWidth * Scale), (int)Math.Ceiling(surface.ActualHeight * Scale));
            var buffer = await bitmap.GetPixelsAsync();
            var pixels = new byte[buffer.Length];
            using (var reader = Windows.Storage.Streams.DataReader.FromBuffer(buffer))
            {
                reader.ReadBytes(pixels);
            }

            if (panel is not null && !ReferenceEquals(panel.Background, background))
            {
                panel.Background = background;
            }

            var sx = bitmap.PixelWidth / surface.ActualWidth;
            var sy = bitmap.PixelHeight / surface.ActualHeight;
            var before = _failures.Count;
            foreach (var spot in group)
            {
                Judge(page, spot, pixels, bitmap, sx, sy);
            }

            if (_failures.Count > before && _pictureCount < 40)
            {
                await SavePictureAsync($"{++_pictureCount:00}-{page}-{_stage}", pixels, bitmap);
            }
        }
    }

    private static Windows.UI.Color Colour(uint argb) =>
        Windows.UI.Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    private static uint? WantedInk(FrameworkElement element)
    {
        var brush = element switch { TextBlock block => block.Foreground, IconElement icon => icon.Foreground, Control control => control.Foreground, _ => null };
        if (brush is not SolidColorBrush { Color: var colour } solid)
        {
            return null;
        }

        var opacity = solid.Opacity;
        for (DependencyObject? node = element; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is UIElement ui)
            {
                opacity *= ui.Opacity;
            }
        }

        return (uint)Math.Round(colour.A * opacity) << 24 | (uint)colour.R << 16 | (uint)colour.G << 8 | colour.B;
    }

    /// <summary>Keeps a picture of a surface with a failure, so the report can be looked at.</summary>
    private async Task SavePictureAsync(string name, byte[] pixels, RenderTargetBitmap bitmap)
    {
        using var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, 96, 96, pixels);
        await encoder.FlushAsync();
        await using var file = new FileStream(Path.Combine(_pictures, name.Replace('/', '-') + ".png"), FileMode.CreateNew);
        await stream.AsStreamForRead().CopyToAsync(file);
    }

    private void Judge(string page, Spot spot, byte[] pixels, RenderTargetBitmap bitmap, double sx, double sy)
    {
        var reading = PixelContrast.Read(pixels, bitmap.PixelWidth, bitmap.PixelHeight,
            (int)Math.Floor(spot.Box.X * sx), (int)Math.Floor(spot.Box.Y * sy), (int)Math.Ceiling(spot.Box.Width * sx), (int)Math.Ceiling(spot.Box.Height * sy), Base);
        if (reading is not { } found)
        {
            return;
        }

        if (WantedInk(spot.Element) is { } wanted)
        {
            found = PixelContrast.WithFullInk(found, wanted);
        }

        var text = string.Create(CultureInfo.InvariantCulture, $"{page} {spot.Name} at {spot.Box.X:F0},{spot.Box.Y:F0} {PixelReading.Hex(found.Ink)} on {PixelReading.Hex(found.Background)} {found.Ratio:F2}");
        if (!spot.Enabled)
        {
            _disabled++;
            if (_seen.Add(page + spot.Name + _stage))
            {
                _notes.Add($"disabled {_stage} {text}");
            }

            return;
        }

        _checked++;
        if (found.Ratio < spot.Minimum)
        {
            if (_seen.Add(_stage + text))
            {
                _failures.Add(string.Create(CultureInfo.InvariantCulture, $"FAIL {_stage} {text} (needs {spot.Minimum:F1})"));
            }
        }
        else if (spot.JudgeSurface && PixelContrast.IsOtherThemeSurface(found.Background, _dark))
        {
            if (_seen.Add(_stage + text))
            {
                _failures.Add($"FAIL {_stage} {text} (surface of the other theme)");
            }
        }
    }

    // Content of a page's own scroll viewer is drawn whole, so what is below the fold is checked too. Lists and text boxes are read as shown.
    private void Collect(DependencyObject node, FrameworkElement surface, Rect clip, bool enabled, bool ownScroll, bool judge, List<Spot> spots)
    {
        if (node is UIElement ui && (ui.Visibility != Visibility.Visible || ui.Opacity < 0.05))
        {
            return;
        }

        if (node is Control control)
        {
            enabled &= control.IsEnabled;
            if (control is ItemsControl or TextBox or PasswordBox)
            {
                ownScroll = true;
            }
        }

        if (node is FrameworkElement element)
        {
            if (Describe(element) is { } what)
            {
                Add(element, surface, clip, what.Name, what.Minimum, enabled, judge, spots);
                if (element is not (TextBox or PasswordBox))
                {
                    return;
                }
            }

            if (element is ScrollViewer scroller)
            {
                if (!ownScroll && scroller.Content is FrameworkElement { ActualWidth: > 0, ActualHeight: > 0 } content)
                {
                    CollectWhole(content, enabled, judge, spots);
                    return;
                }

                clip.Intersect(BoxOf(element, surface));
                if (clip.IsEmpty)
                {
                    return;
                }
            }
        }

        var count = VisualTreeHelper.GetChildrenCount(node);
        for (var i = 0; i < count; i++)
        {
            Collect(VisualTreeHelper.GetChild(node, i), surface, clip, enabled, ownScroll, judge, spots);
        }
    }

    // A picture is at most 4096 pixels high; a longer page is drawn part by part to keep its text sharp.
    private void CollectWhole(FrameworkElement content, bool enabled, bool judge, List<Spot> spots)
    {
        if (content is Panel panel && content.ActualHeight * Scale > 4000)
        {
            foreach (var child in panel.Children)
            {
                if (child is FrameworkElement { Visibility: Visibility.Visible, ActualWidth: > 0, ActualHeight: > 0 } part)
                {
                    CollectWhole(part, enabled, judge, spots);
                }
            }

            return;
        }

        Collect(content, content, new Rect(0, 0, content.ActualWidth, content.ActualHeight), enabled, true, judge, spots);
    }

    private static Panel? FirstPanel(DependencyObject node)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is Panel { ActualWidth: > 0, ActualHeight: > 0 } panel)
            {
                return panel;
            }

            if (FirstPanel(child) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static (string Name, double Minimum)? Describe(FrameworkElement element)
    {
        switch (element)
        {
            case TextBlock { Text.Length: > 0 } block when !string.IsNullOrWhiteSpace(block.Text):
                if (block.Text.All(c => c is >= '\uE000' and <= '\uF8FF'))
                {
                    return ($"icon U+{(int)block.Text[0]:X4}{NameOf(block)}", PixelContrast.LargeMinimum);
                }

                var large = block.FontSize >= 24 || (block.FontSize >= 18.66 && block.FontWeight.Weight >= FontWeights.SemiBold.Weight);
                return ($"\"{Short(block.Text)}\"{NameOf(block)}", large ? PixelContrast.LargeMinimum : PixelContrast.TextMinimum);
            case TextBox { Text.Length: > 0 } box:
                return ($"typed \"{Short(box.Text)}\"{NameOf(box)}", PixelContrast.TextMinimum);
            case FontIcon icon:
                return ($"icon U+{(icon.Glyph.Length > 0 ? (int)icon.Glyph[0] : 0):X4}{NameOf(icon)}", PixelContrast.LargeMinimum);
            case IconElement icon:
                return (icon.GetType().Name + NameOf(icon), PixelContrast.LargeMinimum);
            default:
                return null;
        }
    }

    private void Add(FrameworkElement element, FrameworkElement surface, Rect clip, string name, double minimum, bool enabled, bool judge, List<Spot> spots)
    {
        var part = element is TextBox ? FindPart(element, "ContentElement") ?? element : element;
        if (part.ActualWidth < 1 || part.ActualHeight < 1)
        {
            return;
        }

        var box = BoxOf(part, surface);
        var shown = box;
        shown.Intersect(clip);
        if (shown.IsEmpty || shown.Width * shown.Height < box.Width * box.Height / 2)
        {
            _clipped++;
            return;
        }

        // A filled icon can cover most of its box, so only text tells the colour of the surface.
        spots.Add(new Spot(element, surface, shown, name, minimum, enabled, judge && element is not IconElement && !name.StartsWith("icon", StringComparison.Ordinal)));
    }

    private static Rect BoxOf(FrameworkElement element, FrameworkElement surface) =>
        ReferenceEquals(element, surface)
            ? new Rect(0, 0, element.ActualWidth, element.ActualHeight)
            : element.TransformToVisual(surface).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));

    private static FrameworkElement? FindPart(DependencyObject node, string name)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node, i);
            if (child is FrameworkElement element && element.Name == name)
            {
                return element;
            }

            if (FindPart(child, name) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static string NameOf(FrameworkElement element)
    {
        for (DependencyObject? node = element; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is FrameworkElement { Name.Length: > 0 } named)
            {
                return " in " + named.Name;
            }
        }

        return "";
    }

    private static string Short(string text)
    {
        var line = text.ReplaceLineEndings(" ");
        return line.Length <= 32 ? line : line[..32] + "...";
    }
}
