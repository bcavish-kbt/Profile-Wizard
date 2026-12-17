using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Security.AccessControl;
using System.Security.Principal;

namespace ProfileWizard
{
    // Versioned encrypt-then-MAC envelope. Authenticate the header and ciphertext before decryption.
    public static class PackageSecurity
    {
        static readonly byte[] Magic = Encoding.ASCII.GetBytes("PWENC001");
        const int Iterations = 600000, HeaderLength = 44, TagLength = 32;
        public static Func<bool, string> AskPassword;
        public static Action<string> CleanupWarning;
        public static bool IsEncrypted(string path)
        {
            if (!File.Exists(path)) return false;
            using (var s = File.OpenRead(path)) { var b = new byte[8]; return s.Read(b, 0, 8) == 8 && Equal(b, Magic); }
        }
        static bool Equal(byte[] a, byte[] b) { if(a.Length != b.Length) return false; int d=0; for(int i=0;i<a.Length;i++) d|=a[i]^b[i]; return d==0; }
        static byte[] Random(int n) { var b=new byte[n]; using(var r=RandomNumberGenerator.Create())r.GetBytes(b);return b; }
        static byte[] Keys(string password, byte[] salt)
        {
            if (String.IsNullOrEmpty(password)) throw new OperationCanceledException("Password entry cancelled.");
            using(var k=new Rfc2898DeriveBytes(password,salt,Iterations,HashAlgorithmName.SHA256))return k.GetBytes(64);
        }
        static void Copy(Stream input, Stream output, long count, ProgressTracker progress)
        {
            var b=new byte[1048576]; while(count>0) { if(progress!=null)progress.CheckCancellation(); int n=input.Read(b,0,(int)Math.Min(b.Length,count));if(n==0)throw new EndOfStreamException();output.Write(b,0,n);count-=n;if(progress!=null)progress.Add(n); }
        }
        static byte[] Tag(FileStream file, byte[] key, long count, ProgressTracker progress)
        {
            file.Position=0; using(var h=new HMACSHA256(key)) {var b=new byte[1048576];while(count>0){if(progress!=null)progress.CheckCancellation();int n=file.Read(b,0,(int)Math.Min(count,b.Length));if(n==0)throw new EndOfStreamException();h.TransformBlock(b,0,n,b,0);count-=n;if(progress!=null)progress.Add(n);}h.TransformFinalBlock(new byte[0],0,0);return h.Hash;}
        }
        public static void Encrypt(string input,string output,string password,ProgressTracker progress)
        {
            if(progress!=null)progress.Stage("Deriving encryption key");
            byte[] salt=Random(16),iv=Random(16),keys=Keys(password,salt),enc=new byte[32],mac=new byte[32];Array.Copy(keys,enc,32);Array.Copy(keys,32,mac,0,32);
            string partial=output+"."+Guid.NewGuid().ToString("N")+".partial";
            try {
                using(var source=File.OpenRead(input))using(var dest=new FileStream(partial,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None))using(var aes=Aes.Create()) {
                    if(progress!=null)progress.Stage("Encrypting and authenticating backup",checked(source.Length*2+128));
                    dest.Write(Magic,0,8);dest.Write(BitConverter.GetBytes(Iterations),0,4);dest.Write(salt,0,16);dest.Write(iv,0,16);
                    aes.Key=enc;aes.IV=iv;aes.Mode=CipherMode.CBC;aes.Padding=PaddingMode.PKCS7;
                    using(var crypto=new CryptoStream(dest,aes.CreateEncryptor(),CryptoStreamMode.Write,true))Copy(source,crypto,source.Length,progress);
                    long length=dest.Length;byte[] tag=Tag(dest,mac,length,progress);dest.Position=length;dest.Write(tag,0,tag.Length);dest.Flush(true);
                    if(progress!=null)progress.Stage("Verifying encrypted output",length);
                    if(!Equal(Tag(dest,mac,length,progress),tag))throw new IOException("Encrypted output verification failed; no final archive published.");
                }
                if(progress!=null)progress.CheckCancellation();File.Move(partial,output);
            } finally {Array.Clear(keys,0,keys.Length);Array.Clear(enc,0,enc.Length);Array.Clear(mac,0,mac.Length);if(File.Exists(partial))File.Delete(partial);}
        }
        public static DecryptedPackage Unlock(string input,ProgressTracker progress)
        {
            if(AskPassword==null)throw new IOException("This encrypted backup needs a password.");
            return Decrypt(input,AskPassword(false),progress);
        }
        public static DecryptedPackage Decrypt(string input,string password,ProgressTracker progress)
        {
            if(progress!=null)progress.Stage("Deriving decryption key");
            var lease=new DecryptedPackage();byte[] keys=null,enc=new byte[32],mac=new byte[32];
            try {
                using(var source=File.OpenRead(input)) {
                    if(source.Length<HeaderLength+16+TagLength||(source.Length-HeaderLength-TagLength)%16!=0)throw new IOException("Invalid encrypted backup length.");
                    byte[] header=new byte[HeaderLength];if(source.Read(header,0,header.Length)!=header.Length)throw new IOException("Truncated encrypted backup.");
                    var magic=new byte[8];Array.Copy(header,magic,8);if(!Equal(magic,Magic)||BitConverter.ToInt32(header,8)!=Iterations)throw new IOException("Unsupported encryption format.");
                    var salt=new byte[16];var iv=new byte[16];Array.Copy(header,12,salt,0,16);Array.Copy(header,28,iv,0,16);keys=Keys(password,salt);Array.Copy(keys,enc,32);Array.Copy(keys,32,mac,0,32);
                    long end=source.Length-TagLength;if(progress!=null)progress.Stage("Authenticating encrypted backup",source.Length);byte[] actual=Tag(source,mac,end,progress),expected=new byte[32];if(source.Read(expected,0,32)!=32||!Equal(actual,expected))throw new IOException("Incorrect password or damaged encrypted backup. Nothing was restored.");
                    source.Position=HeaderLength;if(progress!=null)progress.Stage("Decrypting authenticated backup",end-HeaderLength);
                    using(var aes=Aes.Create())using(var dest=new FileStream(lease.Path,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {aes.Key=enc;aes.IV=iv;using(var crypto=new CryptoStream(dest,aes.CreateDecryptor(),CryptoStreamMode.Write))Copy(source,crypto,end-HeaderLength,progress);}
                }return lease;
            } catch {lease.Dispose();throw;} finally {if(keys!=null)Array.Clear(keys,0,keys.Length);Array.Clear(enc,0,32);Array.Clear(mac,0,32);}
        }
    }
    public sealed class DecryptedPackage : IDisposable
    {
        readonly string directory;
        public string Path {get;private set;}
        public DecryptedPackage() {
            directory=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"ProfileWizard-private-"+Guid.NewGuid().ToString("N"));
            var acl=new DirectorySecurity();acl.SetAccessRuleProtection(true,false);acl.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User,FileSystemRights.FullControl,InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));Directory.CreateDirectory(directory,acl);Path=System.IO.Path.Combine(directory,"backup.zip");
        }
        public void Dispose(){try{Migration.EnsureNoLinks(directory,directory);if(File.Exists(Path))File.Delete(Path);if(Directory.Exists(directory))Directory.Delete(directory);}catch(Exception ex){if(PackageSecurity.CleanupWarning!=null)PackageSecurity.CleanupWarning("WARNING: Decrypted temporary work could not be removed. Remove it manually after closing any open files: "+directory+" — "+ex.Message);}}
    }
}
