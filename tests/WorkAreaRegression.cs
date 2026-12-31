using System;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;

namespace Qige
{
    internal static partial class Tests
    {
        // Work area dimensions exclude the taskbar. Test the same saved layout
        // on wide, tall and portrait monitors and at fractional scaling.
        static readonly MonitorArea[] WorkAreas={
            new MonitorArea{Width=2560,Height=1528,Dpi=144},
            new MonitorArea{Width=1920,Height=1032,Dpi=96},
            new MonitorArea{Width=1366,Height=720,Dpi=96},
            new MonitorArea{Width=1280,Height=964,Dpi=120},
            new MonitorArea{Width=1080,Height=1860,Dpi=120},
            new MonitorArea{Width=3440,Height=1368,Dpi=144},
            new MonitorArea{Width=3840,Height=2064,Dpi=192},
            new MonitorArea{Width=1600,Height=900,Dpi=96}
        };
        static Layout ReferenceGrid()=>new Layout{Columns=20,Rows=10,CellWidth=94.0*10*2560/20/1528};
        static bool PixelNear(double value,double expected)=>Math.Abs(value-expected)<.01;
        static void WorkAreaRegression()
        {
            var native=Layout.Create(1600,952);
            native.Place(new[]{"z"},"",2);
            native.Place(new[]{"a"},"",6);
            native.Find("z").OffsetY=.24;
            native.Find("a").Edge=DesktopEdge.Right;
            var files=new[]{Fake("a"),Fake("doc",Kind.Document),Fake("z"),Fake("new Z"),Fake("new A")};
            var original=Json(native.Slots);
            native.Organize(files,false);
            Check(original==Json(native.Slots.Where(s=>s.Key=="z" || s.Key=="a").ToList()) &&
                native.Find("doc").BoxId!="" && native.Find("new Z").Index<native.Find("new A").Index,
                "organizing a group re-sorted or reset ungrouped desktop icons");
            native.Organize(files,false);
            Check(native.Find("z").Index==2 && native.Find("a").Index==6 && native.Find("z").OffsetY==.24,
                "repeated organize moved ungrouped icons");
            native.Validate();
            var taller=new MonitorArea{Width=3200,Height=1904,Dpi=192};
            var oldDesktop=Layout.Create(1408,752);
            oldDesktop.Place(Enumerable.Range(0,20).Select(n=>"item"+n),"");
            var manualView=new IconGrid(oldDesktop,taller,new Size(152,204),false);
            var autoView=new IconGrid(oldDesktop,taller,new Size(152,204),true);
            Check(manualView.Locate(8,0,out var manual) && PixelNear(manual.Left*manualView.Scale,152) && manual.Top==0,
                "manual placement moved on taller screen");
            Check(autoView.Locate(8,0,out var lastRow) && lastRow.Left==0 && PixelNear(lastRow.Top*autoView.Scale,8*204) &&
                autoView.Locate(9,0,out var wrapped) && wrapped.Top==0 && PixelNear(wrapped.Left*autoView.Scale,152),
                "automatic view left a complete Windows row unused");
            var model=ReferenceGrid();
            model.Place(new[]{"old"},"",39);
            var initial=Json(model);
            foreach(var area in WorkAreas)
            foreach(var pitch in new[]{new Size(115,147),new Size(115,150),new Size(100,100),new Size(77,98),new Size(127,181)})
            {
                var grid=new IconGrid(model,area,pitch);
                Check(PixelNear(grid.Width*grid.Scale,area.Width) && PixelNear(grid.Height*grid.Scale,area.Height),
                    "work area letterboxed");
                Check(PixelNear(grid.X*grid.Scale,pitch.Width) && PixelNear(grid.Y*grid.Scale,pitch.Height),
                    "filling the desktop changed icon pitch");
                var last=new Point((area.Width-1)/grid.Scale,(area.Height-1)/grid.Scale);
                var index=grid.Hit(last,0,new[]{"old"},out var end,out var edge);
                Check(index.HasValue && edge==(DesktopEdge.Bottom|DesktopEdge.Right) &&
                    PixelNear(end.Bottom,grid.Height) && PixelNear(end.Right,grid.Width),"bottom-right pixel rejected");
                var slot=new Slot{Key="old",Index=index.Value,Edge=edge};
                Check(grid.Locate(slot,0,out var at) && end==at,"edge anchor drifted during redraw");
                Check(!grid.Hit(new Point(0,grid.Height),0,out _).HasValue &&
                      !grid.Hit(new Point(grid.Width,0),0,out _).HasValue,"accepted pointer outside work area");
                for(int y=0;y<Math.Floor(area.Height/pitch.Height);y++)
                {
                    var p=new Point(2/grid.Scale,(y+.5)*pitch.Height/grid.Scale);
                    var hit=grid.Hit(p,0,out var cell);
                    Check(hit.HasValue && PixelNear(cell.Y*grid.Scale,y*pitch.Height) &&
                        grid.Locate(hit.Value,0,out var found) && found==cell,
                        $"unreachable row {y} on {area.Width}x{area.Height}, pitch {pitch}");
                }
                var fence=ReferenceGrid();
                var box=fence.Add("box",3,2,4,2);
                var view=new IconGrid(fence,area,pitch);
                var moved=BoxDrag.Preview(fence,box,Edge.Move,1e5,1e5,true,view);
                Check(PixelNear(moved.Right*view.CellWidth,view.Width) && PixelNear(moved.Bottom*view.CellHeight,view.Height),
                    "group could not reach lower right");
                var resize=BoxDrag.Preview(fence,box,Edge.Bottom,0,12.25,false,view);
                Check(PixelNear((resize.Bottom-box.Bottom)*view.CellHeight,12.25),"resize drifted from pointer");
            }
            Check(initial==Json(model),"monitor switch rewrote layout");

            var area0=WorkAreas[0];
            var spacing=new Size(115,147);
            var g=new IconGrid(model,area0,spacing);
            var pointer=new Point(402/g.Scale,1510/g.Scale);
            Check(g.Hit(pointer,0,new[]{"old"},out var rect,out var dock)==39 && dock==DesktopEdge.Bottom &&
                PixelNear(rect.Top*g.Scale,1381) && PixelNear(rect.Bottom*g.Scale,1528),"58px tail returned old row");
            var anchored=model.Copy();
            anchored.Find("old").Edge=dock;
            var differentPitch=new IconGrid(anchored,area0,new Size(115,150));
            Check(differentPitch.Locate(anchored.Find("old"),0,out var atBottom) &&
                PixelNear(atBottom.Top*differentPitch.Scale,1378),"edge stored an obsolete pixel offset");
            var larger=new IconGrid(anchored,WorkAreas[6],spacing);
            Check(larger.Locate(anchored.Find("old"),0,out var interior) &&
                PixelNear(interior.Top*larger.Scale,1323),"edge moved an interior slot across new rows");
            var other=g.Hit(pointer,0,new[]{"incoming"},out var next,out _);
            Check(other.HasValue && other!=39 && PixelNear(next.Bottom,g.Height) &&
                (next.Right<=rect.Left+Box.Eps || next.Left>=rect.Right-Box.Eps),"empty strip swapped occupied cell");
            var blocked=ReferenceGrid();
            blocked.Add("locked",4,2,2,8).Locked=true;
            var guarded=new IconGrid(blocked,area0,spacing);
            Check(!guarded.Hit(pointer,0,out _).HasValue &&
                guarded.Hit(pointer,0,new[]{"incoming"},out var free,out _).HasValue &&
                guarded.IsClear(free) && PixelNear(free.Bottom,guarded.Height),"edge target overlaps locked box");
            var tall=WorkAreas[4];
            var portrait=new IconGrid(model,tall,spacing);
            Check(portrait.Hit(new Point(4,1550/portrait.Scale),0,out var extra).HasValue &&
                PixelNear(extra.Y*portrait.Scale,1470),"newly visible row snapped to the old canvas");
            var paged=ReferenceGrid();
            paged.Place(Enumerable.Range(0,280).Select(i=>"p"+i),"");
            var pages=new IconGrid(paged,area0,spacing);
            Check(pages.PageCount>1 && !pages.Hit(new Point(1,pages.Height-1),0,out _).HasValue,
                "drop would cover the pager");
            Check(pages.Hit(pointer,1,out var lastPage).HasValue && PixelNear(lastPage.Bottom,pages.Height),
                "second page edge unreachable");
            Console.WriteLine("PASS  full work areas, physical pitch, occupied edges, paging and group drag on 8 monitor geometries");
        }

