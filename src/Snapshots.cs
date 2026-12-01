using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;

namespace ProfileBridge
{
    public sealed class SnapshotInfo
    {
        public string Id { get; set; }
        public string Volume { get; set; }
        public string Device { get; set; }
        public string CreatedUtc { get; set; }
    }

    // Owns only the snapshots created for this capture; never deletes other restore points.
    public sealed class SnapshotSet : IDisposable
    {
        readonly Dictionary<string, SnapshotInfo> volumes = new Dictionary<string, SnapshotInfo>(StringComparer.OrdinalIgnoreCase);
        readonly Action<string> log;
        public SnapshotSet(Action<string> log) { this.log = log; }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool GetVolumePathName(string file, StringBuilder volume, uint size);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        static extern int RegOpenKeyEx(IntPtr root, string subkey, uint options, int access, out IntPtr key);
        [DllImport("advapi32.dll")]
        static extern int RegFlushKey(IntPtr key);
        [DllImport("advapi32.dll")]
        static extern int RegCloseKey(IntPtr key);

        public static void FlushUserHives(Profile profile)
        {
            FlushHive(profile.Sid, profile.Loaded);
            FlushHive(profile.Sid + "_Classes", false);
        }
        static void FlushHive(string name, bool required)
        {
            IntPtr key;
            int status = RegOpenKeyEx(new IntPtr(unchecked((int)0x80000003)), name, 0, 1, out key); // HKEY_USERS / KEY_QUERY_VALUE
            if (status == 2 && !required) return;
            if (status != 0) throw new IOException("Cannot open user registry hive " + name + ": " + new Win32Exception(status).Message);
            try
            {
                status = RegFlushKey(key);
                if (status != 0) throw new IOException("Cannot flush user registry hive " + name + ": " + new Win32Exception(status).Message);
            }
            finally { RegCloseKey(key); }
        }

        public SnapshotInfo Prepare(string profilePath)
        {
            string full = Path.GetFullPath(profilePath);
            if (full.StartsWith("\\\\", StringComparison.Ordinal)) throw new IOException("Snapshot capture requires a local profile volume: " + full);
            Migration.EnsureNoLinks(full, full);
            var buffer = new StringBuilder(1024);
            if (!GetVolumePathName(full, buffer, (uint)buffer.Capacity)) throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot locate profile volume: " + full);
            string volume = buffer.ToString();
            SnapshotInfo existing;
            if (volumes.TryGetValue(volume, out existing)) return existing;
            log("Creating VSS snapshot for " + volume + " (users can remain signed in).");
            using (var type = new ManagementClass("root\\cimv2", "Win32_ShadowCopy", null))
            using (var input = type.GetMethodParameters("Create"))
            {
                input["Volume"] = volume;
                // Read-only filesystem snapshot. No claim that open applications participate in VSS.
                input["Context"] = "ClientAccessible";
                using (var output = type.InvokeMethod("Create", input, null))
                {
                    uint result = Convert.ToUInt32(output["ReturnValue"]);
                    if (result != 0) throw new IOException("VSS snapshot failed for " + volume + " (code " + result + ": " + Error(result) + "). Capture stopped; no live-file fallback was used.");
                    string id = Convert.ToString(output["ShadowID"]);
                    Guid parsed;
                    if (!Guid.TryParse(id, out parsed)) throw new IOException("VSS returned an invalid snapshot ID.");
                    var snapshot = new SnapshotInfo { Id = parsed.ToString("B"), Volume = volume, CreatedUtc = DateTime.UtcNow.ToString("o") };
                    // Register ownership before reading metadata so disposal covers metadata failures too.
                    volumes.Add(volume, snapshot);
                    using (var shadow = Open(snapshot.Id))
                    {
                        shadow.Get(); snapshot.Device = Convert.ToString(shadow["DeviceObject"]);
                    }
                    MapProfile(volume, snapshot.Device, full); // Validate the provider's device before use.
                    log("Snapshot ready: " + snapshot.Id);
                    return snapshot;
                }
            }
        }
        static ManagementObject Open(string id)
        {
            Guid parsed = Guid.Parse(id);
            return new ManagementObject("root\\cimv2", "Win32_ShadowCopy.ID=\"" + parsed.ToString("B") + "\"", null);
        }
        public static string MapProfile(string volume, string device, string profilePath)
        {
            const string prefix = "\\\\?\\GLOBALROOT\\Device\\HarddiskVolumeShadowCopy";
            if (String.IsNullOrEmpty(device) || !device.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new IOException("Unexpected VSS device path.");
            string suffix = device.Substring(prefix.Length).TrimEnd('\\');
            uint number;
            if (!UInt32.TryParse(suffix, out number) || number == 0) throw new IOException("Unexpected VSS device number.");
            string root = Path.GetFullPath(volume).TrimEnd('\\') + "\\";
            string full = Path.GetFullPath(profilePath).TrimEnd('\\');
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new IOException("Profile is outside its snapshot volume.");
            // Refuse ambiguous path components even on extended device paths.
            string relative = full.Substring(root.Length);
            foreach (string part in relative.Split('\\')) if (part == "." || part == "..") throw new IOException("Invalid snapshot-relative profile path.");
            return device.TrimEnd('\\') + "\\" + relative;
        }
        public void Dispose()
        {
            foreach (var snapshot in volumes.Values)
            {
                try { using (var shadow = Open(snapshot.Id)) shadow.Delete(); log("Released VSS snapshot " + snapshot.Id); }
                catch (Exception ex) { log("SNAPSHOT CLEANUP FAILED for " + snapshot.Id + ": " + ex.Message + ". Remove this specific snapshot manually after capture; other snapshots were not touched."); }
            }
            volumes.Clear();
        }
        public static string Error(uint code)
        {
            string[] errors = { "success", "access denied; run as administrator", "invalid argument", "volume not found", "unsupported volume", "unsupported snapshot context", "insufficient shadow storage", "volume in use", "snapshot limit reached", "another snapshot operation is running", "provider veto", "provider not registered", "provider failure", "unknown error" };
            return code < errors.Length ? errors[code] : "unknown provider error";
        }
    }
}
