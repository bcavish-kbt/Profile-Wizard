using System;using System.IO;using System.Linq;using System.Text;using System.Threading;using System.Diagnostics;using System.Collections.Generic;using ProfileWizard;
// Generated fixtures only. No installer, WinGet, DISM or netsh command is run.
static class MachineItemsTests {
 static int count;static void Check(bool ok,string label){if(!ok)throw new Exception("FAIL "+label);Console.WriteLine("PASS "+label);count++;}
 static string Fails(Action action){try{action();return null;}catch(Exception ex){return ex.Message;}}
 const string Npp="PackageIdentifier: Notepad++.Notepad++\nPackageVersion: 8.9.9.1\nDescription: \"multi\n  line\"\nInstallers:\n- Architecture: x64\n  InstallerType: wix\n  Scope: machine\n  ProductCode: '{A23B657D-838B-4C9B-8F9D-386E50C1A76B}'\n  ExpectedReturnCodes:\n  - InstallerReturnCode: 1638\n    ReturnResponse: alreadyInstalled\n  - InstallerReturnCode: 3010\n    ReturnResponse: rebootRequiredToFinish\n  InstallerSwitches:\n    Silent: /quiet /norestart\n    SilentWithProgress: /passive /norestart\n    Log: /log \"<LOGPATH>\"\nManifestVersion: 1.28.0\nManifestType: merged\n";
 static string Manifest(string type,string silent=null,string custom=null,string extra=""){return "PackageVersion: 1.0\nInstallers:\n- InstallerType: "+type+"\n"+(silent!=null||custom!=null?"  InstallerSwitches:\n"+(silent!=null?"    Silent: "+silent+"\n":"")+(custom!=null?"    Custom: "+custom+"\n":""):"")+extra;}
 static void Main(){
  string root=Path.GetFullPath(Path.Combine("artifacts","machine-items-"+Guid.NewGuid().ToString("N")));Directory.CreateDirectory(root);
  try{
   // ---- WinGet IDs with '+' and one unusable ID
   foreach(var id in new[]{"Notepad++.Notepad++","Microsoft.VCRedist.2015+.x64"})Check(Fails(()=>ApplicationTransfer.ValidatePackage(new ReinstallPackage{Id=id,Source="winget"}))==null,"WinGet ID with + is accepted: "+id);
   Check(Fails(()=>ApplicationTransfer.ValidatePackage(new ReinstallPackage{Id="Bad\" --force",Source="winget"}))!=null,"IDs with quotes or spaces are still rejected");
   string export=Path.Combine(root,"export.json");File.WriteAllText(export,"{\"Sources\":[{\"SourceDetails\":{\"Name\":\"winget\",\"Identifier\":\"Microsoft.Winget.Source_8wekyb3d8bbwe\"},\"Packages\":[{\"PackageIdentifier\":\"Notepad++.Notepad++\"},{\"PackageIdentifier\":\"Bad Id\"},{\"PackageIdentifier\":\"Google.Chrome\"}]}]}");
   var skipped=new List<string>();var ids=ApplicationTransfer.ReadWinget(export,skipped).Select(p=>p.Id).ToList();
   Check(ids.SequenceEqual(new[]{"Notepad++.Notepad++","Google.Chrome"})&&skipped.SequenceEqual(new[]{"Bad Id"}),"one unusable ID is skipped without losing the rest of the plan");

   // ---- Installer manifests
   var info=MachineItems.ParseInstallerManifest(Npp);
   Check(info.Type=="wix"&&info.Version=="8.9.9.1"&&info.ProductCode=="{A23B657D-838B-4C9B-8F9D-386E50C1A76B}"&&info.Silent=="/quiet /norestart","downloaded WinGet manifest is parsed (type, version, product code, silent switch)");
   Check(info.Responses[1638]=="alreadyInstalled"&&info.Responses[3010]=="rebootRequiredToFinish","expected return codes are parsed");
   string reason;var command=MachineItems.BundledCommand(@"C:\x\npp.msi",info,out reason);
   Check(command!=null&&command.FileName.EndsWith("msiexec.exe",StringComparison.OrdinalIgnoreCase)&&command.Arguments.StartsWith("/i \"C:\\x\\npp.msi\" /quiet /norestart")&&command.Arguments.Contains("ALLUSERS=1")&&!command.UseShellExecute&&command.CreateNoWindow,"MSI/WiX installs silently through msiexec for all users");
   Check(MachineItems.BundledCommand("a.exe",MachineItems.ParseInstallerManifest(Manifest("inno")),out reason).Arguments=="/VERYSILENT /SUPPRESSMSGBOXES /SP- /NORESTART /NOCLOSEAPPLICATIONS /NORESTARTAPPLICATIONS","Inno defaults to its silent switches, never restarting the PC or closing programs");
   // Whatever silent switch a package lists, an installer may never restart the PC or close Explorer and other programs.
   Func<string,string,string> argsFor=(type,silent)=>MachineItems.BundledCommand("a.exe",new InstallerInfo{Type=type,Silent=silent},out reason).Arguments;
   string msiArgs=argsFor("msi","/qn");Check(msiArgs.Contains("/qn /norestart REBOOT=ReallySuppress MSIRESTARTMANAGERCONTROL=Disable"),"an MSI with only /qn still gets /norestart, REBOOT=ReallySuppress and Restart Manager disabled (Explorer stays open)");
   Check(argsFor("msi","/quiet /NoRestart REBOOT=Force").Split(' ').Count(a=>a.StartsWith("/norestart",StringComparison.OrdinalIgnoreCase))==1&&!argsFor("msi","/quiet REBOOT=Force /forcerestart").Contains("Force")&&argsFor("msi","/quiet REBOOT=Force").Contains("REBOOT=ReallySuppress"),"switches are not repeated, and a package's own REBOOT=Force or /forcerestart is replaced by ReallySuppress");
   Check(argsFor("inno","/VERYSILENT").Contains("/NORESTART")&&argsFor("inno","/VERYSILENT").Contains("/NOCLOSEAPPLICATIONS")&&argsFor("burn","/quiet")=="/quiet /norestart","Inno and Burn packages with their own silent switch still never restart the PC");
   Check(DesktopInstallPlan.SystemTool("Microsoft.WindowsInstallationAssistant")&&DesktopInstallPlan.SystemTool("microsoft.windowspchealthcheck")&&DesktopInstallPlan.SystemTool("Microsoft.MediaCreationTool")&&!DesktopInstallPlan.SystemTool("Microsoft.Edge")&&!DesktopInstallPlan.SystemTool("Microsoft.WindowsTerminal"),"Windows upgrade tools are recognized; ordinary Microsoft apps are not");
   Check(DesktopInstallPlan.Desktop(new[]{new ReinstallPackage{Id="Microsoft.WindowsInstallationAssistant",Source="winget"},new ReinstallPackage{Id="VideoLAN.VLC",Source="winget"}}).Select(p=>p.Id).SequenceEqual(new[]{"VideoLAN.VLC"}),"the restore's install list never contains a Windows upgrade tool");
   Check(MachineItems.BundledCommand("a.exe",MachineItems.ParseInstallerManifest(Manifest("nullsoft")),out reason).Arguments=="/S","Nullsoft defaults to /S");
   Check(MachineItems.BundledCommand("a.exe",MachineItems.ParseInstallerManifest(Manifest("burn")),out reason).Arguments=="/quiet /norestart","Burn defaults to /quiet /norestart");
   Check(MachineItems.BundledCommand("a.exe",MachineItems.ParseInstallerManifest(Manifest("exe","-s","--no-launch")),out reason).Arguments=="-s --no-launch","EXE uses the manifest's silent and custom switches");
   Check(MachineItems.BundledCommand("a.exe",MachineItems.ParseInstallerManifest(Manifest("exe")),out reason)==null&&reason.Contains("no silent switch"),"EXE without a silent switch is left to WinGet");
   var msix=MachineItems.BundledCommand(@"\\?\D:\stage\apps\040\Teams.msix",MachineItems.ParseInstallerManifest(Manifest("msix")),out reason);
   Check(msix!=null&&msix.FileName.EndsWith("dism.exe",StringComparison.OrdinalIgnoreCase)&&msix.Arguments.Contains("/Add-ProvisionedAppxPackage /PackagePath:\"D:\\stage\\apps\\040\\Teams.msix\"")&&msix.Arguments.Contains("/SkipLicense"),"MSIX packages are provisioned offline for all users through DISM");
   Check(MachineItems.BundledCommand("a.zip",MachineItems.ParseInstallerManifest(Manifest("zip")),out reason)==null,"ZIP packages are left to WinGet");
   var longMsi=MachineItems.BundledCommand(@"\\?\D:\stage\.profilebridge-1\apps\001\npp.msi",info,out reason);
   Check(longMsi.Arguments.StartsWith("/i \"D:\\stage\\.profilebridge-1\\apps\\001\\npp.msi\"")&&!longMsi.Arguments.Contains(@"\\?\"),"msiexec gets an ordinary path, never a \\\\?\\ long-path name (exit 1619)");
   Check(MachineItems.PlainPath(@"\\?\UNC\srv\share\a.exe")==@"\\srv\share\a.exe"&&MachineItems.BundledCommand(@"\\?\D:\x\setup.exe",MachineItems.ParseInstallerManifest(Manifest("inno")),out reason).FileName==@"D:\x\setup.exe","EXE installers and UNC paths also get ordinary paths");
   Check(MachineItems.WingetReason(0x8A15000Fu).Contains("internet")&&MachineItems.WingetReason(0x8A150011u).Contains("hash")&&MachineItems.WingetReason(0x12345678u).Contains("0x12345678"),"WinGet exit codes are explained in plain words");
   Check(MachineItems.BundledCommand("a.exe",MachineItems.ParseInstallerManifest(Manifest("exe","/S /D=<INSTALLPATH>")),out reason)==null,"silent switches with WinGet tokens are left to WinGet");
   var two=MachineItems.ParseInstallerManifest("Installers:\n- InstallerType: inno\n  InstallerSwitches:\n    Silent: /A\n- InstallerType: msi\n  InstallerSwitches:\n    Silent: /B\n");Check(two.Type=="inno"&&two.Silent=="/A","only the first (downloaded) installer is used");
   var codes=MachineItems.ParseInstallerManifest(Manifest("exe","/s",null,"  InstallerSuccessCodes:\n  - 1\n  - 2\n"));
   Check(MachineItems.Classify(0,info)==MachineItems.Outcome.Installed&&MachineItems.Classify(3010,info)==MachineItems.Outcome.Restart&&MachineItems.Classify(1641,info)==MachineItems.Outcome.Restart&&MachineItems.Classify(1638,info)==MachineItems.Outcome.AlreadyInstalled&&MachineItems.Classify(1603,info)==MachineItems.Outcome.Failed&&MachineItems.Classify(2,codes)==MachineItems.Outcome.Installed,"installer exit codes are classified");
   Check(!MachineItems.ProductInstalled("{00000000-0000-0000-0000-000000000000}")&&!MachineItems.ProductInstalled("not-a-guid"),"unknown product codes are not installed");

   // ---- Outlook OST/NST caches
   Check(RegenerableData.IsRegenerableFile(@"AppData\Local\Microsoft\Outlook\user@district.org.ost")&&RegenerableData.IsRegenerableFile(@"AppData\Local\Microsoft\Outlook\Groups.NST"),"Outlook OST/NST caches are regenerable");
   Check(!RegenerableData.IsRegenerableFile(@"AppData\Local\Microsoft\Outlook\archive.pst")&&!RegenerableData.IsRegenerableFile(@"Documents\Outlook Files\copy.ost")&&!RegenerableData.IsRegenerableFile(@"AppData\Local\Microsoft\Outlook\RoamCache\Stream_Autocomplete.dat"),"PST files, OSTs elsewhere and the autocomplete cache are kept");
   Check(RegenerableData.IsRegenerable(@"AppData\Local\Microsoft\Outlook\Offline Address Books"),"Outlook offline address book folder is regenerable");
   string profile=Path.Combine(root,"profile");string outlook=Path.Combine(profile,@"AppData\Local\Microsoft\Outlook");Directory.CreateDirectory(outlook);Directory.CreateDirectory(Path.Combine(profile,"Documents"));
   File.WriteAllText(Path.Combine(outlook,"mail.ost"),"cache");File.WriteAllText(Path.Combine(outlook,"archive.pst"),"keep");File.WriteAllText(Path.Combine(profile,@"Documents\a.txt"),"doc");
   RegenerableData.Enabled=true;var skippedFiles=new List<string>();var captured=Migration.CaptureFiles(profile,null,delegate{},null,null,null,skippedFiles.Add).Select(f=>f.Substring(f.IndexOf(profile,StringComparison.OrdinalIgnoreCase)+profile.Length+1)).ToList();
   Check(!captured.Any(f=>f.EndsWith(".ost"))&&captured.Any(f=>f.EndsWith("archive.pst"))&&captured.Contains(@"Documents\a.txt")&&skippedFiles.SequenceEqual(new[]{@"AppData\Local\Microsoft\Outlook\mail.ost"}),"capture skips the OST, keeps the PST and records the skipped file");
   RegenerableData.Enabled=false;Check(Migration.CaptureFiles(profile,null,delegate{}).Any(f=>f.EndsWith("mail.ost")),"with the option off the OST is captured");

   // ---- Portable programs
   string tools=Path.Combine(root,@"Tools\WinAuth");Directory.CreateDirectory(Path.Combine(tools,"data"));File.WriteAllText(Path.Combine(tools,"WinAuth.exe"),"exe");File.WriteAllText(Path.Combine(tools,@"data\config.xml"),"cfg");
   string nested=Path.Combine(tools,@"plugins\helper.exe");Directory.CreateDirectory(Path.GetDirectoryName(nested));File.WriteAllText(nested,"exe");
   string installedApp=Path.Combine(root,@"Apps\Extron");Directory.CreateDirectory(installedApp);File.WriteAllText(Path.Combine(installedApp,"config.exe"),"exe");
   File.WriteAllText(Path.Combine(root,@"Tools\readme.txt"),"txt");
   string inProfile=Path.Combine(profile,@"AppData\Local\Programs\x.exe");Directory.CreateDirectory(Path.GetDirectoryName(inProfile));File.WriteAllText(inProfile,"exe");
   string desktop=Path.Combine(profile,"Desktop");Directory.CreateDirectory(desktop);
   var links=new List<ApplicationShortcut>{
    new ApplicationShortcut{Location=desktop,Target=Path.Combine(tools,"WinAuth.exe")},
    new ApplicationShortcut{Location=desktop,Target=nested},
    new ApplicationShortcut{Location=desktop,Target=Path.Combine(installedApp,"config.exe")},
    new ApplicationShortcut{Location=desktop,Target=Path.Combine(root,@"Tools\readme.txt")},
    new ApplicationShortcut{Location=desktop,Target=inProfile},
    new ApplicationShortcut{Location=desktop,Target=Path.Combine(Environment.SystemDirectory,"notepad.exe")},
    new ApplicationShortcut{Location=desktop,Target=Path.Combine(root,@"Tools\Missing\gone.exe")},
    new ApplicationShortcut{Location=Path.Combine(root,"OtherUser\\Desktop"),Target=Path.Combine(installedApp,"config.exe")}};
   var portable=MachineItems.PortableCandidates(links,new[]{profile},new[]{installedApp},p=>true);
   Check(portable.Count==1&&portable[0]==tools,"only the portable program folder is carried (nested folders merged; installed apps, documents, profile, Windows and missing targets skipped): "+String.Join(";",portable));
   long bytes;var portableFiles=MachineItems.PortableFiles(tools,out bytes);Check(portableFiles.Count==3&&bytes==9,"portable folder files are listed with their size");

   // ---- Collection at backup time (downloads simulated)
   var snapshot=new ApplicationSnapshot{Reinstall=new List<ReinstallPackage>{new ReinstallPackage{Id="Notepad++.Notepad++",Source="winget"},new ReinstallPackage{Id="Vendor.NoMachine",Source="winget"},new ReinstallPackage{Id="Store.App",Source="msstore"}},Shortcuts=links};
   var messages=new List<string>();Action<string> log=m=>{lock(messages)messages.Add(m);};
   var collection=new MachineCollection(snapshot,new[]{new Profile{Sid="S-1-5-21-1-1-1-1001",Account="T\\u",Path=profile}},false,log,false){SkipSystemQueries=true,FixedDrive=p=>true,DownloadOverride=(id,folder,relative)=>{if(id=="Vendor.NoMachine")return null;Directory.CreateDirectory(folder);File.WriteAllText(Path.Combine(folder,"npp.msi"),"msi");File.WriteAllText(Path.Combine(folder,"npp.yaml"),Npp);return new BundledApp{Id=id,Version="8.9.9.1",InstallerType="wix",Installer=relative+"\\npp.msi",Manifest=relative+"\\npp.yaml"};}};
   collection.RunNow();
   Check(collection.Settings.Apps.Count==1&&collection.Settings.Apps[0].Installer==@"apps\001\npp.msi","winget packages are bundled; Store apps are not downloaded");
   Check(collection.Files.Any(f=>f.Key==@"apps\001\npp.msi"&&File.Exists(f.Value))&&collection.Files.Any(f=>f.Key==@"apps\001\npp.yaml"),"installer and manifest are queued for the archive");
   // No registry install locations in tests, so the Extron folder also counts as portable here.
   Check(collection.Settings.Portable.Count==2&&collection.Files.Count(f=>f.Key.StartsWith(@"portable\002\"))==3&&collection.Files.Any(f=>f.Key==@"portable\002\data\config.xml"),"portable program files are queued under portable\\");
   lock(messages)Check(messages.Any(m=>m.Contains("Vendor.NoMachine not bundled"))&&messages.Any(m=>m.StartsWith("Machine items collected")),"unbundled apps and the summary are logged");
   string tempFolder=collection.Temp;collection.Dispose();Check(!Directory.Exists(tempFolder),"downloaded installers are removed after the backup");

   // ---- Archive round trip: machine items first, signal before profile files
   string sid="S-1-5-21-9-9-9-1001";string source=Path.Combine(root,"src"),work=Path.Combine(root,"work");Directory.CreateDirectory(work);
   var rnd=new Random(3);var relatives=new List<string>();for(int i=0;i<60;i++){string rel=@"AppData\F"+(i%5)+@"\f"+i+".bin";byte[] d=new byte[rnd.Next(0,i==7?700000:5000)];rnd.NextBytes(d);string p=Path.Combine(source,rel);Directory.CreateDirectory(Path.GetDirectoryName(p));File.WriteAllBytes(p,d);relatives.Add(rel);}
   string extraSource=Path.Combine(root,"extras");Directory.CreateDirectory(extraSource);byte[] big=new byte[2*1024*1024+5];rnd.NextBytes(big);File.WriteAllBytes(Path.Combine(extraSource,"app.msi"),big);File.WriteAllText(Path.Combine(extraSource,"app.yaml"),Npp);File.WriteAllText(Path.Combine(extraSource,"tool.exe"),"portable");
   var extrasList=new[]{new KeyValuePair<string,string>(@"apps\001\app.msi",Path.Combine(extraSource,"app.msi")),new KeyValuePair<string,string>(@"apps\001\app.yaml",Path.Combine(extraSource,"app.yaml")),new KeyValuePair<string,string>(@"portable\001\tool.exe",Path.Combine(extraSource,"tool.exe"))};
   string archive=Path.Combine(root,"fixture.pwzst");var record=new ProfileRecord{Profile=new Profile{Sid=sid,Account="TEST\\m",Path=source},Files=new List<Entry>()};
   var package=new Package{Version=2,Id="machine-items",Computer="TEST",Complete=true,Profiles=new List<ProfileRecord>{record},Issues=new List<string>(),Exclusions=new List<string>(),Warnings=new List<string>(),Extras=new List<Entry>(),
    Machine=new MachineSettings{Apps=new List<BundledApp>{new BundledApp{Id="Notepad++.Notepad++",Version="8.9.9.1",InstallerType="wix",Installer=@"apps\001\app.msi",Manifest=@"apps\001\app.yaml"}},Portable=new List<PortableFolder>{new PortableFolder{Original=@"C:\Tools\Tool",Folder=@"portable\001"}},Capabilities=new List<string>{"Rsat.ActiveDirectory.DS-LDS.Tools~~~~0.0.1.0"},Features=new List<string>{"NetFx3"}}};
   var captureLog=new List<string>();PackageArchives.StreamCapture(work,archive,true,s=>{lock(captureLog)captureLog.Add(s);},new ProgressTracker(),delegate(Func<string,string,string,bool,Action<long>,Entry> sink){foreach(var extra in extrasList)package.Extras.Add(sink(extra.Value,extra.Key,extra.Key,false,null));foreach(string rel in relatives)record.Files.Add(sink(Path.Combine(source,rel),"profiles\\"+sid+"\\"+rel,rel,true,null));Migration.Save(work,package);return package;},"zstd");
   byte[] manifest=PackageArchives.Catalog(archive);
   Check(captureLog.Any(m=>m.Contains("straight from the zstd stream"))&&captureLog.Any(m=>m.StartsWith("Streaming unpack complete"))&&!captureLog.Any(m=>m.Contains("temporary ZIP storage")),"a new backup is verified straight from the zstd stream, without a temporary decoded ZIP");
   // Backups beside the app are found with their profiles from the contents index; other files are ignored.
   string near=Path.Combine(root,"near");Directory.CreateDirectory(Path.Combine(near,"sub"));File.Copy(archive,Path.Combine(near,@"sub\PC-user.pwzst"));File.WriteAllText(Path.Combine(near,"notes.zip"),"not a zip at all, just some text padding padding padding padding");File.Copy(archive,Path.Combine(near,"PC-user.pwzst.123.partial"));
   var foundList=BackupFinder.Scan(new[]{near});
   Check(foundList.Count==1&&foundList[0].Name=="PC-user.pwzst"&&!String.IsNullOrEmpty(foundList[0].Profiles)&&foundList[0].Profiles!="No user profiles"&&foundList[0].Bytes==new FileInfo(archive).Length,"backups next to the app (and one folder down) are listed with their profiles; non-backups and unfinished files are not");
   string pwZip=Path.Combine(near,"PC-other.zip"),foreign=Path.Combine(near,"other.trans.zip");byte[] sampleManifest=Encoding.UTF8.GetBytes("{\"Profiles\":[{\"Profile\":{\"Sid\":\"S-1-5-21-1-2-3-1001\",\"Account\":\"PC\\\\other\",\"Path\":\"C:\\\\Users\\\\other\"},\"Files\":[{\"Path\":\"x\\\"Profile\\\":{\\\"Sid\\\":\\\"S-1-5-21-9\\\",\\\"Account\\\":\\\"FAKE\\\\\\\\x\\\"\"}]}]}");
   using(var z=new System.IO.Compression.ZipArchive(File.Create(pwZip),System.IO.Compression.ZipArchiveMode.Create)){for(int i=0;i<50;i++)using(var w=new StreamWriter(z.CreateEntry("profiles/f"+i+".txt").Open()))w.Write("data "+i);using(var m=z.CreateEntry("manifest.json").Open())m.Write(sampleManifest,0,sampleManifest.Length);}
   using(var z=new System.IO.Compression.ZipArchive(File.Create(foreign),System.IO.Compression.ZipArchiveMode.Create)){for(int i=0;i<50;i++)using(var w=new StreamWriter(z.CreateEntry("f"+i+".txt").Open()))w.Write("data "+i);}
   Check(BackupFinder.ZipManifest(pwZip).SequenceEqual(sampleManifest)&&BackupFinder.ZipManifest(foreign)==null,"a ZIP backup's manifest is read from its central directory alone; another tool's ZIP is rejected");
   Check(BackupFinder.Accounts(sampleManifest).SequenceEqual(new[]{"PC\\other"}),"profile names come from the profile records only, never from text inside a file path");
   var withZip=BackupFinder.Scan(new[]{near});
   Check(BackupFinder.Roots(@"D:\ProfWiz\v0.61.13").SequenceEqual(new[]{@"D:\ProfWiz\v0.61.13",@"D:\ProfWiz",@"D:"})&&BackupFinder.Roots(@"E:\").SequenceEqual(new[]{"E:"}),"the app's folder, its parent and the drive root are searched");Check(withZip.Count==2&&withZip.Any(f=>f.Name=="PC-other.zip"&&f.Profiles=="PC\\other")&&!withZip.Any(f=>f.Name=="other.trans.zip"),"the Restore list includes Profile Wizard ZIP backups and skips other ZIPs");
   var verifyLog=new List<string>();PackageArchives.Verify(archive,verifyLog.Add,new ProgressTracker());
   Check(verifyLog.Any(m=>m.Contains("straight from the zstd stream"))&&!verifyLog.Any(m=>m.Contains("temporary ZIP storage")),"Verify backup also reads straight from the stream when the backup has a contents index");
   string tampered=Path.Combine(root,"tampered.pwzst");File.Copy(archive,tampered);using(var f=new FileStream(tampered,FileMode.Open,FileAccess.ReadWrite)){f.Position=f.Length/3;int b=f.ReadByte();f.Position=f.Length/3;f.WriteByte((byte)(b^0xFF));}
   Check(Fails(()=>PackageArchives.Verify(tampered,s=>{},new ProgressTracker()))!=null,"a damaged archive fails the streamed Verify");
   Check(Fails(()=>TransferFeatures.CheckSpace(root,long.MaxValue/4,false,s=>{})).Contains("Not enough destination space")&&Fails(()=>TransferFeatures.CheckSpace(root,1024,true,s=>{}))==null,"the space check (now run from the snapshot scan) refuses a backup larger than the free space");
   string output=Path.Combine(root,"out");Directory.CreateDirectory(output);int signals=0;int profileFilesAtSignal=-1;bool extrasCompleteAtSignal=false;
   StreamingPackages.ExtrasReady=r=>{signals++;string profiles=Path.Combine(r,"profiles");profileFilesAtSignal=Directory.Exists(profiles)?Directory.GetFiles(profiles,"*",SearchOption.AllDirectories).Length:0;extrasCompleteAtSignal=File.ReadAllBytes(Path.Combine(r,@"apps\001\app.msi")).SequenceEqual(big)&&File.ReadAllText(Path.Combine(r,@"portable\001\tool.exe"))=="portable";};
   // Small machine items go to the parallel writers; a slow write (like a scanned file create) must still finish before the signal.
   UnpackWrites.TestWriteDelayMs=200;
   try{StreamingPackages.Process(archive,"zstd",manifest,output,s=>{},new ProgressTracker());}finally{StreamingPackages.ExtrasReady=null;UnpackWrites.TestWriteDelayMs=0;}
   Check(signals==1&&extrasCompleteAtSignal,"machine items, including small ones written in parallel and slowly, are complete and verified on disk when the signal fires, once");
   Check(profileFilesAtSignal==0,"the signal fires before any profile file is written (installs overlap the profile unpack)");
   Check(relatives.All(rel=>File.ReadAllBytes(Path.Combine(output,"profiles",sid,rel)).SequenceEqual(File.ReadAllBytes(Path.Combine(source,rel)))),"profile files still unpack exactly after the machine items");
   Check(Fails(()=>StreamingPackages.Process(archive,"zstd",manifest,null,s=>{},new ProgressTracker()))==null,"verification-only pass accepts machine items");
   string json=Encoding.UTF8.GetString(manifest).TrimStart('﻿');var extraEntry=package.Extras[0];string flipped=(extraEntry.Sha256[0]=='0'?"1":"0")+extraEntry.Sha256.Substring(1);
   string bad=Path.Combine(root,"bad");Directory.CreateDirectory(bad);string error=Fails(()=>StreamingPackages.Process(archive,"zstd",Encoding.UTF8.GetBytes(json.Replace(extraEntry.Sha256,flipped)),bad,s=>{},new ProgressTracker()));
   Check(error!=null&&error.Contains("hash mismatch")&&error.Contains("app.msi"),"a changed machine-item digest is rejected");

   // ---- Manifest validation
   Func<Action<Package>,string> invalid=change=>{var copy=Migration.ParseManifest(json,output);change(copy);return Fails(()=>Migration.ValidateMachineItems(copy,output));};
   Check(Migration.ParseManifest(json,output).Machine.Apps.Count==1,"valid machine items load from the manifest");
   Check(invalid(p=>p.Extras[0].Path=@"profiles\..\..\evil.exe")!=null&&invalid(p=>p.Extras[0].Path=@"other\x.exe")!=null,"machine items outside apps\\, portable\\ and machine\\ are rejected");
   Check(invalid(p=>p.Machine.Apps[0].Installer=@"apps\999\missing.msi")!=null,"a bundled app must point at a stored file");
   Check(invalid(p=>p.Machine.Portable[0].Original=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"System32"))!=null&&invalid(p=>p.Machine.Portable[0].Original=@"\\server\share\x")!=null&&invalid(p=>p.Machine.Portable[0].Original=@"C:\Tools\..\Windows")!=null,"portable programs cannot target Windows, network paths or parent references");
   Check(invalid(p=>p.Machine.Capabilities.Add("Something.Else"))!=null&&invalid(p=>p.Machine.Features.Add("SMB1Protocol"))!=null,"Windows features outside the supported list are rejected");

   // ---- Restore: bundled installs, fallback, features
   string extractRoot=output;var runLog=new List<string>();Action<string> rlog=m=>{lock(runLog)runLog.Add(m);};var launched=new List<string>();var bundledCommands=new List<ProcessStartInfo>();
   var machine=Migration.ParseManifest(json,output).Machine;machine.Apps.Add(new BundledApp{Id="Vendor.Msix",Version="1",InstallerType="zip",Installer=@"apps\001\app.msi",Manifest=@"apps\002\msix.yaml"});
   Directory.CreateDirectory(Path.Combine(extractRoot,@"apps\002"));File.WriteAllText(Path.Combine(extractRoot,@"apps\002\msix.yaml"),Manifest("zip"));
   var dismCalls=new List<string>();var clock=Stopwatch.StartNew();long signalAt=0,firstBundled=-1;
   var installs=new BackgroundInstalls(new[]{new ReinstallPackage{Id="Online.Only",Source="winget"},new ReinstallPackage{Id="Notepad++.Notepad++",Source="winget"}},true,rlog,item=>{lock(launched)launched.Add(item.Id);return 0;},machine,b=>{b.ProductInstalled=code=>false;b.RunBundled=(id,cmd)=>{if(firstBundled<0)firstBundled=clock.ElapsedMilliseconds;lock(bundledCommands)bundledCommands.Add(cmd);return 3010;};b.DismQuery=a=>a.Contains("Capabilities")?"Capability Identity | State\n------ | -----\nRsat.ActiveDirectory.DS-LDS.Tools~~~~0.0.1.0 | Not Present\n":"Feature Name | State\nNetFx3 | Enabled\n";b.DismRun=a=>{lock(dismCalls)dismCalls.Add(a);return 0;};});
   Thread.Sleep(300);signalAt=clock.ElapsedMilliseconds;installs.ExtrasReady(extractRoot);var tracker=new ProgressTracker();var results=installs.Finish(tracker);
   Check(launched.Contains("Online.Only")&&!launched.Contains("Notepad++.Notepad++"),"apps without a bundle install through WinGet; bundled ones do not");
   Check(firstBundled>=signalAt&&bundledCommands.Count==1&&bundledCommands[0].Arguments.Contains("app.msi")&&bundledCommands[0].Arguments.Contains("/quiet"),"bundled installs wait for the unpack signal and run silently from the backup (first "+firstBundled+" signal "+signalAt+" count "+bundledCommands.Count+" args "+String.Join(" | ",bundledCommands.Select(c=>c.FileName+" "+c.Arguments))+")");
   Check(results.Any(r=>r.Contains("installed from the backup (offline)")&&r.Contains("restart the PC")),"bundled result reports an offline install needing a restart");
   Check(launched.Contains("Vendor.Msix")&&runLog.Any(m=>m.Contains("Vendor.Msix: bundled installer not used")),"a bundle type that needs WinGet falls back to WinGet");
   Check(dismCalls.Count==1&&dismCalls[0].Contains("/Add-Capability /CapabilityName:Rsat.ActiveDirectory.DS-LDS.Tools~~~~0.0.1.0")&&results.Any(r=>r=="NetFx3: already on this PC"),"missing Windows capabilities are added; features already on are skipped");
   Check(installs.Total==5&&installs.Completed==5&&tracker.Snapshot().Completed==5,"apps and features count toward progress");
   launched.Clear();var failing=new BackgroundInstalls(new ReinstallPackage[0],true,rlog,item=>{lock(launched)launched.Add(item.Id);return 0;},new MachineSettings{Apps=new List<BundledApp>{machine.Apps[0]}},b=>{b.ProductInstalled=code=>false;b.RunBundled=(id,cmd)=>1603;});
   failing.ExtrasReady(extractRoot);failing.Finish(null);Check(launched.SequenceEqual(new[]{"Notepad++.Notepad++"})&&runLog.Any(m=>m.Contains("bundled installer exit 1603")),"a failed bundled installer falls back to WinGet");
   var toolLog=new List<string>();var upgrade=new BackgroundInstalls(new[]{new ReinstallPackage{Id="Microsoft.WindowsInstallationAssistant",Source="winget"}},true,m=>{lock(toolLog)toolLog.Add(m);},item=>{throw new Exception("must not run");},new MachineSettings{Apps=new List<BundledApp>{new BundledApp{Id="Microsoft.WindowsInstallationAssistant",Version="1.4",InstallerType="exe",Installer=@"apps\001\app.msi",Manifest=@"apps\001\app.yaml"}}},b=>{b.ProductInstalled=code=>false;b.RunBundled=(id,cmd)=>{throw new Exception("must not run");};});
   upgrade.ExtrasReady(extractRoot);upgrade.Finish(null);
   Check(upgrade.Total==0&&toolLog.Count(m=>m.Contains("Microsoft.WindowsInstallationAssistant: not installed: a Windows upgrade tool"))==1,"an old backup's bundled Windows 11 Installation Assistant is skipped and reported, never run");
   var waiting=new BackgroundInstalls(new ReinstallPackage[0],true,rlog,item=>0,new MachineSettings{Apps=new List<BundledApp>{machine.Apps[0]}},b=>{b.ProductInstalled=code=>false;b.RunBundled=(id,cmd)=>{throw new Exception("must not run");};});
   Thread.Sleep(200);waiting.Abandon();Check(waiting.Done&&waiting.Completed==0,"stopping the restore before the unpack signal installs nothing");
   var order=new List<string>();var ordered=new BackgroundInstalls(new[]{"OpenAI.ChatGPT","Google.Chrome","Microsoft.VCLibs.14","Microsoft.WindowsAppRuntime.1.8","Microsoft.VCRedist.2015+.x64","Microsoft.UI.Xaml.2.8"}.Select(id=>new ReinstallPackage{Id=id,Source="winget"}),true,rlog,item=>{lock(order)order.Add(item.Id);return 0;});
   ordered.Finish(null);Check(order.SequenceEqual(new[]{"Microsoft.VCLibs.14","Microsoft.WindowsAppRuntime.1.8","Microsoft.VCRedist.2015+.x64","Microsoft.UI.Xaml.2.8","OpenAI.ChatGPT","Google.Chrome"}),"runtimes and frameworks install before the apps that need them");

   // ---- Restore portable programs
   string restoreRoot=Path.Combine(root,"restore");Directory.CreateDirectory(Path.Combine(restoreRoot,@"portable\001\data"));File.WriteAllText(Path.Combine(restoreRoot,@"portable\001\WinAuth.exe"),"new");File.WriteAllText(Path.Combine(restoreRoot,@"portable\001\data\config.xml"),"cfg");
   string destination=Path.Combine(root,@"Restored\WinAuth");Directory.CreateDirectory(destination);File.WriteAllText(Path.Combine(destination,"WinAuth.exe"),"existing");
   string missingDrive=Enumerable.Range('D','Z'-'D'+1).Select(c=>((char)c)+@":\").First(d=>!Directory.Exists(d));
   var portableLog=new List<string>();string summary=MachineItems.RestorePortable(restoreRoot,new MachineSettings{Portable=new List<PortableFolder>{new PortableFolder{Original=destination,Folder=@"portable\001"},new PortableFolder{Original=missingDrive+@"Tools\X",Folder=@"portable\001"}}},portableLog.Add);
   Check(File.ReadAllText(Path.Combine(destination,"WinAuth.exe"))=="existing"&&File.ReadAllText(Path.Combine(destination,@"data\config.xml"))=="cfg","portable restore adds missing files and keeps existing ones");
   Check(portableLog.Any(m=>m.Contains("1 file(s) restored, 1 already present"))&&portableLog.Any(m=>m.StartsWith("WARNING: PORTABLE APP:")&&m.Contains("does not exist on this PC"))&&summary.Contains("Not restored (no drive)"),"portable restore reports restored, kept and impossible folders");

   // ---- Wi-Fi from an unencrypted backup: the old PC's machine-encrypted password is removed before import
   string wifiFolder=Path.Combine(root,"wifi");Directory.CreateDirectory(wifiFolder);
   string wlan="<?xml version=\"1.0\"?>\r\n<WLANProfile xmlns=\"http://www.microsoft.com/networking/WLAN/profile/v1\">\r\n\t<name>Home</name>\r\n\t<SSIDConfig><SSID><name>Home</name></SSID></SSIDConfig>\r\n\t<MSM>\r\n\t\t<security>\r\n\t\t\t<authEncryption><authentication>WPA3SAE</authentication><encryption>AES</encryption><useOneX>false</useOneX></authEncryption>\r\n\t\t\t<sharedKey>\r\n\t\t\t\t<keyType>passPhrase</keyType>\r\n\t\t\t\t<protected>true</protected>\r\n\t\t\t\t<keyMaterial>01000000D08C9DDF0115D1118C7A00C04FC297EB</keyMaterial>\r\n\t\t\t</sharedKey>\r\n\t\t</security>\r\n\t</MSM>\r\n</WLANProfile>\r\n";
   Check(MachineItems.WifiName(wlan)=="Home","the network name is read from the profile");
   Check(MachineItems.WifiSkipReason(wlan)!=null&&MachineItems.WifiSkipReason(wlan).Contains("encrypted backups"),"a Wi-Fi network whose password is locked to the old PC is skipped, never added without its password");
   string clear=wlan.Replace("<protected>true</protected>","<protected>false</protected>").Replace("01000000D08C9DDF0115D1118C7A00C04FC297EB","plain-passphrase");
   Check(MachineItems.WifiSkipReason(clear)==null,"a Wi-Fi network from an encrypted backup (readable password) is added");
   string open=System.Text.RegularExpressions.Regex.Replace(wlan,@"\s*<sharedKey>.*?</sharedKey>","",System.Text.RegularExpressions.RegexOptions.Singleline).Replace("WPA3SAE","open");
   Check(MachineItems.WifiSkipReason(open)==null,"an open or enterprise network with no password is added");
   Check(MachineItems.WifiName("<WLANProfile xmlns=\"x\">\r\n<name>Caf&amp;e 5G</name>")=="Caf&e 5G","an escaped network name is decoded");
   string restoreSource=File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","..","src","MachineItems.cs"));
   int wifiBody=restoreSource.IndexOf("internal static void RestoreWifi(");
   Check(wifiBody>0&&restoreSource.IndexOf("wlan show profile name=",wifiBody)>0&&restoreSource.IndexOf("wlan show profile name=",wifiBody)<restoreSource.IndexOf("wlan add profile",wifiBody),"a network already on this PC is checked before any import, so it is never replaced");
   Check(BackgroundInstalls.CapabilitySourceBlocked(-2145123272)&&BackgroundInstalls.CapabilitySourceBlocked(unchecked((int)0x800F0954))&&!BackgroundInstalls.CapabilitySourceBlocked(0)&&!BackgroundInstalls.CapabilitySourceBlocked(3010),"after Windows Update is unreachable for one optional feature (0x80240438, as in the report) or WSUS blocks it, the rest are skipped instead of each waiting on Windows Update");

   // ---- Update existing files over an earlier restore of the same backup: identical files are left alone
   {
    string stored=Path.Combine(root,"update-stored"),target=Path.Combine(root,"update-target"),rollback=Path.Combine(root,"update-rollback");
    Directory.CreateDirectory(Path.Combine(stored,"Documents"));Directory.CreateDirectory(Path.Combine(target,"Documents"));
    var updateEntries=new List<Entry>();
    foreach(var item in new[]{new[]{"same.txt","identical content"},new[]{"changed.txt","backup content"},new[]{"new.txt","only in backup"}}){
     string relative=Path.Combine("Documents",item[0]),storedFile=Path.Combine(stored,relative);File.WriteAllText(storedFile,item[1]);
     updateEntries.Add(new Entry{Path=relative,Length=new FileInfo(storedFile).Length,Sha256=Migration.Hash(storedFile),ModifiedUtcTicks=File.GetLastWriteTimeUtc(storedFile).Ticks});
    }
    string same=Path.Combine(target,"Documents","same.txt"),changed=Path.Combine(target,"Documents","changed.txt");
    File.WriteAllText(same,"identical content");File.WriteAllText(changed,"older destination version");
    var stamp=new DateTime(2020,1,2,3,4,5,DateTimeKind.Utc);File.SetLastWriteTimeUtc(same,stamp);
    var updateLog=new List<string>();var copied=new List<string>();
    Migration.RestoreFilesConcurrent(stored,target,rollback,updateEntries,"Overwrite",updateLog.Add,null,copied.Add,4);
    Check(File.GetLastWriteTimeUtc(same)==stamp&&!File.Exists(Path.Combine(rollback,"Documents","same.txt"))&&!copied.Contains(Path.Combine("Documents","same.txt")),"Update existing files leaves an identical file untouched: no recopy, recovery copy or permission pass");
    Check(File.ReadAllText(changed)=="backup content"&&File.ReadAllText(Path.Combine(rollback,"Documents","changed.txt"))=="older destination version"&&File.ReadAllText(Path.Combine(target,"Documents","new.txt"))=="only in backup"&&copied.Count==2,"a changed file is still replaced with a recovery copy, and a missing file is restored");
    Check(updateLog.Any(m=>m.Contains("already identical to the backup")&&m.Contains("1 of 3"))&&!updateLog.Any(m=>m.StartsWith(Migration.UnchangedPrefix)),"identical files are summarized in one log line, not one line per file");
    File.WriteAllText(same,"identical contenT");File.SetLastWriteTimeUtc(same,stamp);copied.Clear();
    Migration.RestoreFilesConcurrent(stored,target,Path.Combine(root,"update-rollback-2"),updateEntries.Take(1).ToList(),"Overwrite",updateLog.Add,null,copied.Add,1);
    Check(File.ReadAllText(same)=="identical content"&&copied.Count==1,"a same-size file with different contents is not mistaken for identical (the hash decides)");
   }
   // ---- A profile whose domain name can't be looked up shows its folder name, keeping the SID as identity
   var orphan=new Profile{Sid="S-1-5-21-1-2-3-1001",Account="S-1-5-21-1-2-3-1001",Path=@"C:\Users\sampleuser"};
   Check(orphan.DisplayName()=="sampleuser (name not confirmed)"&&orphan.Account==orphan.Sid,"an unresolvable domain profile is shown by its folder name, marked not confirmed, and its identity stays the SID");
   Check(new Profile{Sid="S-1-5-21-1",Account=@"EXAMPLE\sampleuser",Path=@"C:\Users\sampleuser"}.DisplayName()==@"EXAMPLE\sampleuser","a resolved profile still shows its account name");
   Check(!new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(orphan).Contains("not confirmed"),"the display name is never written into a backup manifest");

   // ---- Restored fixProfile files get Windows' hidden/system attributes back; the old PC's icon caches are removed
   {
    string fixProfile=Path.Combine(root,"attr-profile");string fixDesktop=Path.Combine(fixProfile,"Desktop"),docs=Path.Combine(fixProfile,"Documents"),explorer=Path.Combine(fixProfile,@"AppData\Local\Microsoft\Windows\Explorer"),plainFolder=Path.Combine(fixProfile,"Projects");
    foreach(string d in new[]{fixDesktop,docs,explorer,plainFolder})Directory.CreateDirectory(d);
    var rel=new List<string>{@"Desktop\desktop.ini",@"Documents\desktop.ini",@"Projects\notes.txt",@"NTUSER.DAT",@"ntuser.ini",@"AppData\Local\Microsoft\Windows\UsrClass.dat",@"AppData\Local\IconCache.db",@"AppData\Local\Microsoft\Windows\Explorer\iconcache_48.db",@"Pictures\Thumbs.db"};
    Directory.CreateDirectory(Path.Combine(fixProfile,"Pictures"));
    foreach(string r in rel)File.WriteAllText(Path.Combine(fixProfile,r),"x");
    File.WriteAllText(Path.Combine(explorer,"thumbcache_256.db"),"x");File.WriteAllText(Path.Combine(explorer,"ExplorerStartupLog.etl"),"x");
    var fixLog=new List<string>();ProfileShellFixup.Apply(fixProfile,rel,fixLog.Add);
    Func<string,FileAttributes> attr=r=>File.GetAttributes(Path.Combine(fixProfile,r));
    Check((attr(@"Desktop\desktop.ini")&(FileAttributes.Hidden|FileAttributes.System))==(FileAttributes.Hidden|FileAttributes.System)&&(attr(@"Pictures\Thumbs.db")&FileAttributes.Hidden)!=0,"desktop.ini and Thumbs.db are hidden system files again after a restore");
    Check((new DirectoryInfo(fixDesktop).Attributes&FileAttributes.ReadOnly)!=0&&(new DirectoryInfo(docs).Attributes&FileAttributes.ReadOnly)!=0&&(new DirectoryInfo(plainFolder).Attributes&FileAttributes.ReadOnly)==0,"a folder with desktop.ini is marked so the shell applies it; other folders are untouched");
    Check((attr("NTUSER.DAT")&FileAttributes.Hidden)!=0&&(attr("ntuser.ini")&FileAttributes.System)!=0&&(attr(@"AppData\Local\Microsoft\Windows\UsrClass.dat")&FileAttributes.Hidden)!=0&&(new DirectoryInfo(Path.Combine(fixProfile,"AppData")).Attributes&FileAttributes.Hidden)!=0,"registry hives and AppData are hidden again");
    Check((attr(@"Projects\notes.txt")&(FileAttributes.Hidden|FileAttributes.System))==0,"ordinary files stay visible");
    Check(!File.Exists(Path.Combine(fixProfile,@"AppData\Local\IconCache.db"))&&!File.Exists(Path.Combine(explorer,"iconcache_48.db"))&&!File.Exists(Path.Combine(explorer,"thumbcache_256.db"))&&File.Exists(Path.Combine(explorer,"ExplorerStartupLog.etl")),"the old PC's icon and thumbnail caches are removed, other files in that folder are kept");
    Check(fixLog.Count==1&&fixLog[0].Contains("3 icon/thumbnail cache"),"one log line summarizes the attribute and cache repair");
    foreach(string d in new[]{fixDesktop,docs})new DirectoryInfo(d).Attributes&=~FileAttributes.ReadOnly;
    foreach(string f in Directory.GetFiles(fixProfile,"*",SearchOption.AllDirectories))File.SetAttributes(f,FileAttributes.Normal);
   }

   // ---- Microsoft Store apps are listed from the fixProfile's package data folders
   {
    var paths=new[]{@"AppData\Local\Packages\SpotifyAB.SpotifyMusic_zpdnekdrzrea0\LocalState\a.json",@"AppData\Local\Packages\MicrosoftCorporationII.QuickAssist_8wekyb3d8bbwe\Settings\settings.dat",@"AppData\Local\Packages\Microsoft.Windows.Photos_8wekyb3d8bbwe\AC\x",@"AppData\Local\Packages\Microsoft.UI.Xaml.2.8_8wekyb3d8bbwe\x",@"AppData\Local\Packages\c5e2524a-ea46-4f67-841f-6a9465d9d515_cw5n1h2txyewy\x",@"AppData\Local\Packages\5319275A.WhatsAppDesktop_cv1g1gvanyjgm\LocalState\x",@"AppData\Local\Packages\NotAFamilyFolder\x",@"Documents\Packages\Fake.App_8wekyb3d8bbwe\x",@"AppData\Local\Packages\SpotifyAB.SpotifyMusic_zpdnekdrzrea0\Settings\y"};
    var apps=StoreApps.FromNames(StoreApps.FamiliesFromPaths(paths));
    Check(apps.Count==3&&apps.Any(a=>a.Family=="SpotifyAB.SpotifyMusic_zpdnekdrzrea0")&&apps.Any(a=>a.Name=="MicrosoftCorporationII.QuickAssist")&&apps.Any(a=>a.Name=="5319275A.WhatsAppDesktop"),"user Store apps are read from the package folders; Windows parts, frameworks and non-package folders are left out");
    Check(StoreApps.Friendly(new StoreApp{Name="SpotifyAB.SpotifyMusic"})=="Spotify Music"&&StoreApps.Friendly(new StoreApp{Name="MicrosoftCorporationII.QuickAssist"})=="Quick Assist","Store app names are shown readably");
    Check(StoreApps.StoreLink(apps.First(a=>a.Name=="SpotifyAB.SpotifyMusic"))=="ms-windows-store://pdp/?PFN=SpotifyAB.SpotifyMusic_zpdnekdrzrea0","each app gets a Microsoft Store link by package family");
    string fixProfile=Path.Combine(root,"store-profile");Directory.CreateDirectory(Path.Combine(fixProfile,"Desktop"));Directory.CreateDirectory(Path.Combine(fixProfile,@"OneDrive - District\Desktop"));
    Directory.CreateDirectory(Path.Combine(fixProfile,@"AppData\Local\Packages\Clipchamp.Clipchamp_yxz26nhyzhsrt"));
    var storeLog=new List<string>();
    string text=StoreApps.Run(@"EXAMPLE\user",fixProfile,paths,storeLog.Add,()=>"I MicrosoftCorporationII.QuickAssist_8wekyb3d8bbwe\r\nP 5319275A.WhatsAppDesktop_cv1g1gvanyjgm\r\nI Microsoft.Windows.Photos_8wekyb3d8bbwe");
    string saved=Path.Combine(fixProfile,"Desktop",StoreApps.DesktopFileName),savedCloud=Path.Combine(fixProfile,@"OneDrive - District\Desktop",StoreApps.DesktopFileName);
    Check(text!=null&&text.Contains("4 in the old profile")&&text.Contains("2 already on this PC")&&text.Contains("2 to reinstall")&&text.Contains("Spotify Music")&&text.Contains("Clipchamp"),"apps already on this PC or provisioned are not listed to reinstall; data folders on disk count too");
    Check(File.Exists(saved)&&File.Exists(savedCloud)&&File.ReadAllText(saved).Contains("ms-windows-store://pdp/?PFN=SpotifyAB.SpotifyMusic_zpdnekdrzrea0")&&!File.ReadAllText(saved).Contains("PFN=MicrosoftCorporationII"),"the reinstall list with Store links is saved on the user's desktop (OneDrive desktop too)");
    Check(storeLog.Any(m=>m.StartsWith("WARNING: STORE APPS:")&&m.Contains("2 of 4")),"the log names the Store apps to reinstall");
    // A restore into a different account: an app only another account has goes on the list; a provisioned one doesn't.
    string other=StoreApps.Run(@"EXAMPLE\user",fixProfile,paths,storeLog.Add,()=>"I MicrosoftCorporationII.QuickAssist_8wekyb3d8bbwe\r\nP 5319275A.WhatsAppDesktop_cv1g1gvanyjgm",true);
    Check(other!=null&&other.Contains("1 already on this PC")&&other.Contains("3 to reinstall")&&other.Contains("Reinstall: Quick Assist")&&!other.Contains("Reinstall: Whats App"),"for a new account, apps installed only for someone else are listed with a Store link");
    var mine=StoreApps.List(Activator.CreateInstance(Type.GetType("Windows.Management.Deployment.PackageManager, Windows.Management.Deployment, ContentType=WindowsRuntime",true)),"FindPackagesForUser","");
    Check(mine.Count>0&&mine.All(f=>f.Contains("_")),"Windows' own app list is read without PowerShell");
    var failLog=new List<string>();string unknown=StoreApps.Run("u",Path.Combine(root,"store-none"),paths.Take(2),failLog.Add,()=>{throw new IOException("blocked");});
    Check(unknown!=null&&unknown.Contains("2 to reinstall")&&unknown.Contains("(not checked)"),"when this PC's apps can't be listed, every app is listed to reinstall");
    var planLog=new List<string>();StoreApps.LogPlan("u",paths,planLog.Add);
    Check(planLog.Count==1&&planLog[0].StartsWith("STORE APPS:")&&planLog[0].Contains("3 Microsoft Store app(s)"),"the restore plan names the old profile's Store apps before restoring");
    Check(DiagnosticReport.SummaryLine("WARNING: STORE APPS: u: 2 of 4"),"report summary keeps Store app lines");
   }
   // ---- Fresh profile restore into a different account rewrites the registry for that account
   {
    const string oldSid="S-1-5-21-1436768124-595946597-1862565094-303863",newSid="S-1-5-21-3139563765-1083886591-3303229178-1006";
    var rw=new ProfileRetarget.Rewriter(@"C:\Users\sampleuser",@"C:\Users\proftest",oldSid,newSid);
    Check(rw.Rewrite(@"C:\Users\sampleuser\Desktop")==@"C:\Users\proftest\Desktop"&&rw.Rewrite(@"c:\users\sampleuser")==@"C:\Users\proftest"&&rw.Rewrite(@"""C:\Users\sampleuser\AppData\Local\app.exe"" --x")==@"""C:\Users\proftest\AppData\Local\app.exe"" --x","the old profile folder becomes the new one, any case, inside quotes and paths");
    Check(rw.Rewrite(@"C:\Users\sampleuser2\x")==@"C:\Users\sampleuser2\x"&&rw.Rewrite(@"C:\Users\sampleuser.EXAMPLE")==@"C:\Users\sampleuser.EXAMPLE"&&rw.Rewrite(@"D:\Backup\C:\Users\sampleuserx")==@"D:\Backup\C:\Users\sampleuserx","a different folder that merely starts with the same name is never changed");
    Check(rw.Rewrite("C:/Users/sampleuser/a")=="C:/Users/proftest/a"&&rw.Rewrite(@"{""p"":""C:\\Users\\sampleuser\\a""}")==@"{""p"":""C:\\Users\\proftest\\a""}"&&rw.Rewrite(@"x;C:\Users\sampleuser;y")==@"x;C:\Users\proftest;y","forward-slash and escaped forms are rewritten too");
    Check(rw.Rewrite(oldSid+"_Classes")==newSid+"_Classes"&&rw.Rewrite(oldSid+"1")==oldSid+"1"&&rw.RewriteSid("Policies\\"+oldSid)=="Policies\\"+newSid,"the old account SID becomes the new one, but not a longer SID");
    Check(rw.InBinary(System.Text.Encoding.Unicode.GetBytes(@"xx C:\Users\sampleuser\Pictures\a.jpg"))&&!rw.InBinary(new byte[16]),"binary values naming the old folder are counted, not edited");
    var oldProfile=new Profile{Sid=oldSid,Path=@"C:\Users\sampleuser"};var rec=new ProfileRecord{Profile=oldProfile};
    Check(ProfileRetarget.FreshAllowed(rec,new Profile{Sid=newSid,Path=@"C:\Users\proftest"})&&ProfileRetarget.FreshAllowed(rec,new Profile{Sid=oldSid,Path=@"C:\Users\sampleuser"})&&!ProfileRetarget.FreshAllowed(rec,new Profile{Sid=oldSid,Path=@"D:\Users\sampleuser"}),"Fresh restore is allowed into another account, or the same account at its own folder");
    Check(RestoreAccounts.NewProfileMode(oldProfile,new Profile{Sid=newSid,Path=@"C:\Users\proftest"},false)=="Replace","a new destination account gets Fresh profile restore by default");
    // The tree walk on an ordinary registry key: values, multi-strings, a SID-named key, and a permission for the old account.
    const string fakeOld="S-1-5-21-1-2-3-1001";var treeRw=new ProfileRetarget.Rewriter(@"C:\Users\sampleuser",@"C:\Users\proftest",fakeOld,newSid);
    string testPath=@"Software\ProfileWizardTests\"+Guid.NewGuid().ToString("N");
    try{
     using(var top=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(testPath)){
      top.SetValue("Desktop",@"C:\Users\sampleuser\Desktop");top.SetValue("Expand",@"%USERPROFILE%\x;C:\Users\sampleuser\y",Microsoft.Win32.RegistryValueKind.ExpandString);top.SetValue("Multi",new[]{@"C:\Users\sampleuser\a","keep"});top.SetValue("Other",@"C:\Users\someone\a");top.SetValue("Blob",System.Text.Encoding.Unicode.GetBytes(@"C:\Users\sampleuser\b"));
      using(var child=top.CreateSubKey(fakeOld))child.SetValue("Path",@"C:\Users\sampleuser");
      using(var secured=top.CreateSubKey("Secured")){var sec=secured.GetAccessControl();sec.AddAccessRule(new System.Security.AccessControl.RegistryAccessRule(new System.Security.Principal.SecurityIdentifier(fakeOld),System.Security.AccessControl.RegistryRights.ReadKey,System.Security.AccessControl.AccessControlType.Allow));secured.SetAccessControl(sec);}
      var stats=new RetargetStats();
      ProfileRetarget.RewriteTree(top,treeRw,new System.Security.Principal.SecurityIdentifier(fakeOld),new System.Security.Principal.SecurityIdentifier(newSid),(k,n)=>k.OpenSubKey(n,Microsoft.Win32.RegistryKeyPermissionCheck.ReadWriteSubTree,System.Security.AccessControl.RegistryRights.FullControl),(k,a,b)=>{using(var src=k.OpenSubKey(a))using(var dst=k.CreateSubKey(b))foreach(string v in src.GetValueNames())dst.SetValue(v,src.GetValue(v),src.GetValueKind(v));k.DeleteSubKeyTree(a);return true;},stats);
      Check((string)top.GetValue("Desktop")==@"C:\Users\proftest\Desktop"&&(string)top.GetValue("Expand",null,Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames)==@"%USERPROFILE%\x;C:\Users\proftest\y"&&top.GetValueKind("Expand")==Microsoft.Win32.RegistryValueKind.ExpandString&&((string[])top.GetValue("Multi"))[0]==@"C:\Users\proftest\a"&&(string)top.GetValue("Other")==@"C:\Users\someone\a","registry text values are rewritten and keep their type; unrelated values are untouched");
      Check(top.OpenSubKey(fakeOld)==null&&top.OpenSubKey(newSid)!=null&&(string)top.OpenSubKey(newSid).GetValue("Path")==@"C:\Users\proftest"&&stats.Renamed==1,"a key named after the old account is renamed to the new account");
      var rules=top.OpenSubKey("Secured").GetAccessControl().GetAccessRules(true,false,typeof(System.Security.Principal.SecurityIdentifier)).Cast<System.Security.AccessControl.RegistryAccessRule>().ToList();
Check(rules.Any(r=>r.IdentityReference.Value==newSid)&&!rules.Any(r=>r.IdentityReference.Value==fakeOld)&&stats.Acl>=1,"a registry permission for the old account is moved to the new account");
      Check(stats.Binary==1&&stats.Values==4&&stats.Failed==0,"one walk reports values, binary mentions and no failures");
     }
    }finally{try{Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\ProfileWizardTests",false);}catch{}}
   }

   // ---- Cross-account shortcuts: paths into the old profile folder follow the new folder
   {
    string fakeRoot=Path.Combine(Path.GetTempPath(),"PW-links-"+Guid.NewGuid().ToString("N"));
    try{
     string desk=Path.Combine(fakeRoot,"Desktop"),pins=Path.Combine(fakeRoot,@"AppData\Roaming\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar"),start=Path.Combine(fakeRoot,@"AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Tools");
     Directory.CreateDirectory(desk);Directory.CreateDirectory(pins);Directory.CreateDirectory(start);
     ProfileRetarget.WriteShortcut(Path.Combine(pins,"WinAuth.lnk"),@"C:\Users\oldguy\Desktop\WinAuth.exe",@"C:\Users\oldguy\Desktop","",@"C:\Users\oldguy\Desktop\WinAuth.exe");
     ProfileRetarget.WriteShortcut(Path.Combine(desk,"Chrome.lnk"),@"C:\Program Files\Google\Chrome\Application\chrome.exe",@"C:\Program Files\Google\Chrome\Application",@"--profile-directory=Default --user-data-dir=""C:\Users\oldguy\AppData\Local\Chrome""",@"C:\Users\oldguy\AppData\Local\Google\Chrome\User Data\Default\Google Profile.ico");
     ProfileRetarget.WriteShortcut(Path.Combine(desk,"Other.lnk"),@"C:\Users\oldguy2\tool.exe",@"C:\Windows","",@"C:\Windows\notepad.exe");
     ProfileRetarget.WriteShortcut(Path.Combine(start,"Deep.lnk"),@"C:\Users\OLDGUY\Documents\deep.exe","","","");
     string pinLink=Path.Combine(pins,"WinAuth.lnk");var stamp=new DateTime(2020,1,2,3,4,5,DateTimeKind.Utc);File.SetLastWriteTimeUtc(pinLink,stamp);File.SetAttributes(pinLink,FileAttributes.ReadOnly);
     var linkRewriter=new ProfileRetarget.Rewriter(@"C:\Users\oldguy",@"C:\Users\newguy","S-1-5-21-1-2-3-1001","S-1-5-21-1-2-3-1002");
     int seenLinks,failedLinks;string lastLinkError;int changedLinks=ProfileRetarget.RetargetShortcuts(fakeRoot,linkRewriter,out seenLinks,out failedLinks,out lastLinkError);
     Check(changedLinks==3&&seenLinks==4&&failedLinks==0,"shortcut fix changes the 3 shortcuts that name the old folder and leaves the other alone ("+changedLinks+"/"+seenLinks+", "+lastLinkError+")");
     var pin=ProfileRetarget.ReadShortcut(pinLink);
     Check(pin[0]==@"C:\Users\newguy\Desktop\WinAuth.exe"&&pin[1]==@"C:\Users\newguy\Desktop"&&pin[3]==@"C:\Users\newguy\Desktop\WinAuth.exe","a taskbar pin's target, start-in folder and icon follow the new folder");
     Check(File.GetLastWriteTimeUtc(pinLink)==stamp&&(File.GetAttributes(pinLink)&FileAttributes.ReadOnly)!=0,"a fixed shortcut keeps its date and read-only mark");
     var chrome=ProfileRetarget.ReadShortcut(Path.Combine(desk,"Chrome.lnk"));
     Check(chrome[0]==@"C:\Program Files\Google\Chrome\Application\chrome.exe"&&chrome[2].Contains(@"C:\Users\newguy\AppData\Local\Chrome")&&chrome[3]==@"C:\Users\newguy\AppData\Local\Google\Chrome\User Data\Default\Google Profile.ico","a program shortcut keeps its program and gets its arguments and icon fixed");
     var other=ProfileRetarget.ReadShortcut(Path.Combine(desk,"Other.lnk"));
     Check(other[0]==@"C:\Users\oldguy2\tool.exe","a folder that only starts with the old name is not changed");
     Check(ProfileRetarget.ReadShortcut(Path.Combine(start,"Deep.lnk"))[0]==@"C:\Users\newguy\Documents\deep.exe","Start menu subfolders are fixed and case does not matter");
    }finally{try{foreach(string f in Directory.GetFiles(fakeRoot,"*",SearchOption.AllDirectories))File.SetAttributes(f,FileAttributes.Normal);Directory.Delete(fakeRoot,true);}catch{}}
   }

   // ---- A new account's blank-profile recovery copy is removed after a successful restore
   {
    string users=Path.Combine(Path.GetTempPath(),"PW-users-"+Guid.NewGuid().ToString("N"));
    try{
     string newRoot=Path.Combine(users,"proftest3"),leftover=newRoot+".ProfileWizard-20261212172923-50be0000",other=Path.Combine(users,"sampleuser.ProfileWizard-20261212172923-11111111");
     Directory.CreateDirectory(Path.Combine(leftover,@"AppData\Local\Microsoft\Windows"));Directory.CreateDirectory(newRoot);Directory.CreateDirectory(other);
     string hive=Path.Combine(leftover,"NTUSER.DAT");File.WriteAllText(hive,"x");File.SetAttributes(hive,FileAttributes.Hidden|FileAttributes.System|FileAttributes.ReadOnly);
     File.WriteAllText(Path.Combine(leftover,@"AppData\Local\Microsoft\Windows\UsrClass.dat"),"x");File.SetAttributes(Path.Combine(leftover,"AppData"),FileAttributes.Hidden|FileAttributes.Directory);
     File.WriteAllText(Path.Combine(other,"keep.txt"),"keep");
     var cleanupLog=new List<string>();
     Check(Migration.RemoveNewProfileLeftover(newRoot,leftover,cleanupLog.Add)&&!Directory.Exists(leftover)&&Directory.Exists(newRoot),"the new account's blank-profile copy is removed, hidden and read-only files included, and the restored profile stays");
     Check(!Migration.RemoveNewProfileLeftover(newRoot,other,cleanupLog.Add)&&File.Exists(Path.Combine(other,"keep.txt")),"a recovery folder belonging to another profile is never removed");
     Check(!Migration.RemoveNewProfileLeftover(newRoot,Path.Combine(Path.GetTempPath(),"proftest3.ProfileWizard-x"),cleanupLog.Add),"a folder outside the profile's parent folder is refused");
    }finally{try{foreach(string f in Directory.GetFiles(users,"*",SearchOption.AllDirectories))File.SetAttributes(f,FileAttributes.Normal);Directory.Delete(users,true);}catch{}}
   }

   // ---- Broken profiles: TEMP sign-ins, .bak entries, missing files and leftover folders
   {
    string users=Path.Combine(Path.GetTempPath(),"PW-health-"+Guid.NewGuid().ToString("N"));string me=System.Security.Principal.WindowsIdentity.GetCurrent().User.Value;
    try{
     string own=Path.Combine(users,"jsmith"),temp=Path.Combine(users,"TEMP"),temp1=Path.Combine(users,"TEMP.001"),stray=Path.Combine(users,"olduser"),good=Path.Combine(users,"good");
     foreach(string dir in new[]{own,temp,temp1,stray,good,Path.Combine(users,"Public"),Path.Combine(users,"Default"),Path.Combine(users,"x.ProfileWizard-1")})Directory.CreateDirectory(dir);
     File.WriteAllText(Path.Combine(own,"NTUSER.DAT"),"x");File.WriteAllText(Path.Combine(good,"NTUSER.DAT"),"x");Directory.CreateDirectory(Path.Combine(temp1,@"AppData\Local"));File.WriteAllText(Path.Combine(temp1,@"AppData\Local\a.txt"),"x");File.SetAttributes(Path.Combine(temp1,@"AppData\Local\a.txt"),FileAttributes.Hidden|FileAttributes.ReadOnly);
     var entries=new List<ProfileHealth.Entry>{
      new ProfileHealth.Entry{Key=me+".bak",Sid=me,Bak=true,Path=own},new ProfileHealth.Entry{Key=me,Sid=me,Path=temp},
      new ProfileHealth.Entry{Key="S-1-5-21-1-2-3-2001",Sid="S-1-5-21-1-2-3-2001",Path=Path.Combine(users,"gone")},
      new ProfileHealth.Entry{Key="S-1-5-21-1-2-3-2002",Sid="S-1-5-21-1-2-3-2002",Path=stray},
      new ProfileHealth.Entry{Key="S-1-5-21-1-2-3-2003",Sid="S-1-5-21-1-2-3-2003",Path=good}};
     var found=ProfileHealth.Find(entries,Directory.GetDirectories(users),Directory.Exists,pp=>File.Exists(Path.Combine(pp,"NTUSER.DAT")),who=>"PC\\"+who.Substring(who.Length-4));
     var tempSignIn=found.Single(x=>x.Sid==me);
     Check(tempSignIn.Kind.Contains("TEMP")&&tempSignIn.CanRepair&&tempSignIn.Path==own&&tempSignIn.TempPath==temp,"an account whose entry was renamed .bak is found as signing in to TEMP, pointing at its real folder");
     Check(found.Any(x=>x.Sid=="S-1-5-21-1-2-3-2001"&&x.Kind=="Profile folder is missing")&&found.Any(x=>x.Sid=="S-1-5-21-1-2-3-2002"&&x.Kind=="NTUSER.DAT is missing"),"a missing profile folder and a missing NTUSER.DAT are found");
     Check(found.Any(x=>x.Path==temp1&&x.CanDelete&&x.Kind=="Leftover TEMP folder")&&!found.Any(x=>x.Path==temp&&x.CanDelete),"TEMP.001 is a leftover folder; the TEMP folder in use by the broken sign-in is not offered for deletion");
     Check(!found.Any(x=>x.Sid=="S-1-5-21-1-2-3-2003")&&!found.Any(x=>x.Path!=null&&(x.Path.EndsWith("Public")||x.Path.EndsWith("Default")||x.Path.Contains(".ProfileWizard-"))),"healthy profiles, Windows folders and recovery folders are not reported");
     // Repair and reset on a copy of the profile list (never the real one).
     using(var list=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\ProfileWizardTests\ProfileList")){
      using(var k=list.CreateSubKey(me+".bak")){k.SetValue("ProfileImagePath",own,Microsoft.Win32.RegistryValueKind.ExpandString);k.SetValue("State",0x8000,Microsoft.Win32.RegistryValueKind.DWord);k.SetValue("RefCount",3,Microsoft.Win32.RegistryValueKind.DWord);}
      using(var k=list.CreateSubKey(me))k.SetValue("ProfileImagePath",temp,Microsoft.Win32.RegistryValueKind.ExpandString);
      var fixLog=new List<string>();string fixedPath=ProfileHealth.Repair(list,me,fixLog.Add,false);
      using(var k=list.OpenSubKey(me))Check(fixedPath==own&&k!=null&&(string)k.GetValue("ProfileImagePath")==own&&(int)k.GetValue("State")==0&&(int)k.GetValue("RefCount")==0&&!list.GetSubKeyNames().Contains(me+".bak"),"Repair sign-in removes the TEMP entry, renames .bak back and resets State and RefCount");
      var owner=File.GetAccessControl(Path.Combine(own,"NTUSER.DAT")).GetOwner(typeof(System.Security.Principal.SecurityIdentifier)).Value;
      Check(owner==me&&fixLog.Any(l=>l.Contains("belongs to the account again")),"Repair sign-in gives NTUSER.DAT back to the account");
      string aside=ProfileHealth.Reset(list,me,own,fixLog.Add,false);
      Check(aside!=null&&aside.StartsWith(own+".broken-")&&Directory.Exists(aside)&&File.Exists(Path.Combine(aside,"NTUSER.DAT"))&&!Directory.Exists(own)&&!list.GetSubKeyNames().Contains(me),"Start a new profile moves the folder aside with its files and removes the profile entry");
     }
     ProfileHealth.DeleteLeftover(users,temp1,new[]{good},m=>{});
     Check(!Directory.Exists(temp1),"a leftover TEMP.001 folder is deleted, hidden and read-only files included");
     bool refused=false;try{ProfileHealth.DeleteLeftover(users,good,new[]{good},m=>{});}catch(IOException){refused=true;}
     bool outside=false;try{ProfileHealth.DeleteLeftover(users,Path.GetTempPath(),new string[0],m=>{});}catch(IOException){outside=true;}
     bool system=false;try{ProfileHealth.DeleteLeftover(users,Path.Combine(users,"Public"),new string[0],m=>{});}catch(IOException){system=true;}
     Check(refused&&outside&&system&&Directory.Exists(good),"a folder that belongs to a profile, a folder outside the users folder, and Public are never deleted");
    }finally{try{Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\ProfileWizardTests",false);}catch{}try{foreach(string f in Directory.GetFiles(users,"*",SearchOption.AllDirectories))File.SetAttributes(f,FileAttributes.Normal);Directory.Delete(users,true);}catch{}}
   }

   // ---- Only real warnings mark an operation "completed with warnings"
   Check(!DiagnosticReport.IsWarning(@"EXAMPLE\u: AppData\Local\Chrome\User Data\icons\warning.svg")&&!DiagnosticReport.IsWarning(@"EXAMPLE\u: Documents\WARNING.txt")&&!DiagnosticReport.IsWarning(@"EXAMPLE\u: src\warnings.py"),"a backed-up file named warning.* no longer marks the backup as having warnings");
   Check(!DiagnosticReport.IsWarning(CloudCapture.Exclusion(@"C:\Users\u\OneDrive\big.mp4"))&&!DiagnosticReport.IsWarning("NOTE: 10115"+CloudCapture.SummaryText)&&CloudCapture.IsSummary("10115"+CloudCapture.SummaryText),"online-only cloud files left in the cloud are a note, not a warning");
   Check(!DiagnosticReport.IsWarning("NOTE: APP COPY: Npcap: includes a kernel driver (.sys).")&&!DiagnosticReport.IsWarning("WI-FI: 4 Wi-Fi profile(s) exported; NOTE: 1 profile(s) could not be saved"),"kernel-driver and unsaveable-hotspot notes don't trigger the warnings pop-up");
   Check(DiagnosticReport.IsWarning("WARNING: STORE APPS: u: 2 of 4")&&DiagnosticReport.IsWarning("PRINTER WARNING (profile backup retained): x")&&DiagnosticReport.IsWarning("WI-FI: 3 added; WARNING: 1 failed")&&DiagnosticReport.IsWarning("Skipped locked file x"),"real warnings still mark the operation");
   Check(DiagnosticReport.SummaryLine("NOTE: APP COPY: x"),"notes stay in the report summary");
   Check(BackgroundInstalls.CapabilitySourceBlocked(unchecked((int)0x800F0950)),"DISM 0x800F0950 (feature files unavailable) skips the remaining optional features");

   // ---- Report summary keeps the new lines
   foreach(var line in new[]{"APP BUNDLE: Notepad++.Notepad++ 8.9.9.1 (wix) bundled.","Machine items collected in 00:01:02","PORTABLE APP: C:\\Tools carried","WARNING: WINDOWS FEATURE: X","WI-FI: 3 of 3","WARNING: PRINTERS: x","DOMAIN\\u: skipped 1 Outlook offline mailbox cache file(s)"})Check(DiagnosticReport.SummaryLine(line),"report summary keeps: "+line.Substring(0,Math.Min(36,line.Length)));
  }finally{try{Directory.Delete(root,true);}catch{}}
  Console.WriteLine(count+" machine-item checks passed. No installer, WinGet, DISM or netsh command was executed.");
 }
}
