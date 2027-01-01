using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Drawing;
using System.Linq;
using System.Management;
using System.Windows.Forms;

namespace ProfileWizard
{
    internal sealed class BitLockerVolume
    {
        public string Drive, DeviceId; public int Protection = -1, Conversion = -1, Method = -1; public double Percent = -1;
        public List<string> RecoveryIds = new List<string>();
    }
    internal sealed class BitLockerKeyBackup { public string Where; public bool Succeeded; public DateTime When; }

    // Read-only BitLocker check for the Tools page: encryption and protection for each drive, its recovery key IDs, and
    // whether Windows recorded backing the recovery key up to Entra ID or Active Directory. Nothing is changed. A
    // recovery key is shown only when asked for, and is never written to Output, the session log or a report.
    internal static class BitLockerCheck
    {
        const string Namespace = @"root\CIMV2\Security\MicrosoftVolumeEncryption";
        internal const string LogName = "Microsoft-Windows-BitLocker/BitLocker Management";
        // Replaceable for tests (reading BitLocker needs administrator rights).
        internal static Func<List<BitLockerVolume>> ReadVolumes = Volumes;
        internal static Func<List<BitLockerKeyBackup>> ReadBackups = Backups;
        internal static Func<string, string, string> ReadRecoveryKey = RecoveryKey;

        static List<BitLockerVolume> Volumes()
        {
            var list = new List<BitLockerVolume>();
            using (var searcher = new ManagementObjectSearcher(new ManagementScope(Namespace), new ObjectQuery("SELECT * FROM Win32_EncryptableVolume")))
                foreach (ManagementObject volume in searcher.Get())
                    using (volume)
                    {
                        var item = new BitLockerVolume { Drive = Convert.ToString(volume["DriveLetter"]), DeviceId = Convert.ToString(volume["DeviceID"]) };
                        if (String.IsNullOrEmpty(item.Drive)) continue;   // recovery and system partitions without a letter
                        try { item.Protection = Convert.ToInt32(volume["ProtectionStatus"]); } catch (Exception) { }
                        try { var result = volume.InvokeMethod("GetConversionStatus", null, null); item.Conversion = Convert.ToInt32(result["ConversionStatus"]); item.Percent = Convert.ToDouble(result["EncryptionPercentage"]); } catch (Exception) { }
                        try { var result = volume.InvokeMethod("GetEncryptionMethod", null, null); item.Method = Convert.ToInt32(result["EncryptionMethod"]); } catch (Exception) { }
                        try
                        {
                            var input = volume.GetMethodParameters("GetKeyProtectors"); input["KeyProtectorType"] = 3;   // numerical password = recovery key
                            var result = volume.InvokeMethod("GetKeyProtectors", input, null); var ids = result["VolumeKeyProtectorID"] as string[];
                            if (ids != null) item.RecoveryIds.AddRange(ids);
                        }
                        catch (Exception) { }
                        list.Add(item);
                    }
            return list.OrderBy(v => v.Drive, StringComparer.OrdinalIgnoreCase).ToList();
        }
        static string RecoveryKey(string deviceId, string protectorId)
        {
            using (var searcher = new ManagementObjectSearcher(new ManagementScope(Namespace), new ObjectQuery("SELECT * FROM Win32_EncryptableVolume")))
                foreach (ManagementObject volume in searcher.Get())
                    using (volume)
                    {
                        if (!String.Equals(Convert.ToString(volume["DeviceID"]), deviceId, StringComparison.OrdinalIgnoreCase)) continue;
                        var input = volume.GetMethodParameters("GetKeyProtectorNumericalPassword"); input["VolumeKeyProtectorID"] = protectorId;
                        var result = volume.InvokeMethod("GetKeyProtectorNumericalPassword", input, null);
                        if (Convert.ToUInt32(result["ReturnValue"]) != 0) throw new InvalidOperationException("Windows did not return the recovery key (code 0x" + Convert.ToUInt32(result["ReturnValue"]).ToString("X8") + ").");
                        return Convert.ToString(result["NumericalPassword"]);
                    }
            throw new InvalidOperationException("The drive was not found again.");
        }
        // Windows logs 845/846 for a recovery key backup to Entra ID (succeeded/failed) and 784/785 for Active Directory.
        static List<BitLockerKeyBackup> Backups()
        {
            var list = new List<BitLockerKeyBackup>();
            var query = new EventLogQuery(LogName, PathType.LogName, "*[System[(EventID=845 or EventID=846 or EventID=784 or EventID=785)]]") { ReverseDirection = true };
            using (var reader = new EventLogReader(query))
                for (EventRecord record = reader.ReadEvent(); record != null && list.Count < 50; record = reader.ReadEvent())
                    using (record)
                    {
                        int id = record.Id;
                        list.Add(new BitLockerKeyBackup { Where = id == 845 || id == 846 ? "Entra ID" : "Active Directory", Succeeded = id == 845 || id == 784, When = record.TimeCreated ?? DateTime.MinValue });
                    }
            return list;
        }

