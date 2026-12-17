using System;using System.IO;using System.Linq;using System.Collections.Generic;using System.Diagnostics;using System.Security.AccessControl;using System.Security.Principal;using ProfileWizard;
// Generated fixtures only. Verifies that streamed unpacking prepares a staged profile that can
// be published with one folder rename (permissions inherited, timestamps applied, exact bytes),
// that the listing check rejects extra/missing/changed items, and compares timings with the
// per-file promotion path on the same archive.
static class FreshPublishTests {
 static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
 static bool Grants(string path,string sid,bool directory){var rules=directory?Directory.GetAccessControl(path).GetAccessRules(true,true,typeof(SecurityIdentifier)):File.GetAccessControl(path).GetAccessRules(true,true,typeof(SecurityIdentifier));return rules.Cast<FileSystemAccessRule>().Any(r=>r.IdentityReference.Value==sid&&r.AccessControlType==AccessControlType.Allow&&(r.FileSystemRights&FileSystemRights.FullControl)==FileSystemRights.FullControl);}
 // Default Windows profile ACL plus the current (possibly non-elevated) test user, so the fixture is writable without elevation.
 static DirectorySecurity TestAccess(string sid){var acl=new DirectorySecurity();acl.SetAccessRuleProtection(true,false);foreach(var id in new[]{"S-1-5-18","S-1-5-32-544",sid,WindowsIdentity.GetCurrent().User.Value})acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(id),FileSystemRights.FullControl,InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));return acl;}
 static DirectorySecurity WindowsShaped(string sid,string extra){var acl=new DirectorySecurity();acl.SetSecurityDescriptorSddlForm("D:PAI(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)"+(extra==null?"":"(A;OICI;FA;;;"+extra+")")+"(A;;FA;;;"+sid+")(A;OICIIO;0x101f01ff;;;"+sid+")(A;;0x100020;;;S-1-15-3-65536-1)");return acl;}
 static void Main(string[] args){
  WorkerPolicy.Count=16;StagedProfiles.AccessOverride=TestAccess;int smallCount=args.Length>0?int.Parse(args[0]):3000;
  string sid="S-1-5-21-1-2-3-1001";string root=Path.GetFullPath(Path.Combine("artifacts","fresh-publish-"+Guid.NewGuid().ToString("N"))),source=Path.Combine(root,"source"),work=Path.Combine(root,"work");Directory.CreateDirectory(source);Directory.CreateDirectory(work);
  var rnd=new Random(59);var relatives=new List<string>();
  for(int i=0;i<smallCount;i++){string rel=String.Format(@"AppData\Local\Vendor{0}\App{1}\Cache\B{2}\f{3}.bin",i%7,i%23,i%90,i);byte[] d=new byte[rnd.Next(0,40000)];rnd.NextBytes(d);string p=Path.Combine(source,rel);Directory.CreateDirectory(Path.GetDirectoryName(p));File.WriteAllBytes(p,d);File.SetLastWriteTimeUtc(p,new DateTime(2024,1,1,0,0,0,DateTimeKind.Utc).AddMinutes(i));relatives.Add(rel);}
  for(int i=0;i<12;i++){string rel=@"Documents\Large\big"+i+".bin";byte[] d=new byte[rnd.Next(300000,3000000)];rnd.NextBytes(d);string p=Path.Combine(source,rel);Directory.CreateDirectory(Path.GetDirectoryName(p));File.WriteAllBytes(p,d);File.SetLastWriteTimeUtc(p,new DateTime(2023,6,1,0,0,0,DateTimeKind.Utc).AddHours(i));relatives.Add(rel);}
  File.WriteAllText(Path.Combine(source,"NTUSER.DAT"),"hive fixture");relatives.Add("NTUSER.DAT");File.WriteAllText(Path.Combine(source,@"Documents\資料.txt"),"Unicode fixture");relatives.Add(@"Documents\資料.txt");
  string archive=Path.Combine(root,"fixture.pwzst");var record=new ProfileRecord {Profile=new Profile {Sid=sid,Account="TEST\\fixture",Path=source},Files=new List<Entry>()};var package=new Package {Version=2,Id="fresh-publish-fixture",Computer="TEST",Complete=true,Profiles=new List<ProfileRecord>{record},Issues=new List<string>(),Warnings=new List<string>(),Exclusions=new List<string>()};
  PackageArchives.StreamCapture(work,archive,true,s=>{},new ProgressTracker(),delegate(Func<string,string,string,bool,Action<long>,Entry> sink){foreach(string rel in relatives)record.Files.Add(sink(Path.Combine(source,rel),"profiles\\"+sid+"\\"+rel,rel,true,null));Migration.Save(work,package);return package;},"zstd");
  Console.WriteLine("Fixture archive: "+record.Files.Count+" files, "+(record.Files.Sum(f=>f.Length)>>20)+" MiB");

  // 1. Streamed unpack prepares a publishable staged profile.
  var messages=new List<string>();var unpack=Stopwatch.StartNew();
  using(var selection=new PackageArchives.Selection(archive)){selection.Read(messages.Add,null);
   using(var lease=selection.Open(messages.Add,new ProgressTracker())){unpack.Stop();Console.WriteLine("UNPACK "+unpack.Elapsed);
    string staged=Migration.Inside(lease.Root,"profiles\\"+sid);
    Check(lease.IsPublishable(sid),"streamed unpack marks the staged profile publishable");
    var stagedAccess=Directory.GetAccessControl(staged,AccessControlSections.Access);
    Check(stagedAccess.AreAccessRulesProtected&&StagedProfiles.GrantsFullControl(stagedAccess,sid),"staged profile folder has protected profile permissions granting the user full control");
    Check(record.Files.All(e=>Grants(Migration.Inside(staged,e.Path),sid,false)),"every staged file inherits user full control as written");
    Check(record.Files.All(e=>File.GetLastWriteTimeUtc(Migration.Inside(staged,e.Path)).Ticks==e.ModifiedUtcTicks),"every staged file has its recorded modification time");
    Check(StagedProfiles.Matches(staged,record.Files,messages.Add),"listing check accepts the exact staged tree");
    // Negative listing checks.
    string extra=Path.Combine(staged,@"AppData\unexpected.txt");File.WriteAllText(extra,"x");Check(!StagedProfiles.Matches(staged,record.Files,messages.Add),"listing check rejects an extra staged file");File.Delete(extra);
    var withMissing=record.Files.Concat(new[]{new Entry{Path=@"Documents\missing.txt",Length=1,Sha256=new string('0',64),ModifiedUtcTicks=1}}).ToList();Check(!StagedProfiles.Matches(staged,withMissing,messages.Add),"listing check rejects a missing manifest file");
    var changed=record.Files.Select(e=>new Entry{Path=e.Path,Length=e.Path=="NTUSER.DAT"?e.Length+1:e.Length,Sha256=e.Sha256,ModifiedUtcTicks=e.ModifiedUtcTicks}).ToList();Check(!StagedProfiles.Matches(staged,changed,messages.Add),"listing check rejects a changed length");
    // Custom destination ACL must not match the default staged ACL.
    var custom=TestAccess(sid);custom.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier("S-1-5-32-545"),FileSystemRights.ReadAndExecute,InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
    Check(!StagedProfiles.SameAccess(custom,stagedAccess),"custom destination permissions disable whole-folder publish");
    Check(!StagedProfiles.ChildrenInheritSame(custom,stagedAccess),"an extra inheritable destination entry disables whole-folder publish");
    // Windows CreateProfile layout: user split into a folder-only entry plus an inherit-only GENERIC_ALL entry, and a root-only capability entry.
    var windowsShaped=WindowsShaped(sid,WindowsIdentity.GetCurrent().User.Value);
    Check(!StagedProfiles.SameAccess(windowsShaped,stagedAccess)&&StagedProfiles.ChildrenInheritSame(windowsShaped,stagedAccess),"Windows-created profile layout passes the same access to children as staging");
    Check(StagedProfiles.GrantsFullControl(windowsShaped,sid),"split folder/inherit-only user entries count as full control");
    var denied=WindowsShaped(sid,WindowsIdentity.GetCurrent().User.Value);denied.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid),FileSystemRights.Delete,AccessControlType.Deny));Check(!StagedProfiles.GrantsFullControl(denied,sid),"a deny entry disables whole-folder publish");
    var folderOnly=new DirectorySecurity();folderOnly.SetSecurityDescriptorSddlForm("D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;;FA;;;"+sid+")");Check(!StagedProfiles.GrantsFullControl(folderOnly,sid),"folder-only user access is not full control of the contents");
    StagedProfiles.AccessOverride=null;var defaultAccess=StagedProfiles.ProfileAccess(sid,null);StagedProfiles.AccessOverride=TestAccess;
    Check(StagedProfiles.ChildrenInheritSame(WindowsShaped(sid,null),defaultAccess)&&StagedProfiles.GrantsFullControl(defaultAccess,sid),"default staging ACL matches what a Windows-created profile passes to its contents");
    Check(StagedProfiles.SameAccess(TestAccess(sid),stagedAccess),"destination profile permissions match the staged folder");StagedProfiles.AccessOverride=null;Check(!StagedProfiles.SameAccess(StagedProfiles.ProfileAccess(sid,null),stagedAccess)&&StagedProfiles.GrantsFullControl(StagedProfiles.ProfileAccess(sid,null),sid)&&StagedProfiles.ProfileAccess(sid,null).AreAccessRulesProtected,"default Windows profile ACL is protected, grants the user, and differs from a custom ACL");StagedProfiles.AccessOverride=TestAccess;
    // 2. Publish with one same-volume rename into a fresh destination path.
    string destination=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\')),"pw-fresh-"+Guid.NewGuid().ToString("N"));
    var publish=Stopwatch.StartNew();Check(StagedProfiles.Matches(staged,record.Files,s=>{}),"pre-publish listing check");Directory.Move(staged,Migration.Fs(destination));publish.Stop();
    try{
     Console.WriteLine("WHOLE-FOLDER PUBLISH (listing check + rename): "+publish.Elapsed);
     Check(StagedProfiles.SameAccess(stagedAccess,Directory.GetAccessControl(destination,AccessControlSections.Access)),"published root keeps the profile permissions");
     Check(record.Files.All(e=>Migration.Hash(Migration.Inside(destination,e.Path))==e.Sha256),"published files have exact bytes");
     Check(record.Files.All(e=>Grants(Migration.Inside(destination,e.Path),sid,false)),"published files grant the user full control");
     Check(Grants(Path.Combine(destination,@"AppData\Local"),sid,true),"published folders grant the user full control");
     Check(record.Files.All(e=>File.GetLastWriteTimeUtc(Migration.Inside(destination,e.Path)).Ticks==e.ModifiedUtcTicks),"published files keep recorded timestamps");
     // Root-only finalization: the root gets the Windows-created entries exactly; children are not rewritten.
     string sample=Migration.Inside(destination,record.Files[5].Path),sampleBefore=File.GetAccessControl(sample).GetSecurityDescriptorSddlForm(AccessControlSections.Access);
     var rootClock=Stopwatch.StartNew();StagedProfiles.SetRootAccessOnly(destination,windowsShaped);rootClock.Stop();
     Check(StagedProfiles.SameAccess(windowsShaped,Directory.GetAccessControl(destination,AccessControlSections.Access)),"root finalization applies the original folder's exact entries ("+rootClock.ElapsedMilliseconds+" ms)");
     Check(File.GetAccessControl(sample).GetSecurityDescriptorSddlForm(AccessControlSections.Access)==sampleBefore,"root finalization does not rewrite child permissions");
     Check(record.Files.All(e=>Grants(Migration.Inside(destination,e.Path),sid,false))&&Grants(Path.Combine(destination,@"AppData\Local"),sid,true),"after root finalization every file and folder still grants the user full control");
    }finally{try{Directory.Delete(destination,true);}catch(Exception ex){Console.WriteLine("cleanup: "+ex.Message);}}
   }
  }
  // 3. Same archive through the per-file promotion path, for comparison.
  using(var selection=new PackageArchives.Selection(archive)){selection.Read(s=>{},null);
   using(var lease=selection.Open(s=>{},new ProgressTracker())){
    string target=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(Path.GetTempPath()).TrimEnd('\\')),"pw-perfile-"+Guid.NewGuid().ToString("N"));
    Migration.CreateRestoredProfileRoot(target,TestAccess(sid));
    try{
     var progress=new ProgressTracker();progress.Stage("Restoring",checked(record.Files.Sum(e=>ProgressTracker.Weight(e.Length))*5),5);int granted=0;var log=new List<string>();
     var timer=Stopwatch.StartNew();Migration.RestoreFilesConcurrent(Migration.Inside(lease.Root,"profiles\\"+sid),target,target+".rollback",record.Files,"Replace",log.Add,progress,null,0,true,sid,p=>granted++);timer.Stop();
     Console.WriteLine("PER-FILE PROMOTION: "+timer.Elapsed);foreach(var m in log)Console.WriteLine("  "+m);
     Check(granted==record.Files.Count&&record.Files.All(e=>Migration.Hash(Migration.Inside(target,e.Path))==e.Sha256),"per-file bulk promotion restores exact bytes with inline grants");
     Check(record.Files.All(e=>File.GetLastWriteTimeUtc(Migration.Inside(target,e.Path)).Ticks==e.ModifiedUtcTicks),"per-file bulk promotion keeps recorded timestamps");
     Check(progress.Snapshot().Completed==progress.Snapshot().Total,"per-file bulk promotion completes progress");
    }finally{try{Directory.Delete(target,true);}catch(Exception ex){Console.WriteLine("cleanup: "+ex.Message);}}
   }
  }
  try{Directory.Delete(root,true);}catch{}
  Console.WriteLine("Generated fixtures only; no real profile was touched.");
 }
}

