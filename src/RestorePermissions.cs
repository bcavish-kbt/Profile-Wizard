using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Security.AccessControl;
using Microsoft.Win32.SafeHandles;
using System.Text.RegularExpressions;
namespace ProfileWizard
{
    // Apply an object-only grant to each real item. Never delegate traversal to an ACL utility.
    internal static class RestorePermissions
    {
        [StructLayout(LayoutKind.Sequential)]struct AttributeTag {public uint Attributes,Tag;}
        [StructLayout(LayoutKind.Sequential)]struct Trustee {public IntPtr Multiple;public int MultipleOperation,Form,Type;public IntPtr Name;}
        [StructLayout(LayoutKind.Sequential)]struct ExplicitAccess {public uint Permissions;public int Mode;public uint Inheritance;public Trustee Trustee;}
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern SafeFileHandle CreateFileW(string path,uint access,uint share,IntPtr security,uint creation,uint flags,IntPtr template);
        [DllImport("kernel32.dll",SetLastError=true)]static extern bool GetFileInformationByHandleEx(SafeFileHandle file,int type,out AttributeTag info,uint size);
        [DllImport("advapi32.dll")]static extern uint GetSecurityInfo(SafeFileHandle handle,int type,uint information,out IntPtr owner,out IntPtr group,out IntPtr dacl,out IntPtr sacl,out IntPtr descriptor);
        [DllImport("advapi32.dll",CharSet=CharSet.Unicode)]static extern uint SetEntriesInAclW(uint count,ref ExplicitAccess entry,IntPtr oldAcl,out IntPtr newAcl);
        [DllImport("advapi32.dll")]static extern uint SetSecurityInfo(SafeFileHandle handle,int type,uint information,IntPtr owner,IntPtr group,IntPtr dacl,IntPtr sacl);
        [DllImport("kernel32.dll")]static extern IntPtr LocalFree(IntPtr memory);
        [DllImport("advapi32.dll")]static extern uint GetSecurityDescriptorLength(IntPtr descriptor);
        internal sealed class Result {public int Applied,LinksSkipped,MissingAuxiliary;}
        internal static string AuxiliaryHive(string relative)
        {
            relative=relative.Replace('/','\\');
            foreach(string hive in new[]{"NTUSER.DAT",@"AppData\Local\Microsoft\Windows\UsrClass.dat"}){
                if(!relative.StartsWith(hive+"{",StringComparison.OrdinalIgnoreCase)||relative.Length<=hive.Length+38)continue;
                Guid id;if(!Guid.TryParse(relative.Substring(hive.Length,38),out id))continue;
                if(Regex.IsMatch(relative.Substring(hive.Length+38),@"\A\.(?:TxR\.[0-9]+\.regtrans-ms|TMContainer[0-9]+\.regtrans-ms|TM\.blf)\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))return hive;
            }return null;
        }
        internal static bool MissingLeaf(Exception error)
        {
            for(var current=error;current!=null;current=current.InnerException){if(current is FileNotFoundException)return true;var native=current as Win32Exception;if(native!=null&&native.NativeErrorCode==2)return true;}return false;
        }
        sealed class FileResult:IDisposable
        {
            internal readonly Result Counts=new Result();internal readonly List<string> Messages=new List<string>();
            public void Dispose(){}
        }
        internal static Result ApplyFiles(string root,string sid,IEnumerable<string> relativeFiles,Action<string> log,ProgressTracker progress=null,int concurrency=0)
        {
            if(concurrency==0)concurrency=WorkerPolicy.Count;
            if(concurrency<1||concurrency>WorkerPolicy.Maximum)throw new ArgumentOutOfRangeException("concurrency");
            if(progress!=null)progress.CheckCancellation();root=Path.GetFullPath(root).TrimEnd('\\');Migration.EnsureNoLinks(root,root);
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var files=new List<string>();
            // Validate lexical containment before scheduling. Each worker checks actual
            // ancestors immediately before opening its leaf; do not scan them serially here.
            foreach(string relative in relativeFiles)if(seen.Add(Migration.Inside(root,relative,false)))files.Add(relative);
            var identity=new SecurityIdentifier(sid);byte[] bytes=new byte[identity.BinaryLength];identity.GetBinaryForm(bytes,0);var pinned=GCHandle.Alloc(bytes,GCHandleType.Pinned);var result=new Result();
            log("Permission pipeline: up to "+concurrency+" concurrent restored files; per-file path, handle, reparse and ACL checks remain enabled.");
            try{
                ConcurrentFiles.Run(files,concurrency,delegate(string relative){
                    if(progress!=null)progress.CheckCancellation();var item=new FileResult();
                    try{
                        string path=Migration.Inside(root,relative);
                        GrantFile(path,pinned.AddrOfPinnedObject());item.Counts.Applied++;if(progress!=null)progress.Add(1);
                    }catch(Exception ex){string hive=AuxiliaryHive(relative);if(hive==null||!MissingLeaf(ex)||!File.Exists(Migration.Inside(root,hive)))throw;item.Counts.MissingAuxiliary++;if(progress!=null)progress.Add(1);item.Messages.Add("WARNING: Missing auxiliary registry transaction file; permission grant skipped for this file only: "+relative+". The registry hive is present. Sign-in still needs testing.");}
                    return item;
                },delegate(FileResult item){result.Applied+=item.Counts.Applied;result.MissingAuxiliary+=item.Counts.MissingAuxiliary;foreach(string message in item.Messages)log(message);},()=>progress!=null&&progress.CancellationRequested);
            }finally{pinned.Free();}
            log("Restored-file permission pass complete: "+result.Applied+" files processed; "+result.MissingAuxiliary+" absent auxiliary registry transaction files. Existing destination folders and unrelated files were left unchanged.");return result;
        }
        static void GrantFile(string path,IntPtr sid)
        {
            try{
                using(var handle=CreateFileW(Migration.Fs(path),0x02020080,7,IntPtr.Zero,3,0x02200000,IntPtr.Zero)){
                    if(handle.IsInvalid)throw new Win32Exception(Marshal.GetLastWin32Error());AttributeTag info;if(!GetFileInformationByHandleEx(handle,9,out info,8))throw new Win32Exception(Marshal.GetLastWin32Error());
                    if((info.Attributes&(uint)(FileAttributes.ReparsePoint|FileAttributes.Directory))!=0)throw new IOException("Restored permission target is no longer a regular file: "+path);
                    Grant(handle,sid);
                }
            }catch(OperationCanceledException){throw;}catch(Exception ex){throw new IOException("Could not apply profile permissions at "+path+": "+ex.Message,ex);}
        }
        public static Result Apply(string root,string sid,Action<string> log,ProgressTracker progress=null)
        {
            if(progress!=null)progress.CheckCancellation();root=Path.GetFullPath(root).TrimEnd('\\');Migration.EnsureNoLinks(root,root);
            var identity=new SecurityIdentifier(sid);byte[] bytes=new byte[identity.BinaryLength];identity.GetBinaryForm(bytes,0);var pinned=GCHandle.Alloc(bytes,GCHandleType.Pinned);var result=new Result();
            try{Visit(root,pinned.AddrOfPinnedObject(),log,progress,result,0);}finally{pinned.Free();}
            log("Permission pass complete: "+result.Applied+" real files/folders processed; "+result.LinksSkipped+" reparse points left unchanged.");return result;
        }
        static void Visit(string path,IntPtr sid,Action<string> log,ProgressTracker progress,Result result,int depth)
        {
            if(progress!=null)progress.CheckCancellation();if(depth>512)throw new IOException("Permission traversal exceeded 512 real directories: "+path);
            try{
                var attributes=File.GetAttributes(Migration.Fs(path));if((attributes&FileAttributes.ReparsePoint)!=0){Skip(path,log,result);return;}
                bool directory=(attributes&FileAttributes.Directory)!=0;
                // MAXIMUM_ALLOWED suppresses SetSecurityInfo's automatic inheritance propagation.
                // Hold real directory handles without delete sharing while visiting their children.
                using(var handle=CreateFileW(Migration.Fs(path),0x02020080,directory?3u:7u,IntPtr.Zero,3,0x02200000,IntPtr.Zero)){
                    if(handle.IsInvalid)throw new Win32Exception(Marshal.GetLastWin32Error());AttributeTag info;if(!GetFileInformationByHandleEx(handle,9,out info,8))throw new Win32Exception(Marshal.GetLastWin32Error());
                    if((info.Attributes&(uint)FileAttributes.ReparsePoint)!=0){Skip(path,log,result);return;}
                    Grant(handle,sid);result.Applied++;if(progress!=null)progress.Add(1);
                    if(directory){foreach(string child in Directory.EnumerateFileSystemEntries(Migration.Fs(path)))Visit(child,sid,log,progress,result,depth+1);}
                }
            }catch(OperationCanceledException){throw;}catch(Exception ex){if(ex is IOException&&ex.Message.StartsWith("Could not apply profile permissions at ",StringComparison.Ordinal))throw;throw new IOException("Could not apply profile permissions at "+path+": "+ex.Message,ex);}
        }
        static void Skip(string path,Action<string> log,Result result){result.LinksSkipped++;log("Permission traversal excluded reparse point: "+path);}
        internal static bool SameDirectoryAccess(string first,string second)
        {
            var a=new RawSecurityDescriptor(first);var b=new RawSecurityDescriptor(second);
            if((a.ControlFlags&ControlFlags.DiscretionaryAclProtected)!=(b.ControlFlags&ControlFlags.DiscretionaryAclProtected))return false;
            if(a.DiscretionaryAcl==null||b.DiscretionaryAcl==null)return a.DiscretionaryAcl==null&&b.DiscretionaryAcl==null;
            byte[] x=new byte[a.DiscretionaryAcl.BinaryLength],y=new byte[b.DiscretionaryAcl.BinaryLength];a.DiscretionaryAcl.GetBinaryForm(x,0);b.DiscretionaryAcl.GetBinaryForm(y,0);if(x.Length!=y.Length)return false;for(int i=0;i<x.Length;i++)if(x[i]!=y[i])return false;return true;
        }
        internal static void SetDirectoryAccess(string path,string sddl)
        {
            Migration.EnsureNoLinks(path,path);var security=new RawSecurityDescriptor(sddl);byte[] bytes=new byte[security.BinaryLength];security.GetBinaryForm(bytes,0);var pinned=GCHandle.Alloc(bytes,GCHandleType.Pinned);
            try{using(var handle=CreateFileW(Migration.Fs(path),0x02020080,3,IntPtr.Zero,3,0x02200000,IntPtr.Zero)){
                if(handle.IsInvalid)throw new Win32Exception(Marshal.GetLastWin32Error());AttributeTag info;if(!GetFileInformationByHandleEx(handle,9,out info,8))throw new Win32Exception(Marshal.GetLastWin32Error());
                if((info.Attributes&(uint)FileAttributes.Directory)==0||(info.Attributes&(uint)FileAttributes.ReparsePoint)!=0)throw new IOException("Permission target is not a real directory: "+path);
                bool present,defaulted;IntPtr dacl;if(!GetSecurityDescriptorDacl(pinned.AddrOfPinnedObject(),out present,out dacl,out defaulted)||!present||dacl==IntPtr.Zero)throw new IOException("A present, non-null directory DACL is required.");
                uint protection=(security.ControlFlags&ControlFlags.DiscretionaryAclProtected)!=0?0x80000000u:0x20000000u;
                uint error=SetSecurityInfo(handle,1,4u|protection,IntPtr.Zero,IntPtr.Zero,dacl,IntPtr.Zero);if(error!=0)throw new Win32Exception((int)error);
            }}finally{pinned.Free();}
        }
        [DllImport("advapi32.dll",SetLastError=true)]static extern bool GetSecurityDescriptorDacl(IntPtr descriptor,out bool present,out IntPtr dacl,out bool defaulted);
        internal static void GrantDirectoryAccess(string path,string sid)
        {
            Migration.EnsureNoLinks(path,path);var identity=new SecurityIdentifier(sid);byte[] bytes=new byte[identity.BinaryLength];identity.GetBinaryForm(bytes,0);var pinned=GCHandle.Alloc(bytes,GCHandleType.Pinned);
            try{using(var handle=CreateFileW(Migration.Fs(path),0x02020080,3,IntPtr.Zero,3,0x02200000,IntPtr.Zero)){
                if(handle.IsInvalid)throw new Win32Exception(Marshal.GetLastWin32Error());AttributeTag info;if(!GetFileInformationByHandleEx(handle,9,out info,8))throw new Win32Exception(Marshal.GetLastWin32Error());
                if((info.Attributes&(uint)FileAttributes.Directory)==0||(info.Attributes&(uint)FileAttributes.ReparsePoint)!=0)throw new IOException("Permission target is not a real directory: "+path);
                Grant(handle,pinned.AddrOfPinnedObject(),3);
            }}finally{pinned.Free();}
        }
        internal static void GrantOnHandle(SafeFileHandle handle,string destinationSid)
        {
            var identity=new SecurityIdentifier(destinationSid);byte[] bytes=new byte[identity.BinaryLength];identity.GetBinaryForm(bytes,0);var pinned=GCHandle.Alloc(bytes,GCHandleType.Pinned);
            try{Grant(handle,pinned.AddrOfPinnedObject());}finally{pinned.Free();}
        }
        // Fresh-restore promotion: confirm the inherited DACL is present and non-empty, then
        // ensure the destination SID has full control (normally already satisfied by inheritance,
        // in which case nothing is written). Uses the open handle, never a second path lookup.
        internal static void VerifyAndGrantOnHandle(SafeFileHandle handle,IntPtr sid,string relative)
        {
            IntPtr owner,group,dacl,sacl,descriptor;uint error=GetSecurityInfo(handle,1,4,out owner,out group,out dacl,out sacl,out descriptor);if(error!=0)throw new Win32Exception((int)error);
            try{
                if(dacl==IntPtr.Zero)throw new IOException("Staged payload has a null DACL after inheriting destination permissions: "+relative);
                byte[] descriptorBytes=new byte[GetSecurityDescriptorLength(descriptor)];Marshal.Copy(descriptor,descriptorBytes,0,descriptorBytes.Length);var acl=new RawSecurityDescriptor(descriptorBytes,0).DiscretionaryAcl;
                if(acl==null||acl.Count==0)throw new IOException("Staged payload did not inherit destination permissions: "+relative);
            }finally{if(descriptor!=IntPtr.Zero)LocalFree(descriptor);}
            Grant(handle,sid);
        }
        static void Grant(SafeFileHandle handle,IntPtr sid,uint inheritance=0)
        {
            IntPtr owner,group,oldAcl,sacl,descriptor,newAcl=IntPtr.Zero;uint error=GetSecurityInfo(handle,1,4,out owner,out group,out oldAcl,out sacl,out descriptor);if(error!=0)throw new Win32Exception((int)error);
            try{
                // A null DACL already grants access to everyone; do not replace it with a restrictive ACL.
                if(oldAcl==IntPtr.Zero)return;
                byte[] descriptorBytes=new byte[GetSecurityDescriptorLength(descriptor)];Marshal.Copy(descriptor,descriptorBytes,0,descriptorBytes.Length);var acl=new RawSecurityDescriptor(descriptorBytes,0).DiscretionaryAcl;var identity=new SecurityIdentifier(sid);bool granted=false,denied=false;
                if(acl!=null)foreach(GenericAce ace in acl){var qualified=ace as QualifiedAce;if(qualified==null)continue;if(qualified.AceQualifier==AceQualifier.AccessDenied)denied=true;if(qualified.AceQualifier==AceQualifier.AccessAllowed&&qualified.SecurityIdentifier.Equals(identity)&&(qualified.AceFlags&AceFlags.InheritOnly)==0&&((uint)qualified.AccessMask&0x001F01FF)==0x001F01FF&&((uint)qualified.AceFlags&inheritance)==inheritance)granted=true;}
                if(granted&&!denied)return;
                var entry=new ExplicitAccess {Permissions=0x001F01FF,Mode=1,Inheritance=inheritance,Trustee=new Trustee {Form=0,Type=1,Name=sid}};
                error=SetEntriesInAclW(1,ref entry,oldAcl,out newAcl);if(error!=0)throw new Win32Exception((int)error);
                error=SetSecurityInfo(handle,1,4,IntPtr.Zero,IntPtr.Zero,newAcl,IntPtr.Zero);if(error!=0)throw new Win32Exception((int)error);
            }finally{if(newAcl!=IntPtr.Zero)LocalFree(newAcl);if(descriptor!=IntPtr.Zero)LocalFree(descriptor);}
        }
    }
}
