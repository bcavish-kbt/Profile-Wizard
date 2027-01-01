param([string]$Version = '0.36.0')
$ErrorActionPreference = 'Stop'
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class BuildResourceCheck {
 [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)] public static extern IntPtr LoadLibraryEx(string path, IntPtr h, uint flags);
 [DllImport("kernel32.dll")] public static extern bool FreeLibrary(IntPtr h);
 [DllImport("kernel32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindResource(IntPtr h, IntPtr name, IntPtr type);
 [DllImport("kernel32.dll")] public static extern uint SizeofResource(IntPtr h, IntPtr resource);
 [DllImport("kernel32.dll")] public static extern IntPtr LoadResource(IntPtr h, IntPtr resource);
 [DllImport("kernel32.dll")] public static extern IntPtr LockResource(IntPtr resource);
 public static byte[] Read(string path, int type) {
  IntPtr h=LoadLibraryEx(path,IntPtr.Zero,2); if(h==IntPtr.Zero)throw new Exception("Resource-only load failed.");
  try {IntPtr r=FindResource(h,new IntPtr(1),new IntPtr(type));if(r==IntPtr.Zero)return null;uint size=SizeofResource(h,r);byte[] data=new byte[size];Marshal.Copy(LockResource(LoadResource(h,r)),data,0,(int)size);return data;}finally{FreeLibrary(h);}
 }
}
'@
foreach ($variant in @('no-image','with-image')) {
    $root = Join-Path $PSScriptRoot "..\dist\v$Version-$variant"
    $path = [IO.Path]::GetFullPath((Join-Path $root 'ProfileWizard.exe'))
    $info = [Diagnostics.FileVersionInfo]::GetVersionInfo($path)
    if ($info.CompanyName -ne "The Killer Bee's" -or $info.Comments -notmatch 'Brennen Cavish' -or $info.Language -ne 'English (United States)' -or $info.FileVersion -ne "$Version.0") { throw "Incorrect EXE metadata: $variant" }
    $manifest = [BuildResourceCheck]::Read($path, 24)
    if (!$manifest -or [Text.Encoding]::UTF8.GetString($manifest) -notmatch 'requireAdministrator') { throw "Administrator manifest missing: $variant" }
    $icon = [BuildResourceCheck]::Read($path, 14)
    $stream = [IO.File]::OpenRead($path)
    try {
        $pe = [System.Reflection.PortableExecutable.PEReader]::new($stream)
        try {
            $metadata = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
            $names = @($metadata.ManifestResources | ForEach-Object { $metadata.GetString($metadata.GetManifestResource($_).Name) })
        } finally { $pe.Dispose() }
    } finally { $stream.Dispose() }
    $withImage = $variant -eq 'with-image'
    if (($null -ne $icon) -ne $withImage -or ($names -contains 'ProfileWizard.png') -ne $withImage -or ($names -contains 'ProfileWizard.ico') -ne $withImage) { throw "Image resources incorrect: $variant" }
    if ($withImage -and [BitConverter]::ToUInt16($icon,4) -ne 7) { throw 'Icon group is missing expected sizes.' }
    if (Test-Path -LiteralPath (Join-Path $root 'ProfileWizard.exe.config')) { throw "ProfileWizard.exe.config must not be built in $variant" }; foreach ($file in @('guportable\Integrator_Portable.exe','wiztree\WizTree64.exe')) { if (!(Test-Path -LiteralPath (Join-Path $root $file))) { throw "Missing $file in $variant" } }
    if (Test-Path -LiteralPath (Join-Path $root 'branding.json')) { throw 'Obsolete branding config included.' }
    Write-Host "PASS $variant — company, author, English-US properties, manifest, image resources, and portable tools."
}
