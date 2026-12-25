using System.Runtime.InteropServices;
using static GrammarFix.Native;

namespace GrammarFix;

/// <summary>
/// Reads the selected text from, and writes text back into, whatever app had focus.
/// It uses the clipboard plus synthetic Ctrl+C / Ctrl+V, and always puts the user's
/// previous clipboard contents back afterwards. No keyboard hook, no keystroke logging.
/// </summary>
internal static class TextBridge
{
    /// <summary>Waits until the user has let go of the hotkey's modifier keys (so Ctrl+C isn't seen as Ctrl+Alt+C).</summary>
    public static async Task WaitForModifiersReleasedAsync(int timeoutMs = 800)
    {
        var until = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < until &&
               (IsDown(VK_MENU) || IsDown(VK_SHIFT) || IsDown(VK_LWIN) || IsDown(VK_RWIN) || IsDown(VK_CONTROL)))
            await Task.Delay(15);
    }

    /// <summary>Sends Ctrl+&lt;key&gt;. Any modifier still physically held is released while Ctrl is down,
    /// so a released Alt can't open the target app's menu bar.</summary>
    public static void SendCtrlChord(char key)
    {
        var inputs = new List<INPUT> { Key(VK_CONTROL, false) };
        foreach (var vk in new[] { VK_LMENU, VK_RMENU, VK_LSHIFT, VK_RSHIFT, VK_LWIN, VK_RWIN })
            if (IsDown(vk)) inputs.Add(Key(vk, true));
        ushort k = (ushort)char.ToUpperInvariant(key);
        inputs.Add(Key(k, false));
        inputs.Add(Key(k, true));
        inputs.Add(Key(VK_CONTROL, true));
        var arr = inputs.ToArray();
        SendInput((uint)arr.Length, arr, Marshal.SizeOf<INPUT>());
    }

    public sealed record Grab(string Text, bool UsedSelectAll);

    /// <summary>Moves the caret to the end of the text box (Ctrl+End).</summary>
    public static void SendCtrlEnd()
    {
        var arr = new[] { Key(VK_CONTROL, false), Key((ushort)Keys.End, false), Key((ushort)Keys.End, true), Key(VK_CONTROL, true) };
        SendInput((uint)arr.Length, arr, Marshal.SizeOf<INPUT>());
    }

    /// <summary>Taps a single key (used to drop a select-all selection when nothing needs fixing).</summary>
    public static void SendKey(Keys key)
    {
        var arr = new[] { Key((ushort)key, false), Key((ushort)key, true) };
        SendInput((uint)arr.Length, arr, Marshal.SizeOf<INPUT>());
    }

    /// <summary>Copies the current selection. If nothing is selected and <paramref name="selectAllIfEmpty"/> is set,
    /// selects all text in the focused box first (handy in chat boxes).</summary>
    /// <summary>Thrown when the user switched to another window before the text could be copied.</summary>
    public sealed class FocusLostException : Exception { }

    public static async Task<Grab?> CopySelectionAsync(IntPtr target, bool selectAllIfEmpty, bool selectAllFirst = false)
    {
        // Never send Ctrl+C / Ctrl+A to a window other than the one the user pressed the hotkey in.
        void EnsureTarget() { if (GetForegroundWindow() != target) throw new FocusLostException(); }
        EnsureTarget();
        var saved = ClipboardSnapshot.Take();
        try
        {
            if (selectAllFirst)
            {
                EnsureTarget();
                SendCtrlChord('A');
                await Task.Delay(80);
                var all = await TryCopyAsync();
                return string.IsNullOrEmpty(all) ? null : new Grab(all, true);
            }
            var text = await TryCopyAsync();
            if (!string.IsNullOrEmpty(text)) return new Grab(text, false);
            if (!selectAllIfEmpty) return null;

            EnsureTarget();
            SendCtrlChord('A');
            await Task.Delay(80);
            text = await TryCopyAsync();
            return string.IsNullOrEmpty(text) ? null : new Grab(text, true);
        }
        finally
        {
            saved.Restore();
        }
    }

    private static async Task<string?> TryCopyAsync()
    {
        ClipboardSnapshot.TryClear();
        if (Clipboard.ContainsText()) return null; // couldn't clear: never risk reading old clipboard text
        uint seq = GetClipboardSequenceNumber();
        SendCtrlChord('C');
        var until = Environment.TickCount64 + 800;
        while (Environment.TickCount64 < until)
        {
            await Task.Delay(25);
            if (GetClipboardSequenceNumber() == seq) continue;
            await Task.Delay(30); // let the source app finish writing every format
            try { if (Clipboard.ContainsText()) return Clipboard.GetText(); }
            catch (ExternalException) { /* clipboard busy: retry */ }
        }
        return null;
    }

    /// <summary>Brings <paramref name="target"/> back to the front and pastes <paramref name="text"/> over its selection.</summary>
    /// <returns>False if the target window is gone or couldn't be focused; the text is then left on the clipboard.</returns>
    public static async Task<bool> PasteAsync(IntPtr target, string text)
    {
        if (!IsWindow(target))
        {
            ClipboardSnapshot.TrySetText(text);
            return false;
        }

        SetForegroundWindow(target);
        await Task.Delay(120);
        if (GetForegroundWindow() != target)
        {
            ClipboardSnapshot.TrySetText(text);
            return false;
        }

        var saved = ClipboardSnapshot.Take();
        if (!ClipboardSnapshot.TrySetText(text)) return false;
        SendCtrlChord('V');
        // The target app reads the clipboard asynchronously; give it time before restoring the old contents.
        await Task.Delay(500);
        saved.Restore();
        return true;
    }
}

/// <summary>A copy of everything on the clipboard, so it can be put back.</summary>
internal sealed class ClipboardSnapshot
{
    private readonly List<(string Format, object Data)> _items = new();

    public static ClipboardSnapshot Take()
    {
        var snap = new ClipboardSnapshot();
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                var data = Clipboard.GetDataObject();
                if (data is null) return snap;
                foreach (var f in data.GetFormats(false))
                {
                    try
                    {
                        var v = data.GetData(f, false);
                        if (v is not null) snap._items.Add((f, v));
                    }
                    catch { /* some private formats can't be read; skip them */ }
                }
                return snap;
            }
            catch (ExternalException) { Thread.Sleep(30); }
        }
        return snap;
    }

    public void Restore()
    {
        try
        {
            if (_items.Count == 0) { TryClear(); return; }
            var obj = new DataObject();
            foreach (var (f, d) in _items) obj.SetData(f, d);
            Clipboard.SetDataObject(obj, true, 10, 50);
        }
        catch { /* never crash over the clipboard */ }
    }

    public static void TryClear()
    {
        for (int i = 0; i < 5; i++)
        {
            try { Clipboard.Clear(); return; }
            catch (ExternalException) { Thread.Sleep(30); }
        }
    }

    public static bool TrySetText(string text)
    {
        try
        {
            var obj = new DataObject(DataFormats.UnicodeText, text);
            // Keep our temporary paste out of Windows clipboard history (Win+V) and cloud clipboard.
            obj.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[] { 1, 0, 0, 0 }));
            Clipboard.SetDataObject(obj, true, 10, 50);
            return true;
        }
        catch { return false; }
    }
}
