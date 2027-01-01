using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Windows.Forms;
namespace ProfileWizard
{
    internal static class GuidedRestore
    {
        internal static string ActionLabel(string action){return action=="Replace"?"Fresh profile restore":action=="Overwrite"?"Update existing files":action=="Merge"?"Merge files":action;}
        internal static string ReviewedMode(bool fresh,bool overwrite,Package package,ProfileRecord record,Profile target)
        {
            if(!fresh)return overwrite?"Overwrite":"Merge";
            if(package.FoldersOnly||!record.Files.Any(f=>String.Equals(f.Path,"NTUSER.DAT",StringComparison.OrdinalIgnoreCase)&&f.Length>0))throw new IOException("Fresh profile restore needs a full backup including NTUSER.DAT. This backup supports file updates or merging.");
            if(!ProfileRetarget.FreshAllowed(record,target))throw new IOException("Fresh profile restore of the same account needs its original profile folder. Choose Update existing files for this destination.");
            return "Replace";
        }
        internal static List<RestoreAccountPlan> Choose(Form owner,Package package,List<Profile> targets,Action<Form> preview=null,string title="Restore user(s)")
        {
            int dpi=owner.DeviceDpi;Func<int,int> d=n=>n*dpi/96;List<RestoreAccountPlan> result=null;
            using(var form=Window(owner,title,780,580)){
                var layout=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(d(16)),ColumnCount=1,RowCount=4};layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,d(52)));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,d(40)));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,d(42)));
                var list=new CheckedListBox {Name="RestoreSourceSelection",Dock=DockStyle.Fill,CheckOnClick=true,IntegralHeight=false};foreach(var record in package.Profiles)list.Items.Add(record,true);
                list.DisplayMember="";list.Format+=delegate(object s,ListControlConvertEventArgs e){var record=e.ListItem as ProfileRecord;if(record!=null)e.Value=record.Profile.Account+"  ·  "+(record.Files.Sum(f=>f.Length)/1000000000.0).ToString("N2")+" GB";};list.FormattingEnabled=true;
                var signin=new DarkCheckBox {Name="WizardSuggestSignIn",Text="Preselect the first restored destination at next sign-in (no automatic sign-in)",Dock=DockStyle.Fill,Checked=true};
                var footer=new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft};var next=new DarkButton {Name="RestoreWizardNext",Text="Next: review accounts",Width=d(200),Height=d(30)};var cancel=new DarkButton {Text="Cancel",Width=d(110),Height=d(30),DialogResult=DialogResult.Cancel};footer.Controls.Add(next);footer.Controls.Add(cancel);layout.Controls.Add(new Label {Text="Select the profiles to restore. Existing destination accounts are recognized automatically. Choose a fresh profile restore, file update, merge, or skip next.",Dock=DockStyle.Fill},0,0);layout.Controls.Add(list,0,1);layout.Controls.Add(signin,0,2);layout.Controls.Add(footer,0,3);form.Controls.Add(layout);form.CancelButton=cancel;DarkTheme.Apply(layout);list.BackColor=Color.FromArgb(42,48,58);
                next.Click+=delegate{if(list.CheckedItems.Count==0){MessageBox.Show(form,"Select at least one source profile.");return;}var plans=new List<RestoreAccountPlan>();foreach(ProfileRecord record in list.CheckedItems){var plan=Plan(form,package,record,targets);if(plan==null){foreach(var p in plans)p.Password=null;return;}plans.Add(plan);}if(plans.All(p=>p.Action=="Skip")){MessageBox.Show(form,"All profiles were skipped.");return;}if(plans.Where(p=>p.Action!="Skip").GroupBy(p=>p.Account,StringComparer.OrdinalIgnoreCase).Any(g=>g.Count()>1)){MessageBox.Show(form,"Two source profiles cannot restore into the same destination account.");return;}result=plans;if(signin.Checked)result.First(p=>p.Action!="Skip").Suggest=true;form.DialogResult=DialogResult.OK;};if(preview!=null)preview(form);else form.ShowDialog(owner);
            }return result;
        }
        internal static RestoreAccountPlan Plan(Form owner,Package package,ProfileRecord record,List<Profile> targets,Action<Form> preview=null)
        {
            int dpi=owner.DeviceDpi;Func<int,int> d=n=>n*dpi/96;RestoreAccountPlan result=null;var source=record.Profile;var matched=targets.FirstOrDefault(p=>p.Sid==source.Sid&&!p.Special);if(package.Profiles!=null)RestoreAccounts.Remember(package.Profiles.Where(r=>r!=null).Select(r=>r.Profile));else RestoreAccounts.Remember(new[]{source});string proposed=matched==null?RestoreAccounts.DefaultAccount(source,package.Computer):RestoreAccounts.DisplayName(matched);
            using(var form=Window(owner,"Restore "+source.Account,800,700)){
                bool full= !package.FoldersOnly&&record.Files.Any(f=>String.Equals(f.Path,"NTUSER.DAT",StringComparison.OrdinalIgnoreCase)&&f.Length>0);
                string machinePrefix=Environment.MachineName+"\\";bool local=proposed.StartsWith(machinePrefix,StringComparison.OrdinalIgnoreCase);
                string domainText=local?"":proposed;string localText=local?proposed.Substring(machinePrefix.Length):RestoreAccounts.UserName(proposed);bool entra=false;string entraText="";
                var layout=new TableLayoutPanel {Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Padding=new Padding(d(20),d(16),d(20),d(8)),ColumnCount=1};layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
                Func<string,bool,Label> text=(value,heading)=>new Label {Text=value,AutoSize=true,Margin=new Padding(0,heading?d(14):d(2),0,d(4)),Font=heading?new Font(UiTypography.Family,11,FontStyle.Bold):null};
                var title=text("Restoring "+source.Account+"  ·  "+(record.Files.Sum(f=>f.Length)/1000000000.0).ToString("N2")+" GB",false);title.Font=new Font(UiTypography.Family,12,FontStyle.Bold);
                var existingMode=new DarkButton {Name="RestoreExistingAccountMode",Text="Existing or domain account",Width=d(240),Height=d(32)};var localMode=new DarkButton {Name="RestoreLocalAccountMode",Text="Local account on this PC",Width=d(240),Height=d(32)};
                var modes=new FlowLayoutPanel {AutoSize=true,WrapContents=true,Margin=new Padding(0)};modes.Controls.Add(existingMode);modes.Controls.Add(localMode);var entraMode=new DarkButton {Name="RestoreEntraAccountMode",Text="Entra account (preview)",Width=d(240),Height=d(32)};modes.Controls.Add(entraMode);
                var hint=text("",false);
                var prefix=new Label {Name="RestoreLocalPrefix",Text=machinePrefix,AutoSize=true,Anchor=AnchorStyles.Left,Margin=new Padding(0,d(4),0,0)};
                var account=new TextBox {Name="RestoreDestinationAccount",Anchor=AnchorStyles.Left|AnchorStyles.Right};
                var accountRow=new TableLayoutPanel {AutoSize=true,ColumnCount=2,Dock=DockStyle.Top,Margin=new Padding(0)};accountRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));accountRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));accountRow.Controls.Add(prefix,0,0);accountRow.Controls.Add(account,1,0);
                var password=new TextBox {Name="RestoreNewPassword",UseSystemPasswordChar=true,Anchor=AnchorStyles.Left|AnchorStyles.Right};var confirm=new TextBox {Name="RestoreConfirmPassword",UseSystemPasswordChar=true,Anchor=AnchorStyles.Left|AnchorStyles.Right};
                var passwords=new TableLayoutPanel {Name="RestorePasswordSection",AutoSize=true,ColumnCount=1,Dock=DockStyle.Top,Margin=new Padding(0,d(6),0,0)};passwords.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
                passwords.Controls.Add(text("Password for the new account",false));passwords.Controls.Add(password);passwords.Controls.Add(text("Type the password again",false));passwords.Controls.Add(confirm);passwords.Controls.Add(text("Not needed if this account already exists on this PC.",false));
                var objectId=new TextBox {Name="RestoreEntraObjectId",Anchor=AnchorStyles.Left|AnchorStyles.Right,MaxLength=60};
                var entraSection=new TableLayoutPanel {Name="RestoreEntraSection",AutoSize=true,ColumnCount=1,Dock=DockStyle.Top,Margin=new Padding(0,d(6),0,0)};entraSection.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
                entraSection.Controls.Add(text("Object ID (Entra admin center > Users > the person)",false));entraSection.Controls.Add(objectId);entraSection.Controls.Add(text("Not needed if they have already signed in on this PC. Check it carefully: the profile goes to the person with this ID.",false));
                var fresh=new RadioButton {Name="RestoreFreshProfile",Text="Fresh profile restore (recommended): files and settings, like the old PC",Checked=full,Enabled=full,AutoSize=true};
                var overwrite=new RadioButton {Name="RestoreUpdateFiles",Text="Update existing files: copy files in, keep this account's settings",Checked=!full,AutoSize=true};
                var merge=new RadioButton {Name="RestoreMergeFiles",Text="Merge files: copy files in, keep newer files already here",AutoSize=true};
                var skip=new RadioButton {Text="Skip this profile",AutoSize=true};
                var policies=new FlowLayoutPanel {AutoSize=true,FlowDirection=FlowDirection.TopDown,WrapContents=false,Margin=new Padding(0)};policies.Controls.Add(fresh);policies.Controls.Add(overwrite);policies.Controls.Add(merge);policies.Controls.Add(skip);
                var status=new Label {Name="RestorePolicyStatus",AutoSize=true,Margin=new Padding(0,d(12),0,0)};var error=new Label {Name="RestorePlanError",AutoSize=true,ForeColor=Color.FromArgb(255,150,130),Margin=new Padding(0,d(8),0,0),Visible=false};
                foreach(Control c in new Control[]{title,text("1.  Which account gets this profile?",true),modes,hint,accountRow,passwords,entraSection,text("2.  How should it be restored?",true),policies,status,error}){layout.Controls.Add(c);}
                Action wrap=delegate{int width=Math.Max(d(200),form.ClientSize.Width-d(64));foreach(Control c in layout.Controls)if(c is Label)c.MaximumSize=new Size(width,0);foreach(Control c in passwords.Controls.Cast<Control>().Concat(entraSection.Controls.Cast<Control>()))if(c is Label)c.MaximumSize=new Size(width,0);objectId.Width=width;status.MaximumSize=new Size(width,0);account.Width=width-prefix.Width;password.Width=width;confirm.Width=width;};
                Action describe=delegate{
                    status.Text=fresh.Checked?"Brings over the files and the settings (desktop, taskbar, app settings). The account's current profile is moved aside and kept; if Profile Wizard just created the account, that empty copy is removed when the restore succeeds. Into a different account, settings are adjusted for that account, but saved passwords (browser, Credential Manager) have to be entered again."
                        :overwrite.Checked?"Copies the backup's files into the account's existing profile and replaces files with the same name. The account keeps its own settings. Slower than a fresh restore."
                        :merge.Checked?"Copies the backup's files into the account's existing profile but keeps any file that is newer here. The account keeps its own settings. Slower than a fresh restore."
                        :"This profile is not restored.";};
                Action showMode=delegate{
                    foreach(var pair in new[]{new{Button=existingMode,On=!local&&!entra,Label="Existing or domain account"},new{Button=localMode,On=local,Label="Local account on this PC"},new{Button=entraMode,On=entra,Label="Entra account (preview)"}}){pair.Button.Text=(pair.On?"✓  ":"")+pair.Label;pair.Button.BackColor=pair.On?Color.FromArgb(38,92,140):DarkTheme.Surface;pair.Button.ForeColor=DarkTheme.Text;pair.Button.Invalidate();}
                    prefix.Visible=local;passwords.Visible=local;entraSection.Visible=entra;
                    hint.Text=entra?"For a PC that is already joined to Microsoft Entra. Type the person's sign-in address, for example jsmith@example.com. This is new and has not been tested on an Entra-joined PC yet: try it with a spare account first."+(RestoreAccounts.EntraJoined()?"":"\nThis PC is not joined to Entra."):local?"Type a username. If it doesn't exist yet, Profile Wizard creates it on this PC ("+Environment.MachineName+") with the password below.":"Type DOMAIN\\username, for example EXAMPLE\\jsmith. The account must already exist.";
                    account.Text=entra?entraText:local?localText:domainText;wrap();account.Focus();account.SelectAll();};
                Action keep=delegate{string now=account.Text.Trim();if(entra)entraText=now;else if(local)localText=now;else domainText=now;};
                existingMode.Click+=delegate{if(local||entra){keep();local=entra=false;showMode();}};
                entraMode.Click+=delegate{if(!entra){keep();local=false;entra=true;showMode();}};
                localMode.Click+=delegate{if(!local){keep();entra=false;if(localText.Length==0)localText=RestoreAccounts.UserName(domainText);local=true;showMode();}};
                foreach(var radio in new[]{fresh,overwrite,merge,skip})radio.CheckedChanged+=delegate{describe();};
                var apply=new DarkButton {Text="Use this destination",Width=d(180),Height=d(30),Tag="primary"};var footer=new FlowLayoutPanel {Dock=DockStyle.Bottom,Height=d(46),FlowDirection=FlowDirection.RightToLeft,Padding=new Padding(0,d(4),d(12),0)};var cancelPlan=new DarkButton {Text="Cancel",Width=d(100),Height=d(30),DialogResult=DialogResult.Cancel};footer.Controls.Add(apply);footer.Controls.Add(cancelPlan);form.CancelButton=cancelPlan;form.AcceptButton=apply;
                var viewport=new Panel {Dock=DockStyle.Fill,AutoScroll=true};viewport.Controls.Add(layout);form.Controls.Add(viewport);form.Controls.Add(footer);DarkTheme.Apply(layout);DarkTheme.Apply(footer);foreach(var input in new[]{account,password,confirm,objectId}){input.BorderStyle=BorderStyle.FixedSingle;input.BackColor=Color.FromArgb(42,48,58);}
                form.Resize+=delegate{wrap();};describe();showMode();
                apply.Click+=delegate{
                    error.Visible=false;string typed=account.Text.Trim();
                    if(skip.Checked){result=new RestoreAccountPlan {SourceSid=source.Sid,Action="Skip",Account=local?machinePrefix+typed:typed};form.DialogResult=DialogResult.OK;return;}
                    try{
                    if(local&&typed.IndexOf('\\')>=0)throw new IOException("Type only the username. "+machinePrefix+" is added for you.");
                    string name=entra?RestoreAccounts.UseEntra(typed,objectId.Text):local?machinePrefix+typed:typed;
                    if(String.IsNullOrWhiteSpace(typed)||name.IndexOf('\\')<1)throw new IOException(local?"Type a username.":"Type DOMAIN\\username, or click \"Local account on this PC\".");
                    if(name.StartsWith(".\\"))name=Environment.MachineName+name.Substring(1);bool isLocal=name.StartsWith(machinePrefix,StringComparison.OrdinalIgnoreCase);string sid=null;bool create=false;
                    try{sid=RestoreAccounts.Resolve(name);}catch(IdentityNotMappedException){if(RestoreAccounts.EntraName(name))throw new IOException("Windows doesn't know this Entra account yet. Click \"Entra account (preview)\" and type the object ID too.");if(!isLocal)throw new IOException("That domain account was not found. Check the name and that this PC can reach the domain. No account was created.");RestoreAccounts.ValidateLocalName(RestoreAccounts.UserName(name));if(password.Text.Length==0||password.Text!=confirm.Text)throw new IOException(local?"This account doesn't exist yet. Type the same password in both password boxes to create it.":"This local account doesn't exist yet. Click \"Local account on this PC\" and type a password to create it.");create=true;}
                    var existing=targets.FirstOrDefault(p=>p.Sid==sid);if(existing!=null&&(existing.Loaded||existing.Special))throw new IOException("This account is signed in or is a protected Windows account. Sign it out first, or choose Skip.");string mode=ReviewedMode(fresh.Checked,overwrite.Checked,package,record,existing??new Profile {Sid=sid,Path=source.Path});if(existing!=null&&!Directory.Exists(Migration.Fs(existing.Path))&&mode!="Replace")throw new IOException("This account's profile folder is missing. Choose Fresh profile restore to rebuild it.");result=new RestoreAccountPlan {SourceSid=source.Sid,Account=name,ResolvedSid=sid,CreateLocal=create,CreateProfile=existing==null,Password=create?password.Text:null,Action=mode,FreshProfile=fresh.Checked};password.Clear();confirm.Clear();form.DialogResult=DialogResult.OK;
                }catch(Exception ex){error.Text=ex.Message;error.Visible=true;}};if(preview!=null)preview(form);else form.ShowDialog(owner);password.Clear();confirm.Clear();
            }return result;
        }
        // The "Review restore" page: short sections, one item per line (see ReliabilityTools.Formatted for the markup).
        internal static string ReviewText(List<RestoreAccountPlan> plans,Package package,List<ReinstallPackage> desktopApps)
        {
            var text=new System.Text.StringBuilder();Action<string> line=s=>text.Append(s+"\n");
            Action<string,IEnumerable<string>> section=delegate(string heading,IEnumerable<string> items){var list=items.Where(x=>!String.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();if(list.Count==0)return;line("");line("## "+heading.Replace("{n}",list.Count.ToString()));foreach(string item in list)line("- "+item);};
            line("## Who gets restored");
            foreach(var plan in plans){
                var record=package.Profiles==null?null:package.Profiles.FirstOrDefault(r=>r.Profile.Sid==plan.SourceSid);string from=record==null?plan.SourceSid:record.Profile.Account;
                if(plan.Action=="Skip"){line("- "+from+": skipped");continue;}
                line("- "+from+"  →  "+plan.Account+":  "+ActionLabel(plan.Action)+(plan.CreateLocal?". A new local account is created with the password you typed.":plan.CreateProfile?". Windows sets up a new profile for this account first.":".")+(RestoreAccounts.EntraObjectId(plan.ResolvedSid)==null?"":" Entra object ID: "+RestoreAccounts.EntraObjectId(plan.ResolvedSid)));
            }
            var active=plans.Where(p=>p.Action!="Skip").ToList();
            if(active.Any(p=>p.Action=="Replace"))section("What Fresh profile restore does",new[]{
                "Files and settings come across, like on the old PC.",
                "The account's current profile is moved aside and kept. If Profile Wizard just created the account, that empty copy is removed when the restore succeeds.",
                active.Any(p=>p.Action=="Replace"&&p.ResolvedSid!=null&&p.ResolvedSid!=p.SourceSid)?"Into a different account, settings are adjusted for that account. Saved passwords (browser, Credential Manager) have to be entered again.":null});
            if(active.Any(p=>p.Action=="Overwrite"||p.Action=="Merge"))section("What Update / Merge does",new[]{"Files are copied into the existing profile. The account keeps its own settings.",active.Any(p=>p.Action=="Merge")?"Merge keeps any file that is newer on this PC.":null});
            if(active.Any(p=>RestoreAccounts.EntraObjectId(p.ResolvedSid)!=null))section("Microsoft Entra account (preview)",new[]{"This has not been tested on an Entra-joined PC yet. Keep the old PC and the backup until the person has signed in and checked everything.","Compare the object ID above with the Entra admin center: the profile goes to the person with that ID."});
            var machine=package.Machine;int bundled=machine==null?0:machine.Apps.Count;
            int total=(desktopApps??new List<ReinstallPackage>()).Select(p=>p.Id).Concat(machine==null?new string[0]:machine.Apps.Select(a=>a.Id)).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            if(total==0)section("Apps",new[]{"This backup has no app list. Files and settings are restored; programs are not installed."});
            else section("Apps: "+total+" install by themselves while the profile restores",new[]{bundled>0?bundled+" from installers inside the backup (no internet needed)":null,total-bundled>0?(total-bundled)+" through WinGet (internet needed)":null,"Apps already on this PC are left as they are."});
            if(machine!=null){
                section("Programs reinstalled from the old PC's installers ({n})",machine.Msis.Select(m=>m.Name).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase));
                section("Programs copied from the old PC, only where missing ({n})",machine.Copies.Select(c=>c.Name).OrderBy(x=>x,StringComparer.OrdinalIgnoreCase));
                section("Portable programs put back in their folders ({n})",machine.Portable.Select(p=>p.Original));
                section("Drivers ({n})",machine.Drivers.Select(d=>d.Provider+" ("+d.Inf+")"));
                section("Windows features, added if missing ({n})",machine.Capabilities.Concat(machine.Features).Select(f=>f.Split(new[]{"~~"},StringSplitOptions.None)[0]));
            }
            section("Also restored",new[]{machine!=null&&machine.Wifi.Count>0?"Wi-Fi networks: "+machine.Wifi.Count+(machine.WifiKeys?" (with passwords)":" (passwords not included)"):null,package.Printers!=null?"Printers: added after the profile is restored":null});
            section("Good to know",new[]{package.FoldersOnly?"This backup has only selected folders. App settings outside those folders are not included.":null,"Domain and Entra accounts are never created; they must already exist.","If a step fails, any account or profile already created is kept."});
            return text.ToString().TrimEnd('\n');
        }
        internal static Form Window(Form owner,string title,int width,int height)
        {
            int dpi=owner==null?96:owner.DeviceDpi;var area=owner==null?Screen.PrimaryScreen.WorkingArea:Screen.FromControl(owner).WorkingArea;return new Form {Text=title,Size=new Size(Math.Min(width*dpi/96,area.Width-24),Math.Min(height*dpi/96,area.Height-24)),Font=new Font(UiTypography.Family,10),AutoScaleMode=AutoScaleMode.None,StartPosition=FormStartPosition.CenterParent,BackColor=DarkTheme.Background,ForeColor=DarkTheme.Text};
        }
    }
}
