using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Qige
{
    internal static partial class Tests
    {
        static void RecycleBinRegression(string dir)
        {
            var bin=new Entry{Kind=Kind.System,Key=Catalog.RecycleBinKey,Label="回收站",
                Path="shell:::{645FF040-5081-101B-9F08-00AA002F954E}"};
            var app=new Entry{Kind=Kind.App,Key="app",Path=Integration.Exe,Label="Application"};
            // A second, known image index lets us test both transitions without
            // sending any real files to the user's bin or emptying it.
            int original=Task.Run(()=>Catalog.ShellIconIndex(bin.Path)).Result;
            int alternate=Catalog.ShellIconIndex(app.Path);
            Check(original>=0 && alternate>=0 && original!=alternate,"shell icon lookup");
            using(var manager=new Manager(new Storage(dir),WorkAreas[0],new[]{bin,app}))
            {
                var layout=manager.Data.Current;
                layout.Place(new[]{bin.Key,app.Key},"");
                var board=new Board(manager,true);
                var preview=new Board(manager);
                Image Icon(Board view,Entry item)
                {
                    var size=new Size(manager.Area.DipWidth,manager.Area.DipHeight);
                    view.Measure(size);view.Arrange(new Rect(size));view.UpdateLayout();
                    return Walk<Image>(Walk<Border>(view).Single(t=>t.Tag==item)).Single();
                }
                foreach(bool grouped in new[]{false,true})
                {
                    if(grouped)
                    {
                        layout.Move(new[]{bin.Key},layout.Add("Test").Id);
                        board.Draw();preview.Draw();
                    }
                    var saved=Json(layout);
                    var image=Icon(board,bin);
                    var peer=Icon(preview,bin);
                    var prior=image.Source;
                    var other=Icon(board,app).Source;
                    var large=Catalog.DesktopIcon(bin,160);
                    Check(!Catalog.UpdateRecycleBin(bin,-1) && !Catalog.UpdateRecycleBin(bin,original) &&
                        !Catalog.UpdateRecycleBin(app,original) && ReferenceEquals(large,Catalog.DesktopIcon(bin,160)),
                        "failed or unchanged probe evicted cached image");
                    Check(Catalog.UpdateRecycleBin(bin,alternate),"bin index change ignored");
                    board.RefreshRecycleBin(bin);preview.RefreshRecycleBin(bin);
                    Check(!IconBytes(prior).SequenceEqual(IconBytes(image.Source)) && ReferenceEquals(image.Source,peer.Source)
                        && !ReferenceEquals(large,Catalog.DesktopIcon(bin,160)),"stale bin image or preview");
                    Check(Catalog.UpdateRecycleBin(bin,original),"return to original bin state ignored");
                    board.RefreshRecycleBin(bin);preview.RefreshRecycleBin(bin);
                    Check(IconBytes(prior).SequenceEqual(IconBytes(image.Source)) && ReferenceEquals(image,Icon(board,bin))
                        && ReferenceEquals(other,Icon(board,app).Source) && saved==Json(layout),
                        "bin refresh changed another tile or layout");
                }
            }
            Console.WriteLine("PASS  recycle bin icon transitions, cache, desktop, group and preview");
        }
    }
}
