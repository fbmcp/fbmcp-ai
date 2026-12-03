#!/usr/bin/env bash
# Copyright (c) 2026 Ioannis Brant-Ioannidis
# SPDX-License-Identifier: MIT
#
# Builds libfbmp from the fbmp repo into native/<rid>/, where the fbmp-mcp project picks it up.
# Needs only the fbmp repo, next to fbmcp-ai (or in $FBMCP_SRC), CMake and a C/C++ compiler.
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
src="${FBMCP_SRC:-$(cd "$root/../../.." && pwd)}"
[ -f "$src/fbmp/CMakeLists.txt" ] || { echo "fbmp not found at $src/fbmp: put it next to fbmcp-ai, or set FBMCP_SRC" >&2; exit 1; }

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
  test_lic="-DFBMP_ENABLE_TEST_LICENSE_KEY=ON"
else
  test_lic="-DFBMP_ENABLE_TEST_LICENSE_KEY=OFF"
fi

# Regex filters need PCRE2. Link it statically when it is installed, so the library needs nothing else at run time.
pcre=(-DFBMP_WITH_PCRE2=AUTO)
if [ "$os" = "Darwin" ]; then
  for p in /opt/homebrew/opt/pcre2 /usr/local/opt/pcre2; do
    if [ -f "$p/lib/libpcre2-8.a" ]; then
      pcre=(-DFBMP_WITH_PCRE2=ON -DFBMP_PCRE2_STATIC=ON "-DFBMP_PCRE2_LIBRARY=$p/lib/libpcre2-8.a" "-DFBMP_PCRE2_INCLUDE=$p/include")
      break
    fi
  done
else
  multiarch="$(dpkg-architecture -qDEB_HOST_MULTIARCH 2>/dev/null || true)"
  for lib_dir in ${multiarch:+"/usr/lib/$multiarch"} /usr/lib64 /usr/lib; do
    if [ -f "$lib_dir/libpcre2-8.a" ] && [ -f /usr/include/pcre2.h ]; then
      pcre=(-DFBMP_WITH_PCRE2=ON -DFBMP_PCRE2_STATIC=ON "-DFBMP_PCRE2_LIBRARY=$lib_dir/libpcre2-8.a" "-DFBMP_PCRE2_INCLUDE=/usr/include")
      break
    fi
  done
fi

echo "==> fbmp"
cmake -S "$src/fbmp" -B "$work/fbmp" -DCMAKE_BUILD_TYPE=Release -DFBMP_BUILD_TESTS=OFF -DFBMP_BUILD_BENCH=OFF -DFBMP_BUILD_SHARED=ON "$test_lic" "${pcre[@]}" >/dev/null
cmake --build "$work/fbmp" -j --config Release >/dev/null

f="$(find "$work/fbmp" -maxdepth 2 -name "libfbmp.$ext" | head -1)"
[ -n "$f" ] || { echo "libfbmp.$ext not found" >&2; exit 1; }
cp -L "$f" "$out/libfbmp.$ext"
chmod u+w "$out/libfbmp.$ext"
if [ "$os" = "Darwin" ]; then
  install_name_tool -id "@rpath/libfbmp.$ext" "$out/libfbmp.$ext"
  codesign --force --sign - "$out/libfbmp.$ext" 2>/dev/null
else
  patchelf --set-soname "libfbmp.$ext" "$out/libfbmp.$ext" 2>/dev/null || true
fi
if { [ "$os" = "Darwin" ] && otool -L "$out/libfbmp.dylib" | grep -q pcre2; } || { [ "$os" != "Darwin" ] && ldd "$out/libfbmp.so" | grep -q pcre2; }; then
  echo "warning: libfbmp links PCRE2 dynamically; PCRE2 must be installed where fbmp-mcp runs" >&2
fi
echo "libfbmp in $out"
