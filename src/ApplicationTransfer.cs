using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace ProfileWizard
{
    public sealed class InstalledApplication {public string Name,Version,Publisher,Scope;}
    public sealed class ApplicationShortcut {public string Name,Location,Target,Status;}
    public sealed class ReinstallPackage {public string Id,Source;}
    public sealed class ApplicationSnapshot
    {
        public int Schema=1;public string Computer,CreatedUtc;
        public List<InstalledApplication> Applications=new List<InstalledApplication>();
        public List<ApplicationShortcut> Shortcuts=new List<ApplicationShortcut>();
        public List<ReinstallPackage> Reinstall=new List<ReinstallPackage>();
        public List<string> Notes=new List<string>();
    }
    internal static class ApplicationTransfer
    {
        [ComImport,Guid("00021401-0000-0000-C000-000000000046")]class ShellLink {}
        [ComImport,Guid("000214F9-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]interface IShellLink {void GetPath([Out,MarshalAs(UnmanagedType.LPWStr)]StringBuilder path,int length,IntPtr data,uint flags);}
        static void ReadApplications(RegistryKey root,string path,string scope,ApplicationSnapshot result)
        {
            using(var key=root.OpenSubKey(path))if(key!=null)foreach(string name in key.GetSubKeyNames())try{using(var app=key.OpenSubKey(name)){
                if(app==null)continue;
                string title=Convert.ToString(app.GetValue("DisplayName"));int component;Int32.TryParse(Convert.ToString(app.GetValue("SystemComponent",0)),out component);if(String.IsNullOrWhiteSpace(title)||component==1)continue;
                result.Applications.Add(new InstalledApplication {Name=title,Version=Convert.ToString(app.GetValue("DisplayVersion")),Publisher=Convert.ToString(app.GetValue("Publisher")),Scope=scope});
            }}catch(Exception ex){if(!(ex is System.Security.SecurityException)&&!(ex is UnauthorizedAccessException))throw;result.Notes.Add("Some application registrations were inaccessible in "+scope+".");}
        }
        internal static ApplicationSnapshot Capture(IEnumerable<Profile> profiles)
        {
            var result=new ApplicationSnapshot {Computer=Environment.MachineName,CreatedUtc=DateTime.UtcNow.ToString("o")};
            foreach(var view in new[]{RegistryView.Registry64,RegistryView.Registry32})try{using(var machine=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,view))ReadApplications(machine,@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall","Machine / "+view,result);}catch(Exception ex){result.Notes.Add("Machine inventory unavailable: "+ex.Message);}
            foreach(var profile in profiles){
                try{using(var users=RegistryKey.OpenBaseKey(RegistryHive.Users,RegistryView.Default))using(var hive=users.OpenSubKey(profile.Sid??"")){if(hive!=null)ReadApplications(hive,@"Software\Microsoft\Windows\CurrentVersion\Uninstall",profile.Account,result);else result.Notes.Add("User application registry not loaded: "+profile.Account+". No hive was loaded.");}}catch(Exception ex){result.Notes.Add("User inventory unavailable: "+ex.Message);}
                CaptureShortcuts(Path.Combine(profile.Path,"Desktop"),result);
                CaptureShortcuts(Path.Combine(profile.Path,@"AppData\Roaming\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar"),result);
            }
            CaptureShortcuts(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),result);
            result.Applications=result.Applications.GroupBy(a=>Key(a.Name)+"|"+Key(a.Publisher)+"|"+a.Scope).Select(g=>g.First()).OrderBy(a=>a.Name).ToList();
            result.Notes.Add("Inventory is an installation list, not program binaries or license transfer. Store apps and unmatched software may require their own installer. Launches are not tested.");return result;
        }
        internal static string Key(string value){return Regex.Replace((value??"").Trim(),@"\s+"," ").ToUpperInvariant();}
        internal static string RegistrationStatus(InstalledApplication source,IEnumerable<InstalledApplication> destination)
        {return destination.Any(a=>Key(a.Name)==Key(source.Name)&&(String.IsNullOrWhiteSpace(source.Publisher)||Key(a.Publisher)==Key(source.Publisher)))?"Name/publisher registered; launch not tested":"Not listed as installed; review installer";}
        static void CaptureShortcuts(string folder,ApplicationSnapshot snapshot)
        {
            try{if(!Directory.Exists(folder))return;if((File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0){snapshot.Notes.Add("Shortcut folder is linked; not followed: "+folder);return;}foreach(string path in Directory.GetFiles(folder,"*.lnk").Take(1000)){
                var item=new ApplicationShortcut {Name=Path.GetFileName(path),Location=folder};object link=null;
                try{if((File.GetAttributes(path)&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0){item.Status="Cloud/link shortcut not opened";snapshot.Shortcuts.Add(item);continue;}
                    item.Target=ShortcutTarget(path);item.Status=TargetStatus(item.Target);
                }catch(Exception ex){item.Status="Could not read shortcut: "+ex.Message;}finally{if(link!=null)Marshal.FinalReleaseComObject(link);}snapshot.Shortcuts.Add(item);
            }}catch(Exception ex){snapshot.Notes.Add("Shortcut inspection unavailable: "+folder+" — "+ex.Message);}
        }
        internal static string TargetStatus(string target)
        {
            if(String.IsNullOrWhiteSpace(target))return "Shell/AppID shortcut; manual check";
            if(Regex.IsMatch(target,@"%(USERPROFILE|LOCALAPPDATA|APPDATA)%",RegexOptions.IgnoreCase))return "User-environment target; check while signed in";
            string path=Environment.ExpandEnvironmentVariables(target);if(!Path.IsPathRooted(path))return "Shell/AppID shortcut; manual check";if(path.StartsWith(@"\\",StringComparison.Ordinal))return "Network target not contacted";
            return File.Exists(path)||Directory.Exists(path)?"Target exists; launch not tested":"Target not found; install app or correct shortcut";
        }
        internal static string Serialize(ApplicationSnapshot snapshot){return new JavaScriptSerializer {MaxJsonLength=8*1024*1024}.Serialize(snapshot);}
        internal static ApplicationSnapshot Read(string path)
        {
            if(new FileInfo(path).Length>8*1024*1024)throw new IOException("Application list exceeds 8 MiB.");
            var value=new JavaScriptSerializer {MaxJsonLength=8*1024*1024}.Deserialize<ApplicationSnapshot>(File.ReadAllText(path));
            ValidateSnapshot(value);return value;
        }
        internal static void ValidateSnapshot(ApplicationSnapshot value)
        {
            if(value==null||value.Schema!=1||value.Applications==null||value.Shortcuts==null||value.Reinstall==null||value.Applications.Count>10000||value.Shortcuts.Count>10000||value.Reinstall.Count>10000||value.Applications.Any(a=>a==null||String.IsNullOrWhiteSpace(a.Name)||a.Name.Length>2048)||value.Shortcuts.Any(s=>s==null||(s.Target??"").Length>32768))throw new IOException("Unsupported application list.");
            if(value.Notes==null)value.Notes=new List<string>();foreach(var item in value.Reinstall)ValidatePackage(item);
        }
        internal static void ValidatePackage(ReinstallPackage item)
        {
            // '+' appears in real WinGet IDs (Notepad++.Notepad++, Microsoft.VCRedist.2015+.x64). IDs are always quoted.
            if(item==null||(item.Source!="winget"&&item.Source!="msstore")||!Regex.IsMatch(item.Id??"",@"\A[A-Za-z0-9][A-Za-z0-9._+-]{0,199}\z"))throw new IOException("Invalid reinstall package ID or source: "+(item==null?"(none)":item.Id));
        }
        internal static List<ReinstallPackage> ReadWinget(string path,List<string> skipped=null)
        {
            if(new FileInfo(path).Length>8*1024*1024)throw new IOException("WinGet list exceeds 8 MiB.");
            var root=new JavaScriptSerializer {MaxJsonLength=8*1024*1024}.Deserialize<Dictionary<string,object>>(File.ReadAllText(path));var result=new List<ReinstallPackage>();object sources;
            if(!root.TryGetValue("Sources",out sources))throw new IOException("This is not a WinGet export.");
            foreach(var entry in (System.Collections.IEnumerable)sources){var source=(Dictionary<string,object>)entry;var details=(Dictionary<string,object>)source["SourceDetails"];string name=Convert.ToString(details["Name"]),id=Convert.ToString(details["Identifier"]);
                if(!((name=="winget"&&id=="Microsoft.Winget.Source_8wekyb3d8bbwe")||(name=="msstore"&&id=="StoreEdgeFD")))throw new IOException("Only the standard WinGet and Microsoft Store sources are supported.");
                // One unusual ID skips only that package, never the whole plan.
                foreach(var package in (System.Collections.IEnumerable)source["Packages"]){var values=(Dictionary<string,object>)package;var item=new ReinstallPackage {Id=Convert.ToString(values["PackageIdentifier"]),Source=name};try{ValidatePackage(item);result.Add(item);}catch(IOException){if(skipped!=null)skipped.Add(item.Id);}}
            }return result.GroupBy(x=>x.Source+"|"+x.Id).Select(g=>g.First()).ToList();
        }
        internal static string Winget()
        {
            string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"WindowsApps");
            if(Directory.Exists(root))foreach(string folder in Directory.GetDirectories(root,"Microsoft.DesktopAppInstaller_*__8wekyb3d8bbwe").OrderByDescending(x=>x)){
                string file=Path.Combine(folder,"winget.exe");if(!File.Exists(file)||!DriverTrust.Signed(file))continue;
                try{var cert=new X509Certificate2(X509Certificate.CreateFromSignedFile(file));if(cert.Subject.IndexOf("O=Microsoft Corporation",StringComparison.OrdinalIgnoreCase)>=0)return file;}catch(System.Security.Cryptography.CryptographicException){}
            }throw new IOException("A Microsoft-signed WinGet executable was not found. Install/update Microsoft's App Installer, or use a verified vendor installer.");
        }
        // Interactive (default): installer prompts are shown. Unattended: silent install with WinGet accepting
        // the package and source agreements; chosen explicitly by the operator in the restore review.
        internal static ProcessStartInfo InstallCommand(string executable,ReinstallPackage package,bool machine,bool unattended=false)
        {
            ValidatePackage(package);string scope=machine&&package.Source=="winget"?" --scope machine":"";string id="install --id "+Migration.Quote(package.Id)+" --exact --source "+package.Source;
            if(unattended)return new ProcessStartInfo(executable,id+" --silent"+scope+" --accept-package-agreements --accept-source-agreements --disable-interactivity") {UseShellExecute=false,CreateNoWindow=true};
            return new ProcessStartInfo(executable,id+" --interactive"+scope) {UseShellExecute=true};
        }
        internal static string ShortcutTarget(string path)
        {
            object link=null;
            try{link=new ShellLink();((IPersistFile)link).Load(path,0);var target=new StringBuilder(32768);((IShellLink)link).GetPath(target,target.Capacity,IntPtr.Zero,4);return target.ToString();}
            finally{if(link!=null)Marshal.FinalReleaseComObject(link);}
        }
        internal static ProcessStartInfo InstallerCommand(string path)
        {
            path=Path.GetFullPath(path);string extension=Path.GetExtension(path).ToLowerInvariant();if((extension!=".exe"&&extension!=".msi")||!File.Exists(path)||!DriverTrust.Signed(path))throw new IOException("Choose a Windows-validated signed EXE or MSI installer from its official vendor.");
            return extension==".msi"?new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"msiexec.exe"),"/i "+Migration.Quote(path)) {UseShellExecute=true}:new ProcessStartInfo(path) {UseShellExecute=true};
        }
    }

    public sealed class ShortcutCheckResult {public int Working,Unchecked;public List<string> Missing=new List<string>();public List<string> Folders=new List<string>();}

    // After a restore, checks that every desktop and taskbar shortcut of the restored profile points at
    // a program that exists on this PC. User-relative targets are resolved against the restored profile.
    internal static class ShortcutCheck
    {
        internal static List<string> Folders(string profile)
        {
            var result=new List<string>{Path.Combine(profile,"Desktop")};
            try{foreach(string folder in Directory.GetDirectories(profile,"OneDrive*").OrderBy(x=>x,StringComparer.OrdinalIgnoreCase))result.Add(Path.Combine(folder,"Desktop"));}catch(IOException){}catch(UnauthorizedAccessException){}
            result.Add(Path.Combine(profile,@"AppData\Roaming\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar"));
            return result;
        }
        internal static string Resolve(string target,string profile)
        {
            if(String.IsNullOrWhiteSpace(target))return null;
            string value=Regex.Replace(target,"%(USERPROFILE|APPDATA|LOCALAPPDATA)%",m=>{string name=m.Groups[1].Value.ToUpperInvariant();return name=="USERPROFILE"?profile:Path.Combine(profile,name=="APPDATA"?@"AppData\Roaming":@"AppData\Local");},RegexOptions.IgnoreCase);
            return Environment.ExpandEnvironmentVariables(value);
        }
        internal static ShortcutCheckResult Check(string profile,Func<string,string> readTarget=null)
        {
            var result=new ShortcutCheckResult();profile=Path.GetFullPath(profile).TrimEnd('\\');
            foreach(string folder in Folders(profile)){
                if(!Directory.Exists(folder)||(File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)continue;result.Folders.Add(folder);
                foreach(string link in Directory.GetFiles(folder,"*.lnk").Take(1000)){
                    // Cloud placeholders (OneDrive) are not opened: reading them would download them.
                    if((File.GetAttributes(link)&(FileAttributes.ReparsePoint|FileAttributes.Offline|(FileAttributes)0x400000))!=0){result.Unchecked++;continue;}
                    string target;try{target=readTarget!=null?readTarget(link):ApplicationTransfer.ShortcutTarget(link);}catch(Exception){result.Unchecked++;continue;}
                    string path=Resolve(target,profile);
                    if(path==null||!Path.IsPathRooted(path)||path.StartsWith(@"\\",StringComparison.Ordinal)){result.Unchecked++;continue;}
                    if(File.Exists(path)||Directory.Exists(path))result.Working++;
                    else result.Missing.Add((link.StartsWith(profile+"\\",StringComparison.OrdinalIgnoreCase)?link.Substring(profile.Length+1):link)+" -> "+path);
                }
            }
            return result;
        }
        internal static string Summary(ShortcutCheckResult result)
        {
            return result.Working+" open a program that exists, "+result.Missing.Count+" point at a missing program, "+result.Unchecked+" not checkable (Store/shell, network or cloud placeholder)";
        }
        // Never fails the restore: the result is a report for the operator.
        internal static string Run(string account,string profile,Action<string> log)
        {
            try{
                var result=Check(profile);string summary=Summary(result);
                log((result.Missing.Count>0?"WARNING: SHORTCUT CHECK: ":"SHORTCUT CHECK: ")+account+": desktop and taskbar shortcuts: "+summary+".");
                foreach(string item in result.Missing)log("WARNING: SHORTCUT CHECK: "+account+": "+item+" (program not installed on this PC)");
                var text=new StringBuilder("Desktop and taskbar shortcuts for "+account+": "+summary+".");
                foreach(string item in result.Missing.Take(50))text.Append(Environment.NewLine+"  Missing: "+item);
                if(result.Missing.Count>50)text.Append(Environment.NewLine+"  ... "+(result.Missing.Count-50)+" more in the log.");
                if(result.Missing.Count>0)text.Append(Environment.NewLine+"Install these programs (Restore -> Applications, or the vendor installer) before the user needs them.");
                return text.ToString();
            }catch(Exception ex){log("WARNING: SHORTCUT CHECK: "+account+": the check could not run: "+ex.Message);return null;}
        }
    }
}
