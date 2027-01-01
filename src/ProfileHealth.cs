using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32;

namespace ProfileWizard
{
    // One thing wrong with a Windows profile, in plain words, and which fixes apply to it.
    internal sealed class ProfileProblem
    {
        public string Kind,Sid,Account,Path,TempPath,Detail;
        public bool CanRepair,CanReset,CanDelete;
        public override string ToString(){return Kind+"  ·  "+(Account??Path);}
    }

    // Finds and fixes broken profiles: an account that signs in to TEMP (its profile entry was renamed
    // "<SID>.bak"), a missing folder or NTUSER.DAT, NTUSER.DAT permissions that lock the user out, and
    // leftover folders (TEMP, TEMP.001, ...) that no Windows profile uses. Windows' own profile list hides
    // all of these, so they never show in the normal profile lists.
    internal static class ProfileHealth
    {
        internal const string ListPath=@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList";
        internal sealed class Entry {public string Key,Sid,Path;public bool Bak;public int State,RefCount;}
        static readonly string[] SystemFolders={"Public","Default","Default User","All Users"};

        internal static List<Entry> ReadEntries(RegistryKey list)
        {
            var result=new List<Entry>();
            foreach(string name in list.GetSubKeyNames()){
                if(!name.StartsWith("S-1-5-21-",StringComparison.OrdinalIgnoreCase)&&!name.StartsWith("S-1-12-",StringComparison.OrdinalIgnoreCase))continue;
                try{using(var key=list.OpenSubKey(name)){if(key==null)continue;
                    bool bak=name.EndsWith(".bak",StringComparison.OrdinalIgnoreCase);
                    result.Add(new Entry {Key=name,Sid=bak?name.Substring(0,name.Length-4):name,Bak=bak,Path=Environment.ExpandEnvironmentVariables(Convert.ToString(key.GetValue("ProfileImagePath",""))).TrimEnd('\\'),State=ToInt(key.GetValue("State")),RefCount=ToInt(key.GetValue("RefCount"))});}}
                catch(Exception){}
            }
            return result;
        }
        static int ToInt(object value){try{return value==null?0:Convert.ToInt32(value);}catch(Exception){return 0;}}
        internal static bool IsTempFolder(string path){string name=System.IO.Path.GetFileName((path??"").TrimEnd('\\'));return name.Equals("TEMP",StringComparison.OrdinalIgnoreCase)||name.StartsWith("TEMP.",StringComparison.OrdinalIgnoreCase);}

        // Pure check over what was read, so it can be tested without a broken PC.
        internal static List<ProfileProblem> Find(List<Entry> entries,IEnumerable<string> userFolders,Func<string,bool> folderExists,Func<string,bool> hiveExists,Func<string,string> account,Func<string,bool> hiveLocked=null)
        {
            var problems=new List<ProfileProblem>();
            foreach(var group in entries.GroupBy(e=>e.Sid,StringComparer.OrdinalIgnoreCase)){
                var real=group.FirstOrDefault(e=>!e.Bak);var bak=group.FirstOrDefault(e=>e.Bak);string name=account(group.Key);
                if(bak!=null){
                    problems.Add(new ProfileProblem {Sid=group.Key,Account=name,Path=bak.Path,TempPath=real==null?null:real.Path,CanRepair=true,CanReset=true,
                        Kind=real!=null&&IsTempFolder(real.Path)?"Signs in to a temporary (TEMP) profile":"Profile entry was renamed .bak",
                        Detail="Windows could not load this account's profile, so it renamed its entry to "+bak.Key+(real!=null?" and made a new one pointing at "+real.Path:"")+". The account's own files are still in "+bak.Path+"."});
                    continue;
                }
                if(real==null)continue;
                if(IsTempFolder(real.Path))problems.Add(new ProfileProblem {Sid=group.Key,Account=name,Path=real.Path,CanReset=true,Kind="Uses a temporary (TEMP) profile",Detail="This account's profile entry points at "+real.Path+". Its real profile folder is not linked any more."});
                else if(!folderExists(real.Path))problems.Add(new ProfileProblem {Sid=group.Key,Account=name,Path=real.Path,CanReset=true,Kind="Profile folder is missing",Detail=real.Path+" does not exist, so this account cannot load its profile."});
                else if(!hiveExists(real.Path))problems.Add(new ProfileProblem {Sid=group.Key,Account=name,Path=real.Path,CanReset=true,Kind="NTUSER.DAT is missing",Detail="The folder "+real.Path+" has no NTUSER.DAT (the account's settings file), so Windows cannot load it."});
                else if(hiveLocked!=null&&hiveLocked(real.Path))problems.Add(new ProfileProblem {Sid=group.Key,Account=name,Path=real.Path,CanRepair=true,CanReset=true,Kind="NTUSER.DAT permissions are broken",Detail="The account's settings file in "+real.Path+" does not give the account access, so Windows may sign it in to TEMP."});
            }
            var used=new HashSet<string>(entries.Select(e=>e.Path),StringComparer.OrdinalIgnoreCase);
            foreach(string folder in userFolders){
                string clean=folder.TrimEnd('\\'),leaf=System.IO.Path.GetFileName(clean);
                if(used.Contains(clean)||SystemFolders.Contains(leaf,StringComparer.OrdinalIgnoreCase)||Migration.IsRetainedName(leaf))continue;
                if(problems.Any(p=>String.Equals(p.TempPath,clean,StringComparison.OrdinalIgnoreCase)))continue;
                problems.Add(new ProfileProblem {Path=clean,CanDelete=true,Kind=IsTempFolder(clean)?"Leftover TEMP folder":"Folder with no Windows profile",Detail=IsTempFolder(clean)?"Windows made this temporary profile when a sign-in failed. No account uses it.":"No account uses this folder. It may be left over from a deleted or broken profile; check it before deleting."});
            }
            return problems;
        }

