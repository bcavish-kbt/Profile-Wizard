$ErrorActionPreference = 'Stop'
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
if (!([Security.Principal.WindowsPrincipal]$identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Open an elevated PowerShell window to run this opt-in VSS test. It creates one snapshot and deletes only that snapshot afterwards.'
}
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$output = Join-Path $PSScriptRoot 'bin'
New-Item -ItemType Directory -Force -Path $output | Out-Null
$sources=@(Get-ChildItem (Join-Path $PSScriptRoot '..\src\*.cs') | ForEach-Object FullName)
& $compiler /nologo /target:exe /main:VssIntegration "/win32manifest:$PSScriptRoot\test.manifest" "/out:$output\VssIntegration.exe" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Management.dll /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll $sources (Join-Path $PSScriptRoot 'VssIntegration.cs')
if ($LASTEXITCODE -ne 0) { throw 'VSS integration compilation failed.' }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\ProfileBridge.exe.config') -Destination (Join-Path $output 'VssIntegration.exe.config') -Force
& (Join-Path $output 'VssIntegration.exe')
if ($LASTEXITCODE -ne 0) { throw 'VSS integration test failed.' }
