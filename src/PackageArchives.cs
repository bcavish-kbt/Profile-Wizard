using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace ProfileBridge
{
    public sealed class PackageLease : IDisposable
    {
        public string Root { get; private set; }
        readonly string owned;
        readonly string token;
        readonly Action<string> log;
        public PackageLease(string root) { Root = root; }
        public PackageLease(string parent, Action<string> log)
        {
            this.log = log; token = Guid.NewGuid().ToString("N");
            owned = Migration.Inside(parent, ".profilebridge-" + token);
            Directory.CreateDirectory(owned); File.WriteAllText(Migration.Inside(owned, "owner.id"), token);
            Root = Migration.Inside(owned, "package"); Directory.CreateDirectory(Root);
        }
        public void Dispose()
        {
            if (owned == null) return;
            try
            {
                string expected = ".profilebridge-" + token;
                if (Path.GetFileName(owned) != expected || File.ReadAllText(Migration.Inside(owned, "owner.id")) != token) throw new IOException("Working folder ownership changed.");
                Migration.EnsureNoLinks(owned, owned);
                foreach (string path in Migration.Walk(owned, delegate { throw new IOException("Working folder contains a link; automatic cleanup stopped."); }))
                    Migration.Inside(owned, path.Substring(owned.TrimEnd('\\').Length + 1));
                // Only the exact GUID-owned container, with all descendants checked above, is removed.
                Directory.Delete(owned, true);
            }
            catch (Exception ex) { if (log != null) log("Working folder retained: " + owned + " — " + ex.Message); }
        }
    }
    public static class PackageArchives
    {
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
        public static Package Read(string input)
        {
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
        static List<Entry> Expected(Package package, byte[] manifest)
        {
            var expected = Payloads(package);
            using (var hash = SHA256.Create()) expected.Add(new Entry { Path = "manifest.json", Length = manifest.Length, Sha256 = BitConverter.ToString(hash.ComputeHash(manifest)).Replace("-", "").ToLowerInvariant() });
            return expected;
        }
        static void ProcessZip(string input, string extractTo, Action<string> log, ProgressTracker progress)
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
                if (progress != null) progress.Stage(extractTo == null ? "Verifying ZIP package" : "Opening ZIP package", expected.Sum(e => ProgressTracker.Weight(e.Length)));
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
                                string target = Migration.Inside(extractTo, entry.Path); Directory.CreateDirectory(Path.GetDirectoryName(target));
                                destination = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                            }
                            if (Copy(source, destination, entry.Length, progress == null ? (Action<long>)null : progress.Add) != entry.Sha256) throw new IOException("ZIP verification failed: " + entry.Path);
                        }
                        finally { if (destination != null) destination.Dispose(); }
                    }
                }
                log("ZIP package contents verified.");
            }
        }
        public static void Verify(string input, Action<string> log, ProgressTracker progress = null)
        {
            if (Directory.Exists(Migration.Fs(input))) Migration.Verify(input, Migration.Read(input), log, progress); else ProcessZip(input, null, log, progress);
        }
        public static PackageLease Open(string input, Action<string> log, ProgressTracker progress = null)
        {
            if (Directory.Exists(Migration.Fs(input))) return new PackageLease(input);
            string parent = Path.Combine(Path.GetTempPath(), "ProfileBridge-archives"); Directory.CreateDirectory(Migration.Fs(parent));
            var lease = new PackageLease(parent, log);
            try { ProcessZip(input, lease.Root, log, progress); return lease; }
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
        public static string Capture(List<Profile> profiles, string parent, string remote, bool printers, bool compress, Action<string> log, ProgressTracker progress, Dictionary<string, List<string>> folders = null)
        {
            parent = Path.GetFullPath(parent); Directory.CreateDirectory(Migration.Fs(parent));
            string name = FileName(Environment.MachineName, profiles);
            if (folders != null) name = Path.GetFileNameWithoutExtension(name) + "-folders.zip";
            string output = Available(parent, name);
            var working = new PackageLease(parent, log);
            try
            {
                log("Backup filename: " + Path.GetFileName(output));
                var package = Migration.Capture(profiles, working.Root, remote, printers, log, progress, compress, folders);
                if (!package.Complete) throw new IOException(Migration.CaptureFailureSummary(package));
                Pack(working.Root, output, log, progress); working.Dispose(); return output;
            }
            catch { log("Unfinished work retained for inspection: " + working.Root); throw; }
        }
        public static void Send(string input, string share, Action<string> log, ProgressTracker progress)
        {
            if (Directory.Exists(Migration.Fs(input))) { Migration.Send(input, share, log, progress); return; }
            if (!share.StartsWith("\\\\")) throw new IOException("Enter a receiving UNC share, for example \\\\NEW-PC\\Migration.");
            var package = Read(input); if (!package.Complete) throw new IOException("Cannot send an incomplete package.");
            Verify(input, log, progress);
            string target = Available(share, Path.GetFileName(input));
            if (progress != null) progress.Stage("Sending ZIP backup", checked(new FileInfo(Migration.Fs(input)).Length * 2));
            Migration.CopyVerified(input, target, Path.GetFileName(input), progress == null ? (Action<long>)null : progress.Add);
            log("ZIP delivered: " + target);
        }
    }
}
