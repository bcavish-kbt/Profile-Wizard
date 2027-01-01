using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ProfileWizard;

static class CoreTests
{
    static int count;
    static readonly Action<string> Quiet = delegate { };
    static void Assert(bool value, string message) { if (!value) throw new Exception(message); count++; Console.WriteLine("PASS " + message); }
    static void Reject(Action action, string message) { bool rejected = false; try { action(); } catch (IOException) { rejected = true; } Assert(rejected, message); }
    static void Cancelled(Action action, string message) { bool cancelled = false; try { action(); } catch (OperationCanceledException) { cancelled = true; } Assert(cancelled, message); }
    static void Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--process-probe") { Console.WriteLine("CWD:" + Environment.CurrentDirectory); Console.WriteLine("ARGS:" + String.Join("|", args.Skip(1))); return; }
        string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "artifacts-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(root);
        // Keep test artifacts for inspection; these tests never call actual profile or printer mutation.
        string source = Path.Combine(root, "source"), packageRoot = Path.Combine(root, "package"), target = Path.Combine(root, "target"), rollback = Path.Combine(root, "rollback");
        Directory.CreateDirectory(source); Directory.CreateDirectory(packageRoot); Directory.CreateDirectory(target); Directory.CreateDirectory(rollback);
        Reject(delegate { Migration.Inside(root, "..\\escape"); }, "parent traversal rejected");
        Reject(delegate { Migration.Inside(root, "C:\\escape"); }, "absolute paths rejected");
        Reject(delegate { Migration.Inside(root, "file:stream"); }, "alternate data stream path rejected");
        string sid = "S-1-5-21-100-200-300-1001";
        string stored = Migration.Inside(packageRoot, "profiles\\" + sid);
        Directory.CreateDirectory(stored);
        File.WriteAllText(Path.Combine(source, "document.txt"), "old source version");
        File.SetLastWriteTimeUtc(Path.Combine(source, "document.txt"), DateTime.UtcNow.AddMinutes(-10));
        var entry = Migration.CopyVerified(Path.Combine(source, "document.txt"), Path.Combine(stored, "document.txt"), "document.txt");
        Assert(Migration.Hash(Path.Combine(stored, entry.Path)) == entry.Sha256, "copy hash matches source");
        Assert(File.GetLastWriteTimeUtc(Path.Combine(stored, entry.Path)).Ticks == entry.ModifiedUtcTicks, "copy preserves modification time");
        File.WriteAllText(Path.Combine(target, "document.txt.partial"), "must survive");
        Migration.CopyVerified(Path.Combine(source, "document.txt"), Path.Combine(target, "document.txt"), "document.txt");
        Assert(File.ReadAllText(Path.Combine(target, "document.txt.partial")) == "must survive", "temporary copy does not overwrite a neighboring user file");
        using (var locked = new FileStream(Path.Combine(source, "document.txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Reject(delegate { Migration.CopyVerified(Path.Combine(source, "document.txt"), Path.Combine(target, "locked.txt"), "locked.txt"); }, "locked source rejected");
        var package = new Package { Version = 1, Id = Guid.NewGuid().ToString("N"), Computer = "test", Complete = true, Issues = new List<string>(), Profiles = new List<ProfileRecord> { new ProfileRecord { Profile = new Profile { Sid = sid, Account = "TEST\\user", Path = "C:\\Users\\user" }, Files = new List<Entry> { entry } } } };
        Migration.Save(packageRoot, package);
        var read = Migration.Read(packageRoot);
        Migration.Verify(packageRoot, read, Quiet); Assert(read.Profiles.Count == 1, "manifest roundtrip and package verification");
        File.WriteAllText(Path.Combine(stored, entry.Path), "tampered");
        Reject(delegate { Migration.Verify(packageRoot, read, Quiet); }, "damaged package rejected before restore");bool preparedDestinations=false;Reject(delegate{Migration.Restore(packageRoot,new Dictionary<string,string>(),Quiet,null,null,delegate(Package verified){preparedDestinations=true;});},"damaged package blocks destination preparation");Assert(!preparedDestinations,"accounts and profiles cannot be prepared before backup integrity verification");
        Migration.CopyVerified(Path.Combine(source, "document.txt"), Path.Combine(stored, entry.Path), entry.Path);
        File.WriteAllText(Path.Combine(target, entry.Path), "new destination");
        var restoredScope=new List<string>();
        Migration.RestoreFiles(stored, target, rollback, read.Profiles[0].Files, "Merge", Quiet,null,restoredScope.Add); Assert(restoredScope.Count==0,"permission scope excludes kept destination versions");
        Assert(File.ReadAllText(Path.Combine(target, entry.Path)) == "new destination", "merge keeps newer destination file");
        File.SetLastWriteTimeUtc(Path.Combine(target, entry.Path), DateTime.UtcNow.AddHours(-1));
        Migration.RestoreFiles(stored, target, rollback, read.Profiles[0].Files, "Merge", Quiet,null,restoredScope.Add); Assert(restoredScope.SequenceEqual(new[]{entry.Path}),"permission scope includes only successfully restored files");
        Assert(File.ReadAllText(Path.Combine(target, entry.Path)) == "old source version", "merge restores newer source file");
        Assert(File.ReadAllText(Path.Combine(rollback, entry.Path)) == "new destination", "merge preserves overwritten file in rollback");
        File.WriteAllText(Path.Combine(source, "NTUSER.DAT"), "source hive");
        var hive = Migration.CopyVerified(Path.Combine(source, "NTUSER.DAT"), Path.Combine(stored, "NTUSER.DAT"), "NTUSER.DAT");
        File.WriteAllText(Path.Combine(target, "NTUSER.DAT"), "destination hive");
        Migration.RestoreFiles(stored, target, rollback, new List<Entry> { hive }, "Merge", Quiet);
        Assert(File.ReadAllText(Path.Combine(target, "NTUSER.DAT")) == "destination hive", "merge preserves destination registry hive");
        package.Complete = false; Migration.Save(packageRoot, package);
        Reject(delegate { Migration.Restore(packageRoot, new Dictionary<string, string>(), Quiet); }, "incomplete capture cannot restore");
        package.Profiles[0].Files.Add(entry); Migration.Save(packageRoot, package);
        Reject(delegate { Migration.Read(packageRoot); }, "duplicate package entries rejected");
        package.Profiles[0].Files = new List<Entry> { new Entry { Path = "..\\other-user\\document.txt", Length = 0, Sha256 = "invalid" } };
        Migration.Save(packageRoot, package);
        Reject(delegate { Migration.Read(packageRoot); }, "cross-profile path traversal rejected during package inspection");
        string longDirectory = Path.Combine(root, new string('a', 90), new string('b', 90), new string('c', 90));
        Directory.CreateDirectory(Migration.Fs(longDirectory));
        File.WriteAllText(Migration.Fs(Path.Combine(longDirectory, "long.txt")), "long path data");
        var longCopy = Migration.CopyVerified(Path.Combine(longDirectory, "long.txt"), Path.Combine(longDirectory, "copy.txt"), "copy.txt");
        Assert(longCopy.Sha256 == Migration.Hash(Path.Combine(longDirectory, "long.txt")), "paths longer than 260 characters copy and verify");
        int walked = 0; foreach (string file in Migration.Walk(longDirectory, Quiet)) walked++;
        Assert(walked == 2, "long-path directory enumeration finds included files");
        string device = "\\\\?\\GLOBALROOT\\Device\\HarddiskVolumeShadowCopy42";
        Assert(SnapshotSet.MapProfile("C:\\", device, "C:\\Users\\active") == device + "\\Users\\active", "active profile maps to its snapshot device");
        Assert(Migration.Fs(device + "\\Users\\active") == device + "\\Users\\active", "filesystem handling preserves VSS device paths");
        Assert(SnapshotSet.MapProfile("C:\\Mount\\", device, "C:\\Mount\\Users\\active") == device + "\\Users\\active", "mounted-volume paths map relative to the volume root");
        Reject(delegate { SnapshotSet.MapProfile("C:\\", device, "D:\\Users\\active"); }, "profile on another volume cannot use the wrong snapshot");
        Reject(delegate { SnapshotSet.MapProfile("C:\\Mount\\", device, "C:\\MountOther\\active"); }, "volume prefix lookalikes rejected");
        Reject(delegate { SnapshotSet.MapProfile("C:\\", "C:\\live-folder", "C:\\Users\\active"); }, "snapshot routing rejects a live-folder fallback");
        Reject(delegate { SnapshotSet.MapProfile("C:\\", device + "\\..\\live", "C:\\Users\\active"); }, "unexpected snapshot device suffix rejected");
        Assert(SnapshotSet.Error(1).Contains("administrator") && SnapshotSet.Error(6).Contains("storage"), "VSS failures give actionable explanations");
        Assert(ProgressStatus.Estimate(25, 100, TimeSpan.FromSeconds(10)) == TimeSpan.FromSeconds(30), "remaining-time estimate uses observed throughput");
        Assert(!ProgressStatus.Estimate(0, 100, TimeSpan.FromSeconds(10)).HasValue && !ProgressStatus.Estimate(1, -1, TimeSpan.FromSeconds(10)).HasValue, "unknown work and zero throughput have no invented ETA");
        Assert(ProgressStatus.Duration(TimeSpan.FromHours(26) + TimeSpan.FromSeconds(3)) == "26:00:03", "elapsed time does not wrap after 24 hours");
        var tracker = new ProgressTracker();
        Assert(!tracker.Snapshot().Percent.HasValue, "preparation has indeterminate progress");
        tracker.Stage("Copying", 100); tracker.Add(47);
        Assert(tracker.Snapshot().Percent == 47, "byte counters produce the expected percentage");
        tracker.Stop(false);
        Assert(tracker.Snapshot().Percent == 47 && tracker.Snapshot().Stage.StartsWith("Stopped"), "failed work retains its last progress rather than claiming completion");
        tracker = new ProgressTracker(); tracker.Stage("Copying", 100); tracker.Add(150);
        Assert(tracker.Snapshot().Percent == 100 && tracker.Snapshot().Completed == 100, "work counter clamps at its planned total");
        tracker.Stage("Verifying", 0);
        Assert(tracker.Snapshot().Percent == 100 && tracker.Snapshot().Remaining == TimeSpan.Zero, "empty work completes without division by zero");
        string large = Path.Combine(source, "large.bin"); File.WriteAllBytes(large, new byte[4 * 1024 * 1024 + 13]);
        long copiedUnits = 0; int notifications = 0;
        Migration.CopyVerified(large, Path.Combine(target, "large.bin"), "large.bin", delegate(long units) { copiedUnits += units; notifications++; });
        Assert(copiedUnits == new FileInfo(large).Length * 2 && notifications >= 10, "copy hashes source inline and verifies destination with two progress passes");
        File.WriteAllText(Path.Combine(source, "empty.txt"), ""); copiedUnits = 0;
        Migration.CopyVerified(Path.Combine(source, "empty.txt"), Path.Combine(target, "empty.txt"), "empty.txt", delegate(long units) { copiedUnits += units; });
        Assert(copiedUnits == 2, "empty files still advance both copy/verification passes");
        tracker = new ProgressTracker(); Migration.Verify(packageRoot, read, Quiet, tracker);
        Assert(tracker.Snapshot().Percent == 100 && tracker.Snapshot().Completed == Migration.PackageWeight(read), "package verification reports its full planned byte total");
        File.WriteAllText(Path.Combine(source, "vector.txt"), "abc");
        Assert(Migration.Hash(Path.Combine(source, "vector.txt")) == "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", "streaming hash matches the standard SHA-256 test vector");
        bool lockedDuringVerification = false; int passes = 0;
        var vectorCopy = Migration.CopyVerified(Path.Combine(source, "vector.txt"), Path.Combine(target, "vector-copy.txt"), "vector-copy.txt", delegate(long units)
        {
            passes++;
            if (passes == 2)
                try { using (var writer = new FileStream(Path.Combine(source, "vector.txt"), FileMode.Open, FileAccess.Write, FileShare.ReadWrite)) { } }
                catch (IOException) { lockedDuringVerification = true; }
        });
        Assert(lockedDuringVerification, "source remains protected against writes through destination verification");
        Assert(vectorCopy.Sha256 == "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", "inline copy digest independently matches the standard SHA-256 vector");
        var cancellation = new ProgressTracker(); cancellation.Stage("Copy", new FileInfo(large).Length * 2);
        string preserved = Path.Combine(target, "cancelled-copy.bin"); File.WriteAllText(preserved, "original destination");
        Cancelled(delegate
        {
            Migration.CopyVerified(large, preserved, "cancelled-copy.bin", delegate(long units) { cancellation.RequestCancel(); cancellation.Add(units); });
        }, "backup copy responds to cancellation within a large file");
        Assert(File.ReadAllText(preserved) == "original destination", "cancelled copy never publishes over the existing destination");
        Assert(Directory.GetFiles(target, ".pb-*.partial").Length == 0, "cancelled copy removes its own unpublished temporary file");
        Cancelled(delegate { foreach (string path in Migration.Walk(source, Quiet, cancellation)) { } }, "cancelled scan stops enumeration");
        Cancelled(delegate { Migration.Verify(packageRoot, read, Quiet, cancellation); }, "cancelled verification stops before reading package contents");
        var deferred = new ProgressTracker(); deferred.Stage("Restore", 10);
        using (deferred.FinishCurrentFile()) { deferred.RequestCancel(); deferred.Add(5); }
        Assert(deferred.Snapshot().Completed == 5, "restore completes progress accounting inside its current file");
        Cancelled(deferred.CheckCancellation, "restore observes pending cancellation after the current file");
        string restoreTarget = Path.Combine(root, "cancel-restore"), recovery = Path.Combine(root, "cancel-recovery");
        Directory.CreateDirectory(restoreTarget); Directory.CreateDirectory(recovery);
        var first = Migration.CopyVerified(Path.Combine(source, "vector.txt"), Path.Combine(stored, "first.txt"), "first.txt");
        var second = Migration.CopyVerified(Path.Combine(source, "vector.txt"), Path.Combine(stored, "second.txt"), "second.txt");
        File.WriteAllText(Path.Combine(restoreTarget, "first.txt"), "first original"); File.WriteAllText(Path.Combine(restoreTarget, "second.txt"), "second original");
        File.SetLastWriteTimeUtc(Path.Combine(restoreTarget, "first.txt"), DateTime.UtcNow.AddDays(-1)); File.SetLastWriteTimeUtc(Path.Combine(restoreTarget, "second.txt"), DateTime.UtcNow.AddDays(-1));
        var restoreProgress = new ProgressTracker(); restoreProgress.Stage("Restore", 30);
        Cancelled(delegate
        {
            Migration.RestoreFiles(stored, restoreTarget, recovery, new List<Entry> { first, second }, "Merge", delegate(string message) { if (message.StartsWith("Restored:")) restoreProgress.RequestCancel(); }, restoreProgress);
        }, "restore stops before the next file after cancellation");
        Assert(File.ReadAllText(Path.Combine(restoreTarget, "first.txt")) == "abc" && File.ReadAllText(Path.Combine(recovery, "first.txt")) == "first original", "cancelled restore retains the completed file and its recovery copy");
        Assert(File.ReadAllText(Path.Combine(restoreTarget, "second.txt")) == "second original", "cancelled restore leaves the next destination file untouched");
        string spacedFolder = Path.Combine(root, "backup folder with spaces"); Directory.CreateDirectory(spacedFolder);
        var toolOutput = new List<string>();
        Migration.Run(System.Reflection.Assembly.GetExecutingAssembly().Location, "--process-probe -b -f printers-relative.printerExport", delegate(string line) { lock (toolOutput) toolOutput.Add(line); }, null, spacedFolder);
        Assert(toolOutput.Contains("CWD:" + spacedFolder) && toolOutput.Contains("ARGS:-b|-f|printers-relative.printerExport"), "printer-style invocation keeps a spaced working directory out of command arguments");
        var legacy = new Package { Complete = false, Profiles = read.Profiles, Issues = new List<string> { "Printer export: old failure" } };
        Assert(Migration.PrinterOnlyFailure(legacy), "legacy printer-only failure is eligible for verified recovery");
        legacy.Issues.Add("Profile file: unreadable");
        Assert(!Migration.PrinterOnlyFailure(legacy), "profile copy errors cannot be reclassified as printer warnings");
        legacy.Profiles = new List<ProfileRecord>();
        Assert(!Migration.PrinterOnlyFailure(legacy), "missing profile records cannot be recovered as a printer-only failure");
        string blocked = Path.Combine(root, "blocked-recovery"); Directory.CreateDirectory(blocked);
        var blockedPackage = new Package { Version = 1, Id = Guid.NewGuid().ToString("N"), Complete = false, Profiles = read.Profiles, Issues = new List<string> { "Profile file: unreadable", "Printer export: failure" } };
        Migration.Save(blocked, blockedPackage);
        Reject(delegate { Migration.RetryPrinters(blocked, Quiet); }, "printer retry refuses a package with profile capture failures");
        string virtualRoot = "\\\\?\\GLOBALROOT\\Device\\HarddiskVolumeShadowCopy123";
        var checkedAncestors = new List<string>();
        Migration.CheckPathAncestors(virtualRoot + "\\Users\\test\\NTUSER.DAT", delegate(string path)
        {
            checkedAncestors.Add(path);
            if (path == virtualRoot) throw new IOException("Bare device root has invalid syntax.");
            return FileAttributes.Directory;
        });
        Assert(checkedAncestors.Last() == virtualRoot + "\\" && checkedAncestors.Count == 4, "snapshot ancestor checks use a trailing separator at the volume root and stop there");
        Reject(delegate { Migration.CheckPathAncestors(virtualRoot + "\\Users\\test\\NTUSER.DAT", delegate(string path) { return path.EndsWith("\\test") ? FileAttributes.ReparsePoint : FileAttributes.Directory; }); }, "snapshot boundary fix still rejects reparse points inside the profile");
        Assert(!Migration.SnapshotRoot(virtualRoot + "\\Users") && Migration.SnapshotRoot(virtualRoot + "\\"), "snapshot root detection distinguishes volume roots from profile descendants");
        Assert(Migration.CaptureFailureSummary(new Package { Issues = new List<string> { "specific path error" } }).Contains("specific path error"), "capture error dialog includes the actual cause");
        string compressedRoot = Path.Combine(root, "compressed backup"), compressedProfile = Path.Combine(compressedRoot, "profiles", sid);
        Directory.CreateDirectory(compressedProfile);
        long compressionWork = 0;
        var compressed = BackupStorage.Capture(large, Path.Combine(compressedProfile, "large.bin"), "large.bin", true, delegate(long units) { compressionWork += units; });
        Assert(compressed.Compressed && compressed.StoredLength < compressed.Length / 10, "compressible data is stored substantially smaller without a raw staging copy");
        Assert(compressionWork == compressed.Length * 2 && !File.Exists(Path.Combine(compressedProfile, "large.bin")), "compression reports capture and verification progress and keeps only the compressed payload");
        var emptyCompressed = BackupStorage.Capture(Path.Combine(source, "empty.txt"), Path.Combine(compressedProfile, "empty.txt"), "empty.txt", true, null);
        Assert(emptyCompressed.Compressed && emptyCompressed.StoredLength == 20, "empty files use a valid gzip member with the same collision-free storage mapping");
        var compressedPackage = new Package { Version = 2, Id = Guid.NewGuid().ToString("N"), Complete = true, Issues = new List<string>(), Profiles = new List<ProfileRecord> { new ProfileRecord { Profile = read.Profiles[0].Profile, Files = new List<Entry> { compressed, emptyCompressed } } } };
        Migration.Save(compressedRoot, compressedPackage);
        var compressedRead = Migration.Read(compressedRoot); Migration.Verify(compressedRoot, compressedRead, Quiet);
        Assert(compressedRead.Profiles[0].Files.Count == 2, "compressed manifest roundtrip verifies large and empty payloads");
        string expandedTarget = Path.Combine(root, "expanded"); Directory.CreateDirectory(expandedTarget);
        Migration.RestoreFiles(compressedProfile, expandedTarget, recovery, compressedRead.Profiles[0].Files, "Replace", Quiet);
        Assert(Migration.Hash(Path.Combine(expandedTarget, "large.bin")) == compressed.Sha256 && new FileInfo(Path.Combine(expandedTarget, "empty.txt")).Length == 0, "restore automatically expands compressed large and empty files with original hashes");
        var rawTransport = BackupStorage.Transport(compressed, "profiles\\" + sid + "\\large.bin");
        Assert(rawTransport.Path.EndsWith("large.bin.gz") && rawTransport.Length == compressed.StoredLength && rawTransport.Sha256 == compressed.StoredSha256, "network delivery uses compressed length and hash");
        string remoteRoot = Path.Combine(root, "simulated remote"); Directory.CreateDirectory(remoteRoot);
        foreach (var packed in compressedRead.Profiles[0].Files)
        {
            var transport = BackupStorage.Transport(packed, "profiles\\" + sid + "\\" + packed.Path);
            Migration.CopyVerified(Migration.Inside(compressedRoot, transport.Path), Migration.Inside(remoteRoot, transport.Path), transport.Path);
        }
        Migration.Save(remoteRoot, compressedRead); Migration.Verify(remoteRoot, Migration.Read(remoteRoot), Quiet);
        Assert(true, "simulated network copy of compressed payloads verifies without raw expansion");
        var mirror = typeof(Migration).GetMethod("Mirror", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        string mirrorRoot = Path.Combine(root, "mirror destination"); Directory.CreateDirectory(mirrorRoot);
        var networkProgress = new ProgressTracker(); networkProgress.Stage("Network", compressed.Length * 3);
        mirror.Invoke(null, new object[] { compressedRoot, mirrorRoot, rawTransport, networkProgress, compressed.Length });
        Assert(networkProgress.Snapshot().Completed == compressed.Length * 3 && Migration.Hash(Migration.Inside(mirrorRoot, rawTransport.Path)) == compressed.StoredSha256, "live compressed delivery maps wire bytes to the planned capture progress");
        networkProgress.Stage("Resume", compressed.Length * 3);
        mirror.Invoke(null, new object[] { compressedRoot, mirrorRoot, rawTransport, networkProgress, compressed.Length });
        Assert(networkProgress.Snapshot().Percent == 100, "resuming an already-present compressed payload credits its full work budget");
        var compressedCancel = new ProgressTracker(); compressedCancel.Stage("Compress", compressed.Length * 2);
        Cancelled(delegate { BackupStorage.Capture(large, Path.Combine(compressedProfile, "large.bin"), "large.bin", true, delegate(long units) { compressedCancel.RequestCancel(); compressedCancel.Add(units); }); }, "compression responds to cancellation within a large file");
        Assert(Migration.Hash(Path.Combine(compressedProfile, "large.bin.gz")) == compressed.StoredSha256 && Directory.GetFiles(compressedProfile, ".pb-*.partial").Length == 0, "cancelled compression preserves the previous payload and removes its temporary file");
        File.WriteAllText(Path.Combine(expandedTarget, "preserve.txt"), "original");
        var expandedCancel = new ProgressTracker(); expandedCancel.Stage("Expand", compressed.Length * 2);
        Cancelled(delegate { BackupStorage.Restore(Path.Combine(compressedProfile, "large.bin.gz"), Path.Combine(expandedTarget, "preserve.txt"), compressed, delegate(long units) { expandedCancel.RequestCancel(); expandedCancel.Add(units); }); }, "direct expansion supports cancellation");
        Assert(File.ReadAllText(Path.Combine(expandedTarget, "preserve.txt")) == "original" && Directory.GetFiles(expandedTarget, ".pb-*.partial").Length == 0, "cancelled expansion does not publish a partial file");
        var falseLength = new Entry { Path = compressed.Path, Length = 1, Compressed = true, StoredLength = compressed.StoredLength, Sha256 = compressed.Sha256, StoredSha256 = compressed.StoredSha256 };
        Reject(delegate { BackupStorage.Restore(Path.Combine(compressedProfile, "large.bin.gz"), Path.Combine(expandedTarget, "preserve.txt"), falseLength, null); }, "expansion refuses data larger than the manifest allows");
        byte[] corrupted = File.ReadAllBytes(Path.Combine(compressedProfile, "large.bin.gz")); corrupted[0] ^= 255; File.WriteAllBytes(Path.Combine(compressedProfile, "large.bin.gz"), corrupted);
        Reject(delegate { Migration.Verify(compressedRoot, compressedRead, Quiet); }, "damaged compressed payload fails verification");
        Reject(delegate { BackupStorage.Restore(Path.Combine(compressedProfile, "large.bin.gz"), Path.Combine(expandedTarget, "preserve.txt"), compressed, null); }, "damaged compressed payload cannot be restored");
        Assert(File.ReadAllText(Path.Combine(expandedTarget, "preserve.txt")) == "original", "failed compressed restoration preserves the destination");
        var namedGzip = BackupStorage.Capture(Path.Combine(source, "empty.txt"), Path.Combine(compressedProfile, "empty.txt.gz"), "empty.txt.gz", true, null);
        Assert(File.Exists(Path.Combine(compressedProfile, "empty.txt.gz")) && File.Exists(Path.Combine(compressedProfile, "empty.txt.gz.gz")), "source files ending in .gz do not collide with neighboring packed files");
        var namingProfiles = new List<Profile> { new Profile { Account = "SAMPLE-PC\\Administrator", Path = "C:\\Users\\Administrator" }, new Profile { Account = "EXAMPLE\\sampleuser", Path = "C:\\Users\\sampleuser" } };
        Assert(PackageArchives.FileName("SAMPLE-PC", namingProfiles) == "SAMPLE-PC-sampleuser-administrator.zip", "automatic name includes computer and selected profiles, with domain profiles first");
        Assert(!PackageArchives.FileName("PC/01", new Profile[] { new Profile { Account = "DOMAIN\\a:b" } }).Contains(":"), "automatic archive names sanitize invalid filename characters");
        Assert(PackageArchives.FileName("PC", new Profile[] { new Profile { Account = "DOMAIN\\" + new string('x', 250) } }).Length < 180, "long archive names are bounded with a stable suffix");
        var staging = new PackageLease(Path.Combine(root, "archive work"), Quiet);
        var archivePlain = Migration.CopyVerified(Path.Combine(source, "vector.txt"), Migration.Inside(staging.Root, "profiles\\" + sid + "\\Documents\\note.txt"), "Documents\\note.txt");
        var archiveCompressed = BackupStorage.Capture(large, Migration.Inside(staging.Root, "profiles\\" + sid + "\\cache.bin"), "cache.bin", true, null);
        var archivePackage = new Package { Version = 2, Id = Guid.NewGuid().ToString("N"), Computer = "SAMPLE-PC", Complete = true, Issues = new List<string>(), Profiles = new List<ProfileRecord> { new ProfileRecord { Profile = read.Profiles[0].Profile, Files = new List<Entry> { archivePlain, archiveCompressed } } } };
        Migration.Save(staging.Root, archivePackage);
        string zipOutput = Path.Combine(root, "SAMPLE-PC-sampleuser-administrator.zip");
        PackageArchives.Pack(staging.Root, zipOutput, Quiet);
        PackageArchives.Verify(zipOutput, Quiet);
        Assert(PackageArchives.Read(zipOutput).Profiles[0].Files.Count == 2, "ZIP packaging and direct inspection preserve plain and compressed payload records");
        string openedRoot;
        using (var opened = PackageArchives.Open(zipOutput, Quiet))
        {
            openedRoot = opened.Root; Migration.Verify(opened.Root, Migration.Read(opened.Root), Quiet);
            string archiveRestore = Path.Combine(root, "archive restore"); Directory.CreateDirectory(archiveRestore);
            Migration.RestoreFiles(Migration.Inside(opened.Root, "profiles\\" + sid), archiveRestore, recovery, archivePackage.Profiles[0].Files, "Replace", Quiet);
            Assert(File.ReadAllText(Path.Combine(archiveRestore, "Documents", "note.txt")) == "abc" && Migration.Hash(Path.Combine(archiveRestore, "cache.bin")) == archiveCompressed.Sha256, "ZIP can be opened and restored with original data and hashes");
        }
        Assert(!Directory.Exists(openedRoot), "ZIP extraction working files are cleaned after use");
        Assert(Path.GetFileName(PackageArchives.Available(root, Path.GetFileName(zipOutput))) == "SAMPLE-PC-sampleuser-administrator (2).zip", "existing archive names receive a numbered suffix");
        string originalZipHash = Migration.Hash(zipOutput);
        Reject(delegate { PackageArchives.Pack(staging.Root, zipOutput, Quiet); }, "packing never overwrites an existing archive");
        Assert(Migration.Hash(zipOutput) == originalZipHash, "existing archive remains intact after a name collision");
        string cancelledZip = Path.Combine(root, "cancelled.zip"); var packingCancel = new ProgressTracker();
        Cancelled(delegate { PackageArchives.Pack(staging.Root, cancelledZip, delegate(string message) { if (message.Contains("contents verified")) packingCancel.RequestCancel(); }, packingCancel); }, "cancellation before ZIP publication leaves the source package intact");
        Assert(!File.Exists(cancelledZip) && Directory.GetFiles(root, "cancelled.zip.*.partial").Length == 0 && Directory.Exists(staging.Root), "cancelled ZIP removes only its unpublished output");
        string maliciousZip = Path.Combine(root, "traversal.zip"); File.Copy(zipOutput, maliciousZip);
        using (var file = new FileStream(maliciousZip, FileMode.Open, FileAccess.ReadWrite))
        using (var zip = new System.IO.Compression.ZipArchive(file, System.IO.Compression.ZipArchiveMode.Update))
        using (var writer = new StreamWriter(zip.CreateEntry("../escape.txt").Open())) writer.Write("escape");
        Reject(delegate { using (var opened = PackageArchives.Open(maliciousZip, Quiet)) { } }, "ZIP extraction rejects directory traversal before writing payloads");
        Assert(!File.Exists(Path.Combine(root, "escape.txt")), "malicious ZIP cannot write outside its working folder");
        string duplicateZip = Path.Combine(root, "duplicate.zip"); File.Copy(zipOutput, duplicateZip);
        using (var file = new FileStream(duplicateZip, FileMode.Open, FileAccess.ReadWrite))
        using (var zip = new System.IO.Compression.ZipArchive(file, System.IO.Compression.ZipArchiveMode.Update))
        using (var writer = new StreamWriter(zip.CreateEntry("MANIFEST.JSON").Open())) writer.Write("{}");
        Reject(delegate { PackageArchives.Verify(duplicateZip, Quiet); }, "case-insensitive duplicate ZIP entries are rejected");
        string damagedZip = Path.Combine(root, "damaged.zip"); File.Copy(zipOutput, damagedZip);
        using (var file = new FileStream(damagedZip, FileMode.Open, FileAccess.ReadWrite))
        using (var zip = new System.IO.Compression.ZipArchive(file, System.IO.Compression.ZipArchiveMode.Update))
        {
            string entryPath = "profiles/" + sid + "/Documents/note.txt"; zip.GetEntry(entryPath).Delete();
            using (var writer = new StreamWriter(zip.CreateEntry(entryPath).Open(), new System.Text.UTF8Encoding(false))) writer.Write("bad");
        }
        Reject(delegate { PackageArchives.Verify(damagedZip, Quiet); }, "ZIP verification detects payload corruption");
        string stagingPath = staging.Root; staging.Dispose(); Assert(!Directory.Exists(stagingPath), "owned capture working folder is removed after successful packing");
        string scopeRoot = Path.Combine(root, "scope-user");
        Directory.CreateDirectory(Path.Combine(scopeRoot, "Documents", "Nested")); Directory.CreateDirectory(Path.Combine(scopeRoot, "AppData"));
        File.WriteAllText(Path.Combine(scopeRoot, "Documents", "Nested", "include.txt"), "selected");
        File.WriteAllText(Path.Combine(scopeRoot, "AppData", "exclude.txt"), "unselected"); File.WriteAllText(Path.Combine(scopeRoot, "NTUSER.DAT"), "hive");
        var scoped = Migration.CaptureFiles(scopeRoot, new List<string> { "Documents", "Documents\\Nested" }, Quiet).ToList();
        Assert(scoped.Count == 1 && scoped[0].EndsWith("include.txt"), "selected-folder scan excludes unselected areas and deduplicates nested choices");
        Reject(delegate { Migration.CaptureFiles(scopeRoot, new List<string> { "..\\" }, Quiet).ToList(); }, "folder selection cannot escape the profile");
        Reject(delegate { Migration.CaptureFiles(scopeRoot, new List<string>(), Quiet).ToList(); }, "empty folder selections cannot become a full capture");
        Reject(delegate { Migration.CaptureFiles(scopeRoot, new List<string> { "Missing" }, Quiet).ToList(); }, "disappeared selections fail instead of silently widening capture");
        Assert(Migration.ExcludedProfile(new Profile { Account = "EXAMPLE\\TechDesk", Path = "C:\\Users\\TechDesk" }, "tech*;admin*"), "preset exclusions protect tech names regardless of case or domain");
        Assert(Migration.ExcludedProfile(new Profile { Account = "PC\\Administrator" }, "tech*;admin*;administrator"), "preset exclusions protect Administrator");
        Assert(Migration.ExcludedProfile(new Profile { Account = "EXAMPLE\\support12" }, "EXAMPLE\\support??"), "custom qualified wildcard exclusions match the intended domain");
        Assert(!Migration.ExcludedProfile(new Profile { Account = "OTHER\\support12" }, "EXAMPLE\\support??"), "qualified exclusion does not accidentally match another domain");
        Assert(Migration.ExcludedProfile(new Profile { Account = "S-1-5-21-123", Path = "C:\\Users\\admin.old" }, "admin*"), "folder name exclusion protects unresolved accounts");
        Assert(!Migration.ExcludedProfile(new Profile { Account = "EXAMPLE\\student12", Path = "C:\\Users\\student12" }, "tech*;admin*"), "ordinary student remains eligible under preset rules");
        StreamingTests.Run(root);GuidedTests.Run(root);NextVersionTests.Run(root,zipOutput);ReliabilityTests.Run(root,zipOutput);PrinterPresetTests.Run(root);InfPrinterTests.Run(root); Console.WriteLine(count + " existing checks passed. Test artifacts: " + root);
    }
}
