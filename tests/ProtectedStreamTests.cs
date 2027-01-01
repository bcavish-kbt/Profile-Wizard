using System;using System.IO;using System.Linq;using System.Text;using System.Collections.Generic;using System.Security.Cryptography;using System.Threading.Tasks;using ProfileWizard;
// Password-protected backups are encrypted while they are written and checked and decrypted in one pass. The reference
// functions below are the original (v0.9x/1.0) envelope written out separately, so both directions prove the format is unchanged.
static class ProtectedStreamTests {
 static int count;
 static void Check(bool ok,string name){if(!ok)throw new Exception(name);lock(typeof(ProtectedStreamTests)){Console.WriteLine("PASS "+name);count++;}}
 static string Fails(Action action){try{action();return null;}catch(IOException ex){return ex.Message;}catch(OperationCanceledException){return "cancelled";}}
 static byte[] ReferenceEncrypt(byte[] data,string password){
  var salt=new byte[16];var iv=new byte[16];using(var r=RandomNumberGenerator.Create()){r.GetBytes(salt);r.GetBytes(iv);}byte[] keys=PackageSecurity.NativeKeys(password,salt);
  using(var aes=Aes.Create()){aes.Key=keys.Take(32).ToArray();aes.IV=iv;aes.Mode=CipherMode.CBC;aes.Padding=PaddingMode.PKCS7;using(var e=aes.CreateEncryptor()){var body=Encoding.ASCII.GetBytes("PWENC001").Concat(BitConverter.GetBytes(600000)).Concat(salt).Concat(iv).Concat(e.TransformFinalBlock(data,0,data.Length)).ToArray();using(var h=new HMACSHA256(keys.Skip(32).ToArray()))return body.Concat(h.ComputeHash(body)).ToArray();}}
 }
 static byte[] ReferenceDecrypt(byte[] file,string password){
  byte[] keys=PackageSecurity.NativeKeys(password,file.Skip(12).Take(16).ToArray());
  using(var h=new HMACSHA256(keys.Skip(32).ToArray()))if(!h.ComputeHash(file,0,file.Length-32).SequenceEqual(file.Skip(file.Length-32)))throw new Exception("reference tag mismatch");
  using(var aes=Aes.Create()){aes.Key=keys.Take(32).ToArray();aes.IV=file.Skip(28).Take(16).ToArray();aes.Mode=CipherMode.CBC;aes.Padding=PaddingMode.PKCS7;using(var d=aes.CreateDecryptor())return d.TransformFinalBlock(file,44,file.Length-76);}
 }
 static byte[] Open(string path,string password){using(var opened=PackageSecurity.Decrypt(path,password,new ProgressTracker()))return File.ReadAllBytes(opened.Path);}
 // Every open derives its key with 600,000 rounds, so independent cases run side by side.
 static void Each<T>(IEnumerable<T> items,Action<T> action){Parallel.ForEach(items,new ParallelOptions{MaxDegreeOfParallelism=Math.Min(8,Environment.ProcessorCount)},action);}
 static int Private(){return Directory.GetDirectories(Path.GetTempPath(),"ProfileWizard-private-*").Length;}
 static void Main(){
  string root=Path.GetFullPath(Path.Combine("artifacts","protected-"+Guid.NewGuid().ToString("N"))),work=Path.Combine(root,"work"),source=Path.Combine(root,"source");Directory.CreateDirectory(work);Directory.CreateDirectory(source);const string password="protected stream test";var random=new Random(11);
  // The reference functions use Windows' key derivation, so first prove it equals .NET's (the one older versions used).
  Each(new[]{password,"P\u00e4ss \u8cc7\u6599 \ud83d\ude00","x",new string('k',200)},secret=>{var salt=Encoding.ASCII.GetBytes("0123456789abcdef");using(var k=new Rfc2898DeriveBytes(secret,salt,600000,HashAlgorithmName.SHA256))Check(k.GetBytes(64).SequenceEqual(PackageSecurity.NativeKeys(secret,salt)),"Windows and .NET derive the same key ("+secret.Length+"-character password)");});
  // Sizes around the cipher block and the 1 MiB buffer.
  Each(new[]{0,1,15,16,17,1048575,1048576,1048577,2097152,2500001},size=>{
   var data=new byte[size];new Random(size).NextBytes(data);string plain=Path.Combine(root,"p"+size),locked=plain+".pwbackup",old=plain+".old.pwbackup";File.WriteAllBytes(plain,data);
   PackageSecurity.Encrypt(plain,locked,password,new ProgressTracker());File.WriteAllBytes(old,ReferenceEncrypt(data,password));
   Check(ReferenceDecrypt(File.ReadAllBytes(locked),password).SequenceEqual(data)&&Open(locked,password).SequenceEqual(data)&&Open(old,password).SequenceEqual(data),"format unchanged both ways at "+size+" bytes");
  });
  var record=new ProfileRecord{Profile=new Profile{Sid="S-1-5-21-1-2-3-1001",Account="TEST\\p",Path=source},Files=new List<Entry>()};
  for(int i=0;i<80;i++){var d=new byte[i==5?3000000:random.Next(0,60000)];random.NextBytes(d);if(i%2==0)for(int j=0;j<d.Length;j++)d[j]&=3;File.WriteAllBytes(Path.Combine(source,"f"+i+".bin"),d);}
  var package=new Package{Version=2,Id="protected",Computer="TEST",Complete=true,Profiles=new List<ProfileRecord>{record},Issues=new List<string>(),Warnings=new List<string>(),Exclusions=new List<string>()};
  string archive=Path.Combine(root,"b.pwbackup");var log=new List<string>();bool plainSeen=false;
  Func<Func<string,string,string,bool,Action<long>,Entry>,Package> capture=sink=>{record.Files.Clear();foreach(string path in Directory.GetFiles(source)){string n=Path.GetFileName(path);record.Files.Add(sink(path,"profiles\\"+record.Profile.Sid+"\\"+n,n,true,null));}Migration.Save(work,package);plainSeen|=Directory.GetFiles(root,"*",SearchOption.AllDirectories).Any(f=>f.EndsWith(".partial")||f.EndsWith(".pwzst"));return package;};
  PackageArchives.StreamCapture(work,archive,true,m=>{lock(log)log.Add(m);},new ProgressTracker(),capture,"zstd",null,null,password);
  Check(PackageSecurity.IsEncrypted(archive)&&!plainSeen,"a protected backup is encrypted as it is written; no unencrypted archive is made");
  Check(log.Any(m=>m.Contains("Password, encryption and contents index verified")),"the finished file is read back with the password before it is kept");
  byte[] inner=ReferenceDecrypt(File.ReadAllBytes(archive),password);string innerPath=Path.Combine(root,"inner.pwzst");File.WriteAllBytes(innerPath,inner);
  Check(NativeCodec.Kind(innerPath)=="zstd"&&PackageArchives.Catalog(innerPath).SequenceEqual(File.ReadAllBytes(Path.Combine(work,"manifest.json"))),"the original format reads it, with the contents index in place");
  var ask=PackageSecurity.AskPassword;try{PackageSecurity.AskPassword=c=>password;
   using(var lease=PackageArchives.Open(archive,m=>{},new ProgressTracker()))Check(record.Files.Count==80&&record.Files.All(e=>Migration.Hash(Migration.Inside(lease.Root,"profiles\\"+record.Profile.Sid+"\\"+e.Path))==e.Sha256),"it opens and every file matches");
   PackageArchives.Verify(archive,m=>{},new ProgressTracker());Check(true,"Verify backup accepts it");
  }finally{PackageSecurity.AskPassword=ask;}
  int before=Private();byte[] good=File.ReadAllBytes(archive);string bad=Path.Combine(root,"bad.pwbackup");
  Each(new[]{13,30,44,good.Length/2,good.Length-40,good.Length-1},at=>{string badCopy=bad+at;var d=(byte[])good.Clone();d[at]^=1;File.WriteAllBytes(badCopy,d);string e=Fails(()=>Open(badCopy,password));Check(e!=null&&e.Contains("Incorrect password or damaged"),"one changed byte at "+at+" is refused");});
  Check(Fails(()=>Open(archive,"wrong"))!=null,"a wrong password is refused");
  Each(new[]{1,16,32,48,good.Length/2},cut=>{string shortCopy=bad+"-cut"+cut;File.WriteAllBytes(shortCopy,good.Take(good.Length-cut).ToArray());Check(Fails(()=>Open(shortCopy,password))!=null,"a file cut short by "+cut+" bytes is refused");});
  string unsealed=Path.Combine(root,"unsealed.pwbackup");using(var w=new PackageSecurity.EncryptingWriter(unsealed,password))w.Write(good,0,good.Length);Check(Fails(()=>Open(unsealed,password))!=null,"an interrupted backup that was never sealed is refused");
  var stop=new ProgressTracker();stop.RequestCancel();Check(Fails(()=>{using(PackageSecurity.Decrypt(archive,password,stop)){}})=="cancelled","cancelling stops the check");
  Check(Private()==before,"no decrypted data is left behind after any refusal");
  string stopped=Path.Combine(root,"stopped.pwbackup");Check(Fails(()=>PackageArchives.StreamCapture(work,stopped,true,m=>{},new ProgressTracker(),s=>{capture(s);throw new IOException("disk problem");},"zstd",null,null,password))!=null&&Fails(()=>Open(stopped,password))!=null,"a backup that fails partway can't be opened");
  Console.WriteLine(count+" protected-stream checks passed.");
 }
}
