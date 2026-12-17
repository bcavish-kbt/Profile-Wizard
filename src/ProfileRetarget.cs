using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
namespace ProfileWizard {
 internal sealed class RetargetStats {public int Keys,Values,Acl,Renamed,Binary,Failed;public string LastError;}
 // Fresh profile restore into a different account (another SID, usually another folder), as Transwiz does.
 // The profile's files are restored as usual; then the two registry files of the profile (NTUSER.DAT and
 // UsrClass.dat) are opened and rewritten for the new account:
 //  - text values naming the old profile folder now name the new one (C:\Users\old → C:\Users\new);
 //  - the old account's SID in text values and key names becomes the new SID;
 //  - registry permissions granted to the old account are granted to the new one instead.
 // The user's Store apps are set up again at first sign-in (a one-time RunOnce entry). Saved passwords
 // that Windows encrypts to the old account (browsers, Credential Manager) cannot follow; the log says so.
 internal static class ProfileRetarget {
  internal static bool SamePath(string a,string b){return String.Equals(Path.GetFullPath(a).TrimEnd('\\'),Path.GetFullPath(b).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase);}
  internal static bool IsCrossAccount(string sourceSid,string targetSid){return !String.IsNullOrEmpty(targetSid)&&!String.Equals(sourceSid,targetSid,StringComparison.OrdinalIgnoreCase);}
  // Fresh profile restore: the same account at its original folder, or a different account (rewritten).
  internal static bool FreshAllowed(ProfileRecord record,Profile target){
   if(record==null||target==null)return false;
   return IsCrossAccount(record.Profile.Sid,target.Sid)||SamePath(record.Profile.Path,target.Path);
  }
  internal const string CredentialNote="Saved passwords that Windows encrypts to the old account (browser passwords, Credential Manager, some app sign-ins) can't be read by a different account; the user signs in to those again.";

  // ---- Text rewriting
  internal sealed class Rewriter {
   readonly Regex path,sid;readonly string newPath,newSid;
   internal Rewriter(string oldPath,string newPath,string oldSid,string newSid){
    oldPath=Path.GetFullPath(oldPath).TrimEnd('\\');this.newPath=Path.GetFullPath(newPath).TrimEnd('\\');this.newSid=newSid;
    var forms=new[]{oldPath,oldPath.Replace('\\','/'),oldPath.Replace("\\","\\\\")}.Distinct().Select(Regex.Escape);
    // Only a whole folder name: C:\Users\bob matches in C:\Users\bob\Desktop, never in C:\Users\bobby or C:\Users\bob.DOMAIN.
    path=new Regex("(?:"+String.Join("|",forms)+@")(?=$|[\\/""';,\s%\)\]\x00|])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    sid=String.Equals(oldSid,newSid,StringComparison.OrdinalIgnoreCase)?null:new Regex(Regex.Escape(oldSid)+"(?![0-9])",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
   }
   internal string Rewrite(string value){
    if(String.IsNullOrEmpty(value))return value;
    string result=path.Replace(value,m=>m.Value.Contains("\\\\")?newPath.Replace("\\","\\\\"):m.Value.Contains("/")?newPath.Replace('\\','/'):newPath);
    return sid==null?result:sid.Replace(result,newSid);
   }
   internal string RewriteSid(string value){return sid==null||String.IsNullOrEmpty(value)?value:sid.Replace(value,newSid);}
   internal bool InBinary(byte[] data){
    if(data==null||data.Length<8)return false;
    string unicode=Encoding.Unicode.GetString(data,0,data.Length&~1),ascii=Encoding.ASCII.GetString(data);
    return path.IsMatch(unicode)||path.IsMatch(ascii);
   }
  }

