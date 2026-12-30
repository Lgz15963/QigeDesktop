using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace Qige
{
    internal static partial class Tests
    {
        static void LayoutRegression()
        {
            var area=new MonitorArea{Width=2560,Height=1528,Dpi=144};
            var pitch=new Size(115,147);
            var m=Layout.Create(area.DipWidth,area.DipHeight);
            var box=m.Add("group",2,2,2,1);
            m.Place(new[]{"far"},"",53);
            m.Find("far").OffsetY=.15;
            var original=m.Copy();
            var grid=new IconGrid(original,area,pitch);
            Check(grid.Locate(53,0,out var far),"expected first-page reference icon");
            Check(m.Reshape(box,box.X+2/m.CellWidth,box.Y,box.W,box.H),"small horizontal box move");
            IconGrid.KeepLoosePositions(original,m,area,pitch);
            m.Validate();
            Check(new IconGrid(m,area,pitch).Locate(m.Find("far").Index,0,out var moved) && moved==far &&
                m.Find("far").OffsetY==.15 && original.Find("far").Index==53,
                "a 3-pixel fence move must not displace an unrelated icon by two rows");

            // Test both compact and paged views. Cells under a new box may move,
            // but every still-available cell must keep its original occupant.
            foreach(var spacing in new[]{new Size(90,105),pitch,new Size(210,240)})
            {
                var model=Layout.Create(area.DipWidth,area.DipHeight);
                model.Place(Enumerable.Range(0,315).Select(i=>"loose"+i),"");
                void Edit(Action action)
                {
                    var before=model.Copy();
                    var oldView=new IconGrid(before,area,spacing);
                    action();
                    IconGrid.KeepLoosePositions(before,model,area,spacing);
                    model.Validate();
                    var current=new IconGrid(model,area,spacing);
                    var byKey=model.Slots.ToDictionary(s=>s.Key,Layout.Keys);
                    int checkedCells=0;
                    foreach(var item in before.Slots.Where(s=>s.BoxId==""))
                    {
                        for(int page=0;page<Math.Min(oldView.PageCount,current.PageCount);page++)
                        {
                            if(!oldView.Locate(item.Index,page,out var prior))continue;
                            var pt=new Point(prior.X+prior.Width/2,prior.Y+prior.Height/2);
                            int? hit=current.Hit(pt,page,out _);
                            if(hit.HasValue)
                            {
                                Check(byKey[item.Key].Index==hit.Value,"an uncovered cell changed pages or position");
                                checkedCells++;
                            }
                            break;
                        }
                    }
                    Check(checkedCells>200,"unexpected loss of available cells");
                }
                Box group=null;
                Edit(()=>group=model.Add("new",4,3,3,2));
                Edit(()=>model.Reshape(group,4.15,2.5,5.3,4.5));
                Edit(()=>model.Dissolve(group));
            }

            var small=Layout.Create(528,376);
            small.Add("right",4,4,2,0);
            var left=small.Add("left");
            Check(left!=null && left.X==0 && left.W==2 && left.H>=2,"available left edge rejected");
            small.Validate();
            var narrow=Layout.Create(528,376);
            narrow.Boxes.Add(new Box{X=1.7,Y=0,W=4.3,H=4});
            Check(narrow.Add("narrow")!=null,"available fractional strip rejected");
            narrow.Validate();
            var full=Layout.Create(528,376);
            full.Boxes.Add(new Box{X=1,Y=0,W=5,H=4});
            Check(full.Add("blocked")==null,"minimum width and loose-icon reserve must be respected");
            full.Validate();

            var currentLayout=Layout.Create(1848,1034);
            var oldFiles=Enumerable.Range(0,231).Select(i=>Fake(i+".txt",Kind.Document))
                .ToDictionary(e=>e.Key,Layout.Keys);
            currentLayout.Reconcile(oldFiles.Values);
            var added=Fake("new.lnk");
            var next=new Dictionary<string,Entry>(Layout.Keys){{added.Key,added}};
            Check(currentLayout.ReleaseRemovedFiles(oldFiles,next,Array.Empty<Layout>())==231,
                "temporary unsaved files left permanent slots");
            currentLayout.Reconcile(next.Values);
            Check(currentLayout.Find(added.Key).Index==0,"new shortcut pushed onto an empty second page");

            var protectedLayout=Layout.Create(1848,1034);
            protectedLayout.Place(new[]{"saved.txt"},"");
            var snapshot=protectedLayout.Copy();
            protectedLayout.Place(new[]{"old-gap.txt","app.lnk","folder","system","temp.txt"},"");
            var g=protectedLayout.Add("group");
            protectedLayout.Place(new[]{"photo.png"},g.Id,5);
            var existing=new[]{Fake("saved.txt",Kind.Document),Fake("app.lnk"),Fake("folder",Kind.Folder),
                Fake("system",Kind.System),Fake("temp.txt",Kind.Document),Fake("photo.png",Kind.Media)}
                .ToDictionary(e=>e.Key,Layout.Keys);
            var released=new List<Slot>();
            Check(protectedLayout.ReleaseRemovedFiles(existing,next,new[]{snapshot},released.Add)==2 &&
                released.Any(s=>s.Key=="photo.png" && s.BoxId==g.Id && s.Index==5) &&
                released.Any(s=>s.Key=="temp.txt"),"deleted file undo locations were not retained");
            Check(new[]{"saved.txt","old-gap.txt","app.lnk","folder","system"}.All(k=>protectedLayout.Find(k)!=null) &&
                snapshot.Slots.Count==1 && snapshot.Find("saved.txt").Index==0,"a protected gap or backup changed");
            protectedLayout.Validate();
            Console.WriteLine("PASS  stable loose cells across fence edits, left-edge creation and temporary file slots");
        }
    }
}
