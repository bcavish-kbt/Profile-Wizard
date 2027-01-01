using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using ProfileWizard;
static class CodecTests
{
    static void Check(bool value,string message){if(!value)throw new Exception(message);Console.WriteLine("PASS "+message);}
    static void Reject(Action action,string message){try{action();}catch(IOException){Check(true,message);return;}catch(OperationCanceledException){Check(true,message);return;}throw new Exception("Expected failure: "+message);}
    static void Main()
    {
        string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"codec-fixtures-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);string source=Path.Combine(root,"source");Directory.CreateDirectory(source);var random=new Random(177);for(int i=0;i<8;i++){var data=new byte[1048576];if(i%2==0)random.NextBytes(data);File.WriteAllBytes(Path.Combine(source,"large-"+i+".bin"),data);}for(int i=0;i<512;i++)File.WriteAllText(Path.Combine(source,"small-"+i+".ts"),new string('a',4096));File.WriteAllText(Path.Combine(source,"empty.txt"),"");File.WriteAllText(Path.Combine(source,"資料.txt"),"Unicode test");long sourceBytes=Directory.GetFiles(source).Sum(p=>new FileInfo(p).Length);
        var rows=new List<string>{"Engine,CaptureAndVerifySeconds,OpenVerifyRestoreSeconds,ArchiveBytes,SourceBytes,Files"};
        foreach(string kind in new[]{"zip","zstd"}){
            CloudCaptureTests.Codec(root,kind);
            string work=Path.Combine(root,kind);Directory.CreateDirectory(work);string archive=work+NativeCodec.Extension(kind);var progress=new ProgressTracker();var clock=Stopwatch.StartNew();
            bool continuedAfterFailure=false;string failedArchive=Path.Combine(root,kind+"-io-failure.partial");
            try{PackageArchives.StreamCapture(work,failedArchive,true,Console.WriteLine,new ProgressTracker(),delegate(Func<string,string,string,bool,Action<long>,Entry> sink){sink(Path.Combine(source,"large-0.bin"),"fixture.bin","fixture.bin",true,delegate(long count){throw new IOException("Injected destination device is not ready");});continuedAfterFailure=true;throw new Exception("Capture continued after archive failure");},kind);throw new Exception("Expected fatal archive failure");}
            catch(ArchiveCaptureException ex){Check(!continuedAfterFailure&&ex.Message.Contains("fixture.bin")&&ex.Message.Contains("Injected destination device is not ready"),kind+" aborts streaming immediately and preserves the original failure and file");}
            Func<Func<string,string,string,bool,Action<long>,Entry>,Package> capture=delegate(Func<string,string,string,bool,Action<long>,Entry> sink){var p=new Package {Version=2,Id=Guid.NewGuid().ToString("N"),Complete=true,Computer="TEST-PC",Profiles=new List<ProfileRecord>{new ProfileRecord {Profile=new Profile {Sid="S-1-5-21-1-2-3-1001",Account="TEST-PC\\fixture",Path=source},Files=new List<Entry>()}},Issues=new List<string>(),Warnings=new List<string>(),Exclusions=new List<string>()};foreach(string path in Directory.GetFiles(source)){var name=Path.GetFileName(path);p.Profiles[0].Files.Add(sink(path,"profiles\\"+p.Profiles[0].Profile.Sid+"\\"+name,name,true,progress.Add));}Migration.Save(work,p);return p;};
            PackageArchives.StreamCapture(work,archive,true,Console.WriteLine,progress,capture,kind);clock.Stop();double captureTime=clock.Elapsed.TotalSeconds;Check(NativeCodec.Kind(archive)==(kind=="zip"?null:kind),kind+" is recognized by content, not filename");Check(PackageArchives.Read(archive).Profiles.Count==1,kind+" manifest opens");clock.Restart();
            using(var opened=PackageArchives.Open(archive,Console.WriteLine,new ProgressTracker())){var p=Migration.Read(opened.Root);Migration.Verify(opened.Root,p,Console.WriteLine);string restored=Path.Combine(root,kind+"-restored");Migration.RestoreFiles(Path.Combine(opened.Root,"profiles",p.Profiles[0].Profile.Sid),restored,Path.Combine(root,"unused-rollback"),p.Profiles[0].Files,"Overwrite",delegate{});Check(p.Profiles[0].Files.All(e=>Migration.Hash(Path.Combine(restored,e.Path))==e.Sha256),kind+" restores every file byte for byte");}clock.Stop();rows.Add(kind+","+captureTime.ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+","+clock.Elapsed.TotalSeconds.ToString("F3",System.Globalization.CultureInfo.InvariantCulture)+","+new FileInfo(archive).Length+","+sourceBytes+","+Directory.GetFiles(source).Length);
            if(kind!="zip"){
                var cancelled=new ProgressTracker();cancelled.RequestCancel();string partial=Path.Combine(root,kind+"-cancelled.partial");Reject(delegate{using(var writer=new CodecWriter(partial,kind,cancelled)){writer.Finish();}},kind+" respects cancellation before creating output");Check(!File.Exists(partial),kind+" pre-cancellation publishes no output");
                var midway=new ProgressTracker();string stopped=Path.Combine(root,kind+"-midway.partial");Reject(delegate{using(var writer=new CodecWriter(stopped,kind,midway)){var data=new byte[1048576];writer.Write(data,0,data.Length);midway.RequestCancel();writer.Write(data,0,data.Length);writer.Finish();}},kind+" cancels during streaming and terminates its child");
                byte[] bytes=File.ReadAllBytes(archive);File.WriteAllBytes(Path.Combine(root,kind+"-truncated"),bytes.Take(Math.Min(30,bytes.Length/2)).ToArray());Reject(delegate{PackageArchives.Verify(Path.Combine(root,kind+"-truncated"),Console.WriteLine);},kind+" rejects truncated native frames");
                string locked=Path.Combine(root,kind+".pwbackup"),password="codec-test-password";PackageSecurity.Encrypt(archive,locked,password,null);var previous=PackageSecurity.AskPassword;try{PackageSecurity.AskPassword=delegate{return password;};Check(PackageArchives.Read(locked).Profiles.Count==1,kind+" encrypted wrapper opens through the normal backup reader");PackageArchives.Verify(locked,Console.WriteLine);Check(true,kind+" encrypted native backup verifies");}finally{PackageSecurity.AskPassword=previous;}
            }
        }
        File.WriteAllLines(Path.Combine(root,"codec-benchmark.csv"),rows);foreach(string row in rows)Console.WriteLine("CODEC-BENCH "+row);Console.WriteLine("Artifacts: "+root+". Synthetic local tests only; no real profiles or printers changed.");
    }
}
