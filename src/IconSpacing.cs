using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace Qige
{
    // Physical centre-to-centre distances. Zero tracks Explorer on that axis.
    public sealed class IconSpacing
    {
        internal const int MinX=48,MinY=64,Max=640;
        public int Horizontal { get; set; }
        public int Vertical { get; set; }
        internal void Validate()
        {
            if(Horizontal<MinX || Horizontal>Max)Horizontal=0;
            if(Vertical<MinY || Vertical>Max)Vertical=0;
        }
        internal Size Resolve(IconSpacing system)=>new Size(Horizontal==0?system.Horizontal:Horizontal,
                                                            Vertical==0?system.Vertical:Vertical);
        internal static IconSpacing Fallback(int dpi)=>new IconSpacing{
            Horizontal=(int)Math.Round(Math.Max(48,SystemParameters.IconHorizontalSpacing)*dpi/96.0),
            Vertical=(int)Math.Round(Math.Max(64,SystemParameters.IconVerticalSpacing)*dpi/96.0)};
    }

    // Only the view has a variable pitch. A layout's reference grid, including empty
    // and missing slots, always remains available for restoring or undoing an edit.
    internal sealed class IconGrid
    {
        internal readonly double X,Y,Scale,Width,Height,CellWidth,CellHeight;
        internal readonly int PageCount;
        readonly Layout layout;
        readonly int[] saved,savedRank,visible,visibleRank;
        readonly int columns,rows,unpagedCapacity;
        readonly double dx,dy;
        readonly Rect pager=Rect.Empty;
        Dictionary<int,string> occupants;

        internal IconGrid(Layout model,MonitorArea area,Size pixels,bool autoArrange=false,bool? keepPages=null)
        {
            layout=model;
            // The Viewbox scales glyphs uniformly. Expand its logical extent on
            // the longer axis, so its hit surface has exactly the work area's
            // aspect ratio. Map fence coordinates independently on each axis.
            Scale=Math.Min(area.Width/(model.Columns*model.CellWidth),area.Height/(model.Rows*BoxDrag.CellHeight));
            Width=area.Width/Scale;Height=area.Height/Scale;
            CellWidth=Width/model.Columns;CellHeight=Height/model.Rows;
            // Keep a drawable hit target even on a much larger monitor than the
            // one on which the original layout was created.
            X=Math.Max(14,pixels.Width/Scale);Y=Math.Max(20,pixels.Height/Scale);
            dx=X;dy=Y;
            columns=(int)Math.Floor(Width/dx+Box.Eps);
            rows=(int)Math.Floor(Height/dy+Box.Eps);

            saved=Enumerable.Range(0,model.Capacity).Where(model.Clear).ToArray();
            savedRank=new int[model.Capacity];
            for(int i=0;i<saved.Length;i++)savedRank[saved[i]]=i;

            var free=new List<int>();
            for(int col=0;col<columns;col++)
                for(int row=0;row<rows;row++)
                {
                    if(IsClear(new Rect(col*dx,row*dy,dx,dy)))free.Add(col*rows+row);
                }
            // A very narrow strip between locked boxes may fit only the original cells.
            if(free.Count==0)
            {
                columns=model.Columns;rows=model.Rows;dx=CellWidth;dy=CellHeight;
                free.AddRange(saved);
            }
            // The pager floats at the lower left. Reserve its footprint only when
            // needed, so paging never changes the scale or position of a box.
            unpagedCapacity=free.Count;
            int last=model.Slots.Where(s=>s.BoxId=="").Select(s=>Rank(s.Index)).DefaultIfEmpty().Max();
            bool paged=keepPages.HasValue ? keepPages.Value || model.Slots.Count(s=>s.BoxId=="")>free.Count :
                last>=free.Count;
            if(paged)
            {
                double dip=area.Dpi/96.0/Scale;
                var remaining=free.Where(cell=>cell/rows*dx>=150*dip || (cell%rows+1)*dy<=Height-42*dip).ToList();
                if(remaining.Count>0)
                {
                    free=remaining;
                    pager=new Rect(0,Height-42*dip,150*dip,42*dip);
                }
            }
            visibleRank=Enumerable.Repeat(-1,columns*rows).ToArray();
            visible=free.ToArray();
            // With Explorer auto-arrange, a taller screen must use every full
            // Windows row before wrapping. Manual layouts keep their addresses.
            if(!(autoArrange && rows>model.Rows) && columns>=model.Columns && rows>=model.Rows && free.Count>=saved.Length)
            {
                // Keep original row/column addresses where possible. Use newly
                // available cells for displaced indices, then for further pages.
                foreach(int cell in free)visibleRank[cell]=-2;
                for(int i=0;i<saved.Length;i++)
                {
                    int cell=model.Column(saved[i])*rows+model.Row(saved[i]);
                    if(visibleRank[cell]==-2){visible[i]=cell;visibleRank[cell]=i;}
                    else visible[i]=-1;
                }
                int next=0;
                for(int i=0;i<visible.Length;i++)
                    if(i>=saved.Length || visible[i]<0)
                    {
                        while(visibleRank[free[next]]!=-2)next++;
                        visible[i]=free[next++];
                    }
            }
            for(int i=0;i<visible.Length;i++)visibleRank[visible[i]]=i;
            PageCount=1+last/visible.Length;
        }

        // A small box movement may cover a new reference column without covering
        // any new on-screen cell. Remap by visible cell, not by the rank left after
        // removing occupied reference cells. Never do this on load or display change.
        internal static void KeepLoosePositions(Layout before,Layout after,MonitorArea area,Size pixels,bool autoArrange=false)
        {
            if(before.Columns!=after.Columns || before.Rows!=after.Rows || before.CellWidth!=after.CellWidth)return;
            if(before.Boxes.Count==after.Boxes.Count && before.Boxes.Zip(after.Boxes,
                (a,b)=>a.X==b.X && a.Y==b.Y && a.W==b.W && a.H==b.H).All(same=>same))return;
            var previous=before.Slots.Where(s=>s.BoxId=="").ToDictionary(s=>s.Key,Layout.Keys);
            var loose=after.Slots.Where(s=>s.BoxId=="").OrderBy(s=>s.Index).ToArray();
            if(previous.Count==0 || loose.Length==0)return;
            var original=new IconGrid(before,area,pixels,autoArrange);
            void Remap(bool keepPages)
            {
                var target=new IconGrid(after,area,pixels,autoArrange,keepPages);
                // A fallback to the reference grid changes the cell dimensions.
                if(original.dx!=target.dx || original.dy!=target.dy)return;
                var occupied=new HashSet<int>();
                var displaced=new List<Slot>();
                int last=-1;
                foreach(var slot in loose)
                {
                    if(previous.TryGetValue(slot.Key,out var old))
                    {
                        int rank=original.Rank(old.Index);
                        int page=rank/original.visible.Length;
                        int cell=original.visible[rank%original.visible.Length];
                        int inPage=target.visibleRank[cell];
                        if(inPage>=0 && (page==0 || keepPages))
                        {
                            long place=(long)page*target.visible.Length+inPage;
                            long index=target.IndexAt(place);
                            if(index<=5000000)
                            {
                                slot.Index=(int)index;
                                slot.OffsetX=old.OffsetX;slot.OffsetY=old.OffsetY;slot.Edge=old.Edge;
                                occupied.Add((int)place);last=Math.Max(last,(int)place);
                                continue;
                            }
                        }
                    }
                    displaced.Add(slot);
                }
                // Give existing icons priority over items released by a dissolved box.
                int next=0;
                foreach(var slot in displaced)
                {
                    while(occupied.Contains(next))next++;
                    slot.Index=(int)target.IndexAt(next);
                    slot.ResetPlacement();
                    last=Math.Max(last,next++);
                }
                // If the last page disappeared, account for the cells previously
                // reserved under the pager before committing the final positions.
                if(keepPages && last<target.unpagedCapacity)Remap(false);
            }
            Remap(original.PageCount>1);
        }

        int Rank(int index)=>index/layout.Capacity*saved.Length+savedRank[index%layout.Capacity];
        long IndexAt(long rank)=>rank/saved.Length*layout.Capacity+saved[rank%saved.Length];
        Rect Bounds(int cell)=>new Rect(cell/rows*dx,cell%rows*dy,dx,dy);
        internal bool InExtendedArea(Point point)=>
            point.X>=layout.Columns*layout.CellWidth || point.Y>=layout.Rows*BoxDrag.CellHeight;
        internal bool IsClear(Rect rect)
        {
            if(!pager.IsEmpty && rect.Left<pager.Right-Box.Eps && rect.Bottom>pager.Top+Box.Eps)return false;
            foreach(var b in layout.Boxes)
                if(rect.Left<b.Right*CellWidth-Box.Eps && rect.Right>b.X*CellWidth+Box.Eps &&
                   rect.Top<b.Bottom*CellHeight-Box.Eps && rect.Bottom>b.Y*CellHeight+Box.Eps)return false;
            return true;
        }
        Rect AtEdge(Rect cell,DesktopEdge edge)
        {
            // An anchor is dormant if another monitor maps the same index
            // to an interior cell. Never pull it across other rows or columns.
            if((edge&DesktopEdge.Right)!=0 && cell.Right>=columns*dx-Box.Eps)cell.X=Width-cell.Width;
            if((edge&DesktopEdge.Bottom)!=0 && cell.Bottom>=rows*dy-Box.Eps)cell.Y=Height-cell.Height;
            return cell;
        }
        internal bool Locate(int index,int page,out Rect rect)
        {
            int rank=Rank(index);
            rect=Bounds(visible[rank%visible.Length]);
            return rank/visible.Length==page;
        }
        internal bool Locate(Slot slot,int page,out Rect rect)
        {
            if(!Locate(slot.Index,page,out rect))return false;
            if(slot.Edge!=DesktopEdge.None)
            {
                var anchored=AtEdge(rect,slot.Edge);
                if(IsClear(anchored))rect=anchored;
            }
            return true;
        }
        internal int? Hit(Point point,int page,out Rect rect)=>Hit(point,page,null,out rect,out _);
        internal int? Hit(Point point,int page,ICollection<string> moving,out Rect rect,out DesktopEdge edge)
        {
            rect=Rect.Empty;edge=DesktopEdge.None;
            if(point.X<0 || point.Y<0 || point.X>=Width || point.Y>=Height || pager.Contains(point))return null;
            int col=Math.Min(columns-1,(int)(point.X/dx)),row=Math.Min(rows-1,(int)(point.Y/dy));
            // The final device pixel is reachable even when the pitch divides
            // the work area exactly (or the division rounded by a fraction).
            if(point.X>=Math.Min(columns*dx,Width-1/Scale)-Box.Eps)edge|=DesktopEdge.Right;
            if(point.Y>=Math.Min(rows*dy,Height-1/Scale)-Box.Eps)edge|=DesktopEdge.Bottom;
            int cell=col*rows+row;
            if(edge==DesktopEdge.None)return TryCell(cell,page,edge,null,out rect);
            // The strip is not a second, overlapping row. If the last slot is
            // occupied, find a free slot along that edge instead of swapping
            // with a file that wasn't under the pointer.
            int? at=TryCell(cell,page,edge,moving,out rect);
            if(at.HasValue || moving==null)return at;
            bool bottom=(edge&DesktopEdge.Bottom)!=0;
            int length=bottom?columns:rows,step=bottom?rows:1,origin=bottom?col:row;
            edge=bottom?DesktopEdge.Bottom:DesktopEdge.Right;
            for(int d=1;d<length;d++)
            {
                if(origin>=d)at=TryCell(cell-d*step,page,edge,moving,out rect);
                if(!at.HasValue && origin+d<length)at=TryCell(cell+d*step,page,edge,moving,out rect);
                if(at.HasValue)return at;
            }
            return null;
        }
        int? TryCell(int cell,int page,DesktopEdge edge,ICollection<string> moving,out Rect rect)
        {
            rect=Rect.Empty;
            int rank=visibleRank[cell];
            if(rank<0)return null;
            long index=IndexAt(rank+(long)page*visible.Length);
            if(index>5000000)return null;
            var bounds=Bounds(cell);
            if(edge!=DesktopEdge.None)
            {
                bounds=AtEdge(bounds,edge);
                if(!IsClear(bounds))return null;
                if(moving!=null)
                {
                    if(occupants==null)occupants=layout.Slots.Where(s=>s.BoxId=="").ToDictionary(s=>s.Index,s=>s.Key);
                    if(occupants.TryGetValue((int)index,out var key) && !moving.Contains(key))return null;
                }
            }
            rect=bounds;
            return (int)index;
        }
    }
}
