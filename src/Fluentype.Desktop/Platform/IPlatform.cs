using Avalonia;

namespace Fluentype.Desktop.Platform;

[Flags]
public enum Mods { None = 0, Ctrl = 1, Alt = 2, Shift = 4, Meta = 8 }

public enum HotKey { G, Space, Enter, Tab }

public enum Shortcut { Copy, Paste, SelectAll, MoveToEnd }

public sealed record HotkeySpec(string Label, Mods Mods, HotKey Key)
{
    public static readonly HotkeySpec[] All =
    {
        new("Ctrl+Alt+G", Mods.Ctrl | Mods.Alt, HotKey.G),
        new("Ctrl+Shift+G", Mods.Ctrl | Mods.Shift, HotKey.G),
        new("Alt+Shift+G", Mods.Alt | Mods.Shift, HotKey.G),
        new("Ctrl+Alt+Space", Mods.Ctrl | Mods.Alt, HotKey.Space),
        new("Ctrl+Shift+Space", Mods.Ctrl | Mods.Shift, HotKey.Space),
        new("Ctrl+Alt+Enter", Mods.Ctrl | Mods.Alt, HotKey.Enter),
    };

    public static HotkeySpec Find(string label) => All.FirstOrDefault(h => h.Label == label) ?? All[0];

    /// <summary>How the hotkey is written on this OS (Option instead of Alt on a Mac).</summary>
    public string Display => OperatingSystem.IsMacOS() ? Label.Replace("Alt", "Option").Replace("Ctrl", "Control") : Label;
}

/// <summary>The text box that has keyboard focus, as read through the OS accessibility API.</summary>
/// <param name="Bounds">The box on screen, in screen pixels (empty when unknown).</param>
/// <param name="ElementKey">Identifies the box, to tell when focus moved to another one.</param>
/// <param name="Target">The window or app to send keys to (see <see cref="IPlatform.Activate"/>).</param>
public sealed record FocusInfo(string Text, PixelRect Bounds, string App, string ElementKey, object Target);

/// <summary>What the app needs from the desktop: hotkeys, keystrokes, the focused window and text box.</summary>
public interface IPlatform : IDisposable
{
    string Name { get; }

    /// <summary>False on Wayland, where apps can't grab global keys; use a desktop shortcut that runs "Fluentype --check".</summary>
    bool SupportsGlobalHotkeys { get; }

    /// <summary>Whether <see cref="ReadFocus"/> works here (live checking and prediction).</summary>
    bool SupportsLive { get; }

    /// <summary>Something the user needs to do first (grant a permission, install a tool), or null.</summary>
    string? SetupProblem();

    /// <summary>Asks the OS for the permission <see cref="SetupProblem"/> mentions, if it can.</summary>
    void RequestPermission();

    /// <summary>Raised on any thread with the id passed to <see cref="RegisterHotkey"/>.</summary>
    event Action<int>? HotkeyPressed;

    bool RegisterHotkey(int id, Mods mods, HotKey key);
    void UnregisterHotkey(int id);

    /// <summary>The window (or app) that has focus now.</summary>
    object? CaptureTarget();
    string AppName(object? target);
    bool IsFront(object target);
    bool Activate(object target);

    void Send(Shortcut shortcut);
    Task WaitForModifiersReleasedAsync();

    /// <summary>The focused editable text box, or null. Called about twice a second when live checking is on.</summary>
    FocusInfo? ReadFocus();

    PixelPoint? PointerPosition();
}

public static class PlatformFactory
{
    public static IPlatform Create()
    {
        if (OperatingSystem.IsMacOS()) return new MacPlatform();
        if (OperatingSystem.IsLinux()) return new LinuxPlatform();
        throw new PlatformNotSupportedException("Use the Windows build of Fluentype on Windows.");
    }
}

internal static class Waits
{
    /// <summary>Waits (up to 2 s) until <paramref name="held"/> returns false.</summary>
    public static async Task WhileAsync(Func<bool> held, int delayIfNoCheck = 0)
    {
        if (delayIfNoCheck > 0) { await Task.Delay(delayIfNoCheck); return; }
        var until = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < until && held()) await Task.Delay(20);
    }
}
