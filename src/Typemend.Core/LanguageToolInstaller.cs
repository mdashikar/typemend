using System.Formats.Tar;
using System.IO.Compression;
using System.Runtime.InteropServices;

namespace Typemend.Core;

/// <summary>Where an install has got to: a sentence for people, and a fraction from 0 to 1 when it's known.</summary>
public sealed record InstallProgress(string Step, double? Fraction);

/// <summary>
/// Downloads LanguageTool and a private Java runtime into the app's data folder, so a new user never has to
/// run a script. It does the same job as scripts/install-languagetool.sh and Install-LanguageTool.ps1.
/// Nothing is installed system-wide, and a failed or cancelled install leaves the old one in place.
/// </summary>
public static class LanguageToolInstaller
{
    /// <summary>The LanguageTool download. TYPEMEND_LT_DOWNLOAD overrides it (tests, mirrors).</summary>
    public static string LanguageToolUrl =>
        Environment.GetEnvironmentVariable("TYPEMEND_LT_DOWNLOAD") is { Length: > 0 } u ? u : "https://languagetool.org/download/LanguageTool-stable.zip";

    /// <summary>Eclipse Temurin 21 JRE for this OS and CPU, from the Adoptium API.</summary>
    public static string JavaUrl()
    {
        if (Environment.GetEnvironmentVariable("TYPEMEND_JRE_DOWNLOAD") is { Length: > 0 } u) return u;
        var os = OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "mac" : "linux";
        var arch = RuntimeInformation.OSArchitecture switch
        {
            Architecture.Arm64 => "aarch64",
            Architecture.X64 => "x64",
            var a => throw new PlatformNotSupportedException($"No Java runtime is available for {a} processors."),
        };
        return $"https://api.adoptium.net/v3/binary/latest/21/ga/{os}/{arch}/jre/hotspot/normal/eclipse";
    }

    public static async Task InstallAsync(string dataHome, bool needJava, IProgress<InstallProgress>? progress,
        CancellationToken ct = default, HttpClient? http = null)
    {
        var client = http ?? new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        if (http is null) client.DefaultRequestHeaders.UserAgent.ParseAdd("Typemend");
        Directory.CreateDirectory(dataHome);
        var work = Path.Combine(dataHome, ".install");
        DeleteQuietly(work);
        Directory.CreateDirectory(work);
        try
        {
            // 1. Grammar engine: most of the download.
            var ltZip = Path.Combine(work, "languagetool.zip");
            await DownloadAsync(client, LanguageToolUrl, ltZip, "Downloading the grammar engine", 0, needJava ? 0.75 : 0.95, progress, ct);

            // 2. Java runtime, unless a usable one is already there.
            string? jreArchive = null;
            if (needJava)
            {
                var javaUrl = JavaUrl();
                jreArchive = Path.Combine(work, OperatingSystem.IsWindows() || javaUrl.EndsWith(".zip") ? "jre.zip" : "jre.tar.gz");
                await DownloadAsync(client, javaUrl, jreArchive, "Downloading Java", 0.75, 0.95, progress, ct);
            }

            // 3. Unpack next to the old install, then swap, so a failure never leaves half an install behind.
            progress?.Report(new InstallProgress("Unpacking…", 0.96));
            var ltNew = Path.Combine(work, "LanguageTool");
            await Task.Run(() => ZipFile.ExtractToDirectory(ltZip, ltNew), ct);
            string? jreNew = null;
            if (jreArchive is not null)
            {
                jreNew = Path.Combine(work, "jre");
                Directory.CreateDirectory(jreNew);
                await Task.Run(() => Extract(jreArchive, jreNew), ct);
            }
            ct.ThrowIfCancellationRequested();

            Swap(ltNew, Path.Combine(dataHome, "LanguageTool"));
            if (jreNew is not null) Swap(jreNew, Path.Combine(dataHome, "jre"));
            progress?.Report(new InstallProgress("Installed.", 1));
        }
        finally
        {
            DeleteQuietly(work);
            if (http is null) client.Dispose();
        }
    }

    private static async Task DownloadAsync(HttpClient client, string url, string path, string label,
        double from, double to, IProgress<InstallProgress>? progress, CancellationToken ct)
    {
        progress?.Report(new InstallProgress(label + "…", from));
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        long? total = response.Content.Headers.ContentLength;
        await using var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using var file = File.Create(path);
        var buffer = new byte[81920];
        long done = 0, lastReport = 0;
        int n;
        while ((n = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            await file.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
            done += n;
            if (progress is not null && done - lastReport > 512 * 1024)
            {
                lastReport = done;
                var mb = $"{done / 1048576} MB" + (total is > 0 ? $" of {total.Value / 1048576} MB" : "");
                double? f = total is > 0 ? from + (to - from) * done / total.Value : null;
                progress.Report(new InstallProgress($"{label} ({mb})…", f));
            }
        }
    }

    internal static void Extract(string archive, string dest)
    {
        if (archive.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            ZipFile.ExtractToDirectory(archive, dest);
            return;
        }
        using var file = File.OpenRead(archive);
        using var gz = new GZipStream(file, CompressionMode.Decompress);
        TarFile.ExtractToDirectory(gz, dest, overwriteFiles: true);
    }

    private static void Swap(string fresh, string target)
    {
        var old = target + ".old";
        DeleteQuietly(old);
        if (Directory.Exists(target)) Directory.Move(target, old);
        Directory.Move(fresh, target);
        DeleteQuietly(old);
    }

    private static void DeleteQuietly(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { }
    }
}
