using System;using System.IO;using System.Linq;using System.Threading;using System.Diagnostics;using System.Collections.Generic;using System.Windows.Forms;using ProfileWizard;
static class AppRestoreTests {
 static int count;static void Check(bool ok,string label){if(!ok)throw new Exception("FAIL "+label);Console.WriteLine("PASS "+label);count++;}
 static List<ReinstallPackage> Packages(params string[] ids){return ids.Select(i=>new ReinstallPackage {Id=i,Source="winget"}).ToList();}
 [STAThread]static void Main(){
  string root=Path.Combine(Path.GetTempPath(),"pw-apprestore-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
  try{
   // Install commands
   var pkg=Packages("Example.App")[0];
   var silent=ApplicationTransfer.InstallCommand(@"C:\verified\winget.exe",pkg,true,true);
   Check(silent.Arguments.Contains("--silent")&&silent.Arguments.Contains("--accept-package-agreements")&&silent.Arguments.Contains("--accept-source-agreements")&&silent.Arguments.Contains("--disable-interactivity")&&silent.Arguments.Contains("--scope machine")&&!silent.Arguments.Contains("--interactive"),"unattended command is silent, machine scope, and accepts agreements");
   Check(!silent.UseShellExecute&&silent.CreateNoWindow,"unattended command runs without a window");
   var interactive=ApplicationTransfer.InstallCommand(@"C:\verified\winget.exe",pkg,true);
   Check(interactive.Arguments.Contains("--interactive")&&!interactive.Arguments.Contains("accept-")&&!interactive.Arguments.Contains("--silent")&&interactive.UseShellExecute,"interactive command is unchanged and accepts nothing");
   Check(DesktopInstallPlan.Command(@"C:\verified\winget.exe",pkg,true).Arguments.Contains("--no-upgrade"),"unattended desktop restore command skips upgrades");
   bool rejected=false;try{ApplicationTransfer.InstallCommand("w.exe",new ReinstallPackage {Id="Bad\" --force",Source="winget"},true,true);}catch(IOException){rejected=true;}Check(rejected,"unattended command validates the package ID");

   // Exit codes
   bool warning;
   DesktopInstallPlan.Describe(pkg,0,out warning);Check(!warning,"exit 0 is success");
   string text=DesktopInstallPlan.Describe(pkg,unchecked((int)0x8A150014u),out warning);Check(!warning&&text.Contains("Per-user apps travel"),"no machine-wide installer is explained, not a failure");
   text=DesktopInstallPlan.Describe(pkg,unchecked((int)0x8A150109u),out warning);Check(!warning&&text.Contains("restart"),"restart-required install is reported as installed");
   DesktopInstallPlan.Describe(pkg,1603,out warning);Check(warning,"other exit codes are warnings");

   // User-scope filtering (technician account)
   var exported=Packages("Org.LineOfBusiness","Google.Chrome","Microsoft.VisualStudioCode","Long.PackageIdentifierName","Zoom.Zoom");
   string userList="Name   Id   Version   Source\r\n---------\r\nVS Code  microsoft.visualstudiocode  1.0  winget\r\nSomething  Long.Package\u2026  2.0  winget\r\nZoom  Zoom.Zoom  6.0  winget\r\n";
   var kept=DesktopInstallPlan.WithoutUserScope(exported,userList).Select(p=>p.Id).ToList();
   Check(kept.SequenceEqual(new[]{"Org.LineOfBusiness","Google.Chrome"}),"running account's user-scope IDs are removed (case-insensitive, truncated cells by prefix)");
   Check(DesktopInstallPlan.WithoutUserScope(exported,"").Count==5,"empty user list keeps every machine package");
   Check(DesktopInstallPlan.WithoutUserScope(Packages("Zoom.ZoomRooms"),"Zoom  Zoom.Zoom  6.0").Count==1,"whole-ID matching does not drop similar IDs");

   // Background installs run without blocking the caller
   var log=new List<string>();Action<string> logger=m=>{lock(log)log.Add(m);};
   var order=new List<string>();var clock=Stopwatch.StartNew();
   var runner=new BackgroundInstalls(Packages("A.One","B.Two","A.One","C.Three"),true,logger,item=>{Thread.Sleep(150);lock(order)order.Add(item.Id);return 0;});
   Check(clock.ElapsedMilliseconds<100,"starting background installs returns immediately ("+clock.ElapsedMilliseconds+" ms)");
   Thread.Sleep(50);Check(!runner.Done,"installs continue while the caller works");
   var tracker=new ProgressTracker();var results=runner.Finish(tracker);
   Check(order.SequenceEqual(new[]{"A.One","B.Two","C.Three"})&&results.Count==3&&runner.Completed==3,"background installs run once each, in order, one at a time");
   Check(tracker.Snapshot().UnitLabel=="apps"&&tracker.Snapshot().Completed==3,"waiting for installs reports progress in apps");
   lock(log)Check(log.Any(m=>m.StartsWith("Desktop app installs started"))&&log.Any(m=>m.Contains("3 of 3 processed")),"start and finish are logged");
   runner.Abandon();Check(runner.Done,"abandon after finish is a no-op");

   // Finished before the caller waits
   // Offline: after WinGet's first "can't read its source" (0x8A15000F), the remaining WinGet installs are skipped.
   var offlineLog=new List<string>();int offlineTries=0;
   var offline=new BackgroundInstalls(Packages("O.One","O.Two","O.Three"),true,line=>{lock(offlineLog)offlineLog.Add(line);},item=>{Interlocked.Increment(ref offlineTries);return unchecked((int)0x8A15000Fu);});
   var offlineResults=offline.Finish(null);
   Check(offlineTries==1&&offlineResults.Count==3&&offlineResults.Skip(1).All(r=>r.Contains("skipped"))&&offlineLog.Any(l=>l.Contains("remaining WinGet installs are skipped")),"offline, WinGet is tried once and the rest are skipped with a clear reason");
   int onlineTries=0;var online=new BackgroundInstalls(Packages("N.One","N.Two"),true,delegate{},item=>{Interlocked.Increment(ref onlineTries);return unchecked((int)0x8A150010u);});online.Finish(null);
   Check(onlineTries==2,"other WinGet failures don't stop the remaining installs");
   var quick=new BackgroundInstalls(Packages("Q.One"),false,delegate{},item=>0);Thread.Sleep(200);Check(quick.Finish(new ProgressTracker()).Count==1,"finish returns at once when installs are already done");

   // A failing installer does not stop the others
   log.Clear();var failing=new BackgroundInstalls(Packages("F.Bad","F.Good"),true,logger,item=>{if(item.Id=="F.Bad")throw new IOException("boom");return 0;});failing.Finish(null);
   lock(log)Check(log.Any(m=>m.StartsWith("WARNING: DESKTOP APP: F.Bad: not installed: boom"))&&log.Any(m=>m.StartsWith("DESKTOP APP: F.Good")),"one failing installer is reported and the next still runs");

   // Restore stops: the current installer finishes, no new ones start
   log.Clear();int running=0,started=0;
   var stopping=new BackgroundInstalls(Packages("S.1","S.2","S.3","S.4","S.5"),true,logger,item=>{Interlocked.Increment(ref started);Interlocked.Increment(ref running);Thread.Sleep(200);Interlocked.Decrement(ref running);return 0;});
   Thread.Sleep(100);stopping.Abandon();
   Check(stopping.Done&&running==0,"abandon waits for the current installer to finish");
   Check(started<5&&stopping.Completed==started,"abandon starts no further installers ("+started+" of 5 started)");
   lock(log)Check(log.Any(m=>m.Contains("not started because the restore stopped")),"skipped installs are logged");

   // Cancellation while waiting
   var slow=new BackgroundInstalls(Packages("C.1","C.2","C.3"),true,delegate{},item=>{Thread.Sleep(300);return 0;});
   var cancelled=new ProgressTracker();cancelled.RequestCancel();bool threw=false;try{slow.Finish(cancelled);}catch(OperationCanceledException){threw=true;}
   slow.Abandon();Check(threw&&slow.Done&&slow.Completed<3,"cancelling while waiting stops further installs");

   // The user can sign in while apps are still installing: profile checks and the notice come before the wait, shortcuts after.
   var steps=new List<string>();Action<string> step=s=>{lock(steps)steps.Add(s);};string readyNotice=null;int doneAtReady=-1;
   var late=new BackgroundInstalls(Packages("L.1","L.2","L.3"),true,delegate{},item=>{Thread.Sleep(250);step("install "+item.Id);return 0;});
   RestoreFinish.Run(late,new ProgressTracker(),()=>{step("check");return true;},()=>step("store"),n=>{readyNotice=n;doneAtReady=late.Completed;step("ready");},r=>step("installed "+r.Count),()=>step("shortcuts"));
   Check(steps.IndexOf("check")<steps.IndexOf("store")&&steps.IndexOf("store")<steps.IndexOf("ready")&&steps.IndexOf("ready")<steps.IndexOf("install L.3")&&steps.IndexOf("install L.3")<steps.IndexOf("installed 3")&&steps.Last()=="shortcuts","the ready notice comes after the profile checks and before the last app; shortcuts are checked after it");
   Check(doneAtReady<3&&late.Completed==3&&readyNotice.Contains("of 3 done")&&readyNotice.Contains("Switch user")&&readyNotice.Contains("don't restart"),"the notice says how many apps are left and how to sign the user in safely");
   steps.Clear();var attention=new BackgroundInstalls(Packages("P.1"),true,delegate{},item=>{Thread.Sleep(200);return 0;});RestoreFinish.Run(attention,new ProgressTracker(),()=>false,()=>{},n=>step("ready"),r=>step("installed"),()=>step("shortcuts"));
   Check(steps.SequenceEqual(new[]{"installed","shortcuts"}),"no ready notice when a profile check needs attention, and the apps still finish");
   steps.Clear();var early=new BackgroundInstalls(Packages("E.1"),true,delegate{},item=>0);early.Finish(null);RestoreFinish.Run(early,new ProgressTracker(),()=>true,()=>{},n=>step("ready"),r=>step("installed"),()=>step("shortcuts"));
   RestoreFinish.Run(null,new ProgressTracker(),()=>true,()=>{},n=>step("ready"),r=>step("installed"),()=>step("shortcuts"));
   Check(steps.SequenceEqual(new[]{"installed","shortcuts","shortcuts"}),"no ready notice when the apps are already done or there are none");
   var stopAfter=new ProgressTracker();var stopLate=new BackgroundInstalls(Packages("X.1","X.2","X.3"),true,delegate{},item=>{Thread.Sleep(300);return 0;});bool stoppedLate=false;try{RestoreFinish.Run(stopLate,stopAfter,()=>true,()=>{},n=>stopAfter.RequestCancel(),r=>{},()=>{});}catch(OperationCanceledException){stoppedLate=true;}stopLate.Abandon();
   Check(stoppedLate&&stopLate.Completed<3,"Cancel after the notice only stops the remaining apps");

   // Installers that aren't in the backup download while earlier apps install
   const string Plain="PackageIdentifier: X.Y\nPackageVersion: 1.0\nInstallers:\n- InstallerType: inno\n";
   Func<string,string,string,string,BundledApp> put=(id,folder,relative,manifest)=>{Directory.CreateDirectory(folder);File.WriteAllText(Path.Combine(folder,"a.exe"),"x");File.WriteAllText(Path.Combine(folder,"a.yaml"),manifest);return new BundledApp{Id=id,Version="1.0",InstallerType="inno",Installer=relative+"\\a.exe",Manifest=relative+"\\a.yaml"};};
   var gate=new object();int downloading=0,most=0;string downloads=null;bool locked=true;var fetched=new List<string>();var launched=new List<string>();var ran=new List<string>();var firstDone=new ManualResetEvent(false);bool early2=false;
   DownloadAhead.Downloader fetch=delegate(string id,string folder,string relative,Func<bool> stopped,out string reason){
    reason=null;lock(gate){fetched.Add(id);most=Math.Max(most,++downloading);downloads=Path.GetDirectoryName(folder);locked&=Directory.GetAccessControl(downloads).AreAccessRulesProtected;if(!firstDone.WaitOne(0))early2=true;}
    Thread.Sleep(120);lock(gate)downloading--;if(id=="D.5"){reason="no installer";return null;}
    return put(id,folder,relative,id=="D.6"?Plain+"  Dependencies:\n    PackageDependencies:\n    - PackageIdentifier: Missing.Runtime\n":id=="D.7"?Plain+"  Dependencies:\n    PackageDependencies:\n    - PackageIdentifier: D.3\n":Plain);};
   log.Clear();var ahead=new BackgroundInstalls(Packages("D.1","D.2","D.3","D.4","D.5","D.6","D.7","D.8"),true,logger,item=>{lock(gate)launched.Add(item.Id);if(item.Id=="D.1"){Thread.Sleep(500);firstDone.Set();}return 0;},null,b=>{b.DownloadInstaller=fetch;b.InstalledNow=()=>{Thread.Sleep(50);return new[]{"d.2"};};b.ProductInstalled=code=>false;b.RunBundled=(id,cmd)=>{lock(gate)ran.Add(id+(File.Exists(cmd.FileName)?"":" (file missing)"));return 0;};});
   var aheadResults=ahead.Finish(null);
   Check(early2&&most>=2&&most<=DownloadAhead.Parallel,"later apps download while the first installs, at most three at a time");
   Check(ran.SequenceEqual(new[]{"D.3","D.4","D.7","D.8"}),"downloaded installers run one at a time, in order: "+String.Join(",",ran));
   Check(launched.SequenceEqual(new[]{"D.1","D.2","D.5","D.6"})&&!fetched.Contains("D.2"),"WinGet handles the first app, apps already here, failed downloads and apps that need something else first: "+String.Join(",",launched));
   Check(aheadResults.Count==8&&aheadResults.All(r=>!r.Contains("not installed"))&&ahead.Unfinished().Count==0,"every app is reported once, none as failed");
   Check(locked&&downloads!=null&&!Directory.Exists(downloads),"the download folder is protected while in use and deleted afterwards");
   int many=0,peak=0;var piled=new DownloadAhead(Enumerable.Range(1,20).Select(n=>"P."+n),logger,delegate(string id,string folder,string relative,Func<bool> stopped,out string reason){reason=null;lock(gate)peak=Math.Max(peak,++many);return put(id,folder,relative,Plain);},()=>new string[0],path=>Int64.MaxValue);
   Thread.Sleep(700);Check(peak==DownloadAhead.Ahead,"downloads stop six ahead of the installs");for(int n=1;n<=3;n++){piled.Take("P."+n,()=>false);piled.Release("P."+n);}Thread.Sleep(500);Check(peak==DownloadAhead.Ahead+3,"each finished install lets the next download start");piled.Stop();Check(!Directory.Exists(piled.Root),"stopping deletes what was downloaded");
   int tight=0;var full=new DownloadAhead(new[]{"T.1","T.2"},logger,delegate(string id,string folder,string relative,Func<bool> stopped,out string reason){reason=null;tight++;return null;},()=>new string[0],path=>DownloadAhead.MinimumFree-1);Thread.Sleep(300);Check(tight==0&&full.Take("T.1",()=>false)==null&&full.Take("T.2",()=>false)==null,"nothing is downloaded ahead when the drive is nearly full");full.Stop();
   var unknown=new DownloadAhead(new[]{"U.1"},logger,fetch,()=>{throw new IOException("list failed");});Thread.Sleep(200);Check(unknown.Take("U.1",()=>false)==null,"if WinGet can't list installed apps, installs work as before");unknown.Stop();
   var hanging=new BackgroundInstalls(Packages("H.1","H.2","H.3"),true,logger,item=>{Thread.Sleep(300);return 0;},null,b=>{b.InstalledNow=()=>new string[0];b.DownloadInstaller=delegate(string id,string folder,string relative,Func<bool> stopped,out string reason){reason=null;while(!stopped())Thread.Sleep(20);throw new OperationCanceledException();};});
   Thread.Sleep(450);clock.Restart();hanging.Abandon();Check(clock.ElapsedMilliseconds<3000&&hanging.Completed==1&&hanging.Unfinished().Apps.SequenceEqual(new[]{"H.2","H.3"}),"Cancel stops a running download at once; what wasn't installed is remembered");
   clock.Restart();bool halted=false;try{string ignored;MachineItems.RunHidden(Path.Combine(Environment.SystemDirectory,"ping.exe"),"-n 30 127.0.0.1",60000,out ignored,()=>clock.ElapsedMilliseconds>400);}catch(OperationCanceledException){halted=true;}Check(halted&&clock.ElapsedMilliseconds<8000,"a stopped command is ended instead of waited for");
   Check(MachineItems.NeedsWinget(Plain,id=>false)==null&&MachineItems.NeedsWinget(Plain+"  Dependencies:\n    WindowsFeatures:\n    - NetFx3\n",id=>true)!=null&&MachineItems.NeedsWinget(Plain+"  ElevationRequirement: elevationProhibited\n",id=>true)!=null&&MachineItems.NeedsWinget(Plain+"  ElevationRequirement: elevatesSelf\n",id=>true)==null,"installers with special needs are left to WinGet");

   // Retry failed apps
   RetryList.PathOverride=Path.Combine(root,"failed","failed-apps.json");const string Rsat="Rsat.ActiveDirectory.DS-LDS.Tools~~~~0.0.1.0";
   Func<int,int,BackgroundInstalls> attempt=(bad,capability)=>new BackgroundInstalls(Packages("R.Good","R.Bad"),true,logger,item=>item.Id=="R.Bad"?bad:0,new MachineSettings{Capabilities=new List<string>{Rsat},Features=new List<string>{"NetFx3"}},b=>{b.DismQuery=a=>"";b.DismRun=a=>a.Contains("Add-Capability")?capability:0;});
   Check(RetryList.Load().Count==0,"nothing to retry before a restore");
   var tried=attempt(1603,unchecked((int)0x800F0954u));tried.Finish(null);log.Clear();var left=RetryList.Update(tried,logger);
   Check(left.Apps.SequenceEqual(new[]{"R.Bad"})&&left.Capabilities.SequenceEqual(new[]{Rsat})&&left.Features.Count==0,"only what failed is kept for a retry");lock(log)Check(log.Any(l=>l.Contains("Retry failed apps")),"the log says where to retry");
   var reloaded=RetryList.Load();Check(reloaded.Count==2&&reloaded.ReviewText().Contains("- R.Bad")&&reloaded.ReviewText().Contains("- Rsat.ActiveDirectory.DS-LDS.Tools")&&!reloaded.ReviewText().Contains("~~~~"),"the list survives closing the app and reads plainly");
   Check(reloaded.Packages().Single().Id=="R.Bad"&&reloaded.Machine().Capabilities.Count==1&&reloaded.Summary.StartsWith("2 apps"),"a retry runs only the list");
   var other=new BackgroundInstalls(Packages("Other.App"),true,logger,item=>1603);other.Finish(null);Check(RetryList.Update(other,logger).Apps.SequenceEqual(new[]{"R.Bad","Other.App"}),"a later restore adds to the list");
   new BackgroundInstalls(Packages("Other.App"),true,logger,item=>0).Finish(null);var fixedOther=new BackgroundInstalls(Packages("Other.App"),true,logger,item=>0);fixedOther.Finish(null);RetryList.Update(fixedOther,logger);tried=attempt(0,0);tried.Finish(null);
   Check(RetryList.Update(tried,logger).Count==0&&!File.Exists(RetryList.PathName),"the list is deleted once everything is installed");
   var perUser=new BackgroundInstalls(Packages("Only.PerUser"),true,logger,item=>unchecked((int)0x8A150014u));perUser.Finish(null);Check(perUser.Unfinished().Count==0,"apps that came with the profile aren't offered for a retry");
   Directory.CreateDirectory(Path.GetDirectoryName(RetryList.PathName));File.WriteAllText(RetryList.PathName,"{\"Apps\":[\"Ok.App\",\"Bad\\\" --force\",null,\"Microsoft.WindowsInstallationAssistant\",\"ok.app\"],\"Capabilities\":[\"Rsat.X /Evil\",null],\"Features\":[\"Evil\"]}");
   Check(RetryList.Load().Apps.SequenceEqual(new[]{"Ok.App"})&&RetryList.Load().Count==1,"an edited list can only name ordinary apps and known Windows features");
   File.WriteAllText(RetryList.PathName,"{broken");Check(RetryList.Load().Count==0,"a damaged list counts as empty");RetryList.PathOverride=null;

   // Shortcut check against a restored profile
   string profile=Path.Combine(root,"jdoe");string desktop=Path.Combine(profile,"Desktop"),oneDrive=Path.Combine(profile,@"OneDrive - District\Desktop"),taskbar=Path.Combine(profile,@"AppData\Roaming\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
   foreach(var folder in new[]{desktop,oneDrive,taskbar})Directory.CreateDirectory(folder);
   string userApp=Path.Combine(profile,@"AppData\Local\Programs\Tool\tool.exe");Directory.CreateDirectory(Path.GetDirectoryName(userApp));File.WriteAllText(userApp,"x");
   var targets=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){
    {Path.Combine(desktop,"Notepad.lnk"),@"%SystemRoot%\System32\notepad.exe"},
    {Path.Combine(desktop,"Tool.lnk"),@"%LOCALAPPDATA%\Programs\Tool\tool.exe"},
    {Path.Combine(desktop,"Missing.lnk"),@"C:\Program Files\NotInstalledVendor\app.exe"},
    {Path.Combine(oneDrive,"Store app.lnk"),""},
    {Path.Combine(taskbar,"Share.lnk"),@"\\server\share\app.exe"},
    {Path.Combine(taskbar,"Gone.lnk"),@"%USERPROFILE%\NoSuchFolder\x.exe"}};
   foreach(var link in targets.Keys)File.WriteAllText(link,"");File.WriteAllText(Path.Combine(desktop,"readme.txt"),"not a shortcut");
   var check=ShortcutCheck.Check(profile,link=>targets[link]);
   Check(check.Working==2&&check.Missing.Count==2&&check.Unchecked==2,"shortcut check counts working, missing and uncheckable shortcuts ("+ShortcutCheck.Summary(check)+")");
   Check(check.Missing.Any(m=>m.StartsWith(@"Desktop\Missing.lnk -> C:\Program Files\NotInstalledVendor\app.exe"))&&check.Missing.Any(m=>m.Contains(Path.Combine(profile,@"NoSuchFolder\x.exe"))),"missing items name the shortcut and the resolved program path");
   Check(check.Folders.Count==3,"desktop, OneDrive desktop and taskbar pins are checked");
   Check(ShortcutCheck.Resolve(@"%APPDATA%\x.exe",profile)==Path.Combine(profile,@"AppData\Roaming\x.exe"),"user-relative targets resolve against the restored profile");
   Check(ShortcutCheck.Check(Path.Combine(root,"nobody")).Folders.Count==0,"a profile without shortcut folders checks cleanly");

   // Real .lnk read through the shell
   string realLink=Path.Combine(root,"real.lnk");var shellType=Type.GetTypeFromProgID("WScript.Shell");object shell=Activator.CreateInstance(shellType);object shortcut=shellType.InvokeMember("CreateShortcut",System.Reflection.BindingFlags.InvokeMethod,null,shell,new object[]{realLink});
   shortcut.GetType().InvokeMember("TargetPath",System.Reflection.BindingFlags.SetProperty,null,shortcut,new object[]{Path.Combine(Environment.SystemDirectory,"notepad.exe")});shortcut.GetType().InvokeMember("Save",System.Reflection.BindingFlags.InvokeMethod,null,shortcut,null);
   Check(String.Equals(Environment.ExpandEnvironmentVariables(ApplicationTransfer.ShortcutTarget(realLink)),Path.Combine(Environment.SystemDirectory,"notepad.exe"),StringComparison.OrdinalIgnoreCase),"real shortcut targets are read through the shell");
   string profile2=Path.Combine(root,"asmith");Directory.CreateDirectory(Path.Combine(profile2,"Desktop"));File.Copy(realLink,Path.Combine(profile2,@"Desktop\Notepad.lnk"));
   object missingShortcut=shellType.InvokeMember("CreateShortcut",System.Reflection.BindingFlags.InvokeMethod,null,shell,new object[]{Path.Combine(profile2,@"Desktop\Vendor.lnk")});
   missingShortcut.GetType().InvokeMember("TargetPath",System.Reflection.BindingFlags.SetProperty,null,missingShortcut,new object[]{@"C:\Program Files\NotInstalledVendor\app.exe"});missingShortcut.GetType().InvokeMember("Save",System.Reflection.BindingFlags.InvokeMethod,null,missingShortcut,null);
   File.WriteAllText(Path.Combine(profile2,@"Desktop\Broken.lnk"),"not a shortcut");
   log.Clear();string report=ShortcutCheck.Run("EXAMPLE\\asmith",profile2,logger);
   Check(report.Contains("1 open a program that exists, 1 point at a missing program, 1 not checkable")&&report.Contains(@"Missing: Desktop\Vendor.lnk -> C:\Program Files\NotInstalledVendor\app.exe"),"restore check text lists missing programs from real shortcuts; unreadable ones are not checkable");
   lock(log)Check(log.Count(m=>m.StartsWith("WARNING: SHORTCUT CHECK:"))==2,"log warns once for the summary and once per missing program");
   string profile3=Path.Combine(root,"bjones");Directory.CreateDirectory(Path.Combine(profile3,"Desktop"));File.Copy(realLink,Path.Combine(profile3,@"Desktop\Notepad.lnk"));
   log.Clear();ShortcutCheck.Run("EXAMPLE\\bjones",profile3,logger);lock(log)Check(log.Count==1&&log[0].StartsWith("SHORTCUT CHECK:"),"all-working shortcuts log no warning");

   // Report summary keeps the lines needed to check app and shortcut restore
   foreach(var line in new[]{"Desktop app reinstall plan: 12 machine-wide package IDs matched","WARNING: Desktop app reinstall matching unavailable: x","Application inventory recorded: 80 registrations.","Desktop app installs started in the background: 3 package(s)","DESKTOP APP: Google.Chrome: already installed","WARNING: DESKTOP APP: X: requires review","SHORTCUT CHECK: D\\u: desktop and taskbar shortcuts: 5 open","WARNING: SHORTCUT CHECK: D\\u: Desktop\\a.lnk -> C:\\x.exe","Small-file writers: avg sha 1 ms","Profile-root permissions set to the original folder's exact entries","Capture timing: path checks","Phase 2 of 4 substep completed: Decoding","WARNING: RESTORE ASSOCIATION CHECK: failed"})
    Check(DiagnosticReport.SummaryLine(line),"report summary keeps: "+line.Substring(0,Math.Min(40,line.Length)));
   Check(!DiagnosticReport.SummaryLine("[identifier-5]: AppData\\Local\\x\\manifest.json")&&!DiagnosticReport.SummaryLine("")&&!DiagnosticReport.SummaryLine(null),"per-file lines stay out of the report summary");

   // Review dialog choice and saved preference
   Application.EnableVisualStyles();
   using(var owner=new Form()){bool unattended;
    var decision=DesktopInstallPlan.Review(owner,Packages("A.One","B.Two"),dialog=>{dialog.Show();Application.DoEvents();var box=(CheckBox)dialog.Controls.Find("DesktopInstallUnattended",true).Single();Check(box.Checked,"unattended box starts from the saved choice");box.Checked=false;((Button)dialog.Controls.Find("DesktopInstallChoice0",true).Single()).PerformClick();dialog.Close();},true,out unattended);
    Check(decision==DialogResult.Yes&&!unattended,"review returns the operator's install mode");
    decision=DesktopInstallPlan.Review(owner,Packages("A.One"),dialog=>{dialog.Show();Application.DoEvents();Check(!((CheckBox)dialog.Controls.Find("DesktopInstallUnattended",true).Single()).Checked,"unattended is off unless chosen");((Button)dialog.Controls.Find("DesktopInstallChoice0",true).Single()).PerformClick();dialog.Close();},false,out unattended);
    Check(!unattended,"default review stays interactive");}
   string settings=Path.Combine(root,"settings.json");File.WriteAllText(settings,"{\"Workers\":16}");Check(!AppPreferences.Load(settings).UnattendedAppInstalls,"older settings default to interactive installs");
   var prefs=new AppPreferences {UnattendedAppInstalls=true};prefs.Save(settings);Check(AppPreferences.Load(settings).UnattendedAppInstalls,"unattended choice survives save and reload");
  }finally{try{Directory.Delete(root,true);}catch{}}
  Console.WriteLine(count+" app-restore checks passed. No installer or WinGet command was executed.");
 }
}
