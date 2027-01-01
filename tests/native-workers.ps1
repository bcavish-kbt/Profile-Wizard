$ErrorActionPreference='Stop'
& (Join-Path $PSScriptRoot 'prepare-output.ps1')
$sources=@(Get-ChildItem (Join-Path $PSScriptRoot '..\src\*.cs') | ForEach-Object FullName)
$output=Join-Path $PSScriptRoot 'bin\NativeWorkerTests.exe'
$engines=Join-Path $PSScriptRoot 'bin\engines'
New-Item -ItemType Directory -Path $engines -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\tools\codecs\zstd\zstd-v1.6.0-win64\zstd.exe') -Destination $engines -Force
& (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe') /nologo /target:exe /optimize+ /main:NativeWorkerTests "/out:$output" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Management.dll /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll $sources (Join-Path $PSScriptRoot 'NativeWorkerTests.cs')
if($LASTEXITCODE){throw 'Native worker test compilation failed'}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\ProfileBridge.exe.config') -Destination ($output+'.config') -Force
& $output
if($LASTEXITCODE){throw 'Native worker tests failed'}
