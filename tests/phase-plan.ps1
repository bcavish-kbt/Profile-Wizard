$ErrorActionPreference='Stop'
& (Join-Path $PSScriptRoot 'prepare-output.ps1')
$output=Join-Path $PSScriptRoot 'bin\PhasePlanTests.exe'
& (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe') /nologo /target:exe "/out:$output" (Join-Path $PSScriptRoot '..\src\Progress.cs') (Join-Path $PSScriptRoot 'PhasePlanTests.cs')
if($LASTEXITCODE){throw 'Phase tests did not compile'}
& $output
if($LASTEXITCODE){throw 'Phase tests failed'}
