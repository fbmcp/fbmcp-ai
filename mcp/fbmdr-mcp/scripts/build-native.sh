#!/usr/bin/env bash
# Copyright (c) 2026 Ioannis Brant-Ioannidis
# SPDX-License-Identifier: MIT
#
# Builds libfbmdr from the fbmdr repo into native/<rid>/, where the fbmdr-mcp project picks it up.
# Needs only the fbmdr repo, next to fbmcp-ai (or in $FBMCP_SRC), CMake and a C/C++ compiler.
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
src="${FBMCP_SRC:-$(cd "$root/../../.." && pwd)}"
[ -f "$src/fbmdr/CMakeLists.txt" ] || { echo "fbmdr not found at $src/fbmdr: put it next to fbmcp-ai, or set FBMCP_SRC" >&2; exit 1; }

os="$(uname -s)"
case "$os-$(uname -m)" in
  Darwin-arm64)  rid="osx-arm64";   ext="dylib" ;;
  Darwin-x86_64) rid="osx-x64";     ext="dylib" ;;
  Linux-x86_64)  rid="linux-x64";   ext="so" ;;
  Linux-aarch64) rid="linux-arm64"; ext="so" ;;
  *) echo "unsupported host $os-$(uname -m); use scripts/build-native.ps1 on Windows" >&2; exit 1 ;;
esac
if [ "$os" = "Darwin" ]; then
  export MACOSX_DEPLOYMENT_TARGET="${MACOSX_DEPLOYMENT_TARGET:-15.0}"
fi

out="$root/native/$rid"
work="$root/native/build"
mkdir -p "$out"

echo "==> fbmdr"
cmake -S "$src/fbmdr" -B "$work/fbmdr" -DCMAKE_BUILD_TYPE=Release -DFBMDR_BUILD_TESTS=OFF -DFBMDR_BUILD_BENCH=OFF -DFBMDR_BUILD_TOOLS=OFF -DFBMDR_NATIVE=OFF >/dev/null
cmake --build "$work/fbmdr" -j --config Release >/dev/null

f="$(find "$work/fbmdr" -maxdepth 2 -name "libfbmdr.$ext" | head -1)"
[ -n "$f" ] || { echo "libfbmdr.$ext not found" >&2; exit 1; }
cp -L "$f" "$out/libfbmdr.$ext"
chmod u+w "$out/libfbmdr.$ext"
if [ "$os" = "Darwin" ]; then
  install_name_tool -id "@rpath/libfbmdr.$ext" "$out/libfbmdr.$ext"
  codesign --force --sign - "$out/libfbmdr.$ext" 2>/dev/null
else
  patchelf --set-soname "libfbmdr.$ext" "$out/libfbmdr.$ext" 2>/dev/null || true
fi
echo "libfbmdr in $out"
