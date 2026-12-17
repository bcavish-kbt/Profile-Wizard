using System;
using System.IO;
using System.Threading;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
namespace ProfileWizard {
 // Small payloads (≤256 KiB) are written by a fixed pool of worker threads. The queue in front
 // of them is bounded by bytes, not by worker count, so the ordered ZIP reader keeps reading
 // (from a slow USB/network backup) while antivirus-bound file creation catches up, instead of
 // the two taking turns. Each worker checks the payload's SHA-256 against the manifest before
 // creating the file; lease verification waits for every write to finish.
 internal sealed class UnpackWrites:IDisposable {
  internal const int SmallLimit=256*1024;
  internal const long DefaultQueueBytes=256L*1024*1024;
  const int ItemOverhead=512;
  sealed class Item{internal string Relative,Sha256;internal byte[] Bytes;internal long Ticks,Index;}
  // Thrown by Add once a worker has failed; the caller then drains and reports FirstFailure.
  internal sealed class Stopped:IOException{internal Stopped():base("A small-file writer stopped the unpack."){}}
  readonly BlockingCollection<Item> queue=new BlockingCollection<Item>(new ConcurrentQueue<Item>());
  readonly Thread[] workers;readonly string root;readonly ProgressTracker progress;readonly bool directoriesPrepared;readonly long budget;readonly object gate=new object();
  long queuedBytes,failureIndex=long.MaxValue,nextIndex;volatile ExceptionDispatchInfo failure;volatile bool abandoned;bool finished;
  // The failure of the earliest archive entry (workers keep checking entries that precede it).
  internal ExceptionDispatchInfo FirstFailure{get{return failure;}}
  internal long FailureIndex{get{return Interlocked.Read(ref failureIndex);}}
  internal long WaitTicks;internal long PeakQueuedBytes;internal int PeakQueuedFiles;int queuedFiles;
  // directoriesPrepared: DirectoryPlan already created and link-checked every parent folder,
  // so workers keep lexical containment checks but skip per-file ancestor queries.
  internal UnpackWrites(string root,ProgressTracker progress,bool directoriesPrepared=false,int limit=0,long queueBytes=DefaultQueueBytes){
   this.root=root;this.progress=progress;this.directoriesPrepared=directoriesPrepared;budget=Math.Max(SmallLimit+ItemOverhead,queueBytes);
   int count=limit>0?limit:WorkerPolicy.Count;workers=new Thread[count];
   for(int i=0;i<count;i++){workers[i]=new Thread(Run){IsBackground=true,Name="Unpack writer "+(i+1)};workers[i].Start();}
  }
  internal int Workers{get{return workers.Length;}}
  void Throw(){var error=failure;if(error!=null)error.Throw();}
  internal void Add(string relative,byte[] bytes,long modifiedUtcTicks=0,string sha256=null,long index=-1){
   if(finished)throw new ObjectDisposedException("UnpackWrites");
   if(bytes.Length>SmallLimit)throw new IOException("Buffered unpack payload exceeds its bound.");
   if(failure!=null)throw new Stopped();if(progress!=null)progress.CheckCancellation();if(index<0)index=nextIndex;nextIndex=index+1;
   long cost=bytes.Length+ItemOverhead;
   lock(gate){
    if(queuedBytes+cost>budget){long waitStart=System.Diagnostics.Stopwatch.GetTimestamp();
     while(queuedBytes+cost>budget&&failure==null){Monitor.Wait(gate,100);if(progress!=null)progress.CheckCancellation();}
     WaitTicks+=System.Diagnostics.Stopwatch.GetTimestamp()-waitStart;}
    if(failure!=null)throw new Stopped();queuedBytes+=cost;queuedFiles++;if(queuedBytes>PeakQueuedBytes)PeakQueuedBytes=queuedBytes;if(queuedFiles>PeakQueuedFiles)PeakQueuedFiles=queuedFiles;
   }
   queue.Add(new Item{Relative=relative,Bytes=bytes,Ticks=modifiedUtcTicks,Sha256=sha256,Index=index});
  }
  void Run(){
   foreach(var item in queue.GetConsumingEnumerable()){
    try{if(!abandoned&&item.Index<Interlocked.Read(ref failureIndex))Write(item);}
    catch(Exception ex){lock(gate){if(item.Index<failureIndex){failure=ExceptionDispatchInfo.Capture(ex);Interlocked.Exchange(ref failureIndex,item.Index);}Monitor.PulseAll(gate);}}
    finally{lock(gate){queuedBytes-=item.Bytes.Length+ItemOverhead;queuedFiles--;Monitor.PulseAll(gate);}}
   }
  }
  // Test hook only (simulates antivirus-bound file creation in benchmarks); never set by the application.
  internal static int TestWriteDelayMs;
  void Write(Item item){
   if(progress!=null)progress.CheckCancellation();if(TestWriteDelayMs>0)Thread.Sleep(TestWriteDelayMs);
   long t0=System.Diagnostics.Stopwatch.GetTimestamp();
   if(item.Sha256!=null){using(var hash=FastHash.Sha256())if(!String.Equals(FastHash.Hex(hash.ComputeHash(item.Bytes)),item.Sha256,StringComparison.OrdinalIgnoreCase))throw new IOException("Streamed entry hash mismatch: "+item.Relative);}
   string path=Migration.Inside(root,item.Relative,!directoriesPrepared);if(!directoriesPrepared)Directory.CreateDirectory(Path.GetDirectoryName(path));
   long t1=System.Diagnostics.Stopwatch.GetTimestamp(),t2,t3;
   var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.None);
   try{t2=System.Diagnostics.Stopwatch.GetTimestamp();output.Write(item.Bytes,0,item.Bytes.Length);if(item.Ticks>0)FileTimes.SetLastWrite(output,item.Ticks);}
   finally{t3=System.Diagnostics.Stopwatch.GetTimestamp();output.Dispose();}
   long t4=System.Diagnostics.Stopwatch.GetTimestamp();
   Interlocked.Add(ref hashTicks,t1-t0);Interlocked.Add(ref createTicks,t2-t1);Interlocked.Add(ref writeTicks,t3-t2);Interlocked.Add(ref closeTicks,t4-t3);Interlocked.Increment(ref written);
  }
  long hashTicks,createTicks,writeTicks,closeTicks,written;
  // Average per-file cost across writer threads: shows whether file creation or close (where
  // antivirus/EDR scans) dominates on a given PC.
  internal string Breakdown(){
   long n=Math.Max(1,Interlocked.Read(ref written));Func<long,string> ms=t=>((double)t*1000/System.Diagnostics.Stopwatch.Frequency/n).ToString("F2")+" ms";
   return written+" small files; average per file: SHA-256 "+ms(hashTicks)+", create "+ms(createTicks)+", write+time "+ms(writeTicks)+", close "+ms(closeTicks);
  }
  void Stop(){if(finished)return;finished=true;queue.CompleteAdding();foreach(var worker in workers)worker.Join();}
  // The reader already failed: discard queued writes and wait for in-flight ones without replacing its error.
  internal void Abandon(){abandoned=true;Stop();}
  // Blocks until every write queued so far is on disk (more can be queued afterwards). Machine items are written in
  // parallel like any small file, then this confirms they are complete before installs may start.
  internal void WaitIdle(){
   lock(gate){while(queuedFiles>0&&failure==null){Monitor.Wait(gate,100);if(progress!=null)progress.CheckCancellation();}}
   if(failure!=null)throw new Stopped();
  }
  // Wait for every queued write (entries before the first failure are still checked) without throwing.
  internal void Drain(){Stop();}
  // Success path: waits for every queued write and reports the first failure.
  public void Dispose(){bool wasFinished=finished;Stop();if(!wasFinished&&!abandoned)Throw();}
 }
}
