using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Drawing;
using System.Web.Script.Serialization;
namespace ProfileWizard
{
    public sealed class PresetCache
    {
        public List<TransferPreset> Presets {get;set;}
        public PresetCache(){Presets=new List<TransferPreset>();}
        public string Selected {get;set;}
    }
    internal static class TechnicianPresets
    {
        public static string CachePath {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Profile Wizard","presets.json");}}
        public static List<TransferPreset> Defaults(){return new List<TransferPreset>{new TransferPreset {Name="Full migration",Printers=true,Compress=true,Speed=1},new TransferPreset {Name="Basic documents",FoldersOnly=true,Compress=true,Speed=1,Folders=new List<string>{"Desktop","Documents","Downloads","Pictures"}}};}
        public static PresetCache Read(string path)
        {
            if(!File.Exists(path))return new PresetCache();if(new FileInfo(path).Length>1048576)throw new IOException("Preset library is too large.");var cache=new JavaScriptSerializer().Deserialize<PresetCache>(File.ReadAllText(path));if(cache==null||cache.Presets==null)throw new IOException("Invalid preset library.");
            foreach(var p in cache.Presets){Validate(p);}return cache;
        }
        public static void Validate(TransferPreset p)
        {
            if(p==null||String.IsNullOrWhiteSpace(p.Name)||p.Name.Length>100||p.Speed<0||p.Speed>2||(p.Exclusions??"").Length>2000)throw new IOException("Invalid preset name or options.");if(p.Folders!=null)foreach(string path in p.Folders)Migration.Inside(Path.GetTempPath(),path);
        }
        public static void Write(string path,PresetCache cache)
        {
            foreach(var p in cache.Presets)Validate(p);Directory.CreateDirectory(Path.GetDirectoryName(path));string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{File.WriteAllText(temp,new JavaScriptSerializer().Serialize(cache));if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);}finally{if(File.Exists(temp))File.Delete(temp);}
        }
        public static TransferPreset Manage(Form owner,TransferPreset current,string cacheFile=null,Action<Form> preview=null)
        {
            string path=cacheFile??CachePath;PresetCache cache;try{cache=Read(path);}catch(Exception ex){MessageBox.Show(owner,ex.Message+"\nThe existing cache will not be overwritten.","Preset library");return null;}
            var defaults=Defaults();TransferPreset result=null;
            using(var dialog=new Form {Text="Technician presets",Size=new Size(1040,820),MinimumSize=new Size(820,640),Font=new Font(UiTypography.Family,10),StartPosition=FormStartPosition.CenterParent,AutoScaleMode=AutoScaleMode.Dpi}){
                dialog.SuspendLayout();var layout=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(18),ColumnCount=2,RowCount=3};layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,30));layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,70));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,64));layout.RowStyles.Add(new RowStyle(SizeType.Percent,70));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,106));
                var heading=new Label {Text="Your presets are cached for the Windows account running Profile Wizard. Passwords and selected accounts are never saved.",Dock=DockStyle.Fill};layout.Controls.Add(heading,0,0);layout.SetColumnSpan(heading,2);
                var list=new ListBox {Dock=DockStyle.Fill,IntegralHeight=false};layout.Controls.Add(list,0,1);
                var fieldScroll=new Panel {Dock=DockStyle.Fill,AutoScroll=true};var fields=new TableLayoutPanel {Dock=DockStyle.Top,Height=640,ColumnCount=1,RowCount=10,Padding=new Padding(16,0,0,0)};fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));foreach(int h in new[]{28,36,74,40,28,68,28})fields.RowStyles.Add(new RowStyle(SizeType.Absolute,h));fields.RowStyles.Add(new RowStyle(SizeType.Absolute,140));fields.RowStyles.Add(new RowStyle(SizeType.Absolute,40));fields.RowStyles.Add(new RowStyle(SizeType.Absolute,40));
                var name=new TextBox {Dock=DockStyle.Fill,MaxLength=100};var flags=new FlowLayoutPanel {Dock=DockStyle.Fill};var foldersOnly=new DarkCheckBox {Text="Selected folders",AutoSize=true};var printers=new DarkCheckBox {Text="Printers",AutoSize=true};var encrypted=new DarkCheckBox {Text="Password prompt",AutoSize=true};flags.Controls.Add(foldersOnly);flags.Controls.Add(printers);flags.Controls.Add(encrypted);
                var speed=new DarkComboBox {DropDownStyle=ComboBoxStyle.DropDownList,Dock=DockStyle.Fill};speed.Items.AddRange(new object[]{"Fast — no compression","Balanced — fast compression","Smallest — optimal compression"});var speedLabel=new DarkButton {Dock=DockStyle.Fill,Height=34};speed.SelectedIndexChanged+=delegate{speedLabel.Text=Convert.ToString(speed.SelectedItem);};speedLabel.Click+=delegate{speed.SelectedIndex=(speed.SelectedIndex+1)%3;};var excludes=new TextBox {Multiline=true,Dock=DockStyle.Fill,MaxLength=2000};var folders=new TextBox {Multiline=true,Dock=DockStyle.Fill,ScrollBars=ScrollBars.Vertical};var explanation=new Label {Text="Relative folder names, one per line. Missing folders must be reviewed during capture.",Dock=DockStyle.Fill};
                fields.Controls.Add(new Label {Text="Preset name",AutoSize=true},0,0);fields.Controls.Add(name,0,1);fields.Controls.Add(flags,0,2);fields.Controls.Add(speedLabel,0,3);fields.Controls.Add(new Label {Text="Excluded relative paths (; separated)",AutoSize=true},0,4);fields.Controls.Add(excludes,0,5);fields.Controls.Add(new Label {Text="Folders to include",AutoSize=true},0,6);fields.Controls.Add(folders,0,7);fields.Controls.Add(explanation,0,8);fields.Controls.Add(new Label {Text="Built-in presets are saved as a custom copy when edited.",AutoSize=true},0,9);fieldScroll.Controls.Add(fields);layout.Controls.Add(fieldScroll,1,1);
                Action<TransferPreset> show=delegate(TransferPreset p){name.Text=p.Name;foldersOnly.Checked=p.FoldersOnly;printers.Checked=p.Printers;encrypted.Checked=p.Encrypt;speed.SelectedIndex=p.Compress?p.Speed:0;excludes.Text=p.Exclusions??"";folders.Text=String.Join(Environment.NewLine,p.Folders??new List<string>());};
                Func<TransferPreset> edited=delegate{return new TransferPreset {Name=name.Text.Trim(),FoldersOnly=foldersOnly.Checked,Printers=printers.Checked,Encrypt=encrypted.Checked,Compress=speed.SelectedIndex!=0,Speed=Math.Max(0,speed.SelectedIndex),Exclusions=excludes.Text,Folders=folders.Text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).Select(x=>x.Trim()).ToList()};};
                Action populate=delegate{list.Items.Clear();foreach(var p in defaults.Concat(cache.Presets))list.Items.Add(p);};list.SelectedIndexChanged+=delegate{if(list.SelectedItem!=null)show((TransferPreset)list.SelectedItem);};populate();show(current);
                var buttons=new TableLayoutPanel {Dock=DockStyle.Fill,ColumnCount=4,RowCount=2,Margin=Padding.Empty};for(int i=0;i<4;i++)buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,25));for(int i=0;i<2;i++)buttons.RowStyles.Add(new RowStyle(SizeType.Percent,50));int buttonIndex=0;Func<string,Action,Button> button=delegate(string title,Action action){var b=new DarkButton {Text=title=="New from current"?"New preset":title,AutoSize=false,Dock=DockStyle.Fill,Padding=new Padding(6),Margin=new Padding(4,6,4,6)};b.Click+=delegate{try{action();}catch(Exception ex){MessageBox.Show(dialog,ex.Message,"Preset library");}};buttons.Controls.Add(b,buttonIndex%4,buttonIndex/4);buttonIndex++;return b;};
                Action save=delegate{var p=edited();if(defaults.Any(x=>x.Name.Equals(p.Name,StringComparison.OrdinalIgnoreCase)))p.Name+=" (custom)";Validate(p);cache.Presets.RemoveAll(x=>x.Name.Equals(p.Name,StringComparison.OrdinalIgnoreCase));cache.Presets.Add(p);cache.Selected=p.Name;Write(path,cache);populate();list.SelectedItem=p;};
                button("New from current",delegate{show(current);name.Text="My preset";list.ClearSelected();});button("Save changes",save);
                button("Apply / close",delegate{var p=edited();Validate(p);save();result=cache.Presets.First(x=>x.Name==cache.Selected);dialog.DialogResult=DialogResult.OK;});
                button("Delete custom",delegate{var p=list.SelectedItem as TransferPreset;if(p==null||defaults.Contains(p))return;if(MessageBox.Show(dialog,"Remove this cached preset? Export it first if you want a backup.","Remove preset",MessageBoxButtons.YesNo)!=DialogResult.Yes)return;cache.Presets.Remove(p);if(cache.Selected==p.Name)cache.Selected=null;Write(path,cache);populate();show(current);});
                button("Import…",delegate{using(var file=new OpenFileDialog {Filter="Transfer preset (*.json)|*.json",InitialDirectory=AppDomain.CurrentDomain.BaseDirectory})if(file.ShowDialog(dialog)==DialogResult.OK){var p=ReliabilityTools.LoadPreset(file.FileName);Validate(p);show(p);save();}});
                button("Export…",delegate{var p=edited();Validate(p);using(var file=new SaveFileDialog {Filter="Transfer preset (*.json)|*.json",FileName="transfer-preset.json",InitialDirectory=AppDomain.CurrentDomain.BaseDirectory})if(file.ShowDialog(dialog)==DialogResult.OK)ReliabilityTools.SavePreset(file.FileName,p);});button("Cancel",delegate{dialog.DialogResult=DialogResult.Cancel;});layout.Controls.Add(buttons,0,2);layout.SetColumnSpan(buttons,2);dialog.Controls.Add(layout);DarkTheme.Apply(dialog);foreach(var text in new[]{name,excludes,folders}){text.BackColor=Color.FromArgb(42,48,58);text.ForeColor=Color.White;text.BorderStyle=BorderStyle.FixedSingle;}dialog.ResumeLayout(true);dialog.MinimumSize=new Size(820*dialog.DeviceDpi/96,640*dialog.DeviceDpi/96);dialog.Size=new Size(1040*dialog.DeviceDpi/96,900*dialog.DeviceDpi/96);Action fit=delegate{var area=Screen.FromControl(dialog).WorkingArea;dialog.MinimumSize=new Size(Math.Min(dialog.MinimumSize.Width,area.Width-24),Math.Min(dialog.MinimumSize.Height,area.Height-24));dialog.Size=new Size(Math.Min(dialog.Width,area.Width-24),Math.Min(dialog.Height,area.Height-24));};fit();dialog.Shown+=delegate{fit();};if(preview!=null)preview(dialog);else dialog.ShowDialog(owner);
            }return result;
        }
    }
}
