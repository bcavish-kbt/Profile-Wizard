using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Diagnostics;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using System.Security.Cryptography.X509Certificates;
namespace ProfileWizard {
 // Machine-level items a backup carries so the new PC is ready without internet or extra steps:
 // app installers (downloaded at backup time while the source PC is online), portable program
 // folders that desktop/taskbar shortcuts point to, enabled Windows features, and Wi-Fi profiles.
 // Their files are stored at the start of the archive under apps\, portable\ and machine\.
 public sealed class BundledApp {public string Id,Version,InstallerType,Installer,Manifest;}
 public sealed class PortableFolder {public string Original,Folder;public int Files;public long Bytes;}
 public sealed class MachineSettings {
  public List<BundledApp> Apps=new List<BundledApp>();
  public List<PortableFolder> Portable=new List<PortableFolder>();
  public List<string> Capabilities=new List<string>();
  public List<string> Features=new List<string>();
  public List<string> Wifi=new List<string>();   // package-relative XML paths under machine\wifi\
  public bool WifiKeys;
  public List<CachedInstaller> Msis=new List<CachedInstaller>();   // complete MSI packages from C:\Windows\Installer
  public List<CopiedApp> Copies=new List<CopiedApp>();             // programs copied from the old PC
  public List<CarriedDriver> Drivers=new List<CarriedDriver>();    // third-party drivers exported from the driver store
  public List<SkippedGame> Games=new List<SkippedGame>();          // launcher games left out (installed again from the launcher); listed on the next-steps page
 }
 public sealed class SkippedGame {public string Name,Launcher;}
 internal sealed class InstallerInfo {public string Name,Type,Version,ProductCode,Silent,Custom;public HashSet<int> SuccessCodes=new HashSet<int>();public Dictionary<int,string> Responses=new Dictionary<int,string>();}

 internal static class MachineItems {
  // Set per backup by the backup page (off for callers that do not opt in).
  internal static bool Enabled;
  // Set per backup: Wi-Fi passwords are stored only when the backup itself is encrypted.
  internal static bool WifiKeys;
  internal const int DownloadParallel=8;   // installer downloads are network-bound; 4 at a time took over 5 minutes for 45 apps
  // No size limit on portable program and ProgramData folders; the file count only stops a runaway listing.
  internal const long PortableMaxBytes=long.MaxValue;internal const int PortableMaxFiles=2000000;
  internal static readonly string[] ExtraRoots={"apps\\","portable\\","machine\\","programs\\"};
  // Windows features worth carrying: RSAT and a short list of tools users notice. Never security-sensitive ones (SMB1).
  internal static readonly string[] FeatureList={"NetFx3","TelnetClient","TFTP","Microsoft-Windows-Subsystem-Linux","VirtualMachinePlatform","Containers-DisposableClientVM","Microsoft-Hyper-V-All","Microsoft-Hyper-V-Tools-All"};
  internal static bool WantedCapability(string name){return name.StartsWith("Rsat.",StringComparison.OrdinalIgnoreCase);}

