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
   lock(log)Check(log.Any(m=>m.StartsWith("WARNING: DESKTOP APP: F.Bad: boom"))&&log.Any(m=>m.StartsWith("DESKTOP APP: F.Good")),"one failing installer is reported and the next still runs");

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
