#!/usr/bin/env bash
# Builds dist/GrammarFix-win-x64.zip. Works on Windows (Git Bash) or Linux with the .NET 8 SDK
# (on Linux the SDK must include Microsoft.NET.Sdk.WindowsDesktop, as Microsoft's own builds do).
set -euo pipefail
cd "$(dirname "$0")"
rm -rf dist && mkdir -p dist/GrammarFix
dotnet test tests/GrammarFix.Tests -c Release
dotnet publish src/GrammarFix -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true \
  -p:DebugType=none -o dist/publish
cp dist/publish/GrammarFix.exe dist/GrammarFix/
cp scripts/Install-LanguageTool.ps1 README.md dist/GrammarFix/
(cd dist && rm -f GrammarFix-win-x64.zip && zip -qr GrammarFix-win-x64.zip GrammarFix)
ls -lh dist/GrammarFix-win-x64.zip
