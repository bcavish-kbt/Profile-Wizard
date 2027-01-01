using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Windows.Forms;

namespace ProfileWizard
{
    // One restored user, as the "What to do next" sheet needs them.
    internal sealed class NextStepsUser
    {
        public string Account, Profile;
        public List<string> StoreApps = new List<string>(), MissingShortcuts = new List<string>();
        public UserSetup Setup;   // mapped drives and default printer from the old PC; null when unknown
    }
    internal sealed class NextStepsInfo
    {
        public string OldComputer, NewComputer = Environment.MachineName; public DateTime Restored = DateTime.Now, BackedUp;
        public List<NextStepsUser> Users = new List<NextStepsUser>();
        public List<string> Installed = new List<string>(), NotInstalled = new List<string>(), Games = new List<string>();
        public bool Restart, StillInstalling; public int CloudItems; public bool Printers;
    }

    // A printable one-page "What to do next" sheet for each restored user: what to sign back in to, which programs were
    // installed for them and which they still need, games to install from their launcher, and shortcuts to check.
    // It is saved on the user's desktop after a restore and can be printed from Restore > Next steps.
    internal static class NextSteps
    {
        internal const string FileName = "What to do next.html";

        // ---------- gathering ----------
        internal static NextStepsInfo Gather(Package package, IEnumerable<KeyValuePair<string, string>> users, IEnumerable<string> installResults, IDictionary<string, string> storeText, IDictionary<string, string> shortcutText, IDictionary<string, UserSetup> setups = null)
        {
            var info = new NextStepsInfo { OldComputer = package == null ? null : package.Computer };
            DateTime created; if (package != null && DateTime.TryParse(package.CreatedUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out created)) info.BackedUp = created.ToLocalTime();
            foreach (var user in users)
            {
                var item = new NextStepsUser { Account = user.Key, Profile = user.Value };
                string text; UserSetup setup; if (setups != null && setups.TryGetValue(user.Key, out setup)) item.Setup = setup;
                if (storeText != null && storeText.TryGetValue(user.Key, out text) && text != null) item.StoreApps.AddRange(Lines(text, "Reinstall: "));
                if (shortcutText != null && shortcutText.TryGetValue(user.Key, out text) && text != null) item.MissingShortcuts.AddRange(Lines(text, "Missing: "));
                info.Users.Add(item);
            }
            foreach (string line in installResults ?? new string[0])
            {
                if (String.IsNullOrWhiteSpace(line)) continue;
                string name = line.Split(':')[0].Trim();
                if (line.IndexOf("no machine-wide installer", StringComparison.OrdinalIgnoreCase) >= 0) continue;   // a per-user app: it came with the profile; the shortcut check covers it
                if (line.IndexOf("restart the PC", StringComparison.OrdinalIgnoreCase) >= 0) info.Restart = true;
                if (line.IndexOf("not installed", StringComparison.OrdinalIgnoreCase) >= 0 || line.IndexOf("not added", StringComparison.OrdinalIgnoreCase) >= 0 || line.IndexOf("failed", StringComparison.OrdinalIgnoreCase) >= 0) info.NotInstalled.Add(name);
                else if (line.IndexOf("already on this PC", StringComparison.OrdinalIgnoreCase) < 0) info.Installed.Add(name);
            }
            if (package != null)
            {
                if (package.Machine != null && package.Machine.Games != null) foreach (var game in package.Machine.Games) info.Games.Add(game.Name + " (" + game.Launcher + ")");
                foreach (string exclusion in package.Exclusions ?? new List<string>())
                {
                    string launcher, name;
                    if (GameLaunchers.ParseExclusion(exclusion, out launcher, out name)) info.Games.Add(name + " (" + launcher + ")");
                    else if (CloudCapture.IsExclusion(exclusion)) info.CloudItems++;
                }
                info.Printers = package.Printers != null;
            }
            info.Installed = info.Installed.Distinct(StringComparer.OrdinalIgnoreCase).ToList(); info.NotInstalled = info.NotInstalled.Distinct(StringComparer.OrdinalIgnoreCase).ToList(); info.Games = info.Games.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return info;
        }
        // After Retry failed apps: what got installed moves from the missing list to the installed one.
        internal static void Retried(NextStepsInfo info, Func<string, bool> succeeded, IEnumerable<string> results)
        {
            var done = info.NotInstalled.Where(succeeded).ToList(); info.NotInstalled.RemoveAll(done.Contains); info.Installed.AddRange(done);
            if (results.Any(r => r.IndexOf("restart the PC", StringComparison.OrdinalIgnoreCase) >= 0)) info.Restart = true;
        }
        static IEnumerable<string> Lines(string text, string prefix)
        {
            foreach (string raw in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = raw.Trim();
                if (line.StartsWith(prefix, StringComparison.Ordinal)) yield return line.Substring(prefix.Length).Trim();
            }
        }

