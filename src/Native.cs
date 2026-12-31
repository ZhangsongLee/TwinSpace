using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace TwinSpace
{
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B")]
    interface IVirtualDesktopManager
    {
        [PreserveSig] int IsWindowOnCurrentVirtualDesktop(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] out bool current);
        [PreserveSig] int GetWindowDesktopId(IntPtr hwnd, out Guid id);
        [PreserveSig] int MoveWindowToDesktop(IntPtr hwnd, ref Guid id);
    }

    static partial class Win
    {
        public delegate bool EnumProc(IntPtr h, IntPtr data);
        public static readonly int Pid = Process.GetCurrentProcess().Id;
        public static string Marker = "TwinSpace.hidden.28f6ccfe";
        public static string Instance = @"Local\TwinSpace.28f6ccfe";
        static IVirtualDesktopManager vd;
        [StructLayout(LayoutKind.Sequential)]
        public struct R
        {
            public int left,top,right,bottom;
            public R(Rectangle r) { left=r.Left; top=r.Top; right=r.Right; bottom=r.Bottom; }
            public Rectangle Rect { get { return Rectangle.FromLTRB(left,top,right,bottom); } }
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Placement
        {
            public int length,flags,showCmd;
            public Point min,max;
            public R normal;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Thumb
        {
            public uint flags;
            public R dest, source;
            public byte opacity;
            public int visible, client;
        }

        [DllImport("user32")] public static extern bool SetProcessDpiAwarenessContext(IntPtr context);
        [DllImport("user32")] public static extern bool SetProcessDPIAware();
        [DllImport("user32")] public static extern bool EnumWindows(EnumProc cb,IntPtr data);
        [DllImport("user32")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32")] public static extern bool IsWindowEnabled(IntPtr h);
        [DllImport("user32")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32")] public static extern bool IsZoomed(IntPtr h);
        [DllImport("user32")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] static extern IntPtr GetAncestor(IntPtr h,uint kind);
        public static IntPtr ForegroundRoot(){var h=GetForegroundWindow();var root=GetAncestor(h,3);return root==IntPtr.Zero?h:root;}
        [DllImport("user32")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32")] public static extern IntPtr GetLastActivePopup(IntPtr h);
        [DllImport("user32")] public static extern IntPtr GetWindow(IntPtr h,int command);
        [DllImport("user32")] public static extern int GetWindowLong(IntPtr h,int index);
        [DllImport("user32")] public static extern uint GetWindowThreadProcessId(IntPtr h,out int id);
        [DllImport("user32")] public static extern bool GetWindowRect(IntPtr h,out R r);
        [DllImport("user32")] static extern bool GetWindowPlacement(IntPtr h,ref Placement p);
        [DllImport("user32")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
        [DllImport("user32")] public static extern bool ShowWindowAsync(IntPtr h,int cmd);
        [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,StringBuilder text,int len);
        [DllImport("user32",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,StringBuilder text,int len);
        [DllImport("user32",CharSet=CharSet.Unicode)] static extern bool SetProp(IntPtr h,string key,IntPtr value);
        [DllImport("user32",CharSet=CharSet.Unicode)] static extern IntPtr GetProp(IntPtr h,string key);
        [DllImport("user32",CharSet=CharSet.Unicode)] static extern IntPtr RemoveProp(IntPtr h,string key);
        [DllImport("user32")] public static extern bool RegisterHotKey(IntPtr h,int id,uint mods,Keys vk);
        [DllImport("user32")] public static extern bool UnregisterHotKey(IntPtr h,int id);
        [StructLayout(LayoutKind.Sequential)]
        struct RawDevice
        {
            public ushort page,usage;
            public uint flags;
            public IntPtr target;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct MousePacket
        {
            public uint type,size;
            public IntPtr device,param;
            public uint motion;
            public ushort buttons,buttonData;
            public uint raw;
            public int x,y;
            public uint extra;
        }
        [DllImport("user32")] static extern bool RegisterRawInputDevices(ref RawDevice device,uint count,uint size);
        [DllImport("user32")] static extern uint GetRawInputData(IntPtr input,uint command,out MousePacket packet,ref uint size,uint header);
        // Only while the overview is on screen. Observe button-down even on
        // non-activating surfaces without consuming the click or capturing the mouse.
        public static bool WatchClicks(IntPtr window)
        {
            var d=new RawDevice {page=1,usage=2,target=window,flags=window==IntPtr.Zero?1u:0x100u};
            return RegisterRawInputDevices(ref d,1,(uint)Marshal.SizeOf(d));
        }
        public static bool MousePressed(IntPtr input)
        {
            MousePacket data;
            uint bytes=(uint)Marshal.SizeOf(typeof(MousePacket));
            return GetRawInputData(input,0x10000003,out data,ref bytes,(uint)(8+2*IntPtr.Size))==bytes &&
                data.type==0 && (data.buttons & 0x15)!=0;
        }
        [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr h,int attr,out int value,int size);
        [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(IntPtr h,int attr,ref int value,int size);
        [DllImport("dwmapi")] static extern int DwmRegisterThumbnail(IntPtr dest,IntPtr src,out IntPtr id);
        [DllImport("dwmapi")] static extern int DwmQueryThumbnailSourceSize(IntPtr id,out Size size);
        [DllImport("dwmapi")] static extern int DwmUpdateThumbnailProperties(IntPtr id,ref Thumb props);
        [DllImport("dwmapi")] public static extern int DwmUnregisterThumbnail(IntPtr id);
        [DllImport("kernel32")] static extern IntPtr OpenProcess(int access,bool inherit,int pid);
        [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32",CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h,int flags,StringBuilder path,ref int size);

        public static void Dpi()
        {
            try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { SetProcessDPIAware(); }
            try { vd=(IVirtualDesktopManager)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A"))); } catch {}
        }
        public static string Desktop()
        {
            try {
                var bytes=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops","CurrentVirtualDesktop",null) as byte[];
                if(bytes!=null && bytes.Length==16) return new Guid(bytes).ToString();
            } catch {}
            return "";
        }
        public static bool OnDesktop(IntPtr h)
        {
            int cloak;
            if(DwmGetWindowAttribute(h,14,out cloak,4)==0 && cloak!=0) return false;
            try { bool current; if(vd!=null && vd.IsWindowOnCurrentVirtualDesktop(h,out current)==0) return current; } catch {}
            return true;
        }
        public static int Owner(IntPtr h) { int id; GetWindowThreadProcessId(h,out id); return id; }
        public static string Title(IntPtr h) { var b=new StringBuilder(512); GetWindowText(h,b,b.Capacity); return b.ToString().Trim(); }
        public static string Class(IntPtr h) { var b=new StringBuilder(128); GetClassName(h,b,b.Capacity); return b.ToString(); }
        public static string Image(int pid)
        {
            IntPtr p=OpenProcess(0x1000,false,pid);
            if(p==IntPtr.Zero) return "";
            try { int n=2048; var b=new StringBuilder(n); return QueryFullProcessImageName(p,0,b,ref n)?b.ToString():""; }
            finally { CloseHandle(p); }
        }
        public static List<IntPtr> Windows()
        {
            var result=new List<IntPtr>();
            EnumWindows(delegate(IntPtr h,IntPtr d){result.Add(h);return true;},IntPtr.Zero);
            return result;
        }
        static readonly HashSet<string> ignore = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "Progman","WorkerW","Shell_TrayWnd","Shell_SecondaryTrayWnd","Windows.UI.Core.CoreWindow",
            "XamlExplorerHostIslandWindow","MultitaskingViewFrame","TaskSwitcherWnd","NotifyIconOverflowWindow",
            "tooltips_class32","ApplicationManager_ImmersiveShellWindow","SysShadow","DV2ControlHost","ForegroundStaging",
            "Windows.UI.Input.InputSite.WindowClass","#32768","Button","Shell_InputSwitchTopLevelWindow","TaskListThumbnailWnd"
        };
        public static bool Candidate(IntPtr h)
        {
            if(!IsWindowVisible(h) || Owner(h)==Pid) return false;
            int ex=GetWindowLong(h,-20), s=GetWindowLong(h,-16);
            if((ex & (0x80 | 0x08000000))!=0 || (s&0x40000000)!=0) return false;
            if(GetWindow(h,4)!=IntPtr.Zero && (ex&0x40000)==0) return false;
            R r;
            if(!IsIconic(h) && (!GetWindowRect(h,out r) || r.Rect.Width<75 || r.Rect.Height<46)) return false;
            return !ignore.Contains(Class(h)) && Title(h).Length!=0 && OnDesktop(h);
        }
        public static bool Blocked(string exe,string cls)
        {
            switch(exe.ToLowerInvariant()) {
                case "explorer.exe": return cls!="CabinetWClass" && cls!="ExploreWClass";
                case "shellexperiencehost.exe":case "sihost.exe":case "shellhost.exe":case "textinputhost.exe":
                case "lockapp.exe": case "startmenuexperiencehost.exe":case "searchhost.exe":case "widgets.exe":
                case "searchapp.exe": case "dwm.exe": case "logonui.exe":case "twinspace.exe":case "":return true;
                default:return false;
            }
        }
        const uint Keep = 0x0010|0x0004|0x0200|0x4000; // no activate, no z changes, async across queues
        const int NoTransitions=3; // DWMWA_TRANSITIONS_FORCEDISABLED
        static readonly Dictionary<IntPtr,DateTime> quietUntil=new Dictionary<IntPtr,DateTime>();
        static System.Windows.Forms.Timer release;
        static string MotionTag {get{return Marker+".motion";}}
        static void Quiet(IntPtr h)
        {
            if(GetProp(h,MotionTag)!=new IntPtr(Pid)) {
                int prior=0;
                if(DwmGetWindowAttribute(h,NoTransitions,out prior,4)==0 && prior!=0)return;
                if(!SetProp(h,MotionTag,new IntPtr(Pid)))return;
                int off=1;
                if(DwmSetWindowAttribute(h,NoTransitions,ref off,4)!=0) {RemoveProp(h,MotionTag);return;}
            }
            // SetWindowPos is queued on the app's UI thread. Keep transitions
            // disabled past the compositor frame and extend on rapid re-switches.
            quietUntil[h]=DateTime.UtcNow.AddMilliseconds(145);
            if(release==null) {
                release=new System.Windows.Forms.Timer{Interval=45};
                release.Tick+=delegate {
                    var now=DateTime.UtcNow;
                    foreach(var entry in new List<KeyValuePair<IntPtr,DateTime>>(quietUntil)) {
                        if(entry.Value>now)continue;
                        ResetMotion(entry.Key,Pid);
                        quietUntil.Remove(entry.Key);
                    }
                    if(quietUntil.Count==0)release.Stop();
                };
            }
            if(!release.Enabled)release.Start();
        }
        public static bool MotionPending(IntPtr h){return GetProp(h,MotionTag)!=IntPtr.Zero;}
        static void ResetMotion(IntPtr h,int pid)
        {
            var owner=GetProp(h,MotionTag);
            if(owner==IntPtr.Zero || (pid!=0&&owner!=new IntPtr(pid)))return;
            // Some Windows versions expose attribute 3 as write-only.
            int normal=0;
            if(DwmSetWindowAttribute(h,NoTransitions,ref normal,4)==0)RemoveProp(h,MotionTag);
        }
        static bool Visible(IntPtr h,bool show)
        {
            Quiet(h);
            return SetWindowPos(h,IntPtr.Zero,0,0,0,0,Keep|3u|(show?0x40u:0x80u));
        }
        public static int Tag(IntPtr h) { return (int)GetProp(h,Marker).ToInt64(); }
        static string ParkTag {get{return Marker+".park";}}
        public static void Clear(IntPtr h) {RemoveProp(h,ParkTag);RemoveProp(h,Marker);}
        public static bool HasTaskButton(IntPtr h)
        {
            return (GetWindowLong(h,-16)&0x20000)!=0 && (GetWindowLong(h,-20)&0x80)==0;
        }
        // Explicit independent mode keeps the real taskbar / Alt+Tab entry.
        // Store the user's own state on the HWND so the recovery process knows
        // which windows to restore and which ones the user minimized.
        public static bool Park(IntPtr h,int mode)
        {
            bool marked=Tag(h)==Pid;
            if(!marked && (!IsWindowVisible(h)||!SetProp(h,Marker,new IntPtr(Pid))))return false;
            if(!SetProp(h,ParkTag,new IntPtr(mode))) {if(!marked)Clear(h);return false;}
            Quiet(h);
            if(ShowWindowAsync(h,7))return true;
            RemoveProp(h,ParkTag);
            if(!marked)Clear(h);
            return false;
        }
        static bool Unpark(IntPtr h,int mode)
        {
            Quiet(h);
            if(!ShowWindowAsync(h,mode==2?7:mode==3?3:4))return false;
            RemoveProp(h,ParkTag);
            return true;
        }
        public static bool Hide(IntPtr h)
        {
            // Rapid toggles can arrive before a previous asynchronous reveal takes effect.
            bool queued=Tag(h)==Pid;
            if(!queued && (!IsWindowVisible(h) || !SetProp(h,Marker,new IntPtr(Pid)))) return false;
            if(Visible(h,false)) return true;
            if(!queued) Clear(h);
            return false;
        }
        // Markers live on HWNDs. A destroyed/recycled HWND cannot inherit a recovery marker.
        public static bool Reveal(IntPtr h)
        {
            if(Tag(h)==0) return false;
            int mode=GetProp(h,ParkTag).ToInt32();
            if(mode!=0)return Unpark(h,mode);
            return Visible(h,true);
        }
        public static void Recover(int pid)
        {
            for(int k=0;k<5;k++) {
                bool pending=false;
                foreach(var h in Windows()) {
                    int tag=Tag(h);
                    if(tag==0 || (pid!=0 && tag!=pid)) continue;
                    int mode=GetProp(h,ParkTag).ToInt32();
                    if(mode!=0) {Unpark(h,mode);pending=true;continue;}
                    if(k>0 && IsWindowVisible(h)) { Clear(h); continue; }
                    // Recovery can run in a guard process without a message pump.
                    SetWindowPos(h,IntPtr.Zero,0,0,0,0,Keep|3u|0x40u);
                    pending=true;
                }
                if(!pending) break;
                Thread.Sleep(65);
            }
            foreach(var h in Windows()) ResetMotion(h,pid);
            if(pid==0||pid==Pid) {quietUntil.Clear();if(release!=null)release.Stop();}
        }
        public static void Focus(IntPtr h,bool restoreMinimized=true)
        {
            if(IsIconic(h)){
                if(!restoreMinimized)return;
                ShowWindowAsync(h,9);
            }
            var pop=GetLastActivePopup(h);
            SetForegroundWindow(pop!=IntPtr.Zero && IsWindowVisible(pop)?pop:h);
        }
        public static Rectangle Translate(Rectangle rect,Rectangle a,Rectangle b)
        {
            int w=Math.Min(rect.Width,b.Width), height=Math.Min(rect.Height,b.Height);
            int x=b.X+(int)Math.Round((rect.X-a.X)*b.Width/(double)Math.Max(1,a.Width));
            int y=b.Y+(int)Math.Round((rect.Y-a.Y)*b.Height/(double)Math.Max(1,a.Height));
            return new Rectangle(Math.Max(b.X,Math.Min(b.Right-w,x)),Math.Max(b.Y,Math.Min(b.Bottom-height,y)),w,height);
        }
        public static bool Relocate(IntPtr h, Screen from,Screen to)
        {
            if(from.DeviceName==to.DeviceName) return true;
            if(IsZoomed(h) || IsIconic(h)) {
                var p=new Placement(); p.length=Marshal.SizeOf(p);
                if(!GetWindowPlacement(h,ref p)) return false;
                // rcNormalPosition uses workspace coordinates for ordinary top-level windows.
                var a=new Rectangle(from.Bounds.Location,from.WorkingArea.Size);
                var b=new Rectangle(to.Bounds.Location,to.WorkingArea.Size);
                p.normal=new R(Translate(p.normal.Rect,a,b));
                // A placement update alone can leave the HWND bound to its old monitor.
                // Queue the whole transition on the owner's UI thread in order.
                bool minimized=IsIconic(h), restoreMax=minimized && (p.flags&2)!=0;
                var rect=p.normal.Rect;
                rect.Offset(to.WorkingArea.X-to.Bounds.X,to.WorkingArea.Y-to.Bounds.Y);
                if(!ShowWindowAsync(h,9))return false;
                if(restoreMax)ShowWindowAsync(h,9);
                if(!SetWindowPos(h,IntPtr.Zero,rect.Left,rect.Top,rect.Width,rect.Height,Keep))return false;
                if(!minimized || restoreMax) {
                    if(!ShowWindowAsync(h,3))return false;
                }
                return !minimized || ShowWindowAsync(h,7);
            }
            R r; if(!GetWindowRect(h,out r)) return false;
            var dest=Translate(r.Rect,from.WorkingArea,to.WorkingArea);
            return SetWindowPos(h,IntPtr.Zero,dest.X,dest.Y,dest.Width,dest.Height,Keep);
        }
        public static IntPtr Preview(IntPtr host,IntPtr source,Rectangle bounds)
        {
            IntPtr id;
            if(!IsWindowVisible(source) || DwmRegisterThumbnail(host,source,out id)!=0) return IntPtr.Zero;
            Size size;
            if(DwmQueryThumbnailSourceSize(id,out size)==0 && size.Width>0 && size.Height>0) {
                double ratio=Math.Min((double)bounds.Width/size.Width,(double)bounds.Height/size.Height);
                int w=(int)(size.Width*ratio), height=(int)(size.Height*ratio);
                Thumb p=new Thumb { flags=1|4|8|16,opacity=255,visible=1,client=0,
                    dest=new R(new Rectangle(bounds.X+(bounds.Width-w)/2,bounds.Y+(bounds.Height-height)/2,w,height)) };
                if(DwmUpdateThumbnailProperties(id,ref p)==0) return id;
            }
            DwmUnregisterThumbnail(id);return IntPtr.Zero;
        }
    }
}
