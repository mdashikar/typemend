#!/usr/bin/env bash
# Builds dist/Fluentype-win-x64.zip. Works on Windows (Git Bash) or Linux with the .NET 8 SDK
# (on Linux the SDK must include Microsoft.NET.Sdk.WindowsDesktop, as Microsoft's own builds do).
set -euo pipefail
cd "$(dirname "$0")/.."
rm -rf dist && mkdir -p dist/Fluentype
dotnet test tests/Fluentype.Tests -c Release
dotnet publish src/Fluentype -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true \
  -p:DebugType=none -o dist/publish
cp dist/publish/Fluentype.exe dist/Fluentype/
cp scripts/Install-LanguageTool.ps1 README.md dist/Fluentype/
(cd dist && rm -f Fluentype-win-x64.zip && zip -qr Fluentype-win-x64.zip Fluentype)
ls -lh dist/Fluentype-win-x64.zip
