param([string]$Directory = 'dist/app-only')
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot "..\$Directory"))
if (Test-Path -LiteralPath (Join-Path $root 'ProfileWizard.exe.config')) { throw 'The release must not include ProfileWizard.exe.config.' }; foreach ($file in @('ProfileWizard.exe')) { if (!(Test-Path -LiteralPath (Join-Path $root $file))) { throw "Missing app artifact: $file" } }
foreach ($folder in @('guportable','wiztree','printer-library')) { if (Test-Path -LiteralPath (Join-Path $root $folder)) { throw "Vendor folder included: $folder" } }
if (@(Get-ChildItem -LiteralPath $root -File -Recurse | Where-Object { $_.Extension -eq '.exe' }).Count -ne 1) { throw 'App-only output contains extra executables.' }
$path = Join-Path $root 'ProfileWizard.exe'
$info = [Diagnostics.FileVersionInfo]::GetVersionInfo($path)
if ($info.CompanyName -ne "Killer Bee Technology" -or $info.ProductName -ne 'Profile Wizard' -or $info.Comments -notmatch 'Brennen Cavish' -or $info.Language -ne 'English (United States)') { throw 'Incorrect publisher metadata.' }
$stream = [IO.File]::OpenRead($path)
try {
    $pe = [System.Reflection.PortableExecutable.PEReader]::new($stream)
    try {
        $metadata = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
        if ($metadata.ManifestResources.Count -ne 0) { throw 'No-image candidate unexpectedly includes managed resources.' }
    } finally { $pe.Dispose() }
} finally { $stream.Dispose() }
Write-Host 'PASS app-only candidate: required files, metadata, no vendor executables, and no managed image resources.'
