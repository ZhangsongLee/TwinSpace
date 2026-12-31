using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace TwinSpace
{
    // Event delivery is out of process. Only act on the latest foreground HWND,
    // after leaving the accessibility callback and letting the restore finish.
    sealed class ForegroundWatch : IDisposable
    {
        delegate void Event(IntPtr hook,uint kind,IntPtr h,int obj,int child,uint thread,uint time);
        [DllImport("user32")] static extern IntPtr SetWinEventHook(uint lo,uint hi,IntPtr lib,Event fn,uint pid,uint tid,uint flags);
        [DllImport("user32")] static extern bool UnhookWinEvent(IntPtr hook);
        readonly Timer settle=new Timer {Interval=35};
        readonly Event listen;
        readonly IntPtr token;
        public ForegroundWatch(Action<IntPtr> activate)
        {
            settle.Tick+=delegate {settle.Stop();activate(Win.ForegroundRoot());};
            listen=delegate {settle.Stop();settle.Start();};
            token=SetWinEventHook(3,3,IntPtr.Zero,listen,0,0,2);
        }
        public void Dispose(){if(token!=IntPtr.Zero)UnhookWinEvent(token);settle.Dispose();}
    }

    // A short-lived, click-through cover for just one monitor's work area.
    // The real windows switch once, without moving their frames across monitors.
    sealed class Slide : NativeWindow,IDisposable
    {
        [DllImport("user32")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32")] static extern int ReleaseDC(IntPtr h,IntPtr dc);
        [DllImport("user32")] static extern bool SetLayeredWindowAttributes(IntPtr h,uint key,byte alpha,uint flags);
        [DllImport("user32")] static extern bool SetWindowDisplayAffinity(IntPtr h,uint mode);
        [DllImport("user32")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
        [DllImport("user32")] static extern bool ValidateRect(IntPtr h,IntPtr r);
        [DllImport("user32")] static extern int SetWindowRgn(IntPtr h,IntPtr r,bool redraw);
        [DllImport("gdi32")] static extern IntPtr CreateRectRgn(int l,int t,int r,int b);
        [DllImport("gdi32")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc,int w,int h);
        [DllImport("gdi32")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
        [DllImport("gdi32")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32")] static extern bool BitBlt(IntPtr dest,int x,int y,int w,int h,IntPtr src,int sx,int sy,int op);
        [DllImport("dwmapi")] static extern int DwmFlush();
        [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr h,int attr,ref int value,int size);
        const int Copy=0x00CC0020;
        sealed class Frame : IDisposable
        {
            IntPtr bitmap,original;
            public IntPtr DC;
            public bool Grab(Rectangle area)
            {
                var screen=GetDC(IntPtr.Zero);
                if(screen==IntPtr.Zero)return false;
                try {
                    DC=CreateCompatibleDC(screen);
                    if(DC==IntPtr.Zero)return false;
                    bitmap=CreateCompatibleBitmap(screen,area.Width,area.Height);
                    if(bitmap==IntPtr.Zero)return false;
                    original=SelectObject(DC,bitmap);
                    return original!=IntPtr.Zero && BitBlt(DC,0,0,area.Width,area.Height,screen,area.Left,area.Top,Copy|0x40000000);
                } finally {ReleaseDC(IntPtr.Zero,screen);}
            }
            public void Dispose()
            {
                if(original!=IntPtr.Zero)SelectObject(DC,original);
                if(bitmap!=IntPtr.Zero)DeleteObject(bitmap);
                if(DC!=IntPtr.Zero)DeleteDC(DC);
                original=bitmap=DC=IntPtr.Zero;
            }
        }
        readonly Frame from=new Frame(),to=new Frame();
        readonly Timer timer=new Timer {Interval=12};
        readonly Stopwatch clock=new Stopwatch();
        readonly int direction;
        readonly Rectangle Bounds;
        int Width {get{return Bounds.Width;}}
        int Height {get{return Bounds.Height;}}
        public bool IsDisposed {get;private set;}
        public event EventHandler FormClosed;
        bool twoFrames;
        int moved;
        public int Frames {get;private set;}
        public bool Paired {get;private set;}
#if CHECKS
        [DllImport("gdi32")] static extern uint GetPixel(IntPtr dc,int x,int y);
        public uint InitialPixel {get;private set;}
        public uint TargetPixel {get;private set;}
        public bool SampledBoth {get;private set;}
#endif
        public Slide(Rectangle area,int dir)
        {
            direction=dir<0?-1:1;
            Bounds=area;
            timer.Tick+=delegate {try {Step();} catch {Close();}};
        }
        public bool Cover()
        {
            if(Width<64||Height<64||Width*(long)Height>18000000||!from.Grab(Bounds))return false;
#if CHECKS
            InitialPixel=GetPixel(from.DC,32,32);
#endif
            CreateHandle(new CreateParams { Caption="TwinSpace Slide",Style=unchecked((int)0x80000000),
                ExStyle=0x080800a8,X=Bounds.Left,Y=Bounds.Top,Width=Width,Height=Height });
            int off=1;
            DwmSetWindowAttribute(Handle,3,ref off,4);
            if(!SetLayeredWindowAttributes(Handle,0,255,2))return false;
            // Exclude our own overlay when reading the incoming desktop. Older
            // systems instead reveal the live destination behind the moving edge.
            int build;
            var version=Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion","CurrentBuildNumber","");
            twoFrames=int.TryParse(version as string,out build)&&build>=19041&&SetWindowDisplayAffinity(Handle,17);
            if(!SetWindowPos(Handle,new IntPtr(-1),Bounds.Left,Bounds.Top,Width,Height,0x50))return false;
            Render();DwmFlush();
            return Win.IsWindowVisible(Handle);
        }
        public void Begin(){clock.Restart();timer.Start();}
        void Step()
        {
            if(!Paired && moved==0 && twoFrames) {
                if(clock.ElapsedMilliseconds<26)return;
                DwmFlush();
                Paired=twoFrames=to.Grab(Bounds);
#if CHECKS
                if(Paired)TargetPixel=GetPixel(to.DC,32,32);
#endif
                clock.Restart();
            }
            double t=Math.Min(1.0,clock.Elapsed.TotalMilliseconds/245.0);
            if(t>=1) {Close();return;}
            // Smooth acceleration and a longer ease out.
            double a=1-t;
            int dx=(int)Math.Round(Width*(1-a*a*a*(1+3*t)));
            if(dx==moved)return;
            moved=dx;
            if(!twoFrames) {
                int x=direction>0?0:moved;
                var r=CreateRectRgn(x,0,x+Width-moved,Height);
                if(SetWindowRgn(Handle,r,false)==0)DeleteObject(r);
            }
            Render();Frames++;
        }
        protected override void WndProc(ref Message m)
        {
            if(m.Msg==0x14){m.Result=new IntPtr(1);return;}
            if(m.Msg==0x0f){ValidateRect(Handle,IntPtr.Zero);Render();return;}
            base.WndProc(ref m);
        }
        void Render()
        {
            if(IsDisposed||from.DC==IntPtr.Zero)return;
            var dc=GetDC(Handle);if(dc==IntPtr.Zero)return;
            try {
                int remaining=Width-moved;
                if(remaining>0)BitBlt(dc,direction>0?0:moved,0,remaining,Height,from.DC,direction>0?moved:0,0,Copy);
                if(Paired && moved>0)BitBlt(dc,direction>0?remaining:0,0,moved,Height,to.DC,direction>0?0:remaining,0,Copy);
                if(Paired && moved>4 && remaining>4) {
                    int seam=direction>0?remaining:moved;
                    BitBlt(dc,seam-2,0,4,Height,IntPtr.Zero,0,0,0x42);
                }
#if CHECKS
                if(Paired && moved>20 && remaining>20 && GetPixel(dc,direction>0?10:Width-10,30)==InitialPixel &&
                   GetPixel(dc,direction>0?Width-10:10,30)==TargetPixel)SampledBoth=true;
#endif
            } finally {ReleaseDC(Handle,dc);}
        }
        void Close()
        {
            Dispose();if(FormClosed!=null)FormClosed(this,EventArgs.Empty);
        }
        public void Dispose()
        {
            if(IsDisposed)return;
            IsDisposed=true;timer.Dispose();
            if(Handle!=IntPtr.Zero)DestroyHandle();
            from.Dispose();to.Dispose();
        }
    }
}
