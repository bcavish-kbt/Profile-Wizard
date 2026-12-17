using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace ProfileWizard
{
    sealed class ThemeSettings : Form
    {
        readonly TextBox[] colors = new TextBox[3];
        public Color BackgroundColor { get; private set; }
        public Color AccentColor { get; private set; }
        public Color TextColor { get; private set; }
        public ThemeSettings()
        {
            SuspendLayout();
            Text = "Theme settings"; Size = new Size(480, 340); FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; StartPosition = FormStartPosition.CenterParent; Font = new Font(UiTypography.Family, 11);
            var panel = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(24), ColumnCount = 2, RowCount = 5 };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55)); panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
            panel.Controls.Add(new Label { Text = "Enter a color as #RRGGBB", AutoSize = true }, 0, 0); panel.SetColumnSpan(panel.GetControlFromPosition(0, 0), 2);
            var names = new[] { "Background color", "Accent color", "Text color" }; var values = new[] { DarkTheme.Background, DarkTheme.Accent, DarkTheme.Text };
            for (int i = 0; i < 3; i++)
            {
                panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
                panel.Controls.Add(new Label { Text = names[i], AutoSize = true, Padding = new Padding(0, 8, 0, 0) }, 0, i + 1);
                colors[i] = new TextBox { Text = Hex(values[i]), Dock = DockStyle.Fill, MaxLength = 7, Margin = new Padding(0, 8, 0, 0) };
                var colorRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
                colorRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); colorRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 42));
                int index = i;
                var swatch = new Button { Dock = DockStyle.Fill, BackColor = values[i], FlatStyle = FlatStyle.Flat, Margin = new Padding(6, 6, 0, 4) };
                swatch.Click += delegate { using (var picker = new ColorDialog { Color = swatch.BackColor, FullOpen = true }) if (picker.ShowDialog(this) == DialogResult.OK) { swatch.BackColor = picker.Color; colors[index].Text = Hex(picker.Color); } };
                colorRow.Controls.Add(colors[i], 0, 0); colorRow.Controls.Add(swatch, 1, 0); panel.Controls.Add(colorRow, 1, i + 1);
                swatch.Tag = "swatch";
            }
            var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft };
            var save = new DarkButton { Text = "Save", Width = 100, Height = 36 }; save.Click += delegate { Save(); };
            var cancel = new DarkButton { Text = "Cancel", Width = 100, Height = 36, DialogResult = DialogResult.Cancel };
            panel.RowStyles.Clear(); panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            for (int i = 0; i < 3; i++) panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));
            actions.Controls.Add(save); actions.Controls.Add(cancel); panel.Controls.Add(actions, 0, 4); panel.SetColumnSpan(actions, 2); Controls.Add(panel); AcceptButton = save; CancelButton = cancel; DarkTheme.Apply(this);foreach(var input in colors){input.BorderStyle=BorderStyle.FixedSingle;input.BackColor=Color.FromArgb(42,48,58);input.ForeColor=Color.White;}ResumeLayout(true);UiTypography.SizeDialog(this,520,360,480,330);
        }
        static string Hex(Color color) { return "#" + (color.ToArgb() & 0xFFFFFF).ToString("X6"); }
        void Save()
        {
            var values = new Color[3];
            for (int i = 0; i < 3; i++)
            {
                uint rgb; string input = colors[i].Text.Trim().TrimStart('#');
                if (input.Length != 6 || !UInt32.TryParse(input, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rgb)) { MessageBox.Show(this, "Use six hexadecimal digits, for example #C1FF23."); colors[i].Focus(); return; }
                values[i] = Color.FromArgb(unchecked((int)(0xFF000000 | rgb)));
            }
            BackgroundColor = values[0]; AccentColor = values[1]; TextColor = values[2]; DialogResult = DialogResult.OK;
        }
    }
}
