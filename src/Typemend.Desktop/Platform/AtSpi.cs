using Avalonia;
using Tmds.DBus.Protocol;

namespace Typemend.Desktop.Platform;

/// <summary>
/// Reads the focused text box through AT-SPI, the Linux accessibility bus that screen readers use.
/// GTK, Qt, Firefox, Chromium and Electron apps expose their text boxes here once desktop accessibility is on.
/// </summary>
internal sealed class AtSpi : IDisposable
{
    private const int StateEditable = 7, StateFocused = 12;
    private const uint RolePasswordText = 40;
    private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(400);

    private readonly DBusConnection _bus;
    private sealed record Obj(string Sender, string Path);
    private volatile Obj? _focused;
    private readonly Dictionary<string, string> _appNames = new();

    /// <summary>Called on the reading thread to find the window that keys should go to.</summary>
    public Func<object?>? CaptureTarget { get; set; }

    public AtSpi()
    {
        var address = Wait(DBusConnection.Session.CallMethodAsync(Session("org.a11y.Bus", "/org/a11y/bus", "org.a11y.Bus", "GetAddress"),
            (m, _) => m.GetBodyReader().ReadString(), null), TimeSpan.FromSeconds(10));
        _bus = new DBusConnection(address);
        Wait(_bus.ConnectAsync().AsTask(), TimeSpan.FromSeconds(10));

        // Newer AT-SPI only sends events that someone registered for.
        TryRegister("object:state-changed:focused");
        TryRegister("object:text-changed");
        Wait(_bus.AddMatchAsync(
            new MatchRule { Type = MessageType.Signal, Interface = "org.a11y.atspi.Event.Object", Member = "StateChanged" },
            (m, _) =>
            {
                var r = m.GetBodyReader();
                var kind = r.ReadString();
                var detail1 = r.ReadInt32();
                return (kind, detail1, sender: m.SenderAsString ?? "", path: m.PathAsString ?? "");
            },
            (Exception? e, (string kind, int detail1, string sender, string path) ev, object? _, object? _) =>
            {
                if (e is not null || ev.kind != "focused") return;
                if (ev.detail1 == 1) _focused = new Obj(ev.sender, ev.path);
                else if (_focused is { } f && f.Sender == ev.sender && f.Path == ev.path) _focused = null;
            }, null, null, emitOnCapturedContext: false, ObserverFlags.None).AsTask(), TimeSpan.FromSeconds(10));

        // Typing in a box that already had focus when Typemend started sends no focus event, but it does send text changes.
        Wait(_bus.AddMatchAsync(
            new MatchRule { Type = MessageType.Signal, Interface = "org.a11y.atspi.Event.Object", Member = "TextChanged" },
            (m, _) => new Obj(m.SenderAsString ?? "", m.PathAsString ?? ""),
            (Exception? e, Obj o, object? _, object? _) => { if (e is null && _focused != o) _focused = o; },
            null, null, emitOnCapturedContext: false, ObserverFlags.None).AsTask(), TimeSpan.FromSeconds(10));
    }

    private MessageBuffer Session(string dest, string path, string iface, string member)
    {
        using var w = DBusConnection.Session.GetMessageWriter();
        w.WriteMethodCallHeader(dest, path, iface, member, null, MessageFlags.None);
        return w.CreateMessage();
    }

    private void TryRegister(string ev)
    {
        try
        {
            using var w = _bus.GetMessageWriter();
            w.WriteMethodCallHeader("org.a11y.atspi.Registry", "/org/a11y/atspi/registry", "org.a11y.atspi.Registry", "RegisterEvent", "s", MessageFlags.None);
            w.WriteString(ev);
            Wait(_bus.CallMethodAsync(w.CreateMessage()), Timeout);
        }
        catch (Exception e) { Log.Write("AT-SPI RegisterEvent: " + e.Message); }
    }

    /// <summary>Whether desktop accessibility (org.a11y.Status.IsEnabled) is on. Apps only expose text when it is.</summary>
    public static bool IsEnabled()
    {
        try
        {
            using var w = DBusConnection.Session.GetMessageWriter();
            w.WriteMethodCallHeader("org.a11y.Bus", "/org/a11y/bus", "org.freedesktop.DBus.Properties", "Get", "ss", MessageFlags.None);
            w.WriteString("org.a11y.Status");
            w.WriteString("IsEnabled");
            return Wait(DBusConnection.Session.CallMethodAsync(w.CreateMessage(), (m, _) => m.GetBodyReader().ReadVariantValue().GetBool(), null), Timeout);
        }
        catch { return false; }
    }

