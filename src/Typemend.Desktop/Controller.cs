using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Typemend.Core;
using Typemend.Desktop.Platform;
using Typemend.Desktop.Ui;

namespace Typemend.Desktop;

/// <summary>The hotkey, the check flow, live checking, the Tab strip and prediction. Runs on the UI thread.</summary>
internal sealed class Controller : IDisposable
{
    private const int HotkeyId = 1, TabHotkeyId = 2;
    private const int MaxChars = 10_000;

    private Settings _settings = Settings.Load();
    private readonly IPlatform _p;
    private readonly TextBridge _bridge;
    private readonly LanguageToolHost _host = new();
    private LanguageToolClient _lt;
    private Task<bool>? _serverStart;
    private readonly StripWindow _strip = new();
    private readonly BadgeWindow _badge = new();
    private readonly DispatcherTimer _liveTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private CardWindow? _card;
    private SettingsWindow? _settingsWindow;
    private bool _busy, _paused, _reading, _tabRegistered;
    private FocusInfo? _focus, _stripFor;
    private string? _prediction;
    private DateTime _focusChanged;
    private bool _livePending;
    private string? _liveCheckedKey, _liveCheckedText;
    private int _liveCheckedCount;
    private CheckResult? _liveCheckedResult;
    private CancellationTokenSource? _liveCts;

    public event Action<string>? StatusChanged;   // tray menu text about LanguageTool
    public event Action<string, string>? Notify;  // title, message
    public string HotkeyLabel => HotkeySpec.Find(_settings.Hotkey).Display;
    public bool LiveEnabled => _settings.LiveMode;
    public bool Paused => _paused;

    public Controller(IPlatform platform)
    {
        _p = platform;
        _bridge = new TextBridge(platform, () => _strip.Clipboard);
        _lt = new LanguageToolClient(_settings.LanguageToolUrl);
        _p.HotkeyPressed += id => Dispatcher.UIThread.Post(() =>
        {
            if (id == HotkeyId) OnHotkey();
            else if (id == TabHotkeyId) OnTabPressed();
        });
        _strip.StripClicked += OnTabPressed;
        _badge.BadgeClicked += OnBadgeClicked;
        _liveTimer.Tick += (_, _) => PollFocus();
    }

    public void Start()
    {
        RegisterHotkey(showErrors: true);
        if (NeedsSetup) ShowSetup(startNow: true);
        else StartServer();
        _liveTimer.Start();
        if (_p.SetupProblem() is { } problem)
        {
            Log.Write("setup: permission missing");
            ShowSettings();
            WatchPermission();
        }
    }

