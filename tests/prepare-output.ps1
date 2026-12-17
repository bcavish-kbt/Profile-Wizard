param([switch]$NativeEngines)
$ErrorActionPreference='Stop'
$testOutput=Join-Path $PSScriptRoot 'bin'
New-Item -ItemType Directory -Path $testOutput -Force | Out-Null
if($NativeEngines){
    $engineOutput=Join-Path $testOutput 'engines'
    New-Item -ItemType Directory -Path $engineOutput -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\tools\codecs\zstd\zstd-v1.6.0-win64\zstd.exe') -Destination $engineOutput -Force
}
