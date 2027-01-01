using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Runtime.InteropServices;

namespace ProfileWizard
{
    // Versioned encrypt-then-MAC envelope. Decrypted data is never used until the header and all ciphertext match the tag.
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
        [DllImport("bcrypt.dll",CharSet=CharSet.Unicode)]static extern int BCryptOpenAlgorithmProvider(out IntPtr algorithm,string id,string provider,uint flags);
        [DllImport("bcrypt.dll")]static extern int BCryptCloseAlgorithmProvider(IntPtr algorithm,uint flags);
        [DllImport("bcrypt.dll")]static extern int BCryptDeriveKeyPBKDF2(IntPtr prf,byte[] password,int passwordLength,byte[] salt,int saltLength,ulong iterations,byte[] key,int keyLength,uint flags);
        // The same PBKDF2 as .NET's class (which took about 5 seconds per password), done by Windows. Null when Windows can't.
        internal static byte[] NativeKeys(string password,byte[] salt)
        {
            IntPtr algorithm=IntPtr.Zero;byte[] secret=new UTF8Encoding(false).GetBytes(password),key=new byte[64];
            try{return BCryptOpenAlgorithmProvider(out algorithm,"SHA256",null,8)==0&&BCryptDeriveKeyPBKDF2(algorithm,secret,secret.Length,salt,salt.Length,Iterations,key,key.Length,0)==0?key:null;}
            catch(DllNotFoundException){return null;}catch(EntryPointNotFoundException){return null;}
            finally{Array.Clear(secret,0,secret.Length);if(algorithm!=IntPtr.Zero)BCryptCloseAlgorithmProvider(algorithm,0);}
        }
        internal static byte[] Keys(string password, byte[] salt)
        {
            if (String.IsNullOrEmpty(password)) throw new OperationCanceledException("Password entry cancelled.");
            byte[] native=NativeKeys(password,salt);if(native!=null)return native;
            using(var k=new Rfc2898DeriveBytes(password,salt,Iterations,HashAlgorithmName.SHA256))return k.GetBytes(64);
        }
        // Fills the buffer as far as the stream allows (a single Read may return less).
        static int Fill(Stream input,byte[] buffer,int count){int filled=0,n;while(filled<count&&(n=input.Read(buffer,filled,count-filled))>0)filled+=n;return filled;}
        // Writes the envelope in one pass: header, ciphertext, then the tag, which is computed as the bytes go out.
        // Without Finish() the file has no tag, so an interrupted backup can never be opened.
        internal sealed class EncryptingWriter:Stream
        {
            readonly FileStream file;readonly HMACSHA256 hash;readonly Aes aes;readonly ICryptoTransform encryptor;readonly byte[] pending=new byte[1048576];byte[] cipher=new byte[1048576+32];int held;long position;bool finished,disposed;
            internal EncryptingWriter(string path,string password)
            {
                byte[] salt=Random(16),iv=Random(16),keys=Keys(password,salt),enc=new byte[32],mac=new byte[32];
                try{
                    Array.Copy(keys,enc,32);Array.Copy(keys,32,mac,0,32);hash=new HMACSHA256(mac);aes=Aes.Create();aes.Mode=CipherMode.CBC;aes.Padding=PaddingMode.PKCS7;aes.Key=enc;aes.IV=iv;encryptor=aes.CreateEncryptor();
                    file=new FileStream(Migration.Fs(path),FileMode.CreateNew,FileAccess.Write,FileShare.None,1048576,FileOptions.SequentialScan);
                    Emit(Magic,8);Emit(BitConverter.GetBytes(Iterations),4);Emit(salt,16);Emit(iv,16);
                }catch{Dispose(true);throw;}
                finally{Array.Clear(keys,0,keys.Length);Array.Clear(enc,0,32);Array.Clear(mac,0,32);}
            }
            void Emit(byte[] bytes,int count){hash.TransformBlock(bytes,0,count,null,0);file.Write(bytes,0,count);}
            public override void Write(byte[] buffer,int offset,int count)
            {
                if(finished||disposed)throw new ObjectDisposedException("EncryptingWriter");
                while(count>0){int take=Math.Min(count,pending.Length-held);Buffer.BlockCopy(buffer,offset,pending,held,take);held+=take;offset+=take;count-=take;position+=take;if(held==pending.Length){int n=encryptor.TransformBlock(pending,0,held,cipher,0);Emit(cipher,n);held=0;}}
            }
            internal void Finish()
            {
                if(finished)return;byte[] last=encryptor.TransformFinalBlock(pending,0,held);Emit(last,last.Length);hash.TransformFinalBlock(new byte[0],0,0);file.Write(hash.Hash,0,TagLength);file.Flush(true);finished=true;
            }
            protected override void Dispose(bool disposing){if(disposing&&!disposed){disposed=true;Array.Clear(pending,0,pending.Length);if(encryptor!=null)encryptor.Dispose();if(aes!=null)aes.Dispose();if(hash!=null)hash.Dispose();if(file!=null)file.Dispose();}base.Dispose(disposing);}
            public override void Flush(){}
            public override bool CanRead{get{return false;}}public override bool CanSeek{get{return false;}}public override bool CanWrite{get{return !disposed;}}public override long Length{get{return position;}}public override long Position{get{return position;}set{throw new NotSupportedException();}}public override int Read(byte[] b,int o,int c){throw new NotSupportedException();}public override long Seek(long o,SeekOrigin s){throw new NotSupportedException();}public override void SetLength(long l){throw new NotSupportedException();}
        }
        // Reads an envelope back in one pass. The tag is compared before the last bytes are handed out, so reading to the
        // end without an exception proves the password and every byte. Callers must not act on the data before that.
        internal sealed class DecryptingReader:Stream
        {
            readonly FileStream file;readonly HMACSHA256 hash;readonly Aes aes;readonly ICryptoTransform decryptor;readonly byte[] cipher=new byte[1048576];byte[] plain=new byte[1048576+32];int start,available;long remaining,position;bool ended,disposed;
            internal readonly long CipherLength;
            internal DecryptingReader(string path,string password)
            {
                byte[] keys=null,enc=new byte[32],mac=new byte[32];
                try{
                    file=new FileStream(Migration.Fs(path),FileMode.Open,FileAccess.Read,FileShare.Read,4096,FileOptions.SequentialScan);
                    if(file.Length<HeaderLength+16+TagLength||(file.Length-HeaderLength-TagLength)%16!=0)throw new IOException("Invalid encrypted backup length.");
                    byte[] header=new byte[HeaderLength];if(Fill(file,header,header.Length)!=header.Length)throw new IOException("Truncated encrypted backup.");
                    var magic=new byte[8];Array.Copy(header,magic,8);if(!Equal(magic,Magic)||BitConverter.ToInt32(header,8)!=Iterations)throw new IOException("Unsupported encryption format.");
                    var salt=new byte[16];var iv=new byte[16];Array.Copy(header,12,salt,0,16);Array.Copy(header,28,iv,0,16);keys=Keys(password,salt);Array.Copy(keys,enc,32);Array.Copy(keys,32,mac,0,32);
                    hash=new HMACSHA256(mac);hash.TransformBlock(header,0,header.Length,null,0);aes=Aes.Create();aes.Mode=CipherMode.CBC;aes.Padding=PaddingMode.PKCS7;aes.Key=enc;aes.IV=iv;decryptor=aes.CreateDecryptor();
                    CipherLength=remaining=file.Length-HeaderLength-TagLength;
                }catch{Dispose(true);throw;}
                finally{if(keys!=null)Array.Clear(keys,0,keys.Length);Array.Clear(enc,0,32);Array.Clear(mac,0,32);}
            }
            void Next()
            {
                int count=(int)Math.Min(cipher.Length,remaining);if(Fill(file,cipher,count)!=count)throw new EndOfStreamException("Truncated encrypted backup.");
                hash.TransformBlock(cipher,0,count,null,0);remaining-=count;start=0;
                if(remaining>0){available=decryptor.TransformBlock(cipher,0,count,plain,0);return;}
                hash.TransformFinalBlock(new byte[0],0,0);var expected=new byte[TagLength];
                if(Fill(file,expected,TagLength)!=TagLength||!Equal(hash.Hash,expected))throw new IOException("Incorrect password or damaged encrypted backup. Nothing was restored.");
                plain=decryptor.TransformFinalBlock(cipher,0,count);available=plain.Length;ended=true;
            }
            public override int Read(byte[] buffer,int offset,int count)
            {
                if(disposed)throw new ObjectDisposedException("DecryptingReader");if(count==0)return 0;while(available==0&&!ended)Next();
                int take=Math.Min(count,available);Buffer.BlockCopy(plain,start,buffer,offset,take);start+=take;available-=take;position+=take;return take;
            }
            protected override void Dispose(bool disposing){if(disposing&&!disposed){disposed=true;if(decryptor!=null)decryptor.Dispose();if(aes!=null)aes.Dispose();if(hash!=null)hash.Dispose();if(file!=null)file.Dispose();}base.Dispose(disposing);}
            public override void Flush(){}
            public override bool CanRead{get{return !disposed;}}public override bool CanSeek{get{return false;}}public override bool CanWrite{get{return false;}}public override long Length{get{throw new NotSupportedException();}}public override long Position{get{return position;}set{throw new NotSupportedException();}}public override void Write(byte[] b,int o,int c){throw new NotSupportedException();}public override long Seek(long o,SeekOrigin s){throw new NotSupportedException();}public override void SetLength(long l){throw new NotSupportedException();}
        }
        static long Pump(Stream input,Stream output,ProgressTracker progress)
        {
            var b=new byte[1048576];long total=0;int n;while(true){if(progress!=null)progress.CheckCancellation();n=input.Read(b,0,b.Length);if(n==0)return total;output.Write(b,0,n);total+=n;if(progress!=null)progress.Add(n);}
        }
        // Encrypts a finished archive (uncompressed ZIP backups). Compressed backups are encrypted while they are written.
        public static void Encrypt(string input,string output,string password,ProgressTracker progress)
        {
            if(progress!=null)progress.Stage("Deriving encryption key");
            string partial=output+"."+Guid.NewGuid().ToString("N")+".partial";
            try {
                long length;
                using(var source=File.OpenRead(input))using(var dest=new EncryptingWriter(partial,password)) {
                    length=source.Length;if(progress!=null)progress.Stage("Encrypting and authenticating backup",length);
                    if(Pump(source,dest,progress)!=length)throw new IOException("The archive changed while it was being encrypted.");dest.Finish();
                }
                if(progress!=null)progress.Stage("Verifying encrypted output",length);
                using(var check=new DecryptingReader(partial,password))if(Pump(check,Stream.Null,progress)!=length)throw new IOException("Encrypted output verification failed; no final archive published.");
                if(progress!=null)progress.CheckCancellation();File.Move(partial,output);
            } finally {if(File.Exists(partial))File.Delete(partial);}
        }
        public static DecryptedPackage Unlock(string input,ProgressTracker progress)
        {
            if(AskPassword==null)throw new IOException("This encrypted backup needs a password.");
            return Decrypt(input,AskPassword(false),progress);
        }
        public static DecryptedPackage Decrypt(string input,string password,ProgressTracker progress)
        {
            if(progress!=null)progress.Stage("Deriving decryption key");
            // One pass over the backup: it is checked and decrypted together into a private folder. The folder is handed
            // on only after the whole file matched its tag; a wrong password or a damaged byte deletes it.
            var lease=new DecryptedPackage();
            try {
                using(var source=new DecryptingReader(input,password)) {
                    if(progress!=null)progress.Stage("Checking and decrypting backup",source.CipherLength);
                    using(var dest=new FileStream(lease.Path,FileMode.CreateNew,FileAccess.Write,FileShare.None,1048576,FileOptions.SequentialScan))Pump(source,dest,progress);
                }return lease;
            } catch {lease.Dispose();throw;}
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
