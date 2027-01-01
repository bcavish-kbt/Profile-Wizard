using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ProfileWizard
{
    // Games installed through a launcher (Steam, Epic, EA, Ubisoft, Battle.net, GOG, Riot, Rockstar, Amazon, itch.io)
    // are not carried. They can be hundreds of GB, the launcher installs them again on the new PC, and a copied game
    // folder is not seen as installed by its launcher anyway. The launchers themselves are still carried, and game
    // saves and settings in the user's profile (Documents, Saved Games, AppData) are always kept.
    internal static class GameLaunchers
    {
        sealed class Rule { public string Name; public Func<ArpEntry, bool> Game; }
        static bool Has(string text, string part) { return (text ?? "").IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0; }
        static bool Same(string a, string b) { return String.Equals(a, b, StringComparison.OrdinalIgnoreCase); }

        // How each launcher registers the games it installs in Windows' installed-programs list.
        static readonly Rule[] Rules =
        {
            new Rule { Name = "Steam", Game = e => Regex.IsMatch(e.Key ?? "", @"\ASteam App \d+\z", RegexOptions.IgnoreCase) || Has(e.Uninstall, "steam://uninstall/") || LibraryOf(e.Location) == "Steam" },
            new Rule { Name = "Epic Games Launcher", Game = e => Has(e.Uninstall, "com.epicgames.launcher://") || EpicFolder(e.Location) },
            new Rule { Name = "EA app", Game = e => Has(e.Uninstall, @"\EAInstaller\") || Has(e.Location, @"\EA Games\") || Has(e.Location, @"\Origin Games\") },
            new Rule { Name = "Ubisoft Connect", Game = e => (e.Key ?? "").StartsWith("Uplay Install", StringComparison.OrdinalIgnoreCase) || Has(e.Uninstall, "uplay://uninstall") || LibraryOf(e.Location) == "Ubisoft Connect" },
            new Rule { Name = "Battle.net", Game = e => (Has(e.Uninstall, "Blizzard Uninstaller") || Has(e.Uninstall, @"Battle.net\Agent")) && !Has(e.Uninstall, "--uid=battle.net") && !Same((e.Name ?? "").Trim(), "Battle.net") },
            new Rule { Name = "GOG Galaxy", Game = e => (Same((e.Publisher ?? "").Trim(), "GOG.com") && !(e.Name ?? "").StartsWith("GOG Galaxy", StringComparison.OrdinalIgnoreCase)) || LibraryOf(e.Location) == "GOG Galaxy" },
            new Rule { Name = "Riot Client", Game = e => Has(e.Uninstall, "--uninstall-product=") || (e.Name ?? "").StartsWith("Riot Vanguard", StringComparison.OrdinalIgnoreCase) },
            new Rule { Name = "Rockstar Games Launcher", Game = e => Has(e.Uninstall, @"Rockstar Games\Launcher") && Has(e.Uninstall, "-uninstall=") },
            new Rule { Name = "Amazon Games", Game = e => Has(e.Uninstall, "Amazon Game Remover") },
        };

        // The launcher that installed this program as a game, or null for ordinary programs (and the launchers themselves).
        internal static string GameOf(ArpEntry entry)
        {
            if (entry == null) return null;
            foreach (var rule in Rules) try { if (rule.Game(entry)) return rule.Name; } catch (Exception) { }
            return null;
        }

        // Game folders a launcher keeps: any Steam library (steamapps), Ubisoft Connect's and GOG Galaxy's games folders.
        // Returns the launcher for a folder that is, or is inside, such a library; null otherwise.
        internal static string LibraryOf(string path)
        {
            if (String.IsNullOrWhiteSpace(path)) return null;
            string[] parts = Plain(path).Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string launcher = LibraryName(parts[i], i > 0 ? parts[i - 1] : "");
                if (launcher != null) return launcher;
            }
            return null;
        }
        // True when this folder itself is a launcher's game library (not just inside one).
        internal static bool IsLibrary(string directory)
        {
            if (String.IsNullOrWhiteSpace(directory)) return false;
            string plain = Plain(directory).TrimEnd('\\');
            return LibraryName(Path.GetFileName(plain), Path.GetFileName(Path.GetDirectoryName(plain) ?? "")) != null;
        }
        static string LibraryName(string name, string parent)
        {
            if (Same(name, "steamapps")) return "Steam";
            if (Same(name, "games") && Same(parent, "Ubisoft Game Launcher")) return "Ubisoft Connect";
            if (Same(name, "Games") && Same(parent, "GOG Galaxy")) return "GOG Galaxy";
            return null;
        }

        // ---------- Epic: games usually are not in the installed-programs list; Epic's own records list them ----------
        internal static Func<IEnumerable<string>> EpicLocations = ReadEpic;
        static List<string> epic;
        static List<string> Epic { get { if (epic == null) { try { epic = EpicLocations().Where(p => !String.IsNullOrWhiteSpace(p)).Select(p => Plain(p).TrimEnd('\\')).ToList(); } catch (Exception) { epic = new List<string>(); } } return epic; } }
        static IEnumerable<string> ReadEpic()
        {
            var found = new List<string>();
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests");
            try
            {
                if (!Directory.Exists(folder)) return found;
                foreach (string item in Directory.GetFiles(folder, "*.item"))
                    try
                    {
                        if (new FileInfo(item).Length > (1 << 20)) continue;
                        var match = Regex.Match(File.ReadAllText(item), "\"InstallLocation\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
                        if (match.Success) found.Add(Regex.Unescape(match.Groups[1].Value));
                    }
                    catch (Exception) { }
            }
            catch (Exception) { }
            return found;
        }
        static bool EpicFolder(string location)
        {
            if (String.IsNullOrWhiteSpace(location)) return false;
            string probe = Plain(location).TrimEnd('\\') + "\\";
            return Epic.Any(p => probe.StartsWith(p + "\\", StringComparison.OrdinalIgnoreCase));
        }

        // ---------- games installed inside a user's profile ----------
        // Set by the backup page ("Skip installed games"). Off for callers that do not opt in.
        internal static bool SkipProfileGames;
        // Install folders of launcher games on this PC (folder -> launcher), used to spot ones inside a profile.
        internal static Func<IEnumerable<KeyValuePair<string, string>>> InstalledGames = ReadInstalledGames;
        static List<KeyValuePair<string, string>> known;
        static IEnumerable<KeyValuePair<string, string>> ReadInstalledGames()
        {
            var list = new List<KeyValuePair<string, string>>();
            foreach (var entry in InstalledApps.Inventory())
            {
                string launcher = GameOf(entry);
                if (launcher != null && !String.IsNullOrWhiteSpace(entry.Location)) list.Add(new KeyValuePair<string, string>(entry.Location, launcher));
            }
            foreach (string location in Epic) list.Add(new KeyValuePair<string, string>(location, "Epic Games Launcher"));
            return list;
        }
        // Read the program list and Epic's records again (once per backup).
        internal static void Refresh() { epic = null; known = null; }

        // ---------- small games are kept ----------
        // A game this small (Wallpaper Engine and similar) is copied like any program: quicker than downloading it again.
        internal static long SmallGameBytes = 2L << 30;
        internal static string Limit { get { return Size(SmallGameBytes); } }
        // The folder's size, or -1 once it passes `limit` (the count stops there) or cannot be read. Links are not followed.
        internal static long SizeUpTo(string folder, long limit)
        {
            long total = 0;
            try
            {
                var pending = new Stack<DirectoryInfo>(); pending.Push(new DirectoryInfo(folder));
                while (pending.Count > 0)
                {
                    var directory = pending.Pop();
                    foreach (var item in directory.EnumerateFileSystemInfos())
                    {
                        if ((item.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                        var sub = item as DirectoryInfo;
                        if (sub != null) { pending.Push(sub); continue; }
                        total += ((FileInfo)item).Length;
                        if (total > limit) return -1;
                    }
                }
                return total;
            }
            catch (Exception) { return -1; }
        }
        internal static string Size(long bytes) { return bytes >= (1L << 30) ? (bytes / 1073741824.0).ToString("0.#") + " GB" : Math.Max(1, bytes >> 20) + " MB"; }

        // The launcher of the game files this profile folder holds, when they are over the small-game limit; null to keep
        // the folder. Units checked: each game in a Steam library (steamapps\common\<game>, its workshop content,
        // downloads and shader cache), each itch.io game, and each launcher game installed in the profile.
        internal static string ProfileGame(string directory)
        {
            string launcher = ProfileUnit(directory);
            if (launcher == null) return null;
            return SizeUpTo(directory, SmallGameBytes) < 0 ? launcher : null;
        }
        static string ProfileUnit(string directory)
        {
            if (String.IsNullOrWhiteSpace(directory)) return null;
            string plain = Plain(directory).TrimEnd('\\');
            string name = Path.GetFileName(plain), parentPath = Path.GetDirectoryName(plain) ?? "", parent = Path.GetFileName(parentPath);
            string grandPath = Path.GetDirectoryName(parentPath) ?? "", grand = Path.GetFileName(grandPath);
            // A Steam library is recognized by what Steam keeps in it, so a personal folder that happens to be called
            // "steamapps" is never touched.
            if (Same(parent, "common") && Same(grand, "steamapps") && SteamContent(grandPath)) return "Steam";
            if (Same(parent, "steamapps") && (Same(name, "downloading") || Same(name, "shadercache")) && SteamContent(parentPath)) return "Steam";
            if (Same(parent, "content") && Same(grand, "workshop") && Same(Path.GetFileName(Path.GetDirectoryName(grandPath) ?? ""), "steamapps") && SteamContent(Path.GetDirectoryName(grandPath))) return "Steam";
            if (parentPath.EndsWith(@"\AppData\Roaming\itch\apps", StringComparison.OrdinalIgnoreCase)) return "itch.io";
            if (known == null)
            {
                try { known = InstalledGames().Where(k => !String.IsNullOrWhiteSpace(k.Key)).Select(k => new KeyValuePair<string, string>(Plain(k.Key).TrimEnd('\\'), k.Value)).ToList(); }
                catch (Exception) { known = new List<KeyValuePair<string, string>>(); }
            }
            foreach (var game in known) if (Same(game.Key, plain)) return game.Value;
            return null;
        }
        static bool SteamContent(string directory)
        {
            try { return Directory.Exists(Path.Combine(directory, "common")) || File.Exists(Path.Combine(directory, "libraryfolders.vdf")) || Directory.EnumerateFiles(directory, "appmanifest_*.acf").Any(); }
            catch (Exception) { return false; }
        }
        // The line recorded in the backup's exclusions and shown in Output.
        internal static string Exclusion(string launcher, string relative)
        {
            return "Skipped " + launcher + " game files over " + Limit + " (install the game from " + launcher + " on the new PC; game saves are kept): " + relative;
        }

        // Reads a line written by Exclusion back into the launcher and the game's folder name.
        internal static bool ParseExclusion(string line, out string launcher, out string game)
        {
            launcher = game = null;
            var match = Regex.Match(line ?? "", @"\ASkipped (.+?) game files over .*?\): (.+)\z");
            if (!match.Success) return false;
            launcher = match.Groups[1].Value; game = Path.GetFileName(match.Groups[2].Value.TrimEnd('\\'));
            return game.Length > 0;
        }

        static string Plain(string path)
        {
            path = path.Trim().Trim('"').Replace('/', '\\');
            if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return @"\\" + path.Substring(8);
            if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) return path.Substring(4);
            return path;
        }
    }
}
