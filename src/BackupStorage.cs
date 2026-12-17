using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;

namespace ProfileWizard
{
    // Each payload is compressed independently, preserving live delivery, resumability, and bounded restore space.
    public static class BackupStorage
    {
        public static CompressionLevel Compression = CompressionLevel.Optimal;
        public static string StoredPath(string original, Entry entry) { return original + (entry.Compressed ? ".gz" : ""); }
        public static Entry Transport(Entry entry, string original)
        {
            return new Entry { Path = StoredPath(original, entry), Length = entry.Compressed ? entry.StoredLength : entry.Length, Sha256 = entry.Compressed ? entry.StoredSha256 : entry.Sha256 };
        }
        static byte[] Buffer(long length) { return new byte[(int)Math.Min(1024 * 1024, Math.Max(4096, length))]; }
        static void Advance(Action<long> advanced, long units) { if (advanced != null) advanced(units); }
        static string Digest(HashAlgorithm hash) { return BitConverter.ToString(hash.Hash).Replace("-", "").ToLowerInvariant(); }
        public static Entry Capture(string source, string destination, string relative, bool compress, Action<long> advanced)
        {
            if (!compress) return Migration.CopyVerified(source, destination, relative, advanced);
            source = Migration.Fs(source); destination = Migration.Fs(destination + ".gz");
            Migration.EnsureNoLinks(source, source); Migration.EnsureNoLinks(destination, destination);
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            string temporary = Path.Combine(Path.GetDirectoryName(destination), ".pb-" + Guid.NewGuid().ToString("N") + ".partial");
            try
            {
                using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    long ticks = File.GetLastWriteTimeUtc(source).Ticks, length = input.Length;
                    string expected;
                    using (var hash = SHA256.Create())
                    using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        using (var gzip = new GZipStream(output, Compression, true))
                        {
                            byte[] buffer = Buffer(length); int read; long count = 0;
                            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                            {
                                hash.TransformBlock(buffer, 0, read, buffer, 0); gzip.Write(buffer, 0, read); count += read; Advance(advanced, read);
                            }
                            if (count == 0) Advance(advanced, 1);
                        }
                        // Framework GZipStream emits nothing for an untouched empty stream. Supply the standard empty member.
                        if (length == 0 && output.Length == 0)
                        {
                            byte[] emptyMember = { 31, 139, 8, 0, 0, 0, 0, 0, 0, 3, 3, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
                            output.Write(emptyMember, 0, emptyMember.Length);
                        }
                        hash.TransformFinalBlock(new byte[0], 0, 0); expected = Digest(hash); output.Flush(true);
                    }
                    var entry = new Entry { Path = relative, Length = length, Sha256 = expected, ModifiedUtcTicks = ticks, Compressed = true, StoredLength = new FileInfo(temporary).Length, StoredSha256 = Migration.Hash(temporary) };
                    VerifyPayload(temporary, entry, advanced);
                    if (File.GetLastWriteTimeUtc(source).Ticks != ticks) throw new IOException("Source changed while compressing: " + source);
                    Publish(temporary, destination); File.SetLastWriteTimeUtc(destination, new DateTime(ticks, DateTimeKind.Utc));
                    return entry;
                }
            }
            finally { RemoveTemporary(temporary); }
        }
        internal static void Publish(string temporary, string destination,string recovery=null)
        {
            if(recovery!=null){
                temporary=Migration.Fs(temporary);destination=Migration.Fs(destination);recovery=Migration.Fs(recovery);
                if(!String.Equals(Migration.VolumeRoot(destination),Migration.VolumeRoot(recovery),StringComparison.OrdinalIgnoreCase))throw new IOException("Recovery and destination must be on the same volume for replacement.");
                Migration.EnsureNoLinks(recovery,recovery);Directory.CreateDirectory(Path.GetDirectoryName(recovery));
                if(File.Exists(recovery)||Directory.Exists(recovery))throw new IOException("Recovery destination already exists; original recovery data was retained.");
                // The verified new file is published and the previous destination retained
                // by Windows replacement, without copying the previous payload first.
                File.Replace(temporary,destination,recovery);
            }
            else if (File.Exists(destination)) File.Replace(temporary, destination, null); else File.Move(temporary, destination);
        }
        static void RemoveTemporary(string path)
        {
            try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        static string ReadAndHash(Stream input, Stream output, Entry entry, Action<long> advanced)
        {
            using (var hash = SHA256.Create())
            {
                byte[] buffer = Buffer(entry.Length); int read; long count = 0;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    count = checked(count + read);
                    if (count > entry.Length) throw new IOException("Expanded payload exceeds its recorded length: " + entry.Path);
                    hash.TransformBlock(buffer, 0, read, buffer, 0);
                    if (output != null) output.Write(buffer, 0, read);
                    Advance(advanced, read);
                }
                if (count != entry.Length) throw new IOException("Expanded payload is truncated: " + entry.Path);
                if (count == 0) Advance(advanced, 1);
                hash.TransformFinalBlock(new byte[0], 0, 0); return Digest(hash);
            }
        }
        public static void VerifyPayload(string path, Entry entry, Action<long> advanced)
        {
            if (!entry.Compressed)
            {
                if (!File.Exists(path) || new FileInfo(path).Length != entry.Length || Migration.Hash(path, advanced) != entry.Sha256) throw new IOException("Missing or damaged file: " + entry.Path);
                return;
            }
            try
            {
            using (var file = new FileStream(Migration.Fs(path), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (file.Length != entry.StoredLength) throw new IOException("Compressed payload length mismatch: " + entry.Path);
                using (var gzip = new GZipStream(file, CompressionMode.Decompress))
                    if (ReadAndHash(gzip, null, entry, advanced) != entry.Sha256) throw new IOException("Compressed payload verification failed: " + entry.Path);
            }
            }
            catch (InvalidDataException ex) { throw new IOException("Damaged compressed payload: " + entry.Path, ex); }
        }
        public static Entry Restore(string source, string destination, Entry entry, Action<long> advanced,string recovery=null)
        {
            if (!entry.Compressed){var copied=Migration.CopyVerified(source,destination,entry.Path,advanced,entry,recovery);File.SetLastWriteTimeUtc(Migration.Fs(destination),new DateTime(entry.ModifiedUtcTicks,DateTimeKind.Utc));return copied;}
            source = Migration.Fs(source); destination = Migration.Fs(destination);
            Migration.EnsureNoLinks(source, source); Migration.EnsureNoLinks(destination, destination);
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            string temporary = Path.Combine(Path.GetDirectoryName(destination), ".pb-" + Guid.NewGuid().ToString("N") + ".partial");
            try
            {
                using (var file = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var gzip = new GZipStream(file, CompressionMode.Decompress))
                {
                    if (file.Length != entry.StoredLength) throw new IOException("Compressed payload length mismatch: " + entry.Path);
                    using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        if (ReadAndHash(gzip, output, entry, advanced) != entry.Sha256) throw new IOException("Expanded payload hash mismatch: " + entry.Path);
                        output.Flush(true);
                    }
                    if (Migration.Hash(temporary, advanced) != entry.Sha256) throw new IOException("Restored file verification failed: " + entry.Path);
                    Publish(temporary, destination,recovery); File.SetLastWriteTimeUtc(destination, new DateTime(entry.ModifiedUtcTicks, DateTimeKind.Utc));
                }
                return entry;
            }
            catch (InvalidDataException ex) { throw new IOException("Damaged compressed payload: " + entry.Path, ex); }
            finally { RemoveTemporary(temporary); }
        }
    }
}
