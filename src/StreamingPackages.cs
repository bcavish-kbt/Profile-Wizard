using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Reflection;
using System.Collections.Generic;
using System.Security.Cryptography;
namespace ProfileWizard {
 internal static class StreamingZipLibrary {
  static readonly object gate=new object();static Assembly library;static readonly Dictionary<string,Assembly> loaded=new Dictionary<string,Assembly>(StringComparer.OrdinalIgnoreCase);
  static readonly Dictionary<string,string> pins=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){
            {"ICSharpCode.SharpZipLib","CB9C05B5A1E1DB26FF43490EE26F2E02ABAE3F321D2DD5DDD43A68DA48EAB83D"},
            {"System.Buffers","ACCCCFBE45D9F08FFEED9916E37B33E98C65BE012CFFF6E7FA7B67210CE1FEFB"},
            {"System.Memory","8E76318E8B06692ABF7DAB1169D27D15557F7F0A34D36AF6463EFF0FE21213C7"},
            {"System.Numerics.Vectors","A044D77EDB6E8DB4053BF67CC671E7687C226C1B9B0963A81EBE359CE79DFDF7"},
            {"System.Runtime.CompilerServices.Unsafe","66409F670315AFE8610F17A4D3A1EE52D72B6A46C544CEC97544E8385F90AD74"},
            {"System.Threading.Tasks.Extensions","2C9CAD6410E37E44FA73CCCB576F418184F1AE5A0A257E165A136BDAA941A0C6"},
  };
  internal static Type Reader(){lock(gate){
   if(library==null)library=Load();
   return library.GetType("ICSharpCode.SharpZipLib.Zip.ZipInputStream",true);
  }}
  // Each library is loaded from its own file. The files are held open (no writing, no replacing) from the SHA-256
  // check until Windows has loaded them, so what was checked is what runs.
  // Plain LoadFrom refuses files marked as downloaded; these have just matched their pinned SHA-256.
  static Assembly Load(){
   var held=new List<FileStream>();var paths=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
   try{
    foreach(var item in pins){
     string path=PortableToolBundle.Resolve(AppDomain.CurrentDomain.BaseDirectory,"engines\\managed\\"+item.Key+".dll");
     if(!File.Exists(path))throw new IOException("Streamed unpacking needs the updated ProfileWizard.pwtools bundle. Missing: "+item.Key);
     Migration.EnsureNoLinks(path,path);var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);held.Add(file);
     using(var sha=SHA256.Create())if(BitConverter.ToString(sha.ComputeHash(file)).Replace("-","")!=item.Value)throw new IOException("Streaming ZIP library does not match its pinned package: "+item.Key);
     paths[item.Key]=Migration.ToolPath(path); // .NET's loader rejects \\?\ long-path names
    }
    AppDomain.CurrentDomain.AssemblyResolve+=Resolve;
    try{foreach(string name in new[]{"System.Runtime.CompilerServices.Unsafe","System.Buffers","System.Numerics.Vectors","System.Threading.Tasks.Extensions","System.Memory"})loaded[name]=Assembly.UnsafeLoadFrom(paths[name]);return Assembly.UnsafeLoadFrom(paths["ICSharpCode.SharpZipLib"]);}
    catch{AppDomain.CurrentDomain.AssemblyResolve-=Resolve;throw;}
   }finally{foreach(var file in held)file.Dispose();}
  }
  // The libraries ask for slightly different versions of each other; the checked copies above are the answer.
  static Assembly Resolve(object sender,ResolveEventArgs args){Assembly found;return loaded.TryGetValue(new AssemblyName(args.Name).Name,out found)?found:null;}
 }
 internal static class StreamingPackages {
  // Small-file creation is latency-bound (antivirus/EDR scan on close), not CPU-bound, so it
  // runs wider than the general worker setting. Memory stays bounded: workers × 256 KiB.
  internal static int SmallWriteWorkers{get{return Math.Max(WorkerPolicy.Count,SmallWriteMinimum);}}
  internal static int SmallWriteMinimum=32;
  internal static long SmallQueueBytes=UnpackWrites.DefaultQueueBytes;
  // Called once per unpack with the extract root when every machine item (apps\, portable\, machine\) is on disk,
  // so app installs can start while profile files are still unpacking. Set by the restore for its operation.
  internal static Action<string> ExtrasReady;
  internal static bool IsExtra(string name){foreach(string root in MachineItems.ExtraRoots)if(name.StartsWith(root,StringComparison.OrdinalIgnoreCase))return true;return false;}
  static void SignalExtras(string extractTo,Action<string> log){var ready=ExtrasReady;if(ready==null)return;try{ready(extractTo);}catch(Exception ex){log("WARNING: Machine items could not be handed to the installer: "+ex.Message);}}
  internal static byte[] Process(string archive,string kind,byte[] manifest,string extractTo,Action<string> log,ProgressTracker progress,Func<Stream> open=null){
   var clock=System.Diagnostics.Stopwatch.StartNew();var package=Migration.ParseManifest(new UTF8Encoding(false,true).GetString(manifest).TrimStart('\uFEFF'),extractTo??Path.GetDirectoryName(Path.GetFullPath(archive)));
   var expected=PackageArchives.StreamPayloads(package,manifest);
   // Recorded times for uncompressed profile payloads are applied on the write handle, so a
   // whole staged profile can be published later without reopening each file.
   var times=new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);foreach(var record in package.Profiles)foreach(var file in record.Files)if(!file.Compressed&&file.ModifiedUtcTicks>0)times["profiles\\"+record.Profile.Sid+"\\"+file.Path]=file.ModifiedUtcTicks;
   var byName=expected.ToDictionary(e=>e.Path,StringComparer.OrdinalIgnoreCase);var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);long total=expected.Sum(e=>ProgressTracker.Weight(e.Length));
   Type type=StreamingZipLibrary.Reader();var next=type.GetMethod("GetNextEntry",Type.EmptyTypes);var canRead=type.GetProperty("CanDecompressEntry");
   if(progress!=null)progress.Stage(extractTo==null?"Streaming decode and verification":"Streaming decode, verification and unpacking",total);
   log("Streaming unpack pipeline: decoder (32 MiB read-ahead) → ordered ZIP entry reads → up to "+(UnpackWrites.DefaultQueueBytes>>20)+" MiB queue of small files → parallel SHA-256 check and private staging writes; no full temporary decoded ZIP. File workers: "+WorkerPolicy.Count+". Small files are hash-checked by their write workers; large files by one ordered writer thread.");
   long maximum=checked(total+256L*1024*1024+(long)expected.Count*131200);byte[] buffer=new byte[1048576],probe=new byte[1];
   using(var native=new NativeDecodeStream(archive,kind,maximum,progress,open))using(var decoded=new ReadAheadStream(native)){
    using(var zip=(Stream)Activator.CreateInstance(type,new object[]{decoded,65536})){
     type.GetProperty("IsStreamOwner").SetValue(zip,false,null);
     if(extractTo!=null){var folders=System.Diagnostics.Stopwatch.StartNew();int created=DirectoryPlan.Create(extractTo,expected.Select(e=>e.Path));log("Staging folders prepared once: "+created+" folders in "+folders.Elapsed+"; file writers skip per-file ancestor checks.");}
     using(var smallWrites=extractTo==null?null:new UnpackWrites(extractTo,progress,true,SmallWriteWorkers,SmallQueueBytes))using(var large=extractTo==null?null:new LargeWrites(WorkerPolicy.Count))using(var destinations=extractTo==null?null:new PackageArchives.OpenAhead<FileStream>(expected.Where(e=>e.Length>UnpackWrites.SmallLimit&&!IsExtra(e.Path)).Select(e=>e.Path),delegate(string relative){if(progress!=null)progress.CheckCancellation();string target=Migration.Inside(extractTo,relative,false);return new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.SequentialScan);},WorkerPolicy.Count)){
      long headerTicks=0,readTicks=0,openTicks=0,extrasWait=0,stamp,entryIndex=-1;bool extrasPending=extractTo!=null;
      try{try{object item;while(true){stamp=System.Diagnostics.Stopwatch.GetTimestamp();item=next.Invoke(zip,null);headerTicks+=System.Diagnostics.Stopwatch.GetTimestamp()-stamp;if(item==null)break;
       if(progress!=null)progress.CheckCancellation();Type entryType=item.GetType();string name=Convert.ToString(entryType.GetProperty("Name").GetValue(item,null)).Replace('/','\\');Entry entry;
       if(!byName.TryGetValue(name,out entry)||!seen.Add(name))throw new IOException("Unexpected or duplicate streamed ZIP entry: "+name);
       if(!(bool)canRead.GetValue(zip,null)||(bool)entryType.GetProperty("IsCrypted").GetValue(item,null))throw new IOException("Unsupported streamed ZIP entry: "+name);
       long declared=(long)entryType.GetProperty("Size").GetValue(item,null);if(declared>=0&&declared!=entry.Length)throw new IOException("Streamed ZIP length mismatch: "+name);
       long ticks;times.TryGetValue(name,out ticks);entryIndex++;
       if(extrasPending&&!IsExtra(name)){extrasPending=false;var settle=System.Diagnostics.Stopwatch.GetTimestamp();smallWrites.WaitIdle();extrasWait=System.Diagnostics.Stopwatch.GetTimestamp()-settle;SignalExtras(extractTo,log);}
       stamp=System.Diagnostics.Stopwatch.GetTimestamp();
       if(extractTo==null){
        // Verification only: hash inline, nothing is written.
        using(var hash=FastHash.Sha256()){long length=0;int count;while((count=zip.Read(buffer,0,(int)Math.Min(buffer.Length,Math.Max(1,entry.Length-length+1))))>0){length=checked(length+count);if(length>entry.Length)throw new IOException("Streamed entry expands beyond its manifest length: "+name);hash.TransformBlock(buffer,0,count,null,0);if(progress!=null)progress.Add(count);}hash.TransformFinalBlock(new byte[0],0,0);if(length!=entry.Length||!String.Equals(FastHash.Hex(hash.Hash),entry.Sha256,StringComparison.OrdinalIgnoreCase))throw new IOException("Streamed entry hash mismatch: "+name);}
       }else if(IsExtra(name)&&entry.Length>UnpackWrites.SmallLimit){
        // Machine items (installers, portable programs, Wi-Fi) come first in the archive. Large ones are written and
        // verified by the reader itself; small ones go to the parallel writers (one at a time, the 67,000 files of a
        // backup's copied programs took minutes under endpoint protection). ExtrasReady fires only after both are done.
        using(var output=new FileStream(Migration.Inside(extractTo,name,false),FileMode.CreateNew,FileAccess.Write,FileShare.None,1<<20,FileOptions.SequentialScan))using(var hash=FastHash.Sha256()){
         long length=0;int count;while((count=zip.Read(buffer,0,(int)Math.Min(buffer.Length,Math.Max(1,entry.Length-length+1))))>0){length=checked(length+count);if(length>entry.Length)throw new IOException("Streamed entry expands beyond its manifest length: "+name);hash.TransformBlock(buffer,0,count,null,0);output.Write(buffer,0,count);if(progress!=null)progress.Add(count);}
         hash.TransformFinalBlock(new byte[0],0,0);if(length!=entry.Length||!String.Equals(FastHash.Hex(hash.Hash),entry.Sha256,StringComparison.OrdinalIgnoreCase))throw new IOException("Streamed entry hash mismatch: "+name);
        }
        readTicks+=System.Diagnostics.Stopwatch.GetTimestamp()-stamp;
       }else if(entry.Length<=UnpackWrites.SmallLimit){
        // Small payload: read exactly its manifest length, confirm the entry ends there, then
        // let a write worker check the SHA-256 before it creates the file.
        var data=new byte[entry.Length];int filled=0,count;while(filled<data.Length&&(count=zip.Read(data,filled,data.Length-filled))>0)filled+=count;
        if(filled!=data.Length)throw new IOException("Streamed ZIP length mismatch: "+name);if(zip.Read(probe,0,1)>0)throw new IOException("Streamed entry expands beyond its manifest length: "+name);
        readTicks+=System.Diagnostics.Stopwatch.GetTimestamp()-stamp;smallWrites.Add(name,data,ticks,entry.Sha256,entryIndex);if(progress!=null)progress.Add(Math.Max(1,data.Length));
       }else{
        // Large payload: copy decoded bytes into pooled buffers; the ordered writer hashes,
        // writes, compares the digest, applies the time and closes the file.
        var opened=System.Diagnostics.Stopwatch.GetTimestamp();var file=destinations.Take(name);openTicks+=System.Diagnostics.Stopwatch.GetTimestamp()-opened;
        try{large.Begin(file,name,entry.Length,entry.Sha256,ticks,entryIndex);}catch{file.Dispose();throw;}
        long length=0;bool more=true;
        while(more){byte[] chunk=large.Rent();int filled=0,count=0;
         try{while(filled<chunk.Length&&(count=zip.Read(chunk,filled,(int)Math.Min(chunk.Length-filled,entry.Length-length-filled+1)))>0){filled+=count;if(length+filled>entry.Length)throw new IOException("Streamed entry expands beyond its manifest length: "+name);}}catch{large.Return(chunk);throw;}
         if(count==0)more=false;length+=filled;if(filled>0){large.Write(chunk,filled);if(progress!=null)progress.Add(filled);}else large.Return(chunk);
        }
        if(length!=entry.Length)throw new IOException("Streamed ZIP length mismatch: "+name);large.End();readTicks+=System.Diagnostics.Stopwatch.GetTimestamp()-stamp;
       }
      }
      if(extrasPending){extrasPending=false;smallWrites.WaitIdle();SignalExtras(extractTo,log);}
      if(large!=null){var finishing=System.Diagnostics.Stopwatch.StartNew();large.Finish();smallWrites.Dispose();log("Writers finished "+finishing.Elapsed+" after the last entry was read.");log("Small-file writers: "+smallWrites.Breakdown()+".");}
      }catch(Exception readerError){
       // Report the failure of the earliest archive entry, whichever thread found it: stop the
       // large writer; let small writers finish checking entries that precede any failure
       // (unless the operator cancelled); then compare. Follow-on errors cannot replace it.
       if(large!=null)large.Dispose();
       if(smallWrites!=null){if(readerError is OperationCanceledException)smallWrites.Abandon();else smallWrites.Drain();}
       long smallIndex=smallWrites==null?long.MaxValue:smallWrites.FailureIndex,largeIndex=large==null?long.MaxValue:large.FailureIndex;
       if(smallIndex<=entryIndex&&smallIndex<largeIndex)smallWrites.FirstFailure.Throw();
       if(largeIndex<=entryIndex&&large.PayloadFailure!=null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(large.PayloadFailure).Throw();
       throw;
      }
      Func<long,string> span=t=>TimeSpan.FromSeconds((double)t/System.Diagnostics.Stopwatch.Frequency).ToString();
      if(extractTo!=null)log("Unpack timing (reader thread): entry headers/decoder wait "+span(headerTicks)+"; payload reads "+span(readTicks)+" (includes waiting for free large-file buffers "+span(large.WaitTicks)+"); waiting for small-file queue space "+span(smallWrites.WaitTicks)+" ("+smallWrites.Workers+" writers; queue peak "+(smallWrites.PeakQueuedBytes>>20)+" MiB / "+smallWrites.PeakQueuedFiles+" files, limit "+(UnpackWrites.DefaultQueueBytes>>20)+" MiB); waiting for large-file opens "+span(openTicks)+"; waiting for machine items to finish writing "+span(extrasWait)+".");
      }catch(TargetInvocationException ex){if(ex.InnerException is OperationCanceledException)throw ex.InnerException;throw new IOException("Streaming ZIP validation failed: "+ex.InnerException.Message,ex.InnerException);}catch(OperationCanceledException){throw;}catch(IOException){throw;}catch(Exception ex){throw new IOException("Streaming ZIP validation failed: "+ex.Message,ex);}
     }
    }
    if(seen.Count!=expected.Count)throw new IOException("Streamed ZIP is missing manifest payloads.");
    // ZipInputStream stops at the central directory. Consume the remaining native
    // output as well, so outer checksums, truncation and child exit status are checked.
    while(decoded.Read(buffer,0,buffer.Length)>0){if(progress!=null)progress.CheckCancellation();}
   }
   clock.Stop();log("Streaming unpack complete: "+seen.Count+" entries; "+total+" verified bytes; "+clock.Elapsed+". No decoded ZIP staging file was created.");return manifest;
  }
 }
}
