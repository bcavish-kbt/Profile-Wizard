using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using ProfileWizard;

// Opens the real main window off-screen, makes the Backup destination card scroll, scrolls it with the mouse wheel,
// then compares what Windows actually shows (the window's own surface) with a clean repaint. Any difference is ghosting.
static class ScrollRedrawTests
{
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dest, int x, int y, int w, int h, IntPtr src, int sx, int sy, int rop);
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
    static Bitmap Surface(Control c)
    {
        var bmp = new Bitmap(c.Width, c.Height);
        using (var g = Graphics.FromImage(bmp)) { IntPtr dest = g.GetHdc(), src = GetDC(c.Handle); BitBlt(dest, 0, 0, c.Width, c.Height, src, 0, 0, 0x00CC0020); ReleaseDC(c.Handle, src); g.ReleaseHdc(dest); }
        return bmp;
    }
    static int Diff(Bitmap a, Bitmap b)
    {
        int n = 0; for (int y = 0; y < a.Height; y += 1) for (int x = 0; x < a.Width; x += 1) { var p = a.GetPixel(x, y); var q = b.GetPixel(x, y); if (Math.Abs(p.R - q.R) + Math.Abs(p.G - q.G) + Math.Abs(p.B - q.B) > 60) n++; }
        return n;
    }
    static void Pump(int ms) { var end = DateTime.Now.AddMilliseconds(ms); while (DateTime.Now < end) { Application.DoEvents(); System.Threading.Thread.Sleep(10); } }
    static System.Collections.Generic.IEnumerable<Control> All(Control c) { yield return c; foreach (Control x in c.Controls) foreach (var y in All(x)) yield return y; }
    [STAThread]
    static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        string outDir = args.Length > 0 ? args[0] : AppDomain.CurrentDomain.BaseDirectory;
        using (var form = new MainForm())
        {
            form.StartPosition = FormStartPosition.Manual; form.ShowInTaskbar = false;
            form.Show(); form.Location = new Point(-4000, 50); form.Size = new Size(form.MinimumSize.Width, form.MinimumSize.Height); Pump(1500);
            var card = form.Controls.Find("BackupDestination", true).Single();
            var target = form.Controls.Find("BackupOptions", true).Single();
            var scroll = (ScrollableControl)card;
            Console.WriteLine("card " + card.Size + " display " + scroll.DisplayRectangle + " vscroll " + scroll.VerticalScroll.Visible);
            if (!scroll.VerticalScroll.Visible) { Console.WriteLine("card does not scroll at this size"); return 2; }
            int worst = 0; var paints = new System.Collections.Generic.List<double>();
            Func<ScrollableControl, Bitmap> clean = delegate(ScrollableControl area)
            {
                var clock = System.Diagnostics.Stopwatch.StartNew(); area.Invalidate(true); area.Update(); paints.Add(clock.Elapsed.TotalMilliseconds);
                return Surface(area);
            };
            // A continuous touchpad stream: steps of `delta`, 8 ms apart. At each checked step, what Windows shows right after
            // the step must be a complete frame (the previous one or the correct new one, never a mix or a gap), and one
            // 8 ms gap later it must be the correct new frame.
            Func<ScrollableControl, Control, string, int, int> stream = delegate(ScrollableControl area, Control hit, string label, int delta)
            {
                int bad = 0;
                for (int k = 0; k < 18; k++)
                {
                    bool check = k % 3 == 2;
                    Bitmap before = check ? Surface(area) : null;
                    SendMessage(hit.Handle, 0x020A, (IntPtr)(delta << 16), IntPtr.Zero);
                    Bitmap during = check ? Surface(area) : null;
                    Pump(8);
                    if (!check) continue;
                    using (before) using (during) using (var afterGap = Surface(area)) using (var fresh = clean(area))
                    {
                        int mixed = Math.Min(Diff(during, before), Diff(during, fresh)), stale = Diff(afterGap, fresh);
                        if (mixed > 0 || stale > 0)
                        {
                            bad = Math.Max(bad, Math.Max(mixed, stale));
                            during.Save(System.IO.Path.Combine(outDir, "scroll-" + label + "-during.png")); afterGap.Save(System.IO.Path.Combine(outDir, "scroll-" + label + "-after.png")); fresh.Save(System.IO.Path.Combine(outDir, "scroll-" + label + "-clean.png"));
                        }
                        Console.WriteLine(label + " stream " + delta + " at " + area.AutoScrollPosition + ": during step " + mixed + ", one frame later " + stale + " pixels wrong");
                    }
                }
                return bad;
            };
            // A burst with no gaps at all, then one frame.
            Func<ScrollableControl, Control, string, int, int> burst = delegate(ScrollableControl area, Control hit, string label, int delta)
            {
                using (var before = Surface(area))
                {
                    for (int k = 0; k < 6; k++) SendMessage(hit.Handle, 0x020A, (IntPtr)(delta << 16), IntPtr.Zero);
                    using (var during = Surface(area))
                    {
                        Pump(16);
                        using (var afterGap = Surface(area)) using (var fresh = clean(area))
                        {
                            int mixed = Math.Min(Diff(during, before), Diff(during, fresh)), stale = Diff(afterGap, fresh);
                            Console.WriteLine(label + " burst " + delta + " at " + area.AutoScrollPosition + ": during " + mixed + ", one frame later " + stale + " pixels wrong");
                            return Math.Max(mixed, stale);
                        }
                    }
                }
            };
            // Steps that pile up while a frame is drawn are merged: 8 waiting steps move the full distance with one redraw.
            Func<ScrollableControl, Control, string, int, int> queued = delegate(ScrollableControl area, Control hit, string label, int delta)
            {
                int start = -area.AutoScrollPosition.Y;
                var clock = System.Diagnostics.Stopwatch.StartNew();
                for (int k = 0; k < 8; k++) PostMessage(hit.Handle, 0x020A, (IntPtr)(delta << 16), IntPtr.Zero);
                Pump(30); double ms = clock.Elapsed.TotalMilliseconds - 30;
                int moved = -area.AutoScrollPosition.Y - start, room = area.DisplayRectangle.Height - area.ClientSize.Height;
                bool full = Math.Abs(moved) == Math.Min(Math.Abs(8 * delta), delta < 0 ? room - start : start);
                using (var shown = Surface(area)) using (var fresh = clean(area))
                {
                    int wrong = Diff(shown, fresh);
                    Console.WriteLine(label + " 8 waiting steps of " + delta + ": moved " + moved + " px" + (full ? "" : " (expected the full distance)") + ", " + wrong + " pixels wrong");
                    return full ? wrong : Math.Max(wrong, 1);
                }
            };
            var lastOption = target.Controls[target.Controls.Count - 1];
            worst = Math.Max(worst, queued(scroll, lastOption, "card", -30)); worst = Math.Max(worst, queued(scroll, lastOption, "card", 30));
            worst = Math.Max(worst, stream(scroll, lastOption, "card", -30)); worst = Math.Max(worst, stream(scroll, lastOption, "card", 30));
            worst = Math.Max(worst, burst(scroll, card, "card", -40)); worst = Math.Max(worst, burst(scroll, card, "card", 40));
            // The Tools page: a plain scrolling panel full of cards.
            ((PageSwitcher)form.Controls.OfType<Control>().SelectMany(All).OfType<PageSwitcher>().First()).SelectedIndex = MainForm.ToolsTab; Pump(800);
            var tools = (ScrollableControl)form.Controls.Find("ToolsPage", true).Single();
            Console.WriteLine("tools " + tools.Size + " vscroll " + tools.VerticalScroll.Visible);
            worst = Math.Max(worst, stream(tools, tools, "tools", -30)); worst = Math.Max(worst, stream(tools, tools, "tools", 30));
            worst = Math.Max(worst, burst(tools, tools, "tools", -40));
            worst = Math.Max(worst, queued(tools, tools, "tools", 30)); worst = Math.Max(worst, queued(tools, tools, "tools", -30));
            double average = paints.Average(), slowest = paints.Max();
            Console.WriteLine("repaint of the scrolling area: average " + average.ToString("0.0") + " ms, slowest " + slowest.ToString("0.0") + " ms over " + paints.Count + " repaints");
            bool smooth = average <= 12 && slowest <= 33;
            Console.WriteLine(worst == 0 ? "PASS during and after continuous touchpad scrolling every frame is complete (no smear, no gaps) on the Backup card and the Tools page" : "FAIL scrolling shows wrong pixels: " + worst);
            Console.WriteLine(smooth ? "PASS a full repaint of the scrolling area fits in a frame (average " + average.ToString("0.0") + " ms)" : "FAIL scrolling repaint is heavy: average " + average.ToString("0.0") + " ms, slowest " + slowest.ToString("0.0") + " ms");
            if (!smooth) worst = Math.Max(worst, 1);
            form.Hide();
            return worst > 0 ? 1 : 0;
        }
    }
}
