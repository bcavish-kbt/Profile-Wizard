using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Diagnostics;
using System.Collections.Generic;
using System.Security.Principal;
using System.Text.RegularExpressions;
namespace ProfileWizard {
 internal static class DesktopInstallPlan {
  internal const int UnattendedTimeoutMinutes=30;
  internal static void CaptureIds(ApplicationSnapshot snapshot,IEnumerable<Profile> selected,Action<string> log){
   string account=WindowsIdentity.GetCurrent().User.Value,home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
   bool sourceUser=selected.Any(p=>p.Sid==account&&String.Equals(Path.GetFullPath(p.Path).TrimEnd('\\'),home.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase));
   string temporary=Path.Combine(Path.GetTempPath(),"ProfileWizard-desktop-"+Guid.NewGuid().ToString("N")+".json");
   try{var command=new ProcessStartInfo(ApplicationTransfer.Winget(),"export --source winget --output "+Migration.Quote(temporary)+" --disable-interactivity"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
    using(var process=Process.Start(command)){var output=process.StandardOutput.ReadToEndAsync();var errors=process.StandardError.ReadToEndAsync();if(!process.WaitForExit(60000)){try{process.Kill();}catch{}throw new IOException("App matching exceeded 60 seconds. Export a source app list from Applications if needed.");}if(process.ExitCode!=0)throw new IOException("WinGet could not export without prompting. Use Applications → App list → Export to review source agreements.");string detail=output.GetAwaiter().GetResult()+errors.GetAwaiter().GetResult();if(detail.Length>4000)detail=detail.Substring(detail.Length-4000);snapshot.Notes.Add("WinGet source export output (matching may be incomplete): "+detail);}
    var skippedIds=new List<string>();var exported=ApplicationTransfer.ReadWinget(temporary,skippedIds).Where(p=>p.Source=="winget").ToList();
    foreach(var tool in exported.Where(p=>SystemTool(p.Id)).ToList()){exported.Remove(tool);log("APP BUNDLE: "+tool.Id+" not carried: "+SystemToolReason+".");}
    if(skippedIds.Count>0){snapshot.Notes.Add("WinGet IDs not usable for reinstall: "+String.Join(", ",skippedIds.Take(20)));log("WARNING: Desktop app reinstall plan skipped "+skippedIds.Count+" unusable WinGet ID(s): "+String.Join(", ",skippedIds.Take(20)));}
    if(sourceUser){snapshot.Reinstall=exported;snapshot.Notes.Add("Desktop reinstall IDs were matched automatically for the running source account and machine. They are installer references, not bundled program binaries. Unmatched software still needs its vendor installer; other selected users' private registrations may be absent.");log("Desktop app reinstall plan: "+snapshot.Reinstall.Count+" matched desktop package IDs. Store packages excluded; unmatched vendor applications remain in the inventory.");return;}
    // Running as a technician account: keep machine-wide apps. The source user's per-user apps are inside the
    // profile (for example AppData\Local\Programs) and travel with it; the running account's own per-user apps are removed.
    try{snapshot.Reinstall=WithoutUserScope(exported,Winget("list --scope user --source winget --disable-interactivity",60000));snapshot.Notes.Add("Machine-wide desktop apps were matched while running as another account than the source user. Per-user apps inside the profile travel with the profile files. The source user's Store apps are not matched.");}
    catch(Exception ex){snapshot.Reinstall=exported;snapshot.Notes.Add("The running account's own user-only apps could not be separated ("+ex.Message+"); the plan may include a few of them.");log("WARNING: Desktop app reinstall plan may include user-only apps of the running account: "+ex.Message);}
    log("Desktop app reinstall plan: "+snapshot.Reinstall.Count+" machine-wide package IDs matched while running as another account than the source user ("+(exported.Count-snapshot.Reinstall.Count)+" user-only IDs of the running account excluded). Per-user apps travel with the profile.");
   }catch(Exception ex){snapshot.Notes.Add("Automatic desktop app matching unavailable: "+ex.Message);log("WARNING: Desktop app reinstall matching unavailable: "+ex.Message);}finally{try{File.Delete(temporary);}catch(IOException){}catch(UnauthorizedAccessException){}}
  }
  // Removes IDs that WinGet lists as user-scope installs of the running account. A truncated table cell
  // (ending in an ellipsis) removes every ID that starts with it, which errs towards not installing.
  internal static List<ReinstallPackage> WithoutUserScope(IEnumerable<ReinstallPackage> exported,string userList){
   var tokens=new HashSet<string>(Regex.Split(userList??"",@"\s+").Where(t=>t.Length>0),StringComparer.OrdinalIgnoreCase);
   var truncated=tokens.Where(t=>t.EndsWith("…",StringComparison.Ordinal)).Select(t=>t.TrimEnd('…')).Where(t=>t.Length>=3).ToList();
   return exported.Where(p=>!tokens.Contains(p.Id)&&!truncated.Any(t=>p.Id.StartsWith(t,StringComparison.OrdinalIgnoreCase))).ToList();
  }
  static string Winget(string arguments,int timeout){
   var command=new ProcessStartInfo(ApplicationTransfer.Winget(),arguments){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8};
   using(var process=Process.Start(command)){var output=process.StandardOutput.ReadToEndAsync();var errors=process.StandardError.ReadToEndAsync();if(!process.WaitForExit(timeout)){try{process.Kill();}catch{}throw new IOException("WinGet did not answer within "+(timeout/1000)+" seconds");}process.WaitForExit();if(process.ExitCode!=0)throw new IOException("WinGet exit 0x"+unchecked((uint)process.ExitCode).ToString("X8"));errors.GetAwaiter().GetResult();return output.GetAwaiter().GetResult();}
  }
  internal static System.Windows.Forms.DialogResult Review(System.Windows.Forms.Form owner,IEnumerable<ReinstallPackage> packages,Action<System.Windows.Forms.Form> preview=null){bool ignored;return Review(owner,packages,preview,false,out ignored);}
  internal static System.Windows.Forms.DialogResult Review(System.Windows.Forms.Form owner,IEnumerable<ReinstallPackage> packages,Action<System.Windows.Forms.Form> preview,bool unattendedDefault,out bool unattended){
   using(var form=new System.Windows.Forms.Form {Text="Review desktop app restoration",StartPosition=System.Windows.Forms.FormStartPosition.CenterParent,Font=new System.Drawing.Font(UiTypography.Family,10)}){
    var layout=new System.Windows.Forms.TableLayoutPanel {Dock=System.Windows.Forms.DockStyle.Fill,Padding=new System.Windows.Forms.Padding(16),ColumnCount=1,RowCount=4};layout.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent,100));layout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));layout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent,100));layout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));layout.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.AutoSize));
    var items=packages.ToList();layout.Controls.Add(new System.Windows.Forms.Label {Text=items.Count+" matched desktop installers run in the background, one at a time, while the profile restores.\nWinGet requests machine scope and skips upgrades of existing installations. Unmatched apps require vendor setup; per-user apps travel with the profile. After the restore, every desktop and taskbar shortcut is checked. Cancelling the restore stops further installs but does not undo completed ones.",AutoSize=true,Dock=System.Windows.Forms.DockStyle.Fill},0,0);
    layout.Controls.Add(new System.Windows.Forms.TextBox {Name="DesktopInstallIds",Text=String.Join(Environment.NewLine,items.Select(p=>p.Id+" · "+p.Source)),Multiline=true,ReadOnly=true,WordWrap=false,ScrollBars=System.Windows.Forms.ScrollBars.Both,Dock=System.Windows.Forms.DockStyle.Fill},0,1);
    var silent=new DarkCheckBox {Name="DesktopInstallUnattended",Text="Install unattended: silent installers, and WinGet accepts each package's license agreement (each install limited to "+UnattendedTimeoutMinutes+" minutes)",AutoSize=true,Checked=unattendedDefault,Margin=new System.Windows.Forms.Padding(0,8,0,4)};layout.Controls.Add(silent,0,2);
    var footer=new System.Windows.Forms.FlowLayoutPanel {Dock=System.Windows.Forms.DockStyle.Fill,AutoSize=true,WrapContents=true};int index=0;foreach(var pair in new[]{new {Text="Restore apps + profile",Result=System.Windows.Forms.DialogResult.Yes},new {Text="Profile files only",Result=System.Windows.Forms.DialogResult.No},new {Text="Cancel",Result=System.Windows.Forms.DialogResult.Cancel}}){var button=new DarkButton {Name="DesktopInstallChoice"+index,Text=pair.Text,AutoSize=true,AutoSizeMode=System.Windows.Forms.AutoSizeMode.GrowAndShrink,Padding=new System.Windows.Forms.Padding(10,6,10,6),DialogResult=pair.Result};footer.Controls.Add(button);if(index==0){button.Tag="primary";form.AcceptButton=button;}if(index==2)form.CancelButton=button;index++;}layout.Controls.Add(footer,0,3);form.Controls.Add(layout);DarkTheme.Apply(form);UiTypography.SizeDialog(form,900,650,760,480);
    System.Windows.Forms.DialogResult result;if(preview!=null){preview(form);result=form.DialogResult;}else result=form.ShowDialog(owner);unattended=silent.Checked;return result;
   }
  }
  internal static ProcessStartInfo Command(string tool,ReinstallPackage item,bool unattended=false){ApplicationTransfer.ValidatePackage(item);if(item.Source!="winget")throw new IOException("Bulk desktop restoration excludes Store packages.");var command=ApplicationTransfer.InstallCommand(tool,item,true,unattended);command.Arguments+=" --no-upgrade";return command;}
  // Windows upgrade and servicing tools: their silent install upgrades or reinstalls Windows itself (the Windows 11
  // Installation Assistant restarted a new PC in the middle of a restore). Never carried, never installed.
  static readonly Regex SystemTools=new Regex(@"\AMicrosoft\.(WindowsInstallationAssistant|Windows1[01]InstallationAssistant|UpdateAssistant|Windows10UpdateAssistant|Windows10Upgrade|WindowsUpdateAssistant|MediaCreationTool|WindowsMediaCreationTool|Windows1[01]MediaCreationTool|WindowsPCHealthCheck)\z",RegexOptions.IgnoreCase);
  internal static bool SystemTool(string id){return SystemTools.IsMatch(id??"");}
  internal const string SystemToolReason="a Windows upgrade tool; installing it silently would upgrade or reinstall Windows, so it is never carried";
  internal static List<ReinstallPackage> Desktop(IEnumerable<ReinstallPackage> packages){var all=packages.ToList();foreach(var item in all)ApplicationTransfer.ValidatePackage(item);return all.Where(p=>p.Source=="winget"&&!SystemTool(p.Id)).GroupBy(p=>p.Id,StringComparer.OrdinalIgnoreCase).Select(g=>g.First()).ToList();}
  internal static string Describe(ReinstallPackage item,int code,out bool warning){
   uint value=unchecked((uint)code);warning=false;
   if(code==0)return item.Id+": installer command completed; launch/settings still need checking";
   if(value==0x8A150061u)return item.Id+": already installed; launch/settings still need checking";
   if(value==0x8A150109u)return item.Id+": installed; restart the PC to finish; launch/settings still need checking";
   if(value==0x8A150014u)return item.Id+": no machine-wide installer is available. Per-user apps travel with the profile files; the shortcut check after restore shows whether it opens";
   warning=true;return item.Id+": not installed: "+MachineItems.WingetReason(value)+(value==0x8A15000Fu?". Connect to the internet, then use Recovery > Retry failed apps, or install it from the vendor":"");
  }
  static int Launch(ref string tool,ReinstallPackage item,bool unattended){
   if(tool==null)tool=ApplicationTransfer.Winget();var command=Command(tool,item,unattended);
   using(var process=Process.Start(command)){
    if(!unattended){process.WaitForExit();return process.ExitCode;}
    if(process.WaitForExit(UnattendedTimeoutMinutes*60000))return process.ExitCode;
    try{using(var kill=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"taskkill.exe"),"/PID "+process.Id+" /T /F"){UseShellExecute=false,CreateNoWindow=true}))kill.WaitForExit(30000);}catch(Exception){}
    throw new IOException("the installer did not finish within "+UnattendedTimeoutMinutes+" minutes and was stopped; install it manually");
   }
  }
  internal static string InstallOne(ReinstallPackage item,Func<ReinstallPackage,int> launch,ref string tool,bool unattended,Action<string> log){bool failed;return InstallOne(item,launch,ref tool,unattended,log,out failed);}
  internal static string InstallOne(ReinstallPackage item,Func<ReinstallPackage,int> launch,ref string tool,bool unattended,Action<string> log,out bool failed){
   string message;bool warning;
   try{int code=launch!=null?launch(item):Launch(ref tool,item,unattended);message=Describe(item,code,out warning);}catch(Exception ex){message=item.Id+": not installed: "+ex.Message;warning=true;}
   log((warning?"WARNING: DESKTOP APP: ":"DESKTOP APP: ")+message);failed=warning;return message;
  }
  internal static List<string> Run(IEnumerable<ReinstallPackage> packages,Action<string> log,ProgressTracker progress,Func<ReinstallPackage,int> launch=null,bool unattended=false){
   var desktop=Desktop(packages);var results=new List<string>();
   if(progress!=null)progress.Stage("Installing reviewed desktop applications",desktop.Count,1,"apps");string tool=null;
   foreach(var item in desktop){if(progress!=null)progress.CheckCancellation();using(progress==null?null:progress.FinishCurrentFile()){
    results.Add(InstallOne(item,launch,ref tool,unattended,log));if(progress!=null)progress.Add(1);
   }}if(progress!=null)progress.CheckCancellation();return results;
  }
 }

 // Runs the restore's app installs on their own thread, one at a time (Windows Installer allows one install
 // at a time), while the profile unpacks. Apps with an installer bundled in the backup install from it with no
 // internet; others (and bundled ones that cannot run silently) install through WinGet, with their installers downloaded
 // while earlier apps install (see DownloadAhead). Windows features follow.
 internal sealed class BackgroundInstalls {
  readonly List<ReinstallPackage> items;readonly Func<ReinstallPackage,int> launch;readonly bool unattended;readonly Action<string> log;
  readonly MachineSettings machine;readonly ManualResetEvent extras=new ManualResetEvent(false);volatile string extrasRoot;
  readonly Thread thread;readonly object gate=new object();readonly List<string> results=new List<string>();
  int completed;volatile bool stopRequested;bool wingetOffline;
  readonly DownloadAhead ahead;readonly HashSet<string> succeeded=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
  // Test hooks: run a bundled installer command; run or query DISM.
  internal Func<string,ProcessStartInfo,int> RunBundled;internal Func<string,bool> ProductInstalled;internal Func<string,int> DismRun;internal Func<string,string> DismQuery;
  // Test hooks for downloading ahead: download one installer; list what is already on this PC.
  internal DownloadAhead.Downloader DownloadInstaller;internal Func<IEnumerable<string>> InstalledNow;
  internal BackgroundInstalls(IEnumerable<ReinstallPackage> packages,bool unattended,Action<string> log,Func<ReinstallPackage,int> launch=null,MachineSettings machine=null,Action<BackgroundInstalls> configure=null){
   items=DesktopInstallPlan.Desktop(packages);this.unattended=unattended;this.log=log;this.launch=launch;this.machine=machine;
   if(machine!=null)foreach(var app in machine.Apps)if(!DesktopInstallPlan.SystemTool(app.Id)&&!items.Any(i=>String.Equals(i.Id,app.Id,StringComparison.OrdinalIgnoreCase)))items.Add(new ReinstallPackage{Id=app.Id,Source="winget"});
   // Backups made before v0.61.13 may carry one: skipped here, and said so.
   foreach(string id in packages.Select(p=>p.Id).Concat(machine==null?new string[0]:machine.Apps.Select(a=>a.Id)).Where(DesktopInstallPlan.SystemTool).Distinct(StringComparer.OrdinalIgnoreCase))log("DESKTOP APP: "+id+": not installed: "+DesktopInstallPlan.SystemToolReason+".");
   // Runtimes first (stable order otherwise), so apps that depend on VC++ or the MSIX frameworks find them.
   items=items.OrderBy(i=>MachineItems.Framework(i.Id)?0:1).ToList();
   if(configure!=null)configure(this);
   var online=items.Where(i=>BundleFor(i.Id)==null).Select(i=>i.Id).ToList();
   if(unattended&&items.Count>1&&online.Count>0&&(launch==null||DownloadInstaller!=null))ahead=new DownloadAhead(online,log,DownloadInstaller,InstalledNow);
   thread=new Thread(Loop){IsBackground=true,Name="Desktop app installs"};
   log("Desktop app installs started in the background: "+items.Count+" package(s) ("+Bundled+" from installers in the backup), "+(machine==null?0:machine.Msis.Count)+" installer package(s) and "+(machine==null?0:machine.Copies.Count)+" copied program(s) from the old PC, "+(machine==null?0:machine.Drivers.Count)+" driver package(s), "+FeatureCount+" Windows feature(s), "+(unattended?"unattended":"interactive")+", while the profile restores.");
   thread.Start();
  }
  int Bundled{get{return machine==null?0:items.Count(i=>BundleFor(i.Id)!=null);}}
  int FeatureCount{get{return machine==null?0:machine.Capabilities.Count+machine.Features.Count;}}
  BundledApp BundleFor(string id){return machine==null?null:machine.Apps.FirstOrDefault(a=>String.Equals(a.Id,id,StringComparison.OrdinalIgnoreCase));}
  int CarriedCount{get{return machine==null?0:machine.Msis.Count+machine.Copies.Count+machine.Drivers.Count;}}
  internal int Total{get{return items.Count+CarriedCount+FeatureCount;}}
  bool WaitForExtras(){while(!extras.WaitOne(500))if(stopRequested)return false;return !stopRequested&&extrasRoot!=null;}
  internal int Completed{get{return Interlocked.CompareExchange(ref completed,0,0);}}
  internal bool Done{get{return !thread.IsAlive;}}
  internal List<string> Results{get{lock(gate)return results.ToList();}}
  // The unpack calls this once the backup's machine items are on disk (idempotent).
  internal void ExtrasReady(string root){if(extrasRoot==null)extrasRoot=root;extras.Set();}
  // What this run installed or found in place, and what is left for Retry failed apps.
  void Succeed(string name){lock(gate)succeeded.Add(name);if(ahead!=null)ahead.Installed(name);}
  internal bool Succeeded(string name){lock(gate)return succeeded.Contains(name);}
  internal RetryList Unfinished(){
   var list=new RetryList();list.Apps.AddRange(items.Select(i=>i.Id).Where(id=>!Succeeded(id)));
   if(machine!=null){list.Capabilities.AddRange(machine.Capabilities.Where(name=>!Succeeded(name)));list.Features.AddRange(machine.Features.Where(name=>!Succeeded(name)));}
   return list;
  }
  void Record(string message){lock(gate)results.Add(message);Interlocked.Increment(ref completed);}
  void Loop(){
   var clock=Stopwatch.StartNew();string tool=null;
   try{
    // Drivers first, so copied programs find their devices.
    if(machine!=null&&machine.Drivers.Count>0&&WaitForExtras())foreach(var driver in machine.Drivers){if(stopRequested)break;string line;try{line=InstalledApps.RestoreDriver(extrasRoot,driver,log);}catch(Exception ex){line=driver.Provider+" driver: not added ("+ex.Message+")";log("WARNING: DRIVER: "+line);}Record(line);}
    foreach(var item in items){
     if(stopRequested)break;var bundle=BundleFor(item.Id);string message=null;bool failed=false;
     if(bundle!=null){while(!extras.WaitOne(500))if(stopRequested)break;if(stopRequested)break;message=InstallFrom(extrasRoot,bundle,true);}
     else if(ahead!=null){var ready=ahead.Take(item.Id,()=>stopRequested);if(stopRequested)break;if(ready!=null)message=InstallFrom(ahead.Root,ready,false);ahead.Release(item.Id);}
     if(message==null&&wingetOffline){message=item.Id+": not installed: no internet connection for WinGet (skipped; once the PC is online, use Recovery > Retry failed apps)";failed=true;log("WARNING: DESKTOP APP: "+message);}
     if(message==null){
      message=DesktopInstallPlan.InstallOne(item,launch,ref tool,unattended,log,out failed);
      // One "can't read its source" answer means the PC is offline: each further WinGet try would spend 5-40 s failing.
      if(message.IndexOf(MachineItems.WingetReason(0x8A15000Fu),StringComparison.Ordinal)>=0){wingetOffline=true;log("DESKTOP APP: WinGet can't reach its package source (no internet), so the remaining WinGet installs are skipped. The installers inside the backup still run.");}
     }
     if(!failed)Succeed(item.Id);Record(message);
    }
    if(ahead!=null)ahead.Stop();
    // Programs taken from the old PC: its own complete installer packages, then direct copies of everything else.
    if(machine!=null&&(machine.Msis.Count>0||machine.Copies.Count>0)&&WaitForExtras()){
     foreach(var package in machine.Msis){if(stopRequested)break;Record(InstallCached(package));}
     foreach(var app in machine.Copies){if(stopRequested)break;string line;try{line=InstalledApps.Restore(extrasRoot,app,log);}catch(Exception ex){line=app.Name+": not copied ("+ex.Message+")";log("WARNING: APP COPY: "+line);}Record(line);}
    }
    if(!stopRequested)InstallFeatures();
   }
   catch(Exception ex){log("WARNING: DESKTOP APP: background installs stopped: "+ex.Message);}
   finally{if(ahead!=null)ahead.Stop();}
   int finished=Completed;log("Desktop app installs: "+finished+" of "+Total+" processed in "+ProgressStatus.Duration(clock.Elapsed)+(finished<Total?"; "+(Total-finished)+" not started because the restore stopped.":"."));
  }
  string InstallCached(CachedInstaller package){
   try{
    if(MachineItems.ProductInstalled(package.ProductCode)){string already=package.Name+": already installed";log("DESKTOP APP: "+already);return already;}
    string installer=MachineItems.PlainPath(Migration.Inside(extrasRoot,package.Installer));
    var command=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"msiexec.exe"),"/i "+Migration.Quote(installer)+" /quiet /norestart REBOOT=ReallySuppress MSIRESTARTMANAGERCONTROL=Disable ALLUSERS=1"){UseShellExecute=false,CreateNoWindow=true};
    int code=RunBundled!=null?RunBundled(package.Name,command):RunInstaller(command);var outcome=MachineItems.Classify(code,new InstallerInfo());
    string message=package.Name+" "+package.Version+": "+(outcome==MachineItems.Outcome.Failed?"not installed (installer package from the old PC, exit "+code+")":(outcome==MachineItems.Outcome.AlreadyInstalled?"already installed":"installed offline from the old PC's installer package")+(outcome==MachineItems.Outcome.Restart?"; restart the PC to finish":"")+"; launch/settings still need checking");
    log((outcome==MachineItems.Outcome.Failed?"WARNING: DESKTOP APP: ":"DESKTOP APP: ")+message);return message;
   }catch(Exception ex){string failed=package.Name+": not installed ("+ex.Message+")";log("WARNING: DESKTOP APP: "+failed);return failed;}
  }
  // Returns the result line, or null when WinGet should install the app instead.
  // root holds the unpacked backup (bundled) or the installers downloaded ahead.
  string InstallFrom(string root,BundledApp app,bool bundled){
   string kind=bundled?"bundled":"downloaded";
   try{
    if(root==null){log("DESKTOP APP: "+app.Id+": the backup's installers are not available; installing through WinGet.");return null;}
    string installer=Migration.Inside(root,app.Installer),manifest=Migration.Inside(root,app.Manifest);
    if(!File.Exists(installer)||!File.Exists(manifest)){log("WARNING: DESKTOP APP: "+app.Id+": "+kind+" installer missing; installing through WinGet.");return null;}
    string text=File.ReadAllText(manifest),needs=bundled?null:MachineItems.NeedsWinget(text,ahead.Present);
    if(needs!=null){log("DESKTOP APP: "+app.Id+": downloaded installer not used ("+needs+"); installing through WinGet.");return null;}
    var info=MachineItems.ParseInstallerManifest(text);
    if(ProductInstalled!=null?ProductInstalled(info.ProductCode):MachineItems.ProductInstalled(info.ProductCode)){string already=app.Id+": already installed; "+kind+" installer not needed";log("DESKTOP APP: "+already);return already;}
    string reason;var command=MachineItems.BundledCommand(installer,info,out reason);
    if(command==null){log("DESKTOP APP: "+app.Id+": "+kind+" installer not used ("+reason+"); installing through WinGet.");return null;}
    int code=RunBundled!=null?RunBundled(app.Id,command):RunInstaller(command);
    var outcome=MachineItems.Classify(code,info);
    if(outcome==MachineItems.Outcome.Failed){log("WARNING: DESKTOP APP: "+app.Id+": "+kind+" installer exit "+code+" (0x"+unchecked((uint)code).ToString("X8")+"); trying WinGet.");return null;}
    string message=app.Id+" "+app.Version+": "+(outcome==MachineItems.Outcome.AlreadyInstalled?"already installed":bundled?"installed from the backup (offline)":"installed")+(outcome==MachineItems.Outcome.Restart?"; restart the PC to finish":"")+"; launch/settings still need checking";
    log("DESKTOP APP: "+message);return message;
   }catch(Exception ex){log("WARNING: DESKTOP APP: "+app.Id+": "+kind+" install failed ("+ex.Message+"); trying WinGet.");return null;}
  }
  static int RunInstaller(ProcessStartInfo command){
   using(var process=Process.Start(command)){
    if(process.WaitForExit(DesktopInstallPlan.UnattendedTimeoutMinutes*60000))return process.ExitCode;
    MachineItems.KillTree(process.Id);return -1;
   }
  }
  void InstallFeatures(){
   if(FeatureCount==0)return;string dism=Path.Combine(Environment.SystemDirectory,"dism.exe");
   Func<string,string> query=DismQuery??delegate(string arguments){string output;MachineItems.RunHidden(dism,arguments,5*60000,out output);return output;};
   Func<string,int> run=DismRun??delegate(string arguments){string output;return MachineItems.RunHidden(dism,arguments,30*60000,out output);};
   HashSet<string> haveCaps=new HashSet<string>(StringComparer.OrdinalIgnoreCase),haveFeatures=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
   try{if(machine.Capabilities.Count>0)foreach(var row in MachineItems.TableRows(query("/English /Online /Get-Capabilities /Format:Table")))if(String.Equals(row.Value,"Installed",StringComparison.OrdinalIgnoreCase))haveCaps.Add(row.Key);
    if(machine.Features.Count>0)foreach(var row in MachineItems.TableRows(query("/English /Online /Get-Features /Format:Table")))if(String.Equals(row.Value,"Enabled",StringComparison.OrdinalIgnoreCase))haveFeatures.Add(row.Key);}
   catch(Exception ex){log("WARNING: WINDOWS FEATURE: current state unknown ("+ex.Message+"); adding all listed features.");}
   // Optional capabilities (RSAT and similar) download from Windows Update. When WSUS or policy blocks that
   // (0x800F0954), Windows Update can't be reached (0x80240438, as in report 20261207-084327) or no source is available (0x800F081F), the first attempt waits minutes before failing and every
   // other capability fails the same way, so the rest are skipped with the reason.
   int blocked=0;
   foreach(string name in machine.Capabilities){if(stopRequested)return;
    if(blocked!=0&&!haveCaps.Contains(name)){string reason=name+": not added (skipped: Windows Update or WSUS blocked the previous optional feature, DISM exit "+blocked+")";log("WARNING: WINDOWS FEATURE: "+reason);Record(reason);continue;}
    int last=0;Record(Feature(name,haveCaps.Contains(name),()=>{last=run("/English /Online /Add-Capability /CapabilityName:"+name+" /NoRestart /Quiet");return last;}));
    if(CapabilitySourceBlocked(last))blocked=last;}
   foreach(string name in machine.Features){if(stopRequested)return;Record(Feature(name,haveFeatures.Contains(name),()=>run("/English /Online /Enable-Feature /FeatureName:"+name+" /All /NoRestart /Quiet")));}
  }
  // 0x80240438 Windows Update endpoint unreachable (the report: -2145123272), 0x8024402C no connection, 0x800F0954
  // WSUS/policy blocks optional features, 0x800F081F no source, 0x800F0950 the feature's files could not be obtained
  // (report 20261207-094625: -2146498224 for every RSAT tool).
  internal static bool CapabilitySourceBlocked(int code){switch(unchecked((uint)code)){case 0x80240438u:case 0x8024402Cu:case 0x800F0954u:case 0x800F081Fu:case 0x800F0950u:return true;default:return false;}}
  string Feature(string name,bool present,Func<int> add){
   string message;
   if(present){message=name+": already on this PC";Succeed(name);}
   else try{int code=add();message=name+(code==0?": added":code==3010?": added; restart the PC to finish":": not added (DISM exit "+code+"; Windows Update or WSUS may need to allow optional features)");if(code!=0&&code!=3010){log("WARNING: WINDOWS FEATURE: "+message);return message;}Succeed(name);}
   catch(Exception ex){message=name+": not added ("+ex.Message+")";log("WARNING: WINDOWS FEATURE: "+message);return message;}
   log("WINDOWS FEATURE: "+message);return message;
  }
  // Waits for the remaining installs with progress. Cancellation is honoured between checks; the caller's
  // Abandon (in its finally block) then lets the current installer finish and starts no more.
  internal List<string> Finish(ProgressTracker progress){
   if(Done||progress==null){thread.Join();return Results;}
   progress.Stage("Finishing app installs and Windows features ("+Completed+" of "+Total+" done)",Total,1,"apps");
   int shown=0;
   while(!thread.Join(250)){progress.CheckCancellation();int now=Completed;if(now>shown){progress.Add(now-shown);shown=now;}}
   if(Completed>shown)progress.Add(Completed-shown);
   return Results;
  }
  internal void Abandon(){
   if(Done)return;stopRequested=true;extras.Set();log("Desktop app installs: waiting for the current installer to finish; remaining installs will not start.");thread.Join();
  }
 }
}
