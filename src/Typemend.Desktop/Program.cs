using Avalonia;

namespace Typemend.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // "Typemend --setup": install the grammar engine without the window (CI, scripts, remote help).
        if (args.Contains("--setup")) return HeadlessSetup(args.Contains("--force"));

        // "Typemend --check" from a desktop keyboard shortcut (needed on Wayland) pokes the running copy.
        if (args.Contains("--check") || args.Contains("--settings"))
        {
            if (Ipc.TrySend(args.Contains("--check") ? "check" : "settings")) return 0;
            if (args.Contains("--check")) { Console.Error.WriteLine("Typemend isn't running."); return 1; }
        }
        else if (Ipc.TrySend("settings"))
        {
            return 0; // already running: open its settings instead of starting a second copy
        }

        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("fatal: " + e.ExceptionObject);
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Write("task error: " + e.Exception.Message); e.SetObserved(); };
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, Avalonia.Controls.ShutdownMode.OnExplicitShutdown);
    }

    private static int HeadlessSetup(bool force)
    {
        if (LanguageToolHost.IsInstalled && !force) { Console.WriteLine("Already installed in " + Settings.DataHome); return 0; }
        string last = "";
        var progress = new SyncProgress(p => { if (p.Step != last && !p.Step.Contains(" MB")) Console.WriteLine(last = p.Step); });
        try
        {
            Typemend.Core.LanguageToolInstaller.InstallAsync(Settings.DataHome, force || LanguageToolHost.FindJava() is null, progress)
                .GetAwaiter().GetResult();
        }
        catch (Exception e) { Console.Error.WriteLine("Install failed: " + e.Message); return 1; }
        Console.WriteLine($"Installed in {Settings.DataHome}. Java: {LanguageToolHost.FindJava()}. Server: {LanguageToolHost.FindServerJar()}");
        return LanguageToolHost.IsInstalled ? 0 : 1;
    }

    private sealed class SyncProgress(Action<Typemend.Core.InstallProgress> report) : IProgress<Typemend.Core.InstallProgress>
    {
        public void Report(Typemend.Core.InstallProgress value) => report(value);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
