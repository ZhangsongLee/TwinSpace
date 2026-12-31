using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using System.IO;
namespace TwinSpace
{
    sealed class MenuColors : ProfessionalColorTable
    {
        static readonly Color bg=Art.C(0x222a38),highlight=Art.C(0x355580),line=Art.C(0x465363);
        public override Color ToolStripDropDownBackground {get{return bg;}}
        public override Color ImageMarginGradientBegin {get{return bg;}}
        public override Color ImageMarginGradientMiddle {get{return bg;}}
        public override Color ImageMarginGradientEnd {get{return bg;}}
        public override Color CheckBackground {get{return highlight;}}
        public override Color CheckPressedBackground {get{return highlight;}}
        public override Color CheckSelectedBackground {get{return highlight;}}
        public override Color MenuItemSelected {get{return highlight;}}
        public override Color MenuItemSelectedGradientBegin {get{return highlight;}}
        public override Color MenuItemSelectedGradientEnd {get{return highlight;}}
        public override Color MenuItemBorder {get{return highlight;}}
        public override Color MenuBorder {get{return line;}}
        public override Color SeparatorDark {get{return line;}}
        public override Color SeparatorLight {get{return bg;}}
    }
    sealed class MenuLook : ToolStripProfessionalRenderer
    {
        public MenuLook():base(new MenuColors()) {RoundedEdges=false;}
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor=e.Item.Enabled?Art.White:Art.Soft;
            base.OnRenderItemText(e);
        }
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor=Art.Soft;base.OnRenderArrow(e);
        }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var r=e.ImageRectangle;var g=e.Graphics;
            var state=g.Save();g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var pen=new Pen(Art.Blue,Math.Max(2,r.Width/8)))
                g.DrawLines(pen,new[]{new Point(r.X+r.Width/8,r.Y+r.Height/2),new Point(r.X+r.Width*2/5,r.Y+r.Height*3/4),
                    new Point(r.Right-r.Width/8,r.Y+r.Height/5)});
            g.Restore(state);
        }
    }
    class Tile
    {
        public Display Monitor;
        public int Index;
        public Rectangle Rect;
    }
    class Board : Form
    {
        public readonly Spaces Model;
        public Display Selected;
        public int Desk;
        public bool All;
        public List<Tile> Tiles=new List<Tile>();
        public Dictionary<Client,Rectangle> Cards=new Dictionary<Client,Rectangle>();
        public Action<Client> ActivateClient;
        public Action<Display,int> Choose;
        public Action CloseBoard;
        public Action Quit;
        public Action<int> ChangeKeys;
        public Action CornerChanged;
        public Func<string> Hotkeys;
        public Func<string> SwitchKeys=delegate{return "Win + ← / →";};
        public Func<bool> ExtraKeys=delegate{return false;};
        public Func<bool> AltWinKeys=delegate{return false;};
        public Action ToggleExtra;
        public Func<bool> PhysicalKeys=delegate{return false;};
        public Func<bool> WinArrows=delegate{return false;};
        public Action ToggleWinArrows;
        public Func<bool> WinSpace=delegate{return true;};
        public Action ToggleWinSpace;
        public Action<string> Feedback;
        public bool InMenu;
        readonly Display home;
        readonly Dictionary<string,Icon> icons=new Dictionary<string,Icon>();
        readonly Dictionary<Client,IntPtr> live=new Dictionary<Client,IntPtr>();
        readonly List<Display> top=new List<Display>();
        readonly ToolTip detail=new ToolTip {InitialDelay=400,ReshowDelay=130,AutoPopDelay=6500,ShowAlways=true};
        Client hovered;
        float scale;
        int margin,space,body,bar,banner,caption,footer,control;
        Rectangle assign,settings,exit,filter,prev,next;
        int page,total;
        const int PerPage=10;
        string appFilter;
        Client down;
        bool dragging,watchingClicks,lostFocus;
        Point origin,mouse=new Point(-1,-1);
        Bitmap backdrop;
        public Board(Spaces model,Display m)
        {
            Model=model;Selected=home=m;Desk=m.Current;All=true;
            Text="TwinSpace  ·  空间总览";
            StartPosition=FormStartPosition.Manual;FormBorderStyle=FormBorderStyle.None;
            AutoScaleMode=AutoScaleMode.None;
            TopMost=true;ShowInTaskbar=false;KeyPreview=true;DoubleBuffered=true;
            SetStyle(ControlStyles.ResizeRedraw,true);
            Bounds=BoardArea();
            BackColor=Art.Dark;
            Feedback=delegate(string s){Model.Notify(s,home);};
            Hotkeys=delegate{return "Ctrl + Alt";};
            CloseBoard=delegate {Close();};Quit=CloseBoard;
        }
        protected override CreateParams CreateParams {
            get {var p=base.CreateParams;p.ExStyle|=0x80;return p;}
        }
        Rectangle BoardArea()
        {
            var area=home.Screen.WorkingArea;
            double ratio=Math.Min(2.5,Math.Min(area.Width/1300.0,area.Height/785.0));
            int w=(int)(1160*ratio),h=(int)(664*ratio);
            return new Rectangle(area.X+(area.Width-w)/2,area.Y+(area.Height-h)/2,w,h);
        }
        void Surface()
        {
            if(backdrop!=null){backdrop.Dispose();backdrop=null;}
            if(!Model.Pref.SolidBoard) {
                if(!Visible)backdrop=Art.Glass(Bounds);
                Opacity=.944;
            } else Opacity=1;
            Invalidate();
        }
        protected override void SetVisibleCore(bool value)
        {
            if(value && !Visible) {
                Bounds=BoardArea();Surface();
                using(var path=Art.Curve(ClientRectangle,Math.Max(14,Width/50)))Region=new Region(path);
            }
            base.SetVisibleCore(value);
        }
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Bounds=BoardArea();Reflow();Activate();
        }
        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if(Visible) {
                if(!watchingClicks && IsHandleCreated)watchingClicks=Win.WatchClicks(Handle);
            } else StopClicks();
        }
        void StopClicks()
        {
            if(watchingClicks)Win.WatchClicks(IntPtr.Zero);
            watchingClicks=false;lostFocus=false;
        }
        protected override void OnHandleDestroyed(EventArgs e)
        {
            StopClicks();base.OnHandleDestroyed(e);
        }
        protected override void OnActivated(EventArgs e)
        {
            lostFocus=false;base.OnActivated(e);
        }
        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if(!IsHandleCreated || !Visible || Disposing || IsDisposed)return;
            lostFocus=true;
            // Let Windows finish activating a menu or an owned dialog first.
            BeginInvoke((Action)CheckFocus);
        }
        bool CanDismiss()
        {
            return !IsDisposed && !Disposing && IsHandleCreated && Visible &&
                !InMenu && Enabled && Win.IsWindowEnabled(Handle);
        }
        void CheckFocus()
        {
            if(!lostFocus || !CanDismiss())return;
            var active=Win.GetForegroundWindow();
            if(active!=IntPtr.Zero && Win.Owner(active)==Win.Pid)return;
            CloseBoard();
        }
        protected override void WndProc(ref Message msg)
        {
            const int WM_INPUT=0xff;
            if(msg.Msg==WM_INPUT && watchingClicks && Win.MousePressed(msg.LParam) &&
               CanDismiss() && down==null && !dragging) {
                Point p=PointToClient(Cursor.Position);
                if(!ClientRectangle.Contains(p) || (Region!=null && !Region.IsVisible(p)))
                    BeginInvoke((Action)delegate {if(CanDismiss())CloseBoard();});
            }
            base.WndProc(ref msg);
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing) {
                DropPreview();
                detail.Dispose();
                if(backdrop!=null)backdrop.Dispose();
                foreach(var i in icons.Values)if(i!=null)i.Dispose();
                icons.Clear();
            }
            base.Dispose(disposing);
        }
        int S(double units){return (int)Math.Round(scale*units);}
        int Theme(Display m,int desk){return (Model.Displays.IndexOf(m)*3+desk)%6;}
        Icon AppIcon(Client w)
        {
            Icon icon;
            if(!icons.TryGetValue(w.Path,out icon)){
                try {icon=Icon.ExtractAssociatedIcon(w.Path);}catch {icon=null;}
                icons[w.Path]=icon;
            }
            return icon;
        }
        void IconAt(Graphics g,Client w,Rectangle r)
        {
            Icon icon=AppIcon(w);
            if(icon!=null)g.DrawIcon(icon,r);
            else {Art.Fill(g,r,r.Width/4,Art.C(0x3b6092));Art.Text(g,w.Exe.Substring(0,1).ToUpperInvariant(),r,r.Width*.56f,Art.White,true,true);}
        }
        public void DropPreview()
        {
            foreach(var id in live.Values) Win.DwmUnregisterThumbnail(id);
            live.Clear();
        }
        Rectangle Picture(Rectangle r)
        {
            return new Rectangle(r.X+S(5),r.Y+S(5),r.Width-S(10),r.Height-S(6)-caption);
        }
        public void Previews()
        {
            if(!Visible||InMenu||dragging||!IsHandleCreated) return;
            foreach(var pair in Cards) {
                var w=pair.Key;
                if((w.Hidden && w.ParkMode==0)||!w.Valid||live.ContainsKey(w)) continue;
                var id=Win.Preview(Handle,w.H,Picture(pair.Value));
                if(id!=IntPtr.Zero) live.Add(w,id);
            }
        }
        public void Reflow()
        {
            if(IsDisposed) return;
            DropPreview();
            scale=(float)Math.Max(.42,Math.Min(3,Math.Min(Width/1160.0,Height/664.0)));
            margin=S(25);space=S(13);bar=S(59);banner=S(144);footer=S(45);caption=S(35);control=S(30);
            body=bar+banner+S(53);
            exit=new Rectangle(Width-margin-control,S(15),control,control);
            settings=new Rectangle(exit.X-S(75),exit.Y,S(61),control);
            assign=new Rectangle(settings.X-S(96),exit.Y,S(88),control);
            filter=new Rectangle(Width-margin-S(163),bar+banner+S(11),S(163),S(31));
            prev=new Rectangle(Width/2-S(77),Height-footer+S(8),S(32),S(28));
            next=new Rectangle(Width/2+S(45),prev.Y,S(32),S(28));
            top.Clear();top.AddRange(Model.Displays);
            if(top.Count>2) {
                top.Remove(Selected);top.Insert(0,Selected);
                top.RemoveRange(2,top.Count-2);
            }
            Tiles.Clear();
            int group=(Width-2*margin-space*(top.Count-1))/top.Count;
            foreach(var m in top) {
                int gap=m.Names.Count>=6?S(8):S(11), plus=m.Names.Count>=Spaces.Limit?0:S(39);
                int tw=Math.Min(S(164),(group-S(30)-plus-gap*(m.Names.Count-1))/m.Names.Count);
                int left=margin+top.IndexOf(m)*(group+space)+S(15);
                for(int i=0;i<m.Names.Count;i++) {
                    Tiles.Add(new Tile {Monitor=m,Index=i,Rect=new Rectangle(left,bar+S(35),tw,S(103))});
                    left+=tw+gap;
                }
                if(plus>0) Tiles.Add(new Tile{Monitor=m,Index=-1,Rect=new Rectangle(left,bar+S(35),S(28),S(74))});
            }
            Cards.Clear();
            var items=Items();
            total=items.Count;page=Math.Max(0,Math.Min(page,(total-1)/PerPage));
            var shown=items.Skip(page*PerPage).Take(PerPage).ToList();
            int n=shown.Count;
            int cols=n<=3?Math.Max(1,n):n==4?2:n<=6?3:n<=8?4:5;
            int rows=n>3?2:1;
            int availH=Height-footer-body;
            int rw=Math.Min((Width-2*margin-(cols-1)*space)/cols,S(rows==2?428:660));
            int rh=Math.Min((availH-(rows-1)*space)/rows,(int)(rw*.62)+caption);
            int y=body+(availH-rh*rows-space*(rows-1))/2;
            for(int i=0;i<n;i++) {
                int count=Math.Min(cols,n-(i/cols)*cols);
                int x=(Width-(count*rw+(count-1)*space))/2+(i%cols)*(rw+space);
                Cards[shown[i]]=new Rectangle(x,y+i/cols*(rh+space),rw,rh);
            }
            Previews();Invalidate();
        }
        List<Client> Items()
        {
            return Model.Here.Where(w=>All ? appFilter==null||String.Equals(w.Exe,appFilter,StringComparison.OrdinalIgnoreCase)
                    : (w.Monitor==Selected && (w.Desk==Desk || w.Sticky)))
                .OrderBy(w=>Model.Displays.IndexOf(w.Monitor)).ThenBy(w=>w.Desk).ThenBy(w=>w.Exe).ThenBy(w=>w.H.ToInt64()).ToList();
        }
        public void Pulse()
        {
            if(InMenu||down!=null||IsDisposed) return;
            var items=Items();
            if(items.Count!=total || !items.Skip(page*PerPage).Take(PerPage).SequenceEqual(Cards.Keys)) Reflow();
            else Invalidate();
        }
        void Label(Graphics g,string s,Rectangle r,int size,Color c,bool bold,bool center)
        {Art.Text(g,s,r,S(size),c,bold,center);}
        void Button(Graphics g,string s,Rectangle r)
        {
            Art.Box(g,r,S(9),Art.Fade(Art.White,r.Contains(mouse)?49:18),Art.Fade(Art.White,27),1);
            Label(g,s,r,s=="×"?20:13,Art.White,false,true);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            if(scale==0) return;
            if(backdrop==null || backdrop.Size!=ClientSize) {
                if(backdrop!=null)backdrop.Dispose();
                backdrop=new Bitmap(Width,Height);
                using(var bg=Graphics.FromImage(backdrop)) Art.Back(bg,ClientRectangle);
            }
            g.DrawImageUnscaled(backdrop,0,0);
            Art.Box(g,Art.Pad(ClientRectangle,1),S(23),Color.Transparent,Art.Fade(Art.White,54),1);
            Art.Logo(g,new Rectangle(margin,S(16),S(29),S(29)));
            Label(g,"TwinSpace",new Rectangle(margin+S(39),S(11),S(116),S(37)),18,Art.White,true,false);
            Art.Fill(g,new Rectangle(margin+S(154),S(22),1,S(16)),0,Art.Fade(Art.White,72));
            Label(g,"窗口总览",new Rectangle(margin+S(169),S(12),S(160),S(37)),14,Art.Soft,false,false);
            Button(g,"应用分配",assign);Button(g,"设置",settings);Button(g,"×",exit);
            int group=(Width-2*margin-space*(top.Count-1))/Math.Max(top.Count,1);
            foreach(var m in top) {
                int x=margin+top.IndexOf(m)*(group+space);
                var outer=new Rectangle(x,bar,group,banner);
                Art.Box(g,outer,S(15),Art.Fade(Art.Dark,81),Art.Fade(Art.White,36),1);
                var monitor=new Rectangle(x+S(16),bar+S(11),S(16),S(10));
                Art.Box(g,monitor,S(2),Color.Transparent,m==home?Art.Blue:Art.Soft,Math.Max(1,S(1.2)));
                Art.Fill(g,new Rectangle(monitor.X+S(4),monitor.Bottom+S(2),S(8),Math.Max(1,S(1.3))),1,m==home?Art.Blue:Art.Soft);
                Label(g,m.Label+(m.Screen.Primary?"   ·   主屏":""),new Rectangle(x+S(41),bar+S(2),group-S(155),S(29)),13,Art.White,true,false);
                if(m==home) {
                    Art.Fill(g,new Rectangle(outer.Right-S(88),bar+S(14),S(6),S(6)),S(3),Art.C(0x72e0c1));
                    Label(g,"当前屏幕",new Rectangle(outer.Right-S(75),bar+S(2),S(70),S(29)),12,Art.Soft,false,false);
                }
            }
            var list=Model.Here.ToList();
            foreach(var t in Tiles) {
                var r=t.Rect; bool over=r.Contains(mouse);var m=t.Monitor;
                if(t.Index<0){
                    Art.Box(g,r,S(10),Art.Fade(Art.White,over?37:10),over?Art.Blue:Art.Fade(Art.White,33),1);
                    Label(g,"+",r,24,over?Art.White:Art.Soft,false,true);continue;
                }
                bool current=t.Index==m.Current;
                bool selected=!All && t.Index==Desk && m==Selected;
                var pic=new Rectangle(r.X,r.Y,r.Width,S(74));
                int radius=S(8);
                if(current||selected||over) Art.Box(g,Art.Pad(pic,-S(3)),radius+S(3),Color.Transparent,
                    over?(dragging?Art.C(0x79ffd5):Art.White):selected||current?Art.Blue:Art.Fade(Art.White,132),Math.Max(1,S(2)));
                Art.Scene(g,pic,radius,Theme(m,t.Index));
                var windows=list.Where(w=>w.Monitor==m && (w.Desk==t.Index||w.Sticky)).ToList();
                int iconSize=S(19);
                int x=r.X+S(8), y=pic.Bottom-iconSize-S(7);
                int draw=Math.Max(0,Math.Min(4,(r.Width-S(14))/(iconSize+S(4))));
                foreach(var w in windows.Take(draw)) {
                    Art.Fill(g,new Rectangle(x-S(2),y-S(2),iconSize+S(4),iconSize+S(4)),S(7),Art.Fade(Art.Dark,125));
                    IconAt(g,w,new Rectangle(x,y,iconSize,iconSize));x+=iconSize+S(5);
                }
                if(current) Art.Fill(g,new Rectangle(pic.Right-S(15),pic.Y+S(7),S(7),S(7)),S(4),Art.White);
                Label(g,m.Names[t.Index],new Rectangle(r.X,pic.Bottom+S(4),r.Width,S(25)),12,selected||current?Art.White:Art.Soft,selected||current,true);
            }
            string head=All?(appFilter==null?"全部窗口":appFilter):Selected.Describe(Desk);
            Label(g,head+"   ·   "+total,new Rectangle(margin,filter.Y,filter.X-margin-S(15),filter.Height),16,Art.White,true,false);
            Art.Box(g,filter,S(10),Art.Fade(Art.Dark,120),Art.Fade(Art.White,27),1);
            for(int i=0;i<2;i++) {
                var r=new Rectangle(filter.X+i*filter.Width/2,filter.Y,filter.Width/2,filter.Height);
                bool active=All==(i==1) && (!All||appFilter==null);
                if(active) Art.Box(g,Art.Pad(r,S(3)),S(7),Art.Fade(Art.White,42),Art.Fade(Art.White,30),1);
                Label(g,i==0?"此桌面":"全部窗口",r,12,active?Art.White:Art.Soft,active,true);
            }
            foreach(var pair in Cards) DrawCard(g,pair.Key,pair.Value);
            if(Cards.Count==0) {
                int cy=(Height-footer+body)/2;
                var empty=new Rectangle(Width/2-S(56),cy-S(84),S(112),S(66));
                Art.Scene(g,empty,S(11),Theme(Selected,Desk));
                Label(g,"这里还没有窗口",new Rectangle(0,cy,Width,S(35)),21,Art.White,true,true);
                Label(g,"选择「全部窗口」，再把窗口拖到上方的桌面",new Rectangle(0,cy+S(38),Width,S(31)),15,Art.Soft,false,true);
            }
            int low=Height-footer;
            Label(g,dragging?"松开放到目标桌面   ·   拖到 + 新建桌面":"拖到上方移动窗口    ·    右键设置应用或桌面",
                new Rectangle(margin,low,Width/2-margin-S(90),footer),12,Art.Soft,false,false);
            if(total>PerPage) {
                Button(g,"‹",prev);Button(g,"›",next);
                Label(g,(page+1)+" / "+((total+PerPage-1)/PerPage),new Rectangle(prev.Right,prev.Y,next.X-prev.Right,prev.Height),14,Art.White,false,true);
            }
            var tip=new Rectangle(Width-S(325)-margin,low,S(325),footer);
            Label(g,(WinArrows()?"Win + ← / →":SwitchKeys())+"  切换桌面     ·     "+(WinSpace()?"Win + 空格":"Esc")+"  收起",tip,12,Art.Soft,false,true);
            if(dragging&&down!=null) {
                var box=new Rectangle(mouse.X+S(14),mouse.Y+S(12),S(242),S(56));
                if(box.Right>Width) box.X=mouse.X-box.Width-S(14);
                Art.Box(g,box,S(14),Art.C(0x223958),Art.Blue,S(2));
                IconAt(g,down,new Rectangle(box.X+S(12),box.Y+S(12),S(32),S(32)));
                Label(g,down.Title,new Rectangle(box.X+S(55),box.Y,box.Width-S(66),box.Height),14,Art.White,true,false);
            }
        }
        void DrawCard(Graphics g,Client w,Rectangle r)
        {
            bool hover=!dragging&&r.Contains(mouse);
            Art.Fill(g,new Rectangle(r.X,r.Y+S(3),r.Width,r.Height),S(13),Art.Fade(Color.Black,44));
            Art.Box(g,r,S(13),Art.Fade(Art.White,hover?39:20),hover?Art.Blue:Art.Fade(Art.White,37),hover?S(2):1);
            var area=Picture(r);
            Art.Fill(g,area,S(9),Art.Fade(Art.C(0x070c14),154));
            if(!live.ContainsKey(w)) {
                int d=Math.Min(S(44),area.Height/2);
                var c=Art.Accent(Theme(w.Monitor,w.Desk));
                var state=g.Save();
                using(var clip=Art.Curve(area,S(9)))g.SetClip(clip,CombineMode.Intersect);
                Art.Glow(g,new Rectangle(area.Left-area.Width/3,area.Top-area.Height,area.Width*5/3,area.Height*5/2),Art.Fade(c,60));
                g.Restore(state);
                if(d>=12) IconAt(g,w,new Rectangle(area.Left+(area.Width-d)/2,area.Top+(area.Height-d)/2-S(12),d,d));
                Label(g,Path.GetFileNameWithoutExtension(w.Exe),new Rectangle(area.X+S(6),area.Top+(area.Height+d)/2-S(6),area.Width-S(12),S(24)),12,Art.Soft,false,true);
            }
            int y=r.Bottom-caption;
            IconAt(g,w,new Rectangle(r.X+S(10),y+(caption-S(18))/2,S(18),S(18)));
            string tag=w.Sticky?"所有桌面":All?w.Monitor.Label.Replace("屏幕 ","屏")+" · "+w.Monitor.Names[w.Desk]:Win.IsIconic(w.H)?"已最小化":"";
            int last=r.Right-S(9);
            if(tag!="") {
                int tw=Math.Min((int)(r.Width*.40),S(18+tag.Length*8));
                var pill=new Rectangle(last-tw,y+(caption-S(21))/2,tw,S(21));
                Art.Fill(g,pill,S(6),Art.Fade(Art.Accent(Theme(w.Monitor,w.Desk)),27));
                Label(g,tag,Art.Pad(pill,S(1)),11,Art.White,false,true);last=pill.Left-S(7);
            }
            Label(g,w.Title,new Rectangle(r.X+S(35),y,last-r.X-S(35),caption),13,Art.White,false,false);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);var old=mouse;mouse=e.Location;
            if(down!=null&&!dragging&&(Math.Abs(mouse.X-origin.X)+Math.Abs(mouse.Y-origin.Y)>S(6))) {
                dragging=true;DropPreview();
            }
            var over=dragging?null:Cards.FirstOrDefault(pair=>pair.Value.Contains(mouse)).Key;
            bool changed=hovered!=over;
            if(changed) {
                hovered=over;
                detail.SetToolTip(this,over==null?"":over.Title+"\n"+over.Monitor.Describe(over.Desk));
            }
            bool hot=Tiles.Any(t=>t.Rect.Contains(mouse)) || over!=null ||
                new[]{assign,settings,exit,filter,prev,next}.Any(r=>r.Contains(mouse));
            Cursor=dragging?Cursors.SizeAll:hot?Cursors.Hand:Cursors.Default;
            if(dragging || changed || Tiles.Any(t=>t.Rect.Contains(mouse)!=t.Rect.Contains(old)) ||
                new[]{assign,settings,exit,filter,prev,next}.Any(r=>r.Contains(mouse)!=r.Contains(old)))Invalidate();
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if(InMenu) return;
            if(e.Button==MouseButtons.Left) {
                down=Cards.FirstOrDefault(c=>c.Value.Contains(e.Location)).Key;
                if(down!=null) {origin=e.Location;Capture=true;}
            }
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if(InMenu) return;
            var w=down; bool moved=dragging;
            down=null;dragging=false;Capture=false;Cursor=Cursors.Default;
            var t=Tiles.FirstOrDefault(item=>item.Rect.Contains(e.Location));
            if(e.Button==MouseButtons.Right) {
                var target=Cards.FirstOrDefault(c=>c.Value.Contains(e.Location)).Key;
                if(target!=null) WindowMenu(target,e.Location);
                else if(t!=null && t.Index>=0) TileMenu(t,e.Location);
                return;
            }
            if(e.Button!=MouseButtons.Left) return;
            if(w!=null) {
                if(moved) {
                    if(t!=null) {
                        int index=t.Index<0?Model.Add(t.Monitor):t.Index;
                        if(Model.Move(w,t.Monitor,index)) Feedback("已移至  "+t.Monitor.Describe(index));
                    }
                    Reflow();
                } else if(w.Valid && ActivateClient!=null) ActivateClient(w);
                return;
            }
            if(t!=null) {
                if(t.Index<0) {Model.Add(t.Monitor); Reflow();}
                else if(Choose!=null) Choose(t.Monitor,t.Index);
                return;
            }
            if(exit.Contains(e.Location)) CloseBoard();
            else if(filter.Contains(e.Location)) {All=e.X>=filter.X+filter.Width/2;appFilter=null;page=0;Reflow();}
            else if(assign.Contains(e.Location)) RulesMenu(new Point(assign.Left,assign.Bottom+4));
            else if(settings.Contains(e.Location)) OptionsMenu(new Point(settings.Left,settings.Bottom+4));
            else if(total>PerPage && (prev.Contains(e.Location)||next.Contains(e.Location))) {
                page+=prev.Contains(e.Location)?-1:1;Reflow();
            }
        }
        void Browse(int delta)
        {
            if(All && total>PerPage) {page+=delta;Reflow();return;}
            int candidate=Selected.StepFrom(Desk,delta);
            if(!All && candidate==Desk)return;
            All=false;Desk=candidate;page=0;Reflow();
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if(!InMenu && down==null) {
                var tile=Tiles.FirstOrDefault(t=>t.Rect.Contains(e.Location));
                if(tile!=null && (tile.Monitor!=Selected||All)) {Selected=tile.Monitor;Desk=Selected.Current;All=false;}
                Browse(e.Delta>0?-1:1);
            }
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if(InMenu) return;
            if(e.KeyCode==Keys.Escape) {CloseBoard();return;}
            if(e.Modifiers!=Keys.None || down!=null) return;
            if(e.KeyCode==Keys.Left || e.KeyCode==Keys.Right) Browse(e.KeyCode==Keys.Left?-1:1);
            else if(e.KeyCode==Keys.Tab) {Selected=Model.Displays[(Model.Displays.IndexOf(Selected)+1)%Model.Displays.Count];Desk=Selected.Current;All=false;page=0;Reflow();}
            else if(e.KeyCode==Keys.Space) {All=!All;appFilter=null;page=0;Reflow();}
            else if(e.KeyCode==Keys.Enter && !All && Choose!=null) Choose(Selected,Desk);
            else if(e.KeyCode==Keys.PageDown||e.KeyCode==Keys.PageUp) {page+=e.KeyCode==Keys.PageDown?1:-1;Reflow();}
            else return;
            e.Handled=true;
        }
        static ToolStripMenuItem Item(string title,Action act)
        {
            var item=new ToolStripMenuItem(title.Replace("&","&&"));
            if(act!=null) item.Click+=delegate{act();};
            return item;
        }
        void Present(ContextMenuStrip menu,Point point)
        {
            InMenu=true;DropPreview();Invalidate();
            menu.Renderer=new MenuLook();
            menu.ForeColor=Art.White;
            menu.Font=new Font("Microsoft YaHei UI",Math.Max(13,S(14)),FontStyle.Regular,GraphicsUnit.Pixel);
            menu.Closed+=delegate {
                if(IsDisposed) return;
                BeginInvoke((Action)delegate {
                    if(!IsDisposed) {InMenu=false;CheckFocus();if(!IsDisposed)Reflow();}
                    menu.Dispose();
                });
            };
            menu.Show(this,point);
        }
        ToolStripMenuItem Destinations(string name,Action<Display,int> use,Assignment mark)
        {
            var root=Item(name,null);
            foreach(var monitor in Model.Displays) {
                var m=monitor;
                for(int i=0;i<m.Names.Count;i++) {
                    int n=i;var item=Item(m.Describe(n),delegate {use(m,n);});
                    item.Checked=mark!=null && mark.ScreenId==m.Id && mark.Desk==n;
                    root.DropDownItems.Add(item);
                }
                if(m!=Model.Displays.Last()) root.DropDownItems.Add(new ToolStripSeparator());
            }
            return root;
        }
        string ModeLabel(Assignment rule)
        {
            if(rule==null)return "未设置";
            if(rule.Mode==AppMode.Everywhere)return "每个桌面";
            if(rule.Mode==AppMode.Independent)return "无特定桌面";
            var dest=Model.Displays.FirstOrDefault(m=>m.Id==rule.ScreenId);
            return dest==null||rule.Desk<0||rule.Desk>=dest.Names.Count?"未连接":dest.Describe(rule.Desk);
        }
        void ApplyRule(string exe,AppMode? mode,Display dest=null,int desk=0)
        {
            if(!Model.Configure(exe,mode,dest,desk)){Feedback("部分窗口未能分配，请检查应用权限");return;}
            Feedback(exe+"  ·  "+ModeLabel(Model.Rule(exe)));
        }
        void AppChoices(ToolStripItemCollection entries,string key)
        {
            var rule=Model.Rule(key);
            var fixedDesk=Destinations("固定在指定桌面",(m,i)=>ApplyRule(key,AppMode.Fixed,m,i),rule);
            fixedDesk.Checked=rule!=null&&rule.Mode==AppMode.Fixed;
            entries.Add(fixedDesk);
            var all=Item("在每个桌面显示",()=>ApplyRule(key,AppMode.Everywhere));
            all.Checked=rule!=null&&rule.Mode==AppMode.Everywhere;
            entries.Add(all);
            var free=Item("无特定桌面",()=>ApplyRule(key,AppMode.Independent));
            free.Checked=rule!=null&&rule.Mode==AppMode.Independent;
            entries.Add(free);
            if(rule!=null)entries.Add(Item("清除应用设置",()=>ApplyRule(key,null)));
            int count=Model.Here.Count(c=>String.Equals(c.Exe,key,StringComparison.OrdinalIgnoreCase));
            if(count>0) {
                entries.Add(new ToolStripSeparator());
                entries.Add(Item("查看此应用的 "+count+" 个窗口",delegate{appFilter=key;All=true;page=0;Reflow();}));
            }
        }
        void WindowMenu(Client w,Point p)
        {
            var menu=new ContextMenuStrip();
            menu.Items.Add(new ToolStripMenuItem(w.Exe+"   ·   应用分配"){Enabled=false});
            AppChoices(menu.Items,w.Exe);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(Destinations("仅移动这个窗口",(m,i)=>Model.Move(w,m,i),null));
            var stick=Item("仅此窗口在所有桌面显示",delegate{Model.ToggleSticky(w);});
            stick.Checked=w.Sticky;menu.Items.Add(stick);
            Present(menu,p);
        }
        void TileMenu(Tile t,Point p)
        {
            var menu=new ContextMenuStrip();
            var m=t.Monitor;int i=t.Index;
            menu.Items.Add(Item("预览这个桌面",delegate {Selected=m;Desk=i;All=false;page=0;Reflow();}));
            menu.Items.Add(Item("重命名…",delegate {
                using(var f=new Form()) using(var text=new TextBox()) using(var ok=new Button()) {
                    f.Text="重命名桌面";f.ShowInTaskbar=false;f.StartPosition=FormStartPosition.CenterParent;
                    f.FormBorderStyle=FormBorderStyle.FixedDialog;f.MaximizeBox=f.MinimizeBox=false;f.TopMost=true;
                    f.Font=new Font("Microsoft YaHei UI",S(15),FontStyle.Regular,GraphicsUnit.Pixel);
                    f.ClientSize=new Size(S(350),S(123));text.SetBounds(S(18),S(18),S(314),S(36));
                    text.MaxLength=18;text.Text=m.Names[i];text.SelectAll();
                    ok.Text="确定";ok.DialogResult=DialogResult.OK;ok.SetBounds(S(242),S(68),S(90),S(35));
                    f.Controls.AddRange(new Control[]{text,ok});f.AcceptButton=ok;
                    if(f.ShowDialog(this)==DialogResult.OK && text.Text.Trim()!="") {m.Names[i]=text.Text.Trim();Model.Save();}
                }
            }));
            var remove=Item("删除桌面…",delegate {
                if(MessageBox.Show(this,"窗口和分配规则会移到相邻桌面，不会关闭应用。","删除「"+m.Names[i]+"」？",MessageBoxButtons.OKCancel,MessageBoxIcon.Question)==DialogResult.OK) {
                    Model.Delete(m,i);Desk=Selected.Current;page=0;
                }
            });remove.Enabled=m.Names.Count>1;menu.Items.Add(remove);
            Present(menu,p);
        }
        void RulesMenu(Point p)
        {
            var menu=new ContextMenuStrip();
            menu.Items.Add(new ToolStripMenuItem("应用分配   ·   已打开及新建的窗口"){Enabled=false});
            var apps=Model.Here.Select(w=>w.Exe).Concat(Model.Pref.Rules.Keys)
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(s=>s);
            foreach(var key in apps) {
                var root=Item(key+"     ·     "+ModeLabel(Model.Rule(key)),null);
                AppChoices(root.DropDownItems,key);menu.Items.Add(root);
            }
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(Item("选择其他应用…",delegate {
                using(var dlg=new OpenFileDialog {Title="选择程序",Filter="应用程序 (*.exe)|*.exe"}) {
                    if(dlg.ShowDialog(this)!=DialogResult.OK)return;
                    var key=Path.GetFileName(dlg.FileName);
                    BeginInvoke((Action)delegate{
                        var choices=new ContextMenuStrip();
                        choices.Items.Add(new ToolStripMenuItem(key){Enabled=false});
                        AppChoices(choices.Items,key);Present(choices,p);
                    });
                }
            }));
            var follow=Item("打开新窗口时切到指定桌面",delegate {Model.Pref.Follow=!Model.Pref.Follow;Model.Save();});
            follow.Checked=Model.Pref.Follow;menu.Items.Add(follow);
            Present(menu,p);
        }
        void OptionsMenu(Point p)
        {
            var menu=new ContextMenuStrip();
            var slide=Item("快捷键切换桌面时水平滑动",delegate {
                Model.Pref.DisableSlide=!Model.Pref.DisableSlide;Model.Save();
            });
            slide.Checked=!Model.Pref.DisableSlide;menu.Items.Add(slide);
            var glass=Item("半透明窗口总览",delegate {
                Model.Pref.SolidBoard=!Model.Pref.SolidBoard;Model.Save();Surface();
            });
            glass.Checked=!Model.Pref.SolidBoard;menu.Items.Add(glass);
            menu.Items.Add(new ToolStripSeparator());
            var overview=Item("Win + 空格 打开或收起总览（取代输入法切换）",delegate{if(ToggleWinSpace!=null)ToggleWinSpace();});
            overview.Checked=WinSpace();menu.Items.Add(overview);
            var arrows=Item("Win + ← / → 切桌面，Ctrl + Win + ← / → 贴靠窗口",delegate {if(ToggleWinArrows!=null)ToggleWinArrows();});
            arrows.Checked=WinArrows();menu.Items.Add(arrows);
            if(PhysicalKeys())menu.Items.Add(new ToolStripMenuItem("兼容 PowerToys，Caps Lock 也可当作 Win 使用"){Enabled=false});
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("总览、直达桌面和移动窗口的组合键"){Enabled=false});
            for(int i=0;i<3;i++){
                int n=i;
                var item=Item(new[]{"Ctrl + Alt","Ctrl + Win + Alt","Win + Alt"}[n]+"  +  空格 / 数字 / Shift + 方向键",delegate{if(ChangeKeys!=null) ChangeKeys(n);});
                item.Checked=Model.Pref.Keys==n;menu.Items.Add(item);
            }
            menu.Items.Add(new ToolStripSeparator());
            var extraKeys=Item("Shift + F7 / F8 切换，Shift + F9 总览",delegate{if(ToggleExtra!=null)ToggleExtra();});
            extraKeys.Checked=ExtraKeys();menu.Items.Add(extraKeys);
            var hotCorner=Item("左上角停留半秒打开总览",delegate{
                Model.Pref.HotCorner=!Model.Pref.HotCorner;Model.Save();if(CornerChanged!=null)CornerChanged();
            });
            hotCorner.Checked=Model.Pref.HotCorner;menu.Items.Add(hotCorner);
            menu.Items.Add(Item("快捷键和操作说明",delegate{
                MessageBox.Show(this,(WinSpace()?"Win + 空格 或 ":"")+Hotkeys()+" + 空格　打开或收起总览\r\n"+SwitchKeys()+"　切换鼠标所在屏幕\r\n"+
                    (WinArrows()?"Ctrl + Win + ← / →　贴靠前台窗口，松开组合键后生效\r\n":"")+
                    (PhysicalKeys()?"也可以按 Caps Lock + 方向键切换，左 Alt + Caps Lock + 方向键贴靠。\r\n":"")+
                    (ExtraKeys()?"Shift + F9　打开或收起总览\r\n":"")+
                    Hotkeys()+" + 数字 1–8　直接切换\r\n"+Hotkeys()+" + Shift + ← / →　移动前台窗口\r\n\r\n"+
                    "左右切换到首尾停下。总览中滚轮或方向键预览，回车切换，Tab 换屏。\r\n空格显示全部窗口。按 Esc、点击总览外或切到其他应用都能收起总览。\r\n右键窗口分配应用，右键桌面改名或删除。\r\n\r\n"+
                    (AltWinKeys()?"右 Ctrl + 右 Alt":"Ctrl + Alt")+" + Shift + 退格　恢复所有窗口并退出","TwinSpace  ·  操作说明");
            }));
            menu.Items.Add(Item("恢复所有窗口并退出",delegate{Quit();}));
            Present(menu,p);
        }
    }
}
