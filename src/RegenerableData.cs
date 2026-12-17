using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
namespace ProfileWizard {
 // Full-profile backups can skip folders that applications rebuild on their own (temporary
 // files, browser/Electron caches, shader caches, crash dumps, package download caches). They
 // hold a large share of a profile's file count, and restore time on EDR-protected PCs scales
 // with file count. The backup remains a full profile backup (Fresh profile restore stays
 // available); each skipped folder is recorded in the manifest and recreated empty on restore.
 // Only exact, well-known cache locations are listed: never documents, settings, cookies,
 // history, passwords, extensions, mail, or offline files.
 internal static class RegenerableData {
  // Set by the backup page for each operation. Off by default for callers that do not opt in.
  internal static bool Enabled;
  const string Chromium=@"\User Data\*\";
  static readonly string[] Patterns=new[]{
   // Windows
   @"AppData\Local\Temp",
   @"AppData\Local\Microsoft\Windows\INetCache",
   @"AppData\Local\Microsoft\Windows\Explorer",          // thumbnail and icon caches
   @"AppData\Local\CrashDumps",
   @"AppData\Local\D3DSCache",
   @"AppData\Local\NVIDIA\DXCache",
   @"AppData\Local\NVIDIA\GLCache",
   @"AppData\Local\AMD\DxCache",
   @"AppData\Local\AMD\GLCache",
   @"AppData\Local\Intel\ShaderCache",
   // Chromium browsers: per-profile HTTP, code, GPU and service-worker caches only
   @"AppData\Local\Google\Chrome"+Chromium+"Cache",
   @"AppData\Local\Google\Chrome"+Chromium+"Code Cache",
   @"AppData\Local\Google\Chrome"+Chromium+"GPUCache",
   @"AppData\Local\Google\Chrome"+Chromium+@"Service Worker\CacheStorage",
   @"AppData\Local\Google\Chrome"+Chromium+@"Service Worker\ScriptCache",
   @"AppData\Local\Google\Chrome\User Data\ShaderCache",
   @"AppData\Local\Google\Chrome\User Data\GrShaderCache",
   @"AppData\Local\Microsoft\Edge"+Chromium+"Cache",
   @"AppData\Local\Microsoft\Edge"+Chromium+"Code Cache",
   @"AppData\Local\Microsoft\Edge"+Chromium+"GPUCache",
   @"AppData\Local\Microsoft\Edge"+Chromium+@"Service Worker\CacheStorage",
   @"AppData\Local\Microsoft\Edge"+Chromium+@"Service Worker\ScriptCache",
   @"AppData\Local\Microsoft\Edge\User Data\ShaderCache",
   @"AppData\Local\Microsoft\Edge\User Data\GrShaderCache",
   @"AppData\Local\BraveSoftware\Brave-Browser"+Chromium+"Cache",
   @"AppData\Local\BraveSoftware\Brave-Browser"+Chromium+"Code Cache",
   @"AppData\Local\BraveSoftware\Brave-Browser"+Chromium+"GPUCache",
   @"AppData\Local\BraveSoftware\Brave-Browser"+Chromium+@"Service Worker\CacheStorage",
   // Firefox keeps its disk cache under Local (profile data is under Roaming and is kept)
   @"AppData\Local\Mozilla\Firefox\Profiles\*\cache2",
   @"AppData\Local\Mozilla\Firefox\Profiles\*\startupCache",
   // Electron apps (caches only; settings and local storage are kept)
   @"AppData\Roaming\Microsoft\Teams\Cache",
   @"AppData\Roaming\Microsoft\Teams\Code Cache",
   @"AppData\Roaming\Microsoft\Teams\GPUCache",
   @"AppData\Roaming\Microsoft\Teams\Service Worker\CacheStorage",
   @"AppData\Roaming\Code\Cache",
   @"AppData\Roaming\Code\CachedData",
   @"AppData\Roaming\Code\Code Cache",
   @"AppData\Roaming\Code\GPUCache",
   @"AppData\Roaming\Slack\Cache",
   @"AppData\Roaming\Slack\Code Cache",
   @"AppData\Roaming\Slack\GPUCache",
   @"AppData\Roaming\Slack\Service Worker\CacheStorage",
   @"AppData\Roaming\discord\Cache",
   @"AppData\Roaming\discord\Code Cache",
   @"AppData\Roaming\discord\GPUCache",
   // Package-manager download caches (re-downloaded on demand)
   @"AppData\Local\npm-cache",
   @"AppData\Local\pip\cache",
   @"AppData\Local\Yarn\Cache",
   // Outlook's offline address book is downloaded again from Exchange.
   @"AppData\Local\Microsoft\Outlook\Offline Address Books",
  };
  // Individual cache files in a folder that also holds user data. Outlook OST/NST files are offline
  // copies of server mailboxes (Exchange/Microsoft 365, IMAP, Groups) that Outlook rebuilds after sign-in.
  // PST files (the user's own archives) sit in the same folder and are always kept.
  static readonly string[] FileFolders=new[]{@"AppData\Local\Microsoft\Outlook"};
  static readonly string[] FileExtensions=new[]{".ost",".nst"};
  internal static bool IsRegenerableFile(string relativeFile){
   if(String.IsNullOrEmpty(relativeFile))return false;
   string folder=Path.GetDirectoryName(relativeFile.Trim('\\'))??"",extension=Path.GetExtension(relativeFile);
   return FileFolders.Any(f=>String.Equals(f,folder,StringComparison.OrdinalIgnoreCase))&&FileExtensions.Any(e=>String.Equals(e,extension,StringComparison.OrdinalIgnoreCase));
  }
  static readonly string[][] Split=Patterns.Select(p=>p.Split('\\')).ToArray();
  internal static IEnumerable<string> List{get{return Patterns;}}
  // True when a profile-relative folder path is exactly one of the listed cache folders.
  internal static bool IsRegenerable(string relativeFolder){
   if(String.IsNullOrEmpty(relativeFolder))return false;
   var parts=relativeFolder.Trim('\\').Split('\\');
   foreach(var pattern in Split){
    if(pattern.Length!=parts.Length)continue;bool match=true;
    for(int i=0;i<parts.Length&&match;i++)match=pattern[i]=="*"?parts[i].Length>0:String.Equals(pattern[i],parts[i],StringComparison.OrdinalIgnoreCase);
    if(match)return true;
   }
   return false;
  }
 }
}
