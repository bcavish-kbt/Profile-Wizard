using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Web.Script.Serialization;

namespace ProfileWizard
{
    public sealed class Profile
    {
        public string Sid { get; set; }
        public string Account { get; set; }
        public string Path { get; set; }
        public string LastUsed {get;set;} public long? SizeBytes {get;set;}
        public bool Loaded { get; set; }
        public bool Special { get; set; }
        // Name to show. When Windows can't turn the SID into an account name (domain offline or trust broken), the
        // Account stays the SID, which is still the identity used for every operation; only the label falls back to
        // the profile folder's name, marked as not confirmed. A method, so it is never written into a backup manifest.
        public string DisplayName()
        {
            bool unresolved = String.IsNullOrEmpty(Account) || Account == Sid || Account.StartsWith("S-1-", StringComparison.OrdinalIgnoreCase);
            if (!unresolved) return Account;
            string folder = String.IsNullOrEmpty(Path) ? null : System.IO.Path.GetFileName(Path.TrimEnd('\\'));
            return String.IsNullOrEmpty(folder) ? (Account ?? "Unknown account") : folder + " (name not confirmed)";
        }
        public override string ToString() { return DisplayName() + "  |  " + Path + (Loaded ? "  [IN USE]" : "") + (Special ? "  [SYSTEM]" : ""); }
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
        // Profile-relative regenerable cache folders skipped by a full-profile capture; restore recreates them empty.
        public List<string> SkippedRegenerable { get; set; }
        // Profile-relative regenerable cache files (Outlook OST/NST) skipped by a full-profile capture. Nothing is recreated.
        public List<string> SkippedRegenerableFiles { get; set; }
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
        // Machine items stored at the start of the archive (apps\, portable\, machine\) and what they are.
        public List<Entry> Extras { get; set; }
        public MachineSettings Machine { get; set; }
        public List<string> Issues { get; set; }
        public List<string> Exclusions { get; set; }
        public List<string> Warnings { get; set; }
        public ApplicationSnapshot Applications {get;set;}
    }
    public static class Migration
    {
        // A fresh profile restore keeps the user's previous folder as "<folder>.ProfileWizard-<time>-<id>";
        // folders named ".ProfileBridge-" by older versions are still recognized as retained originals.
        internal const string RetainedMarker = ".ProfileWizard-", LegacyRetainedMarker = ".ProfileBridge-";
        internal static bool IsRetainedName(string name){return name!=null&&(name.IndexOf(RetainedMarker,StringComparison.OrdinalIgnoreCase)>=0||name.IndexOf(LegacyRetainedMarker,StringComparison.OrdinalIgnoreCase)>=0);}
        internal static string VolumeRoot(string path){path=Path.GetFullPath(path);if(path.StartsWith(@"\\?\UNC\",StringComparison.OrdinalIgnoreCase))path=@"\\"+path.Substring(8);else if(path.StartsWith(@"\\?\",StringComparison.Ordinal))path=path.Substring(4);return Path.GetPathRoot(path).TrimEnd('\\')+@"\";}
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
        // Inventory must remain available when a domain is offline or its trust is broken.
        // Keep the SID as identity; never infer a domain account from the folder name.
        internal static string InventoryAccount(string sid, Action<string> log, Func<string,string> lookup = null)
        {
            try { return lookup == null ? new SecurityIdentifier(sid).Translate(typeof(NTAccount)).Value : lookup(sid); }
            catch (SystemException ex)
            {
                if (log != null) log("WARNING: Account name lookup failed for " + sid + ". Profile remains listed by SID; destination account resolution is still required for restore. " + ex.Message);
                return sid;
            }
        }
        public static List<Profile> Profiles(Action<string> log = null)
        {
            var result = new List<Profile>();
            using (var query = new ManagementObjectSearcher("SELECT SID,LocalPath,Loaded,Special,LastUseTime FROM Win32_UserProfile"))
            using (var rows = query.Get())
                foreach (ManagementObject row in rows)
                using (row)
                {
                    string sid = Convert.ToString(row["SID"]), account = sid;
                    account = InventoryAccount(sid, log);
                    result.Add(new Profile { LastUsed=String.IsNullOrEmpty(Convert.ToString(row["LastUseTime"]))?"unknown":ManagementDateTimeConverter.ToDateTime(Convert.ToString(row["LastUseTime"])).ToString("yyyy-MM-dd"), Sid = sid, Account = account, Path = Convert.ToString(row["LocalPath"]), Loaded = Convert.ToBoolean(row["Loaded"]), Special = Convert.ToBoolean(row["Special"]) });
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
        internal static void ValidateDeletionTarget(Profile selected, Profile current, string rules, bool allowUnresolved, Action<string> log, Func<string,string> lookup=null)
        {
            if(selected==null||current==null||selected.Special||selected.Loaded||current.Special||current.Loaded||String.IsNullOrEmpty(selected.Sid)||selected.Sid!=current.Sid)
                throw new IOException("Refusing to delete an active, system, or changed profile.");
            if(!String.Equals(Path.GetFullPath(selected.Path).TrimEnd('\\'),Path.GetFullPath(current.Path).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))
                throw new IOException("Profile folder changed since selection. Refresh and review it before deleting.");
            if(ExcludedProfile(selected,rules)||ExcludedProfile(current,rules))throw new IOException("Protected by an exclusion rule: "+selected.Account);
            string account=InventoryAccount(current.Sid,null,lookup);
            if(account==current.Sid){
                if(!allowUnresolved||selected.Account!=selected.Sid)throw new IOException("Windows could not resolve this profile's account name. Refresh, then review the unresolved SID and folder in the deletion confirmation.");
                if(log!=null)log("WARNING: Account name remains unresolved. Deleting only the explicitly confirmed local cached profile by SID and folder: "+current.Sid+" — "+current.Path);
            }
            else if(ExcludedProfile(new Profile {Account=account,Path=current.Path},rules))throw new IOException("Profile now matches an exclusion rule: "+account);
        }
        public static int DeleteLocalProfiles(List<Profile> profiles, Action<string> log, ProgressTracker progress = null, string exclusionRules = "tech*;admin*;administrator", bool allowUnresolved = false)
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
                        ValidateDeletionTarget(profile,new Profile {Sid=Convert.ToString(row["SID"]),Account=profile.Sid,Path=Convert.ToString(row["LocalPath"]),Loaded=Convert.ToBoolean(row["Loaded"]),Special=Convert.ToBoolean(row["Special"])},exclusionRules,allowUnresolved,log);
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
        internal static Action<string> CapturePathValidator(Func<string,FileAttributes> query=null)
        {
            query=query??File.GetAttributes;var directories=new Dictionary<string,FileAttributes>(StringComparer.OrdinalIgnoreCase);
            return delegate(string path){
                path=Fs(path);const string prefix="\\\\?\\GLOBALROOT\\Device\\HarddiskVolumeShadowCopy";
                int slash=path.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)?path.IndexOf('\\',prefix.Length):-1;
                bool immutable=slash>0&&SnapshotRoot(path.Substring(0,slash));
                if(immutable){
                    // A successfully checked VSS directory and its ancestors cannot change.
                    // Stop there instead of rebuilding the entire ancestor chain per file.
                    var checkedDirectories=new List<string>();string current=path;
                    while(current!=null){
                        FileAttributes value;if(current!=path&&directories.TryGetValue(current,out value))break;
                        bool root=SnapshotRoot(current);string key=root?current.TrimEnd('\\')+"\\":current;
                        try{value=query(key);if(String.Equals(current,path,StringComparison.OrdinalIgnoreCase))CloudCapture.Check(value,path);if((value&FileAttributes.ReparsePoint)!=0)throw new IOException("Reparse points are not followed: "+current);}
                        catch(FileNotFoundException){CheckPathAncestors(path,query);return;}
                        catch(DirectoryNotFoundException){CheckPathAncestors(path,query);return;}
                        if(current!=path&&(value&FileAttributes.Directory)!=0)checkedDirectories.Add(current);
                        // Cache only after the whole chain has passed; a rejected ancestor
                        // must never make a descendant eligible on a later call.
                        if(root)break;current=System.IO.Path.GetDirectoryName(current);
                    }
                    foreach(string directory in checkedDirectories)directories[directory]=FileAttributes.Directory;
                    return;
                }
                CheckPathAncestors(path,delegate(string current){FileAttributes value;if(immutable&&directories.TryGetValue(current,out value))return value;value=query(current);if(String.Equals(current,path,StringComparison.OrdinalIgnoreCase))CloudCapture.Check(value,path);if(immutable&&(value&FileAttributes.Directory)!=0&&(value&FileAttributes.ReparsePoint)==0)directories[current]=value;return value;});
            };
        }
        public static string Hash(string path, Action<long> advanced = null)
        {
            using (var input = new FileStream(Fs(path), FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan))
            using (var hash = FastHash.Sha256())
            {
                byte[] buffer = new byte[(int)Math.Min(1024 * 1024, Math.Max(4096, input.Length))]; int read; long count = 0;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    hash.TransformBlock(buffer, 0, read, null, 0); count += read;
                    if (advanced != null) advanced(read);
                }
                hash.TransformFinalBlock(new byte[0], 0, 0);
                if (count == 0 && advanced != null) advanced(1);
                return FastHash.Hex(hash.Hash);
            }
        }
        public static Entry CopyVerified(string source, string destination, string relative, Action<long> advanced = null, Entry expectedEntry = null,string recovery=null)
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
                if(expectedEntry!=null&&(input.Length!=expectedEntry.Length||expected!=expectedEntry.Sha256))throw new IOException("Source does not match backup manifest: "+relative);
                if (Hash(temp, advanced) != expected || File.GetLastWriteTimeUtc(source).Ticks != ticks) throw new IOException("Copy verification failed: " + source);
                BackupStorage.Publish(temp,destination,recovery);
                File.SetLastWriteTimeUtc(destination, new DateTime(ticks, DateTimeKind.Utc));
                return new Entry { Path = relative, Length = new FileInfo(destination).Length, Sha256 = expected, ModifiedUtcTicks = ticks };
            }
            }
            finally
            {
                try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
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
            if(package.Applications!=null)ApplicationTransfer.ValidateSnapshot(package.Applications);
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
                if (record.SkippedRegenerableFiles != null) foreach (string item in record.SkippedRegenerableFiles) { if (String.IsNullOrWhiteSpace(item)) throw new IOException("Invalid skipped-file record."); Inside(Inside(validationRoot, "profiles\\" + record.Profile.Sid, false), item, false); }
                if (record.SkippedRegenerable != null) foreach (string folder in record.SkippedRegenerable) { if (String.IsNullOrWhiteSpace(folder)) throw new IOException("Invalid skipped-folder record."); Inside(Inside(validationRoot, "profiles\\" + record.Profile.Sid, false), folder, false); }
            }
            ValidateMachineItems(package, validationRoot);
            return package;
        }
        internal static void ValidateMachineItems(Package package, string validationRoot)
        {
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (package.Extras != null) foreach (var extra in package.Extras)
            {
                if (extra == null || String.IsNullOrWhiteSpace(extra.Path) || extra.Compressed || !MachineItems.ExtraRoots.Any(r => extra.Path.StartsWith(r, StringComparison.OrdinalIgnoreCase))) throw new IOException("Invalid machine item in the package manifest.");
                Inside(validationRoot, extra.Path, false);
                if (!paths.Add(extra.Path)) throw new IOException("Duplicate machine item: " + extra.Path);
            }
            var machine = package.Machine; if (machine == null) return;
            if (machine.Apps == null) machine.Apps = new List<BundledApp>(); if (machine.Portable == null) machine.Portable = new List<PortableFolder>();
            if (machine.Capabilities == null) machine.Capabilities = new List<string>(); if (machine.Features == null) machine.Features = new List<string>(); if (machine.Wifi == null) machine.Wifi = new List<string>();
            foreach (var app in machine.Apps) { if (app == null || !paths.Contains(app.Installer ?? "") || !paths.Contains(app.Manifest ?? "") || !(app.Manifest ?? "").EndsWith(".yaml", StringComparison.OrdinalIgnoreCase)) throw new IOException("Invalid bundled app record."); ApplicationTransfer.ValidatePackage(new ReinstallPackage { Id = app.Id, Source = "winget" }); }
            foreach (var item in machine.Portable)
            {
                if (item == null || !(item.Folder ?? "").StartsWith("portable\\", StringComparison.OrdinalIgnoreCase) || String.IsNullOrWhiteSpace(item.Original) || !System.IO.Path.IsPathRooted(item.Original) || item.Original.StartsWith(@"\\", StringComparison.Ordinal) || item.Original.IndexOf("..", StringComparison.Ordinal) >= 0) throw new IOException("Invalid portable program record.");
                string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\') + "\\";
                if ((System.IO.Path.GetFullPath(item.Original).TrimEnd('\\') + "\\").StartsWith(windows, StringComparison.OrdinalIgnoreCase)) throw new IOException("A portable program record points into Windows.");
                Inside(validationRoot, item.Folder, false);
            }
            foreach (string wifi in machine.Wifi) if (!paths.Contains(wifi) || !wifi.StartsWith("machine\\wifi\\", StringComparison.OrdinalIgnoreCase)) throw new IOException("Invalid Wi-Fi record.");
            if (machine.Msis == null) machine.Msis = new List<CachedInstaller>(); if (machine.Copies == null) machine.Copies = new List<CopiedApp>(); if (machine.Drivers == null) machine.Drivers = new List<CarriedDriver>();
            foreach (var msi in machine.Msis) if (msi == null || !paths.Contains(msi.Installer ?? "") || !msi.Installer.StartsWith("apps\\msi\\", StringComparison.OrdinalIgnoreCase) || !msi.Installer.EndsWith(".msi", StringComparison.OrdinalIgnoreCase) || !System.Text.RegularExpressions.Regex.IsMatch(msi.ProductCode ?? "", @"\A\{[0-9A-Fa-f-]{36}\}\z")) throw new IOException("Invalid installer package record.");
            foreach (var driver in machine.Drivers) { if (driver == null || !(driver.Folder ?? "").StartsWith("machine\\drivers\\", StringComparison.OrdinalIgnoreCase) || !paths.Any(p => p.StartsWith(driver.Folder + "\\", StringComparison.OrdinalIgnoreCase))) throw new IOException("Invalid driver record."); Inside(validationRoot, driver.Folder, false);
                if (driver.Trusted != null) foreach (string cer in driver.Trusted) if (cer == null || !System.Text.RegularExpressions.Regex.IsMatch(cer, @"\A" + System.Text.RegularExpressions.Regex.Escape(driver.Folder) + @"\\trusted-\d{1,2}\.cer\z", System.Text.RegularExpressions.RegexOptions.IgnoreCase) || !paths.Any(p => String.Equals(p, cer, StringComparison.OrdinalIgnoreCase))) throw new IOException("Invalid driver publisher record."); }
            var stored = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var app in machine.Copies)
            {
                if (app == null || !System.Text.RegularExpressions.Regex.IsMatch(app.Stored ?? "", @"\Aprograms\\\d{3,4}\z") || !stored.Add(app.Stored) || !InstalledApps.UsableFolder(app.Folder) || app.Folder.IndexOf("..", StringComparison.Ordinal) >= 0 || String.IsNullOrWhiteSpace(app.UninstallKey)) throw new IOException("Invalid copied program record.");
                if (app.Registry == null) app.Registry = new List<RegistryExport>(); if (app.Services == null) app.Services = new List<CopiedService>(); if (app.Links == null) app.Links = new List<PortableFolder>(); if (app.Data == null) app.Data = new List<PortableFolder>(); if (app.PathEntries == null) app.PathEntries = new List<string>();
                if (paths.Any(p => p.StartsWith(app.Stored + "\\", StringComparison.OrdinalIgnoreCase) && !p.StartsWith(app.Stored + "\\files\\", StringComparison.OrdinalIgnoreCase) && !p.StartsWith(app.Stored + "\\reg\\", StringComparison.OrdinalIgnoreCase) && !p.StartsWith(app.Stored + "\\links\\", StringComparison.OrdinalIgnoreCase) && !p.StartsWith(app.Stored + "\\data\\", StringComparison.OrdinalIgnoreCase))) throw new IOException("Unexpected file in a copied program: " + app.Name);
                foreach (var service in app.Services) if (service == null || !InstalledApps.ServiceName(service.Name) || !InstalledApps.Under(service.Binary, app.Folder)) throw new IOException("Invalid copied service record: " + app.Name);
                foreach (var export in app.Registry) if (export == null || !paths.Contains(export.File ?? "") || !export.File.StartsWith(app.Stored + "\\reg\\", StringComparison.OrdinalIgnoreCase) || !export.File.EndsWith(".reg", StringComparison.OrdinalIgnoreCase) || !InstalledApps.AllowedKey(export, app)) throw new IOException("Invalid copied registry record: " + app.Name);
                string startMenu = Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu).TrimEnd('\\') + "\\", desktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory).TrimEnd('\\') + "\\";
                foreach (var link in app.Links) if (link == null || !paths.Contains(link.Folder ?? "") || !link.Folder.StartsWith(app.Stored + "\\links\\", StringComparison.OrdinalIgnoreCase) || (link.Original ?? "").IndexOf("..", StringComparison.Ordinal) >= 0 || !link.Original.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || !(link.Original.StartsWith(startMenu, StringComparison.OrdinalIgnoreCase) || link.Original.StartsWith(desktop, StringComparison.OrdinalIgnoreCase))) throw new IOException("Invalid copied shortcut record: " + app.Name);
                foreach (var data in app.Data) if (data == null || !(data.Folder ?? "").StartsWith(app.Stored + "\\data\\", StringComparison.OrdinalIgnoreCase) || (data.Original ?? "").IndexOf("..", StringComparison.Ordinal) >= 0 || !InstalledApps.UsableData(data.Original)) throw new IOException("Invalid copied ProgramData record: " + app.Name);
                foreach (string entry in app.PathEntries) if (!InstalledApps.Under(entry, app.Folder)) throw new IOException("Invalid copied PATH record: " + app.Name);
            }
            foreach (string name in machine.Capabilities.Concat(machine.Features)) if (!System.Text.RegularExpressions.Regex.IsMatch(name ?? "", @"\A[A-Za-z0-9][A-Za-z0-9._~-]{0,199}\z")) throw new IOException("Invalid Windows feature record.");
            if (machine.Capabilities.Any(c => !MachineItems.WantedCapability(c)) || machine.Features.Any(f => !MachineItems.FeatureList.Contains(f, StringComparer.OrdinalIgnoreCase))) throw new IOException("The package lists a Windows feature outside the supported list.");
        }
        public static IEnumerable<string> Walk(string root, Action<string> skipped, ProgressTracker progress = null,Func<string,FileAttributes> query=null,Func<string,bool> skipDirectory=null)
        {
            query=query??File.GetAttributes;
            var pending = new Stack<string>(); pending.Push(Fs(root));
            while (pending.Count > 0)
            {
                if (progress != null) progress.CheckCancellation();
                string directory = pending.Pop();
                string[] entries;
                try{entries=CloudCapture.BeforeEntry(delegate{return Directory.GetFileSystemEntries(directory);});}
                catch(CloudUnavailableException){skipped(CloudCapture.Exclusion(directory));continue;}
                foreach (string path in entries)
                {
                    if (progress != null) progress.CheckCancellation();
                    FileAttributes attributes;
                    try{attributes=CloudCapture.BeforeEntry(delegate{return query(path);});}
                    catch(CloudUnavailableException){skipped(CloudCapture.Exclusion(path));continue;}
                    if(CloudCapture.NeedsRecall(attributes)){skipped(CloudCapture.Exclusion(path));continue;}
                    if ((attributes & FileAttributes.ReparsePoint) != 0) { skipped("Excluded link/cloud placeholder: " + path); continue; }
                    if ((attributes & FileAttributes.Directory) != 0) { if (skipDirectory == null || !skipDirectory(path)) pending.Push(path); } else yield return path;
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
        public static IEnumerable<string> CaptureFiles(string root, List<string> folders, Action<string> excluded, ProgressTracker progress = null, string exclusions = null, Action<string> skippedRegenerable = null, Action<string> skippedRegenerableFile = null)
        {
            string prefix = Fs(root).TrimEnd('\\') + "\\";
            // Games installed inside the profile by a launcher (a Steam library, itch.io, a game put in a user folder) are
            // left out when "Skip installed games" is on; the launcher installs them again. Recorded in the exclusions.
            Func<string,bool> skipGame = !GameLaunchers.SkipProfileGames ? (Func<string,bool>)null : delegate(string directory)
            {
                string launcher = GameLaunchers.ProfileGame(directory);
                if (launcher == null) return false;
                string shown = directory.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? directory.Substring(prefix.Length) : directory;
                if (excluded != null) excluded(GameLaunchers.Exclusion(launcher, shown));
                return true;
            };
            if (folders == null)
            {
                // Full-profile capture may skip well-known regenerable cache folders (recorded, recreated empty on restore).
                Func<string,bool> skip = !RegenerableData.Enabled ? skipGame : delegate(string directory)
                {
                    if (skipGame != null && skipGame(directory)) return true;
                    string relative = directory.Length > prefix.Length && directory.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? directory.Substring(prefix.Length) : null;
                    if (relative == null || !RegenerableData.IsRegenerable(relative)) return false;
                    if (skippedRegenerable != null) skippedRegenerable(relative);
                    return true;
                };
                foreach (string file in Walk(root, excluded, progress, null, skip))
                {
                    if (RegenerableData.Enabled && file.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && RegenerableData.IsRegenerableFile(file.Substring(prefix.Length))) { if (skippedRegenerableFile != null) skippedRegenerableFile(file.Substring(prefix.Length)); continue; }
                    if(!ExcludedPath(root,file,exclusions,excluded))yield return file;
                }
                yield break;
            }
            if (folders.Count == 0) throw new IOException("Choose at least one folder for each selected user.");
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string relative in folders)
            {
                if (progress != null) progress.CheckCancellation();
                string folder = Inside(root, relative);
                if (!Directory.Exists(folder)) throw new IOException("Selected folder no longer exists: " + relative);
                foreach (string file in Walk(folder, excluded, progress, null, skipGame)) if (seen.Add(file)&&!ExcludedPath(root,file,exclusions,excluded)) yield return file;
            }
        }
        public static bool ExcludedPath(string root,string file,string rules,Action<string> log)
        {
            if(String.IsNullOrWhiteSpace(rules))return false;if(rules.Length>2000)throw new IOException("Exclusions are too long.");
            string relative=Fs(file).Substring(Fs(root).TrimEnd('\\').Length).TrimStart('\\');
            foreach(string rule in rules.Split(new[]{';'},StringSplitOptions.RemoveEmptyEntries)){
                string pattern="^"+System.Text.RegularExpressions.Regex.Escape(rule.Trim().Replace('/','\\')).Replace("\\*",".*").Replace("\\?",".")+"(?:\\\\.*)?$";
                if(System.Text.RegularExpressions.Regex.IsMatch(relative,pattern,System.Text.RegularExpressions.RegexOptions.IgnoreCase)){if(log!=null)log("Excluded by transfer preset: "+relative);return true;}
            }return false;
        }
        // Maps a machine-item source file to the backup's VSS snapshot of its volume, creating that snapshot once
        // per volume if needed. Falls back to the live file when the volume can't be snapshotted or the file isn't
        // in the snapshot (it was created after the snapshot, like the backup's own registry exports).
        internal static string SnapshotSource(SnapshotSet snapshots, string source, Action<string> log)
        {
            try
            {
                string plain = MachineItems.PlainPath(source), root = Path.GetPathRoot(plain);
                if (String.IsNullOrEmpty(root) || root.StartsWith("\\\\", StringComparison.Ordinal)) return source;
                var snapshot = snapshots.Prepare(root);
                string mapped = SnapshotSet.MapProfile(snapshot.Volume, snapshot.Device, plain);
                return File.Exists(mapped) ? mapped : source;
            }
            catch (Exception ex) { if (log != null && !snapshotFallbackLogged) { snapshotFallbackLogged = true; log("Machine items: reading program files live (no snapshot: " + ex.Message + ")."); } return source; }
        }
        [ThreadStatic] static bool snapshotFallbackLogged;
        public static Package Capture(List<Profile> selected, string backupRoot, string remoteRoot, bool printers, Action<string> log, ProgressTracker progress = null, bool compress = false, Dictionary<string, List<string>> folders = null, string exclusions = null, Func<string,string,string,bool,Action<long>,Entry> captureFile=null, Func<IEnumerable<string>,IDisposable> prepareFiles=null, Action<long> sized=null)
        {
            if (progress != null) progress.Stage("Preparing backup and snapshots");
            log(captureFile!=null?(compress?"Profile compression enabled: streaming directly into ZIP.":"Profile compression disabled: streaming stored ZIP entries."):(compress?"Profile compression enabled: payloads will be stored as verified gzip files.":"Profile compression disabled: storing ordinary files."));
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
            try{package.Applications=ApplicationTransfer.Capture(selected);DesktopInstallPlan.CaptureIds(package.Applications,selected,log);log("Application inventory recorded: "+package.Applications.Applications.Count+" registrations. This is a reinstall list; Program Files installations and licenses are not copied.");}catch(Exception error){package.Warnings.Add("Application inventory unavailable: "+error.Message);log("WARNING: Application inventory unavailable: "+error.Message);}
            if (folders != null) { package.Version = 3; package.FoldersOnly = true; log("Selected-folder capture: only the chosen folders and their contents will be copied."); }
            if(!String.IsNullOrWhiteSpace(exclusions)){package.Version=3;package.FoldersOnly=true;log("WARNING: Transfer exclusions make this a partial package. Restore supports Merge only.");}
            bool networkFailed = false;
            if (!String.IsNullOrWhiteSpace(remoteRoot))
            {
                if (!remoteRoot.StartsWith("\\\\")) throw new IOException("Network destination must be a UNC share, for example \\\\PC-IP\\Migration.");
                remote = Inside(remoteRoot, package.Id);
                try { Directory.CreateDirectory(remote); Save(remote, package); } catch (Exception ex) { networkFailed = true; log("NETWORK UNAVAILABLE; continuing local backup: " + ex.Message); }
            }
            Save(backup, package);
            // Machine items (app installers, portable programs, Windows features, Wi-Fi) are collected in the
            // background while snapshots and the file scan run, then stored at the start of the archive.
            MachineCollection machine = null; System.Threading.Thread cleanup = null;
            if (captureFile != null && remote == null && folders == null && String.IsNullOrWhiteSpace(exclusions) && MachineItems.Enabled) machine = new MachineCollection(package.Applications, selected, MachineItems.WifiKeys, log);
            else log("Machine items (app installers, portable programs, Windows features, Wi-Fi) are carried by full-profile archive backups only" + (MachineItems.Enabled ? "." : "; turned off for this backup."));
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
                var skippedRegenerable = new Dictionary<string, List<string>>();
                var skippedRegenerableFiles = new Dictionary<string, List<string>>();
                if (folders == null && RegenerableData.Enabled) log("Regenerable data: full-profile capture skips temporary files and app/browser caches that are rebuilt automatically. Skipped folders are listed in the backup and recreated empty on restore; the backup stays a full profile backup.");
                long totalBytes = 0;
                foreach (var profile in selected)
                {
                    var snapshot = sources[profile.Sid];
                    string root = SnapshotSet.MapProfile(snapshot.Volume, snapshot.Device, profile.Path);
                    var files = new List<string>(); inventory.Add(profile.Sid, files);
                    var skippedFolders = new List<string>(); skippedRegenerable.Add(profile.Sid, skippedFolders);
                    var skippedFiles = new List<string>(); skippedRegenerableFiles.Add(profile.Sid, skippedFiles);
                    try
                    {
                        foreach (string file in CaptureFiles(root, folders == null ? null : folders[profile.Sid], delegate(string excluded) { package.Exclusions.Add(excluded); log(excluded); }, progress, exclusions, skippedFolders.Add, skippedFiles.Add))
                        {
                            try{long weight = ProgressTracker.Weight(CloudCapture.BeforeEntry(delegate{return new FileInfo(file).Length;}));totalBytes = checked(totalBytes + weight); files.Add(file);}
                            catch(CloudUnavailableException){CloudCapture.Record(package,file,log);}
                        }
                        if(files.Count==0)package.Issues.Add("No included files remain for "+profile.Account+". Review folders and exclusions.");
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { package.Issues.Add("Scan " + profile.Account + ": " + ex.Message); }
                }
                if (sized != null) sized(totalBytes);   // e.g. the destination space check, from the snapshot's real sizes
                if (machine != null)
                {
                    if (progress != null) progress.AdvanceIfPlanned("Back up installed programs");
                    machine.Wait(progress);
                    package.Machine = machine.Settings; package.Extras = new List<Entry>();
                    // Program files are read from the VSS snapshot (the same point in time as the profile), so files
                    // a running program holds open or keeps writing (service logs) cannot stop the backup. Files the
                    // backup made itself (registry exports) and anything not in the snapshot are read live.
                    snapshotFallbackLogged = false;
                    var sourcesByFile = machine.Files.Select(f => new KeyValuePair<string, string>(f.Key, SnapshotSource(snapshots, f.Value, log))).ToList();
                    long extraBytes = 0; foreach (var file in sourcesByFile) try { extraBytes += ProgressTracker.Weight(new FileInfo(Fs(file.Value)).Length); } catch (Exception) { extraBytes += 1; }
                    if (progress != null) progress.Stage("Storing installed programs and app installers in the backup", extraBytes);
                    int unreadable = 0;
                    // Opens run ahead in parallel like the profile's (each open is scanned by endpoint protection;
                    // one at a time, 68,000 program files took 29 minutes). Archive writes stay in order.
                    using (var preparedExtras = prepareFiles == null ? null : prepareFiles(sourcesByFile.Select(f => f.Value).ToList()))
                    foreach (var file in sourcesByFile)
                    {
                        if (progress != null) progress.CheckCancellation();
                        try { package.Extras.Add(captureFile(file.Value, file.Key, file.Key, false, progress == null ? (Action<long>)null : progress.Add)); }
                        catch (ArchiveCaptureException ex)
                        {
                            // Only a file that could not be opened is skipped; the archive is untouched in that case.
                            if (!ex.BeforeEntry) throw;
                            unreadable++; log("WARNING: MACHINE ITEM: " + file.Key + " not stored (" + (ex.InnerException != null ? ex.InnerException.Message : ex.Message) + ").");
                        }
                    }
                    if (unreadable > 0) { package.Warnings.Add(unreadable + " installed-program file(s) could not be read and were not stored (see the log)."); log("WARNING: MACHINE ITEMS: " + unreadable + " file(s) could not be read and were left out; the rest of each program was stored."); }
                    log("Machine items stored at the start of the backup: " + package.Extras.Count + " file(s), " + (package.Extras.Sum(e => e.Length) / 1048576.0).ToString("N1") + " MiB.");
                    cleanup = machine.DisposeInBackground(log); machine = null;
                }
                if (progress != null) progress.AdvanceIfPlanned("Back up profiles and printers");
                bool networkPlanned = remote != null;
                string capturePhase =compress ? "Compressing and backing up profiles" : "Backing up profiles";
                if (progress != null) progress.Stage(capturePhase + (networkPlanned ? " with network delivery" : ""), checked(totalBytes * (networkPlanned ? 5 : captureFile==null?2:1)));
            foreach (var profile in selected)
            {
                var snapshot = sources[profile.Sid];
                var record = new ProfileRecord { Profile = profile, Files = new List<Entry>(), CaptureMethod = "VSS-ClientAccessible", SnapshotId = snapshot.Id, SnapshotUtc = snapshot.CreatedUtc }; package.Profiles.Add(record);
                List<string> skippedForProfile;
                if (skippedRegenerable.TryGetValue(profile.Sid, out skippedForProfile) && skippedForProfile.Count > 0) { record.SkippedRegenerable = skippedForProfile; log(profile.Account + ": skipped " + skippedForProfile.Count + " regenerable cache folders: " + String.Join("; ", skippedForProfile)); }
                List<string> skippedFilesForProfile;
                if (skippedRegenerableFiles.TryGetValue(profile.Sid, out skippedFilesForProfile) && skippedFilesForProfile.Count > 0) { record.SkippedRegenerableFiles = skippedFilesForProfile; long skippedBytes = 0; foreach (string item in skippedFilesForProfile) try { skippedBytes += new FileInfo(Inside(SnapshotSet.MapProfile(snapshot.Volume, snapshot.Device, profile.Path), item, false)).Length; } catch (Exception) { } log(profile.Account + ": skipped " + skippedFilesForProfile.Count + " Outlook offline mailbox cache file(s), " + (skippedBytes / 1073741824.0).ToString("N2") + " GiB (Outlook rebuilds them from the mail server; PST files are kept): " + String.Join("; ", skippedFilesForProfile)); }
                string snapshotProfile = SnapshotSet.MapProfile(snapshot.Volume, snapshot.Device, profile.Path);
                string sourceRoot = Fs(snapshotProfile).TrimEnd('\\') + "\\";
                log("Capturing " + profile.Account + " from snapshot " + snapshot.Id);
                try
                {
                    using(var preparedFiles=prepareFiles==null?null:prepareFiles(inventory[profile.Sid]))
                    foreach (string source in inventory[profile.Sid])
                    {
                        if (progress != null) progress.CheckCancellation();
                        string relative = source.Substring(sourceRoot.Length);
                        string stored = "profiles\\" + profile.Sid + "\\" + relative;
                        try
                        {
                            Entry entry = captureFile==null?BackupStorage.Capture(source, Inside(backup, stored), relative, compress, progress == null ? (Action<long>)null : progress.Add):captureFile(source,stored,relative,compress,progress==null?(Action<long>)null:progress.Add); record.Files.Add(entry);
                            log(profile.Account + ": " + relative);
                            if(progress!=null)progress.FileCompleted(relative);
                            if (remote != null && !networkFailed)
                            {
                                try { Mirror(backup, remote, BackupStorage.Transport(entry, stored), progress, entry.Length); }
                                catch (OperationCanceledException) { throw; }
                                catch (Exception ex) { networkFailed = true; log("NETWORK INTERRUPTED; local backup continues: " + ex.Message); }
                            }
                            else if (networkPlanned && progress != null) progress.Add(3 * ProgressTracker.Weight(entry.Length));
                        }
                        catch (OperationCanceledException) { throw; }
                        catch (CloudUnavailableException) { CloudCapture.Record(package,source,log); }
                        catch (ArchiveCaptureException) { throw; }
                        catch (Exception ex)
                        {
                            package.Issues.Add(source + ": " + ex.Message); log("CAPTURE FAILED: " + source + ": " + ex.Message);
                            if ((ex.HResult & 0xffff) == 123) throw new IOException("Snapshot path validation failed; stopped this profile instead of repeating the same invalid-path error for every file.", ex);
                        }
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch (ArchiveCaptureException) { throw; }
                catch (Exception ex) { package.Issues.Add(profile.Account + ": " + ex.Message); }
                Save(backup, package);
            }
            }
            }
            catch (Exception ex)
            {
                package.Issues.Add("Snapshot capture stopped: " + ex.Message);
                try { Save(backup, package); } catch (Exception saveError) { log("Could not save incomplete manifest: " + saveError.Message); }
                throw;
            }
            finally { if (machine != null) machine.Dispose(); }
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
            // The program working-file cleanup ran beside the profile capture; it has normally finished long before here.
            if (cleanup != null && !cleanup.Join(TimeSpan.FromMinutes(2))) log("Program collection working files are still being removed in the background.");
            CloudCapture.Summarize(package);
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
            log(package.Complete ? (captureFile==null?"Local backup COMPLETE and verified for included files.":"Profile capture complete; final archive verification still required.")+" Excluded links/placeholders: " + package.Exclusions.Count + ". Review manifest exclusions." : "Local backup INCOMPLETE. See manifest issues; restore is blocked.");
            foreach (string warning in package.Warnings) log((CloudCapture.IsSummary(warning) ? "NOTE: " : "WARNING: ") + warning);
            long originalBytes = package.Profiles.Sum(p => p.Files.Sum(e => e.Length));
            long storedBytes = package.Profiles.Sum(p => p.Files.Sum(e => e.Compressed ? e.StoredLength : e.Length));
            log("Profile data: " + (originalBytes / 1048576.0).ToString("N1") + " MiB original"+(captureFile==null?"; "+(storedBytes/1048576.0).ToString("N1")+" MiB stored.":"; compression is applied directly by the ZIP writer."));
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
            if(!String.Equals(package.Computer,Environment.MachineName,StringComparison.OrdinalIgnoreCase))throw new IOException("Repair printer capture must run on the original source PC: "+package.Computer);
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
                var tail=new StringBuilder();object tailGate=new object();
                DataReceivedEventHandler received=delegate(object s,DataReceivedEventArgs e){if(e.Data==null)return;lock(tailGate){tail.AppendLine(e.Data);if(tail.Length>8192)tail.Remove(0,tail.Length-8192);}log(e.Data);};
                process.OutputDataReceived += received;process.ErrorDataReceived += received;
                process.Start(); process.BeginOutputReadLine(); process.BeginErrorReadLine(); process.WaitForExit();
                if (process.ExitCode != 0) throw new IOException(System.IO.Path.GetFileName(file) + " failed with exit code " + process.ExitCode+Environment.NewLine+tail.ToString().Trim());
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
        // A profile Profile Wizard created moments earlier for this restore holds only Windows' blank default
        // profile, so after a successful restore its "recovery" copy is removed instead of left beside the user's folder.
        // Only the sibling "<root>.ProfileWizard-..." folder is touched; a failure leaves it and is only reported.
        internal static bool RemoveNewProfileLeftover(string root,string rollback,Action<string> log)
        {
            try{
                string parent=System.IO.Path.GetDirectoryName(root),name=System.IO.Path.GetFileName(rollback);
                if(!String.Equals(System.IO.Path.GetDirectoryName(rollback),parent,StringComparison.OrdinalIgnoreCase)||!name.StartsWith(System.IO.Path.GetFileName(root)+RetainedMarker,StringComparison.OrdinalIgnoreCase))throw new IOException("not the recovery folder of "+root);
                if(!Directory.Exists(Fs(rollback)))return true;
                if((File.GetAttributes(Fs(rollback))&FileAttributes.ReparsePoint)!=0)throw new IOException("the recovery folder is a link");
                var stack=new Stack<string>();var folders=new List<string>();stack.Push(Fs(rollback));
                while(stack.Count>0){
                    string dir=stack.Pop();folders.Add(dir);
                    foreach(string entry in Directory.GetFileSystemEntries(dir)){
                        var attributes=File.GetAttributes(entry);
                        if((attributes&FileAttributes.Directory)!=0&&(attributes&FileAttributes.ReparsePoint)==0){stack.Push(entry);continue;}
                        if((attributes&(FileAttributes.ReadOnly|FileAttributes.System|FileAttributes.Hidden))!=0)File.SetAttributes(entry,FileAttributes.Normal);
                        if((attributes&FileAttributes.Directory)!=0)Directory.Delete(entry,false);else File.Delete(entry);
                    }
                }
                for(int i=folders.Count-1;i>=0;i--){File.SetAttributes(folders[i],FileAttributes.Directory);Directory.Delete(folders[i],false);}
                log("Removed "+rollback+": the destination account was created for this restore, so that folder held only Windows' blank new profile.");
                return true;
            }catch(Exception error){log("NOTE: "+rollback+" (Windows' blank profile for the new account) could not be removed and can be deleted: "+error.Message);return false;}
        }
        public static void Restore(string folder, Dictionary<string, string> actions, Action<string> log, ProgressTracker progress = null, Dictionary<string,string> mappings = null,Action<Package> prepareDestinations=null,PackageLease verifiedSource=null,ICollection<string> newProfiles=null)
        {
            Package package = Read(folder);
            if (!package.Complete) throw new IOException("Restore is blocked: capture was incomplete.");
            if(verifiedSource!=null&&verifiedSource.MatchesVerified(folder))log("Using integrity verification completed during unpacking. Files are also checked while restoring.");else Verify(folder, package, log, progress);
            if(prepareDestinations!=null)prepareDestinations(package);
            // Validate every selected target before touching any destination profile.
            var targets = Profiles(); if(mappings!=null && mappings.Where(m=>actions.ContainsKey(m.Key)&&actions[m.Key]!="Skip").GroupBy(m=>m.Value).Any(g=>g.Count()>1))throw new IOException("Each source must map to a separate destination.");
            foreach (var record in package.Profiles)
            {
                string mode;
                if (!actions.TryGetValue(record.Profile.Sid, out mode) || mode == "Skip") continue;
                if (mode != "Merge" && mode != "Replace"&&mode!="Overwrite") throw new IOException("Unknown restore policy.");
                if (package.FoldersOnly && mode == "Replace") throw new IOException("Selected-folder backups support Merge only. Replacing a whole profile with a partial backup is blocked.");
                var target = targets.FirstOrDefault(p => p.Sid == (mappings != null && mappings.ContainsKey(record.Profile.Sid) ? mappings[record.Profile.Sid] : record.Profile.Sid));
                if (target == null) throw new IOException("Sign into " + record.Profile.Account + " on this PC once, then sign out before restoring.");
                bool stagedSameVolume=mode=="Replace"&&verifiedSource!=null&&verifiedSource.MatchesVerified(folder)&&record.Files.All(f=>!f.Compressed)&&String.Equals(VolumeRoot(folder),VolumeRoot(target.Path),StringComparison.OrdinalIgnoreCase);
                long required = checked((stagedSameVolume?0:record.Files.Sum(f => f.Length)) + 268435456);
                var disk = new DriveInfo(System.IO.Path.GetPathRoot(target.Path));
                if (disk.IsReady && disk.AvailableFreeSpace < required) throw new IOException("Insufficient restore space for " + target.Account);
                if(target!=null && mode=="Replace" && !ProfileRetarget.FreshAllowed(record,target))throw new IOException("Fresh profile restore of the same account needs its original profile folder; use Update existing files for another folder.");
                RestorePreflight.Validate(package,record,target,mode,folder);
                CheckTarget(folder, record.Profile, target, mode,RestorePreflight.MissingFolderRecovery(package,record,target,mode));
            }
            foreach (var record in package.Profiles)
            {
                string mode;
                if (!actions.TryGetValue(record.Profile.Sid, out mode) || mode == "Skip") { log("Skipped: " + record.Profile.Account); continue; }
                var target = Profiles().FirstOrDefault(p => p.Sid == (mappings != null && mappings.ContainsKey(record.Profile.Sid) ? mappings[record.Profile.Sid] : record.Profile.Sid));
                if(target!=null && mode=="Replace" && !ProfileRetarget.FreshAllowed(record,target))throw new IOException("Fresh profile restore of the same account needs its original profile folder; use Update existing files for another folder.");
                RestorePreflight.Validate(package,record,target,mode,folder);
                CheckTarget(folder, record.Profile, target, mode,RestorePreflight.MissingFolderRecovery(package,record,target,mode));
                if (progress != null) progress.Stage("Restoring " + target.Account, checked(record.Files.Sum(e => ProgressTracker.Weight(e.Length)) * 5),5);
                string root = System.IO.Path.GetFullPath(target.Path).TrimEnd('\\');
                string rollback = root + RetainedMarker + DateTime.UtcNow.ToString("yyyyMMddHHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8);
                EnsureNoLinks(root, root); EnsureNoLinks(rollback, rollback);
                bool publishedWhole=false;
                if (mode == "Replace")
                {
                    if(!Directory.Exists(Fs(root))){RestorePreflight.CreateMissingRoot(root,target.Sid);Directory.CreateDirectory(rollback);log("Recovered missing registered profile root with destination SID permissions: "+root+". No original root existed to move; sibling recovery folders remain untouched.");}
                    else {
                    var acl = Directory.GetAccessControl(root);
                    string staged=WholeFolderCandidate(folder,record,target,root,acl,verifiedSource,log);
                    log("Moving original profile to " + rollback);
                    Directory.Move(root, rollback);
                    if(staged!=null){
                        // Antivirus can briefly hold a handle inside a freshly written tree; retry a few times.
                        try{EnsureNoLinks(staged,staged);for(int attempt=1;;attempt++){try{Directory.Move(Fs(staged),Fs(root));break;}catch(IOException){if(attempt>=6||Directory.Exists(Fs(root)))throw;System.Threading.Thread.Sleep(500*attempt);}}publishedWhole=true;}
                        catch(IOException error){log("Whole-folder publish failed before any file changed; using per-file promotion instead: "+error.Message);}
                        catch(UnauthorizedAccessException error){log("Whole-folder publish was denied; using per-file promotion instead: "+error.Message);}
                    }
                    if(publishedWhole){
                        EnsureNoLinks(root,root);
                        // Children already inherit equivalent access; give the root itself the
                        // original's exact entries (including root-only ones) without walking them.
                        if(!StagedProfiles.SameAccess(acl,Directory.GetAccessControl(Fs(root),System.Security.AccessControl.AccessControlSections.Access))){try{StagedProfiles.SetRootAccessOnly(root,acl);}catch(IOException error){throw new IOException("The profile was published but its root permissions could not be finalized. Original recovery folder: "+rollback+". Use Retry permissions after signing the user out. "+error.Message,error);}log("Profile-root permissions set to the original folder's exact entries; contents keep their equivalent inherited access.");}
                        if(!StagedProfiles.SameAccess(acl,Directory.GetAccessControl(Fs(root),System.Security.AccessControl.AccessControlSections.Access)))throw new IOException("Published profile-root permissions differ from the retained original. Original recovery folder: "+rollback+". Use Retry permissions after signing the user out.");
                        log("Published the verified staged profile as "+root+" with one same-volume folder rename. Its files already carry the destination profile permissions and recorded timestamps.");
                    }
                    else CreateRestoredProfileRoot(root,acl);
                    log("Original profile retained at " + rollback);
                    }
                }
                else { Directory.CreateDirectory(rollback); log("Overwritten merge files will be backed up at " + rollback); }
                log("Recovery folder only (not another registered Windows profile): "+rollback+". Keep it until destination sign-in and data are checked.");
                if(publishedWhole)
                {
                    if(progress!=null)progress.Stage("Finalizing " + target.Account,1);
                    RecreateSkippedFolders(root,record,log);ProfileShellFixup.Apply(root,record.Files.Select(f=>f.Path),log);
                    if(ProfileRetarget.IsCrossAccount(record.Profile.Sid,target.Sid))ProfileRetarget.Apply(root,record.Profile.Path,record.Profile.Sid,target.Sid,StoreApps.FromNames(StoreApps.FamiliesFromPaths(record.Files.Select(f=>f.Path))).Select(a=>a.Family),log);
                    var flush=Stopwatch.StartNew();bool flushed=VerifiedStaging.FlushVolume(root);
                    log(flushed?"Destination volume flushed once in "+flush.Elapsed+".":"WARNING: The destination volume could not be flushed as a whole; Windows will write cached data normally. Keep the PC powered on for a minute before restarting.");
                    log("Permission pipeline: all "+record.Files.Count+" files inherited destination SID permissions from the published profile root; 0 files require the fallback pass.");
                    log("Restored " + target.Account + ". Retained backup: " + rollback);
                    if(newProfiles!=null&&newProfiles.Contains(target.Sid))RemoveNewProfileLeftover(root,rollback,log);
                    continue;
                }
                try
                {
                    var copiedFiles=new List<string>();var grantedFiles=new HashSet<string>(StringComparer.OrdinalIgnoreCase);RestoreFilesConcurrent(Inside(folder, "profiles\\" + record.Profile.Sid), root, rollback, record.Files, mode, log, progress,copiedFiles.Add,consumeVerifiedStaging:verifiedSource!=null&&verifiedSource.MatchesVerified(folder),destinationSid:target.Sid,permissionApplied:path=>grantedFiles.Add(path));RecreateSkippedFolders(root,record,log);ProfileShellFixup.Apply(root,record.Files.Select(f=>f.Path),log);if(mode=="Replace"&&ProfileRetarget.IsCrossAccount(record.Profile.Sid,target.Sid))ProfileRetarget.Apply(root,record.Profile.Path,record.Profile.Sid,target.Sid,StoreApps.FromNames(StoreApps.FamiliesFromPaths(record.Files.Select(f=>f.Path))).Select(a=>a.Family),log);var pendingPermissions=copiedFiles.Where(path=>!grantedFiles.Contains(path)).ToList();log("Permission pipeline: fused "+grantedFiles.Count+" promoted files received destination SID permissions on their existing handles; "+pendingPermissions.Count+" files require the fallback pass.");
                    if (progress != null) progress.Stage("Applying permissions for " + target.Account,pendingPermissions.Count,1,"files");
                    // Imported files inherit target profile access; grant the actual domain SID explicitly.
                    log("Applying profile permissions: " + root + " for " + target.Account);
                    if(!Directory.Exists(Fs(root)))throw new IOException("Destination profile folder disappeared before applying permissions: "+root);
                    try { ValidatePermissionTarget(Profiles().FirstOrDefault(p=>p.Sid==target.Sid),root);RestorePermissions.ApplyFiles(root,target.Sid,pendingPermissions,log,progress); }
                    catch(IOException error){throw new IOException("Permissions were not completed for "+root+". Original recovery folder: "+rollback+". Restored files are retained. After signing the destination user out, use Retry permissions; do not recopy the profile just to repair permissions. "+error.Message,error);}
                    log("Restored " + target.Account + ". Retained backup: " + rollback);
                    if(mode=="Replace"&&newProfiles!=null&&newProfiles.Contains(target.Sid))RemoveNewProfileLeftover(root,rollback,log);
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
        // Returns the staged profile folder when it can replace the destination root with one
        // rename: verified owned staging prepared with profile permissions, same SID and volume,
        // the destination's own protected ACL matching the staged one, and a listing-only check
        // that staging holds exactly the manifest's files. Otherwise null (per-file promotion).
        static string WholeFolderCandidate(string folder,ProfileRecord record,Profile target,string root,System.Security.AccessControl.DirectorySecurity original,PackageLease verifiedSource,Action<string> log)
        {
            if(verifiedSource==null||!verifiedSource.MatchesVerified(folder)||!verifiedSource.IsPublishable(record.Profile.Sid)||target.Sid!=record.Profile.Sid)return null;
            string staged=Inside(folder,"profiles\\"+record.Profile.Sid);
            if(!Directory.Exists(staged))return null;
            if(!String.Equals(VolumeRoot(staged),VolumeRoot(root),StringComparison.OrdinalIgnoreCase)){log("Whole-folder publish not used: staging and destination are on different volumes.");return null;}
            var stagedAccess=Directory.GetAccessControl(staged,System.Security.AccessControl.AccessControlSections.Access);
            if(!original.AreAccessRulesProtected){log("Whole-folder publish not used: the destination profile folder inherits permissions from its parent; files will be promoted individually and inherit them.");return null;}
            if(!StagedProfiles.ChildrenInheritSame(original,stagedAccess)){log("Whole-folder publish not used: the destination profile folder passes different permissions to its contents than staging received; files will be promoted individually and inherit them. Destination: "+original.GetSecurityDescriptorSddlForm(System.Security.AccessControl.AccessControlSections.Access)+" Staged: "+stagedAccess.GetSecurityDescriptorSddlForm(System.Security.AccessControl.AccessControlSections.Access));return null;}
            if(!StagedProfiles.GrantsFullControl(stagedAccess,target.Sid)){log("Whole-folder publish not used: destination profile permissions do not grant the user full control.");return null;}
            var clock=Stopwatch.StartNew();
            if(!StagedProfiles.Matches(staged,record.Files,log))return null;
            log("Staged profile matches the manifest exactly ("+record.Files.Count+" files, listing check "+clock.Elapsed+"); it will be published with one folder rename.");
            return staged;
        }
        internal static void RepairProfilePermissions(string sid,List<Entry> files,bool merge,Action<string> log,ProgressTracker progress)
        {
            var target=Profiles().FirstOrDefault(p=>p.Sid==sid&&!p.Special&&!p.Loaded);
            if(target==null||!Directory.Exists(Fs(target.Path)))throw new IOException("Permission repair requires an existing, signed-out destination profile.");
            EnsureNoLinks(target.Path,target.Path);if(progress!=null)progress.Stage("Applying permissions for "+target.Account);
            log("Permission repair only: "+target.Path+" for "+target.Account+". Matching backup files are checked; unrelated or newer destination files are left unchanged.");
            var matching=MatchingRestoreFiles(target.Path,files,merge,log,progress);
            if(matching.Count==0)throw new IOException("No destination files match this backup. No permissions were changed.");
            ValidatePermissionTarget(Profiles().FirstOrDefault(p=>p.Sid==sid),target.Path);
            if(progress!=null)progress.Stage("Applying matching-file permissions for "+target.Account,matching.Count,1,"files");
            RestorePermissions.ApplyFiles(target.Path,target.Sid,matching,log,progress);
            log("Profile permission repair completed. Matching file contents were checked; no files were recopied.");
        }
        internal static void ValidatePermissionTarget(Profile target,string expectedPath)
        {
            if(target==null||target.Loaded||target.Special||String.IsNullOrWhiteSpace(target.Path)||!String.Equals(Path.GetFullPath(target.Path).TrimEnd('\\'),Path.GetFullPath(expectedPath).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))throw new IOException("Permission repair stopped because the destination profile is active, protected, missing or registered to a different folder. Sign the destination user out and check its account link before retrying. Restored files and original recovery data are retained.");
        }
        sealed class PermissionMatch:IDisposable {internal bool Matches;internal string Reason;public void Dispose(){}}
        internal static bool PreservePermissionHives(Profile source,Profile target,bool foldersOnly)
        {
            return foldersOnly||source==null||target==null||source.Sid!=target.Sid||String.IsNullOrWhiteSpace(source.Path)||String.IsNullOrWhiteSpace(target.Path)||!String.Equals(Path.GetFullPath(source.Path).TrimEnd('\\'),Path.GetFullPath(target.Path).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase);
        }
        internal static List<string> MatchingRestoreFiles(string root,List<Entry> files,bool merge,Action<string> log,ProgressTracker progress=null)
        {
            var matching=new List<string>();int skipped=0;
            var entries=files.ToDictionary(f=>f.Path,StringComparer.OrdinalIgnoreCase);
            log("Permission repair comparison: "+files.Count+" entries; up to "+WorkerPolicy.Count+" concurrent read-only comparisons. Files will not be recopied.");
            if(progress!=null)progress.Stage("Checking matching files for permission repair",files.Sum(f=>ProgressTracker.Weight(f.Length)));
            using(var ahead=new PackageArchives.OpenAhead<PermissionMatch>(files.Select(f=>f.Path),delegate(string relative){
                if(progress!=null)progress.CheckCancellation();var file=entries[relative];long advanced=0;
                try{
                    if(merge&&IsHive(relative))return new PermissionMatch {Reason="preserved registry file"};
                    string path=Inside(root,relative);if(!File.Exists(Fs(path)))return new PermissionMatch {Reason=RestorePermissions.AuxiliaryHive(relative)!=null?"absent auxiliary registry file":"missing"};
                    if(new FileInfo(Fs(path)).Length!=file.Length)return new PermissionMatch {Reason="different size"};
                    string digest=Hash(path,delegate(long bytes){if(progress!=null){progress.CheckCancellation();progress.Add(bytes);}advanced+=bytes;});
                    return new PermissionMatch {Matches=digest==file.Sha256,Reason="different contents"};
                }catch(FileNotFoundException){return new PermissionMatch {Reason="disappeared during comparison"};}finally{if(progress!=null&&!progress.CancellationRequested)progress.Add(Math.Max(0,ProgressTracker.Weight(file.Length)-advanced));}
            },WorkerPolicy.Count))foreach(var file in files){if(progress!=null)progress.CheckCancellation();using(var match=ahead.Take(file.Path)){if(match.Matches)matching.Add(file.Path);else{skipped++;if(match.Reason!="preserved registry file")log("WARNING: Permission repair left unchanged ("+match.Reason+"): "+file.Path);}}}
            log("Permission repair scope: "+matching.Count+" matching backup files; "+skipped+" missing, changed or preserved files excluded.");return matching;
        }
        static void CheckTarget(string packageFolder, Profile source, Profile target, string mode,bool allowMissing=false)
        {
            if (target == null || target.Special || target.Loaded || (!allowMissing&&!Directory.Exists(Fs(target.Path)))) throw new IOException("Destination must be an existing, signed-out user profile: " + source.Account);
            string root = System.IO.Path.GetFullPath(target.Path).TrimEnd('\\') + "\\";
            string package = System.IO.Path.GetFullPath(packageFolder).TrimEnd('\\') + "\\";
            if (package.StartsWith(root, StringComparison.OrdinalIgnoreCase) || root.StartsWith(package, StringComparison.OrdinalIgnoreCase)) throw new IOException("Package and destination profile must be separate folders.");
            // Full hives may contain absolute profile paths. Do not silently import them to another location.
            if (mode == "Replace" && !ProfileRetarget.IsCrossAccount(source.Sid, target.Sid) && !String.Equals(System.IO.Path.GetFullPath(source.Path).TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                throw new IOException("Replace requires the same original and destination profile path. Use Merge for files when paths differ.");
            EnsureNoLinks(root, root);
        }
        public static bool IsHive(string relative)
        {
            string name = System.IO.Path.GetFileName(relative);
            return name.StartsWith("NTUSER.", StringComparison.OrdinalIgnoreCase) || name.StartsWith("UsrClass.dat", StringComparison.OrdinalIgnoreCase);
        }
        // Regenerable cache folders skipped at capture are recreated empty (inheriting the profile's
        // permissions), so applications that expect them, such as %TEMP%, find them at first sign-in.
        internal static void RecreateSkippedFolders(string root,ProfileRecord record,Action<string> log)
        {
            if(record.SkippedRegenerable==null||record.SkippedRegenerable.Count==0)return;int created=0;
            foreach(string folder in record.SkippedRegenerable){string path=Inside(root,folder);if(File.Exists(Fs(path)))continue;if(!Directory.Exists(Fs(path))){Directory.CreateDirectory(Fs(path));created++;}}
            log("Regenerable cache folders recreated empty: "+created+" of "+record.SkippedRegenerable.Count+" skipped at capture (applications rebuild their contents).");
        }
        internal static void CreateRestoredProfileRoot(string root,System.Security.AccessControl.DirectorySecurity original)
        {
            if(Directory.Exists(Fs(root)))throw new IOException("Restore root was recreated by another process; original profile remains in its recovery folder.");
            var access=new System.Security.AccessControl.DirectorySecurity();
            access.SetSecurityDescriptorBinaryForm(original.GetSecurityDescriptorBinaryForm(),System.Security.AccessControl.AccessControlSections.Access);
            Directory.CreateDirectory(Fs(root),access);
            string expected=original.GetSecurityDescriptorSddlForm(System.Security.AccessControl.AccessControlSections.Access),actual=Directory.GetAccessControl(Fs(root)).GetSecurityDescriptorSddlForm(System.Security.AccessControl.AccessControlSections.Access);
            if(!RestorePermissions.SameDirectoryAccess(expected,actual))throw new IOException("Destination profile-root permissions did not match the retained original. Restore stopped before copying files.");
        }
        public static void RestoreFiles(string storedRoot, string targetRoot, string rollback, List<Entry> files, string mode, Action<string> log, ProgressTracker progress = null,Action<string> restoredFile=null,bool consumeVerifiedStaging=false,string destinationSid=null,Action<string> permissionApplied=null)
        {
            foreach (var entry in files)
            {
                using (IDisposable cancellationScope = progress == null ? null : progress.FinishCurrentFile())
                {
                long reported=0;
                Action<long> advanced = progress == null ? (Action<long>)null : delegate(long bytes){progress.Add(bytes);reported+=bytes;};
                bool processed = false;
                try
                {
                if (mode != "Replace" && IsHive(entry.Path)) { log("Preserved destination registry hive: " + entry.Path); processed = true; continue; }
                string source = Inside(storedRoot, BackupStorage.StoredPath(entry.Path, entry)), target = Inside(targetRoot, entry.Path), recovery=null;
                if (mode != "Replace" && File.Exists(target))
                {
                    if (mode=="Merge"&&File.GetLastWriteTimeUtc(target).Ticks >= entry.ModifiedUtcTicks) { BackupStorage.VerifyPayload(source,entry,advanced);log("Kept destination version: " + entry.Path); processed = true; continue; }
                    // Already byte-for-byte what the backup holds (for example a restore over an earlier restore of
                    // the same backup): nothing to copy, so no recovery copy, write, read-back, flush or permission
                    // change. One read to hash it replaces all of that. Its existing permissions are already the
                    // destination profile's.
                    if(!String.IsNullOrEmpty(entry.Sha256)&&new FileInfo(Fs(target)).Length==entry.Length&&String.Equals(Hash(target,advanced),entry.Sha256,StringComparison.OrdinalIgnoreCase)){log(UnchangedPrefix+entry.Path);processed=true;continue;}
                    recovery=Inside(rollback,entry.Path);
                }
                bool promoted=consumeVerifiedStaging&&mode=="Replace"&&VerifiedStaging.TryRestore(source,target,entry,advanced,destinationSid);if(!promoted)BackupStorage.Restore(source, target, entry, advanced,recovery);if(promoted&&destinationSid!=null&&permissionApplied!=null)permissionApplied(entry.Path);if(restoredFile!=null)restoredFile(entry.Path); if(progress!=null)progress.FileCompleted(entry.Path); log("Restored: " + entry.Path);
                processed = true;
                }
                finally { if (processed && progress != null) progress.Add(Math.Max(0, 5 * ProgressTracker.Weight(entry.Length) - reported)); }
                }
            }
        }
        internal const string UnchangedPrefix="Unchanged (already identical): ";
        sealed class RestoredFileResult:IDisposable
        {
            internal readonly List<string> Messages=new List<string>(),Files=new List<string>(),Granted=new List<string>();
            public void Dispose(){}
        }
        internal static void RestoreFilesConcurrent(string storedRoot,string targetRoot,string rollback,List<Entry> files,string mode,Action<string> log,ProgressTracker progress=null,Action<string> restoredFile=null,int concurrency=0,bool consumeVerifiedStaging=false,string destinationSid=null,Action<string> permissionApplied=null)
        {
            if(concurrency==0)concurrency=WorkerPolicy.Count;
            if(concurrency<1||concurrency>WorkerPolicy.Maximum)throw new ArgumentOutOfRangeException("concurrency");
            var entries=files.ToDictionary(e=>e.Path,StringComparer.OrdinalIgnoreCase);
            var destinations=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var entry in files){Inside(storedRoot,BackupStorage.StoredPath(entry.Path,entry),false);if(!destinations.Add(Inside(targetRoot,entry.Path,false)))throw new IOException("Duplicate restore destination: "+entry.Path);Inside(rollback,entry.Path,false);}
            Action check=delegate{if(progress!=null&&progress.CancellationRequested)throw new OperationCanceledException("Cancelled by the operator. Completed files have been retained.");};
            check();
            if(consumeVerifiedStaging&&mode=="Replace"&&destinationSid!=null&&String.Equals(VolumeRoot(storedRoot),VolumeRoot(targetRoot),StringComparison.OrdinalIgnoreCase)){PromoteStagedBulk(storedRoot,targetRoot,rollback,files,entries,log,progress,restoredFile,concurrency,destinationSid,permissionApplied,check);return;}
            log("Restore pipeline: policy="+mode+"; up to "+concurrency+" concurrent files; manifest hashes, destination read-back, disk flushes and recovery copies remain enabled."+(consumeVerifiedStaging?" Same-volume new files may consume verified private staging without recopying payload data.":""));
            int unchanged=0;
            ConcurrentFiles.Run(files.Select(e=>e.Path),concurrency,delegate(string path){
                check();var result=new RestoredFileResult();
                RestoreFiles(storedRoot,targetRoot,rollback,new List<Entry>{entries[path]},mode,result.Messages.Add,progress,result.Files.Add,consumeVerifiedStaging,destinationSid,result.Granted.Add);return result;
            },delegate(RestoredFileResult result){foreach(string path in result.Granted)if(permissionApplied!=null)permissionApplied(path);foreach(string path in result.Files)if(restoredFile!=null)restoredFile(path);foreach(string message in result.Messages){if(message.StartsWith(UnchangedPrefix,StringComparison.Ordinal))unchanged++;else log(message);}},()=>progress!=null&&progress.CancellationRequested);
            check();
            if(unchanged>0)log("Files already identical to the backup and left as they are: "+unchanged+" of "+files.Count+" (each SHA-256 checked; not recopied).");
        }
        sealed class PromotedFile:IDisposable {internal string Path;internal bool Promoted;internal RestoredFileResult Fallback;public void Dispose(){}}
        // Fresh profile restore from verified same-volume staging into the newly created root.
        // Folders are created and link-checked once; each file is hash-verified once and moved
        // by handle with inherited permissions; one volume flush replaces per-file flushes.
        // Anything that cannot be promoted (compressed payloads, a pre-existing destination)
        // falls back to the original fully verified copy path for that file only.
        static void PromoteStagedBulk(string storedRoot,string targetRoot,string rollback,List<Entry> files,Dictionary<string,Entry> entries,Action<string> log,ProgressTracker progress,Action<string> restoredFile,int concurrency,string destinationSid,Action<string> permissionApplied,Action check)
        {
            var clock=Stopwatch.StartNew();
            log("Restore pipeline: policy=Replace (Fresh profile); bulk promotion of verified same-volume staging; up to "+concurrency+" concurrent files. Each payload is SHA-256 checked before publication and moved by handle with inherited destination permissions; folders are created once; the volume is flushed once at the end.");
            int folders=DirectoryPlan.Create(targetRoot,files.Select(f=>f.Path));EnsureNoLinks(storedRoot,storedRoot);
            log("Destination folders prepared: "+folders+" in "+clock.Elapsed+".");
            var identity=new SecurityIdentifier(destinationSid);byte[] sidBytes=new byte[identity.BinaryLength];identity.GetBinaryForm(sidBytes,0);var pinned=GCHandle.Alloc(sidBytes,GCHandleType.Pinned);
            int promoted=0,fallback=0;
            try{
                IntPtr sid=pinned.AddrOfPinnedObject();
                ConcurrentFiles.Run(files.Select(e=>e.Path),concurrency,delegate(string path){
                    check();var entry=entries[path];var item=new PromotedFile {Path=path};
                    using(IDisposable scope=progress==null?null:progress.FinishCurrentFile()){
                        long reported=0;Action<long> advanced=progress==null?(Action<long>)null:delegate(long bytes){progress.Add(bytes);reported+=bytes;};
                        string source=Inside(storedRoot,BackupStorage.StoredPath(entry.Path,entry),false),target=Inside(targetRoot,entry.Path,false);
                        if(VerifiedStaging.TryPromote(source,target,entry,advanced,sid)){item.Promoted=true;if(progress!=null){progress.FileCompleted(entry.Path);progress.Add(Math.Max(0,5*ProgressTracker.Weight(entry.Length)-reported));}}
                        else{
                            // Same per-file semantics as the standard pipeline (copy, verify, flush, permissions pass later).
                            item.Fallback=new RestoredFileResult();
                            RestoreFiles(storedRoot,targetRoot,rollback,new List<Entry>{entry},"Replace",item.Fallback.Messages.Add,progress,item.Fallback.Files.Add,false,null,null);
                        }
                    }
                    return item;
                },delegate(PromotedFile item){
                    if(item.Promoted){promoted++;if(permissionApplied!=null)permissionApplied(item.Path);if(restoredFile!=null)restoredFile(item.Path);}
                    else{fallback++;foreach(string p in item.Fallback.Files)if(restoredFile!=null)restoredFile(p);foreach(string message in item.Fallback.Messages)log(message);}
                },()=>progress!=null&&progress.CancellationRequested);
            }finally{pinned.Free();}
            check();
            var flush=Stopwatch.StartNew();bool flushed=VerifiedStaging.FlushVolume(targetRoot);
            log(flushed?"Destination volume flushed once in "+flush.Elapsed+".":"WARNING: The destination volume could not be flushed as a whole; Windows will write cached data normally. Keep the PC powered on for a minute before restarting.");
            log("Bulk promotion complete: "+promoted+" files moved by handle with destination permissions; "+fallback+" files used the verified copy fallback; "+clock.Elapsed+".");
        }
    }
}
