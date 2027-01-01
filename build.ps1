param([string]$OutputDirectory = 'dist', [Alias('NoImage')][switch]$NoIcon, [Alias('WithImage')][switch]$WithIcon, [string]$GlarySource = 'tools\guportable', [switch]$AppOnly,[ValidateSet("zip","zstd")][string]$Engine="zstd",[switch]$Sign,[string]$SignThumbprint,[string]$TimestampServer,[string]$SourceDirectory='src')
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path $compiler)) { $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
$output = Join-Path $PSScriptRoot $OutputDirectory
New-Item -ItemType Directory -Force -Path $output | Out-Null
if ($AppOnly -and ((Test-Path -LiteralPath (Join-Path $output 'Tools')) -or (Test-Path -LiteralPath (Join-Path $output 'guportable')) -or (Test-Path -LiteralPath (Join-Path $output 'wiztree')) -or (Test-Path -LiteralPath (Join-Path $output 'revo')))) { throw 'App-only builds require an output folder without bundled vendor tools. Choose a fresh OutputDirectory.' }
# The public release is built from its sanitized source (-SourceDirectory), not from the private checkout.
$sourceRoot = if ([IO.Path]::IsPathRooted($SourceDirectory)) { $SourceDirectory } else { Join-Path $PSScriptRoot $SourceDirectory }
$sources = @(Get-ChildItem (Join-Path $sourceRoot '*.cs') | ForEach-Object FullName)
if (!$sources.Count) { throw "No source files in $sourceRoot." }
$withImage = $WithIcon -and !$NoIcon
$resourceArguments = @()
if ($withImage) {
    # Icon builds use the compiler's standard options: /win32icon and /win32manifest, with the version block
    # generated from AssemblyInfo. Only the 88 KB icon is embedded (the title-bar logo is drawn from it); the
    # 800 KB PNG and the hand-built resource block of the earlier, quarantined icon build are not used.
    $win32Arguments = @("/win32icon:$PSScriptRoot\assets\ProfileBridge.ico", "/win32manifest:$PSScriptRoot\app.manifest")
    $resourceArguments += @("/resource:$PSScriptRoot\assets\ProfileBridge.ico,ProfileWizard.ico")
} else {
    if (!('WizardWin32Resources' -as [type])) { Add-Type -Path (Join-Path $PSScriptRoot 'tools\Win32Resources.cs') }
    $versionText = [regex]::Match((Get-Content -LiteralPath (Join-Path $sourceRoot 'AssemblyInfo.cs') -Raw), 'AssemblyFileVersion\("([^"]+)"\)').Groups[1].Value
    $nativeResources = Join-Path $output 'ProfileWizard.res'
    [WizardWin32Resources]::Write($nativeResources, $versionText, (Join-Path $PSScriptRoot 'app.manifest'), $null)
    $win32Arguments = @("/win32res:$nativeResources")
}
$engineArguments=@();if($Engine -ne "zip"){$engineArguments=@("/define:CODEC_"+$Engine.ToUpperInvariant())}
& $compiler @engineArguments /nologo /target:winexe /optimize+ /platform:anycpu @win32Arguments @resourceArguments "/out:$output\ProfileWizard.exe" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Management.dll /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll $sources
if ($LASTEXITCODE -ne 0) { throw 'Compilation failed.' }
# No ProfileWizard.exe.config: with file extensions hidden it looked like a second ProfileWizard.exe. Its settings
# (long paths, per-monitor DPI) are applied by the EXE at startup (Program.PrepareRuntime).
Remove-Item -LiteralPath (Join-Path $output 'ProfileWizard.exe.config') -ErrorAction SilentlyContinue
# The logo ships as plain files beside the EXE and is loaded at run time (title bar and taskbar), so the EXE
# itself carries no icon or image: ThreatDown quarantined both builds that embedded one.
$branding = Join-Path $output 'branding'
New-Item -ItemType Directory -Path $branding -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'assets\ProfileBridge.ico') -Destination (Join-Path $branding 'ProfileWizard.ico') -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'assets\ProfileBridge.png') -Destination (Join-Path $branding 'ProfileWizard.png') -Force
if (!$AppOnly) {
$printerSource = Join-Path $PSScriptRoot 'tools\printer-library'
if (Test-Path -LiteralPath (Join-Path $printerSource 'catalog.json')) {
    $printerDestination = Join-Path $output 'printer-library'
    New-Item -ItemType Directory -Path $printerDestination -Force | Out-Null
    Get-ChildItem -LiteralPath $printerSource -Force | Copy-Item -Destination $printerDestination -Recurse -Force
}
$glaryPath = if ([IO.Path]::IsPathRooted($GlarySource)) { $GlarySource } else { Join-Path $PSScriptRoot $GlarySource }
if (!(Test-Path -LiteralPath (Join-Path $glaryPath 'Integrator_Portable.exe'))) { throw "Glary portable source is missing: $glaryPath" }
# Each tool gets its own plain folder under Tools\ beside the EXE: run it from there by hand, or update it by
# replacing that folder's files. Only the app's own helpers (engines) and logo go inside ProfileWizard.pwtools.
$glaryDestination = Join-Path $output 'Tools\Glary'
if ([IO.Path]::GetFullPath($glaryPath).TrimEnd('\') -ne [IO.Path]::GetFullPath($glaryDestination).TrimEnd('\')) {
    New-Item -ItemType Directory -Path $glaryDestination -Force | Out-Null
    Get-ChildItem -LiteralPath $glaryPath -Force | Copy-Item -Destination $glaryDestination -Recurse -Force
}

$wizSource = Join-Path $PSScriptRoot 'tools\wiztree'
if (Test-Path -LiteralPath (Join-Path $wizSource 'WizTree.exe')) {
    $wizDestination = Join-Path $output 'Tools\WizTree'
    New-Item -ItemType Directory -Path $wizDestination -Force | Out-Null
    Get-ChildItem -LiteralPath $wizSource -Force | Copy-Item -Destination $wizDestination -Recurse -Force
}
# Revo Uninstaller Free Portable: its license allows redistribution only as the original, unaltered ZIP,
# so the ZIP itself is carried and Profile Wizard expands it on first use.
$revoSource = Join-Path $PSScriptRoot 'tools\revo'
if (Test-Path -LiteralPath (Join-Path $revoSource 'RevoUninstaller_Portable.zip')) {
    $revoDestination = Join-Path $output 'Tools\Revo'
    New-Item -ItemType Directory -Path $revoDestination -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $revoSource 'RevoUninstaller_Portable.zip'),(Join-Path $revoSource 'revo-source.json') -Destination $revoDestination -Force
}
# Chris Titus WinUtil (MIT): shipped as the unchanged release script beside the EXE, because it must be
# a real file on disk to run with -File (running it from memory is what Defender flags as ClickFix).
$winUtilSource = Join-Path $PSScriptRoot 'tools\winutil'
if (Test-Path -LiteralPath (Join-Path $winUtilSource 'winutil.ps1')) {
    $winUtilDestination = Join-Path $output 'Tools\WinUtil'
    New-Item -ItemType Directory -Path $winUtilDestination -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $winUtilSource 'winutil.ps1'),(Join-Path $winUtilSource 'winutil-source.json'),(Join-Path $winUtilSource 'LICENSE.txt') -Destination $winUtilDestination -Force
}
}
Write-Host "Built $output\ProfileWizard.exe"
# Optional Authenticode signing with an organization (AD CS) code-signing certificate. Signs
# only ProfileWizard.exe, before packaging, and fails the build if the signature does not verify.
if ($Sign -or $SignThumbprint) {
    $signArguments = @{ Path = (Join-Path $output 'ProfileWizard.exe') }
    if ($SignThumbprint) { $signArguments.Thumbprint = $SignThumbprint }
    if ($TimestampServer) { $signArguments.TimestampServer = $TimestampServer }
    & (Join-Path $PSScriptRoot 'tools\Sign-ProfileWizard.ps1') @signArguments
}

if($Engine -ne 'zip'){
    $engineFolder=Join-Path $output 'engines'
    New-Item -ItemType Directory -Path $engineFolder -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'tools\codecs\managed') -Destination $engineFolder -Recurse -Force
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'tools\codecs\zstd\zstd-v1.6.0-win64\zstd.exe') -Destination $engineFolder -Force
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'tools\codecs\zstd-source.json') -Destination $engineFolder -Force
}
if($Engine -ne 'zip'){
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'tools\codecs\ZSTD-LICENSE') -Destination (Join-Path $output 'engines') -Force
    $sourceFolder=Join-Path $output 'engines\source'
    New-Item -ItemType Directory -Path $sourceFolder -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'tools\codecs\zstd-1.6.0.tar.gz') -Destination $sourceFolder -Force
}
