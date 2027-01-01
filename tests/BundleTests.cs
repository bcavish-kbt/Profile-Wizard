using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using ProfileWizard;
static class BundleTests
{
    static void Check(bool condition,string text){if(!condition)throw new Exception(text);Console.WriteLine("PASS "+text);}
    static void Reject(Action action,string text){try{action();}catch(IOException){Check(true,text);return;}throw new Exception("Expected rejection: "+text);}
    static void Bundle(string folder,string[] names){Directory.CreateDirectory(folder);using(var file=File.Create(Path.Combine(folder,PortableToolBundle.FileName)))using(var zip=new ZipArchive(file,ZipArchiveMode.Create)){foreach(var name in names){using(var output=new StreamWriter(zip.CreateEntry(name).Open()))output.Write("synthetic test file");}}}
    // Revo Uninstaller Portable travels as its original ZIP inside the tools bundle and is expanded on first use.
    static void Revo(string parent)
    {
        string original=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","..","tools","revo",PortableTools.RevoZip));
        if(!File.Exists(original)){Console.WriteLine("SKIP Revo Uninstaller tests: tools\\revo\\"+PortableTools.RevoZip+" is not present");return;}
        string root=Path.Combine(parent,"revo-fixture"),cache=Path.Combine(parent,"revo-cache"),toolCache=Path.Combine(parent,"revo-tool-cache");Directory.CreateDirectory(root);
        using(var file=File.Create(Path.Combine(root,PortableToolBundle.FileName)))using(var zip=new ZipArchive(file,ZipArchiveMode.Create))using(var input=File.OpenRead(original))using(var output=zip.CreateEntry("revo/"+PortableTools.RevoZip).Open())input.CopyTo(output);
        Check(PortableToolBundle.Resolve(root,"revo\\"+PortableTools.RevoZip,toolCache)!="","tools bundle accepts the revo group");
        string zipPath=PortableToolBundle.Resolve(root,"revo\\"+PortableTools.RevoZip,toolCache);
        var watch=System.Diagnostics.Stopwatch.StartNew();string exe=PortableTools.ExpandRevo(zipPath,cache);long first=watch.ElapsedMilliseconds;
        Check(File.Exists(exe)&&exe.EndsWith(PortableTools.RevoExe)&&String.Equals(Migration.Hash(exe),PortableTools.RevoFiles[0,1],StringComparison.OrdinalIgnoreCase),"Revo's original Deflate64 ZIP expands and RevoUPort.exe matches the original ("+first+" ms)");
        for(int i=0;i<PortableTools.RevoFiles.GetLength(0);i++)Check(String.Equals(Migration.Hash(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(exe)),PortableTools.RevoFiles[i,0])),PortableTools.RevoFiles[i,1],StringComparison.OrdinalIgnoreCase),"expanded "+PortableTools.RevoFiles[i,0]+" matches the original");
        Check(Directory.GetDirectories(cache).Length==1,"no staging folder is left after expanding Revo");
        watch.Restart();Check(PortableTools.ExpandRevo(zipPath,cache)==exe,"an expanded Revo is reused ("+watch.ElapsedMilliseconds+" ms)");
        string program=Path.Combine(Path.GetDirectoryName(exe),"x64","RevoUn.exe");File.WriteAllText(program,"altered");
        Check(PortableTools.ExpandRevo(zipPath,cache)==exe&&String.Equals(Migration.Hash(program),PortableTools.RevoFiles[2,1],StringComparison.OrdinalIgnoreCase),"an altered Revo program file is replaced by a fresh copy from the ZIP");
        string fake=Path.Combine(parent,"revo-fake");Directory.CreateDirectory(Path.Combine(fake,"revo"));File.WriteAllText(Path.Combine(fake,"revo",PortableTools.RevoZip),"not the original download");
        PortableTools.BundleError=null;Check(PortableTools.FindRevo(fake,"",cache)==""&&PortableTools.BundleError!=null&&PortableTools.BundleError.Contains("not a ZIP"),"a file that isn't a ZIP is refused before Windows opens it");
        string loose=Path.Combine(parent,"revo-loose");string looseExe=Path.Combine(loose,"revo",PortableTools.RevoExe);Directory.CreateDirectory(Path.GetDirectoryName(looseExe));File.WriteAllText(looseExe,"fixture, never execute");
        Check(PortableTools.FindRevo(loose,"",cache)==looseExe,"an already-expanded Revo beside the app is used first");
        string savedExe=Path.Combine(parent,"revo-saved","RevoUPort.exe");Directory.CreateDirectory(Path.GetDirectoryName(savedExe));File.WriteAllText(savedExe,"fixture, never execute");
        Check(PortableTools.FindRevo(fake,savedExe,cache)==savedExe,"a located Revo EXE is remembered before the bundled ZIP");
        // Tools\Revo: the shipped ZIP, a newer ZIP dropped in its place, or an unzipped copy.
        string shipped=Path.Combine(parent,"revo-tools");Directory.CreateDirectory(Path.Combine(shipped,"Tools","Revo"));File.Copy(original,Path.Combine(shipped,"Tools","Revo",PortableTools.RevoZip));
        Check(String.Equals(Migration.Hash(PortableTools.FindRevo(shipped,"",cache)),PortableTools.RevoFiles[0,1],StringComparison.OrdinalIgnoreCase),"the original Revo ZIP in Tools\\Revo expands and is used");
        string newer=Path.Combine(parent,"revo-newer");Directory.CreateDirectory(Path.Combine(newer,"Tools","Revo"));
        using(var file=File.Create(Path.Combine(newer,"Tools","Revo",PortableTools.RevoZip)))using(var zip=new ZipArchive(file,ZipArchiveMode.Create)){foreach(var entry in new[]{"RevoUninstaller_Portable/RevoUPort.exe","RevoUninstaller_Portable/x64/RevoUn.exe"})using(var writer=new StreamWriter(zip.CreateEntry(entry).Open()))writer.Write("newer fixture "+entry+", never execute");}
        string newerExe=PortableTools.FindRevo(newer,"",cache);
        Check(newerExe.EndsWith("RevoUPort.exe")&&File.ReadAllText(newerExe).Contains("newer fixture")&&!newerExe.StartsWith(Path.GetFullPath(newer),StringComparison.OrdinalIgnoreCase),"a newer Revo ZIP in Tools\\Revo is accepted and expanded outside the USB");
        Check(PortableTools.FindRevo(newer,"",cache)==newerExe,"an expanded newer Revo is reused");
        string newerProgram=Path.Combine(Path.GetDirectoryName(newerExe),"x64","RevoUn.exe");File.WriteAllText(newerProgram,"altered");
        Check(PortableTools.FindRevo(newer,"",cache)==newerExe&&File.ReadAllText(newerProgram).Contains("newer fixture"),"an altered file in an expanded newer Revo is replaced from its ZIP");
        string unzipped=Path.Combine(parent,"revo-unzipped");string unzippedExe=Path.Combine(unzipped,"Tools","Revo","RevoUninstaller_Portable","RevoUPort.exe");Directory.CreateDirectory(Path.GetDirectoryName(unzippedExe));File.WriteAllText(unzippedExe,"fixture, never execute");File.Copy(original,Path.Combine(unzipped,"Tools","Revo",PortableTools.RevoZip));
        Check(PortableTools.FindRevo(unzipped,"",cache)==unzippedExe,"an unzipped Revo in Tools\\Revo is used directly");
        string tools=Path.Combine(parent,"tool-folders");string wiz=Path.Combine(tools,"Tools","WizTree","wiztree_4_35_portable",Environment.Is64BitOperatingSystem?"WizTree64.exe":"WizTree.exe");string glary=Path.Combine(tools,"Tools","Glary","Integrator_Portable.exe");
        foreach(var fixture in new[]{wiz,glary}){Directory.CreateDirectory(Path.GetDirectoryName(fixture));File.WriteAllText(fixture,"fixture, never execute");}
        Check(PortableTools.FindWizTree(tools,"")==wiz,"WizTree is found in Tools\\WizTree, even unzipped into a subfolder");
        Check(PortableTools.FindGlary(tools,"")==glary,"Glary is found in Tools\\Glary");    }
    public static void Run(string parent)
    {
        string root=Path.Combine(parent,"bundle-fixture"),cache=Path.Combine(parent,"bundle-cache");
        Bundle(root,new[]{"engines/zstd.exe","guportable/Integrator_Portable.exe","guportable/settings.ini","wiztree/WizTree64.exe","engines/LICENSE"});
        string executable=PortableToolBundle.Resolve(root,"engines\\zstd.exe",cache);
        Check(File.ReadAllText(executable)=="synthetic test file","tools bundle automatically expands into the supplied private cache without launching tools");
        Check(PortableToolBundle.Resolve(root,"engines\\zstd.exe",cache)==executable,"tools bundle reuses the same versioned cache");
        string preferences=PortableToolBundle.Resolve(root,"guportable\\settings.ini",cache);File.WriteAllText(preferences,"technician setting");
        string second=Path.Combine(parent,"bundle-second");Directory.CreateDirectory(second);File.Copy(Path.Combine(root,PortableToolBundle.FileName),Path.Combine(second,PortableToolBundle.FileName));
        Check(File.Exists(PortableToolBundle.Resolve(second,"wiztree\\WizTree64.exe",cache))&&File.ReadAllText(preferences)=="technician setting","cached utility settings survive bundle reuse");
        File.WriteAllText(executable,"changed executable!");string third=Path.Combine(parent,"bundle-third");Directory.CreateDirectory(third);File.Copy(Path.Combine(root,PortableToolBundle.FileName),Path.Combine(third,PortableToolBundle.FileName));
        Reject(delegate{PortableToolBundle.Resolve(third,"engines\\zstd.exe",cache);},"changed cached executable is rejected against bundle contents");
        string invalid=Path.Combine(parent,"bundle-traversal");Bundle(invalid,new[]{"engines/../../escaped.exe"});Reject(delegate{PortableToolBundle.Resolve(invalid,"engines\\zstd.exe",cache);},"tool bundle traversal is rejected before extraction");
        string duplicate=Path.Combine(parent,"bundle-duplicate");Bundle(duplicate,new[]{"engines/zstd.exe","engines/ZSTD.exe"});Reject(delegate{PortableToolBundle.Resolve(duplicate,"engines\\zstd.exe",cache);},"case-insensitive duplicate tool bundle entries are rejected");
        string unknown=Path.Combine(parent,"bundle-unknown");Bundle(unknown,new[]{"printer-library/overwrite.json"});Reject(delegate{PortableToolBundle.Resolve(unknown,"engines\\zstd.exe",cache);},"tools bundle cannot overwrite the editable printer library");
        Check(!File.Exists(Path.Combine(parent,"escaped.exe")),"invalid tools bundle writes no escaping file");
        Revo(parent);
        // Background cleanup: the owned folder is renamed, then handed to a separate delete process (stubbed here).
        var previousStart=PackageLease.StartDelete;bool previousFlag=PackageLease.BackgroundCleanup;
        try{
            string leaseParent=Path.Combine(parent,"lease-parent");Directory.CreateDirectory(leaseParent);string handed=null;
            PackageLease.BackgroundCleanup=true;PackageLease.StartDelete=delegate(string folder){handed=folder;return true;};
            var lease=new PackageLease(leaseParent,delegate{});string owned=Path.GetDirectoryName(lease.Root);File.WriteAllText(Path.Combine(lease.Root,"x.txt"),"x");
            Check(Path.GetFileName(owned).StartsWith(PackageLease.StagingPrefix),"working folders are named .profilewizard-");
            var system=new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.LocalSystemSid,null);
            var rules=Directory.GetAccessControl(owned).GetAccessRules(true,true,typeof(System.Security.Principal.SecurityIdentifier)).Cast<System.Security.AccessControl.FileSystemAccessRule>().ToList();
            Check(rules.Any(r=>r.IdentityReference.Equals(system)&&r.AccessControlType==System.Security.AccessControl.AccessControlType.Allow&&(r.FileSystemRights&System.Security.AccessControl.FileSystemRights.Read)==System.Security.AccessControl.FileSystemRights.Read),"SYSTEM (the Windows Installer service) can read installers unpacked into the working folder");
            Check(rules.All(r=>r.IdentityReference.Equals(system)||r.IdentityReference.Equals(System.Security.Principal.WindowsIdentity.GetCurrent().User)),"no one else is granted access to the working folder");
            lease.Dispose();
            Check(handed==owned&&Directory.Exists(owned),"cleanup hands the checked working folder, under its own name, to a background delete (renaming a large tree was slow)");
            Directory.Delete(handed,true);
            PackageLease.StartDelete=delegate(string folder){return false;};
            var secondLease=new PackageLease(leaseParent,delegate{});string secondOwned=Path.GetDirectoryName(secondLease.Root);secondLease.Dispose();
            Check(!Directory.Exists(secondOwned),"if the background delete can't start, the folder is deleted at once");
            PackageLease.BackgroundCleanup=false;
            var thirdLease=new PackageLease(leaseParent,delegate{});string thirdOwned=Path.GetDirectoryName(thirdLease.Root);thirdLease.Dispose();
            Check(!Directory.Exists(thirdOwned),"without background cleanup the folder is deleted in place");
            // The real background delete (rd /s /q) removes a junction inside the working folder without deleting through it.
            PackageLease.StartDelete=previousStart;PackageLease.BackgroundCleanup=true;
            string outside=Path.Combine(parent,"outside-target");Directory.CreateDirectory(outside);File.WriteAllText(Path.Combine(outside,"keep.txt"),"keep");
            var linked=new PackageLease(leaseParent,delegate{});string linkedOwned=Path.GetDirectoryName(linked.Root);
            File.WriteAllText(Path.Combine(linked.Root,"a.txt"),"a");
            var mk=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"cmd.exe"),"/d /c mklink /J \""+Path.Combine(linked.Root,"junction")+"\" \""+outside+"\""){UseShellExecute=false,CreateNoWindow=true});mk.WaitForExit();
            Check(File.Exists(Path.Combine(linked.Root,@"junction\keep.txt")),"test junction inside the working folder reaches an outside folder");
            var waited=System.Diagnostics.Stopwatch.StartNew();linked.Dispose();
            Check(waited.ElapsedMilliseconds<5000,"background cleanup returns at once, without walking or renaming every file");
            while(Directory.Exists(linkedOwned)&&waited.ElapsedMilliseconds<60000)System.Threading.Thread.Sleep(100);
            Check(!Directory.Exists(linkedOwned)&&File.ReadAllText(Path.Combine(outside,"keep.txt"))=="keep","the background delete removes the working folder and its junction, never the junction's target");            Check(PackageLease.IsStagingName(".profilebridge-0123")&&PackageLease.IsStagingName(".profilewizard-0123")&&!PackageLease.IsStagingName("profile"),"old and new working-folder names are both recognized");
            Check(Migration.IsRetainedName("sampleuser.ProfileBridge-20261206")&&Migration.IsRetainedName("sampleuser.ProfileWizard-20261207")&&!Migration.IsRetainedName("sampleuser"),"old and new retained-profile names are both recognized");
        }finally{PackageLease.StartDelete=previousStart;PackageLease.BackgroundCleanup=previousFlag;}
        string branded=Path.Combine(parent,"bundle-branded");Bundle(branded,new[]{"engines/zstd.exe","branding/ProfileWizard.png"});
        Check(File.Exists(PortableToolBundle.Resolve(branded,"engines\\zstd.exe",cache)),"tools bundle with the logo under branding/ still expands");
        using(var logo=Branding.FromBundle(Path.Combine(branded,PortableToolBundle.FileName),"ProfileWizard.png"))Check(logo!=null&&new StreamReader(logo).ReadToEnd()=="synthetic test file","logo is read straight from the tools bundle");
        Check(Branding.FromBundle(Path.Combine(branded,PortableToolBundle.FileName),"ProfileWizard.ico")==null&&Branding.FromBundle(Path.Combine(parent,"missing.pwtools"),"ProfileWizard.png")==null,"a missing logo or bundle just means no logo");
        string loose=Path.Combine(parent,"branding-loose");Directory.CreateDirectory(loose);File.WriteAllText(Path.Combine(loose,"ProfileWizard.png"),"loose");
        using(var logo=Branding.FromFolder(loose,"ProfileWizard.png"))Check(logo!=null&&new StreamReader(logo).ReadToEnd()=="loose","a loose branding folder still works");
    }
}
