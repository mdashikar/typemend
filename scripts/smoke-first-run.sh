#!/usr/bin/env bash
# CI check that a fresh install works with no terminal steps: runs the app's own first-run download
# (LanguageTool + Java), starts the server with the downloaded Java, and checks a sentence.
# Usage: scripts/smoke-first-run.sh <path to the Typemend executable>
set -euo pipefail
APP="$1"
"$APP" --setup --force
case "$(uname -s)" in
  Darwin) DATA="$HOME/Library/Application Support/Typemend" ;;
  *)      DATA="${XDG_DATA_HOME:-$HOME/.local/share}/Typemend" ;;
esac
JAVA="$(find "$DATA/jre" -path '*/bin/java' -type f | head -1)"
JAR="$(find "$DATA/LanguageTool" -name languagetool-server.jar | head -1)"
"$JAVA" -version
cd "$(dirname "$JAR")"
"$JAVA" -cp "$JAR" org.languagetool.server.HTTPServer --port 8091 > /tmp/lt-smoke.log 2>&1 < /dev/null &
SERVER=$!
trap 'kill $SERVER 2>/dev/null || true' EXIT
for _ in $(seq 90); do
  if out="$(curl -sf 'http://127.0.0.1:8091/v2/check?language=en-US&text=i%20has%20a%20apple')"; then
    echo "$out" | grep -q '"matches":\[{' && { echo "First run works: LanguageTool found mistakes."; exit 0; }
    echo "LanguageTool answered but found nothing: $out"; exit 1
  fi
  sleep 2
done
echo "LanguageTool didn't start:"; cat /tmp/lt-smoke.log; exit 1
