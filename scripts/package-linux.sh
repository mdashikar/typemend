#!/usr/bin/env bash
# Builds dist/Fluentype-linux-<arch>.tar.gz (and an AppImage when appimagetool is on PATH).
# Usage: scripts/package-linux.sh [x64|arm64]
set -euo pipefail
cd "$(dirname "$0")/.."
ARCH="${1:-x64}"
VERSION="$(grep -oP '(?<=<Version>)[^<]+' src/Fluentype.Desktop/Fluentype.Desktop.csproj)"
OUT="dist/Fluentype-linux-$ARCH"
rm -rf "$OUT" && mkdir -p "$OUT"
export AVALONIA_TELEMETRY_OPTOUT=1
dotnet publish src/Fluentype.Desktop -c Release -r "linux-$ARCH" --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true \
  -p:DebugType=none -o "$OUT"
cp scripts/install-languagetool.sh README.md LICENSE assets/fluentype.png "$OUT/"
cat > "$OUT/fluentype.desktop" <<DESKTOP
[Desktop Entry]
Type=Application
Name=Fluentype
Comment=Grammar checker and writing assistant
Exec=Fluentype
Icon=fluentype
Categories=Utility;TextTools;
X-GNOME-Autostart-enabled=true
DESKTOP
tar -C dist -czf "dist/Fluentype-$VERSION-linux-$ARCH.tar.gz" "Fluentype-linux-$ARCH"
echo "dist/Fluentype-$VERSION-linux-$ARCH.tar.gz"

if command -v appimagetool >/dev/null; then
  APPDIR="dist/Fluentype.AppDir"
  rm -rf "$APPDIR" && mkdir -p "$APPDIR/usr/bin"
  cp "$OUT/Fluentype" "$OUT/install-languagetool.sh" "$APPDIR/usr/bin/"
  cp "$OUT/fluentype.desktop" "$APPDIR/"
  sed -i 's/^Exec=.*/Exec=Fluentype/' "$APPDIR/fluentype.desktop"
  cp assets/fluentype.png "$APPDIR/fluentype.png"
  printf '#!/bin/sh\nexec "$(dirname "$0")/usr/bin/Fluentype" "$@"\n' > "$APPDIR/AppRun" && chmod +x "$APPDIR/AppRun"
  APPIMAGE_ARCH=$([ "$ARCH" = x64 ] && echo x86_64 || echo aarch64)
  ARCH=$APPIMAGE_ARCH appimagetool "$APPDIR" "dist/Fluentype-$VERSION-$APPIMAGE_ARCH.AppImage"
fi
