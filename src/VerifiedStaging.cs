using System;
using System.IO;
using System.Runtime.InteropServices;
using System.ComponentModel;
using System.Security.Cryptography;
using System.Security.AccessControl;
using Microsoft.Win32.SafeHandles;
namespace ProfileWizard {
 // Consumes only verified, disposable unpack staging, never the user's archive or
 // a supplied package folder. A pinned handle prevents source replacement races.
 internal static class VerifiedStaging {
  [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern SafeFileHandle CreateFile(string name,uint access,uint share,IntPtr security,uint disposition,uint flags,IntPtr template);
  [DllImport("kernel32.dll",SetLastError=true)]static extern bool SetFileInformationByHandle(SafeFileHandle handle,int kind,IntPtr info,uint size);
  [DllImport("kernel32.dll",SetLastError=true)]static extern bool SetFileTime(SafeFileHandle handle,IntPtr created,IntPtr accessed,ref long written);
  [DllImport("advapi32.dll")]static extern uint SetSecurityInfo(SafeFileHandle handle,int type,uint information,IntPtr owner,IntPtr group,IntPtr dacl,IntPtr sacl);
  static void Rename(SafeFileHandle handle,string target){byte[] name=System.Text.Encoding.Unicode.GetBytes(Migration.Fs(target));int start=IntPtr.Size==8?20:12,length=start+name.Length+2;IntPtr data=Marshal.AllocHGlobal(length);try{for(int i=0;i<length;i++)Marshal.WriteByte(data,i,0);Marshal.WriteInt32(data,start-4,name.Length);Marshal.Copy(name,0,IntPtr.Add(data,start),name.Length);if(!SetFileInformationByHandle(handle,3,data,(uint)length))throw new Win32Exception(Marshal.GetLastWin32Error());}finally{Marshal.FreeHGlobal(data);}}
  static void Inherit(SafeFileHandle handle){IntPtr acl=Marshal.AllocHGlobal(8);try{for(int i=0;i<8;i++)Marshal.WriteByte(acl,i,0);Marshal.WriteByte(acl,0,2);Marshal.WriteInt16(acl,2,8);uint error=SetSecurityInfo(handle,1,0x20000004,IntPtr.Zero,IntPtr.Zero,acl,IntPtr.Zero);if(error!=0)throw new Win32Exception((int)error);}finally{Marshal.FreeHGlobal(acl);}}
  [DllImport("kernel32.dll",SetLastError=true)]static extern bool FlushFileBuffers(SafeFileHandle handle);
  static string Hash(Stream source,Action<long> advanced){using(var hash=FastHash.Sha256()){byte[] buffer=new byte[262144];int count;while((count=source.Read(buffer,0,buffer.Length))>0){hash.TransformBlock(buffer,0,count,null,0);if(advanced!=null)advanced(count);}hash.TransformFinalBlock(new byte[0],0,0);return FastHash.Hex(hash.Hash);}}
  // Bulk Fresh-restore promotion. The caller has already: checked same-volume once,
  // created and link-checked every destination folder once (DirectoryPlan), and
  // validated lexical containment of every path. Per file this still pins the staged
  // payload with a no-write-sharing handle, checks it is a single-link regular file of
  // the manifest length, verifies its SHA-256 BEFORE publication, inherits destination
  // permissions, confirms a non-empty DACL and destination SID grant on the handle, sets
  // the timestamp, and publishes with a non-replacing rename. It omits the second full
  // read-back (a rename moves no data) and per-file FlushFileBuffers; the caller flushes
  // the volume once at the end.
  internal static bool TryPromote(string source,string destination,Entry entry,Action<long> advanced,IntPtr destinationSid){
   if(entry.Compressed||File.Exists(destination))return false;
   string temporary=Path.Combine(Path.GetDirectoryName(destination),".pb-move-"+Guid.NewGuid().ToString("N")+".partial");bool renamed=false,published=false;
   try{using(var handle=CreateFile(source,0x80050100,1,IntPtr.Zero,3,0x08200000,IntPtr.Zero)){
    // GENERIC_READ|DELETE|WRITE_DAC|FILE_WRITE_ATTRIBUTES: no data-write access, so the
    // payload cannot change through this handle and antivirus does not rescan it on close.
    if(handle.IsInvalid)throw new Win32Exception(Marshal.GetLastWin32Error());using(var file=new FileStream(handle,FileAccess.Read,1,false)){
     var information=PackageArchives.SourceMetadata(file);if((information.Attributes&0x410)!=0||information.Links!=1||file.Length!=entry.Length)throw new IOException("Unpacked staging file is not a regular private payload: "+entry.Path);
     if(Hash(file,advanced)!=entry.Sha256)throw new IOException("Staged payload hash mismatch: "+entry.Path);
     Rename(handle,temporary);renamed=true;Inherit(handle);RestorePermissions.VerifyAndGrantOnHandle(handle,destinationSid,entry.Path);
     long modified=new DateTime(entry.ModifiedUtcTicks,DateTimeKind.Utc).ToFileTimeUtc();if(!SetFileTime(handle,IntPtr.Zero,IntPtr.Zero,ref modified))throw new Win32Exception(Marshal.GetLastWin32Error());
     // ReplaceIfExists is false: a file created by another process after the check is never replaced.
     Rename(handle,destination);published=true;
    }
   }return true;}catch(Win32Exception ex){throw new IOException("Verified staging promotion failed for "+entry.Path+": "+ex.Message,ex);}finally{if(renamed&&!published){try{File.Delete(temporary);}catch(IOException){}catch(UnauthorizedAccessException){}}}
  }
  // One volume-wide flush replaces hundreds of thousands of per-file flushes.
  // Requires administrator rights (the app always runs elevated). Returns false if unavailable.
  internal static bool FlushVolume(string path){
   string root=Migration.VolumeRoot(path);if(root.Length!=3||root[1]!=':')return false;
   using(var volume=CreateFile(@"\\.\"+root.Substring(0,2),0x40000000,3,IntPtr.Zero,3,0,IntPtr.Zero)){if(volume.IsInvalid)return false;return FlushFileBuffers(volume);}
  }
  internal static bool TryRestore(string source,string destination,Entry entry,Action<long> advanced,string destinationSid=null){
   if(entry.Compressed||File.Exists(Migration.Fs(destination))||!String.Equals(Migration.VolumeRoot(source),Migration.VolumeRoot(destination),StringComparison.OrdinalIgnoreCase))return false;
   Migration.EnsureNoLinks(source,source);Migration.EnsureNoLinks(destination,destination);Directory.CreateDirectory(Path.GetDirectoryName(Migration.Fs(destination)));string temporary=Path.Combine(Path.GetDirectoryName(destination),".pb-move-"+Guid.NewGuid().ToString("N")+".partial");
   try{using(var handle=CreateFile(Migration.Fs(source),0xc0050000,1,IntPtr.Zero,3,0x08200000,IntPtr.Zero)){
    if(handle.IsInvalid)throw new Win32Exception(Marshal.GetLastWin32Error());using(var file=new FileStream(handle,FileAccess.ReadWrite,65536,false)){
     var information=PackageArchives.SourceMetadata(file);if((information.Attributes&0x410)!=0||information.Links!=1||file.Length!=entry.Length)throw new IOException("Unpacked staging file is not a regular private payload: "+entry.Path);
     if(Hash(file,advanced)!=entry.Sha256)throw new IOException("Staged payload hash mismatch: "+entry.Path);
     Rename(handle,temporary);Inherit(handle);if(destinationSid!=null)RestorePermissions.GrantOnHandle(handle,destinationSid);
     var security=new RawSecurityDescriptor(File.GetAccessControl(Migration.Fs(temporary)).GetSecurityDescriptorBinaryForm(),0);if(security.DiscretionaryAcl==null||security.DiscretionaryAcl.Count==0)throw new IOException("Staged payload did not inherit destination permissions: "+entry.Path);
     file.Position=0;if(Hash(file,advanced)!=entry.Sha256)throw new IOException("Promoted payload read-back failed: "+entry.Path);
     long modified=new DateTime(entry.ModifiedUtcTicks,DateTimeKind.Utc).ToFileTimeUtc();if(!SetFileTime(handle,IntPtr.Zero,IntPtr.Zero,ref modified))throw new Win32Exception(Marshal.GetLastWin32Error());file.Flush(true);
     // This cannot replace a file created by another process after the initial check.
     Rename(handle,destination);if(!File.Exists(Migration.Fs(destination)))throw new IOException("The promoted payload did not arrive at its exact destination: "+entry.Path);
    }
   }return true;}catch(Win32Exception ex){throw new IOException("Verified staging promotion failed for "+entry.Path+": "+ex.Message,ex);}finally{try{File.Delete(Migration.Fs(temporary));}catch(IOException){}catch(UnauthorizedAccessException){}}
  }
 }
}