        // ---------- plain-language descriptions ----------
        internal static string State(BitLockerVolume v)
        {
            switch (v.Conversion)
            {
                case 0: return "Not encrypted";
                case 1: return v.Protection == 0 ? "Encrypted, but protection is SUSPENDED" : v.Protection == 2 ? "Encrypted (locked)" : "Encrypted, protection on";
                case 2: return "Encrypting… " + Percent(v);
                case 3: return "Decrypting… " + Percent(v);
                case 4: return "Encryption paused at " + Percent(v);
                case 5: return "Decryption paused at " + Percent(v);
                default: return v.Protection == 1 ? "Protection on" : v.Protection == 0 ? "Protection off" : "Status unknown";
            }
        }
        static string Percent(BitLockerVolume v) { return v.Percent < 0 ? "" : Math.Round(v.Percent).ToString("0") + "%"; }
        internal static string Method(int method)
        {
            switch (method)
            {
                case 1: return "AES 128 with diffuser"; case 2: return "AES 256 with diffuser"; case 3: return "AES 128"; case 4: return "AES 256";
                case 5: return "hardware encryption"; case 6: return "XTS-AES 128"; case 7: return "XTS-AES 256"; default: return null;
            }
        }
        // The newest record for each place the key can be backed up to.
        internal static List<string> BackupLines(List<BitLockerKeyBackup> backups)
        {
            var lines = new List<string>();
            foreach (var place in new[] { "Entra ID", "Active Directory" })
            {
                var latest = backups.Where(b => b.Where == place).OrderByDescending(b => b.When).FirstOrDefault();
                if (latest == null) continue;
                lines.Add(latest.Succeeded ? "Recovery key backed up to " + place + " on " + latest.When.ToString("MMM d, yyyy h:mm tt") : "Backing up the recovery key to " + place + " FAILED on " + latest.When.ToString("MMM d, yyyy h:mm tt"));
            }
            if (lines.Count == 0) lines.Add("No recovery key backup is recorded in this PC's BitLocker log. The log only keeps recent entries, so an older backup may still exist: check Entra ID or Active Directory before relying on it.");
            return lines;
        }
        // One line per drive for Output (never includes a recovery key).
        internal static string Summary(List<BitLockerVolume> volumes, List<BitLockerKeyBackup> backups)
        {
            return "BitLocker check (read-only): " + String.Join("; ", volumes.Select(v => v.Drive + " " + State(v) + (v.RecoveryIds.Count > 0 ? ", recovery key present" : ""))) + ". " + String.Join(" ", BackupLines(backups));
        }

