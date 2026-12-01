using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ProfileBridge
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
            if (Object.Equals(control.Tag, "swatch")) return;
            control.BackColor = control is Form || Object.Equals(control.Tag, "canvas") || control is PageSwitcher ? Background : Object.Equals(control.Tag, "input") ? Input : control is RoundedCard ? Surface : control.Parent != null ? control.Parent.BackColor : Surface; control.ForeColor = Text;
            var label = control as Label;
            if (label != null && label.Font.Size < 20) label.ForeColor = Object.Equals(label.Tag, "secondary") ? Muted : Text;
            var text = control as TextBox;
            if (text != null) { text.BackColor = Input; text.ForeColor = text.ReadOnly ? Muted : Text; text.BorderStyle = BorderStyle.None; }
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
                grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = Surface; grid.ColumnHeadersHeight = 38;
                grid.DefaultCellStyle.BackColor = Input; grid.DefaultCellStyle.ForeColor = Text;
                grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(39, 78, 124); grid.DefaultCellStyle.SelectionForeColor = Text;
                grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(22, 34, 51); grid.RowTemplate.Height = 42;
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
    sealed class RoundedCard : Panel
    {
        public int Radius = 12;
        public RoundedCard() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true); }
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
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(Parent == null ? DarkTheme.Background : Parent.BackColor);
            var bounds = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            using (var path = Shape(bounds, Radius)) using (var brush = new SolidBrush(BackColor)) e.Graphics.FillPath(brush, path);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var bounds = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            using (var path = Shape(bounds, Radius)) using (var pen = new Pen(Tag as string == "input" ? DarkTheme.Border : Color.FromArgb(55, 76, 100))) e.Graphics.DrawPath(pen, path);
        }
    }
    sealed class DarkCheckBox : CheckBox
    {
        public DarkCheckBox() { SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true); Cursor = Cursors.Hand; }
        public override Size GetPreferredSize(Size proposedSize) { return new Size(TextRenderer.MeasureText(Text, Font).Width + 42, 34); }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(Parent == null ? DarkTheme.Surface : Parent.BackColor);
            var box = new Rectangle(1, Math.Max(1, (Height - 18) / 2), 18, 18);
            using (var path = RoundedCard.Shape(box, 5))
            using (var brush = new SolidBrush(Checked ? DarkTheme.Accent : DarkTheme.Input)) e.Graphics.FillPath(brush, path);
            using (var path = RoundedCard.Shape(box, 5))
            using (var pen = new Pen(Checked ? DarkTheme.Accent : DarkTheme.Muted)) e.Graphics.DrawPath(pen, path);
            if (Checked) using (var pen = new Pen(Color.White, 2.2f)) { e.Graphics.DrawLine(pen, 5, box.Top + 9, 8, box.Top + 12); e.Graphics.DrawLine(pen, 8, box.Top + 12, 15, box.Top + 5); }
            TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(29, 0, Math.Max(0, Width - 30), Height), Enabled ? DarkTheme.Text : DarkTheme.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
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
            e.Graphics.Clear(Parent == null ? DarkTheme.Surface : Parent.BackColor); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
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
        readonly FlowLayoutPanel navigation = new FlowLayoutPanel { Dock = DockStyle.Fill, Height = 52, WrapContents = false, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(32, 5, 12, 5), Margin = Padding.Empty, BackColor = DarkTheme.Background };
        readonly List<Control> pages = new List<Control>();
        readonly List<NavigationButton> buttons = new List<NavigationButton>();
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
        public PageSwitcher() { BackColor = DarkTheme.Background; Controls.Add(body); Controls.Add(navigation); navigation.SizeChanged += delegate { FitNavigation(); }; }
        void FitNavigation()
        {
            if (buttons.Count == 0) return;
            int width = Math.Min(180, Math.Max(80, (navigation.ClientSize.Width - navigation.Padding.Horizontal) / buttons.Count - 8));
            foreach (var button in buttons) button.Width = width;
        }
        protected override void OnLoad(EventArgs e) { base.OnLoad(e); FitNavigation(); }
        public void AddPage(string title, Control page)
        {
            int index = pages.Count; pages.Add(page); page.Dock = DockStyle.Fill; body.Controls.Add(page);
            var button = new NavigationButton { Text = title, AccessibleName = title, AccessibleRole = AccessibleRole.PageTab, Width = 180, Height = 40, Margin = new Padding(0, 0, 8, 0), TabStop = true, Cursor = Cursors.Hand, Font = new Font("Segoe UI", 11, FontStyle.Bold) };
            button.Click += delegate { SelectedIndex = index; }; buttons.Add(button); navigation.Controls.Add(button); SelectedIndex = selected;
            FitNavigation();
        }
        sealed class NavigationButton : Control
        {
            public bool Selected;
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
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var shape = RoundedCard.Shape(new Rectangle(1, 1, Width - 3, Height - 3), 10))
                {
                    using (var fill = new SolidBrush(Selected ? DarkTheme.Surface : hover ? DarkTheme.Input : DarkTheme.Background)) e.Graphics.FillPath(fill, shape);
                    if (Selected || Focused) using (var pen = new Pen(Selected ? DarkTheme.Accent : DarkTheme.Border)) e.Graphics.DrawPath(pen, shape);
                }
                if (Selected) using (var brush = new SolidBrush(DarkTheme.Accent)) e.Graphics.FillEllipse(brush, 13, Height / 2 - 3, 6, 6);
                TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(Selected ? 23 : 8, 0, Width - (Selected ? 29 : 16), Height), Selected ? DarkTheme.Accent : DarkTheme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }
        }
    }
}
