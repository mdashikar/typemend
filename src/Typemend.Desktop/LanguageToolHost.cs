using System.Diagnostics;
using Typemend.Core;

namespace Typemend.Desktop;

/// <summary>
/// Starts the local LanguageTool server (installed by install-languagetool.sh into the data folder, or found on
/// the system) when nothing answers on the configured local URL. The server listens on localhost only.
/// </summary>
public sealed class LanguageToolHost : IDisposable
{
    private Process? _process;

    public static string LanguageToolDir => Path.Combine(Settings.DataHome, "LanguageTool");
    public static string JreDir => Path.Combine(Settings.DataHome, "jre");

    public static string? FindServerJar() =>
        SafeFind(LanguageToolDir, "languagetool-server.jar")
        ?? new[] { "/usr/share/languagetool", "/usr/share/java/languagetool", "/opt/homebrew/opt/languagetool/libexec", "/usr/local/opt/languagetool/libexec" }
            .Select(d => SafeFind(d, "languagetool-server.jar")).FirstOrDefault(p => p is not null);

    public static string? FindJava()
    {
        var bundled = SafeFind(JreDir, "java", mustBeInBin: true);
        if (bundled is not null) return bundled;
        var home = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (!string.IsNullOrEmpty(home) && File.Exists(Path.Combine(home, "bin", "java"))) return Path.Combine(home, "bin", "java");
        // macOS always has /usr/bin/java, but it's only a stub that asks you to install Java, so skip it there.
        bool Usable(string p) => File.Exists(p) && !(OperatingSystem.IsMacOS() && p == "/usr/bin/java");
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':'))
            if (dir.Length > 0 && Usable(Path.Combine(dir, "java"))) return Path.Combine(dir, "java");
        // GUI apps on macOS don't get the shell's PATH.
        foreach (var p in new[] { "/opt/homebrew/opt/openjdk/bin/java", "/usr/local/opt/openjdk/bin/java", "/usr/bin/java" })
            if (Usable(p)) return p;
        return null;
    }

    public static bool IsInstalled => FindServerJar() is not null && FindJava() is not null;

    private static string? SafeFind(string root, string file, bool mustBeInBin = false)
    {
        try
        {
            return Directory.Exists(root)
                ? Directory.EnumerateFiles(root, file, SearchOption.AllDirectories)
                    .FirstOrDefault(p => !mustBeInBin || Path.GetFileName(Path.GetDirectoryName(p)) == "bin")
                : null;
        }
        catch { return null; }
    }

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
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (var a in new[] { "-Xms128m", "-Xmx1g", "-cp", jar, "org.languagetool.server.HTTPServer", "--port", client.BaseUri.Port.ToString() })
                psi.ArgumentList.Add(a);
            Log.Write($"starting LanguageTool: {psi.FileName} {string.Join(' ', psi.ArgumentList)}");
            _process = Process.Start(psi);
            if (_process is not null)
            {
                // Drain output so the server never blocks on a full pipe.
                _process.OutputDataReceived += (_, _) => { };
                _process.ErrorDataReceived += (_, _) => { };
                _process.BeginOutputReadLine();
                _process.BeginErrorReadLine();
            }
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
        try { if (_process is { HasExited: false }) _process.Kill(entireProcessTree: true); } catch { }
        _process?.Dispose();
    }
}
