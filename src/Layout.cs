using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;

namespace TwinSpace
{
    public class SavedWindow
    {
        public string Monitor {get;set;}
        public int Desk {get;set;}
        public bool Sticky {get;set;}
        public int X {get;set;} public int Y {get;set;}
        public int Width {get;set;} public int Height {get;set;}
        public int Mode {get;set;}
        public bool RestoreMax {get;set;}
    }
    public class SavedLayout
    {
        public int Version {get;set;}
        public Dictionary<string,Dictionary<string,int>> Selected {get;set;}
        public Dictionary<string,Dictionary<string,SavedWindow>> Groups {get;set;}
        public SavedLayout()
        {
            Version=1;
            Selected=new Dictionary<string,Dictionary<string,int>>();
            Groups=new Dictionary<string,Dictionary<string,SavedWindow>>();
        }
    }

    static partial class Win
    {
        [DllImport("user32")] static extern bool SetWindowPlacement(IntPtr h,ref Placement p);
        // A property lives on the window, not on our process. It survives an upgrade
        // and disappears on HWND destruction. A new window cannot inherit an old ID.
        internal static string LayoutId(IntPtr h,bool create)
        {
            var key=Marker+".layout1";
            var tag=GetProp(h,key);
            if(tag==IntPtr.Zero && create) {
                tag=new IntPtr(BitConverter.ToInt64(Guid.NewGuid().ToByteArray(),0));
                if(!SetProp(h,key,tag))return null;
            }
            return tag==IntPtr.Zero?null:tag.ToInt64().ToString("X16");
        }
        internal static SavedWindow RememberPosition(Client w)
        {
            var item=new SavedWindow{Monitor=w.Monitor.Id,Desk=w.Desk,Sticky=w.Sticky};
            var place=new Placement {length=Marshal.SizeOf(typeof(Placement))};
            if(!GetWindowPlacement(w.H,ref place))return item;
            var s=w.Monitor.Screen;
            Rectangle normal=place.normal.Rect;
            item.Mode=w.Hidden && w.ParkMode!=0?w.ParkMode:IsIconic(w.H)?2:IsZoomed(w.H)?3:1;
            item.RestoreMax=item.Mode==2&&(place.flags&2)!=0;
            if(item.Mode==1 && !IsIconic(w.H)) {
                R current;
                if(GetWindowRect(w.H,out current)) {
                    normal=current.Rect;
                    normal.Offset(s.Bounds.X-s.WorkingArea.X,s.Bounds.Y-s.WorkingArea.Y);
                }
            }
            if(normal.Width<1||normal.Height<1||!normal.IntersectsWith(s.Bounds))return item;
            item.X=normal.X-s.Bounds.X;item.Y=normal.Y-s.Bounds.Y;
            item.Width=normal.Width;item.Height=normal.Height;
            return item;
        }
        internal static void RestorePosition(Client w,SavedWindow saved,Display dest)
        {
            var screen=dest.Screen;
            if(saved.Width<=0||saved.Height<=0||saved.Width>64000||saved.Height>64000||
               Math.Abs((long)saved.X)>64000||Math.Abs((long)saved.Y)>64000||saved.Mode<1||saved.Mode>3)return;
            var area=screen.WorkingArea;
            int x=saved.X,y=saved.Y;
            if(x>area.Width-48||x+saved.Width<48||y>area.Height-32||y+saved.Height<32){x=0;y=0;}
            var place=new Placement {length=Marshal.SizeOf(typeof(Placement))};
            if(!GetWindowPlacement(w.H,ref place))return;
            int mode=IsIconic(w.H)?2:IsZoomed(w.H)?3:1;
            var want=new Rectangle(screen.Bounds.X+x,screen.Bounds.Y+y,saved.Width,saved.Height);
            if(mode==saved.Mode && mode!=1 && place.normal.Rect==want &&
                (mode!=2||((place.flags&2)!=0)==saved.RestoreMax))return;
            if(saved.Mode==1 && mode==1) {
                R current;
                int sx=area.X+x, sy=area.Y+y;
                if(GetWindowRect(w.H,out current)&&current.Rect==new Rectangle(sx,sy,saved.Width,saved.Height))return;
                Quiet(w.H);
                SetWindowPos(w.H,IntPtr.Zero,sx,sy,saved.Width,saved.Height,Keep);
            } else {
                Quiet(w.H);
                place.normal=new R(want);
                place.flags=4|(saved.Mode==2 && saved.RestoreMax?2:0);
                place.showCmd=saved.Mode==1?1:saved.Mode==2?7:3;
                SetWindowPlacement(w.H,ref place);
            }
            w.MovePending=DateTime.UtcNow.AddMilliseconds(900);
        }
    }