  // ---- Registry tree walk (used on the loaded hive; tests run it on an ordinary key)
  internal static void RewriteTree(RegistryKey key,Rewriter rewriter,SecurityIdentifier oldSid,SecurityIdentifier newSid,Func<RegistryKey,string,RegistryKey> open,Func<RegistryKey,string,string,bool> rename,RetargetStats stats,int depth=0){
   if(depth>512)return;
   try{
    var security=key.GetAccessControl(AccessControlSections.Access);bool changed=false;
    foreach(RegistryAccessRule rule in security.GetAccessRules(true,false,typeof(SecurityIdentifier))){
     if(!rule.IdentityReference.Equals(oldSid))continue;
     security.RemoveAccessRuleSpecific(rule);security.AddAccessRule(new RegistryAccessRule(newSid,rule.RegistryRights,rule.InheritanceFlags,rule.PropagationFlags,rule.AccessControlType));changed=true;
    }
    if(changed){key.SetAccessControl(security);stats.Acl++;}
   }catch(Exception error){stats.Failed++;stats.LastError="permissions: "+error.Message;}
   // The owner separately: changing it needs the restore privilege, and a refusal must not undo the permissions above.
   try{
    var owned=key.GetAccessControl(AccessControlSections.Owner);var owner=owned.GetOwner(typeof(SecurityIdentifier));
    if(owner!=null&&owner.Equals(oldSid)){owned.SetOwner(newSid);key.SetAccessControl(owned);}
   }catch(Exception error){stats.Failed++;stats.LastError="owner: "+error.Message;}
   string[] names;try{names=key.GetValueNames();}catch(Exception){stats.Failed++;names=new string[0];}
   foreach(string name in names){
    try{
     var kind=key.GetValueKind(name);
     if(kind==RegistryValueKind.String||kind==RegistryValueKind.ExpandString){string value=key.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string;string rewritten=rewriter.Rewrite(value);if(value!=null&&rewritten!=value){key.SetValue(name,rewritten,kind);stats.Values++;}}
     else if(kind==RegistryValueKind.MultiString){var value=key.GetValue(name) as string[];if(value!=null){var rewritten=value.Select(rewriter.Rewrite).ToArray();if(!value.SequenceEqual(rewritten)){key.SetValue(name,rewritten,kind);stats.Values++;}}}
     else if(kind==RegistryValueKind.Binary&&rewriter.InBinary(key.GetValue(name) as byte[]))stats.Binary++;
    }catch(Exception){stats.Failed++;}
   }
   string[] subkeys;try{subkeys=key.GetSubKeyNames();}catch(Exception){stats.Failed++;return;}
   foreach(string subkey in subkeys){
    string name=subkey,renamed=rewriter.RewriteSid(subkey);
    if(renamed!=subkey){try{if(rename(key,subkey,renamed)){name=renamed;stats.Renamed++;}else stats.Failed++;}catch(Exception){stats.Failed++;}}
    RegistryKey child=null;
    try{child=open(key,name);}catch(Exception){stats.Failed++;continue;}
    if(child==null){stats.Failed++;continue;}
    using(child)RewriteTree(child,rewriter,oldSid,newSid,open,rename,stats,depth+1);
    stats.Keys++;
   }
  }

