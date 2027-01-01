param([switch]$ChecksOnly)
$ErrorActionPreference='Stop'
& (Join-Path $PSScriptRoot 'prepare-output.ps1')
$sources=@(Get-ChildItem (Join-Path $PSScriptRoot '..\src\*.cs') | ForEach-Object FullName)
$output=Join-Path $PSScriptRoot 'bin\RestorePipelineTests.exe'
& (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe') /nologo /target:exe /optimize+ /main:RestorePipelineTests "/out:$output" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Management.dll /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll $sources (Join-Path $PSScriptRoot 'RestorePipelineTests.cs')
if($LASTEXITCODE -ne 0){throw 'Restore pipeline tests did not compile.'}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\ProfileBridge.exe.config') -Destination ($output+'.config') -Force
if($ChecksOnly){& $output --checks-only}else{& $output}
if($LASTEXITCODE -ne 0){throw 'Restore pipeline tests failed.'}
