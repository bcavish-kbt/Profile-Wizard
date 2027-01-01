using System;
using System.IO;
using System.Security.Principal;
using System.Text;
using ProfileWizard;

static class VssIntegration
{
    static int Main()
    {
        using (var writer = new StreamWriter(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "vss-elevated-result.log"), false))
        {
            writer.AutoFlush = true; Console.SetOut(writer);
            try { Run(); return 0; }
            catch (Exception ex) { Console.WriteLine(ex.ToString()); return 1; }
        }
    }
    static void Run()
    {
        if (!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
            throw new InvalidOperationException("Run from an elevated PowerShell window. This test creates and removes a VSS snapshot of the test volume.");
        string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "vss-test-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(root);
        string live = Path.Combine(root, "locked.txt");
        using (var file = new FileStream(live, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
        {
            byte[] before = Encoding.UTF8.GetBytes("saved before snapshot"); file.Write(before, 0, before.Length); file.Flush(true);
            using (var snapshots = new SnapshotSet(Console.WriteLine))
            {
                var snapshot = snapshots.Prepare(root);
                if (snapshots.Prepare(root).Id != snapshot.Id) throw new Exception("Snapshot was not reused for the same volume.");
                byte[] after = Encoding.UTF8.GetBytes("changed after snapshot"); file.Position = 0; file.SetLength(0); file.Write(after, 0, after.Length); file.Flush(true);
                string frozen = Path.Combine(SnapshotSet.MapProfile(snapshot.Volume, snapshot.Device, root), "locked.txt");
                string copy = Path.Combine(root, "snapshot-copy.txt");
                Migration.CopyVerified(frozen, copy, "locked.txt");
                if (File.ReadAllText(copy) != "saved before snapshot") throw new Exception("Capture did not read the frozen version of the locked file.");
                Console.WriteLine("PASS: snapshot reads frozen contents while the live file remains exclusively locked and modified.");
            }
        }
        Console.WriteLine("Synthetic files retained at " + root + ". Review log for snapshot cleanup status.");
    }
}
