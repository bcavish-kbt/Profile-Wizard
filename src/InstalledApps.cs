using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Reflection;
using System.Diagnostics;
using System.Threading;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using System.Security.Cryptography.X509Certificates;
namespace ProfileWizard {
 // Machine-wide programs (Program Files) taken straight from the old PC, so the new PC needs no internet:
 //  - a complete Windows Installer package Windows kept in C:\Windows\Installer is reinstalled offline;
 //  - anything else is copied: its folder, its HKLM registry keys (vendor key, uninstall entry, App Paths,
 //    COM classes), its services, machine PATH entries, all-users Start Menu/desktop shortcuts, its
 //    ProgramData folder, and its drivers (exported from the driver store).
 // Stored at the start of the archive under apps\msi\, programs\ and machine\drivers\.
 public sealed class CachedInstaller {public string Name,Version,ProductCode,Installer;}
 public sealed class RegistryExport {public string Kind,Key,File;}           // Kind: vendor, uninstall, apppath, class, service
 public sealed class CopiedService {public string Name,DisplayName,Binary;public int Start;}
 public sealed class CopiedApp {
  public string Name,Publisher,Version,UninstallKey,Folder,Stored;public int Files;public long Bytes;
  public List<RegistryExport> Registry=new List<RegistryExport>();
  public List<CopiedService> Services=new List<CopiedService>();
  public List<PortableFolder> Links=new List<PortableFolder>();   // Original = shortcut path, Folder = stored .lnk
  public List<PortableFolder> Data=new List<PortableFolder>();    // Original = ProgramData folder, Folder = stored folder
  public List<string> PathEntries=new List<string>();
 }
 public sealed class CarriedDriver {public string Provider,Inf,Folder;public List<string> Trusted;}   // Trusted: the old PC's trusted-publisher certificates for this driver's signer (.cer files in Folder)

