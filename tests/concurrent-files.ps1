$ErrorActionPreference='Stop'
& (Join-Path $PSScriptRoot 'prepare-output.ps1')
$output=Join-Path $PSScriptRoot 'bin\ConcurrentFileTests.exe'
& (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe') /nologo /target:exe /optimize+ "/out:$output" (Join-Path $PSScriptRoot '..\src\Progress.cs') (Join-Path $PSScriptRoot '..\src\ConcurrentFiles.cs') (Join-Path $PSScriptRoot 'ConcurrentFileTests.cs')
if($LASTEXITCODE){throw 'Concurrent file tests did not compile'}
& $output
if($LASTEXITCODE){throw 'Concurrent file tests failed'}
