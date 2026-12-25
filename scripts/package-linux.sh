#!/usr/bin/env bash
# Builds dist/Typemend-linux-<arch>.tar.gz (and an AppImage when appimagetool is on PATH).
# Usage: scripts/package-linux.sh [x64|arm64]
set -euo pipefail
cd "$(dirname "$0")/.."
ARCH="${1:-x64}"
VERSION="$(grep -oP '(?<=<Version>)[^<]+' src/Typemend.Desktop/Typemend.Desktop.csproj)"
OUT="dist/Typemend-linux-$ARCH"
rm -rf "$OUT" && mkdir -p "$OUT"
export AVALONIA_TELEMETRY_OPTOUT=1
dotnet publish src/Typemend.Desktop -c Release -r "linux-$ARCH" --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true \
  -p:DebugType=none -o "$OUT"
cp scripts/install-languagetool.sh README.md LICENSE assets/typemend.png "$OUT/"
cat > "$OUT/typemend.desktop" <<DESKTOP
[Desktop Entry]
Type=Application
Name=Typemend
Comment=Grammar checker and writing assistant
Exec=Typemend
Icon=typemend
Categories=Utility;TextTools;
X-GNOME-Autostart-enabled=true
DESKTOP
tar -C dist -czf "dist/Typemend-$VERSION-linux-$ARCH.tar.gz" "Typemend-linux-$ARCH"
echo "dist/Typemend-$VERSION-linux-$ARCH.tar.gz"

if command -v appimagetool >/dev/null; then
  APPDIR="dist/Typemend.AppDir"
  rm -rf "$APPDIR" && mkdir -p "$APPDIR/usr/bin"
  cp "$OUT/Typemend" "$OUT/install-languagetool.sh" "$APPDIR/usr/bin/"
  cp "$OUT/typemend.desktop" "$APPDIR/"
  sed -i 's/^Exec=.*/Exec=Typemend/' "$APPDIR/typemend.desktop"
  cp assets/typemend.png "$APPDIR/typemend.png"
  printf '#!/bin/sh\nexec "$(dirname "$0")/usr/bin/Typemend" "$@"\n' > "$APPDIR/AppRun" && chmod +x "$APPDIR/AppRun"
  APPIMAGE_ARCH=$([ "$ARCH" = x64 ] && echo x86_64 || echo aarch64)
  ARCH=$APPIMAGE_ARCH appimagetool "$APPDIR" "dist/Typemend-$VERSION-$APPIMAGE_ARCH.AppImage"
fi
