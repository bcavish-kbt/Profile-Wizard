using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
namespace ProfileWizard {
 // On .NET Framework, SHA256.Create() returns SHA256Managed. The CNG implementation
 // produces identical digests and uses the OS (and SHA-NI where present), which is
 // several times faster on the sequential unpack thread and in promotion workers.
 internal static class FastHash {
  internal static SHA256 Sha256(){try{return new SHA256Cng();}catch(PlatformNotSupportedException){return SHA256.Create();}catch(CryptographicException){return SHA256.Create();}}
  internal static string Hex(byte[] digest){var text=new char[digest.Length*2];const string digits="0123456789abcdef";for(int i=0;i<digest.Length;i++){text[i*2]=digits[digest[i]>>4];text[i*2+1]=digits[digest[i]&15];}return new string(text);}
 }
 // Creates every staging/destination directory once, before file workers start, and
 // inspects each newly created directory for reparse points exactly once. File workers
 // then use lexical containment only, instead of re-querying every ancestor per file.
 internal static class DirectoryPlan {
  internal static int Create(string root,IEnumerable<string> relativeFiles){
   root=Path.GetFullPath(root).TrimEnd('\\');Migration.EnsureNoLinks(root,root);
   var directories=new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
   foreach(string relative in relativeFiles){string parent=Path.GetDirectoryName(relative);while(!String.IsNullOrEmpty(parent)&&directories.Add(parent))parent=Path.GetDirectoryName(parent);}
   // Parents first: one depth level at a time, each level in parallel (folder creation is
   // latency-bound by ACL inheritance and antivirus filters, not CPU).
   foreach(var level in directories.GroupBy(d=>d.Count(c=>c=='\\')).OrderBy(g=>g.Key)){
    var items=level.ToArray();
    try{System.Threading.Tasks.Parallel.ForEach(items,new System.Threading.Tasks.ParallelOptions{MaxDegreeOfParallelism=WorkerPolicy.Count},delegate(string relative){
     string full=Migration.Inside(root,relative,false);
     if(TryAttributes(full)==null&&!CreateDirectoryW(full,IntPtr.Zero)){int error=Marshal.GetLastWin32Error();if(error!=183)throw new IOException("Could not create restore folder "+full+": "+new System.ComponentModel.Win32Exception(error).Message);}
     // Verify the leaf once (its parent was verified at the previous level, the root above).
     var attributes=TryAttributes(full);
     if(attributes==null||(attributes.Value&FileAttributes.ReparsePoint)!=0||(attributes.Value&FileAttributes.Directory)==0)throw new IOException("Restore directory is a link or file, not a real folder: "+full);
    });}catch(AggregateException error){System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.Flatten().InnerExceptions[0]).Throw();}
   }
   return directories.Count;
  }
  [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool CreateDirectoryW(string path,IntPtr security);
  static FileAttributes? TryAttributes(string path){try{return File.GetAttributes(path);}catch(FileNotFoundException){return null;}catch(DirectoryNotFoundException){return null;}}
 }
 // Reads a non-seekable source (the native decoder's stdout pipe) on its own thread into a
 // bounded queue, so decoding continues while the consumer hashes and writes. Errors and the
 // end of stream (including the decoder's exit checks) are delivered to the consumer in order.
 internal sealed class ReadAheadStream:Stream {
  readonly Stream inner;readonly System.Threading.Thread thread;readonly System.Collections.Concurrent.BlockingCollection<byte[]> full,free;readonly int chunk;
  volatile bool stopping;Exception failure;byte[] current;int currentOffset,currentCount;bool ended,disposed;
  internal ReadAheadStream(Stream inner,int chunkSize=1048576,int chunks=32){
   this.inner=inner;chunk=chunkSize;full=new System.Collections.Concurrent.BlockingCollection<byte[]>(chunks);free=new System.Collections.Concurrent.BlockingCollection<byte[]>(chunks+1);for(int i=0;i<chunks+1;i++)free.Add(new byte[chunkSize+4]);
   thread=new System.Threading.Thread(Pump){IsBackground=true,Name="Decoded read-ahead"};thread.Start();
  }
  // Each buffer carries its byte count in its last four bytes; zero count marks the end.
  void Pump(){
   try{while(!stopping){byte[] buffer=free.Take();int filled=0,n;while(filled<chunk&&(n=inner.Read(buffer,filled,chunk-filled))>0)filled+=n;BitConverter.GetBytes(filled).CopyTo(buffer,chunk);full.Add(buffer);if(filled==0)return;}}
   catch(InvalidOperationException){if(!stopping){failure=new IOException("Decoded read-ahead stopped unexpectedly.");try{full.CompleteAdding();}catch(Exception){}}}
   catch(Exception ex){failure=ex;try{full.CompleteAdding();}catch(Exception){}}
  }
  public override int Read(byte[] buffer,int offset,int count){
   if(disposed)throw new ObjectDisposedException("ReadAheadStream");if(count==0)return 0;
   while(current==null||currentOffset>=currentCount){
    if(ended)return 0;if(current!=null){free.Add(current);current=null;}
    byte[] next;if(!full.TryTake(out next,System.Threading.Timeout.Infinite)){var error=failure;if(error is OperationCanceledException)throw new OperationCanceledException(error.Message,error);throw new IOException("Native decoder output failed: "+(error==null?"read-ahead ended":error.Message),error);}
    int n=BitConverter.ToInt32(next,chunk);if(n==0){ended=true;free.Add(next);return 0;}current=next;currentOffset=0;currentCount=n;
   }
   int take=Math.Min(count,currentCount-currentOffset);Buffer.BlockCopy(current,currentOffset,buffer,offset,take);currentOffset+=take;return take;
  }
  protected override void Dispose(bool disposing){
   if(disposing&&!disposed){disposed=true;stopping=true;
    // Unblock the pump: dispose the source (kills an unfinished decoder) and drain the queue.
    try{inner.Dispose();}catch(Exception){}
    byte[] spare;while(full.TryTake(out spare)){}try{free.TryAdd(new byte[chunk+4]);}catch(Exception){}
    thread.Join(5000);
   }
   base.Dispose(disposing);
  }
  public override bool CanRead{get{return !disposed;}}public override bool CanSeek{get{return false;}}public override bool CanWrite{get{return false;}}public override long Length{get{throw new NotSupportedException();}}public override long Position{get{throw new NotSupportedException();}set{throw new NotSupportedException();}}public override void Flush(){}public override long Seek(long o,SeekOrigin s){throw new NotSupportedException();}public override void SetLength(long v){throw new NotSupportedException();}public override void Write(byte[] b,int o,int c){throw new NotSupportedException();}
 }
 // Large payloads: the reader thread only copies decoded bytes into pooled buffers. One writer
 // thread hashes and writes each file in order, compares the digest with the manifest, applies
 // the recorded time, and hands the handle to a bounded closer (the antivirus scan happens on
 // close). Any failure stops the unpack; nothing is marked verified until Dispose succeeds.
 internal sealed class LargeWrites:IDisposable {
  sealed class Job{internal FileStream File;internal string Name,Sha256;internal long Length,Ticks,Written,Index;internal SHA256 Hash;}
  sealed class Chunk{internal Job Job;internal byte[] Buffer;internal int Count;internal bool End;}
  readonly System.Collections.Concurrent.BlockingCollection<Chunk> queue;readonly System.Collections.Concurrent.BlockingCollection<byte[]> pool;readonly System.Threading.Thread thread;readonly List<System.Threading.Tasks.Task> closing=new List<System.Threading.Tasks.Task>();readonly int closeLimit;
  internal readonly int ChunkSize;volatile Exception failure;bool disposed;Job current;
  internal long WaitTicks;
  internal LargeWrites(int closeLimit,int chunkSize=1048576,int chunks=48){
   this.closeLimit=Math.Max(1,closeLimit);ChunkSize=chunkSize;queue=new System.Collections.Concurrent.BlockingCollection<Chunk>(chunks);pool=new System.Collections.Concurrent.BlockingCollection<byte[]>(chunks);for(int i=0;i<chunks;i++)pool.Add(new byte[chunkSize]);
   thread=new System.Threading.Thread(Run){IsBackground=true,Name="Large-file writer"};thread.Start();
  }
  void Fail(Exception error){if(failure==null)failure=error;}
  long failureIndex=long.MaxValue;
  // The writer is ordered, so its first payload failure is also its earliest archive entry.
  internal long FailureIndex{get{return System.Threading.Interlocked.Read(ref failureIndex);}}
  internal Exception PayloadFailure;
  void Throw(){var error=failure;if(error!=null){if(error is OperationCanceledException)throw new OperationCanceledException(error.Message,error);throw new IOException(error.Message,error);}}
  internal void Begin(FileStream file,string name,long length,string sha256,long ticks,long index=0){Throw();if(current!=null)throw new InvalidOperationException("Previous large payload was not finished.");current=new Job{File=file,Name=name,Length=length,Sha256=sha256,Ticks=ticks,Index=index,Hash=FastHash.Sha256()};}
  internal byte[] Rent(){Throw();long start=System.Diagnostics.Stopwatch.GetTimestamp();byte[] buffer;while(!pool.TryTake(out buffer,100))Throw();WaitTicks+=System.Diagnostics.Stopwatch.GetTimestamp()-start;return buffer;}
  internal void Write(byte[] buffer,int count){if(current==null)throw new InvalidOperationException("No large payload started.");Throw();queue.Add(new Chunk{Job=current,Buffer=buffer,Count=count});}
  internal void Return(byte[] buffer){pool.Add(buffer);}
  internal void End(){if(current==null)throw new InvalidOperationException("No large payload started.");Throw();queue.Add(new Chunk{Job=current,End=true});current=null;}
  void Run(){
   foreach(var item in queue.GetConsumingEnumerable()){
    var job=item.Job;
    try{
     if(failure!=null){job.Hash.Dispose();job.File.Dispose();continue;}
     if(!item.End){job.Hash.TransformBlock(item.Buffer,0,item.Count,null,0);job.File.Write(item.Buffer,0,item.Count);job.Written+=item.Count;continue;}
     job.Hash.TransformFinalBlock(new byte[0],0,0);bool match=job.Written==job.Length&&String.Equals(FastHash.Hex(job.Hash.Hash),job.Sha256,StringComparison.OrdinalIgnoreCase);job.Hash.Dispose();
     if(!match){job.File.Dispose();throw new IOException("Streamed entry hash mismatch: "+job.Name);}
     if(job.Ticks>0)FileTimes.SetLastWrite(job.File,job.Ticks);
     foreach(var done in closing.Where(t=>t.IsCompleted).ToArray()){closing.Remove(done);if(done.IsFaulted)throw done.Exception.GetBaseException();}
     while(closing.Count>=closeLimit){System.Threading.Tasks.Task.WaitAny(closing.ToArray());foreach(var done in closing.Where(t=>t.IsCompleted).ToArray()){closing.Remove(done);if(done.IsFaulted)throw done.Exception.GetBaseException();}}
     var file=job.File;closing.Add(System.Threading.Tasks.Task.Run(()=>file.Dispose()));
    }
    catch(Exception ex){if(failure==null){PayloadFailure=ex;System.Threading.Interlocked.Exchange(ref failureIndex,job.Index);}Fail(ex);try{job.File.Dispose();}catch(Exception){}}
    finally{if(!item.End&&item.Buffer!=null)pool.Add(item.Buffer);}
   }
  }
  // Success path: waits until every payload is hashed, written, timed and closed.
  internal void Finish(){
   if(disposed)throw new ObjectDisposedException("LargeWrites");disposed=true;
   if(current!=null){Fail(new IOException("Unpack stopped before "+current.Name+" was complete."));queue.Add(new Chunk{Job=current,End=true});current=null;}
   queue.CompleteAdding();thread.Join();
   foreach(var task in closing)try{task.Wait();}catch(AggregateException ex){Fail(ex.GetBaseException());}
   closing.Clear();Throw();
  }
  // Abandon (the reader already failed): close every handle quietly so the original error surfaces.
  public void Dispose(){
   if(disposed)return;disposed=true;Fail(new OperationCanceledException("Unpack stopped."));
   if(current!=null){queue.Add(new Chunk{Job=current,End=true});current=null;}
   queue.CompleteAdding();thread.Join();
   foreach(var task in closing)try{task.Wait();}catch(AggregateException){}
   closing.Clear();
  }
 }
 internal static class FileTimes {
  [DllImport("kernel32.dll",SetLastError=true)]static extern bool SetFileTime(Microsoft.Win32.SafeHandles.SafeFileHandle handle,IntPtr created,IntPtr accessed,ref long written);
  // Set on the still-open write handle after the final write, so no later write or reopen is needed.
  internal static void SetLastWrite(FileStream file,long utcTicks){file.Flush();long value=new DateTime(utcTicks,DateTimeKind.Utc).ToFileTimeUtc();if(!SetFileTime(file.SafeFileHandle,IntPtr.Zero,IntPtr.Zero,ref value))throw new IOException("Could not set restored file time: "+new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()).Message);}
 }
 // Fresh-profile adoption: the unpacked profile folder is created up front with the
 // destination profile-folder permissions, so every file inherits its final ACL as it is
 // written. Restore can then publish the whole verified tree with one same-volume rename
 // instead of reopening, rehashing and moving each file (each reopen of a freshly written
 // file also costs an antivirus scan).
 internal static class StagedProfiles {
  // Test hook only (non-elevated generated-fixture tests); never set by the application.
  internal static Func<string,DirectorySecurity> AccessOverride;
  internal static DirectorySecurity ProfileAccess(string sid,Action<string> log){
   if(AccessOverride!=null)return AccessOverride(sid);
   // Prefer the registered destination folder's own permissions when it exists on this PC.
   try{
    string path=null;using(var key=Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\"+sid))if(key!=null)path=Environment.ExpandEnvironmentVariables(Convert.ToString(key.GetValue("ProfileImagePath")??""));
    if(!String.IsNullOrEmpty(path)&&Directory.Exists(Migration.Fs(path))){var existing=Directory.GetAccessControl(Migration.Fs(path),AccessControlSections.Access);if(existing.AreAccessRulesProtected){var copy=new DirectorySecurity();copy.SetSecurityDescriptorBinaryForm(existing.GetSecurityDescriptorBinaryForm(),AccessControlSections.Access);return copy;}}
   }catch(Exception ex){if(log!=null)log("Staging uses default profile-folder permissions; destination folder permissions were unreadable: "+ex.Message);}
   // The layout Windows' CreateProfile gives a new profile folder, so staged children inherit
   // exactly what they would under the real folder: SYSTEM and Administrators full control
   // (OI|CI); the user full control on the folder itself plus an inherit-only GENERIC_ALL|FA
   // entry for everything below. Root-only entries Windows adds (for example an app-container
   // capability) do not affect children and are copied onto the root after publishing.
   var raw=new RawAcl(GenericAcl.AclRevision,4);int index=0;
   foreach(var identity in new[]{"S-1-5-18","S-1-5-32-544"})raw.InsertAce(index++,new CommonAce(AceFlags.ObjectInherit|AceFlags.ContainerInherit,AceQualifier.AccessAllowed,0x001F01FF,new SecurityIdentifier(identity),false,null));
   raw.InsertAce(index++,new CommonAce(AceFlags.None,AceQualifier.AccessAllowed,0x001F01FF,new SecurityIdentifier(sid),false,null));
   raw.InsertAce(index++,new CommonAce(AceFlags.ObjectInherit|AceFlags.ContainerInherit|AceFlags.InheritOnly,AceQualifier.AccessAllowed,0x101F01FF,new SecurityIdentifier(sid),false,null));
   var descriptor=new RawSecurityDescriptor(ControlFlags.DiscretionaryAclPresent|ControlFlags.DiscretionaryAclProtected|ControlFlags.SelfRelative,null,null,null,raw);
   var bytes=new byte[descriptor.BinaryLength];descriptor.GetBinaryForm(bytes,0);var acl=new DirectorySecurity();acl.SetSecurityDescriptorBinaryForm(bytes,AccessControlSections.Access);
   return acl;
  }
  // File-object generic rights mapping (what children receive from a generic ACE).
  static uint MapGeneric(uint mask){uint mapped=mask&0x0FFFFFFF;if((mask&0x10000000)!=0)mapped|=0x001F01FF;if((mask&0x80000000)!=0)mapped|=0x00120089;if((mask&0x40000000)!=0)mapped|=0x00120116;if((mask&0x20000000)!=0)mapped|=0x001200A0;return mapped;}
  // True when every child file and folder created under either root receives the same effective
  // access: same protection, and the same multiset of inheritable entries (by type, SID, mapped
  // rights and OI/CI/no-propagate flags). Root-only entries and the inherit-only flag are ignored
  // because they do not reach children; the root itself is set exactly after publishing.
  internal static bool ChildrenInheritSame(DirectorySecurity first,DirectorySecurity second){
   var a=new RawSecurityDescriptor(first.GetSecurityDescriptorBinaryForm(),0);var b=new RawSecurityDescriptor(second.GetSecurityDescriptorBinaryForm(),0);
   if((a.ControlFlags&ControlFlags.DiscretionaryAclProtected)==0||(b.ControlFlags&ControlFlags.DiscretionaryAclProtected)==0||a.DiscretionaryAcl==null||b.DiscretionaryAcl==null)return false;
   return Inheritable(a.DiscretionaryAcl).SequenceEqual(Inheritable(b.DiscretionaryAcl));
  }
  static List<string> Inheritable(RawAcl acl){
   const AceFlags inherit=AceFlags.ObjectInherit|AceFlags.ContainerInherit;
   return acl.Cast<GenericAce>().Where(ace=>(ace.AceFlags&inherit)!=0).Select(ace=>{var q=ace as CommonAce;if(q==null){var bytes=new byte[ace.BinaryLength];ace.GetBinaryForm(bytes,0);return "opaque:"+Convert.ToBase64String(bytes);}return q.AceQualifier+"|"+q.SecurityIdentifier.Value+"|"+MapGeneric((uint)q.AccessMask).ToString("x")+"|"+((int)(q.AceFlags&(inherit|AceFlags.NoPropagateInherit))).ToString("x");}).OrderBy(s=>s,StringComparer.Ordinal).ToList();
  }
  [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool SetFileSecurityW(string path,uint information,byte[] descriptor);
  // Sets only the folder's own DACL (and protection) to the given descriptor. Unlike
  // SetSecurityInfo/Directory.SetAccessControl, SetFileSecurity does not walk the children,
  // which already carry equivalent inherited entries.
  internal static void SetRootAccessOnly(string folder,DirectorySecurity access){
   var copy=new DirectorySecurity();copy.SetSecurityDescriptorBinaryForm(access.GetSecurityDescriptorBinaryForm(),AccessControlSections.Access);
   const uint dacl=0x00000004,protectedDacl=0x80000000;
   if(!SetFileSecurityW(Migration.Fs(folder),dacl|protectedDacl,copy.GetSecurityDescriptorBinaryForm()))throw new IOException("Could not apply the profile-root permissions: "+new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()).Message);
  }
  internal static void Create(string folder,DirectorySecurity access){
   if(Directory.Exists(Migration.Fs(folder))||File.Exists(Migration.Fs(folder)))throw new IOException("Staged profile folder already exists: "+folder);
   // Create parents with ordinary inherited permissions; CreateDirectory(path,acl) would apply
   // the profile ACL to every intermediate folder it creates as well.
   Directory.CreateDirectory(Path.GetDirectoryName(Migration.Fs(folder)));
   Directory.CreateDirectory(Migration.Fs(folder),access);
   try{
    if(!SameAccess(access,Directory.GetAccessControl(Migration.Fs(folder),AccessControlSections.Access)))throw new IOException("Staged profile folder did not keep its profile permissions.");
    // The unpacker must be able to write here (it can through Administrators when elevated).
    string probe=Migration.Inside(folder,".pw-write-probe-"+Guid.NewGuid().ToString("N"));using(new FileStream(probe,FileMode.CreateNew,FileAccess.Write,FileShare.None)){}File.Delete(probe);
   }catch(Exception error){
    // We own the folder (implicit WRITE_DAC), so restore our own access before removing it;
    // the unpacker then falls back to ordinary private staging.
    try{var own=new DirectorySecurity();own.SetAccessRuleProtection(true,false);own.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User,FileSystemRights.FullControl,AccessControlType.Allow));Directory.SetAccessControl(Migration.Fs(folder),own);}catch(Exception){}
    try{Directory.Delete(Migration.Fs(folder),false);}catch(Exception){}
    if(Directory.Exists(Migration.Fs(folder)))throw new IOException("A staged profile folder that is not writable could not be removed: "+folder,error);
    if(error is UnauthorizedAccessException)throw new IOException("Staged profile folder is not writable with profile permissions by this process.",error);throw;
   }
  }
  // Semantic DACL equality: protection flag plus the multiset of explicit ACEs.
  internal static bool SameAccess(DirectorySecurity first,DirectorySecurity second){
   var a=new RawSecurityDescriptor(first.GetSecurityDescriptorBinaryForm(),0);var b=new RawSecurityDescriptor(second.GetSecurityDescriptorBinaryForm(),0);
   if((a.ControlFlags&ControlFlags.DiscretionaryAclProtected)==0||(b.ControlFlags&ControlFlags.DiscretionaryAclProtected)==0)return false;
   return Aces(a.DiscretionaryAcl).SequenceEqual(Aces(b.DiscretionaryAcl));
  }
  static IEnumerable<string> Aces(RawAcl acl){
   if(acl==null)return new[]{"<null>"};
   return acl.Cast<GenericAce>().Select(ace=>{var q=ace as QualifiedAce;return q==null?"opaque:"+ace.AceType+":"+ace.BinaryLength:q.AceQualifier+"|"+q.SecurityIdentifier.Value+"|"+((uint)q.AccessMask).ToString("x")+"|"+((int)(q.AceFlags&~AceFlags.Inherited)).ToString("x")+"|"+((q.AceFlags&AceFlags.Inherited)!=0);}).OrderBy(s=>s,StringComparer.Ordinal).ToList();
  }
  // The user must have full control of the folder itself and of every child file and folder,
  // whether Windows expresses that as one OI|CI entry or as a folder entry plus an
  // inherit-only (possibly generic) entry. Any deny entry disables whole-folder publish.
  internal static bool GrantsFullControl(DirectorySecurity access,string sid){
   var identity=new SecurityIdentifier(sid);var raw=new RawSecurityDescriptor(access.GetSecurityDescriptorBinaryForm(),0);if(raw.DiscretionaryAcl==null)return false;uint folder=0,files=0,folders=0;
   foreach(GenericAce ace in raw.DiscretionaryAcl){var q=ace as QualifiedAce;if(q==null)continue;if(q.AceQualifier==AceQualifier.AccessDenied)return false;
    if(q.AceQualifier!=AceQualifier.AccessAllowed||!q.SecurityIdentifier.Equals(identity))continue;uint rights=MapGeneric((uint)q.AccessMask);
    if((q.AceFlags&AceFlags.InheritOnly)==0)folder|=rights;if((q.AceFlags&AceFlags.ObjectInherit)!=0)files|=rights;if((q.AceFlags&AceFlags.ContainerInherit)!=0&&(q.AceFlags&AceFlags.NoPropagateInherit)==0)folders|=rights;}
   const uint full=0x001F01FF;return (folder&full)==full&&(files&full)==full&&(folders&full)==full;
  }
  // Directory listing only (no file opens): the staged tree must contain exactly the
  // manifest's files with their recorded lengths, no reparse points and no extra items.
  internal static bool Matches(string folder,List<Entry> files,Action<string> log){
   var expected=new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);foreach(var e in files){if(e.Compressed){log("Whole-folder publish not used: compressed payloads need expansion.");return false;}expected[e.Path]=e.Length;}
   string root=Migration.Fs(folder).TrimEnd('\\');int seen=0;var pending=new Stack<DirectoryInfo>();var top=new DirectoryInfo(root);
   if((top.Attributes&FileAttributes.ReparsePoint)!=0){log("Whole-folder publish not used: staged folder is a link.");return false;}
   pending.Push(top);
   while(pending.Count>0){
    foreach(var item in pending.Pop().EnumerateFileSystemInfos()){
     if((item.Attributes&FileAttributes.ReparsePoint)!=0){log("Whole-folder publish not used: staged tree contains a link: "+item.FullName);return false;}
     if((item.Attributes&FileAttributes.Directory)!=0){pending.Push((DirectoryInfo)item);continue;}
     string relative=item.FullName.Substring(root.Length+1);long length;
     if(!expected.TryGetValue(relative,out length)){log("Whole-folder publish not used: unexpected staged item: "+relative);return false;}
     if(((FileInfo)item).Length!=length){log("Whole-folder publish not used: staged length differs: "+relative);return false;}
     seen++;
    }
   }
   if(seen!=expected.Count){log("Whole-folder publish not used: "+(expected.Count-seen)+" manifest files are missing from staging.");return false;}
   return true;
  }
 }
}
