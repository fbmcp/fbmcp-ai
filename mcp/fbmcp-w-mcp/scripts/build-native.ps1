# Copyright (c) 2026 Ioannis Brant-Ioannidis
# SPDX-License-Identifier: MIT
#
# Builds fbme.dll, fbmp.dll and fbmdr.dll from their repos into native\win-x64\, where the fbmcp-w-mcp project picks
# them up. Run it in a Developer PowerShell for VS 2022. Needs the fbme, fbmp and fbmdr repos next to fbmcp-ai (or in
# $env:FBMCP_SRC).
#
# Optional, through vcpkg (VCPKG_ROOT or VCPKG_INSTALLATION_ROOT), triplet x64-windows-static-md:
#   pcre2  -> regex filters in fbmp;  curl -> the http reporter in fbmdr.
#
# NOT YET VERIFIED, as fbmcp-w's own Windows build.
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$src = if ($env:FBMCP_SRC) { $env:FBMCP_SRC } else { Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $root)) }
foreach ($lib in 'fbme', 'fbmp', 'fbmdr') {
    if (-not (Test-Path (Join-Path $src "$lib\CMakeLists.txt"))) {
        throw "$lib not found at $src\${lib}: put it next to fbmcp-ai, or set FBMCP_SRC."
    }
}
if (-not (Get-Command cl.exe -ErrorAction SilentlyContinue)) {
    throw 'cl.exe is not on PATH: run this script in a Developer PowerShell for VS 2022.'
}
if ([System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture -ne 'X64') {
    throw 'Only Windows x64 is supported.'
}

$out = Join-Path $root 'native\win-x64'
$work = Join-Path $root 'native\build'
New-Item -ItemType Directory -Force -Path $out | Out-Null

$vcpkg = if ($env:VCPKG_ROOT) { $env:VCPKG_ROOT } elseif ($env:VCPKG_INSTALLATION_ROOT) { $env:VCPKG_INSTALLATION_ROOT } else { $null }
$triplet = 'x64-windows-static-md'
$toolchain = @()
if ($vcpkg) {
    $toolchain = @("-DCMAKE_TOOLCHAIN_FILE=$vcpkg\scripts\buildsystems\vcpkg.cmake", "-DVCPKG_TARGET_TRIPLET=$triplet")
}
$installed = if ($vcpkg) { Join-Path $vcpkg "installed\$triplet" } else { $null }

function Build([string]$name, [string[]]$options) {
    Write-Host "==> $name"
    & cmake -S (Join-Path $src $name) -B (Join-Path $work $name) -A x64 @toolchain @options | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "cmake configure of $name failed" }
    & cmake --build (Join-Path $work $name) --config Release --parallel | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "cmake build of $name failed" }
}

$pcre = @('-DFBMP_WITH_PCRE2=OFF')
if ($installed -and (Test-Path "$installed\lib\pcre2-8.lib")) {
    $pcre = @('-DFBMP_WITH_PCRE2=ON', '-DFBMP_PCRE2_STATIC=ON', "-DFBMP_PCRE2_LIBRARY=$installed\lib\pcre2-8.lib", "-DFBMP_PCRE2_INCLUDE=$installed\include")
} else {
    Write-Warning 'PCRE2 not found in vcpkg (pcre2:x64-windows-static-md): fbmp is built without regex filters.'
}
$curl = @('-DFBMDR_CURL=OFF')
if ($installed -and (Test-Path "$installed\lib\libcurl.lib")) {
    $curl = @('-DFBMDR_CURL=ON')
} else {
    Write-Warning 'curl not found in vcpkg (curl:x64-windows-static-md): fbmdr is built without the http reporter.'
}

# A build with the test keys is for development only.
$testLicFbme = if ($env:FBMCP_TEST_LICENSE_KEYS -eq '1') { '-DFBME_ENABLE_TEST_LICENSE_KEY=ON' } else { '-DFBME_ENABLE_TEST_LICENSE_KEY=OFF' }
$testLicFbmp = if ($env:FBMCP_TEST_LICENSE_KEYS -eq '1') { '-DFBMP_ENABLE_TEST_LICENSE_KEY=ON' } else { '-DFBMP_ENABLE_TEST_LICENSE_KEY=OFF' }

Build 'fbme' @('-DFBME_BUILD_TESTS=OFF', '-DFBME_BUILD_BENCH=OFF', '-DFBME_BUILD_SHARED=ON', $testLicFbme)
Build 'fbmp' (@('-DFBMP_BUILD_TESTS=OFF', '-DFBMP_BUILD_BENCH=OFF', '-DFBMP_BUILD_SHARED=ON', $testLicFbmp) + $pcre)
Build 'fbmdr' (@('-DFBMDR_BUILD_TESTS=OFF', '-DFBMDR_BUILD_BENCH=OFF', '-DFBMDR_BUILD_TOOLS=OFF', '-DFBMDR_NATIVE=OFF') + $curl)

foreach ($lib in 'fbme', 'fbmp', 'fbmdr') {
    $dll = Get-ChildItem -Recurse -Path (Join-Path $work $lib) -Filter "$lib.dll" | Where-Object { $_.FullName -match '\\Release\\' } | Select-Object -First 1
    if (-not $dll) { throw "$lib.dll not found" }
    Copy-Item $dll.FullName (Join-Path $out "$lib.dll") -Force
}
Write-Host "fbme.dll, fbmp.dll and fbmdr.dll in $out"
