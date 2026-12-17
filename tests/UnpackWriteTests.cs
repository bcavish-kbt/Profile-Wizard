using System;using System.IO;using System.Linq;using ProfileWizard;
static class UnpackWriteTests {
 static void Check(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS "+message);}
 static void Main(){string root=Path.GetFullPath(Path.Combine("artifacts","unpack-writes-"+Guid.NewGuid().ToString("N")));Directory.CreateDirectory(root);byte[] bytes=new byte[4096];new Random(8).NextBytes(bytes);WorkerPolicy.Count=64;
 using(var writes=new UnpackWrites(root,null)){for(int i=0;i<500;i++)writes.Add("nested\\file"+i,bytes);}Check(Enumerable.Range(0,500).All(i=>File.ReadAllBytes(Path.Combine(root,"nested","file"+i)).SequenceEqual(bytes)),"all parallel writes are complete with exact bytes before disposal returns");
 bool rejected=false;try{using(var writes=new UnpackWrites(root,null))writes.Add("nested\\file0",bytes);}catch(IOException){rejected=true;}Check(rejected&&File.ReadAllBytes(Path.Combine(root,"nested","file0")).SequenceEqual(bytes),"worker write failures propagate and existing files remain unchanged");
 rejected=false;try{using(var writes=new UnpackWrites(root,null))writes.Add("huge",new byte[UnpackWrites.SmallLimit+1]);}catch(IOException){rejected=true;}Check(rejected&&!File.Exists(Path.Combine(root,"huge")),"large payloads cannot enter the bounded small-file queue");
 var progress=new ProgressTracker();progress.RequestCancel();rejected=false;try{using(var writes=new UnpackWrites(root,progress))writes.Add("cancelled",bytes);}catch(OperationCanceledException){rejected=true;}Check(rejected&&!File.Exists(Path.Combine(root,"cancelled")),"cancelled queue admits no new writes");
 rejected=false;try{using(var writes=new UnpackWrites(root,null))writes.Add("..\\escape",bytes);}catch(IOException){rejected=true;}Check(rejected&&!File.Exists(Path.Combine(Path.GetDirectoryName(root),"escape")),"unsafe destination is rejected in the worker and cannot escape its root");WorkerPolicy.Count=16;Console.WriteLine("Generated fixtures only: "+root);
 }
}
