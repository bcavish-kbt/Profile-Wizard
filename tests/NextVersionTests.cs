using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using ProfileWizard;
static class NextVersionTests
{
    static int passed;
    static void Check(bool value,string name){if(!value)throw new Exception(name);Console.WriteLine("PASS "+name);passed++;}
    static void Reject(Action action,string name){try{action();}catch(IOException){Check(true,name);return;}catch(OperationCanceledException){Check(true,name);return;}throw new Exception("Expected rejection: "+name);}
    public static void Run(string root,string packageArchive)
    {
        string plain=Path.Combine(root,"security-source.zip"),locked=Path.Combine(root,"security.pwbackup");
        byte[] content=new byte[150003];new Random(123).NextBytes(content);File.WriteAllBytes(plain,content);string password="correct horse battery test";
        PackageSecurity.Encrypt(plain,locked,password,new ProgressTracker());Check(PackageSecurity.IsEncrypted(locked),"encrypted envelope detected");
        string decryptedPath;using(var opened=PackageSecurity.Decrypt(locked,password,new ProgressTracker())){decryptedPath=opened.Path;Check(File.ReadAllBytes(opened.Path).SequenceEqual(content),"authenticated encryption roundtrip preserves exact bytes");}
        Check(!File.Exists(decryptedPath),"decrypted temporary archive removed after use");
        Reject(delegate{using(var opened=PackageSecurity.Decrypt(locked,"wrong password",null)){}},"wrong password rejected before plaintext publication");
        var corrupt=File.ReadAllBytes(locked);corrupt[100]^=1;string damaged=Path.Combine(root,"damaged.pwbackup");File.WriteAllBytes(damaged,corrupt);
        Reject(delegate{using(var opened=PackageSecurity.Decrypt(damaged,password,null)){}},"changed ciphertext fails authentication");
        File.WriteAllBytes(damaged,File.ReadAllBytes(locked).Take(60).ToArray());Reject(delegate{using(var opened=PackageSecurity.Decrypt(damaged,password,null)){}},"truncated encrypted backup rejected");
        var cancel=new ProgressTracker();cancel.RequestCancel();string cancelled=Path.Combine(root,"cancelled.pwbackup");Reject(delegate{PackageSecurity.Encrypt(plain,cancelled,password,cancel);},"cancelled encryption stops");Check(!File.Exists(cancelled)&&Directory.GetFiles(root,"cancelled.pwbackup.*.partial").Length==0,"cancelled encryption publishes no partial archive");
        string empty=Path.Combine(root,"empty.zip"),emptyLocked=Path.Combine(root,"empty.pwbackup");File.WriteAllBytes(empty,new byte[0]);PackageSecurity.Encrypt(empty,emptyLocked,password,null);using(var opened=PackageSecurity.Decrypt(emptyLocked,password,null))Check(new FileInfo(opened.Path).Length==0,"empty encrypted archive roundtrip");
        string delivery=Path.Combine(root,"delivery");Directory.CreateDirectory(delivery);string partial=Path.Combine(delivery,Path.GetFileName(plain)+".pw-partial");File.WriteAllBytes(partial,content.Take(12000).ToArray());
        TransferFeatures.ResumeFile(plain,delivery,Console.WriteLine,new ProgressTracker());Check(File.ReadAllBytes(Path.Combine(delivery,Path.GetFileName(plain))).SequenceEqual(content),"interrupted archive resumes and verifies complete bytes");
        TransferFeatures.ResumeFile(plain,delivery,Console.WriteLine,new ProgressTracker());Check(!File.Exists(partial),"already complete archive verified without creating another copy");
        string wrong=Path.Combine(root,"wrong-prefix");Directory.CreateDirectory(wrong);File.WriteAllBytes(Path.Combine(wrong,Path.GetFileName(plain)+".pw-partial"),new byte[100]);Reject(delegate{TransferFeatures.ResumeFile(plain,wrong,Console.WriteLine,new ProgressTracker());},"resume rejects a different backup prefix");
        string stopped=Path.Combine(root,"stopped-send");Directory.CreateDirectory(stopped);Reject(delegate{TransferFeatures.ResumeFile(plain,stopped,Console.WriteLine,cancel);},"cancelled delivery stops without final publication");Check(!File.Exists(Path.Combine(stopped,Path.GetFileName(plain))),"cancelled delivery keeps final filename unpublished");
        Reject(delegate{TransferFeatures.Preflight(new List<Profile>{new Profile{Path=root}},Path.Combine(root,"nested-backup"),null,Console.WriteLine,null);},"preflight blocks backup inside selected source");
        string protectedPackage=Path.Combine(root,"real-package.pwbackup");PackageSecurity.Encrypt(packageArchive,protectedPackage,password,null);PackageSecurity.AskPassword=delegate(bool create){return password;};
        Check(PackageArchives.Read(protectedPackage).Complete,"encrypted package inspection authenticates and reads the original manifest");
        using(var opened=PackageArchives.Open(protectedPackage,Console.WriteLine,new ProgressTracker())) {
            var manifest=Migration.Read(opened.Root);Check(manifest.Complete,"encrypted package opens and verifies every archived payload");
            foreach(var record in manifest.Profiles){string dest=Path.Combine(root,"encrypted-restore",record.Profile.Sid);Directory.CreateDirectory(dest);Migration.RestoreFiles(Migration.Inside(opened.Root,"profiles\\"+record.Profile.Sid),dest,Path.Combine(root,"encrypted-rollback"),record.Files,"Merge",Console.WriteLine);foreach(var entry in record.Files.Where(e=>!Migration.IsHive(e.Path)))Check(Migration.Hash(Migration.Inside(dest,entry.Path))==entry.Sha256,"encrypted restore produces original file hash");}
        }
        Console.WriteLine(passed+" next-version checks passed.");
    }
}