    sealed class LayoutBook
    {
        public static string DefaultPath {get{return Path.Combine(Preferences.Folder,"layout.json");}}
        readonly string file;
        readonly JavaScriptSerializer json=new JavaScriptSerializer();
        readonly SavedLayout data;
        string written;
        bool usingBackup;
        public Dictionary<string,Dictionary<string,int>> Selected {get{return data.Selected;}}
        public LayoutBook(string path)
        {
            file=path;
            foreach(var candidate in new[]{path,path+".bak"}) {
                try {
                    if(!File.Exists(candidate))continue;
                    var raw=File.ReadAllText(candidate);
                    var doc=json.Deserialize<SavedLayout>(raw);
                    if(doc==null||doc.Version!=1||doc.Selected==null||doc.Groups==null||
                        doc.Selected.Values.Any(v=>v==null)||doc.Groups.Values.Any(v=>v==null))continue;
                    data=doc;usingBackup=candidate!=path;if(!usingBackup)written=raw;return;
                }catch{}
            }
            data=new SavedLayout();
        }
        internal bool Recall(Client w,List<Display> displays)
        {
            Dictionary<string,SavedWindow> group;
            SavedWindow entry;
            var key=Win.LayoutId(w.H,false);
            if(key==null || !data.Groups.TryGetValue(w.Desktop,out group) ||
                !group.TryGetValue(key,out entry)||entry==null)return false;
            var dest=displays.FirstOrDefault(d=>d.Id==entry.Monitor);
            if(dest==null||entry.Desk<0||entry.Desk>=dest.Names.Count)return false;
            if(dest!=w.Monitor) {
                if(!Win.Relocate(w.H,w.Monitor.Screen,dest.Screen))return false;
                w.MovePending=DateTime.UtcNow.AddMilliseconds(900);
            }
            Win.RestorePosition(w,entry,dest);
            w.Monitor=dest;w.Desk=entry.Desk;w.Sticky=entry.Sticky;
            return true;
        }
        public bool Save(Spaces model,Dictionary<string,Dictionary<string,int>> positions)
        {
            try {
                foreach(var p in positions)data.Selected[p.Key]=new Dictionary<string,int>(p.Value);
                data.Selected[model.Native]=model.Displays.ToDictionary(d=>d.Id,d=>d.Current);
                Dictionary<string,SavedWindow> last;
                data.Groups.TryGetValue(model.Native,out last);
                var current=new Dictionary<string,SavedWindow>();
                foreach(var w in model.Here.OrderBy(v=>v.H.ToInt64())) {
                    string key=Win.LayoutId(w.H,true);
                    if(key==null)continue;
                    SavedWindow entry;
                    if(w.MovePending>DateTime.UtcNow && last!=null && last.TryGetValue(key,out entry) &&
                       entry!=null && entry.Monitor==w.Monitor.Id && entry.Width>0) {
                        entry.Desk=w.Desk;entry.Sticky=w.Sticky;
                    } else entry=Win.RememberPosition(w);
                    current[key]=entry;
                }
                data.Groups[model.Native]=current;
                return Flush();
            } catch{return false;}
        }
        public bool Flush()
        {
            try {
                string raw=json.Serialize(data);
                if(raw==written)return true;
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllText(file+".new",raw);
                if(File.Exists(file))File.Replace(file+".new",file,usingBackup?null:file+".bak");
                else File.Move(file+".new",file);
                usingBackup=false;written=raw;return true;
            } catch{return false;}
        }
    }
}
