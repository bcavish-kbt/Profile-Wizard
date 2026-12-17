using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.Win32;
namespace ProfileWizard
{
    internal sealed class ApplicationTransferDialog:Form
    {
        internal ApplicationSnapshot SelectedSource {get{return source;}}
        ApplicationSnapshot source,destination;readonly TextBox profile=new TextBox {Dock=DockStyle.Fill};
        readonly Label status=new Label {Dock=DockStyle.Fill,AutoSize=true};readonly TextBox notes=new TextBox {Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical};
        readonly DataGridView apps=Grid(),shortcuts=Grid(),packages=Grid();readonly FlowLayoutPanel actions=new FlowLayoutPanel {Dock=DockStyle.Fill,AutoSize=true,WrapContents=true};bool busy;
        static DataGridView Grid(){return new DataGridView {Dock=DockStyle.Fill,ReadOnly=true,AllowUserToAddRows=false,AllowUserToDeleteRows=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,SelectionMode=DataGridViewSelectionMode.FullRowSelect,MultiSelect=false,RowHeadersVisible=false};}
        internal ApplicationTransferDialog(ApplicationSnapshot expected,string profileRoot)
        {
            source=expected;Text="Applications — inventory and reinstall";StartPosition=FormStartPosition.CenterParent;Font=new Font(UiTypography.Family,10);profile.Text=Directory.Exists(profileRoot)?profileRoot:Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var layout=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(14),ColumnCount=1,RowCount=5};layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,40));layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,70));
            actions.Controls.Add(Make("Scan this PC",Scan));
            actions.Controls.Add(ActionMenus.Create("App list ▾","ApplicationListMenu",ActionMenus.Item("Open source app list…",LoadList,()=>!busy),ActionMenus.Item("Export this PC's app list…",Export,()=>!busy),ActionMenus.Item("Open WinGet export…",LoadWinget,()=>!busy)));
            actions.Controls.Add(ActionMenus.Create("Install ▾","ApplicationInstallMenu",ActionMenus.Item("Install selected WinGet package…",InstallPackage,()=>!busy),ActionMenus.Item("Run signed vendor installer…",InstallVendor,()=>!busy)));
            actions.Controls.Add(Make("Close",Close));layout.Controls.Add(actions,0,0);
            var folder=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=2};folder.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));folder.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));folder.Controls.Add(new Label {Text="Profile for shortcut checks",AutoSize=true,Margin=new Padding(0,0,12,0)},0,0);folder.Controls.Add(profile,1,0);layout.Controls.Add(folder,0,1);layout.Controls.Add(status,0,2);
            var tabs=new TabControl {Dock=DockStyle.Fill,DrawMode=TabDrawMode.OwnerDrawFixed};foreach(var pair in new[]{new {Name="Applications",Grid=apps},new {Name="Shortcut targets",Grid=shortcuts},new {Name="WinGet reinstall IDs",Grid=packages}}){var tab=new TabPage(pair.Name);tab.Controls.Add(pair.Grid);tabs.TabPages.Add(tab);}tabs.DrawItem+=delegate(object sender,DrawItemEventArgs e){using(var brush=new SolidBrush(DarkTheme.Surface))e.Graphics.FillRectangle(brush,e.Bounds);TextRenderer.DrawText(e.Graphics,tabs.TabPages[e.Index].Text,Font,e.Bounds,DarkTheme.Text,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);};layout.Controls.Add(tabs,0,3);layout.Controls.Add(notes,0,4);Controls.Add(layout);DarkTheme.Apply(this);UiTypography.SizeDialog(this,1080,720,720,480);
            Shown+=delegate{Scan();};
        }
        static Button Make(string text,Action action){var button=new DarkButton {Text=text,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Font=new Font(UiTypography.Family,10),Padding=new Padding(10,5,10,5),Margin=new Padding(0,0,8,8)};button.Click+=delegate{action();};return button;}
        Profile SelectedProfile()
        {
            string path=Path.GetFullPath(profile.Text);using(var list=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList"))foreach(string sid in list.GetSubKeyNames())using(var key=list.OpenSubKey(sid)){if(String.Equals(Environment.ExpandEnvironmentVariables(Convert.ToString(key.GetValue("ProfileImagePath"))),path,StringComparison.OrdinalIgnoreCase))return new Profile {Path=path,Sid=sid,Account=Path.GetFileName(path)};}
            throw new IOException("Choose a profile folder registered on this PC.");
        }
        void Run<T>(Func<T> action,Action<T> done)
        {
            if(busy)return;busy=true;actions.Enabled=false;status.Text="Reading application information…";var worker=new BackgroundWorker();worker.DoWork+=delegate(object sender,DoWorkEventArgs e){e.Result=action();};worker.RunWorkerCompleted+=delegate(object sender,RunWorkerCompletedEventArgs e){busy=false;if(IsDisposed)return;actions.Enabled=true;if(e.Error!=null){status.Text="Could not finish: "+e.Error.Message;return;}done((T)e.Result);};worker.RunWorkerAsync();
        }
        void Scan(){try{var selected=SelectedProfile();Run(()=>ApplicationTransfer.Capture(new[]{selected}),value=>{destination=value;Render();});}catch(Exception ex){MessageBox.Show(this,ex.Message);}}
        void Render()
        {
            if(destination==null)return;var expected=source??destination;
            status.Text=source==null?"Current PC inventory only. Open a source app list to compare missing installations.":"Source: "+source.Computer+" → destination: "+Environment.MachineName+". Registration/target checks do not prove an app launches.";
            apps.DataSource=expected.Applications.Select(a=>new {Application=a.Name,SourceVersion=a.Version,Publisher=a.Publisher,SourceScope=a.Scope,Destination=ApplicationTransfer.RegistrationStatus(a,destination.Applications)}).ToList();
            shortcuts.DataSource=destination.Shortcuts.Select(a=>new {Shortcut=a.Name,Folder=a.Location,Target=a.Target,Result=a.Status}).ToList();
            packages.DataSource=expected.Reinstall.Select(a=>new {PackageId=a.Id,Source=a.Source,Action="Select this row, then Install → selected package"}).ToList();
            notes.Text=String.Join(Environment.NewLine,expected.Notes.Concat(destination==expected?Enumerable.Empty<string>():destination.Notes).Distinct())+Environment.NewLine+"Program Files installations require installers. Portable/profile-local programs may already be in profile data. WinGet installs are reviewed interactively; licenses and unsupported packages may require vendor setup. No app is installed by scanning or loading a list.";
        }
        void LoadList(){using(var dialog=new OpenFileDialog {Filter="Profile Wizard application list|*.pwapps.json|JSON|*.json"})if(dialog.ShowDialog(this)==DialogResult.OK){string path=dialog.FileName;Run(()=>ApplicationTransfer.Read(path),value=>{source=value;Render();});}}
        void LoadWinget(){using(var dialog=new OpenFileDialog {Filter="WinGet export|*.json"})if(dialog.ShowDialog(this)==DialogResult.OK){string path=dialog.FileName;Run(()=>ApplicationTransfer.ReadWinget(path),value=>{if(source==null)source=new ApplicationSnapshot {Computer="WinGet source export"};source.Reinstall=value;Render();});}}
        void Export()
        {
            try{var selected=SelectedProfile();using(var dialog=new SaveFileDialog {Filter="Application transfer list|*.pwapps.json",FileName=Environment.MachineName+"-applications.pwapps.json"})if(dialog.ShowDialog(this)==DialogResult.OK){
                string output=dialog.FileName;bool include=MessageBox.Show(this,"Include WinGet reinstall IDs? WinGet opens interactively so you can review any source agreements. Applications it cannot match remain in the inventory for manual vendor installation.","Export application list",MessageBoxButtons.YesNo,MessageBoxIcon.Question)==DialogResult.Yes;
                Run(delegate{var captured=ApplicationTransfer.Capture(new[]{selected});if(include){string temporary=Path.Combine(Path.GetTempPath(),"ProfileWizard-apps-"+Guid.NewGuid().ToString("N")+".json");try{var info=new ProcessStartInfo(ApplicationTransfer.Winget(),"export --output "+Migration.Quote(temporary)) {UseShellExecute=true};using(var process=Process.Start(info)){process.WaitForExit();if(process.ExitCode!=0)throw new IOException("WinGet export exited "+process.ExitCode);}captured.Reinstall=ApplicationTransfer.ReadWinget(temporary);}catch(Exception ex){captured.Notes.Add("WinGet IDs unavailable: "+ex.Message);}finally{try{File.Delete(temporary);}catch(IOException){}}}File.WriteAllText(output,ApplicationTransfer.Serialize(captured),new System.Text.UTF8Encoding(false));return captured;},value=>{source=value;Render();status.Text="Saved app list: "+output+". Transfer this small file to the destination PC.";});
            }}catch(Exception ex){MessageBox.Show(this,ex.Message);}
        }
        void InstallPackage()
        {
            try{var expected=source??destination;if(expected==null||packages.CurrentRow==null)throw new IOException("Open a source app list or WinGet export and select a row on WinGet reinstall IDs.");var item=expected.Reinstall[packages.CurrentRow.Index];var info=ApplicationTransfer.InstallCommand(ApplicationTransfer.Winget(),item,true);
                if(MessageBox.Show(this,"Install "+item.Id+" from "+item.Source+" on "+Environment.MachineName+"?\n\nWinGet opens interactively. Machine-wide scope is requested for desktop packages. Store installs use the current Windows account. Complete any vendor/license prompts yourself. This does not transfer source licenses or prove the app will launch.","Review application installation",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning)!=DialogResult.OK)return;
                Process.Start(info);status.Text="Installer launched. Complete it in its window, then Scan this PC again. No completion is assumed.";
            }catch(Exception ex){MessageBox.Show(this,ex.Message,"Application installation");}
        }
        void InstallVendor()
        {
            using(var dialog=new OpenFileDialog {Filter="Signed vendor installer|*.exe;*.msi"})if(dialog.ShowDialog(this)==DialogResult.OK)try{
                var info=ApplicationTransfer.InstallerCommand(dialog.FileName);string hash=Migration.Hash(dialog.FileName);
                if(MessageBox.Show(this,"Launch the selected signed installer?\n\n"+dialog.FileName+"\nSHA-256: "+hash+"\n\nIt runs as the current account. Choose all-users installation when needed, review vendor prompts, then rescan. A valid signature does not establish suitability for this app.","Review vendor installer",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning)!=DialogResult.OK)return;
                Process.Start(info);status.Text="Vendor installer launched; complete it, then scan again. No completion is assumed.";
            }catch(Exception ex){MessageBox.Show(this,ex.Message,"Application installation");}
        }
    }
}
