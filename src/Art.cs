using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;
using System.IO;
namespace TwinSpace
{
    static class Art
    {
        public static Color C(int rgb) { return Color.FromArgb(unchecked((int)0xff000000)|rgb); }
        public static Color Fade(Color c,int a){return Color.FromArgb(a,c);}
        public static readonly Color White=C(0xf4f7fe), Soft=C(0xb5c2da), Muted=C(0x98a9c6), Blue=C(0x8ad9ff), Dark=C(0x0c1426);
        public static Rectangle Pad(Rectangle r,int p){r.Inflate(-p,-p);return r;}
        public static GraphicsPath Curve(Rectangle r,int radius)
        {
            var path=new GraphicsPath();
            int d=Math.Min(2*radius,Math.Min(r.Width,r.Height));
            if(d<2) {path.AddRectangle(r);return path;}
            path.AddArc(r.Left,r.Top,d,d,180,90);
            path.AddArc(r.Right-d,r.Top,d,d,270,90);
            path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);
            path.AddArc(r.Left,r.Bottom-d,d,d,90,90);
            path.CloseFigure();return path;
        }
        public static void Box(Graphics g,Rectangle r,int rad,Color fill,Color border,int width)
        {
            if(r.Width<=0 || r.Height<=0) return;
            using(var path=Curve(r,rad)) {
                if(fill.A!=0) using(var b=new SolidBrush(fill))g.FillPath(b,path);
                if(border.A!=0) using(var pen=new Pen(border,width))g.DrawPath(pen,path);
            }
        }
        public static void Fill(Graphics g,Rectangle r,int rad,Color color){Box(g,r,rad,color,Color.Transparent,1);}
        public static void Text(Graphics g,string s,Rectangle r,float size,Color c,bool bold,bool center)
        {
            if(r.Width<2 || r.Height<2) return;
            using(var font=new Font("Microsoft YaHei UI",Math.Max(size,9),bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))
                TextRenderer.DrawText(g,s,font,r,c,TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|
                    TextFormatFlags.EndEllipsis|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|
                    (center?TextFormatFlags.HorizontalCenter:TextFormatFlags.Left));
        }
        static readonly int[,] palettes={
            {0x163662,0x6ddfff,0x226ac9,0x37c6ca},
            {0x35185c,0xebaafc,0x7164ea,0xed81c2},
            {0x073d50,0x97f2de,0x0c948e,0x49ccd8},
            {0x592748,0xffcda3,0xc34a74,0xff9365},
            {0x241b61,0xbbadff,0x5449bf,0x6aaaf2},
            {0x293554,0xc1deff,0x4370a5,0x7accda}
        };
        public static Color Accent(int n){ return C(palettes[n%6,1]); }
        public static void Scene(Graphics g,Rectangle r,int radius,int index)
        {
            if(r.Width<2 || r.Height<2)return;
            int n=index%6; var state=g.Save();
            using(var clip=Curve(r,radius)) {
                g.SetClip(clip,CombineMode.Intersect);
                using(var b=new LinearGradientBrush(r,C(palettes[n,0]),C(palettes[n,3]),33f))
                    g.FillRectangle(b,r);
                g.TranslateTransform(r.X,r.Y);
                g.ScaleTransform(r.Width/200f,r.Height/100f);
                if(n%2!=0){g.TranslateTransform(200,0);g.ScaleTransform(-1,1);}
                // Curved, overlapping bands of light at desktop-thumbnail scale.
                for(int i=0;i<4;i++) {
                    float y=13*i-20+6*(n%3);
                    using(var sweep=new GraphicsPath()){
                        sweep.AddBezier(-10,96+y,82,126+y,114,-14+y,216,-8+y);
                        sweep.AddLine(216,128,-10,128);sweep.CloseFigure();
                        using(var brush=new LinearGradientBrush(new Rectangle(0,-8,200,120),
                            C(palettes[n,0]),C(palettes[n,2]),50f)) {
                            brush.InterpolationColors=new ColorBlend{Positions=new[]{0f,.38f,.61f,1f},
                                Colors=new[]{C(palettes[n,0]),i%2==0?C(palettes[n,2]):C(palettes[n,3]),
                                    i==1?Accent(n):C(palettes[n,2]),C(palettes[n,0])}};
                            g.FillPath(brush,sweep);
                        }
                        using(var pen=new Pen(Fade(White,90-i*15),.85f))g.DrawPath(pen,sweep);
                    }
                }
            }
            g.Restore(state);
        }
        public static void Glow(Graphics g,Rectangle r,Color color)
        {
            using(var path=new GraphicsPath()) {
                path.AddEllipse(r);
                using(var b=new PathGradientBrush(path)){
                    b.CenterColor=color;b.SurroundColors=new[]{Fade(color,0)};g.FillEllipse(b,r);
                }
            }
        }
        public static void Back(Graphics g,Rectangle r)
        {
            using(var b=new LinearGradientBrush(r,C(0x202938),C(0x10151f),110f)) g.FillRectangle(b,r);
            Glow(g,new Rectangle(-r.Width/4,-r.Height*2/3,r.Width,r.Height*3/2),Fade(C(0x6098c0),74));
            Glow(g,new Rectangle(r.Width/2,0,r.Width,r.Height*3/2),Fade(C(0x8f7eb8),63));
        }
        public static Bitmap Glass(Rectangle area)
        {
            // Keep only a strongly blurred tint behind the UI. No screen data is written out.
            var target=new Bitmap(area.Width,area.Height,PixelFormat.Format32bppRgb);
            try {
                using(var g=Graphics.FromImage(target))
                using(var small=new Bitmap(Math.Max(10,area.Width/32),Math.Max(8,area.Height/32))) {
                    g.CopyFromScreen(area.Location,Point.Empty,area.Size);
                    using(var down=Graphics.FromImage(small)) {
                        down.InterpolationMode=InterpolationMode.HighQualityBilinear;
                        down.DrawImage(target,new Rectangle(Point.Empty,small.Size));
                    }
                    g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    g.DrawImage(small,new Rectangle(-12,-12,area.Width+24,area.Height+24));
                    using(var tint=new LinearGradientBrush(new Rectangle(Point.Empty,area.Size),
                        Fade(C(0x101b2e),186),Fade(C(0x090d17),218),75f))
                        g.FillRectangle(tint,new Rectangle(Point.Empty,area.Size));
                }
                return target;
            } catch {target.Dispose();return null;}
        }
        public static void Logo(Graphics g,Rectangle r)
        {
            var state=g.Save();
            g.TranslateTransform(r.X,r.Y);g.ScaleTransform(r.Width/100f,r.Height/100f);
            using(var path=Curve(new Rectangle(1,1,98,98),24))
            using(var b=new LinearGradientBrush(new Rectangle(0,0,100,100),C(0x5ad8fc),C(0x5241e9),56f))
                g.FillPath(b,path);
            Fill(g,new Rectangle(15,22,52,42),9,C(0xfafcff));
            Fill(g,new Rectangle(30,34,58,48),11,C(0x3d68da));
            Fill(g,new Rectangle(35,39,48,38),7,C(0xabedff));
            g.Restore(state);
        }
#if ICON
        public static void Main(string[] args)
        {
            int[] sizes={16,24,32,48,64,128,256};
            using(var file=new BinaryWriter(File.Create(args[0]))) {
                file.Write((short)0);file.Write((short)1);file.Write((short)sizes.Length);
                var blobs=new System.Collections.Generic.List<byte[]>();
                int start=6+16*sizes.Length;
                foreach(int size in sizes) {
                    using(var bmp=new Bitmap(size,size))
                    using(var g=Graphics.FromImage(bmp))
                    using(var ms=new MemoryStream()) {
                        g.SmoothingMode=SmoothingMode.AntiAlias;Logo(g,new Rectangle(0,0,size,size));
                        bmp.Save(ms,ImageFormat.Png); var bytes=ms.ToArray();blobs.Add(bytes);
                        file.Write((byte)size);file.Write((byte)size);file.Write((short)0);file.Write((short)1);file.Write((short)32);
                        file.Write(bytes.Length);file.Write(start);start+=bytes.Length;
                    }
                }
                foreach(var bytes in blobs)file.Write(bytes);
            }
        }
#endif
    }
}
