using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ProfileWizard
{
    enum CaptionKind { Settings, Minimize, Maximize, Close }

    // Title-bar buttons drawn as vector icons, so they look the same at every DPI and in every theme:
    // Settings (gear + label), then minimize, maximize/restore and close in the Windows 11 layout.
    sealed class CaptionButton : Control
    {
        readonly CaptionKind kind;
        bool hover, pressed, maximized;
        public CaptionButton(CaptionKind kind)
        {
            this.kind = kind;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            SetStyle(ControlStyles.Selectable, false);
            TabStop = false; Margin = Padding.Empty;
            AccessibleRole = AccessibleRole.PushButton;
            AccessibleName = kind == CaptionKind.Settings ? "Settings" : kind == CaptionKind.Minimize ? "Minimize" : kind == CaptionKind.Maximize ? "Maximize" : "Close";
            Text = kind == CaptionKind.Settings ? "Settings" : "";
            Size = new Size(kind == CaptionKind.Settings ? 112 : 46, 48);
        }
        // Always readable on the title bar, even if the chosen colors make text match the background,
        // so Settings (and its Reset to default colors) can always be found.
        internal Color Ink { get { return DarkTheme.Readable(DarkTheme.Text, Parent == null ? DarkTheme.Surface : Parent.BackColor); } }
        public bool Maximized { get { return maximized; } set { if (maximized == value) return; maximized = value; AccessibleName = kind != CaptionKind.Maximize ? AccessibleName : value ? "Restore" : "Maximize"; Invalidate(); } }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { pressed = true; Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            Color back = Parent == null ? DarkTheme.Surface : Parent.BackColor;
            using (var fill = new SolidBrush(back)) g.FillRectangle(fill, ClientRectangle);
            float unit = Height / 48f;
            Color ink = Ink;
            if (hover || pressed)
            {
                if (kind == CaptionKind.Close) { using (var red = new SolidBrush(pressed ? Color.FromArgb(160, 36, 24) : Color.FromArgb(196, 43, 28))) g.FillRectangle(red, ClientRectangle); ink = Color.White; }
                else if (kind == CaptionKind.Settings)
                {
                    var pill = new RectangleF(4 * unit, 8 * unit, Width - 8 * unit, Height - 16 * unit);
                    using (var path = Rounded(pill, 8 * unit)) using (var shade = new SolidBrush(Color.FromArgb(pressed ? 60 : 32, 255, 255, 255))) g.FillPath(shade, path);
                }
                else using (var shade = new SolidBrush(Color.FromArgb(pressed ? 44 : 26, 255, 255, 255))) g.FillRectangle(shade, ClientRectangle);
            }
            using (var pen = new Pen(ink, Math.Max(1f, 1.2f * unit)))
            {
                float cx = Width / 2f, cy = Height / 2f, half = 5f * unit;
                switch (kind)
                {
                    case CaptionKind.Minimize: g.SmoothingMode = SmoothingMode.None; g.DrawLine(pen, cx - half, cy, cx + half, cy); break;
                    case CaptionKind.Maximize:
                        g.SmoothingMode = SmoothingMode.None;
                        if (!maximized) g.DrawRectangle(pen, cx - half, cy - half, 2 * half, 2 * half);
                        else
                        {
                            float s = 2 * half - 2 * unit;
                            g.DrawRectangle(pen, cx - half, cy - half + 2 * unit, s, s);
                            g.DrawLines(pen, new[] { new PointF(cx - half + 2 * unit, cy - half + 2 * unit), new PointF(cx - half + 2 * unit, cy - half), new PointF(cx + half, cy - half), new PointF(cx + half, cy + half - 2 * unit), new PointF(cx + half - 2 * unit, cy + half - 2 * unit) });
                        }
                        break;
                    case CaptionKind.Close: g.DrawLine(pen, cx - half, cy - half, cx + half, cy + half); g.DrawLine(pen, cx + half, cy - half, cx - half, cy + half); break;
                    case CaptionKind.Settings:
                        float gx = 22 * unit, r = 7f * unit;
                        Gear(g, ink, gx, cy, r, unit);
                        TextRenderer.DrawText(g, Text, Font, new Rectangle((int)(gx + r + 8 * unit), 0, Width - (int)(gx + r + 8 * unit), Height), ink, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                        break;
                }
            }
        }
        // Gear: eight teeth around a ring, drawn as one outline.
        static void Gear(Graphics g, Color ink, float cx, float cy, float r, float unit)
        {
            var points = new PointF[32];
            for (int i = 0; i < 32; i++)
            {
                double angle = Math.PI * 2 * (i - 0.5) / 32;
                float radius = (i / 2) % 2 == 0 ? r : r * 0.74f;
                points[i] = new PointF(cx + (float)(Math.Cos(angle) * radius), cy + (float)(Math.Sin(angle) * radius));
            }
            using (var pen = new Pen(ink, Math.Max(1f, 1.3f * unit)) { LineJoin = LineJoin.Round })
            {
                g.DrawPolygon(pen, points);
                g.DrawEllipse(pen, cx - r * 0.32f, cy - r * 0.32f, r * 0.64f, r * 0.64f);
            }
        }
        static GraphicsPath Rounded(RectangleF bounds, float radius)
        {
            var path = new GraphicsPath(); float d = radius * 2;
            path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90); path.AddArc(bounds.Right - d, bounds.Top, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90); path.AddArc(bounds.Left, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure(); return path;
        }
    }
}
