using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Fluentype.Core;

namespace Fluentype.Desktop.Ui;

/// <summary>The corrected text (or a predicted continuation) shown just above the box you type in; Tab applies it.</summary>
internal sealed class StripWindow : Window
{
    private readonly TextBlock _text = new() { FontSize = 14, Foreground = Look.Text, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 640, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _hint = new() { FontSize = 11, Foreground = Look.Accent, VerticalAlignment = VerticalAlignment.Center };

    public event Action? StripClicked;

    public StripWindow()
    {
        Title = "Fluentype suggestion";
        WindowDecorations = WindowDecorations.None;
        ShowInTaskbar = false;
        ShowActivated = false;   // never take focus from the app you're typing in
        Topmost = true;
        CanResize = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Background = Look.Border;
        var hintBox = new Border { Background = Look.AddedBack, CornerRadius = new CornerRadius(3), Padding = new Thickness(6, 2), Margin = new Thickness(14, 0, 0, 0), Child = _hint };
        var row = new DockPanel { Background = Brushes.White, Margin = new Thickness(1) };
        var inner = new DockPanel { Margin = new Thickness(10, 6) };
        DockPanel.SetDock(hintBox, Dock.Right);
        inner.Children.Add(hintBox);
        inner.Children.Add(_text);
        row.Children.Add(inner);
        Content = row;
        PointerPressed += (_, _) => StripClicked?.Invoke();
    }

    public void ShowFixes(IReadOnlyList<Segment> segments, PixelRect box) => Show(segments, box, predict: false);

    public void ShowPrediction(string typed, string continuation, PixelRect box)
    {
        var tail = typed.Length > 40 ? "…" + typed[^40..] : typed;
        Show(new[] { new Segment(tail, SegmentKind.Same), new Segment(continuation, SegmentKind.Added) }, box, predict: true);
    }

    private void Show(IReadOnlyList<Segment> segments, PixelRect box, bool predict)
    {
        _hint.Text = predict ? "Tab to accept" : "Tab to apply";
        var inlines = new InlineCollection();
        foreach (var seg in segments.Where(s => s.Kind != SegmentKind.Removed))
        {
            var text = seg.Text.Replace('\n', ' ');
            inlines.Add(predict
                ? seg.Kind == SegmentKind.Added
                    ? new Run(text) { Foreground = Look.PredictFore, FontStyle = FontStyle.Italic }
                    : new Run(text) { Foreground = Look.Muted }
                : seg.Kind == SegmentKind.Added
                    ? new Run(text) { Foreground = Look.AddedFore, FontWeight = FontWeight.Bold }
                    : new Run(text));
        }
        _text.Inlines = inlines;
        if (!IsVisible) Show();
        // Above the box; below it when there's no room above.
        var scale = (Screens.ScreenFromPoint(box.TopLeft) ?? Screens.Primary)?.Scaling ?? 1;
        Measure(Size.Infinity);
        var height = DesiredSize.Height is > 10 and < 200 ? DesiredSize.Height : 34;
        int h = (int)(height * scale);
        int y = box.Y - h - 4;
        var area = (Screens.ScreenFromPoint(box.TopLeft) ?? Screens.Primary)?.WorkingArea;
        if (area is { } a && y < a.Y) y = box.Bottom + 4;
        Position = new PixelPoint(box.X, y);
    }
}

/// <summary>The small issue count shown at the corner of the box you type in.</summary>
internal sealed class BadgeWindow : Window
{
    private readonly Border _dot = new() { CornerRadius = new CornerRadius(11), Width = 22, Height = 22 };
    private readonly TextBlock _count = new() { Foreground = Brushes.White, FontSize = 11, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

    public event Action? BadgeClicked;

    public BadgeWindow()
    {
        Title = "Fluentype";
        WindowDecorations = WindowDecorations.None;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        CanResize = false;
        Width = 22; Height = 22;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Background = Brushes.Transparent;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        _dot.Child = _count;
        Content = _dot;
        PointerPressed += (_, _) => BadgeClicked?.Invoke();
        ToolTip.SetTip(this, "Click to see the fixes");
    }

    public void SetCount(int n)
    {
        _dot.Background = n == 0 ? Look.Accent : new SolidColorBrush(Color.FromRgb(214, 64, 69));
        _count.Text = n == 0 ? "✓" : n > 9 ? "9+" : n.ToString();
    }

    /// <summary>Bottom-right corner of the box.</summary>
    public void PlaceAt(PixelRect box)
    {
        if (box.Width == 0 && box.Height == 0) return;
        var scale = (Screens.ScreenFromPoint(box.TopLeft) ?? Screens.Primary)?.Scaling ?? 1;
        int size = (int)(22 * scale);
        Position = new PixelPoint(box.Right - size - 6, box.Bottom - size - 6);
    }
}
