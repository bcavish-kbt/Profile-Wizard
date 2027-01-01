using System;
using System.Drawing;
using System.Windows.Forms;

namespace ProfileWizard
{
    internal static class ActionMenus
    {
        internal static Button Create(string text,string name,params ToolStripMenuItem[] items)
        {
            var menu=new ContextMenuStrip {Name=name+"Menu",ShowImageMargin=false,ShowCheckMargin=false,Font=new Font(UiTypography.Family,10),Padding=new Padding(4),Renderer=new ToolStripProfessionalRenderer(new Colors()) {RoundedEdges=false}};
            menu.Items.AddRange(items);
            menu.Opening+=delegate{menu.BackColor=DarkTheme.Surface;menu.ForeColor=DarkTheme.Text;foreach(ToolStripItem item in menu.Items){item.ForeColor=DarkTheme.Text;var enabled=item.Tag as Func<bool>;if(enabled!=null)item.Enabled=enabled();}};
            var button=new DarkButton {Name=name,Text=text,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Font=new Font(UiTypography.Family,10),Padding=new Padding(12,6,12,6),MinimumSize=new Size(0,34),ContextMenuStrip=menu};
            button.Click+=delegate{menu.Show(button,new Point(0,button.Height));};button.Disposed+=delegate{menu.Dispose();};return button;
        }
        internal static ToolStripMenuItem Item(string text,Action action,Func<bool> enabled)
        {
            var item=new ToolStripMenuItem(text) {Tag=enabled,Padding=new Padding(10,7,10,7)};item.Click+=delegate{if(enabled==null||enabled())action();};return item;
        }
        sealed class Colors:ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground {get{return DarkTheme.Surface;}}
            public override Color MenuBorder {get{return DarkTheme.Border;}}
            public override Color MenuItemBorder {get{return DarkTheme.Accent;}}
            public override Color MenuItemSelected {get{return ControlPaint.Light(DarkTheme.Surface,.15f);}}
            public override Color MenuItemSelectedGradientBegin {get{return MenuItemSelected;}}
            public override Color MenuItemSelectedGradientEnd {get{return MenuItemSelected;}}
            public override Color ImageMarginGradientBegin {get{return DarkTheme.Surface;}}
            public override Color ImageMarginGradientMiddle {get{return DarkTheme.Surface;}}
            public override Color ImageMarginGradientEnd {get{return DarkTheme.Surface;}}
        }
    }
}