        static void WorkAreaViewRegression(string dir)
        {
            NativeSizeRegression(dir);
            var entry=new Entry{Key="icon",Label="icon",Path=Integration.Exe,Kind=Kind.App};
            using(var manager=new Manager(new Storage(dir),WorkAreas[0],new[]{entry}))
            {
                foreach(var area in WorkAreas)
                foreach(var mode in new[]{0,1,2})
                {
                    manager.Area=area;
                    manager.View=new ExplorerLayout.ViewState{Align=mode!=0,Auto=mode==2};
                    manager.SystemSpacing=new IconSpacing{Horizontal=115,Vertical=147};
                    var layout=manager.Data.Current=ReferenceGrid();
                    layout.Place(new[]{entry.Key},"",39);
                    string before=Json(layout);
                    var board=new Board(manager);
                    var canvas=(Canvas)Walk<Viewbox>(board).First().Child;
                    void Arrange()
                    {
                        var size=new Size(area.DipWidth,area.DipHeight);
                        board.Measure(size);board.Arrange(new Rect(size));board.UpdateLayout();
                    }
                    Arrange();
                    var grid=board.GridSpacing;
                    var corner=canvas.TranslatePoint(new Point(canvas.Width,canvas.Height),board);
                    Check(PixelNear(corner.X,area.DipWidth) && PixelNear(corner.Y,area.DipHeight),"viewbox left dead space");
                    var p=board.TranslatePoint(new Point(402*96.0/area.Dpi,(area.Height-1)*96.0/area.Dpi),canvas);
                    board.SelectItems(new[]{entry.Key});
                    var drag=new Board.ItemDrag(board,Ui.Logo,36,new Vector(-18,-18));
                    drag.Move(p);
                    var outline=drag.Outline.RenderTransform.Value;
                    double y=outline.OffsetY-3,x=outline.OffsetX-3;
                    Check(drag.Outline.Visibility==Visibility.Visible &&
                        PixelNear(y+drag.Outline.Height+6,canvas.Height) &&
                        drag.Icon.RenderTransform.Value.OffsetY+drag.Icon.Height<=canvas.Height+Box.Eps,
                        "outline or pointer clipped at bottom");
                    drag.Remove();
                    board.MoveAt(new[]{entry.Key},p);
                    board.Draw();Arrange();
                    var tile=Walk<Border>(board).Single(t=>t.Tag==entry);
                    Check(PixelNear(Canvas.GetLeft(tile)-2,x) && PixelNear(Canvas.GetTop(tile)-2,y) &&
                        PixelNear(Canvas.GetTop(tile)+tile.Height+2,canvas.Height),"released tile jumped from outline");
                    var copy=new JavaScriptSerializer().Deserialize<Layout>(Json(layout));
                    copy.Validate();
                    if(mode!=0)
                    {
                        var saved=new IconGrid(copy,area,manager.Pitch,manager.View.Auto);
                        Check(saved.Locate(copy.Find(entry.Key),0,out var pos) && PixelNear(pos.Bottom,saved.Height),
                            "edge lost on reload with snapping enabled");
                    }
                    manager.Undo();
                    Check(Json(manager.Data.Current)==before,"edge placement undo failed");
                }
                foreach(bool fromBox in new[]{false,true})
                {
                    manager.Area=WorkAreas[4];
                    manager.View=new ExplorerLayout.ViewState{Align=true,Auto=true};
                    var layout=manager.Data.Current=ReferenceGrid();
                    var source=fromBox?layout.Add("source",3,2,9,1).Id:"";
                    layout.Place(new[]{entry.Key},source);
                    var board=new Board(manager);
                    var grid=board.GridSpacing;
                    board.MoveAt(new[]{entry.Key},new Point(402/grid.Scale,1550/grid.Scale));
                    var slot=layout.Find(entry.Key);
                    Check(slot.BoxId=="" && grid.Locate(slot,0,out var r) && PixelNear(r.Top*grid.Scale,1470),
                        "automatic packing pulled the icon out of the extended work area");
                }
            }
            Console.WriteLine("PASS  WPF bottom edge, drag preview, commit, restore and undo, free/snap/automatic modes");
        }

