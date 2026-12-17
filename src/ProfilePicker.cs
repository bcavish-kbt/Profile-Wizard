using System;
using System.Collections;
using System.Collections.Generic;
using System.Windows.Forms;

namespace ProfileWizard
{
    sealed class ProfilePicker : ListBox
    {
        protected override void ScaleControl(System.Drawing.SizeF factor, BoundsSpecified specified) { int height=ItemHeight; base.ScaleControl(factor,specified); ItemHeight=Math.Max(1,(int)Math.Round(height*factor.Height)); }
        readonly HashSet<object> checks = new HashSet<object>();
        public event ItemCheckEventHandler ItemCheck;
        public event EventHandler ChecksChanged;
        public bool CheckOnClick { get; set; }
        public IList CheckedItems { get { var result = new ArrayList(); foreach (object item in Items) if (checks.Contains(item)) result.Add(item); return result; } }
        public bool GetItemChecked(int index) { return checks.Contains(Items[index]); }
        public void SetItemChecked(int index, bool value)
        {
            var args = new ItemCheckEventArgs(index, value ? CheckState.Checked : CheckState.Unchecked, GetItemChecked(index) ? CheckState.Checked : CheckState.Unchecked);
            if (ItemCheck != null) ItemCheck(this, args);
            if (args.NewValue == CheckState.Checked) checks.Add(Items[index]); else checks.Remove(Items[index]);
            Invalidate();
            if (ChecksChanged != null) ChecksChanged(this, EventArgs.Empty);
        }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); int index = IndexFromPoint(e.Location); if (e.Button == MouseButtons.Left && index >= 0) SetItemChecked(index, !GetItemChecked(index)); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space && SelectedIndex >= 0) { SetItemChecked(SelectedIndex, !GetItemChecked(SelectedIndex)); e.Handled = true; } base.OnKeyDown(e); }
    }
}
