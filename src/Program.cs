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

namespace ProfileWizard
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            PrepareRuntime();
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            PackageLease.BackgroundCleanup = true;
            Branding.UseAsDefaultIcon();
            Application.Run(new MainForm());
        }
        // The release has no ProfileWizard.exe.config beside the EXE: with file extensions hidden it looked like a
        // second copy of the program. Its settings are applied here instead, before anything else runs:
        // - Long paths: the TargetFramework 4.8 attribute already defaults these switches off; set explicitly too.
        // - WinForms per-monitor DPI (PerMonitorV2): WinForms reads it only from the application configuration, so
        //   that configuration is written to the settings folder and used as the app's configuration file.
        // A ProfileWizard.exe.config placed beside the EXE (older copies) is still used as before.
        internal const string RuntimeConfiguration = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<configuration>\r\n  <System.Windows.Forms.ApplicationConfigurationSection>\r\n    <add key=\"DpiAwareness\" value=\"PerMonitorV2\" />\r\n  </System.Windows.Forms.ApplicationConfigurationSection>\r\n</configuration>\r\n";
        internal static string PrepareRuntime(string settingsFolder = null)
        {
            AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false);
            AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);
            string beside = AppDomain.CurrentDomain.SetupInformation.ConfigurationFile;
            if (!String.IsNullOrEmpty(beside) && File.Exists(beside)) return beside;
            var folders = new List<string>();
            if (settingsFolder != null) folders.Add(settingsFolder);
            else { folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Profile Wizard")); folders.Add(Path.Combine(Path.GetTempPath(), "Profile Wizard")); }
            foreach (string folder in folders)
            {
                try
                {
                    string path = Path.Combine(folder, "ProfileWizard.config");
                    if (!File.Exists(path) || File.ReadAllText(path) != RuntimeConfiguration) { Directory.CreateDirectory(folder); File.WriteAllText(path, RuntimeConfiguration, new UTF8Encoding(false)); }
                    AppDomain.CurrentDomain.SetData("APP_CONFIG_FILE", path);
                    return path;
                }
                catch (Exception) { }   // not writable: try the next folder; without one the app runs system-DPI aware
            }
            return null;
        }
    }
    sealed partial class MainForm : Form, ISpotlightHost
    {
        internal bool TourAudit;
        bool tourActive;
        internal bool startupTourPending;
        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageW")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, string lParam);
        const int WmNcLButtonDown = 0xA1, HtCaption = 2;
        string lastRestoreChecks;string lastNextSteps;NextStepsInfo lastNextInfo;
        readonly Button viewRestoreChecks=new DarkButton {Text="View restore checks",Enabled=false};
        readonly AppPreferences preferences=AppPreferences.Load();ApplicationSnapshot externalApplications;
        bool domainOperation;
        readonly SplitContainer workspaceSplit=new SplitContainer {Dock=DockStyle.Fill,Orientation=Orientation.Horizontal,SplitterWidth=7};
        readonly ProfilePicker profiles = new ProfilePicker { Dock = DockStyle.Fill, CheckOnClick = true, HorizontalScrollbar = true, DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 86 };
        List<ProfileProblem> cleanupProblems = new List<ProfileProblem>();
        readonly CheckedListBox cleanupProfiles = new CheckedListBox { Dock = DockStyle.Fill, IntegralHeight=false, CheckOnClick = true, HorizontalScrollbar = true };
        readonly CheckBox protectStaff = new DarkCheckBox { Text = "Use protected accounts from Settings", AutoSize = true, Checked = true };
        readonly TextBox customExclusions = new TextBox { Dock = DockStyle.Fill, MaxLength = 4000 };
        readonly Label cleanupCount = new Label { Dock = DockStyle.Fill, AutoSize = true };
        readonly Label pageTitle = new Label { Font = new Font(UiTypography.Family, 28, FontStyle.Regular), AutoSize = true };
        readonly Label pageDescription = new Label { Font = new Font(UiTypography.Family, 10), AutoSize = true, Tag = "secondary" };
        readonly TextBox glaryPath = new TextBox { Dock = DockStyle.Fill, ReadOnly = true };
        readonly TextBox wiztreePath = new TextBox { Dock = DockStyle.Fill, ReadOnly = true };
        readonly TextBox revoPath = new TextBox { Dock = DockStyle.Fill, ReadOnly = true };
        List<Profile> cleanupInventory = new List<Profile>();
        bool cleanupRefreshPending;
        bool sizeRefreshPending;
        DomainTools domainPage;bool backupsSearched;
        ProgressTracker sizeProgress;
        bool sizesRunning;
        sealed class RemovalRow
        {
            public Profile Profile;
            public string Protection;
            public ProfileProblem Problem;
            public override string ToString()
            {
                if (Problem != null) return Problem.CanDelete ? "LEFTOVER FOLDER  |  " + Problem.Path + "  [" + Problem.Kind + " — tick it to delete]" : "BROKEN  |  " + (Problem.Account ?? Problem.Sid) + "  |  " + Problem.Path + "  [" + Problem.Kind + " — click it, then Repair sign-in or Start a new profile]";
                return Profile.DisplayName() + "  |  " + Profile.Path + (String.IsNullOrEmpty(Protection) ? "  [ELIGIBLE]" : "  [" + Protection + "]");
            }
        }
        string CleanupRules { get { return (protectStaff.Checked ? preferences.ProtectedAccounts+";" : "") + customExclusions.Text; } }
        readonly TextBox backup = new TextBox { Dock = DockStyle.Fill };
        readonly TextBox share = new TextBox { Dock = DockStyle.Fill };
        readonly TextBox restoreFolder = new TextBox { Dock = DockStyle.Fill,ReadOnly=true };
        readonly TextBox archiveName = new TextBox { Dock = DockStyle.Fill, ReadOnly = true };
        readonly CheckBox printers = new DarkCheckBox { Text = "Include printers", AutoSize = true, Checked = true };
        readonly CheckBox compression = new DarkCheckBox { Text = "Compress backup", AutoSize = true, Checked = true };
        readonly CheckBox foldersOnly = new DarkCheckBox { Text = "Only selected folders", AutoSize = true };
        readonly TextBox output = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = true, Font = new Font("Consolas", 10) };
        readonly Label outcome=new Label {AutoSize=true,Dock=DockStyle.Top,Visible=false,Padding=new Padding(12,8,12,8),Font=new Font(UiTypography.Family,12,FontStyle.Bold)};
        readonly Label state = new Label { Text = "Ready", Dock = DockStyle.Fill, AutoEllipsis = true };
        readonly Label timing = new Label { Text = "Elapsed 00:00:00   |   Phase ETA: —", Dock = DockStyle.Fill, AutoEllipsis = true };
        readonly ProgressBar progress = new DarkProgressBar { Dock = DockStyle.Fill, Style = ProgressBarStyle.Continuous };
        readonly Timer statusTimer = new Timer { Interval = 250 };
        readonly Button cancel = new DarkButton { Text = "Cancel", Enabled = false, Dock = DockStyle.Fill };
        ProgressTracker operationProgress;
        readonly PageSwitcher tabs = new PageSwitcher { Dock = DockStyle.Fill };
        readonly DataGridView restoreGrid = new DataGridView { Dock = DockStyle.Fill, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor = Color.White };
        readonly Label restorePlanSummary=new Label {Dock=DockStyle.Fill,AutoEllipsis=true,Text="Select a source profile below, then choose Configure profile."};
        readonly DataGridView foundBackups = new DataGridView { Name = "FoundBackups", Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill };
        readonly Panel foundBackupsPanel = new Panel { Name = "FoundBackupsPanel", Dock = DockStyle.Fill, Visible = false };
        readonly Label restoreEmpty = new Label { Text = "Choose a backup ZIP or folder to review profiles and restore actions.", Dock = DockStyle.Fill, TextAlign = ContentAlignment.TopLeft, Padding = new Padding(6) };
        readonly CheckBox suggestSignIn = new DarkCheckBox { Text = "Suggest selected account on next sign-in", AutoSize = true, Checked = true };
        readonly ComboBox signInAccount = new DarkComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
        readonly Button signInPicker=new DarkButton {Text="Choose a destination account first",Width=300,Height=38};
        List<Profile> restoreTargets=new List<Profile>();bool loadingRestore;
        readonly Dictionary<string, string> signInTargets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Package inspectedPackage;
        PackageArchives.Selection restoreSelection;PackageLease currentBackupLease;
        List<string> presetFolders;
        string activePresetName="My preset";
        readonly TextBox transferExclusions=new TextBox {Width=200,MaxLength=2000,AccessibleName="Excluded relative paths; separate patterns with semicolons"};
        Button speedButton;
        bool busy; bool operationWarnings;
        bool closeRequested,exitReady,closingCleanup,glaryLoading,wiztreeLoading,glaryPrepared,wiztreePrepared,revoLoading,revoPrepared;
        readonly CheckBox encryptBackup = new DarkCheckBox {Text="Password protect",AutoSize=true};
        // Full-profile backups skip temp files and app/browser caches (recorded; recreated empty on restore).
        readonly CheckBox skipRegenerable = new DarkCheckBox {Text="Skip caches and temp files",AutoSize=true,Checked=true};
        readonly CheckBox includeMachine = new DarkCheckBox {Text="Programs, drivers, Wi-Fi",AutoSize=true,Checked=true};
        readonly CheckBox skipGames = new DarkCheckBox {Name="SkipGames",Text="Skip games over 2 GB",AutoSize=true,Checked=true};
        bool fieldsFitting;
        readonly ToolTip optionTips = new ToolTip {AutoPopDelay=15000};
        readonly ComboBox compressionMode = new DarkComboBox {DropDownStyle=ComboBoxStyle.DropDownList,Width=130};
        readonly TextBox profileSearch = new TextBox {Width=120};
        readonly List<Profile> profileInventory = new List<Profile>();
        string logPath; string lastException;
        DateTimeOffset? operationFailureAt;
        readonly object logGate = new object();
        readonly object logFileGate=new object();
        readonly StringBuilder phaseHistory=new StringBuilder();
        readonly StringBuilder pendingLog = new StringBuilder();
        StreamWriter logWriter;
        static readonly Font ProfileNameFont = new Font(UiTypography.Family, 11, FontStyle.Bold);
        static readonly Font ProfilePathFont = new Font(UiTypography.Family, 9);
        static readonly Font ProfileBadgeFont = new Font(UiTypography.Family, 8, FontStyle.Bold);
        public MainForm()
        {
            SuspendLayout();
            try{DomainDefaults.Load(preferences);}catch(Exception ex){Log("WARNING: Domain defaults could not be loaded: "+ex.Message);}
            LoadPalette();PackageSecurity.CleanupWarning=Log;
            PackageSecurity.AskPassword = delegate(bool create) { return (string)Invoke(new Func<string>(delegate {return PasswordPrompt.Show(this,create);})); };
            var productInfo = (System.Reflection.AssemblyProductAttribute)Attribute.GetCustomAttribute(typeof(MainForm).Assembly, typeof(System.Reflection.AssemblyProductAttribute));
            string productName = productInfo == null ? "Profile Wizard" : productInfo.Product;
            cleanupProfiles.ItemCheck += delegate(object sender, ItemCheckEventArgs e) { var row = cleanupProfiles.Items[e.Index] as RemovalRow; if (row != null && row.Problem != null) { if (!row.Problem.CanDelete) e.NewValue = CheckState.Unchecked; return; } var p = row == null ? null : row.Profile; if (p == null || p.Special || p.Loaded || Migration.ExcludedProfile(p, CleanupRules)) e.NewValue = CheckState.Unchecked; };
            Text = productName + " v" + typeof(MainForm).Assembly.GetName().Version.ToString(typeof(MainForm).Assembly.GetName().Version.Build>0?3:2);
            // Releases carry the logo as files beside the EXE (branding\), not inside it; see build.ps1.
            using (var iconStream = typeof(MainForm).Assembly.GetManifestResourceStream("ProfileWizard.ico") ?? Branding.Open("ProfileWizard.ico"))
                if (iconStream != null) try { using (var appIcon = new Icon(iconStream)) Icon = (Icon)appIcon.Clone(); } catch (Exception) { }
            FormBorderStyle = FormBorderStyle.None;
            Application.LeaveThreadModal += ReturnToFront; FormClosed += delegate { Application.LeaveThreadModal -= ReturnToFront; };
            Size = new Size(1180, 900); MinimumSize = new Size(820, 620); StartPosition = FormStartPosition.CenterScreen; AutoScaleMode = AutoScaleMode.Dpi;
            KeyPreview = true;
            KeyDown += delegate(object sender, KeyEventArgs e) { if (e.KeyCode == Keys.Escape && busy) { e.Handled = true; e.SuppressKeyPress = true; RequestCancellation(); } };
            Font = new Font(UiTypography.Family, 10);
            var shell = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = DarkTheme.Background, Margin = Padding.Empty };
            shell.RowCount = 3; shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 48)); shell.RowStyles.Add(new RowStyle(SizeType.AutoSize)); shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var windowBar = new Panel { Dock = DockStyle.Fill, BackColor = DarkTheme.Surface, Padding = new Padding(18, 0, 0, 0) };
            var brand = new PictureBox { Size = new Size(38, 38), Location = new Point(12, 5), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Transparent };
            using (var logoStream = typeof(MainForm).Assembly.GetManifestResourceStream("ProfileWizard.png") ?? Branding.Open("ProfileWizard.png")) if (logoStream != null) try { using (var logo = Image.FromStream(logoStream)) brand.Image = new Bitmap(logo); } catch (Exception) { }
            // Icon builds carry only the icon: draw the title-bar logo from its 128 px frame.
            if (brand.Image == null) using (var iconStream = typeof(MainForm).Assembly.GetManifestResourceStream("ProfileWizard.ico")) if (iconStream != null) try { using (var large = new Icon(iconStream, 128, 128)) brand.Image = large.ToBitmap(); } catch (Exception) { }
            var windowTitle = new Label { Text = productName + "   v" + typeof(MainForm).Assembly.GetName().Version.ToString(typeof(MainForm).Assembly.GetName().Version.Build>0?3:2), AutoEllipsis = true, Size = new Size(440, 28), Location = new Point(54, 14), Font = new Font(UiTypography.Family, 11, FontStyle.Bold), ForeColor = DarkTheme.Text };
            if (brand.Image == null) { brand.Visible = false; windowTitle.Left = 14; }
            // Settings, then minimize / maximize / close, all drawn as matching vector icons (CaptionButtons.cs).
            var windowButtons = new FlowLayoutPanel { Name = "WindowButtons", Dock = DockStyle.Right, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = DarkTheme.Surface, Padding = new Padding(0), Margin = Padding.Empty };
            var themeButton = new CaptionButton(CaptionKind.Settings) { Name = "TourSettings", ForeColor = DarkTheme.Text, Font = new Font(UiTypography.Family, 10), Margin = new Padding(0, 0, 10, 0) };
            themeButton.Click += delegate { AppGuide.Settings(this,preferences,ChoosePalette,SaveSettings,null,ApplyPalette);FilterCleanup(); };
            var minimize = new CaptionButton(CaptionKind.Minimize) { Name = "WindowMinimize", ForeColor = DarkTheme.Text };
            var maximize = new CaptionButton(CaptionKind.Maximize) { Name = "WindowMaximize", ForeColor = DarkTheme.Text };
            var close = new CaptionButton(CaptionKind.Close) { Name = "WindowClose", ForeColor = DarkTheme.Text };
            var captionTips = new ToolTip(); captionTips.SetToolTip(themeButton, "Settings"); captionTips.SetToolTip(minimize, "Minimize"); captionTips.SetToolTip(maximize, "Maximize"); captionTips.SetToolTip(close, "Close");
            minimize.Click += delegate { WindowState = FormWindowState.Minimized; };
            maximize.Click += delegate { WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized; };
            close.Click += delegate { Close(); };
            Resize += delegate { maximize.Maximized = WindowState == FormWindowState.Maximized; captionTips.SetToolTip(maximize, maximize.Maximized ? "Restore" : "Maximize"); };
            windowButtons.Controls.Add(themeButton); windowButtons.Controls.Add(minimize); windowButtons.Controls.Add(maximize); windowButtons.Controls.Add(close);
            windowBar.Controls.Add(brand); windowBar.Controls.Add(windowTitle); windowBar.Controls.Add(windowButtons);
            windowBar.Resize += delegate { windowTitle.Width = Math.Max(60, windowButtons.Left - windowTitle.Left - 12); };
            Action drag = delegate { ReleaseCapture(); SendMessage(Handle, WmNcLButtonDown, new IntPtr(HtCaption), IntPtr.Zero); };
            windowBar.MouseDown += delegate(object sender, MouseEventArgs e) { if (e.Button == MouseButtons.Left) drag(); };
            brand.MouseDown += delegate(object sender, MouseEventArgs e) { if (e.Button == MouseButtons.Left) drag(); };
            windowTitle.MouseDown += delegate(object sender, MouseEventArgs e) { if (e.Button == MouseButtons.Left) drag(); };
            windowBar.DoubleClick += delegate { WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized; };
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(36, 22, 36, 24), ColumnCount = 1, RowCount = 4, Tag = "canvas" };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 52)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.Controls.Add(pageTitle, 0, 0);
            layout.Controls.Add(pageDescription, 0, 1);layout.Controls.Add(outcome,0,2);layout.SizeChanged+=delegate{outcome.MaximumSize=new Size(Math.Max(100,layout.ClientSize.Width-layout.Padding.Horizontal),0);};
            WorkerPolicy.Count=preferences.Workers;BuildCapture(); BuildRestore(); BuildCleanup(); BuildTools(); BuildEntraSetup(); BuildPrinters(); BuildDomainTools(); tabs.CompactNavigation=preferences.CompactToolbar; workspaceSplit.Panel1.Controls.Add(tabs);layout.Controls.Add(workspaceSplit,0,3);
            UpdatePageHeading();
            var activityCard = new RoundedCard { Dock = DockStyle.Fill, Padding = new Padding(16, 10, 16, 10), Margin = new Padding(0, 14, 0, 0) };
            var activity = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 4 };
            activity.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); activity.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 340));
            activity.RowStyles.Add(new RowStyle(SizeType.Absolute, 42)); activity.RowStyles.Add(new RowStyle(SizeType.Absolute, 24)); activity.RowStyles.Add(new RowStyle(SizeType.Absolute, 4)); activity.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            activity.Controls.Add(state, 0, 0); activity.Controls.Add(timing, 0, 1);activity.SetColumnSpan(timing,2);
            var outputButton=Button("Output",delegate {if(logPath!=null&&File.Exists(logPath))System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("notepad.exe",Migration.Quote(logPath)){UseShellExecute=true});});
            var exportButton=Button("Export report",ExportDiagnostics);
            var activityButtons=new FlowLayoutPanel {Dock=DockStyle.Fill,WrapContents=false,Margin=Padding.Empty,Padding=Padding.Empty};
            foreach(var control in new[]{outputButton,exportButton,cancel}) {control.Dock=DockStyle.None;control.AutoSize=false;control.Size=new Size(control==exportButton?130:90,36);control.Padding=Padding.Empty;control.Margin=new Padding(3,2,3,2);activityButtons.Controls.Add(control);}
            activity.Controls.Add(activityButtons,1,0);cancel.Click+=delegate {RequestCancellation();};
            activity.Controls.Add(progress, 0, 2); activity.SetColumnSpan(progress, 2);
            activity.Controls.Add(output, 0, 3); activity.SetColumnSpan(output, 2);
            activityCard.Controls.Add(activity); workspaceSplit.Panel2.Controls.Add(activityCard);
            statusTimer.Tick += delegate { RenderProgress(); };
            shell.Controls.Add(windowBar, 0, 0); shell.Controls.Add(tabs.Navigation, 0, 1); shell.Controls.Add(layout, 0, 2); Controls.Add(shell);
            profiles.DrawItem += DrawProfile;
            DarkTheme.Apply(this);workspaceSplit.BackColor=DarkTheme.Border; state.ForeColor = DarkTheme.Text;
            backup.Text = AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            archiveName.Text = PackageArchives.FileName(Environment.MachineName, new List<Profile>());
            Shown += delegate
            {
                if(!String.IsNullOrWhiteSpace(PortableTools.BundleError))Log("WARNING: Portable tools could not be prepared: "+PortableTools.BundleError);
                if(TourAudit)return;
                var workArea = Screen.FromControl(this).WorkingArea;
                Size = new Size(Math.Min(Width, workArea.Width - 24), Math.Min(Height, workArea.Height - 24));
                Location = new Point(workArea.Left + Math.Max(0, (workArea.Width - Width) / 2), workArea.Top + Math.Max(0, (workArea.Height - Height) / 2));
                try{var cache=TechnicianPresets.Read(TechnicianPresets.CachePath);var preset=TechnicianPresets.Defaults().Concat(cache.Presets).FirstOrDefault(p=>p.Name==cache.Selected);if(preset!=null)ApplyPreset(preset);}catch(Exception ex){Log("WARNING: Technician presets were not loaded: "+ex.Message);}
                startupTourPending=preferences.ShowTour;
                ScrollRedraw.AttachAll(this);
                RefreshProfiles();
            };
            workspaceSplit.SplitterMoved+=delegate{if(Visible&&workspaceSplit.Panel2.Height>D(160)){preferences.OutputHeight=workspaceSplit.Panel2.Height*96/DeviceDpi;}};
            tabs.SelectedIndexChanged += delegate
            {
                UpdatePageHeading();
                if(TourAudit||tourActive||closeRequested)return;
                // Start-up actions that are off run the first time their page is opened instead.
                if(tabs.SelectedIndex==1&&!backupsSearched)FindBackups();
                if(tabs.SelectedIndex==6&&domainPage!=null)domainPage.ReadOnce();
                if(tabs.SelectedIndex==ToolsTab){PreparePortableTool(3);PreparePortableTool(4);PreparePortableTool(5);}
                if(tabs.SelectedIndex==0 && Visible&&!busy&&profileInventory.Count==0)RefreshProfiles();
                if (tabs.SelectedIndex != 2 || !Visible) return;
                if (busy) cleanupRefreshPending = true; else RefreshCleanup();
            };
            FormClosing+=HandleClosing;ResumeLayout(true);
            Action fitWorkspace=delegate{bool compact=ClientSize.Height<D(820);layout.SuspendLayout();layout.RowStyles[0].Height=D(28);layout.RowStyles[1].Height=D(compact?0:24);pageDescription.Visible=!compact;if(workspaceSplit.Height>D(300)){workspaceSplit.Panel1MinSize=D(100);workspaceSplit.Panel2MinSize=D(160);workspaceSplit.SplitterDistance=Math.Max(workspaceSplit.Panel1MinSize,workspaceSplit.Height-D(Math.Max(180,Math.Min(350,preferences.OutputHeight))));}layout.Padding=new Padding(D(compact?24:36),D(compact?8:22),D(compact?24:36),D(compact?12:24));if(restoreGrid.Columns.Contains("Target"))restoreGrid.Columns["Target"].HeaderText=compact?"Folder":"Destination folder";var instructions=Controls.Find("RestoreInstructions",true).FirstOrDefault();if(instructions!=null)instructions.Visible=!compact;var restoreContent=Controls.Find("RestoreContentPanel",true).FirstOrDefault();if(restoreContent!=null)restoreContent.Padding=new Padding(D(compact?8:18));float fontSize=compact?16:18;if(pageTitle.Font.Size!=fontSize){var previous=pageTitle.Font;pageTitle.Font=new Font(UiTypography.Family,fontSize);previous.Dispose();}layout.ResumeLayout(true);};SizeChanged+=delegate{fitWorkspace();};DpiChanged+=delegate{fitWorkspace();};fitWorkspace();
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); DarkTheme.TitleBar(Handle); }
        // Minimizing this borderless window shrinks its client area to 0x0. Laying every page out at zero size, then
        // again on restore, drew a jumbled window for a moment. The layout is frozen while minimized, so restoring
        // shows the window exactly as it was.
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
        bool layoutParked;
        internal bool Minimized { get { return IsHandleCreated && IsIconic(Handle); } }
        protected override void OnSizeChanged(EventArgs e)
        {
            // Skipping the base call also skips OnResize and the SizeChanged handlers (fitWorkspace would otherwise
            // switch to the compact heading at height 0).
            if (Minimized) { if (!layoutParked) { layoutParked = true; SuspendLayout(); } return; }
            if (layoutParked) { layoutParked = false; ResumeLayout(false); }
            base.OnSizeChanged(e);
        }
        void UpdatePageHeading()
        {
            var titles = new[] { "Create a backup", "Restore user profiles", "Remove local profiles", "Tools", "Entra migration setup", "Printers and drivers", "Computer name and domain" };
            var descriptions = new[] { "Capture full profiles or selected folders, then save or send your backup.", "Choose a backup, review its users, and select restore actions.", "Review local profiles and exclusions before removing profile data.", "Every tool in one place: fix broken profiles, create local accounts, WinUtil, cleanup and disk tools.", "Prepare account mapping and inspect this PC. Identity conversion is not available yet.", "Add printers from INF packages, manage vendor installers, and retain reusable installation records.", "Rename this PC, join an Active Directory domain, or leave for a workgroup." };
            pageTitle.Text = titles[tabs.SelectedIndex]; pageDescription.Text = descriptions[tabs.SelectedIndex];
        }
        int D(int value) { return (int)Math.Round(value*DeviceDpi/96.0); }
        void DrawProfile(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= profiles.Items.Count) return;
            var profile = profiles.Items[e.Index] as Profile;
            if (profile == null) return;
            var g = e.Graphics; g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            Color row = selected ? ControlPaint.Light(DarkTheme.Surface, 0.06f) : DarkTheme.Surface;
            using (var b = new SolidBrush(DarkTheme.Background)) g.FillRectangle(b, e.Bounds);
            using (var shape = RoundedCard.Shape(new Rectangle(e.Bounds.Left + 1, e.Bounds.Top + 4, e.Bounds.Width - 3, e.Bounds.Height - 10), 14)) { using (var b = new SolidBrush(row)) g.FillPath(b, shape); using (var pen = new Pen(selected ? DarkTheme.Accent : DarkTheme.Border)) g.DrawPath(pen, shape); }
            
            int box = D(18), left = e.Bounds.Left + D(16), top = e.Bounds.Top + (e.Bounds.Height - box) / 2;
            using (var path = RoundedCard.Shape(new Rectangle(left, top, box, box), 5))
            using (var fill = new SolidBrush(profiles.GetItemChecked(e.Index) ? DarkTheme.Accent : Color.FromArgb(22, 34, 50))) g.FillPath(fill, path);
            using (var path = RoundedCard.Shape(new Rectangle(left, top, box, box), 5))
            using (var edge = new Pen(profiles.GetItemChecked(e.Index) ? DarkTheme.Accent : DarkTheme.Muted)) g.DrawPath(edge, path);
            if (profiles.GetItemChecked(e.Index))
                using (var pen = new Pen(Color.White, 2.2f*DeviceDpi/96f)) { pen.StartCap=pen.EndCap=System.Drawing.Drawing2D.LineCap.Round; g.DrawLine(pen, left + D(4), top + D(9), left + D(8), top + D(13)); g.DrawLine(pen, left + D(8), top + D(13), left + D(15), top + D(5)); }
            int textLeft = left + box + D(14);
            TextRenderer.DrawText(g, Path.GetFileName(profile.DisplayName().Replace((char)92, (char)47)) + (profile.SizeBytes.HasValue ? " – " + (profile.SizeBytes.Value / 1000000000.0).ToString("N2") + " GB" : ""), ProfileNameFont, new Rectangle(textLeft, e.Bounds.Top + D(16), Math.Max(20, e.Bounds.Width - textLeft - D(105)), D(22)), DarkTheme.Text, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, (profile.Path ?? "") + (profile.Loaded ? "  ·  IN USE" : "") + " · Last used: " + (profile.LastUsed ?? "unknown"), ProfilePathFont, new Rectangle(textLeft, e.Bounds.Top + D(43), e.Bounds.Width - textLeft - D(18), D(20)), DarkTheme.Muted, TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
            string badge = profile.Special ? "SYSTEM" : String.IsNullOrEmpty(profile.Account) || profile.Account == profile.Sid || !profile.Account.Contains("\\") ? "UNKNOWN" : profile.Account.StartsWith(Environment.MachineName + "\\", StringComparison.OrdinalIgnoreCase) ? "LOCAL" : "DOMAIN";
            var badgeRect = new Rectangle(e.Bounds.Right - D(88), e.Bounds.Top + D(18), D(72), D(24));
            using (var path = RoundedCard.Shape(badgeRect, 10))
            using (var fill = new SolidBrush(profile.Special ? Color.FromArgb(82, 50, 58) : profile.Loaded ? Color.FromArgb(20, 80, 72) : Color.FromArgb(38, 56, 78))) g.FillPath(fill, path);
            TextRenderer.DrawText(g, badge, ProfileBadgeFont, badgeRect, profile.Special ? Color.FromArgb(255, 195, 199) : profile.Loaded ? Color.FromArgb(145, 245, 208) : DarkTheme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            if ((e.State & DrawItemState.Focus) == DrawItemState.Focus) e.DrawFocusRectangle();
        }
        // Backups always use Zstd (faster and smaller). The LZ4 engine was removed in 1.0.
        static Button Button(string text, Action click)
        {
            var button = new DarkButton { Text = text, AutoSize = false, Width = 150, Height = 32, Font = new Font(UiTypography.Family, 10, FontStyle.Regular), Padding = new Padding(10, 4, 10, 4), Margin = new Padding(0, 3, 8, 3) };
            if (text.StartsWith("Create backup") || text == "Restore user(s)") button.Tag = "primary";
            button.Click += delegate { click(); }; return button;
        }
        static void Browse(TextBox text)
        {
            using (var dialog = new FolderBrowserDialog { Description = "Choose a folder", ShowNewFolderButton = true, SelectedPath = Directory.Exists(text.Text) ? text.Text : AppDomain.CurrentDomain.BaseDirectory }) if (dialog.ShowDialog(Form.ActiveForm) == DialogResult.OK) text.Text = dialog.SelectedPath;
        }
        static string PalettePath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Profile Wizard", "theme.txt"); } }
        static void LoadPalette()
        {
            try { var values = File.ReadAllLines(PalettePath); if (values.Length >= 2) DarkTheme.SetPalette(Color.FromArgb(unchecked((int)UInt32.Parse(values[0], System.Globalization.NumberStyles.HexNumber))), Color.FromArgb(unchecked((int)UInt32.Parse(values[1], System.Globalization.NumberStyles.HexNumber)))); if (values.Length >= 3) { DarkTheme.Text = Color.FromArgb(unchecked((int)UInt32.Parse(values[2], System.Globalization.NumberStyles.HexNumber))); DarkTheme.Muted = DarkTheme.Text; } } catch { }
        }
        Control TourControl(string text){return TourControl(this,text);}
        static Control TourControl(Control parent,string text){foreach(Control c in parent.Controls){if(c.Text==text)return c;var found=TourControl(c,text);if(found!=null)return found;}return null;}
        internal List<TourStep> TourSteps()
        {
            var steps=new List<TourStep>();Action<int,string,string,Control> add=delegate(int page,string title,string body,Control target){steps.Add(new TourStep(title,body,target,delegate{tabs.SelectedIndex=page;PerformLayout();}));};
            add(0,"Your workspace","Hover or focus a toolbar icon for its full name. Settings → Toolbar switches between one-row icons and wrapping full names. This tour points to the actual controls. Use Next and Back, or Esc to leave. Highlighted controls are explained only: nothing is transferred or deleted during the tour.",tabs.Navigation);
            add(0,"Select the users","Check one or several real user profiles here. LOCAL and DOMAIN identify the account type; IN USE means a Windows snapshot is needed for backup. Windows service/system profiles are hidden.",profiles);
            add(0,"Find and measure profiles","Find filters names. All and Clear change the selection. Use Sizes to calculate estimates when needed; opening the app does not scan every profile folder. These are source-data estimates, not the final compressed archive size.",profileSearch.Parent);
            add(0,"Full profile or selected files","Full profile captures profile data and settings. Selected folders opens a checklist for each checked user: choose folders, then Use selected folders. Folder-only restores merge files into a destination profile. Installed applications and shortcut targets are inventoried; program installations and licenses need separate review through Applications on the Restore page.",TourControl("Full profile").Parent);
            add(0,"Technician presets","Save your folder choices, exclusions, printer inclusion, compression and protection preference. Each technician can keep custom presets; passwords and selected accounts are never saved.",TourControl("Presets…"));
            add(0,"Choose where to save","Browse to the USB drive or another backup location. Browsing starts beside the EXE. Avoid saving inside a profile you are capturing; keep enough free space for working files and the finished backup.",backup.Parent);
            add(0,"Automatic backup name","The name follows this computer and the checked users. Compressed backups use Zstd (.pwzst) and uncompressed backups use .zip. Password protection uses .pwbackup. Keep the complete finished backup for the next computer.",archiveName);
            add(0,"Optional network delivery","Enter an existing accessible share such as \\\\NEW-PC\\Migration. The app keeps the local backup first, then delivers it. Both PCs need network/share access; an IP alone does not create a share or bypass permissions.",share);
            add(0,"Printers and compression","Include printers exports this PC's printer configuration. Compress backup trades processing time for a smaller archive. Printer compatibility and driver availability still matter on the receiving computer.",printers.Parent);
            add(0,"Password protection","Backups are compressed with Zstd, the fastest engine. Password protect prompts for a password and confirmation. Keep it safe: lost passwords cannot be recovered. Temporary working files are not encrypted, so use protected storage for staging.",encryptBackup.Parent);
            add(0,"Create the backup","After selecting users and options, choose Create backup. Active source users can remain signed in using VSS. Wait for Backup ready; if warnings appear, review Output and the exported report before relying on the package.",TourControl("Create backup →"));
            add(0,"Send an existing backup","Use this to deliver a backup you already created rather than capturing the profiles again. Keep your local copy until the destination restore is checked.",TourControl("Send existing backup"));
            add(0,"Progress, output and cancellation","Watch the phase, percentage, speed, elapsed time and ETA here. Drag the divider to enlarge the log. Cancel requests a safe stop; a Windows operation or current file may need to finish first.",workspaceSplit.Panel2);
            add(0,"Send useful diagnostics","Output opens the session log. Export report creates a diagnostic file with notes and errors that a tester can send to you manually. Review its contents before sharing; it does not send anything automatically.",TourControl("Export report"));
            add(1,"Open a backup to restore","Choose a Zstd, ZIP or protected backup, or a package folder. Its contents load and the restore assistant opens automatically. New indexed backups list profiles without decoding. Older backups need one contents-reading pass; encrypted backups must authenticate first. File verification and unpacking run when you start restoring.",TourControl("Choose backup…"));
            add(1,"Restore one or several users","The profile checklist opens after choosing a backup. Restore user(s) resumes it if you cancel. Review each destination account; local source names are suggested on this PC, while domain names stay qualified. Missing local accounts need a new password; existing AD accounts can have their profile initialized. Destination users must be signed out.",TourControl("Restore user(s)"));
            add(1,"Existing profiles and sign-in","The restore wizard offers Fresh profile restore (restore the backup profile and its registry/settings, retain the current profile for recovery), Update existing files (preserve destination settings), Merge files (keep newer files) or Skip. Fresh restore needs a full backup; into a different account its settings are rewritten for that account (saved passwords stay with the old account). Suggested sign-in only preselects the account; it never signs anyone in automatically. Review the final plan and wait for Restore complete.",TourControl("Restore user(s)"));
            add(1,"Applications and missing targets","Applications compares source inventory with this PC and checks shortcut targets. New backups also try to match desktop reinstall IDs; the restore review can install matched desktop packages before restoring files. Unmatched software needs vendor setup. For an older backup, export an app list on the source PC and open it here. Review WinGet reinstall IDs or choose a signed vendor installer. Installations require review; inventory and file restore do not install programs or transfer licenses. Per-user installs must use the intended Windows account.",Controls.Find("ApplicationTransfer",true).FirstOrDefault());
            add(1,"Verification and recovery","Checks contains backup verification, restore check results, account-link checks and printer import. Recovery contains Retry failed apps (apps and Windows features a restore could not install), Retry permissions, Recover backup folder and Repack verified folder. Import printers handles the printer export. Keep recovery folders until sign-in and data are checked.",TourControl("Restore user(s)").Parent);
            add(2,"Remove local profiles","Select signed-out profiles, review protections and confirm deletion. This removes local profile data, not the person's domain account. Active/system profiles stay protected; Settings lets you customize protected names/patterns.",cleanupProfiles);
            add(2,"Customize deletion exclusions","Use saved protections from Settings. Exclusions opens optional name/folder patterns while keeping the profile list in view. A protected profile can remain visible but cannot be selected. Refresh updates the list; no deletion happens until you explicitly review and confirm it.",Controls.Find("CleanupExclusionsToggle",true).FirstOrDefault());
            add(3,"Tools","One card per tool. Fix broken profiles opens Remove Profiles with broken accounts and leftover TEMP folders shown first. Create a local account adds a standard or administrator account to this PC. Chris Titus WinUtil, Glary, WizTree and Revo open from their cards.",Controls.Find("ToolsPage",true).FirstOrDefault());
            add(4,"Entra preparation","This section records a proposed migration plan only. It does not join domains, enable Entra or convert identities. To restore a backup into an Entra account on a PC that is already joined, use Restore user(s) on Restore (preview). Keep using your existing deployment process for everything else.",TourControl("Entra Migration"));
            add(5,"Printer Management","Add printer from INF guides package/model, IPv4, queue name and port selection. Keep the complete signed driver package with companion files. Review before installation; Windows driver policy remains enforced.",TourControl("Add printer from INF"));
            add(5,"Ports, packages and printer records","Manage printer ports adds or edits RAW TCP/IP ports. Open printer library manages vendor packages, named printer lists, installation output and DHCP details. Vendor EXEs use their own setup; record the results after they finish. Lists can be named and shared.",TourControl("Open printer library"));
            add(5,"Windows printer settings","Printer settings opens Windows directly at Printers & scanners. Use this to review installed queues or access Windows printer options. This tour does not open Settings or install anything.",TourControl("Printer settings"));
            add(6,"Current name and domain","Refresh membership reads this PC's name and domain/workgroup. It does not verify or repair domain trust. Review this status before making changes. No domain operation runs during the tour.",Controls.Find("DomainMembershipStatus",true).FirstOrDefault());
            add(6,"Join or leave a domain","The domain is prefilled from Settings. Join domain asks for fresh credentials. Leave domain also requires confirmation of a working local administrator sign-in. A successful change requires a manual restart; profile data is not migrated by these actions.",TourControl("Join domain…").Parent);
            add(6,"Rename this computer","Enter a new name here. Join domain can rename and join in one step, or use Rename computer for a separate rename. Domain renames request credentials; workgroup renames use the app's local administrator rights. Restart before another change.",Controls.Find("NewComputerName",true).FirstOrDefault());
            add(6,"Refresh Group Policy","Run gpupdate /force reapplies computer policy and user policy for the account running Profile Wizard. Wait for Windows to finish and review Output, including any manual restart or sign-out requirements. The tour does not run the command.",Controls.Find("GroupPolicyUpdate",true).FirstOrDefault());
            add(0,"Settings and replay","Settings opens colors (with Reset to default colors), Toolbar mode, startup-tour preferences, protected accounts, Domain defaults, Performance, Start-up and Updates. Updates asks GitHub for the newest version only when you click Check for updates. Start-up chooses what runs on its own when the app opens (profile sizes, name/domain, backup search); all are off until you turn them on. Performance saves 1–64 concurrent workers (default 16) and has quick buttons for 16, 32 and 64; sequential decoding is not a parallel file stage. Domain/workgroup defaults travel with the app's configuration; credentials are never saved. Reopen the tour here whenever needed. Finish returns to your previous tab.",Controls.Find("TourSettings",true).FirstOrDefault());
            return steps;
        }
        public void ShowSpotlightTour(Action<Form> preview=null)
        {
            if(busy)return;int original=tabs.SelectedIndex;var positions=new Dictionary<ScrollableControl,Point>();RememberTourScroll(this,positions);tourActive=true;try{using(var tour=new SpotlightTour(this,TourSteps(),preferences,SavePreferences)){if(preview!=null)preview(tour);else tour.ShowDialog(this);}}finally{tabs.SelectedIndex=original;foreach(var item in positions)item.Key.AutoScrollPosition=new Point(-item.Value.X,-item.Value.Y);tourActive=false;if(sizeRefreshPending&&!TourAudit){sizeRefreshPending=false;BeginInvoke((Action)MeasureProfileSizes);}}
        }
        internal bool TryStartupTour(Action launch){if(!startupTourPending||busy||tourActive)return false;startupTourPending=false;if(!preferences.ShowTour)return false;launch();return true;}
        static void RememberTourScroll(Control control,Dictionary<ScrollableControl,Point> positions){var scroll=control as ScrollableControl;if(scroll!=null&&scroll.AutoScroll)positions[scroll]=scroll.AutoScrollPosition;foreach(Control child in control.Controls)RememberTourScroll(child,positions);}
        void SaveSettings(){WorkerPolicy.Count=preferences.Workers;DomainDefaults.Save(preferences);preferences.Save();tabs.CompactNavigation=preferences.CompactToolbar;foreach(var panel in Controls.Find("DomainToolsPanel",true).OfType<DomainTools>())panel.DefaultsChanged();}
        void SavePreferences(){try{SaveSettings();}catch(Exception ex){MessageBox.Show(this,ex.Message,"Settings could not be saved");}}
        void Post(Action action,bool allowClosing=false)
        {
            if(IsDisposed||Disposing||!IsHandleCreated)return;
            try{BeginInvoke((Action)delegate{if(!IsDisposed&&!Disposing&&(!closeRequested||allowClosing))action();});}catch(InvalidOperationException){}
        }
        // Tools 3, 4 and 5 (Tools page tiles): Glary Utilities, WizTree and Revo Uninstaller, found or expanded off the UI thread.
        // When a popup or message box closes, Windows sometimes activates another app instead of Profile Wizard,
        // which looks like the app minimized. If the app lost the foreground at that same moment (not earlier,
        // when the technician switched away themselves), bring the topmost Profile Wizard window back.
        const int WmActivateApp = 0x001C;
        DateTime appDeactivatedUtc = DateTime.MinValue;
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmActivateApp) appDeactivatedUtc = m.WParam == IntPtr.Zero ? DateTime.UtcNow : DateTime.MinValue;
            base.WndProc(ref m);
        }
        void ReturnToFront(object sender, EventArgs e)
        {
            if (IsDisposed || !IsHandleCreated || closeRequested) return;
            BeginInvoke((Action)delegate
            {
                if (IsDisposed || !Visible || WindowState == FormWindowState.Minimized || Form.ActiveForm != null) return;
                if ((DateTime.UtcNow - appDeactivatedUtc).TotalMilliseconds > 1500) return;
                // With no popup left open, the main window comes back; otherwise the newest popup still open does.
                Form top = Enabled ? this : null;
                if (top == null) foreach (Form open in Application.OpenForms) if (open != this && open.Visible && open.Enabled) top = open;
                if (top != null) top.Activate();
            });
        }
        void PreparePortableTool(int tab)
        {
            bool glary=tab==3,revo=tab==5;
            if(closeRequested||(glary?(glaryLoading||glaryPrepared):revo?(revoLoading||revoPrepared):(wiztreeLoading||wiztreePrepared)))return;
            if(glary)glaryLoading=true;else if(revo)revoLoading=true;else wiztreeLoading=true;var field=glary?glaryPath:revo?revoPath:wiztreePath;const string preparing="Preparing portable tool…";field.Text=preparing;
            System.Threading.Tasks.Task.Run(delegate{
                string result="",error=null;try{string saved="";try{saved=File.ReadAllText(glary?GlarySettingsPath:revo?RevoSettingsPath:WizTreeSettingsPath).Trim();}catch{}string folder=AppDomain.CurrentDomain.BaseDirectory;result=glary?PortableTools.FindGlary(folder,saved):revo?PortableTools.FindRevo(folder,saved):PortableTools.FindWizTree(folder,saved);if(String.IsNullOrEmpty(result))error=PortableTools.BundleError;}catch(Exception ex){error=ex.Message;}
                Post(delegate{if(glary){glaryLoading=false;glaryPrepared=true;}else if(revo){revoLoading=false;revoPrepared=true;}else{wiztreeLoading=false;wiztreePrepared=true;}if(field.Text==preparing)field.Text=result;if(error!=null)Log("WARNING: Portable tool could not be prepared: "+error);UpdateToolIcons();if(openWhenReady==tab){openWhenReady=-1;LaunchTool(tab);}});
            });
        }
        void HandleClosing(object sender,FormClosingEventArgs e)
        {
            if(exitReady)return;e.Cancel=true;closeRequested=true;tabs.Enabled=false;startupTourPending=false;sizeRefreshPending=false;cleanupRefreshPending=false;
            if(sizeProgress!=null)sizeProgress.RequestCancel();if(busy)RequestCancellation();
            state.Text=domainOperation?"Closing after Windows finishes the computer administration operation…":"Closing after the current operation and temporary-file cleanup…";
            TryFinishClose();
        }
        void TryFinishClose()
        {
            if(!closeRequested||busy||sizesRunning||closingCleanup)return;closingCleanup=true;tabs.Enabled=false;cancel.Enabled=false;statusTimer.Stop();state.Text="Closing — releasing temporary files and saving preferences…";
            var selection=restoreSelection;restoreSelection=null;
            System.Threading.Tasks.Task.Run(delegate{
                try{if(selection!=null)selection.Dispose();}catch(Exception ex){Log("WARNING: Temporary-file cleanup at exit: "+ex.Message);}
                // Portable domain defaults are saved when edited, not rewritten on exit.
                try{if(!TourAudit)preferences.Save();}catch(Exception ex){Log("WARNING: Preferences could not be saved at exit: "+ex.Message);}
                Post(delegate{exitReady=true;Close();},true);
            });
        }
        void ExportDiagnostics()
        {
            DrainLog();string visible=output.Text,status=state.Text,time=timing.Text,error=lastException,path=logPath,phases;lock(logGate)phases=phaseHistory.ToString();
            DiagnosticReport.Export(this,delegate(string notes){
                string session=visible;
                try{lock(logFileGate){if(logWriter!=null&&logPath==path)logWriter.Flush();}if(path!=null&&File.Exists(path))using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){bool truncated=file.Length>8*1024*1024;if(truncated)file.Seek(-8*1024*1024,SeekOrigin.End);using(var reader=new StreamReader(file,Encoding.UTF8,true)){if(truncated)reader.ReadLine();session=(truncated?"[Earlier output omitted; final 8 MiB follows.]\n":"")+reader.ReadToEnd();}}}catch(Exception ex){session+="\nSession log unavailable: "+ex.Message;}
                return DiagnosticReport.Build(notes,status,time,"PHASE TIMINGS AND PIPELINES\n"+phases+"\nSESSION LOG TAIL\n"+session+"\nVISIBLE OUTPUT SNAPSHOT\n"+visible,error);
            },null,delegate{DrainLog();visible=output.Text;status=state.Text;time=timing.Text;error=lastException;path=logPath;lock(logGate)phases=phaseHistory.ToString();});
        }
        void ChoosePalette()
        {
            using (var dialog = new ThemeSettings())
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                ApplyPalette(dialog.BackgroundColor,dialog.AccentColor,dialog.TextColor);
            }
        }
        void ApplyPalette(Color background,Color accent,Color text)
        {
            DarkTheme.SetPalette(background,accent);DarkTheme.Text=text;DarkTheme.Muted=text;
            try { Directory.CreateDirectory(Path.GetDirectoryName(PalettePath)); File.WriteAllLines(PalettePath, new[] { DarkTheme.Background.ToArgb().ToString("X8"), DarkTheme.Accent.ToArgb().ToString("X8"), DarkTheme.Text.ToArgb().ToString("X8") }); } catch (Exception ex) { MessageBox.Show("Theme applied but could not be saved: " + ex.Message); }
            DarkTheme.Apply(this);workspaceSplit.BackColor=DarkTheme.Border; InvalidateTree(this);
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
            box.Font = new Font(UiTypography.Family, 10);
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
            var page = new Panel { Name="BackupPage" };
            var pageLayout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(18, 8, 18, 8), ColumnCount = 2, RowCount = 2 };
            pageLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 49)); pageLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 51));
            pageLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 8)); pageLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var intro = new Label { Text = "Choose profiles on this PC, then set the backup destination.", Dock = DockStyle.Fill, Font = new Font(UiTypography.Family, 12), ForeColor = DarkTheme.Muted, TextAlign = ContentAlignment.MiddleLeft };
            
            var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(0, 4, 16, 0) };
            left.RowStyles.Add(new RowStyle(SizeType.Absolute, 94)); left.RowStyles.Add(new RowStyle(SizeType.Absolute, 86)); left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var profileHeader = new Panel { Dock = DockStyle.Fill };
            profileHeader.Controls.Add(new Label { Text = "PROFILES ON THIS PC", AutoSize = true, Location = new Point(0, 11), Font = new Font(UiTypography.Family, 10, FontStyle.Bold), ForeColor = DarkTheme.Muted });
            var refresh = Button("Refresh", RefreshProfiles); refresh.Dock = DockStyle.Right; refresh.Height = 34; profileHeader.Controls.Add(refresh);
            var selectTools=new FlowLayoutPanel {Dock=DockStyle.Bottom,Height=40,WrapContents=false,AutoScroll=false};
            selectTools.Controls.Add(new Label {Text="Find",AutoSize=true,Padding=new Padding(0,8,0,0)});selectTools.Controls.Add(profileSearch);
            selectTools.Controls.Add(Button("All",delegate {for(int i=0;i<profiles.Items.Count;i++)profiles.SetItemChecked(i,true);}));
            selectTools.Controls.Add(Button("Clear",delegate {for(int i=0;i<profiles.Items.Count;i++)profiles.SetItemChecked(i,false);}));
            selectTools.Controls.Add(Button("Sizes",MeasureProfileSizes)); foreach(Control tool in selectTools.Controls)if(tool is Button){tool.AutoSize=false;tool.Width=65;tool.Height=30;tool.Padding=Padding.Empty;} profileHeader.Controls.Add(selectTools);profileSearch.TextChanged+=delegate{FilterProfiles();};
            profiles.Font = new Font(UiTypography.Family, 13); profiles.IntegralHeight = false; profiles.Margin = Padding.Empty;
            var profilesCard = new Panel { Dock = DockStyle.Fill, Padding = Padding.Empty, Margin = Padding.Empty, Tag = "canvas" }; profilesCard.Controls.Add(profiles);
            left.Controls.Add(profileHeader, 0, 1); left.Controls.Add(profilesCard, 0, 2); pageLayout.Controls.Add(left, 0, 1);
            var mode = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
            mode.RowStyles.Add(new RowStyle(SizeType.Absolute, 36)); mode.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            var modeHeader=new Panel {Dock=DockStyle.Fill};modeHeader.Controls.Add(new Label {Text="TRANSFER MODE",Font=new Font(UiTypography.Family,10,FontStyle.Bold),AutoSize=true});var presetButton=Button("Presets…",ShowTransferPresets);presetButton.Dock=DockStyle.Right;presetButton.AutoSize=false;presetButton.Width=130;presetButton.Height=30;presetButton.Font=new Font(UiTypography.Family,9);presetButton.Padding=Padding.Empty;presetButton.Margin=Padding.Empty;modeHeader.Controls.Add(presetButton);mode.Controls.Add(modeHeader,0,0);
            var choices = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Margin=Padding.Empty };
            var fullMode = Button("Full profile", delegate { foldersOnly.Checked = false; });
            var folderMode = Button("Selected folders…", delegate { foldersOnly.Checked = true; });
            foreach (var choice in new[] { fullMode, folderMode }) { choice.AutoSize = false; choice.Margin=new Padding(0,0,6,0); choice.Size = new Size(168, 38); choice.Padding = Padding.Empty; }
            fullMode.Tag = "primary";
            foldersOnly.CheckedChanged += delegate { fullMode.Tag = foldersOnly.Checked ? null : "primary"; folderMode.Tag = foldersOnly.Checked ? "primary" : null; DarkTheme.Apply(fullMode); DarkTheme.Apply(folderMode); fullMode.Invalidate(); folderMode.Invalidate(); };
            choices.Controls.Add(fullMode); choices.Controls.Add(folderMode); mode.Controls.Add(choices, 0, 1); left.Controls.Add(mode, 0, 0);
            foldersOnly.CheckedChanged += delegate { UpdateArchiveName(profiles.CheckedItems.Cast<Profile>().ToList()); };
            var destination = new RoundedCard { Name="BackupDestination", Dock = DockStyle.Fill, AutoScroll=true, Padding = new Padding(22, 10, 18, 6), Margin = new Padding(4, 4, 0, 0) };
            // Fields, then every option in a two-column grid, then the actions: it all fits without scrolling at normal sizes.
            // Each label sits beside its field, then all options in a two-column grid, then the actions: the whole card fits
            // without scrolling at normal window sizes.
            var fields = new TableLayoutPanel { Dock = DockStyle.Top, Height=440, ColumnCount = 2, RowCount = 6 };
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 3; i++) fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
            fields.RowStyles.Add(new RowStyle(SizeType.AutoSize)); fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 48)); fields.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Func<string,Label> caption = text => new Label { Text = text, AutoSize = true, Tag = "secondary", Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 14, 0) };
            fields.Controls.Add(caption("Save to"), 0, 0);
            var folderRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
            folderRow.RowCount=1;folderRow.RowStyles.Add(new RowStyle(SizeType.Percent,100)); folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
            folderRow.Controls.Add(Input(backup), 0, 0); var browseBackup=Button("Browse",delegate {Browse(backup);});browseBackup.Dock=DockStyle.Fill;browseBackup.Margin=new Padding(0,3,0,3);folderRow.Controls.Add(browseBackup,1,0); fields.Controls.Add(folderRow, 1, 0);
            fields.Controls.Add(caption("Archive name"), 0, 1); fields.Controls.Add(Input(archiveName), 1, 1);
            fields.Controls.Add(caption("Network share"), 0, 2); fields.Controls.Add(Input(share), 1, 2); share.HandleCreated += delegate { SendMessage(share.Handle, 0x1501, (IntPtr)1, "Optional, for example \\\\NEW-PC\\Migration"); };
            var actions = new FlowLayoutPanel { Name="BackupActions", Dock = DockStyle.Fill, WrapContents = false, Margin=new Padding(0,6,0,0) }; actions.Controls.Add(Button("Create backup →", CaptureSelected)); actions.Controls.Add(Button("Send existing backup", Send)); fields.Controls.Add(actions, 0, 4); fields.SetColumnSpan(actions, 2);
            var securityOptions=new TableLayoutPanel {Name="BackupOptions",Dock=DockStyle.Fill,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=2,RowCount=3,Margin=new Padding(0,6,0,0)};var engineRow=new FlowLayoutPanel {AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false,Margin=Padding.Empty};compressionMode.Items.AddRange(new object[]{"Fast","Balanced","Smallest"});compressionMode.SelectedIndex=NativeCodec.Selected=="zip"?1:0;var speed=Button("Speed: Balanced",delegate {});speedButton=speed;speed.Click+=delegate{compressionMode.SelectedIndex=(compressionMode.SelectedIndex+1)%3;speed.Text="Speed: "+compressionMode.SelectedItem;};if(NativeCodec.Selected=="zip")engineRow.Controls.Add(speed);engineRow.Controls.Add(encryptBackup);// All six options in two columns (one column when the card is too narrow for a label to fit).
            var optionItems=new List<Control>{printers,compression,encryptBackup,includeMachine,skipRegenerable,skipGames};if(NativeCodec.Selected=="zip"){speed.AutoSize=true;speed.AutoSizeMode=AutoSizeMode.GrowAndShrink;optionItems.Add(speed);}foreach(var item in optionItems)item.Margin=new Padding(0,1,12,1);bool? twoColumns=null;
            Action arrangeOptions=delegate{
                // Two columns sized to their own options when both fit side by side, else one column.
                int width=fields.ClientSize.Width-fields.Padding.Horizontal-securityOptions.Margin.Horizontal;Func<Control,int> need=c=>c.GetPreferredSize(Size.Empty).Width+c.Margin.Horizontal;
                int leftWidth=0,rightWidth=0;for(int k=0;k<optionItems.Count;k++){if(k%2==0)leftWidth=Math.Max(leftWidth,need(optionItems[k]));else rightWidth=Math.Max(rightWidth,need(optionItems[k]));}
                bool two=leftWidth+rightWidth+24<=width;if(twoColumns==two)return;twoColumns=two;int cols=two?2:1;
                securityOptions.SuspendLayout();securityOptions.Controls.Clear();securityOptions.ColumnStyles.Clear();securityOptions.RowStyles.Clear();securityOptions.ColumnCount=cols;securityOptions.RowCount=(optionItems.Count+cols-1)/cols;
                securityOptions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));if(two)securityOptions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));for(int r=0;r<securityOptions.RowCount;r++)securityOptions.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                for(int k=0;k<optionItems.Count;k++){optionItems[k].Margin=new Padding(0,1,two&&k%2==0?24:12,1);securityOptions.Controls.Add(optionItems[k],k%cols,k/cols);}securityOptions.ResumeLayout(true);};
            fields.SizeChanged+=delegate{arrangeOptions();};arrangeOptions();optionTips.SetToolTip(skipGames,"Leaves out games over 2 GB that Steam, Epic, EA, Ubisoft, Battle.net, GOG, Riot, Rockstar, Amazon or itch.io installed inside a user's folder; install them again from the launcher. Smaller games (like Wallpaper Engine) and all game saves and settings are kept. Programs carry launcher games under 2 GB too.");GameLaunchers.SkipProfileGames=skipGames.Checked;skipGames.CheckedChanged+=delegate{GameLaunchers.SkipProfileGames=skipGames.Checked;};optionTips.SetToolTip(includeMachine,"Installed programs, app installers, drivers, Windows features and Wi-Fi profiles. Full-profile backups only.");optionTips.SetToolTip(skipRegenerable,"Leaves out caches and temp files that apps rebuild on their own. The backup is still a full profile.");MachineItems.Enabled=includeMachine.Checked;includeMachine.CheckedChanged+=delegate{MachineItems.Enabled=includeMachine.Checked;};RegenerableData.Enabled=skipRegenerable.Checked;skipRegenerable.CheckedChanged+=delegate{RegenerableData.Enabled=skipRegenerable.Checked;};transferExclusions.TextChanged+=delegate{UpdateArchiveName(profiles.CheckedItems.Cast<Profile>().ToList());};encryptBackup.CheckedChanged+=delegate{UpdateArchiveName(profiles.CheckedItems.Cast<Profile>().ToList());};fields.Controls.Add(securityOptions,0,3);fields.SetColumnSpan(securityOptions,2);
            // The card scrolls only when the window is too short for the whole card (the options themselves never scroll).
            Action fitFields=delegate{int needed=actions.Bottom+actions.Margin.Bottom+D(6);fields.Height=Math.Max(needed,destination.ClientSize.Height-destination.Padding.Vertical);};destination.SizeChanged+=delegate{fitFields();};fields.Layout+=delegate{if(!fieldsFitting){fieldsFitting=true;try{fitFields();}finally{fieldsFitting=false;}}};if(NativeCodec.Selected!="zip"){compression.CheckedChanged+=delegate{UpdateArchiveName(profiles.CheckedItems.Cast<Profile>().ToList());};}
            destination.Controls.Add(fields); pageLayout.Controls.Add(destination, 1, 1);
            Action fitCapture=delegate{
                bool compact=left.ClientSize.Height<D(480);
                left.RowStyles[0].Height=D(compact?86:104);left.RowStyles[1].Height=D(compact?70:86);
                mode.RowStyles[0].Height=D(compact?36:44);presetButton.Height=D(30);
                refresh.Dock=DockStyle.None;refresh.AutoSize=false;refresh.Padding=Padding.Empty;refresh.Size=new Size(D(90),D(24));refresh.Location=new Point(Math.Max(0,profileHeader.ClientSize.Width-refresh.Width),0);refresh.Anchor=AnchorStyles.Top|AnchorStyles.Right;
                selectTools.Height=D(40);
                profileHeader.Controls.OfType<Label>().First().Location=new Point(0,D(compact?0:11));
                foreach(Control tool in selectTools.Controls)if(tool is Button){tool.Width=D(compact?44:65);tool.Height=D(30);}
                profileSearch.Width=Math.Max(D(40),Math.Min(D(120),selectTools.ClientSize.Width-D(compact?190:260)));
                foreach(var choice in new[]{fullMode,folderMode}){choice.Height=D(38);choice.Width=Math.Max(D(60),(choices.ClientSize.Width-D(12))/2);}
            };left.SizeChanged+=delegate{fitCapture();};profileHeader.SizeChanged+=delegate{fitCapture();};fitCapture();
            page.Controls.Add(pageLayout); tabs.AddPage("Backup Profile(s)", page);
            profiles.ItemCheck += delegate(object sender, ItemCheckEventArgs e)
            {
                var p = profiles.Items[e.Index] as Profile; if (p != null && p.Special) e.NewValue = CheckState.Unchecked;
                var selected = profiles.CheckedItems.Cast<Profile>().ToList();
                selected.Remove(p); if (e.NewValue == CheckState.Checked && p != null) selected.Add(p);
                UpdateArchiveName(selected);
            };
        }
        // The printable "What to do next" page from the last restore in this session.
        void ShowNextSteps()
        {
            if(lastNextSteps==null){MessageBox.Show(this,"Restore a user first: the next-steps page is made at the end of a restore.");return;}
            using(var window=NextSteps.Window(this,lastNextSteps))window.ShowDialog(this);
        }
        void FindBackups()
        {
            backupsSearched=true;
            string folder=AppDomain.CurrentDomain.BaseDirectory;
            new System.Threading.Thread(delegate(){
                List<BackupFinder.Found> found;try{found=BackupFinder.Scan(folder);}catch(Exception){return;}
                try{BeginInvoke((Action)delegate{ShowFoundBackups(found);});}catch(Exception){}
            }){IsBackground=true,Name="Find backups"}.Start();
        }
        internal void ShowFoundBackups(List<BackupFinder.Found> found)
        {
            foundBackups.Rows.Clear();
            foreach(var item in found){int row=foundBackups.Rows.Add(item.Name,item.Profiles,(item.Bytes/1073741824.0).ToString("N1")+" GB",item.Modified.ToString("g"));foundBackups.Rows[row].Tag=item;}
            bool show=found.Count>0&&!restoreGrid.Visible;foundBackupsPanel.Visible=show;if(show){restoreEmpty.Visible=false;if(String.IsNullOrWhiteSpace(restoreFolder.Text))restoreFolder.Text=found[0].Path;}
            Log(found.Count==0?"No backups found next to Profile Wizard.":"Backups found next to Profile Wizard: "+found.Count+" (newest: "+found[0].Name+").");
        }
        void OpenFoundBackup(int row)
        {
            if(busy||row<0||row>=foundBackups.Rows.Count)return;var item=foundBackups.Rows[row].Tag as BackupFinder.Found;if(item==null)return;
            restoreFolder.Text=item.Path;Inspect(RestoreGuided);
        }
        void UpdateArchiveName(List<Profile> selected)
        {
            string name = PackageArchives.FileName(Environment.MachineName, selected);
            if(!String.IsNullOrWhiteSpace(transferExclusions.Text))name=Path.GetFileNameWithoutExtension(name)+"-partial.zip"; archiveName.Text = foldersOnly.Checked ? Path.GetFileNameWithoutExtension(name) + "-folders.zip" : name;if(compression.Checked&&NativeCodec.Selected!="zip")archiveName.Text=Path.ChangeExtension(archiveName.Text,NativeCodec.Extension(NativeCodec.Selected));if(encryptBackup.Checked)archiveName.Text=Path.ChangeExtension(archiveName.Text,".pwbackup");
        }
        void BuildRestore()
        {
            var page = new Panel();var contentScroll=new Panel {Dock=DockStyle.Fill,AutoScroll=true};var panel = Panel();panel.Name="RestoreContentPanel"; panel.RowCount = 4;
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 38)); panel.RowStyles.Add(new RowStyle(SizeType.AutoSize)); panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 28)); panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            panel.Controls.Add(new Label { Text = "Backup", AutoSize = true, Padding = new Padding(0, 12, 0, 0) }, 0, 0);
            panel.Controls.Add(Input(restoreFolder), 1, 0); panel.Controls.Add(Button("Choose backup…", delegate { if (ChooseRestoreBackup()) Inspect(RestoreGuided); }), 2, 0);
            restoreFolder.KeyDown += delegate(object sender, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Inspect(RestoreGuided); } };
            var restoreHelp=new Label {Name="RestoreInstructions",Text="Choose a backup to open the restore assistant. Verification and unpacking start with restoration; retain recovery folders until sign-in and files are checked.",AutoSize=true,Dock=DockStyle.Top,Margin=new Padding(3,5,3,8)};
            panel.Controls.Add(restoreHelp,0,1);panel.SetColumnSpan(restoreHelp,3);
            Action fitRestoreHelp=delegate {int width=Math.Max(100,panel.ClientSize.Width-panel.Padding.Horizontal-restoreHelp.Margin.Horizontal);restoreHelp.MaximumSize=new Size(width,0);int helpHeight=restoreHelp.Visible?restoreHelp.GetPreferredSize(new Size(width,0)).Height:0;panel.MinimumSize=new Size(0,helpHeight+D(38+28+80)+panel.Padding.Vertical+(restoreHelp.Visible?restoreHelp.Margin.Vertical:0));contentScroll.AutoScrollMinSize=panel.MinimumSize;};
            panel.SizeChanged+=delegate{fitRestoreHelp();};restoreHelp.FontChanged+=delegate{fitRestoreHelp();};restoreHelp.VisibleChanged+=delegate{fitRestoreHelp();};
            panel.Controls.Add(restorePlanSummary,0,2);panel.SetColumnSpan(restorePlanSummary,3);
            restoreGrid.Columns.Add(new DataGridViewTextBoxColumn {Name="Account",HeaderText="Source profile",ReadOnly=true});
            restoreGrid.Columns.Add(new DataGridViewTextBoxColumn {Name="Target",HeaderText="Destination folder",ReadOnly=true});
            restoreGrid.Columns.Add(new DataGridViewTextBoxColumn {Name="DestinationAccount",HeaderText="Restore to",ReadOnly=true,FillWeight=120});
            restoreGrid.Columns.Add(new DataGridViewTextBoxColumn {Name="Action",HeaderText="Action",ReadOnly=true});
            restoreGrid.CellFormatting+=delegate(object sender,DataGridViewCellFormattingEventArgs e){if(e.ColumnIndex>=0&&restoreGrid.Columns[e.ColumnIndex].Name=="Action"&&e.Value is string){e.Value=GuidedRestore.ActionLabel((string)e.Value);e.FormattingApplied=true;}};restoreGrid.ReadOnly=true;restoreGrid.MultiSelect=false;restoreGrid.SelectionMode=DataGridViewSelectionMode.FullRowSelect;restoreGrid.AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.AllCellsExceptHeaders;restoreGrid.DefaultCellStyle.WrapMode=DataGridViewTriState.True;restoreGrid.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            restoreGrid.CellValueChanged+=delegate(object sender,DataGridViewCellEventArgs e){if(!loadingRestore&&e.RowIndex>=0&&(e.ColumnIndex==restoreGrid.Columns["DestinationAccount"].Index||e.ColumnIndex==restoreGrid.Columns["Action"].Index))RefreshRestoreSelections();};
            var gridContainer = new Panel { Dock = DockStyle.Fill, Tag = "input" }; gridContainer.Controls.Add(restoreGrid);restoreGrid.Visible=false;gridContainer.Controls.Add(foundBackupsPanel);gridContainer.Controls.Add(restoreEmpty);
            // Backups beside Profile Wizard, found in the background when the window opens: double-click one to open it.
            foundBackups.Columns.Add(new DataGridViewTextBoxColumn {Name="File",HeaderText="Backup file",FillWeight=150});foundBackups.Columns.Add(new DataGridViewTextBoxColumn {Name="Profiles",HeaderText="Profile(s)",FillWeight=150});foundBackups.Columns.Add(new DataGridViewTextBoxColumn {Name="Size",HeaderText="Size",FillWeight=50});foundBackups.Columns.Add(new DataGridViewTextBoxColumn {Name="Saved",HeaderText="Saved",FillWeight=70});
            foundBackups.DefaultCellStyle.WrapMode=DataGridViewTriState.True;foundBackups.AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.AllCellsExceptHeaders;
            foundBackups.CellDoubleClick+=delegate(object sender,DataGridViewCellEventArgs e){if(e.RowIndex>=0)OpenFoundBackup(e.RowIndex);};
            foundBackups.KeyDown+=delegate(object sender,KeyEventArgs e){if(e.KeyCode==Keys.Enter&&foundBackups.CurrentRow!=null){e.SuppressKeyPress=true;OpenFoundBackup(foundBackups.CurrentRow.Index);}};
            foundBackups.SelectionChanged+=delegate{if(!busy&&foundBackups.Focused&&foundBackups.CurrentRow!=null){var item=foundBackups.CurrentRow.Tag as BackupFinder.Found;if(item!=null)restoreFolder.Text=item.Path;}};
            foundBackupsPanel.Controls.Add(foundBackups);foundBackupsPanel.Controls.Add(new Label {Name="FoundBackupsTitle",Text="Backups next to Profile Wizard: double-click one to open it, or use Choose backup.",Dock=DockStyle.Top,AutoSize=true,Padding=new Padding(4,4,4,6)});
            Shown+=delegate{if(preferences.StartupBackups)FindBackups();};
            panel.Controls.Add(gridContainer, 0, 3); panel.SetColumnSpan(gridContainer, 3);
            var actions = new FlowLayoutPanel {Name="RestoreActionBar",Dock=DockStyle.Bottom,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true,Padding=new Padding(18,4,18,4)};
            actions.Controls.Add(Button("Restore user(s)", RestoreGuided));
            var applications=Button("Applications…",delegate{using(var dialog=new ApplicationTransferDialog(externalApplications??(inspectedPackage==null?null:inspectedPackage.Applications),inspectedPackage!=null&&inspectedPackage.Profiles.Count>0?inspectedPackage.Profiles[0].Profile.Path:Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))){dialog.ShowDialog(this);externalApplications=dialog.SelectedSource;}});applications.Name="ApplicationTransfer";actions.Controls.Add(applications);
            Action showChecks=delegate{if(String.IsNullOrWhiteSpace(lastRestoreChecks)){MessageBox.Show(this,"No results in this session. Use Check account links to inspect an existing profile.");return;}ReliabilityTools.Review(this,"Restore checks — user sign-in pending",lastRestoreChecks,false);};
            actions.Controls.Add(ActionMenus.Create("Checks ▾","RestoreChecks",
                ActionMenus.Item("Verify backup",delegate{string path=restoreFolder.Text;Action verify=delegate{PackageArchives.Verify(path,Log,operationProgress);};Work(verify,path,null,null,null,false,Again(verify,path));},()=>!busy&&!String.IsNullOrWhiteSpace(restoreFolder.Text)),
                ActionMenus.Item("View restore checks",showChecks,()=>!busy&&viewRestoreChecks.Enabled),
                ActionMenus.Item("Print next steps",ShowNextSteps,()=>!busy&&lastNextSteps!=null),
                ActionMenus.Item("Check account links",CheckAccountLinks,()=>!busy),
                ActionMenus.Item("Import printers",ImportPrinters,()=>!busy)));
            actions.Controls.Add(ActionMenus.Create("Recovery ▾","RestoreRecovery",
                ActionMenus.Item("Retry failed apps",RetryFailedApps,()=>!busy),
                ActionMenus.Item("Retry permissions",RetryRestorePermissions,()=>!busy),
                ActionMenus.Item("Recover backup folder",OpenRecovery,()=>!busy),
                ActionMenus.Item("Repack verified folder",RepackRecovery,()=>!busy)));
            foreach(Button action in actions.Controls){action.Dock=DockStyle.None;action.AutoSizeMode=AutoSizeMode.GrowAndShrink;action.AutoSize=true;action.MinimumSize=new Size(0,34);action.Padding=new Padding(12,6,12,6);action.Margin=new Padding(0,3,8,3);}contentScroll.Controls.Add(panel);page.Controls.Add(contentScroll);page.Controls.Add(actions); tabs.AddPage("Restore Profile(s)/Files", page);
        }
        void BuildPrinters()
        {
            var page=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(18),ColumnCount=2,RowCount=1};page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));page.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            var add=new RoundedCard {Dock=DockStyle.Fill,Padding=new Padding(22),Margin=new Padding(0,0,12,0)};var left=new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false};left.Controls.Add(new Label {Text="ADD A PRINTER",AutoSize=true,Font=new Font(UiTypography.Family,12,FontStyle.Bold)});left.Controls.Add(new Label {Text="1. Choose a library ZIP or a printer INF.\n2. Select its compatible driver model.\n3. Enter IPv4, queue name and TCP port.\n4. Review and add the printer.",AutoSize=true,Margin=new Padding(0,18,0,12)});var create=Button("Add printer from INF",delegate{InfPrinterWizard.Open(this);});create.Tag="primary";left.Controls.Add(create);left.Controls.Add(new Label {Text="The complete driver package is required. ZIP preparation keeps companion files together. Windows driver security policy remains enforced.",AutoSize=true,Margin=new Padding(0,18,0,0)});add.Controls.Add(left);page.Controls.Add(add,0,0);
            var library=new RoundedCard {Dock=DockStyle.Fill,Padding=new Padding(22)};var right=new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false};right.Controls.Add(new Label {Text="PACKAGES & INSTALLATION RECORDS",AutoSize=true,UseMnemonic=false,Font=new Font(UiTypography.Family,11,FontStyle.Bold)});right.Controls.Add(new Label {Text="Keep vendor tools, named printer lists, installation output, and DHCP details in your portable library. Vendor EXE packages use their own interactive setup.",AutoSize=true,Margin=new Padding(0,18,0,12)});right.Controls.Add(Button("Manage printer ports",delegate{using(var ports=new PrinterPorts())ports.ShowDialog(this);}));right.Controls.Add(Button("Open printer library",delegate{PrinterDriverLibrary.Show(this);}));right.Controls.Add(Button("Printer settings",PortableTools.OpenPrinterSettings));left.AutoScroll=false;right.AutoScroll=false;library.Controls.Add(right);page.Controls.Add(library,1,0);
            // The cards never scroll on their own. The whole page scrolls only when the window is too small for the
            // cards' content, worked out again on every resize so no stale scrollbar is left behind.
            var scroller=new Panel {Name="PrintersPage",Dock=DockStyle.Fill,AutoScroll=true};page.Dock=DockStyle.None;page.Location=Point.Empty;scroller.Controls.Add(page);bool fitting=false;
            Action fit=delegate{
                if(fitting)return;fitting=true;try{
                // Measured again until it settles: resizing the page changes the cards' width, and so the text's wrapping.
                for(int pass=0;pass<4;pass++){
                int needed=0;
                foreach(var flow in new[]{left,right}){
                    int width=Math.Max(140,flow.ClientSize.Width-8),height=flow.Padding.Vertical;
                    foreach(Control child in flow.Controls){var label=child as Label;if(label!=null){label.MaximumSize=new Size(width,0);height+=label.GetPreferredSize(new Size(width,0)).Height+child.Margin.Vertical;}else height+=child.Height+child.Margin.Vertical;}
                    var card=flow.Parent;needed=Math.Max(needed,height+card.Padding.Vertical+card.Margin.Vertical);
                }
                // The page fills the visible area exactly, and grows past it (so the page scrolls) only when the cards need more room.
                int total=needed+page.Padding.Vertical;var bounds=new Rectangle(scroller.AutoScrollPosition.X,scroller.AutoScrollPosition.Y,scroller.ClientSize.Width,Math.Max(scroller.ClientSize.Height,total));if(page.Bounds==bounds)break;page.Bounds=bounds;page.PerformLayout();
                }
                }finally{fitting=false;}
            };
            foreach(var flow in new[]{left,right})flow.SizeChanged+=delegate{fit();};scroller.SizeChanged+=delegate{fit();};scroller.HandleCreated+=delegate{fit();};
            tabs.AddPage("Printer Management",scroller,7);
        }
        void BuildCleanup()
        {
            var host=new TableLayoutPanel {Name="CleanupPage",Dock=DockStyle.Fill,Padding=new Padding(12,4,12,8),ColumnCount=1,RowCount=5};host.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            host.RowStyles.Add(new RowStyle(SizeType.AutoSize));host.RowStyles.Add(new RowStyle(SizeType.AutoSize));host.RowStyles.Add(new RowStyle(SizeType.Absolute,0));host.RowStyles.Add(new RowStyle(SizeType.AutoSize));host.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            var details=new Panel {Name="CleanupExclusions",Dock=DockStyle.Fill,AutoScroll=true,Visible=false,Margin=Padding.Empty};
            var panel = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize=true, Padding = new Padding(8), ColumnCount = 1, RowCount = 2 };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));panel.RowStyles.Add(new RowStyle(SizeType.Absolute,44));panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var ruleRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty }; ruleRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); ruleRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180)); ruleRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            ruleRow.Controls.Add(new Label { Text = "Custom exclusions", AutoSize = true, Padding = new Padding(0, 8, 0, 0) }, 0, 0); ruleRow.Controls.Add(Input(customExclusions), 1, 0); panel.Controls.Add(ruleRow, 0, 0);
            var hint=new Label { Text = "Separate name/folder patterns with semicolons. Example: helpdesk*; teacher?\n* matches any characters; ? matches one. Protected profiles cannot be selected.", AutoSize = true, Font = new Font(UiTypography.Family, 10), Tag = "secondary" };panel.Controls.Add(hint,0,1);panel.SizeChanged+=delegate{hint.MaximumSize=new Size(Math.Max(D(100),panel.ClientSize.Width-panel.Padding.Horizontal),0);};
            details.Controls.Add(panel);host.Controls.Add(details,0,2);
            var filters=new FlowLayoutPanel {Dock=DockStyle.Fill,AutoSize=true,WrapContents=true};
            var toggle=Button("Exclusions…",delegate{details.Visible=!details.Visible;host.RowStyles[2].Height=details.Visible?Math.Min(D(140),host.ClientSize.Height/3):0;});toggle.Name="CleanupExclusionsToggle";
            filters.Controls.Add(protectStaff);filters.Controls.Add(toggle);host.Controls.Add(filters,0,1);
            host.SizeChanged+=delegate{if(details.Visible)host.RowStyles[2].Height=Math.Min(D(140),host.ClientSize.Height/3);};
            host.Controls.Add(cleanupCount,0,3);
            var card = new RoundedCard { Dock = DockStyle.Fill, Padding = new Padding(8),Margin=Padding.Empty }; card.Controls.Add(cleanupProfiles);host.Controls.Add(card,0,4);
            var actions = new FlowLayoutPanel { Name="CleanupActions", Dock = DockStyle.Fill, AutoSize=true, WrapContents=true };
            actions.Controls.Add(Button("Refresh / preview", RefreshCleanup));
            actions.Controls.Add(Button("Select eligible", delegate { for (int i = 0; i < cleanupProfiles.Items.Count; i++) cleanupProfiles.SetItemChecked(i, true); }));
            actions.Controls.Add(Button("Delete selected", DeleteSelectedProfiles));
            actions.Controls.Add(Button("Fix broken profile…", FixBrokenProfile));host.Controls.Add(actions,0,0);
            protectStaff.CheckedChanged += delegate { FilterCleanup(); }; customExclusions.TextChanged += delegate { FilterCleanup(); };
            tabs.AddPage("Remove Profiles", host); FilterCleanup();
        }
        void FilterCleanup()
        {
            cleanupProfiles.Items.Clear();
            int eligible = 0, protectedCount = 0;
            var brokenSids = new HashSet<string>(cleanupProblems.Where(x => x.Sid != null).Select(x => x.Sid), StringComparer.OrdinalIgnoreCase);
            foreach (var problem in cleanupProblems) cleanupProfiles.Items.Add(new RemovalRow { Problem = problem }, false);
            foreach (var profile in cleanupInventory.Where(p => !p.Special && !brokenSids.Contains(p.Sid)))
            {
                string protection = profile.Loaded ? "SIGNED IN / LOADED — protected" : Migration.ExcludedProfile(profile, CleanupRules) ? "NAME EXCLUSION — protected" : null;
                if (protection == null) eligible++; else protectedCount++;
                cleanupProfiles.Items.Add(new RemovalRow { Profile = profile, Protection = protection }, false);
            }
            int broken = cleanupProblems.Count(x => !x.CanDelete), leftovers = cleanupProblems.Count(x => x.CanDelete);
            cleanupCount.Text = eligible + " eligible · " + protectedCount + " protected/active" + (broken > 0 ? " · " + broken + " BROKEN (shown first)" : "") + (leftovers > 0 ? " · " + leftovers + " leftover folder(s)" : "") + " · AD accounts are retained";
        }
        static string GlarySettingsPath { get { return Path.Combine(Path.GetDirectoryName(PalettePath), "glary-path.txt"); } }
        void BuildEntraSetup() { tabs.AddPage("Entra Migration", new EntraSetup(action => Work(action, null), Log), 6); }
        void BuildDomainTools()
        {
            tabs.AddPage("Name / Domain",domainPage=new DomainTools(preferences,action=>{if(busy)return;domainOperation=true;Work(delegate{operationProgress.Stage("Computer administration operation");action();},null);},Log,delegate{WorkspaceSettings.Show(this,preferences,SaveSettings,ApplyPalette,null,3);}),8);
        }
        static string WizTreeSettingsPath { get { return Path.Combine(Path.GetDirectoryName(PalettePath), "wiztree-path.txt"); } }
        static string RevoSettingsPath { get { return Path.Combine(Path.GetDirectoryName(PalettePath), "revo-path.txt"); } }
        // Set location… opens in the tool's own folder (Tools\<name>) when it exists.
        static string StartFolder(string tool){string folder=PortableTools.ToolFolder(AppDomain.CurrentDomain.BaseDirectory,tool);return Directory.Exists(folder)?folder:AppDomain.CurrentDomain.BaseDirectory;}
        bool LocateRevo()
        {
            using(var dialog=new OpenFileDialog {Title="Locate Revo Uninstaller Portable executable",Filter="Revo Uninstaller|RevoUPort.exe;RevoUn.exe|Executable (*.exe)|*.exe",InitialDirectory=StartFolder("Revo"),CheckFileExists=true})
            {
                if(dialog.ShowDialog(this)!=DialogResult.OK)return false;revoPath.Text=dialog.FileName;
                try {Directory.CreateDirectory(Path.GetDirectoryName(RevoSettingsPath));File.WriteAllText(RevoSettingsPath,PortableTools.RememberPath(AppDomain.CurrentDomain.BaseDirectory,dialog.FileName));}catch(Exception ex){MessageBox.Show("Tool selected, but path could not be saved: "+ex.Message);}return true;
            }
        }
        bool LocateWizTree()
        {
            using(var dialog=new OpenFileDialog {Title="Locate WizTree Portable executable",Filter="WizTree executable|WizTree*.exe|Executable (*.exe)|*.exe",InitialDirectory=StartFolder("WizTree"),CheckFileExists=true})
            {
                if(dialog.ShowDialog(this)!=DialogResult.OK)return false;wiztreePath.Text=dialog.FileName;
                try {Directory.CreateDirectory(Path.GetDirectoryName(WizTreeSettingsPath));File.WriteAllText(WizTreeSettingsPath,PortableTools.RememberPath(AppDomain.CurrentDomain.BaseDirectory,dialog.FileName));}catch(Exception ex){MessageBox.Show("Tool selected, but path could not be saved: "+ex.Message);}return true;
            }
        }
        bool LocateGlary()
        {
            using (var dialog = new OpenFileDialog { Title = "Locate Glary Utilities Portable launcher", Filter = "Executable (*.exe)|*.exe", InitialDirectory = StartFolder("Glary"), CheckFileExists = true })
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
                var all = Migration.Profiles(Log);
                List<ProfileProblem> problems; try { problems = ProfileHealth.Scan(Log); } catch (Exception ex) { problems = new List<ProfileProblem>(); Log("NOTE: broken-profile check could not run: " + ex.Message); }
                foreach (var problem in problems) Log("PROFILE CHECK: " + problem.Kind + ": " + (problem.Account ?? problem.Path) + ". " + problem.Detail);
                BeginInvoke((Action)delegate { cleanupInventory = all; cleanupProblems = problems; FilterCleanup(); });
                Log("Profile deletion preview refreshed. Active and excluded accounts remain visible with protection labels; only eligible profiles can be selected.");
            }, null);
        }
        void FixBrokenProfile()
        {
            var row = cleanupProfiles.SelectedItem as RemovalRow; var problem = row == null ? null : row.Problem;
            if (problem == null || problem.Sid == null) { MessageBox.Show(this, "Click a row marked BROKEN first (refresh the list if there are none).", "Fix broken profile"); return; }
            bool reset;
            using (var choose = GuidedRestore.Window(this, "Fix " + (problem.Account ?? problem.Sid), 600, 400))
            {
                var layout = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(D(20)), AutoScroll = true };
                Func<string, Label> note = value => new Label { Text = value, AutoSize = true, MaximumSize = new Size(D(540), 0), Margin = new Padding(0, D(4), 0, D(8)) };
                layout.Controls.Add(new Label { Text = problem.Kind, AutoSize = true, Font = new Font(UiTypography.Family, 12, FontStyle.Bold) });
                layout.Controls.Add(note(problem.Detail));
                var repair = new DarkButton { Text = "Repair sign-in", Width = D(220), Height = D(32), Tag = "primary", Enabled = problem.CanRepair, DialogResult = DialogResult.Yes };
                layout.Controls.Add(repair); layout.Controls.Add(note(problem.CanRepair ? "Try this first. Puts the account's own profile back and fixes its settings file. Nothing is moved." : "Doesn't apply to this problem."));
                var fresh = new DarkButton { Text = "Start a new profile", Width = D(220), Height = D(32), DialogResult = DialogResult.No };
                layout.Controls.Add(fresh); layout.Controls.Add(note("Moves the folder aside (nothing is deleted) so the next sign-in makes a fresh profile. Then restore a backup into it."));
                choose.Controls.Add(layout); DarkTheme.Apply(layout); var picked = choose.ShowDialog(this);
                if (picked != DialogResult.Yes && picked != DialogResult.No) return; reset = picked == DialogResult.No;
            }
            string who = problem.Account ?? problem.Sid;
            string text = reset
                ? "Start a new profile for " + who + "?\n\nWhat happens:\n•  Its folder " + problem.Path + " is moved to " + problem.Path + ".broken-<date>. Nothing is deleted.\n•  Its Windows profile entries are removed.\n•  At its next sign-in, Windows makes a fresh profile.\n\nAfterwards: restore a backup into this account, or copy files back from the moved folder.\n\nThe account must be signed out."
                : "Repair sign-in for " + who + "?\n\nWhat happens:\n•  The temporary (TEMP) profile entry is removed.\n•  The account's own profile entry gets its name back.\n•  Its NTUSER.DAT (settings file) is given back to the account.\n\nThen sign in as this account. If it still gets a TEMP profile, use Start a new profile.\n\nThe account must be signed out.";
            if (MessageBox.Show(this, text, reset ? "Start a new profile" : "Repair sign-in", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            Work(delegate
            {
                using (var list = Registry.LocalMachine.OpenSubKey(ProfileHealth.ListPath, true)) { if (reset) ProfileHealth.Reset(list, problem.Sid, problem.Path, Log); else ProfileHealth.Repair(list, problem.Sid, Log); }
                BeginInvoke((Action)RefreshCleanup);
            }, null);
        }
        void DeleteSelectedProfiles()
        {
            var leftovers = cleanupProfiles.CheckedItems.Cast<RemovalRow>().Where(row => row.Problem != null && row.Problem.CanDelete).Select(row => row.Problem.Path).ToList();
            var selected = cleanupProfiles.CheckedItems.Cast<RemovalRow>().Where(row => row.Problem == null).Select(row => row.Profile).ToList();
            if (selected.Count == 0 && leftovers.Count == 0) { MessageBox.Show("Tick at least one profile or leftover folder."); return; }
            if (selected.Count == 0)
            {
                if (MessageBox.Show(this, "Delete these leftover folders? No Windows account uses them.\n\n" + String.Join("\n", leftovers.Take(15)) + (leftovers.Count > 15 ? "\n…and " + (leftovers.Count - 15) + " more" : "") + "\n\nThis cannot be undone.", "Delete leftover folders", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                Work(delegate { foreach (string folder in leftovers) { try { ProfileHealth.DeleteLeftover(folder, Log); } catch (Exception ex) { Log("WARNING: PROFILE FIX: " + folder + " could not be deleted: " + ex.Message); } } BeginInvoke((Action)RefreshCleanup); }, null);
                return;
            }
            if (leftovers.Count > 0) { MessageBox.Show(this, "Delete the ticked profiles and the ticked leftover folders separately: untick one kind first.", "Delete selected"); return; }
            if (selected.Any(p => p.Special || p.Loaded || Migration.ExcludedProfile(p, CleanupRules))) { MessageBox.Show("Active and Windows system profiles cannot be deleted."); return; }
            string summary = String.Join(Environment.NewLine, selected.Select(p => p.DisplayName() + "  —  " + p.Path).Take(12));
            if (selected.Count > 12) summary += Environment.NewLine + "…and " + (selected.Count - 12) + " more";
            bool allowUnresolved=selected.Any(p=>p.Account==p.Sid);
            if(allowUnresolved)summary+="\n\nSome account names could not be resolved. Confirm the SID and folder carefully. Account-name protection rules cannot be fully checked for those profiles; matching SID/folder rules and active/system protections still apply.";
            if (MessageBox.Show("This permanently removes the selected local Windows profile data. It does not delete AD accounts.\n\n" + summary + "\n\nContinue?", "Delete local profiles", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            string exclusions = CleanupRules;
            Work(delegate { Migration.DeleteLocalProfiles(selected, Log, operationProgress, exclusions,allowUnresolved); BeginInvoke((Action)delegate { cleanupInventory.RemoveAll(p => selected.Any(d => d.Sid == p.Sid)); FilterCleanup(); }); }, null);
        }
        void RefreshProfiles()
        {
            // Profile sizes are measured once the list is loaded (the worker's completion runs it) only when Settings >
            // Start-up allows it; otherwise only with the Sizes button. Reading every file in every profile is left off by default.
            sizeRefreshPending=preferences.StartupSizes;
            Work(delegate
            {
                operationProgress.Stage("Finding local user profiles");var actualUsers = Migration.Profiles(Log).Where(p => p != null && !p.Special).ToList();
                BeginInvoke((Action)delegate { profileInventory.Clear();profileInventory.AddRange(actualUsers);FilterProfiles(); });
                Log("Found " + actualUsers.Count + " user profiles. Windows service and system profiles are hidden. Active users can be backed up using VSS.");
            }, null);
        }
        void MeasureProfileSizes()
        {
            if(closeRequested)return;
            if(tourActive||startupTourPending){sizeRefreshPending=true;return;}
            if(sizesRunning || busy || profileInventory.Count==0)return;
            sizesRunning=true;var tracker=new ProgressTracker();sizeProgress=tracker;var users=profileInventory.ToList();cancel.Enabled=true;cancel.Text="Cancel";statusTimer.Start();
            var worker=new BackgroundWorker();
            worker.DoWork+=delegate {
                foreach(var user in users) {
                    tracker.Stage("Measuring "+user.DisplayName());long size=0;
                    try {foreach(var file in Migration.CaptureFiles(user.Path,null,delegate(string ignored){},tracker)){tracker.CheckCancellation();size=checked(size+new FileInfo(Migration.Fs(file)).Length);} }
                    catch(OperationCanceledException){throw;}
                    catch(Exception ex){if(!tracker.CancellationRequested && !busy)Log("WARNING: Size unavailable for "+user.DisplayName()+": "+ex.Message);continue;}
                    tracker.CheckCancellation();long result=size;BeginInvoke((Action)delegate {user.SizeBytes=result;profiles.Invalidate();});
                }
            };
            worker.RunWorkerCompleted+=delegate(object sender,RunWorkerCompletedEventArgs e) {
                sizesRunning=false;sizeProgress=null;worker.Dispose();if(closeRequested){TryFinishClose();return;}
                if(!busy){statusTimer.Stop();cancel.Enabled=false;cancel.Text="Cancel";state.Text=e.Error is OperationCanceledException?"Size measurement cancelled — measured sizes retained.":e.Error==null?"Profile sizes updated — use Sizes to refresh.":"Size measurement failed: "+e.Error.Message;}
            };
            worker.RunWorkerAsync();
        }
        void FilterProfiles()
        {
            var selected=new HashSet<string>(profiles.CheckedItems.Cast<Profile>().Select(p=>p.Sid));profiles.Items.Clear();
            foreach(var p in profileInventory.Where(p=>selected.Contains(p.Sid)||(p.DisplayName()+" "+p.Account+" "+p.Path).IndexOf(profileSearch.Text,StringComparison.OrdinalIgnoreCase)>=0)) {int i=profiles.Items.Add(p);if(selected.Contains(p.Sid))profiles.SetItemChecked(i,true);}
            UpdateArchiveName(profiles.CheckedItems.Cast<Profile>().ToList());
        }
        void CaptureSelected()
        {
            var selected = profiles.CheckedItems.Cast<Profile>().ToList(); string local = backup.Text.Trim(), remote = share.Text.Trim(); bool include = printers.Checked, compress = compression.Checked;
            if (selected.Count == 0 || local.Length == 0) { MessageBox.Show("Select profiles and a destination folder first. The archive name is generated automatically."); return; }
            string password=null;if(encryptBackup.Checked){password=PasswordPrompt.Show(this,true);if(password==null)return;}
            RegenerableData.Enabled=skipRegenerable.Checked;GameLaunchers.SkipProfileGames=skipGames.Checked;GameLaunchers.Refresh();MachineItems.Enabled=includeMachine.Checked;compress=compression.Checked; BackupStorage.Compression=compressionMode.SelectedIndex==2?System.IO.Compression.CompressionLevel.Optimal:System.IO.Compression.CompressionLevel.Fastest;
            Dictionary<string, List<string>> folderSelection = null;
            if (foldersOnly.Checked)
            {
                try { using (var dialog = new FolderSelection(selected,presetFolders)) { if (dialog.ShowDialog(this) != DialogResult.OK) return; folderSelection = dialog.Selection;presetFolders=folderSelection.Values.First().ToList(); } }
                catch (Exception ex) { MessageBox.Show("Could not list profile folders: " + ex.Message); return; }
            }
            string exclusions=transferExclusions.Text;string completedBackup=null;
            Action capture=delegate
            {
                string result = PackageArchives.Capture(selected, local, remote, include, compress, Log, operationProgress, folderSelection, password,exclusions);
                completedBackup=result;BeginInvoke((Action)delegate { restoreFolder.Text = result; });
            };
            // Retry runs the same backup again; it first deletes the failed attempt's unfinished archive so its space is free.
            Action<string> start=null;
            start=delegate(string unfinished){Work(delegate{PackageArchives.DeleteUnfinished(unfinished,Log);capture();},local,"Backup ready",delegate{return "Saved backup: "+completedBackup+(String.IsNullOrWhiteSpace(remote)?"":"\nNetwork delivery finished: "+remote);},null,false,delegate{start(PackageArchives.LastUnfinished);},"The unfinished backup file from this attempt is deleted first, so its space is free again.");};
            start(null);
        }
        void ApplyPreset(TransferPreset p)
        {
            activePresetName=p.Name;foldersOnly.Checked=p.FoldersOnly;printers.Checked=p.Printers;compression.Checked=p.Compress;compressionMode.SelectedIndex=p.Speed;encryptBackup.Checked=p.Encrypt;presetFolders=p.Folders;transferExclusions.Text=p.Exclusions??"";if(speedButton!=null)speedButton.Text="Speed: "+compressionMode.SelectedItem;Log("Transfer preset applied: "+p.Name+". Passwords and account selections are never loaded from presets.");
        }
        TransferPreset CurrentPreset()
        {
            return new TransferPreset {Name=activePresetName,FoldersOnly=foldersOnly.Checked,Printers=printers.Checked,Compress=compression.Checked,Speed=compressionMode.SelectedIndex,Encrypt=encryptBackup.Checked,Exclusions=transferExclusions.Text,Folders=presetFolders};
        }
        void ShowTransferPresets()
        {
            var p=TechnicianPresets.Manage(this,CurrentPreset());if(p!=null)ApplyPreset(p);
        }        void SaveTransferPreset()
        {
            using(var file=new SaveFileDialog {Filter="Transfer preset (*.json)|*.json",DefaultExt="json",FileName="transfer-preset.json",InitialDirectory=AppDomain.CurrentDomain.BaseDirectory})if(file.ShowDialog(this)==DialogResult.OK)try{ReliabilityTools.SavePreset(file.FileName,new TransferPreset {Name=Path.GetFileNameWithoutExtension(file.FileName),FoldersOnly=foldersOnly.Checked,Printers=printers.Checked,Compress=compression.Checked,Speed=compressionMode.SelectedIndex,Encrypt=encryptBackup.Checked,Exclusions=transferExclusions.Text,Folders=presetFolders});}catch(Exception ex){MessageBox.Show(ex.Message,"Could not save preset");}
        }
        void LoadTransferPreset()
        {
            using(var file=new OpenFileDialog {Filter="Transfer preset (*.json)|*.json",InitialDirectory=AppDomain.CurrentDomain.BaseDirectory})if(file.ShowDialog(this)==DialogResult.OK)try{ApplyPreset(ReliabilityTools.LoadPreset(file.FileName));}catch(Exception ex){MessageBox.Show(ex.Message,"Could not load preset");}
        }
        static bool ChooseBackup(TextBox target)
        {
            string current = target.Text.Trim(); string initial = File.Exists(current) ? Path.GetDirectoryName(current) : Directory.Exists(current) ? current : AppDomain.CurrentDomain.BaseDirectory;
            using (var dialog = new OpenFileDialog { Title = "Select a Profile Wizard backup", Filter = "Profile backups (*.zip;*.pwbackup;*.pwzst)|*.zip;*.pwbackup;*.pwzst|Package manifest (manifest.json)|manifest.json", CheckFileExists = true, InitialDirectory = initial })
            {
                if (dialog.ShowDialog(Form.ActiveForm) != DialogResult.OK) return false;
                target.Text = Path.GetFileName(dialog.FileName).Equals("manifest.json", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(dialog.FileName) : dialog.FileName;
                return true;
            }
        }
        void ChoosePackageFolder()
        {
            using (var dialog = new FolderBrowserDialog { Description = "Choose a Profile Wizard backup folder", ShowNewFolderButton = false, SelectedPath = Directory.Exists(restoreFolder.Text) ? restoreFolder.Text : AppDomain.CurrentDomain.BaseDirectory })
                if (dialog.ShowDialog(this) == DialogResult.OK) { restoreFolder.Text = dialog.SelectedPath; Inspect(); }
        }
        void WithBackup(string input, Action<string> action, bool updateArchive = false)
        {
            if(updateArchive && (PackageSecurity.IsEncrypted(input)||NativeCodec.Kind(input)!=null))throw new IOException("To preserve encryption, printer recovery of encrypted archives is not supported yet. Keep the original archive."); using (var package = restoreSelection!=null&&String.Equals(restoreSelection.Path,Path.GetFullPath(input),StringComparison.OrdinalIgnoreCase)?restoreSelection.Open(Log,operationProgress):PackageArchives.Open(input, Log, operationProgress))
            {
                currentBackupLease=package;try{action(package.Root);}catch(OperationCanceledException){throw;}catch(Exception error){NoteRestoreFailure(error);throw;}finally{currentBackupLease=null;}if(operationProgress.Snapshot().PhaseTotal>0){operationProgress.Phase(5);operationProgress.Stage("Cleaning temporary restore work");}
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
            Action send=delegate { PackageArchives.Send(local, remote, Log, operationProgress); };
            Work(send, local,null,null,null,false,Again(send,local));
        }
        internal void NoteRestoreFailure(Exception error)
        {
            DateTimeOffset failed=DateTimeOffset.Now;operationFailureAt=failed;
            Log("RESTORE FAILURE DETECTED: "+OperationAlerts.Timestamp(failed)+". "+error.Message);
            if(operationProgress!=null)operationProgress.Stage("Cleaning temporary work after restore failure");
            Post(delegate{SetFailureOutcome(error.Message+"\nTemporary cleanup is still running; wait for it before exiting or retrying.",failed);});
        }
        void Inspect(Action opened=null)
        {
            string path = restoreFolder.Text.Trim();inspectedPackage=null;externalApplications=null;restoreGrid.Rows.Clear();
            Work(delegate
            {
                if(restoreSelection!=null){restoreSelection.Dispose();restoreSelection=null;}
                operationProgress.Stage("Loading backup contents");var selection=new PackageArchives.Selection(path);Package package;try{package=selection.Read(Log,operationProgress);restoreSelection=selection;}catch{selection.Dispose();throw;} var targets = Migration.Profiles(Log);
                BeginInvoke((Action)delegate
                {
                    LoadRestoreAccounts(package,targets,path);
                });
                Log("Package from " + package.Computer + "; " + package.Profiles.Count + " profiles; state " + (package.Complete ? "COMPLETE" : "INCOMPLETE") + "; printers: " + (package.Printers != null));
                long originalBytes = package.Profiles.Sum(p => p.Files.Sum(e => e.Length));
                long storedBytes = package.Profiles.Sum(p => p.Files.Sum(e => e.Compressed ? e.StoredLength : e.Length));
                Log("Profile data: " + (originalBytes / 1048576.0).ToString("N1") + " MiB original; " + (storedBytes / 1048576.0).ToString("N1") + " MiB stored" + (originalBytes > 0 ? " (" + (100.0 * (1 - (double)storedBytes / originalBytes)).ToString("N1") + "% smaller)." : "."));
                foreach (string issue in package.Issues ?? new List<string>()) Log("Capture issue: " + issue);
                foreach (string warning in package.Warnings ?? new List<string>()) Log("WARNING: " + warning);
                if (Migration.PrinterOnlyFailure(package)) Log("Profile data can be verified and recovered without recapture: use Recover backup folder to repair the printer capture on the original source PC.");
                foreach (string excluded in package.Exclusions ?? new List<string>()) Log(excluded);
            }, path,"Backup contents loaded",delegate{return "Review profiles and destination accounts. Payload integrity is checked when restoring.";},opened,true,delegate{Inspect(opened);});
        }
        internal void LoadRestoreAccounts(Package package,List<Profile> targets,string path)
        {
            loadingRestore=true;
            try {
                inspectedPackage=package;restoreTargets=targets;RestoreAccounts.Remember(package.Profiles==null?null:package.Profiles.Where(r=>r!=null).Select(r=>r.Profile));restoreGrid.Rows.Clear();restoreGrid.Tag=Path.GetFullPath(path);restoreGrid.Visible=package.Profiles.Count>0;restoreEmpty.Visible=package.Profiles.Count==0;foundBackupsPanel.Visible=false;restoreEmpty.Text=package.Profiles.Count==0?"No user profiles are present in this backup.":"Contents loaded · "+package.Profiles.Count+" user profile(s). Integrity is checked when restoring.";
                foreach(var record in package.Profiles){var target=targets.FirstOrDefault(p=>(p.Sid==record.Profile.Sid||p.Account.Equals(RestoreAccounts.DefaultAccount(record.Profile,package.Computer),StringComparison.OrdinalIgnoreCase))&&!p.Special&&!p.Loaded);int i=restoreGrid.Rows.Add(record.Profile.Account+"\n"+record.Files.Count.ToString("N0")+" files · "+(record.Files.Sum(f=>f.Length)/1073741824.0).ToString("N2")+" GiB","Choose a signed-out destination account",null,"Skip");var row=restoreGrid.Rows[i];row.Tag=record.Profile.Sid;if(target!=null)row.Cells["DestinationAccount"].Value=target.Account;}
            } finally {loadingRestore=false;}
            RefreshRestoreSelections();
        }
        internal void RefreshRestoreSelections()
        {
            if(loadingRestore)return;loadingRestore=true;
            try{
                string previous=Convert.ToString(signInAccount.SelectedItem);signInAccount.Items.Clear();signInTargets.Clear();
                foreach(DataGridViewRow row in restoreGrid.Rows){var target=restoreTargets.FirstOrDefault(p=>p.Account==Convert.ToString(row.Cells["DestinationAccount"].Value)&&!p.Loaded&&!p.Special);row.Cells["Target"].Value=target==null?"Choose a signed-out destination account":target.Path;
                    var action=row.Cells["Action"];var options=inspectedPackage!=null&&(inspectedPackage.FoldersOnly||target==null||target.Sid!=Convert.ToString(row.Tag))?new[]{"Skip","Merge"}:new[]{"Skip","Merge","Replace"};string old=Convert.ToString(action.Value);action.Value="Skip";action.Tag=options;if(options.Contains(old))action.Value=old;
                    if(target!=null&&Convert.ToString(row.Cells["Action"].Value)!="Skip"&&!signInTargets.ContainsKey(target.Account)){signInTargets[target.Account]=Convert.ToString(row.Tag);signInAccount.Items.Add(target.Account);}
                }

                if(signInAccount.Items.Count>0)signInAccount.SelectedItem=signInAccount.Items.Contains(previous)?previous:signInAccount.Items[0];
                restorePlanSummary.Text=restoreGrid.Rows.Count+" profile(s) in backup · Contents loaded; Restore user(s) resumes the assistant.";
            }finally{loadingRestore=false;}
        }
        bool ChooseRestoreBackup()
        {
            bool chosen=false;
            using(var dialog=new Form {Text="Open a backup",Size=new Size(D(640),D(220)),Font=Font,AutoScaleMode=AutoScaleMode.None,StartPosition=FormStartPosition.CenterParent,BackColor=DarkTheme.Background,ForeColor=DarkTheme.Text,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false}){
                var content=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(D(18)),ColumnCount=2,RowCount=2};content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));content.RowStyles.Add(new RowStyle(SizeType.Absolute,D(82)));content.RowStyles.Add(new RowStyle(SizeType.Absolute,D(40)));
                var help=new Label {Text="Choose a Zstd, ZIP or password-protected backup, or a folder containing manifest.json. The restore assistant opens after its contents load.",Dock=DockStyle.Fill};content.Controls.Add(help,0,0);content.SetColumnSpan(help,2);
                var file=new DarkButton {Text="Choose backup file…",Width=D(240),Height=D(32),Anchor=AnchorStyles.Left};var folder=new DarkButton {Text="Choose backup folder…",Width=D(240),Height=D(32),Anchor=AnchorStyles.Left};file.Click+=delegate{if(ChooseBackup(restoreFolder)){chosen=true;dialog.Close();}};folder.Click+=delegate{using(var browser=new FolderBrowserDialog {Description="Choose the backup folder containing manifest.json",SelectedPath=AppDomain.CurrentDomain.BaseDirectory,ShowNewFolderButton=false})if(browser.ShowDialog(dialog)==DialogResult.OK){if(!File.Exists(Path.Combine(browser.SelectedPath,"manifest.json"))){MessageBox.Show(dialog,"That folder does not contain a Profile Wizard manifest.json.");return;}restoreFolder.Text=browser.SelectedPath;chosen=true;dialog.Close();}};content.Controls.Add(file,0,1);content.Controls.Add(folder,1,1);dialog.Controls.Add(content);DarkTheme.Apply(content);dialog.ShowDialog(this);
            }return chosen;
        }
        internal void EditRestoreProfile(DataGridViewRow row,Action<Form> preview=null)
        {
            if(row==null||inspectedPackage==null){MessageBox.Show(this,"Open a backup and select a source profile first.");return;}
            var source=inspectedPackage.Profiles.First(p=>p.Profile.Sid==Convert.ToString(row.Tag)).Profile;
            using(var dialog=new Form {Text="Configure restore — "+source.Account,Size=new Size(D(900),D(700)),MinimumSize=new Size(D(720),D(560)),AutoScaleMode=AutoScaleMode.None,StartPosition=FormStartPosition.CenterParent,Font=Font,BackColor=DarkTheme.Background,ForeColor=DarkTheme.Text}){
                var area=Screen.FromControl(this).WorkingArea;dialog.MinimumSize=new Size(Math.Min(dialog.MinimumSize.Width,area.Width-24),Math.Min(dialog.MinimumSize.Height,area.Height-24));dialog.Size=new Size(Math.Min(dialog.Width,area.Width-24),Math.Min(dialog.Height,area.Height-24));
                var layout=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(D(18)),ColumnCount=1,RowCount=6};layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,D(62)));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,D(36)));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,D(156)));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,D(48)));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,D(52)));
                layout.Controls.Add(new Label {Text="SOURCE PROFILE\n"+source.Account+"   ·   "+source.Path,Dock=DockStyle.Fill},0,0);
                var search=new TextBox {Dock=DockStyle.Fill,AccessibleName="Find destination account"};var searchRow=new Panel {Dock=DockStyle.Fill};searchRow.Controls.Add(search);searchRow.Controls.Add(new Label {Text="Find account",Dock=DockStyle.Left,Width=D(110)});layout.Controls.Add(searchRow,0,1);
                var accounts=new ListBox {Name="RestoreDestinationList",Dock=DockStyle.Fill,IntegralHeight=false,HorizontalScrollbar=true};layout.Controls.Add(accounts,0,2);
                var policy=new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true};var merge=new RadioButton {Text="Merge files — keep newer destination files and its registry",AutoSize=true,Name="MergePolicy"};var replace=new RadioButton {Text="Replace profile — retain the original profile as a recovery copy",AutoSize=true,Name="ReplacePolicy"};var skip=new RadioButton {Text="Skip this profile",AutoSize=true,Name="SkipPolicy"};var detail=new Label {AutoSize=true,MaximumSize=new Size(D(820),0)};policy.Controls.Add(merge);policy.Controls.Add(replace);policy.Controls.Add(skip);policy.Controls.Add(detail);layout.Controls.Add(policy,0,3);
                var suggest=new DarkCheckBox {Name="SuggestDestination",Text="Preselect this destination at next sign-in (password still required)",Dock=DockStyle.Fill};layout.Controls.Add(suggest,0,4);
                var footer=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2};footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));var cancelEdit=new DarkButton {Text="Cancel",Dock=DockStyle.Fill,DialogResult=DialogResult.Cancel};var apply=new DarkButton {Name="ApplyRestoreOptions",Text="Apply restore options",Dock=DockStyle.Fill,Tag="primary"};footer.Controls.Add(cancelEdit,0,0);footer.Controls.Add(apply,1,0);layout.Controls.Add(footer,0,5);dialog.Controls.Add(layout);dialog.CancelButton=cancelEdit;
                string old=Convert.ToString(row.Cells["DestinationAccount"].Value),oldAction=Convert.ToString(row.Cells["Action"].Value);bool initial=true;
                Action update=delegate{var target=accounts.SelectedItem as Profile;bool same=target!=null&&target.Sid==source.Sid&&String.Equals(target.Path,source.Path,StringComparison.OrdinalIgnoreCase)&&!inspectedPackage.FoldersOnly;replace.Enabled=same;replace.Visible=same;if(!same&&replace.Checked)merge.Checked=true;apply.Enabled=skip.Checked||target!=null;suggest.Enabled=target!=null&&!skip.Checked;detail.Text=target==null?"Choose an existing destination account. It must be signed out. Sign in once and sign out if its profile is missing.":"Destination: "+target.Path+(target.Sid!=source.Sid?"\nDifferent account: files-only Merge; registry hives and credentials stay with the destination.":"");if(initial){suggest.Checked=suggestSignIn.Checked&&(target==null||signInAccount.SelectedItem==null||Convert.ToString(signInAccount.SelectedItem)==target.Account);} };
                Action filter=delegate{var selected=accounts.SelectedItem as Profile;accounts.Items.Clear();foreach(var target in restoreTargets.Where(p=>!p.Special&&!p.Loaded&&(p.Account+" "+p.Path).IndexOf(search.Text,StringComparison.OrdinalIgnoreCase)>=0))accounts.Items.Add(target);accounts.SelectedItem=accounts.Items.Cast<Profile>().FirstOrDefault(p=>selected!=null?p.Sid==selected.Sid:p.Account==old);update();};
                merge.Checked=oldAction!="Replace";replace.Checked=oldAction=="Replace";skip.Checked=oldAction=="Skip"&&!String.IsNullOrWhiteSpace(old);accounts.SelectedIndexChanged+=delegate{update();};search.TextChanged+=delegate{filter();};skip.CheckedChanged+=delegate{update();};merge.CheckedChanged+=delegate{update();};replace.CheckedChanged+=delegate{update();};filter();initial=false;
                apply.Click+=delegate{var target=accounts.SelectedItem as Profile;string action=skip.Checked?"Skip":replace.Checked?"Replace":"Merge";if(action!="Skip"&&target==null)return;loadingRestore=true;row.Cells["DestinationAccount"].Value=target==null?null:target.Account;row.Cells["Action"].Value=action;loadingRestore=false;RefreshRestoreSelections();if(suggest.Checked&&target!=null&&action!="Skip"){suggestSignIn.Checked=true;signInAccount.SelectedItem=target.Account;}else if(target!=null&&Convert.ToString(signInAccount.SelectedItem)==target.Account)suggestSignIn.Checked=false;RefreshRestoreSelections();dialog.DialogResult=DialogResult.OK;};DarkTheme.Apply(layout);search.BorderStyle=BorderStyle.FixedSingle;search.BackColor=accounts.BackColor=Color.FromArgb(42,48,58);search.ForeColor=accounts.ForeColor=Color.White;if(preview!=null)preview(dialog);else dialog.ShowDialog(this);
            }
        }
        void CheckAccountLinks()
        {
            List<Profile> available=null;
            Work(delegate{available=Migration.Profiles(Log).Where(p=>!p.Special).ToList();},null,null,null,delegate{
                var selected=RestoreAssociation.ChooseProfiles(this,available);if(selected==null||selected.Count==0)return;
                var checks=new List<AssociationResult>();
                Work(delegate{operationProgress.Stage("Checking existing account/profile registration");foreach(var profile in selected){operationProgress.CheckCancellation();var check=RestoreAssociation.Check(profile.Account,profile.Sid,profile.Path);checks.Add(check);Log((check.Passed?"ASSOCIATION CHECK: ":"WARNING: ASSOCIATION CHECK: ")+check.Text);}lastRestoreChecks="Existing-profile check: expected folders come from Windows inventory, not a previous restore record.\n\n"+String.Join(Environment.NewLine+Environment.NewLine,checks.Select(c=>c.Text));},null,"Account/profile checks finished — sign-in pending",delegate{return checks.Count(c=>c.Passed)+" passed; "+checks.Count(c=>!c.Passed)+" require attention.";},delegate{viewRestoreChecks.Enabled=true;ReliabilityTools.Review(this,"Account/profile links — user sign-in pending",lastRestoreChecks,false);},true);
            });
        }
        // Portable programs, Wi-Fi profiles and printers from the backup, after the profile is in place.
        // Wi-Fi goes first, as soon as the backup's machine items are unpacked: the PC can reconnect (and WinGet installs
        // reach the internet) while the profile restores, instead of only at the end.
        System.Threading.Thread wifiEarly;
        void StartEarlyWifi(string root,MachineSettings machine)
        {
            if(machine==null||machine.Wifi.Count==0||wifiEarly!=null)return;
            Log("WI-FI: importing the old PC's Wi-Fi profiles first, so this PC can reconnect while the rest restores.");
            wifiEarly=new System.Threading.Thread(delegate(){try{MachineItems.RestoreWifi(root,machine,Log);}catch(Exception ex){Log("WARNING: WI-FI: "+ex.Message);}}){IsBackground=true,Name="Wi-Fi import"};wifiEarly.Start();
        }
        List<string> RestoreMachineItems(string root,Package package)
        {
            var lines=new List<string>();var machine=package.Machine;
            if(machine!=null){operationProgress.Stage("Restoring portable programs and Wi-Fi");string portable=MachineItems.RestorePortable(root,machine,Log);if(portable!=null)lines.Add(portable);if(wifiEarly!=null){wifiEarly.Join(120000);wifiEarly=null;}else MachineItems.RestoreWifi(root,machine,Log);if(machine.Wifi.Count>0)lines.Add("Wi-Fi profiles: "+machine.Wifi.Count+" from the backup (see the log).");}
            if(package.Printers!=null){try{Migration.ImportPrinters(root,Log,operationProgress);lines.Add("Printers: imported from the backup. Check defaults after sign-in.");}catch(OperationCanceledException){throw;}catch(Exception ex){Log("WARNING: PRINTERS: "+ex.Message);lines.Add("Printers: not imported ("+ex.Message+").");}}
            return lines;
        }
        void RestoreGuided()
        {
            string path=restoreFolder.Text.Trim();if(String.IsNullOrWhiteSpace(path)){if(ChooseRestoreBackup())Inspect(RestoreGuided);return;}if(inspectedPackage==null||!String.Equals(restoreGrid.Tag as string,Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase)){Inspect(RestoreGuided);return;}if(!inspectedPackage.Complete){MessageBox.Show(this,"This backup is incomplete. Review Output and use Recover backup folder before restoring.");return;}
            var plans=GuidedRestore.Choose(this,inspectedPackage,Migration.Profiles(Log));if(plans==null)return;foreach(var chosen in plans)Log("RESTORE PLAN: "+chosen.Account+": "+GuidedRestore.ActionLabel(chosen.Action)+(chosen.Action=="Overwrite"||chosen.Action=="Merge"?" (copies each file into the existing profile; much slower than Fresh profile restore, which moves the unpacked profile into place)":""));foreach(var chosen in plans.Where(p=>p.Action!="Skip")){var storeRecord=inspectedPackage.Profiles.FirstOrDefault(r=>r.Profile.Sid==chosen.SourceSid);if(storeRecord!=null&&storeRecord.Files!=null)StoreApps.LogPlan(chosen.Account,storeRecord.Files.Select(x=>x.Path),Log);}
            var appSource=externalApplications??inspectedPackage.Applications;var desktopApps=appSource==null?new List<ReinstallPackage>():appSource.Reinstall.Where(p=>p.Source=="winget").ToList();bool installDesktop=false,unattendedInstalls=false;
            string review=GuidedRestore.ReviewText(plans,inspectedPackage,desktopApps);
            if(!ReliabilityTools.Review(this,"Review restore user(s)",review,true)){foreach(var p in plans)p.Password=null;return;}

            // No extra steps: apps (from installers in the backup, else WinGet) and Windows features install
            // automatically and silently in the background; the restore review above lists them.
            var machineItems=inspectedPackage.Machine;
            installDesktop=desktopApps.Count>0||(machineItems!=null&&(machineItems.Apps.Count>0||machineItems.Msis.Count>0||machineItems.Copies.Count>0||machineItems.Drivers.Count>0||machineItems.Capabilities.Count>0||machineItems.Features.Count>0));unattendedInstalls=true;
            BackgroundInstalls installs=null;var machineChecks=new List<string>();var installResults=new List<string>();var storeByAccount=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);var shortcutByAccount=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);var setups=new Dictionary<string,UserSetup>(StringComparer.OrdinalIgnoreCase);RetryList leftOver=null;lastNextSteps=null;lastNextInfo=null;
            ShowRestorePlans(plans);
            lastRestoreChecks=null;viewRestoreChecks.Enabled=false;var checks=new List<AssociationResult>();var expectedPaths=new Dictionary<string,string>();var mappings=new Dictionary<string,string>();var actions=plans.ToDictionary(p=>p.SourceSid,p=>p.Action);
            var newProfiles=new HashSet<string>(StringComparer.OrdinalIgnoreCase);Work(delegate{operationProgress.Plan("Open, decode and unpack backup","Prepare accounts and reviewed desktop apps","Restore profiles and permissions","Check profile registration","Clean temporary work");try{Log("Restore preflight: checking destination registration, loaded state and folders before unpacking.");RestorePreflight.Plans(inspectedPackage,plans,Migration.Profiles(Log),path,Log);foreach(var plan in plans.Where(p=>p.Action!="Skip"&&!p.CreateLocal))if(RestoreAccounts.Resolve(plan.Account)!=plan.ResolvedSid)throw new IOException("Destination identity changed after review: "+plan.Account);if(installDesktop)installs=new BackgroundInstalls(desktopApps,unattendedInstalls,Log,null,machineItems);wifiEarly=null;var earlyInstalls=installs;StreamingPackages.ExtrasReady=delegate(string ready){StartEarlyWifi(ready,machineItems);if(earlyInstalls!=null)earlyInstalls.ExtrasReady(ready);};WithBackup(path,delegate(string root){if(installs!=null)installs.ExtrasReady(root);Migration.Restore(root,actions,Log,operationProgress,mappings,delegate(Package package){operationProgress.Phase(2);operationProgress.Stage("Preparing destination accounts");if(package.Id!=inspectedPackage.Id)throw new IOException("The backup changed after review. Open it again before restoring.");foreach(var plan in plans.Where(p=>p.Action!="Skip")){operationProgress.CheckCancellation();RestoreAccounts.Prepare(plan,Log);mappings[plan.SourceSid]=plan.ResolvedSid;var prepared=Migration.Profiles(Log).FirstOrDefault(p=>p.Sid==plan.ResolvedSid);if(prepared==null)throw new IOException("Destination profile is not visible after preparation.");expectedPaths[plan.SourceSid]=prepared.Path;if(plan.CreateProfile){var target=Migration.Profiles(Log).FirstOrDefault(p=>p.Sid==plan.ResolvedSid);if(target==null)throw new IOException("The initialized profile is not yet visible to Windows. Retry after checking the destination account.");actions[plan.SourceSid]=GuidedRestore.ReviewedMode(plan.FreshProfile,plan.Action=="Overwrite",package,package.Profiles.First(p=>p.Profile.Sid==plan.SourceSid),target);Log("New profile restore policy for "+plan.Account+": "+actions[plan.SourceSid]);newProfiles.Add(plan.ResolvedSid);}Post(delegate{ShowPreparedRestoreTarget(plan.SourceSid,plan.Account,prepared.Path,actions[plan.SourceSid]);});}if(!installDesktop&&desktopApps.Count>0)Log("WARNING: Desktop app installation was skipped by the operator; profile files/settings do not install machine-wide programs.");operationProgress.Phase(3);},currentBackupLease,newProfiles);machineChecks.AddRange(RestoreMachineItems(root,inspectedPackage));
                // Mapped drives and the default printer for the next-steps page, before the user may sign in. A restored
                // profile's own registry has them too; an updated or merged profile keeps the destination's, so it doesn't count.
                foreach(var plan in plans.Where(p=>p.Action!="Skip")){var folders=new List<string>{Path.Combine(root,"profiles",plan.SourceSid)};if(actions[plan.SourceSid]=="Replace")folders.Add(expectedPaths[plan.SourceSid]);var setup=UserSetup.Read(plan.Account,folders,Log);if(setup!=null)setups[plan.Account]=setup;}
                operationProgress.Phase(4);var shortcutChecks=new List<string>();var storeChecks=new List<string>();
                // Everything the user needs is checked before the wait for the remaining app installs (see RestoreFinish).
                RestoreFinish.Run(installs,operationProgress,delegate{operationProgress.Stage("Checking destination account/profile registration");foreach(var plan in plans.Where(p=>p.Action!="Skip")){operationProgress.CheckCancellation();var check=RestoreAssociation.Check(plan.Account,plan.ResolvedSid,expectedPaths[plan.SourceSid]);checks.Add(check);Log((check.Passed?"RESTORE ASSOCIATION CHECK: ":"WARNING: RESTORE ASSOCIATION CHECK: ")+check.Text);}return checks.All(c=>c.Passed);},delegate{operationProgress.Stage("Listing Microsoft Store apps to reinstall");foreach(var plan in plans.Where(p=>p.Action!="Skip")){var storeRecord=inspectedPackage.Profiles.FirstOrDefault(r=>r.Profile.Sid==plan.SourceSid);string storeText=StoreApps.Run(plan.Account,expectedPaths[plan.SourceSid],storeRecord==null||storeRecord.Files==null?new string[0]:storeRecord.Files.Select(x=>x.Path),Log,null,ProfileRetarget.IsCrossAccount(plan.SourceSid,plan.ResolvedSid));if(storeText!=null){storeChecks.Add(storeText);storeByAccount[plan.Account]=storeText;}}},delegate(string notice){
                    // The user may sign in from here on, so their page is on the desktop first. It is rewritten when the apps finish.
                    try{var early=NextSteps.Gather(inspectedPackage,plans.Where(p=>p.Action!="Skip").Select(p=>new KeyValuePair<string,string>(p.Account,expectedPaths[p.SourceSid])),installResults,storeByAccount,shortcutByAccount,setups);early.StillInstalling=true;NextSteps.Save(early,Log);}catch(Exception ex){Log("WARNING: NEXT STEPS: the next-steps page could not be made: "+ex.Message);}
                    var ready=plans.FirstOrDefault(p=>p.Suggest&&p.Action!="Skip");if(ready!=null)SetSuggestedSignIn(ready.Account);
                    Log("READY TO SIGN IN: "+notice.Replace(Environment.NewLine," "));Post(delegate{if(busy&&!closeRequested)ShowReadyNotice(notice);});
                },installResults.AddRange,delegate{operationProgress.Stage("Checking desktop and taskbar shortcuts");foreach(var plan in plans.Where(p=>p.Action!="Skip")){string shortcutText=ShortcutCheck.Run(plan.Account,expectedPaths[plan.SourceSid],Log);if(shortcutText!=null){shortcutChecks.Add(shortcutText);shortcutByAccount[plan.Account]=shortcutText;}}});
                shortcutChecks.AddRange(storeChecks);lastRestoreChecks=String.Join(Environment.NewLine+Environment.NewLine,checks.Select(c=>c.Text).Concat(machineChecks).Concat(shortcutChecks));
                // A printable "What to do next" page for each restored user, saved on their desktop (never fails the restore).
                operationProgress.Stage("Writing the next-steps page");try{var nextInfo=NextSteps.Gather(inspectedPackage,plans.Where(p=>p.Action!="Skip").Select(p=>new KeyValuePair<string,string>(p.Account,expectedPaths[p.SourceSid])),installResults,storeByAccount,shortcutByAccount,setups);NextSteps.Save(nextInfo,Log);lastNextSteps=NextSteps.Html(nextInfo);lastNextInfo=nextInfo;lastRestoreChecks+=Environment.NewLine+Environment.NewLine+"A \""+NextSteps.FileName+"\" page is on each restored user's desktop. Print it from Checks \u25BE > Print next steps.";}catch(Exception ex){Log("WARNING: NEXT STEPS: the next-steps page could not be made: "+ex.Message);}var signin=plans.FirstOrDefault(p=>p.Suggest&&p.Action!="Skip");if(signin!=null&&checks.All(c=>c.Passed))SetSuggestedSignIn(signin.Account);});}finally{StreamingPackages.ExtrasReady=null;if(installs!=null){installs.Abandon();leftOver=RetryList.Update(installs,Log);if(leftOver.Count>0&&lastRestoreChecks!=null)lastRestoreChecks+=Environment.NewLine+Environment.NewLine+leftOver.Summary;}foreach(var p in plans)p.Password=null;}},path,"Profile files restored — user sign-in pending",delegate{return checks.Count(c=>c.Passed)+" registration check(s) passed; "+checks.Count(c=>!c.Passed)+" require attention. Use View restore checks for account, SID and folder details."+(leftOver!=null&&leftOver.Count>0?Environment.NewLine+leftOver.Summary:"");},delegate{viewRestoreChecks.Enabled=!String.IsNullOrWhiteSpace(lastRestoreChecks);ReliabilityTools.Review(this,"Restore checks — user sign-in pending",lastRestoreChecks,false);},true,delegate{RestoreGuided();},"Retry opens the restore review again, so you can check the accounts before it runs.");
        }
        void Restore()
        {
            string path = restoreFolder.Text.Trim();
            if (String.IsNullOrWhiteSpace(path) || !String.Equals(restoreGrid.Tag as string, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase)) { MessageBox.Show("Inspect this package before restoring."); return; }
            restoreGrid.EndEdit(); var mappings=new Dictionary<string,string>();var available=Migration.Profiles(Log);
            foreach(DataGridViewRow row in restoreGrid.Rows){string acct=Convert.ToString(row.Cells["DestinationAccount"].Value);var t=available.FirstOrDefault(p=>p.Account==acct&&!p.Special&&!p.Loaded);if(Convert.ToString(row.Cells["Action"].Value)!="Skip"&&t==null){MessageBox.Show("Choose a signed-out destination account for every restore action.");return;}if(t!=null)mappings[(string)row.Tag]=t.Sid;}if(mappings.Where(m=>Convert.ToString(restoreGrid.Rows.Cast<DataGridViewRow>().First(r=>(string)r.Tag==m.Key).Cells["Action"].Value)!="Skip").GroupBy(m=>m.Value).Any(g=>g.Count()>1)){MessageBox.Show("Choose a different destination for each source profile.");return;}
            var actions = new Dictionary<string, string>();
            foreach (DataGridViewRow row in restoreGrid.Rows) actions[(string)row.Tag] = Convert.ToString(row.Cells["Action"].Value);
            if (!actions.Values.Any(x => x != "Skip")) { MessageBox.Show("Choose Merge or Replace for at least one profile."); return; }
            string suggested = suggestSignIn.Checked ? Convert.ToString(signInAccount.SelectedItem) : null;
            string suggestedSid = suggested != null && signInTargets.ContainsKey(suggested) ? signInTargets[suggested] : null;
            if (suggested != null && (suggestedSid == null || !actions.ContainsKey(suggestedSid) || actions[suggestedSid] == "Skip")) { MessageBox.Show("Choose Merge or Replace for the account you want suggested at sign-in, or turn that option off."); return; }
            string restorePlan;try{restorePlan=ReliabilityTools.RestorePreview(inspectedPackage,actions,mappings,available);}catch(Exception ex){MessageBox.Show(ex.Message,"Restore plan blocked");return;} if(!ReliabilityTools.Review(this,"Review restore",restorePlan+"\n\n"+(suggested==null?"No sign-in suggestion will change.":"Windows will suggest the mapped destination account next time; automatic sign-in is not enabled."),true))return;
            Work(delegate { var freshTargets=Migration.Profiles(Log);foreach(var record in inspectedPackage.Profiles.Where(r=>actions.ContainsKey(r.Profile.Sid)&&actions[r.Profile.Sid]!="Skip"))RestorePreflight.Validate(inspectedPackage,record,freshTargets.FirstOrDefault(p=>p.Sid==mappings[record.Profile.Sid]),actions[record.Profile.Sid],path);WithBackup(path, delegate(string root) { Migration.Restore(root, actions, Log, operationProgress, mappings,verifiedSource:currentBackupLease); if (suggested != null) {string mappedSid=mappings.ContainsKey(suggestedSid)?mappings[suggestedSid]:suggestedSid;var mapped=Migration.Profiles(Log).FirstOrDefault(p=>p.Sid==mappedSid);if(mapped!=null)SetSuggestedSignIn(mapped.Account);} }); }, path,"Restore complete",delegate{return String.Join(Environment.NewLine,actions.Where(a=>a.Value!="Skip").Select(a=>a.Value+" → "+available.First(p=>p.Sid==mappings[a.Key]).Account))+"\nThe restored users can now sign in.";},null,false,delegate{Restore();},"Retry opens the restore review again before it runs.");
        }
        internal void ShowPreparedRestoreTarget(string sourceSid,string account,string path,string action)
        {
            loadingRestore=true;try{foreach(DataGridViewRow row in restoreGrid.Rows)if(Convert.ToString(row.Tag)==sourceSid){row.Cells["DestinationAccount"].Value=account;row.Cells["Target"].Value=path;row.Cells["Action"].Value=action;break;}}finally{loadingRestore=false;}
        }
        internal void ShowRestorePlans(List<RestoreAccountPlan> plans)
        {
            foreach(var plan in plans){var target=restoreTargets.FirstOrDefault(p=>p.Sid==plan.ResolvedSid);ShowPreparedRestoreTarget(plan.SourceSid,plan.Account,plan.Action=="Skip"?"Not selected":target==null?"Windows will initialize this profile":target.Path,plan.Action);}
            restorePlanSummary.Text=plans.Count(p=>p.Action!="Skip")+" profile(s) selected for restore. Original recovery folders are retained until sign-in and data are checked.";
        }
        // Apps and Windows features a restore could not install, or did not get to. Works without the backup, also later.
        void RetryFailedApps()
        {
            var list=RetryList.Load();
            if(list.Count==0){MessageBox.Show(this,"There is nothing to try again. Apps and Windows features that a restore could not install are listed here.","Retry failed apps");return;}
            if(!ReliabilityTools.Review(this,"Retry failed apps",list.ReviewText(),true))return;
            RetryList left=null;int total=list.Count;
            Work(delegate{
                BackgroundInstalls installs=null;
                try{installs=new BackgroundInstalls(list.Packages(),true,Log,null,list.Machine());installs.Finish(operationProgress);}
                finally{if(installs!=null){installs.Abandon();left=RetryList.Update(installs,Log);
                    // The next-steps page from this session's restore, where the user still has it.
                    if(lastNextInfo!=null)try{NextSteps.Retried(lastNextInfo,installs.Succeeded,installs.Results);NextSteps.Save(lastNextInfo,Log,true);lastNextSteps=NextSteps.Html(lastNextInfo);}catch(Exception ex){Log("WARNING: NEXT STEPS: the next-steps page could not be updated: "+ex.Message);}
                }}
            },null,"Retry finished",delegate{return left==null||left.Count==0?"All "+total+" are installed now.":(total-left.Count)+" of "+total+" installed. "+left.Summary;});
        }
        void RetryRestorePermissions()
        {
            string selected=restoreFolder.Text.Trim();
            if(String.IsNullOrWhiteSpace(selected)){if(ChooseRestoreBackup())Inspect(RetryRestorePermissions);return;}
            if(inspectedPackage==null||restoreSelection==null||!String.Equals(restoreSelection.Path,Path.GetFullPath(selected),StringComparison.OrdinalIgnoreCase)){Inspect(RetryRestorePermissions);return;}
            var plans=GuidedRestore.Choose(this,inspectedPackage,Migration.Profiles(Log),null,"Select user(s) for permission repair");if(plans==null)return;
            foreach(var plan in plans)plan.Password=null;
            if(plans.Any(p=>p.Action!="Skip"&&(p.CreateLocal||p.CreateProfile))){MessageBox.Show(this,"Permission repair requires an existing destination profile. Use Restore user(s) to create a missing destination first.");return;}
            if(!ReliabilityTools.Review(this,"Review permission repair",String.Join(Environment.NewLine,plans.Where(p=>p.Action!="Skip").Select(p=>p.Account))+"\n\nOnly destination files whose contents match this backup are repaired. Matching registry files are included only for a full backup of the same SID and profile folder. Changed files and unrelated folders remain unchanged. No files are recopied, recovery folders are retained, and sign-in settings do not change.",true))return;
            var checks=new List<AssociationResult>();lastRestoreChecks=null;viewRestoreChecks.Enabled=false;
            Work(delegate{
                if(restoreSelection==null)throw new IOException("Reopen the original backup before repairing permissions.");restoreSelection.ValidateContentsForPermissionRepair(Log,operationProgress);
                foreach(var plan in plans.Where(p=>p.Action!="Skip")){
                    var record=inspectedPackage.Profiles.First(p=>p.Profile.Sid==plan.SourceSid);var target=Migration.Profiles(Log).FirstOrDefault(p=>p.Sid==plan.ResolvedSid);if(target==null)throw new IOException("Destination profile is missing.");
                    bool preserveHives=Migration.PreservePermissionHives(record.Profile,target,inspectedPackage.FoldersOnly);Migration.RepairProfilePermissions(plan.ResolvedSid,record.Files,preserveHives,Log,operationProgress);
                    var check=RestoreAssociation.Check(plan.Account,plan.ResolvedSid,target.Path);checks.Add(check);Log((check.Passed?"RESTORE ASSOCIATION CHECK: ":"WARNING: RESTORE ASSOCIATION CHECK: ")+check.Text);
                }
                lastRestoreChecks=String.Join(Environment.NewLine+Environment.NewLine,checks.Select(c=>c.Text));
            },null,"Permissions repaired — user sign-in pending",delegate{return "Matching files were checked; no files were recopied. "+checks.Count(c=>c.Passed)+" registration checks passed; "+checks.Count(c=>!c.Passed)+" require attention. Keep recovery folders until sign-in and data are checked.";},delegate{viewRestoreChecks.Enabled=!String.IsNullOrWhiteSpace(lastRestoreChecks);ReliabilityTools.Review(this,"Permission repair checks — user sign-in pending",lastRestoreChecks,false);},true,delegate{RetryRestorePermissions();},"Retry opens the permission repair review again.");
        }
        void OpenRecovery()
        {
            var item=RecoveryAssistant.Choose(this,Directory.Exists(restoreFolder.Text)?restoreFolder.Text:File.Exists(restoreFolder.Text)?Path.GetDirectoryName(restoreFolder.Text):Directory.Exists(backup.Text)?backup.Text:AppDomain.CurrentDomain.BaseDirectory);if(item==null)return;restoreFolder.Text=item.Path;if(item.RepairPrinters){if(MessageBox.Show("Re-export printers from this PC into the selected capture folder? Run this only on the original source computer. This repairs a capture; it does not import printers.","Repair printer capture",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;string source=item.Path;Work(delegate{Migration.RetryPrinters(source,Log,operationProgress);},source);}else Inspect();
        }
        void RepackRecovery()
        {
            string source=restoreFolder.Text.Trim();if(!Directory.Exists(source)){MessageBox.Show("Select a complete package folder through Recover backup folder first.");return;}
            using(var save=new SaveFileDialog {Filter="Backup ZIP (*.zip)|*.zip",DefaultExt="zip",FileName="recovered-backup.zip",InitialDirectory=AppDomain.CurrentDomain.BaseDirectory})if(save.ShowDialog(this)==DialogResult.OK){string target=save.FileName;if(File.Exists(target)){MessageBox.Show("Choose a new filename; recovery never overwrites an existing backup.");return;}if(MessageBox.Show("This creates an unencrypted ZIP after verifying the complete package. Keep it on protected storage. Continue?","Repack complete package",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;Work(delegate {var package=Migration.Read(source);if(!package.Complete)throw new IOException("Incomplete capture requires recapture; it cannot be repacked as complete.");Migration.Verify(source,package,Log,operationProgress);PackageArchives.Pack(source,target,Log,operationProgress);BeginInvoke((Action)delegate{restoreFolder.Text=target;});},source);}
        }
        void SetSuggestedSignIn(string account)
        {
            if(RestoreAccounts.EntraName(account)){Log("Sign-in suggestion skipped for "+account+": Entra users choose Other user and type their work address.");return;}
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
            {
                Action import=delegate { WithBackup(path, delegate(string root) { Migration.ImportPrinters(root, Log, operationProgress); }); };
                Work(import, path,null,null,null,false,Again(import,path));
            }
        }
        void Log(string message)
        {
            string line = DateTime.Now.ToString("HH:mm:ss") + "  " + message + Environment.NewLine;
            lock (logGate)
            {
                if(DiagnosticReport.IsWarning(message))operationWarnings=true;
                pendingLog.Append(line);
                if(DiagnosticReport.SummaryLine(message)){phaseHistory.Append(line);if(phaseHistory.Length>65536)phaseHistory.Remove(0,phaseHistory.Length-65536);}
                if(pendingLog.Length>1024*1024)pendingLog.Remove(0,pendingLog.Length-65536);
            }
            lock(logFileGate)try{if(logWriter!=null)logWriter.Write(line);}catch{}
        }
        void DrainLog()
        {
            string lines;
            lock (logGate)
            {
                lines = pendingLog.Length>65536?"[Visible output shortened; full session remains in the log.]\n"+pendingLog.ToString(pendingLog.Length-65536,65536):pendingLog.ToString(); pendingLog.Clear();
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
        TaskbarStatus taskbarStatus;
        TaskbarStatus Taskbar { get { return taskbarStatus ?? (taskbarStatus = new TaskbarStatus(this)); } }
        // Retry for an operation that is safe to run again exactly as it was (verify, send, printers).
        Action Again(Action action,string packageFolder){return delegate{Work(action,packageFolder,null,null,null,false,Again(action,packageFolder));};}
        // retry: what the failure dialog's Retry button runs; null means the dialog only has OK.
        void Work(Action action, string packageFolder,string completedTitle=null,Func<string> completedDetails=null,Action afterSuccess=null,bool suppressCompletionPopup=false,Action retry=null,string retryNote=null)
        {
            if (busy||closeRequested) return;
            Taskbar.Running(null);
            lock(logGate)phaseHistory.Clear();
            operationFailureAt=null;
            if(sizeProgress!=null)sizeProgress.RequestCancel();
            outcome.Visible=false;lastException=null; operationWarnings=false; busy = true; SetOperationControls(tabs, false); cancel.Enabled = !domainOperation; cancel.Text = "Cancel"; operationProgress = new ProgressTracker();operationProgress.PhaseLog=Log; RenderProgress(); statusTimer.Start();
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
            worker.DoWork += delegate { using(var awake=new AwakeLease(Log)){Log("Worker setting for this operation: "+WorkerPolicy.Count+". Native stream decoding remains sequential.");action();} };
            worker.RunWorkerCompleted += delegate(object sender, RunWorkerCompletedEventArgs e)
            {
                DateTimeOffset stoppedAt=operationFailureAt??DateTimeOffset.Now;
                lastException=e.Error==null?null:e.Error.ToString(); bool cancelled = e.Error is OperationCanceledException;
                busy = false; domainOperation=false; SetOperationControls(tabs, true); cancel.Enabled = false; cancel.Text = "Cancel"; operationProgress.Stop(e.Error == null); statusTimer.Stop(); RenderProgress();
                state.Text = cancelled ? "Cancelled — completed files retained. Review the log and package state." : e.Error == null ? (operationWarnings ? "Completed with warnings — review the operation report." : "Completed — verified operation. Review report for details.") : "Failed — " + e.Error.Message;
                if(completedTitle!=null)SetOutcome(e.Error==null?completedTitle:cancelled?"Operation cancelled":"Operation failed",e.Error==null?(completedDetails==null?"":completedDetails())+(operationWarnings?"\nCompleted with warnings — review Output or export the report.":""):e.Error.Message,e.Error==null,operationWarnings);
                if(e.Error!=null&&!cancelled)SetFailureOutcome(e.Error.Message,stoppedAt);
                if (cancelled) Log("CANCELLED: Completed files and recovery copies retained. An unfinished capture/delivery must not be used for restore.");
                else if (e.Error != null) { Log("ERROR: " + e.Error.Message);Log("Operation stopped local: "+OperationAlerts.Timestamp(stoppedAt)+" | UTC: "+stoppedAt.UtcDateTime.ToString("o"));Log("EXCEPTION DETAILS: "+lastException); }
                if (logPath != null) { Log("Session log: " + logPath); try {File.WriteAllText(logPath+".summary.txt",state.Text+Environment.NewLine+"Stopped local: "+OperationAlerts.Timestamp(stoppedAt)+Environment.NewLine+"Stopped UTC: "+stoppedAt.UtcDateTime.ToString("o")+Environment.NewLine+"Elapsed: "+ProgressStatus.Duration(operationProgress.Snapshot().Elapsed)+Environment.NewLine+"Result: "+(e.Error==null?"Completed":e.Error.Message)+Environment.NewLine+"Detailed report: "+logPath+Environment.NewLine+"Cancelled or failed captures are not restorable. Completed local archives remain available if delivery fails.");}catch(Exception ex){Log("WARNING: Could not save summary: "+ex.Message);} }
                DrainLog();
                lock (logFileGate) { if (logWriter != null) { try { logWriter.Dispose(); } catch { } logWriter = null; } }
                if(e.Error!=null&&!cancelled)Taskbar.Failed(e.Error.Message);else Taskbar.Clear();
                if(closeRequested){worker.Dispose();TryFinishClose();return;}
                // Persist and close diagnostics before waiting for any modal acknowledgement.
                if(e.Error!=null&&!cancelled){
                    bool again=OperationAlerts.Failure(this,e.Error.Message,stoppedAt,null,null,null,retry!=null,retryNote);
                    Taskbar.Clear();
                    if(again){Log("RETRY: the operator chose Retry after the failure at "+OperationAlerts.Timestamp(stoppedAt)+".");BeginInvoke(retry);}
                }
                else if(e.Error==null&&completedTitle!=null&&!suppressCompletionPopup)MessageBox.Show(this,outcome.Text,operationWarnings?"Completed with warnings":completedTitle,MessageBoxButtons.OK,operationWarnings?MessageBoxIcon.Warning:MessageBoxIcon.Information);
                worker.Dispose();if(e.Error==null&&afterSuccess!=null)BeginInvoke(afterSuccess);
                if (cleanupRefreshPending) { cleanupRefreshPending = false; if (tabs.SelectedIndex == 2) BeginInvoke((Action)RefreshCleanup); }
                if(startupTourPending)BeginInvoke((Action)delegate{TryStartupTour(delegate{AppGuide.Show(this,preferences,SavePreferences);});});
                else if(sizeRefreshPending){sizeRefreshPending=false;if(tabs.SelectedIndex==0)BeginInvoke((Action)MeasureProfileSizes);}
            };
            worker.RunWorkerAsync();
        }
        // Shown while the operation is still running, so the progress bar and status line keep reporting the installs.
        internal void ShowReadyNotice(string notice)
        {
            outcome.Text="\u2713 The user can sign in now"+Environment.NewLine+notice;outcome.BackColor=Color.FromArgb(22,65,46);outcome.ForeColor=Color.White;outcome.Visible=true;outcome.BringToFront();
            try{System.Media.SystemSounds.Asterisk.Play();}catch(Exception){}
        }
        internal void SetOutcome(string title,string details,bool success,bool warnings)
        {
            outcome.Text=(success?(warnings?"! ":"✓ "):"! ")+title+Environment.NewLine+details;
            outcome.BackColor=success&&!warnings?Color.FromArgb(22,65,46):Color.FromArgb(78,51,24);
            outcome.ForeColor=Color.White;outcome.Visible=true;outcome.BringToFront();
            if(success){progress.Style=ProgressBarStyle.Continuous;progress.Value=100;state.Text=title+(warnings?" — review warnings":" — 100%");}
        }
        internal void SetFailureOutcome(string message,DateTimeOffset stoppedAt){SetOutcome("Operation failed · "+OperationAlerts.Timestamp(stoppedAt),message,false,false);state.Text=OperationAlerts.Status(stoppedAt);}
        internal void RequestCancellation()
        {
            if(busy&&domainOperation){Log("Windows computer administration operation is in progress. Wait for its result; restart only after it finishes.");return;}
            if(!busy && sizeProgress!=null){sizeProgress.RequestCancel();cancel.Enabled=false;cancel.Text="Cancelling…";return;}
            if (!busy || operationProgress == null || operationProgress.CancellationRequested) return;
            operationProgress.RequestCancel(); cancel.Enabled = false; cancel.Text = "Cancelling…";
            Log("Cancel requested. Waiting for the current file or Windows operation to reach a safe stopping point.");
            RenderProgress();
        }
        void RenderProgress()
        {
            DrainLog();
            if(!busy && sizeProgress!=null){DisplayProgress(sizeProgress.Snapshot(),true);return;}
            if (operationProgress == null) return;
            var value = operationProgress.Snapshot();
            DisplayProgress(value, busy);
            if (busy) Taskbar.Running(TaskbarStatus.Overall(value));
            if (busy && operationProgress.CancellationRequested) state.Text = "Cancelling… waiting for the current file or Windows operation, then cleaning up.";
            if(closeRequested)state.Text=domainOperation?"Closing after Windows finishes the computer administration operation…":"Closing after the current operation and temporary-file cleanup…";
        }
        internal void DisplayProgress(ProgressStatus value, bool running)
        {
            int? percent = value.Percent;
            progress.Style = percent.HasValue || !running ? ProgressBarStyle.Continuous : ProgressBarStyle.Marquee;
            progress.Value = percent ?? 0;
            progress.Invalidate();
            state.Text = (String.IsNullOrEmpty(value.PhaseLabel)?"":value.PhaseLabel+": ")+ value.Stage + (percent.HasValue ? " — " + percent.Value + (value.PhaseTotal>0?"% of current step":"% of phase") : " — calculating…");
            string remaining = value.Remaining.HasValue ? "~" + ProgressStatus.Duration(value.Remaining.Value) : "calculating…";
            if (!running && value.Stage != "Finished") remaining = "unavailable (stopped)";
            if(value.UnitLabel!="bytes"&&running&&value.Total>=0){timing.Text=value.Completed+" / "+value.Total+" "+value.UnitLabel+" · Elapsed "+ProgressStatus.Duration(value.Elapsed)+"   |   Current step ETA: "+remaining;return;}
            timing.Text =  (running && value.Total>0 ? (value.WorkDivisor>1?"Profile progress: ":"")+TransferFeatures.Format(value.DisplayCompleted)+" / "+TransferFeatures.Format(value.DisplayTotal)+" · "+(value.StageElapsed.TotalSeconds>0?TransferFeatures.Format((long)(value.DisplayCompleted/value.StageElapsed.TotalSeconds)):"0 MiB")+"/s"+(value.WorkDivisor>1?" effective":"")+" · " : "") + "Elapsed " + ProgressStatus.Duration(value.Elapsed) + (value.PhaseTotal>0?"   |   Current step ETA: ":"   |   Phase ETA: ") + remaining;
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                statusTimer.Dispose();
                lock (logFileGate) { if (logWriter != null) { try { logWriter.Dispose(); } catch { } logWriter = null; } }
            }
            base.Dispose(disposing);
        }
    }
}
