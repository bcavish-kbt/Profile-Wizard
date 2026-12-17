using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using ProfileWizard;

static class RestorePipelineTests
{
    static void Check(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS "+text);}
    static void Main(string[] args)
    {
        string root=Path.GetFullPath(Path.Combine("artifacts","restore-pipeline-tests-"+Guid.NewGuid().ToString("N"))),stored=Path.Combine(root,"stored");Directory.CreateDirectory(stored);
        var entries=new List<Entry>();byte[] data=new byte[16384];new Random(42).NextBytes(data);
        bool checksOnly=args.Contains("--checks-only");
        for(int i=0;i<(checksOnly?32:1200);i++){string relative="folder"+(i%24)+"\\file"+i+".dat",path=Migration.Inside(stored,relative);Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllBytes(path,data);entries.Add(new Entry {Path=relative,Length=data.Length,StoredLength=data.Length,Sha256=Migration.Hash(path),ModifiedUtcTicks=DateTime.UtcNow.AddDays(-1).Ticks});}
        long total=entries.Sum(e=>ProgressTracker.Weight(e.Length))*5;var rows=new List<double[]>();
        for(int round=0;round<(checksOnly?0:2);round++){
            var times=new double[2];foreach(int parallel in round==0?new[]{0,1}:new[]{1,0}){
                string target=Path.Combine(root,"target-"+round+"-"+parallel);var tracker=new ProgressTracker();tracker.Stage("Restoring",total,5);var copied=new List<string>();var clock=Stopwatch.StartNew();
                if(parallel==0)Migration.RestoreFiles(stored,target,Path.Combine(root,"rollback"),entries,"Replace",delegate{},tracker,copied.Add);
                else Migration.RestoreFilesConcurrent(stored,target,Path.Combine(root,"rollback"),entries,"Replace",delegate{},tracker,copied.Add,8);
                clock.Stop();times[parallel]=clock.Elapsed.TotalSeconds;
                Check(copied.Count==entries.Count&&copied.Distinct().Count()==entries.Count,"all verified files reported once, mode="+parallel+" round="+round);
                Check(tracker.Snapshot().Completed==total&&tracker.Snapshot().DisplayTotal==entries.Sum(e=>ProgressTracker.Weight(e.Length)),"parallel-safe progress reaches the complete profile size");
                Check(entries.All(e=>Migration.Hash(Migration.Inside(target,e.Path))==e.Sha256),"all restored hashes match, mode="+parallel+" round="+round);
            }rows.Add(times);Console.WriteLine("BENCH round="+round+" serial="+times[0].ToString("F3")+"s concurrent8="+times[1].ToString("F3")+"s");
        }
        if(rows.Count>0)Console.WriteLine("BENCH average serial="+rows.Average(r=>r[0]).ToString("F3")+"s concurrent8="+rows.Average(r=>r[1]).ToString("F3")+"s speedup="+(rows.Average(r=>r[0])/rows.Average(r=>r[1])).ToString("F2")+"x. Local synthetic small-file fixture; not a laptop runtime prediction.");
        var cancelled=new ProgressTracker();cancelled.RequestCancel();bool stopped=false;string cancelledTarget=Path.Combine(root,"cancelled");try{Migration.RestoreFilesConcurrent(stored,cancelledTarget,Path.Combine(root,"rollback"),entries,"Replace",delegate{},cancelled);}catch(OperationCanceledException){stopped=true;}Check(stopped&&!Directory.Exists(cancelledTarget),"pre-cancelled pipeline creates no destination data");
        var inFlight=new ProgressTracker();inFlight.Stage("Restoring",total,5);string interrupted=Path.Combine(root,"interrupted");stopped=false;try{Migration.RestoreFilesConcurrent(stored,interrupted,Path.Combine(root,"rollback"),entries,"Replace",delegate(string line){if(line.StartsWith("Restored:"))inFlight.RequestCancel();},inFlight);}catch(OperationCanceledException){stopped=true;}Check(stopped,"in-flight cancellation is reported after draining scheduled copies");int finished=Directory.GetFiles(interrupted,"*.dat",SearchOption.AllDirectories).Length;Check(finished>0&&finished<=WorkerPolicy.Count,"cancellation bounds finished copies to the current worker window");Check(Directory.GetFiles(interrupted,"*.partial",SearchOption.AllDirectories).Length==0,"cancelled pipeline leaves no partial payloads");
        string merge=Path.Combine(root,"merge"),rollback=Path.Combine(root,"merge-rollback");Directory.CreateDirectory(Path.GetDirectoryName(Migration.Inside(merge,entries[0].Path)));File.WriteAllText(Migration.Inside(merge,entries[0].Path),"old original");File.SetLastWriteTimeUtc(Migration.Inside(merge,entries[0].Path),DateTime.UtcNow.AddDays(-2));Migration.RestoreFilesConcurrent(stored,merge,rollback,new List<Entry>{entries[0]},"Merge",delegate{});Check(File.ReadAllText(Migration.Inside(rollback,entries[0].Path))=="old original","concurrent overwrite retains original recovery data");
        var bad=new Entry {Path=entries[0].Path,Length=data.Length,StoredLength=data.Length,Sha256=new string('0',64),ModifiedUtcTicks=DateTime.UtcNow.Ticks};string corrupt=Path.Combine(root,"corrupt");Directory.CreateDirectory(Path.GetDirectoryName(Migration.Inside(corrupt,bad.Path)));File.WriteAllText(Migration.Inside(corrupt,bad.Path),"keep original");bool rejected=false;try{Migration.RestoreFilesConcurrent(stored,corrupt,Path.Combine(root,"bad-rollback"),new List<Entry>{bad},"Replace",delegate{});}catch(IOException){rejected=true;}Check(rejected&&File.ReadAllText(Migration.Inside(corrupt,bad.Path))=="keep original","manifest mismatch cannot publish a replacement over original data");Check(Directory.GetFiles(corrupt,"*.partial",SearchOption.AllDirectories).Length==0,"failed hash check cleans its partial file");
        string newer=Path.Combine(root,"newer");Directory.CreateDirectory(Path.GetDirectoryName(Migration.Inside(newer,entries[0].Path)));File.WriteAllText(Migration.Inside(newer,entries[0].Path),"keep newer");Migration.RestoreFilesConcurrent(stored,newer,Path.Combine(root,"newer-rollback"),new List<Entry>{entries[0]},"Merge",delegate{});Check(File.ReadAllText(Migration.Inside(newer,entries[0].Path))=="keep newer","Merge preserves a newer destination version");
        string hive=Path.Combine(stored,"NTUSER.DAT");File.WriteAllText(hive,"synthetic source hive");var hiveEntry=new Entry {Path="NTUSER.DAT",Length=new FileInfo(hive).Length,StoredLength=new FileInfo(hive).Length,Sha256=Migration.Hash(hive),ModifiedUtcTicks=DateTime.UtcNow.Ticks};File.WriteAllText(Path.Combine(newer,"NTUSER.DAT"),"destination credentials");Migration.RestoreFilesConcurrent(stored,newer,Path.Combine(root,"newer-rollback"),new List<Entry>{hiveEntry},"Merge",delegate{});Check(File.ReadAllText(Path.Combine(newer,"NTUSER.DAT"))=="destination credentials","Merge preserves destination registry hives");
        var compressed=BackupStorage.Capture(Migration.Inside(stored,entries[1].Path),Path.Combine(stored,"compressed.dat"),"compressed.dat",true,null);string expanded=Path.Combine(root,"expanded");Migration.RestoreFilesConcurrent(stored,expanded,Path.Combine(root,"compressed-rollback"),new List<Entry>{compressed},"Replace",delegate{});Check(Migration.Hash(Path.Combine(expanded,compressed.Path))==compressed.Sha256,"individually compressed payloads retain verified restore behavior");
        bool escaped=false;string invalidTarget=Path.Combine(root,"invalid");try{Migration.RestoreFilesConcurrent(stored,invalidTarget,Path.Combine(root,"rollback"),new List<Entry>{new Entry {Path="..\\outside.dat"}},"Replace",delegate{});}catch(IOException){escaped=true;}Check(escaped&&!Directory.Exists(invalidTarget),"unsafe restore paths fail before scheduling writes");
        Console.WriteLine("Fixture retained for review: "+root);
    }
}
