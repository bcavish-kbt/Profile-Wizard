using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
namespace ProfileWizard
{
    sealed class FolderSelection : Form
    {
        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
        readonly Dictionary<string, ProfilePicker> lists = new Dictionary<string, ProfilePicker>();
        readonly List<Profile> users;
        readonly ComboBox account = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
        readonly Label accountName = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, AutoEllipsis = true };
        readonly Label location = new Label { Dock = DockStyle.Fill, AutoEllipsis = true, Tag = "secondary" };
        readonly Label summary = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        readonly Panel body = new Panel { Dock = DockStyle.Fill };
        readonly Button accept;
        readonly Font folderFont = new Font(UiTypography.Family, 11);
        public Dictionary<string, List<string>> Selection { get; private set; }
        public FolderSelection(List<Profile> profiles,List<string> initial=null)
        {
            SuspendLayout();users = profiles; Text = "Choose folders"; Size = new Size(760,650); MinimumSize = new Size(640,520);
            StartPosition = FormStartPosition.CenterParent; FormBorderStyle = FormBorderStyle.Sizable; AutoScaleMode = AutoScaleMode.Dpi; Font = new Font(UiTypography.Family,10);
            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(24), ColumnCount = 1, RowCount = 8 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100)); foreach (int h in new[] {44,36,44,28}) layout.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            foreach (int h in new[] {84,30,48}) layout.RowStyles.Add(new RowStyle(SizeType.Absolute,h));
            var header = new Panel { Dock = DockStyle.Fill };
            var title = new Label { Text = "Choose folders", Font = new Font(UiTypography.Family,16), AutoSize = true };
            var close = ActionButton("×",delegate { DialogResult = DialogResult.Cancel; }); close.Dock = DockStyle.Right; close.Width = 42; close.AutoSize = false;close.Visible=false;
            header.Controls.Add(title); header.Controls.Add(close); layout.Controls.Add(header,0,0);
            MouseEventHandler drag = delegate(object sender, MouseEventArgs e) { if(e.Button == MouseButtons.Left) { ReleaseCapture(); SendMessage(Handle,0xA1,new IntPtr(2),IntPtr.Zero); } }; header.MouseDown += drag; title.MouseDown += drag;
            layout.Controls.Add(new Label {Text="Select what to copy. All contents of checked folders are included.",Dock=DockStyle.Fill,Tag="secondary"},0,1);
            var userRow = new TableLayoutPanel { Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=Padding.Empty };
            userRow.RowStyles.Add(new RowStyle(SizeType.Percent,100)); userRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,70)); userRow.RowStyles.Add(new RowStyle(SizeType.Percent,100)); userRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            userRow.Controls.Add(new Label {Text="Account",AutoSize=true,Padding=new Padding(0,6,0,0)},0,0);
            var switcher=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,Margin=Padding.Empty}; switcher.RowStyles.Add(new RowStyle(SizeType.Percent,100)); switcher.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,44));switcher.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));switcher.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,44));
            var previous=ActionButton("‹",delegate {if(account.SelectedIndex>0)account.SelectedIndex--;});previous.Width=36;
            var following=ActionButton("›",delegate {if(account.SelectedIndex<users.Count-1)account.SelectedIndex++;});following.Width=36;
            switcher.Controls.Add(previous,0,0);switcher.Controls.Add(accountName,1,0);switcher.Controls.Add(following,2,0);
            userRow.Controls.Add(switcher,1,0);layout.Controls.Add(userRow,0,2);layout.Controls.Add(location,0,3);
            var card=new RoundedCard {Dock=DockStyle.Fill,Padding=new Padding(8),Margin=Padding.Empty}; card.Controls.Add(body); layout.Controls.Add(card,0,4);
            foreach(var user in users)
            {
                var list=new ProfilePicker {Dock=DockStyle.Fill,CheckOnClick=true,IntegralHeight=false,DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=44,Visible=false};
                foreach(string path in Directory.GetDirectories(Migration.Fs(user.Path)).OrderBy(p=>p)) if((File.GetAttributes(path)&FileAttributes.ReparsePoint)==0) list.Items.Add(Path.GetFileName(path));
                if(initial!=null)foreach(string name in initial){string candidate=Migration.Inside(user.Path,name);if(!Directory.Exists(candidate))continue;Migration.EnsureNoLinks(user.Path,candidate);if(!list.Items.Contains(name))list.Items.Add(name);list.SetItemChecked(list.Items.IndexOf(name),true);} list.DrawItem+=DrawFolder; list.ChecksChanged+=delegate {UpdateSummary();}; lists.Add(user.Sid,list); body.Controls.Add(list); account.Items.Add(user.Account);
            }
            account.SelectedIndexChanged+=delegate {foreach(var list in lists.Values) list.Visible=false; if(account.SelectedIndex>=0) {CurrentList.Visible=true; CurrentList.BringToFront(); location.Text=users[account.SelectedIndex].Path; accountName.Text=Path.GetFileName(users[account.SelectedIndex].Account.Replace('\\','/'))+"   ("+(account.SelectedIndex+1)+" / "+users.Count+")";previous.Enabled=account.SelectedIndex>0;following.Enabled=account.SelectedIndex<users.Count-1;} };
            var tools=new FlowLayoutPanel {Dock=DockStyle.Fill,WrapContents=true}; tools.Controls.Add(ActionButton("Add subfolder…",AddSubfolder)); tools.Controls.Add(ActionButton("Select all",delegate {SetChecks(true);})); tools.Controls.Add(ActionButton("Clear",delegate {SetChecks(false);})); tools.AutoScroll=true;tools.Controls.Add(ActionButton("Essentials",delegate {for(int i=0;i<CurrentList.Items.Count;i++)CurrentList.SetItemChecked(i,new[]{"Desktop","Documents","Downloads","Pictures"}.Contains(Convert.ToString(CurrentList.Items[i]),StringComparer.OrdinalIgnoreCase));}));
            tools.Controls.Add(ActionButton("Save preset",delegate {var preset=CurrentList.CheckedItems.Cast<string>().ToArray();Directory.CreateDirectory(Path.GetDirectoryName(PresetPath));File.WriteAllLines(PresetPath,preset);MessageBox.Show(this,"Folder-name preset saved for future transfers.");}));
            tools.Controls.Add(ActionButton("Load preset",delegate {if(!File.Exists(PresetPath))return;var preset=File.ReadAllLines(PresetPath);for(int i=0;i<CurrentList.Items.Count;i++)CurrentList.SetItemChecked(i,preset.Contains(Convert.ToString(CurrentList.Items[i]),StringComparer.OrdinalIgnoreCase));}));layout.Controls.Add(tools,0,5); layout.Controls.Add(summary,0,6);
            var footer=new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft,WrapContents=false};
            accept=ActionButton("Use selected folders",delegate {Selection=lists.ToDictionary(p=>p.Key,p=>p.Value.CheckedItems.Cast<string>().ToList()); DialogResult=DialogResult.OK;}); accept.Tag="primary"; accept.AutoSize=false; accept.Width=204;
            var cancel=ActionButton("Cancel",delegate {DialogResult=DialogResult.Cancel;}); cancel.DialogResult=DialogResult.Cancel; footer.Controls.Add(accept); footer.Controls.Add(cancel); layout.Controls.Add(footer,0,7); Controls.Add(layout); CancelButton=cancel;
            DarkTheme.Apply(this); if(users.Count>0) account.SelectedIndex=0; UpdateSummary();
            ResumeLayout(true);MinimumSize=new Size(640*DeviceDpi/96,560*DeviceDpi/96);Size=new Size(800*DeviceDpi/96,740*DeviceDpi/96);Action fit=delegate {var bounds=Screen.FromControl(this).WorkingArea;MinimumSize=new Size(Math.Min(MinimumSize.Width,bounds.Width-24),Math.Min(MinimumSize.Height,bounds.Height-24));Size=new Size(Math.Min(Width,bounds.Width-24),Math.Min(Height,bounds.Height-24));};fit();Shown+=delegate{fit();};
        }
        static string PresetPath {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Profile Wizard","folder-preset.txt");}}
        ProfilePicker CurrentList {get {return lists[users[account.SelectedIndex].Sid];}}
        static Button ActionButton(string text,Action action) {var button=new DarkButton {Text=text,AutoSize=false,Width=130,Height=30,Padding=new Padding(6,3,6,3),Margin=new Padding(0,5,8,3)}; button.Click+=delegate {action();}; return button;}
        void SetChecks(bool value) {if(account.SelectedIndex<0)return; for(int i=0;i<CurrentList.Items.Count;i++)CurrentList.SetItemChecked(i,value);}
        void UpdateSummary() {int count=lists.Values.Sum(l=>l.CheckedItems.Count),remaining=lists.Values.Count(l=>l.CheckedItems.Count==0); summary.Text=count+" folders selected"+(remaining>0?" · Choose folders for "+remaining+" more account(s)":" · Ready to transfer"); accept.Enabled=users.Count>0&&remaining==0;}
        void AddSubfolder()
        {
            if(account.SelectedIndex<0)return; var user=users[account.SelectedIndex];
            using(var browser=new FolderBrowserDialog {Description="Choose a subfolder inside "+user.Path,SelectedPath=user.Path,ShowNewFolderButton=false})
            {
                if(browser.ShowDialog(this)!=DialogResult.OK)return;
                string root=Path.GetFullPath(user.Path).TrimEnd('\\')+"\\", folder=Path.GetFullPath(browser.SelectedPath);
                if(!folder.StartsWith(root,StringComparison.OrdinalIgnoreCase)) {MessageBox.Show(this,"Choose a folder inside this user's profile.");return;}
                string relative=folder.Substring(root.Length); try {Migration.Inside(user.Path,relative);} catch(Exception ex) {MessageBox.Show(this,ex.Message);return;}
                int index=CurrentList.Items.IndexOf(relative);if(index<0)index=CurrentList.Items.Add(relative);CurrentList.SetItemChecked(index,true);CurrentList.SelectedIndex=index;
            }
        }
        void DrawFolder(object sender,DrawItemEventArgs e)
        {
            var list=(ProfilePicker)sender;if(e.Index<0)return;bool check=list.GetItemChecked(e.Index); e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using(var fill=new SolidBrush((e.State&DrawItemState.Selected)!=0?DarkTheme.Surface:DarkTheme.Input))e.Graphics.FillRectangle(fill,e.Bounds);
            Func<int,int> px=n=>n*DeviceDpi/96;var box=new Rectangle(e.Bounds.Left+px(12),e.Bounds.Top+px(13),px(18),px(18));
            using(var shape=RoundedCard.Shape(box,5)) {using(var fill=new SolidBrush(check?DarkTheme.Accent:DarkTheme.Input))e.Graphics.FillPath(fill,shape);using(var pen=new Pen(check?DarkTheme.Accent:DarkTheme.Muted))e.Graphics.DrawPath(pen,shape);}
            if(check)using(var pen=new Pen(Color.Black,2f*DeviceDpi/96f)) {e.Graphics.DrawLine(pen,box.Left+px(4),box.Top+px(9),box.Left+px(8),box.Top+px(13));e.Graphics.DrawLine(pen,box.Left+px(8),box.Top+px(13),box.Left+px(15),box.Top+px(5));}
            TextRenderer.DrawText(e.Graphics,Convert.ToString(list.Items[e.Index]),folderFont,new Rectangle(e.Bounds.Left+px(46),e.Bounds.Top,e.Bounds.Width-px(60),e.Bounds.Height),DarkTheme.Text,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
            using(var pen=new Pen(DarkTheme.Border))e.Graphics.DrawLine(pen,e.Bounds.Left+px(46),e.Bounds.Bottom-1,e.Bounds.Right-14,e.Bounds.Bottom-1);if((e.State&DrawItemState.Focus)!=0)e.DrawFocusRectangle();
        }
        protected override void Dispose(bool disposing) {if(disposing)folderFont.Dispose();base.Dispose(disposing);}
    }
}
