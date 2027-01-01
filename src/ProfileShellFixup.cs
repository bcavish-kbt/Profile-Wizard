using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
namespace ProfileWizard {
 // The backup records file contents, sizes, hashes and times, not Hidden/System attributes, so
 // restored files arrive as ordinary files: every folder's desktop.ini showed on the desktop, and
 // the shell stopped applying folder customizations. This restores the attributes Windows itself
 // sets on profile files, which also covers backups made by earlier versions. It also removes the
 // old PC's icon and thumbnail caches: their entries point into the old PC's icon index and show
 // blank icons until Windows rebuilds them, which it does on its own when they are absent.
 internal static class ProfileShellFixup {
  const FileAttributes HiddenSystem=FileAttributes.Hidden|FileAttributes.System;
  static bool Is(string a,string b){return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
  // Attributes Windows gives this profile-relative file, or 0 for none.
  internal static FileAttributes Wanted(string relative){
   if(String.IsNullOrEmpty(relative))return 0;string value=relative.Trim('\\'),name=Path.GetFileName(value),folder=Path.GetDirectoryName(value)??"";
   if(Is(name,"desktop.ini")||Is(name,"Thumbs.db"))return HiddenSystem;
   if(folder.Length==0){
    if(Is(name,"ntuser.ini"))return HiddenSystem;
    if(name.StartsWith("NTUSER.",StringComparison.OrdinalIgnoreCase))return FileAttributes.Hidden;
   }
   if(Is(folder,@"AppData\Local\Microsoft\Windows")&&name.StartsWith("UsrClass.dat",StringComparison.OrdinalIgnoreCase))return FileAttributes.Hidden;
   return 0;
  }
  // The old PC's icon and thumbnail caches (profile-relative).
  internal static bool IsIconCache(string relative){
   if(String.IsNullOrEmpty(relative))return false;string value=relative.Trim('\\'),name=Path.GetFileName(value),folder=Path.GetDirectoryName(value)??"";
   if(Is(value,@"AppData\Local\IconCache.db"))return true;
   return Is(folder,@"AppData\Local\Microsoft\Windows\Explorer")&&name.EndsWith(".db",StringComparison.OrdinalIgnoreCase)&&(name.StartsWith("iconcache_",StringComparison.OrdinalIgnoreCase)||name.StartsWith("thumbcache_",StringComparison.OrdinalIgnoreCase));
  }
  // Never fails the restore.
  internal static void Apply(string root,IEnumerable<string> relativeFiles,Action<string> log){
   int marked=0,folders=0,caches=0,failed=0;string fullRoot=Path.GetFullPath(root).TrimEnd('\\');
   foreach(string relative in relativeFiles??new string[0]){
    try{
     string path=Migration.Fs(Path.Combine(fullRoot,relative.Trim('\\')));
     if(IsIconCache(relative)){if(File.Exists(path)){File.SetAttributes(path,FileAttributes.Normal);File.Delete(path);caches++;}continue;}
     var wanted=Wanted(relative);if(wanted==0||!File.Exists(path))continue;
     var current=File.GetAttributes(path);if((current&FileAttributes.ReparsePoint)!=0)continue;
     if((current&wanted)!=wanted){File.SetAttributes(path,current|wanted);marked++;}
     // The shell reads a folder's desktop.ini only when the folder is ReadOnly or System.
     if(Is(Path.GetFileName(relative),"desktop.ini")){
      string parent=Path.GetDirectoryName(path);
      if(parent!=null&&!Is(parent.TrimEnd('\\'),Migration.Fs(fullRoot).TrimEnd('\\'))){var info=new DirectoryInfo(parent);if((info.Attributes&FileAttributes.ReparsePoint)==0&&(info.Attributes&(FileAttributes.ReadOnly|FileAttributes.System))==0){info.Attributes|=FileAttributes.ReadOnly;folders++;}}
     }
    }catch(IOException){failed++;}catch(UnauthorizedAccessException){failed++;}catch(ArgumentException){failed++;}
   }
   // Anything left in the Explorer cache folder (backups that did not skip caches).
   try{string explorer=Migration.Fs(Path.Combine(fullRoot,@"AppData\Local\Microsoft\Windows\Explorer"));if(Directory.Exists(explorer))foreach(string file in Directory.GetFiles(explorer,"*.db")){if(!IsIconCache(@"AppData\Local\Microsoft\Windows\Explorer\"+Path.GetFileName(file)))continue;try{File.SetAttributes(file,FileAttributes.Normal);File.Delete(file);caches++;}catch(IOException){failed++;}catch(UnauthorizedAccessException){failed++;}}}catch(IOException){}catch(UnauthorizedAccessException){}
   try{string appData=Migration.Fs(Path.Combine(fullRoot,"AppData"));if(Directory.Exists(appData)){var info=new DirectoryInfo(appData);if((info.Attributes&(FileAttributes.Hidden|FileAttributes.ReparsePoint))==0){info.Attributes|=FileAttributes.Hidden;marked++;}}}catch(IOException){failed++;}catch(UnauthorizedAccessException){failed++;}
   log("Windows file attributes restored: "+marked+" hidden/system profile file(s) (desktop.ini, Thumbs.db, registry hives, AppData) hidden again, "+folders+" customized folder(s) marked so their desktop.ini applies; "+caches+" icon/thumbnail cache file(s) from the old PC removed (Windows rebuilds them at sign-in)"+(failed>0?"; "+failed+" item(s) could not be changed":"")+".");
  }
 }
}