        // ---------- the sheet ----------
        const string Style = "body{font-family:Segoe UI,Arial,sans-serif;color:#1b1b1b;margin:28px auto;max-width:760px;line-height:1.45;font-size:15px}" +
            "h1{font-size:26px;margin:0 0 4px}h2{font-size:15px;text-transform:uppercase;letter-spacing:.08em;color:#00707c;margin:22px 0 8px;border-bottom:1px solid #d5d8d8;padding-bottom:4px}" +
            ".lead{color:#555;margin:0 0 6px}ul{margin:6px 0 0;padding:0;list-style:none}li{margin:7px 0;padding-left:28px;position:relative}" +
            "li:before{content:'';position:absolute;left:2px;top:3px;width:14px;height:14px;border:2px solid #00707c;border-radius:3px}" +
            "li.note:before{border:none;content:'\\2022';color:#00707c;font-weight:bold;top:-1px;left:6px;width:auto;height:auto}" +
            "small{color:#666}.names{color:#333}.foot{margin-top:26px;color:#666;font-size:13px}.page{page-break-after:always}.page:last-child{page-break-after:auto}" +
            "@media print{body{margin:0}}";
        internal static string Html(NextStepsInfo info) { return Html(info, info.Users); }
        internal static string Html(NextStepsInfo info, IEnumerable<NextStepsUser> users)
        {
            var html = new StringBuilder("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><meta http-equiv=\"X-UA-Compatible\" content=\"IE=edge\"><title>What to do next</title><style>" + Style + "</style></head><body>");
            foreach (var user in users) Page(html, info, user);
            html.Append("</body></html>");
            return html.ToString();
        }
        static string E(string text) { return WebUtility.HtmlEncode(text ?? ""); }
        static void Page(StringBuilder html, NextStepsInfo info, NextStepsUser user)
        {
            // Entra users sign in with their address: "AzureAD\jsmith@example.com" is shown without the prefix.
            string signIn = user.Account.StartsWith("AzureAD\\", StringComparison.OrdinalIgnoreCase) ? user.Account.Substring(8) : user.Account, name = signIn.Substring(signIn.LastIndexOf('\\') + 1).Split('@')[0];
            html.Append("<div class=\"page\"><h1>What to do next</h1>");
            html.Append("<p class=\"lead\">Hi " + E(name) + ". Your files and settings were moved to this PC (<b>" + E(info.NewComputer) + "</b>)" + (String.IsNullOrEmpty(info.OldComputer) ? "" : " from <b>" + E(info.OldComputer) + "</b>") + " on " + E(info.Restored.ToString("MMMM d, yyyy")) + ". Tick each box as you go.</p>");

            html.Append("<h2>1. Sign back in</h2><ul>");
            html.Append("<li>Sign in to Windows as <b>" + E(signIn) + "</b>. The first sign-in can take a few minutes.</li>");
            html.Append("<li><b>OneDrive:</b> open it and sign in. Files that were only in the cloud come back from there" + (info.CloudItems > 0 ? " (" + info.CloudItems + " online-only item(s) were not copied for this reason)" : "") + ".</li>");
            html.Append("<li><b>Web browser</b> (Edge, Chrome or Firefox): sign in to turn on sync, so your bookmarks and saved passwords come back. If a site asks for a password again, sign in once and let the browser save it.</li>");
            html.Append("<li><b>Outlook and Teams:</b> open each one and sign in. Email downloads again on its own.</li>");
            html.Append("<li>Any other program that asks you to sign in again, such as Microsoft 365 apps.</li></ul>");

            html.Append("<h2>2. Programs</h2><ul>");
            if (info.StillInstalling) html.Append("<li class=\"note\"><b>Some programs are still being installed.</b> Please don't restart or shut down the PC yet. This page is updated when they are done.</li>");
            if (info.Installed.Count > 0) html.Append("<li class=\"note\">Already installed for you: <span class=\"names\">" + E(Names(info.Installed, 25)) + "</span></li>");
            if (info.NotInstalled.Count > 0) html.Append("<li>Still to install (ask your technician if you need them): <span class=\"names\">" + E(Names(info.NotInstalled, 25)) + "</span></li>");
            if (user.StoreApps.Count > 0) html.Append("<li><b>Microsoft Store apps</b> to get again: open <b>Store apps to reinstall</b> on your desktop and click each one (" + user.StoreApps.Count + ").</li>");
            if (info.Games.Count > 0) html.Append("<li><b>Games</b> to install again from their launcher (your saves came across): <span class=\"names\">" + E(Names(info.Games, 25)) + "</span></li>");
            if (info.Restart) html.Append("<li><b>Restart the PC</b> once to finish setting up some programs.</li>");
            if (info.Installed.Count == 0 && info.NotInstalled.Count == 0 && user.StoreApps.Count == 0 && info.Games.Count == 0 && !info.Restart && !info.StillInstalling) html.Append("<li class=\"note\">Nothing to do here.</li>");
            html.Append("</ul>");

            html.Append("<h2>3. Check</h2><ul>");
            html.Append("<li>Your Desktop, Documents, Pictures and Downloads look the way you left them.</li>");
            if (user.MissingShortcuts.Count > 0) html.Append("<li>These shortcuts point to programs that aren't on this PC yet: <span class=\"names\">" + E(Names(user.MissingShortcuts.Select(Shortcut), 20)) + "</span></li>");
            var drives = user.Setup == null ? new List<KeyValuePair<string, string>>() : user.Setup.Drives; string printer = user.Setup == null ? null : user.Setup.DefaultPrinter;
            if (drives.Count > 0) html.Append("<li><b>Network drives:</b> in File Explorer, check that these open: <span class=\"names\">" + E(Names(drives.Select(p => p.Key + " (" + p.Value + ")"), 12)) + "</span>. If one is missing, right-click <b>This PC</b>, choose <b>Map network drive</b>, and use the same letter and address.</li>");
            html.Append("<li><b>Printers:</b> print a test page" + (printer != null || info.Printers ? " and choose your default printer in Settings &gt; Bluetooth &amp; devices &gt; Printers &amp; scanners" : "") + "." + (printer == null ? "" : " On the old PC it was <b>" + E(printer) + "</b>.") + "</li>");
            html.Append("<li>Anything missing or not working? Tell your technician before the old PC is wiped.</li></ul>");

            html.Append("<p class=\"foot\">Written by Profile Wizard for " + E(user.Account) + " on " + E(info.Restored.ToString("yyyy-MM-dd HH:mm")) + ". You can delete this file when you're done.</p></div>");
        }
        // "C:\Users\x\Desktop\Zoom.lnk -> C:\...\Zoom.exe" → "Zoom"
        static string Shortcut(string line)
        {
            string part = line.Split(new[] { " -> ", " → " }, StringSplitOptions.None)[0].Trim();
            string file = Path.GetFileNameWithoutExtension(part);
            return String.IsNullOrWhiteSpace(file) ? part : file;
        }
        internal static string Names(IEnumerable<string> names, int max)
        {
            var list = names.Where(n => !String.IsNullOrWhiteSpace(n)).ToList();
            string text = String.Join(", ", list.Take(max));
            return list.Count > max ? text + ", and " + (list.Count - max) + " more" : text;
        }

