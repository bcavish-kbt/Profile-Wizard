using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Diagnostics;
using System.Collections.Generic;
using ProfileWizard;
static class ReadAheadTests
{
    sealed class Resource:IDisposable
    {
        internal string Path;internal Action Release;bool disposed;
        public void Dispose(){if(!disposed){disposed=true;Release();}}
    }
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS "+message);}
    static void Main()
    {
        var names=Enumerable.Range(0,64).Select(i=>i.ToString()).ToArray();int live=0,peak=0,opened=0,closed=0;
        object gate=new object();
        Func<string,Resource> delayed=delegate(string path){Thread.Sleep(25);lock(gate){live++;opened++;peak=Math.Max(peak,live);}return new Resource {Path=path,Release=delegate{lock(gate){live--;closed++;}}};};
        var clock=Stopwatch.StartNew();foreach(string path in names)using(delayed(path)){}clock.Stop();double serial=clock.Elapsed.TotalSeconds;
        live=peak=opened=closed=0;clock.Restart();using(var ahead=new PackageArchives.OpenAhead<Resource>(names,delayed,8))foreach(string path in names)using(var resource=ahead.Take(path))Check(resource.Path==path,"consumption order "+path);clock.Stop();double parallel=clock.Elapsed.TotalSeconds;
        Check(live==0&&opened==64&&closed==64&&peak<=8,"read-ahead bounds live resources and disposes every consumed file");
        Check(parallel<serial*.75,"concurrent opens overlap injected per-file latency");Console.WriteLine("OPEN-BENCH serial="+serial.ToString("F3")+"s; concurrent="+parallel.ToString("F3")+"s; peak open handles="+peak+". Injected 25ms delay; not a hardware speed prediction.");
        live=peak=opened=closed=0;clock.Restart();using(var ahead=new PackageArchives.OpenAhead<Resource>(names,delayed,PackageArchives.CaptureOpenLimit))foreach(string path in names)using(var resource=ahead.Take(path))Check(resource.Path==path,"expanded window consumption order "+path);clock.Stop();double expanded=clock.Elapsed.TotalSeconds;
        Check(live==0&&opened==64&&closed==64&&peak<=PackageArchives.CaptureOpenLimit,"expanded window bounds handles and disposes every consumed source");
        Console.WriteLine("WINDOW-BENCH 8="+parallel.ToString("F3")+"s; 16="+expanded.ToString("F3")+"s; peak handles="+peak+". Injected latency only; not a profile runtime prediction.");
        live=peak=opened=closed=0;
        using(var ahead=new PackageArchives.OpenAhead<Resource>(names,delayed,8)){using(ahead.Take(names[0])){} }
        Check(live==0&&opened==closed&&opened<=8,"early exit drains and disposes pending sources before releasing the batch");
        live=peak=opened=closed=0;bool failed=false;
        using(var ahead=new PackageArchives.OpenAhead<Resource>(names,delegate(string p){if(p=="1")throw new IOException("injected open failure");return delayed(p);},8)){
            using(ahead.Take("0")){}try{ahead.Take("1");}catch(IOException ex){failed=ex.Message=="injected open failure";}
        }
        Check(failed&&live==0&&opened==closed,"worker I/O failure preserves its exception and releases all other pending sources");
        live=peak=opened=closed=0;var cancellation=new ProgressTracker();bool cancelled=false;
        using(var ahead=new PackageArchives.OpenAhead<Resource>(names,delegate(string p){cancellation.CheckCancellation();var resource=delayed(p);try{cancellation.CheckCancellation();return resource;}catch{resource.Dispose();throw;}},8)){
            using(ahead.Take("0")){}cancellation.RequestCancel();
            try{for(int i=1;i<names.Length;i++)using(ahead.Take(names[i])){}}catch(OperationCanceledException){cancelled=true;}
        }
        Check(cancelled&&live==0&&opened==closed,"cancellation stops pending preparation and closes every completed handle");
        string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"read-ahead-fixtures-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        string source=Path.Combine(root,"source");Directory.CreateDirectory(source);for(int i=0;i<80;i++)File.WriteAllText(Path.Combine(source,"file-"+i+".txt"),new string('a',i*100));
        foreach(string kind in new[]{"zip","zstd"})Roundtrip(root,source,kind);
        Console.WriteLine("Read-ahead checks passed. Synthetic fixtures only; no profiles, OneDrive data or external-drive contents changed.");
    }
    static void Roundtrip(string root,string source,string kind)
    {
        string work=Path.Combine(root,kind);Directory.CreateDirectory(work);string archive=Path.Combine(root,kind+NativeCodec.Extension(kind));
        var pipeline=new PackageArchives.CapturePipeline();string[] files=Directory.GetFiles(source);var progress=new ProgressTracker();
        Func<Func<string,string,string,bool,Action<long>,Entry>,Package> capture=delegate(Func<string,string,string,bool,Action<long>,Entry> sink){
            var p=new Package {Version=2,Complete=true,Id=Guid.NewGuid().ToString("N"),Computer="TEST-PC",Profiles=new List<ProfileRecord>{new ProfileRecord {Profile=new Profile {Sid="S-1-5-21-1-2-3-1001",Path=source,Account="TEST-PC\\fixture"},Files=new List<Entry>()}},Issues=new List<string>(),Warnings=new List<string>(),Exclusions=new List<string>()};
            foreach(var batch in new[]{files.Take(40).ToArray(),files.Skip(40).ToArray()})using(pipeline.Begin(batch))foreach(string path in batch){string name=Path.GetFileName(path);try{p.Profiles[0].Files.Add(sink(path,"profiles\\"+p.Profiles[0].Profile.Sid+"\\"+name,name,true,progress.Add));}catch(CloudUnavailableException){CloudCapture.Record(p,path,delegate{});}}
            p.Printers=Migration.CopyVerified(files[1],Path.Combine(work,"printers.printerExport"),"printers.printerExport");CloudCapture.Summarize(p);Migration.Save(work,p);return p;
        };
        // One synthetic unavailable source exercises a faulted queued task before
        // its ZIP entry is created; the next file must still be consumed in order.
        PackageArchives.StreamCapture(work,archive,true,Console.WriteLine,progress,capture,kind,delegate(string path){if(path.EndsWith("file-3.txt"))return FileAttributes.Offline;return File.GetAttributes(path);},pipeline);
        Check(pipeline.Begin==null,kind+" releases pipeline after capture");
        using(var lease=PackageArchives.Open(archive,delegate{},null)){
            var package=Migration.Read(lease.Root);Check(package.Profiles[0].Files.Count==79&&package.Exclusions.Count==1&&package.Printers!=null,kind+" concurrent capture records unavailable source without an empty ZIP entry");
            string restore=Path.Combine(root,kind+"-restore");Migration.RestoreFiles(Path.Combine(lease.Root,"profiles",package.Profiles[0].Profile.Sid),restore,Path.Combine(root,"rollback-"+kind),package.Profiles[0].Files,"Overwrite",delegate{});
            Check(package.Profiles[0].Files.All(e=>Migration.Hash(Path.Combine(restore,e.Path))==Migration.Hash(Path.Combine(source,e.Path))),kind+" ordered concurrent capture restores every included file byte for byte");
        }
        bool stopped=false;var cancelledPipeline=new PackageArchives.CapturePipeline();string failed=Path.Combine(root,kind+"-failed.partial");
        try{PackageArchives.StreamCapture(work,failed,true,delegate{},progress,delegate(Func<string,string,string,bool,Action<long>,Entry> sink){using(cancelledPipeline.Begin(files)){sink(files[0],"first.txt","first.txt",true,delegate(long n){throw new IOException("injected writer failure");});}throw new Exception("Capture continued");},kind,null,cancelledPipeline);}catch(ArchiveCaptureException ex){stopped=ex.Message.Contains("injected writer failure");}
        Check(stopped&&cancelledPipeline.Begin==null,kind+" output failure drains read-ahead and keeps original failure context");
        var cancelProgress=new ProgressTracker();var cancelPipeline=new PackageArchives.CapturePipeline();bool cancelStopped=false;
        try{PackageArchives.StreamCapture(work,Path.Combine(root,kind+"-cancel.partial"),true,delegate{},cancelProgress,delegate(Func<string,string,string,bool,Action<long>,Entry> sink){using(cancelPipeline.Begin(files)){sink(files[0],"first.txt","first.txt",true,delegate(long n){cancelProgress.RequestCancel();cancelProgress.CheckCancellation();});}throw new Exception("Capture continued after cancellation");},kind,null,cancelPipeline);}catch(OperationCanceledException){cancelStopped=true;}
        Check(cancelStopped&&cancelPipeline.Begin==null,kind+" cancellation drains source preparation and leaves no completed archive");
        // Every source must be closed after both successful and failed captures.
        foreach(string path in files)using(new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){}
        Check(true,kind+" no prepared source handles survive completion or failure");
    }
}
