using System;
using System.Diagnostics;
using System.IO;

namespace ProfileBridge
{
    static class PortableTools
    {
        public static string FindWizTree(string baseFolder, string savedPath)
        {
            string[] names = Environment.Is64BitOperatingSystem ? new[] { "WizTree64.exe", "WizTree.exe" } : new[] { "WizTree.exe" };
            foreach (string name in names) { string path = Path.Combine(baseFolder, "wiztree", name); if (File.Exists(path)) return path; }
            if (!String.IsNullOrWhiteSpace(savedPath)) { string path = Path.IsPathRooted(savedPath) ? savedPath : Path.Combine(baseFolder, savedPath); if (File.Exists(path)) return Path.GetFullPath(path); }
            return "";
        }
        public static string FindGlary(string baseFolder, string savedPath)
        {
            string included = Path.Combine(baseFolder, "guportable", "Integrator_Portable.exe");
            if (File.Exists(included)) return included;
            if (!String.IsNullOrWhiteSpace(savedPath))
            {
                string saved = Path.IsPathRooted(savedPath) ? savedPath : Path.Combine(baseFolder, savedPath);
                if (File.Exists(saved)) return Path.GetFullPath(saved);
            }
            foreach (string relative in new[] { "Integrator_Portable.exe", @"Glary Utilities\Integrator_Portable.exe", @"Tools\Glary Utilities\Integrator_Portable.exe", @"Tools\GlaryUtilities\Integrator_Portable.exe", @"Glary Utilities\Integrator.exe", @"Tools\Glary Utilities\Integrator.exe" })
            {
                string path = Path.Combine(baseFolder, relative); if (File.Exists(path)) return path;
            }
            return "";
        }
        public static string RememberPath(string baseFolder, string executable)
        {
            string root = Path.GetFullPath(baseFolder).TrimEnd('\\') + "\\", path = Path.GetFullPath(executable);
            return path.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? path.Substring(root.Length) : path;
        }
        public static void Launch(string executable)
        {
            if (!File.Exists(executable) || !String.Equals(Path.GetExtension(executable), ".exe", StringComparison.OrdinalIgnoreCase)) throw new IOException("Locate the portable tool executable first.");
            Process.Start(new ProcessStartInfo { FileName = Path.GetFullPath(executable), WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(executable)), UseShellExecute = true });
        }
    }
}
