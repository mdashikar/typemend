#!/usr/bin/env bash
# Builds dist/Fluentype-<version>-mac-<arch>.zip containing Fluentype.app. Run on macOS.
# Usage: scripts/package-mac.sh [arm64|x64]
set -euo pipefail
cd "$(dirname "$0")/.."
ARCH="${1:-arm64}"
VERSION="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' src/Fluentype.Desktop/Fluentype.Desktop.csproj)"
APP="dist/mac-$ARCH/Fluentype.app"
rm -rf "dist/mac-$ARCH" && mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
export AVALONIA_TELEMETRY_OPTOUT=1
dotnet publish src/Fluentype.Desktop -c Release -r "osx-$ARCH" --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o "dist/mac-$ARCH/publish"
cp "dist/mac-$ARCH/publish/Fluentype" "$APP/Contents/MacOS/Fluentype"
cp scripts/install-languagetool.sh "$APP/Contents/Resources/"

# Icon
ICONSET="dist/mac-$ARCH/fluentype.iconset"; mkdir -p "$ICONSET"
for s in 16 32 128 256 512; do
  sips -z $s $s assets/fluentype.png --out "$ICONSET/icon_${s}x${s}.png" >/dev/null
  sips -z $((s*2)) $((s*2)) assets/fluentype.png --out "$ICONSET/icon_${s}x${s}@2x.png" >/dev/null
done
iconutil -c icns "$ICONSET" -o "$APP/Contents/Resources/fluentype.icns"

cat > "$APP/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>CFBundleName</key><string>Fluentype</string>
  <key>CFBundleDisplayName</key><string>Fluentype</string>
  <key>CFBundleIdentifier</key><string>io.github.fluentype</string>
  <key>CFBundleVersion</key><string>$VERSION</string>
  <key>CFBundleShortVersionString</key><string>$VERSION</string>
  <key>CFBundleExecutable</key><string>Fluentype</string>
  <key>CFBundleIconFile</key><string>fluentype</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>LSMinimumSystemVersion</key><string>11.0</string>
  <key>LSUIElement</key><true/>
  <key>NSHighResolutionCapable</key><true/>
  <key>NSAppleEventsUsageDescription</key><string>Fluentype reads and fixes the text you select.</string>
</dict></plist>
PLIST
# Ad-hoc signature so macOS remembers the Accessibility permission between launches.
codesign --force --deep --sign - "$APP"
(cd "dist/mac-$ARCH" && ditto -c -k --keepParent Fluentype.app "../Fluentype-$VERSION-mac-$ARCH.zip")
echo "dist/Fluentype-$VERSION-mac-$ARCH.zip"
