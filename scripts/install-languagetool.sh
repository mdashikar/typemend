#!/usr/bin/env bash
# Installs LanguageTool (the grammar engine Fluentype uses) and a Java runtime for it,
# into ~/.local/share/Fluentype (Linux) or ~/Library/Application Support/Fluentype (macOS).
# Nothing is installed system-wide. Run again to update.
set -euo pipefail

LT_URL="${LT_URL:-https://languagetool.org/download/LanguageTool-stable.zip}"
case "$(uname -s)" in
  Darwin) OS=mac;   DEST="$HOME/Library/Application Support/Fluentype" ;;
  Linux)  OS=linux; DEST="${XDG_DATA_HOME:-$HOME/.local/share}/Fluentype" ;;
  *) echo "Unsupported OS: $(uname -s)"; exit 1 ;;
esac
case "$(uname -m)" in
  x86_64|amd64) ARCH=x64 ;;
  arm64|aarch64) ARCH=aarch64 ;;
  *) echo "Unsupported CPU: $(uname -m)"; exit 1 ;;
esac
JRE_URL="${JRE_URL:-https://api.adoptium.net/v3/binary/latest/21/ga/$OS/$ARCH/jre/hotspot/normal/eclipse}"

need() { command -v "$1" >/dev/null || { echo "Please install $1 first."; exit 1; }; }
need curl; need unzip; need tar

mkdir -p "$DEST"
TMP="$(mktemp -d)"; trap 'rm -rf "$TMP"' EXIT

echo "Downloading LanguageTool (about 250 MB)…"
curl -fL --progress-bar -o "$TMP/lt.zip" "$LT_URL"
rm -rf "$DEST/LanguageTool"; mkdir -p "$DEST/LanguageTool"
unzip -q "$TMP/lt.zip" -d "$DEST/LanguageTool"

if java_bin="$(command -v java)" && "$java_bin" -version 2>&1 | grep -Eq 'version "(1[7-9]|[2-9][0-9])'; then
  echo "Using the Java already installed: $java_bin"
else
  echo "Downloading a Java runtime (about 50 MB)…"
  curl -fL --progress-bar -o "$TMP/jre.tar.gz" "$JRE_URL"
  rm -rf "$DEST/jre"; mkdir -p "$DEST/jre"
  tar -xzf "$TMP/jre.tar.gz" -C "$DEST/jre"
fi

echo
echo "Done. LanguageTool is in: $DEST"
echo "Start (or restart) Fluentype; it starts the grammar server by itself."
