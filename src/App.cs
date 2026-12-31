using System;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Reflection;
using System.Runtime.InteropServices;
using System.IO;
using System.Web.Script.Serialization;
using Timer=System.Windows.Forms.Timer;
[assembly:AssemblyTitle("TwinSpace")]
[assembly:AssemblyDescription("双屏独立桌面")]
[assembly:AssemblyProduct("TwinSpace")]
[assembly:AssemblyVersion("0.1.0.0")]
[assembly:AssemblyFileVersion("0.1.0.0")]
[assembly:AssemblyInformationalVersion("0.1.0")]

namespace TwinSpace
{
    sealed class Toast : Form
    {
        readonly Timer tick=new Timer { Interval=20 };
        readonly Stopwatch elapsed=new Stopwatch();
        readonly Display monitor;
        readonly string message;
        readonly int unit;
        public Toast(string note,Display m)
        {
            monitor=m;message=note;
            ShowInTaskbar=false;FormBorderStyle=FormBorderStyle.None;TopMost=true;
            AutoScaleMode=AutoScaleMode.None;StartPosition=FormStartPosition.Manual;
            var b=m.Screen.WorkingArea;
            unit=Math.Max(14,Math.Min(31,b.Width/95));
            int w=Math.Min(b.Width-10,Math.Max(unit*14,(int)(unit*(message.Length+3))));
            Bounds=new Rectangle(b.X+(b.Width-w)/2,b.Y+(int)(b.Height*.79),w,unit*4);
            DoubleBuffered=true;BackColor=Art.Dark;
            using(var path=Art.Curve(ClientRectangle,unit))Region=new Region(path);
            Opacity=.15;
            tick.Tick+=delegate {
                double t=elapsed.Elapsed.TotalMilliseconds;
                if(t>=1220){Close();return;}
                Opacity=Math.Min(.965,Math.Min(.15+t/108,(1220-t)/210));
            };
        }
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override CreateParams CreateParams {get{var p=base.CreateParams;p.ExStyle|=0x08000000|0x80|0x20;return p;}}
        protected override void OnShown(EventArgs e){base.OnShown(e);elapsed.Restart();tick.Start();}
        protected override void Dispose(bool disposing){if(disposing)tick.Dispose();base.Dispose(disposing);}
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            Art.Text(g,message,new Rectangle(unit/2,unit/4,Width-unit,unit*2),unit,Art.White,true,true);
            for(int i=0;i<monitor.Names.Count;i++) {
                int x=Width/2+(int)((i-(monitor.Names.Count-1)/2.0)*unit);
                bool active=i==monitor.Current;int d=active?unit/2:unit/3;
                Art.Fill(g,new Rectangle(x-d/2,unit*11/4-d/2,d,d),d,active?Art.Blue:Art.C(0x51617a));
            }
        }
    }

    // Check the active single-key map before enabling the physical shortcut.
    // Never change the user's PowerToys settings.
    static class KeyLabels
    {
        public class Map {public string originalKeys {get;set;} public string newRemapKeys {get;set;}}
        public class KeyList {public List<Map> inProcess {get;set;}}
        public class Profile {public KeyList remapKeys {get;set;}}
        static string profilePath;
        static readonly string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Microsoft","PowerToys","Keyboard Manager");
        public static string Stamp()
        {
            try {
                var engines=Process.GetProcessesByName("PowerToys.KeyboardManagerEngine");
                string id=String.Join(",",engines.Select(p=>p.Id));
                foreach(var p in engines)p.Dispose();
                if(id.Length==0)return "";
                return id+"|"+File.GetLastWriteTimeUtc(Path.Combine(dir,"settings.json")).Ticks+"|"+
                    (profilePath==null?0:File.GetLastWriteTimeUtc(profilePath).Ticks);
            } catch {return "";}
        }
        public static bool HasAltWinLayout()
        {
            try {
                var engines=Process.GetProcessesByName("PowerToys.KeyboardManagerEngine");
                foreach(var p in engines)p.Dispose();
                if(engines.Length==0)return false;
                var json=new JavaScriptSerializer();
                var settings=(Dictionary<string,object>)json.DeserializeObject(File.ReadAllText(Path.Combine(dir,"settings.json")));
                var props=(Dictionary<string,object>)settings["properties"];
                var active=(Dictionary<string,object>)props["activeConfiguration"];
                string file=Path.GetFileName((string)active["value"])+".json";
                profilePath=Path.Combine(dir,file);
                var profile=json.Deserialize<Profile>(File.ReadAllText(profilePath));
                var list=profile.remapKeys.inProcess;
                return list.Any(k=>k.originalKeys=="164" && k.newRemapKeys=="162") &&
                       list.Any(k=>k.originalKeys=="20" && k.newRemapKeys=="91") &&
                       list.Any(k=>k.originalKeys=="91" && k.newRemapKeys=="164") &&
                       list.Any(k=>k.originalKeys=="162" && k.newRemapKeys=="20");
            } catch {return false;}
        }
    }
    sealed class KeySink : NativeWindow,IDisposable
    {
        public Action<int> Fire;
        public List<int> Active=new List<int>();
        public string Chord;
        public bool Remapped, Extra;
        LeftShortcut physical;
        string stamp;
        bool Listening {get{return physical!=null && physical.Enabled;}}
        public bool Physical {get{return Listening && physical.PowerToys;}}
        public bool WinArrows {get{return Listening&&physical.Arrows;}}
        public bool WinSpace {get{return Listening&&physical.Overview;}}
        public void CheckLayout(Preferences p)
        {
            if(stamp!=KeyLabels.Stamp())Set(p.Keys,p.FunctionKeys,p.DisableWinArrows,p.DisableWinSpace);
        }
        public string Hint {get {return Remapped && Chord=="Ctrl + Alt"?"右 Ctrl + 右 Alt":Chord;}}
        public string Navigation {get {
            string normal=WinArrows?"Win + ← / →":"";
            if(Active.Contains(21)&&Active.Contains(22))return normal==""?"Shift + F7 / F8":normal+"   或   Shift + F7 / F8";
            return normal==""?"点击上方桌面":normal;
        }}
        public KeySink(){CreateHandle(new CreateParams {Parent=new IntPtr(-3)});}
        void Bind(int id,uint modifiers, Keys key)
        {
            if(Win.RegisterHotKey(Handle,id,modifiers|0x4000,key)) Active.Add(id);
        }
        public List<string> Set(int n,bool? functionKeys,bool disableWinArrows=false,bool disableWinSpace=false)
        {
            Clear();
            uint mods=new uint[]{3,11,9}[n];Chord=new[]{"Ctrl + Alt","Ctrl + Win + Alt","Win + Alt"}[n];
            var failed=new List<string>();
            Bind(1,mods,Keys.Space);
            Bind(4,mods|4,Keys.Left); Bind(5,mods|4,Keys.Right); Bind(6,7,Keys.Back);
            for(int i=0;i<Spaces.Limit;i++)Bind(10+i,mods,(Keys)((int)Keys.D1+i));
            foreach(int i in new[]{1,4,5,6})if(!Active.Contains(i))failed.Add(new[]{"","空格","","","Shift + ←","Shift + →","紧急恢复"}[i]);
            for(int i=0;i<Spaces.Limit;i++)if(!Active.Contains(10+i))failed.Add((i+1).ToString());
            Remapped=KeyLabels.HasAltWinLayout();
            stamp=KeyLabels.Stamp();
            if(!disableWinArrows || !disableWinSpace) {
                physical=new LeftShortcut(Handle,Remapped,!disableWinArrows,!disableWinSpace);
                if(!Listening)failed.Add("Win 组合键");
            }
            Extra=functionKeys??(Remapped || !WinArrows);
            if(Extra) {
                Bind(21,4,Keys.F7);Bind(22,4,Keys.F8);Bind(23,4,Keys.F9);
                for(int i=21;i<=23;i++)if(!Active.Contains(i))failed.Add("Shift + F"+(i-14));
            }
            return failed;
        }
        void Clear()
        {
            if(physical!=null){physical.Dispose();physical=null;}
            foreach(int id in Active)Win.UnregisterHotKey(Handle,id);
            Active.Clear();
        }
        protected override void WndProc(ref Message msg)
        {
            if(msg.Msg==LeftShortcut.SwitchMessage) {
                int step=msg.WParam.ToInt32();
                if(((step==1&&WinSpace)||((step==2||step==3)&&WinArrows))&&Fire!=null)Fire(step);
                return;
            }
            if(msg.Msg==0x312) {
                int id=msg.WParam.ToInt32();
                if(Fire!=null && Active.Contains(id)) Fire(id==21?2:id==22?3:id==23?1:id);
                return;
            }
            base.WndProc(ref msg);
        }
        public void Dispose() {Clear();DestroyHandle();}
    }
    sealed class Shell : ApplicationContext
    {
        readonly Timer pulse=new Timer {Interval=530};
        readonly Timer corner=new Timer {Interval=100};
        int cornerTicks,layoutTicks;
        readonly KeySink keys=new KeySink();
        readonly NotifyIcon tray;
        readonly Spaces model;
        readonly EventWaitHandle open,restore;
        Process guard;
        Toast tip;
        Board board;
        Slide slide;
        readonly ForegroundWatch watch;
        bool closed,queued;
        public Shell(bool quiet,EventWaitHandle openSignal,EventWaitHandle restoreSignal)
        {
            open=openSignal;restore=restoreSignal;
            Win.Recover(0);
            model=new Spaces(Preferences.Load());
            model.Notify=Tell;
            model.Changed=delegate{CancelSlide();CloseBoard();};
            guard=Program.StartGuard();
            model.Ready=guard!=null;
            if(!model.Ready) throw new InvalidOperationException("无法启动窗口恢复进程。请将程序解压到本地可执行的目录后重试。");
            model.Remember(new LayoutBook(LayoutBook.DefaultPath));
            model.Refresh();
            watch=new ForegroundWatch(delegate(IntPtr h) {
                if(closed || board!=null || slide!=null)return;
                model.FollowWindow(h);
            });
            keys.Fire=Key;
            var conflicts=keys.Set(model.Pref.Keys,model.Pref.FunctionKeys,model.Pref.DisableWinArrows,model.Pref.DisableWinSpace);
            var menu=new ContextMenuStrip();
            menu.Items.Add("打开空间总览",null,delegate{OpenBoard();});
            menu.Items.Add("立即保存布局",null,delegate{if(model.SaveLayout())Tell("已保存当前窗口布局",model.UnderMouse());});
            menu.Items.Add("切换快捷键组合",null,delegate{OpenBoard();MessageBox.Show(board,"在总览右上角选择「设置」，可以切换快捷键组合，或查看所有操作说明。","TwinSpace");});
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("恢复所有窗口并退出",null,delegate{Stop();});
            tray=new NotifyIcon {Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath),ContextMenuStrip=menu,Visible=true};
            tray.MouseClick+=delegate(object sender,MouseEventArgs e){if(e.Button==MouseButtons.Left)Toggle();};
            TrayText();
            pulse.Tick+=delegate {
                if(restore.WaitOne(0)) {Stop();return;}
                if(guard.HasExited){Stop();MessageBox.Show("恢复进程已停止，TwinSpace 已恢复窗口并退出。");return;}
                if(open.WaitOne(0))OpenBoard();
                if(board==null||!board.InMenu) {
                    if(++layoutTicks>=6){layoutTicks=0;keys.CheckLayout(model.Pref);TrayText();}
                    model.Refresh();
                    if(board!=null)board.Pulse();
                }
            };
            pulse.Start();
            corner.Tick+=delegate {
                var p=Cursor.Position;
                var b=Screen.FromPoint(p).Bounds;
                if(Math.Abs(p.X-b.Left)>3 || Math.Abs(p.Y-b.Top)>3) {cornerTicks=0;return;}
                if(cornerTicks<5 && ++cornerTicks==5 && board==null && Control.MouseButtons==MouseButtons.None)OpenBoard();
            };
            corner.Enabled=model.Pref.HotCorner;
            Microsoft.Win32.SystemEvents.SessionEnding+=Ending;
            if(!quiet) OpenBoard();
            if(conflicts.Count>0)Warn(conflicts);
        }
        void TrayText()
        {
            string label="TwinSpace · "+(keys.WinSpace?"Win":keys.Hint)+" + 空格 总览"+(keys.WinArrows?" · Win + ← / → 切桌面":"");
            tray.Text=label.Length<=63?label:"TwinSpace · 单击打开总览";
        }
        void Warn(List<string> conflicts)
        {
            MessageBox.Show(board,"以下快捷键已被占用，未能启用\r\n"+String.Join("、",conflicts)+
                "\r\n\r\n点击系统托盘的 TwinSpace 图标，在总览右上角的「设置」中可更换组合。","TwinSpace  ·  快捷键冲突",MessageBoxButtons.OK,MessageBoxIcon.Information);
        }
        void Ending(object sender,Microsoft.Win32.SessionEndingEventArgs e) {Win.Recover(Win.Pid);}
        void Tell(string s,Display m)
        {
            if(closed) return;
            if(tip!=null&&!tip.IsDisposed)tip.Close();
            tip=new Toast(s,m);tip.Show();
        }
        void CloseBoard()
        {
            var old=board;board=null;
            if(old!=null&&!old.IsDisposed)old.Close();
        }
        void Toggle(){if(board==null)OpenBoard();else CloseBoard();}
        void OpenBoard()
        {
            if(closed)return;
            if(board!=null) {board.Activate();return;}
            CancelSlide();
            if(tip!=null&&!tip.IsDisposed)tip.Close();
            model.Refresh();
            var view=board=new Board(model,model.UnderMouse());
            view.Hotkeys=delegate{return keys.Hint;};
            view.SwitchKeys=delegate{return keys.Navigation;};
            view.ExtraKeys=delegate{return keys.Extra;};
            view.PhysicalKeys=delegate{return keys.Physical;};
            view.WinArrows=delegate{return keys.WinArrows;};
            view.WinSpace=delegate{return keys.WinSpace;};
            view.AltWinKeys=delegate{return keys.Remapped;};
            view.CornerChanged=delegate{corner.Enabled=model.Pref.HotCorner;};
            view.CloseBoard=CloseBoard;
            view.ChangeKeys=delegate(int n) {
                var conflicts=keys.Set(n,model.Pref.FunctionKeys,model.Pref.DisableWinArrows,model.Pref.DisableWinSpace);model.Pref.Keys=n;model.Save();TrayText();
                if(conflicts.Count>0)Warn(conflicts);else Tell(keys.Navigation,view.Selected);
            };
            view.ToggleExtra=delegate{model.Pref.FunctionKeys=!keys.Extra;view.ChangeKeys(model.Pref.Keys);};
            view.ToggleWinArrows=delegate{model.Pref.DisableWinArrows=keys.WinArrows;view.ChangeKeys(model.Pref.Keys);};
            view.ToggleWinSpace=delegate{model.Pref.DisableWinSpace=keys.WinSpace;view.ChangeKeys(model.Pref.Keys);};
            view.Choose=delegate(Display target,int desk) {
                CloseBoard();Switch(target,desk);
            };
            view.ActivateClient=delegate(Client w) {
                CloseBoard();
                model.Activate(w);
            };
            view.FormClosed+=delegate {if(board==view)board=null;};
            view.Quit=delegate { if(!queued){queued=true;view.BeginInvoke((Action)Stop);} };
            view.Show();
        }
        void CancelSlide()
        {
            var previous=slide;slide=null;
            if(previous!=null&&!previous.IsDisposed)previous.Dispose();
        }
        void Switch(Display target,int n,int direction=0)
        {
            if(n<0 || n>=target.Names.Count) {Tell("该屏幕没有这个桌面",target);return;}
            CancelSlide();
            if(tip!=null&&!tip.IsDisposed)tip.Close();
            if(direction!=0 && n!=target.Current && !model.Pref.DisableSlide) {
                try {
                    slide=new Slide(target.Screen.WorkingArea,direction);
                    if(!slide.Cover())CancelSlide();
                } catch {CancelSlide();}
            }
            bool ok=model.Switch(target,n,true);
            if(!ok){CancelSlide();return;}
            if(slide==null)Tell(target.Describe(n),target);
            else {
                var active=slide;
                active.FormClosed+=delegate{
                    if(active!=slide)return;
                    slide=null;
                    if(!closed && target.Current==n)Tell(target.Describe(n),target);
                };
                active.Begin();
            }
        }
        void Key(int id)
        {
            if(closed)return;
            if(id==6){Stop();return;}
            if(board!=null && board.InMenu) return;
            if(id==1){Toggle();return;}
            var fg=Win.GetForegroundWindow();
            bool overview=board!=null;
            model.Refresh();
            var m=model.UnderMouse();
            int direction=(id==2||id==4)?-1:1;
            int next=m.Step(direction);
            // Stop at an edge without refocusing a window, cancelling an active
            // slide, dismissing the overview, or unpinning a stationary window.
            if(id>=2 && id<=5 && next==m.Current)return;
            CloseBoard();
            if(id==2||id==3)Switch(m,next,direction);
            else if(id>=10)Switch(m,id-10,Math.Sign(id-10-m.Current));
            else if(id==4||id==5) {
                Client w;
                if(overview||!model.Tracked.TryGetValue(fg,out w)||w.Monitor!=m) {Tell("请先点选鼠标所在屏幕的窗口",m);return;}
                if(model.Move(w,m,next))Tell("已移至  "+m.Describe(next),m);
            }
        }
        public void Stop()
        {
            if(closed)return;
            closed=true;pulse.Stop();corner.Stop();
            watch.Dispose();CancelSlide();
            model.SaveLayout();model.Ready=false;
            Microsoft.Win32.SystemEvents.SessionEnding-=Ending;
            keys.Dispose();
            if(tray!=null){tray.Visible=false;tray.Dispose();}
            CloseBoard();
            if(tip!=null&&!tip.IsDisposed)tip.Close();
            model.Free();
            ExitThread();
        }
    }

    static class Program
    {
        public static Process StartGuard()
        {
            string readyName=Win.Instance+".Ready"+Win.Pid;
            using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,readyName)) {
                var child=Process.Start(new ProcessStartInfo(Application.ExecutablePath,"--guard "+Win.Pid) { UseShellExecute=false, CreateNoWindow=true });
                if(child!=null && ready.WaitOne(4500) && !child.HasExited) return child;
                return null;
            }
        }
        public static void Guard(int pid)
        {
            try {
                using(var parent=Process.GetProcessById(pid)) {
                    using(var ready=EventWaitHandle.OpenExisting(Win.Instance+".Ready"+pid)) ready.Set();
                    parent.WaitForExit();
                }
            } catch { return; }
            Win.Recover(pid);
        }
        [STAThread] public static void Main(string[] args)
        {
            int parent;
            if(args.Length==2 && args[0]=="--guard" && int.TryParse(args[1],out parent)){ Guard(parent);return; }
            Win.Dpi();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            bool emergency=args.Contains("--restore");
            bool owner;
            using(var mutex=new Mutex(true,Win.Instance,out owner))
            using(var open=new EventWaitHandle(false,EventResetMode.AutoReset,Win.Instance+".Open"))
            using(var restore=new EventWaitHandle(false,EventResetMode.AutoReset,Win.Instance+".Restore")) {
                if(!owner) {
                    if(emergency) restore.Set();
                    else open.Set();
                    return;
                }
                if(emergency){Win.Recover(0);return;}
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                try {
                    using(var shell=new Shell(args.Contains("--tray"),open,restore)) {
                        Application.Run(shell);
                        shell.Stop();
                    }
                } catch(Exception ex) {
                    Win.Recover(Win.Pid);
                    MessageBox.Show("TwinSpace 已停止并尝试恢复窗口。\r\n"+ex.Message,"TwinSpace",MessageBoxButtons.OK,MessageBoxIcon.Error);
                } finally {Win.Recover(Win.Pid);mutex.ReleaseMutex();}
            }
        }
    }
}
