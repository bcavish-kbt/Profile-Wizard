using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
namespace ProfileWizard
{
    internal sealed class AwakeLease : IDisposable
    {
        [DllImport("kernel32.dll",SetLastError=true)]static extern uint SetThreadExecutionState(uint flags);
        bool active;
        readonly Func<uint,uint> request;
        public AwakeLease(Action<string> log):this(log,SetThreadExecutionState){}
        internal AwakeLease(Action<string> log,Func<uint,uint> request)
        {
            this.request=request;
            // Continuous | SystemRequired | DisplayRequired. This is thread-scoped;
            // acquisition and release both happen inside the operation's worker.
            active=request(0x80000003)!=0;
            if(active)log("Windows system/display stay-awake request active for this operation; normal idle timeouts resume when the worker exits.");
            else{active=request(0x80000001)!=0;log(active?"WARNING: Windows rejected the display request; system idle sleep is prevented, but the display may turn off.":"WARNING: Windows did not accept the temporary system/display stay-awake request.");}
        }
        public void Dispose(){if(active){request(0x80000000);active=false;}}
    }
    public sealed class TransferPreset
    {
        public string Name {get;set;}
        public bool FoldersOnly {get;set;}
        public bool Printers {get;set;}
        public bool Compress {get;set;}
        public int Speed {get;set;}
        public bool Encrypt {get;set;}
        public string Exclusions {get;set;}
        public List<string> Folders {get;set;}
        public override string ToString(){return Name;}
    }
    internal static class ReliabilityTools
    {
        internal static string PresetPath {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Profile Wizard","transfer-preset.json");}}
        public static void SavePreset(string path,TransferPreset preset){if(preset.Speed<0||preset.Speed>2)throw new IOException("Unknown compression mode.");Directory.CreateDirectory(Path.GetDirectoryName(path));File.WriteAllText(path,new JavaScriptSerializer().Serialize(preset),new UTF8Encoding(false));}
        public static TransferPreset LoadPreset(string path){if(new FileInfo(path).Length>65536)throw new IOException("Preset is too large.");var p=new JavaScriptSerializer().Deserialize<TransferPreset>(File.ReadAllText(path));if(p==null||p.Speed<0||p.Speed>2)throw new IOException("Invalid transfer preset.");if(p.Folders!=null)foreach(var f in p.Folders)Migration.Inside(Path.GetTempPath(),f);return p;}
        public static string RestorePreview(Package package,Dictionary<string,string> actions,Dictionary<string,string> mappings,List<Profile> targets)
        {
            if(package==null||!package.Complete)throw new IOException("Only a complete inspected package can be restored.");
            var text=new StringBuilder("RESTORE PLAN — review before continuing\r\n\r\n");long total=0;var used=new HashSet<string>();
            foreach(var record in package.Profiles){string mode;if(!actions.TryGetValue(record.Profile.Sid,out mode)||mode=="Skip"){text.AppendLine(record.Profile.Account+" — Skip");continue;}
                string sid=mappings.ContainsKey(record.Profile.Sid)?mappings[record.Profile.Sid]:record.Profile.Sid;var target=targets.FirstOrDefault(p=>p.Sid==sid&&!p.Special&&!p.Loaded);if(target==null)throw new IOException("Destination is unavailable or signed in: "+record.Profile.Account);if(!used.Add(sid))throw new IOException("Two sources cannot restore into the same destination.");
                if(mode!="Merge"&&mode!="Replace")throw new IOException("Unknown restore action.");if(mode=="Replace"&&(package.FoldersOnly||sid!=record.Profile.Sid||!String.Equals(Path.GetFullPath(record.Profile.Path),Path.GetFullPath(target.Path),StringComparison.OrdinalIgnoreCase)))throw new IOException("Replace requires a full package, matching identity and matching profile path. Use Merge instead.");
                long bytes=record.Files.Sum(f=>f.Length);total=checked(total+bytes);text.AppendLine(record.Profile.Account+" → "+target.Account+"\r\n  "+target.Path+"\r\n  "+mode+" · "+record.Files.Count+" files · "+(bytes/1000000000.0).ToString("N2")+" GB source data");
                text.AppendLine(mode=="Merge"?"  Keeps newer destination files and destination registry hives. Overwritten files are retained for manual recovery.":"  Moves the existing profile aside; restores source files and hives. Settings compatibility is not guaranteed.");
            }
            text.AppendLine("\r\nSource data selected: "+(total/1000000000.0).ToString("N2")+" GB. This is an upper-bound copy estimate, not a prediction of files that will overwrite. Destination space is checked again before changes.\r\nApplications must be closed and users must remain signed out. Recovery is manual using retained original data.");return text.ToString();
        }
        // Review text is plain text with a little markup so long reviews stay readable:
        // "## Heading" starts a section, "- item" is a bullet, a blank line is a gap, anything else is a paragraph.
        internal static RichTextBox Formatted(string content)
        {
            var box=new RichTextBox {Name="ReviewText",ReadOnly=true,Dock=DockStyle.Fill,BorderStyle=BorderStyle.None,BackColor=DarkTheme.Background,ForeColor=DarkTheme.Text,ScrollBars=RichTextBoxScrollBars.Vertical,DetectUrls=false,Font=new Font(UiTypography.Family,10.5f)};
            box.Text=PlainText(content);
            var raw=(content??"").Replace("\r\n","\n").Replace('\r','\n').Split('\n');
            using(var heading=new Font(UiTypography.Family,12,FontStyle.Bold)){
                int offset=0;
                foreach(string line in raw){
                    int length=line.StartsWith("## ")||line.StartsWith("- ")?line.Length-(line.StartsWith("## ")?3:2):line.Length;
                    box.Select(offset,length);
                    if(line.StartsWith("## ")){box.SelectionFont=heading;box.SelectionColor=Color.FromArgb(120,220,255);}
                    else if(line.StartsWith("- ")){box.SelectionBullet=true;box.SelectionIndent=18;box.SelectionHangingIndent=14;}
                    offset+=length+1;
                }
            }
            box.Select(0,0);return box;
        }
        // The visible text: markers removed, one "\n" per line (RichTextBox counts a line break as one character).
        internal static string PlainText(string content)
        {
            var lines=(content??"").Replace("\r\n","\n").Replace('\r','\n').Split('\n');
            return String.Join("\n",lines.Select(l=>l.StartsWith("## ")?l.Substring(3):l.StartsWith("- ")?l.Substring(2):l));
        }
        public static bool Review(Form owner,string title,string content,bool confirm,Action<Form> preview=null)
        {
            using(var dialog=new Form {Text=title,Size=new Size(760,580),StartPosition=FormStartPosition.CenterParent,Font=new Font(UiTypography.Family,10),AutoScaleMode=AutoScaleMode.Dpi}){
                var text=Formatted(content);var buttons=new FlowLayoutPanel {Dock=DockStyle.Bottom,Height=48,FlowDirection=FlowDirection.RightToLeft};
                var close=new DarkButton {Text=confirm?"Cancel":"Close",Width=110,Height=36,DialogResult=DialogResult.Cancel};buttons.Controls.Add(close);if(confirm)buttons.Controls.Add(new DarkButton {Text="Continue",Width=130,Height=36,DialogResult=DialogResult.OK,Tag="primary"});var holder=new Panel {Dock=DockStyle.Fill,Padding=new Padding(18,14,8,8)};holder.Controls.Add(text);dialog.Controls.Add(holder);dialog.Controls.Add(buttons);dialog.CancelButton=close;DarkTheme.Apply(dialog);UiTypography.SizeDialog(dialog,820,620,620,460);if(preview!=null){preview(dialog);return false;}return dialog.ShowDialog(owner)==DialogResult.OK;
            }
        }
    }
    internal sealed class RecoveryItem
    {
        public string Path,State;public bool Package,Complete,CanRepairPrinters,RepairPrinters;
        public override string ToString(){return State+" — "+Path;}
    }
    internal static class RecoveryAssistant
    {
        public static List<RecoveryItem> Scan(string root)
        {
            var result=new List<RecoveryItem>();Migration.EnsureNoLinks(root,root);
            foreach(string folder in Directory.GetDirectories(root)){
                if((File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)continue;string name=Path.GetFileName(folder);string package=folder;
                if(PackageLease.IsStagingName(name))package=Path.Combine(folder,"package");
                if(File.Exists(Path.Combine(package,"manifest.json"))){try{var p=Migration.Read(package);result.Add(new RecoveryItem {Path=package,State=p.Complete?"Ready for verification / repacking":"Incomplete capture — recapture required",Package=true,Complete=p.Complete,CanRepairPrinters=Migration.PrinterOnlyFailure(p)||(p.Complete&&p.Warnings!=null&&p.Warnings.Any(w=>w.StartsWith("Printer export:",StringComparison.Ordinal)))});}catch(Exception ex){result.Add(new RecoveryItem {Path=package,State="Unreadable manifest: "+ex.Message});}}
                else if(Migration.IsRetainedName(name))result.Add(new RecoveryItem {Path=folder,State="Retained original profile — manual recovery"});
            }
            foreach(string file in Directory.GetFiles(root)){string ext=Path.GetExtension(file);if(ext==".partial"||file.EndsWith(".pw-partial",StringComparison.OrdinalIgnoreCase))result.Add(new RecoveryItem {Path=file,State="Unpublished partial — retry delivery with original local backup"});}
            return result;
        }
        public static RecoveryItem Choose(Form owner,string initial,Action<Form> preview=null)
        {
            using(var dialog=new Form {Text="Recovery assistant",Size=new Size(860,480),StartPosition=FormStartPosition.CenterParent,Font=new Font(UiTypography.Family,10)}){
                var list=new ListBox {Dock=DockStyle.Fill,HorizontalScrollbar=true};var header=new Label {Text="Choose a backup parent folder or C:\\Users to inspect retained work. Nothing is deleted or restored automatically.",Dock=DockStyle.Top,Height=48};var buttons=new FlowLayoutPanel {Dock=DockStyle.Bottom,Height=100,AutoScroll=true};RecoveryItem chosen=null;
                Action<string> scan=delegate(string root){try{list.Items.Clear();foreach(var item in Scan(root))list.Items.Add(item);header.Text=root+" — "+list.Items.Count+" recovery items. Incomplete captures cannot be restored.";}catch(Exception ex){MessageBox.Show(dialog,ex.Message,"Could not inspect folder");}};
                var browse=new DarkButton {Text="Choose folder…",Width=150,Height=38};browse.Click+=delegate{using(var folder=new FolderBrowserDialog {SelectedPath=initial})if(folder.ShowDialog(dialog)==DialogResult.OK)scan(folder.SelectedPath);};buttons.Controls.Add(browse);
                var open=new DarkButton {Text="Open location",Width=145,Height=38};open.Click+=delegate{var item=list.SelectedItem as RecoveryItem;if(item!=null)System.Diagnostics.Process.Start("explorer.exe",Migration.Quote(Directory.Exists(item.Path)?item.Path:Path.GetDirectoryName(item.Path)));};buttons.Controls.Add(open);
                var use=new DarkButton {Text="Inspect package",Width=160,Height=38};use.Click+=delegate{chosen=list.SelectedItem as RecoveryItem;if(chosen==null||!chosen.Package){MessageBox.Show(dialog,"Select a package folder. Original profile data must be recovered manually.");return;}dialog.DialogResult=DialogResult.OK;};buttons.Controls.Add(use);
                var repair=new DarkButton {Text="Repair printer capture",Width=185,Height=38,Enabled=false};list.SelectedIndexChanged+=delegate{var item=list.SelectedItem as RecoveryItem;repair.Enabled=item!=null&&item.CanRepairPrinters;};repair.Click+=delegate{chosen=list.SelectedItem as RecoveryItem;if(chosen==null||!chosen.CanRepairPrinters)return;chosen.RepairPrinters=true;dialog.DialogResult=DialogResult.OK;};buttons.Controls.Add(repair); var close=new DarkButton {Text="Close",Width=100,Height=38,DialogResult=DialogResult.Cancel};buttons.Controls.Add(close);dialog.Controls.Add(list);dialog.Controls.Add(header);dialog.Controls.Add(buttons);dialog.CancelButton=close;DarkTheme.Apply(dialog);if(preview==null&&Directory.Exists(initial))scan(initial);UiTypography.SizeDialog(dialog,820,620,620,460);if(preview!=null){preview(dialog);return null;}return dialog.ShowDialog(owner)==DialogResult.OK?chosen:null;
            }
        }
    }
}
