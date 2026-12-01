$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$output = Join-Path $PSScriptRoot 'bin'
New-Item -ItemType Directory -Force -Path $output | Out-Null
& $compiler /nologo /target:exe "/win32manifest:$PSScriptRoot\test.manifest" "/out:$output\CoreTests.exe" /reference:System.Management.dll /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll (Join-Path $PSScriptRoot '..\src\Migration.cs') (Join-Path $PSScriptRoot '..\src\Snapshots.cs') (Join-Path $PSScriptRoot '..\src\Progress.cs') (Join-Path $PSScriptRoot '..\src\BackupStorage.cs') (Join-Path $PSScriptRoot '..\src\PackageArchives.cs') (Join-Path $PSScriptRoot 'CoreTests.cs')
if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed.' }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\ProfileBridge.exe.config') -Destination (Join-Path $output 'CoreTests.exe.config') -Force
& (Join-Path $output 'CoreTests.exe')
if ($LASTEXITCODE -ne 0) { throw 'Core tests failed.' }
