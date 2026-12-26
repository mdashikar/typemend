using System.Runtime.InteropServices;
using Typemend.Core;

namespace Typemend;

/// <summary>The floating card that shows the fixes for the selected text.</summary>
internal sealed class SuggestionForm : Form
{
    private static readonly Color Accent = Color.FromArgb(22, 128, 92);
    private static readonly Color AddedBack = Color.FromArgb(214, 245, 226);
    private static readonly Color RemovedBack = Color.FromArgb(253, 222, 222);
    private static readonly Color Muted = Color.FromArgb(105, 105, 110);

    private readonly string _original;
    private readonly Func<RewriteStyle, CancellationToken, Task<string>>? _rewrite;
    private readonly CancellationTokenSource _cts = new();

    private readonly Label _title = new() { AutoSize = true, Font = new Font("Segoe UI Semibold", 10f), Padding = new Padding(0, 2, 0, 0) };
    private readonly Label _status = new() { AutoSize = true, ForeColor = Muted, Padding = new Padding(0, 8, 0, 0) };
    private readonly RichTextBox _preview = new()
    {
        ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = Color.White, Font = new Font("Segoe UI", 10.5f),
        Dock = DockStyle.Fill, ScrollBars = RichTextBoxScrollBars.Vertical, DetectUrls = false, TabStop = false,
    };
    private readonly FlowLayoutPanel _issuesPanel = new()
    {
        FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Dock = DockStyle.Fill,
        Padding = new Padding(0, 4, 0, 0),
    };
    private readonly Button _replace = new() { Text = "Replace", AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Accent, ForeColor = Color.White };
    private readonly Button _copy = new() { Text = "Copy", AutoSize = true, FlatStyle = FlatStyle.Flat };
    private readonly Button _rewriteButton = new() { Text = "Rewrite ▾", AutoSize = true, FlatStyle = FlatStyle.Flat };
    private readonly LinkLabel _viewToggle = new() { Text = "Show result only", AutoSize = true, LinkColor = Accent, Padding = new Padding(0, 8, 0, 0) };

    private IReadOnlyList<Issue> _issues = Array.Empty<Issue>();
    private string _result;
    private IReadOnlyList<Segment> _segments;
    private string? _rewritten;
    private bool _showDiff = true;
    private bool _closingOnPurpose;

    /// <summary>Raised with the final text when the user clicks Replace.</summary>
    public event Action<string>? ReplaceRequested;
    /// <summary>Raised when the user needs to open Settings (e.g. to add a Claude key).</summary>
    public event Action? SettingsRequested;

    public SuggestionForm(string original, Point anchor, Func<RewriteStyle, CancellationToken, Task<string>>? rewrite)
    {
        _original = original;
        _result = original;
        _segments = new[] { new Segment(original, SegmentKind.Same) };
        _rewrite = rewrite;

        Text = "Typemend";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        Font = new Font("Segoe UI", 9.5f);
        BackColor = Color.FromArgb(200, 200, 205); // 1px border colour
        Padding = new Padding(1);
        Size = new Size(500, 430);
        KeyPreview = true;

        var inner = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(14, 10, 14, 12),
            ColumnCount = 1, RowCount = 5,
        };
        inner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        inner.RowStyles.Add(new RowStyle(SizeType.Absolute, 120));
        inner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        inner.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        inner.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(inner);

