using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ProfileWizard
{
    static class DarkTheme
    {
        public static Color Background = Color.FromArgb(14, 15, 12);
        public static Color Surface = Color.FromArgb(24, 25, 21);
        public static Color Input = Color.FromArgb(18, 19, 16);
        public static Color Text = Color.FromArgb(239, 239, 230);
        public static Color Muted = Color.FromArgb(164, 164, 151);
        public static Color Accent = Color.FromArgb(193, 255, 35);
        public static Color Border = Color.FromArgb(54, 55, 47);
        // The colors the app ships with; Settings > Appearance > "Reset to default colors" returns to these.
        public static readonly Color DefaultBackground = Color.FromArgb(14, 15, 12), DefaultAccent = Color.FromArgb(193, 255, 35), DefaultText = Color.FromArgb(239, 239, 230);
        // Keeps `fore` when it can be read on `back` (contrast 3:1 or better); otherwise white or black, whichever shows more.
        // Used for controls that must stay visible whatever colors are chosen (title-bar buttons).
        public static Color Readable(Color fore, Color back)
        {
            if (Contrast(fore, back) >= 3) return fore;
            return Contrast(Color.White, back) >= Contrast(Color.Black, back) ? Color.White : Color.Black;
        }
        public static double Contrast(Color a, Color b)
        {
            double x = Luminance(a), y = Luminance(b);
            return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
        }
        static double Luminance(Color c) { return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B); }
        static double Channel(int value) { double s = value / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        public static void SetPalette(Color background, Color accent)
        {
            Background = background; Accent = accent; Surface = ControlPaint.Light(background, 0.08f); Input = ControlPaint.Dark(background, 0.05f);
            Text = Color.FromArgb(245, 245, 238); Muted = Color.FromArgb(190, 190, 178); Border = ControlPaint.Light(background, 0.2f);
        }
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
        public static void TitleBar(IntPtr window)
        {
            try { int enabled = 1; if (DwmSetWindowAttribute(window, 20, ref enabled, 4) != 0) DwmSetWindowAttribute(window, 19, ref enabled, 4); }
            catch (DllNotFoundException) { } catch (EntryPointNotFoundException) { }
        }
        public static void Apply(Control control)
        {
            if (Object.Equals(control.Tag, "swatch")) return;var form=control as Form;if(form!=null)UiTypography.Configure(form);
            control.BackColor = control is Form || Object.Equals(control.Tag, "canvas") || control is PageSwitcher ? Background : Object.Equals(control.Tag, "input") ? Input : control is RoundedCard || Object.Equals(control.Tag,"card") ? Surface : control.Parent != null ? control.Parent.BackColor : Surface; control.ForeColor = Text;
            var label = control as Label;
            if (label != null && label.Font.Size < 20) label.ForeColor = Object.Equals(label.Tag, "secondary") ? Muted : Text;
            var text = control as TextBox;
            if (text != null) { text.BackColor = Input; text.ForeColor = text.ReadOnly ? Muted : Text; text.BorderStyle = BorderStyle.None; }
            if (text != null && Object.Equals(text.Tag,"outlined-input")) { text.BackColor=Color.FromArgb(42,48,58);text.ForeColor=Text;text.BorderStyle=BorderStyle.FixedSingle; }
            var list = control as ListBox;
            if (list != null) { list.BackColor = Input; list.ForeColor = Text; list.BorderStyle = BorderStyle.None; }
            var combo = control as ComboBox;
            if (combo != null) { combo.BackColor = Input; combo.ForeColor = Text; combo.FlatStyle = FlatStyle.Flat; }
            var button = control as Button;
            if (button != null)
            {
                button.FlatStyle = FlatStyle.Flat; button.UseVisualStyleBackColor = false;
                button.FlatAppearance.BorderColor = Border; button.FlatAppearance.MouseOverBackColor = Color.FromArgb(43, 63, 88);
                button.FlatAppearance.MouseDownBackColor = Color.FromArgb(52, 77, 108); button.BackColor = Surface;
                if ((string)button.Tag == "primary") { button.BackColor = Accent; button.FlatAppearance.BorderColor = Accent; button.ForeColor = Color.FromArgb(15, 18, 8); }
            }
            var check = control as CheckBox;
            if (check != null) { check.FlatStyle = FlatStyle.Flat; check.ForeColor = Text; }
            var grid = control as DataGridView;
            if (grid != null)
            {
                grid.BackgroundColor = Input; grid.BorderStyle = BorderStyle.None; grid.GridColor = Border; grid.EnableHeadersVisualStyles = false;
                grid.ColumnHeadersDefaultCellStyle.BackColor = Surface; grid.ColumnHeadersDefaultCellStyle.ForeColor = Text;
                grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = Surface; grid.ColumnHeadersHeight = Math.Max(38,grid.Font.Height+16);
                grid.DefaultCellStyle.BackColor = Input; grid.DefaultCellStyle.ForeColor = Text;
                grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(39, 78, 124); grid.DefaultCellStyle.SelectionForeColor = Text;
                grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(22, 34, 51); grid.RowTemplate.Height = Math.Max(42,grid.Font.Height+20);grid.RowTemplate.MinimumHeight=grid.RowTemplate.Height;foreach(DataGridViewRow row in grid.Rows)row.MinimumHeight=grid.RowTemplate.Height;
            }
            foreach (Control child in control.Controls) Apply(child);
        }
    }
    sealed class DarkComboBox : ComboBox
    {
        public DarkComboBox() { DrawMode = DrawMode.OwnerDrawFixed; FlatStyle = FlatStyle.Flat; }
        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            using (var brush = new SolidBrush(DarkTheme.Input)) e.Graphics.FillRectangle(brush, e.Bounds);
            string value = e.Index >= 0 && e.Index < Items.Count ? Convert.ToString(Items[e.Index]) : Text;
            TextRenderer.DrawText(e.Graphics, value, Font, e.Bounds, DarkTheme.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            if ((e.State & DrawItemState.Focus) != 0) e.DrawFocusRectangle();
        }
    }
    // Scrolling that is smooth and never shows a half-drawn frame. WinForms scrolls by moving each control in the area one
    // at a time, and Windows could show the screen in between: smeared copies, blank gaps and half-drawn cards while a
    // touchpad scrolled. Each scroll step now runs with drawing frozen, then the finished frame is drawn at once
    // (double-buffered, WS_EX_COMPOSITED), so only complete frames are ever shown. Touchpad steps that are already
    // waiting are added together into that one step, so it never redraws more often than it can keep up with.
    static class ScrollPaint
    {
        [StructLayout(LayoutKind.Sequential)] struct NativeMessage { public IntPtr Window; public int Message; public IntPtr WParam, LParam; public int Time, X, Y; }
        [DllImport("user32.dll")] static extern bool PeekMessage(out NativeMessage message, IntPtr window, int first, int last, int remove);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool RedrawWindow(IntPtr window, IntPtr area, IntPtr region, int flags);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr window, int index, int value);
        internal const int Composited = 0x02000000;
        const int WmSetRedraw = 0x000B, WmMouseWheel = 0x020A, GwlExStyle = -20;
        const int RdwInvalidate = 0x0001, RdwErase = 0x0004, RdwAllChildren = 0x0080, RdwUpdateNow = 0x0100, RdwFrame = 0x0400;
        internal static bool IsScroll(int message) { return message == 0x0114 || message == 0x0115 || message == WmMouseWheel || message == 0x020E; }
        // Before the control scrolls: fold waiting wheel steps into this one, then freeze drawing.
        internal static bool Begin(Control control, ref Message m)
        {
            if (!control.IsHandleCreated || control.IsDisposed || !control.Visible) return false;
            if (m.Msg == WmMouseWheel)
            {
                long raw = m.WParam.ToInt64(); int total = (short)((raw >> 16) & 0xFFFF);
                NativeMessage next;
                while (PeekMessage(out next, IntPtr.Zero, WmMouseWheel, WmMouseWheel, 1)) total += (short)((next.WParam.ToInt64() >> 16) & 0xFFFF);
                total = Math.Max(-32000, Math.Min(32000, total));
                m.WParam = new IntPtr((total << 16) | (int)(raw & 0xFFFF));
            }
            SendMessage(control.Handle, WmSetRedraw, IntPtr.Zero, IntPtr.Zero);
            return true;
        }
        // After it scrolled: unfreeze and draw the finished frame now.
        internal static void End(Control control)
        {
            if (!control.IsHandleCreated || control.IsDisposed) return;
            SendMessage(control.Handle, WmSetRedraw, (IntPtr)1, IntPtr.Zero);
            RedrawWindow(control.Handle, IntPtr.Zero, IntPtr.Zero, RdwInvalidate | RdwErase | RdwAllChildren | RdwUpdateNow | RdwFrame);
        }
        // Double-buffer an existing window (plain panels); a RoundedCard sets the style as it is created.
        internal static void Composite(Control control)
        {
            if (!control.IsHandleCreated) return;
            int style = GetWindowLong(control.Handle, GwlExStyle);
            if ((style & Composited) == 0) SetWindowLong(control.Handle, GwlExStyle, style | Composited);
        }
    }
    // The same for every plain scrolling panel under a window (rounded cards do it themselves).
    sealed class ScrollRedraw : NativeWindow
    {
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, ScrollRedraw> attached = new System.Runtime.CompilerServices.ConditionalWeakTable<Control, ScrollRedraw>();
        readonly Control owner;
        ScrollRedraw(Control control)
        {
            owner = control;
            control.HandleCreated += delegate { if (Handle == IntPtr.Zero) { AssignHandle(control.Handle); ScrollPaint.Composite(control); } };
            control.HandleDestroyed += delegate { ReleaseHandle(); };
            if (control.IsHandleCreated) { AssignHandle(control.Handle); ScrollPaint.Composite(control); }
        }
        protected override void WndProc(ref Message m)
        {
            if (!ScrollPaint.IsScroll(m.Msg) || !ScrollPaint.Begin(owner, ref m)) { base.WndProc(ref m); return; }
            try { base.WndProc(ref m); } finally { ScrollPaint.End(owner); }
        }
        internal static void AttachAll(Control root)
        {
            foreach (Control child in root.Controls)
            {
                var scroll = child as ScrollableControl; ScrollRedraw existing;
                if (scroll != null && scroll.AutoScroll && !(scroll is RoundedCard) && !attached.TryGetValue(scroll, out existing)) attached.Add(scroll, new ScrollRedraw(scroll));
                AttachAll(child);
            }
        }
    }
    sealed class RoundedCard : Panel
    {
        public int Radius = 12;
        public RoundedCard() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }
        // A scrolling card scrolls frozen and shows only finished frames (see ScrollPaint).
        protected override CreateParams CreateParams { get { var parameters = base.CreateParams; if (AutoScroll) parameters.ExStyle |= ScrollPaint.Composited; return parameters; } }
        protected override void WndProc(ref Message m)
        {
            if (!AutoScroll || !ScrollPaint.IsScroll(m.Msg) || !ScrollPaint.Begin(this, ref m)) { base.WndProc(ref m); return; }
            try { base.WndProc(ref m); } finally { ScrollPaint.End(this); }
        }
        public static GraphicsPath Shape(Rectangle rectangle, int radius)
        {
            var path = new GraphicsPath(); int d = Math.Max(2, radius * 2);
            path.AddArc(rectangle.Left, rectangle.Top, d, d, 180, 90);
            path.AddArc(rectangle.Right - d, rectangle.Top, d, d, 270, 90);
            path.AddArc(rectangle.Right - d, rectangle.Bottom - d, d, d, 0, 90);
            path.AddArc(rectangle.Left, rectangle.Bottom - d, d, d, 90, 90); path.CloseFigure(); return path;
        }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias; e.Graphics.TextRenderingHint=System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            e.Graphics.Clear(Parent == null ? DarkTheme.Background : Parent.BackColor);
            var bounds = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            using (var path = Shape(bounds, Radius)) using (var brush = new SolidBrush(BackColor)) e.Graphics.FillPath(brush, path);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias; e.Graphics.TextRenderingHint=System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            var bounds = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            using (var path = Shape(bounds, Radius)) using (var pen = new Pen(Tag as string == "input" ? DarkTheme.Border : Color.FromArgb(55, 76, 100))) e.Graphics.DrawPath(pen, path);
        }
    }
    sealed class DarkCheckBox : CheckBox
    {
        public DarkCheckBox() { SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true); Cursor = Cursors.Hand; }
        public override Size GetPreferredSize(Size proposedSize) { var size=TextRenderer.MeasureText(Text, Font); return new Size(size.Width + (int)Math.Ceiling(42*DeviceDpi/96.0), Math.Max(size.Height+8,(int)Math.Ceiling(34*DeviceDpi/96.0))); }
        int Px(int value){return value*DeviceDpi/96;}
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias; e.Graphics.TextRenderingHint=System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            e.Graphics.Clear(Parent == null ? DarkTheme.Surface : Parent.BackColor);
            var box = new Rectangle(Px(1), Math.Max(1, (Height - Px(16)) / 2), Px(16), Px(16));
            using (var path = RoundedCard.Shape(box, 5))
            using (var brush = new SolidBrush(Checked ? DarkTheme.Accent : DarkTheme.Input)) e.Graphics.FillPath(brush, path);
            using (var path = RoundedCard.Shape(box, 5))
            using (var pen = new Pen(Checked ? DarkTheme.Accent : DarkTheme.Muted)) e.Graphics.DrawPath(pen, path);
            if (Checked) using (var pen = new Pen(Color.White, 2f*DeviceDpi/96f)) { e.Graphics.DrawLine(pen, box.Left+Px(3), box.Top + Px(8), box.Left+Px(7), box.Top + Px(11)); e.Graphics.DrawLine(pen, box.Left+Px(7), box.Top + Px(11), box.Left+Px(13), box.Top + Px(4)); }
            TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(Px(26), 0, Math.Max(0, Width - Px(27)), Height), Enabled ? DarkTheme.Text : DarkTheme.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            if (Focused) ControlPaint.DrawFocusRectangle(e.Graphics, ClientRectangle, DarkTheme.Text, Parent == null ? DarkTheme.Surface : Parent.BackColor);
        }
    }
    sealed class DarkProgressBar : ProgressBar
    {
        public DarkProgressBar() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(DarkTheme.Border);
            int width = Style == ProgressBarStyle.Marquee ? Math.Max(24, Width / 5) : (int)(Width * ((double)Value / Math.Max(1, Maximum)));
            int left = Style == ProgressBarStyle.Marquee ? (int)((uint)Environment.TickCount / 8 % (uint)Math.Max(1, Width + width)) - width : 0;
            using (var fill = new SolidBrush(DarkTheme.Accent)) e.Graphics.FillRectangle(fill, left, 0, width, Height);
        }
    }
    sealed class DarkButton : Button
    {
        bool hover;
        public DarkButton() { SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true); Cursor = Cursors.Hand; }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent == null ? DarkTheme.Surface : Parent.BackColor); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias; e.Graphics.TextRenderingHint=System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            var rectangle = new Rectangle(1, 1, Width - 3, Height - 3);
            using (var shape = new GraphicsPath())
            {
                int corner = Math.Min(Height - 4, 40);
                shape.AddArc(rectangle.Left, rectangle.Top, corner, corner, 180, 90); shape.AddArc(rectangle.Right - corner, rectangle.Top, corner, corner, 270, 90);
                shape.AddArc(rectangle.Right - corner, rectangle.Bottom - corner, corner, corner, 0, 90); shape.AddArc(rectangle.Left, rectangle.Bottom - corner, corner, corner, 90, 90); shape.CloseFigure();
                bool primary = Object.Equals(Tag, "primary");
                Color fill = !Enabled ? DarkTheme.Surface : hover ? ControlPaint.Light(BackColor, 0.1f) : BackColor;
                using (var brush = new SolidBrush(fill)) e.Graphics.FillPath(brush, shape);
                using (var pen = new Pen(Focused && Enabled ? DarkTheme.Accent : DarkTheme.Border)) e.Graphics.DrawPath(pen, shape);
            }
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Enabled ? ForeColor : DarkTheme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }
    sealed class PageSwitcher : UserControl
    {
        readonly Panel body = new Panel { Dock = DockStyle.Fill };
        readonly FlowLayoutPanel navigation = new FlowLayoutPanel { Dock = DockStyle.Fill, Height = 52, AutoSize=true, AutoSizeMode=AutoSizeMode.GrowAndShrink, WrapContents = true, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(32, 5, 12, 5), Margin = Padding.Empty, BackColor = DarkTheme.Background };
        readonly List<Control> pages = new List<Control>();
        readonly List<NavigationButton> buttons = new List<NavigationButton>();
        readonly ToolTip hints=new ToolTip {InitialDelay=350,ReshowDelay=100,AutoPopDelay=10000,ShowAlways=true};
        bool compact;
        internal bool CompactNavigation {get{return compact;}set{compact=value;navigation.WrapContents=!value;FitNavigation();}}
        internal string NavigationHint(Control button){return hints.GetToolTip(button);}
        int selected;
        public event EventHandler SelectedIndexChanged;
        public int SelectedIndex
        {
            get { return selected; }
            set
            {
                if (value < 0 || value >= pages.Count) return;
                bool changed = selected != value;
                selected = value;
                for (int i = 0; i < pages.Count; i++) { pages[i].Visible = i == selected; buttons[i].Selected = i == selected; buttons[i].Invalidate(); }
                pages[selected].BringToFront();
                if (changed && SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
            }
        }
        public Control Navigation { get { return navigation; } }
        public PageSwitcher() { AutoScaleMode=AutoScaleMode.Inherit; BackColor = DarkTheme.Background; Controls.Add(body); Controls.Add(navigation); navigation.SizeChanged += delegate { FitNavigation(); }; }
        void FitNavigation()
        {
            if (buttons.Count == 0) return;
            int width = Math.Max(80,navigation.ClientSize.Width-navigation.Padding.Horizontal);
            foreach (var button in buttons) {
                button.Compact=compact;int gap=(compact?6:8)*DeviceDpi/96;button.Margin=new Padding(0,0,gap,0);
                if(compact){button.Width=Math.Min(44*DeviceDpi/96,Math.Max(24,(width-buttons.Count*gap)/buttons.Count));button.Height=36*DeviceDpi/96;}
                else{int inset=Math.Max(34,(int)(28*DeviceDpi/96.0));button.Width=Math.Min(width,TextRenderer.MeasureText(button.Text,button.Font).Width+inset);button.Height=Math.Max((int)(34*DeviceDpi/96.0),TextRenderer.MeasureText(button.Text,button.Font,new Size(Math.Max(20,button.Width-29),Int32.MaxValue),TextFormatFlags.WordBreak).Height+16);}
                button.Invalidate();
            }
        }
        protected override void OnLoad(EventArgs e) { base.OnLoad(e); FitNavigation(); }
        // icon: which navigation icon to draw (defaults to the page position).
        public void AddPage(string title, Control page, int icon = -1)
        {
            int index = pages.Count; pages.Add(page); page.Dock = DockStyle.Fill; body.Controls.Add(page);
            var button = new NavigationButton { Text = title, AccessibleName = title, AccessibleRole = AccessibleRole.PageTab, IconIndex=icon<0?index:icon, Width = 160, Height = 34, Margin = new Padding(0, 0, 8, 0), TabStop = true, Cursor = Cursors.Hand, Font = new Font(UiTypography.Family, 10, FontStyle.Bold) };
            hints.SetToolTip(button,title);button.GotFocus+=delegate{if(compact)hints.Show(title,button,new Point(0,button.Height),5000);};button.LostFocus+=delegate{hints.Hide(button);};
            button.KeyDown+=delegate(object sender,KeyEventArgs e){int next=index;if(e.KeyCode==Keys.Right)next=(index+1)%buttons.Count;else if(e.KeyCode==Keys.Left)next=(index+buttons.Count-1)%buttons.Count;else if(e.KeyCode==Keys.Home)next=0;else if(e.KeyCode==Keys.End)next=buttons.Count-1;else return;SelectedIndex=next;buttons[next].Focus();e.Handled=true;e.SuppressKeyPress=true;};
            button.FontChanged+=delegate{FitNavigation();};button.Click += delegate { SelectedIndex = index; }; buttons.Add(button); navigation.Controls.Add(button); SelectedIndex = selected;
            FitNavigation();
        }
        protected override void Dispose(bool disposing){if(disposing)hints.Dispose();base.Dispose(disposing);}
        sealed class NavigationButton : Control
        {
            public bool Selected;
            internal bool Compact;internal int IconIndex;
            bool hover;
            public NavigationButton() { SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.Selectable, true); }
            protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
            protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
            protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
            protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { OnClick(EventArgs.Empty); e.Handled = true; } base.OnKeyDown(e); }
            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(DarkTheme.Background);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias; e.Graphics.TextRenderingHint=System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                using (var shape = RoundedCard.Shape(new Rectangle(1, 1, Width - 3, Height - 3), 10))
                {
                    using (var fill = new SolidBrush(Selected ? DarkTheme.Surface : hover ? DarkTheme.Input : DarkTheme.Background)) e.Graphics.FillPath(fill, shape);
                    if (Selected || Focused) using (var pen = new Pen(Selected ? DarkTheme.Accent : DarkTheme.Border)) e.Graphics.DrawPath(pen, shape);
                }
                if(Compact){int size=Math.Min(22*DeviceDpi/96,Math.Min(Width-12,Height-12));NavigationIcons.Draw(e.Graphics,IconIndex,new Rectangle((Width-size)/2,(Height-size)/2-DeviceDpi/96,size,size),Selected?DarkTheme.Accent:DarkTheme.Text);if(Selected)using(var brush=new SolidBrush(DarkTheme.Accent))e.Graphics.FillRectangle(brush,Width/2-7*DeviceDpi/96,Height-4*DeviceDpi/96,14*DeviceDpi/96,2*DeviceDpi/96);}
                else{if (Selected) using (var brush = new SolidBrush(DarkTheme.Accent)) e.Graphics.FillEllipse(brush, 13, Height / 2 - 3, 6, 6);
                TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(Selected ? 23 : 8, 0, Width - (Selected ? 29 : 16), Height), Selected ? DarkTheme.Accent : DarkTheme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);}
            }
        }
    }
}
