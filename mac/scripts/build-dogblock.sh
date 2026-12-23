#!/usr/bin/env bash
# Builds native/dogblock (adblock-rust) as a universal libdogblock.dylib, for build-app.sh.
# Needs Rust with both targets: rustup target add aarch64-apple-darwin x86_64-apple-darwin
set -euo pipefail
cd "$(dirname "$0")/../../native/dogblock"

export MACOSX_DEPLOYMENT_TARGET=13.0
libs=()
for target in aarch64-apple-darwin x86_64-apple-darwin; do
  cargo build --release --target "$target"
  libs+=("target/$target/release/libdogblock.dylib")
done
lipo -create "${libs[@]}" -output target/libdogblock.dylib
install_name_tool -id @rpath/libdogblock.dylib target/libdogblock.dylib
lipo -info target/libdogblock.dylib
