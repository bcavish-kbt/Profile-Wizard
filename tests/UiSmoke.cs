using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using System.Reflection;
using System.Linq;
using System.Collections.Generic;
using ProfileWizard;

static class UiSmoke
{
    [System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool PrintWindow(IntPtr window,IntPtr dc,uint flags);
    static void CheckColorOcclusion(Form settings)
    {
        foreach(var input in settings.Controls.Find("SettingsColor0",true).Concat(settings.Controls.Find("SettingsColor1",true)).Concat(settings.Controls.Find("SettingsColor2",true))){
            foreach(Control sibling in input.Parent.Controls){if(sibling==input||!sibling.Visible)continue;if(sibling.Bounds.IntersectsWith(input.Bounds))throw new Exception("Settings field overlaps "+sibling.GetType().Name+": "+input.Name);}
            var swatch=input.Parent.Controls.Cast<Control>().First(c=>c.AccessibleName!=null&&c.AccessibleName.StartsWith("Choose ")&&c.Top==input.Top);
            foreach(Control sibling in input.Parent.Controls)if(sibling!=swatch&&sibling.Visible&&sibling.Bounds.IntersectsWith(swatch.Bounds))throw new Exception("Settings swatch overlaps "+sibling.GetType().Name);
        }
    }
    static void NativeSettingsAudit(Form settings)
    {
        settings.StartPosition=FormStartPosition.Manual;settings.Location=new Point(-32000,-32000);settings.ShowInTaskbar=false;settings.Show();Application.DoEvents();CheckColorOcclusion(settings);
        using(var bitmap=new Bitmap(settings.Width,settings.Height))using(var graphics=Graphics.FromImage(bitmap)){var dc=graphics.GetHdc();try{if(!PrintWindow(settings.Handle,dc,2))throw new Exception("Native Settings capture failed.");}finally{graphics.ReleaseHdc(dc);}bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"settings-native-preview.png"));}
    }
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
    static bool HasAction(Control root,string text){if(root.Text==text)return true;if(root.ContextMenuStrip!=null)foreach(ToolStripItem item in root.ContextMenuStrip.Items)if(item.Text==text)return true;foreach(Control child in root.Controls)if(HasAction(child,text))return true;return false;}
    // True when the control sits on the Settings page for this category (pages are the 7 panels beside each other).
    static bool IsOnPage(Control control,int category,Form settings){var pages=AllControls(settings).OfType<Panel>().Where(p=>p.Parent!=null&&p.Parent.Controls.OfType<Panel>().Count()==7&&p.Parent.Controls.Count==7).ToList();if(pages.Count!=7)return false;var page=pages[category];for(Control c=control;c!=null;c=c.Parent)if(c==page)return true;return false;}
    static IEnumerable<Control> AllControls(Control root){foreach(Control child in root.Controls){yield return child;foreach(Control inner in AllControls(child))yield return inner;}}
    static void Audit(Form form,string name){Layout(form);using(var bitmap=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,name+"-preview.png"));}}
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
            {
                // Nothing beyond listing users runs on its own when the app opens, unless Settings > Start-up says so.
                var fresh=new AppPreferences();if(fresh.StartupSizes||fresh.StartupDomain||fresh.StartupBackups)throw new Exception("Start-up actions must be off by default");
                string oldSettings=Path.Combine(Path.GetTempPath(),"pw-old-settings-"+Guid.NewGuid().ToString("N")+".json");File.WriteAllText(oldSettings,"{\"ShowTour\":false,\"Workers\":16}");
                try{var old=AppPreferences.Load(oldSettings);if(old.StartupSizes||old.StartupDomain||old.StartupBackups)throw new Exception("Settings from an older version must read the start-up actions as off");}finally{File.Delete(oldSettings);}
                var loaded=(AppPreferences)typeof(MainForm).GetField("preferences",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);
                var domainPage=typeof(MainForm).GetField("domainPage",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);
                bool domainRead=(bool)domainPage.GetType().GetField("readStarted",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(domainPage);
                bool searched=(bool)typeof(MainForm).GetField("backupsSearched",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);
                if(!loaded.StartupDomain&&domainRead)throw new Exception("Name / Domain was read at start-up although Settings > Start-up has it off");
                if(!loaded.StartupBackups&&searched)throw new Exception("Backups were searched at start-up although Settings > Start-up has it off");
                Console.WriteLine("PASS start-up actions (sizes, name/domain, backup search) are off by default, also for older settings files, and do not run when off");
            }
            using (var icon = typeof(MainForm).Assembly.GetManifestResourceStream("ProfileWizard.ico"))
            {
                if (icon == null) Console.WriteLine("PASS default UI build omits the custom icon.");
                else using (var reader = new BinaryReader(icon))
                {
                    if (reader.ReadUInt16() != 0 || reader.ReadUInt16() != 1 || reader.ReadUInt16() != 7) throw new Exception("Application icon does not contain the seven expected sizes.");
                    Console.WriteLine("PASS optional application icon embedded with seven sizes.");
                }
            }
            Layout(form);
            var testPreferences=new AppPreferences {ShowTour=false,ProtectedAccounts="helpdesk*;support"};
            AppGuide.Show(form,testPreferences,delegate{},delegate(Form guide){Layout(guide);using(var bitmap=new Bitmap(guide.Width,guide.Height)){guide.DrawToBitmap(bitmap,new Rectangle(Point.Empty,guide.Size));bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"guide-preview.png"));}});
            bool settingsSaved=false,colorsApplied=false,resetApplied=false;
            AppGuide.Settings(form,testPreferences,delegate{},delegate{settingsSaved=true;},delegate(Form settings){Layout(settings);if(settings.Controls.Find("DefaultProtectedAccounts",true).Length!=1)throw new Exception("Settings lacks deletion protection rules.");Audit(settings,"settings");{var resetButton=(Button)settings.Controls.Find("SettingsResetColors",true).Single();if(resetButton.BackColor!=Color.FromArgb(40,40,40)||resetButton.ForeColor!=Color.White||resetButton.FlatAppearance.BorderColor!=Color.White)throw new Exception("Reset to default colors lost its fixed colors: visible="+resetButton.Visible+" back="+resetButton.BackColor+" fore="+resetButton.ForeColor+" border="+resetButton.FlatAppearance.BorderColor+" tag="+resetButton.Tag);var resetPage=resetButton.Parent;if(resetButton.Bottom>resetPage.ClientSize.Height||resetButton.Right>resetPage.ClientSize.Width)throw new Exception("Reset to default colors is cut off: "+resetButton.Bounds+" in "+resetPage.ClientSize);typeof(Control).GetMethod("OnClick",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(resetButton,new object[]{EventArgs.Empty});if(((TextBox)settings.Controls.Find("SettingsColor0",true).Single()).Text!="#0E0F0C"||!resetApplied)throw new Exception("Reset to default colors did not apply the default colors");resetApplied=false;Console.WriteLine("PASS Settings has a fixed-color Reset to default colors button that applies the defaults at once");}NativeSettingsAudit(settings);for(int category=0;category<8;category++){var button=settings.Controls.Find("SettingsCategory"+category,true).Single();typeof(Control).GetMethod("OnClick",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(button,new object[]{EventArgs.Empty});if(category>0)Audit(settings,"settings-"+category);
                    // Every label on the page has room for all its lines (fixed-height notes clipped their last line before).
                    var shownPage=settings.Controls.Find("SettingsCategory"+category,true).Single().FindForm().Controls.OfType<Control>().SelectMany(AllControls).OfType<Panel>().FirstOrDefault(pn=>pn.Visible&&pn.Parent!=null&&pn.Parent.Controls.OfType<Panel>().Count()==8);
                    foreach(var clipped in AllControls(settings).OfType<Label>().Where(l=>l.Text.Length>0&&l.Width>0&&l.Height>0&&!(l.Parent is DarkButton)&&IsOnPage(l,category,settings)))
                        {int needed=clipped.AutoSize?clipped.PreferredHeight:clipped.GetPreferredSize(new Size(clipped.Width,0)).Height;if(!clipped.AutoSize&&needed>clipped.Height+1)throw new Exception("Settings page "+category+": text is cut off: \""+clipped.Text+"\" needs "+needed+" px, has "+clipped.Height);}
                    }
                    {var startupList=settings.Controls.Find("StartupList",true).Single();foreach(Control c in startupList.Controls){var l=c as Label;if(l!=null&&l.Height<l.GetPreferredSize(new Size(l.MaximumSize.Width,0)).Height)throw new Exception("Start-up note is cut off: "+l.Text);}
                    var lastNote=startupList.Controls[startupList.Controls.Count-1];if(lastNote.Bottom>startupList.Height)throw new Exception("Start-up list does not fit its last note");}
                    // Updates: nothing goes online until the button is clicked; the answer and the page button then appear.
                    {var fetchNow=UpdateCheck.Fetch;int asked=0;UpdateCheck.Fetch=delegate{System.Threading.Interlocked.Increment(ref asked);return "{\"tag_name\":\"v99.0\",\"html_url\":\""+UpdateCheck.Page+"/tag/v99.0\",\"assets\":[{\"name\":\"a.zip\"}]}";};
                    try{var checkNow=(Button)settings.Controls.Find("CheckForUpdates",true).Single();var answer=settings.Controls.Find("UpdateStatus",true).Single();Application.DoEvents();if(asked!=0||answer.Text!="")throw new Exception("The update check ran without a click");
                    var opened=settings.IsHandleCreated?settings.Handle:settings.Handle;typeof(Control).GetMethod("OnClick",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(checkNow,new object[]{EventArgs.Empty});var until=DateTime.UtcNow.AddSeconds(10);while(!checkNow.Enabled&&DateTime.UtcNow<until){Application.DoEvents();System.Threading.Thread.Sleep(10);}
                    if(asked!=1||!answer.Text.Contains("Version 99.0 is available")||answer.Height<answer.GetPreferredSize(new Size(answer.MaximumSize.Width,0)).Height)throw new Exception("The update answer is missing or cut off: "+answer.Text);Audit(settings,"settings-updates");}finally{UpdateCheck.Fetch=fetchNow;}
                    Console.WriteLine("PASS Settings > Updates asks GitHub only after a click and shows the answer");}
                    Console.WriteLine("PASS every Settings label, including the Start-up notes, has room for all its lines");((TextBox)settings.Controls.Find("DefaultProtectedAccounts",true).Single()).Text="helpdesk*\r\nsupport*";((CheckBox)settings.Controls.Find("SettingsStartupTour",true).Single()).Checked=true;((TextBox)settings.Controls.Find("DefaultDomain",true).Single()).Text="ad.example.org";typeof(Control).GetMethod("OnClick",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(settings.Controls.Find("SettingsCategory4",true).Single(),new object[]{EventArgs.Empty});((Button)settings.Controls.Find("ToolbarFullNames",true).Single()).PerformClick();Audit(settings,"toolbar-full");((CheckBox)settings.Controls.Find("StartupDomain",true).Single()).Checked=true;if(settings.Controls.Find("StartupSizes",true).Length!=1||settings.Controls.Find("StartupBackups",true).Length!=1)throw new Exception("Settings > Start-up lacks its switches");typeof(Control).GetMethod("OnClick",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(Find(settings,"Save changes"),new object[]{EventArgs.Empty});},delegate(Color background,Color accent,Color text){colorsApplied=true;if(background==DarkTheme.DefaultBackground&&accent==DarkTheme.DefaultAccent&&text==DarkTheme.DefaultText)resetApplied=true;});
            if(!settingsSaved||!colorsApplied||!testPreferences.ShowTour||testPreferences.ProtectedAccounts!="helpdesk*;support*"||testPreferences.DefaultDomain!="ad.example.org"||testPreferences.CompactToolbar)throw new Exception("Settings did not save colors, tour preference and rules together.");if(!testPreferences.StartupDomain||testPreferences.StartupSizes||testPreferences.StartupBackups)throw new Exception("Settings > Start-up did not save its switches");Console.WriteLine("PASS Settings > Start-up saves each start-up switch on its own");
            var storedPreferences=(AppPreferences)typeof(MainForm).GetField("preferences",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);bool priorTour=storedPreferences.ShowTour;storedPreferences.ShowTour=true;form.startupTourPending=true;var busyField=typeof(MainForm).GetField("busy",BindingFlags.Instance|BindingFlags.NonPublic);busyField.SetValue(form,true);int launches=0;if(form.TryStartupTour(delegate{launches++;})||!form.startupTourPending)throw new Exception("Startup tour was discarded while discovery is busy.");busyField.SetValue(form,false);if(!form.TryStartupTour(delegate{launches++;})||form.TryStartupTour(delegate{launches++;})||launches!=1)throw new Exception("Startup tour must run once after discovery.");storedPreferences.ShowTour=false;form.startupTourPending=true;if(form.TryStartupTour(delegate{launches++;})||launches!=1)throw new Exception("Startup tour ignores opt-out.");storedPreferences.ShowTour=priorTour;
            Console.WriteLine("PASS categorized Settings save all preferences; startup tour waits for discovery, opens once and honors opt-out.");
            foreach(string operation in new[]{"join","leave","rename"}){
                var credentialRequest=new DomainRequest {Operation=operation,Domain="ad.example.org",Workgroup="WORKGROUP",NewName="LAB-NEW",ExpectedComputer="TEST-PC",ExpectedDomain="ad.example.org",ExpectedPartOfDomain=true};
                DomainCredentialPrompt.Show(form,credentialRequest,delegate(Form prompt){
                    prompt.Show(form);Application.DoEvents();Layout(prompt);Audit(prompt,"domain-credentials-"+operation);
                    var password=(TextBox)prompt.Controls.Find("DomainPassword",true).Single();var username=(TextBox)prompt.Controls.Find("DomainUsername",true).Single();
                    if(!password.UseSystemPasswordChar||password.Text!=""||username.Text!="")throw new Exception("Domain credentials must start blank with a masked password.");
                    if(!prompt.ClientRectangle.Contains(prompt.Controls[0].Bounds))throw new Exception("Domain credential layout is clipped.");
                    foreach(Control input in new Control[]{password,username})if(input.Height<input.Font.Height+5||input.Height>80*prompt.DeviceDpi/96)throw new Exception("Domain credential field is clipped or scaled twice.");
                    ((Button)Find(prompt,"Cancel")).PerformClick();
                });if(credentialRequest.Password!=null||credentialRequest.Username!=null)throw new Exception("Cancelled domain prompt retained credentials.");
            }
            if(Find(form,"Printer settings")==null||Find(form,"Windows printer settings")!=null)throw new Exception("Printer settings label was not corrected.");
            Console.WriteLine("PASS domain credential prompts fit, start blank, mask passwords and clear on cancel; no domain actions executed.");
            RestoreAssociation.ChooseProfiles(form,new System.Collections.Generic.List<Profile>{new Profile {Account="EXAMPLE\\student",Sid="S-1-5-21-1-2-3-1001",Path="C:\\Users\\student.EXAMPLE"}},delegate(Form picker){Audit(picker,"association-picker");});
            var associationSample=RestoreAssociation.Evaluate(new AssociationEvidence {Account="EXAMPLE\\student",ExpectedSid="S-1-5-21-1-2-3-1001",ResolvedSid="S-1-5-21-1-2-3-1001",ExpectedPath="C:\\Users\\student.EXAMPLE",RegisteredPath="C:\\Users\\student.EXAMPLE",WindowsPath="C:\\Users\\student.EXAMPLE",FolderExists=true,HiveExists=true});
            ReliabilityTools.Review(form,"Account/profile links — user sign-in pending",associationSample.Text,false,delegate(Form associationReport){Audit(associationReport,"association-result");});
            PasswordPrompt.Show(form,true,delegate(Form password){Audit(password,"password");});PasswordPrompt.Show(form,false,delegate(Form password){Audit(password,"unlock");});
            ReliabilityTools.Review(form,"Review restore","EXAMPLE\\student → NEWPC\\student\r\nMerge files\r\nNo automatic sign-in.",true,delegate(Form review){Audit(review,"review");});
            DiagnosticReport.Export(form,delegate(string notes){return DiagnosticReport.Build(notes,"Synthetic status","Elapsed 00:00:01","Synthetic output","No error");},delegate(Form reportDialog){Audit(reportDialog,"report");});
            RecoveryAssistant.Choose(form,"C:\\Missing-Synthetic-Audit-Location",delegate(Form recovery){Audit(recovery,"recovery");});using(var portAudit=new PrinterPorts())portAudit.Edit(null,delegate(Form editor){Audit(editor,"port-editor");});
            form.SetOutcome("Backup ready","Saved backup: E:\\Backups\\example.zip",true,false);Layout(form);
            var outcome=(Label)typeof(MainForm).GetField("outcome",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);if(!outcome.Text.Contains("Backup ready")||!outcome.Text.Contains("example.zip"))throw new Exception("Backup outcome omits ready state or path.");
            outcome.Visible=false;form.ShowReadyNotice(RestoreFinish.ReadyNotice(true,false,12,94));Layout(form);if(!outcome.Text.Contains("can sign in now")||!outcome.Text.Contains("12 of 94")||outcome.Right>outcome.Parent.ClientSize.Width)throw new Exception("The ready-to-sign-in notice must fit: "+outcome.Bounds+" in "+outcome.Parent.ClientSize);Console.WriteLine("PASS the ready-to-sign-in notice says what to do and fits");
            form.SetOutcome("Restore complete","NEWPC\\student",true,true);if(!outcome.Text.Contains("Restore complete"))throw new Exception("Restore outcome missing.");outcome.Visible=false;
            Console.WriteLine("PASS completion outcomes.");
            var failedAt=new DateTimeOffset(2026,12,3,11,53,30,TimeSpan.FromHours(-8));bool ownedAlert=false,flashed=false,sounded=false;
            OperationAlerts.Failure(form,"synthetic storage failure",failedAt,delegate(Form owner,string text){ownedAlert=Object.ReferenceEquals(owner,form)&&text.Contains("11:53:30 AM")&&text.Contains("-08:00")&&text.Contains("synthetic storage failure");},delegate(Form owner){flashed=Object.ReferenceEquals(owner,form);},delegate{sounded=true;});
            if(!ownedAlert||!flashed||!sounded)throw new Exception("Failure alert must own the main window, include a stop timestamp and request taskbar/sound attention.");
            form.SetFailureOutcome("synthetic storage failure",failedAt);if(!outcome.Text.Contains("11:53:30 AM")||!outcome.Text.Contains("synthetic storage failure"))throw new Exception("Failure banner lacks persistent failure time.");outcome.Visible=false;
            Console.WriteLine("PASS owned failure alert, taskbar/sound requests and persistent failure timestamps using simulated notification callbacks.");
            string retryShown=null;bool retryChosen=OperationAlerts.Failure(form,"There is not enough space on the disk.",failedAt,null,delegate(Form owner){},delegate{},true,"The unfinished backup file from this attempt is deleted first.",delegate(Form owner,string text){retryShown=text;return true;});
            if(!retryChosen||retryShown==null||!retryShown.Contains("not enough space")||!retryShown.Contains("Retry")||!retryShown.Contains("deleted first"))throw new Exception("Retry failure dialog must show the error, the Retry choice and the retry note, and report Retry.");
            bool declined=OperationAlerts.Failure(form,"synthetic",failedAt,null,delegate(Form owner){},delegate{},true,null,delegate(Form owner,string text){return false;});
            bool plain=OperationAlerts.Failure(form,"synthetic",failedAt,delegate(Form owner,string text){},delegate(Form owner){},delegate{});
            if(declined||plain)throw new Exception("Cancel, or a failure without retry, must not retry.");
            var taskbar=(TaskbarStatus)typeof(MainForm).GetProperty("Taskbar",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form,null);
            taskbar.Running(40);if(taskbar.State!=TaskbarStatus.Normal||taskbar.Percent!=40)throw new Exception("Taskbar progress not shown while running.");
            taskbar.Failed("synthetic");if(taskbar.State!=TaskbarStatus.Error||!taskbar.Badge)throw new Exception("Taskbar must turn red with an error badge on failure.");
            taskbar.Running(null);if(taskbar.Badge||taskbar.State!=TaskbarStatus.Indeterminate)throw new Exception("A new operation must clear the failure badge.");
            taskbar.Clear();if(taskbar.State!=TaskbarStatus.NoProgress||taskbar.Badge)throw new Exception("Taskbar status not cleared.");
            if(TaskbarStatus.Overall(new ProgressStatus{Completed=50,Total=100,OverallPhase=2,PhaseTotal=4})!=37||TaskbarStatus.Overall(new ProgressStatus{Completed=5,Total=10})!=50||TaskbarStatus.Overall(new ProgressStatus{Total=-1,OverallPhase=1,PhaseTotal=5})!=0)throw new Exception("Taskbar overall percent is wrong.");
            Console.WriteLine("PASS failure dialog Retry/Cancel, red taskbar error badge and overall taskbar progress.");
            var foundPanel=form.Controls.Find("FoundBackupsPanel",true).Single();Func<Control,bool> shownFlag=c=>(bool)typeof(Control).GetMethod("GetState",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(c,new object[]{2});var foundGrid=(DataGridView)form.Controls.Find("FoundBackups",true).Single();
            form.ShowFoundBackups(new List<BackupFinder.Found>{new BackupFinder.Found{Path=@"D:\Backups\PC-user (2).pwzst",Name="PC-user (2).pwzst",Profiles=@"EXAMPLE\user",Bytes=26843545600L,Modified=new DateTime(2026,12,6,23,25,0)},new BackupFinder.Found{Path=@"D:\Backups\PC-user.pwzst",Name="PC-user.pwzst",Profiles=@"EXAMPLE\user",Bytes=1073741824L,Modified=new DateTime(2026,12,6,16,8,0)}});
            if(!shownFlag(foundPanel)||foundGrid.Rows.Count!=2||(string)foundGrid.Rows[0].Cells["Profiles"].Value!=@"EXAMPLE\user"||(string)foundGrid.Rows[0].Cells["Size"].Value!=(25.0).ToString("N1")+" GB")throw new Exception("Backups next to the app are not listed on the Restore tab.");
            var restorePath=(TextBox)typeof(MainForm).GetField("restoreFolder",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);
            if(restorePath.Text!=@"D:\Backups\PC-user (2).pwzst")throw new Exception("The newest found backup is not preselected.");
            form.ShowFoundBackups(new List<BackupFinder.Found>());if(shownFlag(foundPanel))throw new Exception("An empty backup list must not be shown.");
            restorePath.Text="";
            Console.WriteLine("PASS the Restore tab lists backups found next to the app (file, profiles, size, saved) and preselects the newest.");
            string maskedError=DiagnosticReport.Mask("App version: 0.44.4.0\r\nC:\\Users\\Private User\\Missing Folder: The system cannot find the path specified.");if(!maskedError.Contains("App version: 0.44.4.0")||!maskedError.Contains(": The system cannot find the path specified.")||maskedError.Contains("Private User"))throw new Exception("Report masking removed the Windows error reason or version.");
            if(!HasAction(form,"Retry permissions"))throw new Exception("Missing permission recovery action.");
            foreach(string title in new[]{"Backup Profile(s)","Restore Profile(s)/Files","Remove Profiles","Tools","Entra Migration","Printer Management","Name / Domain"})if(Find(form,title)==null)throw new Exception("Missing full navigation label: "+title);
            using(var ports=new PrinterPorts()){Layout(ports);if(Find(ports,"Add TCP/IP port")==null||Find(ports,"Edit selected port")==null)throw new Exception("Missing port actions.");using(var bitmap=new Bitmap(ports.Width,ports.Height)){ports.DrawToBitmap(bitmap,ports.ClientRectangle);bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"ports-preview.png"));}}
            var portPlan=new PrinterPortRow {Name="Room 12 & Lab",Address="10.2.3.4",Number=9100};
            string portArgs=PrinterPorts.Arguments("C:\\Windows\\Printing Admin\\prnport.vbs",portPlan,true);if(!portArgs.Contains(" -t -r \"Room 12 & Lab\"")||!portArgs.EndsWith(" -o raw -n 9100"))throw new Exception("Port arguments are not literal or omit edit settings.");
            foreach(string bad in new[]{"10.2.3.999","10.2.3.4 -s remote","01.2.3.4"}){portPlan.Address=bad;bool rejected=false;try{PrinterPorts.Arguments("prnport.vbs",portPlan,false);}catch(IOException){rejected=true;}if(!rejected)throw new Exception("Invalid printer address accepted.");}
            Console.WriteLine("PASS full navigation labels, port manager rendering and port argument validation without changing ports.");
            var presetControl=Find(form,"Presets…");if(presetControl==null||Find(presetControl.Parent,"TRANSFER MODE")==null)throw new Exception("Preset library must be adjacent to Transfer mode.");
            var printerTabs=(PageSwitcher)typeof(MainForm).GetField("tabs",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);printerTabs.SelectedIndex=5;Layout(form);var printerControl=Find(form,"Add printer from INF");if(printerControl==null||printerControl.Height<28||!printerControl.Parent.ClientRectangle.Contains(printerControl.Bounds))throw new Exception("Printer library control is clipped: "+(printerControl==null?"missing":printerControl.Bounds+" parent "+printerControl.Parent.ClientRectangle+" dpi "+printerControl.DeviceDpi+" font "+printerControl.Font.Size+" form "+form.Size));printerTabs.SelectedIndex=0;Layout(form);
            printerTabs.SelectedIndex=5;var normalSize=form.Size;form.Size=form.MinimumSize;Layout(form);var printersScroller=(ScrollableControl)form.Controls.Find("PrintersPage",true).Single();foreach(var anchorText in new[]{"Add printer from INF","Manage printer ports","Printer settings"}){var smallCard=Find(form,anchorText).Parent;var button=Find(form,anchorText);if(button.Bottom>smallCard.ClientSize.Height||button.Right>smallCard.ClientSize.Width)throw new Exception("At the smallest window size the printer card cuts off "+anchorText);}form.Size=normalSize;Layout(form);if(printersScroller.VerticalScroll.Visible||printersScroller.HorizontalScroll.Visible)throw new Exception("Printers page still scrolls after growing back to the normal size");foreach(var anchorText in new[]{"Add printer from INF","Manage printer ports"}){var cardBox=Find(form,anchorText).Parent.Parent;var visible=printersScroller.RectangleToClient(cardBox.RectangleToScreen(cardBox.ClientRectangle));if(!printersScroller.ClientRectangle.Contains(visible))throw new Exception("A printer card runs past the visible page: "+visible+" in "+printersScroller.ClientRectangle);}foreach(var anchorText in new[]{"Add printer from INF","Manage printer ports"}){var card=(ScrollableControl)Find(form,anchorText).Parent;if(card.VerticalScroll.Visible||card.HorizontalScroll.Visible)throw new Exception("Printer card scrolls although its content fits: "+anchorText);foreach(var text in card.Controls.OfType<Label>())if(text.Height<text.PreferredHeight-1||text.Bottom>card.ClientSize.Height||text.Right>card.ClientSize.Width)throw new Exception("Printer card text is cut off: "+text.Text);}if(!AllControls(form).OfType<Label>().Any(l=>l.Text=="PACKAGES & INSTALLATION RECORDS"&&!l.UseMnemonic))throw new Exception("The & in the printer card heading is hidden");Console.WriteLine("PASS printer cards fit their text without scrollbars and show the & in their heading");using(var image=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(image,new Rectangle(Point.Empty,form.Size));image.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"printers-workspace-preview.png"));}printerTabs.SelectedIndex=0;Layout(form);
            var constructor=typeof(InfPrinterWizard).GetConstructor(BindingFlags.Instance|BindingFlags.NonPublic,null,new[]{typeof(DriverPackage),typeof(PrinterEntry)},null);
            using(var wizard=(Form)constructor.Invoke(new object[]{null,null})){Layout(wizard);var driver=(ComboBox)typeof(InfPrinterWizard).GetField("model",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(wizard);driver.Items.Add("Example compatible printer model");driver.SelectedIndex=0;((TextBox)typeof(InfPrinterWizard).GetField("address",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(wizard)).Text="192.0.2.18";((TextBox)typeof(InfPrinterWizard).GetField("queue",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(wizard)).Text="Library printer";using(var image=new Bitmap(wizard.Width,wizard.Height)){wizard.DrawToBitmap(image,new Rectangle(Point.Empty,wizard.Size));image.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"inf-printer-preview.png"));}
              var chooserButton=AllControls(wizard).OfType<Button>().First(b=>b.AccessibleName=="Choose the printer model…");bool chooserSeen=false;var chooserTimer=new Timer {Interval=200};chooserTimer.Tick+=delegate{var open=Application.OpenForms.Cast<Form>().FirstOrDefault(f=>f.Text=="Choose the printer model…");if(open==null)return;chooserTimer.Stop();Layout(open);var filterLabel=AllControls(open).OfType<Label>().First(l=>l.Text=="Type to filter the list");var filterBox=AllControls(open).OfType<TextBox>().First();if(filterLabel.Bottom>filterBox.Top||filterLabel.Height<filterLabel.PreferredHeight)throw new Exception("INF chooser heading is clipped or overlaps the filter box");foreach(var footerButton in AllControls(open).OfType<Button>())if(TextRenderer.MeasureText(footerButton.Text,footerButton.Font).Width>footerButton.Width-8)throw new Exception("INF chooser button text is cut off: "+footerButton.Text);Audit(open,"inf-chooser");chooserSeen=true;open.DialogResult=DialogResult.Cancel;};chooserTimer.Start();typeof(Control).GetMethod("OnClick",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(chooserButton,new object[]{EventArgs.Empty});chooserTimer.Dispose();if(!chooserSeen)throw new Exception("INF chooser did not open");Console.WriteLine("PASS the INF chooser heading sits above its filter box without clipping");}
            Console.WriteLine("PASS dedicated printer workspace and INF setup form render without installing or querying printers.");
            TechnicianPresets.Manage(null,new TransferPreset {Name="Example technician",Speed=1,Compress=true,Folders=new System.Collections.Generic.List<string>{"Documents","Desktop"}},Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"synthetic-missing-cache.json"),delegate(Form editor){Layout(editor);using(var image=new Bitmap(editor.Width,editor.Height)){editor.DrawToBitmap(image,new Rectangle(Point.Empty,editor.Size));image.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"presets-preview.png"));}});
            using(var library=(Form)Activator.CreateInstance(typeof(PrinterDriverLibrary),true)){
                Layout(library);var list=(DataGridView)typeof(PrinterDriverLibrary).GetField("printers",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(library);
                typeof(PrinterDriverLibrary).GetMethod("ShowPrinters",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(library,new object[]{new System.Collections.Generic.List<PrinterEntry>{new PrinterEntry{Name="Library printer B",Host="192.0.2.12",IP="192.0.2.12",DnsName="library-printer.example.org",MAC="Unavailable: different subnet",Installer="Vendor installer"},new PrinterEntry{Name="Library printer A",IP="192.0.2.11",MAC="Not queried"}}});list.Sort(list.Columns[0],System.ComponentModel.ListSortDirection.Ascending);if(((PrinterEntry)list.Rows[0].Tag).Name!="Library printer A")throw new Exception("Sorting detached printer metadata from its row.");
                  var pages=library.Controls.OfType<PageSwitcher>().First();pages.SelectedIndex=1;typeof(PrinterDriverLibrary).GetMethod("BeginUiAudit",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(library,null);Application.DoEvents();Layout(library);using(var image=new Bitmap(library.Width,library.Height)){library.DrawToBitmap(image,new Rectangle(Point.Empty,library.Size));image.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"printer-library-preview.png"));}pages.SelectedIndex=0;Audit(library,"driver-packages");var records=(DataGridView)typeof(PrinterDriverLibrary).GetField("sessions",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(library);var picker=(ComboBox)typeof(PrinterDriverLibrary).GetField("recordPicker",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(library);var info=(Label)typeof(PrinterDriverLibrary).GetField("recordInfo",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(library);picker.Items.Add(new PrinterInstallRecord{Name="Office HP",Computer="LAB-PC-07",StartedUtc="2026-12-14T19:06:55.0000000Z",FinishedUtc="2026-12-14T19:10:00.0000000Z",Package=new DriverPackage{Name="HP universal driver"},Before=new System.Collections.Generic.List<PrinterEntry>(),Changes=new System.Collections.Generic.List<PrinterEntry>{new PrinterEntry{Name="Office HP 9125e",IP="192.0.2.30",Driver="HP Smart Universal Printing",Port="192.0.2.30"}}});picker.SelectedIndex=0;string expectedTime=new DateTime(2026,12,14,19,6,55,DateTimeKind.Utc).ToLocalTime().ToString("MMM d, yyyy  h:mm tt");if(!info.Text.Contains("Installed "+expectedTime)||!info.Text.Contains("on LAB-PC-07")||!info.Text.Contains("1 printer added or changed"))throw new Exception("Installation record header is missing its time or computer: "+info.Text);if(records.Columns[0].HeaderText!="Queue name"||records.Columns[1].HeaderText!="Driver"||(string)records.Rows[0].Cells[0].Value!="Office HP 9125e"||(string)records.Rows[0].Cells[1].Value!="HP Smart Universal Printing"||(string)records.Rows[0].Cells[4].Value!="192.0.2.30")throw new Exception("Installation records do not use the Printer lists columns");Console.WriteLine("PASS installation records show install time and computer above the same printer columns as Printer lists");pages.SelectedIndex=2;Audit(library,"installation-records");library.Hide();
            }
            string vendor=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","..","tools","printer-library","packages","EUPD_x64_212200.exe"));if(File.Exists(vendor)&&!DriverTrust.Signed(vendor))throw new Exception("Native vendor signature verification failed for the supplied signed Epson installer.");
            Console.WriteLine("PASS cached preset editor, printer library layout, sortable metadata and vendor signature validation without running installers.");
            var encryption = (CheckBox)typeof(MainForm).GetField("encryptBackup",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);
            var archivePreview=(TextBox)typeof(MainForm).GetField("archiveName",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);
            encryption.Checked=true;if(!archivePreview.Text.EndsWith(".pwbackup"))throw new Exception("Encrypted backup preview must show protected extension.");encryption.Checked=false;
            if((NativeCodec.Selected=="zip"&&Find(form,"Speed: Balanced")==null)||Find(form,"Output")==null||Find(form,"Sizes")==null)throw new Exception("New migration controls missing.");
            if(Find(form,"Presets…")==null||!HasAction(form,"Recover backup folder")||!HasAction(form,"Repack verified folder"))throw new Exception("0.41 reliability actions missing.");
            if(Find(form,"Retry printers / recover")!=null||!HasAction(form,"Import printers"))throw new Exception("Printer import and capture repair are not clearly separated.");
            var restoreTable=(DataGridView)typeof(MainForm).GetField("restoreGrid",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);
            if(!restoreTable.Columns.Contains("DestinationAccount"))throw new Exception("Explicit account mapping column missing.");
            Console.WriteLine("PASS password protection preview, compression, reports, sizes, and account mapping controls exist.");
            var switcher = (PageSwitcher)typeof(MainForm).GetField("tabs", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
            foreach(bool compactMode in new[]{true,false}){switcher.CompactNavigation=compactMode;Layout(form);
            if(compactMode){int row=switcher.Navigation.Controls[0].Top;foreach(Control tab in switcher.Navigation.Controls)if(tab.Top!=row||switcher.NavigationHint(tab)!=tab.Text||tab.AccessibleName!=tab.Text)throw new Exception("Compact toolbar must stay on one row with full hover and accessibility labels.");}
            for (int selected = 0; selected < 7; selected++)
            {
                switcher.SelectedIndex = selected; Layout(form);
                var expectedTitles = new[] { "Create a backup", "Restore user profiles", "Remove local profiles", "Tools", "Entra migration setup", "Printers and drivers", "Computer name and domain" };
                if (Find(form, expectedTitles[selected]) == null) throw new Exception("Page heading did not follow selected navigation.");
                int count = 0;
                foreach (Control tabButton in switcher.Navigation.Controls)
                {
                    if (!switcher.Navigation.ClientRectangle.Contains(tabButton.Bounds)) throw new Exception("Navigation tab is clipped.");
                    using (var bitmap = new Bitmap(tabButton.Width, tabButton.Height))
                    {
                        tabButton.DrawToBitmap(bitmap, tabButton.ClientRectangle);
                        if (bitmap.GetPixel(compactMode?tabButton.Width/2:16, compactMode?tabButton.Height-4*tabButton.DeviceDpi/96+1:tabButton.Height/2).ToArgb() == DarkTheme.Accent.ToArgb()) count++;
                    }
                }
                if (count != 1) throw new Exception("Exactly one tab must show the persistent accent marker. Found "+count+" on page "+selected+(compactMode?", compact":", full names")+", tab "+switcher.Navigation.Controls[selected].Size+" at "+form.DeviceDpi+" dpi");
            }
            switcher.SelectedIndex = 0;
            Audit(form,compactMode?"navigation-icons":"navigation-full");}switcher.CompactNavigation=true;Layout(form);
            Console.WriteLine("PASS icon and full-name navigation fit, keep one active marker and preserve full hover/accessibility labels.");
            {var logoFile=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"..\..\assets\ProfileBridge.ico"));Icon stock;using(var stockForm=new Form())stock=stockForm.Icon;if(!Branding.UseAsDefaultIcon(File.OpenRead(logoFile)))throw new Exception("Could not make the logo the default window icon");using(var popup=new Form()){if(popup.Icon==stock)throw new Exception("New windows still get the WinForms default icon");}Console.WriteLine("PASS every new window uses the Profile Wizard logo instead of the WinForms default icon");}{
                // Entra: a fixed-color work-in-progress banner above the form, fully readable.
                switcher.SelectedIndex=4;Layout(form);
                var banner=(Label)form.Controls.Find("EntraWorkInProgress",true).Single();
                if(banner.BackColor!=Color.FromArgb(255,193,7)||banner.ForeColor!=Color.Black||!banner.Text.Contains("WORK IN PROGRESS")||!banner.Text.Contains("does not join Entra"))throw new Exception("Entra work-in-progress banner is missing or lost its fixed colors");
                var entraForm=banner.Parent.Controls.OfType<TableLayoutPanel>().First();
                if(banner.Top!=0||entraForm.Top<banner.Bottom)throw new Exception("Entra banner is not above the page: banner "+banner.Bounds+", form "+entraForm.Bounds);
                if(banner.Height<banner.GetPreferredSize(new Size(banner.Width,0)).Height)throw new Exception("Entra banner text is cut off: "+banner.Size);
                Console.WriteLine("PASS Entra page shows a fixed-color WORK IN PROGRESS banner above its form, fully readable");
                // BitLocker: plain-language status, backup records, a recovery key only on request and never in Output.
                var crypt=new BitLockerVolume{Drive="C:",DeviceId="\\\\?\\Volume{c}\\",Protection=1,Conversion=1,Percent=100,Method=7};crypt.RecoveryIds.Add("{11111111-2222-3333-4444-555555555555}");
                var plainDrive=new BitLockerVolume{Drive="D:",DeviceId="d",Protection=0,Conversion=0,Percent=0};
                var busyDrive=new BitLockerVolume{Drive="E:",DeviceId="e",Protection=0,Conversion=2,Percent=45.4,Method=6};
                var suspended=new BitLockerVolume{Drive="F:",DeviceId="f",Protection=0,Conversion=1,Percent=100,Method=7};
                if(BitLockerCheck.State(crypt)!="Encrypted, protection on"||BitLockerCheck.State(plainDrive)!="Not encrypted"||BitLockerCheck.State(busyDrive)!="Encrypting… 45%"||!BitLockerCheck.State(suspended).Contains("SUSPENDED")||BitLockerCheck.Method(7)!="XTS-AES 256")throw new Exception("BitLocker states are not described plainly");
                var keyBackups=new List<BitLockerKeyBackup>{new BitLockerKeyBackup{Where="Entra ID",Succeeded=true,When=new DateTime(2026,12,3,9,15,0)},new BitLockerKeyBackup{Where="Entra ID",Succeeded=false,When=new DateTime(2026,11,1)},new BitLockerKeyBackup{Where="Active Directory",Succeeded=false,When=new DateTime(2026,10,1)}};
                var backupLines=BitLockerCheck.BackupLines(keyBackups);
                if(backupLines.Count!=2||backupLines[0]!="Recovery key backed up to Entra ID on Dec 3, 2026 9:15 AM"||!backupLines[1].Contains("Active Directory FAILED")||!BitLockerCheck.BackupLines(new List<BitLockerKeyBackup>())[0].StartsWith("No recovery key backup is recorded"))throw new Exception("BitLocker backup records are not summarized: "+String.Join(" | ",backupLines));
                Console.WriteLine("PASS BitLocker states, encryption methods and Entra/AD key backup records read in plain language");
                const string secret="123456-654321-111111-222222-333333-444444-555555-666666";var previousKeyReader=BitLockerCheck.ReadRecoveryKey;
                try{
                    BitLockerCheck.ReadRecoveryKey=(device,id)=>device==crypt.DeviceId&&id==crypt.RecoveryIds[0]?secret:null;
                    using(var window=BitLockerCheck.Window(form,new List<BitLockerVolume>{crypt,plainDrive,busyDrive},keyBackups,null)){
                        Layout(window);
                        var key=(TextBox)window.Controls.Find("BitLockerKey",true).Single();if(key.Visible||key.Text.Length>0)throw new Exception("The recovery key must stay hidden until asked for");
                        if(window.Controls.Find("BitLockerDrive",true).Length!=3)throw new Exception("BitLocker window should list each drive");
                        typeof(Control).GetMethod("OnClick",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(window.Controls.Find("BitLockerShowKey",true).Single(),new object[]{EventArgs.Empty});
                        if(key.Text!=secret)throw new Exception("Show recovery key did not show the key");
                        Audit(window,"bitlocker");if(window.Controls.Find("BitLockerDrive",true).Select(c=>c.Width).Distinct().Count()!=1)throw new Exception("BitLocker drive cards are not the same width");
                        if(BitLockerCheck.Summary(new List<BitLockerVolume>{crypt},keyBackups).Contains(secret))throw new Exception("The BitLocker Output line must never include the key");
                    }
                    using(var failed=BitLockerCheck.Window(form,new List<BitLockerVolume>(),new List<BitLockerKeyBackup>(),"access denied (Profile Wizard must run as administrator)")){Layout(failed);if(!failed.Controls.Find("BitLockerError",true).Single().Text.Contains("administrator"))throw new Exception("BitLocker read failure is not explained");}
                }finally{BitLockerCheck.ReadRecoveryKey=previousKeyReader;}
                Console.WriteLine("PASS BitLocker window lists each drive, shows a recovery key only on request, never logs it, and explains a failed read");
                // Next steps: a printable page per restored user from what the restore knows.
                string nextProfile=Path.Combine(Path.GetTempPath(),"pw-next-"+Guid.NewGuid().ToString("N"),"jdoe");Directory.CreateDirectory(Path.Combine(nextProfile,"Desktop"));
                try{
                    var nextPackage=new Package{Computer="OLD-PC",CreatedUtc="2026-12-10T15:00:00.0000000Z",Exclusions=new List<string>{GameLaunchers.Exclusion("Steam",@"Games\SteamLibrary\steamapps\common\ELDEN RING"),"Excluded cloud/offline item (online-only): Documents\\big.pptx"},Machine=new MachineSettings()};
                    nextPackage.Machine.Games.Add(new SkippedGame{Name="Battlefield 2042",Launcher="EA app"});
                    var nextInfo=NextSteps.Gather(nextPackage,new[]{new KeyValuePair<string,string>(@"EXAMPLE\jdoe",nextProfile)},new[]{"Zoom Workplace: installed from the backup","Adobe Acrobat: not installed (installer exit 1603)","Windows Media Player: added; restart the PC to finish","Notepad++: already on this PC"},
                        new Dictionary<string,string>{{@"EXAMPLE\jdoe","Microsoft Store apps for EXAMPLE\\jdoe: 2 in the old profile\r\n  Reinstall: Spotify (SpotifyAB.SpotifyMusic)"}},new Dictionary<string,string>{{@"EXAMPLE\jdoe","Shortcuts for EXAMPLE\\jdoe\r\n  Missing: Desktop\\Old Tool.lnk -> C:\\Program Files\\Old\\tool.exe"}});
                    string nextHtml=NextSteps.Html(nextInfo);
                    nextInfo.StillInstalling=true;string waitingHtml=NextSteps.Html(nextInfo);nextInfo.StillInstalling=false;if(!waitingHtml.Contains("still being installed")||nextHtml.Contains("still being installed"))throw new Exception("The next-steps page must say when programs are still installing, and only then.");
                    foreach(string expected in new[]{"Hi jdoe.","from <b>OLD-PC</b>","Zoom Workplace","Adobe Acrobat","Store apps to reinstall","ELDEN RING (Steam)","Battlefield 2042 (EA app)","Restart the PC","Old Tool","1 online-only item(s)","OneDrive","Outlook and Teams"})if(!nextHtml.Contains(expected))throw new Exception("Next-steps page is missing: "+expected);
                    if(nextHtml.Contains("Notepad++"))throw new Exception("Programs already on the PC should not be listed as installed for the user");
                    var savedPages=NextSteps.Save(nextInfo,delegate(string s){});
                    if(savedPages.Count!=1||!File.Exists(Path.Combine(nextProfile,"Desktop",NextSteps.FileName)))throw new Exception("Next-steps page was not saved on the user's desktop");
                    using(var nextWindow=NextSteps.Window(form,nextHtml)){Layout(nextWindow);if(nextWindow.Controls.Find("NextStepsPrint",true).Length!=1||nextWindow.Controls.Find("NextStepsPage",true).Length!=1)throw new Exception("Next-steps window lacks its page or Print button");Audit(nextWindow,"next-steps");}
                    File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"next-steps-preview.html"),nextHtml);
                }finally{try{Directory.Delete(Path.GetDirectoryName(nextProfile),true);}catch{}}
                Console.WriteLine("PASS next-steps page lists sign-ins, installed and missing programs, Store apps, skipped games, restart and missing shortcuts, is saved on the user's desktop and can be printed");
            }
var captionBar=form.Controls.Find("WindowButtons",true).Single();var captions=captionBar.Controls.Cast<Control>().ToArray();if(captions.Length!=4||captions.Any(c=>c.GetType().Name!="CaptionButton"))throw new Exception("Title bar should hold Settings, Minimize, Maximize and Close");if(captions.Select(c=>c.Height).Distinct().Count()!=1||captions.Skip(1).Select(c=>c.Width).Distinct().Count()!=1)throw new Exception("Title bar buttons are not the same size");var titleBar=captionBar.Parent;var closeBounds=titleBar.RectangleToClient(captions[3].RectangleToScreen(captions[3].ClientRectangle));if(Math.Abs(closeBounds.Right-titleBar.ClientSize.Width)>1||closeBounds.Top>1||closeBounds.Height<titleBar.ClientSize.Height-2)throw new Exception("Close is not flush with the title bar's top-right corner: "+closeBounds+" in "+titleBar.ClientSize);using(var bar=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(bar,new Rectangle(Point.Empty,form.Size));using(var crop=bar.Clone(new Rectangle(form.Width/2,0,form.Width/2,Math.Min(form.Height,captions[0].Height*2)),bar.PixelFormat))crop.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"title-bar-preview.png"));}Console.WriteLine("PASS title bar shows Settings, Minimize, Maximize and Close as matching icons, Close flush in the corner");{var keep=new[]{DarkTheme.Background,DarkTheme.Surface,DarkTheme.Input,DarkTheme.Text,DarkTheme.Muted,DarkTheme.Accent,DarkTheme.Border};foreach(var shade in new[]{Color.Black,Color.White}){DarkTheme.SetPalette(shade,shade);DarkTheme.Text=shade;DarkTheme.Muted=shade;DarkTheme.Apply(form);foreach(var caption in captions){var ink=(Color)caption.GetType().GetProperty("Ink",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(caption,null);if(DarkTheme.Contrast(ink,caption.Parent.BackColor)<3)throw new Exception("Title-bar button "+caption.AccessibleName+" disappears in an all-"+shade.Name+" theme");}}DarkTheme.Background=keep[0];DarkTheme.Surface=keep[1];DarkTheme.Input=keep[2];DarkTheme.Text=keep[3];DarkTheme.Muted=keep[4];DarkTheme.Accent=keep[5];DarkTheme.Border=keep[6];DarkTheme.Apply(form);Console.WriteLine("PASS title-bar buttons, including Settings, stay readable in an all-black or all-white theme");}switcher.SelectedIndex=6;Layout(form);var membershipLabel=form.Controls.Find("DomainMembershipStatus",true).Single();var waitStart=DateTime.Now;while(!membershipLabel.Text.StartsWith("Computer: ")&&(DateTime.Now-waitStart).TotalSeconds<30){Application.DoEvents();System.Threading.Thread.Sleep(50);}if(!membershipLabel.Text.StartsWith("Computer: "+Environment.MachineName))throw new Exception("Name / Domain did not read this PC when its page was opened: "+membershipLabel.Text);Console.WriteLine("PASS Name / Domain reads this PC's name and domain the first time its page is opened, without clicking Refresh");if(form.Controls.Find("OfflineJoinSection",true).Length>0||form.Controls.Find("CreateOfflineJoinFile",true).Length>0||Find(form,"OFFLINE DOMAIN JOIN")!=null)throw new Exception("The offline domain join section should be gone");if(typeof(MainForm).Assembly.GetType("ProfileWizard.OfflineDomainJoin")!=null)throw new Exception("The offline domain join code should be gone");Console.WriteLine("PASS Name / Domain no longer has an offline domain join section");var longPathIcon=(System.Drawing.Image)typeof(MainForm).GetMethod("ProgramIcon",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{@"\\?\"+Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),@"WindowsPowerShell\v1.0\powershell.exe")});if(longPathIcon==null)throw new Exception("Tool icon is missing for a long-path (\\\\?\\) tool location");Console.WriteLine("PASS tool icons load from bundled tools with long-path names");Audit(form,"domain-tools");switcher.SelectedIndex=0;switcher.SelectedIndex=MainForm.ToolsTab;Layout(form);Audit(form,"tools-page");var toolsPage=form.Controls.Find("ToolsPage",true).Single();foreach(string card in new[]{"Fix broken profiles","Create a local account","BitLocker","Reliability Monitor","Chris Titus WinUtil","Glary Utilities","WizTree","Revo Uninstaller"})if(!toolsPage.Controls.Find("ToolTitle",true).Any(c=>c.Text==card))throw new Exception("Tools page is missing the card "+card);foreach(string toolFolder in new[]{"Glary","WizTree","Revo"}){string toolUrl;string toolSteps=PortableTools.MissingToolSteps(toolFolder,out toolUrl);if(!toolUrl.StartsWith("https://")||!toolSteps.Contains(toolUrl)||!toolSteps.Contains("Tools\\"+toolFolder))throw new Exception("A missing "+toolFolder+" does not say where to get it and where it goes: "+toolSteps);}Console.WriteLine("PASS a missing Glary, WizTree or Revo explains its download page and its Tools folder");if(toolsPage.Controls.Find("ToolIcon",true).Cast<PictureBox>().Any(x=>x.Image==null))throw new Exception("A tool tile has no icon");if(new[]{"Open Glary","Open WizTree","Open Revo","Run WinUtil"}.Any(b=>Find(toolsPage,b)==null)||toolsPage.Controls.Cast<Control>().Count()==0)throw new Exception("A tool tile is missing its button");if(Find(form,"Open Glary Utilities")!=null||Find(form,"GLARY UTILITIES PORTABLE")!=null)throw new Exception("The old Glary page is still there");Console.WriteLine("PASS the Tools page is the only place for tools: every tile has its icon and button, the old tool pages are gone");form.CreateLocalAccountDialog(delegate(Form account){account.Show();Audit(account,"create-local-account");if(form.Controls.Find("NewAccountAdmin",true).Length!=0||account.Controls.Find("NewAccountAdmin",true).Length!=1)throw new Exception("Create account dialog is missing its administrator choice");account.Close();});Console.WriteLine("PASS the Create a local account window builds without creating anything");switcher.SelectedIndex=0;
            TestSelection((Control)typeof(MainForm).GetField("profiles", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form));
            var demoList = (ProfilePicker)typeof(MainForm).GetField("profiles", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
            demoList.Items.Add(new Profile { Account = "EXAMPLE\\sampleuser", Path = "C:\\Users\\sampleuser", Loaded = true });
            demoList.Items.Add(new Profile { Account = "SAMPLE-PC\\Administrator", Path = "C:\\Users\\Administrator" });
            demoList.SetItemChecked(0, true); demoList.SetItemChecked(1, true);
            var previewName = (TextBox)typeof(MainForm).GetField("archiveName", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
            if (!previewName.Text.EndsWith("-sampleuser-administrator"+NativeCodec.Extension(NativeCodec.Selected))) throw new Exception("Archive name preview does not follow the selected profiles.");
            if(NativeCodec.Selected!="zip"){
                // Backups always use Zstd: no engine choice. LZ4 is gone; an old .pwlz4 backup gets a plain explanation.
                var engineButton=(Button)typeof(MainForm).GetField("speedButton",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);
                if(NativeCodec.Selected!="zstd"||engineButton.Parent!=null||typeof(MainForm).GetMethod("ShowEngineMenu",BindingFlags.Instance|BindingFlags.NonPublic)!=null||Find(form,"LZ4")!=null)throw new Exception("Backups must always use Zstd, with no engine or LZ4 choice on the page.");
                bool lz4Refused=false;try{NativeCodec.SelectEngine("lz4");}catch(ArgumentException){lz4Refused=true;}if(!lz4Refused||NativeCodec.Selected!="zstd")throw new Exception("LZ4 can still be chosen for a backup.");
                if(!previewName.Text.EndsWith(".pwzst"))throw new Exception("Compressed backups must be .pwzst.");
                var compressToggle=(CheckBox)typeof(MainForm).GetField("compression",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);
                compressToggle.Checked=false;if(!previewName.Text.EndsWith(".zip"))throw new Exception("Uncompressed selection must stay ZIP.");compressToggle.Checked=true;
                encryption.Checked=true;if(!previewName.Text.EndsWith(".pwbackup"))throw new Exception("Protected backups must be .pwbackup.");encryption.Checked=false;
                string oldLz4=Path.Combine(Path.GetTempPath(),"pw-old-"+Guid.NewGuid().ToString("N")+".pwlz4");File.WriteAllBytes(oldLz4,new byte[]{4,0x22,0x4d,0x18,0,0,0,0});try{string lz4Error=null;try{NativeCodec.Tool(NativeCodec.Kind(oldLz4));}catch(IOException ex){lz4Error=ex.Message;}if(lz4Error!=NativeCodec.LegacyLz4Message)throw new Exception("An old LZ4 backup must be explained, not decoded: "+lz4Error);if(BackupFinder.Extensions.Contains(".pwlz4"))throw new Exception("Backup search still lists .pwlz4 files.");}finally{File.Delete(oldLz4);}
                Console.WriteLine("PASS backups always use Zstd (no engine or LZ4 choice): .pwzst, .zip when uncompressed, .pwbackup when protected; LZ4 is removed and an old .pwlz4 backup is explained");
            }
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
            if (!Find(form, "Save to").Enabled || !previewName.ReadOnly || demoList.Enabled) throw new Exception("Working state must preserve label readability and lock inputs.");
            Console.WriteLine("PASS working state keeps labels enabled and locks editable controls.");
            using (var bitmap = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
                bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "preview.png"));
            }
            lockControls.Invoke(form, new object[] { page, true });
            ((PageSwitcher)typeof(MainForm).GetField("tabs", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form)).SelectedIndex = 1;
            var sourceLocal=new Profile {Sid="source-local-sid",Account="OLDPC\\student",Path="C:\\Users\\student"};var destinationLocal=new Profile {Sid="new-local-sid",Account="NEWPC\\student",Path="C:\\Users\\student.new"};
            form.LoadRestoreAccounts(new Package {Profiles=new System.Collections.Generic.List<ProfileRecord>{new ProfileRecord {Profile=sourceLocal,Files=new System.Collections.Generic.List<Entry>()}}},new System.Collections.Generic.List<Profile>{destinationLocal},"C:\\SyntheticBackup");
            var mappingGrid=(DataGridView)typeof(MainForm).GetField("restoreGrid",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);
            mappingGrid.Rows[0].Cells["DestinationAccount"].Value=destinationLocal.Account;mappingGrid.Rows[0].Cells["Action"].Value="Merge";
            var suggested=(ComboBox)typeof(MainForm).GetField("signInAccount",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);var signInMap=(System.Collections.Generic.Dictionary<string,string>)typeof(MainForm).GetField("signInTargets",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);
            if(Convert.ToString(mappingGrid.Rows[0].Cells["Target"].Value)!=destinationLocal.Path||Convert.ToString(suggested.SelectedItem)!=destinationLocal.Account||signInMap[destinationLocal.Account]!=sourceLocal.Sid)throw new Exception("Cross-PC local account mapping did not update sign-in or destination.");
            if(((string[])mappingGrid.Rows[0].Cells["Action"].Tag).Contains("Replace"))throw new Exception("Cross-account restore offered Replace.");
            if(mappingGrid.Rows[0].Height<mappingGrid.Font.Height+8)throw new Exception("Populated restore row clips text.");
            Console.WriteLine("PASS populated local-account merge rows, destination path, cross-SID sign-in suggestion and restricted restore actions.");
            if(mappingGrid.Columns.Cast<DataGridViewColumn>().Any(c=>c is DataGridViewComboBoxColumn))throw new Exception("Restore summary still contains embedded dropdowns.");
            form.EditRestoreProfile(mappingGrid.Rows[0],delegate(Form editor){Layout(editor);var destinationList=editor.Controls.Find("RestoreDestinationList",true).OfType<ListBox>().Single();var replacePolicy=editor.Controls.Find("ReplacePolicy",true).OfType<RadioButton>().Single();if(destinationList.Items.Count!=1||replacePolicy.Enabled)throw new Exception("Restore editor account choices or cross-account policy are incorrect.");using(var bitmap=new Bitmap(editor.Width,editor.Height)){editor.DrawToBitmap(bitmap,new Rectangle(Point.Empty,editor.Size));bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"restore-editor-preview.png"));}var apply=editor.Controls.Find("ApplyRestoreOptions",true).OfType<Button>().Single();if(!editor.ClientRectangle.Contains(editor.RectangleToClient(apply.RectangleToScreen(apply.ClientRectangle))))throw new Exception("Restore editor footer is clipped.");apply.GetType().GetMethod("OnClick",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(apply,new object[]{EventArgs.Empty});});
            if(Convert.ToString(mappingGrid.Rows[0].Cells["Action"].Value)!="Merge"||Convert.ToString(suggested.SelectedItem)!=destinationLocal.Account)throw new Exception("Restore editor did not preserve the merge and sign-in plan.");
            Console.WriteLine("PASS separate restore editor replaces table dropdowns and applies the explicit account plan.");
            form.ShowRestorePlans(new System.Collections.Generic.List<RestoreAccountPlan>{new RestoreAccountPlan {SourceSid=sourceLocal.Sid,ResolvedSid=destinationLocal.Sid,Account=destinationLocal.Account,Action="Overwrite"}});
            if(Convert.ToString(mappingGrid.Rows[0].Cells["Action"].Value)!="Overwrite"||Convert.ToString(mappingGrid.Rows[0].Cells["Target"].Value)!=destinationLocal.Path)throw new Exception("Accepted restore plan still displays Skip or an incorrect destination.");
            form.ShowPreparedRestoreTarget(sourceLocal.Sid,destinationLocal.Account,destinationLocal.Path,"Merge");Console.WriteLine("PASS accepted and prepared restore plans remain visible in the read-only table.");
            GuidedRestore.Choose(form,new Package {Computer="OLDPC",Profiles=new System.Collections.Generic.List<ProfileRecord>{new ProfileRecord {Profile=sourceLocal,Files=new System.Collections.Generic.List<Entry>()}}},new System.Collections.Generic.List<Profile>{destinationLocal},delegate(Form wizard){Layout(wizard);var sourceChoices=wizard.Controls.Find("RestoreSourceSelection",true).OfType<CheckedListBox>().Single();if(sourceChoices.CheckedItems.Count!=1)throw new Exception("Restore wizard does not start with available profiles selected.");using(var bitmap=new Bitmap(wizard.Width,wizard.Height)){wizard.DrawToBitmap(bitmap,new Rectangle(Point.Empty,wizard.Size));bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"restore-wizard-preview.png"));}});
            GuidedRestore.Plan(form,new Package {Computer="OLDPC"},new ProfileRecord {Profile=sourceLocal,Files=new System.Collections.Generic.List<Entry>()},new System.Collections.Generic.List<Profile>{destinationLocal},delegate(Form planDialog){Audit(planDialog,"restore-account-plan");});
            Layout(form);
            using (var bitmap = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
                bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "restore-preview.png"));
            }
            form.Size = form.MinimumSize; Layout(form); Layout(form); var restoreInstructions=form.Controls.Find("RestoreInstructions",true).OfType<Label>().Single();if(restoreInstructions.Visible&&(restoreInstructions.Height<restoreInstructions.GetPreferredSize(new Size(restoreInstructions.Width,0)).Height || restoreInstructions.Width>restoreInstructions.Parent.ClientSize.Width))throw new Exception("Restore instructions are clipped at compact width.");Console.WriteLine("PASS restore instructions wrap without clipping at compact width.");
            Rectangle cancelBounds = form.RectangleToClient(cancelButton.RectangleToScreen(cancelButton.ClientRectangle));
            if (!form.ClientRectangle.Contains(cancelBounds)) throw new Exception("Cancel button is clipped: "+cancelBounds+" form "+form.ClientRectangle+" min "+form.MinimumSize+" dpi "+form.DeviceDpi);
            foreach(string title in new[]{"Output","Export report"}){var button=Find(form,title);if(button==null||button.Height<32||!button.Parent.ClientRectangle.Contains(button.Bounds))throw new Exception(title+" button is clipped or too short.");}
            string report=DiagnosticReport.Build("Expected copy; received test failure","Failed","Elapsed 00:00:03","Synthetic output only","Synthetic exception details");
            if(!report.Contains("Expected copy")||!report.Contains("Synthetic exception")||!report.Contains("App version:")||!report.Contains("Synthetic output"))throw new Exception("Diagnostic report omits required investigation details.");
            Console.WriteLine("PASS output/export controls fit and diagnostic reports contain notes, version, output and errors.");
            string masked=DiagnosticReport.Mask(Environment.UserDomainName+"\\unrelated-student at C:\\Users\\unrelated-student\\file.txt\r\n192.0.2.8 sample@example.org");if(masked.Contains("unrelated-student")||masked.Contains("192.0.2.8")||masked.Contains("sample@example.org"))throw new Exception("Diagnostic masking left a common identifier visible.");
            Console.WriteLine("PASS report masking handles domain-qualified accounts before replacing individual domain names.");
            string sizingRoot=Path.Combine(Path.GetTempPath(),"ProfileWizard-size-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(sizingRoot);File.WriteAllBytes(Path.Combine(sizingRoot,"sample.dat"),new byte[12345]);
            var inventory=(System.Collections.Generic.List<Profile>)typeof(MainForm).GetField("profileInventory",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);var measured=new Profile {Sid="synthetic",Account="EXAMPLE\\size-test",Path=sizingRoot};inventory.Clear();inventory.Add(measured);
            typeof(MainForm).GetMethod("MeasureProfileSizes",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(form,null);var deadline=DateTime.UtcNow.AddSeconds(5);while(DateTime.UtcNow<deadline && !(bool)typeof(MainForm).GetField("sizesRunning",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form)){Application.DoEvents();}
            while(DateTime.UtcNow<deadline && (bool)typeof(MainForm).GetField("sizesRunning",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form)){Application.DoEvents();System.Threading.Thread.Sleep(10);}
            if(measured.SizeBytes!=12345)throw new Exception("Background measurement did not return exact selected file bytes.");inventory.Clear();Console.WriteLine("PASS background profile measurement completes without a blocking UI operation.");
            var restoreButton = Find(form, "Restore user(s)");
            foreach(string actionName in new[]{"Restore user(s)","Checks ▾","Recovery ▾","Applications…"}){var action=Find(form,actionName);if(action==null||!form.ClientRectangle.Contains(form.RectangleToClient(action.RectangleToScreen(action.ClientRectangle)))||!action.Parent.ClientRectangle.Contains(action.Bounds))throw new Exception("Restore footer action is clipped: "+actionName);}
            foreach(string actionName in new[]{"Verify backup","Retry failed apps","Retry permissions","Recover backup folder","Repack verified folder","View restore checks","Check account links","Import printers"})if(!HasAction(form,actionName))throw new Exception("Missing restore menu command: "+actionName);
            Console.WriteLine("PASS compact restore bar exposes four actions and retains eight secondary commands in menus.");
            var liveOutput=(TextBox)typeof(MainForm).GetField("output",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);if(liveOutput.ClientSize.Height<liveOutput.Font.Height*3)throw new Exception("Compact output does not show at least three complete lines.");
            using (var bitmap = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
                bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "compact-preview.png"));
            }
            Console.WriteLine("PASS compact layout keeps the cancel button visible.");
            form.Size = new Size(1180, 900); switcher.SelectedIndex = 0; Layout(form);
            var folderChoice = Find(form, "Selected folders…"); folderChoice.GetType().GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(folderChoice, new object[] { EventArgs.Empty });
            if (!previewName.Text.EndsWith("-folders"+NativeCodec.Extension(NativeCodec.Selected))) throw new Exception("Folder transfer choice does not update the archive preview.");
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
                var accountLabel=(Label)typeof(FolderSelection).GetField("accountName",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(chooser); if(accountLabel.Height>44*chooser.DeviceDpi/96 || accountLabel.Width<100 || !accountLabel.Text.Contains("alice")) throw new Exception("Account selector label is clipped or incorrect.");
                using(var bitmap=new Bitmap(chooser.Width,chooser.Height)) {chooser.DrawToBitmap(bitmap,new Rectangle(Point.Empty,chooser.Size));bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"folders-preview.png"));}
                chooser.Size=chooser.MinimumSize;Layout(chooser);
                Rectangle footerBounds=chooser.RectangleToClient(acceptFolders.RectangleToScreen(acceptFolders.ClientRectangle));if(!chooser.ClientRectangle.Contains(footerBounds))throw new Exception("Folder selection footer is clipped.");
                acceptFolders.GetType().GetMethod("OnClick",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(acceptFolders,new object[] {EventArgs.Empty});if(chooser.Selection["one"].Count!=1||chooser.Selection["two"].Count!=1)throw new Exception("Folder selector result lost per-account scope.");
            }
            Console.WriteLine("PASS folder selector retains per-account choices, validates readiness, and fits its compact footer.");
            switcher.SelectedIndex=4;Layout(form);
            using(var bitmap=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"wiztree-preview.png"));}
            switcher.SelectedIndex=5;Layout(form);
            using(var bitmap=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(bitmap,new Rectangle(Point.Empty,form.Size));bitmap.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"revo-preview.png"));}
            switcher.SelectedIndex=4;Layout(form);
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
            form.TourAudit=true;form.StartPosition=FormStartPosition.Manual;form.Location=new Point(-32000,-32000);form.ShowInTaskbar=false;form.Show();Application.DoEvents();
            var tourSteps=form.TourSteps();if(tourSteps.Count<24||tourSteps.Any(s=>s.Target==null))throw new Exception("Tour is missing a control or workflow.");
            bool tourSaved=false;var tourPreferences=new AppPreferences();
            using(var tour=new SpotlightTour(form,tourSteps,tourPreferences,delegate{tourSaved=true;})){
                var tourStartSize=form.Size;foreach(var tourSize in new[]{form.Size,new Size(Math.Min(2000,Screen.PrimaryScreen.WorkingArea.Width),Math.Min(1454,Screen.PrimaryScreen.WorkingArea.Height))}){form.Size=tourSize;Layout(form);for(int i=0;i<tourSteps.Count;i++){tour.MoveTo(i);Layout(tour);{var cardBox=(Control)typeof(SpotlightTour).GetField("card",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).GetValue(tour);var navBox=form.Controls.OfType<Control>().SelectMany(AllControls).OfType<PageSwitcher>().First().Navigation;int navBottom=navBox.RectangleToScreen(navBox.ClientRectangle).Bottom-tour.Top;if(tour.Highlight.Top>=navBottom&&cardBox.Top<navBottom)throw new Exception("Tour card "+(i+1)+" ("+tourSteps[i].Title+") covers the navigation icons: card "+cardBox.Bounds+", navigation ends at "+navBottom);if(!tour.ClientRectangle.Contains(cardBox.Bounds))throw new Exception("Tour card "+(i+1)+" runs off the window: "+cardBox.Bounds);}if(tour.Highlight.Width<8||tour.Highlight.Height<8){for(Control debug=tourSteps[i].Target;debug!=null;debug=debug.Parent)Console.WriteLine("TOUR DEBUG "+debug.GetType().Name+" "+debug.Text+" bounds="+debug.Bounds+" client="+debug.ClientRectangle+" visible="+debug.Visible+(debug is ScrollableControl?" scroll="+((ScrollableControl)debug).AutoScrollPosition+" auto="+((ScrollableControl)debug).AutoScroll+" display="+((ScrollableControl)debug).DisplayRectangle:""));throw new Exception("Tour highlight is missing at step "+i+": "+tourSteps[i].Title);}var card=tour.Controls[0];if(!tour.ClientRectangle.Contains(card.Bounds))throw new Exception("Tour explanation is clipped at step "+i);if(tourSize==tourStartSize&&(i==1||i==10||i==15||i==24))Audit(tour,"spotlight-"+i);if(tourSize!=tourStartSize&&i==19){using(var shot=new Bitmap(tour.Width,tour.Height)){tour.DrawToBitmap(shot,new Rectangle(Point.Empty,tour.Size));shot.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"tour-step-20-preview.png"));}}}}form.Size=tourStartSize;Layout(form);
                tour.MoveTo(1);if(tour.StepIndex!=1)throw new Exception("Tour Back navigation failed.");
                tour.Shown+=delegate{tour.MoveTo(1);((Button)Find(tour,"Next")).PerformClick();if(tour.StepIndex!=2||tour.Highlight.Height<8)throw new Exception("Modal tour Next failed.");((Button)Find(tour,"Back")).PerformClick();if(tour.StepIndex!=1)throw new Exception("Modal tour Back failed.");((CheckBox)Find(tour,"Show tour at startup")).Checked=false;((Button)Find(tour,"Skip tour")).PerformClick();};tour.ShowDialog(form);
            }if(!tourSaved||tourPreferences.ShowTour)throw new Exception("Tour opt-out was not saved on close.");form.Hide();
            Console.WriteLine("PASS spotlight tour targets every step, fits explanations and supports backward navigation without executing actions.");
            Console.WriteLine("UI audit rendered; synthetic printer list displayed offscreen with live loading suppressed.");
        }
    }
}
