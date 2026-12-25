using System.Runtime.InteropServices;

namespace Fluentype.Desktop.Platform;

/// <summary>The few Xlib / XTest calls Fluentype needs.</summary>
internal static unsafe class X11
{
    private const string Lib = "libX11.so.6";
    private const string Tst = "libXtst.so.6";

    public const int KeyPress = 2;
    public const int ClientMessage = 33;
    public const int GrabModeAsync = 1;
    public const uint ShiftMask = 1, LockMask = 2, ControlMask = 4, Mod1Mask = 8, Mod2Mask = 16, Mod4Mask = 64;
    public const long SubstructureNotifyMask = 1L << 19, SubstructureRedirectMask = 1L << 20;
    public const ulong AnyPropertyType = 0;

    // keysyms
    public const ulong XK_a = 0x61, XK_c = 0x63, XK_g = 0x67, XK_v = 0x76, XK_space = 0x20, XK_Return = 0xff0d,
        XK_Tab = 0xff09, XK_End = 0xff57, XK_Control_L = 0xffe3, XK_Control_R = 0xffe4, XK_Shift_L = 0xffe1,
        XK_Shift_R = 0xffe2, XK_Alt_L = 0xffe9, XK_Alt_R = 0xffea, XK_Super_L = 0xffeb, XK_Super_R = 0xffec,
        XK_ISO_Level3_Shift = 0xfe03;

    [DllImport(Lib)] public static extern int XInitThreads();
    [DllImport(Lib)] public static extern IntPtr XOpenDisplay(IntPtr name);
    [DllImport(Lib)] public static extern int XCloseDisplay(IntPtr d);
    [DllImport(Lib)] public static extern IntPtr XDefaultRootWindow(IntPtr d);
    [DllImport(Lib)] public static extern int XConnectionNumber(IntPtr d);
    [DllImport(Lib)] public static extern byte XKeysymToKeycode(IntPtr d, ulong keysym);
    [DllImport(Lib)] public static extern int XGrabKey(IntPtr d, int keycode, uint modifiers, IntPtr window, int ownerEvents, int pointerMode, int keyboardMode);
    [DllImport(Lib)] public static extern int XUngrabKey(IntPtr d, int keycode, uint modifiers, IntPtr window);
    [DllImport(Lib)] public static extern int XPending(IntPtr d);
    [DllImport(Lib)] public static extern int XNextEvent(IntPtr d, XEvent* ev);
    [DllImport(Lib)] public static extern int XFlush(IntPtr d);
    [DllImport(Lib)] public static extern int XSync(IntPtr d, int discard);
    [DllImport(Lib)] public static extern IntPtr XInternAtom(IntPtr d, string name, int onlyIfExists);
    [DllImport(Lib)] public static extern int XGetWindowProperty(IntPtr d, IntPtr w, IntPtr property, long offset, long length, int delete,
        IntPtr reqType, out IntPtr actualType, out int actualFormat, out ulong nItems, out ulong bytesAfter, out IntPtr prop);
    [DllImport(Lib)] public static extern int XFree(IntPtr data);
    [DllImport(Lib)] public static extern int XSendEvent(IntPtr d, IntPtr w, int propagate, long mask, XEvent* ev);
    [DllImport(Lib)] public static extern int XQueryKeymap(IntPtr d, byte* keys32);
    [DllImport(Lib)] public static extern int XQueryPointer(IntPtr d, IntPtr w, out IntPtr root, out IntPtr child, out int rootX, out int rootY, out int winX, out int winY, out uint mask);
    [DllImport(Lib)] public static extern int XGetClassHint(IntPtr d, IntPtr w, out XClassHint hint);
    [DllImport(Lib)] public static extern IntPtr XSetErrorHandler(IntPtr handler);

    [DllImport(Tst)] public static extern int XTestFakeKeyEvent(IntPtr d, uint keycode, int isPress, ulong delay);

    [StructLayout(LayoutKind.Explicit, Size = 192)]
    public struct XEvent
    {
        [FieldOffset(0)] public int type;
        [FieldOffset(84)] public uint keycode;   // XKeyEvent.keycode
        [FieldOffset(80)] public uint state;     // XKeyEvent.state
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct XClassHint { public IntPtr res_name, res_class; }

    /// <summary>Reads a window-valued property such as _NET_ACTIVE_WINDOW.</summary>
    public static IntPtr GetWindowProp(IntPtr d, IntPtr w, string name)
    {
        var atom = XInternAtom(d, name, 1);
        if (atom == IntPtr.Zero) return IntPtr.Zero;
        if (XGetWindowProperty(d, w, atom, 0, 1, 0, IntPtr.Zero, out _, out int format, out ulong n, out _, out IntPtr prop) != 0 || prop == IntPtr.Zero)
            return IntPtr.Zero;
        try { return n > 0 && format == 32 ? Marshal.ReadIntPtr(prop) : IntPtr.Zero; }
        finally { XFree(prop); }
    }

    public static long GetCardinalProp(IntPtr d, IntPtr w, string name) => (long)GetWindowProp(d, w, name);

    /// <summary>Asks the window manager to raise and focus <paramref name="w"/> (EWMH _NET_ACTIVE_WINDOW).</summary>
    public static void RequestActivate(IntPtr d, IntPtr w)
    {
        var ev = new byte[192];
        fixed (byte* p = ev)
        {
            *(int*)p = ClientMessage;
            *(int*)(p + 16) = 1;                        // send_event
            *(IntPtr*)(p + 24) = d;                     // display
            *(IntPtr*)(p + 32) = w;                     // window
            *(IntPtr*)(p + 40) = XInternAtom(d, "_NET_ACTIVE_WINDOW", 0);
            *(int*)(p + 48) = 32;                       // format
            *(long*)(p + 56) = 2;                       // source: pager
            *(long*)(p + 64) = 0;                       // CurrentTime
            XSendEvent(d, XDefaultRootWindow(d), 0, SubstructureNotifyMask | SubstructureRedirectMask, (XEvent*)p);
        }
        XFlush(d);
    }

    // BadAccess from XGrabKey (hotkey taken) would otherwise kill the process.
    [UnmanagedCallersOnly]
    private static int IgnoreErrors(IntPtr display, IntPtr errorEvent)
    {
        LastErrorCode = Marshal.ReadByte(errorEvent, 32); // XErrorEvent.error_code
        return 0;
    }

    public static volatile int LastErrorCode;

    public static void InstallErrorHandler()
    {
        delegate* unmanaged<IntPtr, IntPtr, int> h = &IgnoreErrors;
        XSetErrorHandler((IntPtr)h);
    }
}
