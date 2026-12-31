using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.IO;
using System.Windows.Forms;
using System.Web.Script.Serialization;

namespace TwinSpace
{
    public enum AppMode { Fixed, Everywhere, Independent }
    public class Assignment
    {
        public string ScreenId { get;set; }
        public int Desk { get;set; }
        public AppMode Mode { get;set; }
        public bool ApplyAtStart { get;set; }
    }
    public class Preferences
    {
        public Dictionary<string,List<string>> Names { get;set; }
        public Dictionary<string,Assignment> Rules { get;set; }
        public int Keys { get;set; }
        public bool Follow { get;set; }
        public bool HotCorner { get;set; }
        public bool? FunctionKeys { get;set; }
        public bool DisableWinArrows {get;set;}
        public bool DisableWinSpace {get;set;}
        public bool DisableSlide {get;set;}
        public bool SolidBoard {get;set;}
        public Preferences()
        {
            Names=new Dictionary<string,List<string>>();
            Rules=new Dictionary<string,Assignment>();
            Follow=true;
        }
        internal static readonly string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"TwinSpace");
        internal static string FileName=Path.Combine(Folder,"settings.json");
        internal static Preferences Load()
        {
            foreach(var path in new[]{FileName,FileName+".bak"}) {
                try {
                    if(!File.Exists(path)) continue;
                    var p=new JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(path));
                    if(p!=null && p.Names!=null && p.Rules!=null) {
                        p.Keys=Math.Max(0,Math.Min(2,p.Keys));
                        return p;
                    }
                } catch {}
            }
            return new Preferences();
        }
        internal bool Save()
        {
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(FileName));
                File.WriteAllText(FileName+".new",new JavaScriptSerializer().Serialize(this));
                if(File.Exists(FileName)) File.Replace(FileName+".new",FileName,FileName+".bak");
                else File.Move(FileName+".new",FileName);
                return true;
            } catch {return false;}
        }
    }

    class Display
    {
        public Screen Screen;
        public string Id {get {return Screen.DeviceName;}}
        public string Label {get {return "屏幕 "+Id.Substring(Id.LastIndexOf("DISPLAY",StringComparison.OrdinalIgnoreCase)+7);}}
        public List<string> Names;
        public int Current;
        public int StepFrom(int desk,int direction) {return Math.Max(0,Math.Min(Names.Count-1,desk+direction));}
        public int Step(int direction) {return StepFrom(Current,direction);}
        public string Describe(int desk) { return Label+"  ·  "+Names[desk]; }
    }
    class Client
    {
        public IntPtr H;
        public int Pid;
        public string Title,Exe,Desktop,Path;
        public int Desk;
        public Display Monitor;
        public bool Hidden,Sticky;
        public int ParkMode;
        public DateTime Pending,MovePending;
        public bool Valid {get {return Win.IsWindow(H) && Win.Owner(H)==Pid;}}
        public bool ShouldShow {get {return Sticky || Desk==Monitor.Current;}}
    }

    class Spaces
    {
        public const int Limit=8;
        public Preferences Pref;
        public List<Display> Displays=new List<Display>();
        public Dictionary<IntPtr,Client> Tracked=new Dictionary<IntPtr,Client>();
        public string Native;
        public Action<string,Display> Notify=delegate {};
        public Action Changed=delegate {};
        public Func<IntPtr,bool> Include=delegate { return true; };
        public Func<string> ReadDesktop=Win.Desktop;
        readonly Dictionary<string,Dictionary<string,int>> positions=new Dictionary<string,Dictionary<string,int>>();
        readonly HashSet<string> seen=new HashSet<string>();
        public bool Ready;
        LayoutBook book;
        bool scanning,saveWarning;
        public void Remember(LayoutBook value)
        {
            book=value;
            foreach(var pair in book.Selected)
                positions[pair.Key]=new Dictionary<string,int>(pair.Value);
        }
        public bool SaveLayout()
        {
            if(book==null||!Ready||scanning||Native==null)return false;
            bool ok=book.Save(this,positions);
            if(!ok&&!saveWarning)Notify("窗口布局保存失败，请检查本地存储",UnderMouse());
            saveWarning=!ok;
            return ok;
        }
        string layout;
        public Spaces(Preferences pref)
        {
            Pref=pref;
            Rebuild();
        }
        public void Save()
        {
            if(!Pref.Save()) Notify("保存失败，本次设置仅在退出前有效",UnderMouse());
            SaveLayout();
        }
        public Display At(Screen s){return Displays.FirstOrDefault(m=>m.Id==s.DeviceName)??Displays[0];}
        public Display UnderMouse(){return At(Screen.FromPoint(Cursor.Position));}
        public IEnumerable<Client> Here {get {return Tracked.Values.Where(w=>w.Desktop==Native && w.Valid);}}
        public Assignment Rule(string exe)
        {
            Assignment rule;
            return Pref.Rules.TryGetValue(Path.GetFileName(exe).ToLowerInvariant(),out rule)?rule:null;
        }
        bool Independent(Client w)
        {
            var rule=Rule(w.Exe);
            return rule!=null && rule.Mode==AppMode.Independent;
        }
        // An existing window was selected from the taskbar, Alt+Tab or the app itself.
        // Never adopt it into the desktop from which the user selected it.
        public bool FollowWindow(IntPtr h)
        {
            Client w;
            if(!Ready || scanning || !Tracked.TryGetValue(h,out w) || !w.Hidden || w.ShouldShow ||
               !w.Valid || w.Desktop!=Native || Native!=ReadDesktop() || Win.Tag(h)!=Win.Pid ||
               !Win.IsWindowVisible(h) || Win.IsIconic(h) || !Win.OnDesktop(h))return false;
            return FollowActive(w);
        }
        bool FollowActive(Client w)
        {
            Win.Clear(w.H);w.Hidden=false;w.ParkMode=0;
            return Switch(w.Monitor,w.Desk,false);
        }
        public void Activate(Client w)
        {
            if(!w.Valid || w.Desktop!=Native)return;
            if(!w.ShouldShow)Switch(w.Monitor,w.Desk,false);
            if(w.Valid)Win.Focus(w.H);
        }
        static string Layout(){return String.Join("|",Screen.AllScreens.Select(s=>s.DeviceName+s.Bounds.ToString()+s.Primary));}
        void Rebuild()
        {
            layout=Layout();
            Displays.Clear();
            foreach(var s in Screen.AllScreens.OrderBy(x=>x.Bounds.Left).ThenBy(x=>x.Bounds.Top)) {
                var m=new Display {Screen=s};
                if(!Pref.Names.TryGetValue(m.Id,out m.Names) || m.Names==null || m.Names.Count<1 || m.Names.Count>Limit)
                    Pref.Names[m.Id]=m.Names=new List<string>{"桌面 1","桌面 2","桌面 3"};
                Displays.Add(m);
            }
        }
        public void Free()
        {
            Win.Recover(Win.Pid);
            Tracked.Clear();seen.Clear();positions.Clear();
        }
        public void Refresh()
        {
            scanning=true;
            try {Scan();} finally {scanning=false;}
            SaveLayout();
        }
        void Scan()
        {
            if(layout!=Layout()) {
                Free();Rebuild();Changed();
                if(book!=null) {Native=null;Remember(book);}
                Notify("显示器布局已变化，已恢复窗口",UnderMouse());
            }
            string current=ReadDesktop();
            if(Native!=current) {
                if(Native!=null) positions[Native]=Displays.ToDictionary(m=>m.Id,m=>m.Current);
                Dictionary<string,int> saved;
                positions.TryGetValue(current,out saved);
                foreach(var m in Displays) {
                    int n;
                    m.Current=saved!=null && saved.TryGetValue(m.Id,out n)?Math.Max(0,Math.Min(m.Names.Count-1,n)):0;
                }
                Native=current;Changed();
            }
            bool existing=seen.Add(Native);
            var now=DateTime.UtcNow;
            foreach(var w in Tracked.Values.ToList()) {
                if(!w.Valid) {Tracked.Remove(w.H); continue;}
                if(w.Pending>now) continue;
                if(w.ParkMode!=0 && !w.Hidden)w.ParkMode=0;
                bool visible=Win.IsWindowVisible(w.H);
                if(w.Hidden) {
                    if(Win.Tag(w.H)!=Win.Pid) {Tracked.Remove(w.H); continue;}
                    if(w.ParkMode!=0 && visible && Win.IsIconic(w.H)) {
                        if(w.Desktop==Native && w.ShouldShow)SetVisible(w,true);
                        string name=Win.Title(w.H);
                        if(name.Length!=0)w.Title=name;
                        continue;
                    }
                    if(!visible) {
                        if(w.Desktop==Native && w.ShouldShow) SetVisible(w,true);
                        continue;
                    }
                    // Some apps reveal several windows for a single activation.
                    // Only the foreground one should change the selected desktop.
                    if(w.Desktop==Native && !w.ShouldShow && Win.OnDesktop(w.H)) {
                        if(Win.ForegroundRoot()==w.H && !Win.IsIconic(w.H))FollowActive(w);
                        else if(w.ParkMode!=0) {
                            if(!Win.Park(w.H,w.ParkMode)) Notify("无法保留任务栏入口",w.Monitor);
                            w.Pending=now.AddMilliseconds(400);
                        } else if(Win.Hide(w.H))w.Pending=now.AddMilliseconds(400);
                        continue;
                    }
                    if(w.Desktop!=Native)continue;
                    Win.Clear(w.H);w.Hidden=false;w.ParkMode=0;
                } else if(!visible) {
                    if(Win.Tag(w.H)==Win.Pid) {Win.Reveal(w.H);w.Pending=now.AddMilliseconds(400);}
                    else Tracked.Remove(w.H);
                    continue;
                } else if(Win.Tag(w.H)==Win.Pid) Win.Clear(w.H);
                if(w.Desktop!=Native || !Win.IsWindowVisible(w.H)) continue;
                if(!Win.IsIconic(w.H) && now>=w.MovePending) {
                    var screen=At(Screen.FromHandle(w.H));
                    if(screen!=w.Monitor) {w.Monitor=screen;w.Desk=screen.Current;}
                }
                string title=Win.Title(w.H);
                if(title.Length!=0) w.Title=title;
            }
            foreach(var h in Win.Windows()) {
                if(!Include(h)) continue;
                Client old;
                if(Tracked.TryGetValue(h,out old)) {
                    if(old.Desktop==Native || old.Hidden || !Win.IsWindowVisible(h) || !Win.OnDesktop(h)) continue;
                    Tracked.Remove(h);
                }
                if(!Win.Candidate(h)) continue;
                int pid=Win.Owner(h);
                string path=Win.Image(pid), exe=Path.GetFileName(path);
                if(Win.Blocked(exe,Win.Class(h))) continue;
                var m=At(Screen.FromHandle(h));
                var w=new Client { H=h,Pid=pid,Title=Win.Title(h),Exe=exe,Path=path,Desktop=Native,Monitor=m,Desk=m.Current };
                Tracked[h]=w;
                // Only a previously tagged live window may inherit its manual assignment.
                // New instances, even from the same exe, continue through the normal rules.
                if(existing && Ready && book!=null && book.Recall(w,Displays)) {
                    if(!SetVisible(w,w.ShouldShow))w.Desk=w.Monitor.Current;
                    continue;
                }
                var rule=Rule(exe);
                if(!Ready || rule==null || (existing&&!rule.ApplyAtStart))continue;
                if(rule.Mode==AppMode.Everywhere) {w.Sticky=true;continue;}
                if(rule.Mode!=AppMode.Fixed)continue;
                var target=Displays.FirstOrDefault(x=>x.Id==rule.ScreenId);
                if(target==null || rule.Desk<0 || rule.Desk>=target.Names.Count) continue;
                bool follow=!existing && Pref.Follow && Win.GetForegroundWindow()==h && !Win.IsIconic(h);
                if(follow && target.Current!=rule.Desk) Switch(target,rule.Desk,false);
                if(Move(w,target,rule.Desk) && !follow && w.Hidden) Notify(exe+"  →  "+target.Describe(rule.Desk),target);
            }
        }
        bool SetVisible(Client w,bool show)
        {
            if(!w.Valid) return false;
            bool park=!show && Independent(w) && Win.HasTaskButton(w.H);
            if(w.Hidden==!show && (show || park==(w.ParkMode!=0)))return true;
            if(show) {
                if(!Win.Reveal(w.H)) return false;
            } else {
                if(!Ready)return false;
                if(park) {
                    int mode=w.ParkMode!=0 && w.Pending>DateTime.UtcNow?w.ParkMode:
                        Win.IsIconic(w.H)?2:Win.IsZoomed(w.H)?3:1;
                    if(Win.Park(w.H,mode))w.ParkMode=mode;
                    else if(!Win.Hide(w.H))return false;
                } else {
                    if(w.Hidden && w.ParkMode!=0 && !Win.Reveal(w.H))return false;
                    w.ParkMode=0;
                    if(!Win.Hide(w.H))return false;
                }
            }
            w.Hidden=!show;
            w.Pending=DateTime.UtcNow.AddMilliseconds(360);
            return true;
        }
        public bool Switch(Display m,int desk,bool focus)
        {
            if(!Ready || desk<0 || desk>=m.Names.Count || !Displays.Contains(m)) return false;
            var group=Here.Where(w=>w.Monitor==m && !w.Sticky).ToList();
            m.Current=desk;
            bool ok=true;
            foreach(var w in group.OrderByDescending(x=>x.ShouldShow)) {
                if(w.Hidden==!w.ShouldShow) continue;
                if(!w.Hidden && Win.Tag(w.H)!=Win.Pid && !Win.OnDesktop(w.H)) continue;
                if(!SetVisible(w,w.ShouldShow)) ok=false;
            }
            if(focus) {
                var active=group.FirstOrDefault(w=>w.ShouldShow && (!Win.IsIconic(w.H)||w.ParkMode==1||w.ParkMode==3));
                if(active!=null) Win.Focus(active.H,active.ParkMode==1||active.ParkMode==3);
            }
            if(!ok) Notify("部分窗口未响应，可能需要更高权限",m);
            SaveLayout();
            return ok;
        }
        public bool Move(Client w,Display dest,int desk)
        {
            if(!Ready || !w.Valid || w.Desktop!=Native || !Displays.Contains(dest) || desk<0 || desk>=dest.Names.Count) return false;
            bool different=dest!=w.Monitor;
            if(different) {
                // Placement of maximized/minimized windows must be applied to a visible HWND.
                if(w.Hidden && (Win.IsZoomed(w.H)||Win.IsIconic(w.H)) && !SetVisible(w,true)) return false;
                if(!Win.Relocate(w.H,w.Monitor.Screen,dest.Screen)) {
                    SetVisible(w,w.ShouldShow);Notify("此应用不允许跨屏移动",dest);return false;
                }
                w.MovePending=DateTime.UtcNow.AddMilliseconds(900);
            }
            w.Monitor=dest;w.Desk=desk;w.Sticky=false;
            if(!SetVisible(w,w.ShouldShow)) {
                if(!w.Hidden) w.Desk=dest.Current;
                Notify("窗口未响应，请检查应用权限",dest); return false;
            }
            SaveLayout();
            return true;
        }
        public void ToggleSticky(Client w)
        {
            if(!w.Valid) return;
            w.Sticky=!w.Sticky;
            if(!w.Sticky)w.Desk=w.Monitor.Current;
            SetVisible(w,true);
            SaveLayout();
        }
        public void Assign(string exe,Display m,int desk)
        {
            string key=Path.GetFileName(exe).ToLowerInvariant();
            if(m==null) Pref.Rules.Remove(key);
            else Pref.Rules[key]=new Assignment { ScreenId=m.Id,Desk=desk };
            Save();
        }
        public bool Configure(string exe,AppMode? mode,Display target=null,int desk=0)
        {
            if(mode==AppMode.Fixed && (!Displays.Contains(target)||desk<0||desk>=target.Names.Count))return false;
            string key=Path.GetFileName(exe).ToLowerInvariant();
            var previous=Rule(key);
            if(mode==null)Pref.Rules.Remove(key);
            else Pref.Rules[key]=new Assignment {Mode=mode.Value,ScreenId=target==null?null:target.Id,
                Desk=desk,ApplyAtStart=true};
            bool ok=true;
            foreach(var w in Here.Where(c=>String.Equals(c.Exe,key,StringComparison.OrdinalIgnoreCase)).ToArray()) {
                if(mode==AppMode.Fixed) {if(!Move(w,target,desk))ok=false;continue;}
                if(mode!=null || (previous!=null && previous.Mode==AppMode.Everywhere))
                    w.Sticky=mode==AppMode.Everywhere;
                if(!SetVisible(w,w.ShouldShow))ok=false;
            }
            Save();
            return ok;
        }
        public int Add(Display m)
        {
            if(m.Names.Count>=Limit) return -1;
            int n=m.Names.Count+1;
            while(m.Names.Contains("桌面 "+n)) n++;
            m.Names.Add("桌面 "+n);Save();return m.Names.Count-1;
        }
        public void Delete(Display m,int index)
        {
            if(m.Names.Count<=1 || index<0 || index>=m.Names.Count) return;
            int near=index>0?index-1:0;
            if(m.Current==index) Switch(m,index>0?index-1:1,false);
            if(m.Current>index) m.Current--;
            m.Names.RemoveAt(index);
            foreach(var saved in positions.Values) {
                if(saved.ContainsKey(m.Id) && saved[m.Id]>=index) saved[m.Id]=Math.Max(0,saved[m.Id]-1);
            }
            foreach(var w in Tracked.Values.Where(w=>w.Monitor==m)) {
                if(w.Desk==index) w.Desk=near;
                else if(w.Desk>index) w.Desk--;
                if(w.Desktop==Native) SetVisible(w,w.ShouldShow);
            }
            foreach(var r in Pref.Rules.Values.Where(r=>r!=null && r.ScreenId==m.Id)) {
                if(r.Desk==index) r.Desk=near;
                else if(r.Desk>index) r.Desk--;
            }
            Save();
        }
    }
}
