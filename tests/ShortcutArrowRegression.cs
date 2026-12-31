using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Qige
{
    internal static partial class Tests
    {
        static byte[] IconBytes(ImageSource source)
        {
            var image=(BitmapSource)source;
            var pixels=new byte[image.PixelWidth*image.PixelHeight*4];
            new FormatConvertedBitmap(image,PixelFormats.Pbgra32,null,0).CopyPixels(pixels,image.PixelWidth*4,0);
            return pixels;
        }

        static void ShortcutArrowRegression(string dir)
        {
            var path=Path.Combine(dir,"Qige icon test.lnk");
            var url=Path.Combine(dir,"Qige icon test.url");
            try
            {
                dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
                try
                {
                    dynamic link=shell.CreateShortcut(path);
                    try {link.TargetPath=Integration.Exe;link.IconLocation=Integration.Exe+",0";link.Save();}
                    finally {Marshal.ReleaseComObject(link);}
                }
                finally {Marshal.ReleaseComObject(shell);}
                File.WriteAllText(url,"[InternetShortcut]\r\nURL=about:blank\r\nIconIndex=0\r\nIconFile="+Integration.Exe+"\r\n");
                var shortcut=new Entry{Path=path,Key="shortcut",Label="Shortcut",Kind=Kind.App};
                var internet=new Entry{Path=url,Key="url",Label="URL",Kind=Kind.App};
                var app=new Entry{Path=Integration.Exe,Key="app",Label="Application",Kind=Kind.App};
                var original=File.ReadAllBytes(path);
                var plain=Catalog.DesktopIcon(app,48);
                Check(ReferenceEquals(plain,Catalog.DesktopIcon(app,48,true)),"ordinary icon reloaded");
                var overlay=Enumerable.Range(1,15).Where(i=>Catalog.DisplayIndex((i<<24)|719,true)==719).Single();
                for(int i=0;i<=15;i++)
                {
                    int raw=(i<<24)|719;
                    Check(Catalog.DisplayIndex(raw,false)==raw && Catalog.DisplayIndex(raw,true)==(i==overlay?719:raw),
                        "non-shortcut badge changed");
                }
                foreach(var entry in new[]{shortcut,internet})
                {
                    var shown=IconBytes(Catalog.DesktopIcon(entry,48));
                    var enlarged=IconBytes(Catalog.DesktopIcon(entry,128));
                    var hidden=IconBytes(Catalog.DesktopIcon(entry,128,true));
                    var standard=Catalog.DesktopIcon(entry,48,true);
                    Check(!shown.SequenceEqual(IconBytes(standard)) && !enlarged.SequenceEqual(hidden),
                        "arrow still present on "+entry.Key);
                    if(entry==shortcut)Check(IconBytes(plain).SequenceEqual(IconBytes(standard)),
                        "hiding the arrow changed the original icon");
                    Check(ReferenceEquals(standard,Catalog.DesktopIcon(entry,48,true)),"cached plain icon lost");
                    Catalog.RefreshIcons();
                    Check(IconBytes(standard).SequenceEqual(IconBytes(Catalog.DesktopIcon(entry,48,true))),
                        "refresh restored an unwanted arrow");
                    Check(shown.SequenceEqual(IconBytes(Catalog.DesktopIcon(entry,48))) &&
                        enlarged.SequenceEqual(IconBytes(Catalog.DesktopIcon(entry,128))),"restore left a stale icon");
                }
                using(var owner=new Manager(new Storage(dir),new MonitorArea{Width=1920,Height=1032,Dpi=96},
                    new[]{shortcut,internet,app}))
                {
                    var layout=owner.Data.Current;
                    layout.Move(new[]{internet.Key},layout.Add("Links").Id);
                    var board=new Board(owner,true);
                    byte[] Read(Entry entry)
                    {
                        var size=new Size(owner.Area.DipWidth,owner.Area.DipHeight);
                        board.Measure(size);board.Arrange(new Rect(size));board.UpdateLayout();
                        return IconBytes(Walk<Image>(Walk<Border>(board).Single(t=>t.Tag==entry)).Single().Source);
                    }
                    var loose=Read(shortcut);var grouped=Read(internet);var exe=Read(app);
                    owner.PreviewShortcutArrows(true);board.Draw();
                    Check(!loose.SequenceEqual(Read(shortcut)) && !grouped.SequenceEqual(Read(internet)) &&
                        exe.SequenceEqual(Read(app)),"group and desktop preference mismatch");
                    owner.PreviewShortcutArrows(null);board.Draw();
                    Check(loose.SequenceEqual(Read(shortcut)) && grouped.SequenceEqual(Read(internet)),"redraw did not restore arrows");
                }
                Check(original.SequenceEqual(File.ReadAllBytes(path)),"shortcut was edited");
                Console.WriteLine("PASS  shortcut arrows, shell badges, normal and large icon caches, groups and restore");
            }
            finally {File.Delete(path);File.Delete(url);}
        }
    }
}
