$ErrorActionPreference='Stop'
$output=Join-Path $PSScriptRoot 'bin'
$engines=Join-Path $output 'engines'
New-Item -ItemType Directory -Path $engines -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\tools\codecs\zstd\zstd-v1.6.0-win64\zstd.exe') -Destination $engines -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\tools\codecs\managed') -Destination $engines -Recurse -Force
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources=@(Get-ChildItem (Join-Path $PSScriptRoot '..\src\*.cs') | ForEach-Object FullName)
& $compiler /nologo /target:exe /optimize+ /main:CodecTests "/out:$output\CodecTests.exe" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Management.dll /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll $sources (Join-Path $PSScriptRoot 'CodecTests.cs') (Join-Path $PSScriptRoot 'CloudCaptureTests.cs')
if($LASTEXITCODE -ne 0){throw 'Codec test compilation failed.'}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\ProfileBridge.exe.config') -Destination (Join-Path $output 'CodecTests.exe.config') -Force
& (Join-Path $output 'CodecTests.exe')
if($LASTEXITCODE -ne 0){throw 'Codec tests failed.'}