    /// <summary>Turns desktop accessibility on. Apps started afterwards expose their text boxes.</summary>
    public static void Enable()
    {
        using var w = DBusConnection.Session.GetMessageWriter();
        w.WriteMethodCallHeader("org.a11y.Bus", "/org/a11y/bus", "org.freedesktop.DBus.Properties", "Set", "ssv", MessageFlags.None);
        w.WriteString("org.a11y.Status");
        w.WriteString("IsEnabled");
        w.WriteVariantBool(true);
        Wait(DBusConnection.Session.CallMethodAsync(w.CreateMessage()), Timeout);
    }

    public FocusInfo? ReadFocus()
    {
        if (_focused is not { } f) return null;
        try
        {
            var states = Call(f, "org.a11y.atspi.Accessible", "GetState", (m, _) => m.GetBodyReader().ReadArrayOfUInt32());
            bool Has(int bit) => states.Length > bit / 32 && (states[bit / 32] & (1u << (bit % 32))) != 0;
            if (!Has(StateFocused) || !Has(StateEditable)) return null;
            if (Call(f, "org.a11y.atspi.Accessible", "GetRole", (m, _) => m.GetBodyReader().ReadUInt32()) == RolePasswordText) return null;

            string text;
            using (var w = _bus.GetMessageWriter())
            {
                w.WriteMethodCallHeader(f.Sender, f.Path, "org.a11y.atspi.Text", "GetText", "ii", MessageFlags.None);
                w.WriteInt32(0);
                w.WriteInt32(-1);
                text = Wait(_bus.CallMethodAsync(w.CreateMessage(), (m, _) => m.GetBodyReader().ReadString(), null), Timeout);
            }
            if (text.Length > 20_000) return null;

            PixelRect bounds = default;
            try
            {
                using var w = _bus.GetMessageWriter();
                w.WriteMethodCallHeader(f.Sender, f.Path, "org.a11y.atspi.Component", "GetExtents", "u", MessageFlags.None);
                w.WriteUInt32(0); // ATSPI_COORD_TYPE_SCREEN
                bounds = Wait(_bus.CallMethodAsync(w.CreateMessage(), (m, _) =>
                {
                    var r = m.GetBodyReader();
                    r.AlignStruct();
                    return new PixelRect(r.ReadInt32(), r.ReadInt32(), Math.Max(0, r.ReadInt32()), Math.Max(0, r.ReadInt32()));
                }, null), Timeout);
            }
            catch { }

            return new FocusInfo(text, bounds, AppName(f.Sender), f.Sender + f.Path, CaptureTarget?.Invoke() ?? f.Sender);
        }
        catch (Exception)
        {
            return null; // the app went away or doesn't implement Text
        }
    }

    private T Call<T>(Obj f, string iface, string member, MessageValueReader<T> read)
    {
        using var w = _bus.GetMessageWriter();
        w.WriteMethodCallHeader(f.Sender, f.Path, iface, member, null, MessageFlags.None);
        return Wait(_bus.CallMethodAsync(w.CreateMessage(), read, null), Timeout);
    }

    private string AppName(string sender)
    {
        lock (_appNames)
            if (_appNames.TryGetValue(sender, out var n)) return n;
        string name = "";
        try
        {
            using var w = _bus.GetMessageWriter();
            w.WriteMethodCallHeader("org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "GetConnectionUnixProcessID", "s", MessageFlags.None);
            w.WriteString(sender);
            var pid = Wait(_bus.CallMethodAsync(w.CreateMessage(), (m, _) => m.GetBodyReader().ReadUInt32(), null), Timeout);
            name = File.ReadAllText($"/proc/{pid}/comm").Trim();
        }
        catch { }
        lock (_appNames) _appNames[sender] = name;
        return name;
    }

    private static T Wait<T>(Task<T> t, TimeSpan timeout) => t.WaitAsync(timeout).GetAwaiter().GetResult();
    private static void Wait(Task t, TimeSpan timeout) => t.WaitAsync(timeout).GetAwaiter().GetResult();

    public void Dispose() => _bus.Dispose();
}
