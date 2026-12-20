using System.Drawing.Drawing2D;

namespace GrammarFix;

internal static class AppIcon
{
    private static Icon? _icon;

    public static Icon Get()
    {
        if (_icon is not null) return _icon;
        try
        {
            using var s = typeof(AppIcon).Assembly.GetManifestResourceStream("GrammarFix.app.ico");
            if (s is not null) return _icon = new Icon(s, SystemInformation.SmallIconSize);
        }
        catch { }
        return _icon = Draw();
    }

    private static Icon Draw()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var b = new SolidBrush(Color.FromArgb(22, 128, 92));
            g.FillEllipse(b, 1, 1, 30, 30);
            using var p = new Pen(Color.White, 4) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLines(p, new[] { new Point(9, 17), new Point(14, 22), new Point(23, 10) });
        }
        return Icon.FromHandle(bmp.GetHicon());
    }
}
