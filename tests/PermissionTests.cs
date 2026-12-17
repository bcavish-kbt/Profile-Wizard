using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using ProfileWizard;
static class PermissionTests
{
    static int count;
    static void Check(bool value,string name){if(!value)throw new Exception(name);count++;Console.WriteLine("PASS "+name);}
    static string Acl(string path){return File.GetAccessControl(Migration.Fs(path)).GetSecurityDescriptorSddlForm(AccessControlSections.Access);}
    static void Junction(string link,string target){Migration.Run(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"cmd.exe"),"/d /c mklink /J "+Migration.Quote(link)+" "+Migration.Quote(target),delegate(string text){});}
    public static void Run(string artifacts)
    {
        string root=Path.Combine(artifacts,"permission-profile"),outside=Path.Combine(artifacts,"permission-outside");Directory.CreateDirectory(root);Directory.CreateDirectory(outside);string real=Path.Combine(root,"Documents");Directory.CreateDirectory(real);File.WriteAllText(Path.Combine(real,"example.txt"),"synthetic profile data");string outsideFile=Path.Combine(outside,"untouched.txt");File.WriteAllText(outsideFile,"outside profile");string outsideAcl=Acl(outsideFile),outsideDirectoryAcl=Directory.GetAccessControl(outside).GetSecurityDescriptorSddlForm(AccessControlSections.Access);
        Junction(Path.Combine(root,"Application Data"),root);Junction(Path.Combine(root,"Outside"),outside);
        string longDirectory=root;for(int i=0;i<6;i++)longDirectory=Path.Combine(longDirectory,"long-"+new String('a',45));Directory.CreateDirectory(Migration.Fs(longDirectory));string longFile=Path.Combine(longDirectory,"long.txt");File.WriteAllText(Migration.Fs(longFile),"long path test");
        string sid="S-1-5-21-1-2-3-1001";var messages=new List<string>();var timer=System.Diagnostics.Stopwatch.StartNew();var result=RestorePermissions.Apply(root,sid,messages.Add);timer.Stop();
        Check(result.LinksSkipped==2&&result.Applied>=9,"permission walker skips self-referencing and outside junctions without recursing");
        Check(timer.Elapsed.TotalSeconds<30,"cyclic Application Data permission pass completes promptly");
        Check(Acl(outsideFile)==outsideAcl&&Directory.GetAccessControl(outside).GetSecurityDescriptorSddlForm(AccessControlSections.Access)==outsideDirectoryAcl,"junction target file and directory ACLs stay unchanged");
        Check(File.GetAccessControl(Migration.Fs(longFile)).GetAccessRules(true,false,typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Any(r=>r.IdentityReference.Value==sid&&r.AccessControlType==AccessControlType.Allow&&(r.FileSystemRights&FileSystemRights.FullControl)==FileSystemRights.FullControl),"explicit destination SID grant reaches a real file beyond 260 characters");
        Check(messages.Any(m=>m.Contains("Application Data"))&&messages.Any(m=>m.Contains("Permission pass complete")),"permission output identifies skipped junctions and final counts");
        var second=RestorePermissions.Apply(root,sid,delegate(string message){});Check(second.Applied==result.Applied&&second.LinksSkipped==2,"permission retry remains bounded and processes the same real items");
        string before=Acl(Path.Combine(real,"example.txt"));var progress=new ProgressTracker();progress.RequestCancel();bool cancelled=false;try{RestorePermissions.Apply(root,sid,delegate(string message){},progress);}catch(OperationCanceledException){cancelled=true;}Check(cancelled&&before==Acl(Path.Combine(real,"example.txt")),"cancelled permission pass makes no further ACL changes");
        bool rejected=false;try{RestorePermissions.Apply(Path.Combine(root,"Application Data"),sid,delegate(string message){});}catch(IOException){rejected=true;}Check(rejected,"permission repair rejects a linked root instead of following it");
        string scoped=Path.Combine(artifacts,"scoped-profile");Directory.CreateDirectory(scoped);Directory.CreateDirectory(Path.Combine(scoped,"ProtectedUnrelated"));string restored=Path.Combine(scoped,"restored.txt"),kept=Path.Combine(scoped,"kept.txt"),hive=Path.Combine(scoped,"NTUSER.DAT");File.WriteAllText(restored,"copied data");File.WriteAllText(kept,"newer destination");File.WriteAllText(hive,"preserved registry");
        string keptAcl=Acl(kept),hiveAcl=Acl(hive),folderAcl=Directory.GetAccessControl(Path.Combine(scoped,"ProtectedUnrelated")).GetSecurityDescriptorSddlForm(AccessControlSections.Access),rootAcl=Directory.GetAccessControl(scoped).GetSecurityDescriptorSddlForm(AccessControlSections.Access);
        var entries=new List<Entry>{new Entry {Path="restored.txt",Length=new FileInfo(restored).Length,Sha256=Migration.Hash(restored)},new Entry {Path="kept.txt",Length=new FileInfo(kept).Length,Sha256=new String('0',64)},new Entry {Path="NTUSER.DAT",Length=new FileInfo(hive).Length,Sha256=Migration.Hash(hive)}};
        var matching=Migration.MatchingRestoreFiles(scoped,entries,true,delegate(string message){});Check(matching.SequenceEqual(new[]{"restored.txt"}),"permission retry includes only matching files and excludes newer files and Merge registry hives");
        var scopedResult=RestorePermissions.ApplyFiles(scoped,sid,matching,delegate(string message){});Check(scopedResult.Applied==1&&Acl(kept)==keptAcl&&Acl(hive)==hiveAcl,"scoped permission pass leaves preserved files and registry ACLs unchanged");
        Check(rootAcl==Directory.GetAccessControl(scoped).GetSecurityDescriptorSddlForm(AccessControlSections.Access)&&folderAcl==Directory.GetAccessControl(Path.Combine(scoped,"ProtectedUnrelated")).GetSecurityDescriptorSddlForm(AccessControlSections.Access),"scoped permission pass does not modify root or unrelated directory ACLs");
        string grantedAcl=Acl(restored);RestorePermissions.ApplyFiles(scoped,sid,matching,delegate(string message){});Check(Acl(restored)==grantedAcl,"already granted destination permissions are left unchanged on retry");
        string auxiliary="NTUSER.DAT{2ad838bb-efea-11ee-a54d-000d3a94eaa1}.TxR.0.regtrans-ms";
        var missingLogs=new List<string>();var auxiliaryResult=RestorePermissions.ApplyFiles(scoped,sid,new[]{auxiliary,"restored.txt"},missingLogs.Add);
        Check(auxiliaryResult.MissingAuxiliary==1&&auxiliaryResult.Applied==1&&missingLogs.Any(m=>m.StartsWith("WARNING:")),"absent GUID-qualified registry transaction sidecar is warned and other file permissions continue");
        foreach(string regular in new[]{"missing-document.txt","NTUSER.DAT.LOG1",@"Documents\"+auxiliary,"NTUSER.DAT{not-a-guid}.TxR.0.regtrans-ms"}){bool failed=false;try{RestorePermissions.ApplyFiles(scoped,sid,new[]{regular},delegate{});}catch(IOException){failed=true;}Check(failed,"ordinary file, hive log, nested lookalike or invalid GUID missing remains fatal: "+regular);}
        string noHive=Path.Combine(artifacts,"no-hive");Directory.CreateDirectory(noHive);bool absentHive=false;try{RestorePermissions.ApplyFiles(noHive,sid,new[]{auxiliary},delegate{});}catch(IOException){absentHive=true;}Check(absentHive,"missing transaction sidecar never hides an absent primary hive");
        Check(!RestorePermissions.MissingLeaf(new System.ComponentModel.Win32Exception(5)),"access-denied errors are never classified as missing auxiliary files");
        var sourceProfile=new Profile {Sid=sid,Path=scoped};var targetProfile=new Profile {Sid=sid,Path=scoped};
        Check(!Migration.PreservePermissionHives(sourceProfile,targetProfile,false)&&Migration.PreservePermissionHives(sourceProfile,targetProfile,true),"only same-SID same-folder full backups may include matching hives during permission repair");
        targetProfile.Path=noHive;Check(Migration.PreservePermissionHives(sourceProfile,targetProfile,false),"different-folder repairs preserve destination hives");targetProfile.Path=scoped;targetProfile.Loaded=true;
        bool loaded=false;try{Migration.ValidatePermissionTarget(targetProfile,scoped);}catch(IOException){loaded=true;}Check(loaded,"a destination that became loaded blocks permission changes");targetProfile.Loaded=false;Migration.ValidatePermissionTarget(targetProfile,scoped);
        var matchCancellation=new ProgressTracker();matchCancellation.RequestCancel();bool cancelledMatch=false;try{Migration.MatchingRestoreFiles(scoped,entries,true,delegate{},matchCancellation);}catch(OperationCanceledException){cancelledMatch=true;}Check(cancelledMatch,"parallel permission comparison respects cancellation");
        var fullMatching=Migration.MatchingRestoreFiles(scoped,entries,false,delegate{});Check(fullMatching.Contains("NTUSER.DAT")&&!fullMatching.Contains("kept.txt"),"full same-identity repair can include matching primary hive but still rejects changed files");
        string cleanupParent=Path.Combine(artifacts,"owned-cleanup"),recovery=Path.Combine(cleanupParent,"sample.ProfileBridge-retained");Directory.CreateDirectory(recovery);File.WriteAllText(Path.Combine(recovery,"keep.txt"),"original data");
        var clean=new PackageLease(cleanupParent,delegate{});string cleanRoot=clean.Root;Directory.CreateDirectory(Path.Combine(cleanRoot,"nested"));File.WriteAllText(Path.Combine(cleanRoot,"nested","temporary.txt"),"temporary");clean.Dispose();
        Check(!Directory.Exists(cleanRoot)&&File.ReadAllText(Path.Combine(recovery,"keep.txt"))=="original data","owned temporary cleanup removes staging while preserving adjacent original recovery folders");
        var altered=new PackageLease(cleanupParent,delegate{});File.WriteAllText(Path.Combine(Path.GetDirectoryName(altered.Root),"owner.id"),"different owner");altered.Dispose();Check(Directory.Exists(altered.Root),"changed ownership marker blocks automatic cleanup");
        var linked=new PackageLease(cleanupParent,delegate{});Junction(Path.Combine(linked.Root,"outside"),outside);linked.Dispose();Check(Directory.Exists(linked.Root)&&File.Exists(outsideFile)&&Acl(outsideFile)==outsideAcl,"a junction inside staging blocks cleanup without touching its target");
        Console.WriteLine(count+" permission checks passed. Only synthetic workspace fixtures were modified.");
    }
    static void Main(){string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"permissions-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);Run(root);}
}
