using System;
using System.IO;
using System.IO.Compression;

namespace ProfileWizard
{
    // The logo ships inside ProfileWizard.pwtools (plain ZIP data, under branding/) and is read at run time, so the
    // EXE carries no icon or image (ThreatDown quarantined both builds that embedded one). A loose branding\ folder
    // beside the EXE (build output, older portable copies) still works. Missing files just mean no logo.
    internal static class Branding
    {
        const long MaxBytes = 4L << 20;
        internal static string Folder { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "branding"); } }
        internal static string BundlePath { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, PortableToolBundle.FileName); } }
        // Returns the image's bytes in memory (no file is kept open), or null.
        internal static Stream Open(string name)
        {
            return FromBundle(BundlePath, name) ?? FromFolder(Folder, name);
        }
        // Every window the app opens (tour, popups, assistants) shows the WinForms default icon unless it is given one,
        // and Windows shows that red/yellow/blue picture on the taskbar. Making the logo the default covers them all.
        internal static bool UseAsDefaultIcon() { return UseAsDefaultIcon(Open("ProfileWizard.ico")); }
        internal static bool UseAsDefaultIcon(Stream logo)
        {
            try
            {
                using (var stream = logo)
                {
                    if (stream == null) return false;
                    var field = typeof(System.Windows.Forms.Form).GetField("defaultIcon", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
                    if (field == null) return false;
                    field.SetValue(null, new System.Drawing.Icon(stream));
                    return true;
                }
            }
            catch (Exception) { return false; }
        }
        internal static Stream FromBundle(string bundle, string name)
        {
            try
            {
                var info = new FileInfo(bundle);
                if (!info.Exists || (info.Attributes & FileAttributes.ReparsePoint) != 0) return null;
                using (var file = new FileStream(bundle, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var zip = new ZipArchive(file, ZipArchiveMode.Read))
                {
                    var entry = zip.GetEntry("branding/" + name);
                    if (entry == null || entry.Length == 0 || entry.Length > MaxBytes) return null;
                    var memory = new MemoryStream((int)entry.Length);
                    using (var input = entry.Open())
                    {
                        byte[] buffer = new byte[65536]; int count;
                        while ((count = input.Read(buffer, 0, buffer.Length)) > 0) { if (memory.Length + count > entry.Length) return null; memory.Write(buffer, 0, count); }
                    }
                    if (memory.Length != entry.Length) return null;
                    memory.Position = 0; return memory;
                }
            }
            catch (Exception) { return null; }
        }
        internal static Stream FromFolder(string folder, string name)
        {
            try
            {
                string path = Path.Combine(folder, name);
                var info = new FileInfo(path);
                if (!info.Exists || info.Length == 0 || info.Length > MaxBytes || (info.Attributes & FileAttributes.ReparsePoint) != 0) return null;
                return new MemoryStream(File.ReadAllBytes(path), false);
            }
            catch (Exception) { return null; }
        }
    }
}
