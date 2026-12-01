using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace ProfileBridge
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
    sealed class MainForm : Form
    {
        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
        const int WmNcLButtonDown = 0xA1, HtCaption = 2;
        readonly ProfilePicker profiles = new ProfilePicker { Dock = DockStyle.Fill, CheckOnClick = true, HorizontalScrollbar = true, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 86 };
        readonly CheckedListBox cleanupProfiles = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, HorizontalScrollbar = true };
        readonly CheckBox protectStaff = new DarkCheckBox { Text = "Protect tech*, admin*, administrator", AutoSize = true, Checked = true };
        readonly TextBox customExclusions = new TextBox { Dock = DockStyle.Fill, MaxLength = 4000 };
        readonly Label cleanupCount = new Label { Dock = DockStyle.Fill, AutoSize = true };
        readonly Label pageTitle = new Label { Font = new Font("Segoe UI", 28, FontStyle.Regular), AutoSize = true };
        readonly Label pageDescription = new Label { Font = new Font("Segoe UI", 12), AutoSize = true, Tag = "secondary" };
        readonly TextBox glaryPath = new TextBox { Dock = DockStyle.Fill, ReadOnly = true };
        readonly TextBox wiztreePath = new TextBox { Dock = DockStyle.Fill, ReadOnly = true };
        List<Profile> cleanupInventory = new List<Profile>();
        bool cleanupRefreshPending;
        sealed class RemovalRow
        {
            public Profile Profile;
            public string Protection;
            public override string ToString() { return Profile.Account + "  |  " + Profile.Path + (String.IsNullOrEmpty(Protection) ? "  [ELIGIBLE]" : "  [" + Protection + "]"); }
        }
        string CleanupRules { get { return (protectStaff.Checked ? "tech*;admin*;administrator;" : "") + customExclusions.Text; } }
        readonly TextBox backup = new TextBox { Dock = DockStyle.Fill };
        readonly TextBox share = new TextBox { Dock = DockStyle.Fill };
        readonly TextBox restoreFolder = new TextBox { Dock = DockStyle.Fill };
        readonly TextBox archiveName = new TextBox { Dock = DockStyle.Fill, ReadOnly = true };
        readonly CheckBox printers = new DarkCheckBox { Text = "Include printers", AutoSize = true, Checked = true };
        readonly CheckBox compression = new DarkCheckBox { Text = "Compress backup", AutoSize = true, Checked = true };
        readonly CheckBox foldersOnly = new DarkCheckBox { Text = "Only selected folders", AutoSize = true };
        readonly TextBox output = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = true, Font = new Font("Consolas", 10) };
        readonly Label state = new Label { Text = "Ready", Dock = DockStyle.Fill, AutoEllipsis = true };
        readonly Label timing = new Label { Text = "Elapsed 00:00:00   |   Est. remaining (this phase): —", Dock = DockStyle.Fill, AutoEllipsis = true };
        readonly ProgressBar progress = new DarkProgressBar { Dock = DockStyle.Fill, Style = ProgressBarStyle.Continuous };
        readonly Timer statusTimer = new Timer { Interval = 250 };
        readonly Button cancel = new DarkButton { Text = "Cancel", Enabled = false, Dock = DockStyle.Fill };
        ProgressTracker operationProgress;
        readonly PageSwitcher tabs = new PageSwitcher { Dock = DockStyle.Fill };
        readonly DataGridView restoreGrid = new DataGridView { Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor = Color.White };
        readonly Label restoreEmpty = new Label { Text = "Choose a backup ZIP or folder to review profiles and restore actions.", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter };
        readonly CheckBox suggestSignIn = new DarkCheckBox { Text = "Suggest selected account on next sign-in", AutoSize = true, Checked = true };
        readonly ComboBox signInAccount = new DarkComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
        readonly Dictionary<string, string> signInTargets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        bool busy;
        string logPath;
        readonly object logGate = new object();
        readonly StringBuilder pendingLog = new StringBuilder();
        StreamWriter logWriter;
        static readonly Font ProfileNameFont = new Font("Segoe UI", 12, FontStyle.Bold);
        static readonly Font ProfilePathFont = new Font("Segoe UI", 10);
        static readonly Font ProfileBadgeFont = new Font("Segoe UI", 8, FontStyle.Bold);
        public MainForm()
        {
            LoadPalette();
            var productInfo = (System.Reflection.AssemblyProductAttribute)Attribute.GetCustomAttribute(typeof(MainForm).Assembly, typeof(System.Reflection.AssemblyProductAttribute));
            string productName = productInfo == null ? "Profile Wizard" : productInfo.Product;
            cleanupProfiles.ItemCheck += delegate(object sender, ItemCheckEventArgs e) { var row = cleanupProfiles.Items[e.Index] as RemovalRow; var p = row == null ? null : row.Profile; if (p == null || p.Special || p.Loaded || Migration.ExcludedProfile(p, CleanupRules)) e.NewValue = CheckState.Unchecked; };
            Text = productName + " " + typeof(MainForm).Assembly.GetName().Version.ToString(3);
            using (var iconStream = typeof(MainForm).Assembly.GetManifestResourceStream("ProfileBridge.ico"))
                if (iconStream != null) using (var appIcon = new Icon(iconStream)) Icon = (Icon)appIcon.Clone();
            FormBorderStyle = FormBorderStyle.None;
            Size = new Size(1180, 900); MinimumSize = new Size(820, 620); StartPosition = FormStartPosition.CenterScreen; AutoScaleMode = AutoScaleMode.Dpi;
            KeyPreview = true;
            KeyDown += delegate(object sender, KeyEventArgs e) { if (e.KeyCode == Keys.Escape && busy) { e.Handled = true; e.SuppressKeyPress = true; RequestCancellation(); } };
            Font = new Font("Segoe UI", 12);
            var shell = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = DarkTheme.Background, Margin = Padding.Empty };
            shell.RowCount = 3; shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 48)); shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 52)); shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var windowBar = new Panel { Dock = DockStyle.Fill, BackColor = DarkTheme.Surface, Padding = new Padding(18, 0, 8, 0) };
            var brand = new PictureBox { Size = new Size(38, 38), Location = new Point(12, 5), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Transparent };
            using (var logoStream = typeof(MainForm).Assembly.GetManifestResourceStream("ProfileWizard.png")) if (logoStream != null) using (var logo = Image.FromStream(logoStream)) brand.Image = new Bitmap(logo);
            var windowTitle = new Label { Text = productName + "   v" + typeof(MainForm).Assembly.GetName().Version.ToString(2), AutoEllipsis = true, Size = new Size(440, 28), Location = new Point(54, 14), Font = new Font("Segoe UI", 11, FontStyle.Bold), ForeColor = DarkTheme.Text };
            if (typeof(MainForm).Assembly.GetManifestResourceInfo("ProfileWizard.png") == null) { brand.Visible = false; windowTitle.Left = 14; }
            var windowButtons = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 224, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = DarkTheme.Surface, Padding = new Padding(0), Margin = Padding.Empty };
            var themeButton = new Button { Text = "Theme", Width = 88, Height = 40, FlatStyle = FlatStyle.Flat, ForeColor = DarkTheme.Text, BackColor = DarkTheme.Surface, Font = new Font("Segoe UI", 10), TabStop = false };
            themeButton.FlatAppearance.BorderSize = 0; themeButton.Click += delegate { ChoosePalette(); };
            var minimize = new Button { Text = "—", Width = 42, Height = 40, FlatStyle = FlatStyle.Flat, ForeColor = DarkTheme.Text, BackColor = DarkTheme.Surface, Font = new Font("Segoe UI", 12), TabStop = false };
            var maximize = new Button { Text = "□", Width = 42, Height = 40, FlatStyle = FlatStyle.Flat, ForeColor = DarkTheme.Text, BackColor = DarkTheme.Surface, Font = new Font("Segoe UI", 12), TabStop = false };
            var close = new Button { Text = "×", Width = 42, Height = 40, FlatStyle = FlatStyle.Flat, ForeColor = DarkTheme.Text, BackColor = DarkTheme.Surface, Font = new Font("Segoe UI", 16), TabStop = false };
            foreach (var b in new[] { minimize, maximize, close }) { b.FlatAppearance.BorderSize = 0; b.FlatAppearance.MouseOverBackColor = Color.FromArgb(50, 68, 91); b.FlatAppearance.MouseDownBackColor = DarkTheme.Accent; }
            close.FlatAppearance.MouseOverBackColor = Color.FromArgb(190, 55, 72);
            minimize.Click += delegate { WindowState = FormWindowState.Minimized; };
            maximize.Click += delegate { WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized; };
            close.Click += delegate { Close(); };
            foreach (var b in new[] { themeButton, minimize, maximize, close }) b.Margin = Padding.Empty;
            windowButtons.Controls.Add(themeButton); windowButtons.Controls.Add(minimize); windowButtons.Controls.Add(maximize); windowButtons.Controls.Add(close);
            windowBar.Controls.Add(brand); windowBar.Controls.Add(windowTitle); windowBar.Controls.Add(windowButtons);
            windowBar.Resize += delegate { windowTitle.Width = Math.Max(60, windowButtons.Left - windowTitle.Left - 12); };
            Action drag = delegate { ReleaseCapture(); SendMessage(Handle, WmNcLButtonDown, new IntPtr(HtCaption), IntPtr.Zero); };
            windowBar.MouseDown += delegate(object sender, MouseEventArgs e) { if (e.Button == MouseButtons.Left) drag(); };
            brand.MouseDown += delegate(object sender, MouseEventArgs e) { if (e.Button == MouseButtons.Left) drag(); };
            windowTitle.MouseDown += delegate(object sender, MouseEventArgs e) { if (e.Button == MouseButtons.Left) drag(); };
            windowBar.DoubleClick += delegate { WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized; };
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(36, 22, 36, 24), ColumnCount = 1, RowCount = 4, Tag = "canvas" };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 154));
            layout.Controls.Add(pageTitle, 0, 0);
            layout.Controls.Add(pageDescription, 0, 1);
            BuildCapture(); BuildRestore(); BuildCleanup(); BuildProfileMaintenance(); BuildWizTree(); BuildEntraSetup(); layout.Controls.Add(tabs, 0, 2);
            UpdatePageHeading();
            var activityCard = new RoundedCard { Dock = DockStyle.Fill, Padding = new Padding(16, 10, 16, 10), Margin = new Padding(0, 14, 0, 0) };
            var activity = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 4 };
            activity.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); activity.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112));
            activity.RowStyles.Add(new RowStyle(SizeType.Absolute, 30)); activity.RowStyles.Add(new RowStyle(SizeType.Absolute, 24)); activity.RowStyles.Add(new RowStyle(SizeType.Absolute, 4)); activity.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            activity.Controls.Add(state, 0, 0); activity.Controls.Add(timing, 0, 1);
            activity.Controls.Add(cancel, 1, 0); cancel.Click += delegate { RequestCancellation(); };
            activity.Controls.Add(progress, 0, 2); activity.SetColumnSpan(progress, 2);
            activity.Controls.Add(output, 0, 3); activity.SetColumnSpan(output, 2);
            activityCard.Controls.Add(activity); layout.Controls.Add(activityCard, 0, 3);
            statusTimer.Tick += delegate { RenderProgress(); };
            shell.Controls.Add(windowBar, 0, 0); shell.Controls.Add(tabs.Navigation, 0, 1); shell.Controls.Add(layout, 0, 2); Controls.Add(shell);
            profiles.DrawItem += DrawProfile;
            DarkTheme.Apply(this); state.ForeColor = DarkTheme.Text;
            backup.Text = AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            archiveName.Text = PackageArchives.FileName(Environment.MachineName, new List<Profile>());
            Shown += delegate
            {
                var workArea = Screen.FromControl(this).WorkingArea;
                Size = new Size(Math.Min(Width, workArea.Width - 24), Math.Min(Height, workArea.Height - 24));
                Location = new Point(workArea.Left + Math.Max(0, (workArea.Width - Width) / 2), workArea.Top + Math.Max(0, (workArea.Height - Height) / 2));
                RefreshProfiles();
            };
            tabs.SelectedIndexChanged += delegate
            {
                UpdatePageHeading();
                if (tabs.SelectedIndex != 2 || !Visible) return;
                if (busy) cleanupRefreshPending = true; else RefreshCleanup();
            };
            FormClosing += delegate(object sender, FormClosingEventArgs e) { if (busy) { e.Cancel = true; RequestCancellation(); } };
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTheme.TitleBar(Handle); }
        void UpdatePageHeading()
        {
            var titles = new[] { "Create a backup", "Restore user profiles", "Remove local profiles", "Glary Utility", "WizTree", "Entra migration setup" };
            var descriptions = new[] { "Capture full profiles or selected folders, then save or send your backup.", "Choose a backup, review its users, and select restore actions.", "Review local profiles and exclusions before removing profile data.", "Open the included portable maintenance tools in their own window.", "Inspect disk usage with the portable disk-space analyzer.", "Prepare account mapping and inspect this PC. Identity conversion is not available yet." };
            pageTitle.Text = titles[tabs.SelectedIndex]; pageDescription.Text = descriptions[tabs.SelectedIndex];
        }
        void DrawProfile(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= profiles.Items.Count) return;
            var profile = profiles.Items[e.Index] as Profile;
            if (profile == null) return;
            var g = e.Graphics; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            Color row = selected ? ControlPaint.Light(DarkTheme.Surface, 0.06f) : DarkTheme.Surface;
            using (var b = new SolidBrush(DarkTheme.Background)) g.FillRectangle(b, e.Bounds);
            using (var shape = RoundedCard.Shape(new Rectangle(e.Bounds.Left + 1, e.Bounds.Top + 4, e.Bounds.Width - 3, e.Bounds.Height - 10), 14)) { using (var b = new SolidBrush(row)) g.FillPath(b, shape); using (var pen = new Pen(selected ? DarkTheme.Accent : DarkTheme.Border)) g.DrawPath(pen, shape); }
            
            int box = 18, left = e.Bounds.Left + 16, top = e.Bounds.Top + (e.Bounds.Height - box) / 2;
            using (var path = RoundedCard.Shape(new Rectangle(left, top, box, box), 5))
            using (var fill = new SolidBrush(profiles.GetItemChecked(e.Index) ? DarkTheme.Accent : Color.FromArgb(22, 34, 50))) g.FillPath(fill, path);
            using (var path = RoundedCard.Shape(new Rectangle(left, top, box, box), 5))
            using (var edge = new Pen(profiles.GetItemChecked(e.Index) ? DarkTheme.Accent : DarkTheme.Muted)) g.DrawPath(edge, path);
            if (profiles.GetItemChecked(e.Index))
                using (var pen = new Pen(Color.White, 2.2f)) { g.DrawLine(pen, left + 4, top + 9, left + 8, top + 13); g.DrawLine(pen, left + 8, top + 13, left + 15, top + 5); }
            int textLeft = left + box + 14;
            TextRenderer.DrawText(g, Path.GetFileName((profile.Account ?? "Unknown account").Replace((char)92, (char)47)), ProfileNameFont, new Rectangle(textLeft, e.Bounds.Top + 16, Math.Max(20, e.Bounds.Width - textLeft - 105), 22), DarkTheme.Text, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, (profile.Path ?? "") + (profile.Loaded ? "  ·  IN USE" : ""), ProfilePathFont, new Rectangle(textLeft, e.Bounds.Top + 43, e.Bounds.Width - textLeft - 18, 20), DarkTheme.Muted, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
            string badge = profile.Special ? "SYSTEM" : String.IsNullOrEmpty(profile.Account) || profile.Account == profile.Sid || !profile.Account.Contains("\\") ? "UNKNOWN" : profile.Account.StartsWith(Environment.MachineName + "\\", StringComparison.OrdinalIgnoreCase) ? "LOCAL" : "DOMAIN";
            var badgeRect = new Rectangle(e.Bounds.Right - 88, e.Bounds.Top + 18, 72, 24);
            using (var path = RoundedCard.Shape(badgeRect, 10))
            using (var fill = new SolidBrush(profile.Special ? Color.FromArgb(82, 50, 58) : profile.Loaded ? Color.FromArgb(20, 80, 72) : Color.FromArgb(38, 56, 78))) g.FillPath(fill, path);
            TextRenderer.DrawText(g, badge, ProfileBadgeFont, badgeRect, profile.Special ? Color.FromArgb(255, 195, 199) : profile.Loaded ? Color.FromArgb(145, 245, 208) : DarkTheme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            if ((e.State & DrawItemState.Focus) == DrawItemState.Focus) e.DrawFocusRectangle();
        }
        static Button Button(string text, Action click)
        {
            var button = new DarkButton { Text = text, AutoSize = true, Height = 42, Font = new Font("Segoe UI", 11, FontStyle.Regular), Padding = new Padding(14, 7, 14, 7), Margin = new Padding(0, 4, 10, 4) };
            if (text.StartsWith("Create backup") || text == "Restore selected") button.Tag = "primary";
            button.Click += delegate { click(); }; return button;
        }
        static void Browse(TextBox text)
        {
            using (var dialog = new FolderBrowserDialog { Description = "Choose a folder", ShowNewFolderButton = true, SelectedPath = Directory.Exists(text.Text) ? text.Text : AppDomain.CurrentDomain.BaseDirectory }) if (dialog.ShowDialog() == DialogResult.OK) text.Text = dialog.SelectedPath;
        }
        static string PalettePath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Profile Wizard", "theme.txt"); } }
        static void LoadPalette()
        {
            try { var values = File.ReadAllLines(PalettePath); if (values.Length >= 2) DarkTheme.SetPalette(Color.FromArgb(unchecked((int)UInt32.Parse(values[0], System.Globalization.NumberStyles.HexNumber))), Color.FromArgb(unchecked((int)UInt32.Parse(values[1], System.Globalization.NumberStyles.HexNumber)))); if (values.Length >= 3) { DarkTheme.Text = Color.FromArgb(unchecked((int)UInt32.Parse(values[2], System.Globalization.NumberStyles.HexNumber))); DarkTheme.Muted = DarkTheme.Text; } } catch { }
        }
        void ChoosePalette()
        {
            using (var dialog = new ThemeSettings())
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                DarkTheme.SetPalette(dialog.BackgroundColor, dialog.AccentColor); DarkTheme.Text = dialog.TextColor; DarkTheme.Muted = dialog.TextColor;
            }
            try { Directory.CreateDirectory(Path.GetDirectoryName(PalettePath)); File.WriteAllLines(PalettePath, new[] { DarkTheme.Background.ToArgb().ToString("X8"), DarkTheme.Accent.ToArgb().ToString("X8"), DarkTheme.Text.ToArgb().ToString("X8") }); } catch (Exception ex) { MessageBox.Show("Theme applied but could not be saved: " + ex.Message); }
            DarkTheme.Apply(this); InvalidateTree(this);
        }
        static void InvalidateTree(Control control) { control.Invalidate(); foreach (Control child in control.Controls) InvalidateTree(child); }
        static TableLayoutPanel Panel()
        {
            var panel = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), ColumnCount = 3 };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160)); panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); panel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190)); return panel;
        }
        static Control Input(TextBox box)
        {
            var wrapper = new RoundedCard { Dock = DockStyle.Fill, Padding = new Padding(12, 7, 12, 5), Margin = new Padding(0, 3, 8, 3), Tag = "input" };
            box.Font = new Font("Segoe UI", 11);
            wrapper.Controls.Add(box); return wrapper;
        }
        static void FolderRow(TableLayoutPanel panel, string title, TextBox box, int row)
        {
            panel.Controls.Add(new Label { Text = title, AutoSize = true, Padding = new Padding(0, 12, 0, 0) }, 0, row); panel.Controls.Add(Input(box), 1, row); panel.Controls.Add(Button("Browse…", delegate { Browse(box); }), 2, row);
        }
        static void AddDestinationField(TableLayoutPanel fields, string name, TextBox box, int row, bool browseField)
        {
            fields.Controls.Add(new Label { Text = name, AutoSize = true, ForeColor = DarkTheme.Muted, Padding = new Padding(0, 16, 0, 0) }, 0, row);
            fields.Controls.Add(Input(box), 1, row);
            if (browseField) fields.Controls.Add(Button("Browse", delegate { Browse(box); }), 2, row);
            else fields.SetColumnSpan(fields.GetControlFromPosition(1, row), 2);
        }
        void BuildCapture()
        {
            var page = new Panel { AutoScroll = true };
            var pageLayout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18, 8, 18, 8), ColumnCount = 2, RowCount = 2 };
            pageLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 49)); pageLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 51));
            pageLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 8)); pageLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var intro = new Label { Text = "Choose profiles on this PC, then set the backup destination.", Dock = DockStyle.Fill, Font = new Font("Segoe UI", 12), ForeColor = DarkTheme.Muted, TextAlign = ContentAlignment.MiddleLeft };
            
            var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(0, 4, 16, 0) };
            left.RowStyles.Add(new RowStyle(SizeType.Absolute, 76)); left.RowStyles.Add(new RowStyle(SizeType.Absolute, 42)); left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var profileHeader = new Panel { Dock = DockStyle.Fill };
            profileHeader.Controls.Add(new Label { Text = "PROFILES ON THIS PC", AutoSize = true, Location = new Point(0, 11), Font = new Font("Segoe UI", 10, FontStyle.Bold), ForeColor = DarkTheme.Muted });
            var refresh = Button("Refresh", RefreshProfiles); refresh.Dock = DockStyle.Right; refresh.Height = 34; profileHeader.Controls.Add(refresh);
            profiles.Font = new Font("Segoe UI", 13); profiles.IntegralHeight = false; profiles.Margin = Padding.Empty;
            var profilesCard = new Panel { Dock = DockStyle.Fill, Padding = Padding.Empty, Margin = Padding.Empty, Tag = "canvas" }; profilesCard.Controls.Add(profiles);
            left.Controls.Add(profileHeader, 0, 1); left.Controls.Add(profilesCard, 0, 2); pageLayout.Controls.Add(left, 0, 1);
            var mode = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
            mode.RowStyles.Add(new RowStyle(SizeType.Absolute, 22)); mode.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            mode.Controls.Add(new Label { Text = "TRANSFER MODE", Font = new Font("Segoe UI", 10, FontStyle.Bold), AutoSize = true }, 0, 0);
            var choices = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
            var fullMode = Button("Full profile", delegate { foldersOnly.Checked = false; });
            var folderMode = Button("Selected folders…", delegate { foldersOnly.Checked = true; });
            foreach (var choice in new[] { fullMode, folderMode }) { choice.AutoSize = false; choice.Size = new Size(168, 38); choice.Padding = Padding.Empty; }
            fullMode.Tag = "primary";
            foldersOnly.CheckedChanged += delegate { fullMode.Tag = foldersOnly.Checked ? null : "primary"; folderMode.Tag = foldersOnly.Checked ? "primary" : null; DarkTheme.Apply(fullMode); DarkTheme.Apply(folderMode); fullMode.Invalidate(); folderMode.Invalidate(); };
            choices.Controls.Add(fullMode); choices.Controls.Add(folderMode); mode.Controls.Add(choices, 0, 1); left.Controls.Add(mode, 0, 0);
            foldersOnly.CheckedChanged += delegate { UpdateArchiveName(profiles.CheckedItems.Cast<Profile>().ToList()); };
            var destination = new RoundedCard { Dock = DockStyle.Fill, Padding = new Padding(22, 18, 18, 12), Margin = new Padding(4, 4, 0, 0) };
            var fields = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 10 };
            fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
            for (int i = 0; i < 3; i++) { fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 24)); fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 42)); }
            fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 38)); fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 62)); fields.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            fields.Controls.Add(new Label { Text = "DESTINATION", Font = new Font("Consolas", 10), AutoSize = true, Tag = "secondary" }, 0, 0);
            fields.Controls.Add(new Label { Text = "Save to folder", AutoSize = true, Tag = "secondary" }, 0, 1);
            var folderRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
            folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
            folderRow.Controls.Add(Input(backup), 0, 0); folderRow.Controls.Add(Button("Browse", delegate { Browse(backup); }), 1, 0); fields.Controls.Add(folderRow, 0, 2);
            fields.Controls.Add(new Label { Text = "Archive name", AutoSize = true, Tag = "secondary" }, 0, 3); fields.Controls.Add(Input(archiveName), 0, 4);
            fields.Controls.Add(new Label { Text = "Network share · optional", AutoSize = true, Tag = "secondary" }, 0, 5); fields.Controls.Add(Input(share), 0, 6);
            var options = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false }; options.Controls.Add(printers); options.Controls.Add(compression); fields.Controls.Add(options, 0, 7);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false }; actions.Controls.Add(Button("Create backup →", CaptureSelected)); actions.Controls.Add(Button("Send existing backup", Send)); fields.Controls.Add(actions, 0, 8);
            fields.Controls.Add(new Label { Text = "Active users can stay signed in.", AutoSize = true, Font = new Font("Segoe UI", 10), Tag = "secondary" }, 0, 9);
            destination.Controls.Add(fields); pageLayout.Controls.Add(destination, 1, 1);
            page.Controls.Add(pageLayout); tabs.AddPage("Create backup", page);
            profiles.ItemCheck += delegate(object sender, ItemCheckEventArgs e)
            {
                var p = profiles.Items[e.Index] as Profile; if (p != null && p.Special) e.NewValue = CheckState.Unchecked;
                var selected = profiles.CheckedItems.Cast<Profile>().ToList();
                selected.Remove(p); if (e.NewValue == CheckState.Checked && p != null) selected.Add(p);
                UpdateArchiveName(selected);
            };
        }
        void UpdateArchiveName(List<Profile> selected)
        {
            string name = PackageArchives.FileName(Environment.MachineName, selected);
            archiveName.Text = foldersOnly.Checked ? Path.GetFileNameWithoutExtension(name) + "-folders.zip" : name;
        }
        void BuildRestore()
        {
            var page = new Panel { AutoScroll = true, AutoScrollMinSize = new Size(0, 460) }; var panel = Panel(); panel.RowCount = 5;
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 46)); panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 62)); panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 46)); panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 96));
            panel.Controls.Add(new Label { Text = "Backup ZIP / folder", AutoSize = true, Padding = new Padding(0, 12, 0, 0) }, 0, 0);
            panel.Controls.Add(Input(restoreFolder), 1, 0); panel.Controls.Add(Button("Choose backup…", delegate { if (ChooseBackup(restoreFolder)) Inspect(); }), 2, 0);
            restoreFolder.KeyDown += delegate(object sender, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Inspect(); } };
            panel.Controls.Add(new Label { Text = "Targets must exist on this PC and be signed out. Merge keeps newer destination files and preserves registry hives.\nReplace retains the old profile folder and restores source files + hives; original and target paths must match.", AutoSize = true }, 0, 1); panel.SetColumnSpan(panel.GetControlFromPosition(0, 1), 3);
            var signInOptions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Padding = new Padding(0, 5, 0, 0) };
            signInOptions.Controls.Add(suggestSignIn); signInAccount.Width = 250; signInOptions.Controls.Add(signInAccount);
            panel.Controls.Add(signInOptions, 0, 2); panel.SetColumnSpan(signInOptions, 3);
            restoreGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Account", HeaderText = "Source account", ReadOnly = true });
            restoreGrid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Target", HeaderText = "Destination", ReadOnly = true });
            restoreGrid.Columns.Add(new DataGridViewComboBoxColumn { Name = "Action", HeaderText = "Action", DataSource = new string[] { "Skip", "Merge", "Replace" } });
            var gridContainer = new Panel { Dock = DockStyle.Fill, Tag = "input" }; gridContainer.Controls.Add(restoreGrid); gridContainer.Controls.Add(restoreEmpty);
            panel.Controls.Add(gridContainer, 0, 3); panel.SetColumnSpan(gridContainer, 3);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill };
            actions.Controls.Add(Button("Verify backup", delegate { string path = restoreFolder.Text; Work(delegate { PackageArchives.Verify(path, Log, operationProgress); }, path); }));
            actions.Controls.Add(Button("Restore selected", Restore));
            actions.Controls.Add(Button("Import printers", ImportPrinters));
            actions.Controls.Add(Button("Retry printers / recover", delegate { string path = restoreFolder.Text.Trim(); Work(delegate { WithBackup(path, delegate(string root) { Migration.RetryPrinters(root, Log, operationProgress); }, true); }, path); }));
            actions.Controls.Add(Button("Choose folder…", ChoosePackageFolder));
            panel.Controls.Add(actions, 0, 4); panel.SetColumnSpan(actions, 3); page.Controls.Add(panel); tabs.AddPage("Inspect / restore", page);
        }
        void BuildCleanup()
        {
            var page = new Panel { AutoScroll = true, AutoScrollMinSize = new Size(0, 460) };
            var panel = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18), ColumnCount = 1, RowCount = 7 };
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 30)); panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 38)); panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 52)); panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 44)); panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 28)); panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
            panel.Controls.Add(new Label { Text = "REMOVE LOCAL CACHED PROFILES", Font = new Font("Segoe UI", 11, FontStyle.Bold), AutoSize = true }, 0, 0);
            panel.Controls.Add(protectStaff, 0, 1);
            var ruleRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty }; ruleRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); ruleRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180)); ruleRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            ruleRow.Controls.Add(new Label { Text = "Custom exclusions", AutoSize = true, Padding = new Padding(0, 8, 0, 0) }, 0, 0); ruleRow.Controls.Add(Input(customExclusions), 1, 0); panel.Controls.Add(ruleRow, 0, 2);
            panel.Controls.Add(new Label { Text = "Use name patterns separated by semicolons: helpdesk*; EXAMPLE\\support*; teacher?\n* matches any characters; ? matches one. Rules match account names and profile folder names.", AutoSize = true, Font = new Font("Segoe UI", 10), Tag = "secondary" }, 0, 3);
            panel.Controls.Add(cleanupCount, 0, 4);
            var card = new RoundedCard { Dock = DockStyle.Fill, Padding = new Padding(8) }; card.Controls.Add(cleanupProfiles); panel.Controls.Add(card, 0, 5);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill };
            actions.Controls.Add(Button("Refresh / preview", RefreshCleanup));
            actions.Controls.Add(Button("Select eligible", delegate { for (int i = 0; i < cleanupProfiles.Items.Count; i++) cleanupProfiles.SetItemChecked(i, true); }));
            actions.Controls.Add(Button("Delete selected profiles", DeleteSelectedProfiles)); panel.Controls.Add(actions, 0, 6);
            protectStaff.CheckedChanged += delegate { FilterCleanup(); }; customExclusions.TextChanged += delegate { FilterCleanup(); };
            page.Controls.Add(panel); tabs.AddPage("Remove profiles", page); FilterCleanup();
        }
        void FilterCleanup()
        {
            cleanupProfiles.Items.Clear();
            int eligible = 0, protectedCount = 0;
            foreach (var profile in cleanupInventory.Where(p => !p.Special))
            {
                string protection = profile.Loaded ? "SIGNED IN / LOADED — protected" : Migration.ExcludedProfile(profile, CleanupRules) ? "NAME EXCLUSION — protected" : null;
                if (protection == null) eligible++; else protectedCount++;
                cleanupProfiles.Items.Add(new RemovalRow { Profile = profile, Protection = protection }, false);
            }
            cleanupCount.Text = eligible + " eligible · " + protectedCount + " protected/active · AD accounts are retained";
        }
        static string GlarySettingsPath { get { return Path.Combine(Path.GetDirectoryName(PalettePath), "glary-path.txt"); } }
        void BuildProfileMaintenance()
        {
            var page = new Panel { Dock = DockStyle.Fill, Padding = new Padding(18), AutoScroll = true, AutoScrollMinSize = new Size(0, 320) };
            var content = new TableLayoutPanel { Dock = DockStyle.Top, Height = 300, ColumnCount = 1, RowCount = 4 };
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 42)); content.RowStyles.Add(new RowStyle(SizeType.Absolute, 88)); content.RowStyles.Add(new RowStyle(SizeType.Absolute, 56)); content.RowStyles.Add(new RowStyle(SizeType.Absolute, 60));
            content.Controls.Add(new Label { Text = "GLARY UTILITIES PORTABLE", AutoSize = true, Font = new Font("Segoe UI", 14, FontStyle.Bold) }, 0, 0);
            content.Controls.Add(new Label { Text = "Open your portable copy for disk, temporary-file, and other maintenance tools.\nGlary opens in its own window; choose and review cleanup actions there.\nThis launcher does not delete user profiles or run an automatic cleanup.", Dock = DockStyle.Fill }, 0, 1);
            string saved = ""; try { saved = File.ReadAllText(GlarySettingsPath).Trim(); } catch { }
            glaryPath.Text = PortableTools.FindGlary(AppDomain.CurrentDomain.BaseDirectory, saved);
            content.Controls.Add(Input(glaryPath), 0, 2);
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill };
            actions.Controls.Add(Button("Locate portable EXE…", delegate { LocateGlary(); }));
            actions.Controls.Add(Button("Open Glary Utilities", delegate
            {
                if (!File.Exists(glaryPath.Text) && !LocateGlary()) return;
                try { PortableTools.Launch(glaryPath.Text); Log("Opened Glary Utilities: " + glaryPath.Text); }
                catch (Exception ex) { MessageBox.Show("Could not open Glary Utilities: " + ex.Message); }
            }));
            content.Controls.Add(actions, 0, 3); page.Controls.Add(content); tabs.AddPage("Glary Utility", page);
        }
        void BuildEntraSetup() { tabs.AddPage("Entra setup", new EntraSetup(action => Work(action, null), Log)); }
        static string WizTreeSettingsPath { get { return Path.Combine(Path.GetDirectoryName(PalettePath), "wiztree-path.txt"); } }
        void BuildWizTree()
        {
            var page = new Panel { Dock = DockStyle.Fill, Padding = new Padding(18), AutoScroll = true, AutoScrollMinSize = new Size(0, 320) };
            var content = new TableLayoutPanel { Dock = DockStyle.Top, Height = 300, ColumnCount = 1, RowCount = 4 };
            foreach (int h in new[] {42,88,56,60}) content.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
            content.Controls.Add(new Label {Text="WIZTREE PORTABLE",AutoSize=true,Font=new Font("Segoe UI",14,FontStyle.Bold)},0,0);
            content.Controls.Add(new Label {Text="Find large folders and files using the included portable disk analyzer.\nWizTree opens in its own window; choose the disk or folder to scan there.\nUse your organization's licensed copy for work deployments.",Dock=DockStyle.Fill},0,1);
            string saved="";try {saved=File.ReadAllText(WizTreeSettingsPath).Trim();}catch{}
            wiztreePath.Text=PortableTools.FindWizTree(AppDomain.CurrentDomain.BaseDirectory,saved);content.Controls.Add(Input(wiztreePath),0,2);
            var actions=new FlowLayoutPanel {Dock=DockStyle.Fill};actions.Controls.Add(Button("Locate portable EXE…",delegate {LocateWizTree();}));
            actions.Controls.Add(Button("Open WizTree",delegate {if(!File.Exists(wiztreePath.Text)&&!LocateWizTree())return;try {PortableTools.Launch(wiztreePath.Text);Log("Opened WizTree: "+wiztreePath.Text);}catch(Exception ex){MessageBox.Show("Could not open WizTree: "+ex.Message);}}));
            content.Controls.Add(actions,0,3);page.Controls.Add(content);tabs.AddPage("WizTree",page);
        }
        bool LocateWizTree()
        {
            using(var dialog=new OpenFileDialog {Title="Locate WizTree Portable executable",Filter="WizTree executable|WizTree*.exe|Executable (*.exe)|*.exe",InitialDirectory=AppDomain.CurrentDomain.BaseDirectory,CheckFileExists=true})
            {
                if(dialog.ShowDialog(this)!=DialogResult.OK)return false;wiztreePath.Text=dialog.FileName;
                try {Directory.CreateDirectory(Path.GetDirectoryName(WizTreeSettingsPath));File.WriteAllText(WizTreeSettingsPath,PortableTools.RememberPath(AppDomain.CurrentDomain.BaseDirectory,dialog.FileName));}catch(Exception ex){MessageBox.Show("Tool selected, but path could not be saved: "+ex.Message);}return true;
            }
        }
        bool LocateGlary()
        {
            using (var dialog = new OpenFileDialog { Title = "Locate Glary Utilities Portable launcher", Filter = "Executable (*.exe)|*.exe", InitialDirectory = AppDomain.CurrentDomain.BaseDirectory, CheckFileExists = true })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return false;
                glaryPath.Text = dialog.FileName;
                try { Directory.CreateDirectory(Path.GetDirectoryName(GlarySettingsPath)); File.WriteAllText(GlarySettingsPath, PortableTools.RememberPath(AppDomain.CurrentDomain.BaseDirectory, dialog.FileName)); }
                catch (Exception ex) { MessageBox.Show("The tool can be opened, but its path could not be saved: " + ex.Message); }
                return true;
            }
        }
        void RefreshCleanup()
        {
            if (busy) { cleanupRefreshPending = true; return; }
            cleanupCount.Text = "Loading profiles…";
            Work(delegate
            {
                var all = Migration.Profiles();
                BeginInvoke((Action)delegate { cleanupInventory = all; FilterCleanup(); });
                Log("Profile deletion preview refreshed. Active and excluded accounts remain visible with protection labels; only eligible profiles can be selected.");
            }, null);
        }
        void DeleteSelectedProfiles()
        {
            var selected = cleanupProfiles.CheckedItems.Cast<RemovalRow>().Select(row => row.Profile).ToList();
            if (selected.Count == 0) { MessageBox.Show("Select at least one inactive profile."); return; }
            if (selected.Any(p => p.Special || p.Loaded || Migration.ExcludedProfile(p, CleanupRules))) { MessageBox.Show("Active and Windows system profiles cannot be deleted."); return; }
            string summary = String.Join(Environment.NewLine, selected.Select(p => p.Account + "  —  " + p.Path).Take(12));
            if (selected.Count > 12) summary += Environment.NewLine + "…and " + (selected.Count - 12) + " more";
            if (MessageBox.Show("This permanently removes the selected local Windows profile data. It does not delete AD accounts.\n\n" + summary + "\n\nContinue?", "Delete local profiles", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            string exclusions = CleanupRules;
            Work(delegate { Migration.DeleteLocalProfiles(selected, Log, operationProgress, exclusions); BeginInvoke((Action)delegate { cleanupInventory.RemoveAll(p => selected.Any(d => d.Sid == p.Sid)); FilterCleanup(); }); }, null);
        }
        void RefreshProfiles()
        {
            Work(delegate
            {
                var actualUsers = Migration.Profiles().Where(p => p != null && !p.Special).ToList();
                BeginInvoke((Action)delegate { profiles.Items.Clear(); foreach (var p in actualUsers) profiles.Items.Add(p); });
                Log("Found " + actualUsers.Count + " user profiles. Windows service and system profiles are hidden. Active users can be backed up using VSS.");
            }, null);
        }
        void CaptureSelected()
        {
            var selected = profiles.CheckedItems.Cast<Profile>().ToList(); string local = backup.Text.Trim(), remote = share.Text.Trim(); bool include = printers.Checked, compress = compression.Checked;
            if (selected.Count == 0 || local.Length == 0) { MessageBox.Show("Select profiles and a destination folder first. The archive name is generated automatically."); return; }
            Dictionary<string, List<string>> folderSelection = null;
            if (foldersOnly.Checked)
            {
                try { using (var dialog = new FolderSelection(selected)) { if (dialog.ShowDialog(this) != DialogResult.OK) return; folderSelection = dialog.Selection; } }
                catch (Exception ex) { MessageBox.Show("Could not list profile folders: " + ex.Message); return; }
            }
            Work(delegate
            {
                string result = PackageArchives.Capture(selected, local, remote, include, compress, Log, operationProgress, folderSelection);
                BeginInvoke((Action)delegate { restoreFolder.Text = result; });
            }, local);
        }
        static bool ChooseBackup(TextBox target)
        {
            string current = target.Text.Trim(); string initial = File.Exists(current) ? Path.GetDirectoryName(current) : Directory.Exists(current) ? current : AppDomain.CurrentDomain.BaseDirectory;
            using (var dialog = new OpenFileDialog { Title = "Select a Profile Wizard backup", Filter = "Backup ZIP (*.zip)|*.zip|Package manifest (manifest.json)|manifest.json", CheckFileExists = true, InitialDirectory = initial })
            {
                if (dialog.ShowDialog() != DialogResult.OK) return false;
                target.Text = Path.GetFileName(dialog.FileName).Equals("manifest.json", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(dialog.FileName) : dialog.FileName;
                return true;
            }
        }
        void ChoosePackageFolder()
        {
            using (var dialog = new FolderBrowserDialog { Description = "Choose a Profile Wizard backup folder", ShowNewFolderButton = false, SelectedPath = Directory.Exists(restoreFolder.Text) ? restoreFolder.Text : AppDomain.CurrentDomain.BaseDirectory })
                if (dialog.ShowDialog() == DialogResult.OK) { restoreFolder.Text = dialog.SelectedPath; Inspect(); }
        }
        void WithBackup(string input, Action<string> action, bool updateArchive = false)
        {
            using (var package = PackageArchives.Open(input, Log, operationProgress))
            {
                action(package.Root);
                if (updateArchive && File.Exists(Migration.Fs(input)))
                {
                    string updated = PackageArchives.Available(Path.GetDirectoryName(Path.GetFullPath(input)), Path.GetFileNameWithoutExtension(input) + "-updated.zip");
                    PackageArchives.Pack(package.Root, updated, Log, operationProgress);
                    BeginInvoke((Action)delegate { restoreFolder.Text = updated; });
                }
            }
        }
        void Send()
        {
            string remote = share.Text.Trim();
            if (remote.Length == 0) { MessageBox.Show("Enter a receiving network share first."); return; }
            if (!ChooseBackup(restoreFolder)) return;
            string local = restoreFolder.Text;
            Work(delegate { PackageArchives.Send(local, remote, Log, operationProgress); }, local);
        }
        void Inspect()
        {
            string path = restoreFolder.Text.Trim();
            Work(delegate
            {
                var package = PackageArchives.Read(path); var targets = Migration.Profiles();
                BeginInvoke((Action)delegate
                {
                    restoreGrid.Rows.Clear(); restoreGrid.Tag = Path.GetFullPath(path);
                    signInAccount.Items.Clear(); signInTargets.Clear();
                    restoreEmpty.Visible = package.Profiles.Count == 0;
                    foreach (var record in package.Profiles)
                    {
                        var target = targets.FirstOrDefault(p => p.Sid == record.Profile.Sid);
                        int row = restoreGrid.Rows.Add(record.Profile.Account, target == null ? "Sign in once, then sign out" : target.Path + (target.Loaded ? " [IN USE]" : ""), "Skip");
                        restoreGrid.Rows[row].Tag = record.Profile.Sid;
                        if (package.FoldersOnly) ((DataGridViewComboBoxCell)restoreGrid.Rows[row].Cells["Action"]).DataSource = new string[] { "Skip", "Merge" };
                        if (target != null) { signInAccount.Items.Add(target.Account); signInTargets[target.Account] = record.Profile.Sid; }
                    }
                    if (signInAccount.Items.Count > 0) signInAccount.SelectedIndex = 0;
                });
                Log("Package from " + package.Computer + "; " + package.Profiles.Count + " profiles; state " + (package.Complete ? "COMPLETE" : "INCOMPLETE") + "; printers: " + (package.Printers != null));
                long originalBytes = package.Profiles.Sum(p => p.Files.Sum(e => e.Length));
                long storedBytes = package.Profiles.Sum(p => p.Files.Sum(e => e.Compressed ? e.StoredLength : e.Length));
                Log("Profile data: " + (originalBytes / 1048576.0).ToString("N1") + " MiB original; " + (storedBytes / 1048576.0).ToString("N1") + " MiB stored" + (originalBytes > 0 ? " (" + (100.0 * (1 - (double)storedBytes / originalBytes)).ToString("N1") + "% smaller)." : "."));
                foreach (string issue in package.Issues ?? new List<string>()) Log("Capture issue: " + issue);
                foreach (string warning in package.Warnings ?? new List<string>()) Log("WARNING: " + warning);
                if (Migration.PrinterOnlyFailure(package)) Log("Profile data can be verified and recovered without recapture: use Retry printers / recover.");
                foreach (string excluded in package.Exclusions ?? new List<string>()) Log(excluded);
            }, path);
        }
        void Restore()
        {
            string path = restoreFolder.Text.Trim();
            if (String.IsNullOrWhiteSpace(path) || !String.Equals(restoreGrid.Tag as string, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)) { MessageBox.Show("Inspect this package before restoring."); return; }
            restoreGrid.EndEdit(); var actions = new Dictionary<string, string>();
            foreach (DataGridViewRow row in restoreGrid.Rows) actions[(string)row.Tag] = Convert.ToString(row.Cells["Action"].Value);
            if (!actions.Values.Any(x => x != "Skip")) { MessageBox.Show("Choose Merge or Replace for at least one profile."); return; }
            string suggested = suggestSignIn.Checked ? Convert.ToString(signInAccount.SelectedItem) : null;
            string suggestedSid = suggested != null && signInTargets.ContainsKey(suggested) ? signInTargets[suggested] : null;
            if (suggested != null && (suggestedSid == null || !actions.ContainsKey(suggestedSid) || actions[suggestedSid] == "Skip")) { MessageBox.Show("Choose Merge or Replace for the account you want suggested at sign-in, or turn that option off."); return; }
            if (MessageBox.Show("EXPERIMENTAL PROFILE RESTORE\n\nUse disposable test machines first. Applications must be closed and affected users must stay signed out.\n\nMerge copies files and preserves destination registry hives. Replace restores source hives and can import incompatible Windows/application settings. Existing data is retained in a sibling backup folder. Recovery is manual if restoration fails.\n\n" + (suggested == null ? "The sign-in suggestion will not be changed." : "After restore, Windows will be asked to suggest " + suggested + " at sign-in. This does not enable automatic sign-in; sign-in policy may override the suggestion.") + "\n\nProceed with the selected actions?", "Review restore", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            Work(delegate { WithBackup(path, delegate(string root) { Migration.Restore(root, actions, Log, operationProgress); if (suggested != null) SetSuggestedSignIn(suggested); }); }, path);
        }
        void SetSuggestedSignIn(string account)
        {
            const string keyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\LogonUI";
            using (var key = Registry.LocalMachine.OpenSubKey(keyPath, true))
            {
                if (key == null) throw new IOException("Windows sign-in suggestion could not be set: LogonUI registry key is unavailable.");
                key.SetValue("LastLoggedOnUser", account, RegistryValueKind.String);
            }
            Log("Set suggested sign-in user to " + account + ". Automatic sign-in was not enabled.");
        }
        void ImportPrinters()
        {
            string path = restoreFolder.Text.Trim();
            if (MessageBox.Show("Import printer queues and drivers from this trusted package? Existing printer configuration may change. Driver compatibility and per-user default printers need checking afterwards.", "Import printers", MessageBoxButtons.YesNo) == DialogResult.Yes)
                Work(delegate { WithBackup(path, delegate(string root) { Migration.ImportPrinters(root, Log, operationProgress); }); }, path);
        }
        void Log(string message)
        {
            string line = DateTime.Now.ToString("HH:mm:ss") + "  " + message + Environment.NewLine;
            lock (logGate)
            {
                pendingLog.Append(line);
                try { if (logWriter != null) logWriter.Write(line); } catch { /* Visible output remains available if the log drive fails. */ }
            }
        }
        void DrainLog()
        {
            string lines;
            lock (logGate)
            {
                lines = pendingLog.ToString(); pendingLog.Clear();
                try { if (logWriter != null) logWriter.Flush(); } catch { }
            }
            if (lines.Length == 0) return;
            output.AppendText(lines);
            if (output.TextLength > 200000) output.Text = output.Text.Substring(output.TextLength - 100000);
        }
        readonly Dictionary<TextBox, bool> originalReadOnly = new Dictionary<TextBox, bool>();
        void SetOperationControls(Control parent, bool enabled)
        {
            foreach (Control child in parent.Controls)
            {
                var text = child as TextBox;
                if (text != null) { if (!enabled) { originalReadOnly[text] = text.ReadOnly; text.ReadOnly = true; } else if (originalReadOnly.ContainsKey(text)) { text.ReadOnly = originalReadOnly[text]; originalReadOnly.Remove(text); } }
                else if (child is Button || child is ListBox || child is ComboBox || child is CheckBox || child is DataGridView) child.Enabled = enabled;
                else SetOperationControls(child, enabled);
            }
        }
        void Work(Action action, string packageFolder)
        {
            if (busy) return;
            busy = true; SetOperationControls(tabs, false); cancel.Enabled = true; cancel.Text = "Cancel"; operationProgress = new ProgressTracker(); RenderProgress(); statusTimer.Start();
            // Logs stay outside package folders so capture can require an empty destination.
            logPath = null;
            try
            {
                string directory = Path.Combine(Path.GetTempPath(), "ProfileWizard-logs"); Directory.CreateDirectory(directory);
                logPath = Path.Combine(directory, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".log");
                logWriter = new StreamWriter(new FileStream(logPath, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false), 65536);
            }
            catch { logPath = null; }
            var worker = new BackgroundWorker();
            worker.DoWork += delegate { action(); };
            worker.RunWorkerCompleted += delegate(object sender, RunWorkerCompletedEventArgs e)
            {
                bool cancelled = e.Error is OperationCanceledException;
                busy = false; SetOperationControls(tabs, true); cancel.Enabled = false; cancel.Text = "Cancel"; operationProgress.Stop(e.Error == null); statusTimer.Stop(); RenderProgress();
                state.Text = cancelled ? "Cancelled — completed files retained. Review the log and package state." : e.Error == null ? "Finished — 100% — review the log for package state and skipped items." : "Stopped — " + e.Error.Message;
                if (cancelled) Log("CANCELLED: Completed files and recovery copies retained. An unfinished capture/delivery must not be used for restore.");
                else if (e.Error != null) { Log("ERROR: " + e.Error.Message); DrainLog(); MessageBox.Show(e.Error.Message, "Operation stopped", MessageBoxButtons.OK, MessageBoxIcon.Error); }
                if (logPath != null) Log("Session log: " + logPath);
                DrainLog();
                lock (logGate) { if (logWriter != null) { try { logWriter.Dispose(); } catch { } logWriter = null; } }
                worker.Dispose();
                if (cleanupRefreshPending) { cleanupRefreshPending = false; if (tabs.SelectedIndex == 2) BeginInvoke((Action)RefreshCleanup); }
            };
            worker.RunWorkerAsync();
        }
        internal void RequestCancellation()
        {
            if (!busy || operationProgress == null || operationProgress.CancellationRequested) return;
            operationProgress.RequestCancel(); cancel.Enabled = false; cancel.Text = "Cancelling…";
            Log("Cancel requested. Waiting for the current file or Windows operation to reach a safe stopping point.");
            RenderProgress();
        }
        void RenderProgress()
        {
            DrainLog();
            if (operationProgress == null) return;
            var value = operationProgress.Snapshot();
            DisplayProgress(value, busy);
            if (busy && operationProgress.CancellationRequested) state.Text = "Cancelling… waiting for the current file or Windows operation, then cleaning up.";
        }
        internal void DisplayProgress(ProgressStatus value, bool running)
        {
            int? percent = value.Percent;
            progress.Style = percent.HasValue || !running ? ProgressBarStyle.Continuous : ProgressBarStyle.Marquee;
            progress.Value = percent ?? 0;
            progress.Invalidate();
            state.Text = value.Stage + (percent.HasValue ? " — " + percent.Value + "%" : " — calculating…");
            string remaining = value.Remaining.HasValue ? "~" + ProgressStatus.Duration(value.Remaining.Value) : "calculating…";
            if (!running && value.Stage != "Finished") remaining = "unavailable (stopped)";
            timing.Text = "Elapsed " + ProgressStatus.Duration(value.Elapsed) + "   |   Est. remaining (this phase): " + remaining;
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                statusTimer.Dispose();
                lock (logGate) { if (logWriter != null) { try { logWriter.Dispose(); } catch { } logWriter = null; } }
            }
            base.Dispose(disposing);
        }
    }
}
