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
        // Matches the 100-unit ClearIsle paper boat on the profile.
        g.TranslateTransform(r.X,r.Y);g.ScaleTransform(r.Width/100f,r.Height/100f);
        using(var fill=new SolidBrush(Color.FromArgb(102,204,255)))
        using(var shape=Curve(new Rectangle(0,0,100,100),23))g.FillPath(fill,shape);
        g.FillPolygon(Brushes.White,new[]{new Point(31,45),new Point(49,21),new Point(66,43),new Point(49,50)});
        g.FillPolygon(Brushes.White,new[]{new Point(12,44),new Point(49,56),new Point(88,38),new Point(71,74),new Point(30,74)});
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
