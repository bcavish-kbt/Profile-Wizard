param([switch]$WithIcon,[ValidateSet("zip","zstd")][string]$Engine="zip")
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$output = Join-Path $PSScriptRoot 'bin'
New-Item -ItemType Directory -Force -Path $output | Out-Null
$sources = @(Get-ChildItem (Join-Path $PSScriptRoot '..\src\*.cs') | ForEach-Object FullName)
$iconArguments = @()
if ($WithIcon) { $iconArguments = @("/win32icon:$PSScriptRoot\..\assets\ProfileBridge.ico", "/resource:$PSScriptRoot\..\assets\ProfileBridge.ico,ProfileWizard.ico") }
$engineArgs=@();if($Engine -ne "zip"){$engineArgs=@("/define:CODEC_"+$Engine.ToUpperInvariant())}
& $compiler @engineArgs /nologo /target:exe /main:UiSmoke @iconArguments "/out:$output\UiSmoke.exe" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Management.dll /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll $sources (Join-Path $PSScriptRoot 'UiSmoke.cs')
if ($LASTEXITCODE -ne 0) { throw 'UI smoke compilation failed.' }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '..\ProfileBridge.exe.config') -Destination (Join-Path $output 'UiSmoke.exe.config') -Force
& (Join-Path $output 'UiSmoke.exe')
if ($LASTEXITCODE -ne 0) { throw 'UI smoke failed.' }
