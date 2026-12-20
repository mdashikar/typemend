using System.Diagnostics;
using GrammarFix.Core;

namespace GrammarFix;

/// <summary>
/// Starts the bundled LanguageTool server (installed by Install-LanguageTool.ps1 into
/// %LOCALAPPDATA%\GrammarFix) when nothing is answering on the configured local URL.
/// The server listens on localhost only.
/// </summary>
internal sealed class LanguageToolHost : IDisposable
{
    private Process? _process;

    public static string LanguageToolDir => Path.Combine(AppSettings.DataHome, "LanguageTool");
    public static string JreDir => Path.Combine(AppSettings.DataHome, "jre");

    public static string? FindServerJar() => SafeFind(LanguageToolDir, "languagetool-server.jar");

    public static string? FindJava()
    {
        var bundled = SafeFind(JreDir, "javaw.exe");
        if (bundled is not null) return bundled;
        var home = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (!string.IsNullOrEmpty(home) && File.Exists(Path.Combine(home, "bin", "javaw.exe")))
            return Path.Combine(home, "bin", "javaw.exe");
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            try
            {
                var p = Path.Combine(dir.Trim(), "javaw.exe");
                if (File.Exists(p)) return p;
            }
            catch { }
        }
        return null;
    }

    public static bool IsInstalled => FindServerJar() is not null && FindJava() is not null;

    private static string? SafeFind(string root, string file)
    {
        try
        {
            return Directory.Exists(root)
                ? Directory.EnumerateFiles(root, file, SearchOption.AllDirectories).FirstOrDefault()
                : null;
        }
        catch { return null; }
    }

    /// <summary>Returns true once the server answers. Starts the local one if needed and possible.</summary>
    public async Task<bool> EnsureRunningAsync(LanguageToolClient client, CancellationToken ct = default)
    {
        if (await client.IsAliveAsync(ct)) return true;
        if (!client.BaseUri.IsLoopback || !IsInstalled) return false;

        if (_process is null || _process.HasExited)
        {
            var jar = FindServerJar()!;
            var psi = new ProcessStartInfo(FindJava()!)
            {
                WorkingDirectory = Path.GetDirectoryName(jar)!,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var a in new[]
                     {
                         "-Xms128m", "-Xmx1g", "-cp", jar, "org.languagetool.server.HTTPServer",
                         "--port", client.BaseUri.Port.ToString(), "--allow-origin", "*",
                     })
                psi.ArgumentList.Add(a);
            Log.Write($"starting LanguageTool: {psi.FileName} {string.Join(' ', psi.ArgumentList)}");
            _process = Process.Start(psi);
        }

        var until = DateTime.UtcNow.AddSeconds(90);
        while (DateTime.UtcNow < until && !ct.IsCancellationRequested)
        {
            if (_process is { HasExited: true })
            {
                Log.Write($"LanguageTool exited with code {_process.ExitCode}");
                return false;
            }
            if (await client.IsAliveAsync(ct)) return true;
            await Task.Delay(1000, ct);
        }
        return false;
    }

    public void Dispose()
    {
        try
        {
            if (_process is { HasExited: false }) _process.Kill(entireProcessTree: true);
        }
        catch { }
        _process?.Dispose();
    }
}
