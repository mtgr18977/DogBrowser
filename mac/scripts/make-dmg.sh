#!/usr/bin/env bash
# Packs mac/dist/Dog Browser.app into a .dmg with a shortcut to Applications (drag to install).
# Usage: scripts/make-dmg.sh <version>
# With MACOS_SIGN_IDENTITY set, the .dmg is signed too; with APPLE_ID, APPLE_TEAM_ID and
# APPLE_APP_PASSWORD (an app-specific password) it is notarized and stapled.
set -euo pipefail
cd "$(dirname "$0")/.."

VERSION="${1:-0.0.0}"
APP="dist/Dog Browser.app"
DMG="dist/DogBrowser-$VERSION-macOS.dmg"
STAGE="$(mktemp -d)/Dog Browser"

mkdir -p "$STAGE"
cp -R "$APP" "$STAGE/"
ln -s /Applications "$STAGE/Applications"
cat > "$STAGE/LEIA-ME.txt" <<'TXT'
Arraste o Dog Browser para a pasta Aplicativos.

Se o macOS disser que não pode verificar o app (versões sem assinatura da Apple):
abra Ajustes do Sistema > Privacidade e Segurança, role até o fim e clique em
"Abrir Mesmo Assim" ao lado do Dog Browser. Só é preciso fazer isso uma vez.
TXT

rm -f "$DMG"
hdiutil create -volname "Dog Browser" -srcfolder "$STAGE" -fs HFS+ -format UDZO -imagekey zlib-level=9 -ov "$DMG"

if [[ -n "${MACOS_SIGN_IDENTITY:-}" ]]; then
  codesign --force --timestamp --sign "$MACOS_SIGN_IDENTITY" "$DMG"
  if [[ -n "${APPLE_ID:-}" && -n "${APPLE_TEAM_ID:-}" && -n "${APPLE_APP_PASSWORD:-}" ]]; then
    xcrun notarytool submit "$DMG" --apple-id "$APPLE_ID" --team-id "$APPLE_TEAM_ID" --password "$APPLE_APP_PASSWORD" --wait
    xcrun stapler staple "$DMG"
  fi
fi
hdiutil verify "$DMG"
ls -l "$DMG"
