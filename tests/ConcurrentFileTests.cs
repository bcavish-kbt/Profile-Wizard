using System;using System.Linq;using System.Threading;using System.Collections.Generic;using System.IO;using ProfileWizard;
static class ConcurrentFileTests {
 static int opened,closed,active,peak;class Item:IDisposable {internal string Name;internal bool Done;public void Dispose(){if(!Done){Done=true;Interlocked.Increment(ref closed);}}}
 static void Check(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS "+message);}
 static Item Create(string name){Interlocked.Increment(ref opened);return new Item {Name=name};}
 static void Main(){WorkerPolicy.Count=16;var names=Enumerable.Range(0,40).Select(i=>i.ToString()).ToArray();var delivered=new List<string>();int others=0;using(var ready=new ManualResetEventSlim(false)){
  ConcurrentFiles.Run(names,4,name=>{int live=Interlocked.Increment(ref active);int prior;do{prior=peak;if(live<=prior)break;}while(Interlocked.CompareExchange(ref peak,live,prior)!=prior);try{if(name=="0"){if(!ready.Wait(5000))throw new IOException("Ordered collection blocked worker replenishment");}else if(Interlocked.Increment(ref others)>=16)ready.Set();return Create(name);}finally{Interlocked.Decrement(ref active);}},item=>delivered.Add(item.Name),()=>false);
 }
 Check(delivered.Count==40&&delivered.Distinct().Count()==40,"independent results publish exactly once");Check(delivered[0]!="0"&&peak<=4,"a stalled first file does not block other workers or exceed the limit");Check(opened==closed&&active==0,"completed results and workers are drained");
 int started=0,cancel=0;bool stopped=false;try{ConcurrentFiles.Run(names,4,name=>{Interlocked.Increment(ref started);return Create(name);},item=>Interlocked.Exchange(ref cancel,1),()=>Interlocked.CompareExchange(ref cancel,0,0)!=0);}catch(OperationCanceledException){stopped=true;}Check(stopped&&started<=4,"cancellation admits no more than its bounded window");Check(opened==closed,"cancelled jobs leave no undisposed results");
 bool failed=false;try{ConcurrentFiles.Run(names,4,name=>{if(name=="2")throw new IOException("Injected worker failure");return Create(name);},item=>{},()=>false);}catch(IOException ex){failed=ex.Message=="Injected worker failure";}Check(failed&&opened==closed,"worker failure preserves its error and drains completed results");
 failed=false;try{ConcurrentFiles.Run(names,4,Create,item=>{throw new IOException("Injected consumer failure");},()=>false);}catch(IOException ex){failed=ex.Message=="Injected consumer failure";}Check(failed&&opened==closed,"consumer failure stops scheduling and drains queued results without hanging");
 Console.WriteLine("Concurrent file checks passed. No profile or application was changed.");
 }
}
