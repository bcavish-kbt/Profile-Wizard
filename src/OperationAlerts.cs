using System;
using System.Drawing;
using System.Globalization;
using System.Media;
using System.Runtime.InteropServices;
using System.Windows.Forms;
namespace ProfileWizard
{
    internal static class OperationAlerts
    {
        [StructLayout(LayoutKind.Sequential)]struct FlashInfo {internal uint Size;internal IntPtr Window;internal uint Flags,Count,Timeout;}
        [DllImport("user32.dll")]static extern bool FlashWindowEx(ref FlashInfo info);
        internal static string Timestamp(DateTimeOffset value){return value.ToString("yyyy-MM-dd h:mm:ss tt zzz",CultureInfo.InvariantCulture);}
        internal static string Status(DateTimeOffset value){return "Failed at "+value.ToString("h:mm:ss tt",CultureInfo.InvariantCulture)+" — see Output or export report.";}
        internal static string FailureText(string message,DateTimeOffset value){return "Operation stopped at "+Timestamp(value)+Environment.NewLine+Environment.NewLine+message+Environment.NewLine+Environment.NewLine+"This operation did not complete. Review Output or export the report before retrying.";}
        internal static string RetryText(string message,DateTimeOffset value,string retryNote)
        {
            return "Operation stopped at "+Timestamp(value)+Environment.NewLine+Environment.NewLine+message+Environment.NewLine+Environment.NewLine+
                "Fix the cause first (for example, free up space or reconnect the drive), then click Retry to run it again with the same choices."+
                (String.IsNullOrEmpty(retryNote)?"":" "+retryNote)+Environment.NewLine+"Cancel leaves things as they are; Output and the report have the details.";
        }
        // Flashes the taskbar button until the window is brought forward, plays the error sound and shows the failure.
        // With canRetry the dialog has Retry and Cancel; returns true when the user chose Retry.
        internal static bool Failure(Form owner,string message,DateTimeOffset value,Action<Form,string> show=null,Action<Form> flash=null,Action sound=null,bool canRetry=false,string retryNote=null,Func<Form,string,bool> ask=null)
        {
            if(owner==null)throw new ArgumentNullException("owner");
            if(flash!=null)flash(owner);else try{var info=new FlashInfo {Size=(uint)Marshal.SizeOf(typeof(FlashInfo)),Window=owner.Handle,Flags=15,Count=5};FlashWindowEx(ref info);}catch(SystemException){}
            if(sound!=null)sound();else try{SystemSounds.Hand.Play();}catch(SystemException){}
            if(canRetry)
            {
                string retryText=RetryText(message,value,retryNote);
                if(ask!=null)return ask(owner,retryText);
                return MessageBox.Show(owner,retryText,"Profile Wizard — operation failed",MessageBoxButtons.RetryCancel,MessageBoxIcon.Error,MessageBoxDefaultButton.Button2)==DialogResult.Retry;
            }
            string text=FailureText(message,value);
            if(show!=null)show(owner,text);else MessageBox.Show(owner,text,"Profile Wizard — operation failed",MessageBoxButtons.OK,MessageBoxIcon.Error);
            return false;
        }
    }
}
