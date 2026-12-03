#!/usr/bin/env bash
# Copyright (c) 2026 Ioannis Brant-Ioannidis
# SPDX-License-Identifier: MIT
#
# Builds libfbme from the fbme repo into native/<rid>/, where the fbme-mcp project picks it up.
# Needs only the fbme repo, next to fbmcp-ai (or in $FBMCP_SRC), CMake and a C/C++ compiler.
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
src="${FBMCP_SRC:-$(cd "$root/../../.." && pwd)}"
[ -f "$src/fbme/CMakeLists.txt" ] || { echo "fbme not found at $src/fbme: put it next to fbmcp-ai, or set FBMCP_SRC" >&2; exit 1; }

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

# fbme-mcp's and fbmp-mcp's tests use the test license key. Such a build is for development only.
if [ "${FBMCP_TEST_LICENSE_KEYS:-0}" = "1" ]; then
  test_lic="-DFBME_ENABLE_TEST_LICENSE_KEY=ON"
else
  test_lic="-DFBME_ENABLE_TEST_LICENSE_KEY=OFF"
fi

echo "==> fbme"
cmake -S "$src/fbme" -B "$work/fbme" -DCMAKE_BUILD_TYPE=Release -DFBME_BUILD_TESTS=OFF -DFBME_BUILD_BENCH=OFF -DFBME_BUILD_SHARED=ON "$test_lic" >/dev/null
cmake --build "$work/fbme" -j --config Release >/dev/null

f="$(find "$work/fbme" -maxdepth 2 -name "libfbme.$ext" | head -1)"
[ -n "$f" ] || { echo "libfbme.$ext not found" >&2; exit 1; }
cp -L "$f" "$out/libfbme.$ext"
chmod u+w "$out/libfbme.$ext"
if [ "$os" = "Darwin" ]; then
  install_name_tool -id "@rpath/libfbme.$ext" "$out/libfbme.$ext"
  codesign --force --sign - "$out/libfbme.$ext" 2>/dev/null
else
  patchelf --set-soname "libfbme.$ext" "$out/libfbme.$ext" 2>/dev/null || true
fi
echo "libfbme in $out"
