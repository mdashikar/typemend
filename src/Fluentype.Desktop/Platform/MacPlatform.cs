using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;

namespace Fluentype.Desktop.Platform;

/// <summary>
/// macOS: global hotkeys with Carbon RegisterEventHotKey, keystrokes with CGEvent, and the focused app and
/// text box from the Accessibility API (needs the Accessibility permission in System Settings).
/// </summary>
internal sealed unsafe class MacPlatform : IPlatform
{
    private const string AppServices = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string Carbon = "/System/Library/Frameworks/Carbon.framework/Carbon";

    private static MacPlatform? _instance;
    private readonly Dictionary<int, IntPtr> _hotkeys = new();
    private IntPtr _handlerRef;
    private readonly IntPtr _systemWide;
    private readonly HashSet<int> _electronEnabled = new();

    public MacPlatform()
    {
        _instance = this;
        _systemWide = AXUIElementCreateSystemWide();
    }

    public string Name => "macOS";
    public bool SupportsGlobalHotkeys => true;
    public bool SupportsLive => true;

    public string? SetupProblem() => AXIsProcessTrusted()
        ? null
        : "Fluentype needs the Accessibility permission to read and fix text in other apps. Open System Settings > Privacy & Security > Accessibility and turn on Fluentype, then restart it.";

    public void RequestPermission()
    {
        // Shows the system prompt (and adds Fluentype to the list) the first time.
        var key = Marshal.ReadIntPtr(NativeLibrary.GetExport(NativeLibrary.Load(AppServices), "kAXTrustedCheckOptionPrompt"));
        var yes = Marshal.ReadIntPtr(NativeLibrary.GetExport(NativeLibrary.Load(CoreFoundation), "kCFBooleanTrue"));
        var keys = stackalloc IntPtr[1] { key };
        var values = stackalloc IntPtr[1] { yes };
        var dict = CFDictionaryCreate(IntPtr.Zero, keys, values, 1, IntPtr.Zero, IntPtr.Zero);
        AXIsProcessTrustedWithOptions(dict);
        CFRelease(dict);
        try { Process.Start("open", "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility"); } catch { }
    }

    public event Action<int>? HotkeyPressed;

    // ---------- hotkeys (Carbon) ----------

    private const uint kEventClassKeyboard = 0x6B657962; // 'keyb'
    private const uint kEventHotKeyPressed = 5;
    private const uint kEventParamDirectObject = 0x2D2D2D2D; // '----'
    private const uint typeEventHotKeyID = 0x686B6964; // 'hkid'
    private const uint Signature = 0x466C5479; // 'FlTy'

    [StructLayout(LayoutKind.Sequential)] private struct EventTypeSpec { public uint eventClass, eventKind; }
    [StructLayout(LayoutKind.Sequential)] private struct EventHotKeyID { public uint signature, id; }

    [DllImport(Carbon)] private static extern IntPtr GetApplicationEventTarget();
    [DllImport(Carbon)] private static extern int InstallEventHandler(IntPtr target, IntPtr handler, uint numTypes, EventTypeSpec* list, IntPtr userData, out IntPtr handlerRef);
    [DllImport(Carbon)] private static extern int RegisterEventHotKey(uint keyCode, uint modifiers, EventHotKeyID id, IntPtr target, uint options, out IntPtr hotKeyRef);
    [DllImport(Carbon)] private static extern int UnregisterEventHotKey(IntPtr hotKeyRef);
    [DllImport(Carbon)] private static extern int GetEventParameter(IntPtr evt, uint name, uint desiredType, IntPtr actualType, nuint bufferSize, IntPtr actualSize, void* data);

    [UnmanagedCallersOnly]
    private static int OnHotKey(IntPtr callRef, IntPtr evt, IntPtr userData)
    {
        EventHotKeyID hk;
        if (GetEventParameter(evt, kEventParamDirectObject, typeEventHotKeyID, IntPtr.Zero, (nuint)sizeof(EventHotKeyID), IntPtr.Zero, &hk) == 0
            && hk.signature == Signature)
            _instance?.HotkeyPressed?.Invoke((int)hk.id);
        return 0;
    }

