using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
namespace ProfileWizard {
 // Independent destinations do not need capture's ordered ZIP-writer window.
 // A credit covers a running job OR an unconsumed result, bounding both together.
 internal static class ConcurrentFiles {
  internal static void Run<T>(IEnumerable<string> input,int limit,Func<string,T> work,Action<T> publish,Func<bool> cancelled) where T:class,IDisposable {
   if(limit<1||limit>WorkerPolicy.Maximum)throw new ArgumentOutOfRangeException("limit");int minimum,io;ThreadPool.GetMinThreads(out minimum,out io);ThreadPool.SetMinThreads(Math.Max(minimum,limit+4),io);var paths=input.ToArray();if(cancelled!=null&&cancelled())throw new OperationCanceledException("Cancelled by the operator.");if(paths.Length==0)return;
   int next=-1,stop=0;ExceptionDispatchInfo workError=null,publishError=null;
   using(var credits=new SemaphoreSlim(limit,limit))using(var results=new BlockingCollection<T>(limit)){
    Action run=delegate{try{while(true){if(Interlocked.CompareExchange(ref stop,0,0)!=0||(cancelled!=null&&cancelled()))return;if(!credits.Wait(50))continue;bool queued=false;T result=null;
     try{if(Interlocked.CompareExchange(ref stop,0,0)!=0||(cancelled!=null&&cancelled()))return;int index=Interlocked.Increment(ref next);if(index>=paths.Length)return;result=work(paths[index]);if(result==null)throw new IOException("File worker returned no result.");results.Add(result);queued=true;}
     finally{if(!queued){try{if(result!=null)result.Dispose();}finally{credits.Release();}}}
    }}catch(Exception ex){Interlocked.CompareExchange(ref workError,ExceptionDispatchInfo.Capture(ex),null);Interlocked.Exchange(ref stop,1);}};
    var workers=Enumerable.Range(0,Math.Min(limit,paths.Length)).Select(i=>Task.Run(run)).ToArray();var finished=Task.WhenAll(workers);var completion=finished.ContinueWith(t=>results.CompleteAdding(),TaskContinuationOptions.ExecuteSynchronously);
    foreach(var result in results.GetConsumingEnumerable()){
     try{if(publishError==null)publish(result);}catch(Exception ex){publishError=ExceptionDispatchInfo.Capture(ex);Interlocked.Exchange(ref stop,1);}
     finally{try{result.Dispose();}catch(Exception ex){if(publishError==null)publishError=ExceptionDispatchInfo.Capture(ex);Interlocked.Exchange(ref stop,1);}finally{credits.Release();}}
    }
    finished.GetAwaiter().GetResult();completion.GetAwaiter().GetResult();
   }
   if(publishError!=null)publishError.Throw();if(workError!=null)workError.Throw();if(cancelled!=null&&cancelled())throw new OperationCanceledException("Cancelled by the operator. Completed files have been retained.");
  }
 }
}
