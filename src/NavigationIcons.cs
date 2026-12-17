using System.Drawing;
using System.Drawing.Drawing2D;
namespace ProfileWizard
{
    internal static class NavigationIcons
    {
        internal static void Draw(Graphics graphics,int index,Rectangle bounds,Color color)
        {
            var state=graphics.Save();graphics.TranslateTransform(bounds.X,bounds.Y);graphics.ScaleTransform(bounds.Width/24f,bounds.Height/24f);
            using(var pen=new Pen(color,1.7f)){pen.StartCap=pen.EndCap=LineCap.Round;pen.LineJoin=LineJoin.Round;
                switch(index){
                    case 0:case 1:
                        graphics.DrawLines(pen,new[]{new PointF(3,10),new PointF(3,20),new PointF(21,20),new PointF(21,10)});
                        graphics.DrawLine(pen,3,15,8,15);graphics.DrawLine(pen,16,15,21,15);
                        if(index==0){graphics.DrawLine(pen,12,15,12,3);graphics.DrawLines(pen,new[]{new PointF(8,7),new PointF(12,3),new PointF(16,7)});}
                        else{graphics.DrawLine(pen,12,3,12,15);graphics.DrawLines(pen,new[]{new PointF(8,11),new PointF(12,15),new PointF(16,11)});}break;
                    case 2:
                        graphics.DrawEllipse(pen,6,3,8,8);graphics.DrawArc(pen,3,13,14,12,180,180);graphics.DrawLine(pen,17,13,23,13);break;
                    case 3:
                        graphics.DrawLines(pen,new[]{new PointF(16,3),new PointF(12,7),new PointF(13,11),new PointF(4,19),new PointF(6,21),new PointF(15,13),new PointF(19,13),new PointF(22,9),new PointF(18,10),new PointF(16,8),new PointF(16,3)});break;
                    case 4:
                        graphics.DrawRectangle(pen,3,3,18,18);graphics.DrawLine(pen,3,11,21,11);graphics.DrawLine(pen,11,3,11,21);graphics.DrawLine(pen,15,11,15,21);break;
                    case 5:
                        // Revo Uninstaller: a trash can.
                        graphics.DrawLine(pen,3,6,21,6);graphics.DrawLines(pen,new[]{new PointF(9,6),new PointF(9,3),new PointF(15,3),new PointF(15,6)});
                        graphics.DrawLines(pen,new[]{new PointF(5,6),new PointF(6,21),new PointF(18,21),new PointF(19,6)});graphics.DrawLine(pen,10,10,10,17);graphics.DrawLine(pen,14,10,14,17);break;
                    case 6:
                        graphics.DrawBezier(pen,5,14,0,13,2,6,7,7);graphics.DrawBezier(pen,7,7,8,1,17,1,18,8);graphics.DrawBezier(pen,18,8,24,8,24,15,18,15);graphics.DrawLine(pen,5,15,18,15);graphics.DrawLine(pen,12,15,12,20);graphics.DrawLine(pen,7,21,17,21);break;
                    case 7:
                        graphics.DrawRectangle(pen,6,2,12,6);graphics.DrawLines(pen,new[]{new PointF(6,18),new PointF(2,18),new PointF(2,8),new PointF(22,8),new PointF(22,18),new PointF(18,18)});graphics.DrawRectangle(pen,6,14,12,8);graphics.DrawLine(pen,18,11,19,11);break;
                    case 9:
                        // Tools: a toolbox.
                        graphics.DrawRectangle(pen,3,9,18,11);graphics.DrawLines(pen,new[]{new PointF(9,9),new PointF(9,5),new PointF(15,5),new PointF(15,9)});graphics.DrawLine(pen,3,14,21,14);graphics.DrawLine(pen,11,13,11,16);graphics.DrawLine(pen,13,13,13,16);break;
                    default:
                        graphics.DrawRectangle(pen,4,2,16,11);graphics.DrawLine(pen,12,13,12,18);graphics.DrawLine(pen,4,18,20,18);graphics.DrawRectangle(pen,2,18,4,4);graphics.DrawRectangle(pen,10,18,4,4);graphics.DrawRectangle(pen,18,18,4,4);break;
                }
            }graphics.Restore(state);
        }
    }
}