    private static uint KeyCode(HotKey k) => k switch
    {
        HotKey.G => 0x05, HotKey.Space => 0x31, HotKey.Enter => 0x24, HotKey.Tab => 0x30, _ => 0x05,
    };

    private static uint CarbonMods(Mods m) =>
        (m.HasFlag(Mods.Meta) ? 0x100u : 0) | (m.HasFlag(Mods.Shift) ? 0x200u : 0) |
        (m.HasFlag(Mods.Alt) ? 0x800u : 0) | (m.HasFlag(Mods.Ctrl) ? 0x1000u : 0);

    public bool RegisterHotkey(int id, Mods mods, HotKey key)
    {
        return OnMain(() =>
        {
            if (_handlerRef == IntPtr.Zero)
            {
                var spec = new EventTypeSpec { eventClass = kEventClassKeyboard, eventKind = kEventHotKeyPressed };
                delegate* unmanaged<IntPtr, IntPtr, IntPtr, int> h = &OnHotKey;
                InstallEventHandler(GetApplicationEventTarget(), (IntPtr)h, 1, &spec, IntPtr.Zero, out _handlerRef);
            }
            UnregisterHotkeyNow(id);
            var err = RegisterEventHotKey(KeyCode(key), CarbonMods(mods), new EventHotKeyID { signature = Signature, id = (uint)id },
                GetApplicationEventTarget(), 0, out var hkRef);
            if (err != 0) return false;
            _hotkeys[id] = hkRef;
            return true;
        });
    }

    public void UnregisterHotkey(int id) => OnMain(() => { UnregisterHotkeyNow(id); return true; });

    private void UnregisterHotkeyNow(int id)
    {
        if (_hotkeys.Remove(id, out var r)) UnregisterEventHotKey(r);
    }

    private static T OnMain<T>(Func<T> f) =>
        Avalonia.Threading.Dispatcher.UIThread.CheckAccess() ? f() : Avalonia.Threading.Dispatcher.UIThread.Invoke(f);

    // ---------- apps ----------

    /// <summary>The frontmost app's pid.</summary>
    public object? CaptureTarget()
    {
        var app = CopyAttr(_systemWide, "AXFocusedApplication");
        if (app == IntPtr.Zero) return null;
        try { return AXUIElementGetPid(app, out int pid) == 0 ? pid : null; }
        finally { CFRelease(app); }
    }

    public string AppName(object? target)
    {
        if (target is not int pid) return "";
        try { return Process.GetProcessById(pid).ProcessName; } catch { return ""; }
    }

    public bool IsFront(object target) => target is int pid && CaptureTarget() is int front && front == pid;

    public bool Activate(object target)
    {
        if (target is not int pid) return false;
        if (IsFront(target)) return true;
        var app = AXUIElementCreateApplication(pid);
        var yes = Marshal.ReadIntPtr(NativeLibrary.GetExport(NativeLibrary.Load(CoreFoundation), "kCFBooleanTrue"));
        using (var name = new CFString("AXFrontmost")) AXUIElementSetAttributeValue(app, name.Handle, yes);
        CFRelease(app);
        for (int i = 0; i < 20; i++)
        {
            if (IsFront(target)) return true;
            Thread.Sleep(15);
        }
        return IsFront(target);
    }

    public PixelPoint? PointerPosition()
    {
        var e = CGEventCreate(IntPtr.Zero);
        var p = CGEventGetLocation(e);
        CFRelease(e);
        return ToPixels(p.X, p.Y);
    }

    // ---------- keystrokes (CGEvent) ----------

    private const ulong FlagCmd = 0x100000, FlagShift = 0x20000, FlagCtrl = 0x40000, FlagAlt = 0x80000;

