using System;
using System.Drawing;
using System.IO;
using System.Diagnostics;
using System.Text;
using System.Windows.Forms;

namespace ProfileWizard
{
    internal sealed class DomainTools : UserControl
    {
        readonly AppPreferences preferences;readonly Action<Action> run;readonly Action<string> log;
        readonly Label membership=new Label {Name="DomainMembershipStatus",AutoSize=true,MaximumSize=new Size(700,0),Text="Reading this PC's name and domain…"};
        readonly TextBox domain=new TextBox {Name="JoinDomainName",Dock=DockStyle.Fill,Tag="outlined-input",MinimumSize=new Size(0,30)},computer=new TextBox {Name="NewComputerName",Dock=DockStyle.Fill,MaxLength=15,Tag="outlined-input",MinimumSize=new Size(0,30)};
        DomainState state;bool restartPending;string loadedDefault;
        internal DomainTools(AppPreferences settings,Action<Action> worker,Action<string> logger,Action openSettings)
        {
            preferences=settings;run=worker;log=logger;Name="DomainToolsPanel";Dock=DockStyle.Fill;AutoScroll=true;Padding=new Padding(12);
            var layout=new TableLayoutPanel {Name="DomainSections",Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=2,RowCount=3};
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            var status=Section("THIS COMPUTER",membership,Actions(Make("Refresh membership",RefreshMembership)));
            status.Name="DomainStatusSection";
            var naming=Section("COMPUTER NAME",Help("New name · optional when joining a domain"),computer,Actions(Make("Rename computer…",delegate{Begin("rename");})),Help("Rename separately, or enter a name here before joining. Restart after a successful change."));
            naming.Name="ComputerNameSection";
            var directory=Section("DOMAIN MEMBERSHIP",Help("Domain name · default from Settings"),domain,Actions(Make("Join domain…",delegate{Begin("join");}),Make("Leave domain…",delegate{Begin("leave");}),Make("Domain defaults",delegate{openSettings();LoadDefaults();})),Help("Domain changes ask for fresh credentials. Before leaving, verify a working local administrator sign-in. Restart after a successful change."));
            directory.Name="DomainMembershipSection";
            var policy=Make("Run gpupdate /force",delegate{run(delegate{GroupPolicyUpdate.Run(log);});});policy.Name="GroupPolicyUpdate";
            var maintenance=Section("GROUP POLICY",Help("Reapply computer policy and user policy for the account running Profile Wizard. Review Output for results and any manual restart or sign-out requirements."),Actions(policy));
            maintenance.Name="GroupPolicySection";
            layout.Controls.Add(status,0,0);layout.Controls.Add(naming,0,1);layout.Controls.Add(directory,1,1);layout.Controls.Add(maintenance,1,0);
            bool? stacked=null;
            Action arrange=delegate{
                bool narrow=ClientSize.Width<900*DeviceDpi/96;
                if(stacked==narrow)return;stacked=narrow;layout.SuspendLayout();
                layout.SetColumnSpan(naming,narrow?2:1);layout.SetColumnSpan(directory,narrow?2:1);
                layout.SetColumnSpan(status,narrow?2:1);layout.SetColumnSpan(maintenance,narrow?2:1);
                layout.SetCellPosition(naming,new TableLayoutPanelCellPosition(0,1));layout.SetCellPosition(directory,new TableLayoutPanelCellPosition(narrow?0:1,narrow?2:1));layout.SetCellPosition(maintenance,new TableLayoutPanelCellPosition(narrow?0:1,narrow?3:0));
                layout.RowCount=narrow?4:2;layout.RowStyles.Clear();for(int i=0;i<layout.RowCount;i++)layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));layout.ResumeLayout(true);
            };
            Action extent=delegate{int height=Math.Max(layout.Height,layout.GetPreferredSize(new Size(layout.Width,0)).Height)+Padding.Vertical;if(AutoScrollMinSize.Height!=height)AutoScrollMinSize=new Size(0,height);};
            layout.SizeChanged+=delegate{extent();};layout.Layout+=delegate{extent();};Layout+=delegate{extent();};
            Controls.Add(layout);SizeChanged+=delegate{arrange();};HandleCreated+=delegate{arrange();};arrange();LoadDefaults();DarkTheme.Apply(this);if(preferences.StartupDomain)ReadOnce();
            foreach(var field in new[]{domain,computer}){field.BorderStyle=BorderStyle.FixedSingle;field.BackColor=Color.FromArgb(42,48,58);field.ForeColor=Color.White;}
        }
        static Label Help(string text){return new Label {Text=text,AutoSize=true,Tag="secondary"};}
        static FlowLayoutPanel Actions(params Button[] buttons){var flow=new FlowLayoutPanel {Dock=DockStyle.Top,AutoSize=true,WrapContents=true,Margin=Padding.Empty};flow.Controls.AddRange(buttons);return flow;}
        static TableLayoutPanel Section(string title,params Control[] controls)
        {
            var card=new TableLayoutPanel {Tag="card",Dock=DockStyle.Fill,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=1,Padding=new Padding(16),Margin=new Padding(4,4,4,10)};
            card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            card.Controls.Add(new Label {Text=title,AutoSize=true,Font=new Font(UiTypography.Family,11,FontStyle.Bold),Margin=new Padding(0,0,0,12)});
            foreach(var control in controls){control.Dock=DockStyle.Top;control.Margin=new Padding(0,0,0,10);card.Controls.Add(control);}
            for(int i=0;i<card.Controls.Count;i++)card.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            card.SizeChanged+=delegate{foreach(Control control in card.Controls){var label=control as Label;if(label!=null)label.MaximumSize=new Size(Math.Max(100,card.ClientSize.Width-card.Padding.Horizontal),0);}};
            return card;
        }
        static Button Make(string text,Action action){var button=new DarkButton {Text=text,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,MinimumSize=new Size(0,34),Font=new Font(UiTypography.Family,10),Padding=new Padding(12,6,12,6),Margin=new Padding(0,0,8,8)};button.Click+=delegate{action();};return button;}
        void LoadDefaults(){domain.Text=preferences.DefaultDomain;loadedDefault=preferences.DefaultDomain;}
        internal void DefaultsChanged(){if(loadedDefault!=preferences.DefaultDomain)LoadDefaults();}
        void ShowMembership(DomainState current){state=current;membership.Text="Computer: "+current.Name+"\n"+(current.PartOfDomain?"Domain: ":"Workgroup: ")+current.Domain;if(String.IsNullOrWhiteSpace(domain.Text)&&current.PartOfDomain)domain.Text=current.Domain;}
        // Read once (a read-only query), so the page is filled in without clicking Refresh: when the app opens if
        // Settings > Start-up allows it, otherwise the first time this page is opened.
        bool readStarted;
        internal void ReadOnce()
        {
            if(readStarted)return;readStarted=true;
            // The page may not have a window yet (it is hidden until opened), so results come back through the UI thread's context.
            // Only a WinForms context posts back to this window's thread. After a dialog closes outside the main message
            // loop, Current can be the plain default context, whose Post runs on a background thread: the update then raced
            // with the window closing. A WinForms context made here always posts back to this thread.
            var ui=System.Threading.SynchronizationContext.Current as WindowsFormsSynchronizationContext??new WindowsFormsSynchronizationContext();
            System.Threading.Tasks.Task.Run(delegate{
                DomainState current=null;string error=null;try{current=DomainMembership.Inspect();}catch(Exception ex){error=ex.Message;}
                ui.Post(delegate{if(IsDisposed||state!=null||restartPending)return;if(current!=null)ShowMembership(current);else membership.Text="This PC's name and domain could not be read ("+error+"). Click Refresh membership to try again.";},null);
            });
        }
        void RefreshMembership(){if(restartPending){MessageBox.Show(this,"Restart this PC before another name or domain change.");return;}run(delegate{var current=DomainMembership.Inspect();BeginInvoke((Action)delegate{ShowMembership(current);});log("Inspected local name and domain/workgroup membership. Domain trust has not been verified.");});}
        void Begin(string operation)
        {
            if(restartPending){MessageBox.Show(this,"Restart this PC before another name or domain change.");return;}
            if(state==null){MessageBox.Show(this,"Refresh membership first, then review the operation.");return;}
            if(state.Role>=4){MessageBox.Show(this,"This tool does not change domain controllers. Use the dedicated Active Directory administration tools.");return;}
            var request=new DomainRequest {Operation=operation,Domain=domain.Text.Trim(),NewName=operation=="leave"?"":computer.Text.Trim(),Workgroup=preferences.DefaultWorkgroup,ExpectedComputer=state.Name,ExpectedDomain=state.Domain,ExpectedPartOfDomain=state.PartOfDomain};
            bool needsCredentials=operation!="rename"||state.PartOfDomain;
            try{
                if(operation=="join"&&!DomainDefaults.ValidDomain(request.Domain))throw new IOException("Enter the domain name or set it in Settings.");
                if((operation=="rename"||request.NewName!="")&&!DomainDefaults.ValidComputerName(request.NewName))throw new IOException("Use a computer name of 1–15 letters, digits or hyphens; it cannot be all digits.");
                if(operation=="join"&&state.PartOfDomain)throw new IOException("This PC is already domain joined. Use Rename computer, or explicitly leave its existing domain first.");
                if(operation=="leave"&&!state.PartOfDomain)throw new IOException("This PC is already in a workgroup.");
                if(needsCredentials){if(!DomainCredentialPrompt.Show(FindForm(),request))return;}
                else if(MessageBox.Show(this,DomainMembership.Review(request),"Confirm computer rename",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning)!=DialogResult.OK)return;
                run(delegate{try{var result=DomainMembership.Execute(request,log);BeginInvoke((Action)delegate{restartPending=result.RestartRequired;membership.Text=result.Message;state=null;computer.Clear();});}catch(DomainChangeException ex){if(ex.RestartRequired)BeginInvoke((Action)delegate{restartPending=true;membership.Text=ex.Message;state=null;});throw;}});
            }catch(Exception ex){MessageBox.Show(this,ex.Message,"Domain tools");request.Password=null;request.Username=null;}
        }
    }

    internal static class GroupPolicyUpdate
    {
        internal static ProcessStartInfo Command()
        {
            return new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"gpupdate.exe"),"/force /wait:-1") {UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
        }
        internal static void Run(Action<string> log)
        {
            log("Running gpupdate /force for computer policy and the current app account's user policy. Waiting for Windows to finish; any restart/sign-out must be done manually.");
            using(var process=new Process {StartInfo=Command()})
            {
                var tail=new StringBuilder();var gate=new object();
                DataReceivedEventHandler received=delegate(object sender,DataReceivedEventArgs e){if(e.Data==null)return;lock(gate){tail.AppendLine(e.Data);if(tail.Length>8192)tail.Remove(0,tail.Length-8192);}log(e.Data);};
                process.OutputDataReceived+=received;process.ErrorDataReceived+=received;
                process.Start();process.StandardInput.Close();process.BeginOutputReadLine();process.BeginErrorReadLine();process.WaitForExit();
                if(process.ExitCode!=0)throw new IOException("Group Policy update failed (exit code "+process.ExitCode+").\n"+tail.ToString().Trim());
            }
            log("Group Policy update command completed. Review Windows output for policies requiring a manual restart or sign-out.");
        }
    }
    internal static class DomainCredentialPrompt
    {
        internal static bool Show(Form owner,DomainRequest request,Action<Form> preview=null)
        {
            int dpi=owner.DeviceDpi;Func<int,int> d=value=>value*dpi/96;
            using(var form=new Form {Text="Review "+request.Operation+" — credentials for this operation",AutoScaleMode=AutoScaleMode.None,Font=new Font(UiTypography.Family,10),StartPosition=FormStartPosition.CenterParent,MinimizeBox=false,MaximizeBox=false,BackColor=DarkTheme.Background,ForeColor=DarkTheme.Text}){
                var layout=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(d(20)),ColumnCount=1,RowCount=8};
                foreach(int height in new[]{180,24,34,24,34,62,32,44})layout.RowStyles.Add(new RowStyle(SizeType.Absolute,d(height)));
                layout.Controls.Add(new Label {Text=DomainMembership.Review(request),Dock=DockStyle.Fill},0,0);
                layout.Controls.Add(new Label {Text="Username · DOMAIN\\account or account@example.org",Dock=DockStyle.Fill},0,1);
                var username=new TextBox {Name="DomainUsername",Dock=DockStyle.Fill,MaxLength=512};layout.Controls.Add(username,0,2);
                layout.Controls.Add(new Label {Text="Password · required for this operation only",Dock=DockStyle.Fill},0,3);
                var password=new TextBox {Name="DomainPassword",Dock=DockStyle.Fill,UseSystemPasswordChar=true,MaxLength=4096};layout.Controls.Add(password,0,4);
                var localAdmin=new DarkCheckBox {Name="VerifiedLocalAdmin",Text="I verified a working local administrator sign-in for after leaving.",Dock=DockStyle.Fill,Visible=request.Operation=="leave"};layout.Controls.Add(localAdmin,0,5);
                layout.Controls.Add(new Label {Text="Credentials are cleared when this operation finishes.",Dock=DockStyle.Fill,Tag="secondary"},0,6);
                var actions=new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft,WrapContents=false};
                var apply=new DarkButton {Text=request.Operation=="leave"?"Leave domain":request.Operation=="join"?"Join domain":"Rename computer",Size=new Size(d(150),d(34)),Tag="primary",Enabled=false};var cancel=new DarkButton {Text="Cancel",DialogResult=DialogResult.Cancel,Size=new Size(d(90),d(34))};actions.Controls.Add(apply);actions.Controls.Add(cancel);layout.Controls.Add(actions,0,7);form.Controls.Add(layout);
                Action validate=delegate{apply.Enabled=!String.IsNullOrWhiteSpace(username.Text)&&password.Text.Length>0&&(request.Operation!="leave"||localAdmin.Checked);};username.TextChanged+=delegate{validate();};password.TextChanged+=delegate{validate();};localAdmin.CheckedChanged+=delegate{validate();};
                apply.Click+=delegate{request.Username=username.Text.Trim();request.Password=password.Text;form.DialogResult=DialogResult.OK;};form.CancelButton=cancel;form.AcceptButton=apply;
                DarkTheme.Apply(layout);foreach(var input in new[]{username,password}){input.BorderStyle=BorderStyle.FixedSingle;input.BackColor=Color.FromArgb(42,48,58);input.ForeColor=Color.White;}
                UiTypography.SizeDialog(form,650,610,650,610);try{if(preview!=null){preview(form);return form.DialogResult==DialogResult.OK;}return form.ShowDialog(owner)==DialogResult.OK;}finally{username.Clear();password.Clear();}
            }
        }
    }
}
