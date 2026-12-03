# Copyright (c) 2026 Ioannis Brant-Ioannidis
# SPDX-License-Identifier: MIT
#
# Builds fbme.dll from the fbme repo into native\win-x64\, where the fbme-mcp project picks it up.
# Run it in a Developer PowerShell for VS 2022. Needs only the fbme repo, next to fbmcp-ai (or in $env:FBMCP_SRC).
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$src = if ($env:FBMCP_SRC) { $env:FBMCP_SRC } else { Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $root)) }
if (-not (Test-Path (Join-Path $src 'fbme\CMakeLists.txt'))) {
    throw "fbme not found at $src\fbme: put it next to fbmcp-ai, or set FBMCP_SRC."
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

# fbme-mcp's and fbmp-mcp's tests use the test license key. Such a build is for development only.
$testLic = if ($env:FBMCP_TEST_LICENSE_KEYS -eq '1') { '-DFBME_ENABLE_TEST_LICENSE_KEY=ON' } else { '-DFBME_ENABLE_TEST_LICENSE_KEY=OFF' }
$options = @('-DFBME_BUILD_TESTS=OFF', '-DFBME_BUILD_BENCH=OFF', '-DFBME_BUILD_SHARED=ON', $testLic)

Write-Host '==> fbme'
& cmake -S (Join-Path $src 'fbme') -B (Join-Path $work 'fbme') -A x64 @toolchain @options | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'cmake configure of fbme failed' }
& cmake --build (Join-Path $work 'fbme') --config Release --parallel | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'cmake build of fbme failed' }

$dll = Get-ChildItem -Recurse -Path (Join-Path $work 'fbme') -Filter 'fbme.dll' | Where-Object { $_.FullName -match '\\Release\\' } | Select-Object -First 1
if (-not $dll) { throw 'fbme.dll not found' }
Copy-Item $dll.FullName (Join-Path $out 'fbme.dll') -Force
Write-Host "fbme.dll in $out"
