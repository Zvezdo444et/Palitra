using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
class MakeIcon
{
    static void Main() {
        int[] sizes={16,24,32,48,64,128,256};
        List<byte[]> images=new List<byte[]>();
        foreach(int n in sizes) using(var bmp=new Bitmap(n,n)) using(var g=Graphics.FromImage(bmp)) using(var bytes=new MemoryStream()) {
            g.SmoothingMode=SmoothingMode.AntiAlias; g.ScaleTransform(n/64f,n/64f);
            using(var bg=new GraphicsPath()) {
                bg.AddArc(1,1,26,26,180,90);bg.AddArc(37,1,26,26,270,90);
                bg.AddArc(37,37,26,26,0,90);bg.AddArc(1,37,26,26,90,90);bg.CloseFigure();
                using(var brush=new LinearGradientBrush(new Point(0,0),new Point(64,64),Color.FromArgb(52,54,69),Color.FromArgb(15,15,20))) g.FillPath(brush,bg);
            }
            int i=0;
            foreach(string hex in new[]{"#FF8595","#79EBD0","#929CFF"}) using(var brush=new SolidBrush(ColorTranslator.FromHtml(hex))) {
                int x=8+14*i++;
                g.FillPolygon(brush,new[]{new Point(x,48),new Point(x+11,16),new Point(x+21,16),new Point(x+10,48)});
            }
            bmp.Save(bytes,ImageFormat.Png); images.Add(bytes.ToArray());
        }
        using(var b=new BinaryWriter(File.Create("Palette.ico"))) {
            b.Write((short)0);b.Write((short)1);b.Write((short)sizes.Length);
            int offset=6+sizes.Length*16;
            for(int i=0;i<sizes.Length;i++) {
                int n=sizes[i];
                b.Write((byte)n); b.Write((byte)n); b.Write((short)0); b.Write((short)1);b.Write((short)32);
                b.Write(images[i].Length); b.Write(offset);offset+=images[i].Length;
            }
            foreach(var img in images) b.Write(img);
        }
    }
}
