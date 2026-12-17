using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace ProfileWizard
{
    // The Tools page: the only place the tools live. One tile per tool with the tool's own icon,
    // its main button, and "Set location…" for tools that are separate programs.
    sealed partial class MainForm
    {
        internal const int ToolsTab=3;
        const int GlaryTool=3,WizTreeTool=4,RevoTool=5;
        readonly Dictionary<int,PictureBox> toolIcons=new Dictionary<int,PictureBox>();
        int openWhenReady=-1;
        static string WinUtilSettingsPath { get { return Path.Combine(Path.GetDirectoryName(PalettePath), "winutil-path.txt"); } }

        void BuildTools()
        {
            var scroll=new Panel {Name="ToolsPage",Dock=DockStyle.Fill,AutoScroll=true,Padding=new Padding(12,8,12,8)};
            var cards=new FlowLayoutPanel {Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=true,Margin=Padding.Empty};
            Func<string,string,Image,string,Action,Action,PictureBox> card=delegate(string title,string description,Image icon,string action,Action click,Action locate){
                var box=new RoundedCard {Width=390,Height=184,Padding=new Padding(16),Margin=new Padding(0,0,12,12)};
                var layout=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2,RowCount=3,BackColor=Color.Transparent};
                layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,48));layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
                layout.RowStyles.Add(new RowStyle(SizeType.Absolute,44));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                var picture=new PictureBox {Name="ToolIcon",Image=icon,SizeMode=PictureBoxSizeMode.Zoom,Width=36,Height=36,Margin=new Padding(0,2,8,0),BackColor=Color.Transparent};
                layout.Controls.Add(picture,0,0);
                layout.Controls.Add(new Label {Name="ToolTitle",Text=title,AutoSize=true,Anchor=AnchorStyles.Left,Font=new Font(UiTypography.Family,12,FontStyle.Bold)},1,0);
                var about=new Label {Text=description,Dock=DockStyle.Fill,Tag="secondary"};layout.Controls.Add(about,0,1);layout.SetColumnSpan(about,2);
                var buttons=new FlowLayoutPanel {AutoSize=true,WrapContents=false,Margin=Padding.Empty,BackColor=Color.Transparent};
                var main=Button(action,click);main.Width=locate==null?220:180;main.Tag="primary";buttons.Controls.Add(main);
                if(locate!=null){var set=Button("Set location…",locate);set.Width=140;buttons.Controls.Add(set);}
                layout.Controls.Add(buttons,0,2);layout.SetColumnSpan(buttons,2);
                box.Controls.Add(layout);cards.Controls.Add(box);return picture;
            };
            card("Fix broken profiles","Finds accounts that sign in to a TEMP profile, missing or locked NTUSER.DAT files, and leftover TEMP folders, then fixes them on Remove Profiles.",Glyph(2,true),"Find broken profiles",delegate{tabs.SelectedIndex=2;RefreshCleanup();},null);
            card("Create a local account","Adds a local account to this PC ("+Environment.MachineName+"), as a standard user or an administrator.",Glyph(-1,false),"Create an account…",CreateLocalAccountDialog,null);
            card("BitLocker","Shows whether each drive is encrypted, its recovery key, and whether the key was backed up to Entra ID or Active Directory. Read-only.",Glyph(-2,false),"Check BitLocker",CheckBitLocker,null);
            card("Reliability Monitor","Shows crashes, failed updates and Windows errors day by day, with a stability score, to find what keeps going wrong on this PC.",Glyph(-3,false),"Open Reliability Monitor",OpenReliabilityMonitor,null);
            card("Chris Titus WinUtil","Windows tweaks, app installs, updates and repairs. Runs the included winutil.ps1, or downloads the newest from GitHub.",ProgramIcon(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),@"WindowsPowerShell\v1.0\powershell.exe")),"Run WinUtil",RunWinUtil,LocateWinUtil);
            toolIcons[GlaryTool]=card("Glary Utilities","Disk cleanup, temporary files, registry and startup tools.",Glyph(3,false),"Open Glary",delegate{OpenTool(GlaryTool);},delegate{LocateTool(GlaryTool);});
            toolIcons[WizTreeTool]=card("WizTree","Shows what is filling up the disk, biggest folders first.",Glyph(4,false),"Open WizTree",delegate{OpenTool(WizTreeTool);},delegate{LocateTool(WizTreeTool);});
            toolIcons[RevoTool]=card("Revo Uninstaller","Uninstalls programs and removes the files and settings they leave behind.",Glyph(5,false),"Open Revo",delegate{OpenTool(RevoTool);},delegate{LocateTool(RevoTool);});
            scroll.Controls.Add(cards);DarkTheme.Apply(scroll);
            tabs.AddPage("Tools",scroll,9);
        }

        // The program's own icon once its file is found, else a drawn placeholder.
        void UpdateToolIcons()
        {
            foreach(var pair in toolIcons){
                string path=ToolPath(pair.Key).Text;var icon=File.Exists(path)?ProgramIcon(path):null;
                if(icon!=null){var old=pair.Value.Image;pair.Value.Image=icon;if(old!=null)old.Dispose();}
            }
        }
        static Image ProgramIcon(string path)
        {
            // Tools unpacked from the bundle have long-path names (\\?\C:\...), which the icon reader rejects.
            if(path.StartsWith(@"\\?\UNC\",StringComparison.Ordinal))path=@"\\"+path.Substring(8);else if(path.StartsWith(@"\\?\",StringComparison.Ordinal))path=path.Substring(4);
            try{using(var icon=Icon.ExtractAssociatedIcon(path)){if(icon==null)return null;using(var large=new Icon(icon,64,64))return large.ToBitmap();}}catch(Exception){return null;}
        }
        // Line icon in the accent color: a navigation icon, or a person with "+" (index -1) or "!" (alert).
        static Image Glyph(int index,bool alert)
        {
            var bitmap=new Bitmap(64,64);
            using(var graphics=Graphics.FromImage(bitmap)){
                graphics.SmoothingMode=SmoothingMode.AntiAlias;
                if(index==-2)using(var pen=new Pen(DarkTheme.Accent,4)){pen.StartCap=pen.EndCap=LineCap.Round;   // padlock
                    graphics.DrawArc(pen,20,6,24,26,180,180);graphics.DrawLine(pen,20,19,20,28);graphics.DrawLine(pen,44,19,44,28);
                    graphics.DrawRectangle(pen,12,28,40,30);graphics.FillEllipse(new SolidBrush(DarkTheme.Accent),28,37,8,8);graphics.DrawLine(pen,32,43,32,50);}
                else if(index==-3)using(var pen=new Pen(DarkTheme.Accent,4)){pen.StartCap=pen.EndCap=LineCap.Round;pen.LineJoin=LineJoin.Round;   // stability chart
                    graphics.DrawLine(pen,8,8,8,56);graphics.DrawLine(pen,8,56,58,56);
                    graphics.DrawLines(pen,new[]{new Point(14,20),new Point(24,20),new Point(32,40),new Point(40,26),new Point(48,32),new Point(56,14)});
                    graphics.DrawLine(pen,28,46,36,46);}
                else if(index>=0&&!alert)NavigationIcons.Draw(graphics,index,new Rectangle(4,4,56,56),DarkTheme.Accent);
                else using(var pen=new Pen(DarkTheme.Accent,4)){pen.StartCap=pen.EndCap=LineCap.Round;
                    graphics.DrawEllipse(pen,12,6,20,20);graphics.DrawArc(pen,4,32,36,28,180,180);
                    if(alert){graphics.DrawLine(pen,52,8,52,34);graphics.FillEllipse(new SolidBrush(DarkTheme.Accent),49,42,7,7);}
                    else{graphics.DrawLine(pen,52,18,52,42);graphics.DrawLine(pen,40,30,62,30);}}
            }
            return bitmap;
        }

        // Read-only BitLocker status (needs the administrator rights the app runs with). The recovery key is never logged.
        bool bitLockerReading;
        void CheckBitLocker()
        {
            if(bitLockerReading)return;bitLockerReading=true;Log("BitLocker check: reading drive encryption (read-only)…");
            System.Threading.Tasks.Task.Run(delegate{
                var volumes=new List<BitLockerVolume>();var backups=new List<BitLockerKeyBackup>();string error=null;
                try{volumes=BitLockerCheck.ReadVolumes();}catch(Exception ex){error=ex is UnauthorizedAccessException||ex.Message.IndexOf("denied",StringComparison.OrdinalIgnoreCase)>=0?"access denied (Profile Wizard must run as administrator)":ex.Message;}
                try{backups=BitLockerCheck.ReadBackups();}catch(Exception){}
                Post(delegate{
                    bitLockerReading=false;
                    Log(error==null?BitLockerCheck.Summary(volumes,backups):"WARNING: BitLocker check: "+error);
                    using(var window=BitLockerCheck.Window(this,volumes,backups,error))window.ShowDialog(this);
                });
            });
        }

        // Windows' own Reliability Monitor (perfmon /rel): crash and failure history with a stability index.
        void OpenReliabilityMonitor()
        {
            string windows=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string perfmon=Path.Combine(windows,Environment.Is64BitOperatingSystem&&!Environment.Is64BitProcess?"Sysnative":"System32","perfmon.exe");
            if(!File.Exists(perfmon))perfmon=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"perfmon.exe");
            try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(perfmon,"/rel"){UseShellExecute=false});Log("Opened Reliability Monitor (perfmon /rel)");}
            catch(Exception ex){MessageBox.Show(this,"Could not open Reliability Monitor: "+ex.Message);}
        }

        TextBox ToolPath(int tool){return tool==GlaryTool?glaryPath:tool==RevoTool?revoPath:wiztreePath;}
        string ToolName(int tool){return tool==GlaryTool?"Glary Utilities":tool==RevoTool?"Revo Uninstaller":"WizTree";}
        bool LocateTool(int tool){bool chosen=tool==GlaryTool?LocateGlary():tool==RevoTool?LocateRevo():LocateWizTree();if(chosen)UpdateToolIcons();return chosen;}
        // Opens Glary, WizTree or Revo, waiting for its path to be found first if needed.
        void OpenTool(int tool)
        {
            bool prepared=tool==GlaryTool?glaryPrepared:tool==RevoTool?revoPrepared:wiztreePrepared;
            if(prepared){LaunchTool(tool);return;}
            openWhenReady=tool;PreparePortableTool(tool);
        }
        // A tool that isn't in this copy: say where to get it and where it goes, before asking for a file.
        bool AskForTool(int tool)
        {
            string folderName=tool==GlaryTool?"Glary":tool==RevoTool?"Revo":"WizTree",url;
            string steps=PortableTools.MissingToolSteps(folderName,out url);
            string folder=PortableTools.ToolFolder(AppDomain.CurrentDomain.BaseDirectory,folderName);
            var answer=MessageBox.Show(this,ToolName(tool)+" isn't in this copy of Profile Wizard.\n\n"+steps+"\n\nYes: open the download page and the Tools\\"+folderName+" folder.\nNo: choose the program file yourself.",ToolName(tool),MessageBoxButtons.YesNoCancel,MessageBoxIcon.Information);
            if(answer==DialogResult.No)return LocateTool(tool);
            if(answer!=DialogResult.Yes)return false;
            try{Directory.CreateDirectory(folder);System.Diagnostics.Process.Start("explorer.exe","\""+folder+"\"");}catch(Exception){}
            try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url){UseShellExecute=true});Log(ToolName(tool)+" is not in Tools\\"+folderName+"; opened "+url);}
            catch(Exception ex){MessageBox.Show(this,"Could not open "+url+": "+ex.Message);}
            return false;
        }
        void LaunchTool(int tool)
        {
            var field=ToolPath(tool);
            if(!File.Exists(field.Text)&&!AskForTool(tool))return;
            try{PortableTools.Launch(field.Text);Log("Opened "+ToolName(tool)+": "+field.Text);}
            catch(System.ComponentModel.Win32Exception ex){if(ex.NativeErrorCode!=1223)MessageBox.Show(this,"Could not open "+ToolName(tool)+": "+ex.Message);}
            catch(Exception ex){MessageBox.Show(this,"Could not open "+ToolName(tool)+": "+ex.Message);}
        }

        string SavedWinUtil()
        {
            try{string saved=File.ReadAllText(WinUtilSettingsPath).Trim();if(saved.Length==0)return null;string full=Path.IsPathRooted(saved)?saved:Path.Combine(AppDomain.CurrentDomain.BaseDirectory,saved);return File.Exists(full)?full:null;}catch(Exception){return null;}
        }
        void LocateWinUtil()
        {
            using(var dialog=new OpenFileDialog {Title="Choose a saved winutil.ps1",Filter="WinUtil script|winutil*.ps1|PowerShell script (*.ps1)|*.ps1",InitialDirectory=AppDomain.CurrentDomain.BaseDirectory,CheckFileExists=true}){
                if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                try{Directory.CreateDirectory(Path.GetDirectoryName(WinUtilSettingsPath));File.WriteAllText(WinUtilSettingsPath,PortableTools.RememberPath(AppDomain.CurrentDomain.BaseDirectory,dialog.FileName));Log("WinUtil will run from "+dialog.FileName);}
                catch(Exception ex){MessageBox.Show(this,"The file was chosen, but its location could not be saved: "+ex.Message);}
            }
        }
        // The copy shipped with Profile Wizard (or the last one downloaded), beside the EXE.
        static string IncludedWinUtil(){string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Tools","WinUtil","winutil.ps1");return File.Exists(path)?path:null;}
        static string WinUtilVersion(string script)
        {
            try{foreach(string line in File.ReadLines(script).Take(20)){int at=line.IndexOf("Version",StringComparison.Ordinal);int colon=line.IndexOf(':');if(at>=0&&colon>at)return line.Substring(colon+1).Trim();}}catch(Exception){}
            return null;
        }
        void RunWinUtil()
        {
            string saved=SavedWinUtil()??IncludedWinUtil();
            string question;MessageBoxButtons buttons;
            if(saved!=null){
                string version=WinUtilVersion(saved);
                question="Run Chris Titus WinUtil"+(version==null?"":" "+version)+"?\n\n"+saved+"\n\nYes: run this copy (no internet needed).\nNo: download the newest version from GitHub first, then run it.\n\nIt opens in its own administrator PowerShell window. Nothing changes until you choose actions inside WinUtil.";
                buttons=MessageBoxButtons.YesNoCancel;
            }else{
                question="Download and run Chris Titus WinUtil?\n\nThe official winutil.ps1 is downloaded from GitHub ("+PortableTools.WinUtilUrl+"), saved, and run in its own administrator PowerShell window. Internet is needed. Nothing changes until you choose actions inside WinUtil.\n\nTo run a copy you keep (for example on this USB), use Set location… instead.";
                buttons=MessageBoxButtons.YesNo;
            }
            var answer=MessageBox.Show(this,question,"Chris Titus WinUtil",buttons,MessageBoxIcon.Question,saved!=null?MessageBoxDefaultButton.Button1:MessageBoxDefaultButton.Button2);
            if(answer==DialogResult.Cancel||(saved==null&&answer!=DialogResult.Yes))return;
            if(answer==DialogResult.No)saved=null;
            Action<string> start=delegate(string script){
                try{PortableTools.LaunchWinUtil(script);Log("Started Chris Titus WinUtil: "+script);}
                catch(System.ComponentModel.Win32Exception ex){if(ex.NativeErrorCode!=1223)MessageBox.Show(this,"Could not start WinUtil: "+ex.Message);}
                catch(Exception ex){MessageBox.Show(this,"Could not start WinUtil: "+ex.Message);}
            };
            if(saved!=null){start(saved);return;}
            Log("Downloading WinUtil from "+PortableTools.WinUtilUrl+" …");
            System.Threading.Tasks.Task.Run(delegate{
                string script=null,error=null;
                try{script=PortableTools.DownloadWinUtil(PortableTools.WinUtilDownloadPath(AppDomain.CurrentDomain.BaseDirectory));}catch(Exception ex){error=ex.Message;}
                Post(delegate{if(error!=null){Log("WARNING: WinUtil download failed: "+error);MessageBox.Show(this,"WinUtil could not be downloaded: "+error,"Chris Titus WinUtil");}else{Log("Saved WinUtil to "+script);start(script);}});
            });
        }

        void CreateLocalAccountDialog(){CreateLocalAccountDialog(null);}
        internal void CreateLocalAccountDialog(Action<Form> preview)
        {
            using(var form=GuidedRestore.Window(this,"Create a local account",560,430)){
                var layout=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=1,Padding=new Padding(D(20),D(16),D(20),D(8)),AutoScroll=true};layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
                Func<string,Label> text=value=>new Label {Text=value,AutoSize=true,Margin=new Padding(0,D(8),0,D(2))};
                var nameRow=new TableLayoutPanel {ColumnCount=2,AutoSize=true,Dock=DockStyle.Top,Margin=Padding.Empty};nameRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));nameRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
                var name=new TextBox {Name="NewAccountName",Dock=DockStyle.Fill};nameRow.Controls.Add(new Label {Text=Environment.MachineName+"\\",AutoSize=true,Anchor=AnchorStyles.Left},0,0);nameRow.Controls.Add(name,1,0);
                var password=new TextBox {Name="NewAccountPassword",UseSystemPasswordChar=true,Dock=DockStyle.Top};var confirm=new TextBox {Name="NewAccountConfirm",UseSystemPasswordChar=true,Dock=DockStyle.Top};
                var admin=new DarkCheckBox {Name="NewAccountAdmin",Text="Administrator (can install programs and change settings)",AutoSize=true,Margin=new Padding(0,D(10),0,0)};
                var status=new Label {Name="NewAccountStatus",AutoSize=true,Margin=new Padding(0,D(10),0,0),ForeColor=Color.FromArgb(255,150,130)};
                foreach(Control c in new Control[]{text("Username (up to 20 characters)"),nameRow,text("Password"),password,text("Type the password again"),confirm,admin,status})layout.Controls.Add(c);
                var create=new DarkButton {Text="Create account",Width=D(160),Height=D(30),Tag="primary"};var cancel=new DarkButton {Text="Cancel",Width=D(100),Height=D(30),DialogResult=DialogResult.Cancel};
                var footer=new FlowLayoutPanel {Dock=DockStyle.Bottom,Height=D(46),FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(0,D(4),D(12),0)};footer.Controls.Add(create);footer.Controls.Add(cancel);
                form.Controls.Add(layout);form.Controls.Add(footer);form.AcceptButton=create;form.CancelButton=cancel;DarkTheme.Apply(layout);DarkTheme.Apply(footer);
                foreach(var input in new[]{name,password,confirm}){input.BorderStyle=BorderStyle.FixedSingle;input.BackColor=Color.FromArgb(42,48,58);}
                status.MaximumSize=new Size(D(500),0);
                create.Click+=delegate{
                    try{
                        string user=name.Text.Trim();if(user.IndexOf('\\')>=0)throw new IOException("Type only the username; "+Environment.MachineName+"\\ is added for you.");
                        if(password.Text.Length==0||password.Text!=confirm.Text)throw new IOException("Type the same password in both boxes.");
                        RestoreAccounts.CreateLocalAccount(user,password.Text,admin.Checked,"Created with Profile Wizard",Log);
                        password.Clear();confirm.Clear();
                        MessageBox.Show(form,Environment.MachineName+"\\"+user+" was created as "+(admin.Checked?"an administrator":"a standard user")+".\n\nIts profile is made the first time it signs in, or when you restore a backup into it.","Account created");
                        form.DialogResult=DialogResult.OK;
                    }catch(Exception ex){status.Text=ex.Message;}
                };
                if(preview!=null)preview(form);else form.ShowDialog(this);password.Clear();confirm.Clear();
            }
        }
    }
}
