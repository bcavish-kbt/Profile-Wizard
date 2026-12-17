using System;using System.IO;using System.Linq;using System.Text;using System.Threading;using System.Collections.Generic;using ProfileWizard;
// Generated fixtures only. The parallel unpack pipeline (decoder read-ahead, worker-side SHA-256
// for small files, ordered large-file writer) must still reject any payload whose bytes or length
// differ from the manifest, stop cleanly on cancellation, and write exact bytes and times otherwise.
static class UnpackIntegrityTests {
 static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
 static string Fails(Action action){try{action();return null;}catch(OperationCanceledException ex){return "cancel:"+ex.Message;}catch(IOException ex){return ex.Message;}}
 static void Main(){
  WorkerPolicy.Count=8;string sid="S-1-5-21-9-9-9-1001";
  string root=Path.GetFullPath(Path.Combine("artifacts","unpack-integrity-"+Guid.NewGuid().ToString("N"))),source=Path.Combine(root,"source"),work=Path.Combine(root,"work");Directory.CreateDirectory(source);Directory.CreateDirectory(work);
  var rnd=new Random(7);var relatives=new List<string>();
  for(int i=0;i<400;i++){string rel=@"AppData\Small\D"+(i%13)+@"\s"+i+".bin";byte[] d=new byte[i==0?0:rnd.Next(1,200000)];rnd.NextBytes(d);string p=Path.Combine(source,rel);Directory.CreateDirectory(Path.GetDirectoryName(p));File.WriteAllBytes(p,d);File.SetLastWriteTimeUtc(p,new DateTime(2022,3,1,0,0,0,DateTimeKind.Utc).AddMinutes(i));relatives.Add(rel);}
  // Exactly the small limit, one byte over it, and multi-chunk large files.
  foreach(int size in new[]{UnpackWrites.SmallLimit,UnpackWrites.SmallLimit+1,1048576,3*1048576+17,9*1048576}){string rel=@"Documents\L"+size+".bin";byte[] d=new byte[size];rnd.NextBytes(d);string p=Path.Combine(source,rel);Directory.CreateDirectory(Path.GetDirectoryName(p));File.WriteAllBytes(p,d);File.SetLastWriteTimeUtc(p,new DateTime(2021,5,5,5,5,5,DateTimeKind.Utc));relatives.Add(rel);}
  string archive=Path.Combine(root,"fixture.pwzst");var record=new ProfileRecord{Profile=new Profile{Sid=sid,Account="TEST\\integrity",Path=source},Files=new List<Entry>()};var package=new Package{Version=2,Id="unpack-integrity",Computer="TEST",Complete=true,Profiles=new List<ProfileRecord>{record},Issues=new List<string>(),Warnings=new List<string>(),Exclusions=new List<string>()};
  PackageArchives.StreamCapture(work,archive,true,s=>{},new ProgressTracker(),delegate(Func<string,string,string,bool,Action<long>,Entry> sink){foreach(string rel in relatives)record.Files.Add(sink(Path.Combine(source,rel),"profiles\\"+sid+"\\"+rel,rel,true,null));Migration.Save(work,package);return package;},"zstd");
  byte[] manifest=PackageArchives.Catalog(archive);Check(manifest!=null,"fixture archive carries its contents index");string json=Encoding.UTF8.GetString(manifest);
  int run=0;Func<string> target=()=>{string folder=Path.Combine(root,"out"+(run++));Directory.CreateDirectory(folder);return folder;};

  // 1. Exact unpack.
  string good=target();var messages=new List<string>();StreamingPackages.Process(archive,"zstd",manifest,good,messages.Add,new ProgressTracker());
  Check(relatives.All(rel=>File.ReadAllBytes(Path.Combine(good,"profiles",sid,rel)).SequenceEqual(File.ReadAllBytes(Path.Combine(source,rel)))),"parallel unpack writes exact bytes for empty, small, boundary and multi-chunk files");
  Check(relatives.All(rel=>File.GetLastWriteTimeUtc(Path.Combine(good,"profiles",sid,rel))==File.GetLastWriteTimeUtc(Path.Combine(source,rel))),"parallel unpack applies recorded timestamps to small and large files");
  Check(messages.Any(m=>m.StartsWith("Unpack timing"))&&messages.Any(m=>m.StartsWith("Writers finished")),"unpack logs its timing breakdown");

  // 2. Changed digests are rejected in the small-file workers and the large-file writer.
  foreach(var rel in new[]{@"AppData\Small\D5\s5.bin",@"Documents\L"+UnpackWrites.SmallLimit+".bin",@"Documents\L"+(UnpackWrites.SmallLimit+1)+".bin",@"Documents\L9437184.bin"}){
   var entry=record.Files.First(e=>e.Path==rel);string flipped=(entry.Sha256[0]=='0'?"1":"0")+entry.Sha256.Substring(1);
   byte[] bad=Encoding.UTF8.GetBytes(json.Replace(entry.Sha256,flipped));string error=Fails(()=>StreamingPackages.Process(archive,"zstd",bad,target(),s=>{},new ProgressTracker()));
   if(error==null||!error.Contains("hash mismatch")||!error.Contains(Path.GetFileName(rel)))Console.WriteLine("  got: "+(error??"<no error>"));
   Check(error!=null&&error.Contains("hash mismatch")&&error.Contains(Path.GetFileName(rel)),"changed digest is rejected: "+Path.GetFileName(rel));
  }
  // 3. A manifest length that differs from the streamed entry is rejected (shorter and longer).
  foreach(var rel in new[]{@"AppData\Small\D7\s7.bin",@"Documents\L3145745.bin"}){
   var entry=record.Files.First(e=>e.Path==rel);
   foreach(long delta in new long[]{-1,1}){
    string original="\"Length\":"+entry.Length;Check(json.Contains(original),"manifest length field is locatable for "+Path.GetFileName(rel));
    byte[] bad=Encoding.UTF8.GetBytes(json.Replace(original+",\"Sha256\":\""+entry.Sha256,"\"Length\":"+(entry.Length+delta)+",\"Sha256\":\""+entry.Sha256));
    string error=Fails(()=>StreamingPackages.Process(archive,"zstd",bad,target(),s=>{},new ProgressTracker()));
    Check(error!=null&&(error.Contains("length")||error.Contains("expands beyond")||error.Contains("mismatch")),"length "+(delta<0?"shorter":"longer")+" than the stream is rejected: "+Path.GetFileName(rel));
   }
  }
  // 4. Cancellation mid-unpack stops without hanging.
  var progress=new ProgressTracker();var canceller=new Timer(_=>progress.RequestCancel(),null,150,Timeout.Infinite);var clock=System.Diagnostics.Stopwatch.StartNew();
  string cancelled=Fails(()=>StreamingPackages.Process(archive,"zstd",manifest,target(),s=>{},progress));canceller.Dispose();
  Check((cancelled==null||cancelled.StartsWith("cancel:"))&&clock.Elapsed<TimeSpan.FromSeconds(30),"cancellation stops the parallel unpack promptly ("+(cancelled==null?"finished before cancel":"cancelled")+")");
  // 5. Verification-only mode (no destination) still checks every payload.
  Check(Fails(()=>StreamingPackages.Process(archive,"zstd",manifest,null,s=>{},new ProgressTracker()))==null,"verification-only streaming accepts the intact archive");
  var any=record.Files[3];Check(Fails(()=>StreamingPackages.Process(archive,"zstd",Encoding.UTF8.GetBytes(json.Replace(any.Sha256,(any.Sha256[0]=='0'?"1":"0")+any.Sha256.Substring(1))),null,s=>{},new ProgressTracker()))!=null,"verification-only streaming rejects a changed digest");
  WorkerPolicy.Count=16;Console.WriteLine("Generated fixtures only: "+root);
 }
}
