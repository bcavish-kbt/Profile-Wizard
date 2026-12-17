$ErrorActionPreference='Stop'
& (Join-Path $PSScriptRoot 'prepare-output.ps1') -NativeEngines
$output=Join-Path $PSScriptRoot 'bin'
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources=@(Get-ChildItem (Join-Path $PSScriptRoot '..\src\*.cs') | ForEach-Object FullName)
& $compiler /nologo /target:exe /optimize+ /main:RestoreSelectionTests "/out:$output\RestoreSelectionTests.exe" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Management.dll /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll $sources (Join-Path $PSScriptRoot 'RestoreSelectionTests.cs')
if($LASTEXITCODE -ne 0){throw 'Restore selection test compilation failed.'}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\ProfileBridge.exe.config') -Destination (Join-Path $output 'RestoreSelectionTests.exe.config') -Force
& (Join-Path $output 'RestoreSelectionTests.exe')
if($LASTEXITCODE -ne 0){throw 'Restore selection tests failed.'}