  // ---- Store apps: a one-time script at the user's first sign-in sets up each Store app already on this PC.
  internal const string StoreScriptRelative=@"AppData\Local\ProfileWizard\register-store-apps.ps1";
  internal const string RunOnceName="ProfileWizardStoreApps";
  internal static string StoreScript(IEnumerable<string> families){
   var list=families.Where(f=>Regex.IsMatch(f??"",@"\A[A-Za-z0-9][A-Za-z0-9.\-]{1,49}_[a-z0-9]{13}\z",RegexOptions.IgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
   var text=new StringBuilder("# Written by Profile Wizard: sets up this user's Store apps that are already on this PC (runs once at first sign-in).\r\n");
   text.Append("$families = @(").Append(String.Join(",",list.Select(f=>"'"+f+"'"))).Append(")\r\n");
   text.Append("$log = Join-Path $env:LOCALAPPDATA 'ProfileWizard\\register-store-apps.log'\r\n");
   text.Append("foreach ($f in $families) {\r\n");
   text.Append("  if (Get-AppxPackage | Where-Object { $_.PackageFamilyName -eq $f }) { \"$f : already set up\" | Add-Content $log; continue }\r\n");
   text.Append("  try { Add-AppxPackage -RegisterByFamilyName -MainPackage $f -ErrorAction Stop; \"$f : set up\" | Add-Content $log }\r\n");
   text.Append("  catch { \"$f : not on this PC (reinstall it from the Microsoft Store) - $($_.Exception.Message)\" | Add-Content $log }\r\n");
   text.Append("}\r\n");
   return text.ToString();
  }
  // Run through -Command so the PC's script execution policy (which blocks .ps1 files) does not stop it.
  internal static string RunOnceCommand(){return "powershell.exe -NoProfile -NonInteractive -WindowStyle Hidden -Command \"& ([scriptblock]::Create([IO.File]::ReadAllText($env:LOCALAPPDATA+'\\ProfileWizard\\register-store-apps.ps1')))\"";}

  // ---- Loading the hive
  [DllImport("advapi32.dll",CharSet=CharSet.Unicode)]static extern int RegLoadKey(IntPtr key,string subKey,string file);
  [DllImport("advapi32.dll",CharSet=CharSet.Unicode)]static extern int RegUnLoadKey(IntPtr key,string subKey);
  [DllImport("advapi32.dll",CharSet=CharSet.Unicode)]static extern int RegOpenKeyEx(SafeRegistryHandle key,string subKey,int options,int access,out IntPtr result);
  [DllImport("advapi32.dll",CharSet=CharSet.Unicode)]static extern int RegRenameKey(SafeRegistryHandle key,string subKey,string newName);
  [DllImport("advapi32.dll",SetLastError=true)]static extern bool OpenProcessToken(IntPtr process,int access,out IntPtr token);
  [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool LookupPrivilegeValue(string system,string name,out long luid);
  [DllImport("advapi32.dll",SetLastError=true)]static extern bool AdjustTokenPrivileges(IntPtr token,bool disableAll,ref TokenPrivilege state,int length,IntPtr previous,IntPtr returned);
  [DllImport("kernel32.dll")]static extern IntPtr GetCurrentProcess();
  [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr handle);
  [StructLayout(LayoutKind.Sequential,Pack=4)]struct TokenPrivilege {public int Count;public long Luid;public int Attributes;}
  static readonly IntPtr Users=new IntPtr(unchecked((int)0x80000003));
  const int KeyAllAccess=0xF003F,OptionBackupRestore=0x4,OptionOpenLink=0x8;
  internal static void Enable(string privilege){
   IntPtr token;if(!OpenProcessToken(GetCurrentProcess(),0x28,out token))throw new IOException("Could not open this process's security token.");
   try{long luid;if(!LookupPrivilegeValue(null,privilege,out luid))throw new IOException("Unknown privilege "+privilege);var state=new TokenPrivilege {Count=1,Luid=luid,Attributes=2};
    if(!AdjustTokenPrivileges(token,false,ref state,0,IntPtr.Zero,IntPtr.Zero)||Marshal.GetLastWin32Error()!=0)throw new IOException("Windows did not grant "+privilege+". Run Profile Wizard as administrator.");}
   finally{CloseHandle(token);}
  }
  // Full access when the key's permissions allow it (registry permissions can then be rewritten); otherwise
  // backup/restore access, which still allows values to be rewritten. Link keys are opened, never followed.
  static RegistryKey Open(RegistryKey parent,string name){
   IntPtr handle;int code=RegOpenKeyEx(parent.Handle,name,OptionOpenLink,KeyAllAccess,out handle);
   if(code!=0)code=RegOpenKeyEx(parent.Handle,name,OptionOpenLink|OptionBackupRestore,KeyAllAccess,out handle);
   if(code!=0)throw new IOException("Registry key could not be opened (error "+code+"): "+name);
   return RegistryKey.FromHandle(new SafeRegistryHandle(handle,true));
  }
  static bool Rename(RegistryKey parent,string name,string newName){return RegRenameKey(parent.Handle,name,newName)==0;}

  // Rewrites the restored profile's registry for the new account. Throws if a registry file can't be opened:
  // Windows would otherwise sign the user in with a temporary profile.
  internal static void Apply(string root,string oldPath,string oldSid,string newSid,IEnumerable<string> storeFamilies,Action<string> log){
   root=Path.GetFullPath(root).TrimEnd('\\');
   log("CROSS-ACCOUNT: rewriting the restored registry for the new account: profile folder "+Path.GetFileName(oldPath)+" → "+Path.GetFileName(root)+"; account "+oldSid+" → "+newSid+".");
   var rewriter=new Rewriter(oldPath,root,oldSid,newSid);var oldIdentity=new SecurityIdentifier(oldSid);var newIdentity=new SecurityIdentifier(newSid);
   Enable("SeRestorePrivilege");Enable("SeBackupPrivilege");
   var families=(storeFamilies??new string[0]).ToList();
   foreach(var hive in new[]{new {Relative="NTUSER.DAT",User=true},new {Relative=@"AppData\Local\Microsoft\Windows\UsrClass.dat",User=false}}){
    string file=Path.Combine(root,hive.Relative);
    if(!File.Exists(file)){if(hive.User)throw new IOException("The restored profile has no NTUSER.DAT; Fresh profile restore into another account needs a full backup.");log("CROSS-ACCOUNT: "+hive.Relative+" not in the backup; Windows creates it at first sign-in.");continue;}
    string mount="ProfileWizard-"+Guid.NewGuid().ToString("N").Substring(0,12);
    int code=RegLoadKey(Users,mount,file);
    if(code!=0)throw new IOException("The restored registry file "+hive.Relative+" could not be opened for rewriting (error "+code+"). The original profile folder was kept for recovery.");
    var stats=new RetargetStats();
    try{
     using(var users=RegistryKey.OpenBaseKey(RegistryHive.Users,RegistryView.Default))using(var top=Open(users,mount)){
      RewriteTree(top,rewriter,oldIdentity,newIdentity,Open,Rename,stats);
      if(hive.User&&families.Count>0){
       using(var runOnce=top.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\RunOnce"))runOnce.SetValue(RunOnceName,RunOnceCommand(),RegistryValueKind.String);
       string script=Path.Combine(root,StoreScriptRelative);Directory.CreateDirectory(Path.GetDirectoryName(script));File.WriteAllText(script,StoreScript(families),new UTF8Encoding(false));
       log("CROSS-ACCOUNT: "+families.Count+" Store app(s) are set up for the new account at its first sign-in (those already on this PC); the result is written to AppData\\Local\\ProfileWizard\\register-store-apps.log in the profile.");
      }
     }
    }finally{
     GC.Collect();GC.WaitForPendingFinalizers();
     int unload=-1;for(int attempt=0;attempt<10&&unload!=0;attempt++){unload=RegUnLoadKey(Users,mount);if(unload!=0)System.Threading.Thread.Sleep(300);}
     if(unload!=0)log("WARNING: CROSS-ACCOUNT: "+hive.Relative+" stayed open after rewriting (error "+unload+"); restart this PC before the user signs in.");
    }
    log("CROSS-ACCOUNT: "+hive.Relative+": "+stats.Keys+" keys checked; "+stats.Values+" values pointed at the new folder/account; "+stats.Acl+" key permission(s) moved to the new account; "+stats.Renamed+" key(s) renamed"+(stats.Binary>0?"; "+stats.Binary+" binary value(s) still mention the old folder (Windows refreshes most of them)":"")+(stats.Failed>0?"; "+stats.Failed+" item(s) could not be changed (last: "+stats.LastError+")":"")+".");
   }
   try{
    int checkedLinks,failed;string last;int changed=RetargetShortcuts(root,rewriter,out checkedLinks,out failed,out last);
    log((failed>0?"WARNING: ":"")+"CROSS-ACCOUNT: shortcuts (desktop, taskbar, Start menu, Send to): "+checkedLinks+" checked; "+changed+" pointed at the new folder"+(failed>0?"; "+failed+" could not be changed (last: "+last+")":"")+".");
   }catch(Exception ex){log("WARNING: CROSS-ACCOUNT: shortcuts could not be checked: "+ex.Message);}
   log("CROSS-ACCOUNT: "+CredentialNote);
  }

  [ComImport,Guid("00021401-0000-0000-C000-000000000046")]class ShellLinkObject {}
  [ComImport,Guid("000214F9-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]interface IShellLinkW{
   void GetPath([Out,MarshalAs(UnmanagedType.LPWStr)]StringBuilder file,int max,IntPtr data,uint flags);
   void GetIDList(out IntPtr pidl);
   void SetIDList(IntPtr pidl);
   void GetDescription([Out,MarshalAs(UnmanagedType.LPWStr)]StringBuilder name,int max);
   void SetDescription([MarshalAs(UnmanagedType.LPWStr)]string name);
   void GetWorkingDirectory([Out,MarshalAs(UnmanagedType.LPWStr)]StringBuilder dir,int max);
   void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)]string dir);
   void GetArguments([Out,MarshalAs(UnmanagedType.LPWStr)]StringBuilder args,int max);
   void SetArguments([MarshalAs(UnmanagedType.LPWStr)]string args);
   void GetHotkey(out short key);
   void SetHotkey(short key);
   void GetShowCmd(out int cmd);
   void SetShowCmd(int cmd);
   void GetIconLocation([Out,MarshalAs(UnmanagedType.LPWStr)]StringBuilder path,int max,out int index);
   void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)]string path,int index);
   void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)]string path,uint reserved);
   void Resolve(IntPtr hwnd,uint flags);
   void SetPath([MarshalAs(UnmanagedType.LPWStr)]string file);
  }

  // Folders whose shortcuts the user sees: desktop (also OneDrive desktops), taskbar and Start pins, Start menu, Send to.
  internal static List<string> ShortcutFolders(string root){
   var result=new List<string>(ShortcutCheck.Folders(root).Where(f=>!f.EndsWith(@"\User Pinned\TaskBar",StringComparison.OrdinalIgnoreCase)));
   result.Add(Path.Combine(root,@"AppData\Roaming\Microsoft\Internet Explorer\Quick Launch"));
   result.Add(Path.Combine(root,@"AppData\Roaming\Microsoft\Windows\Start Menu"));
   result.Add(Path.Combine(root,@"AppData\Roaming\Microsoft\Windows\SendTo"));
   return result;
  }
  static IEnumerable<string> Links(string folder){
   var stack=new Stack<KeyValuePair<string,int>>();stack.Push(new KeyValuePair<string,int>(folder,0));
   while(stack.Count>0){
    var item=stack.Pop();string[] files,dirs;
    try{if(!Directory.Exists(item.Key)||(File.GetAttributes(item.Key)&FileAttributes.ReparsePoint)!=0)continue;files=Directory.GetFiles(item.Key,"*.lnk");dirs=item.Value<8?Directory.GetDirectories(item.Key):new string[0];}
    catch(IOException){continue;}catch(UnauthorizedAccessException){continue;}
    foreach(string file in files)yield return file;
    foreach(string dir in dirs)stack.Push(new KeyValuePair<string,int>(dir,item.Value+1));
   }
  }
  // Test support: writes and reads a shortcut's target, start-in folder, arguments and icon.
  internal static void WriteShortcut(string link,string target,string workDir,string args,string icon){
   object shell=new ShellLinkObject();
   try{var item=(IShellLinkW)shell;item.SetPath(target);item.SetWorkingDirectory(workDir);item.SetArguments(args);item.SetIconLocation(icon,0);((System.Runtime.InteropServices.ComTypes.IPersistFile)shell).Save(link,true);}
   finally{Marshal.FinalReleaseComObject(shell);}
  }
  internal static string[] ReadShortcut(string link){
   object shell=new ShellLinkObject();
   try{
    var item=(IShellLinkW)shell;((System.Runtime.InteropServices.ComTypes.IPersistFile)shell).Load(link,0);var result=new string[4];var buffer=new StringBuilder(32768);int index;
    item.GetPath(buffer,buffer.Capacity,IntPtr.Zero,4);result[0]=buffer.ToString();buffer.Length=0;item.GetWorkingDirectory(buffer,buffer.Capacity);result[1]=buffer.ToString();
    buffer.Length=0;item.GetArguments(buffer,buffer.Capacity);result[2]=buffer.ToString();buffer.Length=0;item.GetIconLocation(buffer,buffer.Capacity,out index);result[3]=buffer.ToString();return result;
   }finally{Marshal.FinalReleaseComObject(shell);}
  }
  // Rewrites shortcut target, start-in folder, arguments and icon that name the old profile folder.
  // Timestamps and attributes are kept; cloud placeholders are not opened (that would download them).
  internal static int RetargetShortcuts(string root,Rewriter rewriter,out int checkedLinks,out int failed,out string lastError){
   checkedLinks=0;failed=0;lastError=null;int changed=0;var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
   foreach(string folder in ShortcutFolders(root))foreach(string link in Links(folder)){
    if(!seen.Add(link)||checkedLinks>=5000)continue;
    FileAttributes attributes;try{attributes=File.GetAttributes(link);}catch(Exception){continue;}
    if((attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline|(FileAttributes)0x400000))!=0)continue;
    checkedLinks++;object shell=null;
    try{
     shell=new ShellLinkObject();var persist=(System.Runtime.InteropServices.ComTypes.IPersistFile)shell;var item=(IShellLinkW)shell;persist.Load(link,0);
     var buffer=new StringBuilder(32768);bool dirty=false;string before,after;int index;
     item.GetPath(buffer,buffer.Capacity,IntPtr.Zero,4);before=buffer.ToString();after=rewriter.Rewrite(before);if(before.Length>0&&after!=before){item.SetPath(after);dirty=true;}
     buffer.Length=0;item.GetWorkingDirectory(buffer,buffer.Capacity);before=buffer.ToString();after=rewriter.Rewrite(before);if(after!=before){item.SetWorkingDirectory(after);dirty=true;}
     buffer.Length=0;item.GetArguments(buffer,buffer.Capacity);before=buffer.ToString();after=rewriter.Rewrite(before);if(after!=before){item.SetArguments(after);dirty=true;}
     buffer.Length=0;item.GetIconLocation(buffer,buffer.Capacity,out index);before=buffer.ToString();after=rewriter.Rewrite(before);if(after!=before){item.SetIconLocation(after,index);dirty=true;}
     if(!dirty)continue;
     DateTime written=File.GetLastWriteTimeUtc(link),created=File.GetCreationTimeUtc(link);
     if((attributes&FileAttributes.ReadOnly)!=0)File.SetAttributes(link,attributes&~FileAttributes.ReadOnly);
     try{persist.Save(link,true);}finally{File.SetLastWriteTimeUtc(link,written);File.SetCreationTimeUtc(link,created);File.SetAttributes(link,attributes);}
     changed++;
    }catch(Exception ex){failed++;lastError=Path.GetFileName(link)+": "+ex.Message;}
    finally{if(shell!=null)Marshal.FinalReleaseComObject(shell);}
   }
   return changed;
  }
 }
}