    /// <summary>Tells the user as soon as the OS permission starts working, so they don't have to guess or restart.</summary>
    private void WatchPermission()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) =>
        {
            if (_p.SetupProblem() is not null) return;
            timer.Stop();
            Log.Write("setup: permission granted");
            Notify?.Invoke("Typemend is ready", "It can now read and fix text in your apps. Start typing in any text box.");
        };
        timer.Start();
    }

    // ---------- hotkey ----------

    private void RegisterHotkey(bool showErrors)
    {
        _p.UnregisterHotkey(HotkeyId);
        if (!_p.SupportsGlobalHotkeys) return;
        var h = HotkeySpec.Find(_settings.Hotkey);
        if (!_p.RegisterHotkey(HotkeyId, h.Mods, h.Key) && showErrors)
            Notify?.Invoke("Hotkey is taken", $"{h.Display} is used by another app. Pick a different hotkey in Settings.");
    }

    /// <summary>"Typemend --check" from a desktop shortcut, or the tray menu.</summary>
    public void OnCommand(string cmd)
    {
        if (cmd == "check") OnHotkey();
        else if (cmd == "settings") ShowSettings();
    }

    public async void OnHotkey()
    {
        if (_busy || _paused) return;
        if (_card is { IsClosed: false }) { _card.CloseCard(); return; }
        await _p.WaitForModifiersReleasedAsync();
        var target = _p.CaptureTarget();
        await RunCheckFlow(target, selectAllFirst: false, anchor: null);
    }

    private async Task RunCheckFlow(object? target, bool selectAllFirst, PixelPoint? anchor)
    {
        if (_busy) return;
        _busy = true;
        HideBadge();
        try
        {
            var app = _p.AppName(target);
            var grab = await _bridge.CopySelectionAsync(target, _settings.SelectAllIfNothingSelected, selectAllFirst);
            Log.Write($"check: app={app} chars={grab?.Text.Length ?? 0} selectAll={grab?.UsedSelectAll}");
            if (grab is null || string.IsNullOrWhiteSpace(grab.Text))
            {
                Notify?.Invoke("Nothing to check", $"Couldn't read any text from {(app.Length > 0 ? app : "that app")}. Select some text first, then press {HotkeyLabel}.");
                return;
            }
            if (grab.Text.Length > MaxChars)
            {
                Notify?.Invoke("Text is too long", $"Select up to {MaxChars:N0} characters at a time.");
                return;
            }
            var where = anchor ?? _p.PointerPosition() ?? new PixelPoint(200, 200);
            await ShowCard(target, grab.Text, where);
        }
        catch (Exception e) { Log.Write("check flow failed: " + e); }
        finally { _busy = false; }
    }

    private async Task ShowCard(object? target, string text, PixelPoint anchor)
    {
        var ai = _settings.CreateAi();
        Func<RewriteStyle, CancellationToken, Task<string>>? rewrite = ai is null ? null : (style, ct) => ai.RewriteAsync(text, style, ct);
        var card = new CardWindow(text, anchor, rewrite);
        _card = card;
        card.ReplaceRequested += async fixedText =>
        {
            if (!await _bridge.PasteAsync(target, fixedText))
                Notify?.Invoke("Copied instead", "Couldn't switch back to the app, so the corrected text is on your clipboard. Paste it yourself.");
        };
        card.SettingsRequested += () => Dispatcher.UIThread.Post(ShowSettings);
        card.Closed += (_, _) => { if (_card == card) _card = null; };
        card.Show();
        card.Activate();

        try
        {
            if (_serverStart is { IsCompleted: false })
                await Task.WhenAny(_serverStart, Task.Delay(TimeSpan.FromSeconds(60), card.Token));
            if (_serverStart is { IsCompleted: true, Result: false } && _settings.AutoStartLocalServer && LanguageToolHost.IsInstalled)
                StartServer();

            var sw = Stopwatch.StartNew();
            var result = await _lt.CheckAsync(text, _settings.Language, _settings.MotherTongue, _settings.Picky, _settings.PreferredEnglish, card.Token);
            Log.Write($"result: lang={result.LanguageCode} issues={result.Issues.Count} ms={sw.ElapsedMilliseconds}");
            if (!card.IsClosed) card.ShowResult(result);

            if (ai is not null && _settings.AiCheck != AiCheckMode.Off && !card.IsClosed)
            {
                card.SetNote("Asking the AI for more fixes…");
                var merged = await AddAiIssues(ai, text, result, card.Token);
                if (card.IsClosed || !card.ShowingGrammarFixes) return;
                if (merged.Issues.Count != result.Issues.Count) card.ShowResult(merged);
                else card.SetNote(ReferenceEquals(merged, result) ? "AI check failed; see log." : "The AI found nothing more.");
            }
        }
        catch (OperationCanceledException) { }
        catch (LanguageToolException e)
        {
            Log.Write("check error: " + e.Message);
            if (card.IsClosed) return;
            if (!LanguageToolHost.IsInstalled && _lt.BaseUri.IsLoopback)
            {
                card.ShowError("Typemend's grammar engine isn't installed yet. It's a one-time download.", offerSettings: false,
                    actionLabel: "Install it now", action: () => ShowSetup(startNow: true));
                return;
            }
            card.ShowError(e.Message, offerSettings: true);
        }
    }

    private static async Task<CheckResult> AddAiIssues(IAiRewriter ai, string text, CheckResult lt, CancellationToken ct)
    {
        var (result, aiIssues, ms, error) = await Assist.AddAiIssuesAsync(ai, text, lt, ct);
        if (error is not null) Log.Write("ai check failed: " + error);
        else Log.Write($"ai: chars={text.Length} ai_issues={aiIssues} added={result.Issues.Count - lt.Issues.Count} ms={ms}");
        return result;
    }

    // ---------- live checking ----------

    private async void PollFocus()
    {
        if (_reading || !_settings.LiveMode || _paused || !_p.SupportsLive || _busy) return;
        _reading = true;
        FocusInfo? snap = null;
        try
        {
            snap = await Task.Run(() => _p.ReadFocus());
            if (snap is not null && _settings.BlockedAppList().Any(a => string.Equals(a, snap.App, StringComparison.OrdinalIgnoreCase))) snap = null;
        }
        catch (Exception e) { Log.Write("focus read failed: " + e.Message); }
        finally { _reading = false; }
        OnFocus(snap);

        if (_livePending && _focus is not null && DateTime.UtcNow - _focusChanged >= TimeSpan.FromMilliseconds(800))
        {
            _livePending = false;
            _ = RunLiveCheck(_focus);
        }
    }

    private void OnFocus(FocusInfo? snap)
    {
        if (_card is { IsClosed: false } || snap is null || string.IsNullOrWhiteSpace(snap.Text))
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
            HideStrip();
            if (!sameBox) HideBadge();
        }
        _focus = snap;
        if (_badge.IsVisible) _badge.PlaceAt(snap.Bounds);
    }

    private async Task RunLiveCheck(FocusInfo snap)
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
            var result = await _lt.CheckAsync(snap.Text, _settings.Language, _settings.MotherTongue, _settings.Picky, _settings.PreferredEnglish, cts.Token);
            if (cts.IsCancellationRequested || _focus?.ElementKey != snap.ElementKey || _card is { IsClosed: false }) return;
            _liveCheckedKey = snap.ElementKey;
            _liveCheckedText = snap.Text;
            _liveCheckedCount = result.Issues.Count;
            _liveCheckedResult = result;
            ShowBadge(_focus ?? snap, result.Issues.Count);
            ShowStrip(_focus ?? snap, result);
            var predictTask = OfferPrediction(snap, cts.Token);

            if (_settings.AiCheck == AiCheckMode.AlsoWhileTyping && _settings.CreateAi() is { } ai)
            {
                var merged = await AddAiIssues(ai, snap.Text, result, cts.Token);
                if (!cts.IsCancellationRequested && _focus?.ElementKey == snap.ElementKey && _focus.Text == snap.Text
                    && _card is not { IsClosed: false } && merged.Issues.Count != result.Issues.Count)
                {
                    _liveCheckedCount = merged.Issues.Count;
                    _liveCheckedResult = merged;
                    ShowBadge(_focus, merged.Issues.Count);
                    ShowStrip(_focus, merged);
                }
            }
            await predictTask;
            Log.Write($"live: app={snap.App} chars={snap.Text.Length} lang={result.LanguageCode} issues={result.Issues.Count}");
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            Log.Write("live check failed: " + e.Message);
            HideBadge();
        }
    }

    private void ShowBadge(FocusInfo snap, int count)
    {
        if (snap.Bounds.Width == 0) return;
        _badge.SetCount(count);
        if (!_badge.IsVisible) _badge.Show();
        _badge.PlaceAt(snap.Bounds);
    }

    private void HideBadge()
    {
        _liveCts?.Cancel();
        if (_badge.IsVisible) _badge.Hide();
        HideStrip();
    }

    private void ShowStrip(FocusInfo snap, CheckResult result)
    {
        if (!_settings.TabToApply || snap.Bounds.Width == 0) { HideStrip(); return; }
        var c = Corrector.Apply(snap.Text, result.Issues);
        if (c.AppliedCount == 0) { HideStrip(); return; }
        _stripFor = snap;
        _prediction = null;
        _strip.ShowFixes(c.Segments, snap.Bounds);
        RegisterTab();
    }

    private void RegisterTab()
    {
        if (!_tabRegistered && _p.SupportsGlobalHotkeys)
        {
            _tabRegistered = _p.RegisterHotkey(TabHotkeyId, Mods.None, HotKey.Tab);
            if (!_tabRegistered) Log.Write("tab hotkey unavailable");
        }
    }

    private void HideStrip()
    {
        if (_tabRegistered) { _p.UnregisterHotkey(TabHotkeyId); _tabRegistered = false; }
        _stripFor = null;
        _prediction = null;
        if (_strip.IsVisible) _strip.Hide();
    }

    private async Task OfferPrediction(FocusInfo snap, CancellationToken ct)
    {
        if (!_settings.PredictText || snap.Bounds.Width == 0 || _strip.IsVisible || !Assist.ShouldPredict(snap.Text)) return;
        if (_settings.CreateAi() is not { } ai) return;
        try
        {
            var sw = Stopwatch.StartNew();
            var continuation = await ai.ContinueAsync(snap.Text, ct);
            Log.Write($"predict: chars={snap.Text.Length} words={continuation.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length} ms={sw.ElapsedMilliseconds}");
            if (continuation.Length == 0 || ct.IsCancellationRequested) return;
            if (_focus?.ElementKey != snap.ElementKey || _focus.Text != snap.Text || _card is { IsClosed: false } || _strip.IsVisible) return;
            _stripFor = _focus;
            _prediction = continuation;
            _strip.ShowPrediction(snap.Text, continuation, _focus.Bounds);
            RegisterTab();
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { Log.Write("predict failed: " + e.Message); }
    }

    private async void OnTabPressed()
    {
        var snap = _stripFor;
        var prediction = _prediction;
        HideStrip();
        if (snap is null || _busy) return;
        _busy = true;
        try
        {
            if (!_p.Activate(snap.Target)) { Log.Write($"tab: app={snap.App} couldn't switch back"); return; }
            if (prediction is not null)
            {
                _p.Send(Shortcut.MoveToEnd);
                await Task.Delay(20);
                await _bridge.PasteAsync(snap.Target, prediction);
                Log.Write($"predict-accept: app={snap.App} chars={prediction.Length}");
                return;
            }
            var grab = await _bridge.CopySelectionAsync(snap.Target, selectAllIfEmpty: false, selectAllFirst: true);
            if (grab is null || string.IsNullOrWhiteSpace(grab.Text)) { Log.Write($"tab-apply: app={snap.App} couldn't copy the text"); return; }
            var result = await _lt.CheckAsync(grab.Text, _settings.Language, _settings.MotherTongue, _settings.Picky, _settings.PreferredEnglish);
            if (_settings.AiCheck == AiCheckMode.AlsoWhileTyping && _settings.CreateAi() is { } ai)
                result = await AddAiIssues(ai, grab.Text, result, CancellationToken.None);
            var c = Corrector.Apply(grab.Text, result.Issues);
            Log.Write($"tab-apply: app={snap.App} chars={grab.Text.Length} fixes={c.AppliedCount}");
            if (c.AppliedCount == 0) { _p.Send(Shortcut.MoveToEnd); return; }
            await _bridge.PasteAsync(snap.Target, c.Text);
        }
        catch (Exception e) { Log.Write("tab failed: " + e.Message); }
        finally
        {
            _busy = false;
            _liveCheckedKey = null;
        }
    }

    private async void OnBadgeClicked()
    {
        var snap = _focus;
        if (snap is null || _busy) return;
        var anchor = _badge.Position;
        HideBadge();
        _p.Activate(snap.Target);
        await Task.Delay(100);
        await RunCheckFlow(snap.Target, selectAllFirst: true, anchor: anchor);
    }

    // ---------- tray actions ----------

    public void TogglePause()
    {
        _paused = !_paused;
        if (_paused) { _p.UnregisterHotkey(HotkeyId); HideBadge(); }
        else RegisterHotkey(showErrors: true);
    }

    public void ToggleLive()
    {
        _settings.LiveMode = !_settings.LiveMode;
        _settings.Save();
        if (!_settings.LiveMode) HideBadge();
    }

    public void ShowSettings()
    {
        if (_settingsWindow is not null) { _settingsWindow.Activate(); return; }
        var problem = _p.SetupProblem();
        var w = new SettingsWindow(_settings, problem, problem is null ? null : _p.RequestPermission);
        _settingsWindow = w;
        w.Closed += (_, _) =>
        {
            _settingsWindow = null;
            if (!w.Saved) return;
            var oldUrl = _lt.BaseUri;
            _settings = Settings.Load();
            if (!_paused) RegisterHotkey(showErrors: true);
            _liveCheckedKey = null;
            var client = new LanguageToolClient(_settings.LanguageToolUrl);
            if (client.BaseUri != oldUrl) { _lt.Dispose(); _lt = client; StartServer(); }
            else client.Dispose();
            WarmUpAi();
        };
        w.Show();
        w.Activate();
    }

    /// <summary>The local grammar engine isn't installed yet, and we're meant to run it ourselves.</summary>
    private bool NeedsSetup => _lt.BaseUri.IsLoopback && _settings.AutoStartLocalServer && !LanguageToolHost.IsInstalled;

    private Ui.SetupWindow? _setup;

    /// <summary>Shows the window that downloads LanguageTool. On first launch it starts right away.</summary>
    public void ShowSetup(bool startNow = false)
    {
        if (_setup is { IsVisible: true }) { _setup.Activate(); return; }
        StatusChanged?.Invoke("LanguageTool: not installed");
        _setup = new Ui.SetupWindow();
        _setup.Installed += () => Dispatcher.UIThread.Post(StartServer);
        _setup.Show();
        if (startNow) _setup.StartNow();
    }

    private void StartServer()
    {
        WarmUpAi();
        StatusChanged?.Invoke("LanguageTool: starting…");
        _serverStart = _settings.AutoStartLocalServer ? _host.EnsureRunningAsync(_lt) : _lt.IsAliveAsync();
        _serverStart.ContinueWith(t =>
        {
            bool up = t.Status == TaskStatus.RanToCompletion && t.Result;
            var text = up ? "LanguageTool: running"
                : LanguageToolHost.IsInstalled || !_lt.BaseUri.IsLoopback ? "LanguageTool: not responding"
                : "LanguageTool: not installed";
            Dispatcher.UIThread.Post(() => StatusChanged?.Invoke(text));
        }, TaskScheduler.Default);
    }

    private void WarmUpAi()
    {
        if (!_settings.PredictText || _settings.CreateAi() is not OpenAiCompatibleRewriter { IsOllama: true } ai) return;
        _ = Task.Run(async () =>
        {
            var sw = Stopwatch.StartNew();
            try { await ai.ContinueAsync("Hi, how are"); Log.Write($"ai warm-up: ms={sw.ElapsedMilliseconds}"); }
            catch (Exception e) { Log.Write("ai warm-up failed: " + e.Message); }
        });
    }

    public void Dispose()
    {
        _liveTimer.Stop();
        _p.UnregisterHotkey(HotkeyId);
        HideStrip();
        _host.Dispose();
        _lt.Dispose();
    }
}
