using GrammarFix.Core;

namespace GrammarFix;

/// <summary>The tray icon, the global hotkey and the check flow.</summary>
internal sealed class TrayApp : ApplicationContext
{
    private const int HotkeyId = 0x4746; // "GF"
    private const int MaxChars = 10_000;

    private AppSettings _settings = AppSettings.Load();
    private readonly NotifyIcon _tray;
    private readonly HotkeyWindow _hotkeyWindow = new();
    private readonly LanguageToolHost _host = new();
    private readonly ToolStripMenuItem _checkItem, _pauseItem, _serverItem;
    private LanguageToolClient _lt;
    private Task<bool>? _serverStart;
    private SuggestionForm? _card;
    private SettingsForm? _settingsForm;
    private bool _busy;
    private bool _paused;

    public TrayApp()
    {
        _lt = new LanguageToolClient(_settings.LanguageToolUrl);

        var menu = new ContextMenuStrip();
        _checkItem = new ToolStripMenuItem("Check selected text", null, (_, _) => OnHotkey()) { Font = new Font(menu.Font, FontStyle.Bold) };
        _pauseItem = new ToolStripMenuItem("Pause", null, (_, _) => TogglePause());
        _serverItem = new ToolStripMenuItem("LanguageTool: checking…") { Enabled = false };
        menu.Items.Add(_checkItem);
        menu.Items.Add(_pauseItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_serverItem);
        menu.Items.Add("Settings…", null, (_, _) => ShowSettings());
        menu.Items.Add("Open log folder", null, (_, _) => OpenFolder(AppSettings.Folder));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit", null, (_, _) => ExitThread());

        _tray = new NotifyIcon
        {
            Icon = AppIcon.Get(),
            Visible = true,
            ContextMenuStrip = menu,
        };
        _tray.DoubleClick += (_, _) => ShowSettings();

        _hotkeyWindow.HotkeyPressed += OnHotkey;
        RegisterHotkey(showErrors: true);
        StartServer();

        _tray.ShowBalloonTip(4000, "GrammarFix is running",
            $"Select text in any app and press {_settings.Hotkey}.", ToolTipIcon.Info);
    }

    private void RegisterHotkey(bool showErrors)
    {
        Native.UnregisterHotKey(_hotkeyWindow.Handle, HotkeyId);
        var choice = HotkeyChoice.Find(_settings.Hotkey);
        bool ok = Native.RegisterHotKey(_hotkeyWindow.Handle, HotkeyId, choice.Modifiers | Native.MOD_NOREPEAT, (uint)choice.Key);
        _checkItem.Text = $"Check selected text ({choice.Label})";
        _tray.Text = $"GrammarFix: select text, press {choice.Label}";
        if (!ok && showErrors)
            _tray.ShowBalloonTip(6000, "Hotkey is taken",
                $"{choice.Label} is used by another app. Pick a different hotkey in Settings.", ToolTipIcon.Warning);
    }

    private void StartServer()
    {
        _serverItem.Text = "LanguageTool: starting…";
        _serverStart = _settings.AutoStartLocalServer ? _host.EnsureRunningAsync(_lt) : _lt.IsAliveAsync();
        _serverStart.ContinueWith(t =>
        {
            bool up = t.Status == TaskStatus.RanToCompletion && t.Result;
            var text = up ? "LanguageTool: running"
                : LanguageToolHost.IsInstalled || !_lt.BaseUri.IsLoopback ? "LanguageTool: not responding"
                : "LanguageTool: not installed";
            try { _hotkeyWindow.BeginInvokeSafe(() => _serverItem.Text = text); } catch { }
        }, TaskScheduler.Default);
    }

    private void TogglePause()
    {
        _paused = !_paused;
        _pauseItem.Checked = _paused;
        if (_paused) Native.UnregisterHotKey(_hotkeyWindow.Handle, HotkeyId);
        else RegisterHotkey(showErrors: true);
        _tray.Text = _paused ? "GrammarFix (paused)" : $"GrammarFix: select text, press {_settings.Hotkey}";
    }

