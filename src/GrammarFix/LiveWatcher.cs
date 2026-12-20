using System.Diagnostics;
using System.Windows.Automation;

namespace GrammarFix;

/// <summary>What the user is typing into right now, read through Windows UI Automation.</summary>
internal sealed record FocusSnapshot(IntPtr Window, int ProcessId, string ProcessName, string Text, Rectangle Bounds, string ElementKey);

/// <summary>
/// Polls the focused UI element twice a second on a background thread. When it is an editable text box
/// (not a password field, not in a blocked app), it reads the box's current text and raises
/// <see cref="Snapshot"/>. It reads only the focused box's text, never keystrokes.
/// </summary>
internal sealed class LiveWatcher : IDisposable
{
    private const int MaxChars = 6000;
    private readonly Thread _thread;
    private volatile bool _stop;
    private readonly int _ownPid = Environment.ProcessId;
    private readonly Dictionary<int, string> _processNames = new();

    public volatile bool Enabled = true;
    public volatile string[] BlockedProcesses = Array.Empty<string>();

    /// <summary>Raised on the background thread. Null means "no editable box has focus".</summary>
    public event Action<FocusSnapshot?>? Snapshot;

    public LiveWatcher()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "GrammarFix live watcher" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    private void Run()
    {
        string lastError = "";
        while (!_stop)
        {
            FocusSnapshot? snap = null;
            if (Enabled)
            {
                try { snap = Read(); }
                catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException
                                              or System.Runtime.InteropServices.COMException or TimeoutException)
                {
                    snap = null;
                }
                catch (Exception e)
                {
                    if (e.Message != lastError) { Log.Write("live watcher: " + e.GetType().Name + ": " + e.Message); lastError = e.Message; }
                    snap = null;
                }
            }
            try { Snapshot?.Invoke(snap); } catch (Exception e) { Log.Write("live snapshot handler: " + e.Message); }
            Thread.Sleep(Enabled ? 500 : 1500);
        }
    }

    private static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase)
        { "chrome", "msedge", "firefox", "opera", "brave", "vivaldi", "msedgewebview2" };

    private string _lastLoggedKey = "";

    /// <summary>Writes one diagnostic line per newly focused element (control type and decision, never text).</summary>
    private void Note(string key, string app, string type, string decision)
    {
        if (key == _lastLoggedKey) return;
        _lastLoggedKey = key;
        Log.Write($"focus: app={app} type={type} -> {decision}");
    }

    private FocusSnapshot? Read()
    {
        var el = AutomationElement.FocusedElement;
        if (el is null) return null;
        var cur = el.Current;
        if (cur.ProcessId == _ownPid) return null;
        var key = $"{cur.ProcessId}:{string.Join('.', el.GetRuntimeId())}";
        var name = ProcessName(cur.ProcessId);
        var type = cur.ControlType;
        var typeName = type.ProgrammaticName.Replace("ControlType.", "");

        if (cur.IsPassword) { Note(key, name, typeName, "skip: password"); return null; }
        if (type != ControlType.Edit && type != ControlType.Document) { Note(key, name, typeName, "skip: not a text box"); return null; }
        foreach (var b in BlockedProcesses)
            if (b.Length > 0 && name.Equals(b, StringComparison.OrdinalIgnoreCase)) { Note(key, name, typeName, "skip: blocked app"); return null; }

        string? text = null;
        bool hasValue = el.TryGetCurrentPattern(ValuePattern.Pattern, out var vp);
        bool hasText = el.TryGetCurrentPattern(TextPattern.Pattern, out var tp);
        // In a browser, a Document without a writable value is the page itself, not a text box.
        if (type == ControlType.Document && !hasValue && Browsers.Contains(name))
        {
            Note(key, name, typeName, $"skip: browser page (text={hasText})");
            return null;
        }
        if (hasValue)
        {
            var v = (ValuePattern)vp;
            if (v.Current.IsReadOnly) { Note(key, name, typeName, "skip: read-only"); return null; }
            text = v.Current.Value;
        }
        if (string.IsNullOrEmpty(text) && hasText)
            text = ((TextPattern)tp).DocumentRange.GetText(MaxChars);
        if (text is null) { Note(key, name, typeName, $"skip: no readable text (value={hasValue}, text={hasText})"); return null; }
        if (text.Length > MaxChars) text = text[..MaxChars];

        var r = cur.BoundingRectangle;
        var bounds = r.IsEmpty || double.IsInfinity(r.Width)
            ? Rectangle.Empty
            : new Rectangle((int)r.Left, (int)r.Top, (int)r.Width, (int)r.Height);
        Note(key, name, typeName, $"watch (value={hasValue}, text={hasText}, bounds={(bounds.IsEmpty ? "none" : "ok")})");
        return new FocusSnapshot(Native.GetForegroundWindow(), cur.ProcessId, name, text, bounds, key);
    }

    private string ProcessName(int pid)
    {
        if (_processNames.TryGetValue(pid, out var n)) return n;
        try { n = Process.GetProcessById(pid).ProcessName; } catch { n = ""; }
        if (_processNames.Count > 200) _processNames.Clear();
        return _processNames[pid] = n;
    }

    public void Dispose() => _stop = true;
}