        // ---------- window ----------
        internal static Form Window(Form owner, List<BitLockerVolume> volumes, List<BitLockerKeyBackup> backups, string error)
        {
            int dpi = owner.DeviceDpi; Func<int, int> d = n => n * dpi / 96;
            var form = new Form { Text = "BitLocker", Name = "BitLockerWindow", AutoScaleMode = AutoScaleMode.None, Font = new Font(UiTypography.Family, 10), StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false };
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(d(20)), ColumnCount = 1, RowCount = 4 };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(new Label { Text = "BitLocker on " + Environment.MachineName, AutoSize = true, Font = new Font(UiTypography.Family, 16, FontStyle.Bold), Margin = new Padding(0, 0, 0, d(10)) }, 0, 0);
            var list = new FlowLayoutPanel { Name = "BitLockerDrives", Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Margin = Padding.Empty };
            root.Controls.Add(list, 0, 1);
            var cards = new List<Control>();
            if (error != null) list.Controls.Add(new Label { Name = "BitLockerError", Text = "BitLocker status could not be read: " + error, AutoSize = true });
            else if (volumes.Count == 0) list.Controls.Add(new Label { Text = "No drives with a letter were found.", AutoSize = true });
            foreach (var volume in volumes)
            {
                var item = volume;
                var card = new TableLayoutPanel { Name = "BitLockerDrive", Tag = "card", ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(d(14)), Margin = new Padding(0, 0, 0, d(10)) };
                card.Controls.Add(new Label { Text = item.Drive + "   " + State(item), AutoSize = true, Font = new Font(UiTypography.Family, 11, FontStyle.Bold), Margin = new Padding(0, 0, 0, d(4)) });
                string method = Method(item.Method);
                if (method != null && item.Conversion != 0) card.Controls.Add(new Label { Text = "Encryption: " + method, AutoSize = true, Tag = "secondary" });
                if (item.RecoveryIds.Count == 0 && item.Conversion != 0) card.Controls.Add(new Label { Text = "No recovery key on this drive.", AutoSize = true, Tag = "secondary" });
                foreach (string id in item.RecoveryIds)
                {
                    string protector = id;
                    card.Controls.Add(new Label { Text = "Recovery key ID: " + protector, AutoSize = true, Tag = "secondary", UseMnemonic = false });
                    var shown = new TextBox { Name = "BitLockerKey", ReadOnly = true, Visible = false, Font = new Font("Consolas", 11), Width = d(470), BorderStyle = BorderStyle.FixedSingle, BackColor = Color.FromArgb(42, 48, 58), ForeColor = Color.White, Margin = new Padding(0, d(4), 0, d(4)) };
                    var reveal = new DarkButton { Name = "BitLockerShowKey", Text = "Show recovery key", AutoSize = true, MinimumSize = new Size(d(170), d(32)), Margin = new Padding(0, d(6), 0, 0) };
                    reveal.Click += delegate
                    {
                        try { shown.Text = ReadRecoveryKey(item.DeviceId, protector); shown.Visible = true; reveal.Visible = false; }
                        catch (Exception ex) { MessageBox.Show(form, "The recovery key could not be read: " + ex.Message, "BitLocker"); }
                    };
                    card.Controls.Add(reveal); card.Controls.Add(shown);
                }
                list.Controls.Add(card); cards.Add(card);
            }
            var backupBox = new Label { Name = "BitLockerBackup", Text = String.Join("\n", BackupLines(backups)), AutoSize = true, Margin = new Padding(0, d(8), 0, d(4)) };
            root.Controls.Add(backupBox, 0, 2);
            var footer = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoSize = true, Margin = new Padding(0, d(8), 0, 0) };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            footer.Controls.Add(new Label { Text = "Read-only: nothing on this PC is changed. A recovery key is shown only here, never saved or logged.", AutoSize = true, Tag = "secondary", Anchor = AnchorStyles.Left }, 0, 0);
            var close = new DarkButton { Text = "Close", Size = new Size(d(110), d(36)), DialogResult = DialogResult.Cancel };
            footer.Controls.Add(close, 1, 0); root.Controls.Add(footer, 0, 3);
            form.Controls.Add(root); form.CancelButton = close;
            DarkTheme.Apply(form);
            foreach (var key in AllControls(form).OfType<TextBox>()) { key.BackColor = Color.FromArgb(42, 48, 58); key.ForeColor = Color.White; key.BorderStyle = BorderStyle.FixedSingle; }
            UiTypography.SizeDialog(form, 640, 560, 520, 420);
            Action wrap = delegate
            {
                int width = Math.Max(d(300), list.ClientSize.Width - d(24));
                foreach (var card in cards) { card.MinimumSize = new Size(width, 0); card.MaximumSize = new Size(width, 0); foreach (Control child in card.Controls) { var label = child as Label; if (label != null) label.MaximumSize = new Size(width - d(28), 0); } }
                foreach (Control child in list.Controls) { var label = child as Label; if (label != null) label.MaximumSize = new Size(width, 0); }
                backupBox.MaximumSize = new Size(Math.Max(d(300), root.ClientSize.Width - root.Padding.Horizontal), 0);
                foreach (Control child in footer.Controls) { var label = child as Label; if (label != null) label.MaximumSize = new Size(Math.Max(d(200), root.ClientSize.Width - root.Padding.Horizontal - d(130)), 0); }
            };
            form.Load += delegate { wrap(); }; list.SizeChanged += delegate { wrap(); }; wrap();
            return form;
        }
        static IEnumerable<Control> AllControls(Control root) { foreach (Control child in root.Controls) { yield return child; foreach (var inner in AllControls(child)) yield return inner; } }
    }
}
