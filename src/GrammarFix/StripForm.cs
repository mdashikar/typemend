using GrammarFix.Core;

namespace GrammarFix;

/// <summary>One-line suggestion shown just above the box being typed in: the corrected text with the
/// changed words in green, and a "Tab" hint. Never takes focus.</summary>
internal sealed class StripForm : Form
{
    private IReadOnlyList<Segment> _segments = Array.Empty<Segment>();
    private readonly Font _font = new("Segoe UI", 10f);
    private readonly Font _bold = new("Segoe UI", 10f, FontStyle.Bold);
    private readonly Font _hint = new("Segoe UI", 8.5f);
    private string _hintText = "Tab to apply";
    private readonly Font _italic = new("Segoe UI", 10f, FontStyle.Italic);

    public event Action? StripClicked;

    public StripForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.FromArgb(250, 250, 252);
        DoubleBuffered = true;
        Cursor = Cursors.Hand;
        Click += (_, _) => StripClicked?.Invoke();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 | 0x00000080 | 0x00000008; // NOACTIVATE | TOOLWINDOW | TOPMOST
            cp.ClassStyle |= 0x00020000; // drop shadow
            return cp;
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x21) { m.Result = (IntPtr)3; return; } // WM_MOUSEACTIVATE -> MA_NOACTIVATE
        base.WndProc(ref m);
    }

    /// <summary>Shows the corrected text above <paramref name="box"/>.</summary>
    /// <summary>Shows a predicted continuation: the end of what was typed, then the suggestion.</summary>
    public void ShowPrediction(string typed, string continuation, Rectangle box)
    {
        var tail = typed.Length > 40 ? "…" + typed[^40..] : typed;
        // Removed = typed (drawn grey), Added = prediction (drawn italic) in prediction mode.
        ShowFor(new[] { new Segment(tail, SegmentKind.Same), new Segment(continuation, SegmentKind.Added) }, box, predict: true);
    }

    private bool _predict;

    public void ShowFor(IReadOnlyList<Segment> segments, Rectangle box, bool predict = false)
    {
        _predict = predict;
        _hintText = predict ? "Tab to accept" : "Tab to apply";
        _segments = segments.Where(s => s.Kind != SegmentKind.Removed).ToList();
        var scale = DeviceDpi / 96.0;
        int width = (int)Math.Clamp(box.Width, 260 * scale, 560 * scale);
        int height = (int)(30 * scale);
        int x = box.Left;
        int y = box.Top - height - (int)(4 * scale);
        var area = Screen.FromRectangle(box).WorkingArea;
        if (y < area.Top) y = box.Bottom + (int)(4 * scale);
        x = Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - width));
        Bounds = new Rectangle(x, y, width, height);
        Invalidate();
        if (!Visible) Show();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        using (var border = new Pen(Color.FromArgb(200, 200, 205))) g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);

        var Hint = _hintText;
        var hintSize = TextRenderer.MeasureText(g, Hint, _hint);
        int hintX = Width - hintSize.Width - 10;
        var hintRect = new Rectangle(hintX - 4, (Height - hintSize.Height) / 2 - 1, hintSize.Width + 8, hintSize.Height + 2);
        using (var hb = new SolidBrush(Color.FromArgb(232, 240, 236))) g.FillRectangle(hb, hintRect);
        TextRenderer.DrawText(g, Hint, _hint, new Point(hintX, (Height - hintSize.Height) / 2), Color.FromArgb(22, 110, 80));

        int x = 10, limit = hintX - 14;
        var flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        foreach (var seg in _segments)
        {
            var text = seg.Text.Replace("\r", " ").Replace("\n", " ");
            var font = seg.Kind == SegmentKind.Added ? (_predict ? _italic : _bold) : _font;
            var color = _predict
                ? (seg.Kind == SegmentKind.Added ? Color.FromArgb(40, 80, 160) : Color.FromArgb(130, 130, 135))
                : (seg.Kind == SegmentKind.Added ? Color.FromArgb(10, 120, 60) : Color.FromArgb(40, 40, 45));
            var size = TextRenderer.MeasureText(g, text, font, Size.Empty, flags);
            int y = (Height - size.Height) / 2;
            if (x + size.Width > limit)
            {
                TextRenderer.DrawText(g, text, font, new Rectangle(x, y, Math.Max(0, limit - x), size.Height), color,
                    flags | TextFormatFlags.EndEllipsis);
                break;
            }
            TextRenderer.DrawText(g, text, font, new Point(x, y), color, flags);
            x += size.Width;
        }
    }
}
