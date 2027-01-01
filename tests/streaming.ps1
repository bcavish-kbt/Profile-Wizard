$ErrorActionPreference='Stop'
$output=Join-Path $PSScriptRoot 'bin'
New-Item -ItemType Directory -Force -Path $output | Out-Null
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources=@(Get-ChildItem (Join-Path $PSScriptRoot '..\src\*.cs') | ForEach-Object FullName)
& $compiler /nologo /target:exe /main:StreamingOnly "/out:$output\StreamingTests.exe" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Management.dll /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll $sources (Join-Path $PSScriptRoot 'StreamingTests.cs') (Join-Path $PSScriptRoot 'StreamingMain.cs')
if($LASTEXITCODE -ne 0){throw 'Streaming test compilation failed.'}
& (Join-Path $output 'StreamingTests.exe')
if($LASTEXITCODE -ne 0){throw 'Streaming tests failed.'}
