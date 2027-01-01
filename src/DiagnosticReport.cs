using System;
using System.IO;
using System.Text;
using System.Windows.Forms;
using System.Drawing;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
namespace ProfileWizard
{
    internal static class DiagnosticReport
    {
        // Lines kept in the report's summary section, which survives when the session log tail is cut to its last 8 MiB.
        static readonly string[] SummaryPrefixes={"Phase ","Restore pipeline:","Restore preflight","New profile restore policy","Permission pipeline:","Cleaning owned","Streaming unpack","Contents index cache","Restore archive path:","Worker setting",
            "Application inventory","Desktop app reinstall plan","Desktop app installs","Capture timing","Unpack timing","Writers finished","Small-file writers","Profile-root permissions","Published the verified staged profile","Whole-folder publish","RESTORE ASSOCIATION CHECK:"};
        static readonly string[] SummaryFragments={"DESKTOP APP:","SHORTCUT CHECK:","STORE APPS:","Desktop app reinstall","WARNING: RESTORE ASSOCIATION CHECK:","APP BUNDLE:","PORTABLE APP:","WINDOWS FEATURE:","WI-FI:","PRINTERS:","Machine items","Outlook offline mailbox cache","Wi-Fi profiles","Printer import","APP COPY:","APP INVENTORY:","DRIVER:","NOTE: "};
        // A log line that marks the operation "completed with warnings". Matched in capitals with ":" or " (" after it,
        // which file names can't produce: the per-file backup list once flagged every backup of a profile holding a file
        // such as "warning.svg". Online-only cloud items left in the cloud are notes, not warnings.
        static readonly System.Text.RegularExpressions.Regex WarningMark=new System.Text.RegularExpressions.Regex(@"\bWARNING(:| \()");
        internal static bool IsWarning(string message)
        {
            if(String.IsNullOrEmpty(message)||CloudCapture.IsExclusion(message))return false;
            if(message.StartsWith("Skipped",StringComparison.OrdinalIgnoreCase)||message.StartsWith("Excluded",StringComparison.OrdinalIgnoreCase))return true;
            return WarningMark.IsMatch(message);
        }
        internal static bool SummaryLine(string message)
        {
            if(String.IsNullOrEmpty(message))return false;
            foreach(string prefix in SummaryPrefixes)if(message.StartsWith(prefix,StringComparison.Ordinal))return true;
            foreach(string fragment in SummaryFragments)if(message.IndexOf(fragment,StringComparison.Ordinal)>=0)return true;
            return false;
        }
        internal static string Preview(string report){const int limit=65536,header=8192;return report.Length<=limit?report:report.Substring(0,header)+"\r\n[Middle omitted from preview. The saved report includes the full prepared report; review it before sharing.]\r\n"+report.Substring(report.Length-(limit-header));}
        public static string Build(string notes,string status,string timing,string session,string exception)
        {
            var assembly=typeof(DiagnosticReport).Assembly;
            var text=new StringBuilder();text.AppendLine("PROFILE WIZARD — TESTER DIAGNOSTIC REPORT");
            text.AppendLine("Report ID: "+Guid.NewGuid().ToString("N"));
            text.AppendLine("Report UTC: "+DateTime.UtcNow.ToString("o"));text.AppendLine("App version: "+assembly.GetName().Version);text.AppendLine("Build engine: "+NativeCodec.Selected);text.AppendLine("Configured workers: "+WorkerPolicy.Count+" (supported test range 1–64; sequential codec decode is not a parallel file stage)");
            text.AppendLine("Company: Killer Bee Technology");text.AppendLine("Windows: "+Environment.OSVersion);text.AppendLine("CLR: "+Environment.Version);
            text.AppendLine("64-bit OS/process: "+Environment.Is64BitOperatingSystem+" / "+Environment.Is64BitProcess);
            text.AppendLine("Status at export: "+status);text.AppendLine(timing);
            text.AppendLine("This is a diagnostic snapshot, not a profile backup. It may contain account names, computer names and file paths. Review before sharing.");
            text.AppendLine("\nTESTER NOTES — expected result, actual result, and steps to reproduce");text.AppendLine(notes);
            text.AppendLine("\nEXCEPTION DETAILS");text.AppendLine(String.IsNullOrEmpty(exception)?"No exception recorded in this session.":exception);
            text.AppendLine("\nSESSION OUTPUT");text.AppendLine(session);return text.ToString();
        }
        internal static string Mask(string text)
        {
            var version=Regex.Match(text,@"(?m)^App version: [0-9.]+\r?$");
            var values=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            MatchEvaluator replace=delegate(Match m){string label;if(!values.TryGetValue(m.Value,out label)){label="[identifier-"+(values.Count+1)+"]";values.Add(m.Value,label);}return label;};

            text=Regex.Replace(text,@"(?:[A-Za-z]:\\|\\\\)[^\r\n""<>|:]*",replace,RegexOptions.None,TimeSpan.FromSeconds(2));
            text=Regex.Replace(text,@"\b[A-Za-z0-9_.-]+\\[A-Za-z0-9_.$-]+|\b(?:\d{1,3}\.){3}\d{1,3}\b|\b[\w.+-]+@[\w.-]+\.[A-Za-z]{2,}\b",replace,RegexOptions.None,TimeSpan.FromSeconds(2));
            foreach(string value in new[]{Environment.MachineName,Environment.UserDomainName,Environment.UserName})if(!String.IsNullOrWhiteSpace(value))text=Regex.Replace(text,@"(?<![\w.-])"+Regex.Escape(value)+@"(?![\w.-])",replace,RegexOptions.IgnoreCase,TimeSpan.FromSeconds(2));
            if(version.Success)text=Regex.Replace(text,@"(?m)^App version: [^\r\n]*",version.Value.TrimEnd('\r'));
            return text;
        }
        public static void Export(Form owner,Func<string,string> generate,Action<Form> audit=null,Action capture=null)
        {
            using(var dialog=new Form {Text="Export diagnostic report",Size=new Size(820,700),MinimumSize=new Size(650,560),Font=new Font(UiTypography.Family,10),AutoScaleMode=AutoScaleMode.Dpi,StartPosition=FormStartPosition.CenterParent}){
                var layout=new TableLayoutPanel {Dock=DockStyle.Fill,Padding=new Padding(18),ColumnCount=1,RowCount=6};
                foreach(int height in new[]{42,100,34})layout.RowStyles.Add(new RowStyle(SizeType.Absolute,height));layout.RowStyles.Add(new RowStyle(SizeType.Percent,100));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,52));layout.RowStyles.Add(new RowStyle(SizeType.Absolute,44));
                layout.Controls.Add(new Label {Text="Describe the expected result, actual result, and steps to reproduce. Preview before saving.",Dock=DockStyle.Fill},0,0);
                var notes=new TextBox {Multiline=true,Dock=DockStyle.Fill,ScrollBars=ScrollBars.Vertical,MaxLength=30000,AccessibleName="Tester notes"};layout.Controls.Add(notes,0,1);
                var mask=new DarkCheckBox {Text="Mask common accounts, computer names, addresses and paths",Checked=true,Dock=DockStyle.Fill};layout.Controls.Add(mask,0,2);
                var preview=new TextBox {Multiline=true,ReadOnly=true,Dock=DockStyle.Fill,ScrollBars=ScrollBars.Vertical,WordWrap=true,AccessibleName="Diagnostic report preview"};layout.Controls.Add(preview,0,3);
                layout.Controls.Add(new Label {Text="Masking is best effort. Large previews are shortened; review the saved file before sharing. No profile files or passwords are collected; nothing is uploaded automatically.",Dock=DockStyle.Fill},0,4);
                var buttons=new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft};var save=new DarkButton {Text="Save report…",Width=150,Height=36};var refresh=new DarkButton {Text="Preview",Width=120,Height=36};var cancel=new DarkButton {Text="Cancel",Width=100,Height=36,DialogResult=DialogResult.Cancel};buttons.Controls.Add(save);buttons.Controls.Add(refresh);buttons.Controls.Add(cancel);layout.Controls.Add(buttons,0,5);dialog.Controls.Add(layout);dialog.CancelButton=cancel;
                bool dirty=true,preparing=false;int revision=0;string fullReport=null;
                notes.TextChanged+=delegate{dirty=true;revision++;};mask.CheckedChanged+=delegate{dirty=true;revision++;};
                Action update=delegate{
                    if(preparing)return;if(capture!=null)capture();preparing=true;save.Enabled=false;refresh.Enabled=false;preview.Text="Preparing report… You can keep editing notes or cancel.";
                    string capturedNotes=notes.Text;bool masking=mask.Checked;int capturedRevision=revision;
                    Task.Run(delegate{string report=generate(capturedNotes);return masking?Mask(report):report;}).ContinueWith(task=>{
                        string failure=task.IsFaulted?task.Exception.GetBaseException().Message:null;
                        if(dialog.IsDisposed||dialog.Disposing||!dialog.IsHandleCreated)return;
                        try{dialog.BeginInvoke((Action)delegate{
                            if(dialog.IsDisposed||dialog.Disposing)return;preparing=false;refresh.Enabled=true;
                            if(failure!=null){fullReport=null;preview.Text="Could not prepare report: "+failure;return;}
                            fullReport=task.Result;preview.Text=Preview(fullReport);dirty=revision!=capturedRevision;save.Enabled=true;
                        });}catch(InvalidOperationException){}
                    });
                };
                refresh.Click+=delegate{update();};
                save.Click+=delegate{
                    try{if(preparing)return;if(dirty||fullReport==null){update();return;}
                        using(var file=new SaveFileDialog {Title="Save tester diagnostic report",Filter="Diagnostic text report (*.txt)|*.txt",DefaultExt="txt",AddExtension=true,FileName="ProfileWizard-report-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".txt",InitialDirectory=AppDomain.CurrentDomain.BaseDirectory,OverwritePrompt=true})if(file.ShowDialog(dialog)==DialogResult.OK){File.WriteAllText(file.FileName,fullReport,new UTF8Encoding(false));MessageBox.Show(dialog,"Report saved. Send the file manually when you are ready.");dialog.DialogResult=DialogResult.OK;}
                    }catch(Exception ex){MessageBox.Show(dialog,"Could not save report: "+ex.Message,"Export failed");}
                };
                DarkTheme.Apply(dialog);foreach(var field in new[]{notes,preview}){field.BackColor=Color.FromArgb(42,48,58);field.ForeColor=Color.White;field.BorderStyle=BorderStyle.FixedSingle;}dialog.Shown+=delegate{update();};UiTypography.SizeDialog(dialog,820,700,650,520);if(audit!=null){fullReport=generate(notes.Text);if(mask.Checked)fullReport=Mask(fullReport);preview.Text=Preview(fullReport);dirty=false;audit(dialog);}else dialog.ShowDialog(owner);
            }
        }
    }
}
