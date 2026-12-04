# Copyright (c) 2026 Ioannis Brant-Ioannidis
# SPDX-License-Identifier: MIT
#
# Builds fbmp.dll from the fbmp repo into native\win-x64\, where the fbmp-mcp project picks it up.
# Run it in a Developer PowerShell for VS 2022. Needs only the fbmp repo, next to fbmcp-ai (or in $env:FBMCP_SRC).
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$src = if ($env:FBMCP_SRC) { $env:FBMCP_SRC } else { Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $root)) }
if (-not (Test-Path (Join-Path $src 'fbmp\CMakeLists.txt'))) {
    throw "fbmp not found at $src\fbmp: put it next to fbmcp-ai, or set FBMCP_SRC."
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

$triplet = 'x64-windows-static-md'
# The first vcpkg that has the triplet installed. VCPKG_ROOT can name another vcpkg than the one the
# packages went to: a Developer PowerShell (and CI's msvc-dev-cmd) sets it to Visual Studio's own copy.
$roots = @($env:VCPKG_ROOT, $env:VCPKG_INSTALLATION_ROOT) | Where-Object { $_ }
$vcpkg = $roots | Where-Object { Test-Path (Join-Path $_ "installed\$triplet") } | Select-Object -First 1
if (-not $vcpkg) { $vcpkg = $roots | Select-Object -First 1 }
$toolchain = @()
if ($vcpkg) {
    $toolchain = @("-DCMAKE_TOOLCHAIN_FILE=$vcpkg\scripts\buildsystems\vcpkg.cmake", "-DVCPKG_TARGET_TRIPLET=$triplet")
}
$installed = if ($vcpkg) { Join-Path $vcpkg "installed\$triplet" } else { $null }

$options = @('-DFBMP_BUILD_TESTS=OFF', '-DFBMP_BUILD_BENCH=OFF', '-DFBMP_BUILD_SHARED=ON')
if ($installed -and (Test-Path "$installed\lib\pcre2-8.lib")) {
    $options += @('-DFBMP_WITH_PCRE2=ON', '-DFBMP_PCRE2_STATIC=ON', "-DFBMP_PCRE2_LIBRARY=$installed\lib\pcre2-8.lib", "-DFBMP_PCRE2_INCLUDE=$installed\include")
} else {
    $options += '-DFBMP_WITH_PCRE2=OFF'
    Write-Warning 'PCRE2 not found in vcpkg (pcre2:x64-windows-static-md): fbmp is built without regex filters.'
}

Write-Host '==> fbmp'
& cmake -S (Join-Path $src 'fbmp') -B (Join-Path $work 'fbmp') -A x64 @toolchain @options | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'cmake configure of fbmp failed' }
& cmake --build (Join-Path $work 'fbmp') --config Release --parallel | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'cmake build of fbmp failed' }

$dll = Get-ChildItem -Recurse -Path (Join-Path $work 'fbmp') -Filter 'fbmp.dll' | Where-Object { $_.FullName -match '\\Release\\' } | Select-Object -First 1
if (-not $dll) { throw 'fbmp.dll not found' }
Copy-Item $dll.FullName (Join-Path $out 'fbmp.dll') -Force
Write-Host "fbmp.dll in $out"
