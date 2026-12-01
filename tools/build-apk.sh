#!/bin/sh
# Bygger T2 Scanner-APK:n headless och installerar den på ett anslutet Quest (USB, utvecklarläge).
# OpenRouter-nyckeln bakas in i APK:n vid bygget och tas bort ur projektet direkt efteråt.
#
#   tools/build-apk.sh            # bygg (och installera om ett headset är anslutet)
#   INSTALL=0 tools/build-apk.sh  # bara bygg
set -e
cd "$(dirname "$0")/.."
UNITY=/Applications/Unity/Unity.app/Contents/MacOS/Unity
[ -n "$OPENROUTER_API_KEY" ] || { echo "OPENROUTER_API_KEY saknas i miljön"; exit 1; }
mkdir -p build
echo "› Bygger (loggen: build/unity-build.log) …"
if ! "$UNITY" -batchmode -quit -nographics -projectPath app -buildTarget Android \
    -executeMethod T2Build.Build -logFile build/unity-build.log; then
  echo "✗ Bygget misslyckades:"; grep -E "error CS|\[T2\]|Error building|BuildFailedException" build/unity-build.log | tail -25; exit 1
fi
grep "\[T2\] Bygget" build/unity-build.log || true
echo "✓ build/T2Scanner.apk"

if [ "${INSTALL:-1}" = 1 ] && adb get-state >/dev/null 2>&1; then
  echo "› Installerar på $(adb shell getprop ro.product.model | tr -d '\r') …"
  adb install -r -g build/T2Scanner.apk
  adb shell monkey -p com.bjarby.t2scanner -c android.intent.category.LAUNCHER 1 >/dev/null
  echo "✓ Startad i headsetet"
fi
