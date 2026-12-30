#!/bin/bash
# Baut ScreenshotBox für Windows x64 als einzelne .exe (selbstständig, ohne .NET-Installation) nach dist/.
# Zählt BUILD_NUMBER hoch (NOBUMP=1 verhindert das). Vorher laufen die Kern-Tests.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")" && pwd)"
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
DOTNET="$HOME/.dotnet/dotnet"
VERSION=$(cat "$ROOT/VERSION")
if [ -z "${NOBUMP:-}" ]; then echo $(( $(cat "$ROOT/BUILD_NUMBER") + 1 )) > "$ROOT/BUILD_NUMBER"; fi
BUILD=$(cat "$ROOT/BUILD_NUMBER")
if [ -z "${NOTEST:-}" ]; then "$DOTNET" run --project "$ROOT/tests/ScreenshotBox.Tests" -v q 2>&1 | grep -vE "warning|^$" | tail -2; fi
B="$ROOT/build"; mkdir -p "$B"
rm -rf "$B/icon"
xcrun swift "$ROOT/scripts/make_win_icon.swift" "$B/icon" >/dev/null
python3 "$ROOT/scripts/make_ico.py" "$B/icon" "$ROOT/src/ScreenshotBox/app.ico"
rm -rf "$B/icon-pic"
xcrun swift "$ROOT/scripts/make_win_icon.swift" "$B/icon-pic" pic >/dev/null
python3 "$ROOT/scripts/make_ico.py" "$B/icon-pic" "$ROOT/src/ScreenshotBox/app-pic.ico"
VER_ARGS=(-p:Version="$VERSION.$BUILD" -p:FileVersion="$VERSION.$BUILD" -p:InformationalVersion="$VERSION (Build $BUILD)")
# publish <Ausgabeordner> <Name der .exe im Ordner> <Ziel in dist/> [weitere Argumente]
publish() {
  local out="$B/$1" exe="$2" dest="$3"; shift 3
  rm -rf "$out"
  "$DOTNET" publish "$ROOT/src/ScreenshotBox" -c Release -r win-x64 -p:PublishSingleFile=true "${VER_ARGS[@]}" "$@" \
    -o "$out" -v q 2>&1 | grep -E "error|Fehler" && exit 1 || true
  cp "$out/$exe" "$ROOT/dist/$dest"
}
mkdir -p "$ROOT/dist"
# Eigenständig (~37 MB): läuft ohne .NET-Installation; gekürzt und komprimiert.
SELF=(--self-contained true -p:IncludeAllContentForSelfExtract=true -p:PublishTrimmed=true -p:EnableCompressionInSingleFile=true)
# Klein (~2 MB): braucht die „.NET Desktop Runtime“ 10 oder neuer; fehlt sie, bietet Windows den Download an.
SMALL=(--self-contained false -p:RollForward=LatestMajor)
publish publish ScreenshotBox.exe ScreenshotBox.exe "${SELF[@]}"
# Zweite Fassung nur für Bilder (ohne Bildschirmvideo): gleicher Code mit Schalter PICONLY.
publish publish-pic ScreenShotBoxPIC.exe ScreenShotBoxPIC.exe "${SELF[@]}" -p:PicOnly=true
publish publish-net ScreenshotBox.exe ScreenshotBox-NET.exe "${SMALL[@]}"
publish publish-pic-net ScreenShotBoxPIC.exe ScreenShotBoxPIC-NET.exe "${SMALL[@]}" -p:PicOnly=true
ls -la "$ROOT/dist/"*.exe
echo "Erstellt: ScreenshotBox für Windows $VERSION (Build $BUILD) → dist/: ScreenshotBox.exe, ScreenShotBoxPIC.exe (eigenständig), ScreenshotBox-NET.exe, ScreenShotBoxPIC-NET.exe (brauchen .NET 10 Desktop Runtime)"
