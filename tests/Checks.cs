using System;
using System.Reflection;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Runtime.InteropServices;

namespace TwinSpace
{
    // Tests are compiled into a separate binary. Only test-owned HWNDs pass the allow-list.
    class ProbeForm : Form
    {
        public ProbeForm(string title,int screen)
        {
            Text=title;
            if(title=="TwinSpaceAnimationTest")TopMost=true;
            StartPosition=FormStartPosition.Manual;
            var work=Screen.AllScreens.OrderBy(s=>s.Bounds.X).ElementAt(screen).WorkingArea;
            Bounds=new Rectangle(work.X+80,work.Y+95,Math.Min(580,work.Width-100),Math.Min(380,work.Height-120));
            BackColor=Art.C(0x203345);
            ShowInTaskbar=true;
        }
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override void OnPaint(PaintEventArgs e)
        {
            if(Text=="TwinSpaceAnimationTest"){e.Graphics.Clear(Color.FromArgb(38,94,171));return;}
            Art.Scene(e.Graphics,ClientRectangle,1,1);
            Art.Text(e.Graphics,"TwinSpace   /   "+Text,ClientRectangle,24,Color.White,true,true);
        }
    }
    class TestBoard : Board
    {
        public TestBoard(Spaces m,Display d) : base(m,d) {}
        public void Key(Keys k) {OnKeyDown(new KeyEventArgs(k));}
        public void Wheel(int delta) {OnMouseWheel(new MouseEventArgs(MouseButtons.None,0,10,10,delta));}
        public void TileOptions()
        {
            var tile=Tiles.First(t=>t.Index==0).Rect;
            OnMouseUp(new MouseEventArgs(MouseButtons.Right,1,tile.Left+3,tile.Top+3,0));
        }
        public void Drag(Client w,Display d,int target)
        {
            var card=Cards[w];var t=Tiles.Single(x=>x.Monitor==d&&x.Index==target).Rect;
            OnMouseDown(new MouseEventArgs(MouseButtons.Left,1,card.X+15,card.Y+15,0));
            OnMouseMove(new MouseEventArgs(MouseButtons.Left,1,t.X+5,t.Y+5,0));
            OnMouseUp(new MouseEventArgs(MouseButtons.Left,1,t.X+5,t.Y+5,0));
        }
        public void SaveView(string path,int w,int h)
        {
            Bounds=new Rectangle(0,0,w,h);Reflow();
            using(var b=new Bitmap(w,h)) {
                DrawToBitmap(b,new Rectangle(0,0,w,h));b.Save(path,ImageFormat.Png);
            }
        }
    }
    class ClickProbe : ProbeForm
    {
        public ClickProbe(int screen):base("ClickTarget",screen){}
        protected override void WndProc(ref Message msg)
        {
            if(msg.Msg==0x21){msg.Result=new IntPtr(3);return;} // MA_NOACTIVATE
            base.WndProc(ref msg);
        }
    }
    class Checks
    {
        static List<Process> helpers=new List<Process>();
        static HashSet<IntPtr> handles=new HashSet<IntPtr>();
        static string dir=AppDomain.CurrentDomain.BaseDirectory;
        static void Assert(bool ok,string name)
        {
            if(!ok) throw new Exception("FAIL  "+name);
            Console.WriteLine("PASS  "+name);
        }
        static void Wait(int ms)
        {
            var sw=Stopwatch.StartNew();while(sw.ElapsedMilliseconds<ms){Application.DoEvents();Thread.Sleep(12);}
        }
        static Process Spawn(string arguments)
        {
            var p=Process.Start(new ProcessStartInfo(Application.ExecutablePath,arguments){UseShellExecute=false,CreateNoWindow=true});
            helpers.Add(p);return p;
        }
        static IntPtr Make(int screen,string title)
        {
            var p=Spawn("--probe "+screen+" "+title);
            for(int i=0;i<90;i++) {
                Wait(40);
                var h=Win.Windows().FirstOrDefault(ptr=>Win.Owner(ptr)==p.Id && Win.Title(ptr)==title && Win.IsWindowVisible(ptr));
                if(h!=IntPtr.Zero){handles.Add(h);Wait(90);return h;}
                if(p.HasExited)break;
            }
            throw new Exception("Test window did not start: "+title);
        }
        // Explicit, interactive test. Only the small QA form can receive simulated shortcuts.
        [StructLayout(LayoutKind.Explicit,Size=40)]
        struct TestKey {
            [FieldOffset(0)] public uint type;
            [FieldOffset(8)] public ushort vk;
            [FieldOffset(10)] public ushort scan;
            [FieldOffset(12)] public uint flags;
            [FieldOffset(24)] public IntPtr marker;
        }
        [DllImport("user32")] static extern uint SendInput(uint n,TestKey[] input,int size);
        [DllImport("user32")] static extern uint MapVirtualKey(uint code,uint mode);
        [DllImport("user32")] static extern short GetAsyncKeyState(int key);
        [DllImport("user32")] static extern IntPtr WindowFromPoint(Point p);
        [DllImport("user32")] static extern void mouse_event(uint code,uint dx,uint dy,uint data,IntPtr info);
        static void FocusQaPanel(Form panel)
        {
            panel.Activate();Win.SetForegroundWindow(panel.Handle);Wait(150);
            if(Win.GetForegroundWindow()==panel.Handle)return;
            // Windows can decline foreground activation for a background-launched QA panel.
            // Put our empty test surface directly under the untouched pointer.
            var mouse=Cursor.Position;
            panel.StartPosition=FormStartPosition.Manual;
            panel.TopMost=true;
            panel.Location=new Point(mouse.X-panel.Width/2,mouse.Y-panel.Height/2);
            panel.BringToFront();
            Wait(60);
            if(Win.GetForegroundWindow()==panel.Handle)return;
            if(Control.MouseButtons!=MouseButtons.None||Control.ModifierKeys!=Keys.None||
                mouse!=Cursor.Position||WindowFromPoint(mouse)!=panel.Handle||
                !panel.ClientRectangle.Contains(panel.PointToClient(mouse)))return;
            mouse_event(2,0,0,0,IntPtr.Zero);mouse_event(4,0,0,0,IntPtr.Zero);
            Wait(160);
            panel.TopMost=false;
        }
        static void Press(Form f,params Keys[] keys)
        {
            Wait(30);
            if(Win.GetForegroundWindow()!=f.Handle)throw new Exception("Test panel is not focused. No shortcut sent.");
            foreach(int k in new[]{16,17,18,91,92})if(GetAsyncKeyState(k)<0)throw new Exception("Modifier already down. No shortcut sent.");
            var events=new TestKey[keys.Length*2];
            for(int i=0;i<keys.Length;i++) {
                var key=keys[i];
                uint ext=(key==Keys.Left||key==Keys.Right||key==Keys.LWin||key==Keys.RControlKey||key==Keys.RMenu)?1u:0u;
                var e=new TestKey{type=1,vk=(ushort)key,scan=(ushort)MapVirtualKey((uint)key,0),flags=ext,marker=new IntPtr(0x54535141)};
                events[i]=e;e.flags|=2;events[events.Length-i-1]=e;
            }
            // Model the short hold between pressing a chord and releasing it.
            var press=events.Take(keys.Length).ToArray();
            var release=events.Skip(keys.Length).ToArray();
            try {
                if(SendInput((uint)press.Length,press,40)!=press.Length)throw new Exception("Cannot send test combo.");
                Wait(95);
            } finally {SendInput((uint)release.Length,release,40);}
            Wait(240);
        }
        static void Hotkeys(bool right=false)
        {
            if(Process.GetProcessesByName("TwinSpace").Length!=0)throw new Exception("A live instance is using the shortcuts.");
            var model=new Spaces(new Preferences()){Ready=true,Include=h=>handles.Contains(h)};
            var windows=new[]{Make(0,"TestOne"),Make(1,"TestTwo")};
            model.Refresh();
            Assert(model.Tracked.Count==2,"only two test clients");
            using(var panel=new Form{Text="TwinSpace · 快捷键与贴靠验证",Width=540,Height=280,StartPosition=FormStartPosition.CenterScreen})
            using(var sink=new KeySink()){
                panel.Show();Wait(75);FocusQaPanel(panel);
                var conflicts=sink.Set(0,true);
                Console.WriteLine("PowerToys layout: "+sink.Remapped+"   Hotkeys: "+sink.Navigation+"  Conflicts: "+String.Join(",",conflicts));
                Assert(sink.WinArrows&&!sink.Active.Contains(2)&&!sink.Active.Contains(3),"Win arrow handler active, old Ctrl+Alt arrows unregistered");
                var received=new List<int>();
                var m=model.UnderMouse();
                var active=model.Tracked.Values.Single(w=>w.Monitor==m);
                var other=model.Tracked.Values.Single(w=>w.Monitor!=m);
                sink.Fire=id=>{
                    received.Add(id);
                    if(id!=2 && id!=3)return;
                    var target=model.UnderMouse();
                    model.Switch(target,target.Step(id==2?-1:1),false);
                };
                string original=Win.Desktop();
                bool startCaps=Control.IsKeyLocked(Keys.CapsLock);
                try {
                    var bounds=panel.Bounds;
                    var driver=(LeftShortcut)typeof(KeySink).GetField("physical",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(sink);
                    Action report=delegate {Console.WriteLine("QA marked presses Win="+driver.TestWinDown+" Caps="+driver.TestCapsDown+" Space="+driver.TestSpaceDown+" fire="+driver.TestSpaceSent+" observed: "+String.Join(",",received)+" focus="+(Win.GetForegroundWindow()==panel.Handle));};
                    using(var view=new Board(model,m)){
                        view.ActivateClient=delegate{};view.Choose=delegate{};
                        var dispatch=sink.Fire;
                        sink.Fire=id=>{
                            dispatch(id);
                            if(id==1) {
                                if(view.Visible)view.Hide();
                                else view.Show();
                            }
                        };
                        Press(panel,Keys.LWin,Keys.Space);
                        report();
                        Assert(sink.WinSpace&&received.SequenceEqual(new[]{1})&&view.Visible,"Win+Space opens overview once");
                        Press(view,Keys.LWin,Keys.Space);Wait(130);
                        report();
                        Assert(received.SequenceEqual(new[]{1,1})&&!view.Visible,"second Win+Space closes overview");
                        sink.Fire=dispatch;
                    }
                    received.Clear();
                    if(Environment.GetCommandLineArgs().Contains("--space-only")){
                        sink.Set(0,true,false,true);
                        Assert(!sink.WinSpace&&sink.WinArrows,"Win+Space can be disabled independently");
                        return;
                    }
                    if(sink.Physical){
                        Press(panel,Keys.CapsLock,Keys.Space);
                        Press(panel,Keys.CapsLock,Keys.Space);
                        Assert(received.SequenceEqual(new[]{1,1})&&Control.IsKeyLocked(Keys.CapsLock)==startCaps,"mapped Win+Space toggles overview");
                    }
                    received.Clear();
                    Press(panel,Keys.LWin,Keys.Right);
                    Assert(received.SequenceEqual(new[]{3})&&!Win.IsWindowVisible(active.H)&&Win.IsWindowVisible(other.H)
                        &&panel.Bounds==bounds&&Win.Desktop()==original,"Win+Right changes only the pointer screen, not panel size or native desktop");
                    Press(panel,Keys.LWin,Keys.Left);
                    Assert(received.SequenceEqual(new[]{3,2})&&windows.All(Win.IsWindowVisible)&&panel.Bounds==bounds,"Win+Left switches back");
                    if(sink.Physical) {
                        Press(panel,Keys.CapsLock,Keys.Right);
                        Press(panel,Keys.CapsLock,Keys.Left);
                        Assert(received.SequenceEqual(new[]{3,2,3,2})&&windows.All(Win.IsWindowVisible)&&panel.Bounds==bounds&&
                             Control.IsKeyLocked(Keys.CapsLock)==startCaps,"mapped Win key works, no Caps change or native snap");
                    }
                    received.Clear();
                    Press(panel,Keys.RControlKey,Keys.RMenu,Keys.Left);
                    Assert(received.Count==0&&windows.All(Win.IsWindowVisible)&&panel.Bounds==bounds,"Ctrl Alt Left no longer switches desktops");
                    if(right && sink.Physical)Press(panel,Keys.LMenu,Keys.CapsLock,Keys.Right);
                    else Press(panel,Keys.LControlKey,Keys.LWin,right?Keys.Right:Keys.Left);
                    Wait(600);
                    var work=Screen.FromHandle(panel.Handle).WorkingArea;
                    var snap=panel.Bounds;
                    Console.WriteLine("Work area "+work+" original "+bounds+" snapped "+snap);
                    Assert(received.Count==0&&Win.Desktop()==original&&windows.All(Win.IsWindowVisible),"Ctrl Win did not switch either desktop");
                    Assert(Math.Abs(right?snap.Right-work.Right:snap.Left-work.Left)<45 && Math.Abs(snap.Width-work.Width/2)<80 &&
                        Math.Abs(snap.Height-work.Height)<100,"native "+(right?"right":"left")+" half snap of QA form");
                    Assert(Control.IsKeyLocked(Keys.CapsLock)==startCaps,"snap leaves Caps Lock alone");
                } finally {model.Free();panel.Close();}
            }
        }
        [DllImport("dwmapi")] static extern int DwmFlush();
        // Pure routing checks do not interfere with a running copy of the program.
        static void RoutedKeys()
        {
            foreach(bool pt in new[]{false,true}) {
                var s=LeftShortcut.ArrowAction.Switch;var p=LeftShortcut.ArrowAction.Pass;var n=LeftShortcut.ArrowAction.Snap;
                Assert(LeftShortcut.Route(pt,false,false,false,true,false,false,false)==s,"LWin => switch");
                Assert(LeftShortcut.Route(pt,false,false,false,false,true,false,false)==s,"RWin => switch");
                Assert(LeftShortcut.Route(pt,true,false,false,true,false,false,false)==n,"LCtrl LWin => snap");
                Assert(LeftShortcut.Route(pt,false,true,false,false,true,false,false)==n,"RCtrl RWin => snap");
                Assert(LeftShortcut.Route(pt,true,false,true,false,false,false,false)==p,"Ctrl Alt passed through");
                Assert(LeftShortcut.Route(pt,false,false,true,true,false,false,false)==p,"Alt Win passed through");
                Assert(LeftShortcut.Route(pt,false,false,false,true,false,false,true)==p,"Win Shift arrows untouched");
                Assert(LeftShortcut.Route(pt,false,false,false,false,false,true,false)==(pt?s:p),"Caps is Win only on matching profile");
                Assert(LeftShortcut.Route(pt,false,false,true,false,false,true,false)==(pt?n:p),"mapped Ctrl Win => snap");
                Assert(LeftShortcut.Route(pt,false,false,false,false,false,false,false)==p,"plain arrow untouched");
            }
        }
        [DllImport("user32")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32")] static extern int ReleaseDC(IntPtr h,IntPtr dc);
        [DllImport("gdi32")] static extern uint GetPixel(IntPtr dc,int x,int y);
        [DllImport("user32")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
        static long TimeToSolid(IntPtr h,Point[] points,uint color)
        {
            var t=Stopwatch.StartNew();
            while(t.ElapsedMilliseconds<800) {
                Application.DoEvents();DwmFlush();
                if(!Win.IsWindowVisible(h)||points.Any(p=>WindowFromPoint(p)!=h))continue;
                var dc=GetDC(IntPtr.Zero);
                try {if(points.All(p=>GetPixel(dc,p.X,p.Y)==color))return t.ElapsedMilliseconds;}
                finally{ReleaseDC(IntPtr.Zero,dc);}
            }
            return -1;
        }
        static void TransitionTest()
        {
            var h=Make(0,"TwinSpaceAnimationTest");
            Wait(470);
            Win.R rect,end;Win.GetWindowRect(h,out rect);
            var r=rect.Rect;
            var points=new[]{new Point(r.X+44,r.Y+72),new Point(r.Right-44,r.Y+72),new Point(r.X+r.Width/2,r.Bottom-45)};
            Assert(points.All(p=>WindowFromPoint(p)==h),"probe owns sample points");
            var dc=GetDC(IntPtr.Zero);
            uint color=GetPixel(dc,points[0].X,points[0].Y);
            ReleaseDC(IntPtr.Zero,dc);
            try {
                SetWindowPos(h,IntPtr.Zero,0,0,0,0,0x4297);Wait(450);
                SetWindowPos(h,IntPtr.Zero,0,0,0,0,0x4257);
                long before=TimeToSolid(h,points,color);Wait(350);
                Assert(Win.Hide(h)&&Win.MotionPending(h),"per-window transition disabled for hide");
                Wait(450);
                Assert(!Win.IsWindowVisible(h)&&!Win.IsIconic(h)&&!Win.MotionPending(h),"hidden normally, transition flag released");
                Assert(Win.Reveal(h)&&Win.MotionPending(h),"per-window transition disabled for reveal");
                long after=TimeToSolid(h,points,color);
                Console.WriteLine("Time to solid at 3 points in test panel, before="+before+"ms after="+after+"ms");
                Wait(300);
                Win.GetWindowRect(h,out end);
                Assert(!Win.MotionPending(h)&&Win.IsWindowVisible(h)&&!Win.IsIconic(h)&&end.Rect==r,"same placement without minimize, normal transitions restored");
            } finally {Win.Recover(Win.Pid);}
        }
        static void DragOnce(Spaces model,Client window,Display dest,int desk)
        {
            // Each gesture starts with a fresh overview. A focus change between
            // gestures can legitimately close the previous one.
            using(var view=new TestBoard(model,dest)) {
                view.Show();view.Reflow();
                view.Drag(window,dest,desk);
                Assert(view.Visible && !view.IsDisposed,"drag completes before overview closes");
            }
        }
        static void Test()
        {
            Preferences.FileName=Path.Combine(dir,"test-prefs.json");
            var pref=new Preferences();
            var model=new Spaces(pref) {Ready=true, Include=h=>handles.Contains(h)};
            model.Notify=(s,d)=>Console.WriteLine("NOTE  "+s);
            Assert(model.Displays.Count>=2,"two displays detected");
            var a=model.Displays[0];var b=model.Displays[1];
            Assert(model.UnderMouse().Screen.Bounds.Contains(Cursor.Position),"pointer resolves to physical monitor");
            var x=Make(0,"Notes");var y=Make(1,"Inbox");var z=Make(0,"Editor");
            model.Refresh();
            Console.WriteLine("tracked "+model.Tracked.Count+" / "+handles.Count);
            foreach(var h in handles)Console.WriteLine("candidate="+Win.Candidate(h)+"  native="+Win.OnDesktop(h)+"  class="+Win.Class(h)+"  exe="+Path.GetFileName(Win.Image(Win.Owner(h))));
            Assert(model.Tracked.Count==3,"native window collection");
            var note=model.Tracked[x];var inbox=model.Tracked[y];var editor=model.Tracked[z];
            Assert(note.Monitor==a && inbox.Monitor==b,"monitor detection");
            model.Switch(a,1,false);Wait(460);model.Refresh();
            Assert(!Win.IsWindowVisible(x)&&Win.IsWindowVisible(y)&&Win.Tag(x)==Win.Pid,"left switch leaves right visible");
            model.Switch(a,0,false);Wait(460);model.Refresh();
            Assert(Win.IsWindowVisible(x)&&Win.Tag(x)==0,"return to first desktop clears marker");
            Win.ShowWindowAsync(z,6);Wait(250);
            model.Switch(a,1,false);Wait(120);model.Switch(a,0,false);Wait(450);model.Refresh();
            Assert(Win.IsIconic(z)&&Win.IsWindowVisible(z),"minimized window stays minimized");
            Win.ShowWindowAsync(z,9);Wait(200);
            model.ToggleSticky(note);model.Switch(a,1,false);Wait(200);
            Assert(Win.IsWindowVisible(x)&&!Win.IsWindowVisible(z),"pinned window stays visible");
            model.Switch(a,0,false);model.ToggleSticky(note);Wait(400);model.Refresh();
            using(var view=new TestBoard(model,a)) {
                view.All=true;view.Show();Wait(350);
                Assert(view.Cards.Count==3,"all windows overview");
                var id=Win.Preview(view.Handle,x,new Rectangle(10,10,170,90));
                Assert(id!=IntPtr.Zero,"DWM live thumbnail");Win.DwmUnregisterThumbnail(id);
                view.Close();
            }
            DragOnce(model,note,a,1);Wait(450);model.Refresh();
            Assert(note.Desk==1&&!Win.IsWindowVisible(x)&&Win.IsWindowVisible(y),"drag window to inactive space");
            DragOnce(model,note,b,0);Wait(900);model.Refresh();
            Assert(Win.IsWindowVisible(x)&&Screen.FromHandle(x).DeviceName==b.Id,"drag from inactive space to other display");
            DragOnce(model,note,a,-1);Wait(900);model.Refresh();
            Assert(!Win.IsWindowVisible(x)&&note.Desk==3&&a.Names.Count==4,"drop on plus creates a desktop");
            DragOnce(model,note,a,0);Wait(400);model.Refresh();
            Assert(Win.IsWindowVisible(x)&&Screen.FromHandle(x).DeviceName==a.Id,"return across screens");
            pref.Follow=false;
            model.Assign(note.Exe,b,2);model.Refresh();
            Assert(note.Monitor==a&&note.Desk==0,"rule does not steal existing windows");
            var r=Make(0,"Research");Wait(240);model.Refresh();Wait(920);model.Refresh();
            var research=model.Tracked[r];
            Assert(research.Monitor==b&&research.Desk==2&&!Win.IsWindowVisible(r),"new process automatically routed");
            model.Switch(b,2,false);Wait(420);model.Refresh();
            Assert(Win.IsWindowVisible(r)&&!Win.IsWindowVisible(y)&&Win.IsWindowVisible(x)&&Screen.FromHandle(r).DeviceName==b.Id,"right switch and rule placement");
            Assert(Preferences.Load().Rules[note.Exe.ToLowerInvariant()].Desk==2,"settings persisted");
            model.Move(research,b,1);Wait(480);model.Refresh();
            Assert(research.Desk==1,"manual change survives scanning");
            model.Delete(b,1);Wait(400);model.Refresh();
            Assert(research.Desk==0&&b.Current==1&&Preferences.Load().Rules[note.Exe.ToLowerInvariant()].Desk==1,"delete remaps windows and rules");
            model.Assign(note.Exe,null,0);
            model.Switch(b,0,false);Wait(450);model.Refresh();
            Win.ShowWindowAsync(z,3);Wait(380);model.Refresh();
            model.Move(editor,b,0);Wait(1150);model.Refresh();
            Console.WriteLine("Maximized="+Win.IsZoomed(z)+" located on "+Screen.FromHandle(z).DeviceName+" expected "+b.Id);
            Assert(Win.IsZoomed(z)&&Screen.FromHandle(z).DeviceName==b.Id,"maximized cross-monitor move");
            model.Move(editor,a,0);Wait(990);Win.ShowWindowAsync(z,9);Wait(450);model.Refresh();
            Win.ShowWindowAsync(z,6);Wait(250);model.Move(editor,b,0);Wait(950);model.Refresh();
            Assert(Win.IsIconic(z),"moving a minimized window preserves minimized state");
            Win.ShowWindowAsync(z,9);Wait(400);
            Assert(Screen.FromHandle(z).DeviceName==b.Id,"minimized window restores on target screen");
            model.Refresh();model.Move(editor,a,0);Wait(950);model.Refresh();
            int warnings=0;
            model.Notify=(s,d)=>{warnings++;Console.WriteLine("NOTE  "+s);};
            for(int i=0;i<10;i++)model.Switch(a,(i+1)%2,false);
            Wait(600);model.Refresh();
            Assert(Win.IsWindowVisible(x)&&Win.IsWindowVisible(z)&&Win.Tag(x)==0&&warnings==0,"rapid switching returns both windows without warnings");
            model.Switch(a,1,false);Wait(220);
            string previous=model.Native;
            model.ReadDesktop=()=>"alternate";
            model.Include=h=>false;model.Refresh();
            Assert(a.Current==0 && !model.Here.Any(),"native desktop change starts a separate view");
            model.ReadDesktop=()=>previous;
            model.Include=h=>handles.Contains(h);model.Refresh();
            Assert(a.Current==1 && model.Here.Count()==4,"previous native desktop preserves selected spaces");
            model.Free();Wait(250);
            Assert(handles.All(h=>Win.IsWindowVisible(h)&&Win.Tag(h)==0),"exit restores all managed windows");
            var victim=Spawn("--abrupt "+x.ToInt64());
            Assert(victim.WaitForExit(9000)&&victim.ExitCode==91,"test parent exited unexpectedly while window was hidden");
            Wait(750);
            Assert(Win.IsWindowVisible(x)&&Win.Tag(x)==0,"watchdog recovered hidden window");
            Console.WriteLine("All integration tests passed.");
        }
        static string LayoutPath {get{return Path.Combine(dir,"qa-layout.json");}}
        static Spaces Session()
        {
            var model=new Spaces(new Preferences()){Ready=true,Include=h=>handles.Contains(h)};
            model.Remember(new LayoutBook(LayoutPath));model.Refresh();return model;
        }
        static void FirstSession(string[] args)
        {
            foreach(var argument in args.Skip(1)){
                var h=new IntPtr(long.Parse(argument));
                if(!String.Equals(Win.Image(Win.Owner(h)),Application.ExecutablePath,StringComparison.OrdinalIgnoreCase))throw new Exception("unknown client");
                handles.Add(h);
            }
            var model=Session();var a=model.Displays[0];var b=model.Displays[1];
            var clients=args.Skip(1).Select(h=>model.Tracked[new IntPtr(long.Parse(h))]).ToArray();
            model.Move(clients[0],a,1);
            model.Move(clients[1],b,2);
            model.ToggleSticky(clients[2]);
            model.Move(clients[3],a,2);
            model.Switch(a,2,false);model.Switch(b,1,false);
            Wait(1100);model.Refresh();
            if(!model.SaveLayout())throw new IOException("Cannot save test layout");
            model.Free();
        }
        static void OverviewTest()
        {
            var model=new Spaces(new Preferences()){Ready=true,Include=h=>false};
            model.Refresh();
            using(var panel=new Board(model,model.UnderMouse()))
            using(var sink=new KeySink()) {
                sink.Set(0,false);
                var field=typeof(KeySink).GetField("physical",BindingFlags.Instance|BindingFlags.NonPublic);
                var driver=(LeftShortcut)field.GetValue(sink);
                int toggles=0;
                sink.Fire=id=>{
                    if(id!=1)return;
                    toggles++;
                    if(panel.Visible)panel.Hide();else panel.Show();
                };
                Assert(driver.TestOverview(false),"Win Space handled, plain Space passed through");
                Wait(350);Assert(toggles==1&&panel.Visible,"single overview opens even with repeated Space");
                driver.TestOverview(false);Wait(180);
                Assert(toggles==2&&!panel.Visible,"second Win Space closes overview");
                if(driver.PowerToys){
                    driver.TestOverview(true);Wait(160);driver.TestOverview(true);Wait(160);
                    Assert(toggles==4&&!panel.Visible,"PowerToys Win + Space toggle");
                }
                sink.Set(0,true,false,true);
                Assert(!sink.WinSpace&&sink.WinArrows,"space opt-out keeps arrow navigation");
                sink.Set(0,true,true,false);
                Assert(sink.WinSpace&&!sink.WinArrows,"space shortcut works independently of arrow bindings");
            }
        }
        static void RestoreTest()
        {
            var a=Make(0,"One");var b=Make(0,"Two");var c=Make(1,"Three");var d=Make(0,"Four");
            var clients=new[]{a,b,c,d};
            Win.ShowWindowAsync(c,6);Wait(260);
            var first=Spawn("--save-layout "+String.Join(" ",clients.Select(h=>h.ToInt64())));
            Assert(first.WaitForExit(10000)&&first.ExitCode==0,"previous instance saved four windows and exited");
            Wait(300);
            Assert(clients.All(Win.IsWindowVisible),"all clients available after exit");
            Assert(clients.All(h=>Win.LayoutId(h,false)!=null),"window identities survived process exit");
            var original=File.ReadAllText(LayoutPath);
            Assert(!original.Contains("One")&&!original.Contains("Checks.exe"),"snapshot contains no titles or executable names");
            Win.R before,after;Win.GetWindowRect(d,out before);
            SetWindowPos(d,IntPtr.Zero,before.left+60,before.top+45,430,295,0x14);
            Wait(220);
            var model=Session();Wait(510);model.Refresh();
            try {
                Assert(model.Displays[0].Current==2&&model.Displays[1].Current==1,"both active desktops restored");
                Assert(model.Tracked[a].Desk==1&&model.Tracked[a].Hidden&&model.Tracked[b].Desk==2&&
                    model.Tracked[b].Monitor==model.Displays[1]&&model.Tracked[b].Hidden,"distinct assignments for windows from same exe");
                Assert(!Win.IsWindowVisible(a)&&!Win.IsWindowVisible(b)&&Win.IsWindowVisible(c)&&Win.IsWindowVisible(d),"matching windows hidden and shown");
                Assert(model.Tracked[c].Sticky&&Win.IsIconic(c),"pinned minimized window restored");
                Win.GetWindowRect(d,out after);Assert(before.Rect==after.Rect,"restore changed size and position");
                var fresh=Make(0,"One");model.Refresh();
                Assert(model.Tracked[fresh].Desk==2&&!model.Tracked[fresh].Hidden,"new window with duplicate title does not inherit old assignment");
                model.Move(model.Tracked[d],model.Displays[0],0);
                string saved=File.ReadAllText(LayoutPath);
                Assert(saved!=original,"manual change saved automatically");
                model.Switch(model.Displays[0],1,false);Wait(410);
                Assert(Win.IsWindowVisible(a)&&!Win.IsWindowVisible(d)&&!Win.IsWindowVisible(b),"restored spaces switch independently");
                model.SaveLayout();model.Free();Wait(200);
                model=Session();Wait(440);
                Assert(model.Tracked[d].Desk==0&&model.Displays[0].Current==1&&!Win.IsWindowVisible(d),"new group and selection persist through second restart");
                model.SaveLayout();model.Free();Wait(180);
                File.WriteAllText(LayoutPath,"{");
                model=Session();Wait(300);
                Assert(model.Tracked[a].Desk==1,"backup recovers layout when primary JSON is damaged");
                Assert(File.ReadAllText(LayoutPath+".bak").Length>1,"damaged file never overwrites the good backup");
            } finally {model.Free();}
        }
        static void EdgeTest()
        {
            var model=new Spaces(new Preferences()){Ready=true,Include=h=>false};
            model.Refresh();
            var m=model.Displays[0];
            for(int i=1;i<=Spaces.Limit;i++) {
                m.Names=Enumerable.Range(1,i).Select(n=>"Desktop "+n).ToList();
                bool ok=true;
                for(int j=0;j<i;j++) {
                    m.Current=j;
                    ok&=m.Step(-1)==(j==0?0:j-1) && m.Step(1)==(j==i-1?j:j+1);
                }
                Assert(ok,"bounded left and right steps for "+i+" desktop(s)");
            }
            m.Current=0;
            using(var view=new TestBoard(model,m)) {
                view.All=false;view.Reflow();
                view.Key(Keys.Left);view.Wheel(120);
                Assert(view.Desk==0,"left and wheel stop at first preview");
                for(int i=0;i<12;i++)view.Key(Keys.Right);
                view.Wheel(-120);
                Assert(view.Desk==7 && m.Current==0,"last preview never wraps or changes actual selection");
                view.Key(Keys.Left);view.Wheel(120);
                Assert(view.Desk==5,"preview can reverse after reaching edge");
            }
        }
        static void DismissTest()
        {
            var model=new Spaces(new Preferences()){Ready=true,Include=h=>false};
            model.Refresh();
            var home=model.UnderMouse();
            var target=Make(0,"TwinSpaceFocusTest");
            using(var view=new TestBoard(model,home)) {
                view.Show();Wait(240);FocusQaPanel(view);
                Assert(Win.GetForegroundWindow()==view.Handle,"overview has input focus");
                view.TileOptions();Wait(120);
                Assert(view.InMenu && view.Visible,"context menu keeps overview open");
                var menu=Win.Windows().Where(hwnd=>Win.Owner(hwnd)==Win.Pid && Win.IsWindowVisible(hwnd))
                    .Select(hwnd=>Control.FromHandle(hwnd)).OfType<ContextMenuStrip>().First();
                menu.Close();Wait(170);
                Assert(!view.InMenu && view.Visible,"dismissing a menu keeps overview open");
                using(var modal=new Form {StartPosition=FormStartPosition.CenterParent,ShowInTaskbar=false})
                using(var done=new System.Windows.Forms.Timer {Interval=160}) {
                    bool kept=false;
                    done.Tick+=delegate {done.Stop();kept=view.Visible && !view.IsDisposed;modal.Close();};
                    done.Start();modal.ShowDialog(view);Wait(110);
                    Assert(kept && view.Visible,"owned dialog keeps overview open");
                }
                Win.SetForegroundWindow(target);Wait(280);
                Assert(!view.Visible && Win.GetForegroundWindow()==target,"external focus closes overview without stealing focus");
            }
            using(var view=new TestBoard(model,home)) {
                view.Show();Wait(210);view.Key(Keys.Escape);Wait(100);
                Assert(view.IsDisposed,"Esc still dismisses overview");
            }
            // A blank, non-activating QA window on the other screen receives the
            // click. Never send input to another program or move the user's pointer.
            home=model.UnderMouse();
            var other=model.Displays.First(d=>d!=home);
            using(var outside=new ClickProbe(model.Displays.IndexOf(home)))
            using(var view=new TestBoard(model,other)) {
                outside.TopMost=true;outside.FormBorderStyle=FormBorderStyle.None;
                var p=Cursor.Position;
                outside.Bounds=new Rectangle(p.X-65,p.Y-65,130,130);
                outside.Show();view.Show();Wait(280);
                p=Cursor.Position;
                SetWindowPos(outside.Handle,new IntPtr(-1),p.X-65,p.Y-65,130,130,0x50);Wait(180);
                int clicks=0;
                outside.MouseDown+=delegate{clicks++;};
                if(!view.Visible || Control.MouseButtons!=MouseButtons.None || Control.ModifierKeys!=Keys.None ||
                    p!=Cursor.Position || view.Bounds.Contains(p) || WindowFromPoint(p)!=outside.Handle)
                    throw new Exception("Pointer or focus changed. No click sent.");
                mouse_event(2,0,0,0,IntPtr.Zero);mouse_event(4,0,0,0,IntPtr.Zero);
                Wait(280);
                Assert(clicks==1 && !view.Visible,"outside click closes overview and reaches its target");
            }
        }
        static void GlassTest()
        {
            var model=new Spaces(new Preferences()){Ready=true,Include=wnd=>handles.Contains(wnd)};
            var h=Make(0,"TwinSpaceAnimationTest");
            try {
                model.Refresh();
                using(var board=new TestBoard(model,model.Displays[0])) {
                    board.Show();Wait(650);
                    var card=board.Cards[model.Tracked[h]];
                    var center=board.PointToScreen(new Point(card.X+card.Width/2,card.Y+card.Height/2-16));
                    var dc=GetDC(IntPtr.Zero);
                    uint sample=GetPixel(dc,center.X,center.Y);
                    ReleaseDC(IntPtr.Zero,dc);
                    Console.WriteLine("desktop="+model.Displays[0].Screen.WorkingArea+" panel="+board.Bounds+" sample="+sample.ToString("X"));
                    Assert(board.Opacity<1 && board.Width<model.Displays[0].Screen.Bounds.Width && board.Region!=null,"compact glass overview");
                    var c=ColorTranslator.FromWin32((int)sample);
                    Assert(Math.Abs(c.R-38)+Math.Abs(c.G-94)+Math.Abs(c.B-171)<40,"live DWM thumbnail on translucent panel");
                    board.Close();
                }
            } finally {model.Free();}
        }
        static void SlideTest()
        {
            using(var f=new Form {StartPosition=FormStartPosition.Manual,TopMost=true,ShowInTaskbar=false,
                FormBorderStyle=FormBorderStyle.None,BackColor=Color.RoyalBlue}) {
                var b=Screen.PrimaryScreen.WorkingArea;
                f.Bounds=new Rectangle(b.X+60,b.Y+70,520,335);
                f.Show();Wait(340);
                foreach(int dir in new[]{1,-1}) {
                    var rect=Rectangle.Inflate(f.Bounds,-15,-15);
                    using(var slide=new Slide(rect,dir)) {
                        bool shown=slide.Cover();
                        Console.WriteLine("shown="+shown+" visible="+Win.IsWindowVisible(slide.Handle)+" focused="+(Win.GetForegroundWindow()==slide.Handle));
                        Assert(shown && Win.IsWindowVisible(slide.Handle) && Win.GetForegroundWindow()!=slide.Handle,"non-activating slide on test rectangle");
                        f.BackColor=dir==1?Color.Coral:Color.RoyalBlue;f.Refresh();DwmFlush();
                        slide.Begin();Wait(520);
                        Console.WriteLine("Slide "+dir+" initial="+slide.InitialPixel.ToString("X")+" target="+slide.TargetPixel.ToString("X")+" frames="+slide.Frames);
                        Assert(slide.IsDisposed && slide.Frames>=3,"animation finishes and releases overlay");
                        Assert(slide.SampledBoth,"outgoing and incoming pixels rendered in correct order");
                        Assert(slide.Paired && slide.TargetPixel!=slide.InitialPixel &&
                            slide.TargetPixel==(uint)ColorTranslator.ToWin32(f.BackColor),"incoming frame samples the target behind overlay");
                    }
                }
                f.Close();
            }
        }
        static void Modes()
        {
            Preferences.FileName=Path.Combine(dir,"modes.json");
            var model=new Spaces(new Preferences()){Ready=true,Include=h=>handles.Contains(h)};
            var a=model.Displays[0];var b=model.Displays[1];model.Add(a);
            var editors=Spawn("--editors");
            for(int k=0;k<90;k++) {
                Wait(60);
                foreach(var wnd in Win.Windows().Where(h=>Win.Owner(h)==editors.Id&&Win.Title(h).StartsWith("Editor")&&Win.IsWindowVisible(h)))
                    handles.Add(wnd);
                if(handles.Count==4)break;
            }
            Wait(250);
            model.Refresh();
            var windows=model.Here.OrderBy(w=>w.Title).ToArray();
            Assert(windows.Length==4 && windows.Select(w=>w.Pid).Distinct().Count()==1,"four editor windows in one process");
            var exe=windows[0].Exe;
            try {
                for(int i=0;i<4;i++)model.Move(windows[i],a,i);
                Wait(500);model.Refresh();
                Assert(model.Configure(exe,AppMode.Independent),"choose independent mode with windows already hidden");
                Wait(480);model.Refresh();
                Assert(windows.Skip(1).All(w=>w.Hidden && Win.IsWindowVisible(w.H)&&Win.IsIconic(w.H)&&w.ParkMode==1),
                    "real taskbar entries available on other desktops");
                Assert(Preferences.Load().Rules[exe.ToLowerInvariant()].Mode==AppMode.Independent,"rule persists");
                int fired=0;
                using(var watch=new ForegroundWatch(h=>{if(model.FollowWindow(h))fired++;})) {
                    foreach(int i in new[]{3,1,2,0}) {
                        var target=windows[i];
                        Win.ShowWindowAsync(target.H,9);Win.SetForegroundWindow(target.H);
                        Wait(460);
                        Console.WriteLine("requested="+i+" foreground match="+(Win.ForegroundRoot()==target.H)+" followed="+fired);
                        Assert(a.Current==i && b.Current==0 && !target.Hidden && !Win.IsIconic(target.H),
                            "restoring an editor selects only its own desktop "+i);
                        model.Refresh();
                    }
                }
                Assert(windows.Select(w=>w.Desk).SequenceEqual(new[]{0,1,2,3}),"all four assignments retained");
                Win.ShowWindowAsync(windows[0].H,6);Wait(440);
                model.Switch(a,1,false);Wait(430);model.Refresh();
                Assert(windows[0].ParkMode==2&&Win.RememberPosition(windows[1]).Mode==1,"manual minimize remains distinct");
                model.Switch(a,0,false);Wait(490);model.Refresh();
                Assert(Win.IsIconic(windows[0].H),"return preserves user's minimize");
                model.Activate(windows[3]);Wait(500);model.Refresh();
                Assert(a.Current==3 && !Win.IsIconic(windows[3].H),"overview goes to existing editor");
                Win.ShowWindowAsync(windows[3].H,3);Wait(480);
                model.Switch(a,2,false);Wait(440);model.Refresh();
                Assert(Win.RememberPosition(windows[3]).Mode==3,"maximized state saved while on another desk");
                model.Switch(a,3,false);Wait(430);model.Refresh();
                Assert(Win.IsZoomed(windows[3].H),"return restores maximized editor");
                for(int i=0;i<8;i++)model.Switch(a,(i+1)%4,false);
                Wait(480);model.Refresh();
                Assert(windows.All(w=>w.Desk==a.Current?!w.Hidden:w.Hidden)&&Win.IsIconic(windows[0].H),"rapid switches keep assignments");
                model.Configure(exe,AppMode.Everywhere);Wait(500);model.Refresh();
                Assert(windows.All(w=>w.Sticky && !w.Hidden && Win.IsWindowVisible(w.H)),"everywhere applies to all existing windows");
                var extra=Make(0,"NewEditor");model.Refresh();
                Assert(model.Tracked[extra].Sticky,"everywhere applies to new windows");
                model.Configure(exe,AppMode.Independent);Wait(490);model.Refresh();
                Assert(windows.All(w=>!w.Sticky)&&windows.Select(w=>w.Desk).SequenceEqual(new[]{0,1,2,3}),"independent restores previous assignments");
                model.Configure(exe,AppMode.Fixed,a,2);Wait(650);model.Refresh();
                Assert(model.Here.All(w=>!w.Sticky&&w.Desk==2&&w.Hidden&&!Win.IsWindowVisible(w.H)),"fixed consolidates existing windows");
                var fresh=Make(0,"LastEditor");model.Refresh();Wait(460);model.Refresh();
                Assert(model.Tracked[fresh].Desk==2 && model.Tracked[fresh].Hidden,"fixed applies to new windows");
                model.Configure(exe,AppMode.Independent);Wait(550);model.Refresh();
            } finally {model.Free();Wait(500);}
            Assert(handles.All(h=>Win.IsWindowVisible(h)&&Win.Tag(h)==0) && Win.IsIconic(windows[0].H) &&
                !Win.IsIconic(windows[1].H) && Win.IsZoomed(windows[3].H),"exit restores independent windows and user states");
        }
        static void Demo()
        {
            var model=new Spaces(new Preferences());model.Native=Win.Desktop();
            var a=model.Displays[0];var b=model.Displays[1];
            a.Names=new List<string>{"专注工作","资料检索","个人"};b.Names=new List<string>{"沟通","阅读","音乐"};
            string[] titles={"项目笔记.md","周报 · 撰写中","文档检索","未读消息","阅读清单","专注歌单"};
            string[] exes={"notepad.exe","explorer.exe","cmd.exe","notepad.exe","explorer.exe","cmd.exe"};
            using(var view=new TestBoard(model,a)) {
                for(int i=0;i<titles.Length;i++) {
                    var h=view.Handle;
                    string path=Path.Combine(Environment.SystemDirectory,exes[i]);
                    if(exes[i]=="explorer.exe")path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),exes[i]);
                    var w=new Client { H=h,Pid=Win.Pid,Title=titles[i],Monitor=i<3?a:b,Desk=i<2?0:i==2?1:i-3,
                        Desktop=model.Native,Hidden=true,Exe=exes[i],Path=path };
                    model.Tracked.Add(new IntPtr(i+1),w);
                }
                view.All=true;
                view.SaveView(Path.Combine(dir,"overview.png"),1440,810);
                view.SaveView(Path.Combine(dir,"compact.png"),1024,680);
            }
        }
        [STAThread] public static int Main(string[] args)
        {
            Win.Marker+=".test";Win.Instance+=".test";
            if(args.Length>0&&args[0]=="--guard"){Program.Guard(int.Parse(args[1]));return 0;}
            Win.Dpi();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            if(args.Length>0 && args[0]=="--editors") {
                using(var stop=new System.Windows.Forms.Timer{Interval=55000}) {
                    for(int i=0;i<4;i++) {
                        var editor=new ProbeForm("Editor"+i,0);
                        editor.Left+=i*35;editor.Top+=i*30;
                        editor.FormClosed+=delegate{Application.ExitThread();};
                        editor.Show();
                    }
                    stop.Tick+=delegate{Application.ExitThread();};stop.Start();Application.Run();
                }
                return 0;
            }
            if(args.Length>0&&args[0]=="--probe") {
                var form=new ProbeForm(args[2],int.Parse(args[1]));
                using(var stop=new System.Windows.Forms.Timer{Interval=70000}) {
                    stop.Tick+=delegate{form.Close();};stop.Start();Application.Run(form);
                }
                return 0;
            }
            if(args.Length>0&&args[0]=="--abrupt") {
                var h=new IntPtr(long.Parse(args[1]));
                if(!String.Equals(Win.Image(Win.Owner(h)),Application.ExecutablePath,StringComparison.OrdinalIgnoreCase))return 5;
                if(Program.StartGuard()==null || !Win.Hide(h))return 6;
                Wait(250);return Win.IsWindowVisible(h)?7:91;
            }
            try {
                if(args.Length>0&&args[0]=="--preview") Demo();
                else if(args.Length>0&&args[0]=="--edges") EdgeTest();
                else if(args.Length>0&&args[0]=="--dismiss") DismissTest();
                else if(args.Length>0&&args[0]=="--modes") Modes();
                else if(args.Length>0&&args[0]=="--glass") GlassTest();
                else if(args.Length>0&&args[0]=="--slide") SlideTest();
                else if(args.Length>0&&args[0]=="--hotkeys") Hotkeys();
                else if(args.Length>0&&args[0]=="--space-only") Hotkeys();
                else if(args.Length>0&&args[0]=="--layout") RestoreTest();
                else if(args.Length>0&&args[0]=="--overview") OverviewTest();
                else if(args.Length>0&&args[0]=="--save-layout") FirstSession(args);
                else if(args.Length>0&&args[0]=="--snap-right") Hotkeys(true);
                else if(args.Length>0&&args[0]=="--transition") TransitionTest();
                else if(args.Length>0&&args[0]=="--dispatch") RoutedKeys();
                else Test();
                return 0;
            } catch(Exception ex) {Console.WriteLine(ex.ToString());return 1;}
            finally {
                if(helpers.Count>0)Win.Recover(Win.Pid);
                foreach(var p in helpers)try{if(!p.HasExited) p.CloseMainWindow();}catch {}
            }
        }
    }
}
