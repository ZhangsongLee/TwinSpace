using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace TwinSpace
{
    // For the specific PowerToys profile in KeyLabels. The ordinary RegisterHotKey
    // handler cannot see a physical Ctrl which has been mapped to Caps Lock.
    // Keep only modifier/arrow flags; never buffer, log or translate typed text.
    sealed class LeftShortcut : IDisposable
    {
        public const int SwitchMessage=0x8000+113;
        const int WH_KEYBOARD_LL=13, WM_QUIT=0x12;
        const int LCtrl=0xa2, RCtrl=0xa3, LAlt=0xa4, LWin=0x5b, RWin=0x5c, Caps=20, Left=0x25, Right=0x27;
        const int Injected=0x10, KeyUp=0x80, Space=0x20;
        readonly IntPtr destination;
        readonly Thread pump;
        readonly ManualResetEvent ready=new ManualResetEvent(false);
        readonly Callback callback;
        uint threadId;
        IntPtr hook;
        bool ctrl,alt,win,rightCtrl,rightWin,caps,used,leftHeld,rightHeld,spaceHeld;
        public readonly bool PowerToys,Arrows,Overview;
#if CHECKS
        public int TestSpaceDown,TestSpaceSent,TestWinDown,TestCapsDown;
        bool testingSpace;
        internal bool TestOverview(bool mapped)
        {
            if(!Overview)return false;
            testingSpace=true;
            int key=mapped?Caps:LWin;
            try {
                Handle(key,true);
                bool down=Handle(Space,true);
                bool repeated=Handle(Space,true);
                bool up=Handle(Space,false);
                Handle(key,false);
                return down&&repeated&&up&&!Handle(Space,true)&&!Handle(Space,false);
            } finally {testingSpace=false;}
        }
#endif
        readonly object snapLock=new object();
        System.Threading.Timer pendingSnap;
        IntPtr snapWindow;
        int snapArrow;
        DateTime expire;
        volatile bool closing;
        public bool Enabled {get{return !closing && hook!=IntPtr.Zero;}}

        delegate IntPtr Callback(int code,IntPtr message,IntPtr data);
        [DllImport("user32.dll",SetLastError=true)] static extern IntPtr SetWindowsHookEx(int kind,Callback cb,IntPtr module,uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr handle);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook,int code,IntPtr wParam,IntPtr lParam);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window,int msg,IntPtr w,IntPtr l);
        [DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread,int msg,IntPtr w,IntPtr l);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] static extern bool PeekMessage(out MSG message,IntPtr hwnd,uint first,uint last,uint remove);
        [DllImport("user32.dll")] static extern int GetMessage(out MSG message,IntPtr hwnd,uint first,uint last);
        [DllImport("user32.dll")] static extern uint SendInput(uint count,KeyInput[] keys,int size);
        [StructLayout(LayoutKind.Sequential)]
        struct MSG {public IntPtr hwnd;public uint message;public IntPtr wParam,lParam;public uint time;public int x,y;public uint reserved;}
        [StructLayout(LayoutKind.Explicit,Size=40)]
        struct KeyInput {
            [FieldOffset(0)] public uint type;
            [FieldOffset(8)] public ushort vk;
            [FieldOffset(10)] public ushort scan;
            [FieldOffset(12)] public uint flags;
        }
        // PowerToys processes this one fixed Ctrl tap according to the existing profile.
        static readonly KeyInput[] tap={
            new KeyInput{type=1,vk=LCtrl,scan=29},
            new KeyInput{type=1,vk=LCtrl,scan=29,flags=2}
        };

        public LeftShortcut(IntPtr target,bool powerToys,bool arrows,bool overview)
        {
            PowerToys=powerToys;Arrows=arrows;Overview=overview;
            destination=target;callback=OnShortcut;
            pump=new Thread(Run){IsBackground=true,Name="TwinSpace left shortcut"};
            pump.Start();ready.WaitOne();
        }
        void Run()
        {
            MSG msg;
            threadId=GetCurrentThreadId();
            PeekMessage(out msg,IntPtr.Zero,0,0,0);
            try {hook=SetWindowsHookEx(WH_KEYBOARD_LL,callback,GetModuleHandle(null),0);}
            finally {ready.Set();}
            if(hook==IntPtr.Zero)return;
            try {
                // The low-level callback is delivered by GetMessage on this thread.
                while(GetMessage(out msg,IntPtr.Zero,0,0)>0) {}
            } finally {UnhookWindowsHookEx(hook);hook=IntPtr.Zero;}
        }
        static bool IsSource(IntPtr data,int flags)
        {
            if((flags&Injected)==0)return true;
#if CHECKS
            // Only a test build can route the marked QA key sequence through this path.
            return Marshal.ReadIntPtr(data,16)==new IntPtr(0x54535141);
#else
            return false;
#endif
        }
        internal enum ArrowAction {Pass,Switch,Snap}
        internal static ArrowAction Route(bool profile,bool lc,bool rc,bool la,bool lw,bool rw,bool cap,bool extra)
        {
            if(extra)return ArrowAction.Pass;
            // Accept both the printed Win key and the profile's mapped Win key.
            int windows=(lw?1:0)+(rw?1:0)+(cap && profile?1:0);
            if(windows!=1)return ArrowAction.Pass;
            // Alt + physical left Win means Ctrl + Alt on this profile. Leave it alone.
            if(la && (!profile || lw))return ArrowAction.Pass;
            int controls=(lc?1:0)+(rc?1:0)+(la?1:0);
            return controls==0?ArrowAction.Switch:controls==1?ArrowAction.Snap:ArrowAction.Pass;
        }
        static KeyInput Stroke(int vk,int scan,bool up,bool ext)
        {
            return new KeyInput{type=1,vk=(ushort)vk,scan=(ushort)scan,flags=(up?2u:0u)|(ext?1u:0u)};
        }
        static readonly KeyInput[] mask={Stroke(0xe8,0,false,false),Stroke(0xe8,0,true,false)};
        void ScheduleSnap(IntPtr target,int arrow)
        {
            // Do not send Win+Arrow while Ctrl is still down. That would invoke
            // the Windows virtual desktop shortcut. Never snap a newly focused app.
            lock(snapLock) {
                if(closing)return;
                snapWindow=target;snapArrow=arrow;expire=DateTime.UtcNow.AddSeconds(5);
                if(pendingSnap==null)pendingSnap=new System.Threading.Timer(TrySnap,null,-1,-1);
                pendingSnap.Change(16,-1);
            }
        }
        static bool ModifiersDown()
        {
            return GetAsyncKeyState(0x11)<0 || GetAsyncKeyState(0x12)<0 ||
                GetAsyncKeyState(0x10)<0 || GetAsyncKeyState(LWin)<0 || GetAsyncKeyState(RWin)<0;
        }
        void TrySnap(object state)
        {
            int arrow;IntPtr target;
            lock(snapLock) {
                if(closing || snapWindow==IntPtr.Zero || DateTime.UtcNow>=expire || Win.GetForegroundWindow()!=snapWindow)return;
                if(ModifiersDown()) {pendingSnap.Change(15,-1);return;}
                arrow=snapArrow;target=snapWindow;snapWindow=IntPtr.Zero;
            }
            // Right Win is not remapped by this profile. Injected strokes are
            // ignored by this hook, so Windows receives its original Snap gesture.
            int scan=arrow==Left?0x4b:0x4d;
            var chord=new[]{Stroke(RWin,0x5c,false,true),Stroke(arrow,scan,false,true),
                Stroke(arrow,scan,true,true),Stroke(RWin,0x5c,true,true)};
            if(!closing && !ModifiersDown() && Win.GetForegroundWindow()==target)SendInput(4,chord,40);
        }
        IntPtr OnShortcut(int code,IntPtr msg,IntPtr data)
        {
            if(code==0 && !closing) {
                int k=Marshal.ReadInt32(data);
                if(k==LCtrl || k==RCtrl || k==LAlt || k==LWin || k==RWin || k==Caps ||
                   (Arrows&&(k==Left || k==Right)) || (Overview && k==Space)) {
                    int flags=Marshal.ReadInt32(data,8);
#if CHECKS
                    if(Marshal.ReadIntPtr(data,16)==new IntPtr(0x54535141) && (flags&KeyUp)==0){
                        if(k==Space)TestSpaceDown++;
                        if(k==LWin)TestWinDown++;
                        if(k==Caps)TestCapsDown++;
                    }
#endif
                    if(IsSource(data,flags) && Marshal.ReadInt32(data,4)<=0xff &&
                       Handle(k,(flags&KeyUp)==0)) return new IntPtr(1);
                }
            }
            return CallNextHookEx(hook,code,msg,data);
        }
        bool Handle(int k,bool down)
        {
            if(k==LAlt){alt=down;return false;}
            if(k==LWin){win=down;return false;}
            if(k==RWin){rightWin=down;return false;}
            if(k==RCtrl){rightCtrl=down;return false;}
            if(k==Caps){caps=down;return false;}
            if(k==LCtrl) {
                if(!PowerToys || !Arrows){ctrl=down;return false;}
                if(down) {
                    if(!ctrl) {ctrl=true;used=false;}
                    return true;
                }
                if(!ctrl)return false;
                ctrl=false;
                // A used chord must never send the profile's Caps Lock action.
                if(!used)SendInput(2,tap,40);
                used=false;
                return true;
            }
            if(k==Space) {
                if(!down) {bool was=spaceHeld;spaceHeld=false;return was;}
                if(spaceHeld)return true;
                if(!win&&!rightWin&&!(PowerToys&&caps))return false;
                if(Route(PowerToys,ctrl,rightCtrl,alt,win,rightWin,caps,
                    GetAsyncKeyState(0x10)<0 || GetAsyncKeyState(0xa5)<0)!=ArrowAction.Switch)return false;
#if CHECKS
                if(!testingSpace)
#endif
                SendInput(2,mask,40);
                spaceHeld=PostMessage(destination,SwitchMessage,new IntPtr(1),IntPtr.Zero);
#if CHECKS
                if(spaceHeld)TestSpaceSent++;
#endif
                return spaceHeld;
            }
            bool held=k==Left?leftHeld:rightHeld;
            if(!down) {
                if(k==Left)leftHeld=false;else rightHeld=false;
                return held;
            }
            if(held)return true;
            var action=Route(PowerToys,ctrl,rightCtrl,alt,win,rightWin,caps,
                GetAsyncKeyState(0x10)<0 || GetAsyncKeyState(0xa5)<0);
            if(action==ArrowAction.Pass) {
                if(PowerToys && ctrl && alt)used=true;
                return false;
            }
            // The shell must not mistake the intercepted chord for a solo Win/Alt tap.
            SendInput(2,mask,40);
            if(action==ArrowAction.Snap)ScheduleSnap(Win.GetForegroundWindow(),k);
            else if(!PostMessage(destination,SwitchMessage,new IntPtr(k==Left?2:3),IntPtr.Zero))return false;
            if(ctrl)used=true;
            if(k==Left)leftHeld=true;else rightHeld=true;
            return true;
        }
        public void Dispose()
        {
            if(closing)return;
            closing=true;
            lock(snapLock){if(pendingSnap!=null)pendingSnap.Dispose();}
            if(pump.IsAlive){PostThreadMessage(threadId,WM_QUIT,IntPtr.Zero,IntPtr.Zero);pump.Join(1200);}
            ready.Dispose();
        }
    }
}
