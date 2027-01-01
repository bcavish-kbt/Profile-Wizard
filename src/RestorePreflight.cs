using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.AccessControl;
using System.Security.Principal;
namespace ProfileWizard {
 internal static class RestorePreflight {
  internal static bool MissingFolderRecovery(Package package,ProfileRecord record,Profile target,string mode){
   return mode=="Replace"&&!package.FoldersOnly&&target!=null&&!target.Special&&!target.Loaded&&ProfileRetarget.FreshAllowed(record,target)&&record.Files.Any(f=>String.Equals(f.Path,"NTUSER.DAT",StringComparison.OrdinalIgnoreCase)&&f.Length>0);
  }
  internal static void Validate(Package package,ProfileRecord record,Profile target,string mode,string archive){
   if(target==null)throw new IOException("Destination profile registration is missing for "+record.Profile.Account+". Reopen the restore assistant to initialize the destination.");
   if(target.Special)throw new IOException("Destination is a protected Windows profile: "+target.Account+".");
   if(target.Loaded)throw new IOException("Destination profile is loaded by Windows: "+target.Account+" ("+target.Path+"). Sign this user out completely, including disconnected sessions, then retry from the Tech account. A locked session is still signed in.");
   if(mode!="Merge"&&mode!="Overwrite"&&mode!="Replace")throw new IOException("Unknown restore policy: "+mode);
   if(mode=="Replace"&&(package.FoldersOnly||!ProfileRetarget.FreshAllowed(record,target)))throw new IOException("Full replacement requires a full backup with the same destination SID and original profile path.");
   string root=Path.GetFullPath(target.Path).TrimEnd('\\')+"\\",input=Path.GetFullPath(archive).TrimEnd('\\')+"\\";
   if(input.StartsWith(root,StringComparison.OrdinalIgnoreCase)||root.StartsWith(input,StringComparison.OrdinalIgnoreCase))throw new IOException("Backup and destination profile must be separate folders.");
   Migration.EnsureNoLinks(root,root);
   if(!Directory.Exists(Migration.Fs(root))&&!MissingFolderRecovery(package,record,target,mode))throw new IOException("Windows still registers "+target.Account+" at "+target.Path+", but that folder is missing. This restore requires a full backup with the same SID, original path and NTUSER.DAT; a partial or cross-account restore cannot initialize that missing profile safely.");
  }
  internal static void Plans(Package package,IEnumerable<RestoreAccountPlan> plans,List<Profile> targets,string archive,Action<string> log=null){
   var selected=plans.Where(p=>p.Action!="Skip").ToList();
   if(selected.Select(p=>p.Account).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=selected.Count)throw new IOException("Each source must map to a separate destination.");
   foreach(var plan in selected){var record=package.Profiles.Single(p=>p.Profile.Sid==plan.SourceSid);var target=targets.FirstOrDefault(p=>p.Sid==plan.ResolvedSid);
    if(log!=null)log("Restore preflight destination: "+plan.Account+"; SID="+plan.ResolvedSid+"; action="+GuidedRestore.ActionLabel(plan.Action)+"; registered="+(target!=null)+(target==null?"":"; loaded="+target.Loaded+"; protected="+target.Special+"; folder exists="+Directory.Exists(Migration.Fs(target.Path))+"; folder="+target.Path));
    if(plan.CreateProfile){if(target!=null)throw new IOException("A destination profile appeared after review. Reopen the restore assistant: "+plan.Account);continue;}
    Validate(package,record,target,plan.Action,archive);
   }
  }
  internal static void CreateMissingRoot(string root,string sid){
   Migration.EnsureNoLinks(root,root);if(Directory.Exists(Migration.Fs(root))||File.Exists(Migration.Fs(root)))throw new IOException("Destination appeared after preflight; reopen the assistant before replacing it.");
   var acl=new DirectorySecurity();acl.SetAccessRuleProtection(true,false);
   foreach(var identity in new[]{sid,"S-1-5-18","S-1-5-32-544",WindowsIdentity.GetCurrent().User.Value}.Distinct())acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(identity),FileSystemRights.FullControl,InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
   Migration.CreateRestoredProfileRoot(root,acl);
  }
 }
}
