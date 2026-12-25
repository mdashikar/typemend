using System.Net.Sockets;
using System.Text;

namespace Fluentype.Desktop;

/// <summary>
/// Keeps one copy of Fluentype running, and lets "Fluentype --check" (bound to a desktop keyboard shortcut,
/// which is how hotkeys work on Wayland) tell the running copy to check the selected text.
/// </summary>
public sealed class Ipc : IDisposable
{
    private readonly Socket _listener;
    private readonly CancellationTokenSource _cts = new();

    private static string SocketPath
    {
        get
        {
            var dir = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) dir = Settings.Folder;
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "fluentype.sock");
        }
    }

    /// <summary>Sends a command to the running copy. Returns false if none is running.</summary>
    public static bool TrySend(string command)
    {
        try
        {
            using var s = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            s.Connect(new UnixDomainSocketEndPoint(SocketPath));
            s.Send(Encoding.UTF8.GetBytes(command + "\n"));
            return true;
        }
        catch { return false; }
    }

    public Ipc(Action<string> onCommand)
    {
        var path = SocketPath;
        if (File.Exists(path)) File.Delete(path); // stale socket from a crash (TrySend failed, so nobody is listening)
        _listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        _listener.Bind(new UnixDomainSocketEndPoint(path));
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        _listener.Listen(4);
        _ = Task.Run(async () =>
        {
            while (!_cts.IsCancellationRequested)
            {
                try
                {
                    using var c = await _listener.AcceptAsync(_cts.Token);
                    var buf = new byte[256];
                    int n = await c.ReceiveAsync(buf, SocketFlags.None, _cts.Token);
                    var cmd = Encoding.UTF8.GetString(buf, 0, n).Trim();
                    if (cmd.Length > 0) onCommand(cmd);
                }
                catch (OperationCanceledException) { break; }
                catch (Exception e) { Log.Write("ipc: " + e.Message); }
            }
        });
    }

    public void Dispose()
    {
        _cts.Cancel();
        _listener.Dispose();
        try { File.Delete(SocketPath); } catch { }
    }
}
