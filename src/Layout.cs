using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Qige
{
    internal enum Kind { System, App, Folder, Document, Media, Archive, Other }

    // Only identifiers are persisted. The live catalog is the sole source of launch paths.
    internal sealed class Entry
    {
        public string Key, Label, Path;
        public Kind Kind;
        static readonly Dictionary<string,Kind> ExtensionKinds=new Dictionary<string,Kind>(StringComparer.OrdinalIgnoreCase)
        {
            [".lnk"]=Kind.App,[".url"]=Kind.App,[".exe"]=Kind.App,[".appref-ms"]=Kind.App,[".msc"]=Kind.App,
            [".bat"]=Kind.App,[".cmd"]=Kind.App,[".com"]=Kind.App,[".pif"]=Kind.App,[".website"]=Kind.App,
            [".doc"]=Kind.Document,[".docx"]=Kind.Document,[".rtf"]=Kind.Document,[".txt"]=Kind.Document,[".pdf"]=Kind.Document,
            [".csv"]=Kind.Document,[".md"]=Kind.Document,[".xls"]=Kind.Document,[".xlsx"]=Kind.Document,[".xlsm"]=Kind.Document,
            [".pptx"]=Kind.Document,[".ppt"]=Kind.Document,[".wps"]=Kind.Document,[".et"]=Kind.Document,[".dps"]=Kind.Document,
            [".odt"]=Kind.Document,[".ods"]=Kind.Document,[".odp"]=Kind.Document,[".pages"]=Kind.Document,[".epub"]=Kind.Document,
            [".png"]=Kind.Media,[".bmp"]=Kind.Media,[".jpg"]=Kind.Media,[".jpeg"]=Kind.Media,[".svg"]=Kind.Media,
            [".gif"]=Kind.Media,[".tif"]=Kind.Media,[".tiff"]=Kind.Media,[".webp"]=Kind.Media,[".heic"]=Kind.Media,
            [".avif"]=Kind.Media,[".ico"]=Kind.Media,[".mp4"]=Kind.Media,[".mov"]=Kind.Media,[".wmv"]=Kind.Media,
            [".avi"]=Kind.Media,[".flv"]=Kind.Media,[".mkv"]=Kind.Media,[".webm"]=Kind.Media,[".wav"]=Kind.Media,
            [".mp3"]=Kind.Media,[".flac"]=Kind.Media,[".m4a"]=Kind.Media,
            [".rar"]=Kind.Archive,[".zip"]=Kind.Archive,[".7z"]=Kind.Archive,[".tar"]=Kind.Archive,[".gz"]=Kind.Archive,
            [".bz2"]=Kind.Archive,[".xz"]=Kind.Archive,[".iso"]=Kind.Archive,[".cab"]=Kind.Archive,[".msi"]=Kind.Archive,[".msix"]=Kind.Archive
        };
        public static Kind Classify(string path, bool folder)
        {
            if (folder) return Kind.Folder;
            var ext = System.IO.Path.GetExtension(path);
            return ext.Length > 1 && ExtensionKinds.TryGetValue(ext, out var kind) ? kind : Kind.Other;
        }
    }

    public sealed class Box
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Title { get; set; } = "新建格子";
        // Fractions keep the exact mouse position in reference grid coordinates.
        // Integer positions from earlier releases remain valid.
        public double X { get; set; }
        public double Y { get; set; }
        public double W { get; set; } = 4;
        public double H { get; set; } = 3;
        public bool Locked { get; set; }
        public bool Collapsed { get; set; }
        public bool List { get; set; }
        public int Size { get; set; } = 36;
        public int Tint { get; set; }
        public int Opacity { get; set; } = 12;
        public string Category { get; set; }
        public Box Copy() => (Box)MemberwiseClone();
        internal const double Eps=1e-7;
        internal double Right=>X+W;
        internal double Bottom=>Y+H;
        internal bool Contains(double x, double y) => x>=X && x<Right && y>=Y && y<Bottom;
        internal bool Covers(int col,int row) => X<col+1-Eps && Right>col+Eps && Y<row+1-Eps && Bottom>row+Eps;
        internal bool Intersects(Box b) => X<b.Right-Eps && b.X<Right-Eps && Y<b.Bottom-Eps && b.Y<Bottom-Eps;
    }
    [Flags]
    public enum DesktopEdge { None=0, Right=1, Bottom=2 }

    public sealed class Slot
    {
        public string Key { get; set; }
        public string BoxId { get; set; } = "";
        public int Index { get; set; }
        // Relative offsets for loose icons, only used when Windows grid snapping is off.
        public double OffsetX { get; set; }
        public double OffsetY { get; set; }
        // Explicit drops into the remaining strip use the last complete cell.
        // Store the edge, never the number of pixels left on a particular screen.
        public DesktopEdge Edge { get; set; }
        internal void ResetPlacement(){OffsetX=OffsetY=0;Edge=DesktopEdge.None;}
        public Slot Copy() => (Slot)MemberwiseClone();
    }

    public sealed class Layout
    {
        // A monitor change never changes these dimensions. The view fits this reference grid
        // to the current primary work area. Extra desktop pages share the same fences.
        public int Columns { get; set; }
        public int Rows { get; set; }
        public double CellWidth { get; set; } = 88;
        public List<Box> Boxes { get; set; } = new List<Box>();
        public List<Slot> Slots { get; set; } = new List<Slot>();
        internal int Capacity => Rows*Columns;
        internal int PageCount => 1 + Slots.Where(s=>s.BoxId=="").Select(s=>s.Index/Capacity).DefaultIfEmpty().Max();
        internal int Column(int index) => (index % Capacity)/Rows;
        internal int Row(int index) => index % Rows;
        internal int At(int col,int row,int page=0) => page*Capacity+col*Rows+row;
        internal static readonly StringComparer Keys = StringComparer.OrdinalIgnoreCase;
        internal static Layout Create(double width, double height) => new Layout {
            Columns = Math.Max(6, Math.Min(96,(int)(width/88))),
            Rows = Math.Max(4, Math.Min(64,(int)(height/94))) };
        internal Layout Copy() => new Layout { Columns=Columns,Rows=Rows,CellWidth=CellWidth,
            Boxes=Boxes.Select(b=>b.Copy()).ToList(),Slots=Slots.Select(s=>s.Copy()).ToList() };
        internal Slot Find(string key) => Slots.FirstOrDefault(s=>Keys.Equals(key,s.Key));
        internal Box Group(string id) => Boxes.FirstOrDefault(b=>b.Id==id);
        internal bool Clear(int i) => !Boxes.Any(b=>b.Covers(Column(i), Row(i)));
        internal bool Fits(Box box)
        {
            if(!(box.X>=-Box.Eps && box.Y>=-Box.Eps && box.W>=BoxDrag.MinWidth/CellWidth-Box.Eps &&
                box.H>=BoxDrag.MinHeight/BoxDrag.CellHeight-Box.Eps && box.Right<=Columns+Box.Eps &&
                box.Bottom<=Rows+Box.Eps) || Boxes.Any(b=>b.Id!=box.Id && box.Intersects(b)))return false;
            // A manual drag can reach either edge. Keep at least one usable loose-icon cell per page.
            for(int i=0;i<Capacity;i++)
            {
                int x=Column(i),y=Row(i);
                if(!box.Covers(x,y) && !Boxes.Any(b=>b.Id!=box.Id && b.Covers(x,y)))return true;
            }
            return false;
        }

        internal void Validate()
        {
            if (Columns<6 || Columns>96 || Rows<4 || Rows>64 || !(CellWidth>=66 && CellWidth<=128) || Boxes==null || Slots==null ||
                Boxes.Count>1500 || Slots.Count>50000 || Boxes.Any(b=>b==null)) throw new InvalidDataException("布局尺寸无效");
            var ids = new HashSet<string>{""};
            foreach (Box box in Boxes)
                if (string.IsNullOrEmpty(box.Id) || !ids.Add(box.Id) || !Fits(box) ||
                    string.IsNullOrWhiteSpace(box.Title) || box.Title.Length>64 ||
                    box.Opacity<0 || box.Opacity>95 || box.Tint<0 || box.Tint>4 ||
                    (box.Size!=28 && box.Size!=36 && box.Size!=46))
                    throw new InvalidDataException("格子数据无效或重叠");
            var keys = new HashSet<string>(Keys);
            var used = new HashSet<Tuple<string,int>>();
            foreach (Slot slot in Slots)
                if (slot==null || string.IsNullOrEmpty(slot.Key) || !keys.Add(slot.Key) || !ids.Contains(slot.BoxId) ||
                    !(Math.Abs(slot.OffsetX)<=1 && Math.Abs(slot.OffsetY)<=1) ||
                    (slot.Edge&~(DesktopEdge.Right|DesktopEdge.Bottom))!=0 ||
                    slot.Index<0 || slot.Index>5000000 || (slot.BoxId=="" && !Clear(slot.Index)) ||
                    !used.Add(Tuple.Create(slot.BoxId,slot.Index))) throw new InvalidDataException("图标位置无效或重复");
        }

        internal int Reconcile(IEnumerable<Entry> live)
        {
            var known=new HashSet<string>(Slots.Select(s=>s.Key),Keys);
            var extra=live.Where(e=>known.Add(e.Key)).OrderBy(e=>e.Kind).ThenBy(e=>e.Label,StringComparer.CurrentCultureIgnoreCase)
                          .ThenBy(e=>e.Key,Keys).Select(e=>e.Key).ToList();
            // An absent file keeps its slot, including empty locations inside a box.
            Place(extra,"");
            return extra.Count;
        }

        // Only a transition from present to missing is eligible. An existing gap,
        // a saved position or an uninstalled application must survive a refresh.
        internal int ReleaseRemovedFiles(Dictionary<string,Entry> previous,Dictionary<string,Entry> next,
            IEnumerable<Layout> history,Action<Slot> remember=null)
        {
            var removed=new HashSet<string>(Keys);
            foreach(var item in previous.Values)
                if(item.Kind!=Kind.System && item.Kind!=Kind.App && item.Kind!=Kind.Folder && !next.ContainsKey(item.Key))
                    removed.Add(item.Key);
            if(removed.Count==0)return 0;
            foreach(var layout in history)
            {
                removed.ExceptWith(layout.Slots.Select(s=>s.Key));
                if(removed.Count==0)return 0;
            }
            return Slots.RemoveAll(s=>{
                if(!removed.Contains(s.Key))return false;
                remember?.Invoke(s.Copy());
                return true;
            });
        }

        internal void Place(IEnumerable<string> keys, string group, int start=0)
        {
            var list=keys.Distinct(Keys).ToList();
            if (list.Count==0) return;
            if (group!="" && Group(group)==null) throw new ArgumentException("找不到格子");
            var removing = new HashSet<string>(list,Keys);
            Slots.RemoveAll(s=>removing.Contains(s.Key));
            var occupied=new HashSet<int>(Slots.Where(s=>s.BoxId==group).Select(s=>s.Index));
            int i=Math.Max(0,start);
            foreach(var key in list)
            {
                while(occupied.Contains(i) || (group=="" && !Clear(i))) i++;
                Slots.Add(new Slot { Key=key,BoxId=group,Index=i++ });
            }
        }
        internal void Move(IEnumerable<string> keys,string group,int? target=null)
        {
            var items=keys.Distinct(Keys).Where(k=>Find(k)!=null).ToList();
            if (items.Count==0) return;
            if (group!="" && Group(group)==null) throw new ArgumentException("找不到格子");
            if (target.HasValue && group=="" && !Clear(target.Value)) target=null;
            if (target.HasValue && items.Count==1)
            {
                var source=Find(items[0]);
                source.ResetPlacement();
                var swap=Slots.FirstOrDefault(s=>s.BoxId==group && s.Index==target.Value);
                if(swap!=null)
                {
                    if(swap.BoxId==source.BoxId) { swap.Index=source.Index;source.Index=target.Value;swap.ResetPlacement(); }
                    else Place(items,group,group==""?target.Value:0);
                }
                else { source.BoxId=group; source.Index=target.Value; }
            }
            else Place(items,group,target??0);
            var dest=Group(group);
            if(dest!=null) dest.Collapsed=false;
        }
        // Keep every group and every absent file pinned. Only repack visible loose items.
        internal void ArrangeLoose(Dictionary<string,Entry> live,Dictionary<string,int> order=null)
        {
            // Keep explicit edge drops through routine automatic packing. A new
            // Explorer sort/auto-arrange command supplies an order and resets them.
            var keys=Slots.Where(s=>s.BoxId=="" && live.ContainsKey(s.Key) && (order!=null || s.Edge==DesktopEdge.None))
                .OrderBy(s=>order!=null && order.TryGetValue(live[s.Key].Path,out int i)?i:int.MaxValue)
                .ThenBy(s=>s.Index).Select(s=>s.Key).ToArray();
            Place(keys,"");
        }
        private void ReflowCovered()
        {
            var displaced=Slots.Where(s=>s.BoxId=="" && !Clear(s.Index)).OrderBy(s=>s.Index).Select(s=>s.Key).ToList();
            Place(displaced,"");
        }
        internal bool Reshape(Box b,double x,double y,double w,double h)
        {
            if(b.Locked || !Boxes.Contains(b)) return false;
            var probe=b.Copy(); probe.X=x;probe.Y=y;probe.W=w;probe.H=h;
            if(!Fits(probe))return false;
            b.X=x;b.Y=y;b.W=w;b.H=h;
            ReflowCovered();return true;
        }

        internal Box Add(string title,int w=4,int h=3,int? x=null,int? y=null)
        {
            var box=new Box { Title=title };
            // Try the preferred size, then smaller free rectangles. Never overlap an existing box.
            var sizes=from a in Enumerable.Range(2,Math.Min(w,Columns-1)-1)
                      from b in Enumerable.Range(2,Math.Min(h,Rows)-1) orderby a*b descending,a descending select new {a,b};
            // Keep the first column available for loose icons when possible.
            foreach(bool leftOnly in new[]{false,true})
            foreach (var size in sizes)
            {
                box.W=size.a;box.H=size.b;
                var cells=from col in Enumerable.Range(leftOnly?0:1,leftOnly?1:Columns-size.a)
                          from row in Enumerable.Range(0,Rows-size.b+1)
                          orderby x.HasValue ? Math.Abs(x.Value-col)+Math.Abs((y??0)-row) : (Columns-col)*Rows+row
                          select new {col,row};
                foreach(var cell in cells)
                {
                    box.X=cell.col;box.Y=cell.row;
                    if (!Fits(box)) continue;
                    Boxes.Add(box);ReflowCovered();return box;
                }
            }
            // Dragged fences need not land on integer cells. Try the actual free
            // strips too, before declaring that the desktop has run out of space.
            if(TryFreeStrip(box,x,y))
            {
                Boxes.Add(box);ReflowCovered();return box;
            }
            return null;
        }
        bool TryFreeStrip(Box box,int? x,int? y)
        {
            box.W=BoxDrag.MinWidth/CellWidth;
            box.H=BoxDrag.MinHeight/BoxDrag.CellHeight;
            var starts=Boxes.Select(b=>b.Right).Concat(Enumerable.Range(0,Columns).Select(i=>(double)i))
                .Where(v=>v+box.W<=Columns+Box.Eps).Distinct()
                .OrderBy(v=>x.HasValue?Math.Abs(v-x.Value):-v);
            var byTop=Boxes.OrderBy(b=>b.Y).ToArray();
            foreach(double left in starts)
            {
                box.X=left;
                double top=0;
                bool Gap(double bottom)
                {
                    if(bottom-top<box.H-Box.Eps)return false;
                    box.Y=Math.Max(top,Math.Min(y??0,bottom-box.H));
                    if(Fits(box))return true;
                    // The preferred position may cover the last loose-icon cell.
                    box.Y=top;
                    if(Fits(box))return true;
                    box.Y=bottom-box.H;
                    return Fits(box);
                }
                foreach(var b in byTop)
                {
                    if(b.Right<=left+Box.Eps || b.X>=box.Right-Box.Eps)continue;
                    if(Gap(b.Y))return true;
                    top=Math.Max(top,b.Bottom);
                }
                if(Gap(Rows))return true;
            }
            return false;
        }
        internal void Dissolve(Box box)
        {
            if(!Boxes.Remove(box))return;
            Place(Slots.Where(s=>s.BoxId==box.Id).OrderBy(s=>s.Index).Select(s=>s.Key),"");
        }
        // Keep manual boxes, locked groups and their members. An explicit organize operation
        // can repack present items, while preserving all missing identities and their slots.
        internal void Organize(IEnumerable<Entry> live,bool groupApps)
        {
            var entries=live.ToDictionary(e=>e.Key,Keys);
            var movable=new HashSet<string>(Boxes.Where(b=>b.Category!=null&&!b.Locked).Select(b=>b.Id)){""};
            Slots.RemoveAll(s=>movable.Contains(s.BoxId) && entries.ContainsKey(s.Key));
            var retained=new HashSet<string>(Slots.Select(s=>s.Key),Keys);
            var todo=entries.Values.Where(e=>!retained.Contains(e.Key)).OrderBy(e=>e.Kind)
                .ThenBy(e=>e.Label,StringComparer.CurrentCultureIgnoreCase).ThenBy(e=>e.Key,Keys).ToList();
            var titles=new Dictionary<Kind,string> {
                { Kind.Folder,"我的文件夹" }, { Kind.Document,"文档" }, { Kind.Media,"图片与影音" },
                { Kind.Archive,"压缩包与安装包" }, { Kind.Other,"其他文件" } };
            if(groupApps)titles.Add(Kind.App,"应用程序");
            foreach(var b in Boxes.Where(b=>b.Category!=null && !b.Locked && !Slots.Any(s=>s.BoxId==b.Id)).ToList())
                if(!titles.Keys.Any(k=>k.ToString()==b.Category && todo.Any(e=>e.Kind==k))) Boxes.Remove(b);
            foreach(var pair in titles)
            {
                var batch=todo.Where(e=>e.Kind==pair.Key).Select(e=>e.Key).ToList();
                if(batch.Count==0)continue;
                var box=Boxes.FirstOrDefault(b=>b.Category==pair.Key.ToString());
                if(box==null)
                {
                    int width=Math.Max(3,Math.Min(5,Columns/3));
                    int height=Math.Max(2,Math.Min(Math.Max(2,Rows/3),1+(batch.Count+width-1)/width));
                    box=Add(pair.Value,width,height);
                    if(box==null)continue;
                    box.Category=pair.Key.ToString();
                }
                if(box.Locked)continue;
                Place(batch,box.Id);
                todo.RemoveAll(e=>e.Kind==pair.Key);
            }
            Place(todo.Select(e=>e.Key),"");
            Validate();
        }
    }
}
