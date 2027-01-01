$ErrorActionPreference='Stop'
& (Join-Path $PSScriptRoot 'prepare-output.ps1')
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources=@(Get-ChildItem (Join-Path $PSScriptRoot '..\src\*.cs') | ForEach-Object FullName)
$output=Join-Path $PSScriptRoot 'bin\DomainTests.exe'
& $compiler /nologo /target:exe /main:DomainTestsRunner "/win32manifest:$PSScriptRoot\test.manifest" "/out:$output" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Management.dll /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll $sources (Join-Path $PSScriptRoot 'DomainToolTests.cs') (Join-Path $PSScriptRoot 'DomainTestsRunner.cs')
if($LASTEXITCODE -ne 0){throw 'Domain tests did not compile.'}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\ProfileBridge.exe.config') -Destination ($output+'.config') -Force
& $output
if($LASTEXITCODE -ne 0){throw 'Simulated native domain tests failed.'}
