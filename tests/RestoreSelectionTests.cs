using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using ProfileWizard;
static class RestoreSelectionTests
{
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS "+message);}
    static void Reject(Action action,string message){try{action();}catch(IOException){Check(true,message);return;}catch(OperationCanceledException){Check(true,message);return;}throw new Exception("Expected rejection: "+message);}
    static void Main()
    {
        string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"restore-selection-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        foreach(string kind in new[]{"zip","zstd"}){
            string work=Path.Combine(root,kind);Directory.CreateDirectory(work);string source=Path.Combine(root,kind+".txt");File.WriteAllText(source,"restore content "+new string('a',10000));string archive=work+NativeCodec.Extension(kind);
            PackageArchives.StreamCapture(work,archive,true,delegate{},null,delegate(Func<string,string,string,bool,Action<long>,Entry> sink){
                var p=new Package {Version=2,Id=Guid.NewGuid().ToString("N"),Computer="TEST-PC",Complete=true,Profiles=new List<ProfileRecord>{new ProfileRecord {Profile=new Profile {Sid="S-1-5-21-1-2-3-1001",Account="TEST-PC\\fixture",Path=work},Files=new List<Entry>()}},Issues=new List<string>(),Warnings=new List<string>(),Exclusions=new List<string>()};
                p.Profiles[0].Files.Add(sink(source,"profiles\\"+p.Profiles[0].Profile.Sid+"\\content.txt","content.txt",true,null));Migration.Save(work,p);return p;
            },kind);
            var logs=new List<string>();using(var selection=new PackageArchives.Selection(archive)){
                var preview=selection.Read(logs.Add,null);Check(preview.Profiles[0].Files.Count==1&&logs.Count(s=>s.StartsWith("Decoding "))==0,kind+" selection lists contents without decoding payload or extracting files");
                bool locked=false;try{using(new FileStream(archive,FileMode.Open,FileAccess.Write,FileShare.None)){} }catch(IOException){locked=true;}Check(locked,kind+" selected source cannot be replaced or written during review");
                using(var opened=selection.Open(logs.Add,null)){
                    Check(opened.MatchesVerified(opened.Root),kind+" private extracted lease carries completed verification");
                    Check(!new PackageLease(opened.Root).MatchesVerified(opened.Root),kind+" an ordinary folder never receives a verification shortcut");
                    var entry=preview.Profiles[0].Files[0];string stored=Path.Combine(opened.Root,"profiles",preview.Profiles[0].Profile.Sid,entry.Path),destination=Path.Combine(root,kind+"-keep.txt");File.WriteAllText(destination,"keep original");File.WriteAllText(stored,"changed after unpacking");
                    Reject(delegate{BackupStorage.Restore(stored,destination,entry,null);},kind+" source changed after unpacking is rejected during restore copy");Check(File.ReadAllText(destination)=="keep original",kind+" cached verification never allows damaged data to replace destination");
                    File.AppendAllText(Path.Combine(opened.Root,"manifest.json")," ");Check(!opened.MatchesVerified(opened.Root),kind+" changed manifest invalidates the verification receipt");
                }
                var cancel=new ProgressTracker();cancel.RequestCancel();Reject(delegate{using(selection.Open(delegate{},cancel)){}},kind+" cancelled unpacking stops safely");
            }
            using(new FileStream(archive,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){}Check(true,kind+" closing selection releases its source handle");
            if(kind=="zip")continue;
            byte[] catalog=PackageArchives.Catalog(archive);Check(catalog!=null,kind+" native archive includes a quick contents index");
            string old=Path.Combine(root,kind+"-old"+NativeCodec.Extension(kind));File.Copy(archive,old);using(var file=new FileStream(old,FileMode.Open,FileAccess.Write))file.SetLength(file.Length-catalog.Length-56);
            logs.Clear();using(var selection=new PackageArchives.Selection(old)){selection.Read(logs.Add,null);using(var opened=selection.Open(logs.Add,null))Check(opened.MatchesVerified(opened.Root),kind+" old archive unpacks and verifies");}
            Check(logs.Count(s=>s.StartsWith("Decoding "))==1,kind+" legacy preview and restore share one decode");
            string mismatch=Path.Combine(root,kind+"-index-mismatch"+NativeCodec.Extension(kind));File.Copy(old,mismatch);string json=Encoding.UTF8.GetString(catalog).Replace("TEST-PC","EVIL-PC");PackageArchives.AppendCatalog(mismatch,Encoding.UTF8.GetBytes(json));
            using(var selection=new PackageArchives.Selection(mismatch)){selection.Read(delegate{},null);Reject(delegate{selection.ValidateContentsForPermissionRepair(delegate{},null);},kind+" permission repair blocks an index that differs from the archive manifest");Reject(delegate{using(selection.Open(delegate{},null)){}},kind+" independently valid but mismatched index is blocked before restore");}
            logs.Clear();using(var selection=new PackageArchives.Selection(archive)){selection.Read(logs.Add,null);selection.ValidateContentsForPermissionRepair(logs.Add,null);}
            Check(logs.Any(s=>s.Contains("read-only pass"))&&logs.Any(s=>s.Contains("agrees with the archive manifest")),kind+" permission repair without a restore verifies the index against the archive");
            logs.Clear();using(var selection=new PackageArchives.Selection(archive)){selection.Read(logs.Add,null);using(selection.Open(logs.Add,null)){}logs.Clear();selection.ValidateContentsForPermissionRepair(logs.Add,null);}
            Check(logs.Count==1&&logs[0].Contains("verified by this session's restore"),kind+" permission repair after a restore of the same selection reuses its verification");
            string damaged=Path.Combine(root,kind+"-bad-index"+NativeCodec.Extension(kind));File.Copy(archive,damaged);using(var file=new FileStream(damaged,FileMode.Open,FileAccess.ReadWrite)){file.Position=file.Length-20;int b=file.ReadByte();file.Position--;file.WriteByte((byte)(b^1));}Reject(delegate{PackageArchives.Read(damaged);},kind+" damaged contents index fails closed");
            string encrypted=Path.Combine(root,kind+".pwbackup");PackageSecurity.Encrypt(archive,encrypted,"test-pass",null);var previous=PackageSecurity.AskPassword;int prompts=0;try{PackageSecurity.AskPassword=delegate{prompts++;return "test-pass";};using(var selection=new PackageArchives.Selection(encrypted)){selection.Read(delegate{},null);using(selection.Open(delegate{},null)){} }Check(prompts==1,kind+" encrypted review and restore authenticate once without a second password prompt");}finally{PackageSecurity.AskPassword=previous;}
        }
        Console.WriteLine("Restore selection checks passed. Synthetic files only; no accounts, domain settings or real profiles changed.");
    }
}
