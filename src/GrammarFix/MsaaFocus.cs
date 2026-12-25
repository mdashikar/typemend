using System.Diagnostics;
using System.Runtime.InteropServices;
using Accessibility;

namespace GrammarFix;

/// <summary>
/// Reads the focused text box through MSAA (the older Windows accessibility interface), the way
/// Grammarly does for WhatsApp desktop. Chromium inside WebView2 shows nothing to UI Automation there,
/// but asking for the accessible object behind a focus event makes it answer, for that app only.
/// Only focus events are observed; no keystrokes.
/// </summary>
internal sealed class MsaaFocus : IDisposable
{
    private const uint EVENT_OBJECT_FOCUS = 0x8005;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000, WINEVENT_SKIPOWNPROCESS = 0x0002;
    private const int ROLE_SYSTEM_TEXT = 42;
    private const int STATE_SYSTEM_FOCUSED = 0x4, STATE_SYSTEM_READONLY = 0x40, STATE_SYSTEM_PROTECTED = 0x20000000;
    private const int MaxChars = 6000;

    private delegate void WinEventProc(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmod, WinEventProc proc, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint tid, uint msg, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("oleacc.dll")]
    private static extern int AccessibleObjectFromEvent(IntPtr hwnd, int idObject, int idChild,
        [MarshalAs(UnmanagedType.Interface)] out IAccessible acc, [MarshalAs(UnmanagedType.Struct)] out object child);

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }

    private readonly record struct FocusEvent(IntPtr Hwnd, int IdObject, int IdChild);

    private readonly WinEventProc _proc; // kept alive for the hook's lifetime
    private readonly Thread _thread;
    private uint _threadId;
    private FocusEvent? _last;
    private readonly object _lock = new();
    private string _lastLoggedKey = "";

    public MsaaFocus()
    {
        _proc = OnEvent;
        _thread = new Thread(HookLoop) { IsBackground = true, Name = "GrammarFix focus events" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    private void HookLoop()
    {
        _threadId = GetCurrentThreadId();
        var hook = SetWinEventHook(EVENT_OBJECT_FOCUS, EVENT_OBJECT_FOCUS, IntPtr.Zero, _proc, 0, 0,
            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        if (hook == IntPtr.Zero) { Log.Write("msaa: SetWinEventHook failed"); return; }
        while (GetMessage(out _, IntPtr.Zero, 0, 0) > 0) { }
        UnhookWinEvent(hook);
    }

    private void OnEvent(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        lock (_lock) _last = new FocusEvent(hwnd, idObject, idChild);
    }

    /// <summary>Returns the focused editable text box from the last focus event, or null.</summary>
    public FocusSnapshot? Read(int ownPid)
    {
        FocusEvent? ev;
        lock (_lock) ev = _last;
        if (ev is not { } e || e.Hwnd == IntPtr.Zero) return null;

        Native.GetWindowThreadProcessId(e.Hwnd, out uint pid);
        if (pid == ownPid) return null;
        if (AccessibleObjectFromEvent(e.Hwnd, e.IdObject, e.IdChild, out var acc, out var child) != 0 || acc is null)
            return null;
        try
        {
            int role = Convert.ToInt32(acc.get_accRole(child));
            int state = Convert.ToInt32(acc.get_accState(child));
            var key = $"msaa:{e.Hwnd}:{e.IdChild}";
            string app = ProcessName((int)pid);

            string decision;
            FocusSnapshot? result = null;
            if (role != ROLE_SYSTEM_TEXT) decision = $"skip: role {role}";
            else if ((state & STATE_SYSTEM_FOCUSED) == 0) decision = "skip: not focused";
            else if ((state & (STATE_SYSTEM_READONLY | STATE_SYSTEM_PROTECTED)) != 0) decision = "skip: read-only or password";
            else
            {
                var text = acc.get_accValue(child) ?? "";
                if (text.Length > MaxChars) text = text[..MaxChars];
                acc.accLocation(out int l, out int t, out int w, out int h, child);
                var bounds = w > 0 && h > 0 ? new Rectangle(l, t, w, h) : Rectangle.Empty;
                result = new FocusSnapshot(Native.GetForegroundWindow(), (int)pid, app, text, bounds, key);
                decision = $"watch (bounds={(bounds.IsEmpty ? "none" : "ok")})";
            }
            if (key != _lastLoggedKey)
            {
                _lastLoggedKey = key;
                Log.Write($"focus: app={app} via=msaa -> {decision}");
            }
            return result;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException)
        {
            return null;
        }
        finally
        {
            Marshal.ReleaseComObject(acc);
        }
    }

    private static string ProcessName(int pid)
    {
        try { return Process.GetProcessById(pid).ProcessName; } catch { return ""; }
    }

    public void Dispose()
    {
        if (_threadId != 0) PostThreadMessage(_threadId, 0x0012 /* WM_QUIT */, IntPtr.Zero, IntPtr.Zero);
    }
}
