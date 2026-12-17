using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace ProfileWizard
{
    static class PortableTools
    {
        internal static ProcessStartInfo PrinterSettingsStartInfo(){return Environment.OSVersion.Version.Major>=10?new ProcessStartInfo("ms-settings:printers") {UseShellExecute=true}:new ProcessStartInfo("control.exe","/name Microsoft.DevicesAndPrinters") {UseShellExecute=true};}
        internal static void OpenPrinterSettings(){try{Process.Start(PrinterSettingsStartInfo());}catch(SystemException ex){System.Windows.Forms.MessageBox.Show("Windows printer settings could not be opened: "+ex.Message);}}
        internal static string BundleError;
        static string Bundled(string baseFolder,string relative)
        {
            try{return PortableToolBundle.Resolve(baseFolder,relative);}
            catch(SystemException ex){BundleError=ex.Message;return "";}
        }
        // Each tool lives in its own plain folder beside the EXE (Tools\Glary, Tools\WizTree, Tools\Revo,
        // Tools\WinUtil). It can be run from there by hand, and updated by replacing that folder's files.
        internal static string ToolFolder(string baseFolder, string name) { return Path.Combine(baseFolder, "Tools", name); }
        // Where to get a tool that isn't in this copy (the GitHub download ships Tools\ empty; each folder has HOW TO ADD.txt).
        internal static string MissingToolSteps(string folderName, out string url)
        {
            if (folderName == "Glary") { url = "https://www.glarysoft.com/downloads/"; return "Download Glary Utilities \"Free Portable\" (the ZIP) from " + url + " and extract it into Tools\\Glary."; }
            if (folderName == "Revo") { url = "https://www.revouninstaller.com/products/revo-uninstaller-free/"; return "Click \"Download Free Portable\" on " + url + " and put that ZIP, unopened, in Tools\\Revo. Profile Wizard unpacks it the first time."; }
            url = "https://diskanalyzer.com/download"; return "Click \"DOWNLOAD PORTABLE\" on " + url + " and extract the ZIP into Tools\\WizTree. (Free for personal use; work use needs a WizTree licence.)";
        }
        // The first program with one of these names in a tool folder: its top level first, then up to two
        // folders down (a newer version unzipped into its own subfolder still counts).
        internal static string FindIn(string folder, params string[] names)
        {
            if (!Directory.Exists(folder)) return "";
            foreach (string name in names) { string top = Path.Combine(folder, name); if (File.Exists(top)) return top; }
            string root = Path.GetFullPath(folder).TrimEnd('\\');
            foreach (string name in names)
            {
                try
                {
                    string match = Directory.EnumerateFiles(root, name, SearchOption.AllDirectories)
                        .Where(path => path.Substring(root.Length).Count(c => c == '\\') <= 3)
                        .OrderBy(path => path.Substring(root.Length).Count(c => c == '\\')).ThenBy(path => path, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
                    if (match != null) return match;
                }
                catch (Exception) { }
            }
            return "";
        }
        public static string FindWizTree(string baseFolder, string savedPath)
        {
            string[] names = Environment.Is64BitOperatingSystem ? new[] { "WizTree64.exe", "WizTree.exe" } : new[] { "WizTree.exe" };
            string inTools = FindIn(ToolFolder(baseFolder, "WizTree"), names); if (inTools != "") return inTools;
            foreach (string name in names) { string path = Path.Combine(baseFolder, "wiztree", name); if (File.Exists(path)) return path; }
            if (!String.IsNullOrWhiteSpace(savedPath)) { string path = Path.IsPathRooted(savedPath) ? savedPath : Path.Combine(baseFolder, savedPath); if (File.Exists(path)) return Path.GetFullPath(path); }
            foreach(string name in names){string bundled=Bundled(baseFolder,"wiztree\\"+name);if(bundled!="")return bundled;}
            return "";
        }
        public static string FindGlary(string baseFolder, string savedPath)
        {
            string inTools = FindIn(ToolFolder(baseFolder, "Glary"), "Integrator_Portable.exe"); if (inTools != "") return inTools;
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
            return Bundled(baseFolder,"guportable\\Integrator_Portable.exe");
        }
        // Revo Uninstaller Free Portable 2.7.5. Its license allows redistribution only as the original, unaltered
        // ZIP, so the release carries that ZIP (revo\RevoUninstaller_Portable.zip) and it is expanded here on first
        // use. The ZIP uses Deflate64, which System.IO.Compression can't read; Windows' own ZIP folder support can.
        internal const string RevoZip = "RevoUninstaller_Portable.zip";
        internal const string RevoZipSha256 = "C9CBD929A20B4C324EF094D57295B5624C7C60EF928BE70F519DC20873CAC2C2";
        internal const string RevoExe = @"RevoUninstaller_Portable\RevoUPort.exe";
        // Every program file in that ZIP, with its SHA-256: an expanded copy is used only when all of them match.
        internal static readonly string[,] RevoFiles = {
            {@"RevoUninstaller_Portable\RevoUPort.exe","E873F2A974CE93740358EB5523575E943BC67C973BEC4FE6855C92EBFBBEBF32"},
            {@"RevoUninstaller_Portable\x64\RevoSrp.exe","10C7163DCDE61AE176D68130B2665BE75F61AEDE5638B84734648F93563B36C8"},
            {@"RevoUninstaller_Portable\x64\RevoUn.exe","8D1AF75DC31437CC4B8E78CEB7512685CC4F14D81B9854B658B805BD379377F5"},
            {@"RevoUninstaller_Portable\x64\WinAppsDll.dll","48397F262055097E06AE5C328F6D866F19301C7807E5879ED487D9770962FB78"},
            {@"RevoUninstaller_Portable\x86\RevoSrp.exe","D54BF92FB1C7EC47B5654ABC8987FB2053504342B8FB4AECADC76F686295A2EA"},
            {@"RevoUninstaller_Portable\x86\RevoUn.exe","CC8AE999DDB8379F3DCA8FAAAE8A608F319C3771CA42A186CAA5B44F7320F711"},
            {@"RevoUninstaller_Portable\x86\WinAppsDll.dll","FE1DBBA0A8014C54B5B386377008D45DF990F9C2CE685BB6C3282B20D173ECDC"}};
        static readonly object revoGate = new object();
        public static string FindRevo(string baseFolder, string savedPath, string cacheParent = null)
        {
            string revoFolder = ToolFolder(baseFolder, "Revo");
            string unzipped = FindIn(revoFolder, "RevoUPort.exe"); if (unzipped != "") return unzipped;
            foreach (string relative in new[] { @"revo\" + RevoExe, RevoExe, @"revo\RevoUPort.exe" })
            {
                string path = Path.Combine(baseFolder, relative); if (File.Exists(path)) return path;
            }
            if (!String.IsNullOrWhiteSpace(savedPath))
            {
                string saved = Path.IsPathRooted(savedPath) ? savedPath : Path.Combine(baseFolder, savedPath);
                if (File.Exists(saved)) return Path.GetFullPath(saved);
            }
            // Tools\Revo holds the original Revo ZIP (its license allows sharing only that). A newer ZIP dropped in
            // its place is used too; the newest one wins.
            string zip = Directory.Exists(revoFolder) ? Directory.GetFiles(revoFolder, "*.zip").OrderByDescending(f => String.Equals(Path.GetFileName(f), RevoZip, StringComparison.OrdinalIgnoreCase)).ThenByDescending(File.GetLastWriteTimeUtc).FirstOrDefault() ?? "" : "";
            if (zip == "") zip = Path.Combine(baseFolder, "revo", RevoZip);
            if (!File.Exists(zip)) zip = Bundled(baseFolder, @"revo\" + RevoZip);
            if (zip == "" || !File.Exists(zip)) return "";
            try { return ExpandRevo(zip, cacheParent ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Profile Wizard", "tool-cache")); }
            catch (Exception ex) { BundleError = "Revo Uninstaller: " + ex.Message; return ""; }
        }
        // Windows marks the folders it expands from a ZIP read-only, which Directory.Delete refuses. A link is removed
        // without following it.
        static void DeleteTree(string folder)
        {
            var info = new DirectoryInfo(folder); info.Attributes = FileAttributes.Directory;
            if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) == 0)
            {
                foreach (string file in Directory.GetFiles(folder)) { File.SetAttributes(file, FileAttributes.Normal); File.Delete(file); }
                foreach (string child in Directory.GetDirectories(folder)) DeleteTree(child);
            }
            Directory.Delete(folder, false);
        }
        static string Plain(string path)
        {
            if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return @"\\" + path.Substring(8);
            return path.StartsWith(@"\\?\") ? path.Substring(4) : path;
        }
        static bool RevoComplete(string root)
        {
            for (int i = 0; i < RevoFiles.GetLength(0); i++)
            {
                string file = Path.Combine(root, RevoFiles[i, 0]);
                if (!File.Exists(file) || !String.Equals(Migration.Hash(file), RevoFiles[i, 1], StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }
        const string ListName = ".profilewizard-files.txt";
        static void WriteList(string root)
        {
            string prefix = Path.GetFullPath(root).TrimEnd('\\') + "\\";
            File.WriteAllLines(Path.Combine(root, ListName), Directory.GetFiles(root, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith(ListName, StringComparison.OrdinalIgnoreCase)).Select(f => f.Substring(prefix.Length) + "|" + Migration.Hash(f)).ToArray());
        }
        static bool ListedComplete(string root)
        {
            string list = Path.Combine(root, ListName);
            if (!File.Exists(list)) return false;
            try
            {
                var lines = File.ReadAllLines(list).Where(l => l.Length > 0).ToArray();
                if (lines.Length == 0) return false;
                foreach (string line in lines)
                {
                    int bar = line.LastIndexOf('|'); if (bar <= 0) return false;
                    string file = Migration.Inside(root, line.Substring(0, bar));
                    if (!File.Exists(file) || !String.Equals(Migration.Hash(file), line.Substring(bar + 1), StringComparison.OrdinalIgnoreCase)) return false;
                }
                return FindIn(root, "RevoUPort.exe") != "";
            }
            catch (Exception) { return false; }
        }
        internal static string ExpandRevo(string zip, string cacheParent)
        {
            // The tools bundle returns \\?\ long paths, which the Windows shell can't open.
            zip = Plain(zip); cacheParent = Plain(cacheParent);
            byte[] head = new byte[4]; using (var stream = File.OpenRead(zip)) if (stream.Read(head, 0, 4) != 4 || head[0] != 0x50 || head[1] != 0x4B || head[2] != 3 || head[3] != 4) throw new IOException(Path.GetFileName(zip) + " is not a ZIP file.");
            string zipHash = Migration.Hash(zip);
            bool known = String.Equals(zipHash, RevoZipSha256, StringComparison.OrdinalIgnoreCase);
            lock (revoGate)
            {
                Directory.CreateDirectory(cacheParent);
                string root = Path.Combine(cacheParent, "revo-" + zipHash.Substring(0, 16).ToLowerInvariant());
                // The 2.7.5 ZIP is checked against its known files. Any other (newer) ZIP is checked against the
                // fingerprints written when it was expanded, so an altered or half-copied folder is never used.
                if (known ? RevoComplete(root) : ListedComplete(root)) return known ? Path.Combine(root, RevoExe) : FindIn(root, "RevoUPort.exe");
                // Expanded into a fresh folder, checked, then moved into place: an interrupted or altered copy is never used.
                string staging = root + "-" + Guid.NewGuid().ToString("N");
                Directory.CreateDirectory(staging);
                try
                {
                    Exception failure = null;
                    var thread = new System.Threading.Thread(delegate()
                    {
                        try
                        {
                            Type type = Type.GetTypeFromProgID("Shell.Application");
                            if (type == null) throw new IOException("Windows ZIP folder support is not available.");
                            object shell = Activator.CreateInstance(type);
                            try
                            {
                                object source = type.InvokeMember("NameSpace", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { Path.GetFullPath(zip) });
                                object target = type.InvokeMember("NameSpace", System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { staging });
                                if (source == null) throw new IOException("Windows could not open the ZIP: " + zip);
                                if (target == null) throw new IOException("Windows could not open the folder to expand into: " + staging);
                                object items = source.GetType().InvokeMember("Items", System.Reflection.BindingFlags.InvokeMethod, null, source, null);
                                // 4 no progress window, 16 yes to all, 512 no folder prompts, 1024 no error dialogs.
                                target.GetType().InvokeMember("CopyHere", System.Reflection.BindingFlags.InvokeMethod, null, target, new object[] { items, 0x614 });
                            }
                            finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
                        }
                        catch (Exception ex) { failure = ex is System.Reflection.TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex; }
                    });
                    thread.SetApartmentState(System.Threading.ApartmentState.STA); thread.IsBackground = true; thread.Start();
                    if (!thread.Join(TimeSpan.FromMinutes(3))) throw new IOException("expanding the ZIP did not finish.");
                    if (failure != null) throw new IOException(failure.Message, failure);
                    // CopyHere can return before the last file is closed; wait briefly for every file to match.
                    var waited = System.Diagnostics.Stopwatch.StartNew();
                    if (known) { while (!RevoComplete(staging)) { if (waited.Elapsed > TimeSpan.FromSeconds(60)) throw new IOException("the expanded files don't match the original download."); System.Threading.Thread.Sleep(250); } }
                    else
                    {
                        // A newer ZIP: wait until RevoUPort.exe is there and the files stop changing, then record them.
                        string last = null;
                        while (true)
                        {
                            string now = FindIn(staging, "RevoUPort.exe") == "" ? null : String.Join("|", Directory.GetFiles(staging, "*", SearchOption.AllDirectories).Select(f => f + ":" + new FileInfo(f).Length));
                            if (now != null && now == last) break;
                            if (waited.Elapsed > TimeSpan.FromSeconds(90)) throw new IOException(now == null ? "RevoUPort.exe was not found in " + Path.GetFileName(zip) + ". Use the Revo Uninstaller Portable ZIP from revouninstaller.com." : "expanding the ZIP did not finish.");
                            last = now; System.Threading.Thread.Sleep(750);
                        }
                        WriteList(staging);
                    }
                    if (Directory.Exists(root)) DeleteTree(root);   // an earlier incomplete or altered copy
                    Directory.Move(staging, root);
                }
                finally { try { if (Directory.Exists(staging)) DeleteTree(staging); } catch (Exception) { } }
                return known ? Path.Combine(root, RevoExe) : FindIn(root, "RevoUPort.exe");
            }
        }
        public static string RememberPath(string baseFolder, string executable)
        {
            string root = Path.GetFullPath(baseFolder).TrimEnd('\\') + "\\", path = Path.GetFullPath(executable);
            return path.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? path.Substring(root.Length) : path;
        }
        // Chris Titus Tech's Windows Utility (WinUtil). Its one-line launcher ("irm christitus.com/win | iex")
        // downloads code and runs it straight from memory, which Microsoft Defender reports as ClickFix
        // (the pattern scam pages make people paste). So the official release file is saved to disk
        // first and run as a normal script file, or a copy the technician chose (for offline use) is run.
        internal const string WinUtilUrl = "https://github.com/ChrisTitusTech/winutil/releases/latest/download/winutil.ps1";
        // Where a downloaded copy goes: a Tools folder beside the EXE (kept on the USB), else local app data.
        internal static string WinUtilDownloadPath(string baseFolder)
        {
            foreach (string folder in new[] { Path.Combine(baseFolder, "Tools", "WinUtil"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Profile Wizard", "WinUtil") })
            {
                try { Directory.CreateDirectory(folder); string probe = Path.Combine(folder, ".write-test"); File.WriteAllText(probe, ""); File.Delete(probe); return Path.Combine(folder, "winutil.ps1"); } catch (Exception) { }
            }
            throw new IOException("No folder could be written to for the WinUtil download.");
        }
        internal static string DownloadWinUtil(string destination)
        {
            System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12;
            string partial = destination + ".download";
            using (var client = new System.Net.WebClient()) { client.Headers.Add("User-Agent", "ProfileWizard"); client.DownloadFile(WinUtilUrl, partial); }
            var info = new FileInfo(partial);
            string head; using (var reader = new StreamReader(partial)) { char[] buffer = new char[4096]; int read = reader.Read(buffer, 0, buffer.Length); head = new string(buffer, 0, read); }
            if (info.Length < 10000 || head.TrimStart().StartsWith("<", StringComparison.Ordinal)) { File.Delete(partial); throw new IOException("The download was not the WinUtil script (" + info.Length + " bytes). Check the internet connection, or choose a saved winutil.ps1 with Set location."); }
            if (File.Exists(destination)) File.Delete(destination); File.Move(partial, destination); return destination;
        }
        internal static ProcessStartInfo WinUtilStartInfo(string script)
        {
            string system = Environment.GetFolderPath(Environment.SpecialFolder.System);
            string powershell = Path.Combine(system, @"WindowsPowerShell\v1.0\powershell.exe");
            return new ProcessStartInfo { FileName = powershell, Arguments = "-NoProfile -ExecutionPolicy Bypass -File \"" + Path.GetFullPath(script) + "\"", UseShellExecute = true, Verb = "runas", WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(script)) };
        }
        internal static void LaunchWinUtil(string script)
        {
            if (!File.Exists(script) || !String.Equals(Path.GetExtension(script), ".ps1", StringComparison.OrdinalIgnoreCase)) throw new IOException("Choose the winutil.ps1 file.");
            var info = WinUtilStartInfo(script);
            if (!File.Exists(info.FileName)) throw new IOException("Windows PowerShell was not found: " + info.FileName);
            Process.Start(info);
        }
        public static void Launch(string executable)
        {
            if (!File.Exists(executable) || !String.Equals(Path.GetExtension(executable), ".exe", StringComparison.OrdinalIgnoreCase)) throw new IOException("Locate the portable tool executable first.");
            Process.Start(new ProcessStartInfo { FileName = Path.GetFullPath(executable), WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(executable)), UseShellExecute = true });
        }
    }
}
