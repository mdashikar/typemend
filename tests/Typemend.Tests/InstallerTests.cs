using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using Typemend.Core;
using Xunit;

public class InstallerTests
{
    private sealed class FakeServer(Dictionary<string, byte[]> files) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(files.TryGetValue(request.RequestUri!.AbsolutePath, out var body)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private static byte[] Zip(string entry, string text)
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        using (var w = new StreamWriter(zip.CreateEntry(entry).Open())) w.Write(text);
        return ms.ToArray();
    }

    private static byte[] TarGz(string entry, string text)
    {
        var src = Directory.CreateTempSubdirectory();
        var path = Path.Combine(src.FullName, entry);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.Fastest, leaveOpen: true))
            TarFile.CreateFromDirectory(src.FullName, gz, includeBaseDirectory: false);
        src.Delete(true);
        return ms.ToArray();
    }

    [Fact]
    public async Task InstallsEngineAndJavaAndReplacesAnOldInstall()
    {
        var home = Directory.CreateTempSubdirectory().FullName;
        Directory.CreateDirectory(Path.Combine(home, "LanguageTool", "old-version"));
        var jre = OperatingSystem.IsWindows() ? Zip("jdk-21-jre/bin/javaw.exe", "java") : TarGz("jdk-21-jre/bin/java", "java");
        var http = new HttpClient(new FakeServer(new()
        {
            ["/lt.zip"] = Zip("LanguageTool-9.9/languagetool-server.jar", "jar"),
            ["/jre"] = jre,
        }));
        Environment.SetEnvironmentVariable("TYPEMEND_LT_DOWNLOAD", "http://test/lt.zip");
        Environment.SetEnvironmentVariable("TYPEMEND_JRE_DOWNLOAD", OperatingSystem.IsWindows() ? "http://test/jre.zip" : "http://test/jre");
        if (OperatingSystem.IsWindows()) http = new HttpClient(new FakeServer(new() { ["/lt.zip"] = Zip("LanguageTool-9.9/languagetool-server.jar", "jar"), ["/jre.zip"] = jre }));
        try
        {
            var steps = new List<InstallProgress>();
            await LanguageToolInstaller.InstallAsync(home, needJava: true, new SyncProgress(steps.Add), http: http);
            Assert.True(File.Exists(Path.Combine(home, "LanguageTool", "LanguageTool-9.9", "languagetool-server.jar")));
            Assert.False(Directory.Exists(Path.Combine(home, "LanguageTool", "old-version")));
            Assert.True(File.Exists(Path.Combine(home, "jre", "jdk-21-jre", "bin", OperatingSystem.IsWindows() ? "javaw.exe" : "java")));
            Assert.False(Directory.Exists(Path.Combine(home, ".install")));
            Assert.Equal("Installed.", steps[^1].Step);
        }
        finally
        {
            Environment.SetEnvironmentVariable("TYPEMEND_LT_DOWNLOAD", null);
            Environment.SetEnvironmentVariable("TYPEMEND_JRE_DOWNLOAD", null);
            Directory.Delete(home, true);
        }
    }

    [Fact]
    public async Task AFailedDownloadKeepsTheOldInstall()
    {
        var home = Directory.CreateTempSubdirectory().FullName;
        var old = Path.Combine(home, "LanguageTool", "LanguageTool-1.0");
        Directory.CreateDirectory(old);
        Environment.SetEnvironmentVariable("TYPEMEND_LT_DOWNLOAD", "http://test/missing.zip");
        try
        {
            await Assert.ThrowsAsync<HttpRequestException>(() =>
                LanguageToolInstaller.InstallAsync(home, needJava: false, null, http: new HttpClient(new FakeServer(new()))));
            Assert.True(Directory.Exists(old));
        }
        finally
        {
            Environment.SetEnvironmentVariable("TYPEMEND_LT_DOWNLOAD", null);
            Directory.Delete(home, true);
        }
    }

    private sealed class SyncProgress(Action<InstallProgress> report) : IProgress<InstallProgress>
    {
        public void Report(InstallProgress value) => report(value);
    }
}
