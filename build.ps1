param([string]$OutputDirectory = 'dist', [Alias('NoImage')][switch]$NoIcon, [Alias('WithImage')][switch]$WithIcon, [string]$GlarySource = 'tools\guportable', [switch]$AppOnly)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path $compiler)) { $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
$output = Join-Path $PSScriptRoot $OutputDirectory
New-Item -ItemType Directory -Force -Path $output | Out-Null
if ($AppOnly -and ((Test-Path -LiteralPath (Join-Path $output 'guportable')) -or (Test-Path -LiteralPath (Join-Path $output 'wiztree')))) { throw 'App-only builds require an output folder without bundled vendor tools. Choose a fresh OutputDirectory.' }
$sources = @(Get-ChildItem (Join-Path $PSScriptRoot 'src\*.cs') | ForEach-Object FullName)
$withImage = $WithIcon -and !$NoIcon
$resourceArguments = @()
$iconPath = $null
if ($withImage) {
    $iconPath = Join-Path $PSScriptRoot 'assets\ProfileBridge.ico'
    $resourceArguments = @("/resource:$PSScriptRoot\assets\ProfileBridge.ico,ProfileBridge.ico", "/resource:$PSScriptRoot\assets\ProfileBridge.png,ProfileWizard.png")
}
if (!('WizardWin32Resources' -as [type])) { Add-Type -Path (Join-Path $PSScriptRoot 'tools\Win32Resources.cs') }
$versionText = [regex]::Match((Get-Content -LiteralPath (Join-Path $PSScriptRoot 'src\AssemblyInfo.cs') -Raw), 'AssemblyFileVersion\("([^"]+)"\)').Groups[1].Value
$nativeResources = Join-Path $output 'ProfileWizard.res'
[WizardWin32Resources]::Write($nativeResources, $versionText, (Join-Path $PSScriptRoot 'app.manifest'), $iconPath)
& $compiler /nologo /target:winexe /optimize+ /platform:anycpu "/win32res:$nativeResources" @resourceArguments "/out:$output\ProfileWizard.exe" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Management.dll /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll $sources
if ($LASTEXITCODE -ne 0) { throw 'Compilation failed.' }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'ProfileBridge.exe.config') -Destination (Join-Path $output 'ProfileWizard.exe.config') -Force
if (!$AppOnly) {
$glaryPath = if ([IO.Path]::IsPathRooted($GlarySource)) { $GlarySource } else { Join-Path $PSScriptRoot $GlarySource }
if (!(Test-Path -LiteralPath (Join-Path $glaryPath 'Integrator_Portable.exe'))) { throw "Glary portable source is missing: $glaryPath" }
$glaryDestination = Join-Path $output 'guportable'
if ([IO.Path]::GetFullPath($glaryPath).TrimEnd('\') -ne [IO.Path]::GetFullPath($glaryDestination).TrimEnd('\')) {
    New-Item -ItemType Directory -Path $glaryDestination -Force | Out-Null
    Get-ChildItem -LiteralPath $glaryPath -Force | Copy-Item -Destination $glaryDestination -Recurse -Force
}

$wizSource = Join-Path $PSScriptRoot 'tools\wiztree'
if (Test-Path -LiteralPath (Join-Path $wizSource 'WizTree.exe')) {
    $wizDestination = Join-Path $output 'wiztree'
    New-Item -ItemType Directory -Path $wizDestination -Force | Out-Null
    Get-ChildItem -LiteralPath $wizSource -Force | Copy-Item -Destination $wizDestination -Recurse -Force
}
}
Write-Host "Built $output\ProfileWizard.exe"
