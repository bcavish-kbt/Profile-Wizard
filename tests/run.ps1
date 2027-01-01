$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$output = Join-Path $PSScriptRoot 'bin'
New-Item -ItemType Directory -Force -Path $output | Out-Null
$coreSources=@(Get-ChildItem (Join-Path $PSScriptRoot '..\src\*.cs') | ForEach-Object FullName)
& $compiler /nologo /target:exe /main:CoreTests "/win32manifest:$PSScriptRoot\test.manifest" "/out:$output\CoreTests.exe" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Management.dll /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll $coreSources (Join-Path $PSScriptRoot 'DomainToolTests.cs') (Join-Path $PSScriptRoot 'CoreTests.cs') (Join-Path $PSScriptRoot 'NextVersionTests.cs') (Join-Path $PSScriptRoot 'ReliabilityTests.cs') (Join-Path $PSScriptRoot 'CloudCaptureTests.cs') (Join-Path $PSScriptRoot 'BundleTests.cs') (Join-Path $PSScriptRoot 'PrinterPresetTests.cs') (Join-Path $PSScriptRoot 'InfPrinterTests.cs') (Join-Path $PSScriptRoot 'StreamingTests.cs') (Join-Path $PSScriptRoot 'GuidedTests.cs')
if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed.' }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\ProfileBridge.exe.config') -Destination (Join-Path $output 'CoreTests.exe.config') -Force
& (Join-Path $output 'CoreTests.exe')
if ($LASTEXITCODE -ne 0) { throw 'Core tests failed.' }
