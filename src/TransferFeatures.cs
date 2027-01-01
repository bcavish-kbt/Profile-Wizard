using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Drawing;
namespace ProfileWizard
{
    public static class TransferFeatures
    {
        public static long Preflight(List<Profile> profiles,string destination,Dictionary<string,List<string>> folders,Action<string> log,ProgressTracker progress,string exclusions=null,bool count=true)
        {
            string root=Path.GetFullPath(destination).TrimEnd('\\')+"\\";
            foreach(var p in profiles) {string source=Path.GetFullPath(p.Path).TrimEnd('\\')+"\\";if(root.StartsWith(source,StringComparison.OrdinalIgnoreCase)||source.StartsWith(root,StringComparison.OrdinalIgnoreCase))throw new IOException("Backup destination must be separate from selected profiles.");}
            if(!new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent()).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator))throw new IOException("Run Profile Wizard as administrator before capture."); Migration.EnsureNoLinks(root,root);Directory.CreateDirectory(root);Probe(root);
            // Archive backups skip this walk: the snapshot scan counts the same files moments later, and CheckSpace runs then
            // (walking a large profile twice cost about 1.5 minutes under endpoint protection).
            if(!count){log("Preflight: destination checked. Files and space are counted from the snapshot.");return 0;}
            if(progress!=null)progress.Stage("Preflight: counting selected files and checking space");long bytes=0,files=0;
            foreach(var p in profiles)foreach(string file in Migration.CaptureFiles(p.Path,folders==null?null:folders[p.Sid],log,progress,exclusions)){if(progress!=null)progress.CheckCancellation();try{bytes=checked(bytes+CloudCapture.BeforeEntry(delegate{return new FileInfo(Migration.Fs(file)).Length;}));files++;}catch(CloudUnavailableException){log(CloudCapture.Exclusion(file));}}
            // Capture, ZIP, and optional encryption coexist before verified publication. Allow three raw copies plus headroom.
            long required=checked(bytes*3+268435456);var drive=new DriveInfo(Path.GetPathRoot(root));
            if(drive.IsReady&&drive.AvailableFreeSpace<required)throw new IOException("Not enough destination space. Conservative working-space requirement: "+Format(required)+"; available: "+Format(drive.AvailableFreeSpace));
            if(drive.IsReady&&drive.DriveFormat=="FAT32"&&bytes>=4000000000L)throw new IOException("FAT32 cannot hold this backup as one archive. Use an NTFS or exFAT drive.");
            log("Preflight: "+files+" files; "+Format(bytes)+" selected. Conservative working-space estimate: "+Format(required)+". Snapshot size can change before capture.");return bytes;
        }
        // A streamed archive never holds more than the selected data (already-compressed files are stored as they are);
        // an encrypted backup briefly holds the plain archive and the encrypted copy together.
        internal static void CheckSpace(string destination,long bytes,bool encrypted,Action<string> log)
        {
            long required=checked(bytes*(encrypted?2:1)+536870912);var drive=new DriveInfo(Path.GetPathRoot(Path.GetFullPath(destination)));
            if(drive.IsReady&&drive.AvailableFreeSpace<required)throw new IOException("Not enough destination space. Needed: "+Format(required)+" ("+Format(bytes)+" selected"+(encrypted?", twice while encrypting":"")+", plus 512 MiB); available: "+Format(drive.AvailableFreeSpace)+".");
            if(drive.IsReady&&drive.DriveFormat=="FAT32"&&bytes>=4000000000L)throw new IOException("FAT32 cannot hold this backup as one archive. Use an NTFS or exFAT drive.");
            if(log!=null)log("Space check: "+Format(bytes)+" selected in the snapshot; up to "+Format(required)+" needed; "+(drive.IsReady?Format(drive.AvailableFreeSpace):"unknown")+" available.");
        }
        public static string Format(long n){return (n/1048576.0).ToString("N1")+" MiB";}
        public static void Probe(string path){Directory.CreateDirectory(path);string test=Path.Combine(path,".pw-probe-"+Guid.NewGuid().ToString("N"));using(var s=new FileStream(test,FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.DeleteOnClose)){s.WriteByte(1);s.Flush(true);}}
        public static void Deliver(string source,string share,Action<string> log,ProgressTracker progress)
        {
            if(!share.StartsWith("\\\\"))throw new IOException("Use a receiving UNC share, such as \\\\NEW-PC\\Migration."); ResumeFile(source,share,log,progress);
        }
        internal static void ResumeFile(string source,string share,Action<string> log,ProgressTracker progress)
        {
            Probe(share);
            string name=Path.GetFileName(source),target=Migration.Inside(share,name),partial=target+".pw-partial";Migration.EnsureNoLinks(target,target);Migration.EnsureNoLinks(partial,partial);
            using(var input=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                long length=input.Length;if(progress!=null)progress.Stage("Sending / resuming archive",checked(length*3));
                if(File.Exists(target)){if(new FileInfo(target).Length==length&&Migration.Hash(target)==Migration.Hash(source)){log("Already delivered and verified: "+target);return;}throw new IOException("A different backup already uses this filename on the share. Choose a separate destination folder.");}
                using(var output=new FileStream(partial,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)) {
                    if(output.Length>length)throw new IOException("Resume file is larger than the source; use a separate destination folder.");
                    byte[] a=new byte[1048576],b=new byte[1048576];long prefix=output.Length;
                    while(input.Position<prefix){if(progress!=null)progress.CheckCancellation();int n=(int)Math.Min(a.Length,prefix-input.Position);Read(input,a,n);Read(output,b,n);for(int i=0;i<n;i++)if(a[i]!=b[i])throw new IOException("Resume data differs from source; use a separate destination folder.");if(progress!=null)progress.Add(n);}
                    log("Resuming after "+Format(prefix)+" verified existing data.");int read;while((read=input.Read(a,0,a.Length))>0){if(progress!=null)progress.CheckCancellation();output.Write(a,0,read);if(progress!=null)progress.Add(read);}output.Flush(true);
                }
                if(Migration.Hash(partial,progress==null?(Action<long>)null:progress.Add)!=Migration.Hash(source,progress==null?(Action<long>)null:progress.Add))throw new IOException("Network verification failed. Local backup retained.");
            }
            if(progress!=null)progress.CheckCancellation();File.Move(partial,target);log("Network archive COMPLETE: "+target);
        }
        static void Read(Stream s,byte[] b,int n){int at=0;while(at<n){int got=s.Read(b,at,n-at);if(got==0)throw new EndOfStreamException();at+=got;}}
    }
    internal static class PasswordPrompt
    {
        static Panel Field(TextBox input)
        {
            var frame=new Panel {Width=450,Height=32,Padding=new Padding(8,5,8,4),Margin=new Padding(0,4,0,8)};
            input.Dock=DockStyle.Fill;input.Font=new Font(UiTypography.Family,10);input.AccessibleName="Password";frame.Controls.Add(input);
            frame.Paint+=delegate(object sender,PaintEventArgs e){using(var pen=new Pen(input.Focused?DarkTheme.Accent:Color.FromArgb(135,145,160),input.Focused?2:1))e.Graphics.DrawRectangle(pen,0,0,frame.Width-1,frame.Height-1);};
            input.GotFocus+=delegate{frame.Invalidate();};input.LostFocus+=delegate{frame.Invalidate();};return frame;
        }
        public static string Show(Form owner,bool create,Action<Form> preview=null)
        {
            using(var dialog=new Form {Text=create?"Protect backup":"Unlock backup",Size=new Size(520,410),Font=new Font(UiTypography.Family,10),AutoScaleMode=AutoScaleMode.Dpi,StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false}) {
                var panel=new FlowLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(20),FlowDirection=FlowDirection.TopDown,WrapContents=false};
                panel.Controls.Add(new Label {Text=create?"Password (4+ characters). Lost passwords cannot be recovered.":"Enter the backup password.",AutoSize=false,Size=new Size(455,42)});
                var password=new TextBox {Width=450,UseSystemPasswordChar=true};var confirm=new TextBox {Width=450,UseSystemPasswordChar=true};var passwordFrame=Field(password);var confirmFrame=Field(confirm);confirm.AccessibleName="Confirm password";panel.Controls.Add(passwordFrame);
                if(create){panel.Controls.Add(new Label {Text="Confirm password",AutoSize=true});panel.Controls.Add(confirmFrame);}
                panel.Controls.Add(new Label {Text="Temporary working files are not encrypted. Use a BitLocker-protected drive for staging.",Size=new Size(450,45)});
                var ok=new DarkButton {Text=create?"Protect backup":"Unlock",Width=150,Height=30};ok.Click+=delegate{if(create&&(password.Text.Length<4||password.Text!=confirm.Text)){MessageBox.Show(dialog,"Use matching passwords of at least 4 characters.");return;}if(password.Text.Length>0)dialog.DialogResult=DialogResult.OK;};
                var cancel=new DarkButton {Text="Cancel",DialogResult=DialogResult.Cancel,Width=100,Height=30};var footer=new FlowLayoutPanel {Width=450,Height=38};footer.Controls.Add(ok);footer.Controls.Add(cancel);panel.Controls.Add(footer);dialog.Controls.Add(panel);dialog.AcceptButton=ok;dialog.CancelButton=cancel;DarkTheme.Apply(dialog);
                foreach(var input in new[]{password,confirm}){input.BackColor=Color.FromArgb(42,48,58);input.ForeColor=Color.White;input.BorderStyle=BorderStyle.None;input.Parent.BackColor=input.BackColor;}
                dialog.Shown+=delegate{password.Focus();};
                UiTypography.SizeDialog(dialog,560,create?370:290,500,create?340:260);if(preview!=null){preview(dialog);return null;}return dialog.ShowDialog(owner)==DialogResult.OK?password.Text:null;
            }
        }
    }
}
