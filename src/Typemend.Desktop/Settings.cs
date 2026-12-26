using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Typemend.Core;
using Typemend.Desktop.Platform;

namespace Typemend.Desktop;

public enum AiCheckMode { Off, CardOnly, AlsoWhileTyping }

/// <summary>Settings for the macOS / Linux app. Same field names as the Windows app's settings.json.</summary>
public sealed class Settings
{
    public string Hotkey { get; set; } = HotkeySpec.All[0].Label;
    public string LanguageToolUrl { get; set; } = "http://127.0.0.1:8081";
    public bool AutoStartLocalServer { get; set; } = true;
    public string Language { get; set; } = "auto";
    public string PreferredEnglish { get; set; } = "en-US";
    public string MotherTongue { get; set; } = "";
    public bool Picky { get; set; }
    public bool SelectAllIfNothingSelected { get; set; } = true;
    public bool LiveMode { get; set; } = true;
    public bool TabToApply { get; set; } = true;
    public bool PredictText { get; set; } = true;
    public string BlockedApps { get; set; } =
        "KeePassXC, 1Password, Bitwarden, Terminal, iTerm2, gnome-terminal-server, konsole, xterm, kitty, alacritty, wezterm, Code, code";
    public AiProviderKind AiProvider { get; set; } = AiProviderKind.None;
    public string AiBaseUrl { get; set; } = "";
    public string AiModel { get; set; } = "";
    public AiCheckMode AiCheck { get; set; } = AiCheckMode.CardOnly;

    public string[] BlockedAppList() =>
        BlockedApps.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>~/.config/Typemend on Linux, ~/Library/Application Support/Typemend on macOS.</summary>
    public static string Folder => OperatingSystem.IsMacOS()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "Typemend")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify), "Typemend");

    /// <summary>Where LanguageTool and its Java runtime are installed.</summary>
    public static string DataHome => OperatingSystem.IsMacOS()
        ? Folder
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "Typemend");

    private static string FilePath => Path.Combine(Folder, "settings.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Json) ?? new();
        }
        catch (Exception e) { Log.Write("settings load failed: " + e.Message); }
        return new();
    }

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
    }

    public IAiRewriter? CreateAi() => AiProviders.Create(AiProvider, AiBaseUrl, AiModel, SecretStore.Get());
}

/// <summary>
/// Keeps the AI provider's API key in the macOS Keychain or the Linux Secret Service (libsecret).
/// Falls back to a file only the user can read when neither is available.
/// </summary>
public static class SecretStore
{
    private const string Service = "Typemend";
    private const string Account = "ai-api-key";
    private static string FallbackFile => Path.Combine(Settings.Folder, ".ai-key");
    private static string? _cache;
    private static bool _loaded;

    public static string? Get()
    {
        if (_loaded) return _cache;
        _loaded = true;
        try
        {
            if (OperatingSystem.IsMacOS())
                _cache = Run("security", new[] { "find-generic-password", "-s", Service, "-a", Account, "-w" }, null);
            else if (Which("secret-tool"))
                _cache = Run("secret-tool", new[] { "lookup", "service", Service, "account", Account }, null);
            if (string.IsNullOrEmpty(_cache) && File.Exists(FallbackFile)) _cache = File.ReadAllText(FallbackFile).Trim();
        }
        catch (Exception e) { Log.Write("key read failed: " + e.Message); }
        if (string.IsNullOrWhiteSpace(_cache)) _cache = null;
        return _cache;
    }

    public static void Set(string? key)
    {
        key = string.IsNullOrWhiteSpace(key) ? null : key.Trim();
        _cache = key; _loaded = true;
        try
        {
            if (OperatingSystem.IsMacOS())
            {
                Run("security", new[] { "delete-generic-password", "-s", Service, "-a", Account }, null);
                // -w as the last argument makes security read the password from stdin, so it never shows in ps.
                if (key is not null) Run("security", new[] { "add-generic-password", "-s", Service, "-a", Account, "-U", "-w" }, key + "\n" + key + "\n");
                return;
            }
            if (Which("secret-tool"))
            {
                if (key is null) Run("secret-tool", new[] { "clear", "service", Service, "account", Account }, null);
                else Run("secret-tool", new[] { "store", "--label=Typemend AI key", "service", Service, "account", Account }, key);
                if (File.Exists(FallbackFile)) File.Delete(FallbackFile);
                return;
            }
        }
        catch (Exception e) { Log.Write("key store failed, using file: " + e.Message); }

        Directory.CreateDirectory(Settings.Folder);
        if (key is null) { if (File.Exists(FallbackFile)) File.Delete(FallbackFile); return; }
        File.WriteAllText(FallbackFile, "");
        File.SetUnixFileMode(FallbackFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.WriteAllText(FallbackFile, key);
    }

    private static bool Which(string tool) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':').Any(d => File.Exists(Path.Combine(d, tool)));

    private static string? Run(string file, string[] args, string? stdin)
    {
        var psi = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = stdin is not null, UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        if (stdin is not null) { p.StandardInput.Write(stdin); p.StandardInput.Close(); }
        var output = p.StandardOutput.ReadToEnd();
        p.WaitForExit(10_000);
        return p.ExitCode == 0 ? output.Trim() : null;
    }
}

public static class Log
{
    public static void Write(string line)
    {
        try
        {
            Directory.CreateDirectory(Settings.Folder);
            var path = Path.Combine(Settings.Folder, "log.txt");
            if (File.Exists(path) && new FileInfo(path).Length > 1_000_000) File.Delete(path);
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
        }
        catch { }
    }
}
