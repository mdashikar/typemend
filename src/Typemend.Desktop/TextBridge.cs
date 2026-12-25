using Avalonia.Input.Platform;
using Typemend.Desktop.Platform;

namespace Typemend.Desktop;

/// <summary>Copies the selection out of the focused app and pastes text back, through the clipboard.</summary>
internal sealed class TextBridge
{
    private readonly IPlatform _p;
    private readonly Func<IClipboard?> _clipboard;

    public TextBridge(IPlatform platform, Func<IClipboard?> clipboard)
    {
        _p = platform;
        _clipboard = clipboard;
    }

    public sealed record Grab(string Text, bool UsedSelectAll, string? PreviousClipboard);

    /// <summary>Copies the selected text (or the whole box). Returns null when nothing could be read.</summary>
    public async Task<Grab?> CopySelectionAsync(object? target, bool selectAllIfEmpty, bool selectAllFirst)
    {
        var cb = _clipboard();
        if (cb is null) return null;
        string? previous = null;
        try { previous = await cb.TryGetTextAsync(); } catch { }

        async Task<string?> CopyOnce()
        {
            await cb.ClearAsync();
            await Task.Delay(60); // let the clear land before the app takes the clipboard back (X11 ownership races)
            if (target is not null && !_p.IsFront(target)) return null; // focus moved: don't copy from the wrong window
            _p.Send(Shortcut.Copy);
            for (int i = 0; i < 30; i++)
            {
                await Task.Delay(20);
                string? t = null;
                try { t = await cb.TryGetTextAsync(); } catch { }
                if (!string.IsNullOrEmpty(t)) return t;
            }
            return null;
        }

        bool usedSelectAll = false;
        if (selectAllFirst) { _p.Send(Shortcut.SelectAll); usedSelectAll = true; await Task.Delay(40); }
        var text = await CopyOnce();
        if (string.IsNullOrEmpty(text) && selectAllIfEmpty && !usedSelectAll)
        {
            _p.Send(Shortcut.SelectAll);
            usedSelectAll = true;
            await Task.Delay(40);
            text = await CopyOnce();
        }
        await RestoreAsync(previous);
        return string.IsNullOrEmpty(text) ? null : new Grab(text, usedSelectAll, previous);
    }

    /// <summary>Pastes <paramref name="text"/> into <paramref name="target"/>. Returns false (text left on the clipboard) if the app couldn't be brought back.</summary>
    public async Task<bool> PasteAsync(object? target, string text)
    {
        var cb = _clipboard();
        if (cb is null) return false;
        string? previous = null;
        try { previous = await cb.TryGetTextAsync(); } catch { }
        await cb.SetTextAsync(text);
        if (target is not null && !_p.Activate(target)) return false;
        await Task.Delay(60);
        _p.Send(Shortcut.Paste);
        await Task.Delay(300); // let the app read the clipboard before it's restored
        await RestoreAsync(previous);
        return true;
    }

    public async Task SetClipboardAsync(string text)
    {
        if (_clipboard() is { } cb) await cb.SetTextAsync(text);
    }

    private async Task RestoreAsync(string? previous)
    {
        var cb = _clipboard();
        if (cb is null) return;
        try
        {
            if (previous is null) await cb.ClearAsync();
            else await cb.SetTextAsync(previous);
        }
        catch { }
    }
}
