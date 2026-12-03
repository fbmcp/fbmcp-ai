# Copyright (c) 2026 Ioannis Brant-Ioannidis
# SPDX-License-Identifier: MIT
#
# Builds fbmdr.dll from the fbmdr repo into native\win-x64\, where the fbmdr-mcp project picks it up.
# Run it in a Developer PowerShell for VS 2022. Needs only the fbmdr repo, next to fbmcp-ai (or in $env:FBMCP_SRC).
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$src = if ($env:FBMCP_SRC) { $env:FBMCP_SRC } else { Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $root)) }
if (-not (Test-Path (Join-Path $src 'fbmdr\CMakeLists.txt'))) {
    throw "fbmdr not found at $src\fbmdr: put it next to fbmcp-ai, or set FBMCP_SRC."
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
$options = @('-DFBMDR_BUILD_TESTS=OFF', '-DFBMDR_BUILD_BENCH=OFF', '-DFBMDR_BUILD_TOOLS=OFF', '-DFBMDR_NATIVE=OFF')
if ($installed -and (Test-Path "$installed\lib\libcurl.lib")) {
    $options += '-DFBMDR_CURL=ON'
} else {
    $options += '-DFBMDR_CURL=OFF'
    Write-Warning 'curl not found in vcpkg (curl:x64-windows-static-md): fbmdr is built without the http reporter.'
}

Write-Host '==> fbmdr'
& cmake -S (Join-Path $src 'fbmdr') -B (Join-Path $work 'fbmdr') -A x64 @toolchain @options | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'cmake configure of fbmdr failed' }
& cmake --build (Join-Path $work 'fbmdr') --config Release --parallel | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'cmake build of fbmdr failed' }

$dll = Get-ChildItem -Recurse -Path (Join-Path $work 'fbmdr') -Filter 'fbmdr.dll' | Where-Object { $_.FullName -match '\\Release\\' } | Select-Object -First 1
if (-not $dll) { throw 'fbmdr.dll not found' }
Copy-Item $dll.FullName (Join-Path $out 'fbmdr.dll') -Force
Write-Host "fbmdr.dll in $out"
