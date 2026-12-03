#!/usr/bin/env bash
# Copyright (c) 2026 Ioannis Brant-Ioannidis
# SPDX-License-Identifier: MIT
#
# Builds libfbme, libfbmp and libfbmdr from their repos into native/<rid>/, where the fbmcp-w-mcp project picks
# them up. Needs the fbme, fbmp and fbmdr repos next to fbmcp-ai (or in $FBMCP_SRC), CMake and a C/C++ compiler.
#
#   scripts/build-native.sh                              # for use
#   FBMCP_TEST_LICENSE_KEYS=1 scripts/build-native.sh    # for the tests: fbme and fbmp also trust their test keys
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
src="${FBMCP_SRC:-$(cd "$root/../../.." && pwd)}"
for lib in fbme fbmp fbmdr; do
  [ -f "$src/$lib/CMakeLists.txt" ] || { echo "$lib not found at $src/$lib: put it next to fbmcp-ai, or set FBMCP_SRC" >&2; exit 1; }
done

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

# A build with the test keys is for development only.
if [ "${FBMCP_TEST_LICENSE_KEYS:-0}" = "1" ]; then
  test_lic=(-DFBME_ENABLE_TEST_LICENSE_KEY=ON -DFBMP_ENABLE_TEST_LICENSE_KEY=ON)
else
  test_lic=(-DFBME_ENABLE_TEST_LICENSE_KEY=OFF -DFBMP_ENABLE_TEST_LICENSE_KEY=OFF)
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

build() {
  local name="$1"; shift
  echo "==> $name"
  cmake -S "$src/$name" -B "$work/$name" -DCMAKE_BUILD_TYPE=Release "$@" >/dev/null
  cmake --build "$work/$name" -j --config Release >/dev/null
}

build fbme  -DFBME_BUILD_TESTS=OFF -DFBME_BUILD_BENCH=OFF -DFBME_BUILD_SHARED=ON "${test_lic[0]}"
build fbmp  -DFBMP_BUILD_TESTS=OFF -DFBMP_BUILD_BENCH=OFF -DFBMP_BUILD_SHARED=ON "${test_lic[1]}" "${pcre[@]}"
build fbmdr -DFBMDR_BUILD_TESTS=OFF -DFBMDR_BUILD_BENCH=OFF -DFBMDR_BUILD_TOOLS=OFF -DFBMDR_NATIVE=OFF

# The real files (not the links) under their plain names. On macOS, a matching install name and a new ad-hoc
# signature (changing the name breaks the old one, and arm64 macOS refuses unsigned code).
for lib in fbme fbmp fbmdr; do
  f="$(find "$work/$lib" -maxdepth 2 -name "lib$lib.$ext" | head -1)"
  [ -n "$f" ] || { echo "lib$lib.$ext not found" >&2; exit 1; }
  cp -L "$f" "$out/lib$lib.$ext"
  chmod u+w "$out/lib$lib.$ext"
  if [ "$os" = "Darwin" ]; then
    install_name_tool -id "@rpath/lib$lib.$ext" "$out/lib$lib.$ext"
    codesign --force --sign - "$out/lib$lib.$ext" 2>/dev/null
  else
    patchelf --set-soname "lib$lib.$ext" "$out/lib$lib.$ext" 2>/dev/null || true
  fi
done
if { [ "$os" = "Darwin" ] && otool -L "$out/libfbmp.dylib" | grep -q pcre2; } || { [ "$os" != "Darwin" ] && ldd "$out/libfbmp.so" | grep -q pcre2; }; then
  echo "warning: libfbmp links PCRE2 dynamically; PCRE2 must be installed where fbmcp-w-mcp runs" >&2
fi
echo "libfbme, libfbmp and libfbmdr in $out"
