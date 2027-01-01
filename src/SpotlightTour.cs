using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
namespace ProfileWizard
{
    internal sealed class TourStep
    {
        internal string Title,Body; internal Control Target; internal Action Prepare;
        internal TourStep(string title,string body,Control target,Action prepare){Title=title;Body=body;Target=target;Prepare=prepare;}
    }
    // A blocking visual overlay: only tour navigation receives input, never the highlighted action.
    internal sealed class SpotlightTour:Form
    {
        readonly Form host;readonly IList<TourStep> steps;readonly AppPreferences preferences;readonly Action save;
        readonly Panel card=new Panel();readonly Label title=new Label(),body=new Label();readonly DarkButton back=new DarkButton(),next=new DarkButton(),skip=new DarkButton();readonly DarkCheckBox startup=new DarkCheckBox();
        Bitmap snapshot;Rectangle spotlight;int index;readonly int scale;
        int D(int n){return n*scale/96;}
        // Bottom of the page navigation icons, in tour coordinates (0 if there is none).
        int ContentTop()
        {
            var switcher=FindSwitcher(host);if(switcher==null||!switcher.Navigation.Visible)return 0;
            var nav=switcher.Navigation;return Math.Max(0,nav.RectangleToScreen(nav.ClientRectangle).Bottom-Top);
        }
        static PageSwitcher FindSwitcher(Control parent)
        {
            foreach(Control child in parent.Controls){var found=child as PageSwitcher??FindSwitcher(child);if(found!=null)return found;}
            return null;
        }
        internal int StepIndex {get{return index;}} internal Rectangle Highlight {get{return spotlight;}}
        internal SpotlightTour(Form owner,IList<TourStep> items,AppPreferences prefs,Action persist)
        {
            host=owner;steps=items;preferences=prefs;save=persist;scale=owner.DeviceDpi;AutoScaleMode=AutoScaleMode.None;FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;ShowInTaskbar=false;KeyPreview=true;DoubleBuffered=true;Bounds=host.Bounds;Font=new Font(UiTypography.Family,10);AccessibleName="Interactive Profile Wizard tour";
            card.BackColor=DarkTheme.Surface;card.ForeColor=DarkTheme.Text;card.Padding=new Padding(D(14));card.BorderStyle=BorderStyle.FixedSingle;Controls.Add(card);
            title.Font=new Font(UiTypography.Family,12,FontStyle.Bold);title.ForeColor=DarkTheme.Accent;body.ForeColor=DarkTheme.Text;body.AutoSize=false;
            back.Text="Back";next.Text="Next";next.Tag="primary";skip.Text="Skip tour";startup.Text="Show tour at startup";startup.Checked=prefs.ShowTour;
            AcceptButton=next;CancelButton=skip;
            foreach(Control c in new Control[]{title,body,startup,back,next,skip})card.Controls.Add(c);
            foreach(var b in new[]{back,next,skip}){b.Size=new Size(D(98),D(30));DarkTheme.Apply(b);}back.Click+=delegate{MoveTo(index-1);};next.Click+=delegate{if(index==steps.Count-1)Close();else MoveTo(index+1);};skip.Click+=delegate{Close();};
            FormClosing+=delegate{preferences.ShowTour=startup.Checked;save();};KeyDown+=delegate(object s,KeyEventArgs e){if(e.KeyCode==Keys.Escape){e.SuppressKeyPress=true;Close();}else if(e.KeyCode==Keys.Right){e.SuppressKeyPress=true;next.PerformClick();}else if(e.KeyCode==Keys.Left){e.SuppressKeyPress=true;back.PerformClick();}};
            MoveTo(0);
        }
        internal void MoveTo(int position)
        {
            if(position<0||position>=steps.Count)return;index=position;var step=steps[index];if(step.Prepare!=null)step.Prepare();
            // Nested auto-sized sections must settle before calculating scroll offsets.
            LayoutTree(host);
            if(step.Target!=null){for(Control p=step.Target.Parent;p!=null&&p!=host;p=p.Parent){var scroll=p as ScrollableControl;if(scroll!=null&&scroll.AutoScroll)scroll.ScrollControlIntoView(step.Target);}}
            host.PerformLayout();
            // Layout can change card heights after switching tabs. Scroll once more
            // using the final viewport instead of highlighting an offscreen button.
            if(step.Target!=null)for(Control parent=step.Target.Parent;parent!=null&&parent!=host;parent=parent.Parent){
                var scroll=parent as ScrollableControl;if(scroll==null||!scroll.AutoScroll)continue;
                if(scroll is FlowLayoutPanel){int bottom=0;foreach(Control child in scroll.Controls)if(child.Visible)bottom=Math.Max(bottom,child.Bottom-scroll.AutoScrollPosition.Y+child.Margin.Bottom);scroll.AutoScrollMinSize=new Size(0,bottom+8);}
                Rectangle target=scroll.RectangleToClient(step.Target.RectangleToScreen(step.Target.ClientRectangle));
                int x=-scroll.AutoScrollPosition.X,y=-scroll.AutoScrollPosition.Y;
                if(target.Bottom>scroll.ClientSize.Height)y+=target.Bottom-scroll.ClientSize.Height+8;else if(target.Top<0)y+=target.Top-8;
                if(target.Right>scroll.ClientSize.Width)x+=target.Right-scroll.ClientSize.Width+8;else if(target.Left<0)x+=target.Left-8;
                scroll.AutoScrollPosition=new Point(Math.Max(0,x),Math.Max(0,y));
            }
            host.Update();Bounds=host.Bounds;
            if(snapshot!=null)snapshot.Dispose();snapshot=new Bitmap(host.Width,host.Height);host.DrawToBitmap(snapshot,new Rectangle(Point.Empty,host.Size));
            spotlight=Rectangle.Empty;if(step.Target!=null&&step.Target.Visible){Rectangle r=step.Target.RectangleToScreen(step.Target.ClientRectangle);for(Control p=step.Target.Parent;p!=null;p=p.Parent)r=Rectangle.Intersect(r,p.RectangleToScreen(p.ClientRectangle));spotlight=new Rectangle(r.X-Left,r.Y-Top,r.Width,r.Height);}
            title.Text=(index+1)+" / "+steps.Count+"  "+step.Title;body.Text=step.Body;back.Enabled=index>0;next.Text=index==steps.Count-1?"Finish":"Next";
            int w=Math.Min(D(420),Math.Max(D(280),Width-D(32)));int inner=w-D(28);int textHeight=TextRenderer.MeasureText(body.Text,body.Font,new Size(inner,Int32.MaxValue),TextFormatFlags.WordBreak).Height+D(12);int h=D(132)+textHeight;
            card.Size=new Size(w,h);title.SetBounds(D(14),D(12),inner,D(42));body.SetBounds(D(14),D(58),inner,textHeight);startup.SetBounds(D(14),D(60)+textHeight,inner,D(28));back.Location=new Point(D(14),h-D(40));skip.Location=new Point(w/2-D(49),h-D(40));next.Location=new Point(w-D(112),h-D(40));
            var candidates=new[]{new Point(spotlight.Right+D(18),spotlight.Top),new Point(spotlight.Left-w-D(18),spotlight.Top),new Point(spotlight.Left,spotlight.Bottom+D(18)),new Point(spotlight.Left,spotlight.Top-h-D(18))};Point chosen=new Point(Width-w-D(16),Height-h-D(16));bool placed=false;
            // When the highlighted item is below the page navigation, the card stays below it too, so it never
            // covers the navigation icons and page heading.
            int contentTop=ContentTop();Rectangle room=spotlight.Top>=contentTop?Rectangle.FromLTRB(0,contentTop,Width,Height):ClientRectangle;
            foreach(var candidate in candidates){var r=new Rectangle(candidate,card.Size);if(room.Contains(r)&&!r.IntersectsWith(spotlight)){chosen=candidate;placed=true;break;}}
            // A big highlighted area (a full-width list) with no room around it: the card sits in its bottom-right corner.
            if(!placed&&spotlight.Width>=w+D(32)&&spotlight.Height>=h+D(32)){chosen=new Point(spotlight.Right-w-D(16),spotlight.Bottom-h-D(16));placed=true;}
            if(!placed&&spotlight.Width>0){chosen=new Point(spotlight.Left<Width/2?Width-w-D(16):D(16),spotlight.Top<Height/2?Height-h-D(16):room.Top+D(16));}
            card.Location=new Point(Math.Max(D(8),Math.Min(Width-w-D(8),chosen.X)),Math.Min(Height-h-D(8),Math.Max(room.Top+D(8),chosen.Y)));Invalidate();
        }
        static void LayoutTree(Control control){control.PerformLayout();foreach(Control child in control.Controls)LayoutTree(child);control.PerformLayout();}
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);if(snapshot==null)return;e.Graphics.DrawImageUnscaled(snapshot,0,0);using(var dim=new SolidBrush(Color.FromArgb(190,0,0,0)))e.Graphics.FillRectangle(dim,ClientRectangle);
            if(spotlight.Width>0&&spotlight.Height>0){e.Graphics.DrawImage(snapshot,spotlight,spotlight,GraphicsUnit.Pixel);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;using(var pen=new Pen(DarkTheme.Accent,D(2)))e.Graphics.DrawRectangle(pen,spotlight);}
        }
        protected override void Dispose(bool disposing){if(disposing&&snapshot!=null){snapshot.Dispose();snapshot=null;}base.Dispose(disposing);}
    }
}
