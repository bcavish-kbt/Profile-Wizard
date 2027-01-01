using System;
using System.IO;
using System.Windows.Forms;
using System.Drawing;
using System.Web.Script.Serialization;

namespace ProfileWizard
{
    public sealed class EntraPlan
    {
        public string Workflow = "Transfer to a new computer";
        public string SourceDomain = "EXAMPLE";
        public string DestinationSuffix = "example.org";
        public string SourceAccount = "sampleuser";
        public string Status = "Preparation only; joining and identity conversion are not implemented";
        public bool PreserveComputerName = true;
        public bool SuggestUserAtSignIn = true;
        public bool ConfigureAutomaticSignIn = false;
        public string ProposedUPN()
        {
            string user = (SourceAccount ?? "").Trim(); int slash = user.LastIndexOf('\\'); if (slash >= 0) user = user.Substring(slash + 1);
            string suffix = (DestinationSuffix ?? "").Trim().TrimStart('@');
            if (String.IsNullOrWhiteSpace(user) || user.IndexOfAny(new[] { '@', ' ', '/', '\r', '\n' }) >= 0 || Uri.CheckHostName(suffix) != UriHostNameType.Dns || suffix.IndexOf('.') < 0) throw new IOException("Enter a username and a valid sign-in domain, such as example.org.");
            return user + "@" + suffix.ToLowerInvariant();
        }
    }
    sealed class EntraSetup : UserControl
    {
        readonly ComboBox workflow = new DarkComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
        readonly TextBox domain = new TextBox { Dock = DockStyle.Fill }, suffix = new TextBox { Dock = DockStyle.Fill }, source = new TextBox { Dock = DockStyle.Fill };
        readonly Label mapping = new Label { Dock = DockStyle.Fill, AutoEllipsis = true };
        string SettingsPath { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "migration-settings.json"); } }
        public EntraSetup(Action<Action> run, Action<string> log)
        {
            Dock = DockStyle.Fill; AutoScroll = true; AutoScrollMinSize = new Size(0, 430);
            var layout = new TableLayoutPanel { Dock = DockStyle.Top, Height = 414, Padding = new Padding(18), ColumnCount = 2, RowCount = 8 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190)); layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            foreach (int h in new[] { 44,44,44,44,40,56,48,48 }) layout.RowStyles.Add(new RowStyle(SizeType.Absolute, h));
            workflow.Items.AddRange(new object[] { "Transfer to a new computer", "Convert this computer" });
            EntraPlan plan = new EntraPlan(); try { if (File.Exists(SettingsPath)) plan = new JavaScriptSerializer().Deserialize<EntraPlan>(File.ReadAllText(SettingsPath)) ?? plan; } catch (Exception ex) { log("Could not load Entra setup: " + ex.Message); }
            workflow.SelectedIndex = plan.Workflow == "Convert this computer" ? 1 : 0; domain.Text = plan.SourceDomain; suffix.Text = plan.DestinationSuffix; source.Text = plan.SourceAccount;
            var workflowButton=new DarkButton {Text=Convert.ToString(workflow.SelectedItem),Dock=DockStyle.Fill};workflowButton.Click+=delegate{workflow.SelectedIndex=(workflow.SelectedIndex+1)%2;workflowButton.Text=Convert.ToString(workflow.SelectedItem);};AddRow(layout, "Device workflow", workflowButton, 0); AddRow(layout, "Source AD domain", domain, 1); AddRow(layout, "Entra sign-in domain", suffix, 2); AddRow(layout, "Source username", source, 3);
            layout.Controls.Add(mapping, 0, 4); layout.SetColumnSpan(mapping, 2);
            var note = new Label { Text = "Preserves the preassigned computer name and suggests the destination username.\nThis screen saves preparation settings only. Account resolution, domain changes, and Entra profile migration are not enabled.", Dock = DockStyle.Fill, Tag = "secondary" }; layout.Controls.Add(note, 0, 5); layout.SetColumnSpan(note, 2);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
            var save = new DarkButton { Text = "Save setup", Width = 150, Height = 38 };
            save.Click += delegate { try { var value = Value(); value.ProposedUPN(); File.WriteAllText(SettingsPath, new JavaScriptSerializer().Serialize(value)); log("Saved Entra preparation settings: " + SettingsPath); } catch (Exception ex) { MessageBox.Show(ex.Message, "Entra setup"); } };
            var inspect = new DarkButton { Text = "Inspect this PC", Width = 150, Height = 38 };
            inspect.Click += delegate { run(delegate { log("Read-only device identity report. Network readiness and destination-account resolution have not been validated."); Migration.Run(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "dsregcmd.exe"), "/status", log); }); };
            actions.Controls.Add(save); actions.Controls.Add(inspect); layout.Controls.Add(actions, 0, 6); layout.SetColumnSpan(actions, 2);
            layout.Controls.Add(new Label { Text = "Inspect this PC writes its join-state report to the activity log. No passwords are saved.", Dock = DockStyle.Fill, Tag = "secondary" }, 0, 7); layout.SetColumnSpan(layout.GetControlFromPosition(0, 7), 2);
            source.TextChanged += delegate { Preview(); }; suffix.TextChanged += delegate { Preview(); }; domain.TextChanged += delegate { Preview(); }; Controls.Add(layout);
            // Work-in-progress banner, in fixed colors (Tag "swatch" keeps the theme off it) so it reads on any background.
            // Added after the form, so it docks above it.
            var banner = new Label { Name = "EntraWorkInProgress", Tag = "swatch", Dock = DockStyle.Top, AutoSize = false, BackColor = Color.FromArgb(255, 193, 7), ForeColor = Color.Black, Padding = new Padding(14, 10, 14, 10), Font = new Font(UiTypography.Family, 10, FontStyle.Bold), UseMnemonic = false,
                Text = "\u26A0  WORK IN PROGRESS: this page only saves a migration plan and reads this PC's join state. It does not join Entra, change domains or move profiles yet. To restore a backup into an Entra account on a PC that is already joined, use Restore user(s) on the Restore page (preview)." };
            Controls.Add(banner);
            Action fitBanner = delegate { int height = banner.GetPreferredSize(new Size(Math.Max(200, ClientSize.Width), 0)).Height; if (banner.Height != height) banner.Height = height; AutoScrollMinSize = new Size(0, 430 + height); };
            SizeChanged += delegate { fitBanner(); }; HandleCreated += delegate { fitBanner(); }; fitBanner();
            Preview();foreach(var input in new[]{domain,suffix,source}){input.BorderStyle=BorderStyle.FixedSingle;input.BackColor=Color.FromArgb(42,48,58);input.ForeColor=Color.White;}
        }
        EntraPlan Value() { return new EntraPlan { Workflow = Convert.ToString(workflow.SelectedItem), SourceDomain = domain.Text.Trim(), SourceAccount = source.Text.Trim(), DestinationSuffix = suffix.Text.Trim().TrimStart('@') }; }
        void Preview() { try { mapping.Text = "Proposed account: " + domain.Text.Trim() + "\\" + source.Text.Trim().Substring(source.Text.Trim().LastIndexOf('\\') + 1) + "  →  " + Value().ProposedUPN() + " (not yet verified)"; } catch { mapping.Text = "Enter a username and Entra sign-in domain to preview the proposed account."; } }
        static void AddRow(TableLayoutPanel layout, string title, Control field, int row) { layout.Controls.Add(new Label { Text = title, AutoSize = true, Padding = new Padding(0, 6, 0, 0) }, 0, row); field.Margin = new Padding(0, 4, 0, 4); layout.Controls.Add(field, 1, row); }
    }
}