        // ---------- saving ----------
        // Saves each user's page on their desktop (and OneDrive desktops). Never fails the restore.
        // existingOnly: update a page the user still has, never put back one they deleted.
        internal static List<string> Save(NextStepsInfo info, Action<string> log, bool existingOnly = false)
        {
            var saved = new List<string>();
            foreach (var user in info.Users)
            {
                string html = Html(info, new[] { user }); bool any = false;
                foreach (string desktop in StoreApps.DesktopFolders(user.Profile))
                    try { string file = Path.Combine(desktop, FileName); if (existingOnly && !File.Exists(Migration.Fs(file))) continue; File.WriteAllText(Migration.Fs(file), html, new UTF8Encoding(false)); saved.Add(file); any = true; }
                    catch (IOException) { } catch (UnauthorizedAccessException) { }
                if (any || !existingOnly) log(any ? "NEXT STEPS: " + user.Account + ": the \"" + FileName + "\" page is on the user's desktop. Print it from Restore > Next steps." : "WARNING: NEXT STEPS: " + user.Account + ": the next-steps page could not be saved on the user's desktop; print it from Restore > Next steps.");
            }
            return saved;
        }

        // ---------- window (print) ----------
        internal static Form Window(Form owner, string html)
        {
            int dpi = owner.DeviceDpi; Func<int, int> d = n => n * dpi / 96;
            var form = new Form { Name = "NextStepsWindow", Text = "What to do next", AutoScaleMode = AutoScaleMode.None, Font = new Font(UiTypography.Family, 10), StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, ShowInTaskbar = false };
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(d(16)), ColumnCount = 1, RowCount = 2 };
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var page = new WebBrowser { Name = "NextStepsPage", Dock = DockStyle.Fill, AllowWebBrowserDrop = false, IsWebBrowserContextMenuEnabled = false, WebBrowserShortcutsEnabled = true, ScriptErrorsSuppressed = true, DocumentText = html };
            root.Controls.Add(page, 0, 0);
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Margin = new Padding(0, d(10), 0, 0) };
            var close = new DarkButton { Text = "Close", Size = new Size(d(110), d(36)), DialogResult = DialogResult.Cancel };
            var print = new DarkButton { Name = "NextStepsPrint", Text = "Print…", Tag = "primary", Size = new Size(d(130), d(36)) };
            print.Click += delegate { try { page.ShowPrintDialog(); } catch (Exception ex) { MessageBox.Show(form, "Printing could not start: " + ex.Message, "What to do next"); } };
            buttons.Controls.Add(close); buttons.Controls.Add(print);
            root.Controls.Add(buttons, 0, 1); form.Controls.Add(root); form.CancelButton = close;
            DarkTheme.Apply(form); UiTypography.SizeDialog(form, 860, 820, 600, 480);
            return form;
        }
    }
}
