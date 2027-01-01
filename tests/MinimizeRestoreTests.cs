using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using ProfileWizard;
// Opens the real main window on screen (no .exe.config beside this EXE), minimizes it and restores it.
// Windows shrinks a minimized borderless window's client area to 0x0; before v0.61.16 that switched the heading to
// its compact size and every page was laid out again on restore, which showed as a jumbled window for a moment.
static class MinimizeRestoreTests
{
    static int count;
    static void Check(bool ok, string label) { if (!ok) throw new Exception("FAIL " + label); Console.WriteLine("PASS " + label); count++; }
    [STAThread]
    static int Main()
    {
        string settings = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "minimize-settings");
        string config = Program.PrepareRuntime(settings);
        Check(!File.Exists(AppDomain.CurrentDomain.SetupInformation.ApplicationBase + "MinimizeRestoreTests.exe.config") && config != null && config.StartsWith(settings), "settings come from the runtime configuration, with no .exe.config beside the EXE");
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        var form = new MainForm(); form.TourAudit = true; form.StartPosition = FormStartPosition.Manual;
        var area = Screen.PrimaryScreen.WorkingArea; form.Location = new Point(area.Left + 20, area.Top + 20);
        var pages = (Control)typeof(MainForm).GetField("tabs", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
        var heading = (Control)typeof(MainForm).GetField("pageTitle", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(form);
        Rectangle before = Rectangle.Empty; float headingSize = 0; int layouts = 0, step = 0; long restoreMs = 0; var clock = new Stopwatch();
        pages.Layout += delegate { layouts++; };
        Exception failure = null;
        var timer = new Timer { Interval = 700 };
        timer.Tick += delegate
        {
            try
            {
                step++;
                if (step == 1) { before = pages.Bounds; headingSize = heading.Font.Size; layouts = 0; form.WindowState = FormWindowState.Minimized; }
                else if (step == 2)
                {
                    Check(form.Minimized && form.ClientSize.Height == 0, "Windows shrank the minimized window's client area (the case being tested)");
                    Check(layouts == 0 && pages.Bounds == before && heading.Font.Size == headingSize, "while minimized nothing is laid out and the heading keeps its size");
                    layouts = 0; clock.Restart(); form.WindowState = FormWindowState.Normal; restoreMs = clock.ElapsedMilliseconds;
                }
                else
                {
                    timer.Stop();
                    Check(!form.Minimized && pages.Bounds == before && heading.Font.Size == headingSize && layouts == 0, "restoring shows the same layout without laying the pages out again (" + layouts + " layouts, " + restoreMs + " ms)");
                    form.Close();
                }
            }
            catch (Exception ex) { failure = ex; timer.Stop(); form.Close(); }
        };
        form.Shown += delegate { timer.Start(); };
        Application.Run(form);
        if (failure != null) { Console.WriteLine(failure.Message); return 1; }
        Console.WriteLine(count + " minimize/restore checks passed. Nothing was backed up or restored.");
        return 0;
    }
}