    public void Send(Shortcut s)
    {
        var (code, flags) = s switch
        {
            Shortcut.Copy => ((ushort)0x08, FlagCmd),
            Shortcut.Paste => ((ushort)0x09, FlagCmd),
            Shortcut.SelectAll => ((ushort)0x00, FlagCmd),
            _ => ((ushort)0x7D, FlagCmd), // Cmd+Down: end of the text
        };
        foreach (var down in new[] { true, false })
        {
            var e = CGEventCreateKeyboardEvent(IntPtr.Zero, code, down);
            CGEventSetFlags(e, flags);
            CGEventPost(0, e); // kCGHIDEventTap
            CFRelease(e);
        }
    }

    public Task WaitForModifiersReleasedAsync() => Waits.WhileAsync(ModifiersHeld);

    private static bool ModifiersHeld() => (CGEventSourceFlagsState(0) & (FlagCmd | FlagShift | FlagCtrl | FlagAlt)) != 0;

    // ---------- focused text box (Accessibility) ----------

    private static readonly HashSet<string> TextRoles = new() { "AXTextArea", "AXTextField", "AXComboBox" };

    public FocusInfo? ReadFocus()
    {
        var app = CopyAttr(_systemWide, "AXFocusedApplication");
        if (app == IntPtr.Zero) return null;
        try
        {
            if (AXUIElementGetPid(app, out int pid) != 0) return null;
            EnsureElectronAccessibility(app, pid);
            var el = CopyAttr(app, "AXFocusedUIElement");
            if (el == IntPtr.Zero) return null;
            try
            {
                var role = CopyString(el, "AXRole");
                var subrole = CopyString(el, "AXSubrole");
                if (subrole == "AXSecureTextField") return null;
                bool editable = TextRoles.Contains(role ?? "");
                if (!editable)
                {
                    // Web content: contenteditable areas are AXGroup / AXWebArea with a settable value.
                    using var v = new CFString("AXValue");
                    editable = AXUIElementIsAttributeSettable(el, v.Handle, out byte settable) == 0 && settable != 0;
                }
                if (!editable) return null;
                var text = CopyString(el, "AXValue");
                if (text is null || text.Length > 20_000) return null;
                var bounds = Bounds(el);
                return new FocusInfo(text, bounds, AppName(pid), $"{pid}:{CFHash(el)}", pid);
            }
            finally { CFRelease(el); }
        }
        finally { CFRelease(app); }
    }

    /// <summary>Electron and Chromium apps only build their accessibility tree when asked (as Grammarly does).</summary>
    private void EnsureElectronAccessibility(IntPtr app, int pid)
    {
        if (!_electronEnabled.Add(pid)) return;
        var yes = Marshal.ReadIntPtr(NativeLibrary.GetExport(NativeLibrary.Load(CoreFoundation), "kCFBooleanTrue"));
        using var name = new CFString("AXManualAccessibility");
        AXUIElementSetAttributeValue(app, name.Handle, yes);
    }

    private static PixelRect Bounds(IntPtr el)
    {
        var pos = CopyAttr(el, "AXPosition");
        var size = CopyAttr(el, "AXSize");
        try
        {
            CGPoint p = default; CGSize s = default;
            if (pos == IntPtr.Zero || size == IntPtr.Zero || !AXValueGetValue(pos, 1, &p) || !AXValueGetValue(size, 2, &s)) return default;
            var tl = ToPixels(p.X, p.Y);
            var br = ToPixels(p.X + s.Width, p.Y + s.Height);
            return new PixelRect(tl, br);
        }
        finally
        {
            if (pos != IntPtr.Zero) CFRelease(pos);
            if (size != IntPtr.Zero) CFRelease(size);
        }
    }

    /// <summary>Accessibility uses points from the top-left of the main screen; Avalonia positions windows in pixels.</summary>
    internal static Func<double, double, PixelPoint> ToPixels = (x, y) => new PixelPoint((int)x, (int)y);

    private static IntPtr CopyAttr(IntPtr el, string attr)
    {
        using var name = new CFString(attr);
        return AXUIElementCopyAttributeValue(el, name.Handle, out var value) == 0 ? value : IntPtr.Zero;
    }

