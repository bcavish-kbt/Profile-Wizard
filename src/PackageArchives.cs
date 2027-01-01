using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Threading;
using System.Threading.Tasks;

namespace ProfileWizard
{
    public sealed class PackageLease : IDisposable
    {
        public string Root { get; private set; }
        readonly string owned;
        readonly string token;
        readonly Action<string> log;
        string verifiedManifest;bool disposed;
        readonly HashSet<string> publishable=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal void MarkVerified(byte[] manifest){verifiedManifest=PackageArchives.Digest(manifest);}
        // Profile SIDs whose staged folder was created with destination profile permissions and
        // whose files received their recorded timestamps while being written.
        internal void MarkPublishable(string sid){publishable.Add(sid);}
        internal bool IsPublishable(string sid){return !disposed&&owned!=null&&publishable.Contains(sid);}
        internal bool MatchesVerified(string root){return !disposed&&owned!=null&&verifiedManifest!=null&&String.Equals(Path.GetFullPath(root),Path.GetFullPath(Root),StringComparison.OrdinalIgnoreCase)&&verifiedManifest==PackageArchives.Digest(File.ReadAllBytes(Migration.Inside(Root,"manifest.json")));}
        // Working folders are ".profilewizard-<guid>"; ".profilebridge-<guid>" ones from older versions are still recognized.
        internal const string StagingPrefix = ".profilewizard-", LegacyStagingPrefix = ".profilebridge-";
        internal static bool IsStagingName(string name){return name!=null&&(name.StartsWith(StagingPrefix,StringComparison.OrdinalIgnoreCase)||name.StartsWith(LegacyStagingPrefix,StringComparison.OrdinalIgnoreCase));}
        public PackageLease(string root) { Root = root; }
        // The app sets this: deleting a restore's working files (tens of thousands of program files, each delete scanned
        // by endpoint protection) took 4-6 minutes at the end of every restore. The checked, GUID-owned folder is renamed
        // so nothing else can reuse it, then deleted by a separate low-priority process that finishes even if the app closes.
        internal static bool BackgroundCleanup;
        internal static Func<string,bool> StartDelete=delegate(string folder){
            var start=new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"cmd.exe"),"/d /c rd /s /q \""+folder+"\""){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Environment.SystemDirectory};
            using(var process=System.Diagnostics.Process.Start(start)){try{process.PriorityClass=System.Diagnostics.ProcessPriorityClass.BelowNormal;}catch(Exception){}}return true;};
        // Deleted under its own name: renaming a just-unpacked tree of 235,000 files first blocked for many minutes under
        // endpoint protection, which processes every file below a renamed folder. The GUID name is never reused.
        static bool DeleteInBackground(string folder,Action<string> log)
        {
            bool started=false;try{started=StartDelete(folder);}catch(Exception ex){if(log!=null)log("Temporary work will be deleted now instead of in the background: "+ex.Message);}
            if(!started)return false;
            if(log!=null)log("Temporary work is being deleted in the background (a separate low-priority process; it finishes even if Profile Wizard closes): "+folder);
            return true;
        }
        public PackageLease(string parent, Action<string> log)
        {
            this.log = log; token = Guid.NewGuid().ToString("N");
            owned = Migration.Inside(parent, StagingPrefix + token);
            var acl=new System.Security.AccessControl.DirectorySecurity();acl.SetAccessRuleProtection(true,false);acl.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(System.Security.Principal.WindowsIdentity.GetCurrent().User,System.Security.AccessControl.FileSystemRights.FullControl,System.Security.AccessControl.InheritanceFlags.ContainerInherit|System.Security.AccessControl.InheritanceFlags.ObjectInherit,System.Security.AccessControl.PropagationFlags.None,System.Security.AccessControl.AccessControlType.Allow));
            // The Windows Installer service runs as SYSTEM: without this it cannot open an .msi unpacked here (exit 1619).
            acl.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.LocalSystemSid,null),System.Security.AccessControl.FileSystemRights.FullControl,System.Security.AccessControl.InheritanceFlags.ContainerInherit|System.Security.AccessControl.InheritanceFlags.ObjectInherit,System.Security.AccessControl.PropagationFlags.None,System.Security.AccessControl.AccessControlType.Allow));
            try{Directory.CreateDirectory(owned,acl);if(!Directory.GetAccessControl(owned).AreAccessRulesProtected && log!=null)log("WARNING: This staging filesystem did not retain private folder permissions. Use encrypted storage for sensitive backups.");}
            catch(NotSupportedException){Directory.CreateDirectory(owned);if(log!=null)log("WARNING: Private staging permissions are unsupported on this filesystem. Use encrypted storage for sensitive backups.");}
            File.WriteAllText(Migration.Inside(owned, "owner.id"), token);
            Root = Migration.Inside(owned, "package"); Directory.CreateDirectory(Root);
        }
        public void Dispose()
        {
            if(disposed)return;disposed=true;
            if (owned == null) return;
            try
            {
                string expected = StagingPrefix + token;
                if (Path.GetFileName(owned) != expected || File.ReadAllText(Migration.Inside(owned, "owner.id")) != token) throw new IOException("Working folder ownership changed.");
                Migration.EnsureNoLinks(owned, owned);
                if(log!=null)log("Cleaning owned temporary work only: "+owned+". Destination profiles and original recovery folders are not part of this cleanup.");
                // rd /s /q removes a link or junction itself and never deletes through it, so the background delete needs no
                // per-file link walk; that walk took over two minutes for one restore's 235,000 files under endpoint protection.
                if(BackgroundCleanup&&DeleteInBackground(owned,log))return;
                foreach (string path in Migration.Walk(owned, delegate { throw new IOException("Working folder contains a link; automatic cleanup stopped."); }))
                { /* Walk checks each actual child once and refuses links before descending. */ }
                Migration.EnsureNoLinks(owned,owned);
                if(File.ReadAllText(Migration.Inside(owned,"owner.id"))!=token)throw new IOException("Working folder ownership changed during cleanup.");
                // Only the exact GUID-owned container, with all descendants checked above, is removed.
                Directory.Delete(owned, true);
            }
            catch (Exception ex) { if (log != null) log("Working folder retained: " + owned + " — " + ex.Message); }
        }
    }
    public static class PackageArchives
    {
        internal static string Digest(byte[] bytes){using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-","");}
        static readonly byte[] CatalogMagic=Encoding.ASCII.GetBytes("PWIDX001");
        internal static void AppendCatalog(string archive,byte[] manifest)
        {
            byte[] frame=CatalogFrame(manifest);
            using(var output=new FileStream(Migration.Fs(archive),FileMode.Open,FileAccess.Write,FileShare.None)){output.Position=output.Length;output.Write(frame,0,frame.Length);output.Flush(true);}
            var saved=Catalog(archive);if(saved==null||!saved.SequenceEqual(manifest))throw new IOException("Backup contents index failed read-back verification.");
        }
        static byte[] CatalogFrame(byte[] manifest)
        {
            if(manifest.Length>256*1024*1024)throw new IOException("Backup contents index is too large.");
            using(var output=new MemoryStream(manifest.Length+56))using(var writer=new BinaryWriter(output)){
                writer.Write(0x184D2A50u);writer.Write(checked((uint)manifest.Length+48));writer.Write(manifest);
                using(var hash=SHA256.Create())writer.Write(hash.ComputeHash(manifest));writer.Write((long)manifest.Length);writer.Write(CatalogMagic);writer.Flush();return output.ToArray();
            }
        }
        // Passes a stream through while comparing its last bytes with the contents index that was written there.
        sealed class TailCheck:Stream
        {
            readonly Stream inner;readonly byte[] tail,expected;int held;
            internal TailCheck(Stream inner,byte[] expected){this.inner=inner;this.expected=expected;tail=new byte[expected.Length];}
            public override int Read(byte[] buffer,int offset,int count)
            {
                int read=inner.Read(buffer,offset,count);
                if(read>=tail.Length){Buffer.BlockCopy(buffer,offset+read-tail.Length,tail,0,tail.Length);held=tail.Length;}
                else if(read>0){int keep=Math.Min(held,tail.Length-read);Buffer.BlockCopy(tail,held-keep,tail,0,keep);Buffer.BlockCopy(buffer,offset,tail,keep,read);held=keep+read;}
                else if(count>0&&(held!=expected.Length||!tail.SequenceEqual(expected)))throw new IOException("Backup contents index failed read-back verification.");
                return read;
            }
            protected override void Dispose(bool disposing){if(disposing)inner.Dispose();base.Dispose(disposing);}
            public override bool CanRead{get{return true;}}public override bool CanSeek{get{return false;}}public override bool CanWrite{get{return false;}}public override long Length{get{throw new NotSupportedException();}}public override long Position{get{throw new NotSupportedException();}set{throw new NotSupportedException();}}public override void Flush(){}public override void Write(byte[] b,int o,int c){throw new NotSupportedException();}public override long Seek(long o,SeekOrigin s){throw new NotSupportedException();}public override void SetLength(long l){throw new NotSupportedException();}
        }
        internal static byte[] Catalog(string archive)
        {
            using(var source=File.OpenRead(Migration.Fs(archive)))using(var reader=new BinaryReader(source)){
                if(source.Length<56)return null;source.Position=source.Length-8;if(!reader.ReadBytes(8).SequenceEqual(CatalogMagic))return null;
                source.Position=source.Length-16;long size=reader.ReadInt64();if(size<0||size>256L*1024*1024||size>source.Length-56)throw new IOException("Invalid backup contents index length.");
                source.Position=source.Length-size-56;if(reader.ReadUInt32()!=0x184D2A50u||reader.ReadUInt32()!=size+48)throw new IOException("Invalid backup contents index frame.");
                byte[] manifest=reader.ReadBytes((int)size),expected=reader.ReadBytes(32);using(var hash=SHA256.Create())if(!hash.ComputeHash(manifest).SequenceEqual(expected))throw new IOException("Backup contents index is damaged.");return manifest;
            }
        }
        internal static byte[] ReadManifest(string input)
        {
            if(Directory.Exists(Migration.Fs(input))){string path=Migration.Inside(input,"manifest.json");if(new FileInfo(path).Length>256L*1024*1024)throw new IOException("Manifest is too large.");return File.ReadAllBytes(path);}
            using(var file=File.OpenRead(Migration.Fs(input)))using(var zip=new ZipArchive(file,ZipArchiveMode.Read))return ManifestBytes(zip);
        }
        internal sealed class Selection:IDisposable
        {
            internal readonly string Path;FileStream guard;DecryptedPackage unlocked,decoded;string prepared;byte[] preview;bool disposed;
            string verifiedIndex;   // digest of the manifest a full restore or check of this selection verified against the archive
            internal Selection(string input){Path=System.IO.Path.GetFullPath(input);if(!Directory.Exists(Migration.Fs(Path)))guard=new FileStream(Migration.Fs(Path),FileMode.Open,FileAccess.Read,FileShare.Read);}
            string Prepare(ProgressTracker progress){if(prepared==null){prepared=Path;if(PackageSecurity.IsEncrypted(Path)){unlocked=PackageSecurity.Unlock(Path,progress);prepared=unlocked.Path;}}return prepared;}
            string Zip(Action<string> log,ProgressTracker progress){string path=Prepare(progress),kind=NativeCodec.Kind(path);if(kind==null)return path;if(decoded==null)decoded=NativeCodec.Decode(path,kind,log,progress);return decoded.Path;}
            internal Package Read(Action<string> log,ProgressTracker progress)
            {
                if(disposed)throw new ObjectDisposedException("Selection");string path=Prepare(progress);preview=NativeCodec.Kind(path)==null?null:Catalog(path);
                bool cache=NativeCodec.Kind(path)!=null&&!PackageSecurity.IsEncrypted(Path);
                if(preview==null&&cache)preview=ArchiveContentsCache.Read(Path,log);
                if(preview==null){if(NativeCodec.Kind(path)!=null)log("Older backup: reading its contents once; decoded archive is retained for this restore selection.");preview=ReadManifest(Zip(log,progress));}
                var package=Migration.ParseManifest(Json(preview),Directory.Exists(Path)?Path:System.IO.Path.GetDirectoryName(Path));
                if(cache&&decoded!=null)ArchiveContentsCache.Store(Path,preview,log);return package;
            }
            internal PackageLease Open(Action<string> log,ProgressTracker progress)
            {
                if(disposed)throw new ObjectDisposedException("Selection");if(preview==null)Read(log,progress);string preparedPath=Prepare(progress),preparedKind=NativeCodec.Kind(preparedPath);
                if(preparedKind!=null&&decoded==null){var indexed=Catalog(preparedPath)??(PackageSecurity.IsEncrypted(Path)?null:ArchiveContentsCache.Read(Path,log));if(indexed!=null){if(Digest(indexed)!=Digest(preview))throw new IOException("Backup contents changed after selection.");var streamed=OpenStreaming(preparedPath,preparedKind,indexed,log,progress);if(unlocked!=null){unlocked.Dispose();unlocked=null;}prepared=null;if(guard!=null)verifiedIndex=Digest(preview);return streamed;}}
                string path=Zip(log,progress);
                if(Digest(ReadManifest(path))!=Digest(preview))throw new IOException("Backup contents changed after selection. Open the backup again before restoring.");
                if(decoded!=null)log("Restore archive path: retained decoded ZIP (first contents read of an older backup).");var lease=PackageArchives.Open(path,log,progress);
                if(decoded!=null){decoded.Dispose();decoded=null;}if(unlocked!=null){unlocked.Dispose();unlocked=null;}prepared=null;if(guard!=null)verifiedIndex=Digest(preview);
                return lease;
            }
            internal void ValidateContentsForPermissionRepair(Action<string> log,ProgressTracker progress)
            {
                if(disposed)throw new ObjectDisposedException("Selection");if(preview==null)Read(log,progress);
                // A restore from this selection already checked every payload and the archive's own manifest entry against this
                // index, and the read-only guard has kept the file from changing since; nothing more to read.
                if(guard!=null&&verifiedIndex!=null&&verifiedIndex==Digest(preview)){log("Permission repair contents were verified by this session's restore of the same backup; no payloads were read again.");return;}
                string preparedPath=Prepare(progress),preparedKind=NativeCodec.Kind(preparedPath);
                if(preparedKind!=null&&decoded==null){var indexed=Catalog(preparedPath);if(indexed!=null){if(Digest(indexed)!=Digest(preview))throw new IOException("Backup contents changed after selection.");
                    // The appended index is only a copy of the manifest. Confirm it matches the manifest stored inside the archive
                    // (and every payload digest) with a verification-only pass that writes nothing.
                    log("Permission repair: verifying the backup's contents index against the archive (read-only pass; nothing is unpacked)…");
                    try{StreamingPackages.Process(preparedPath,preparedKind,indexed,null,log,progress);}
                    catch(Exception ex){if(ex is OperationCanceledException)throw;throw new IOException("The backup's contents index does not match the archive. Reopen the backup before repairing permissions. ("+ex.Message+")",ex);}
                    if(unlocked!=null){unlocked.Dispose();unlocked=null;}prepared=null;if(guard!=null)verifiedIndex=Digest(preview);
                    log("Permission repair contents index agrees with the archive manifest; no profile payloads were unpacked or recopied.");return;}}
                string path=Zip(log,progress);
                if(Digest(ReadManifest(path))!=Digest(preview))throw new IOException("Backup contents changed after selection. Reopen the backup before repairing permissions.");
                if(decoded!=null){decoded.Dispose();decoded=null;}if(unlocked!=null){unlocked.Dispose();unlocked=null;}prepared=null;if(guard!=null)verifiedIndex=Digest(preview);
                log("Permission repair contents checked against the archive manifest; no payload files were unpacked or recopied.");
            }
            public void Dispose(){if(disposed)return;disposed=true;if(decoded!=null)decoded.Dispose();if(unlocked!=null)unlocked.Dispose();if(guard!=null)guard.Dispose();}
        }
        internal static int CaptureOpenLimit {get{return WorkerPolicy.Count;}}
        internal sealed class CapturePipeline
        {
            internal Func<IEnumerable<string>,IDisposable> Begin;
        }
        // Only source opens and the initial availability read run concurrently.
        // The caller consumes in inventory order and remains the sole ZIP writer.
        internal sealed class OpenAhead<T> : IDisposable where T:class,IDisposable
        {
            sealed class Pending {internal string Path;internal Task<T> Task;}
            readonly Queue<Pending> pending=new Queue<Pending>();
            readonly IEnumerator<string> paths;readonly Func<string,T> open;readonly int limit;bool disposed,ended;
            internal OpenAhead(IEnumerable<string> files,Func<string,T> factory,int concurrency)
            {
                if(concurrency==0)concurrency=WorkerPolicy.Count;
            if(concurrency<1||concurrency>WorkerPolicy.Maximum)throw new ArgumentOutOfRangeException("concurrency");
                paths=files.GetEnumerator();open=factory;limit=concurrency;
            }
            void Fill()
            {
                while(!ended&&pending.Count<limit){if(!paths.MoveNext()){ended=true;break;}string path=paths.Current;pending.Enqueue(new Pending {Path=path,Task=Task.Run(delegate{return open(path);})});}
            }
            internal bool Disposed {get{return disposed;}}
            internal T Take(string path)
            {
                if(disposed)throw new ObjectDisposedException("OpenAhead");Fill();
                if(pending.Count==0||!String.Equals(pending.Peek().Path,path,StringComparison.OrdinalIgnoreCase))throw new IOException("Source inventory changed during read-ahead.");
                return pending.Dequeue().Task.GetAwaiter().GetResult();
            }
            public void Dispose()
            {
                if(disposed)return;disposed=true;
                // Await every scheduled open before releasing its VSS snapshot, even
                // on cancellation or a failed output. Never leave unobserved tasks.
                while(pending.Count>0){try{var source=pending.Dequeue().Task.GetAwaiter().GetResult();if(source!=null)source.Dispose();}catch{}}
                paths.Dispose();
            }
        }
        internal sealed class CaptureSource:IDisposable
        {
            internal FileStream Input;internal long Length,Ticks;internal bool Recognized;
            internal long PathTime,OpenTime,InformationTime,ProbeTime;
            public void Dispose(){if(Input!=null){Input.Dispose();Input=null;}}
        }
        internal sealed class CaptureMetrics {internal long MetadataTicks,PayloadTicks,StoredCompressedFiles,PathTicks,OpenTicks,InformationTicks,ProbeTicks;}
        internal static bool AlreadyCompressed(Stream input)
        {
            long position=input.Position;byte[] header=new byte[8];int count=0;try{while(count<header.Length){int n=input.Read(header,count,header.Length-count);if(n==0)break;count+=n;}}finally{input.Position=position;}
            return (count>=4&&header[0]==0x50&&header[1]==0x4b&&((header[2]==3&&header[3]==4)||(header[2]==5&&header[3]==6)||(header[2]==7&&header[3]==8)))
                ||(count>=3&&header[0]==0x1f&&header[1]==0x8b&&header[2]==8)
                ||(count==8&&header.SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}))
                ||(count>=3&&header[0]==255&&header[1]==216&&header[2]==255)
                ||(count>=6&&header.Take(6).SequenceEqual(new byte[]{55,122,188,175,39,28}))
                ||(count>=7&&header.Take(7).SequenceEqual(new byte[]{82,97,114,33,26,7,0}));
        }
        public static string FileName(string computer, IEnumerable<Profile> profiles)
        {
            var selected = profiles.Where(p => !p.Special).ToList();
            var names = selected.OrderBy(p => p.Account != null && p.Account.StartsWith(computer + "\\", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
                .Select(p => SafeName(String.IsNullOrEmpty(p.Account) || p.Account == p.Sid ? Path.GetFileName(p.Path.TrimEnd('\\')) : p.Account.Split('\\').Last()).ToLowerInvariant());
            string name = SafeName(computer) + (selected.Count == 0 ? "-select-profiles" : "-" + String.Join("-", names));
            if (name.Length > 170)
            {
                using (var hash = SHA256.Create()) name = name.Substring(0, 150) + "-" + BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(name))).Replace("-", "").Substring(0, 12).ToLowerInvariant();
            }
            return name + ".zip";
        }
        static string SafeName(string name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            string result = new String((name ?? "profile").Select(c => invalid.Contains(c) || Char.IsWhiteSpace(c) ? '_' : c).ToArray()).Trim('.', ' ', '_');
            return String.IsNullOrEmpty(result) ? "profile" : result;
        }
        public static string Available(string folder, string name)
        {
            string stem = Path.GetFileNameWithoutExtension(name), extension = Path.GetExtension(name);
            for (int i = 1; ; i++)
            {
                string candidate = Migration.Inside(folder, i == 1 ? name : stem + " (" + i + ")" + extension);
                if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;
            }
        }
        static List<Entry> Payloads(Package package)
        {
            var entries = new List<Entry>();
            if (package.Extras != null) entries.AddRange(package.Extras);
            foreach (var record in package.Profiles)
                foreach (var file in record.Files) entries.Add(BackupStorage.Transport(file, "profiles\\" + record.Profile.Sid + "\\" + file.Path));
            if (package.Printers != null)
            {
                if (package.Printers.Path != "printers.printerExport") throw new IOException("Unexpected printer filename.");
                entries.Add(package.Printers);
            }
            return entries;
        }
        static byte[] ManifestBytes(ZipArchive zip)
        {
            var entry = zip.GetEntry("manifest.json");
            if (entry == null || entry.Length > 256L * 1024 * 1024) throw new IOException("ZIP must contain a package manifest at its root.");
            using (var source = entry.Open()) using (var memory = new MemoryStream())
            {
                byte[] buffer = new byte[65536]; int read;
                while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (memory.Length + read > entry.Length || memory.Length + read > 256L * 1024 * 1024) throw new IOException("ZIP manifest exceeds its declared size.");
                    memory.Write(buffer, 0, read);
                }
                if (memory.Length != entry.Length) throw new IOException("ZIP manifest is truncated.");
                return memory.ToArray();
            }
        }
        static string Json(byte[] bytes)
        {
            using (var memory = new MemoryStream(bytes)) using (var reader = new StreamReader(memory, Encoding.UTF8, true)) return reader.ReadToEnd();
        }
        public static Package Read(string input, ProgressTracker progress = null)
        {
            if(PackageSecurity.IsEncrypted(input)) using(var decrypted=PackageSecurity.Unlock(input,progress)) return Read(decrypted.Path,progress);
            string codec=NativeCodec.Kind(input);if(codec!=null){var catalog=Catalog(input);if(catalog!=null)return Migration.ParseManifest(Json(catalog),Path.GetDirectoryName(Path.GetFullPath(input)));using(var decoded=NativeCodec.Decode(input,codec,delegate{},progress))return Read(decoded.Path,progress);}
            if (Directory.Exists(Migration.Fs(input))) return Migration.Read(input);
            using (var file = new FileStream(Migration.Fs(input), FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Read)) return Migration.ParseManifest(Json(ManifestBytes(zip)), Path.GetDirectoryName(Path.GetFullPath(input)));
        }
        static string Copy(Stream input, Stream output, long length, Action<long> advanced)
        {
            using (var hash = SHA256.Create())
            {
                byte[] buffer = new byte[(int)Math.Min(1024 * 1024, Math.Max(4096, length))]; int read; long count = 0;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    count = checked(count + read); if (count > length) throw new IOException("ZIP entry exceeds its recorded size.");
                    hash.TransformBlock(buffer, 0, read, buffer, 0); if (output != null) output.Write(buffer, 0, read);
                    if (advanced != null) advanced(read);
                }
                if (count != length) throw new IOException("ZIP entry is truncated.");
                if (count == 0 && advanced != null) advanced(1);
                hash.TransformFinalBlock(new byte[0], 0, 0); return BitConverter.ToString(hash.Hash).Replace("-", "").ToLowerInvariant();
            }
        }
        internal static List<Entry> StreamPayloads(Package package,byte[] manifest){return Expected(package,manifest);}
        static List<Entry> Expected(Package package, byte[] manifest)
        {
            var expected = Payloads(package);
            using (var hash = SHA256.Create()) expected.Add(new Entry { Path = "manifest.json", Length = manifest.Length, Sha256 = BitConverter.ToString(hash.ComputeHash(manifest)).Replace("-", "").ToLowerInvariant() });
            return expected;
        }
        static byte[] ProcessZip(string input, string extractTo, Action<string> log, ProgressTracker progress)
        {
            using (var file = new FileStream(Migration.Fs(input), FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Read))
            {
                byte[] manifest = ManifestBytes(zip);
                string validationRoot = extractTo ?? Path.GetDirectoryName(Path.GetFullPath(input));
                var package = Migration.ParseManifest(Json(manifest), validationRoot);
                var expected = Expected(package, manifest);
                var files = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in zip.Entries)
                {
                    if (progress != null) progress.CheckCancellation();
                    string relative = item.FullName.Replace('/', '\\').TrimEnd('\\');
                    Migration.Inside(validationRoot, relative, false);
                    if (((item.ExternalAttributes >> 16) & 0xF000) == 0xA000) throw new IOException("ZIP links are not supported.");
                    if (item.FullName.EndsWith("/") || item.FullName.EndsWith("\\")) continue;
                    if (files.ContainsKey(relative)) throw new IOException("Duplicate ZIP entry: " + relative);
                    files.Add(relative, item);
                }
                if (files.Count != expected.Count) throw new IOException("ZIP contents do not match the package manifest.");
                if (progress != null) progress.Stage(extractTo == null ? "Verifying backup contents" : "Verifying and unpacking backup", expected.Sum(e => ProgressTracker.Weight(e.Length)));
                foreach(var entry in expected){ZipArchiveEntry stored;if(!files.TryGetValue(entry.Path,out stored)||stored.Length!=entry.Length)throw new IOException("Missing or mismatched ZIP entry: "+entry.Path);}
                using(var destinations=extractTo==null?null:new OpenAhead<FileStream>(expected.Select(e=>e.Path),delegate(string relative){if(progress!=null)progress.CheckCancellation();string target=Migration.Inside(extractTo,relative);Directory.CreateDirectory(Path.GetDirectoryName(target));return new FileStream(target,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,FileOptions.SequentialScan);},WorkerPolicy.Count))
                foreach (var entry in expected)
                {
                    if (progress != null) progress.CheckCancellation();
                    ZipArchiveEntry stored;
                    if (!files.TryGetValue(entry.Path, out stored) || stored.Length != entry.Length) throw new IOException("Missing or mismatched ZIP entry: " + entry.Path);
                    using (var source = stored.Open())
                    {
                        Stream destination = null;
                        try
                        {
                            if (extractTo != null)
                            {
                                destination=destinations.Take(entry.Path);
                            }
                            if (Copy(source, destination, entry.Length, progress == null ? (Action<long>)null : progress.Add) != entry.Sha256) throw new IOException("ZIP verification failed: " + entry.Path);
                        }
                        finally { if (destination != null) destination.Dispose(); }
                    }
                }
                log("ZIP package contents verified.");
                return manifest;
            }
        }
        public static void Verify(string input, Action<string> log, ProgressTracker progress = null)
        {
            if(PackageSecurity.IsEncrypted(input)) { using(var decrypted=PackageSecurity.Unlock(input,progress)) Verify(decrypted.Path,log,progress); return; }
            // With a contents index, verified straight from the stream (payload digests and the archive's own manifest entry);
            // older backups without one are decoded to a temporary ZIP as before.
            string codec=NativeCodec.Kind(input);if(codec!=null){byte[] indexed=Catalog(input);if(indexed!=null){log("Verifying straight from the "+codec+" stream (no temporary decoded ZIP).");StreamingPackages.Process(input,codec,indexed,null,log,progress);log("Verified: every file matches its SHA-256 and the archive's own manifest matches its contents index.");return;}using(var decoded=NativeCodec.Decode(input,codec,log,progress))Verify(decoded.Path,log,progress);return;}
            if (Directory.Exists(Migration.Fs(input))) Migration.Verify(input, Migration.Read(input), log, progress); else ProcessZip(input, null, log, progress);
        }
        internal static PackageLease OpenStreaming(string input,string kind,byte[] manifest,Action<string> log,ProgressTracker progress){string parent=Path.Combine(Path.GetTempPath(),"ProfileWizard-archives");Directory.CreateDirectory(Migration.Fs(parent));var lease=new PackageLease(parent,log);try{var package=Migration.ParseManifest(Json(manifest),lease.Root);long needed=checked(StreamPayloads(package,manifest).Sum(e=>e.Length)+268435456);string volume=Migration.VolumeRoot(lease.Root);if(volume.Length==3&&volume[1]==':'){var drive=new DriveInfo(volume);if(drive.IsReady&&drive.AvailableFreeSpace<needed)throw new IOException("Not enough temporary space for streamed unpacking. Need the payload size plus 256 MiB on "+drive.Name);}
            var publishable=new List<string>();foreach(var record in package.Profiles){if(record.Files.Count==0||record.Files.Any(f=>f.Compressed))continue;try{StagedProfiles.Create(Migration.Inside(lease.Root,"profiles\\"+record.Profile.Sid),StagedProfiles.ProfileAccess(record.Profile.Sid,log));publishable.Add(record.Profile.Sid);}catch(Exception ex){if(ex is OperationCanceledException)throw;log("Staging for "+record.Profile.Account+" uses standard per-file promotion: "+ex.Message);}}
            if(publishable.Count>0)log("Staged profile folders created with destination profile permissions: "+publishable.Count+". Unpacked files inherit their final access and recorded timestamps as they are written.");
            lease.MarkVerified(StreamingPackages.Process(input,kind,manifest,lease.Root,log,progress));foreach(string sid in publishable)lease.MarkPublishable(sid);return lease;}catch{lease.Dispose();throw;}}
        public static PackageLease Open(string input, Action<string> log, ProgressTracker progress = null)
        {
            if(PackageSecurity.IsEncrypted(input)) { using(var decrypted=PackageSecurity.Unlock(input,progress)) return Open(decrypted.Path,log,progress); }
            string codec=NativeCodec.Kind(input);if(codec!=null){byte[] manifest=Catalog(input);if(manifest!=null)return OpenStreaming(input,codec,manifest,log,progress);using(var decoded=NativeCodec.Decode(input,codec,log,progress))return Open(decoded.Path,log,progress);}
            if (Directory.Exists(Migration.Fs(input))) return new PackageLease(input);
            string parent = Path.Combine(Path.GetTempPath(), "ProfileWizard-archives"); Directory.CreateDirectory(Migration.Fs(parent));
            var lease = new PackageLease(parent, log);
            try { lease.MarkVerified(ProcessZip(input, lease.Root, log, progress)); return lease; }
            catch { lease.Dispose(); throw; }
        }
        public static void Pack(string folder, string output, Action<string> log, ProgressTracker progress = null)
        {
            var package = Migration.Read(folder);
            if (!package.Complete) throw new IOException("Only complete profile packages can be packed into a ZIP.");
            output = Migration.Fs(output); Migration.EnsureNoLinks(output, output);
            string sourceRoot = Migration.Fs(folder).TrimEnd('\\') + "\\";
            if (output.StartsWith(sourceRoot, StringComparison.OrdinalIgnoreCase)) throw new IOException("ZIP output must be outside the source package.");
            var entries = Expected(package, File.ReadAllBytes(Migration.Inside(folder, "manifest.json")));
            if (progress != null) progress.Stage("Packing " + Path.GetFileName(output), entries.Sum(e => ProgressTracker.Weight(e.Length)));
            string temporary = output + "." + Guid.NewGuid().ToString("N") + ".partial";
            try
            {
                using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    using (var zip = new ZipArchive(file, ZipArchiveMode.Create, true))
                        foreach (var entry in entries)
                        {
                            if (progress != null) progress.CheckCancellation();
                            var item = zip.CreateEntry(entry.Path.Replace('\\', '/'), CompressionLevel.NoCompression);
                            using (var source = new FileStream(Migration.Inside(folder, entry.Path), FileMode.Open, FileAccess.Read, FileShare.Read))
                            using (var target = item.Open())
                                if (Copy(source, target, entry.Length, progress == null ? (Action<long>)null : progress.Add) != entry.Sha256) throw new IOException("Package changed while packing: " + entry.Path);
                        }
                    file.Flush(true);
                }
                ProcessZip(temporary, null, log, progress);
                if (progress != null) progress.CheckCancellation();
                File.Move(temporary, output); log("Backup ready: " + output);
            }
            finally { try { File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }
        // The ZIP is the capture destination. No profile-sized staging copy is written first.
        [StructLayout(LayoutKind.Sequential)]
        internal struct SourceInformation
        {
            internal uint Attributes,CreatedLow,CreatedHigh,AccessLow,AccessHigh,WrittenLow,WrittenHigh,Volume,SizeHigh,SizeLow,Links,IndexHigh,IndexLow;
            internal long Length {get{return checked((long)(((ulong)SizeHigh<<32)|SizeLow));}}
            internal long ModifiedTicks {get{return DateTime.FromFileTimeUtc((long)(((ulong)WrittenHigh<<32)|WrittenLow)).Ticks;}}
        }
        [DllImport("kernel32.dll",SetLastError=true)]
        [return:MarshalAs(UnmanagedType.Bool)]
        static extern bool GetFileInformationByHandle(SafeFileHandle handle,out SourceInformation information);
        internal static SourceInformation SourceMetadata(FileStream source)
        {
            SourceInformation information;
            if(!GetFileInformationByHandle(source.SafeFileHandle,out information)){int code=Marshal.GetLastWin32Error();throw new IOException("Cannot read open source file metadata: "+new System.ComponentModel.Win32Exception(code).Message,unchecked((int)0x80070000)|code);}
            return information;
        }
        internal static CaptureSource PrepareSource(string source,int readBufferSize,Action<string> validateSource)
        {
            source=Migration.Fs(source);var prepared=new CaptureSource();
            try{
                CloudCapture.BeforeEntry(delegate{
                    long stamp=Stopwatch.GetTimestamp();if(validateSource==null){CloudCapture.Check(File.GetAttributes(source),source);Migration.EnsureNoLinks(source,source);}else validateSource(source);prepared.PathTime=Stopwatch.GetTimestamp()-stamp;stamp=Stopwatch.GetTimestamp();
                    prepared.Input=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read,readBufferSize,FileOptions.SequentialScan);prepared.OpenTime=Stopwatch.GetTimestamp()-stamp;stamp=Stopwatch.GetTimestamp();
                    var information=SourceMetadata(prepared.Input);prepared.Length=information.Length;prepared.Ticks=information.ModifiedTicks;prepared.InformationTime=Stopwatch.GetTimestamp()-stamp;stamp=Stopwatch.GetTimestamp();
                    // Probe every source before opening an archive entry. This catches
                    // providers that report availability but fail on the first read.
                    prepared.Recognized=AlreadyCompressed(prepared.Input);prepared.ProbeTime=Stopwatch.GetTimestamp()-stamp;return true;
                });
                return prepared;
            }catch(Exception ex){prepared.Dispose();try{ex.Data[ArchiveCaptureException.BeforeEntryKey]=true;}catch(Exception){}throw;}
        }
        internal static Entry StreamCaptureFile(ZipArchive zip,string source,string stored,string relative,bool compress,Action<long> advanced,int readBufferSize=4096,Action<string> validateSource=null,CaptureMetrics metrics=null,CaptureSource prepared=null)
        {
            bool entryStarted=false;
            using(var opened=prepared??PrepareSource(source,readBufferSize,validateSource))try{
                var input=opened.Input;long length=opened.Length,ticks=opened.Ticks;
                bool store=compress&&BackupStorage.Compression==CompressionLevel.Fastest&&opened.Recognized;
                if(store&&metrics!=null)metrics.StoredCompressedFiles++;
                if(metrics!=null){metrics.PathTicks+=opened.PathTime;metrics.OpenTicks+=opened.OpenTime;metrics.InformationTicks+=opened.InformationTime;metrics.ProbeTicks+=opened.ProbeTime;metrics.MetadataTicks+=opened.PathTime+opened.OpenTime+opened.InformationTime+opened.ProbeTime;}long payloadStart=Stopwatch.GetTimestamp();
                entryStarted=true;var item=zip.CreateEntry(stored.Replace('\\','/'),compress&&!store?BackupStorage.Compression:CompressionLevel.NoCompression);
                string digest;using(var target=item.Open())digest=Copy(input,target,length,advanced);
                if(metrics!=null)metrics.PayloadTicks+=Stopwatch.GetTimestamp()-payloadStart;long metadataStart=Stopwatch.GetTimestamp();
                long informationStart=Stopwatch.GetTimestamp();var finalInformation=SourceMetadata(input);if(metrics!=null)metrics.InformationTicks+=Stopwatch.GetTimestamp()-informationStart;
                if(finalInformation.Length!=length||finalInformation.ModifiedTicks!=ticks)throw new IOException("Source changed during capture: "+relative);
                if(metrics!=null)metrics.MetadataTicks+=Stopwatch.GetTimestamp()-metadataStart;
                // Compressed describes an inner gzip payload, not the ZIP's own compression.
                return new Entry {Path=relative,Length=length,Sha256=digest,ModifiedUtcTicks=ticks,Compressed=false};
            }catch(CloudUnavailableException ex){if(entryStarted)throw new IOException("Cloud content became unavailable after an archive entry started; this archive cannot continue.",ex);throw;}
        }
        internal static Package StreamCapture(string workingRoot,string archive,bool compress,Action<string> log,ProgressTracker progress,Func<Func<string,string,string,bool,Action<long>,Entry>,Package> capture,string codec=null,Func<string,FileAttributes> sourceAttributes=null,CapturePipeline pipeline=null,string password=null)
        {
            codec=codec??NativeCodec.Selected;bool native=compress&&codec!="zip";byte[] index=null;if(password!=null&&!native)throw new ArgumentException("Only a compressed backup can be encrypted while it is written.","password");
            Package package;var metrics=new CaptureMetrics();var validate=Migration.CapturePathValidator(sourceAttributes);
            OpenAhead<CaptureSource> ahead=null;
            using(var validators=new ThreadLocal<Action<string>>(delegate{return Migration.CapturePathValidator(sourceAttributes);}))
            {
            Stream file=native?(Stream)new CodecWriter(archive,codec,progress,false,password):new FileStream(Migration.Fs(archive),FileMode.CreateNew,FileAccess.Write,FileShare.None,1024*1024,FileOptions.SequentialScan);
            bool archiveFinished=false;
            try{
            if(pipeline!=null){pipeline.Begin=delegate(IEnumerable<string> paths){if(ahead!=null)ahead.Dispose();ahead=new OpenAhead<CaptureSource>(paths,delegate(string path){if(progress!=null)progress.CheckCancellation();var source=PrepareSource(path,4096,validators.Value);try{if(progress!=null)progress.CheckCancellation();return source;}catch{source.Dispose();throw;}},CaptureOpenLimit);return ahead;};log("Source pipeline: up to "+CaptureOpenLimit+" concurrent file opens; ordered archive writes; bounded open handles and read buffers.");}
                var zip=new ZipArchive(file,ZipArchiveMode.Create,true);bool entriesFinished=false;
                try{
                    package=capture(delegate(string source,string stored,string relative,bool ignored,Action<long> advanced){try{return StreamCaptureFile(zip,source,stored,relative,compress&&!native,advanced,4096,validate,metrics,ahead==null||ahead.Disposed?null:ahead.Take(source));}catch(OperationCanceledException){throw;}catch(CloudUnavailableException){throw;}catch(Exception ex){throw new ArchiveCaptureException("Streaming backup stopped at "+relative+". The archive cannot continue: "+FailureReason(ex),ex);}});
                    if(!package.Complete)throw new IOException(Migration.CaptureFailureSummary(package));
                    if(package.Printers!=null)StreamCaptureFile(zip,Migration.Inside(workingRoot,package.Printers.Path),package.Printers.Path,package.Printers.Path,false,progress==null?(Action<long>)null:progress.Add);
                    string manifest=Migration.Inside(workingRoot,"manifest.json");StreamCaptureFile(zip,manifest,"manifest.json","manifest.json",false,progress==null?(Action<long>)null:progress.Add);
                    entriesFinished=true;
                }
                finally{if(entriesFinished)zip.Dispose();else try{zip.Dispose();}catch(Exception cleanup){log("Archive cleanup also failed: "+cleanup.GetBaseException().Message);}}
                if(native){if(password!=null)index=CatalogFrame(ReadManifest(workingRoot));((CodecWriter)file).Finish(index);}else ((FileStream)file).Flush(true);
                archiveFinished=true;
            }
            finally{if(ahead!=null)ahead.Dispose();if(pipeline!=null)pipeline.Begin=null;if(archiveFinished)file.Dispose();else try{file.Dispose();}catch(Exception cleanup){log("Archive output cleanup also failed: "+cleanup.GetBaseException().Message);}}
            }
            log("Capture timing: path checks/open/metadata "+TimeSpan.FromSeconds((double)metrics.MetadataTicks/Stopwatch.Frequency)+"; read/hash/compress/write "+TimeSpan.FromSeconds((double)metrics.PayloadTicks/Stopwatch.Frequency)+". Already-compressed files stored without recompression: "+metrics.StoredCompressedFiles+". Archive verification follows.");
            log("Metadata detail: path validation "+TimeSpan.FromSeconds((double)metrics.PathTicks/Stopwatch.Frequency)+"; file open "+TimeSpan.FromSeconds((double)metrics.OpenTicks/Stopwatch.Frequency)+"; handle information "+TimeSpan.FromSeconds((double)metrics.InformationTicks/Stopwatch.Frequency)+"; initial read "+TimeSpan.FromSeconds((double)metrics.ProbeTicks/Stopwatch.Frequency)+".");
            if(pipeline!=null)log("Metadata timings above sum individual files across concurrent workers and can exceed elapsed wall time. Use phase elapsed time to compare runs.");
            // Read back the completed archive before it receives its final public filename.
            if(progress!=null)progress.AdvancePhase("Verify backup");
            // Native archives are verified straight from the decoder, as a restore reads them: every payload's SHA-256 and the
            // archive's own manifest entry against the manifest. Decoding to a temporary ZIP first wrote the whole backup to
            // %TEMP% and read it back (four and a half minutes for 38 GB).
            if(password!=null){
                // Read back as a restore would open it: with the password, through the decoder, to the last byte.
                log("Verifying the encrypted archive straight from the "+codec+" stream (no unencrypted archive was written).");
                StreamingPackages.Process(archive,codec,ReadManifest(workingRoot),null,log,progress,delegate{return new TailCheck(new PackageSecurity.DecryptingReader(archive,password),index);});
                log("Password, encryption and contents index verified; profile data is verified again during restore.");
            }else if(native){byte[] manifest=ReadManifest(workingRoot);log("Verifying the archive straight from the "+codec+" stream (no temporary decoded ZIP).");StreamingPackages.Process(archive,codec,manifest,null,log,progress);AppendCatalog(archive,manifest);log("Quick contents index saved; profile data is verified again during restore.");}else ProcessZip(archive,null,log,progress);if(progress!=null)progress.CheckCancellation();return package;
        }
        internal static string FailureReason(Exception error){string detail=error.Message,cause=error.GetBaseException().Message;return detail==cause||detail.Contains(cause)?detail:detail+" Cause: "+cause;}
        // The unfinished archive a failed backup left behind; Retry deletes it first so its space is free again.
        internal static volatile string LastUnfinished;
        internal static void DeleteUnfinished(string path,Action<string> log)
        {
            if(String.IsNullOrEmpty(path)||!path.EndsWith(".partial",StringComparison.OrdinalIgnoreCase))return;
            try{if(File.Exists(Migration.Fs(path))){long size=new FileInfo(Migration.Fs(path)).Length;File.Delete(Migration.Fs(path));log("RETRY: deleted the unfinished archive from the failed attempt ("+TransferFeatures.Format(size)+" freed): "+path);}}
            catch(Exception ex){log("WARNING: RETRY: could not delete the unfinished archive "+path+": "+ex.Message);}
        }
        public static string Capture(List<Profile> profiles, string parent, string remote, bool printers, bool compress, Action<string> log, ProgressTracker progress, Dictionary<string, List<string>> folders = null, string password = null, string exclusions = null)
        {
            LastUnfinished=null;
            string selectedEngine=NativeCodec.Selected;
            // Compressed backups are encrypted as they are written. Only an uncompressed ZIP is encrypted in a second step.
            bool sealedStream=password!=null&&compress&&selectedEngine!="zip",encryptAfter=password!=null&&!sealedStream;
            if(progress!=null)progress.PlanBackup(encryptAfter,!String.IsNullOrWhiteSpace(remote),MachineItems.Enabled&&folders==null&&String.IsNullOrWhiteSpace(exclusions));
            MachineItems.WifiKeys=!String.IsNullOrEmpty(password);
            log("Backup compression: "+(compress?selectedEngine.ToUpperInvariant():"uncompressed ZIP"));
            TransferFeatures.Preflight(profiles,parent,folders,log,progress,exclusions,false); parent = Path.GetFullPath(parent); Directory.CreateDirectory(Migration.Fs(parent));
            if(!String.IsNullOrWhiteSpace(remote))try{TransferFeatures.Probe(remote);}catch(Exception ex){log("WARNING: Receiving share is unavailable. Local capture will continue; delivery can be retried: "+ex.Message);}
            string name = FileName(Environment.MachineName, profiles);
            if(!String.IsNullOrWhiteSpace(exclusions))name=Path.GetFileNameWithoutExtension(name)+"-partial.zip";
            if (folders != null) name = Path.GetFileNameWithoutExtension(name) + "-folders.zip";
            if(compress&&selectedEngine!="zip")name=Path.ChangeExtension(name,NativeCodec.Extension(selectedEngine));
            if(password!=null)name=Path.GetFileNameWithoutExtension(name)+".pwbackup";
            string output = Available(parent, name);
            var working = new PackageLease(parent, log);
            // An archive still waiting to be encrypted stays inside private staging. The others inherit
            // the destination folder's access rules, just as the previous packer did.
            string streaming=!encryptAfter?output+"."+Guid.NewGuid().ToString("N")+".partial":Path.Combine(Path.GetDirectoryName(working.Root),"capture.zip.partial");
            try
            {
                log("Backup filename: " + Path.GetFileName(output));
                log("Streaming profile files directly into "+(sealedStream?"an encrypted, compressed":compress?"a compressed":"an uncompressed")+" ZIP; final archive read-back verification follows.");
                // Phases 2 (installed programs) and 3 (profiles and printers) start inside the capture, as each begins.
                var pipeline=new CapturePipeline();
                StreamCapture(working.Root,streaming,compress,log,progress,delegate(Func<string,string,string,bool,Action<long>,Entry> sink){return Migration.Capture(profiles,working.Root,null,printers,log,progress,compress,folders,exclusions,sink,pipeline.Begin,bytes=>TransferFeatures.CheckSpace(parent,bytes,encryptAfter,log));},selectedEngine,null,pipeline,sealedStream?password:null);
                if(!encryptAfter){File.Move(Migration.Fs(streaming),Migration.Fs(output));log("Backup ready: "+output);}else{if(progress!=null)progress.AdvancePhase("Encrypt backup");try{PackageSecurity.Encrypt(streaming,output,password,progress);}finally{if(File.Exists(streaming))File.Delete(streaming);}}
                if(progress!=null){progress.AdvancePhase("Clean temporary work");progress.Stage("Cleaning temporary backup work");}
                working.Dispose();
                if(!String.IsNullOrWhiteSpace(remote))try{if(progress!=null)progress.AdvancePhase("Deliver backup");TransferFeatures.Deliver(output,remote,log,progress);}catch(OperationCanceledException){throw;}catch(Exception ex){log("WARNING: Network delivery incomplete; local backup is ready. Use Send existing backup to resume. "+ex.Message);}
                return output;
            }
            catch { if(Directory.Exists(working.Root)){try{var failed=Migration.Read(working.Root);failed.Complete=false;failed.Issues.Add("Streaming archive did not finish; recapture is required. See the session log for retained partial archive paths.");Migration.Save(working.Root,failed);}catch{}log("Unfinished work retained for inspection: " + working.Root);}if(File.Exists(streaming)){LastUnfinished=streaming;log("Unfinished streaming archive retained (not restorable): "+streaming);}if(File.Exists(output))log("Local backup ready and retained: "+output); throw; }
        }
        public static void Send(string input, string share, Action<string> log, ProgressTracker progress)
        {
            if (Directory.Exists(Migration.Fs(input))) { Migration.Send(input, share, log, progress); return; }
            if (!share.StartsWith("\\\\")) throw new IOException("Enter a receiving UNC share, for example \\\\NEW-PC\\Migration.");
            Verify(input, log, progress); TransferFeatures.Deliver(input,share,log,progress);
        }
    }
}