        // Header: title + close button. Drag the card by its header.
        var header = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 0, 0, 6) };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var close = new Label { Text = "✕", AutoSize = true, Cursor = Cursors.Hand, ForeColor = Muted, Font = new Font("Segoe UI", 10f) };
        close.Click += (_, _) => CloseCard();
        header.Controls.Add(_title, 0, 0);
        header.Controls.Add(close, 1, 0);
        foreach (Control c in new Control[] { header, _title })
            c.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) DragWindow(); };
        inner.Controls.Add(header, 0, 0);

        var previewBox = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8), BackColor = Color.FromArgb(248, 248, 250) };
        _preview.BackColor = previewBox.BackColor;
        previewBox.Controls.Add(_preview);
        inner.Controls.Add(previewBox, 0, 1);

        var subBar = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0) };
        subBar.Controls.Add(_viewToggle);
        _viewToggle.LinkClicked += (_, _) => { _showDiff = !_showDiff; RenderPreview(); };
        inner.Controls.Add(subBar, 0, 2);

        inner.Controls.Add(_issuesPanel, 0, 3);

        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 4, Margin = new Padding(0, 8, 0, 0) };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 3; i++) footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.Controls.Add(_status, 0, 0);
        footer.Controls.Add(_rewriteButton, 1, 0);
        footer.Controls.Add(_copy, 2, 0);
        footer.Controls.Add(_replace, 3, 0);
        inner.Controls.Add(footer, 0, 4);

        _replace.FlatAppearance.BorderSize = 0;
        _replace.Click += (_, _) => DoReplace();
        _copy.Click += (_, _) => { ClipboardSnapshot.TrySetText(_result); CloseCard(); };
        _rewriteButton.Click += (_, _) => ShowRewriteMenu();
        AcceptButton = _replace;

        var tip = new ToolTip();
        tip.SetToolTip(_replace, "Put the corrected text back into the app (Enter)");
        tip.SetToolTip(_copy, "Copy the corrected text to the clipboard");
        tip.SetToolTip(_rewriteButton, "Rewrite this text with your AI provider");

        SetBusy("Checking…");
        PlaceNear(anchor);
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ClassStyle |= 0x00020000; // CS_DROPSHADOW
            return cp;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape) { CloseCard(); e.Handled = true; }
        base.OnKeyDown(e);
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        // Clicking anywhere else dismisses the card, like a popup menu.
        if (!_closingOnPurpose && !_rewriteMenuOpen) BeginInvoke(CloseCard);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _cts.Cancel();
        base.OnFormClosed(e);
    }

    public CancellationToken Token => _cts.Token;

    private void PlaceNear(Point anchor)
    {
        var area = Screen.FromPoint(anchor).WorkingArea;
        int x = Math.Clamp(anchor.X - 20, area.Left + 8, area.Right - Width - 8);
        int y = anchor.Y + 12;
        if (y + Height > area.Bottom - 8) y = Math.Max(area.Top + 8, anchor.Y - Height - 28);
        Location = new Point(x, y);
    }

    private void SetBusy(string message)
    {
        _title.Text = "Typemend";
        _status.Text = message;
        _replace.Enabled = _copy.Enabled = _rewriteButton.Enabled = false;
    }

    private void SetReady()
    {
        _replace.Enabled = _result != _original;
        _copy.Enabled = true;
        _rewriteButton.Enabled = true;
        _status.Text = "";
    }

    /// <summary>Shows the LanguageTool result.</summary>
    public void ShowResult(CheckResult result)
    {
        _issues = result.Issues;
        _rewritten = null;
        BuildIssueList();
        Recompute();
        var n = _issues.Count;
        _title.Text = n == 0 ? "Looks good ✓" : $"{n} {(n == 1 ? "issue" : "issues")} found";
        if (!string.IsNullOrEmpty(result.LanguageName)) _title.Text += $"   ·   {result.LanguageName}";
        SetReady();
        if (n == 0) _status.Text = "No grammar or spelling problems.";
    }

    /// <summary>Small grey status text in the footer (e.g. "Asking the AI…").</summary>
    public void SetNote(string text)
    {
        if (!IsDisposed) _status.Text = text;
    }

    /// <summary>True while the user hasn't switched to an AI rewrite (so a late AI grammar result may update the list).</summary>
    public bool ShowingTypemendes => _rewritten is null;

    public void ShowError(string message, bool offerSettings, string? actionLabel = null, Action? action = null)
    {
        _title.Text = "Couldn't check the text";
        _issuesPanel.Controls.Clear();
        var label = new Label { Text = message, AutoSize = true, MaximumSize = new Size(_issuesPanel.Width - 20, 0), ForeColor = Color.FromArgb(160, 30, 30) };
        _issuesPanel.Controls.Add(label);
        if (actionLabel is not null && action is not null)
        {
            var button = new Button { Text = actionLabel, AutoSize = true, BackColor = Accent, ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Margin = new Padding(3, 8, 3, 3) };
            button.Click += (_, _) => { action(); CloseCard(); };
            _issuesPanel.Controls.Add(button);
        }
        if (offerSettings)
        {
            var link = new LinkLabel { Text = "Open settings", AutoSize = true, LinkColor = Accent };
            link.LinkClicked += (_, _) => { SettingsRequested?.Invoke(); CloseCard(); };
            _issuesPanel.Controls.Add(link);
        }
        _status.Text = "";
        _copy.Enabled = false;
        _replace.Enabled = false;
        _rewriteButton.Enabled = _rewrite is not null;
    }

    private void BuildIssueList()
    {
        _issuesPanel.SuspendLayout();
        _issuesPanel.Controls.Clear();
        int width = _issuesPanel.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 6;

        foreach (var issue in _issues)
        {
            var row = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, Margin = new Padding(0, 0, 0, 2), MaximumSize = new Size(width, 0) };
            var shownOriginal = issue.Original.Length == 0 ? "(missing)" : issue.Original;
            var box = new CheckBox
            {
                AutoSize = true,
                Checked = issue.Accepted,
                Enabled = issue.Suggestions.Count > 0,
                Font = new Font("Segoe UI Semibold", 9.5f),
                Text = issue.Suggestions.Count == 0 ? $"{shownOriginal}  (no suggestion)"
                     : issue.Suggestions.Count == 1 ? $"{shownOriginal}  →  {DisplayText(issue.Suggestions[0])}"
                     : $"{shownOriginal}  →",
            };
            row.Controls.Add(box);

            ComboBox? combo = null;
            if (issue.Suggestions.Count > 1)
            {
                combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160, Margin = new Padding(0, 1, 0, 0) };
                foreach (var s in issue.Suggestions) combo.Items.Add(DisplayText(s));
                combo.SelectedIndex = Math.Max(0, issue.Chosen);
                combo.SelectedIndexChanged += (_, _) => { issue.Chosen = combo.SelectedIndex; box.Checked = true; Recompute(); };
                row.Controls.Add(combo);
            }

            box.CheckedChanged += (_, _) =>
            {
                issue.Chosen = box.Checked ? (combo?.SelectedIndex ?? 0) : -1;
                Recompute();
            };

            var msg = new Label
            {
                Text = issue.Message, AutoSize = true, ForeColor = Muted, MaximumSize = new Size(width - 20, 0),
                Margin = new Padding(20, 0, 0, 8),
            };
            _issuesPanel.Controls.Add(row);
            _issuesPanel.Controls.Add(msg);
        }
        _issuesPanel.ResumeLayout();
    }

    private static string DisplayText(string s) => s.Length == 0 ? "(remove)" : s.Contains(' ') ? $"“{s}”" : s;

    private void Recompute()
    {
        if (_rewritten is not null)
        {
            _result = _rewritten;
            _segments = WordDiff.Compute(_original, _rewritten);
        }
        else
        {
            var c = Corrector.Apply(_original, _issues);
            _result = c.Text;
            _segments = c.Segments;
        }
        _replace.Enabled = _result != _original;
        RenderPreview();
    }

    private void RenderPreview()
    {
        _viewToggle.Text = _showDiff ? "Show result only" : "Show changes";
        _preview.SuspendLayout();
        _preview.Clear();
        var baseFont = _preview.Font;
        if (!_showDiff)
        {
            _preview.AppendText(_result);
        }
        else
        {
            using var strike = new Font(baseFont, FontStyle.Strikeout);
            using var bold = new Font(baseFont, FontStyle.Bold);
            foreach (var seg in _segments)
            {
                _preview.SelectionStart = _preview.TextLength;
                _preview.SelectionLength = 0;
                switch (seg.Kind)
                {
                    case SegmentKind.Removed:
                        _preview.SelectionFont = strike;
                        _preview.SelectionColor = Color.FromArgb(170, 40, 40);
                        _preview.SelectionBackColor = RemovedBack;
                        break;
                    case SegmentKind.Added:
                        _preview.SelectionFont = bold;
                        _preview.SelectionColor = Color.FromArgb(10, 100, 50);
                        _preview.SelectionBackColor = AddedBack;
                        break;
                    default:
                        _preview.SelectionFont = baseFont;
                        _preview.SelectionColor = Color.Black;
                        _preview.SelectionBackColor = _preview.BackColor;
                        break;
                }
                _preview.AppendText(seg.Text);
            }
        }
        _preview.SelectionStart = 0;
        _preview.ResumeLayout();
    }

    private bool _rewriteMenuOpen;

    private void ShowRewriteMenu()
    {
        if (_rewrite is null)
        {
            _rewriteMenuOpen = true;
            var answer = MessageBox.Show(this,
                "Rewrites need an AI provider: a free local model (Ollama, LM Studio) or an API key for Claude, OpenAI, Gemini and others.\n\nOpen settings to choose one?",
                "Typemend", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            _rewriteMenuOpen = false;
            if (answer == DialogResult.Yes) { SettingsRequested?.Invoke(); CloseCard(); }
            return;
        }

        var menu = new ContextMenuStrip();
        void Add(string text, RewriteStyle style) => menu.Items.Add(text, null, async (_, _) => await RunRewrite(style));
        Add("Fix grammar (AI rewrite)", RewriteStyle.Fix);
        Add("More polite", RewriteStyle.Polite);
        Add("Shorter", RewriteStyle.Shorter);
        Add("More formal", RewriteStyle.Formal);
        Add("More casual", RewriteStyle.Casual);
        if (_rewritten is not null)
        {
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Back to grammar fixes", null, (_, _) => { _rewritten = null; BuildIssueList(); Recompute(); _title.Text = "Grammar fixes"; });
        }
        _rewriteMenuOpen = true;
        menu.Closed += (_, _) => { _rewriteMenuOpen = false; };
        menu.Show(_rewriteButton, new Point(0, _rewriteButton.Height));
    }

    private async Task RunRewrite(RewriteStyle style)
    {
        SetBusy("Rewriting with AI…");
        try
        {
            var text = await _rewrite!(style, _cts.Token);
            if (IsDisposed) return;
            _rewritten = text;
            _issuesPanel.Controls.Clear();
            _issuesPanel.Controls.Add(new Label
            {
                Text = $"Rewritten by AI ({style}). Press Replace to use it, or pick “Back to grammar fixes” from the Rewrite menu.",
                AutoSize = true, ForeColor = Muted, MaximumSize = new Size(_issuesPanel.ClientSize.Width - 20, 0),
            });
            _title.Text = "AI rewrite";
            Recompute();
            SetReady();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            Log.Write("rewrite failed: " + ex);
            SetReady();
            _status.Text = "Rewrite failed: " + Short(ex.Message);
        }
    }

    private static string Short(string s) => s.Length > 80 ? s[..80] + "…" : s;

    private void DoReplace()
    {
        if (!_replace.Enabled) return;
        _closingOnPurpose = true;
        var text = _result;
        Hide();
        ReplaceRequested?.Invoke(text);
        Close();
    }

    private void CloseCard()
    {
        if (IsDisposed) return;
        _closingOnPurpose = true;
        Close();
    }

    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    private void DragWindow()
    {
        ReleaseCapture();
        SendMessage(Handle, 0xA1 /* WM_NCLBUTTONDOWN */, (IntPtr)2 /* HTCAPTION */, IntPtr.Zero);
    }
}
