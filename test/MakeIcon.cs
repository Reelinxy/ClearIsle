using System;
using System.Collections.Generic;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
class MakeIcon {
    public static GraphicsPath Curve(Rectangle r,int radius){
        int d=2*radius;var p=new GraphicsPath();p.AddArc(r.Left,r.Top,d,d,180,90);p.AddArc(r.Right-d,r.Top,d,d,270,90);p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.Left,r.Bottom-d,d,d,90,90);p.CloseFigure();return p;
    }
    public static void Mark(Graphics g,Rectangle r){
        var state=g.Save();g.SmoothingMode=SmoothingMode.AntiAlias;
        g.TranslateTransform(r.X,r.Y);g.ScaleTransform(r.Width/64f,r.Height/64f);
        using(var fill=new LinearGradientBrush(new Point(10,0),new Point(50,66),Color.FromArgb(67,179,255),Color.FromArgb(30,73,226)))
        using(var shape=Curve(new Rectangle(0,0,63,63),16))g.FillPath(fill,shape);
        using(var p=new Pen(Color.White,6f)){p.LineJoin=LineJoin.Round;p.StartCap=p.EndCap=LineCap.Round;
            g.DrawLines(p,new[]{new Point(14,33),new Point(26,45),new Point(47,23)});}
        using(var b=new SolidBrush(Color.FromArgb(190,242,255))){
            g.FillPolygon(b,new[]{new Point(24,8),new Point(27,16),new Point(35,19),new Point(27,22),new Point(24,30),new Point(21,22),new Point(13,19),new Point(21,16)});
            g.FillEllipse(b,44,40,7,7);
        }
        g.Restore(state);
    }

    static void Main(){
        using(var w=new BinaryWriter(File.Create("src\\QingLi.ico"))){
            int[] sizes={16,24,32,48,64,128,256};
            w.Write((short)0);w.Write((short)1);w.Write((short)sizes.Length);
            int offset=6+16*sizes.Length;
            var pieces=new List<byte[]>();
            foreach(int n in sizes)using(var m=new MemoryStream())using(var pic=new Bitmap(n,n)){
                using(var g=Graphics.FromImage(pic))Mark(g,new Rectangle(0,0,n,n));
                pic.Save(m,ImageFormat.Png);
                byte[] b=m.ToArray();pieces.Add(b);
                w.Write((byte)n);w.Write((byte)n);w.Write((short)0);w.Write((short)1);w.Write((short)32);w.Write(b.Length);w.Write(offset);
                offset+=b.Length;
            }
            foreach(var b in pieces)w.Write(b);
        }
    }
}
