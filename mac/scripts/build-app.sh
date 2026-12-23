#!/usr/bin/env bash
# Builds "Dog Browser.app" (universal: Apple silicon + Intel) into mac/dist.
# Usage: scripts/build-app.sh <version> [build-number]
# Signing: set MACOS_SIGN_IDENTITY (e.g. "Developer ID Application: Name (TEAMID)") to sign with
# the hardened runtime, ready for notarization. Without it the app is signed ad hoc, which runs
# on any Mac once the user allows it in Privacy & Security.
set -euo pipefail
cd "$(dirname "$0")/.."

VERSION="${1:-0.0.0}"
BUILD="${2:-${VERSION##*.}}"
APP="dist/Dog Browser.app"

swift build -c release --arch arm64 --arch x86_64 --product DogBrowser
BIN="$(swift build -c release --arch arm64 --arch x86_64 --show-bin-path)/DogBrowser"

rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp "$BIN" "$APP/Contents/MacOS/DogBrowser"
sed -e "s/__VERSION__/$VERSION/" -e "s/__BUILD__/$BUILD/" Resources/Info.plist > "$APP/Contents/Info.plist"
mkdir -p "$APP/Contents/Resources/Reader"
cp ../src/DogBrowser.App/Browser/Reader/{Readability,Readability-readerable,reader}.js \
  ../src/DogBrowser.App/Browser/Reader/LICENSE-Readability.md "$APP/Contents/Resources/Reader/"
# The YouTube scripts: adblock-rust (cargo build in native/dogblock) and uBlock Origin's scriptlets (tools/build-scriptlets.mjs).
# Without them the app still builds, and YouTube keeps its video ads.
DOGBLOCK=../native/dogblock/target/libdogblock.dylib
if [[ -f "$DOGBLOCK" && -f ../build/scriptlets.json ]]; then
  mkdir -p "$APP/Contents/Frameworks" "$APP/Contents/Resources/Adblock"
  cp "$DOGBLOCK" "$APP/Contents/Frameworks/"
  cp ../build/scriptlets.json "$APP/Contents/Resources/Adblock/"
  cp Resources/terceiros.txt "$APP/Contents/Resources/"
else
  echo "warning: no libdogblock.dylib or scriptlets.json, building without the YouTube scripts" >&2
fi
printf 'APPL????' > "$APP/Contents/PkgInfo"

# App icon from the 1024 px PNG.
ICONSET="$(mktemp -d)/AppIcon.iconset"
mkdir -p "$ICONSET"
for size in 16 32 128 256 512; do
  sips -z $size $size Resources/AppIcon.png --out "$ICONSET/icon_${size}x${size}.png" >/dev/null
  sips -z $((size * 2)) $((size * 2)) Resources/AppIcon.png --out "$ICONSET/icon_${size}x${size}@2x.png" >/dev/null
done
iconutil -c icns "$ICONSET" -o "$APP/Contents/Resources/AppIcon.icns"

if [[ -n "${MACOS_SIGN_IDENTITY:-}" ]]; then
  for lib in "$APP"/Contents/Frameworks/*.dylib; do
    [[ -f "$lib" ]] && codesign --force --options runtime --timestamp --sign "$MACOS_SIGN_IDENTITY" "$lib"
  done
  codesign --force --options runtime --timestamp --entitlements Resources/DogBrowser.entitlements \
    --sign "$MACOS_SIGN_IDENTITY" "$APP"
else
  for lib in "$APP"/Contents/Frameworks/*.dylib; do
    [[ -f "$lib" ]] && codesign --force --sign - "$lib"
  done
  codesign --force --sign - --entitlements Resources/DogBrowser.entitlements "$APP"
fi
codesign --verify --strict --verbose=2 "$APP"
lipo -info "$APP/Contents/MacOS/DogBrowser"
echo "Built $APP ($VERSION)"
