using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;

namespace Fluentype.Desktop.Platform;

/// <summary>
/// Linux desktop. On X11: global hotkeys with XGrabKey, keystrokes with XTest, the active window from EWMH,
/// and the focused text box from AT-SPI (the Linux accessibility bus).
/// On Wayland, apps may not grab keys or type into other apps, so the hotkey is a desktop shortcut that runs
/// "Fluentype --check", and keystrokes go through wtype or ydotool when one of them is installed.
/// </summary>
internal sealed unsafe class LinuxPlatform : IPlatform
{
    private readonly bool _wayland;
    private readonly IntPtr _display;                 // for sending keys and reading windows (guarded by _lock)
    private readonly object _lock = new();
    private readonly Thread? _eventThread;
    private readonly ConcurrentQueue<Action<IntPtr>> _hotkeyOps = new(); // run on the event thread's display
    private readonly Dictionary<int, (int code, uint mods)> _grabs = new();
    private volatile bool _stop;
    private volatile AtSpi? _atspi;
    private DateTime _atspiRetry;

    public LinuxPlatform()
    {
        _wayland = string.Equals(Environment.GetEnvironmentVariable("XDG_SESSION_TYPE"), "wayland", StringComparison.OrdinalIgnoreCase)
                   || (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")) && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")));
        try
        {
            X11.XInitThreads();
            X11.InstallErrorHandler();
            _display = X11.XOpenDisplay(IntPtr.Zero);
        }
        catch (DllNotFoundException) { _display = IntPtr.Zero; }

        if (_display != IntPtr.Zero && !_wayland)
        {
            _eventThread = new Thread(EventLoop) { IsBackground = true, Name = "X11 hotkeys" };
            _eventThread.Start();
        }
        _ = Task.Run(ConnectAtSpi);
    }

    public string Name => _wayland ? "Linux (Wayland)" : "Linux (X11)";
    public bool SupportsGlobalHotkeys => !_wayland && _display != IntPtr.Zero;
    public bool SupportsLive => !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS"));

    private void ConnectAtSpi()
    {
        if (_atspi is not null || DateTime.UtcNow < _atspiRetry) return;
        _atspiRetry = DateTime.UtcNow.AddSeconds(30);
        try { _atspi = new AtSpi { CaptureTarget = CaptureTarget }; Log.Write("AT-SPI connected"); }
        catch (Exception e) { Log.Write("AT-SPI unavailable: " + e.Message); }
    }

    public string? SetupProblem()
    {
        if (_wayland && !HaveTool("wtype") && !HaveTool("ydotool"))
            return "On Wayland, install wtype (or ydotool) so Fluentype can copy and paste for you, and add a keyboard shortcut in your desktop settings that runs: Fluentype --check";
        if (_wayland)
            return "On Wayland, add a keyboard shortcut in your desktop settings that runs: Fluentype --check";
        if (_display == IntPtr.Zero) return "Couldn't connect to the X display.";
        if (SupportsLive && !AtSpi.IsEnabled())
            return "Live checking needs desktop accessibility turned on, so apps share what you type with Fluentype. Turn it on, then restart the apps you write in.";
        return null;
    }

    public void RequestPermission()
    {
        try { AtSpi.Enable(); Log.Write("desktop accessibility turned on"); }
        catch (Exception e) { Log.Write("couldn't turn on desktop accessibility: " + e.Message); }
    }

    public event Action<int>? HotkeyPressed;

    // ---------- hotkeys ----------

    private static ulong KeySym(HotKey k) => k switch
    {
        HotKey.G => X11.XK_g, HotKey.Space => X11.XK_space, HotKey.Enter => X11.XK_Return, HotKey.Tab => X11.XK_Tab, _ => X11.XK_g,
    };

    private static uint XMods(Mods m) =>
        (m.HasFlag(Mods.Ctrl) ? X11.ControlMask : 0) | (m.HasFlag(Mods.Alt) ? X11.Mod1Mask : 0) |
        (m.HasFlag(Mods.Shift) ? X11.ShiftMask : 0) | (m.HasFlag(Mods.Meta) ? X11.Mod4Mask : 0);

    // Grab with and without Caps Lock / Num Lock, or the hotkey stops working when either is on.
    private static readonly uint[] LockVariants = { 0, X11.LockMask, X11.Mod2Mask, X11.LockMask | X11.Mod2Mask };

    public bool RegisterHotkey(int id, Mods mods, HotKey key)
    {
        if (!SupportsGlobalHotkeys) return false;
        var done = new TaskCompletionSource<bool>();
        _hotkeyOps.Enqueue(d =>
        {
            Ungrab(d, id);
            var code = X11.XKeysymToKeycode(d, KeySym(key));
            var xm = XMods(mods);
            var root = X11.XDefaultRootWindow(d);
            X11.LastErrorCode = 0;
            foreach (var v in LockVariants) X11.XGrabKey(d, code, xm | v, root, 0, X11.GrabModeAsync, X11.GrabModeAsync);
            X11.XSync(d, 0);
            bool ok = X11.LastErrorCode == 0;
            if (ok) _grabs[id] = (code, xm);
            else foreach (var v in LockVariants) X11.XUngrabKey(d, code, xm | v, root);
            done.TrySetResult(ok);
        });
        return done.Task.Wait(2000) && done.Task.Result;
    }

    public void UnregisterHotkey(int id)
    {
        if (!SupportsGlobalHotkeys) return;
        _hotkeyOps.Enqueue(d => Ungrab(d, id));
    }

    private void Ungrab(IntPtr d, int id)
    {
        if (!_grabs.Remove(id, out var g)) return;
        var root = X11.XDefaultRootWindow(d);
        foreach (var v in LockVariants) X11.XUngrabKey(d, g.code, g.mods | v, root);
        X11.XFlush(d);
    }

    private void EventLoop()
    {
        var d = X11.XOpenDisplay(IntPtr.Zero);
        if (d == IntPtr.Zero) return;
        var fd = X11.XConnectionNumber(d);
        var ev = new X11.XEvent();
        const uint relevant = X11.ShiftMask | X11.ControlMask | X11.Mod1Mask | X11.Mod4Mask;
        while (!_stop)
        {
            while (_hotkeyOps.TryDequeue(out var op)) op(d);
            if (X11.XPending(d) == 0)
            {
                var pfd = new PollFd { fd = fd, events = 1 };
                poll(&pfd, 1, 100);
                continue;
            }
            X11.XNextEvent(d, &ev);
            if (ev.type != X11.KeyPress) continue;
            foreach (var (id, g) in _grabs)
                if (g.code == ev.keycode && g.mods == (ev.state & relevant))
                    HotkeyPressed?.Invoke(id);
        }
        X11.XCloseDisplay(d);
    }

    [StructLayout(LayoutKind.Sequential)] private struct PollFd { public int fd; public short events, revents; }
    [DllImport("libc", SetLastError = true)] private static extern int poll(PollFd* fds, ulong nfds, int timeout);

    // ---------- windows ----------

    public object? CaptureTarget()
    {
        if (_display == IntPtr.Zero) return null;
        lock (_lock)
        {
            var w = X11.GetWindowProp(_display, X11.XDefaultRootWindow(_display), "_NET_ACTIVE_WINDOW");
            return w == IntPtr.Zero ? null : w;
        }
    }

    public string AppName(object? target)
    {
        if (target is not IntPtr w || _display == IntPtr.Zero) return "";
        lock (_lock)
        {
            var pid = X11.GetCardinalProp(_display, w, "_NET_WM_PID");
            if (pid > 0)
            {
                try { return File.ReadAllText($"/proc/{pid}/comm").Trim(); } catch { }
            }
            if (X11.XGetClassHint(_display, w, out var hint) != 0)
            {
                var name = Marshal.PtrToStringAnsi(hint.res_class) ?? "";
                if (hint.res_name != IntPtr.Zero) X11.XFree(hint.res_name);
                if (hint.res_class != IntPtr.Zero) X11.XFree(hint.res_class);
                return name;
            }
        }
        return "";
    }

    public bool IsFront(object target) => target is IntPtr w && CaptureTarget() is IntPtr a && a == w;

    public bool Activate(object target)
    {
        if (target is not IntPtr w || _display == IntPtr.Zero) return false;
        if (IsFront(target)) return true;
        lock (_lock) X11.RequestActivate(_display, w);
        for (int i = 0; i < 20; i++)
        {
            if (IsFront(target)) return true;
            Thread.Sleep(15);
        }
        return IsFront(target);
    }

    public PixelPoint? PointerPosition()
    {
        if (_display == IntPtr.Zero) return null;
        lock (_lock)
        {
            return X11.XQueryPointer(_display, X11.XDefaultRootWindow(_display), out _, out _, out int x, out int y, out _, out _, out _) != 0
                ? new PixelPoint(x, y) : null;
        }
    }

    // ---------- keystrokes ----------

    public void Send(Shortcut s)
    {
        if (_wayland || _display == IntPtr.Zero) { SendWithTool(s); return; }
        var (key, ctrl) = s switch
        {
            Shortcut.Copy => (X11.XK_c, true),
            Shortcut.Paste => (X11.XK_v, true),
            Shortcut.SelectAll => (X11.XK_a, true),
            _ => (X11.XK_End, true), // Ctrl+End: end of the whole text box
        };
        lock (_lock)
        {
            uint ctl = X11.XKeysymToKeycode(_display, X11.XK_Control_L);
            uint k = X11.XKeysymToKeycode(_display, key);
            if (ctrl) X11.XTestFakeKeyEvent(_display, ctl, 1, 0);
            X11.XTestFakeKeyEvent(_display, k, 1, 0);
            X11.XTestFakeKeyEvent(_display, k, 0, 0);
            if (ctrl) X11.XTestFakeKeyEvent(_display, ctl, 0, 0);
            X11.XFlush(_display);
        }
    }

    private static void SendWithTool(Shortcut s)
    {
        var key = s switch { Shortcut.Copy => "c", Shortcut.Paste => "v", Shortcut.SelectAll => "a", _ => "End" };
        if (HaveTool("wtype"))
            RunTool("wtype", "-M", "ctrl", "-k", key == "End" ? "End" : key, "-m", "ctrl");
        else if (HaveTool("ydotool"))
        {
            // Linux input event codes: 29 = left Ctrl, 46 = C, 47 = V, 30 = A, 107 = End.
            var code = s switch { Shortcut.Copy => "46", Shortcut.Paste => "47", Shortcut.SelectAll => "30", _ => "107" };
            RunTool("ydotool", "key", "29:1", code + ":1", code + ":0", "29:0");
        }
    }

    private static readonly ulong[] ModifierSyms =
        { X11.XK_Control_L, X11.XK_Control_R, X11.XK_Shift_L, X11.XK_Shift_R, X11.XK_Alt_L, X11.XK_Alt_R, X11.XK_Super_L, X11.XK_Super_R, X11.XK_ISO_Level3_Shift };

    public Task WaitForModifiersReleasedAsync()
    {
        if (_display == IntPtr.Zero || _wayland) return Waits.WhileAsync(() => false, delayIfNoCheck: 150);
        var codes = ModifierSyms.Select(s => X11.XKeysymToKeycode(_display, s)).Where(c => c != 0).ToArray();
        return Waits.WhileAsync(() => AnyHeld(codes));
    }

    private bool AnyHeld(byte[] codes)
    {
        lock (_lock)
        {
            byte* keys = stackalloc byte[32];
            X11.XQueryKeymap(_display, keys);
            foreach (var c in codes) if ((keys[c >> 3] & (1 << (c & 7))) != 0) return true;
        }
        return false;
    }

    // ---------- focused text box ----------

    public FocusInfo? ReadFocus()
    {
        if (_atspi is null) { ConnectAtSpi(); return null; }
        return _atspi.ReadFocus();
    }

    // ---------- helpers ----------

    internal static bool HaveTool(string tool) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':').Any(d => d.Length > 0 && File.Exists(Path.Combine(d, tool)));

    private static void RunTool(string file, params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo(file) { UseShellExecute = false, RedirectStandardError = true };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            p?.WaitForExit(2000);
        }
        catch (Exception e) { Log.Write($"{file} failed: {e.Message}"); }
    }

    public void Dispose()
    {
        _stop = true;
        _eventThread?.Join(500);
        _atspi?.Dispose();
        if (_display != IntPtr.Zero) X11.XCloseDisplay(_display);
    }
}