    private static string? CopyString(IntPtr el, string attr)
    {
        var v = CopyAttr(el, attr);
        if (v == IntPtr.Zero) return null;
        try { return CFGetTypeID(v) == CFStringGetTypeID() ? CFString.Read(v) : null; }
        finally { CFRelease(v); }
    }

    public void Dispose()
    {
        foreach (var id in _hotkeys.Keys.ToList()) UnregisterHotkeyNow(id);
        if (_systemWide != IntPtr.Zero) CFRelease(_systemWide);
    }

    // ---------- interop ----------

    [StructLayout(LayoutKind.Sequential)] private struct CGPoint { public double X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct CGSize { public double Width, Height; }

    [DllImport(AppServices)] private static extern bool AXIsProcessTrusted();
    [DllImport(AppServices)] private static extern bool AXIsProcessTrustedWithOptions(IntPtr options);
    [DllImport(AppServices)] private static extern IntPtr AXUIElementCreateSystemWide();
    [DllImport(AppServices)] private static extern IntPtr AXUIElementCreateApplication(int pid);
    [DllImport(AppServices)] private static extern int AXUIElementCopyAttributeValue(IntPtr el, IntPtr attr, out IntPtr value);
    [DllImport(AppServices)] private static extern int AXUIElementSetAttributeValue(IntPtr el, IntPtr attr, IntPtr value);
    [DllImport(AppServices)] private static extern int AXUIElementIsAttributeSettable(IntPtr el, IntPtr attr, out byte settable);
    [DllImport(AppServices)] private static extern int AXUIElementGetPid(IntPtr el, out int pid);
    [DllImport(AppServices)] private static extern bool AXValueGetValue(IntPtr value, int type, void* result);
    [DllImport(AppServices)] private static extern IntPtr CGEventCreateKeyboardEvent(IntPtr source, ushort key, bool down);
    [DllImport(AppServices)] private static extern void CGEventSetFlags(IntPtr e, ulong flags);
    [DllImport(AppServices)] private static extern void CGEventPost(int tap, IntPtr e);
    [DllImport(AppServices)] private static extern IntPtr CGEventCreate(IntPtr source);
    [DllImport(AppServices)] private static extern CGPoint CGEventGetLocation(IntPtr e);
    [DllImport(AppServices)] private static extern ulong CGEventSourceFlagsState(int stateId);

    [DllImport(CoreFoundation)] internal static extern void CFRelease(IntPtr cf);
    [DllImport(CoreFoundation)] private static extern nuint CFHash(IntPtr cf);
    [DllImport(CoreFoundation)] private static extern nuint CFGetTypeID(IntPtr cf);
    [DllImport(CoreFoundation)] private static extern nuint CFStringGetTypeID();
    [DllImport(CoreFoundation)] private static extern IntPtr CFDictionaryCreate(IntPtr alloc, IntPtr* keys, IntPtr* values, nint count, IntPtr keyCallbacks, IntPtr valueCallbacks);

    private sealed class CFString : IDisposable
    {
        [DllImport(CoreFoundation)] private static extern IntPtr CFStringCreateWithCharacters(IntPtr alloc, char* chars, nint length);
        [DllImport(CoreFoundation)] private static extern nint CFStringGetLength(IntPtr s);
        [DllImport(CoreFoundation)] private static extern void CFStringGetCharacters(IntPtr s, CFRange range, char* buffer);
        [StructLayout(LayoutKind.Sequential)] private struct CFRange { public nint Location, Length; }

        public IntPtr Handle { get; }
        public CFString(string s) { fixed (char* p = s) Handle = CFStringCreateWithCharacters(IntPtr.Zero, p, s.Length); }

        public static string Read(IntPtr s)
        {
            var n = CFStringGetLength(s);
            if (n <= 0) return "";
            var buf = new char[n];
            fixed (char* p = buf) CFStringGetCharacters(s, new CFRange { Location = 0, Length = n }, p);
            return new string(buf);
        }

        public void Dispose() { if (Handle != IntPtr.Zero) CFRelease(Handle); }
    }
}