 internal sealed class ArpEntry {
  public string Key,Name,Publisher,Version,Location,Icon,Uninstall;public bool Msi,Wow;
  public string UninstallPath{get{return @"HKEY_LOCAL_MACHINE\SOFTWARE\"+(Wow?@"WOW6432Node\":"")+@"Microsoft\Windows\CurrentVersion\Uninstall\"+Key;}}
 }
 internal sealed class AppDecision {public ArpEntry Entry;public string Action,Reason,Folder,Launcher;public bool SmallGame;}   // Action: msi, copy, covered, skip, driver

 internal static class InstalledApps {
  // No size limit: the whole program folder comes along (except a launcher's game library; see GameLibrary).
  // The file count only stops a runaway listing of a mis-registered folder.
  internal static long CopyMaxBytes=long.MaxValue;internal const int CopyMaxFiles=2000000;
  // Security and management agents are deployed and configured by IT; copying or reinstalling them without
  // their tenant configuration would leave a broken or unmanaged agent.
  static readonly Regex Managed=new Regex(@"Malwarebytes|ThreatDown|CrowdStrike|SentinelOne|Sophos|Symantec|Norton|McAfee|Trellix|Trend ?Micro|ESET|Kaspersky|Bitdefender|Webroot|Cylance|Carbon ?Black|Cisco (Secure|AnyConnect)|GlobalProtect|Zscaler|iboss|Lightspeed|GoGuardian|Securly|Tanium|Ivanti|ManageEngine|Configuration Manager|Intune|Kaseya|Ninja|Datto|ConnectWise|ScreenConnect|Absolute|LanSchool|Impero|NetSupport|Forti(Client|net)|Qualys|Rapid7|Tenable|Huntress|Arctic Wolf|Defender",RegexOptions.IgnoreCase);
  // Drivers and utilities for the old PC's own hardware; the new PC needs its own.
  static readonly Regex Hardware=new Regex(@"^(AMD|Advanced Micro Devices|Realtek|Intel|NVIDIA|Goodix|Synaptics|ELAN|Qualcomm|MediaTek|Broadcom|Conexant|Dolby|Waves|Cirrus|HP Inc|Hewlett|Dell|Lenovo|ASUS|Acer|MSI|Gigabyte|Micro-Star|Samsung Electronics|Thunderbolt)\b",RegexOptions.IgnoreCase);
  // Parts of Windows/Office that the new PC has or gets through Windows/Office itself (other Microsoft apps, like VS Code, are copied).
  static readonly Regex WindowsPart=new Regex(@"^(Microsoft (Edge|Copilot|Visual C\+\+|\.NET|ASP\.NET|Windows|Office|365|Teams|OneDrive|Silverlight|Update Health|GameInput|Search|Policy Platform)|Windows |Copilot\b|Teams\b|Office\b)|WebView2|Visual C\+\+ .*Redistributable",RegexOptions.IgnoreCase);
  static readonly HashSet<string> GenericNames=new HashSet<string>(StringComparer.OrdinalIgnoreCase){"Microsoft","Windows","Classes","Policies","Wow6432Node","Clients","RegisteredApplications","Program","Programs","Common","Common Files","Software","Inc","Corporation","The","Setup","Install","Installer","Tools","Apps","Application","Applications","Drivers","Driver","Default","System","Data","Shared","ODBC","Intel","Wow64","Package Cache","Packages"};

  // ---------- inventory ----------
  internal static List<ArpEntry> Inventory(){
   var list=new List<ArpEntry>();
   foreach(bool wow in new[]{false,true})try{using(var key=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\"+(wow?@"WOW6432Node\":"")+@"Microsoft\Windows\CurrentVersion\Uninstall"))if(key!=null)foreach(string name in key.GetSubKeyNames())try{using(var app=key.OpenSubKey(name)){
    if(app==null)continue;string display=Text(app,"DisplayName");if(display.Length==0)continue;
    if(Number(app,"SystemComponent")==1||Text(app,"ParentKeyName").Length>0||Regex.IsMatch(Text(app,"ReleaseType"),"Update|Hotfix|Security",RegexOptions.IgnoreCase))continue;
    list.Add(new ArpEntry{Key=name,Name=display,Publisher=Text(app,"Publisher"),Version=Text(app,"DisplayVersion"),Location=Text(app,"InstallLocation").Trim('"').Trim(),Icon=Text(app,"DisplayIcon"),Uninstall=Text(app,"UninstallString"),Msi=Number(app,"WindowsInstaller")==1,Wow=wow});
   }}catch(Exception){}}catch(Exception){}
   return list;
  }
  static string Text(RegistryKey key,string name){try{return Convert.ToString(key.GetValue(name))??"";}catch(Exception){return "";}}
  static int Number(RegistryKey key,string name){try{object v=key.GetValue(name);return v is int?(int)v:0;}catch(Exception){return 0;}}

  // The program folder: InstallLocation, else the folder of DisplayIcon / the uninstaller (when that is not an installer cache).
  internal static string FolderOf(ArpEntry entry,Func<string,bool> exists=null){
   exists=exists??Directory.Exists;
   var candidates=new List<string>{entry.Location};
   foreach(string command in new[]{entry.Icon,entry.Uninstall}){string exe=ExePath(command);if(exe!=null)candidates.Add(Path.GetDirectoryName(exe));}
   foreach(string raw in candidates){
    if(String.IsNullOrWhiteSpace(raw))continue;string folder;try{folder=Path.GetFullPath(Environment.ExpandEnvironmentVariables(raw.Trim().Trim('"'))).TrimEnd('\\');}catch(Exception){continue;}
    if(folder.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))folder=Path.GetDirectoryName(folder);
    // ...\Epson Scan 2\Setup, ...\Drive File Stream\134.0.1.0, ...\LibreOffice\program: the program folder is the parent.
    for(int up=0;up<2&&Regex.IsMatch(Path.GetFileName(folder)??"",@"\A(setup|uninst\w*|uninstall|installer|bin|bin64|program|core|drivers?|application|\d+(\.\d+)+)\z",RegexOptions.IgnoreCase);up++){string parent=Path.GetDirectoryName(folder);if(!UsableFolder(parent))break;folder=parent;}
    if(!UsableFolder(folder)||!exists(folder))continue;return folder;
   }
   return null;
  }
  internal static string ExePath(string command){
   if(String.IsNullOrWhiteSpace(command))return null;command=Environment.ExpandEnvironmentVariables(command.Trim());
   string path;if(command.StartsWith("\"")){int end=command.IndexOf('"',1);if(end<0)return null;path=command.Substring(1,end-1);}
   else{int exe=command.IndexOf(".exe",StringComparison.OrdinalIgnoreCase);if(exe<0)return null;path=command.Substring(0,exe+4);}
   path=path.Split(',')[0].Trim();
   if(!path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||!Path.IsPathRooted(path))return null;
   return path;
  }
  internal static bool UsableFolder(string folder){
   if(String.IsNullOrEmpty(folder)||!Path.IsPathRooted(folder)||folder.StartsWith(@"\\",StringComparison.Ordinal))return false;
   string probe=folder.TrimEnd('\\')+"\\";
   if(Path.GetPathRoot(folder).TrimEnd('\\')==folder.TrimEnd('\\'))return false;
   foreach(string blocked in new[]{Environment.GetFolderPath(Environment.SpecialFolder.Windows),Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"Package Cache"),Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))??""})
    if(blocked.Length>0&&probe.StartsWith(blocked.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase))return false;
   foreach(string root in ProgramRoots())if(String.Equals(root,folder.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))return false;
   foreach(string nameOnly in new[]{"InstallShield Installation Information","Common Files","WindowsApps","DIFX"})if(probe.IndexOf("\\"+nameOnly+"\\",StringComparison.OrdinalIgnoreCase)>=0)return false;
   return true;
  }
  internal static IEnumerable<string> ProgramRoots(){
   foreach(var f in new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86}){string p=Environment.GetFolderPath(f);if(!String.IsNullOrEmpty(p))yield return p.TrimEnd('\\');}
   string w6432=Environment.GetEnvironmentVariable("ProgramW6432");if(!String.IsNullOrEmpty(w6432))yield return w6432.TrimEnd('\\');
  }
  // Registry/ProgramData names this app's vendor uses: the folder right under Program Files, the publisher, its first word.
  internal static List<string> VendorNames(ArpEntry entry,string folder){
   var names=new List<string>();
   if(folder!=null)foreach(string root in ProgramRoots()){string prefix=root+"\\";if(folder.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)){names.Add(folder.Substring(prefix.Length).Split('\\')[0]);break;}}
   string publisher=Regex.Replace(entry.Publisher??"",@"[,.]?\s*\b(Inc|LLC|Ltd|Limited|GmbH|Corp|Corporation|Co|Company|S\.?A|AG|B\.?V|Pty|Electronics|Software|Technologies|Technology)\b\.?","",RegexOptions.IgnoreCase).Trim(' ',',','.');
   if(publisher.Length>0){names.Add(entry.Publisher.Trim());names.Add(publisher);names.Add(publisher.Split(' ')[0]);}
   return names.Where(n=>n.Length>=3&&!GenericNames.Contains(n)&&!n.StartsWith("Microsoft",StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
  }

  // ---------- complete cached Windows Installer packages ----------
  // True when the cached MSI still holds every file it installs (Windows strips embedded cabinets from some caches).
  internal static string CachedPackage(string productCode,out string reason){
   reason=null;
   try{
    var type=Type.GetTypeFromProgID("WindowsInstaller.Installer");if(type==null){reason="Windows Installer is unavailable";return null;}
    object installer=Activator.CreateInstance(type);
    string path;try{path=(string)type.InvokeMember("ProductInfo",BindingFlags.GetProperty,null,installer,new object[]{productCode,"LocalPackage"});}catch(Exception){reason="no cached package";return null;}
    if(String.IsNullOrEmpty(path)||!File.Exists(path)){reason="no cached package";return null;}
    object db=type.InvokeMember("OpenDatabase",BindingFlags.InvokeMethod,null,installer,new object[]{path,0});
    try{
     long fileBytes=0;var sequences=new List<int>();
     foreach(var row in Query(db,"SELECT `Sequence`,`FileSize` FROM `File`",new[]{"i","i"})){sequences.Add((int)row[0]);fileBytes+=(int)row[1];}
     var streams=new Dictionary<string,long>(StringComparer.Ordinal);long streamBytes=0;
     foreach(var row in Query(db,"SELECT `Name`,`Data` FROM `_Streams`",new[]{"s","n"})){streams[(string)row[0]]=(long)row[1];streamBytes+=(long)row[1];}
     if(sequences.Count==0){if(streamBytes<1024*1024){reason="cached package is empty";return null;}return path;}   // wrapper MSI: installer stored inside
     long cabBytes=0;int previous=0;
     foreach(var row in Query(db,"SELECT `LastSequence`,`Cabinet` FROM `Media`",new[]{"i","s"}).OrderBy(r=>(int)r[0])){
      int last=(int)row[0];string cab=(string)row[1];bool used=sequences.Any(s=>s>previous&&s<=last);previous=last;if(!used)continue;
      if(String.IsNullOrEmpty(cab)){reason="its files were installed from outside the package";return null;}
      if(!cab.StartsWith("#")){reason="its cabinet was a separate file";return null;}
      long size;if(!streams.TryGetValue(cab.Substring(1),out size)||size==0){reason="Windows removed the embedded files from its cached copy";return null;}
      cabBytes+=size;
     }
     if(sequences.Max()>previous){reason="some files are outside the package media";return null;}
     if(fileBytes>0&&cabBytes*20<fileBytes){reason="the cached copy is too small to hold its files";return null;}
     return path;
    }finally{Marshal(db);}
   }catch(Exception ex){reason="cached package unreadable ("+ex.Message+")";return null;}
  }
  static void Marshal(object com){try{if(com!=null)System.Runtime.InteropServices.Marshal.ReleaseComObject(com);}catch(Exception){}}
  static IEnumerable<object[]> Query(object db,string sql,string[] columns){
   var rows=new List<object[]>();object view=null;
   try{view=db.GetType().InvokeMember("OpenView",BindingFlags.InvokeMethod,null,db,new object[]{sql});}catch(Exception){return rows;}   // table absent
   try{
    view.GetType().InvokeMember("Execute",BindingFlags.InvokeMethod,null,view,null);
    object record;
    while((record=view.GetType().InvokeMember("Fetch",BindingFlags.InvokeMethod,null,view,null))!=null){
     var row=new object[columns.Length];
     for(int i=0;i<columns.Length;i++){
      if(columns[i]=="i")row[i]=(int)record.GetType().InvokeMember("IntegerData",BindingFlags.GetProperty,null,record,new object[]{i+1});
      else if(columns[i]=="n")row[i]=Convert.ToInt64(record.GetType().InvokeMember("DataSize",BindingFlags.GetProperty,null,record,new object[]{i+1}));
      else row[i]=(string)record.GetType().InvokeMember("StringData",BindingFlags.GetProperty,null,record,new object[]{i+1});
      if(columns[i]=="i"&&(int)row[i]==int.MinValue)row[i]=0;   // MSI null integer
     }
     rows.Add(row);Marshal(record);
    }
    view.GetType().InvokeMember("Close",BindingFlags.InvokeMethod,null,view,null);
   }finally{Marshal(view);}
   return rows;
  }

  // ---------- plan ----------
  // covered(entry) is true when a bundled WinGet installer already reinstalls this app.
  // sizeOf(folder): a launcher game's size, or -1 when it is over the small-game limit (null: every game counts as large).
  internal static List<AppDecision> Plan(IEnumerable<ArpEntry> entries,Func<ArpEntry,bool> covered,Func<string,string> cachedPackage,Func<ArpEntry,string> folderOf,Func<string,long> sizeOf=null){
   var decisions=new List<AppDecision>();
   foreach(var entry in entries.OrderBy(e=>e.Name,StringComparer.OrdinalIgnoreCase)){
    var d=new AppDecision{Entry=entry};decisions.Add(d);string who=entry.Name+" "+entry.Publisher;
    if(entry.Name.StartsWith("Windows Driver Package",StringComparison.OrdinalIgnoreCase)){d.Action="driver";d.Reason="driver package (exported from the driver store)";continue;}
    string launcher=GameLaunchers.GameOf(entry);if(launcher!=null){Game(d,launcher,folderOf(entry),sizeOf);continue;}
    if(Managed.IsMatch(who)){d.Action="skip";d.Reason="security/management agent; deploy it with your management tools";continue;}
    if(Hardware.IsMatch(entry.Publisher??"")||Hardware.IsMatch(entry.Name)){d.Action="skip";d.Reason="hardware-specific software for the old PC; the new PC uses its own";continue;}
    bool bundled=covered(entry);
    if(!bundled&&entry.Msi&&Regex.IsMatch(entry.Key,@"\A\{[0-9A-Fa-f-]{36}\}\z")){string why=cachedPackage(entry.Key);if(why==null){d.Action="msi";d.Reason="complete installer package from this PC";continue;}d.Reason="MSI not reusable: "+why;}
    if(WindowsPart.IsMatch(entry.Name)){d.Action="skip";d.Reason=(d.Reason!=null?d.Reason+"; ":"")+"Microsoft component (comes with Windows, Office or WinGet)";continue;}
    string folder=folderOf(entry);
    string library=GameLaunchers.LibraryOf(folder);if(library!=null){Game(d,library,folder,sizeOf);continue;}
    if(folder==null){if(bundled){d.Action="covered";d.Reason="its installer is bundled (no program folder to copy)";continue;}d.Action="skip";d.Reason=(d.Reason!=null?d.Reason+"; ":"")+"no program folder recorded";continue;}
    // Even with a bundled installer the folder is copied: the installer runs first and the copy then adds
    // what it did not create (plug-ins, skins, local settings kept beside the program).
    d.Action="copy";d.Folder=folder;if(bundled)d.Reason="installer bundled too";
   }
   // A folder inside another app's folder belongs to that app (copied with it, or not at all).
   var folders=decisions.Where(x=>x.Folder!=null).ToList();
   var all=entries.Select(e=>new{Entry=e,Folder=folderOf(e)}).Where(x=>x.Folder!=null).ToList();
   foreach(var d in folders){
    if(d.SmallGame)continue;   // its launcher's copy leaves the game library out, so a kept small game is copied on its own
    var parent=all.Where(x=>x.Entry!=d.Entry&&x.Folder.Length<d.Folder.Length&&(d.Folder+"\\").StartsWith(x.Folder+"\\",StringComparison.OrdinalIgnoreCase)).OrderBy(x=>x.Folder.Length).FirstOrDefault();
    if(parent==null)continue;var parentDecision=decisions.First(x=>x.Entry==parent.Entry);
    if(InGameLibrary(parent.Folder,d.Folder)){d.Action="skip";d.Reason="a "+parent.Entry.Name+" game; install it from "+parent.Entry.Name+" on the new PC";d.Folder=null;continue;}
    d.Action=parentDecision.Action=="copy"?"merged":"skip";d.Reason=parentDecision.Action=="copy"?"inside "+parent.Entry.Name+"'s folder (copied with it)":"part of "+parent.Entry.Name+" (not copied separately)";d.Folder=null;
   }
   // Two entries for the same folder: copy it once.
   foreach(var group in decisions.Where(x=>x.Action=="copy").GroupBy(x=>x.Folder,StringComparer.OrdinalIgnoreCase))foreach(var extra in group.Skip(1)){extra.Action="merged";extra.Reason="same folder as "+group.First().Entry.Name;extra.Folder=null;}
   return decisions;
  }
  // Game libraries a launcher keeps (Steam's steamapps, Ubisoft's and GOG Galaxy's games folders) are not copied:
  // the launcher comes along, its games are installed again from it. See GameLaunchers.
  internal static bool GameLibrary(string directory){return GameLaunchers.IsLibrary(directory);}
  internal static bool InGameLibrary(string appFolder,string path){
   if(path.Length<=appFolder.Length)return false;
   string current=appFolder.TrimEnd('\\');
   foreach(string part in path.Substring(appFolder.Length).Trim('\\').Split('\\')){current=current+"\\"+part;if(GameLaunchers.IsLibrary(current))return true;}
   return false;
  }
  static string GameReason(string launcher){return "a "+launcher+" game; install it from "+launcher+" on the new PC";}
  // Launcher games under the small-game limit (Wallpaper Engine and similar) are copied; larger ones are installed again.
  static void Game(AppDecision d,string launcher,string folder,Func<string,long> sizeOf){
   d.Launcher=launcher;long size=folder!=null&&sizeOf!=null?sizeOf(folder):-1;
   if(size<0){d.Action="skip";d.Reason=GameReason(launcher);d.Folder=null;return;}
   d.Action="copy";d.Folder=folder;d.SmallGame=true;d.Reason="a small "+launcher+" game ("+GameLaunchers.Size(size)+"), copied; if "+launcher+" shows it as not installed, choose Install and it finds the copied files";
  }
  internal static bool CoveredByName(ArpEntry entry,IEnumerable<string> packageNames,IEnumerable<string> productCodes){
   if(productCodes.Any(c=>String.Equals(c,entry.Key,StringComparison.OrdinalIgnoreCase)))return true;
   string name=Normalize(entry.Name);
   return packageNames.Select(Normalize).Any(p=>p.Length>=3&&name.StartsWith(p,StringComparison.Ordinal));
  }
  static string Normalize(string text){return Regex.Replace((text??"").ToLowerInvariant(),"[^a-z0-9+]","");}

  // ---------- capture (old PC) ----------
  internal sealed class Machine {
   // Built once per backup: COM classes, type libraries, App Paths, services and machine PATH.
   internal readonly List<KeyValuePair<string,string>> Classes=new List<KeyValuePair<string,string>>();   // key path -> server/library file
   internal readonly List<KeyValuePair<string,string>> AppPaths=new List<KeyValuePair<string,string>>();
   internal readonly List<KeyValuePair<string,RegistryKey>> Services=new List<KeyValuePair<string,RegistryKey>>();
   internal readonly List<string> Path=new List<string>();
   internal readonly List<KeyValuePair<string,string>> Links=new List<KeyValuePair<string,string>>();    // shortcut -> target
   internal readonly HashSet<string> Exported=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
   internal static Machine Read(Func<string,string> shortcutTarget){
    var m=new Machine();
    foreach(string classes in new[]{@"SOFTWARE\Classes",@"SOFTWARE\WOW6432Node\Classes"}){
     ReadServers(m,classes,"CLSID",new[]{"InprocServer32","LocalServer32"});
     try{using(var lib=Registry.LocalMachine.OpenSubKey(classes+@"\TypeLib"))if(lib!=null)foreach(string id in lib.GetSubKeyNames())try{using(var guid=lib.OpenSubKey(id))foreach(string version in guid.GetSubKeyNames())using(var v=guid.OpenSubKey(version))foreach(string lcid in v.GetSubKeyNames())foreach(string platform in new[]{"win32","win64"})using(var p=v.OpenSubKey(lcid+"\\"+platform))if(p!=null)m.Classes.Add(new KeyValuePair<string,string>(@"HKEY_LOCAL_MACHINE\"+classes+@"\TypeLib\"+id,Convert.ToString(p.GetValue(""))));}catch(Exception){}}catch(Exception){}
    }
    foreach(string view in new[]{"",@"WOW6432Node\"})try{using(var paths=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\"+view+@"Microsoft\Windows\CurrentVersion\App Paths"))if(paths!=null)foreach(string exe in paths.GetSubKeyNames())try{using(var k=paths.OpenSubKey(exe))m.AppPaths.Add(new KeyValuePair<string,string>(@"HKEY_LOCAL_MACHINE\SOFTWARE\"+view+@"Microsoft\Windows\CurrentVersion\App Paths\"+exe,Convert.ToString(k.GetValue(""))));}catch(Exception){}}catch(Exception){}
    try{using(var services=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services"))foreach(string name in services.GetSubKeyNames())try{var k=services.OpenSubKey(name);if(k!=null)m.Services.Add(new KeyValuePair<string,RegistryKey>(name,k));}catch(Exception){}}catch(Exception){}
    try{using(var env=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Environment"))m.Path.AddRange(Convert.ToString(env.GetValue("Path","",RegistryValueOptions.DoNotExpandEnvironmentNames)).Split(';').Where(p=>p.Trim().Length>0));}catch(Exception){}
    foreach(string folder in new[]{Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)})
     if(!String.IsNullOrEmpty(folder)&&Directory.Exists(folder))try{foreach(string link in Directory.GetFiles(folder,"*.lnk",SearchOption.AllDirectories))try{string target=shortcutTarget(link);if(!String.IsNullOrEmpty(target))m.Links.Add(new KeyValuePair<string,string>(link,target));}catch(Exception){}}catch(Exception){}
    return m;
   }
   static void ReadServers(Machine m,string classes,string kind,string[] servers){
    try{using(var root=Registry.LocalMachine.OpenSubKey(classes+"\\"+kind))if(root!=null)foreach(string id in root.GetSubKeyNames())try{using(var k=root.OpenSubKey(id))foreach(string server in servers)using(var s=k.OpenSubKey(server))if(s!=null){m.Classes.Add(new KeyValuePair<string,string>(@"HKEY_LOCAL_MACHINE\"+classes+"\\"+kind+"\\"+id,Convert.ToString(s.GetValue(""))));}}catch(Exception){}}catch(Exception){}
   }
   internal void Dispose(){foreach(var s in Services)try{s.Value.Close();}catch(Exception){}}
  }
  internal static bool Under(string path,string folder){
   if(String.IsNullOrWhiteSpace(path))return false;
   string exe=ExePath(path)??path.Trim().Trim('"');
   try{exe=System.IO.Path.GetFullPath(Environment.ExpandEnvironmentVariables(exe));}catch(Exception){return false;}
   return (exe+"\\").StartsWith(folder.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase);
  }
  static readonly Regex GuidKey=new Regex(@"\\\{[0-9A-Fa-f-]{36}\}\z");
  // Fills the copy record and returns (stored path, source file) pairs. Registry exports are written to temp.
  internal static List<KeyValuePair<string,string>> Capture(CopiedApp app,ArpEntry entry,Machine machine,string temp,Action<string> log,out string skipped){
   skipped=null;var files=new List<KeyValuePair<string,string>>();
   long bytes;
   // Listed only (no per-file open, which is slow under endpoint protection); see MachineItems.ListFiles.
   var list=MachineItems.ListFiles(app.Folder,CopyMaxFiles,delegate(string folder){if(!GameLibrary(folder))return false;log("APP COPY: "+entry.Name+": its game library ("+folder.Substring(app.Folder.Length).TrimStart('\\')+") is not copied; install the games from "+entry.Name+" on the new PC.");return true;},out bytes);
   if(list==null||bytes>CopyMaxBytes){skipped=list==null?"more than "+CopyMaxFiles.ToString("N0")+" files; the install location looks wrong":"larger than "+(CopyMaxBytes>>30)+" GiB";return files;}
   app.Files=list.Count;app.Bytes=bytes;
   foreach(string file in list)files.Add(new KeyValuePair<string,string>(app.Stored+"\\files\\"+file.Substring(app.Folder.Length).TrimStart('\\'),file));
   if(list.Any(f=>f.EndsWith(".sys",StringComparison.OrdinalIgnoreCase)))log("NOTE: APP COPY: "+entry.Name+": includes a kernel driver (.sys). Its files are copied, but if it does not work on the new PC, run its own installer once.");
   int regIndex=0;string regFolder=Path.Combine(temp,app.Stored,"reg");Directory.CreateDirectory(regFolder);
   Action<string,string> export=delegate(string kind,string key){
    if(!machine.Exported.Add(key))return;
    string stored=app.Stored+"\\reg\\"+(++regIndex).ToString("D3")+".reg",target=Path.Combine(temp,stored);string output;
    // Written in-process (RegFile); reg.exe only if that fails, e.g. a key this account can't read.
    int code;try{RegFile.Export(key,target);code=0;}catch(Exception){code=MachineItems.RunHidden(Path.Combine(Environment.SystemDirectory,"reg.exe"),"export "+Migration.Quote(key)+" "+Migration.Quote(target)+" /y /reg:64",60000,out output);}
    if(code==0&&File.Exists(target)){app.Registry.Add(new RegistryExport{Kind=kind,Key=key,File=stored});files.Add(new KeyValuePair<string,string>(stored,target));}
   };
   export("uninstall",entry.UninstallPath);
   foreach(string name in VendorNames(entry,app.Folder))foreach(string view in new[]{"",@"WOW6432Node\"})
    using(var k=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\"+view+name))if(k!=null&&VendorKeyName(name))export("vendor",@"HKEY_LOCAL_MACHINE\SOFTWARE\"+view+k.Name.Substring(k.Name.LastIndexOf('\\')+1));
   foreach(var pair in machine.AppPaths)if(Under(pair.Value,app.Folder))export("apppath",pair.Key);
   foreach(var pair in machine.Classes)if(Under(pair.Value,app.Folder))export("class",pair.Key);
   foreach(var pair in machine.Services){
    var key=pair.Value;int type=Number(key,"Type");string image=Convert.ToString(key.GetValue("ImagePath","",RegistryValueOptions.DoNotExpandEnvironmentNames));string account=Text(key,"ObjectName");
    if((type&0x30)==0||!Under(image,app.Folder))continue;
    if(account.Length>0&&!Regex.IsMatch(account,@"\A(LocalSystem|NT AUTHORITY\\(LocalService|NetworkService|Local Service|Network Service))\z",RegexOptions.IgnoreCase)){log("WARNING: APP COPY: "+entry.Name+": service "+pair.Key+" runs as "+account+" and is not copied; recreate it with its account.");continue;}
    if(!ServiceName(pair.Key))continue;
    app.Services.Add(new CopiedService{Name=pair.Key,DisplayName=Text(key,"DisplayName"),Binary=image,Start=Number(key,"Start")});
    export("service",@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\"+pair.Key);
   }
   foreach(string entryPath in machine.Path)if(Under(entryPath,app.Folder))app.PathEntries.Add(entryPath.Trim());
   int linkIndex=0;foreach(var pair in machine.Links)if(Under(pair.Value,app.Folder)){string stored=app.Stored+"\\links\\"+(++linkIndex).ToString("D3")+".lnk";app.Links.Add(new PortableFolder{Original=pair.Key,Folder=stored});files.Add(new KeyValuePair<string,string>(stored,pair.Key));}
   string programData=Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);int dataIndex=0;
   foreach(string name in VendorNames(entry,app.Folder)){
    string folder=Path.Combine(programData,name);if(!Directory.Exists(folder)||!UsableData(folder))continue;
    try{long dataBytes;var dataFiles=MachineItems.PortableFiles(folder,out dataBytes);if(dataFiles==null){log("APP COPY: "+entry.Name+": "+folder+" not copied (too large).");continue;}
     string stored=app.Stored+"\\data\\"+(++dataIndex).ToString("D3");app.Data.Add(new PortableFolder{Original=folder,Folder=stored,Files=dataFiles.Count,Bytes=dataBytes});
     foreach(string file in dataFiles)files.Add(new KeyValuePair<string,string>(stored+"\\"+file.Substring(folder.Length).TrimStart('\\'),file));}
    catch(Exception ex){log("WARNING: APP COPY: "+entry.Name+": "+folder+": "+ex.Message);}
   }
   return files;
  }
  internal static bool VendorKeyName(string name){return Regex.IsMatch(name??"",@"\A[A-Za-z0-9][A-Za-z0-9 ._+&()-]{1,80}\z")&&!GenericNames.Contains(name)&&!name.StartsWith("Microsoft",StringComparison.OrdinalIgnoreCase);}
  internal static bool ServiceName(string name){return Regex.IsMatch(name??"",@"\A[A-Za-z0-9][A-Za-z0-9_.-]{0,99}\z");}
  internal static bool UsableData(string folder){
   string programData=Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData).TrimEnd('\\')+"\\";
   string full;try{full=Path.GetFullPath(folder).TrimEnd('\\');}catch(Exception){return false;}
   if(!(full+"\\").StartsWith(programData,StringComparison.OrdinalIgnoreCase)||full.Length<=programData.Length)return false;
   string first=full.Substring(programData.Length).Split('\\')[0];return VendorKeyName(first)&&!Regex.IsMatch(first,@"\A(Package Cache|Packages|Windows|Start Menu|Desktop|Documents|regid\..*|ssh|chocolatey)\z",RegexOptions.IgnoreCase);
  }

  // Third-party driver packages whose provider matches a carried app's vendor (never hardware vendors).
  internal sealed class StoreDriver {public string Published,Original,Provider,Class,Signer;}
  internal static List<StoreDriver> ParseDrivers(string output){
   var list=new List<StoreDriver>();StoreDriver current=null;
   foreach(string raw in (output??"").Replace("\r","").Split('\n')){
    int colon=raw.IndexOf(':');if(colon<0)continue;string key=raw.Substring(0,colon).Trim(),value=raw.Substring(colon+1).Trim();
    if(key=="Published Name"){current=new StoreDriver{Published=value};list.Add(current);}
    else if(current!=null){if(key=="Original Name")current.Original=value;else if(key=="Provider Name")current.Provider=value;else if(key=="Class Name")current.Class=value;else if(key=="Signer Name")current.Signer=value;}
   }
   return list.Where(d=>Regex.IsMatch(d.Published??"",@"\Aoem\d+\.inf\z",RegexOptions.IgnoreCase)).ToList();
  }
  internal static List<StoreDriver> DriversFor(List<StoreDriver> drivers,IEnumerable<string> vendors){
   var names=vendors.Where(v=>v.Length>=3).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
   return drivers.Where(d=>!String.IsNullOrEmpty(d.Provider)&&!Hardware.IsMatch(d.Provider)&&!d.Provider.StartsWith("Microsoft",StringComparison.OrdinalIgnoreCase)&&names.Any(n=>Regex.IsMatch(d.Provider,@"(?<![A-Za-z0-9])"+Regex.Escape(n)+@"(?![A-Za-z0-9])",RegexOptions.IgnoreCase))).ToList();
  }
  // "Windows Driver Package - Extron Electronics USBDevice (08/10/2023 1.2.0.0)" -> "Extron Electronics", "Extron"
  internal static IEnumerable<string> DriverPackageVendors(string name){
   var m=Regex.Match(name??"",@"Windows Driver Package - (.+?)\s*\(");if(!m.Success)yield break;
   var words=m.Groups[1].Value.Split(' ');yield return words[0];if(words.Length>1)yield return words[0]+" "+words[1];
  }

  // ---------- restore (new PC) ----------
  internal static bool AlreadyInstalled(CopiedApp app){
   try{using(var k=Registry.LocalMachine.OpenSubKey(app.UninstallKey.Substring(@"HKEY_LOCAL_MACHINE\".Length)))if(k!=null)return true;}catch(Exception){}
   try{if(Directory.Exists(app.Folder)&&Directory.EnumerateFiles(app.Folder,"*",SearchOption.AllDirectories).Any())return true;}catch(Exception){}
   return false;
  }
  // A registry export may only touch the key it declares, which must be one this feature is allowed to write.
  internal static bool AllowedKey(RegistryExport export,CopiedApp app){
   string key=export.Key??"";
   switch(export.Kind){
    case "vendor":return Regex.IsMatch(key,@"\AHKEY_LOCAL_MACHINE\\SOFTWARE\\(WOW6432Node\\)?[^\\]+\z",RegexOptions.IgnoreCase)&&VendorKeyName(key.Substring(key.LastIndexOf('\\')+1));
    case "uninstall":return Regex.IsMatch(key,@"\AHKEY_LOCAL_MACHINE\\SOFTWARE\\(WOW6432Node\\)?Microsoft\\Windows\\CurrentVersion\\Uninstall\\[^\\]+\z",RegexOptions.IgnoreCase)&&String.Equals(key,app.UninstallKey,StringComparison.OrdinalIgnoreCase);
    case "apppath":return Regex.IsMatch(key,@"\AHKEY_LOCAL_MACHINE\\SOFTWARE\\(WOW6432Node\\)?Microsoft\\Windows\\CurrentVersion\\App Paths\\[^\\]+\.exe\z",RegexOptions.IgnoreCase);
    case "class":return Regex.IsMatch(key,@"\AHKEY_LOCAL_MACHINE\\SOFTWARE\\(WOW6432Node\\)?Classes\\(CLSID|TypeLib|AppID)\\\{[0-9A-Fa-f-]{36}\}\z",RegexOptions.IgnoreCase);
    case "service":return app.Services.Any(s=>String.Equals(key,@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\"+s.Name,StringComparison.OrdinalIgnoreCase));
    default:return false;
   }
  }
  // Every key line in the .reg file stays inside the declared key; no deletions.
  internal static bool SafeRegFile(string text,string declared){
   bool any=false;
   foreach(string raw in (text??"").Replace("\r","").Split('\n')){
    string line=raw.Trim();if(!line.StartsWith("["))continue;
    if(line.StartsWith("[-")||!line.EndsWith("]"))return false;
    string key=line.Substring(1,line.Length-2);
    if(!String.Equals(key,declared,StringComparison.OrdinalIgnoreCase)&&!key.StartsWith(declared+"\\",StringComparison.OrdinalIgnoreCase))return false;any=true;
   }
   return any;
  }
  static bool KeyExists(string key){try{using(var k=Registry.LocalMachine.OpenSubKey(key.Substring(@"HKEY_LOCAL_MACHINE\".Length)))return k!=null;}catch(Exception){return false;}}
  internal static Func<string,string,int> Run=delegate(string file,string arguments){string output;return MachineItems.RunHidden(file,arguments,10*60000,out output);};
  // Copies one app onto this PC. Returns the result line.
  internal static string Restore(string root,CopiedApp app,Action<string> log){
   if(!Directory.Exists(Path.GetPathRoot(app.Folder))){string missing=app.Name+": drive "+Path.GetPathRoot(app.Folder)+" does not exist on this PC; not copied";log("WARNING: APP COPY: "+missing);return missing;}
   bool installed=AlreadyInstalled(app);
   string source=Migration.Inside(root,app.Stored+"\\files");int copied=0,kept=0;long copiedBytes=0;
   var work=new List<KeyValuePair<string,string>>();
   if(Directory.Exists(source))foreach(string file in Directory.GetFiles(source,"*",SearchOption.AllDirectories)){
    string target=Path.Combine(app.Folder,file.Substring(source.Length).TrimStart('\\'));if(File.Exists(target)){kept++;continue;}work.Add(new KeyValuePair<string,string>(file,target));
   }
   int programFiles=work.Count;
   foreach(var data in app.Data){string from=Migration.Inside(root,data.Folder);if(!Directory.Exists(from))continue;
    foreach(string file in Directory.GetFiles(from,"*",SearchOption.AllDirectories)){string target=Path.Combine(data.Original,file.Substring(from.Length).TrimStart('\\'));if(!File.Exists(target))work.Add(new KeyValuePair<string,string>(file,target));}}
   copiedBytes=CopyFiles(work,programFiles);copied=work.Count;
   // Already installed (bundled installer, image or earlier install): only the missing files are added; its own
   // registration, services and shortcuts stay as the installer made them.
   if(installed){string topped=app.Name+": already installed; "+(copied>0?copied+" missing file(s) added from the old PC ("+(copiedBytes/1048576.0).ToString("N1")+" MiB)":"nothing missing")+(kept>0?", "+kept+" existing file(s) kept":"");log("APP COPY: "+topped);return topped;}
   int keys=0,refused=0;string reg=Path.Combine(Environment.SystemDirectory,"reg.exe");
   var accepted=new List<KeyValuePair<string,string>>();   // file -> checked text
   foreach(var export in app.Registry.Where(e=>e.Kind!="service")){
    string file=Migration.Inside(root,export.File),text=File.ReadAllText(file);
    if(!AllowedKey(export,app)||!SafeRegFile(text,export.Key)){refused++;continue;}
    if(export.Kind!="vendor"&&KeyExists(export.Key))continue;   // never replace an existing class, App Path or uninstall entry
    accepted.Add(new KeyValuePair<string,string>(file,text));
   }
   // Every checked key in one reg.exe run (each run took about 0.6 s, and one program can have thousands of keys);
   // one at a time only if the combined import fails.
   if(accepted.Count>1){
    string combined=Path.Combine(Migration.Inside(root,app.Stored),"registry-combined.reg");
    try{File.WriteAllText(combined,RegFile.Combine(accepted.Select(a=>a.Value)),System.Text.Encoding.Unicode);
     if(Run(reg,"import "+Migration.Quote(MachineItems.PlainPath(combined))+" /reg:64")==0){keys=accepted.Count;accepted.Clear();}}
    catch(Exception ex){log("WARNING: APP COPY: "+app.Name+": combined registry import: "+ex.Message+"; importing keys one at a time.");}
   }
   foreach(var item in accepted)if(Run(reg,"import "+Migration.Quote(MachineItems.PlainPath(item.Key))+" /reg:64")==0)keys++;
   int services=0;string sc=Path.Combine(Environment.SystemDirectory,"sc.exe");
   foreach(var service in app.Services){
    if(KeyExists(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\"+service.Name)){log("APP COPY: "+app.Name+": service "+service.Name+" already exists; left as is.");continue;}
    if(!Under(service.Binary,app.Folder)){refused++;continue;}
    string start=service.Start==2?"auto":service.Start==4?"disabled":"demand";
    if(service.Binary.IndexOfAny(new[]{'\r','\n'})>=0||service.Binary.EndsWith("\\")){refused++;continue;}
    // binPath keeps the service's own quoting ("C:\...\svc.exe" -run); inner quotes are escaped for the command line.
    if(Run(sc,"create "+Migration.Quote(service.Name)+" binPath= \""+service.Binary.Replace("\"","\\\"")+"\" start= "+start+(String.IsNullOrWhiteSpace(service.DisplayName)||service.DisplayName.IndexOf('"')>=0?"":" DisplayName= "+Migration.Quote(service.DisplayName)))!=0){log("WARNING: APP COPY: "+app.Name+": service "+service.Name+" could not be created.");continue;}
    var export=app.Registry.FirstOrDefault(e=>e.Kind=="service"&&e.Key.EndsWith("\\"+service.Name,StringComparison.OrdinalIgnoreCase));
    if(export!=null){string file=Migration.Inside(root,export.File);if(AllowedKey(export,app)&&SafeRegFile(File.ReadAllText(file),export.Key))Run(reg,"import "+Migration.Quote(MachineItems.PlainPath(file))+" /reg:64");}
    if(service.Start==2)Run(sc,"start "+Migration.Quote(service.Name));services++;
   }
   foreach(var link in app.Links){string target=link.Original;if(File.Exists(target))continue;try{Directory.CreateDirectory(Path.GetDirectoryName(target));File.Copy(Migration.Inside(root,link.Folder),target,false);}catch(Exception ex){log("WARNING: APP COPY: "+app.Name+": shortcut "+target+": "+ex.Message);}}
   int paths=AddPath(app.PathEntries.Where(p=>Under(p,app.Folder)));
   string result=app.Name+" "+app.Version+": copied from the old PC ("+copied+" file(s)"+(keys>0?", "+keys+" registry key(s)":"")+(services>0?", "+services+" service(s)":"")+(paths>0?", PATH updated":"")+"); open it once to confirm it works";
   if(refused>0)log("WARNING: APP COPY: "+app.Name+": "+refused+" registry/service item(s) refused because they point outside the app.");
   log("APP COPY: "+result);return result;
  }
  internal const int CopyThreads=8;
  // Copies files (source → target) on CopyThreads threads: endpoint protection scans each new file, so one-at-a-time
  // copying of a 17,000-file program took two minutes. Folders are made first; the first `stamped` files keep their
  // modified time. Returns the bytes copied; the first failure is rethrown after the other copies stop.
  internal static long CopyFiles(List<KeyValuePair<string,string>> work,int stamped){
   foreach(string folder in work.Select(w=>Path.GetDirectoryName(w.Value)).Distinct(StringComparer.OrdinalIgnoreCase))Directory.CreateDirectory(folder);
   long bytes=0;int next=-1;Exception failure=null;
   var threads=new List<Thread>();
   for(int t=0;t<Math.Min(CopyThreads,work.Count);t++){var thread=new Thread(delegate(){int i;while(Volatile.Read(ref failure)==null&&(i=Interlocked.Increment(ref next))<work.Count){
     try{var item=work[i];File.Copy(item.Key,item.Value,false);if(i<stamped)File.SetLastWriteTimeUtc(item.Value,File.GetLastWriteTimeUtc(item.Key));Interlocked.Add(ref bytes,new FileInfo(item.Value).Length);}
     catch(Exception ex){Interlocked.CompareExchange(ref failure,ex,null);}}}){IsBackground=true,Name="Program copy"};threads.Add(thread);thread.Start();}
   foreach(var thread in threads)thread.Join();
   if(failure!=null)throw new IOException(failure.Message,failure);
   return bytes;
  }
  static int AddPath(IEnumerable<string> entries){
   var add=entries.ToList();if(add.Count==0)return 0;
   using(var env=Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Environment",true)){
    string current=Convert.ToString(env.GetValue("Path","",RegistryValueOptions.DoNotExpandEnvironmentNames));var parts=current.Split(';').Where(p=>p.Trim().Length>0).ToList();int added=0;
    foreach(string entry in add)if(!parts.Any(p=>String.Equals(p.Trim().TrimEnd('\\'),entry.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))){parts.Add(entry);added++;}
    if(added>0)env.SetValue("Path",String.Join(";",parts),RegistryValueKind.ExpandString);return added;
   }
  }
  // Printer drivers ride with the printers: PrintBRM carries each printer with its driver and installs it
  // through the print spooler without a prompt. Adding them again through pnputil made Windows ask.
  internal static bool PrinterDriver(StoreDriver driver){return driver!=null&&Regex.IsMatch(driver.Class??"",@"\A(Printer|PrintQueue)\z",RegexOptions.IgnoreCase);}
  // Microsoft-signed (WHQL) drivers install without a prompt. A vendor-signed driver prompts unless its signer
  // is a trusted publisher; when the old PC already trusts that signer, the backup carries that certificate.
  internal static bool VendorSigned(StoreDriver driver){return driver!=null&&!String.IsNullOrEmpty(driver.Signer)&&!driver.Signer.StartsWith("Microsoft",StringComparison.OrdinalIgnoreCase);}
  // Certificates in the driver's catalog (.cat) files.
  internal static List<X509Certificate2> CatalogCertificates(string folder){
   var list=new List<X509Certificate2>();
   foreach(string cat in Directory.GetFiles(folder,"*.cat",SearchOption.AllDirectories))try{var collection=new X509Certificate2Collection();collection.Import(File.ReadAllBytes(cat));foreach(X509Certificate2 c in collection)list.Add(c);}catch(Exception){}
   return list;
  }
  static bool Authority(X509Certificate2 c){foreach(X509Extension e in c.Extensions){var b=e as X509BasicConstraintsExtension;if(b!=null&&b.CertificateAuthority)return true;}return false;}
  // The old PC's trusted publishers that sign this exported driver (never a CA certificate).
  internal static List<X509Certificate2> TrustedSigners(string folder,ICollection<string> trustedThumbprints){
   return CatalogCertificates(folder).Where(c=>trustedThumbprints.Contains(c.Thumbprint)&&!Authority(c)).GroupBy(c=>c.Thumbprint).Select(g=>g.First()).ToList();
  }
  internal static HashSet<string> TrustedPublisherThumbprints(){
   var set=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
   try{var store=new X509Store(StoreName.TrustedPublisher,StoreLocation.LocalMachine);store.Open(OpenFlags.ReadOnly|OpenFlags.OpenExistingOnly);try{foreach(var c in store.Certificates)set.Add(c.Thumbprint);}finally{store.Close();}}catch(Exception){}
   return set;
  }
  // tests replace this; the default adds the certificate to this PC's trusted publishers.
  internal static Action<X509Certificate2> AddTrustedPublisher=delegate(X509Certificate2 c){var store=new X509Store(StoreName.TrustedPublisher,StoreLocation.LocalMachine);store.Open(OpenFlags.ReadWrite);try{store.Add(c);}finally{store.Close();}};
  internal static Func<HashSet<string>> TrustedNow=TrustedPublisherThumbprints;
  // Trusts a carried publisher only if it really signs this driver package and is not a CA: the new PC then
  // trusts exactly what the old PC trusted for this driver, and Windows installs it without asking.
  internal static void TrustCarriedSigners(string folder,CarriedDriver driver,Action<string> log){
   if(driver.Trusted==null||driver.Trusted.Count==0)return;
   var signers=new HashSet<string>(CatalogCertificates(folder).Select(c=>c.Thumbprint),StringComparer.OrdinalIgnoreCase);var present=TrustedNow();
   foreach(string stored in driver.Trusted){
    try{
     var cert=new X509Certificate2(File.ReadAllBytes(Migration.Inside(folder,stored.Substring(driver.Folder.Length).TrimStart('\\'))));
     if(!signers.Contains(cert.Thumbprint)||Authority(cert)){log("WARNING: DRIVER: "+driver.Provider+": a carried publisher certificate does not sign this driver; not trusted.");continue;}
     if(present.Contains(cert.Thumbprint))continue;
     AddTrustedPublisher(cert);log("DRIVER: "+driver.Provider+": trusting publisher "+cert.GetNameInfo(X509NameType.SimpleName,false)+" as the old PC did, so the driver installs without a prompt.");
    }catch(Exception ex){log("WARNING: DRIVER: "+driver.Provider+": publisher not trusted ("+ex.Message+"); Windows may ask before installing the driver.");}
   }
  }
  internal static string RestoreDriver(string root,CarriedDriver driver,Action<string> log){
   string folder=Migration.Inside(root,driver.Folder);
   TrustCarriedSigners(folder,driver,log);
   int code=Run(Path.Combine(Environment.SystemDirectory,"pnputil.exe"),"/add-driver "+Migration.Quote(MachineItems.PlainPath(Path.Combine(folder,"*.inf")))+" /subdirs /install");
   string result=driver.Provider+" driver ("+driver.Inf+"): "+(code==0||code==259?"added to this PC":code==3010?"added; restart the PC to finish":"not added (pnputil exit "+code+")");
   log((code==0||code==259||code==3010?"DRIVER: ":"WARNING: DRIVER: ")+result);return result;
  }
 }
}
