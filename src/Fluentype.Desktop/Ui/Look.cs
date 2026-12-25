using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Fluentype.Desktop.Ui;

internal static class Look
{
    public static readonly IBrush Accent = new SolidColorBrush(Color.FromRgb(22, 128, 92));
    public static readonly IBrush AddedBack = new SolidColorBrush(Color.FromRgb(214, 245, 226));
    public static readonly IBrush AddedFore = new SolidColorBrush(Color.FromRgb(10, 100, 50));
    public static readonly IBrush RemovedBack = new SolidColorBrush(Color.FromRgb(253, 222, 222));
    public static readonly IBrush RemovedFore = new SolidColorBrush(Color.FromRgb(170, 40, 40));
    public static readonly IBrush Muted = new SolidColorBrush(Color.FromRgb(105, 105, 110));
    public static readonly IBrush Text = new SolidColorBrush(Color.FromRgb(30, 30, 35));
    public static readonly IBrush Panel = new SolidColorBrush(Color.FromRgb(248, 248, 250));
    public static readonly IBrush Border = new SolidColorBrush(Color.FromRgb(200, 200, 205));
    public static readonly IBrush Error = new SolidColorBrush(Color.FromRgb(160, 30, 30));
    public static readonly IBrush PredictFore = new SolidColorBrush(Color.FromRgb(40, 80, 160));

    /// <summary>Places a window of the given size (in DIPs) near a screen point, kept inside that screen.</summary>
    public static PixelPoint Near(Window w, PixelPoint anchor, double width, double height, int below = 12)
    {
        var screen = w.Screens.ScreenFromPoint(anchor) ?? w.Screens.Primary;
        if (screen is null) return anchor;
        var area = screen.WorkingArea;
        int pw = (int)(width * screen.Scaling), ph = (int)(height * screen.Scaling);
        int x = Math.Clamp(anchor.X - 20, area.X + 8, Math.Max(area.X + 8, area.Right - pw - 8));
        int y = anchor.Y + below;
        if (y + ph > area.Bottom - 8) y = Math.Max(area.Y + 8, anchor.Y - ph - 28);
        return new PixelPoint(x, y);
    }

    public static Window Popup(string title) => new()
    {
        Title = title,
        WindowDecorations = WindowDecorations.None,
        ShowInTaskbar = false,
        Topmost = true,
        CanResize = false,
        WindowStartupLocation = WindowStartupLocation.Manual,
        Background = Brushes.White,
    };
}
