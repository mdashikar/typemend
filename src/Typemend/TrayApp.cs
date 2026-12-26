using Typemend.Core;

namespace Typemend;

/// <summary>The tray icon, the global hotkey and the check flow.</summary>
internal sealed class TrayApp : ApplicationContext
{
    private const int HotkeyId = 0x4746; // "GF"
    private const int TabHotkeyId = 0x4747; // Tab, registered only while a suggestion strip is showing
    private const int MaxChars = 10_000;

    private AppSettings _settings = AppSettings.Load();
    private readonly NotifyIcon _tray;
    private readonly HotkeyWindow _hotkeyWindow = new();
    private readonly LanguageToolHost _host = new();
    private readonly ToolStripMenuItem _checkItem, _pauseItem, _serverItem, _liveItem;
    private readonly LiveWatcher _live = new();
    private readonly BadgeForm _badge = new();
    private readonly StripForm _strip = new();
    private bool _tabRegistered;
    private FocusSnapshot? _stripFor;
    private string? _prediction; // set while the strip shows a predicted continuation rather than fixes
    private readonly System.Windows.Forms.Timer _liveTimer = new() { Interval = 250 };
    private FocusSnapshot? _focus;
    private DateTime _focusChanged;
    private bool _livePending;
    private string? _liveCheckedKey, _liveCheckedText;
    private int _liveCheckedCount;
    private CheckResult? _liveCheckedResult;
    private CancellationTokenSource? _liveCts;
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
        _liveItem = new ToolStripMenuItem("Live checking", null, (_, _) => ToggleLive()) { Checked = _settings.LiveMode };
        menu.Items.Add(_checkItem);
        menu.Items.Add(_liveItem);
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

        _hotkeyWindow.HotkeyPressed += id =>
        {
            if (id == HotkeyId) OnHotkey();
            else if (id == TabHotkeyId) OnTabPressed();
        };
        RegisterHotkey(showErrors: true);
        if (NeedsSetup) _hotkeyWindow.BeginInvokeSafe(() => ShowSetup(startNow: true));
        else StartServer();

        _ = _badge.Handle; // create the window on the UI thread now
        _badge.BadgeClicked += OnBadgeClicked;
        _ = _strip.Handle;
        _strip.StripClicked += OnTabPressed;
        ApplyLiveSettings();
        _live.Snapshot += snap => _hotkeyWindow.BeginInvokeSafe(() => OnFocusSnapshot(snap));
        _liveTimer.Tick += (_, _) => OnLiveTick();
        _liveTimer.Start();