        static void NativeSizeRegression(string dir)
        {
            var items=Enumerable.Range(0,23).Select(i=>new Entry{Key="app"+i,Label="Desktop icon long filename "+i,
                Path=Integration.Exe,Kind=Kind.App}).ToArray();
            using(var manager=new Manager(new Storage(dir),WorkAreas[0],items))
            {
                var screenshot=new MonitorArea{Width=3200,Height=1904,Dpi=192};
                foreach(var area in new[]{screenshot,WorkAreas[0],WorkAreas[1],WorkAreas[3],WorkAreas[6]})
                foreach(int size in new[]{32,48,96})
                {
                    manager.Area=area;
                    manager.View=new ExplorerLayout.ViewState{Size=size,Align=true};
                    double dpi=area.Dpi/96.0;
                    int px=(int)Math.Round(size*dpi);
                    int x=(int)Math.Round((size+28)*dpi),y=(int)Math.Round((size+54)*dpi);
                    manager.SystemSpacing=new IconSpacing{Horizontal=x,Vertical=y};
                    var model=manager.Data.Current=ReferenceGrid();
                    var group=model.Add("test",5,5,13,0);
                    model.Place(items.Take(10).Select(e=>e.Key),"");
                    model.Place(items.Skip(10).Select(e=>e.Key),group.Id);
                    var baseline=Json(model);
                    var board=new Board(manager);
                    var screen=new Size(area.DipWidth,area.DipHeight);
                    void Arrange(){board.Measure(screen);board.Arrange(new Rect(screen));board.UpdateLayout();}
                    Arrange();
                    Rect Icon(int i)
                    {
                        var tile=Walk<Border>(board).Single(t=>t.Tag==items[i]);
                        var image=Walk<Image>(tile).Single();
                        return image.TransformToAncestor(board).TransformBounds(new Rect(image.RenderSize));
                    }
                    Check(PixelNear(Icon(0).Width*dpi,px) && PixelNear(Icon(10).Width*dpi,px),
                        $"Explorer and default group image size mismatch on {area.Width} at {area.Dpi} DPI for {size}");
                    if(area.Width==3200 && size==48)
                    {
                        Check(PixelNear((Icon(1).Y-Icon(0).Y)*dpi,204) &&
                              PixelNear((Icon(9).X-Icon(0).X)*dpi,152) && PixelNear(Icon(9).Y,Icon(0).Y),
                              "loose Windows pitch compressed or forced extra row");
                        group.H=3.55;
                        board.Draw();Arrange();
                        var row=(Icon(15).Y-Icon(10).Y)*dpi;
                        Check(row<204 && row>=180 && PixelNear(Icon(10).Width*dpi,96),
                            "group did not fit the extra row or shrank its icon");
                        manager.Data.Spacing.Vertical=y;
                        board.Draw();Arrange();
                        Check(PixelNear((Icon(15).Y-Icon(10).Y)*dpi,204),"custom group pitch was overridden");
                        manager.Data.Spacing.Vertical=0;
                        group.H=5;
                    }
                    Check(baseline==Json(model),"rendering changed the saved layout");
                }
            }
            Console.WriteLine("PASS  native icon sizes, Windows desktop pitch, group rows and custom spacing at 100-200% DPI");
        }
    }
}
