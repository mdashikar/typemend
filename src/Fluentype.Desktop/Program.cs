using Avalonia;

namespace Fluentype.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // "Fluentype --check" from a desktop keyboard shortcut (needed on Wayland) pokes the running copy.
        if (args.Contains("--check") || args.Contains("--settings"))
        {
            if (Ipc.TrySend(args.Contains("--check") ? "check" : "settings")) return 0;
            if (args.Contains("--check")) { Console.Error.WriteLine("Fluentype isn't running."); return 1; }
        }
        else if (Ipc.TrySend("settings"))
        {
            return 0; // already running: open its settings instead of starting a second copy
        }

        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("fatal: " + e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Write("task error: " + e.Exception.Message); e.SetObserved(); };
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, Avalonia.Controls.ShutdownMode.OnExplicitShutdown);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