        _tray.ShowBalloonTip(4000, "Typemend is running",
            $"Select text in any app and press {_settings.Hotkey}.", ToolTipIcon.Info);
    }

    private void RegisterHotkey(bool showErrors)
    {
        Native.UnregisterHotKey(_hotkeyWindow.Handle, HotkeyId);
        var choice = HotkeyChoice.Find(_settings.Hotkey);
        bool ok = Native.RegisterHotKey(_hotkeyWindow.Handle, HotkeyId, choice.Modifiers | Native.MOD_NOREPEAT, (uint)choice.Key);
        _checkItem.Text = $"Check selected text ({choice.Label})";
        _tray.Text = $"Typemend: select text, press {choice.Label}";
        if (!ok && showErrors)
            _tray.ShowBalloonTip(6000, "Hotkey is taken",
                $"{choice.Label} is used by another app. Pick a different hotkey in Settings.", ToolTipIcon.Warning);
    }

    /// <summary>Loads a local model in the background so the first prediction isn't slow.</summary>
    private void WarmUpAi()
    {
        if (!_settings.PredictText || _settings.CreateAi() is not OpenAiCompatibleRewriter { IsOllama: true } ai) return;
        _ = Task.Run(async () =>
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try { await ai.ContinueAsync("Hi, how are"); Log.Write($"ai warm-up: ms={sw.ElapsedMilliseconds}"); }
            catch (Exception e) { Log.Write("ai warm-up failed: " + e.Message); }
        });
    }

    /// <summary>The local grammar engine isn't installed yet, and we're meant to run it ourselves.</summary>
    private bool NeedsSetup => _lt.BaseUri.IsLoopback && _settings.AutoStartLocalServer && !LanguageToolHost.IsInstalled;

    private SetupForm? _setup;

    /// <summary>Shows the window that downloads LanguageTool. On first launch it starts right away.</summary>
    private void ShowSetup(bool startNow)
    {
        if (_setup is { IsDisposed: false }) { _setup.Activate(); return; }
        _serverItem.Text = "LanguageTool: not installed";
        _setup = new SetupForm();
        _setup.Installed += () => _hotkeyWindow.BeginInvokeSafe(StartServer);
        _setup.Show();
        if (startNow) _setup.StartNow();
    }

    private void StartServer()
    {
        WarmUpAi();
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

    private void ApplyLiveSettings()
    {
        _live.BlockedProcesses = _settings.BlockedAppList();
        _live.Enabled = _settings.LiveMode && !_paused;
        _liveItem.Checked = _settings.LiveMode;
        if (!_live.Enabled) HideBadge();
    }

    private void ToggleLive()
    {
        _settings.LiveMode = !_settings.LiveMode;
        _settings.Save();
        ApplyLiveSettings();
    }

    private void HideBadge()
    {
        _liveCts?.Cancel();
        if (_badge.Visible) _badge.Hide();
        HideStrip();
    }

    private void HideStrip()
    {
        if (_tabRegistered)
        {
            Native.UnregisterHotKey(_hotkeyWindow.Handle, TabHotkeyId);
            _tabRegistered = false;
        }
        _stripFor = null;
        _prediction = null;
        if (_strip.Visible) _strip.Hide();
    }

    /// <summary>Shows the corrected text above the box, and lets Tab apply it.</summary>
    private void ShowStrip(FocusSnapshot snap, CheckResult result)
    {
        if (!_settings.TabToApply || snap.Bounds.IsEmpty) { HideStrip(); return; }
        var correction = Corrector.Apply(snap.Text, result.Issues);
        if (correction.AppliedCount == 0) { HideStrip(); return; }
        _stripFor = snap;
        _prediction = null;
        _strip.ShowFor(correction.Segments, snap.Bounds);
        RegisterTab();
    }

    private void RegisterTab()
    {
        if (!_tabRegistered)
            _tabRegistered = Native.RegisterHotKey(_hotkeyWindow.Handle, TabHotkeyId, Native.MOD_NOREPEAT, (uint)Keys.Tab);
    }

    /// <summary>When the message has no fixes, ask the AI how it continues and offer that on the strip.</summary>
    private async Task OfferPrediction(FocusSnapshot snap, CancellationToken ct)
    {
        if (!_settings.PredictText || snap.Bounds.IsEmpty || _strip.Visible) return;
        var text = snap.Text;
        var trimmed = text.TrimEnd();
        if (trimmed.Length < 3 || text.Contains('\n') && text.EndsWith('\n') || ".!?".Contains(trimmed[^1])) return;
        if (_settings.CreateAi() is not { } ai) return;
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var continuation = await ai.ContinueAsync(text, ct);
            Log.Write($"predict: chars={text.Length} words={continuation.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length} ms={sw.ElapsedMilliseconds}");
            if (continuation.Length == 0 || ct.IsCancellationRequested) return;
            if (_focus?.ElementKey != snap.ElementKey || _focus.Text != text || _card is { IsDisposed: false } || _strip.Visible) return;
            _stripFor = _focus;
            _prediction = continuation;
            _strip.ShowPrediction(text, continuation, _focus.Bounds);
            RegisterTab();
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Log.Write("predict failed: " + e.Message); }
    }

    /// <summary>Tab while a prediction shows: move to the end of the box and paste the predicted words.</summary>
    private async Task AcceptPrediction(FocusSnapshot snap, string continuation)
    {
        if (Native.GetForegroundWindow() != snap.Window) Native.SetForegroundWindow(snap.Window);
        await Task.Delay(30);
        if (Native.GetForegroundWindow() != snap.Window) return;
        TextBridge.SendCtrlEnd();
        await Task.Delay(20);
        await TextBridge.PasteAsync(snap.Window, continuation);
        Log.Write($"predict-accept: app={snap.ProcessName} chars={continuation.Length}");
    }

    /// <summary>Tab while a suggestion shows: re-read the whole box, fix it, and paste it back.</summary>
    private async void OnTabPressed()
    {
        var snap = _stripFor;
        var prediction = _prediction;
        HideStrip();
        if (snap is null || _busy) return;
        if (prediction is not null)
        {
            _busy = true;
            try { await AcceptPrediction(snap, prediction); }
            catch (Exception e) { Log.Write("predict-accept failed: " + e.Message); }
            finally { _busy = false; }
            return;
        }
        _busy = true;
        try
        {
            if (Native.GetForegroundWindow() != snap.Window) Native.SetForegroundWindow(snap.Window);
            await Task.Delay(30);
            // Copy the box's real contents rather than trusting the accessibility text (emoji, formatting).
            var grab = await TextBridge.CopySelectionAsync(snap.Window, selectAllIfEmpty: false, selectAllFirst: true);
            if (grab is null || string.IsNullOrWhiteSpace(grab.Text)) return;
            var result = await _lt.CheckAsync(grab.Text, _settings.Language, _settings.MotherTongue, _settings.Picky, _settings.PreferredEnglish);
            if (_settings.AiCheck == AiCheckMode.AlsoWhileTyping && _settings.CreateAi() is { } ai)
                result = await AddAiIssues(ai, grab.Text, result, CancellationToken.None);
            var correction = Corrector.Apply(grab.Text, result.Issues);
            Log.Write($"tab-apply: app={snap.ProcessName} chars={grab.Text.Length} fixes={correction.AppliedCount}");
            if (correction.AppliedCount == 0) { TextBridge.SendKey(Keys.End); return; }
            await TextBridge.PasteAsync(snap.Window, correction.Text);
        }
        catch (TextBridge.FocusLostException) { }
        catch (Exception e) { Log.Write("tab-apply failed: " + e.Message); }
        finally
        {
            _busy = false;
            _liveCheckedKey = null; // re-check what is in the box now
        }
    }

    /// <summary>Called twice a second with the box that has focus (or null).</summary>
    private void OnFocusSnapshot(FocusSnapshot? snap)
    {
        if (!_live.Enabled || _card is { IsDisposed: false } || snap is null || string.IsNullOrWhiteSpace(snap.Text))
        {
            _focus = null;
            _livePending = false;
            HideBadge();
            return;
        }

        bool sameBox = _focus?.ElementKey == snap.ElementKey;
        if (!sameBox || _focus!.Text != snap.Text)
        {
            _focusChanged = DateTime.UtcNow;
            _livePending = true;
            HideStrip(); // the suggestion no longer matches what's typed
            if (!sameBox) HideBadge();
        }
        _focus = snap;
        if (_badge.Visible) _badge.PlaceAt(snap.Bounds);
    }

    private void OnLiveTick()
    {
        if (!_livePending || _focus is null || DateTime.UtcNow - _focusChanged < TimeSpan.FromMilliseconds(800)) return;
        _livePending = false;
        _ = RunLiveCheck(_focus);
    }

    private async Task RunLiveCheck(FocusSnapshot snap)
    {
        if (snap.ElementKey == _liveCheckedKey && snap.Text == _liveCheckedText)
        {
            ShowBadge(snap, _liveCheckedCount);
            if (_liveCheckedResult is not null) ShowStrip(snap, _liveCheckedResult);
            return;
        }
        _liveCts?.Cancel();
        var cts = _liveCts = new CancellationTokenSource();
        try
        {
            var result = await _lt.CheckAsync(snap.Text, _settings.Language, _settings.MotherTongue, _settings.Picky,
                _settings.PreferredEnglish, cts.Token);
            if (cts.IsCancellationRequested || _focus?.ElementKey != snap.ElementKey || _card is { IsDisposed: false }) return;
            _liveCheckedKey = snap.ElementKey;
            _liveCheckedText = snap.Text;
            _liveCheckedCount = result.Issues.Count;
            _liveCheckedResult = result;
            ShowBadge(_focus ?? snap, result.Issues.Count);
            ShowStrip(_focus ?? snap, result);
            var predictTask = OfferPrediction(snap, cts.Token); // only shows if there are no fixes on the strip

            if (_settings.AiCheck == AiCheckMode.AlsoWhileTyping && _settings.CreateAi() is { } ai)
            {
                var merged = await AddAiIssues(ai, snap.Text, result, cts.Token);
                if (cts.IsCancellationRequested || _focus?.ElementKey != snap.ElementKey || _focus.Text != snap.Text
                    || _card is { IsDisposed: false } || merged.Issues.Count == result.Issues.Count) return;
                _liveCheckedCount = merged.Issues.Count;
                _liveCheckedResult = merged;
                ShowBadge(_focus, merged.Issues.Count);
                ShowStrip(_focus, merged);
            }
            await predictTask;
            Log.Write($"live: app={snap.ProcessName} chars={snap.Text.Length} lang={result.LanguageCode} issues={result.Issues.Count}");
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            Log.Write("live check failed: " + e.Message);
            HideBadge();
        }
    }

    private void ShowBadge(FocusSnapshot snap, int count)
    {
        _badge.SetState(count, checking: false);
        var box = snap.Bounds;
        if (box.IsEmpty && Native.CaretScreenPos(snap.Window) is { } caret)
            box = new Rectangle(caret.X, caret.Y - 20, 60, 24);
        _badge.PlaceAt(box);
        if (!box.IsEmpty && !_badge.Visible) _badge.Show();
    }

    private async void OnBadgeClicked()
    {
        var snap = _focus;
        if (snap is null || _busy) return;
        HideBadge();
        Native.SetForegroundWindow(snap.Window);
        await Task.Delay(100);
        await RunCheckFlow(snap.Window, selectAllFirst: true, anchor: _badge.Location);
    }

    private void TogglePause()
    {
        _paused = !_paused;
        ApplyLiveSettings();
        _pauseItem.Checked = _paused;
        if (_paused) Native.UnregisterHotKey(_hotkeyWindow.Handle, HotkeyId);
        else RegisterHotkey(showErrors: true);
        _tray.Text = _paused ? "Typemend (paused)" : $"Typemend: select text, press {_settings.Hotkey}";
    }

    private async void OnHotkey()
    {
        if (_busy || _paused) return;
        if (_card is { IsDisposed: false }) { _card.Close(); return; }
        var target = Native.GetForegroundWindow();
        await TextBridge.WaitForModifiersReleasedAsync();
        await RunCheckFlow(target, selectAllFirst: false, anchor: null);
    }

    private async Task RunCheckFlow(IntPtr target, bool selectAllFirst, Point? anchor)
    {
        if (_busy) return;
        _busy = true;
        HideBadge();
        try
        {
            var app = ProcessNameOf(target);
            TextBridge.Grab? grab;
            try
            {
                grab = await TextBridge.CopySelectionAsync(target, _settings.SelectAllIfNothingSelected, selectAllFirst);
            }
            catch (TextBridge.FocusLostException)
            {
                Log.Write($"check: app={app} aborted, focus moved to {ProcessNameOf(Native.GetForegroundWindow())}");
                _tray.ShowBalloonTip(3000, "Focus changed", "Another window took focus before the text could be read. Try again.", ToolTipIcon.None);
                return;
            }
            // Diagnostics: lengths and counts only, never the text itself.
            Log.Write($"check: app={app} chars={grab?.Text.Length ?? 0} selectAll={grab?.UsedSelectAll}");
            if (grab is null || string.IsNullOrWhiteSpace(grab.Text))
            {
                _tray.ShowBalloonTip(3000, "Nothing to check",
                    $"Couldn't read any text from {(app.Length > 0 ? app : "that app")}. Select some text first, then press {_settings.Hotkey}.",
                    ToolTipIcon.None);
                return;
            }
            if (grab.Text.Length > MaxChars)
            {
                _tray.ShowBalloonTip(4000, "Text is too long", $"Select up to {MaxChars:N0} characters at a time.", ToolTipIcon.Warning);
                return;
            }

            var where = anchor ?? Native.CaretScreenPos(target) ?? Cursor.Position;
            await ShowCard(target, grab.Text, where);
        }
        catch (Exception e)
        {
            Log.Write("check flow failed: " + e);
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Runs the AI grammar check and merges its fixes with LanguageTool's. On failure, returns <paramref name="lt"/> itself.</summary>
    private static async Task<CheckResult> AddAiIssues(IAiRewriter ai, string text, CheckResult lt, CancellationToken ct)
    {
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var corrected = await ai.RewriteAsync(text, RewriteStyle.Fix, ct);
            var aiIssues = AiGrammar.IssuesFromCorrection(text, corrected);
            var merged = AiGrammar.Merge(text, lt.Issues, aiIssues);
            Log.Write($"ai: chars={text.Length} ai_issues={aiIssues.Count} added={merged.Count - lt.Issues.Count} ms={sw.ElapsedMilliseconds}");
            return lt with { Issues = merged };
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception e)
        {
            Log.Write("ai check failed: " + e.Message);
            return lt;
        }
    }

    private static string ProcessNameOf(IntPtr hwnd)
    {
        try
        {
            Native.GetWindowThreadProcessId(hwnd, out uint pid);
            return System.Diagnostics.Process.GetProcessById((int)pid).ProcessName;
        }
        catch { return ""; }
    }

    private async Task ShowCard(IntPtr target, string text, Point anchor)
    {
        var ai = _settings.CreateAi();
        Func<RewriteStyle, CancellationToken, Task<string>>? rewrite = null;
        if (ai is not null) rewrite = (style, ct) => ai.RewriteAsync(text, style, ct);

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

            var sw = System.Diagnostics.Stopwatch.StartNew();
            var result = await _lt.CheckAsync(text, _settings.Language, _settings.MotherTongue, _settings.Picky,
                _settings.PreferredEnglish, card.Token);
            Log.Write($"result: lang={result.LanguageCode} issues={result.Issues.Count} ms={sw.ElapsedMilliseconds}");
            if (!card.IsDisposed) card.ShowResult(result);

            // Then let the AI look for mistakes LanguageTool missed, and add them to the list.
            if (ai is not null && _settings.AiCheck != AiCheckMode.Off && !card.IsDisposed)
            {
                card.SetNote("Asking the AI for more fixes…");
                var merged = await AddAiIssues(ai, text, result, card.Token);
                if (card.IsDisposed || !card.ShowingTypemendes) return;
                if (merged.Issues.Count != result.Issues.Count) card.ShowResult(merged);
                else card.SetNote(merged == result ? "AI check failed; see log." : "The AI found nothing more.");
            }
        }
        catch (OperationCanceledException) { }
        catch (LanguageToolException e)
        {
            Log.Write("check error: " + e.Message);
            if (card.IsDisposed) return;
            if (!LanguageToolHost.IsInstalled && _lt.BaseUri.IsLoopback)
            {
                card.ShowError("Typemend's grammar engine isn't installed yet. It's a one-time download.", offerSettings: false,
                    actionLabel: "Install it now", action: () => ShowSetup(startNow: true));
                return;
            }
            card.ShowError(e.Message, offerSettings: true);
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
                ApplyLiveSettings();
                _liveCheckedKey = null;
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
        _live.Dispose();
        _liveTimer.Stop();
        _badge.Close();
        HideStrip();
        _strip.Close();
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
    public event Action<int>? HotkeyPressed;

    public HotkeyWindow() => CreateHandle(new CreateParams());

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_HOTKEY) HotkeyPressed?.Invoke((int)m.WParam);
        base.WndProc(ref m);
    }

    public void BeginInvokeSafe(Action a)
    {
        if (_ui is null) a();
        else _ui.Post(_ => a(), null);
    }
}
