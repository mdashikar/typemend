<#
.SYNOPSIS
  Downloads LanguageTool and a private Java runtime for GrammarFix. Run once.

.DESCRIPTION
  Everything goes into %LOCALAPPDATA%\GrammarFix (no admin rights, nothing system-wide):
    LanguageTool\  the LanguageTool server (about 250 MB), from languagetool.org
    jre\           Eclipse Temurin Java 21 runtime (about 50 MB), from adoptium.net
  GrammarFix starts the server itself on 127.0.0.1:8081 (this PC only) when it launches.

  Run it from PowerShell:
    powershell -ExecutionPolicy Bypass -File .\Install-LanguageTool.ps1
#>
[CmdletBinding()]
param(
    [string]$LanguageToolUrl = "https://languagetool.org/download/LanguageTool-stable.zip",
    [string]$JreUrl = "https://api.adoptium.net/v3/binary/latest/21/ga/windows/x64/jre/hotspot/normal/eclipse"
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"   # Invoke-WebRequest is very slow with the progress bar on
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$home_ = Join-Path $env:LOCALAPPDATA "GrammarFix"
$tmp = Join-Path $env:TEMP ("grammarfix-setup-" + [guid]::NewGuid())
New-Item -ItemType Directory -Force -Path $home_, $tmp | Out-Null

function Install-Zip($url, $name, $dest) {
    $zip = Join-Path $tmp "$name.zip"
    Write-Host "Downloading $name ..."
    Invoke-WebRequest -Uri $url -OutFile $zip -UseBasicParsing
    if (Test-Path $dest) { Remove-Item -Recurse -Force $dest }
    Write-Host "Unpacking $name ..."
    Expand-Archive -Path $zip -DestinationPath $dest -Force
}

try {
    if (Get-ChildItem -Path (Join-Path $home_ "jre") -Recurse -Filter javaw.exe -ErrorAction SilentlyContinue) {
        Write-Host "Java runtime already installed, skipping."
    } else {
        Install-Zip $JreUrl "Java runtime" (Join-Path $home_ "jre")
    }

    Install-Zip $LanguageToolUrl "LanguageTool" (Join-Path $home_ "LanguageTool")

    $jar = Get-ChildItem -Path (Join-Path $home_ "LanguageTool") -Recurse -Filter languagetool-server.jar | Select-Object -First 1
    $java = Get-ChildItem -Path (Join-Path $home_ "jre") -Recurse -Filter java.exe | Select-Object -First 1
    if (-not $jar -or -not $java) { throw "Install looks incomplete: server jar or java.exe not found under $home_" }

    Write-Host "Testing the server (this takes about 10 seconds) ..."
    $p = Start-Process -FilePath $java.FullName -WorkingDirectory $jar.DirectoryName -WindowStyle Hidden -PassThru `
        -ArgumentList @("-Xmx1g", "-cp", "`"$($jar.FullName)`"", "org.languagetool.server.HTTPServer", "--port", "8082")
    $ok = $false
    for ($i = 0; $i -lt 40 -and -not $ok; $i++) {
        Start-Sleep -Seconds 1
        try {
            $r = Invoke-RestMethod -Method Post -Uri "http://127.0.0.1:8082/v2/check" -Body @{ text = "This are a test."; language = "en-US" }
            $ok = $r.matches.Count -gt 0
        } catch { }
    }
    Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue

    if ($ok) {
        Write-Host ""
        Write-Host "Done. LanguageTool works. Start (or restart) GrammarFix.exe." -ForegroundColor Green
    } else {
        Write-Warning "LanguageTool was installed but did not answer during the test. Restart GrammarFix and check the tray menu; see log.txt in %APPDATA%\GrammarFix."
    }
}
finally {
    Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue
}
