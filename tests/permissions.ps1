$ErrorActionPreference = 'Stop'
# Run from an elevated test shell: only synthetic tests/bin fixtures receive ACL changes.
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$output = Join-Path $PSScriptRoot 'bin'
New-Item -ItemType Directory -Path $output -Force | Out-Null
$sources = @(Get-ChildItem (Join-Path $PSScriptRoot '..\src\*.cs') | ForEach-Object FullName)
& $compiler /nologo /target:exe /main:PermissionTests "/out:$output\PermissionTests.exe" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Management.dll /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll $sources (Join-Path $PSScriptRoot 'PermissionTests.cs')
if ($LASTEXITCODE -ne 0) { throw 'Permission test compilation failed.' }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\ProfileBridge.exe.config') -Destination (Join-Path $output 'PermissionTests.exe.config') -Force
& (Join-Path $output 'PermissionTests.exe')
if ($LASTEXITCODE -ne 0) { throw 'Permission regression tests failed. Junction/ACL fixtures require an elevated test shell.' }
