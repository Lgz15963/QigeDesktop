using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Qige
{
    internal static partial class Tests
    {
        static void GroupScrollRegression(string dir)
        {
            var area=WorkAreas[0];
            Entry App(int i)=>new Entry{Key="app"+i,Label="Application "+i,Kind=Kind.App,Path=Integration.Exe};
            using(var owner=new Manager(new Storage(dir),area,Enumerable.Range(0,30).Select(App)))
            {
                owner.SystemSpacing=new IconSpacing{Horizontal=115,Vertical=150};
                var layout=owner.Data.Current=ReferenceGrid();
                var box=layout.Add("工具",5,8,11,0);
                box.Locked=true;box.X=11.1640625;box.W=16-box.X;box.H=7.731675392670155;
                layout.Place(Enumerable.Range(0,41).Select(i=>"app"+i),box.Id);
                layout.Slots.Remove(layout.Find("app33"));
                string original=Json(layout);
                var board=new Board(owner);
                Board.BoxFrame frame=null;
                ScrollViewer viewer=null;
                Border marker=null;
                void Arrange(bool redraw=false)
                {
                    if(redraw)board.Draw();
                    var size=new Size(area.DipWidth,area.DipHeight);
                    board.Measure(size);board.Arrange(new Rect(size));board.UpdateLayout();Pump();
                    frame=Walk<Board.BoxFrame>(board).Single();
                    viewer=Walk<ScrollViewer>(frame).Single();
                    marker=((Grid)frame.Child).Children.OfType<Border>().Single(b=>b.Width==3);
                }
                void Wheel()
                {
                    var wheel=new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,-120)
                        {RoutedEvent=Mouse.PreviewMouseWheelEvent};
                    viewer.RaiseEvent(wheel);Arrange();
                    Check(wheel.Handled,"group wheel leaked to desktop pager");
                }
                void Fits(string scenario)
                {
                    Wheel();
                    Check(viewer.ScrollableHeight==0 && viewer.VerticalOffset==0 && marker.Visibility==Visibility.Collapsed,
                        "unexpected scrolling for "+scenario);
                }
                Arrange();
                Fits("six visible rows with ten missing shortcuts at the end");
                var headerWheel=new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,-120)
                    {RoutedEvent=Mouse.MouseWheelEvent};
                frame.Header.RaiseEvent(headerWheel);
                Check(headerWheel.Handled,"wheel on header leaked to desktop pager");
                var small=box.Copy();small.H=4;
                frame.Display(small);Arrange();Wheel();
                Check(viewer.VerticalOffset>0 && marker.Visibility==Visibility.Visible,"smaller group lost scrolling");
                frame.Display(box);Arrange();
                Fits("enlarged group");
                owner.Data.Spacing.Vertical=190;
                Arrange(true);
                Fits("last caption fits, trailing custom spacing does not");
                owner.Data.Spacing.Vertical=0;

                owner.Live.Remove("app7");
                owner.Live.Add("app40",App(40));
                Arrange(true);Wheel();
                Check(viewer.VerticalOffset>0 && marker.Visibility==Visibility.Visible,
                    "an item below reserved gaps must remain reachable");
                owner.Live.Remove("app40");
                Arrange(true);
                Fits("removed last item after scrolling");
                Check(Json(layout)==original,"scrolling rewrote saved slots");

                box.List=true;
                for(int i=4;i<30;i++)owner.Live.Remove("app"+i);
                Arrange(true);
                Fits("short list");
                owner.Live.Clear();
                Arrange(true);
                Fits("empty group with saved positions");
                Check(Walk<TextBlock>(frame).Any(t=>t.Text=="拖入桌面图标"),"missing empty group prompt");
            }
            Console.WriteLine("PASS  group scroll range, wheel, resize, reserved slots, list and empty views");
        }
    }
}
