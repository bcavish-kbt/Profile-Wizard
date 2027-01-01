using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Collections.Generic;
using ProfileWizard;

static class ProfileLayoutTests
{
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window,int message,IntPtr w,IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
    static object Field(MainForm form,string name){return typeof(MainForm).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);}
    static void Check(bool value,string message){if(!value)throw new Exception(message);Console.WriteLine("PASS "+message);}
    static void VisibleBounds(Control control,string name){var bounds=control.RectangleToScreen(control.ClientRectangle);for(var p=control.Parent;p!=null;p=p.Parent)Check(p.RectangleToScreen(p.ClientRectangle).Contains(bounds),name+" stays within "+p.GetType().Name);}
    [STAThread] static void Main()
    {
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        Directory.CreateDirectory("artifacts/evidence");
        var weighted=new ProgressTracker();weighted.Stage("Restoring test",125610L*1048576,5);weighted.Add(62805L*1048576);var status=weighted.Snapshot();Check(status.DisplayTotal==25122L*1048576&&status.DisplayCompleted==12561L*1048576&&status.Percent==50,"restore display normalizes fivefold work to profile bytes without changing percentage");weighted.Stage("Unpacking",100);Check(weighted.Snapshot().DisplayTotal==100,"ordinary byte phases reset the display divisor");
        using(var form=new MainForm {TourAudit=true,TopMost=true}){
            form.Show();Application.DoEvents();
            var tabs=Field(form,"tabs");var selected=tabs.GetType().GetProperty("SelectedIndex");
            var planned=new ProgressTracker();planned.PlanBackup(false,false);planned.AdvancePhase("Back up profiles and printers");planned.Stage("Backing up profile",100);planned.Add(50);form.DisplayProgress(planned.Snapshot(),true);
            Check(((Label)Field(form,"state")).Text.Contains("Phase 2 of 4")&&((Label)Field(form,"state")).Text.Contains("50% of current step"),"backup UI shows phase count and substep percentage");
            Check(((Label)Field(form,"timing")).Text.Contains("Current step ETA"),"ETA is labelled for the active substep, not the whole operation");
            form.DisplayProgress(new ProgressStatus {OverallPhase=3,PhaseTotal=5,PhaseName="Restore profiles and permissions",Stage="Applying permissions",Total=10,Completed=5},true);
            Check(((Label)Field(form,"state")).Text.Contains("Phase 3 of 5"),"restore UI shows its phase count");
            var profiles=(ListBox)Field(form,"profiles");
            for(int i=0;i<4;i++)profiles.Items.Add(new Profile {Account="TEST\\user"+i,Path="C:\\Users\\user"+i,Sid="S-1-5-21-1-2-3-"+(1000+i)});
            var inventory=(List<Profile>)Field(form,"cleanupInventory");for(int i=0;i<40;i++)inventory.Add(new Profile {Account="TEST\\cleanup"+i,Path="C:\\Users\\cleanup"+i,Sid="S-1-5-21-1-2-3-"+(2000+i),Loaded=i==0});
            typeof(MainForm).GetMethod("FilterCleanup",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(form,null);
            var guarded=(CheckedListBox)Field(form,"cleanupProfiles");guarded.SetItemChecked(0,true);Check(!guarded.GetItemChecked(0),"signed-in removal row remains protected");guarded.SetItemChecked(1,true);Check(guarded.GetItemChecked(1),"eligible removal row remains selectable");guarded.SetItemChecked(1,false);
            float scale=form.DeviceDpi/96f;
            foreach(var logical in new[]{new Size(1366,768),new Size(1180,720),new Size(900,680),new Size(820,620)}){
                var size=new Size((int)(logical.Width*scale),(int)(logical.Height*scale));
                form.Size=size;form.Location=Point.Empty;selected.SetValue(tabs,0,null);Application.DoEvents();
                Console.WriteLine("Layout "+size+" DPI="+form.DeviceDpi+" list="+profiles.ClientSize+" item="+profiles.ItemHeight+" page="+profiles.Parent.Parent.Parent.ClientSize);
                Check(profiles.ClientSize.Height>=profiles.ItemHeight,"backup list has a usable viewport at "+size);
                VisibleBounds(profiles,"backup list");
                var screen=profiles.RectangleToScreen(new Rectangle(Point.Empty,profiles.Size));
                Check(WindowFromPoint(new Point(screen.Right-4,screen.Top+screen.Height/2))==profiles.Handle,"backup scrollbar receives pointer input at "+size);
                SendMessage(profiles.Handle,0x115,IntPtr.Zero,IntPtr.Zero);SendMessage(profiles.Handle,0x20a,new IntPtr(unchecked((int)0xff880000)),IntPtr.Zero);Application.DoEvents();
                Check(profiles.TopIndex>0||profiles.ClientSize.Height>=profiles.ItemHeight*4,"backup list responds to mouse wheel at "+size);
                SendMessage(profiles.Handle,0x115,new IntPtr(7),IntPtr.Zero);Application.DoEvents();
                var last=profiles.GetItemRectangle(3);Check(last.Top>=0&&last.Bottom<=profiles.ClientSize.Height,"fourth profile can scroll fully into view at "+size);
                var backupOptions=form.Controls.Find("BackupOptions",true)[0];var card=(ScrollableControl)form.Controls.Find("BackupDestination",true)[0];
                Check(!(backupOptions is ScrollableControl&&((ScrollableControl)backupOptions).AutoScroll),"backup options have no scroll box of their own");
                foreach(var name in new[]{"skipRegenerable","includeMachine","encryptBackup"}){var box=(CheckBox)Field(form,name);var inCard=card.RectangleToClient(box.RectangleToScreen(box.ClientRectangle));
                    Check(box.Width>=box.GetPreferredSize(Size.Empty).Width&&inCard.Right<=card.ClientSize.Width,"backup option "+box.Text+" shows its full label inside the card at "+size);}
                var backupActions=form.Controls.Find("BackupActions",true)[0];int optionsBottom=card.RectangleToClient(backupActions.RectangleToScreen(backupActions.ClientRectangle)).Bottom-card.AutoScrollPosition.Y;Check(!card.HorizontalScroll.Visible&&(card.VerticalScroll.Visible==(optionsBottom>card.ClientSize.Height-card.Padding.Bottom)||Math.Abs(optionsBottom-(card.ClientSize.Height-card.Padding.Bottom))<=8*scale),"backup card scrolls only when the window is too short for the whole card at "+size+" (card content ends "+optionsBottom+", card "+card.ClientSize.Height+")");
                Console.WriteLine("BACKUP CARD at "+size+": content ends "+optionsBottom+" of "+card.ClientSize.Height+(card.VerticalScroll.Visible?" (scrolls)":" (fits)"));
                if(size.Width>=1180*scale)Check(!card.VerticalScroll.Visible,"backup card fits every field, option and button without scrolling at "+size);
                foreach(Control option in backupOptions.Controls){var inCard=card.RectangleToClient(option.RectangleToScreen(option.ClientRectangle));Check(inCard.Right<=card.ClientSize.Width-card.Padding.Right+2&&option.Width>=option.GetPreferredSize(Size.Empty).Width,"backup option shows in full at "+size+": "+option.Text);}
                selected.SetValue(tabs,2,null);Application.DoEvents();
                var actions=form.Controls.Find("CleanupActions",true)[0];
                VisibleBounds(actions,"removal actions");foreach(Control button in actions.Controls)VisibleBounds(button,"removal button "+button.Text);
                var removal=(CheckedListBox)Field(form,"cleanupProfiles");
                foreach(bool expanded in new[]{false,true}){
                    var toggle=(Button)form.Controls.Find("CleanupExclusionsToggle",true)[0];if(expanded)toggle.PerformClick();Application.DoEvents();
                    VisibleBounds(removal,"removal list");Check(removal.ClientSize.Height>=removal.ItemHeight*2,"removal list retains a usable viewport with exclusions "+expanded);
                    var area=removal.RectangleToScreen(new Rectangle(Point.Empty,removal.Size));Check(WindowFromPoint(new Point(area.Right-4,area.Top+area.Height/2))==removal.Handle,"removal scrollbar receives pointer input");
                    SendMessage(removal.Handle,0x115,IntPtr.Zero,IntPtr.Zero);SendMessage(removal.Handle,0x20a,new IntPtr(unchecked((int)0xff880000)),IntPtr.Zero);Application.DoEvents();Check(removal.TopIndex>0,"removal list scrolls by mouse wheel");
                    SendMessage(removal.Handle,0x115,new IntPtr(7),IntPtr.Zero);Application.DoEvents();var end=removal.GetItemRectangle(39);Check(end.Top>=0&&end.Bottom<=removal.ClientSize.Height,"last of forty removal profiles is fully reachable");
                    if(expanded)toggle.PerformClick();
                }
                if(logical.Width==1180)Shot(form,"cleanup");
                selected.SetValue(tabs,1,null);Application.DoEvents();var bar=form.Controls.Find("RestoreActionBar",true)[0];Check(bar.Controls.Count==4,"restore has four top-level actions");foreach(Control button in bar.Controls)VisibleBounds(button,"restore toolbar button");
                Check(form.Controls.Find("RestoreChecks",true)[0].ContextMenuStrip.Items.Count==5&&form.Controls.Find("RestoreChecks",true)[0].ContextMenuStrip.Items.ContainsKey("Print next steps")||System.Linq.Enumerable.Any(System.Linq.Enumerable.Cast<ToolStripItem>(form.Controls.Find("RestoreChecks",true)[0].ContextMenuStrip.Items),i=>i.Text=="Print next steps")&&form.Controls.Find("RestoreRecovery",true)[0].ContextMenuStrip.Items.Count==4,"checks and recovery menus retain all secondary commands");
                Check(bar.Height<=100*scale,"restore action bar stays compact");
                if(logical.Width==1180)Shot(form,"restore");
                selected.SetValue(tabs,6,null);Application.DoEvents();var domain=(ScrollableControl)form.Controls.Find("DomainToolsPanel",true)[0];
                foreach(var name in new[]{"JoinDomainName","NewComputerName","GroupPolicyUpdate"}){var target=form.Controls.Find(name,true)[0];domain.ScrollControlIntoView(target);Application.DoEvents();VisibleBounds(target,"domain field/action "+name);}
                foreach(var name in new[]{"DomainStatusSection","ComputerNameSection","DomainMembershipSection","GroupPolicySection"})Check(form.Controls.Find(name,true).Length==1,"domain section exists: "+name);
                var policyButton=(Button)form.Controls.Find("GroupPolicyUpdate",true)[0];Check(policyButton.ClientSize.Width>=TextRenderer.MeasureText(policyButton.Text,policyButton.Font).Width+policyButton.Padding.Horizontal,"full Group Policy button label fits");
                if(logical.Width==1180){domain.AutoScrollPosition=Point.Empty;Application.DoEvents();Shot(form,"domain");}
            }
            selected.SetValue(tabs,6,null);Application.DoEvents();
            foreach(var logical in new[]{new Size(1180,850),new Size(1130,813),new Size(1366,768)}){
                form.Size=new Size((int)(logical.Width*scale),(int)(logical.Height*scale));selected.SetValue(tabs,0,null);
                form.SetOutcome("Backup ready","Saved backup: C:\\Projects\\Transwiz-better\\dist\\v0.58.7-no-icon\\SAMPLE-PC-user.pwzst\nCompleted with warnings — review Output or export the report.",true,true);Application.DoEvents();
                foreach(string text in new[]{"Presets…","Full profile","Selected folders…","Refresh"}){
                    var button=FindText(form,text);VisibleBounds(button,"completed backup "+text);
                    Check(button.ClientSize.Height>=button.Font.Height+button.Padding.Vertical,"completed backup button retains text height: "+text);
                }
                Shot(form,"completed-backup");
            }
            foreach(var logical in new[]{new Size(1180,850),new Size(1366,768)}){
                form.Size=new Size((int)(logical.Width*scale),(int)(logical.Height*scale));selected.SetValue(tabs,1,null);form.ShowReadyNotice(RestoreFinish.ReadyNotice(true,false,12,94));Application.DoEvents();
                var ready=(Label)typeof(MainForm).GetField("outcome",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);VisibleBounds(ready,"ready-to-sign-in notice");Check(ready.Visible&&ready.Text.Contains("can sign in now"),"the ready-to-sign-in notice shows while apps install");
                VisibleBounds(FindText(form,"Restore user(s)"),"restore buttons under the ready notice");Shot(form,"ready-to-sign-in");
            }
            Check(form.Controls.Find("GroupPolicyUpdate",true).Length==1,"Group Policy command is available on computer/domain page");
            var command=GroupPolicyUpdate.Command();
            Check(command.FileName==Path.Combine(Environment.SystemDirectory,"gpupdate.exe")&&command.Arguments=="/force /wait:-1","policy update uses the Windows executable and waits for completion");
            Check(!command.UseShellExecute&&command.CreateNoWindow&&command.RedirectStandardInput&&command.RedirectStandardOutput&&command.RedirectStandardError,"policy command captures output and can close input without a hidden prompt");
            form.Location=new Point(-32000,-32000);
            using(var tour=new SpotlightTour(form,form.TourSteps(),new AppPreferences(),delegate{})){
                for(int i=0;i<form.TourSteps().Count;i++){tour.MoveTo(i);Check(tour.Highlight.Width>=8&&tour.Highlight.Height>=8,"tour reaches step "+i);}
            }
            form.Close();Application.DoEvents();
        }
        Console.WriteLine("Layout and command checks passed. No profile deletion, backup, policy refresh or domain operation was run.");
    }
    static Control FindText(Control parent,string text){if(parent.Text==text)return parent;foreach(Control child in parent.Controls){var found=FindText(child,text);if(found!=null)return found;}return null;}
    static void Shot(Form form,string page){using(var image=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(image,new Rectangle(Point.Empty,form.Size));image.Save("artifacts/evidence/v0.58.4-"+page+".png");}}
}
