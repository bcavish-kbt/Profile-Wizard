using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Web.Script.Serialization;

namespace ProfileBridge
{
    public sealed class Profile
    {
        public string Sid { get; set; }
        public string Account { get; set; }
        public string Path { get; set; }
        public bool Loaded { get; set; }
        public bool Special { get; set; }
        public override string ToString() { return Account + "  |  " + Path + (Loaded ? "  [IN USE]" : "") + (Special ? "  [SYSTEM]" : ""); }
    }
    public sealed class Entry
    {
        public string Path { get; set; }
        public long Length { get; set; }
        public string Sha256 { get; set; }
        public long ModifiedUtcTicks { get; set; }
        public bool Compressed { get; set; }
        public long StoredLength { get; set; }
        public string StoredSha256 { get; set; }
    }
    public sealed class ProfileRecord
    {
        public Profile Profile { get; set; }
        public List<Entry> Files { get; set; }
        public string CaptureMethod { get; set; }
        public string SnapshotId { get; set; }
        public string SnapshotUtc { get; set; }
    }
    public sealed class Package
    {
        public bool FoldersOnly { get; set; }
        public int Version { get; set; }
        public string Id { get; set; }
        public string Computer { get; set; }
        public string CreatedUtc { get; set; }
        public bool Complete { get; set; }
        public List<ProfileRecord> Profiles { get; set; }
        public Entry Printers { get; set; }
        public List<string> Issues { get; set; }
        public List<string> Exclusions { get; set; }
        public List<string> Warnings { get; set; }
    }
    public static class Migration
    {
        public static string Fs(string path)
        {
            string full = System.IO.Path.GetFullPath(path);
            if (full.StartsWith("\\\\?\\", StringComparison.Ordinal)) return full;
            return full.StartsWith("\\\\", StringComparison.Ordinal) ? "\\\\?\\UNC\\" + full.Substring(2) : "\\\\?\\" + full;
        }
        static string ToolPath(string path)
        {
            if (path.StartsWith("\\\\?\\UNC\\", StringComparison.OrdinalIgnoreCase)) return "\\\\" + path.Substring(8);
            return path.StartsWith("\\\\?\\", StringComparison.Ordinal) ? path.Substring(4) : path;
        }
        public static List<Profile> Profiles()
        {
            var result = new List<Profile>();
            using (var query = new ManagementObjectSearcher("SELECT SID,LocalPath,Loaded,Special FROM Win32_UserProfile"))
            using (var rows = query.Get())
                foreach (ManagementObject row in rows)
                using (row)
                {
                    string sid = Convert.ToString(row["SID"]), account = sid;
                    try { account = new SecurityIdentifier(sid).Translate(typeof(NTAccount)).Value; } catch (IdentityNotMappedException) { }
                    result.Add(new Profile { Sid = sid, Account = account, Path = Convert.ToString(row["LocalPath"]), Loaded = Convert.ToBoolean(row["Loaded"]), Special = Convert.ToBoolean(row["Special"]) });
                }
            return result.OrderBy(p => p.Special).ThenBy(p => p.Account).ToList();
        }
        public static bool ExcludedProfile(Profile profile, string rules)
        {
            if (profile == null) return true;
            string account = profile.Account ?? "";
            string user = account.Substring(account.LastIndexOf('\\') + 1);
            string folder = System.IO.Path.GetFileName((profile.Path ?? "").TrimEnd('\\'));
            if ((rules ?? "").Length > 4000) throw new IOException("Exclusion rules are too long.");
            foreach (string item in (rules ?? "").Split(new char[] { ';', ',', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string pattern = item.Trim(); if (pattern.Length == 0) continue;
                string expression = "^" + System.Text.RegularExpressions.Regex.Escape(pattern).Replace(@"\*", ".*").Replace(@"\?", ".") + "$";
                var regex = new System.Text.RegularExpressions.Regex(expression, System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
                if (regex.IsMatch(account) || regex.IsMatch(user) || regex.IsMatch(folder)) return true;
            }
            return false;
        }
        public static int DeleteLocalProfiles(List<Profile> profiles, Action<string> log, ProgressTracker progress = null, string exclusionRules = "tech*;admin*;administrator")
        {
            int removed = 0;
            foreach (var profile in profiles)
            {
                if (progress != null) progress.CheckCancellation();
                if (profile == null || profile.Special || profile.Loaded || String.IsNullOrEmpty(profile.Sid) || !System.Text.RegularExpressions.Regex.IsMatch(profile.Sid, @"^S-1-[0-9-]+$"))
                    throw new IOException("Refusing to delete a system, active, or invalid profile.");
                if (ExcludedProfile(profile, exclusionRules)) throw new IOException("Protected by an exclusion rule: " + profile.Account);
                using (var query = new ManagementObjectSearcher("SELECT * FROM Win32_UserProfile WHERE SID='" + profile.Sid + "'"))
                using (var rows = query.Get())
                {
                    bool found = false;
                    foreach (ManagementObject row in rows) using (row)
                    {
                        found = true;
                        if (Convert.ToBoolean(row["Special"]) || Convert.ToBoolean(row["Loaded"])) throw new IOException("Profile became active or protected; skipped: " + profile.Account);
                        string currentAccount = profile.Sid;
                        try { currentAccount = new SecurityIdentifier(profile.Sid).Translate(typeof(NTAccount)).Value; } catch (IdentityNotMappedException) { }
                        if (ExcludedProfile(new Profile { Account = currentAccount, Path = Convert.ToString(row["LocalPath"]) }, exclusionRules)) throw new IOException("Profile now matches an exclusion rule: " + currentAccount);
                        row.Delete(); removed++; log("Deleted local cached profile: " + profile.Account);
                    }
                    if (!found) log("Profile no longer exists; skipped: " + profile.Account);
                }
            }
            return removed;
        }
        public static string Inside(string root, string relative, bool inspectLinks = true)
        {
            if (String.IsNullOrWhiteSpace(relative) || System.IO.Path.IsPathRooted(relative) || relative.IndexOf(':') >= 0)
                throw new IOException("Invalid package path: " + relative);
            foreach (string component in relative.Split(new char[] { '\\', '/' }))
                if (component == "." || component == ".." || component.EndsWith(".", StringComparison.Ordinal) || component.EndsWith(" ", StringComparison.Ordinal))
                    throw new IOException("Ambiguous or traversing package path: " + relative);
            string fullRoot = System.IO.Path.GetFullPath(root).TrimEnd('\\', '/') + System.IO.Path.DirectorySeparatorChar;
            string full = System.IO.Path.GetFullPath(System.IO.Path.Combine(fullRoot, relative));
            if (!full.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase)) throw new IOException("Path escapes package: " + relative);
            if (inspectLinks) EnsureNoLinks(fullRoot.TrimEnd('\\'), Fs(full));
            return Fs(full);
        }
        public static void EnsureNoLinks(string root, string path)
        {
            CheckPathAncestors(Fs(path), File.GetAttributes);
        }
        public static bool SnapshotRoot(string path)
        {
            const string prefix = "\\\\?\\GLOBALROOT\\Device\\HarddiskVolumeShadowCopy";
            if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
            uint number;
            return UInt32.TryParse(path.Substring(prefix.Length).TrimEnd('\\'), out number) && number > 0;
        }
        public static void CheckPathAncestors(string path, Func<string, FileAttributes> attributes)
        {
            string current = Fs(path);
            while (current != null)
            {
                bool snapshotRoot = SnapshotRoot(current);
                // Device volume roots require a trailing separator. Never inspect GLOBALROOT/Device as folders.
                string queryPath = snapshotRoot ? current.TrimEnd('\\') + "\\" : current;
                // One attribute query per ancestor; Exists+Exists+GetAttributes multiplied metadata IO for every file.
                try
                {
                    if ((attributes(queryPath) & FileAttributes.ReparsePoint) != 0) throw new IOException("Reparse points are not followed: " + current);
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
                if (snapshotRoot) break;
                // Check ancestors of root too; a selected folder can itself be inside a junction.
                current = System.IO.Path.GetDirectoryName(current);
            }
        }
        public static string Hash(string path, Action<long> advanced = null)
        {
            using (var input = new FileStream(Fs(path), FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var hash = SHA256.Create())
            {
                byte[] buffer = new byte[(int)Math.Min(1024 * 1024, Math.Max(4096, input.Length))]; int read; long count = 0;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    hash.TransformBlock(buffer, 0, read, buffer, 0); count += read;
                    if (advanced != null) advanced(read);
                }
                hash.TransformFinalBlock(new byte[0], 0, 0);
                if (count == 0 && advanced != null) advanced(1);
                return BitConverter.ToString(hash.Hash).Replace("-", "").ToLowerInvariant();
            }
        }
        public static Entry CopyVerified(string source, string destination, string relative, Action<long> advanced = null)
        {
            source = Fs(source); destination = Fs(destination);
            EnsureNoLinks(System.IO.Path.GetPathRoot(source), source);
            EnsureNoLinks(System.IO.Path.GetPathRoot(destination), destination);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(destination));
            string temp = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(destination), ".pb-" + Guid.NewGuid().ToString("N") + ".partial");
            try
            {
            // Hash while copying, then read back the destination. Hold the source read lock through verification.
            long ticks;
            using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                ticks = File.GetLastWriteTimeUtc(source).Ticks;
                string expected;
                using (var hash = SHA256.Create())
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    byte[] buffer = new byte[(int)Math.Min(1024 * 1024, Math.Max(4096, input.Length))]; int read; long count = 0;
                    while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        hash.TransformBlock(buffer, 0, read, buffer, 0);
                        output.Write(buffer, 0, read); count += read;
                        if (advanced != null) advanced(read);
                    }
                    hash.TransformFinalBlock(new byte[0], 0, 0);
                    expected = BitConverter.ToString(hash.Hash).Replace("-", "").ToLowerInvariant();
                    if (count == 0 && advanced != null) advanced(1);
                    output.Flush(true);
                }
                if (Hash(temp, advanced) != expected || File.GetLastWriteTimeUtc(source).Ticks != ticks) throw new IOException("Copy verification failed: " + source);
                if (File.Exists(destination)) File.Replace(temp, destination, null); else File.Move(temp, destination);
                File.SetLastWriteTimeUtc(destination, new DateTime(ticks, DateTimeKind.Utc));
                return new Entry { Path = relative, Length = new FileInfo(destination).Length, Sha256 = expected, ModifiedUtcTicks = ticks };
            }
            }
            catch (OperationCanceledException)
            {
                try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                throw;
            }
        }
        public static void Save(string folder, Package package)
        {
            string target = Inside(folder, "manifest.json"), temp = Inside(folder, "manifest.json.partial");
            File.WriteAllText(temp, new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue }.Serialize(package), Encoding.UTF8);
            if (File.Exists(target)) File.Replace(temp, target, null); else File.Move(temp, target);
        }
        public static Package Read(string folder)
        {
            return ParseManifest(File.ReadAllText(Inside(folder, "manifest.json")), folder);
        }
        public static Package ParseManifest(string json, string validationRoot)
        {
            var package = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue }.Deserialize<Package>(json);
            if (package == null || (package.Version != 1 && package.Version != 2 && package.Version != 3) || package.Profiles == null || String.IsNullOrWhiteSpace(package.Id)) throw new IOException("Unsupported or invalid package.");
            if (package.Version == 3 && !package.FoldersOnly) throw new IOException("Invalid selected-folder package.");
            if (package.FoldersOnly && package.Version != 3) throw new IOException("Selected-folder packages require format 3.");
            var sids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var record in package.Profiles)
            {
                if (record.Profile == null || record.Files == null) throw new IOException("Invalid profile record.");
                new SecurityIdentifier(record.Profile.Sid);
                if (!sids.Add(record.Profile.Sid)) throw new IOException("Duplicate profile SID.");
                var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in record.Files)
                {
                    Inside(Inside(validationRoot, "profiles\\" + record.Profile.Sid, false), entry.Path, false);
                    if (entry.Compressed && (entry.StoredLength <= 0 || String.IsNullOrEmpty(entry.StoredSha256) || entry.StoredSha256.Length != 64)) throw new IOException("Invalid compressed payload metadata: " + entry.Path);
                    if (!paths.Add(entry.Path)) throw new IOException("Duplicate file path.");
                }
            }
            return package;
        }
        public static IEnumerable<string> Walk(string root, Action<string> skipped, ProgressTracker progress = null)
        {
            var pending = new Stack<string>(); pending.Push(Fs(root));
            while (pending.Count > 0)
            {
                if (progress != null) progress.CheckCancellation();
                string directory = pending.Pop();
                foreach (string path in Directory.GetFileSystemEntries(directory))
                {
                    if (progress != null) progress.CheckCancellation();
                    var attributes = File.GetAttributes(path);
                    if ((attributes & FileAttributes.ReparsePoint) != 0) { skipped("Excluded link/cloud placeholder: " + path); continue; }
                    if ((attributes & FileAttributes.Directory) != 0) pending.Push(path); else yield return path;
                }
            }
        }
        static void Mirror(string local, string remote, Entry entry, ProgressTracker progress = null, long logicalLength = -1)
        {
            if (progress != null) progress.CheckCancellation();
            long start = progress == null ? 0 : progress.Snapshot().Completed;
            long budget = 3 * ProgressTracker.Weight(logicalLength < 0 ? entry.Length : logicalLength), actual = 0, reported = 0;
            Action<long> advanced = progress == null ? (Action<long>)null : delegate(long units)
            {
                actual += units;
                long desired = (long)Math.Min(budget, (double)actual * budget / (3 * ProgressTracker.Weight(entry.Length)));
                progress.Add(desired - reported); reported = desired;
            };
            bool processed = false;
            try
            {
            string target = Inside(remote, entry.Path);
            if (File.Exists(target) && new FileInfo(target).Length == entry.Length && Hash(target, advanced) == entry.Sha256) { processed = true; return; }
            var copied = CopyVerified(Inside(local, entry.Path), target, entry.Path, advanced);
            if (copied.Sha256 != entry.Sha256) throw new IOException("Transfer verification failed: " + entry.Path);
            processed = true;
            }
            finally { if (processed && progress != null) progress.Add(Math.Max(0, budget - (progress.Snapshot().Completed - start))); }
        }
        public static IEnumerable<string> CaptureFiles(string root, List<string> folders, Action<string> excluded, ProgressTracker progress = null)
        {
            if (folders == null) { foreach (string file in Walk(root, excluded, progress)) yield return file; yield break; }
            if (folders.Count == 0) throw new IOException("Choose at least one folder for each selected user.");
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string relative in folders)
            {
                if (progress != null) progress.CheckCancellation();
                string folder = Inside(root, relative);
                if (!Directory.Exists(folder)) throw new IOException("Selected folder no longer exists: " + relative);
                foreach (string file in Walk(folder, excluded, progress)) if (seen.Add(file)) yield return file;
            }
        }
        public static Package Capture(List<Profile> selected, string backupRoot, string remoteRoot, bool printers, Action<string> log, ProgressTracker progress = null, bool compress = false, Dictionary<string, List<string>> folders = null)
        {
            if (progress != null) progress.Stage("Preparing backup and snapshots");
            log(compress ? "Profile compression enabled: payloads will be stored as verified gzip files." : "Profile compression disabled: storing ordinary files.");
            if (selected.Count == 0) throw new IOException("Select at least one user profile.");
            if (folders != null && selected.Any(p => !folders.ContainsKey(p.Sid) || folders[p.Sid] == null || folders[p.Sid].Count == 0)) throw new IOException("Choose folders for every selected profile.");
            string backup = System.IO.Path.GetFullPath(backupRoot);
            foreach (var profile in selected)
            {
                if (profile.Special) throw new IOException("System profiles cannot be captured: " + profile.Account);
                string profileRoot = System.IO.Path.GetFullPath(profile.Path).TrimEnd('\\') + "\\";
                if ((backup.TrimEnd('\\') + "\\").StartsWith(profileRoot, StringComparison.OrdinalIgnoreCase)) throw new IOException("Backup cannot be inside a selected profile.");
            }
            EnsureNoLinks(backup, backup);
            Directory.CreateDirectory(backup);
            if (Directory.GetFileSystemEntries(backup).Length != 0) throw new IOException("Choose an empty backup folder. Use Send / resume to resend an existing package.");
            string remote = null;
            var package = new Package { Version = compress ? 2 : 1, Id = Guid.NewGuid().ToString("N"), Computer = Environment.MachineName, CreatedUtc = DateTime.UtcNow.ToString("o"), Profiles = new List<ProfileRecord>(), Issues = new List<string>(), Exclusions = new List<string>(), Warnings = new List<string>() };
            if (folders != null) { package.Version = 3; package.FoldersOnly = true; log("Selected-folder capture: only the chosen folders and their contents will be copied."); }
            bool networkFailed = false;
            if (!String.IsNullOrWhiteSpace(remoteRoot))
            {
                if (!remoteRoot.StartsWith("\\\\")) throw new IOException("Network destination must be a UNC share, for example \\\\PC-IP\\Migration.");
                remote = Inside(remoteRoot, package.Id);
                try { Directory.CreateDirectory(remote); Save(remote, package); } catch (Exception ex) { networkFailed = true; log("NETWORK UNAVAILABLE; continuing local backup: " + ex.Message); }
            }
            Save(backup, package);
            try
            {
            using (var snapshots = new SnapshotSet(log))
            {
                var current = Profiles();
                foreach (var profile in selected)
                {
                    if (progress != null) progress.CheckCancellation();
                    var fresh = current.FirstOrDefault(p => p.Sid == profile.Sid);
                    if (fresh == null || fresh.Special || !String.Equals(fresh.Path, profile.Path, StringComparison.OrdinalIgnoreCase)) throw new IOException("Profile became unavailable or changed location: " + profile.Account);
                    profile.Loaded = fresh.Loaded;
                    SnapshotSet.FlushUserHives(profile);
                }
                // Prepare every source before copying, including signed-out users who could log in mid-capture.
                var sources = new Dictionary<string, SnapshotInfo>();
                foreach (var profile in selected) { if (progress != null) progress.CheckCancellation(); sources.Add(profile.Sid, snapshots.Prepare(profile.Path)); }
                if (progress != null) progress.Stage("Scanning snapshot files to calculate size");
                var inventory = new Dictionary<string, List<string>>();
                long totalBytes = 0;
                foreach (var profile in selected)
                {
                    var snapshot = sources[profile.Sid];
                    string root = SnapshotSet.MapProfile(snapshot.Volume, snapshot.Device, profile.Path);
                    var files = new List<string>(); inventory.Add(profile.Sid, files);
                    try
                    {
                        foreach (string file in CaptureFiles(root, folders == null ? null : folders[profile.Sid], delegate(string excluded) { package.Exclusions.Add(excluded); log(excluded); }, progress))
                        {
                            long weight = ProgressTracker.Weight(new FileInfo(file).Length);
                            totalBytes = checked(totalBytes + weight); files.Add(file);
                        }
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { package.Issues.Add("Scan " + profile.Account + ": " + ex.Message); }
                }
                bool networkPlanned = remote != null;
                string capturePhase = compress ? "Compressing and backing up profiles" : "Backing up profiles";
                if (progress != null) progress.Stage(capturePhase + (networkPlanned ? " with network delivery" : ""), checked(totalBytes * (networkPlanned ? 5 : 2)));
            foreach (var profile in selected)
            {
                var snapshot = sources[profile.Sid];
                var record = new ProfileRecord { Profile = profile, Files = new List<Entry>(), CaptureMethod = "VSS-ClientAccessible", SnapshotId = snapshot.Id, SnapshotUtc = snapshot.CreatedUtc }; package.Profiles.Add(record);
                string snapshotProfile = SnapshotSet.MapProfile(snapshot.Volume, snapshot.Device, profile.Path);
                string sourceRoot = Fs(snapshotProfile).TrimEnd('\\') + "\\";
                log("Capturing " + profile.Account + " from snapshot " + snapshot.Id);
                try
                {
                    foreach (string source in inventory[profile.Sid])
                    {
                        if (progress != null) progress.CheckCancellation();
                        string relative = source.Substring(sourceRoot.Length);
                        string stored = "profiles\\" + profile.Sid + "\\" + relative;
                        try
                        {
                            Entry entry = BackupStorage.Capture(source, Inside(backup, stored), relative, compress, progress == null ? (Action<long>)null : progress.Add); record.Files.Add(entry);
                            log(profile.Account + ": " + relative);
                            if (remote != null && !networkFailed)
                            {
                                try { Mirror(backup, remote, BackupStorage.Transport(entry, stored), progress, entry.Length); }
                                catch (OperationCanceledException) { throw; }
                                catch (Exception ex) { networkFailed = true; log("NETWORK INTERRUPTED; local backup continues: " + ex.Message); }
                            }
                            else if (networkPlanned && progress != null) progress.Add(3 * ProgressTracker.Weight(entry.Length));
                        }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception ex)
                        {
                            package.Issues.Add(source + ": " + ex.Message); log("CAPTURE FAILED: " + source + ": " + ex.Message);
                            if ((ex.HResult & 0xffff) == 123) throw new IOException("Snapshot path validation failed; stopped this profile instead of repeating the same invalid-path error for every file.", ex);
                        }
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { package.Issues.Add(profile.Account + ": " + ex.Message); }
                Save(backup, package);
            }
            }
            }
            catch (Exception ex)
            {
                package.Issues.Add("Snapshot capture stopped: " + ex.Message);
                Save(backup, package);
                throw;
            }
            if (printers)
            {
                if (progress != null) progress.Stage("Exporting printers");
                try
                {
                    package.Printers = ExportPrinters(backup, log, progress);
                }
                catch (OperationCanceledException) { package.Issues.Add("Cancelled during printer export."); Save(backup, package); throw; }
                catch (Exception ex) { package.Warnings.Add("Printer export: " + ex.Message); log("PRINTER WARNING (profile backup retained): " + ex.Message); }
            }
            if (progress != null) progress.CheckCancellation();
            package.Complete = package.Issues.Count == 0;
            Save(backup, package);
            if (remote != null && !networkFailed)
            {
                try
                {
                    if (progress != null) progress.Stage("Finalizing network package");
                    // Profile files were already verified during delivery; do not reread both entire copies again.
                    if (package.Printers != null) Mirror(backup, remote, package.Printers, progress);
                    if (progress != null) progress.CheckCancellation();
                    Save(remote, package);
                    log(package.Complete ? "Network package COMPLETE: " + remote : "Network package remains INCOMPLETE because capture reported errors.");
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { log("Network copy incomplete: " + ex.Message + ". Local backup is retained."); }
            }
            log(package.Complete ? "Local backup COMPLETE and verified for included files. Excluded links/placeholders: " + package.Exclusions.Count + ". Review manifest exclusions." : "Local backup INCOMPLETE. See manifest issues; restore is blocked.");
            foreach (string warning in package.Warnings) log("WARNING: " + warning);
            long originalBytes = package.Profiles.Sum(p => p.Files.Sum(e => e.Length));
            long storedBytes = package.Profiles.Sum(p => p.Files.Sum(e => e.Compressed ? e.StoredLength : e.Length));
            log("Profile data: " + (originalBytes / 1048576.0).ToString("N1") + " MiB original; " + (storedBytes / 1048576.0).ToString("N1") + " MiB stored.");
            return package;
        }
        public static Entry ExportPrinters(string folder, Action<string> log, ProgressTracker progress = null)
        {
            string name = "printers-" + Guid.NewGuid().ToString("N") + ".printerExport";
            string staged = Inside(folder, name);
            try
            {
                // PrintBRM tokenizes quoted paths containing spaces incorrectly. Pass a relative, space-free filename.
                Run(PrintBrm(), "-b -f " + name, log, progress, ToolPath(System.IO.Path.GetFullPath(folder)));
                if (!File.Exists(staged)) throw new IOException("PrintBRM did not produce an export. Review its output above.");
                return CopyVerified(staged, Inside(folder, "printers.printerExport"), "printers.printerExport", progress == null ? (Action<long>)null : progress.Add);
            }
            finally { try { File.Delete(staged); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }
        public static bool PrinterOnlyFailure(Package package)
        {
            return !package.Complete && package.Profiles.Count > 0 && package.Profiles.All(p => p.Files.Count > 0) && package.Issues != null && package.Issues.Count > 0 && package.Issues.All(i => i.StartsWith("Printer export:", StringComparison.Ordinal));
        }
        public static string CaptureFailureSummary(Package package)
        {
            int count = package.Issues == null ? 0 : package.Issues.Count;
            string first = count == 0 ? "No detailed error was recorded." : package.Issues[0].Trim();
            if (first.Length > 1600) first = first.Substring(0, 1600) + "…";
            return "Profile backup incomplete (" + count + " recorded errors).\n\nFirst error: " + first + "\n\nSee the session log and manifest for details. Do not restore this incomplete package.";
        }
        public static Package RetryPrinters(string folder, Action<string> log, ProgressTracker progress = null)
        {
            Package package = Read(folder);
            if (!package.Complete && !PrinterOnlyFailure(package)) throw new IOException("This package has profile capture errors. Printer retry cannot repair incomplete profile data.");
            // Legacy packages that failed only printer export are promoted only after all recorded data verifies.
            Verify(folder, package, log, progress);
            if (progress != null) progress.Stage("Retrying printer export; profile data verified");
            if (package.Warnings == null) package.Warnings = new List<string>();
            package.Warnings.RemoveAll(i => i.StartsWith("Printer export:", StringComparison.Ordinal));
            try { package.Printers = ExportPrinters(folder, log, progress); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { package.Warnings.Add("Printer export: " + ex.Message); log("PRINTER WARNING: " + ex.Message); }
            if (progress != null) progress.CheckCancellation();
            if (package.Issues != null) package.Issues.RemoveAll(i => i.StartsWith("Printer export:", StringComparison.Ordinal));
            package.Complete = package.Issues == null || package.Issues.Count == 0;
            Save(folder, package);
            log(package.Printers == null ? "Profile backup verified and usable; printers are unavailable. No profile recapture was needed." : "Profile backup verified; printer export saved. No profile recapture was needed.");
            return package;
        }
        public static void Verify(string folder, Package package, Action<string> log, ProgressTracker progress = null)
        {
            if (progress != null) progress.Stage("Verifying backup", PackageWeight(package));
            foreach (var record in package.Profiles)
                foreach (var entry in record.Files) VerifyEntry(folder, "profiles\\" + record.Profile.Sid + "\\" + entry.Path, entry, progress);
            if (package.Printers != null) VerifyEntry(folder, package.Printers.Path, package.Printers, progress);
            log("All recorded file hashes verified. Package state: " + (package.Complete ? "COMPLETE" : "INCOMPLETE"));
        }
        public static long PackageWeight(Package package)
        {
            long total = 0;
            foreach (var record in package.Profiles) foreach (var entry in record.Files) total = checked(total + ProgressTracker.Weight(entry.Length));
            if (package.Printers != null) total = checked(total + ProgressTracker.Weight(package.Printers.Length));
            return total;
        }
        static void VerifyEntry(string folder, string path, Entry entry, ProgressTracker progress = null)
        {
            if (progress != null) progress.CheckCancellation();
            string file = Inside(folder, BackupStorage.StoredPath(path, entry));
            BackupStorage.VerifyPayload(file, entry, progress == null ? (Action<long>)null : progress.Add);
        }
        public static void Send(string folder, string share, Action<string> log, ProgressTracker progress = null)
        {
            if (!share.StartsWith("\\\\")) throw new IOException("Enter a UNC share (\\\\IP-or-hostname\\Share).");
            Package package = Read(folder);
            if (!package.Complete) throw new IOException("Cannot send an incomplete capture. Review manifest issues and capture again.");
            Verify(folder, package, log, progress);
            long transportWeight = package.Profiles.Sum(p => p.Files.Sum(e => ProgressTracker.Weight(e.Compressed ? e.StoredLength : e.Length))) + (package.Printers == null ? 0 : ProgressTracker.Weight(package.Printers.Length));
            if (progress != null) progress.Stage("Sending / resuming network copy", checked(transportWeight * 3));
            string destination = Inside(share, package.Id);
            Directory.CreateDirectory(destination);
            package.Complete = false; Save(destination, package); package.Complete = true;
            foreach (var record in package.Profiles)
                foreach (var entry in record.Files)
                {
                    string stored = "profiles\\" + record.Profile.Sid + "\\" + entry.Path;
                    Mirror(folder, destination, BackupStorage.Transport(entry, stored), progress); log("Sent / verified: " + stored);
                }
            if (package.Printers != null) Mirror(folder, destination, package.Printers, progress);
            if (progress != null) progress.CheckCancellation();
            Save(destination, package); log("Network package COMPLETE: " + destination);
        }
        public static string Quote(string value)
        {
            if (value.IndexOf('"') >= 0 || value.IndexOf('\r') >= 0 || value.IndexOf('\n') >= 0) throw new ArgumentException("Invalid command argument.");
            return "\"" + value.TrimEnd('\\') + "\"";
        }
        static string PrintBrm() { string file = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32\\spool\\tools\\PrintBrm.exe"); if (!File.Exists(file)) throw new IOException("PrintBRM is unavailable on this Windows installation."); return file; }
        public static void Run(string file, string arguments, Action<string> log, ProgressTracker progress = null, string workingDirectory = null)
        {
            if (progress != null) progress.CheckCancellation();
            var info = new ProcessStartInfo(file, arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            if (workingDirectory != null) info.WorkingDirectory = workingDirectory;
            using (var process = new Process { StartInfo = info })
            {
                process.OutputDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) log(e.Data); };
                process.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { if (e.Data != null) log(e.Data); };
                process.Start(); process.BeginOutputReadLine(); process.BeginErrorReadLine(); process.WaitForExit();
                if (process.ExitCode != 0) throw new IOException(System.IO.Path.GetFileName(file) + " failed with exit code " + process.ExitCode);
            }
            if (progress != null) progress.CheckCancellation();
        }
        public static void ImportPrinters(string folder, Action<string> log, ProgressTracker progress = null)
        {
            if (progress != null) progress.Stage("Importing printers");
            Package package = Read(folder);
            if (!package.Complete || package.Printers == null) throw new IOException("No complete printer export in this package.");
            VerifyEntry(folder, package.Printers.Path, package.Printers);
            if (package.Printers.Path != "printers.printerExport") throw new IOException("Unexpected printer export filename.");
            Run(PrintBrm(), "-r -f printers.printerExport", log, progress, ToolPath(System.IO.Path.GetFullPath(folder)));
            log("Printer import completed. Check driver compatibility and user defaults.");
        }
        public static void Restore(string folder, Dictionary<string, string> actions, Action<string> log, ProgressTracker progress = null)
        {
            Package package = Read(folder);
            if (!package.Complete) throw new IOException("Restore is blocked: capture was incomplete.");
            Verify(folder, package, log, progress);
            // Validate every selected target before touching any destination profile.
            var targets = Profiles();
            foreach (var record in package.Profiles)
            {
                string mode;
                if (!actions.TryGetValue(record.Profile.Sid, out mode) || mode == "Skip") continue;
                if (mode != "Merge" && mode != "Replace") throw new IOException("Unknown restore policy.");
                if (package.FoldersOnly && mode == "Replace") throw new IOException("Selected-folder backups support Merge only. Replacing a whole profile with a partial backup is blocked.");
                var target = targets.FirstOrDefault(p => p.Sid == record.Profile.Sid);
                if (target == null) throw new IOException("Sign into " + record.Profile.Account + " on this PC once, then sign out before restoring.");
                CheckTarget(folder, record.Profile, target, mode);
            }
            foreach (var record in package.Profiles)
            {
                string mode;
                if (!actions.TryGetValue(record.Profile.Sid, out mode) || mode == "Skip") { log("Skipped: " + record.Profile.Account); continue; }
                var target = Profiles().FirstOrDefault(p => p.Sid == record.Profile.Sid);
                CheckTarget(folder, record.Profile, target, mode);
                if (progress != null) progress.Stage("Restoring " + target.Account, checked(record.Files.Sum(e => ProgressTracker.Weight(e.Length)) * 5));
                string root = System.IO.Path.GetFullPath(target.Path).TrimEnd('\\');
                string rollback = root + ".ProfileBridge-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
                EnsureNoLinks(root, root); EnsureNoLinks(rollback, rollback);
                if (mode == "Replace")
                {
                    var acl = Directory.GetAccessControl(root);
                    log("Moving original profile to " + rollback);
                    Directory.Move(root, rollback);
                    Directory.CreateDirectory(root); Directory.SetAccessControl(root, acl);
                    log("Original profile retained at " + rollback);
                }
                else { Directory.CreateDirectory(rollback); log("Overwritten merge files will be backed up at " + rollback); }
                try
                {
                    RestoreFiles(Inside(folder, "profiles\\" + record.Profile.Sid), root, rollback, record.Files, mode, log, progress);
                    if (progress != null) progress.Stage("Applying permissions for " + target.Account);
                    // Imported files inherit target profile access; grant the actual domain SID explicitly.
                    Run(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "icacls.exe"), Quote(root) + " /grant " + Quote("*" + target.Sid + ":(OI)(CI)F") + " /T /Q", log, progress);
                    log("Restored " + target.Account + ". Retained backup: " + rollback);
                }
                catch (Exception ex)
                {
                    log("RESTORE FAILED. Original data is retained at " + rollback + ". " + ex.Message);
                    // Never delete a partial destination or automatically move it across filesystem roots.
                    // The operator can inspect the partial restore and original backup before recovery.
                    throw;
                }
            }
        }
        static void CheckTarget(string packageFolder, Profile source, Profile target, string mode)
        {
            if (target == null || target.Special || target.Loaded || !Directory.Exists(target.Path)) throw new IOException("Destination must be an existing, signed-out user profile: " + source.Account);
            string root = System.IO.Path.GetFullPath(target.Path).TrimEnd('\\') + "\\";
            string package = System.IO.Path.GetFullPath(packageFolder).TrimEnd('\\') + "\\";
            if (package.StartsWith(root, StringComparison.OrdinalIgnoreCase) || root.StartsWith(package, StringComparison.OrdinalIgnoreCase)) throw new IOException("Package and destination profile must be separate folders.");
            // Full hives may contain absolute profile paths. Do not silently import them to another location.
            if (mode == "Replace" && !String.Equals(System.IO.Path.GetFullPath(source.Path).TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                throw new IOException("Replace requires the same original and destination profile path. Use Merge for files when paths differ.");
            EnsureNoLinks(root, root);
        }
        public static bool IsHive(string relative)
        {
            string name = System.IO.Path.GetFileName(relative);
            return name.StartsWith("NTUSER.", StringComparison.OrdinalIgnoreCase) || name.StartsWith("UsrClass.dat", StringComparison.OrdinalIgnoreCase);
        }
        public static void RestoreFiles(string storedRoot, string targetRoot, string rollback, List<Entry> files, string mode, Action<string> log, ProgressTracker progress = null)
        {
            foreach (var entry in files)
            {
                using (IDisposable cancellationScope = progress == null ? null : progress.FinishCurrentFile())
                {
                long start = progress == null ? 0 : progress.Snapshot().Completed;
                Action<long> advanced = progress == null ? (Action<long>)null : progress.Add;
                bool processed = false;
                try
                {
                if (mode == "Merge" && IsHive(entry.Path)) { log("Preserved destination registry hive: " + entry.Path); processed = true; continue; }
                string source = Inside(storedRoot, BackupStorage.StoredPath(entry.Path, entry)), target = Inside(targetRoot, entry.Path);
                VerifyEntry(storedRoot, entry.Path, entry, progress);
                if (mode == "Merge" && File.Exists(target))
                {
                    if (File.GetLastWriteTimeUtc(target).Ticks >= entry.ModifiedUtcTicks) { log("Kept destination version: " + entry.Path); processed = true; continue; }
                    // Rollback file size may differ from the source; its IO is included in elapsed time.
                    CopyVerified(target, Inside(rollback, entry.Path), entry.Path);
                }
                BackupStorage.Restore(source, target, entry, advanced); log("Restored: " + entry.Path);
                processed = true;
                }
                finally { if (processed && progress != null) progress.Add(Math.Max(0, 5 * ProgressTracker.Weight(entry.Length) - (progress.Snapshot().Completed - start))); }
                }
            }
        }
    }
}
