using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Qige
{
    internal static partial class Tests
    {
        static Manager SampleDesktop(string dir)
        {
            var files=new[]{"a.txt","b.txt","c.txt","d.txt","e.txt"}.Select(name=>new Entry{
                Key="user:"+name,Label=name,Path=Path.Combine(dir,name),Kind=Kind.Document}).ToArray();
            var owner=new Manager(new Storage(dir),new MonitorArea{Width=1440,Height=900,Dpi=96},files);
            var layout=owner.Data.Current=Layout.Create(1440,900);
            var box=layout.Add("格子",4,3,6,1);
            layout.Place(files.Take(3).Select(e=>e.Key),"");
            layout.Place(files.Skip(3).Select(e=>e.Key),box.Id);
            return owner;
        }
        static void DesktopRegression(string dir)
        {
            const string a="user:a.txt",b="user:b.txt",c="user:c.txt",d="user:d.txt",e="user:e.txt";
            using(var owner=SampleDesktop(dir))
            {
                owner.View.Auto=true;
                var box=owner.Data.Current.Boxes.Single();
                owner.Change(m=>m.Move(new[]{a},box.Id));
                Check(owner.Data.Current.Find(b).Index==0 && owner.Data.Current.Find(c).Index==1,"menu did not auto arrange");
                owner.Undo();
                var paths=owner.Live.Values.Select(x=>x.Path).OrderBy(x=>x).ToArray();
                owner.AcceptDrop(new[]{owner.Live[a].Path},box.Id,0,false);
                Check(owner.Data.Current.Find(a).BoxId==box.Id && owner.Data.Current.Find(b).Index==0 &&
                    owner.Data.Current.Find(d).Index==0 && !owner.FileUndoPending && owner.CanUndo,"desktop drop ejected an item or recorded file undo");
                owner.Undo();
                owner.AcceptDrop(new[]{owner.Live[a].Path,Path.Combine(dir,"unrelated.txt")},box.Id,4,true);
                Check(owner.FileUndoPending && !owner.CanUndo && owner.Data.Current.Find(a).Index==4 &&
                    owner.Data.Current.Slots.Count==5 && paths.SequenceEqual(owner.Live.Values.Select(x=>x.Path).OrderBy(x=>x)),
                    "confirmed transfer must group only matching desktop entries");
                owner.Data.Current.Validate();
                owner.ConsumeFileUndo();
                owner.Create(new[]{b});
                Check(owner.Data.Current.Find(c).Index==0,"selection-created group did not auto arrange");
                owner.Undo();
                owner.Data.SaveAs("reference");
                var original=Json(owner.Data.History);
                owner.Change(m=>m.Boxes[0].Title="revised");
                var next=owner.Live.ToDictionary(p=>p.Key,p=>p.Value,Layout.Keys);
                next.Remove(d);
                next.Add("user:z.txt",new Entry{Key="user:z.txt",Label="z.txt",Path=Path.Combine(dir,"z.txt"),Kind=Kind.Document});
                RenamedEventArgs Rename(string from,string to)=>new RenamedEventArgs(WatcherChangeTypes.Renamed,dir,to,from);
                var map=Manager.RenameMap(owner.Live.Keys,next,new[]{Rename("d.txt","middle.tmp"),Rename("middle.tmp","z.txt"),
                    Rename("b.txt","swap.tmp"),Rename("c.txt","b.txt"),Rename("swap.tmp","c.txt")},dir,dir+"other");
                Check(map.Count==3 && map[b]==c && map[c]==b && map[d]=="user:z.txt","rename chain or swap");
                owner.ReplaceKeys(map);owner.ReconcileDesktop(next,true);
                owner.Data.Current.Validate();owner.Undo();
                Check(owner.Data.Current.Find("user:z.txt").BoxId==box.Id && owner.Data.Current.Find(d)==null &&
                    owner.Data.Current.Find(c).Index==0 && Json(owner.Data.History)==original,"rename lost group, undo or saved history");
                owner.Data.Current.Validate();
                var remaining=next.Where(p=>p.Key!=e && p.Key!="user:z.txt").ToDictionary(p=>p.Key,p=>p.Value,Layout.Keys);
                owner.ReconcileDesktop(remaining,true);
                Check(owner.Data.Current.Find(e)!=null && owner.Data.Current.Find("user:z.txt")==null,"released a saved gap or kept a temporary gap");
                owner.ReconcileDesktop(next,true);
                Check(owner.Data.Current.Find("user:z.txt").BoxId==box.Id && owner.Data.Current.Find("user:z.txt").Index==0,"restored file lost position");
                owner.Data.Validate();
            }
            using(var owner=SampleDesktop(dir))
            {
                owner.Data.Current.Place(new[]{"user:saved.txt","user:app.lnk"},"");
                owner.Data.SaveAs("protected");
                owner.Data.Current.Place(new[]{"user:old.txt","user:unknown","public:old.zip","user:uninstalled.exe"},"");
                var before=Json(owner.Data);
                var gaps=owner.UnusedFileSlots();
                Check(gaps.SetEquals(new[]{"user:old.txt","public:old.zip"}),"legacy cleanup included protected slots");
                owner.ClearFileSlots(gaps);
                Check(owner.Data.Current.Find("user:old.txt")==null,"legacy gap cleanup failed");
                owner.Undo();Check(Json(owner.Data)==before,"legacy cleanup undo changed history");
                owner.Change(m=>m.Boxes[0].Title="first");
                owner.RecordFileAction();owner.RecordFileAction();
                owner.Change(m=>m.Boxes[0].Title="second");
                Check(!owner.FileUndoPending,"new layout change behind older files");
                owner.Undo();Check(owner.FileUndoPending,"interleaved file action lost");
                owner.ConsumeFileUndo();Check(owner.FileUndoPending,"second file action lost");
                owner.ConsumeFileUndo();Check(!owner.FileUndoPending && owner.CanUndo,"layout action lost");
                owner.Undo();Check(!owner.CanUndo,"extra undo");
            }
            Console.WriteLine("PASS  desktop paths, auto-arrange, grouped drops, rename chains, temporary gaps, ordered undo");
        }
        static void SelectionRegression(string dir)
        {
            using(var owner=SampleDesktop(dir))
            {
                var box=owner.Data.Current.Boxes.Single();
                owner.Data.Current.Place(owner.Live.Keys.OrderBy(k=>k),box.Id);
                var preview=new Board(owner);
                preview.Measure(new Size(1440,900));preview.Arrange(new Rect(0,0,1440,900));preview.UpdateLayout();
                preview.SelectTile("user:a.txt",ModifierKeys.None);
                preview.SelectTile("user:d.txt",ModifierKeys.Shift);
                Check(Walk<TextBlock>(preview).Any(t=>t.Text=="已选 4 项"),"Shift range omitted entries");
                var range=preview.SelectionTiles(box.Id,new Rect(0,0,1800,1200));
                Check(range.Count==5 && preview.SelectionTiles("",new Rect(0,0,1800,1200)).Count==0 &&
                    preview.SelectionTiles(box.Id,range.First().Bounds).Count==1,"marquee scope or viewport clipping");
                var board=new Board(owner,true);
                owner.Change(m=>m.Boxes[0].Title="remain");
                owner.Demo=false;
                int verbs=0,undos=0;
                preview.RunVerb=(h,p,v,s)=>verbs++;
                foreach(var key in new[]{Key.Delete,Key.C,Key.V,Key.X,Key.F2})
                    Check(!preview.FileKey(key,key==Key.Delete || key==Key.F2?ModifierKeys.None:ModifierKeys.Control,false),"preview executed file action");
                Check(verbs==0,"preview invoked shell");
                board.RunVerb=(h,p,v,s)=>verbs++;
                board.RunUndo=(h,run)=>++undos>1;
                foreach(var name in new[]{"user:a.txt","user:b.txt"})
                {
                    board.SelectItems(new[]{name});board.FileKey(Key.Delete,ModifierKeys.None,false);
                }
                bool CtrlZ()=>board.FileKey(Key.Z,ModifierKeys.Control,false);
                Check(verbs==2 && CtrlZ() && owner.FileUndoPending && CtrlZ() && owner.FileUndoPending &&
                    CtrlZ() && !owner.FileUndoPending && !CtrlZ() && undos==3 && owner.CanUndo &&
                    owner.Data.Current.Boxes[0].Title=="remain","failed undo or repeated Ctrl+Z skipped to layout");
                owner.Demo=true;
            }
            Console.WriteLine("PASS  Shift, marquee clipping, layout-only preview, cancelled and repeated Ctrl+Z (mock verbs)");
        }
    }
}
