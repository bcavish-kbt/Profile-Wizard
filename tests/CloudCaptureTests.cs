using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Collections.Generic;
using ProfileWizard;
static class CloudCaptureTests
{
    sealed class WindowsIo : IOException {internal WindowsIo(int code):base("synthetic Windows I/O error"){HResult=unchecked((int)0x80070000)|code;}}
    static void Check(bool value,string message){if(!value)throw new Exception(message);Console.WriteLine("PASS "+message);}
    internal static void Run(string root)
    {
        Check(CloudCapture.NeedsRecall((FileAttributes)0x400000)&&CloudCapture.NeedsRecall(FileAttributes.Offline),"cloud recall-on-data-access and offline attributes are detected without reading contents");
        Check(!CloudCapture.NeedsRecall(FileAttributes.ReadOnly)&&!CloudCapture.NeedsRecall((FileAttributes)0x100000)&&!CloudCapture.NeedsRecall((FileAttributes)0x40000)&&!CloudCapture.NeedsRecall(FileAttributes.SparseFile),"read-only, unpinned, EA and sparse attributes alone do not exclude ordinary local files");
        bool skipped=false;try{CloudCapture.BeforeEntry<bool>(delegate{throw new WindowsIo(381);});}catch(CloudUnavailableException){skipped=true;}Check(skipped,"cloud read-only-volume failure is classified only before an archive entry starts");
        bool fatal=false;try{CloudCapture.BeforeEntry<bool>(delegate{throw new WindowsIo(21);});}catch(CloudUnavailableException){throw new Exception("Disk failure was misclassified as a cloud omission");}catch(IOException){fatal=true;}Check(fatal,"device-not-ready errors are not converted into cloud omissions");
        string area=Path.Combine(root,"cloud-walk");Directory.CreateDirectory(area);File.WriteAllText(Path.Combine(area,"local.txt"),"local");File.WriteAllText(Path.Combine(area,"cloud.txt"),"synthetic");Directory.CreateDirectory(Path.Combine(area,"offline-folder"));File.WriteAllText(Path.Combine(area,"offline-folder","child.txt"),"synthetic");var exclusions=new List<string>();
        var paths=Migration.Walk(area,exclusions.Add,null,delegate(string path){if(path.EndsWith("cloud.txt"))return (FileAttributes)0x400000;if(path.EndsWith("offline-folder"))return FileAttributes.Directory|FileAttributes.Offline;if(path.EndsWith("child.txt"))throw new Exception("Offline subtree must not be visited");return File.GetAttributes(path);}).ToList();
        Check(paths.Count==1&&paths[0].EndsWith("local.txt")&&exclusions.Count==2,"scan lists available local data and explicitly records cloud items/subtrees without opening them");
        string zipPath=Path.Combine(root,"cloud-before-entry.zip");using(var file=File.Create(zipPath))using(var zip=new ZipArchive(file,ZipArchiveMode.Create)){
            bool rejected=false;try{PackageArchives.StreamCaptureFile(zip,Path.Combine(area,"cloud.txt"),"cloud.txt","cloud.txt",false,null,4096,delegate(string path){CloudCapture.Check((FileAttributes)0x400000,path);});}catch(CloudUnavailableException){rejected=true;}
            Check(rejected,"stream capture rejects a newly unavailable source before creating its ZIP entry");PackageArchives.StreamCaptureFile(zip,Path.Combine(area,"local.txt"),"local.txt","local.txt",false,null);
        }
        using(var file=File.OpenRead(zipPath))using(var zip=new ZipArchive(file,ZipArchiveMode.Read))Check(zip.Entries.Count==1&&zip.Entries[0].Name=="local.txt","archive remains valid and accepts the next local file after a pre-entry cloud omission");
        Console.WriteLine("Cloud tests use synthetic attributes and errors. No OneDrive file was opened, downloaded or changed.");
    }
    internal static void Codec(string root,string kind)
    {
        string source=Path.Combine(root,kind+"-cloud-source"),work=Path.Combine(root,kind+"-cloud-work");Directory.CreateDirectory(source);Directory.CreateDirectory(work);string local=Path.Combine(source,"local.txt"),cloud=Path.Combine(source,"cloud.txt");File.WriteAllText(local,"must survive cloud omission");File.WriteAllText(cloud,"synthetic cloud file; must not be captured");
        string archive=Path.Combine(root,kind+"-cloud"+NativeCodec.Extension(kind));
        PackageArchives.StreamCapture(work,archive,true,Console.WriteLine,new ProgressTracker(),delegate(Func<string,string,string,bool,Action<long>,Entry> sink){
            var package=new Package {Version=2,Complete=true,Id=Guid.NewGuid().ToString("N"),Computer="TEST-PC",Profiles=new List<ProfileRecord>{new ProfileRecord {Profile=new Profile {Sid="S-1-5-21-1-2-3-1001",Account="TEST-PC\\fixture",Path=source},Files=new List<Entry>()}},Issues=new List<string>(),Warnings=new List<string>(),Exclusions=new List<string>()};
            foreach(string path in new[]{cloud,local}){string name=Path.GetFileName(path);try{package.Profiles[0].Files.Add(sink(path,"profiles\\S-1-5-21-1-2-3-1001\\"+name,name,true,null));}catch(CloudUnavailableException){CloudCapture.Record(package,path,Console.WriteLine);}}
            CloudCapture.Summarize(package);Migration.Save(work,package);return package;
        },kind,delegate(string path){return path.EndsWith("cloud.txt",StringComparison.OrdinalIgnoreCase)?(FileAttributes)0x400000:File.GetAttributes(path);});
        var read=PackageArchives.Read(archive);Check(read.Complete&&read.Profiles[0].Files.Count==1&&read.Profiles[0].Files[0].Path=="local.txt"&&read.Exclusions.Count==1&&read.Warnings.Count==1,kind+" verified archive retains local data and records the cloud omission in its manifest");
        bool fatal=false;try{PackageArchives.StreamCapture(work,Path.Combine(root,kind+"-late-cloud.partial"),true,delegate{},new ProgressTracker(),delegate(Func<string,string,string,bool,Action<long>,Entry> sink){sink(local,"local.txt","local.txt",true,delegate(long count){throw new WindowsIo(381);});throw new Exception("Should not continue after payload failure");},kind);}catch(ArchiveCaptureException){fatal=true;}Check(fatal,kind+" cloud-like failure after entry creation remains fatal instead of silently dropping a partial entry");
    }
}
