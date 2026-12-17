$ErrorActionPreference='Stop'
& (Join-Path $PSScriptRoot 'prepare-output.ps1')
$output=Join-Path $PSScriptRoot 'bin'
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources=@(Get-ChildItem (Join-Path $PSScriptRoot '..\src\*.cs') | ForEach-Object FullName)
& $compiler /nologo /target:exe /optimize+ /main:ResponsivenessTests "/out:$output\ResponsivenessTests.exe" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Management.dll /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll $sources (Join-Path $PSScriptRoot 'ResponsivenessTests.cs')
if($LASTEXITCODE -ne 0){throw 'Responsiveness test compilation failed.'}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\ProfileBridge.exe.config') -Destination (Join-Path $output 'ResponsivenessTests.exe.config') -Force
& (Join-Path $output 'ResponsivenessTests.exe')
if($LASTEXITCODE -ne 0){throw 'Responsiveness tests failed.'}
