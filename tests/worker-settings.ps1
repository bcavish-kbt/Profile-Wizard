$ErrorActionPreference='Stop'
& (Join-Path $PSScriptRoot 'prepare-output.ps1')
$sources=@(Get-ChildItem (Join-Path $PSScriptRoot '..\src\*.cs') | ForEach-Object FullName)
$output=Join-Path $PSScriptRoot 'bin\WorkerSettingsTests.exe'
& (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe') /nologo /target:exe /main:WorkerSettingsTests "/out:$output" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Management.dll /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll $sources (Join-Path $PSScriptRoot 'WorkerSettingsTests.cs')
if($LASTEXITCODE){throw 'Worker settings tests did not compile'}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\ProfileBridge.exe.config') -Destination ($output+'.config') -Force
& $output
if($LASTEXITCODE){throw 'Worker settings tests failed'}
