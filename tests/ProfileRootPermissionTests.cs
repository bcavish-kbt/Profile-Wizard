using System;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using ProfileWizard;
static class ProfileRootPermissionTests
{
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS "+text);}
    static bool UserGrant(string path,string sid,bool inheritance){return Directory.GetAccessControl(Migration.Fs(path)).GetAccessRules(true,true,typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Any(r=>r.IdentityReference.Value==sid&&r.AccessControlType==AccessControlType.Allow&&(r.FileSystemRights&FileSystemRights.FullControl)==FileSystemRights.FullControl&&(!inheritance||(r.InheritanceFlags&(InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit))==(InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit)));}
    static string Access(string path){return Directory.GetAccessControl(Migration.Fs(path)).GetSecurityDescriptorSddlForm(AccessControlSections.Access);}
    static void Main(){
        string root=Path.GetFullPath(Path.Combine("artifacts","profile-root-tests-"+Guid.NewGuid().ToString("N")));Directory.CreateDirectory(root);string original=Path.Combine(root,"original"),destination=Path.Combine(root,"restored"),sid="S-1-5-21-1-2-3-1001";Directory.CreateDirectory(original);
        var originalAcl=Directory.GetAccessControl(original);originalAcl.SetAccessRuleProtection(true,true);originalAcl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid),FileSystemRights.FullControl,InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));Directory.SetAccessControl(original,originalAcl);
        var saved=Directory.GetAccessControl(original);Migration.CreateRestoredProfileRoot(destination,saved);
        Check(RestorePermissions.SameDirectoryAccess(Access(destination),Access(original)),"replacement root preserves original DACL entries and protection; Windows auto-inheritance bookkeeping may differ");Check(Directory.GetAccessControl(destination).AreAccessRulesProtected&&UserGrant(destination,sid,true),"replacement root retains protected inheritable user access");
        string local=Path.Combine(destination,@"AppData\Local\Packages\test-package\AC");Directory.CreateDirectory(local);Check(UserGrant(local,sid,false),"new AppData/package directories inherit the destination user's full control");
        string file=Path.Combine(local,"settings.txt");File.WriteAllText(file,"synthetic data");Check(File.GetAccessControl(file).GetAccessRules(true,true,typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Any(r=>r.IdentityReference.Value==sid&&(r.FileSystemRights&FileSystemRights.FullControl)==FileSystemRights.FullControl),"new files inherit usable user access");
        bool existing=false;try{Migration.CreateRestoredProfileRoot(destination,saved);}catch(IOException){existing=true;}Check(existing,"an unexpectedly existing replacement root is not overwritten");
        string broken=Path.Combine(root,"broken"),child=Path.Combine(broken,"child");Directory.CreateDirectory(child);File.WriteAllText(Path.Combine(child,"keep.txt"),"keep unchanged");string childBefore=Access(child),fileBefore=File.GetAccessControl(Path.Combine(child,"keep.txt")).GetSecurityDescriptorSddlForm(AccessControlSections.Access);
        RestorePermissions.SetDirectoryAccess(broken,Access(original));Check(RestorePermissions.SameDirectoryAccess(Access(broken),Access(original)),"handle-based root repair reads back the expected original DACL");Check(Access(child)==childBefore&&File.GetAccessControl(Path.Combine(child,"keep.txt")).GetSecurityDescriptorSddlForm(AccessControlSections.Access)==fileBefore,"root repair does not automatically propagate across existing children");
        RestorePermissions.GrantDirectoryAccess(child,sid);Check(UserGrant(child,sid,true),"directory repair grants inheritable user access");Check(File.ReadAllText(Path.Combine(child,"keep.txt"))=="keep unchanged"&&File.GetAccessControl(Path.Combine(child,"keep.txt")).GetSecurityDescriptorSddlForm(AccessControlSections.Access)==fileBefore,"directory repair preserves existing file content and ACL");
        string after=Path.Combine(child,"new-child");Directory.CreateDirectory(after);Check(UserGrant(after,sid,false),"future child directories inherit repaired access");
        string once=Access(child);RestorePermissions.GrantDirectoryAccess(child,sid);Check(Access(child)==once,"directory repair is idempotent");
        string outside=Path.Combine(root,"outside"),link=Path.Combine(broken,"outside-link");Directory.CreateDirectory(outside);string outsideBefore=Access(outside);Migration.Run(Path.Combine(Environment.SystemDirectory,"cmd.exe"),"/d /c mklink /J "+Migration.Quote(link)+" "+Migration.Quote(outside),delegate{});
        bool blocked=false;try{RestorePermissions.GrantDirectoryAccess(link,sid);}catch(IOException){blocked=true;}Check(blocked&&Access(outside)==outsideBefore,"directory grant rejects a junction without changing its target");
        blocked=false;try{RestorePermissions.SetDirectoryAccess(link,Access(original));}catch(IOException){blocked=true;}Check(blocked&&Access(outside)==outsideBefore,"root DACL replacement rejects a junction without changing its target");
        Console.WriteLine("Profile-root ACL regression passed. Only generated workspace fixtures were modified: "+root);
    }
}
