using System;
using System.Drawing;
using System.Drawing.Text;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
namespace ProfileWizard
{
    internal static class UiTypography
    {
        public static readonly string Family=Choose();
        static readonly ConditionalWeakTable<Form,object> initialized=new ConditionalWeakTable<Form,object>();
        static string Choose() { return "Segoe UI"; }
  public static void Configure(Form form)
        {
            object value;if(initialized.TryGetValue(form,out value))return;initialized.Add(form,new object());
            form.AutoScaleMode=AutoScaleMode.Dpi;form.AutoScaleDimensions=new SizeF(96,96);
        }
        internal static void SizeDialog(Form form,int width,int height,int minimumWidth=480,int minimumHeight=320)
        {
            int dpi=form.DeviceDpi;var area=Screen.FromControl(form).WorkingArea;
            form.MinimumSize=new Size(Math.Min(minimumWidth*dpi/96,area.Width-24),Math.Min(minimumHeight*dpi/96,area.Height-24));
            form.Size=new Size(Math.Min(width*dpi/96,area.Width-24),Math.Min(height*dpi/96,area.Height-24));DarkTheme.TitleBar(form.Handle);
        }
    }
}
