param(
    [Parameter(Mandatory=$true)][string]$SourcePath,
    [Parameter(Mandatory=$true)][string]$OutputPath,
    [string]$NativeCompilerCache,
    [switch]$TestExecutable
)
$ErrorActionPreference = 'Stop'
$source = [IO.Path]::GetFullPath($SourcePath)
$output = [IO.Path]::GetFullPath($OutputPath)
$zig = & (Join-Path $PSScriptRoot 'Get-NativeCompiler.ps1') -CacheDirectory $NativeCompilerCache
$toolchainDirectory = [IO.Path]::GetDirectoryName([IO.Path]::GetDirectoryName($zig))
$priorGlobal = $env:ZIG_GLOBAL_CACHE_DIR
$priorLocal = $env:ZIG_LOCAL_CACHE_DIR
try {
    $env:ZIG_GLOBAL_CACHE_DIR = Join-Path $toolchainDirectory 'zig-global-cache'
    $env:ZIG_LOCAL_CACHE_DIR = Join-Path $toolchainDirectory 'zig-popup-reader-cache'
    [string[]]$buildMode = if ($TestExecutable) { 'build-exe' } else { 'build-lib', '-dynamic' }
    & $zig @buildMode -target x86_64-windows-gnu -O ReleaseFast -fstrip -fno-emit-implib "-femit-bin=$output" `
        -lc -luiautomationcore -lole32 -loleaut32 -luuid -luser32 -cflags -Wall -Wextra -Werror -- $source
    if ($LASTEXITCODE -ne 0) { throw "Native thumbnail reader compiler failed: $LASTEXITCODE" }
} finally {
    $env:ZIG_GLOBAL_CACHE_DIR = $priorGlobal
    $env:ZIG_LOCAL_CACHE_DIR = $priorLocal
}
