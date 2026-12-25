using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GrammarFix.Core;
using Microsoft.Win32;

namespace GrammarFix;

internal sealed class AppSettings
{
    public string Hotkey { get; set; } = HotkeyChoice.All[0].Label;
    public string LanguageToolUrl { get; set; } = "http://127.0.0.1:8081";
    public bool AutoStartLocalServer { get; set; } = true;
    public string Language { get; set; } = "auto";
    public string PreferredEnglish { get; set; } = "en-US";
    public string MotherTongue { get; set; } = "";
    public bool Picky { get; set; }
    public bool SelectAllIfNothingSelected { get; set; } = true;
    /// <summary>Show a live issue badge on the text box you are typing in.</summary>
    public bool LiveMode { get; set; } = true;
    /// <summary>Show the corrected text above the box while typing; Tab applies it.</summary>
    public bool TabToApply { get; set; } = true;
    /// <summary>Suggest how the sentence continues (needs an AI provider); Tab accepts.</summary>
    public bool PredictText { get; set; } = true;
    /// <summary>Process names (without .exe) where live checking stays off.</summary>
    public string BlockedApps { get; set; } =
        "KeePass, KeePassXC, 1Password, Bitwarden, LastPass, Dashlane, WindowsTerminal, cmd, powershell, pwsh, conhost, mstsc, putty, Code, devenv, idea64, rider64";

    public string[] BlockedAppList() =>
        BlockedApps.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(a => a.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? a[..^4] : a).ToArray();
    public string ClaudeModel { get; set; } = ClaudeRewriter.DefaultModel; // 0.1 to 0.7; migrated to Ai*
    public AiProviderKind AiProvider { get; set; } = AiProviderKind.None;
    public string AiBaseUrl { get; set; } = "";
    public string AiModel { get; set; } = "";
    /// <summary>When the AI also checks grammar: Off, only in the card (hotkey / badge click), or also while typing.</summary>
    public AiCheckMode AiCheck { get; set; } = AiCheckMode.CardOnly;
    /// <summary>Claude API key, encrypted with Windows DPAPI for the current user.</summary>
    public string? ClaudeKeyProtected { get; set; }

    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GrammarFix");
    public static string DataHome => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GrammarFix");
    private static string FilePath => Path.Combine(Folder, "settings.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json) ?? new AppSettings();
                loaded.Migrate();
                return loaded;
            }
        }
        catch (Exception e) { Log.Write("settings load failed: " + e.Message); }
        return new AppSettings();
    }

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
    }

    public IAiRewriter? CreateAi() =>
        AiProviders.Create(AiProvider, AiBaseUrl, AiModel, GetClaudeKey());

    /// <summary>Older settings only had a Claude key: switch them to the Claude provider.</summary>
    public void Migrate()
    {
        if (AiProvider == AiProviderKind.None && !string.IsNullOrEmpty(ClaudeKeyProtected))
        {
            AiProvider = AiProviderKind.Claude;
            AiModel = ClaudeModel;
        }
    }

    /// <summary>The AI provider's API key (any provider), encrypted with DPAPI.</summary>
    public string? GetClaudeKey()
    {
        if (string.IsNullOrEmpty(ClaudeKeyProtected)) return null;
        try
        {
            var bytes = ProtectedData.Unprotect(Convert.FromBase64String(ClaudeKeyProtected), null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
        catch { return null; }
    }

    public void SetClaudeKey(string? key)
    {
        ClaudeKeyProtected = string.IsNullOrWhiteSpace(key)
            ? null
            : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(key.Trim()), null, DataProtectionScope.CurrentUser));
    }

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool StartWithWindows
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue("GrammarFix") is string;
        }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue("GrammarFix", $"\"{Environment.ProcessPath}\"");
            else k.DeleteValue("GrammarFix", false);
        }
    }
}

internal enum AiCheckMode { Off, CardOnly, AlsoWhileTyping }

internal sealed record HotkeyChoice(string Label, uint Modifiers, Keys Key)
{
    public static readonly HotkeyChoice[] All =
    {
        new("Ctrl+Alt+G", Native.MOD_CONTROL | Native.MOD_ALT, Keys.G),
        new("Ctrl+Shift+G", Native.MOD_CONTROL | Native.MOD_SHIFT, Keys.G),
        new("Alt+Shift+G", Native.MOD_ALT | Native.MOD_SHIFT, Keys.G),
        new("Ctrl+Alt+Space", Native.MOD_CONTROL | Native.MOD_ALT, Keys.Space),
        new("Ctrl+Shift+Space", Native.MOD_CONTROL | Native.MOD_SHIFT, Keys.Space),
        new("Ctrl+Alt+Enter", Native.MOD_CONTROL | Native.MOD_ALT, Keys.Enter),
    };

    public static HotkeyChoice Find(string label) => All.FirstOrDefault(h => h.Label == label) ?? All[0];
}

internal static class Log
{
    public static void Write(string line)
    {
        try
        {
            Directory.CreateDirectory(AppSettings.Folder);
            var path = Path.Combine(AppSettings.Folder, "log.txt");
            if (File.Exists(path) && new FileInfo(path).Length > 1_000_000) File.Delete(path);
            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
        }
        catch { }
    }
}
