#!/usr/bin/env bash
# Builds dist/Typemend-win-x64.zip. Works on Windows (Git Bash) or Linux with the .NET 8 SDK
# (on Linux the SDK must include Microsoft.NET.Sdk.WindowsDesktop, as Microsoft's own builds do).
set -euo pipefail
cd "$(dirname "$0")/.."
rm -rf dist && mkdir -p dist/Typemend
dotnet test tests/Typemend.Tests -c Release
dotnet publish src/Typemend -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true \
  -p:DebugType=none -o dist/publish
cp dist/publish/Typemend.exe dist/Typemend/
cp scripts/Install-LanguageTool.ps1 README.md dist/Typemend/
(cd dist && rm -f Typemend-win-x64.zip && zip -qr Typemend-win-x64.zip Typemend)
ls -lh dist/Typemend-win-x64.zip
