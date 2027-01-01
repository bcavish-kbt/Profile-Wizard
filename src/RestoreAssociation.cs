using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Win32;
using System.Drawing;
using System.Windows.Forms;
namespace ProfileWizard
{
    internal sealed class AssociationEvidence
    {
        internal string Account,ExpectedSid,ResolvedSid,ExpectedPath,RegisteredPath,WindowsPath;
        internal bool FolderExists,HiveExists,BackupKey,Special;internal string State;
        internal readonly List<string> Problems=new List<string>();
    }
    internal sealed class AssociationResult
    {
        internal bool Passed;internal string Text;
    }
    internal static class RestoreAssociation
    {
        internal static List<Profile> ChooseProfiles(Form owner,List<Profile> profiles,Action<Form> preview=null)
        {
            using(var dialog=new Form {Text="Check existing account/profile links",Font=new Font(UiTypography.Family,10),StartPosition=FormStartPosition.CenterParent,AutoScaleMode=AutoScaleMode.Dpi}){
                var note=new Label {Text="Select profiles to check. This reads the current account/SID/folder association; it does not restore data or validate a password.",Dock=DockStyle.Top,Height=70,Padding=new Padding(12)};var list=new CheckedListBox {Name="AssociationProfiles",Dock=DockStyle.Fill,CheckOnClick=true,HorizontalScrollbar=true,IntegralHeight=false};foreach(var profile in profiles)list.Items.Add(profile,false);var footer=new FlowLayoutPanel {Dock=DockStyle.Bottom,Height=48,FlowDirection=FlowDirection.RightToLeft};var run=new DarkButton {Text="Run checks",Width=130,Height=32,Enabled=false,DialogResult=DialogResult.OK};var cancel=new DarkButton {Text="Cancel",Width=100,Height=32,DialogResult=DialogResult.Cancel};footer.Controls.Add(run);footer.Controls.Add(cancel);list.ItemCheck+=delegate{dialog.BeginInvoke((Action)delegate{run.Enabled=list.CheckedItems.Count>0;});};dialog.Controls.Add(list);dialog.Controls.Add(note);dialog.Controls.Add(footer);DarkTheme.Apply(dialog);UiTypography.SizeDialog(dialog,800,500,600,400);dialog.CancelButton=cancel;if(preview!=null){preview(dialog);return null;}return dialog.ShowDialog(owner)==DialogResult.OK?list.CheckedItems.Cast<Profile>().ToList():null;
            }
        }
        static bool SamePath(string a,string b){try{return !String.IsNullOrWhiteSpace(a)&&!String.IsNullOrWhiteSpace(b)&&String.Equals(Path.GetFullPath(a).TrimEnd('\\'),Path.GetFullPath(b).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase);}catch{return false;}}
        internal static AssociationResult Evaluate(AssociationEvidence e)
        {
            var problems=new List<string>(e.Problems);
            if(String.IsNullOrWhiteSpace(e.ExpectedSid)||e.ResolvedSid!=e.ExpectedSid)problems.Add("Account resolution does not match the destination SID selected for restore.");
            if(!SamePath(e.ExpectedPath,e.RegisteredPath))problems.Add("ProfileList registration does not point to the restored folder.");
            if(!SamePath(e.ExpectedPath,e.WindowsPath))problems.Add(String.IsNullOrWhiteSpace(e.WindowsPath)?"Windows profile inventory is missing or unreadable.":"Windows profile inventory does not point to the expected folder.");
            if(e.Special)problems.Add("Windows reports a system profile for this destination.");
            if(!e.FolderExists)problems.Add("The registered profile folder is missing or inaccessible.");
            if(!e.HiveExists)problems.Add("NTUSER.DAT is missing or inaccessible; profile loading is not established.");
            if(e.BackupKey)problems.Add("A .bak ProfileList entry exists for this SID; investigate before sign-in.");
            var text=new StringBuilder();text.AppendLine(e.Account);text.AppendLine("Destination SID: "+e.ExpectedSid);text.AppendLine("Account resolves to: "+(e.ResolvedSid??"unavailable"));text.AppendLine("Expected folder: "+e.ExpectedPath);text.AppendLine("Registered folder: "+(e.RegisteredPath??"unavailable"));text.AppendLine("Windows inventory folder: "+(e.WindowsPath??"unavailable"));text.AppendLine("ProfileList State: "+(e.State??"not recorded"));text.AppendLine("Folder present: "+e.FolderExists+"; NTUSER.DAT present: "+e.HiveExists);
            text.AppendLine(problems.Count==0?"CHECK PASSED — account/SID/folder registration agrees.":"ATTENTION REQUIRED — "+String.Join(" ",problems));
            text.AppendLine("User sign-in: PENDING. This read-only check does not authenticate the user, load the registry hive, evaluate effective permissions, or prove that Windows will load the profile. No registration was repaired.");
            return new AssociationResult {Passed=problems.Count==0,Text=text.ToString()};
        }
        internal static AssociationResult Check(string account,string sid,string expectedPath)
        {
            var e=new AssociationEvidence {Account=account,ExpectedSid=sid,ExpectedPath=expectedPath};
            try{e.ResolvedSid=RestoreAccounts.Resolve(account);}catch(Exception ex){e.Problems.Add("Account lookup failed: "+ex.Message);}
            try{using(var machine=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,Environment.Is64BitOperatingSystem?RegistryView.Registry64:RegistryView.Registry32))using(var list=machine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList")){
                if(list==null)e.Problems.Add("ProfileList could not be read.");else{using(var key=list.OpenSubKey(sid)){if(key!=null){var path=key.GetValue("ProfileImagePath") as string;e.RegisteredPath=path==null?null:Environment.ExpandEnvironmentVariables(path);var state=key.GetValue("State");e.State=state==null?null:"0x"+Convert.ToUInt32(state).ToString("X8");}}using(var backup=list.OpenSubKey(sid+".bak"))e.BackupKey=backup!=null;}
            }}catch(Exception ex){e.Problems.Add("Profile registry lookup failed: "+ex.Message);}
            try{var profile=Migration.Profiles().FirstOrDefault(p=>p.Sid==sid);if(profile!=null){e.WindowsPath=profile.Path;e.Special=profile.Special;}}catch(Exception ex){e.Problems.Add("Windows profile inventory failed: "+ex.Message);}
            try{if(!String.IsNullOrWhiteSpace(e.RegisteredPath)){Migration.EnsureNoLinks(e.RegisteredPath,e.RegisteredPath);e.FolderExists=Directory.Exists(Migration.Fs(e.RegisteredPath));e.HiveExists=File.Exists(Migration.Fs(Path.Combine(e.RegisteredPath,"NTUSER.DAT")));}}catch(Exception ex){e.Problems.Add("Profile folder check failed: "+ex.Message);}
            return Evaluate(e);
        }
    }
}