    private async void OnHotkey()
    {
        if (_busy || _paused) return;
        if (_card is { IsDisposed: false }) { _card.Close(); return; }
        _busy = true;
        try
        {
            var target = Native.GetForegroundWindow();
            await TextBridge.WaitForModifiersReleasedAsync();
            var grab = await TextBridge.CopySelectionAsync(_settings.SelectAllIfNothingSelected);
            if (grab is null || string.IsNullOrWhiteSpace(grab.Text))
            {
                _tray.ShowBalloonTip(3000, "Nothing to check", "Select some text first, then press the hotkey.", ToolTipIcon.None);
                return;
            }
            if (grab.Text.Length > MaxChars)
            {
                _tray.ShowBalloonTip(4000, "Text is too long", $"Select up to {MaxChars:N0} characters at a time.", ToolTipIcon.Warning);
                return;
            }

            var anchor = Native.CaretScreenPos(target) ?? Cursor.Position;
            await ShowCard(target, grab.Text, anchor);
        }
        catch (Exception e)
        {
            Log.Write("hotkey flow failed: " + e);
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task ShowCard(IntPtr target, string text, Point anchor)
    {
        var key = _settings.GetClaudeKey();
        Func<RewriteStyle, CancellationToken, Task<string>>? rewrite = null;
        if (key is not null)
        {
            var rewriter = new ClaudeRewriter(key, _settings.ClaudeModel);
            rewrite = (style, ct) => rewriter.RewriteAsync(text, style, ct);
        }

        var card = new SuggestionForm(text, anchor, rewrite);
        _card = card;
        card.ReplaceRequested += async fixedText =>
        {
            bool ok = await TextBridge.PasteAsync(target, fixedText);
            if (!ok)
                _tray.ShowBalloonTip(4000, "Copied instead",
                    "Couldn't switch back to the app, so the corrected text is on your clipboard. Press Ctrl+V to paste it.",
                    ToolTipIcon.Info);
        };
        card.SettingsRequested += () => _hotkeyWindow.BeginInvokeSafe(ShowSettings);
        card.FormClosed += (_, _) => { if (_card == card) _card = null; };
        card.Show();
        card.Activate();

        try
        {
            // If the local server is still warming up, wait for it (first start takes a few seconds).
            if (_serverStart is { IsCompleted: false })
                await Task.WhenAny(_serverStart, Task.Delay(TimeSpan.FromSeconds(60), card.Token));
            if (_serverStart is { IsCompleted: true, Result: false } && _settings.AutoStartLocalServer && LanguageToolHost.IsInstalled)
                StartServer();

            var result = await _lt.CheckAsync(text, _settings.Language, _settings.MotherTongue, _settings.Picky,
                _settings.PreferredEnglish, card.Token);
            if (!card.IsDisposed) card.ShowResult(result);
        }
        catch (OperationCanceledException) { }
        catch (LanguageToolException e)
        {
            if (card.IsDisposed) return;
            var hint = LanguageToolHost.IsInstalled || !_lt.BaseUri.IsLoopback
                ? e.Message
                : e.Message + "\n\nThe local LanguageTool server isn't installed yet. Run Install-LanguageTool.ps1 from the GrammarFix folder, then restart GrammarFix.";
            card.ShowError(hint, offerSettings: true);
        }
    }

    private void ShowSettings()
    {
        if (_settingsForm is { IsDisposed: false }) { _settingsForm.Activate(); return; }
        _settingsForm = new SettingsForm(_settings);
        _settingsForm.FormClosed += (_, _) =>
        {
            if (_settingsForm.DialogResult == DialogResult.OK)
            {
                var oldUrl = _lt.BaseUri;
                _settings = AppSettings.Load();
                if (!_paused) RegisterHotkey(showErrors: true);
                var newClient = new LanguageToolClient(_settings.LanguageToolUrl);
                if (newClient.BaseUri != oldUrl) { _lt.Dispose(); _lt = newClient; StartServer(); }
                else newClient.Dispose();
            }
            _settingsForm = null;
        };
        _settingsForm.Show();
        _settingsForm.Activate();
    }

    private static void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
    }

    protected override void ExitThreadCore()
    {
        Native.UnregisterHotKey(_hotkeyWindow.Handle, HotkeyId);
        _tray.Visible = false;
        _tray.Dispose();
        _host.Dispose();
        _lt.Dispose();
        _hotkeyWindow.DestroyHandle();
        base.ExitThreadCore();
    }
}

/// <summary>Hidden window that receives WM_HOTKEY.</summary>
internal sealed class HotkeyWindow : NativeWindow
{
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;
    public event Action? HotkeyPressed;

    public HotkeyWindow() => CreateHandle(new CreateParams());

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_HOTKEY) HotkeyPressed?.Invoke();
        base.WndProc(ref m);
    }

    public void BeginInvokeSafe(Action a)
    {
        if (_ui is null) a();
        else _ui.Post(_ => a(), null);
    }
}
