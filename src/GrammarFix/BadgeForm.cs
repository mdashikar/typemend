using System.Drawing.Drawing2D;

namespace GrammarFix;

/// <summary>Small round marker shown at the corner of the box being typed in: red with the issue count, or a green tick.
/// It never takes focus away from the app.</summary>
internal sealed class BadgeForm : Form
{
    private int _count = -1;
    private bool _checking;
    public event Action? BadgeClicked;

    public BadgeForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        var d = (int)Math.Round(22 * DeviceDpi / 96.0);
        Size = new Size(d, d);
        BackColor = Color.Magenta;
        TransparencyKey = Color.Magenta;
        Cursor = Cursors.Hand;
        DoubleBuffered = true;
        var tip = new ToolTip();
        tip.SetToolTip(this, "GrammarFix: click to see fixes");
        Click += (_, _) => BadgeClicked?.Invoke();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 /* WS_EX_NOACTIVATE */ | 0x00000080 /* WS_EX_TOOLWINDOW */ | 0x00000008 /* WS_EX_TOPMOST */;
            return cp;
        }
    }

    protected override void WndProc(ref Message m)
    {
        const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3;
        if (m.Msg == WM_MOUSEACTIVATE) { m.Result = (IntPtr)MA_NOACTIVATE; return; }
        base.WndProc(ref m);
    }

    public void SetState(int count, bool checking)
    {
        if (count == _count && checking == _checking) return;
        _count = count;
        _checking = checking;
        Invalidate();
    }

    public int Count => _count;

    /// <summary>Puts the badge just inside the bottom-right corner of the text box.</summary>
    public void PlaceAt(Rectangle box)
    {
        if (box.IsEmpty) return;
        int x = box.Right - Width - 6, y = box.Bottom - Height - 4;
        if (box.Height < Height + 8) y = box.Top + (box.Height - Height) / 2;
        var p = new Point(x, y);
        if (Location != p) Location = p;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new Rectangle(1, 1, Width - 3, Height - 3);
        var color = _checking ? Color.FromArgb(150, 150, 155) : _count > 0 ? Color.FromArgb(214, 60, 60) : Color.FromArgb(22, 128, 92);
        using (var b = new SolidBrush(color)) g.FillEllipse(b, rect);
        if (_count > 0 && !_checking)
        {
            var s = _count > 9 ? "9+" : _count.ToString();
            using var f = new Font("Segoe UI", Height * 0.42f, FontStyle.Bold, GraphicsUnit.Pixel);
            TextRenderer.DrawText(g, s, f, rect, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        else if (!_checking)
        {
            using var p = new Pen(Color.White, Math.Max(2f, Width / 9f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLines(p, new[] { new PointF(Width * .28f, Height * .52f), new PointF(Width * .44f, Height * .68f), new PointF(Width * .72f, Height * .34f) });
        }
    }
}
