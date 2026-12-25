namespace Fluentype;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(true, @"Local\Fluentype.SingleInstance", out bool first);
        if (!first)
        {
            MessageBox.Show("Fluentype is already running. Look for its icon in the system tray.", "Fluentype");
            return;
        }

        MigrateFromGrammarFix();
        Application.ThreadException += (_, e) => Log.Write("UI error: " + e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("fatal: " + e.ExceptionObject);

        ApplicationConfiguration.Initialize();
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        Application.Run(new TrayApp());
    }

    /// <summary>Fluentype was called GrammarFix up to 0.9: carry over its settings, LanguageTool install and autostart.</summary>
    private static void MigrateFromGrammarFix()
    {
        try
        {
            var oldRoaming = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GrammarFix");
            if (!Directory.Exists(AppSettings.Folder) && File.Exists(Path.Combine(oldRoaming, "settings.json")))
            {
                Directory.CreateDirectory(AppSettings.Folder);
                File.Copy(Path.Combine(oldRoaming, "settings.json"), Path.Combine(AppSettings.Folder, "settings.json"));
                Log.Write("migrated settings from GrammarFix");
            }
            var oldLocal = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GrammarFix");
            if (!Directory.Exists(AppSettings.DataHome) && Directory.Exists(oldLocal))
            {
                Directory.Move(oldLocal, AppSettings.DataHome);
                Log.Write("moved LanguageTool install from GrammarFix");
            }
            using var run = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
            if (run?.GetValue("GrammarFix") is string)
            {
                run.DeleteValue("GrammarFix", false);
                run.SetValue("Fluentype", $"\"{Environment.ProcessPath}\"");
            }
        }
        catch (Exception e) { Log.Write("migration from GrammarFix failed: " + e.Message); }
    }
}
