using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using System.Reflection;
using ProfileBridge;

static class UiSmoke
{
    static void Layout(Control control)
    {
        var handle = control.Handle;
        control.PerformLayout();
        foreach (Control child in control.Controls) Layout(child);
    }
    static Control Find(Control control, string text)
    {
        if (control.Text == text) return control;
        foreach (Control child in control.Controls) { var found = Find(child, text); if (found != null) return found; }
        return null;
    }
    static void TestSelection(Control control)
    {
        var list = control as ProfilePicker;
        if (list != null)
        {
            int active = list.Items.Add(new Profile { Account = "EXAMPLE\\active-user", Path = "C:\\Users\\active-user", Loaded = true });
            list.SetItemChecked(active, true);
            if (!list.GetItemChecked(active)) throw new Exception("Active user cannot be selected for backup.");
            int system = list.Items.Add(new Profile { Account = "SYSTEM", Special = true });
            list.SetItemChecked(system, true);
            if (list.GetItemChecked(system)) throw new Exception("System profile selection should be blocked.");
            list.Items.Clear();
            Console.WriteLine("PASS active profile selectable; system profile blocked.");
        }
        foreach (Control child in control.Controls) TestSelection(child);
    }
    [STAThread]
    static void Main()
    {
        Application.EnableVisualStyles();
        using (var form = new MainForm())
        {
            using (var icon = typeof(MainForm).Assembly.GetManifestResourceStream("ProfileBridge.ico"))
            {
                if (icon == null) Console.WriteLine("PASS default UI build omits the custom icon.");
                else using (var reader = new BinaryReader(icon))
                {
                    if (reader.ReadUInt16() != 0 || reader.ReadUInt16() != 1 || reader.ReadUInt16() != 7) throw new Exception("Application icon does not contain the seven expected sizes.");
                    Console.WriteLine("PASS optional application icon embedded with seven sizes.");
                }
            }
            Layout(form);
            var switcher = (PageSwitcher)typeof(MainForm).GetField("tabs", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
            for (int selected = 0; selected < 6; selected++)
            {
                switcher.SelectedIndex = selected; Layout(form);
                var expectedTitles = new[] { "Create a backup", "Restore user profiles", "Remove local profiles", "Glary Utility", "WizTree", "Entra migration setup" };
                if (Find(form, expectedTitles[selected]) == null) throw new Exception("Page heading did not follow selected navigation.");
                int count = 0;
                foreach (Control tabButton in switcher.Navigation.Controls)
                {
                    if (!switcher.Navigation.ClientRectangle.Contains(tabButton.Bounds)) throw new Exception("Navigation tab is clipped.");
                    using (var bitmap = new Bitmap(tabButton.Width, tabButton.Height))
                    {
                        tabButton.DrawToBitmap(bitmap, tabButton.ClientRectangle);
                        if (bitmap.GetPixel(16, tabButton.Height / 2).ToArgb() == DarkTheme.Accent.ToArgb()) count++;
                    }
                }
                if (count != 1) throw new Exception("Exactly one tab must show the persistent accent marker.");
            }
            switcher.SelectedIndex = 0;
            Console.WriteLine("PASS navigation fits and preserves one active marker on every page.");
            TestSelection((Control)typeof(MainForm).GetField("profiles", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form));
            var demoList = (ProfilePicker)typeof(MainForm).GetField("profiles", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
            demoList.Items.Add(new Profile { Account = "EXAMPLE\\sampleuser", Path = "C:\\Users\\sampleuser", Loaded = true });
            demoList.Items.Add(new Profile { Account = "SAMPLE-PC\\Administrator", Path = "C:\\Users\\Administrator" });
            demoList.SetItemChecked(0, true); demoList.SetItemChecked(1, true);
            var previewName = (TextBox)typeof(MainForm).GetField("archiveName", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
            if (!previewName.Text.EndsWith("-sampleuser-administrator.zip")) throw new Exception("Archive name preview does not follow the selected profiles.");
            ((TextBox)typeof(MainForm).GetField("backup", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form)).Text = "E:\\Profile backups";
            ((TextBox)typeof(MainForm).GetField("restoreFolder", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form)).Text = "E:\\Profile backups\\" + previewName.Text;
            Console.WriteLine("PASS automatic archive name preview follows selected profiles.");
            var simulated = new ProgressTracker(); simulated.Stage("Backing up profiles", 100); simulated.Add(47);
            typeof(MainForm).GetField("busy", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, true);
            typeof(MainForm).GetField("operationProgress", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, simulated);
            form.RequestCancellation();
            var cancelButton = (Button)typeof(MainForm).GetField("cancel", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
            if (!simulated.CancellationRequested || cancelButton.Enabled || cancelButton.Text != "Cancelling…") throw new Exception("Cancel button state did not reflect the request.");
            typeof(MainForm).GetField("busy", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, false);
            cancelButton.Text = "Cancel";
            Console.WriteLine("PASS cancel request updates the operation and disables duplicate requests.");
            form.DisplayProgress(new ProgressStatus { Stage = "Backing up profiles", Completed = 47, Total = 100, Elapsed = TimeSpan.FromMinutes(12) + TimeSpan.FromSeconds(34), StageElapsed = TimeSpan.FromMinutes(10) }, true);
            var page = (Control)typeof(MainForm).GetField("tabs", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
            var lockControls = typeof(MainForm).GetMethod("SetOperationControls", BindingFlags.Instance | BindingFlags.NonPublic);
            lockControls.Invoke(form, new object[] { page, false });
            if (!Find(form, "Save to folder").Enabled || !previewName.ReadOnly || demoList.Enabled) throw new Exception("Working state must preserve label readability and lock inputs.");
            Console.WriteLine("PASS working state keeps labels enabled and locks editable controls.");
            using (var bitmap = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
                bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "preview.png"));
            }
            lockControls.Invoke(form, new object[] { page, true });
            ((PageSwitcher)typeof(MainForm).GetField("tabs", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form)).SelectedIndex = 1;
            Layout(form);
            using (var bitmap = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
                bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "restore-preview.png"));
            }
            form.Size = form.MinimumSize; Layout(form);
            Rectangle cancelBounds = form.RectangleToClient(cancelButton.RectangleToScreen(cancelButton.ClientRectangle));
            if (!form.ClientRectangle.Contains(cancelBounds)) throw new Exception("Cancel button is clipped in the compact layout.");
            var restoreButton = Find(form, "Restore selected");
            var scrollParent = restoreButton.Parent;
            while (scrollParent != null && !(scrollParent is ScrollableControl && ((ScrollableControl)scrollParent).AutoScroll)) scrollParent = scrollParent.Parent;
            if (scrollParent == null) throw new Exception("Compact restore page has no scrolling container.");
            ((ScrollableControl)scrollParent).ScrollControlIntoView(restoreButton); Layout(form);
            Rectangle actionBounds = scrollParent.RectangleToClient(restoreButton.RectangleToScreen(restoreButton.ClientRectangle));
            if (!scrollParent.ClientRectangle.Contains(actionBounds)) throw new Exception("Restore actions cannot be reached by scrolling.");
            Console.WriteLine("PASS compact layout can scroll to restore actions.");
            using (var bitmap = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
                bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "compact-preview.png"));
            }
            Console.WriteLine("PASS compact layout keeps the cancel button visible.");
            form.Size = new Size(1180, 900); switcher.SelectedIndex = 0; Layout(form);
            var folderChoice = Find(form, "Selected folders…"); folderChoice.GetType().GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(folderChoice, new object[] { EventArgs.Empty });
            if (!previewName.Text.EndsWith("-folders.zip")) throw new Exception("Folder transfer choice does not update the archive preview.");
            switcher.SelectedIndex = 2; Layout(form);
            typeof(MainForm).GetField("cleanupInventory", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form, new System.Collections.Generic.List<Profile> {
                new Profile { Account = "PC\\Administrator", Path = "C:\\Users\\Administrator", Sid = "S-1-5-21-500" },
                new Profile { Account = "DOMAIN\\tech-support", Path = "C:\\Users\\tech-support", Sid = "S-1-5-21-501" },
                new Profile { Account = "DOMAIN\\active", Path = "C:\\Users\\active", Loaded = true, Sid = "S-1-5-21-502" },
                new Profile { Account = "DOMAIN\\student", Path = "C:\\Users\\student", Sid = "S-1-5-21-503" }
            });
            typeof(MainForm).GetMethod("FilterCleanup", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(form, null);
            var removalList = (CheckedListBox)typeof(MainForm).GetField("cleanupProfiles", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
            if (removalList.Items.Count != 4) throw new Exception("Protected and active users should remain visible.");
            for (int i = 0; i < 4; i++) removalList.SetItemChecked(i, true);
            if (removalList.CheckedItems.Count != 1 || !removalList.CheckedItems[0].ToString().Contains("student")) throw new Exception("Only an eligible inactive user can be selected for deletion.");
            Console.WriteLine("PASS removal list shows protected accounts and prevents their selection.");
            using (var bitmap = new Bitmap(form.Width, form.Height)) { form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size)); bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "removal-preview.png")); }
            Console.WriteLine("PASS prominent selected-folder action updates capture mode.");
            switcher.SelectedIndex = 3; Layout(form);
            using (var bitmap = new Bitmap(form.Width, form.Height)) { form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size)); bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "glary-preview.png")); }
            string toolsRoot = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "portable-tool-" + Guid.NewGuid().ToString("N"));
            string launcher = Path.Combine(toolsRoot, "Tools", "Glary Utilities", "Integrator_Portable.exe"); Directory.CreateDirectory(Path.GetDirectoryName(launcher)); File.WriteAllText(launcher, "synthetic path fixture, never executed");
            string remembered = PortableTools.RememberPath(toolsRoot, launcher);
            if (Path.IsPathRooted(remembered) || PortableTools.FindGlary(toolsRoot, "") != launcher || PortableTools.FindGlary(toolsRoot, remembered) != launcher) throw new Exception("Portable launcher discovery or relative path storage failed.");
            File.Delete(launcher);
            if (PortableTools.FindGlary(toolsRoot, remembered) != "") throw new Exception("Missing launcher should require selection.");
            string included = Path.Combine(toolsRoot, "guportable", "Integrator_Portable.exe"); Directory.CreateDirectory(Path.GetDirectoryName(included)); File.WriteAllText(included, "fixture, never execute");
            if (PortableTools.FindGlary(toolsRoot, "missing-saved-tool.exe") != included) throw new Exception("Included Glary folder was not detected.");
            Console.WriteLine("PASS included Glary discovery and portable paths resolve without launching external software.");
            string folderRoot = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "folder-dialog-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(folderRoot, "user1", "Desktop")); Directory.CreateDirectory(Path.Combine(folderRoot, "user1", "Documents")); Directory.CreateDirectory(Path.Combine(folderRoot, "user2", "Downloads"));
            using (var chooser = new FolderSelection(new System.Collections.Generic.List<Profile> { new Profile {Sid="one",Account="DOMAIN\\alice",Path=Path.Combine(folderRoot,"user1")}, new Profile {Sid="two",Account="DOMAIN\\bob",Path=Path.Combine(folderRoot,"user2")} }))
            {
                Layout(chooser);
                var choices = (System.Collections.Generic.Dictionary<string,ProfilePicker>)typeof(FolderSelection).GetField("lists",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(chooser);
                var selectedAccount = (ComboBox)typeof(FolderSelection).GetField("account",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(chooser);
                var acceptFolders = (Button)typeof(FolderSelection).GetField("accept",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(chooser);
                if(acceptFolders.Enabled) throw new Exception("Folder selector must require choices for every account.");
                choices["one"].SetItemChecked(0,true); selectedAccount.SelectedIndex=1; choices["two"].SetItemChecked(0,true); selectedAccount.SelectedIndex=0;
                if(!acceptFolders.Enabled || !choices["one"].GetItemChecked(0)) throw new Exception("Folder choices did not survive account switching.");
                var accountLabel=(Label)typeof(FolderSelection).GetField("accountName",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(chooser); if(accountLabel.Height>44 || accountLabel.Width<100 || !accountLabel.Text.Contains("alice")) throw new Exception("Account selector label is clipped or incorrect.");
                using(var bitmap=new Bitmap(chooser.Width,chooser.Height)) {chooser.DrawToBitmap(bitmap,new Rectangle(Point.Empty,chooser.Size));bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"folders-preview.png"));}
                chooser.Size=chooser.MinimumSize;Layout(chooser);
                Rectangle footerBounds=chooser.RectangleToClient(acceptFolders.RectangleToScreen(acceptFolders.ClientRectangle));if(!chooser.ClientRectangle.Contains(footerBounds))throw new Exception("Folder selection footer is clipped.");
                acceptFolders.GetType().GetMethod("OnClick",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(acceptFolders,new object[] {EventArgs.Empty});if(chooser.Selection["one"].Count!=1||chooser.Selection["two"].Count!=1)throw new Exception("Folder selector result lost per-account scope.");
            }
            Console.WriteLine("PASS folder selector retains per-account choices, validates readiness, and fits its compact footer.");
            switcher.SelectedIndex=4;Layout(form);
            using(var bitmap=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"wiztree-preview.png"));}
            switcher.SelectedIndex=5;Layout(form);
            using(var bitmap=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"entra-preview.png"));}
            string wizFolder=Path.Combine(toolsRoot,"wiztree");Directory.CreateDirectory(wizFolder);string wizPath=Path.Combine(wizFolder,Environment.Is64BitOperatingSystem?"WizTree64.exe":"WizTree.exe");File.WriteAllText(wizPath,"fixture, never execute");
            if(PortableTools.FindWizTree(toolsRoot,"")!=wizPath)throw new Exception("Included WizTree was not found.");
            var plan=new EntraPlan {SourceAccount="EXAMPLE\\sampleuser",DestinationSuffix="@example.org"};
            if(plan.ProposedUPN()!="sampleuser@example.org"||plan.ConfigureAutomaticSignIn)throw new Exception("Entra account proposal is incorrect.");
            Console.WriteLine("PASS WizTree discovery and Entra proposal generation without running tools or changing identities.");
            using (var theme = new ThemeSettings())
            {
                Layout(theme);
                using (var bitmap = new Bitmap(theme.Width, theme.Height)) { theme.DrawToBitmap(bitmap, new Rectangle(Point.Empty, theme.Size)); bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "theme-preview.png")); }
            }
            Console.WriteLine("UI constructed and rendered without opening a window.");
        }
    }
}
