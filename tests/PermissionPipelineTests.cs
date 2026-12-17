using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using ProfileWizard;
static class PermissionPipelineTests
{
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS "+text);}
    static string Acl(string path){return File.GetAccessControl(Migration.Fs(path)).GetSecurityDescriptorSddlForm(AccessControlSections.Access);}
    static void Main(){
        string root=Path.GetFullPath(Path.Combine("artifacts","permission-pipeline-"+Guid.NewGuid().ToString("N")));Directory.CreateDirectory(root);var timings=new List<double[]>();
        for(int round=0;round<2;round++){
            var times=new double[2];foreach(int parallel in round==0?new[]{0,1}:new[]{1,0}){
                string area=Path.Combine(root,"case-"+round+"-"+parallel);var files=new List<string>();
                for(int i=0;i<500;i++){string relative="a\\b\\c\\d\\folder"+(i%16)+"\\file"+i+".txt",path=Migration.Inside(area,relative);Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllText(path,"synthetic permission fixture");files.Add(relative);}
                string unrelated=Path.Combine(area,"unrelated.txt");File.WriteAllText(unrelated,"leave alone");string original=Acl(unrelated),directoryAcl=Directory.GetAccessControl(area).GetSecurityDescriptorSddlForm(AccessControlSections.Access),sid="S-1-5-21-1-2-3-1001";
                var progress=new ProgressTracker();progress.Stage("Permissions",files.Count);var clock=Stopwatch.StartNew();var result=RestorePermissions.ApplyFiles(area,sid,files,delegate{},progress,parallel==0?1:8);clock.Stop();times[parallel]=clock.Elapsed.TotalSeconds;
                Check(result.Applied==500&&progress.Snapshot().Completed==500,"all permission work counted exactly once");
                Check(files.All(f=>File.GetAccessControl(Migration.Inside(area,f)).GetAccessRules(true,true,typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Any(a=>a.IdentityReference.Value==sid&&a.AccessControlType==AccessControlType.Allow&&(a.FileSystemRights&FileSystemRights.FullControl)==FileSystemRights.FullControl)),"every fixture grants the requested SID");
                Check(Acl(unrelated)==original&&Directory.GetAccessControl(area).GetSecurityDescriptorSddlForm(AccessControlSections.Access)==directoryAcl,"unrelated file and parent directory ACLs stay unchanged");
            }timings.Add(times);Console.WriteLine("ACL-BENCH round="+round+" serial="+times[0].ToString("F3")+"s concurrent8="+times[1].ToString("F3")+"s");
        }
        Console.WriteLine("ACL-BENCH average serial="+timings.Average(t=>t[0]).ToString("F3")+"s concurrent8="+timings.Average(t=>t[1]).ToString("F3")+"s speedup="+(timings.Average(t=>t[0])/timings.Average(t=>t[1])).ToString("F2")+"x. Local synthetic fixtures, not a target-laptop timing prediction.");
        Console.WriteLine("Fixture retained: "+root);
    }
}
