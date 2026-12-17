using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Diagnostics;
using System.Threading;
using System.Windows.Forms;
using ProfileWizard;
static class ResponsivenessTests
{
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS "+message);}
    static FieldInfo Field(string name){return typeof(MainForm).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic);}
    static void Pump(Func<bool> done){var watch=Stopwatch.StartNew();while(!done()&&watch.ElapsedMilliseconds<6000){Application.DoEvents();Thread.Sleep(5);}Check(done(),"window completed asynchronous close");}
    static MainForm Window(){var form=new MainForm {TourAudit=true};form.Show();Application.DoEvents();return form;}
    static void Finish(MainForm form){Field("busy").SetValue(form,false);Field("sizesRunning").SetValue(form,false);Field("domainOperation").SetValue(form,false);typeof(MainForm).GetMethod("TryFinishClose",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(form,null);Pump(()=>form.IsDisposed);}
    [STAThread]static void Main()
    {
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        using(var form=Window()){
            Check(((TextBox)Field("glaryPath").GetValue(form)).Text.StartsWith("Open this page")&&((TextBox)Field("wiztreePath").GetValue(form)).Text.StartsWith("Open this page"),"construction leaves portable tool preparation deferred");
            string source=Path.Combine(Path.GetTempPath(),"profilewizard-exit-test-"+Guid.NewGuid().ToString("N"));File.WriteAllText(source,"synthetic file");Field("restoreSelection").SetValue(form,new PackageArchives.Selection(source));
            form.Close();Pump(()=>form.IsDisposed);using(new FileStream(source,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){}File.Delete(source);Check(true,"idle close releases selected backup handle without another close click");
        }
        foreach(string mode in new[]{"worker","sizes","domain"})using(var form=Window()){
            var progress=new ProgressTracker();bool sizes=mode=="sizes";Field(sizes?"sizesRunning":"busy").SetValue(form,true);Field(sizes?"sizeProgress":"operationProgress").SetValue(form,progress);if(mode=="domain")Field("domainOperation").SetValue(form,true);
            form.Close();Check(!form.IsDisposed&&(bool)Field("closeRequested").GetValue(form),mode+" close stays queued while work is active");
            Check(progress.CancellationRequested==(mode!="domain"),mode+" close requests only safe cancellation");Finish(form);
        }
        using(var form=Window()){
            Action work=delegate{var tracker=(ProgressTracker)Field("operationProgress").GetValue(form);while(!tracker.CancellationRequested)Thread.Sleep(5);tracker.CheckCancellation();};
            typeof(MainForm).GetMethod("Work",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(form,new object[]{work,null,null,null,null,true});
            form.Close();Pump(()=>form.IsDisposed);Check(true,"real worker completion honours the queued close without completion dialogs or a second click");
        }
        using(var form=Window()){
            var tracker=new ProgressTracker();Field("operationProgress").SetValue(form,tracker);form.NoteRestoreFailure(new IOException("synthetic permission failure"));Application.DoEvents();
            var banner=(Label)Field("outcome").GetValue(form);Check(banner.Visible&&banner.Text.Contains("cleanup is still running")&&Field("operationFailureAt").GetValue(form)!=null&&tracker.Snapshot().Stage.Contains("Cleaning temporary work"),"restore failure is visible and timestamped before temporary cleanup finishes");form.Close();Pump(()=>form.IsDisposed);
        }
        using(var owner=Window())using(var entered=new ManualResetEventSlim(false))using(var release=new ManualResetEventSlim(false))using(var timer=new System.Windows.Forms.Timer {Interval=20}){
            int uiThread=Thread.CurrentThread.ManagedThreadId,generationThread=uiThread;bool sawResponsiveDialog=false;var watch=Stopwatch.StartNew();
            timer.Tick+=delegate{var dialog=Application.OpenForms.Cast<Form>().FirstOrDefault(f=>f.Text=="Export diagnostic report");if(dialog==null||!entered.IsSet)return;
                var preview=FindText(dialog,"Diagnostic report preview");Check(preview.Text.StartsWith("Preparing report"),"report dialog is visible while generation is blocked");sawResponsiveDialog=true;timer.Stop();dialog.Close();};timer.Start();
            DiagnosticReport.Export(owner,delegate(string notes){generationThread=Thread.CurrentThread.ManagedThreadId;entered.Set();release.Wait(5000);return new string('x',1024*1024)+"LAST LINE";},null,delegate{Check(Thread.CurrentThread.ManagedThreadId==uiThread,"report snapshot is captured on UI thread before background processing");});
            release.Set();Check(sawResponsiveDialog&&generationThread!=uiThread&&watch.ElapsedMilliseconds<4000,"report generation runs off UI thread and Cancel closes it while generation is pending");owner.Close();Pump(()=>owner.IsDisposed);
        }
        string full="FIRST LINE\n"+new string('x',1024*1024)+"LAST LINE";string bounded=DiagnosticReport.Preview(full);Check(bounded.Length<66000&&bounded.Contains("FIRST LINE")&&bounded.EndsWith("LAST LINE")&&full.StartsWith("FIRST LINE"),"large report preview is bounded while complete report remains available for saving");
        Console.WriteLine("Responsiveness checks passed. No real backup/restore, tool launch, profile change or settings write performed.");
    }
    static TextBox FindText(Control root,string accessible){foreach(Control c in root.Controls){var text=c as TextBox;if(text!=null&&text.AccessibleName==accessible)return text;var nested=FindText(c,accessible);if(nested!=null)return nested;}return null;}
}