        internal static List<ProfileProblem> Scan(Action<string> log=null)
        {
            using(var list=Registry.LocalMachine.OpenSubKey(ListPath)){
                if(list==null)return new List<ProfileProblem>();
                string root=Environment.ExpandEnvironmentVariables(Convert.ToString(list.GetValue("ProfilesDirectory",@"%SystemDrive%\Users")));
                var folders=new List<string>();
                try{foreach(string dir in Directory.GetDirectories(root))try{if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)==0)folders.Add(dir);}catch(Exception){}}catch(Exception){}
                return Find(ReadEntries(list),folders,Directory.Exists,p=>File.Exists(System.IO.Path.Combine(p,"NTUSER.DAT")),sid=>{try{return Migration.InventoryAccount(sid,log);}catch(Exception){return sid;}},HiveLocked);
            }
        }
        // True when NTUSER.DAT gives its own account no access (a common cause of TEMP sign-ins).
        static bool HiveLocked(string profile)
        {
            try{
                var security=File.GetAccessControl(System.IO.Path.Combine(profile,"NTUSER.DAT"),AccessControlSections.Access|AccessControlSections.Owner);
                var owner=security.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
                var rules=security.GetAccessRules(true,true,typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToList();
                return !rules.Any(r=>r.AccessControlType==AccessControlType.Allow&&(r.FileSystemRights&FileSystemRights.ReadData)!=0&&r.IdentityReference is SecurityIdentifier&&((SecurityIdentifier)r.IdentityReference).IsAccountSid()&&!((SecurityIdentifier)r.IdentityReference).IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid))&&owner!=null;
            }catch(UnauthorizedAccessException){return true;}catch(Exception){return false;}
        }

        internal static bool SignedIn(string sid){try{using(var key=Registry.Users.OpenSubKey(sid))return key!=null;}catch(Exception){return true;}}
        static void RequireSignedOut(string sid){if(!String.IsNullOrEmpty(sid)&&SignedIn(sid))throw new IOException("This account is signed in. Sign it out (or restart the PC) and try again.");}

        // The standard fix for a TEMP sign-in: remove the TEMP entry, give the .bak entry its name back,
        // reset its counters and give the account access to its NTUSER.DAT again.
        internal static string Repair(RegistryKey list,string sid,Action<string> log,bool checkSignedIn=true)
        {
            if(checkSignedIn)RequireSignedOut(sid);
            string bakName=sid+".bak";bool hasBak=list.GetSubKeyNames().Contains(bakName,StringComparer.OrdinalIgnoreCase);string path;
            if(hasBak){
                if(list.GetSubKeyNames().Contains(sid,StringComparer.OrdinalIgnoreCase)){string temp;using(var t=list.OpenSubKey(sid))temp=t==null?"":Convert.ToString(t.GetValue("ProfileImagePath",""));list.DeleteSubKeyTree(sid);log("PROFILE FIX: removed the temporary profile entry for "+sid+" ("+temp+").");}
                using(var from=list.OpenSubKey(bakName))using(var to=list.CreateSubKey(sid))Copy(from,to);
                list.DeleteSubKeyTree(bakName);log("PROFILE FIX: renamed "+bakName+" back to "+sid+".");
            }
            using(var key=list.OpenSubKey(sid,true)){
                if(key==null)throw new IOException("This account has no profile entry to repair. Use Start a new profile instead.");
                key.SetValue("RefCount",0,RegistryValueKind.DWord);key.SetValue("State",0,RegistryValueKind.DWord);path=Environment.ExpandEnvironmentVariables(Convert.ToString(key.GetValue("ProfileImagePath","")));
            }
            log("PROFILE FIX: reset the sign-in counters for "+sid+".");
            string hive=System.IO.Path.Combine(path,"NTUSER.DAT");
            if(File.Exists(hive)){FixHiveAccess(hive,sid);log("PROFILE FIX: "+hive+" now belongs to the account again (account, SYSTEM and Administrators have full access).");}
            else log("WARNING: PROFILE FIX: "+hive+" is missing; the account will still get a TEMP profile. Use Start a new profile instead.");
            return path;
        }
        static void Copy(RegistryKey from,RegistryKey to)
        {
            foreach(string name in from.GetValueNames())to.SetValue(name,from.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames),from.GetValueKind(name));
            foreach(string child in from.GetSubKeyNames())using(var a=from.OpenSubKey(child))using(var b=to.CreateSubKey(child))Copy(a,b);
        }
        // Ownership changes need these as administrator; without them Windows still allows what the user may do.
        static void Privileges(){foreach(string name in new[]{"SeTakeOwnershipPrivilege","SeRestorePrivilege","SeBackupPrivilege"})try{ProfileRetarget.Enable(name);}catch(IOException){}}
        internal static void FixHiveAccess(string file,string sid)
        {
            Privileges();
            var user=new SecurityIdentifier(sid);var security=new FileSecurity();
            security.SetOwner(user);
            foreach(var who in new[]{user,new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null),new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid,null)})security.AddAccessRule(new FileSystemAccessRule(who,FileSystemRights.FullControl,AccessControlType.Allow));
            security.SetAccessRuleProtection(false,false);
            File.SetAccessControl(file,security);
        }

        // What had to be done by hand: move the broken folder aside (nothing is deleted) and remove the
        // account's profile entries, so its next sign-in builds a new profile. Files can then be restored
        // from a backup or copied from the moved folder.
        internal static string Reset(RegistryKey list,string sid,string path,Action<string> log,bool checkSignedIn=true)
        {
            if(checkSignedIn)RequireSignedOut(sid);
            string aside=null;
            if(!String.IsNullOrEmpty(path)&&Directory.Exists(path)&&!IsTempFolder(path)){
                aside=path.TrimEnd('\\')+".broken-"+DateTime.Now.ToString("yyyyMMdd-HHmm");
                try{Directory.Move(path,aside);}
                catch(UnauthorizedAccessException){TakeFolder(path);Directory.Move(path,aside);}
                log("PROFILE FIX: moved "+path+" to "+aside+". Nothing was deleted; copy files back from there or restore a backup.");
            }
            foreach(string name in new[]{sid,sid+".bak"})if(list.GetSubKeyNames().Contains(name,StringComparer.OrdinalIgnoreCase)){list.DeleteSubKeyTree(name);log("PROFILE FIX: removed the profile entry "+name+".");}
            try{using(var guids=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileGuid",true))if(guids!=null&&list.Name.StartsWith("HKEY_LOCAL_MACHINE",StringComparison.OrdinalIgnoreCase))foreach(string guid in guids.GetSubKeyNames()){string owner;using(var g=guids.OpenSubKey(guid))owner=g==null?null:Convert.ToString(g.GetValue("SidString"));if(String.Equals(owner,sid,StringComparison.OrdinalIgnoreCase)){guids.DeleteSubKeyTree(guid);log("PROFILE FIX: removed the matching profile GUID entry "+guid+".");}}}catch(Exception ex){log("NOTE: PROFILE FIX: the profile GUID entry could not be checked: "+ex.Message);}
            log("PROFILE FIX: the next sign-in of this account creates a new profile.");
            return aside;
        }
        // Gives Administrators ownership and full control of a folder root so it can be moved or deleted.
        internal static void TakeFolder(string path)
        {
            Privileges();
            var admins=new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid,null);var security=new DirectorySecurity();security.SetOwner(admins);Directory.SetAccessControl(path,security);
            security=Directory.GetAccessControl(path);security.AddAccessRule(new FileSystemAccessRule(admins,FileSystemRights.FullControl,InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));Directory.SetAccessControl(path,security);
        }

        // Deletes a leftover folder that no Windows profile uses (TEMP, TEMP.001, ...). Links inside are
        // removed as links and never followed; items that refuse are taken over by Administrators first.
        internal static string UsersRoot(){using(var list=Registry.LocalMachine.OpenSubKey(ListPath))return Environment.ExpandEnvironmentVariables(Convert.ToString(list==null?@"%SystemDrive%\Users":list.GetValue("ProfilesDirectory",@"%SystemDrive%\Users")));}
        internal static void DeleteLeftover(string path,Action<string> log)
        {
            List<string> paths;using(var list=Registry.LocalMachine.OpenSubKey(ListPath))paths=list==null?new List<string>():ReadEntries(list).Select(e=>e.Path).ToList();
            DeleteLeftover(UsersRoot(),path,paths,log);
        }
        internal static void DeleteLeftover(string usersRoot,string path,IEnumerable<string> profilePaths,Action<string> log)
        {
            string clean=System.IO.Path.GetFullPath(path).TrimEnd('\\');
            if(!String.Equals(System.IO.Path.GetDirectoryName(clean),System.IO.Path.GetFullPath(usersRoot).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))throw new IOException("Only folders directly inside "+usersRoot+" can be removed here.");
            if(profilePaths.Any(p=>String.Equals((p??"").TrimEnd('\\'),clean,StringComparison.OrdinalIgnoreCase)))throw new IOException(clean+" belongs to a Windows profile. Use Remove Profiles or Start a new profile instead.");
            if(SystemFolders.Contains(System.IO.Path.GetFileName(clean),StringComparer.OrdinalIgnoreCase))throw new IOException(clean+" is a Windows folder.");
            if((File.GetAttributes(clean)&FileAttributes.ReparsePoint)!=0){Directory.Delete(clean,false);log("PROFILE FIX: removed the link "+clean+".");return;}
            var folders=new List<string>();var stack=new Stack<string>();stack.Push(clean);int files=0;
            while(stack.Count>0){
                string dir=stack.Pop();folders.Add(dir);string[] entries;
                try{entries=Directory.GetFileSystemEntries(dir);}catch(UnauthorizedAccessException){TakeFolder(dir);entries=Directory.GetFileSystemEntries(dir);}
                foreach(string entry in entries){
                    var attributes=File.GetAttributes(entry);
                    if((attributes&FileAttributes.Directory)!=0&&(attributes&FileAttributes.ReparsePoint)==0){stack.Push(entry);continue;}
                    if((attributes&(FileAttributes.ReadOnly|FileAttributes.System|FileAttributes.Hidden))!=0)File.SetAttributes(entry,(attributes&FileAttributes.Directory)!=0?FileAttributes.Directory:FileAttributes.Normal);
                    if((attributes&FileAttributes.Directory)!=0)Directory.Delete(entry,false);else{try{File.Delete(entry);}catch(UnauthorizedAccessException){TakeFolder(dir);File.SetAttributes(entry,FileAttributes.Normal);File.Delete(entry);}files++;}
                }
            }
            for(int i=folders.Count-1;i>=0;i--){File.SetAttributes(folders[i],FileAttributes.Directory);Directory.Delete(folders[i],false);}
            log("PROFILE FIX: deleted the leftover folder "+clean+" ("+files+" file(s)).");
        }
    }
}