  // ---------- installer manifests (as written by `winget download`) ----------
  static string Unquote(string value){value=(value??"").Trim();if(value.Length>=2&&((value[0]=='\''&&value[value.Length-1]=='\'')||(value[0]=='"'&&value[value.Length-1]=='"')))value=value.Substring(1,value.Length-2);return value;}
  internal static InstallerInfo ParseInstallerManifest(string text){
   var info=new InstallerInfo();string section=null;int pendingCode=int.MinValue;bool inInstallers=false;int installerCount=0;
   foreach(string raw in (text??"").Replace("\r","").Split('\n')){
    if(raw.Trim().Length==0||raw.TrimStart().StartsWith("#"))continue;
    int indent=raw.Length-raw.TrimStart().Length;string line=raw.Trim();bool item=line.StartsWith("- ");if(item){line=line.Substring(2).Trim();indent+=2;}
    int colon=line.IndexOf(':');string key=colon>0?line.Substring(0,colon).Trim():line,value=colon>0?Unquote(line.Substring(colon+1)):"";
    if(indent==0){section=null;inInstallers=key=="Installers";if(key=="PackageVersion")info.Version=value;else if(key=="PackageName")info.Name=value;continue;}
    if(!inInstallers)continue;
    if(indent==2&&item){installerCount++;}
    if(installerCount>1)break;   // the downloaded manifest describes the downloaded installer first
    if(indent==2){section=null;
     if(key=="InstallerType")info.Type=value;else if(key=="ProductCode")info.ProductCode=value;
     else if(key=="InstallerSwitches"||key=="ExpectedReturnCodes"||key=="InstallerSuccessCodes")section=key;
     continue;}
    if(section=="InstallerSwitches"&&indent==4){if(key=="Silent")info.Silent=value;else if(key=="Custom")info.Custom=value;}
    else if(section=="InstallerSuccessCodes"&&item){int code;if(int.TryParse(line,out code))info.SuccessCodes.Add(code);}
    else if(section=="ExpectedReturnCodes"){int code;if(key=="InstallerReturnCode"&&int.TryParse(value,out code))pendingCode=code;else if(key=="ReturnResponse"&&pendingCode!=int.MinValue){info.Responses[pendingCode]=value;pendingCode=int.MinValue;}}
   }
   return info;
  }
  // Why only WinGet itself can install a downloaded app, or null: its manifest asks for other packages or Windows features
  // first (a download leaves those out), or it must not run as administrator.
  internal static string NeedsWinget(string manifest,Func<string,bool> present){
   manifest=manifest??"";
   if(Regex.IsMatch(manifest,@"(?m)^[ -]*ElevationRequirement:\s*['""]?elevationProhibited"))return "it must not be installed as administrator";
   if(Regex.IsMatch(manifest,@"(?m)^[ -]*(WindowsFeatures|WindowsLibraries|ExternalDependencies):"))return "it needs Windows features or other software first";
   var missing=Regex.Matches(manifest,@"(?m)^(?:[ ]+|[ ]*-[ ]+)PackageIdentifier:\s*['""]?([^\s'""]+)").Cast<Match>().Select(m=>m.Groups[1].Value).Where(id=>!present(id)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
   return missing.Count==0?null:"it needs "+String.Join(", ",missing)+" first";
  }
  // Silent command for a bundled installer, or null when only WinGet itself can install this type.
  internal static ProcessStartInfo BundledCommand(string installer,InstallerInfo info,out string reason){
   reason=null;string type=(info.Type??"").ToLowerInvariant(),silent=info.Silent,custom=String.IsNullOrWhiteSpace(info.Custom)?"":" "+info.Custom.Trim();
   // msiexec cannot open \\?\ long-path names (exit 1619), so installers always get the ordinary form.
   installer=PlainPath(installer);
   // MSIX/Appx: provision for every user (applied when each user next signs in), fully offline.
   if(type=="msix"||type=="appx")return new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"dism.exe"),"/English /Online /Add-ProvisionedAppxPackage /PackagePath:"+Migration.Quote(installer)+" /SkipLicense /Region:all /Quiet /NoRestart"){UseShellExecute=false,CreateNoWindow=true};
   if(silent!=null&&silent.IndexOf('<')>=0){reason="its silent switch needs WinGet";return null;}
   // A restore never lets an installer restart the PC or close running programs (Explorer included), whatever the
   // package's own silent switch says; a needed restart is reported instead.
   if(type=="msi"||type=="wix")return new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"msiexec.exe"),"/i "+Migration.Quote(installer)+" "+Ensure(Regex.Replace(silent??"/quiet",@"(?<![^\s])(/forcerestart|/promptrestart|(REBOOT|MSIRESTARTMANAGERCONTROL)=\S*)(?![^\s])","",RegexOptions.IgnoreCase),"/norestart","REBOOT=ReallySuppress","MSIRESTARTMANAGERCONTROL=Disable")+" ALLUSERS=1"+Regex.Replace(custom,@"(?<![^\s])(/forcerestart|/promptrestart|REBOOT=\S*)(?![^\s])","",RegexOptions.IgnoreCase)){UseShellExecute=false,CreateNoWindow=true};
   string arguments=null;
   if(type=="burn")arguments=Ensure(silent??"/quiet","/norestart");
   else if(type=="inno")arguments=Ensure(silent??"/VERYSILENT /SUPPRESSMSGBOXES /SP-","/NORESTART","/NOCLOSEAPPLICATIONS","/NORESTARTAPPLICATIONS");
   else if(type=="nullsoft")arguments=silent??"/S";
   else if(type=="exe"){if(String.IsNullOrWhiteSpace(silent)){reason="the package lists no silent switch";return null;}arguments=silent;}
   else{reason=(type.Length==0?"unknown":type)+" packages are installed through WinGet";return null;}
   return new ProcessStartInfo(installer,arguments+custom){UseShellExecute=false,CreateNoWindow=true};
  }
  // Adds each switch the arguments don't already contain (whole word, any case).
  internal static string Ensure(string arguments,params string[] switches){
   string result=(arguments??"").Trim();
   foreach(string flag in switches)if(!Regex.IsMatch(result,@"(?<![^\s])"+Regex.Escape(flag.Split('=')[0])+@"(?![^\s=])",RegexOptions.IgnoreCase))result=(result+" "+flag).Trim();
   return result;
  }
  internal static string PlainPath(string path){
   if(path==null)return null;
   if(path.StartsWith(@"\\?\UNC\",StringComparison.OrdinalIgnoreCase))return @"\\"+path.Substring(8);
   if(path.StartsWith(@"\\?\",StringComparison.Ordinal))return path.Substring(4);
   return path;
  }
  // Runtime/framework packages that other MSIX apps depend on; provisioned before the apps.
  internal static bool Framework(string id){return id!=null&&Regex.IsMatch(id,@"(VCLibs|UI\.Xaml|WindowsAppRuntime|DotNet\.Native|VCRedist)",RegexOptions.IgnoreCase);}
  internal enum Outcome {Installed,Restart,AlreadyInstalled,Failed}
  internal static Outcome Classify(int code,InstallerInfo info){
   string response;info.Responses.TryGetValue(code,out response);
   if(code==0||info.SuccessCodes.Contains(code))return Outcome.Installed;
   if(code==3010||code==1641||response=="rebootRequiredToFinish"||response=="rebootInitiated")return Outcome.Restart;
   if(code==1638||response=="alreadyInstalled")return Outcome.AlreadyInstalled;
   return Outcome.Failed;
  }
  internal static bool ProductInstalled(string productCode){
   if(String.IsNullOrWhiteSpace(productCode)||!Regex.IsMatch(productCode,@"\A\{[0-9A-Fa-f-]{36}\}\z"))return false;
   foreach(var view in new[]{RegistryView.Registry64,RegistryView.Registry32})try{using(var root=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,view))using(var key=root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\"+productCode))if(key!=null)return true;}catch(Exception){}
   return false;
  }

  // ---------- processes ----------
  // stopped: asked four times a second; when it answers yes the process is ended and OperationCanceledException is thrown.
  internal static int RunHidden(string file,string arguments,int timeoutMs,out string output,Func<bool> stopped=null){
   var start=new ProcessStartInfo(file,arguments){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8};
   using(var process=Process.Start(start)){
    var text=process.StandardOutput.ReadToEndAsync();var errors=process.StandardError.ReadToEndAsync();
    if(!WaitFor(process,timeoutMs,stopped)){KillTree(process.Id);if(stopped!=null&&stopped())throw new OperationCanceledException();throw new IOException(Path.GetFileName(file)+" did not finish within "+(timeoutMs/60000)+" minute(s)");}
    process.WaitForExit();output=text.GetAwaiter().GetResult()+errors.GetAwaiter().GetResult();return process.ExitCode;
   }
  }
  static bool WaitFor(Process process,int timeoutMs,Func<bool> stopped){
   if(stopped==null)return process.WaitForExit(timeoutMs);
   var clock=Stopwatch.StartNew();while(!process.WaitForExit(250))if(stopped()||clock.ElapsedMilliseconds>timeoutMs)return false;return true;
  }
  internal static void KillTree(int id){try{using(var kill=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"taskkill.exe"),"/PID "+id+" /T /F"){UseShellExecute=false,CreateNoWindow=true}))kill.WaitForExit(30000);}catch(Exception){}}
  static string Tail(string text){text=(text??"").Trim();return text.Length>300?text.Substring(text.Length-300):text;}

  // ---------- backup side ----------
  // Downloads one package's machine installer and manifest into folder. Returns null with a reason when not bundled.
  internal static BundledApp Download(string winget,string id,string folder,string relativeFolder,out string reason,Func<bool> stopped=null){
   reason=null;Directory.CreateDirectory(folder);string output;bool anyScope=false;
   Func<string,int> download=scope=>RunHidden(winget,"download --id "+Migration.Quote(id)+" --exact --source winget"+scope+" --download-directory "+Migration.Quote(folder)+" --skip-dependencies --accept-package-agreements --accept-source-agreements --disable-interactivity",10*60000,out output,stopped);
   int code=download(" --scope machine");
   // No machine-scope installer: MSIX packages (runtimes, Store-style apps) can still be provisioned for all users.
   if(unchecked((uint)code)==0x8A150010u){foreach(string f in Directory.GetFiles(folder))File.Delete(f);code=download("");anyScope=true;}
   if(code!=0){uint value=unchecked((uint)code);reason=WingetReason(value);return null;}
   var files=Directory.GetFiles(folder);var manifest=files.FirstOrDefault(f=>f.EndsWith(".yaml",StringComparison.OrdinalIgnoreCase));var installer=files.FirstOrDefault(f=>!f.EndsWith(".yaml",StringComparison.OrdinalIgnoreCase));
   if(manifest==null||installer==null||files.Length!=2){reason="unexpected download contents ("+files.Length+" files)";return null;}
   var info=ParseInstallerManifest(File.ReadAllText(manifest));
   string kind=(info.Type??"").ToLowerInvariant();
   if(anyScope&&kind!="msix"&&kind!="appx"){foreach(string f in files)File.Delete(f);reason="only a per-user installer is published (per-user apps travel with the profile)";return null;}
   return new BundledApp{Id=id,Version=info.Version,InstallerType=info.Type,Installer=relativeFolder+"\\"+Path.GetFileName(installer),Manifest=relativeFolder+"\\"+Path.GetFileName(manifest)};
  }
  internal static string WingetReason(uint value){
   switch(value){
    case 0x8A15000Fu:return "WinGet could not read its package source (no internet connection, or the source is blocked)";
    case 0x8A150010u:return "no installer applies to this PC (architecture, scope or Windows version)";
    case 0x8A150011u:return "the publisher's file no longer matches the WinGet catalog hash (WinGet refuses it until the catalog is updated)";
    case 0x8A150014u:return "the package is no longer in the WinGet catalog";
    case 0x8A15005Eu:return "the publisher does not allow downloads";
    default:return "WinGet exit 0x"+value.ToString("X8");
   }
  }
  internal static void CaptureFeatures(MachineSettings settings,Action<string> log){
   string dism=Path.Combine(Environment.SystemDirectory,"dism.exe"),output;
   try{if(RunHidden(dism,"/English /Online /Get-Capabilities /Format:Table",5*60000,out output)==0)settings.Capabilities=TableRows(output).Where(r=>WantedCapability(r.Key)&&String.Equals(r.Value,"Installed",StringComparison.OrdinalIgnoreCase)).Select(r=>r.Key).ToList();}catch(Exception ex){log("WARNING: Windows capabilities could not be listed: "+ex.Message);}
   try{if(RunHidden(dism,"/English /Online /Get-Features /Format:Table",5*60000,out output)==0)settings.Features=TableRows(output).Where(r=>FeatureList.Contains(r.Key,StringComparer.OrdinalIgnoreCase)&&String.Equals(r.Value,"Enabled",StringComparison.OrdinalIgnoreCase)).Select(r=>r.Key).ToList();}catch(Exception ex){log("WARNING: Windows features could not be listed: "+ex.Message);}
  }
  internal static List<KeyValuePair<string,string>> TableRows(string output){
   var rows=new List<KeyValuePair<string,string>>();
   foreach(string line in (output??"").Replace("\r","").Split('\n')){int bar=line.IndexOf('|');if(bar<=0)continue;string name=line.Substring(0,bar).Trim(),state=line.Substring(bar+1).Trim();if(name.Length==0||name.StartsWith("-")||!Regex.IsMatch(name,@"\A[A-Za-z0-9][A-Za-z0-9._~-]*\z"))continue;rows.Add(new KeyValuePair<string,string>(name,state));}
   return rows;
  }
  internal static List<string> ExportWifi(string folder,bool keys,Action<string> log){
   Directory.CreateDirectory(folder);string output;
   int code;
   try{code=RunHidden(Path.Combine(Environment.SystemDirectory,"netsh.exe"),"wlan export profile folder="+Migration.Quote(folder)+(keys?" key=clear":""),60000,out output);}
   catch(Exception ex){log("WARNING: Wi-Fi profiles could not be exported: "+ex.Message);return new List<string>();}
   // netsh reports failure when any one profile cannot be saved (for example a name with characters that are
   // not valid in a file name) even though the others were exported; keep every file it wrote.
   var exported=Directory.GetFiles(folder,"*.xml").Select(Path.GetFileName).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase).ToList();
   if(exported.Count==0){if(code!=0)log("Wi-Fi profiles not exported (no wireless service or adapter): "+Tail(output));return exported;}
   int failed=Regex.Matches(output??"","syntax is incorrect|cannot|failed",RegexOptions.IgnoreCase).Count;
   log("WI-FI: "+exported.Count+" Wi-Fi profile(s) exported"+(code!=0||failed>0?"; NOTE: "+Math.Max(1,failed)+" profile(s) could not be saved (often a phone hotspot whose name has characters Windows can't use in a file name)":"")+".");
   return exported;
  }
  // Folders of portable programs that the selected users' desktop/taskbar shortcuts start, outside every
  // profile, Windows, Program Files and ProgramData, and not an installed application's location.
  internal static List<string> PortableCandidates(IEnumerable<ApplicationShortcut> shortcuts,IEnumerable<string> profileRoots,IEnumerable<string> installLocations,Func<string,bool> fixedDrive=null){
   fixedDrive=fixedDrive??delegate(string path){try{return new DriveInfo(Path.GetPathRoot(path)).DriveType==DriveType.Fixed;}catch(Exception){return false;}};
   var blocked=new List<string>{Environment.GetFolderPath(Environment.SpecialFolder.Windows),Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))??""};
   blocked=blocked.Where(b=>!String.IsNullOrEmpty(b)).Select(b=>b.TrimEnd('\\')+"\\").ToList();
   var roots=profileRoots.Select(r=>Path.GetFullPath(r).TrimEnd('\\')+"\\").ToList();
   var installed=installLocations.Where(l=>!String.IsNullOrWhiteSpace(l)).Select(l=>{try{return Path.GetFullPath(Environment.ExpandEnvironmentVariables(l.Trim().Trim('"'))).TrimEnd('\\')+"\\";}catch(Exception){return null;}}).Where(l=>l!=null&&l.Length>4).ToList();
   var folders=new List<string>();
   foreach(var link in shortcuts){
    if(link==null||String.IsNullOrWhiteSpace(link.Target)||String.IsNullOrWhiteSpace(link.Location))continue;
    string location=Path.GetFullPath(link.Location).TrimEnd('\\')+"\\";if(!roots.Any(r=>location.StartsWith(r,StringComparison.OrdinalIgnoreCase)))continue;
    string target;try{target=Path.GetFullPath(Environment.ExpandEnvironmentVariables(link.Target));}catch(Exception){continue;}
    string extension=Path.GetExtension(target).ToLowerInvariant();if(extension!=".exe"&&extension!=".bat"&&extension!=".cmd")continue;
    if(target.StartsWith(@"\\",StringComparison.Ordinal)||!File.Exists(target)||!fixedDrive(target))continue;
    string folder=Path.GetDirectoryName(target);if(String.IsNullOrEmpty(folder)||Path.GetPathRoot(folder).TrimEnd('\\')==folder.TrimEnd('\\'))continue;
    string probe=folder.TrimEnd('\\')+"\\";
    if(blocked.Any(b=>probe.StartsWith(b,StringComparison.OrdinalIgnoreCase))||roots.Any(r=>probe.StartsWith(r,StringComparison.OrdinalIgnoreCase)))continue;
    if(installed.Any(l=>probe.StartsWith(l,StringComparison.OrdinalIgnoreCase)||l.StartsWith(probe,StringComparison.OrdinalIgnoreCase)))continue;
    folders.Add(folder.TrimEnd('\\'));
   }
   var distinct=folders.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(f=>f.Length).ToList();var result=new List<string>();
   foreach(var folder in distinct)if(!result.Any(r=>(folder+"\\").StartsWith(r+"\\",StringComparison.OrdinalIgnoreCase)))result.Add(folder);
   return result;
  }
  internal static List<string> InstallLocations(){
   var result=new List<string>();
   foreach(var view in new[]{RegistryView.Registry64,RegistryView.Registry32})try{using(var root=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,view))using(var key=root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))if(key!=null)foreach(string name in key.GetSubKeyNames())try{using(var app=key.OpenSubKey(name)){if(app==null)continue;string location=Convert.ToString(app.GetValue("InstallLocation"));if(!String.IsNullOrWhiteSpace(location))result.Add(location);}}catch(Exception){}}catch(Exception){}
   return result;
  }
  // Lists a portable folder's files (no links), or null when it is too large to carry.
  internal static List<string> PortableFiles(string folder,out long bytes){return ListFiles(folder,PortableMaxFiles,null,out bytes);}
  // Lists a folder's files (links skipped) from the directory listing alone. Files are not opened here: on a PC
  // with endpoint protection every open is scanned (about 20 ms a file, 4+ minutes for LibreOffice). The backup
  // reads them from the VSS snapshot, and a file that still cannot be read is skipped then, not the folder.
  // Returns null when there are more than maxFiles files. skipFolder may leave out a subfolder.
  internal static List<string> ListFiles(string folder,int maxFiles,Func<string,bool> skipFolder,out long bytes){
   bytes=0;var files=new List<string>();var pending=new Stack<DirectoryInfo>();pending.Push(new DirectoryInfo(folder));
   while(pending.Count>0){var current=pending.Pop();
    foreach(var entry in current.EnumerateFileSystemInfos()){var attributes=entry.Attributes;if((attributes&FileAttributes.ReparsePoint)!=0)continue;
     if((attributes&FileAttributes.Directory)!=0){if(skipFolder==null||!skipFolder(entry.FullName))pending.Push((DirectoryInfo)entry);continue;}
     bytes+=((FileInfo)entry).Length;files.Add(entry.FullName);if(files.Count>maxFiles)return null;}}
   return files;
  }

  // ---------- restore side ----------
  internal static string RestorePortable(string root,MachineSettings settings,Action<string> log){
   if(settings==null||settings.Portable.Count==0)return null;var lines=new List<string>();
   foreach(var item in settings.Portable){
    try{
     string source=Migration.Inside(root,item.Folder),destination=Path.GetFullPath(item.Original);
     if(!Directory.Exists(Path.GetPathRoot(destination))){log("WARNING: PORTABLE APP: "+destination+": drive "+Path.GetPathRoot(destination)+" does not exist on this PC; not restored.");lines.Add("Not restored (no drive): "+destination);continue;}
     int copied=0,kept=0;
     foreach(string file in Directory.GetFiles(source,"*",SearchOption.AllDirectories)){
      string target=Path.Combine(destination,file.Substring(source.Length).TrimStart('\\'));
      if(File.Exists(target)){kept++;continue;}
      Directory.CreateDirectory(Path.GetDirectoryName(target));File.Copy(file,target,false);File.SetLastWriteTimeUtc(target,File.GetLastWriteTimeUtc(file));copied++;
     }
     log("PORTABLE APP: "+destination+": "+copied+" file(s) restored"+(kept>0?", "+kept+" already present and kept":"")+".");lines.Add("Restored: "+destination);
    }catch(Exception ex){log("WARNING: PORTABLE APP: "+item.Original+": "+ex.Message);lines.Add("Failed: "+item.Original);}
   }
   return "Portable programs: "+String.Join("; ",lines);
  }
  // What to do with one Wi-Fi profile from the backup. A profile exported without key=clear (any unencrypted backup)
  // holds its password encrypted with the OLD PC's machine key (<protected>true</protected>): no other PC can read
  // it, netsh refuses it, and importing it without the password only adds a network that can't connect, which
  // in v0.61.16 replaced a working copy of that network on the new PC. Such profiles are skipped. Returns null
  // to import, otherwise the reason it is skipped. Open and enterprise (802.1X) networks carry no password.
  internal static string WifiSkipReason(string xml){
   bool locked=Regex.IsMatch(xml,@"<protected>\s*true\s*</protected>",RegexOptions.IgnoreCase)&&Regex.IsMatch(xml,@"<keyMaterial>",RegexOptions.IgnoreCase);
   return locked?"its password is locked to the old PC (only encrypted backups carry Wi-Fi passwords)":null;
  }
  internal static string WifiName(string xml){
   var match=Regex.Match(xml,@"<WLANProfile\b[^>]*>\s*<name>([^<]*)</name>",RegexOptions.IgnoreCase);
   return match.Success?System.Net.WebUtility.HtmlDecode(match.Groups[1].Value):null;
  }
  internal static void RestoreWifi(string root,MachineSettings settings,Action<string> log){
   if(settings==null||settings.Wifi.Count==0)return;int added=0,kept=0,locked=0;string netsh=Path.Combine(Environment.SystemDirectory,"netsh.exe");
   foreach(string relative in settings.Wifi){
    try{
     string file=PlainPath(Migration.Inside(root,relative)),xml=File.ReadAllText(file),name=WifiName(xml)??Path.GetFileNameWithoutExtension(relative),output;
     // Never replace a network this PC already has: its saved password and settings are kept.
     if(RunHidden(netsh,"wlan show profile name="+Migration.Quote(name),60000,out output)==0){kept++;log("WI-FI: "+name+": already on this PC; kept as it is.");continue;}
     string skip=WifiSkipReason(xml);if(skip!=null){locked++;log("WI-FI: "+name+": not added: "+skip+". Connect to it once and enter the password.");continue;}
     int code=RunHidden(netsh,"wlan add profile filename="+Migration.Quote(file)+" user=all",60000,out output);
     if(code==0){added++;continue;}
     // No Wi-Fi on this PC: stop. Any other failure belongs to this one profile: report it and go on.
     if(Regex.IsMatch(output??"","wlansvc|AutoConfig|not running|no wireless",RegexOptions.IgnoreCase)){log("Wi-Fi profiles not imported (no wireless service or adapter on this PC): "+Tail(output));return;}
     log("WARNING: WI-FI: "+name+": not imported: "+Tail(output));
    }
    catch(Exception ex){log("WARNING: WI-FI: "+ex.Message);}
   }
   log("WI-FI: "+added+" of "+settings.Wifi.Count+" Wi-Fi network(s) added for all users"+(kept>0?"; "+kept+" already on this PC and kept":"")+(locked>0?"; "+locked+" skipped because their passwords only travel in encrypted backups (use Password protect)":"")+".");
  }
 }

 // Runs at backup start, while the profile snapshot and file scan run: downloads installers in
 // parallel, lists Windows features, exports Wi-Fi and lists portable program folders.
 internal sealed class MachineCollection : IDisposable {
  internal readonly string Temp=Path.Combine(Path.GetTempPath(),"ProfileWizard-machine-"+Guid.NewGuid().ToString("N"));
  internal readonly MachineSettings Settings=new MachineSettings();
  // package-relative stored path -> local source file
  internal readonly List<KeyValuePair<string,string>> Files=new List<KeyValuePair<string,string>>();
  readonly Thread thread;readonly Action<string> log;readonly object gate=new object();
  readonly List<ReinstallPackage> packages;readonly List<ApplicationShortcut> shortcuts;readonly List<string> profileRoots;readonly bool wifiKeys;
  internal Func<string,string,string,BundledApp> DownloadOverride;   // tests: (id, folder, relative) -> app
  internal bool SkipSystemQueries;                                   // tests: no DISM, netsh or registry install locations
  internal Func<string,bool> FixedDrive;                             // tests: treat any drive as fixed
  internal MachineCollection(ApplicationSnapshot applications,IEnumerable<Profile> selected,bool wifiKeys,Action<string> log,bool start=true){
   this.log=log;this.wifiKeys=wifiKeys;packages=applications==null?new List<ReinstallPackage>():DesktopInstallPlan.Desktop(applications.Reinstall);
   shortcuts=applications==null?new List<ApplicationShortcut>():applications.Shortcuts.ToList();profileRoots=selected.Select(p=>p.Path).ToList();
   thread=new Thread(Collect){IsBackground=true,Name="Machine items"};if(start)thread.Start();
  }
  internal void RunNow(){Collect();}
  void Add(string stored,string source){lock(gate)Files.Add(new KeyValuePair<string,string>(stored,source));}
  void Collect(){
   var clock=Stopwatch.StartNew();
   try{
    Directory.CreateDirectory(Temp);
    var features=new Thread(delegate(){if(SkipSystemQueries)return;try{MachineItems.CaptureFeatures(Settings,log);}catch(Exception ex){log("WARNING: Windows features: "+ex.Message);}}){IsBackground=true};features.Start();
    // Installers, several at a time.
    string winget=null;if(packages.Count>0&&DownloadOverride==null)try{winget=ApplicationTransfer.Winget();}catch(Exception ex){log("WARNING: App installers not bundled: "+ex.Message);}
    if(packages.Count>0&&(winget!=null||DownloadOverride!=null)){
     int next=-1;var apps=new BundledApp[packages.Count];var workers=new List<Thread>();
     for(int w=0;w<Math.Min(MachineItems.DownloadParallel,packages.Count);w++){var worker=new Thread(delegate(){int index;while((index=Interlocked.Increment(ref next))<packages.Count){var item=packages[index];string relative="apps\\"+(index+1).ToString("D3"),folder=Path.Combine(Temp,relative);
       try{string reason=null;var app=DownloadOverride!=null?DownloadOverride(item.Id,folder,relative):MachineItems.Download(winget,item.Id,folder,relative,out reason);
        if(app!=null){apps[index]=app;log("APP BUNDLE: "+item.Id+" "+app.Version+" ("+app.InstallerType+") bundled.");}else log("APP BUNDLE: "+item.Id+" not bundled: "+(String.IsNullOrEmpty(reason)?"no installer downloaded":reason)+". The restore installs it through WinGet when online.");}
       catch(Exception ex){log("WARNING: APP BUNDLE: "+item.Id+" not bundled: "+ex.Message);}}}){IsBackground=true};workers.Add(worker);worker.Start();}
     foreach(var worker in workers)worker.Join();
     foreach(var app in apps.Where(a=>a!=null)){Settings.Apps.Add(app);Add(app.Installer,Path.Combine(Temp,app.Installer));Add(app.Manifest,Path.Combine(Temp,app.Manifest));}
    }
    // Installed programs: complete cached MSI packages, or a direct copy of the program.
    if(!SkipSystemQueries||InventoryOverride!=null)try{CollectInstalled();}catch(Exception ex){log("WARNING: APP INVENTORY: installed programs not collected: "+ex.Message);}
    // Portable program folders.
    var installed=SkipSystemQueries?new List<string>():MachineItems.InstallLocations();int n=0;
    foreach(string folder in MachineItems.PortableCandidates(shortcuts,profileRoots,installed,FixedDrive)){
     try{long bytes;var files=MachineItems.PortableFiles(folder,out bytes);if(files==null){log("PORTABLE APP: "+folder+" not carried: more than "+MachineItems.PortableMaxFiles.ToString("N0")+" files.");continue;}
      string relative="portable\\"+(++n).ToString("D3");Settings.Portable.Add(new PortableFolder{Original=folder,Folder=relative,Files=files.Count,Bytes=bytes});
      foreach(string file in files)Add(relative+"\\"+file.Substring(folder.Length).TrimStart('\\'),file);
      log("PORTABLE APP: "+folder+" carried ("+files.Count+" files, "+(bytes/1048576.0).ToString("N1")+" MiB).");}
     catch(Exception ex){log("WARNING: PORTABLE APP: "+folder+": "+ex.Message);}
    }
    // Wi-Fi.
    string wifiFolder=Path.Combine(Temp,@"machine\wifi");
    foreach(string name in SkipSystemQueries?new List<string>():MachineItems.ExportWifi(wifiFolder,wifiKeys,log)){string relative="machine\\wifi\\"+name;Settings.Wifi.Add(relative);Add(relative,Path.Combine(Temp,relative));}
    Settings.WifiKeys=wifiKeys&&Settings.Wifi.Count>0;
    features.Join();
   }catch(Exception ex){log("WARNING: Machine items: "+ex.Message);}
   log("Machine items collected in "+ProgressStatus.Duration(clock.Elapsed)+": "+Settings.Apps.Count+" app installer(s), "+Settings.Msis.Count+" installer package(s) from this PC, "+Settings.Copies.Count+" copied program(s), "+Settings.Drivers.Count+" driver package(s), "+Settings.Portable.Count+" portable program folder(s), "+Settings.Capabilities.Count+" Windows capability(ies), "+Settings.Features.Count+" Windows feature(s), "+Settings.Wifi.Count+" Wi-Fi profile(s)"+(Settings.Wifi.Count>0?(Settings.WifiKeys?" with passwords (encrypted backup)":" without passwords"):"")+".");
  }
  internal Func<List<ArpEntry>> InventoryOverride;                   // tests: installed programs
  internal Func<string,string> CachedPackageOverride;                // tests: product code -> cached MSI path or null
  void CollectInstalled(){
   var entries=InventoryOverride!=null?InventoryOverride():InstalledApps.Inventory();
   // Apps whose bundled WinGet installer can run silently are covered by it.
   var names=new List<string>();var codes=new List<string>();
   foreach(var bundled in Settings.Apps)try{var info=MachineItems.ParseInstallerManifest(File.ReadAllText(Path.Combine(Temp,bundled.Manifest)));string why;if(MachineItems.BundledCommand("x",info,out why)==null)continue;if(!String.IsNullOrEmpty(info.Name))names.Add(info.Name);if(!String.IsNullOrEmpty(info.ProductCode))codes.Add(info.ProductCode);}catch(Exception){}
   var packages=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
   Func<string,string> cached=delegate(string code){string reason=null,path=CachedPackageOverride!=null?CachedPackageOverride(code):InstalledApps.CachedPackage(code,out reason);if(path!=null){packages[code]=path;return null;}return reason??"no cached package";};
   var decisions=InstalledApps.Plan(entries,e=>InstalledApps.CoveredByName(e,names,codes),cached,e=>InstalledApps.FolderOf(e),f=>GameLaunchers.SizeUpTo(f,GameLaunchers.SmallGameBytes));
   var machine=InstalledApps.Machine.Read(ApplicationTransfer.ShortcutTarget);
   var vendors=new List<string>();int msi=0,copy=0;long copyBytes=0;
   ProgramsPlanned=decisions.Count;
   try{
    foreach(var d in decisions){var e=d.Entry;Interlocked.Increment(ref ProgramsDone);
     try{
      if(d.Action=="msi"){string path=packages[e.Key],stored="apps\\msi\\"+(++msi).ToString("D3")+".msi";Settings.Msis.Add(new CachedInstaller{Name=e.Name,Version=e.Version,ProductCode=e.Key,Installer=stored});Add(stored,path);vendors.AddRange(InstalledApps.VendorNames(e,null));
       log("APP INVENTORY: "+e.Name+" "+e.Version+": reinstalls offline from its complete installer package on this PC ("+(new FileInfo(path).Length/1048576.0).ToString("N1")+" MiB).");}
      else if(d.Action=="copy"){
       var app=new CopiedApp{Name=e.Name,Publisher=e.Publisher,Version=e.Version,UninstallKey=e.UninstallPath,Folder=d.Folder,Stored="programs\\"+(copy+1).ToString("D3")};string skipped;
       var files=InstalledApps.Capture(app,e,machine,Temp,log,out skipped);
       if(skipped!=null){log("APP INVENTORY: "+e.Name+": not copied ("+skipped+").");continue;}
       copy++;copyBytes+=app.Bytes;Settings.Copies.Add(app);foreach(var f in files)Add(f.Key,f.Value);vendors.AddRange(InstalledApps.VendorNames(e,d.Folder));
       log("APP INVENTORY: "+e.Name+" "+e.Version+": copied from "+d.Folder+" ("+app.Files+" files, "+(app.Bytes/1048576.0).ToString("N1")+" MiB"+(app.Registry.Count>0?", "+app.Registry.Count+" registry key(s)":"")+(app.Services.Count>0?", "+app.Services.Count+" service(s)":"")+(app.Links.Count>0?", "+app.Links.Count+" shortcut(s)":"")+(app.Data.Count>0?", ProgramData":"")+").");}
      else if(d.Action=="driver"){vendors.AddRange(InstalledApps.DriverPackageVendors(e.Name));log("APP INVENTORY: "+e.Name+": "+d.Reason+".");}
      else{if(d.Launcher!=null&&d.Action=="skip")Settings.Games.Add(new SkippedGame{Name=e.Name,Launcher=d.Launcher});log("APP INVENTORY: "+e.Name+": not copied: "+d.Reason+".");}
     }catch(Exception ex){log("WARNING: APP INVENTORY: "+e.Name+": "+ex.Message);}
    }
   }finally{machine.Dispose();}
   // Drivers of the carried apps' vendors (the Extron USB driver, for example).
   if(!SkipSystemQueries)try{
    string pnputil=Path.Combine(Environment.SystemDirectory,"pnputil.exe"),output;int k=0;
    var trusted=InstalledApps.TrustedPublisherThumbprints();
    if(MachineItems.RunHidden(pnputil,"/enum-drivers",120000,out output)==0)foreach(var driver in InstalledApps.DriversFor(InstalledApps.ParseDrivers(output),vendors)){
     if(InstalledApps.PrinterDriver(driver)){log("DRIVER: "+driver.Provider+" "+driver.Original+" is a printer driver: it comes with the printers (the printer export carries each printer with its driver and installs it without a prompt).");continue;}
     string stored="machine\\drivers\\"+(k+1).ToString("D3"),folder=Path.Combine(Temp,stored);Directory.CreateDirectory(folder);string ignored;
     if(MachineItems.RunHidden(pnputil,"/export-driver "+driver.Published+" "+Migration.Quote(folder),120000,out ignored)!=0||Directory.GetFiles(folder,"*.inf",SearchOption.AllDirectories).Length==0){log("WARNING: DRIVER: "+driver.Provider+" "+driver.Original+" could not be exported.");continue;}
     var record=new CarriedDriver{Provider=driver.Provider,Inf=driver.Original,Folder=stored,Trusted=new List<string>()};string trust="";
     if(InstalledApps.VendorSigned(driver)){
      var signers=InstalledApps.TrustedSigners(folder,trusted);
      for(int i=0;i<signers.Count;i++){string name="trusted-"+(i+1)+".cer";File.WriteAllBytes(Path.Combine(folder,name),signers[i].Export(X509ContentType.Cert));record.Trusted.Add(stored+"\\"+name);}
      trust=signers.Count>0?"; its publisher ("+driver.Signer+") is trusted on this PC, so the new PC trusts it too and installs it without a prompt":"; signed by "+driver.Signer+", which this PC does not list as a trusted publisher, so Windows may ask once on the new PC";
     }
     k++;foreach(string file in Directory.GetFiles(folder,"*",SearchOption.AllDirectories))Add(stored+"\\"+file.Substring(folder.Length).TrimStart('\\'),file);
     Settings.Drivers.Add(record);log("DRIVER: "+driver.Provider+" "+driver.Original+" ("+driver.Class+") exported for the new PC"+trust+".");
    }
   }catch(Exception ex){log("WARNING: DRIVER: drivers not exported: "+ex.Message);}
   log("APP INVENTORY: "+entries.Count+" installed program(s): "+Settings.Msis.Count+" reinstall from their own installer package, "+Settings.Copies.Count+" copied ("+(copyBytes/1048576.0).ToString("N0")+" MiB), "+decisions.Count(d=>d.Action=="covered")+" covered by bundled installers, "+decisions.Count(d=>d.Action=="skip")+" not carried (reasons above); "+Settings.Drivers.Count+" driver package(s).");
  }
  // Progress while the backup waits: the app installer downloads have no count, the installed programs do
  // (so the step gets a bar and an ETA once the program inventory starts).
  internal volatile int ProgramsPlanned;internal int ProgramsDone;
  internal void Wait(ProgressTracker progress){
   if(!thread.IsAlive)return;if(progress!=null)progress.Stage("Collecting app installers for the backup");
   int reported=0;bool counted=false;
   while(!thread.Join(250)){
    if(progress==null)continue;progress.CheckCancellation();
    int planned=ProgramsPlanned;if(planned>0&&!counted){counted=true;progress.Stage("Collecting installed programs for the backup",planned,1,"programs");}
    if(counted){int done=Math.Min(planned,Thread.VolatileRead(ref ProgramsDone));if(done>reported){progress.Add(done-reported);reported=done;}}
   }
  }
  public void Dispose(){try{if(thread.IsAlive)thread.Join(TimeSpan.FromMinutes(1));}catch(Exception){}try{if(Directory.Exists(Temp))Directory.Delete(Temp,true);}catch(Exception){}}
  // After the program files are in the archive, their working copies (downloaded installers, registry and driver
  // exports) are deleted on a background thread, so the profile capture starts at once. Deleting them on the backup
  // thread held it for almost 4 minutes with nothing logged (endpoint protection scans each delete).
  internal Thread DisposeInBackground(Action<string> log)
  {
   try{if(thread.IsAlive)thread.Join(TimeSpan.FromMinutes(1));}catch(Exception){}
   string folder=Temp;if(!Directory.Exists(folder))return null;
   var cleaner=new Thread(delegate(){
    var clock=System.Diagnostics.Stopwatch.StartNew();long count=0,bytes=0;
    try{foreach(var f in new DirectoryInfo(folder).EnumerateFiles("*",SearchOption.AllDirectories)){count++;try{bytes+=f.Length;}catch(Exception){}}}catch(Exception){}
    try{Directory.Delete(folder,true);log("Program collection working files removed in the background: "+count+" file(s), "+(bytes/1048576.0).ToString("N1")+" MiB in "+(int)clock.Elapsed.TotalSeconds+" s.");}
    catch(Exception ex){log("WARNING: Program collection working files could not all be removed ("+ex.Message+"): "+folder);}
   }){IsBackground=true,Priority=ThreadPriority.BelowNormal,Name="Program working-file cleanup"};
   cleaner.Start();return cleaner;
  }
 }
}
