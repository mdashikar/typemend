using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Typemend.Core;

namespace Typemend.Desktop.Ui;

/// <summary>The floating card that shows the fixes for the selected text.</summary>
internal sealed class CardWindow : Window
{
    private const double W = 500, H = 440;
    private readonly string _original;
    private readonly Func<RewriteStyle, CancellationToken, Task<string>>? _rewrite;
    private readonly CancellationTokenSource _cts = new();
    private readonly TextBlock _title = new() { FontWeight = FontWeight.SemiBold, FontSize = 14, Text = "Typemend" };
    private readonly TextBlock _status = new() { Foreground = Look.Muted, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly SelectableTextBlock _preview = new() { TextWrapping = TextWrapping.Wrap, FontSize = 14, Foreground = Look.Text };
    private readonly StackPanel _issues = new() { Spacing = 2 };
    private readonly Button _replace = new() { Content = "Replace", Background = Look.Accent, Foreground = Brushes.White };
    private readonly Button _copy = new() { Content = "Copy" };
    private readonly Button _rewriteButton = new() { Content = "Rewrite ▾" };
    private readonly Button _viewToggle = new() { Content = "Show result only", Background = Brushes.Transparent, Foreground = Look.Accent, Padding = new Thickness(0) };
    private IReadOnlyList<Issue> _issueList = Array.Empty<Issue>();
    private string _result;
    private IReadOnlyList<Segment> _segments;
    private string? _rewritten;
    private bool _showDiff = true;
    private bool _closing;
    private bool _menuOpen;

    public event Action<string>? ReplaceRequested;
    public event Action? SettingsRequested;
    public CancellationToken Token => _cts.Token;
    public bool IsClosed { get; private set; }

    public CardWindow(string original, PixelPoint anchor, Func<RewriteStyle, CancellationToken, Task<string>>? rewrite)
    {
        _original = original;
        _result = original;
        _segments = new[] { new Segment(original, SegmentKind.Same) };
        _rewrite = rewrite;

        Title = "Typemend";
        WindowDecorations = WindowDecorations.None;
        ShowInTaskbar = false;
        Topmost = true;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = W; Height = H;
        Background = Look.Border;

        var close = new Button { Content = "✕", Background = Brushes.Transparent, Foreground = Look.Muted, Padding = new Thickness(6, 0) };
        close.Click += (_, _) => CloseCard();
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6), Background = Brushes.Transparent };
        DockPanel.SetDock(close, Dock.Right);
        header.Children.Add(close);
        header.Children.Add(_title);
        header.PointerPressed += (_, e) => { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e); };

        var previewBox = new Border
        {
            Background = Look.Panel, Padding = new Thickness(8), Height = 120,
            Child = new ScrollViewer { Content = _preview },
        };
        _viewToggle.Click += (_, _) => { _showDiff = !_showDiff; RenderPreview(); };

        var footer = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        buttons.Children.Add(_rewriteButton);
        buttons.Children.Add(_copy);
        buttons.Children.Add(_replace);
        DockPanel.SetDock(buttons, Dock.Right);
        footer.Children.Add(buttons);
        footer.Children.Add(_status);

        var top = new StackPanel();
        top.Children.Add(header);
        top.Children.Add(previewBox);
        top.Children.Add(_viewToggle);
        var body = new DockPanel { Background = Brushes.White, Margin = new Thickness(1) };
        var inner = new DockPanel { Margin = new Thickness(14, 10, 14, 12) };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        inner.Children.Add(top);
        inner.Children.Add(footer);
        inner.Children.Add(new ScrollViewer { Content = _issues, Margin = new Thickness(0, 6, 0, 0) });
        body.Children.Add(inner);
        Content = body;

        _replace.Click += (_, _) => DoReplace();
        _copy.Click += async (_, _) =>
        {
            if (Clipboard is { } cb) await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(cb, _result);
            CloseCard();
        };
        _rewriteButton.Click += (_, _) => ShowRewriteMenu();
        ToolTip.SetTip(_replace, "Put the corrected text back into the app (Enter)");
        ToolTip.SetTip(_copy, "Copy the corrected text");
        ToolTip.SetTip(_rewriteButton, "Rewrite this text with your AI provider");

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { CloseCard(); e.Handled = true; }
            else if (e.Key == Key.Enter && _replace.IsEnabled) { DoReplace(); e.Handled = true; }
        };
        // Clicking anywhere else dismisses the card, like a popup menu.
        Deactivated += (_, _) => { if (!_closing && !_menuOpen) Dispatcher.UIThread.Post(CloseCard); };
        Closed += (_, _) => { IsClosed = true; _cts.Cancel(); };

        SetBusy("Checking…");
        Position = Look.Near(this, anchor, W, H);
    }

    private void SetBusy(string message)
    {
        _status.Text = message;
        _replace.IsEnabled = _copy.IsEnabled = _rewriteButton.IsEnabled = false;
    }

    private void SetReady()
    {
        _replace.IsEnabled = _result != _original;
        _copy.IsEnabled = _rewriteButton.IsEnabled = true;
        _status.Text = "";
    }

    public void ShowResult(CheckResult result)
    {
        _issueList = result.Issues;
        _rewritten = null;
        BuildIssueList();
        Recompute();
        var n = _issueList.Count;
        _title.Text = n == 0 ? "Looks good ✓" : $"{n} {(n == 1 ? "issue" : "issues")} found";
        if (!string.IsNullOrEmpty(result.LanguageName)) _title.Text += $"   ·   {result.LanguageName}";
        SetReady();
        if (n == 0) _status.Text = "No grammar or spelling problems.";
    }

    public void SetNote(string text) { if (!IsClosed) _status.Text = text; }

    public bool ShowingGrammarFixes => _rewritten is null;

    public void ShowError(string message, bool offerSettings, string? actionLabel = null, Action? action = null)
    {
        _title.Text = "Couldn't check the text";
        _issues.Children.Clear();
        _issues.Children.Add(new TextBlock { Text = message, Foreground = Look.Error, TextWrapping = TextWrapping.Wrap });
        if (actionLabel is not null && action is not null)
        {
            var button = new Button { Content = actionLabel, Background = Look.Accent, Foreground = Brushes.White, Margin = new Thickness(0, 8, 0, 0) };
            button.Click += (_, _) => { action(); CloseCard(); };
            _issues.Children.Add(button);
        }
        if (offerSettings)
        {
            var link = new Button { Content = "Open settings", Background = Brushes.Transparent, Foreground = Look.Accent, Padding = new Thickness(0, 6) };
            link.Click += (_, _) => { SettingsRequested?.Invoke(); CloseCard(); };
            _issues.Children.Add(link);
        }
        _status.Text = "";
        _copy.IsEnabled = _replace.IsEnabled = false;
        _rewriteButton.IsEnabled = _rewrite is not null;
    }

    private void BuildIssueList()
    {
        _issues.Children.Clear();
        foreach (var issue in _issueList)
        {
            var shown = issue.Original.Length == 0 ? "(missing)" : issue.Original;
            var row = new WrapPanel();
            var box = new CheckBox
            {
                IsChecked = issue.Accepted,
                IsEnabled = issue.Suggestions.Count > 0,
                FontWeight = FontWeight.SemiBold,
                Content = issue.Suggestions.Count == 0 ? $"{shown}  (no suggestion)"
                    : issue.Suggestions.Count == 1 ? $"{shown}  →  {DisplayText(issue.Suggestions[0])}"
                    : $"{shown}  →",
            };
            row.Children.Add(box);
            ComboBox? combo = null;
            if (issue.Suggestions.Count > 1)
            {
                combo = new ComboBox { Width = 170, ItemsSource = issue.Suggestions.Select(DisplayText).ToList(), SelectedIndex = Math.Max(0, issue.Chosen) };
                combo.SelectionChanged += (_, _) => { issue.Chosen = combo.SelectedIndex; box.IsChecked = true; Recompute(); };
                row.Children.Add(combo);
            }
            box.IsCheckedChanged += (_, _) =>
            {
                issue.Chosen = box.IsChecked == true ? (combo?.SelectedIndex ?? 0) : -1;
                Recompute();
            };
            _issues.Children.Add(row);
            _issues.Children.Add(new TextBlock
            {
                Text = issue.Message, Foreground = Look.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(28, 0, 0, 8),
            });
        }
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
            var c = Corrector.Apply(_original, _issueList);
            _result = c.Text;
            _segments = c.Segments;
        }
        _replace.IsEnabled = _result != _original;
        RenderPreview();
    }

    private void RenderPreview()
    {
        _viewToggle.Content = _showDiff ? "Show result only" : "Show changes";
        var inlines = new InlineCollection();
        if (!_showDiff) inlines.Add(new Run(_result));
        else
            foreach (var seg in _segments)
                inlines.Add(seg.Kind switch
                {
                    SegmentKind.Removed => new Run(seg.Text) { Foreground = Look.RemovedFore, Background = Look.RemovedBack, TextDecorations = TextDecorations.Strikethrough },
                    SegmentKind.Added => new Run(seg.Text) { Foreground = Look.AddedFore, Background = Look.AddedBack, FontWeight = FontWeight.Bold },
                    _ => new Run(seg.Text),
                });
        _preview.Inlines = inlines;
    }

    private void ShowRewriteMenu()
    {
        var menu = new ContextMenu();
        if (_rewrite is null)
        {
            var item = new MenuItem { Header = "Rewrites need an AI provider. Open settings…" };
            item.Click += (_, _) => { SettingsRequested?.Invoke(); CloseCard(); };
            menu.Items.Add(item);
        }
        else
        {
            void Add(string text, RewriteStyle style)
            {
                var item = new MenuItem { Header = text };
                item.Click += async (_, _) => await RunRewrite(style);
                menu.Items.Add(item);
            }
            Add("Fix grammar (AI rewrite)", RewriteStyle.Fix);
            Add("More polite", RewriteStyle.Polite);
            Add("Shorter", RewriteStyle.Shorter);
            Add("More formal", RewriteStyle.Formal);
            Add("More casual", RewriteStyle.Casual);
            if (_rewritten is not null)
            {
                menu.Items.Add(new Separator());
                var back = new MenuItem { Header = "Back to grammar fixes" };
                back.Click += (_, _) => { _rewritten = null; BuildIssueList(); Recompute(); _title.Text = "Grammar fixes"; };
                menu.Items.Add(back);
            }
        }
        _menuOpen = true;
        menu.Closed += (_, _) => _menuOpen = false;
        menu.Open(_rewriteButton);
    }

    private async Task RunRewrite(RewriteStyle style)
    {
        SetBusy("Rewriting with AI…");
        try
        {
            var text = await _rewrite!(style, _cts.Token);
            if (IsClosed) return;
            _rewritten = text;
            _issues.Children.Clear();
            _issues.Children.Add(new TextBlock
            {
                Text = $"Rewritten by AI ({style}). Press Replace to use it, or pick “Back to grammar fixes” from the Rewrite menu.",
                Foreground = Look.Muted, TextWrapping = TextWrapping.Wrap,
            });
            _title.Text = "AI rewrite";
            Recompute();
            SetReady();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (IsClosed) return;
            Log.Write("rewrite failed: " + ex.Message);
            SetReady();
            _status.Text = "Rewrite failed: " + (ex.Message.Length > 80 ? ex.Message[..80] + "…" : ex.Message);
        }
    }

    private void DoReplace()
    {
        if (!_replace.IsEnabled) return;
        _closing = true;
        var text = _result;
        Hide();
        ReplaceRequested?.Invoke(text);
        Close();
    }

    public void CloseCard()
    {
        if (IsClosed) return;
        _closing = true;
        Close();
    }
}
