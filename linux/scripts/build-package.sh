#!/usr/bin/env bash
# Gera linux/dist/DogBrowser-linux-x86_64.pkg.tar.zst, para "sudo pacman -U".
# Uso: linux/scripts/build-package.sh [versão] [opções do makepkg]
set -euo pipefail

repo=$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)
export DOG_REPO=$repo DOG_VERSION=${1:-0.1.0}
shift || true

if [[ ! -f $repo/build/scriptlets.json ]]; then
    echo "Falta build/scriptlets.json. Veja 'Compilar' em docs/linux.md." >&2
    exit 1
fi

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
cp "$repo/linux/packaging/PKGBUILD" "$work/"
cd "$work"
PKGDEST=$work PKGEXT=.pkg.tar.zst makepkg --force "$@"
mkdir -p "$repo/linux/dist"
# O nome não leva a versão, para o link do último release ser sempre o mesmo.
mv dogbrowser-*.pkg.tar.zst "$repo/linux/dist/DogBrowser-linux-x86_64.pkg.tar.zst"
ls -lh "$repo/linux/dist"
