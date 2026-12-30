using System;
using System.IO;
using System.Linq;
using System.Windows;

namespace Qige
{
    internal static partial class Tests
    {
        static void HostRegression()
        {
            var bar=new Rect(0,1032,1920,48);
            var apps=new Rect(700,1032,520,48);
            var tray=new Rect(1640,1032,280,48);
            Check(TaskbarMonitor.Locate(bar,new[]{apps,tray},157,BarSide.Apps).Left==1224,
                "monitor hugs centred buttons, not the left screen edge");
            Check(TaskbarMonitor.Locate(bar,new[]{apps,new Rect(1300,1032,620,48)},157,BarSide.Apps).Right==696,
                "monitor can sit immediately before centred buttons");
            Check(TaskbarMonitor.Locate(bar,new[]{apps,tray},157,BarSide.Tray).Right==1636,
                "tray placement still honours the tray edge");
            var root=Path.Combine(Path.GetTempPath(),"QigeHost-"+Guid.NewGuid().ToString("N"));
            var personal=Path.Combine(root,"Personal");
            var shared=Path.Combine(root,"Public");
            var moved=Path.Combine(root,"Moved");
            var item=Path.Combine(personal,"demo.txt");
            var common=Path.Combine(shared,"demo.txt");
            try
            {
                Directory.CreateDirectory(personal);Directory.CreateDirectory(shared);
                File.WriteAllText(item,"user");File.WriteAllText(common,"public");
                var first=Catalog.ScanDirectories(personal,shared,null,out _,out var failed);
                Check(!failed && first.Count==2,"both desktop roots can contain the same file name");
                File.WriteAllText(item,"new content");
                var next=Catalog.ScanDirectories(personal,shared,first,out var redraw,out failed);
                Check(redraw && !failed,"same-name replacement refreshes the icon");
                Catalog.NotifyChanged(item);
                next=Catalog.ScanDirectories(personal,shared,next,out redraw,out failed);
                Check(redraw,"file watcher can invalidate even identical file stamps");
                next=Catalog.ScanDirectories(personal,shared,next,out redraw,out failed);
                Check(!redraw,"no repeated refresh for an unchanged file");
                Directory.Move(personal,moved);
                Catalog.NotifyChanged(item);
                File.Delete(common);
                next=Catalog.ScanDirectories(personal,shared,next,out _,out failed);
                Check(failed && next.Single().Path==item,"preserve only the failed directory, other roots still update");
                Directory.Move(moved,personal);
                next=Catalog.ScanDirectories(personal,shared,next,out redraw,out failed);
                Check(!failed && redraw && next.Single().Path==item,"do not lose notifications while a root is offline");
                Directory.Move(personal,moved);
                next=Catalog.ScanDirectories(moved,shared,next,out _,out failed);
                Check(!failed && next.Single().Path==Path.Combine(moved,"demo.txt") && next.Single().Key=="user:demo.txt",
                    "redirected desktop uses new paths but preserves layout keys");
                next=Catalog.ScanDirectories(personal,shared,next,out _,out failed);
                Check(failed && next.Count==0,"do not resurrect files from a different desktop location");
            }
            finally
            {
                foreach(string file in new[]{common,item,Path.Combine(moved,"demo.txt")})if(File.Exists(file))File.Delete(file);
                foreach(string dir in new[]{personal,shared,moved,root})if(Directory.Exists(dir))Directory.Delete(dir);
            }
        }
    }
}
