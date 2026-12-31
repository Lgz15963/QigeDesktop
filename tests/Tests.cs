using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Microsoft.Win32;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Web.Script.Serialization;

namespace Qige
{
    internal static partial class Tests
    {
        static void IntegrationTest()
        {
            if(!Integration.Scratch.StartsWith(@"Software\QigeTest_"))throw new InvalidOperationException();
            using(var key=Registry.CurrentUser.CreateSubKey(Integration.Scratch,true))
            {
                using(var run=key.CreateSubKey("Run",true))run.SetValue("unrelated","preserved");
            }
            try
            {
                Check(!Integration.Startup && !Integration.Verb,"fresh preferences");
                using(var key=Registry.CurrentUser.CreateSubKey(Integration.Scratch+@"\InprocServer32"))
                {
                    Check(!Integration.IsEmptyServer(null) && !Integration.IsEmptyServer(key),"missing value mistaken for a classic override");
                    key.SetValue("","CustomMenu.dll");
                    Check(!Integration.IsEmptyServer(key),"custom handler mistaken for classic override");
                    key.SetValue("","");
                    Check(Integration.IsEmptyServer(key) && (string)key.GetValue("")=="","explicit empty override ignored or edited");
                }
                Check(ShellMenus.UseExplorer(22000,true,false,false) && ShellMenus.UseExplorer(26300,true,false,false),
                    "stock Windows 11 must delegate board menus");
                Check(!ShellMenus.UseExplorer(19045,true,false,false) && !ShellMenus.UseExplorer(26300,true,false,true) &&
                    !ShellMenus.UseExplorer(26300,false,false,false) && !ShellMenus.UseExplorer(26300,true,true,false),
                    "classic, preview and extended menus must use shell verbs");
                Check(!MoreMenu.Forward(new[]{"--more","1","10"}) && !MoreMenu.Forward(new[]{"--more","0","0"}) &&
                    !MoreMenu.Forward(new[]{"--more","0"}),"malformed menu command accepted");
                var actions=new[]{new CommandItem("新建格子",()=>{},nativeId:0),null,
                    new CommandItem("设置中心",()=>{},nativeId:4)};
                var branch=MoreMenu.BackgroundPath+@"\"+MoreMenu.Name;
                using(var a=MoreMenu.Register(12,Array.Empty<string>(),actions))
                {
                    Check(a!=null,"unable to register isolated classic submenu");
                    using(var root=Registry.CurrentUser.OpenSubKey(branch))
                    using(var cmd=root.OpenSubKey(@"shell\Qige4\command"))
                        Check((string)root.GetValue("MUIVerb")==NativeMenu.Label && (string)root.GetValue("SubCommands")=="" &&
                            (string)cmd.GetValue("")=="\""+Integration.Exe+"\" --more 12 4","classic menu must address only the selected command");
                    using(var next=MoreMenu.Register(13,Array.Empty<string>(),actions))
                    {
                        a.Dispose();
                        using(var cmd=Registry.CurrentUser.OpenSubKey(branch+@"\shell\Qige0\command"))
                            Check(((string)cmd.GetValue("")).EndsWith("--more 13 0"),"old session removed a new menu");
                    }
                }
                Check(Registry.CurrentUser.OpenSubKey(branch)==null,"desktop menu leaked after dismissal");
                using(var a=MoreMenu.Register(16,Array.Empty<string>(),actions))
                using(var process=Process.GetCurrentProcess())
                {
                    MoreMenu.ClearAbandoned(process.Id+1);
                    using(var key=Registry.CurrentUser.OpenSubKey(branch))Check(key!=null,"unrelated guard removed a menu");
                    MoreMenu.ClearAbandoned(process.Id);
                    Check(Registry.CurrentUser.OpenSubKey(branch)==null,"abandoned menu remained registered");
                }
                var paths=new[]{@"D:\Desktop\文件 A.txt",@"C:\Users\Public\Desktop\B.lnk"};
                using(var a=MoreMenu.Register(14,paths,actions))
                using(var root=Registry.CurrentUser.OpenSubKey(MoreMenu.ItemsPath+@"\"+MoreMenu.Name))
                {
                    string filter=(string)root.GetValue("AppliesTo");
                    Check(paths.All(p=>filter.Contains("System.ParsingPath:=\""+p+"\"")) &&
                        (string)root.GetValue("MultiSelectModel")=="Player","unrelated files must not get a desktop verb");
                }
                Check(MoreMenu.Register(15,new[]{"shell:::{645FF040-5081-101B-9F08-00AA002F954E}"},actions)==null &&
                    Registry.CurrentUser.OpenSubKey(MoreMenu.ItemsPath+@"\"+MoreMenu.Name)==null,"file menu escaped its selection");
                var mods=ModifierKeys.Control|ModifierKeys.Shift;
                Check(Board.IconShortcut(Key.D2,mods)==96 && Board.IconShortcut(Key.D3,mods)==48 &&
                    Board.IconShortcut(Key.D4,mods)==32 && Board.IconShortcut(Key.D4,ModifierKeys.Shift)==0 &&
                    Board.IconShortcut(Key.Delete,mods)==0,"Explorer view shortcuts");
                var packed=ShellMenus.ScreenPoint(new Native.Point{X=-1782,Y=-31}).ToInt32();
                Check((short)packed==-1782 && (short)(packed>>16)==-31,"signed desktop screen coordinates");
                Integration.SetStartup(true);Integration.SetVerb(true);
                Check(Integration.Startup && Integration.Verb,"registry toggles");
                using(var k=Registry.CurrentUser.OpenSubKey(Integration.RunPath))
                    Check((string)k.GetValue("QigeDesk")=="\""+Integration.Exe+"\" --startup","startup command");
                using(var k=Registry.CurrentUser.OpenSubKey(Integration.VerbPath+@"\command"))
                    Check((string)k.GetValue("")=="\""+Integration.Exe+"\" --new","new box command");
                Integration.SetStartup(false);Integration.SetVerb(false);
                Check(!Integration.Startup && !Integration.Verb,"registry removal");
                using(var k=Registry.CurrentUser.OpenSubKey(Integration.RunPath))
                    Check((string)k.GetValue("unrelated")=="preserved","unrelated value changed");
            }
            finally {Registry.CurrentUser.DeleteSubKeyTree(Integration.Scratch,false);}
            Console.WriteLine("PASS  isolated startup and desktop verb registration, quoting and removal");
        }

        static Process RunHelper(string args) => Process.Start(new ProcessStartInfo(Integration.Exe,args){
            RedirectStandardOutput=true,UseShellExecute=false,CreateNoWindow=true});
        static int FakeExplorer(string token)
        {
            using(var stop=EventWaitHandle.OpenExisting(token))
            using(var root=new HwndSource(new HwndSourceParameters("Private test desktop"){
                Width=6000, Height=3200, PositionX=-1920,PositionY=-350,WindowStyle=unchecked((int)0x80000000)}))
            using(var list=new HwndSource(new HwndSourceParameters("Private test list"){
                Width=6000,Height=3200,WindowStyle=0x50000000,ParentWindow=root.Handle}))
            {
                Console.WriteLine(list.Handle.ToInt64());Console.Out.Flush();
                var time=Stopwatch.StartNew();
                while(!stop.WaitOne(20) && time.ElapsedMilliseconds<30000)Pump();
            }
            return 0;
        }
        static void SelectFakeList(string str)
        {
            var handle=new IntPtr(long.Parse(str));
            Native.GetWindowThreadProcessId(handle,out var pid);
            using(var proc=Process.GetProcessById((int)pid))
                if(!Layout.Keys.Equals(proc.MainModule.FileName,Integration.Exe))throw new Exception("Testing must never hide a real shell window.");
            Native.MockList=handle;
        }
        static bool Visible(bool on) => SpinWait.SpinUntil(()=>Native.VisibleStyle(Native.MockList)==on,4000);
        static void HostTest(Manager owner)
        {
            string token=@"Local\QigeMock_"+Guid.NewGuid().ToString("N");
            using(var stop=new EventWaitHandle(false,EventResetMode.ManualReset,token))
            using(var helper=RunHelper("--mock-explorer "+token))
            try
            {
                SelectFakeList(helper.StandardOutput.ReadLine());
                var list=Native.MockList;
                var parent=Native.GetParent(list);
                Check(Visible(true) && !Native.IsWindowVisible(parent),"mock host should be hidden");
                var original=Json(owner.Data.Current);
                using(var host=new DesktopHost(()=>new Board(owner)))
                {
                    var area=owner.Area;
                    host.Sync(area);Pump();
                    Check(host.Attached && Native.GetParent(host.Handle)==parent,"cross-process parent");
                    Check(Visible(false),"layer did not hide mock list");
                    foreach(var p in new[]{(-1920,-350),(0,0),(-1920,0),(0,-1080)})
                    {
                        Native.SetWindowPos(parent,IntPtr.Zero,p.Item1,p.Item2,6000,3200,0x10);
                        host.Sync(area);Pump();
                        Native.GetWindowRect(host.Handle,out var r);
                        Check(r.L==area.X && r.T==area.Y && r.R-r.L==area.Width && r.B-r.T==area.Height,"primary screen offset was lost");
                        Check(original==Json(owner.Data.Current),"reference grid changed");
                    }
                }
                Check(Visible(true),"normal exit did not restore list");
                // Explorer can have a hidden list left behind by a previous desktop manager.
                Native.ShowWindowAsync(list,0);
                Check(Visible(false),"could not reproduce a pre-hidden shell list");
                using(var host=new DesktopHost(()=>new Border()))
                {
                    host.Sync(owner.Area);Pump();
                    Check(host.Attached && !Native.VisibleStyle(list),"inherited list must stay hidden during takeover");
                }
                Check(Visible(true),"normal exit did not restore the inherited hidden list");
                using(var crashed=RunHelper("--abandon "+list.ToInt64()))
                    Check(crashed.WaitForExit(8000) && crashed.ExitCode==0,"unable to simulate abandoned desktop");
                Check(Visible(true),"guard failed to recover after host disappeared");
                Native.ShowWindowAsync(list,0);
                Check(Visible(false),"could not prepare inherited hidden list for crash test");
                using(var crashed=RunHelper("--abandon "+list.ToInt64()))
                    Check(crashed.WaitForExit(8000) && crashed.ExitCode==0,"unable to simulate an abandoned inherited list");
                Check(Visible(true),"guard failed on an inherited hidden shell list");
                Native.MockHideIcons=true;
                Native.ShowWindowAsync(list,0);
                Check(Visible(false),"could not prepare hidden-by-choice list");
                using(var host=new DesktopHost(()=>new Border()))host.Sync(owner.Area);
                Thread.Sleep(100);
                Check(!Native.VisibleStyle(list),"exit overrode the user's hide-icons setting");
                using(var host=new DesktopHost(()=>new Border()))
                {
                    host.Sync(owner.Area);
                    Native.MockHideIcons=false;
                }
                Check(Visible(true),"exit ignored the updated show-icons setting");
                Console.WriteLine("PASS  private cross-process shell, offsets, inherited hidden list, user preference, normal and crash recovery");
            }
            finally
            {
                Native.MockHideIcons=false;Native.MockList=IntPtr.Zero;
                stop.Set();helper.WaitForExit(4000);
            }
        }
        static int count;
        static void Check(bool test,string message){if(!test)throw new Exception(message);count++;}
        static string Json(object o)=>new JavaScriptSerializer().Serialize(o);
        static Entry Fake(string name,Kind k=Kind.App)=>new Entry {Key=name,Path=name,Label=name,Kind=k};
        static List<Entry> Examples()=>new List<Entry>{
            Fake("01.lnk"),Fake("02.lnk"),Fake("03.lnk"),Fake("04.lnk"),
            Fake("a.txt",Kind.Document),Fake("b.txt",Kind.Document),Fake("c.txt",Kind.Document),Fake("资料",Kind.Folder)};
        static void RoundTrip(string dir)
        {
            var entries=Examples();var original=Layout.Create(1706,1018);
            original.Organize(entries,false);
            Check(original.Boxes.Count==2,"two groups");
            var docs=original.Group(original.Find("b.txt").BoxId);
            docs.Locked=true;docs.List=true;docs.Tint=3;docs.Opacity=70;docs.Size=46;
            var data=new State{Current=original};data.SaveAs("工作日");
            string snapshot=Json(data.History[0].Layout);
            var store=new Storage(dir);store.Write(data);
            var legacy=new JavaScriptSerializer().Deserialize<State>(Json(new { Current=original }));
            legacy.Validate();
            Check(!legacy.HardwareAcceleration,"upgrading an old profile should default to low memory rendering");
            Check(!legacy.HideShortcutArrows,"old profiles must keep their shortcut arrows");
            var system=new IconSpacing{Horizontal=115,Vertical=147};
            Check(legacy.Spacing.Resolve(system)==new Size(115,147),"legacy layout must follow Explorer");
            legacy.Spacing=null;legacy.Validate();
            legacy.Spacing.Horizontal=-4;legacy.Spacing.Vertical=5000;legacy.Validate();
            Check(legacy.Spacing.Resolve(system)==new Size(115,147),"invalid spacing fallback");
            data.Spacing.Horizontal=132;
            data.HardwareAcceleration=true;
            data.HideShortcutArrows=true;
            Check(legacy.Monitor.Enabled && legacy.Monitor.Position==BarSide.Tray &&
                legacy.Monitor.Cells.SequenceEqual(new[]{Metric.Upload,Metric.Memory,Metric.Download,Metric.Cpu}),"legacy taskbar defaults");
            data.Monitor.Select(0,Metric.Cpu);
            data.Monitor.Select(1,Metric.Empty);
            data.Monitor.Position=BarSide.Center;
            data.Monitor.Enabled=false;
            original.Dissolve(docs);
            var previous=File.ReadAllText(store.FileName);
            using(var reader=File.Open(store.FileName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite))
            {
                var release=new Thread(()=>{Thread.Sleep(70);reader.Dispose();});
                release.Start();
                try {store.Write(data);} finally {release.Join();}
            }
            Check(File.ReadAllText(store.FileName+".bak")==previous,"concurrent reader broke atomic layout backup");
            data=store.Load();Check(snapshot==Json(data.History[0].Layout),"saved layout unexpectedly mutated");
            Check(data.HardwareAcceleration,"rendering preference not persisted");
            Check(data.HideShortcutArrows,"shortcut arrow preference not persisted");
            Check(data.Spacing.Resolve(system)==new Size(132,147),"independent spacing not persisted");
            Check(!data.Monitor.Enabled && data.Monitor.Position==BarSide.Center &&
                data.Monitor.Cells.SequenceEqual(new[]{Metric.Cpu,Metric.Empty,Metric.Download,Metric.Upload}),"taskbar settings roundtrip");
            entries.RemoveAll(e=>e.Key=="02.lnk" || e.Key=="b.txt");
            entries.Add(Fake("的新软件.lnk"));entries.Add(Fake("新的照片.jpg",Kind.Media));
            int extras=data.Restore(data.History[0],entries);
            Check(data.Spacing.Horizontal==132 && data.Spacing.Vertical==0,"layout restore replaced spacing");
            Check(!data.Monitor.Enabled && data.Monitor.Cells[1]==Metric.Empty,"restoring icons changed taskbar settings");
            var m=data.Current;
            m.Validate();
            Check(m.Find("02.lnk").Index==1 && m.Find("03.lnk").Index==2,"uninstalled shortcut must keep gap");
            Check(m.Find("b.txt").Index==1 && m.Find("c.txt").Index==2,"deleted document must keep gap");
            Check(extras==2 && m.Find("的新软件.lnk").Index==4 && m.Find("新的照片.jpg").Index==5,"new items go to left column only");
            Check(m.Find("新的照片.jpg").BoxId=="","restore must not auto-categorize extras");
            Check(m.Group(docs.Id).Tint==3 && m.Group(docs.Id).Locked && m.Group(docs.Id).List && m.Group(docs.Id).Size==46,"appearance roundtrip");
            Check(snapshot==Json(data.History[0].Layout),"reconcile edited snapshot");
            entries.Add(Fake("02.LNK"));entries.Add(Fake("b.txt",Kind.Document));
            Check(m.Reconcile(entries)==0 && m.Find("02.LNK").Index==1,"returning shortcut should reclaim original slot");
            Check(!m.Reshape(m.Group(docs.Id),1,1,3,3),"locked group changed");
            m.Organize(entries,true);Check(m.Find("a.txt").BoxId==docs.Id && m.Find("b.txt").Index==1,"locked groups were modified");
            var manual=m.Add("个人");m.Move(new[]{"01.lnk","03.lnk"},manual.Id);
            m.Organize(entries,false);Check(m.Find("01.lnk").BoxId==manual.Id,"manual membership");
            m.Move(new[]{"01.lnk"},manual.Id,1);Check(m.Find("03.lnk").Index==0,"swap");
            int desktopSlot=m.Find("04.lnk").Index;
            m.Move(new[]{"01.lnk"},"",desktopSlot);
            Check(m.Find("04.lnk").BoxId=="" && m.Find("04.lnk").Index==desktopSlot && m.Find("01.lnk").BoxId=="","cross-group drop must not eject target into source box");
            m.Move(new[]{"01.lnk"},manual.Id);
            m.Dissolve(manual);Check(m.Find("01.lnk").BoxId=="","dissolve");m.Validate();
            File.WriteAllText(store.FileName,"{NOT JSON!");
            var recovered=store.Load();Check(store.Recovered && recovered.History.Count==1,"recovery");store.Write(recovered);
            Check(File.Exists(store.FileName+".damaged"),"corruption preserved");store.Load().Validate();
            try{var dup=m.Copy();dup.Slots.Add(dup.Slots.First().Copy());dup.Validate();throw new Exception("duplicate accepted");}
            catch(InvalidDataException){count++;}
            Console.WriteLine("PASS  persistence, restore gaps, new items, lock, manual groups, backup recovery");
        }
        static Layout SpacingLayout()
        {
            var m=new Layout{Columns=20,Rows=10,CellWidth=94.0*10*2560/20/1528};
            m.Boxes.Add(new Box{X=11,Y=0,W=5,H=8.27,Locked=true});
            m.Boxes.Add(new Box{X=16,Y=0,W=4,H=7.74,Locked=true});
            m.Boxes.Add(new Box{X=16,Y=7.74,W=4,H=2.26,Locked=true,Collapsed=true,List=true});
            m.Place(Enumerable.Range(0,50).Select(i=>"loose"+i),"");
            m.Place(Enumerable.Range(0,37).Select(i=>"tool"+i),m.Boxes[0].Id);
            m.Place(Enumerable.Range(0,18).Select(i=>"file"+i),m.Boxes[1].Id);
            m.Place(Enumerable.Range(0,4).Select(i=>"hidden"+i),m.Boxes[2].Id);
            m.Validate();return m;
        }
        static void SpacingTests()
        {
            var m=SpacingLayout();
            string original=Json(m);
            var area=new MonitorArea{Width=2560,Height=1528,Dpi=144};
            var standard=new IconGrid(m,area,new Size(115,147));
            Check(standard.PageCount==1,"unexpected page at default pitch");
            foreach(var item in m.Slots.Where(s=>s.BoxId==""))
            {
                Check(standard.Locate(item.Index,0,out var rect) &&
                      Math.Abs(rect.X*standard.Scale-115*m.Column(item.Index))<.001 &&
                      Math.Abs(rect.Y*standard.Scale-147*m.Row(item.Index))<.001,"default spacing must keep all five columns");
            }
            Check(new IconGrid(m,area,new Size(320,350)).PageCount>1,"large pitch needs paging");
            var paged=new IconGrid(m,area,new Size(230,250));
            Check(paged.PageCount>1 && !paged.Hit(new Point(20,930),0,out _).HasValue,"pager covering last row");
            foreach(var size in new[]{new Size(115,147),new Size(115,150),new Size(130,128),
                                      new Size(48,64),new Size(320,350),new Size(640,640)})
            {
                var grid=new IconGrid(m,area,size);
                var seen=new HashSet<int>();
                foreach(var item in m.Slots.Where(s=>s.BoxId==""))
                    for(int p=0;p<grid.PageCount;p++)
                    {
                        if(!grid.Locate(item.Index,p,out var r))continue;
                        Check(seen.Add(item.Index) && grid.Hit(new Point(r.X+r.Width/2,r.Y+r.Height/2),p,out var hit)==item.Index &&
                            hit==r,"drop targets must match visible positions across pages");
                        Check(!m.Boxes.Any(b=>r.Left<b.Right*m.CellWidth-1e-6 && r.Right>b.X*m.CellWidth+1e-6 &&
                            r.Top<b.Bottom*94-1e-6 && r.Bottom>b.Y*94+1e-6),"desktop tile overlaps a fence");
                    }
                Check(seen.Count==50 && original==Json(m),"spacing reflow lost an item or changed a slot");
            }
            var tiny=new IconGrid(m,new MonitorArea{Width=600,Height=420,Dpi=96},new Size(640,640));
            Check(tiny.Locate(0,0,out var slot) && tiny.Hit(new Point(1,1),0,out _)==0,"no free space fallback");
            Console.WriteLine("PASS  system pitch, stable slots, custom spacing, collision-free pages and drop coordinates");
        }
        static void LayoutTests()
        {
            Check(Entry.Classify(@"D:\folder.ppt",true)==Kind.Folder && Entry.Classify("工作.XLSX",false)==Kind.Document &&
                Entry.Classify("文件.7z",false)==Kind.Archive && Entry.Classify("视频.MOV",false)==Kind.Media,"file types");
            var m=Layout.Create(800,600);var box=m.Add("x",4,3);var other=m.Add("y",3,2);
            Check(!m.Reshape(other,box.X,box.Y,3,2),"overlap accepted");
            Check(m.Reshape(other,0,0,2,2),"manual move must reach the left edge");
            Check(m.Reshape(other,2,0,2,2),"return to right of loose columns");
            Check(!m.Reshape(other,m.Columns-2,m.Rows-1,2,2),"off screen");
            var batch=Enumerable.Range(0,303).Select(i=>Fake("app"+i.ToString("D4")+".lnk")).ToList();
            m.Reconcile(batch);
            Check(m.PageCount>1 && m.Slots.All(s=>m.Clear(s.Index)),"overflow");
            Check(m.Find("app0000.lnk").Index==0 && m.Find("app0006.lnk").Index==m.Rows,"column first");
            string before=Json(m);m.Reconcile(batch.AsEnumerable().Reverse());
            Check(before==Json(m),"scan order changed existing grid");
            var random=new Random(645);
            foreach(var wh in new[]{(540,400),(1024,768),(1706,1018),(2560,1440),(1080,1920)})
            {
                var model=Layout.Create(wh.Item1,wh.Item2);
                var items=Enumerable.Range(0,151).Select(i=>Fake("f"+i,(Kind)(i%7))).ToList();
                model.Organize(items,false);
                for(int i=0;i<110;i++)
                {
                    int pick=random.Next(7);
                    var active=model.Boxes.OrderBy(b=>random.Next()).FirstOrDefault();
                    var key=items[random.Next(items.Count)].Key;
                    if(pick==0)model.Add("test",random.Next(2,6),random.Next(2,5));
                    if(pick==1 && active!=null)model.Dissolve(active);
                    if(pick==2 && active!=null)model.Reshape(active,random.Next(model.Columns),random.Next(model.Rows),3,2);
                    if(pick==3)model.Move(new[]{key},active?.Id??"",random.Next(25));
                    if(pick==4)model.Organize(items,i%2==1);
                    if(pick==5)model.Move(new[]{key},"",random.Next(model.Capacity));
                    if(pick==6 && active!=null)active.Locked=!active.Locked;
                    model.Validate();
                    Check(model.Slots.Count==items.Count,"item lost");
                }
            }
            Console.WriteLine("PASS  550 mixed operations across five grid sizes, page overflow, boundaries and collisions");
        }

        static void Pump()
        {
            var frame=new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>frame.Continue=false));
            Dispatcher.PushFrame(frame);
        }
        static void Render(FrameworkElement root,string filename,double scale=1)
        {
            root.UpdateLayout();Pump();
            var bitmap=new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth*scale),(int)Math.Ceiling(root.ActualHeight*scale),96*scale,96*scale,PixelFormats.Pbgra32);
            bitmap.Render(root);
            var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bitmap));
            using(var stream=File.Create(Path.Combine("build",filename)))enc.Save(stream);
        }
        static IEnumerable<T> Walk<T>(DependencyObject root) where T:DependencyObject
        {
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){
                var next=VisualTreeHelper.GetChild(root,i);if(next is T t)yield return t;
                foreach(var v in Walk<T>(next))yield return v;
            }
        }
        static void RenderBox(Board board,Board.BoxFrame frame,string file)
        {
            board.UpdateLayout();Pump();
            var stage=(Grid)board.Parent;
            var area=frame.TransformToAncestor(stage).TransformBounds(new Rect(frame.RenderSize));
            area.Inflate(6,6);
            var sample=new Border{Background=new VisualBrush(stage){ViewboxUnits=BrushMappingMode.Absolute,
                Viewbox=area,Stretch=Stretch.Fill}};
            sample.Measure(area.Size);sample.Arrange(new Rect(area.Size));
            Render(sample,file,2.2);
        }
        static void DragTest(Manager manager,string dir)
        {
            bool Near(double a,double b)=>Math.Abs(a-b)<1e-6;
            var board=manager.Panel.Preview;
            var model=manager.Data.Current;
            var original=Json(model);
            var frame=Walk<Board.BoxFrame>(board).First();
            var box=frame.Original;
            var handles=Walk<Border>(frame).Where(e=>e.Tag is Edge).ToList();
            Check(handles.Count==8,"expected eight resize targets");
            foreach(var handle in handles)
            {
                var point=handle.TranslatePoint(new Point(handle.ActualWidth/2,handle.ActualHeight/2),frame);
                Check(frame.InputHitTest(point)==handle,"resize border not reachable "+handle.Tag);
            }
            var origin=Canvas.GetLeft(frame);
            var originalBackground=frame.Background;
            var moved=frame.Preview(Edge.Move,new Vector(-7.75,0),true);Pump();
            Check(Near((moved.X-box.X)*model.CellWidth,-7.75) && Near(Canvas.GetLeft(frame)+frame.RenderTransform.Value.OffsetX,moved.X*model.CellWidth+BoxDrag.Gap/2),"move rounded to cells");
            Check(Canvas.GetLeft(frame)==origin && frame.Child.CacheMode is BitmapCache && frame.Background==originalBackground,"drag relayout or changed fill");
            Check(Json(model)==original,"drag wrote temporary state");
            frame.Cancel();
            Check(Near(Canvas.GetLeft(frame),box.X*model.CellWidth+BoxDrag.Gap/2) && frame.RenderTransform.Value.IsIdentity && frame.Child.CacheMode==null,"cancel did not restore position");
            var p=new Point(box.X*model.CellWidth+40,box.Y*94+40);
            var drag=new Board.ItemDrag(board,Ui.Logo,36,new Vector(-8,-9));
            Check(drag.Icon.SnapsToDevicePixels && RenderOptions.GetBitmapScalingMode(drag.Icon)==BitmapScalingMode.HighQuality,
                  "drag preview must keep desktop icon quality");
            drag.Move(p);Pump();
            Check(drag.Outline.Background==null && drag.Outline.BorderBrush!=null && !drag.Outline.IsHitTestVisible &&
                Near(drag.Outline.Width,frame.Width) && Near(drag.Outline.Height,frame.Height),"drop hint must only outline the target");
            Check(Near(drag.Outline.RenderTransform.Value.OffsetX,origin) && frame.Background==originalBackground,"drop target offset or fill");
            var location=drag.Outline.RenderTransform.Value;
            for(int i=0;i<500;i++)drag.Move(new Point(p.X+i*.1,p.Y+i*.05));
            Check(location==drag.Outline.RenderTransform.Value && frame.IsArrangeValid && drag.Outline.IsArrangeValid &&
                Near(drag.Icon.RenderTransform.Value.OffsetX,p.X+49.9-8),"drag inside a box must move just the pointer image");
            RenderBox(board,frame,"drop-outline.png");
            drag.Move(new Point(2,2));
            Check(Near(drag.Outline.Width,board.GridSpacing.X-6) && Near(drag.Outline.Height,board.GridSpacing.Y-6) &&
                drag.Outline.Background==null && drag.Outline.Visibility==Visibility.Visible,"loose desktop outline");
            drag.Move(new Point(-10,2));
            Check(drag.Outline.Visibility==Visibility.Collapsed,"out of bounds drag should hide outline");
            drag.Move(new Point(2,2));
            Check(drag.Outline.Visibility==Visibility.Visible,"returning in bounds should restore outline");
            drag.Remove();Pump();
            Check(drag.Outline.Parent==null && drag.Icon.Parent==null && original==Json(model),"drag cleanup changed items");
            var firstLoose=model.Slots.First(s=>s.BoxId=="");
            int undoBeforeSelfDrop=manager.CanUndo?1:0;
            Check(board.GridSpacing.Locate(firstLoose.Index,0,out var firstCell),"first item on page");
            board.MoveAt(new[]{firstLoose.Key},new Point(firstCell.X+10,firstCell.Y+10));
            Check((manager.CanUndo?1:0)==undoBeforeSelfDrop && Json(model)==original,"dropping item onto its own slot should be a no-op");
            var moved2=frame.Preview(Edge.Move,new Vector(-15.75,0),true);
            frame.Cancel();frame.Commit(Edge.Move,moved2);Pump();
            Check(Near(model.Boxes.First().X,moved2.X),"fractional release lost");
            var store=new Storage(dir);
            store.Write(new State{Current=model.Copy()});
            Check(Near(store.Load().Current.Boxes.First().X,moved2.X),"fractional round trip");
            manager.Undo();Pump();
            Check(Json(manager.Data.Current)==original,"drag undo");
            frame=Walk<Board.BoxFrame>(board).First();box=frame.Original;
            double width=frame.Width;
            var resized=frame.Preview(Edge.Left,new Vector(-20.75,0),false);Pump();
            Check(Near(frame.Width,width+20.75) && Near(box.Right,resized.Right),"left resize did not follow cursor");
            frame.Cancel();
            var test=Layout.Create(1420,910);
            var center=test.Add("测试",4,3,4,3);
            foreach(var grip in handles)
            {
                var side=(Edge)grip.Tag;
                var after=BoxDrag.Preview(test,center,side,11.5,6.25,false);
                bool Is(Edge e)=>(side&e)!=0;
                Check(Near((after.X-center.X)*test.CellWidth,Is(Edge.Left)?11.5:0) &&
                    Near((after.Right-center.Right)*test.CellWidth,Is(Edge.Right)?11.5:0) &&
                    Near((after.Y-center.Y)*94,Is(Edge.Top)?6.25:0) &&
                    Near((after.Bottom-center.Bottom)*94,Is(Edge.Bottom)?6.25:0),"bad anchor "+side);
            }
            var neighbor=test.Add("相邻",3,3,9,3);
            var stop=BoxDrag.Preview(test,center,Edge.Right,400,0,false);
            Check(Near(stop.Right,neighbor.X),"resizing crossed a neighbor");
            var snap=BoxDrag.Preview(test,center,Edge.Move,test.CellWidth-2,0,true);
            Check(Near(snap.Right,neighbor.X),"snap to adjacent edge");
            Check(Near(BoxDrag.Preview(test,center,Edge.Move,test.CellWidth-2,0,false).Right,neighbor.X-2/test.CellWidth),"bypass snap");
            var collision=BoxDrag.Preview(test,center,Edge.Move,118,0,false);
            Check(test.Fits(BoxDrag.Finish(test,center,collision,Edge.Move)),"overlap on release");
            var tiny=BoxDrag.Preview(test,center,Edge.Bottom|Edge.Right,-10000,-10000,false);
            Check(test.Fits(tiny) && Near(tiny.W*test.CellWidth,BoxDrag.MinWidth),"resize minimum");
            center.Locked=true;
            Check(Json(BoxDrag.Preview(test,center,Edge.Move,11,7,false))==Json(center),"locked box moved");
            Console.WriteLine("PASS  WPF hit targets, live move and resize, 8 anchors, alignment, clamp, cancel, fractional positions and undo");
        }
        static void DialogTest(Manager owner)
        {
            var panel=owner.Panel;
            var original=Json(owner.Data.Current);
            var loose=owner.Data.Current.Slots.Where(s=>s.BoxId=="").Take(2).Select(s=>s.Key).ToArray();
            void Inspect(Action open,Action<Window> verify)
            {
                Exception error=null;bool seen=false;
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{
                    Window dialog=Application.Current.Windows.OfType<Window>().FirstOrDefault(w=>w!=panel && w.IsVisible);
                    try{if(dialog==null)throw new Exception("no dialog");seen=true;verify(dialog);}
                    catch(Exception ex){error=ex;}
                    finally{if(dialog?.IsVisible==true)dialog.Close();}
                }));
                open();if(error!=null)throw error;Check(seen,"missing modal");
            }
            void Submit(Window dialog,string value)
            {
                Walk<TextBox>(dialog).First().Text=value;
                Walk<Button>(dialog).First(b=>b.IsDefault).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            var board=panel.Preview;
            TextBox Editor()
            {
                Pump();
                Check(board.EditingTitle && !Application.Current.Windows.OfType<Window>().Any(w=>w!=panel && w.IsVisible),"expected inline editor without dialog");
                var field=Walk<TextBox>(board).Single();
                Check(field.IsKeyboardFocused && field.SelectedText==field.Text && field.SelectionOpacity<.6 &&
                    System.Windows.Documents.AdornerLayer.GetAdornerLayer(field)!=null,"title focus, selection or caret");
                return field;
            }
            void TypeName(TextBox field,string name,Key key)
            {
                field.Text=name;
                var args=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(field),0,key){RoutedEvent=Keyboard.PreviewKeyDownEvent};
                field.RaiseEvent(args);Pump();
                Check(args.Handled && !board.EditingTitle && !Walk<TextBox>(board).Any(),"editor still open after "+key);
            }
            owner.Create(loose,3,2);
            TypeName(Editor(),"研发工具",Key.Enter);
            owner.Undo();Pump();
            Check(original==Json(owner.Data.Current),"new box and its first name must undo together");
            owner.Create(loose,3,2);
            TypeName(Editor(),"研发工具",Key.Enter);
            var newBox=owner.Data.Current.Boxes.Single(b=>b.Title=="研发工具");
            Check(loose.All(key=>owner.Data.Current.Find(key).BoxId==newBox.Id),"selection to box");
            board.BeginRename(newBox);
            var input=Editor();
            var frame=Walk<Board.BoxFrame>(board).Single(b=>b.Original==newBox);
            var center=input.TranslatePoint(new Point(input.ActualWidth/2,input.ActualHeight/2),frame);
            Check(Math.Abs(center.X-frame.ActualWidth/2)<1.5 && Math.Abs(center.Y-18)<2,"editor must replace title in situ");
            RenderBox(board,frame,"inline-title.png");
            TypeName(input,"取消输入",Key.Escape);
            Check(newBox.Title=="研发工具","cancel changed the name");
            board.BeginRename(newBox);TypeName(Editor(),"  ",Key.Enter);
            Check(newBox.Title=="研发工具","blank changed the name");
            board.BeginRename(newBox);TypeName(Editor(),"  常用  ",Key.Enter);
            Check(newBox.Title=="常用" && Walk<TextBlock>(frame).Any(t=>t.Text=="常用"),"inline rename");
            owner.Change(m=>{newBox.Locked=true;newBox.Collapsed=true;});Pump();
            board.BeginRename(newBox);
            input=Editor();input.Text="锁定的工具";
            input.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice,0,input,board){RoutedEvent=Keyboard.LostKeyboardFocusEvent});
            Pump();
            Check(!board.EditingTitle && newBox.Title=="锁定的工具" && newBox.Locked && newBox.Collapsed,"rename on blur for locked collapsed box");
            owner.Undo();owner.Undo();Pump();
            newBox=owner.Data.Current.Group(newBox.Id);
            Check(newBox.Title=="常用" && !newBox.Locked && !newBox.Collapsed,"name undo");
            panel.Preview.MoveAt(loose,new Point(2,490));
            Check(loose.All(k=>owner.Data.Current.Find(k).BoxId==""),"drag back out");
            Pump();
            panel.Preview.MoveAt(loose,new Point(newBox.X*88+40,newBox.Y*94+67));
            Check(loose.All(k=>owner.Data.Current.Find(k).BoxId==newBox.Id),"drag into box");
            Inspect(owner.SaveAs,w=>Submit(w,"备用桌面"));
            Check(owner.Data.History[0].Name=="备用桌面","new snapshot");
            Inspect(owner.History,w=>Render((FrameworkElement)w.Content,"history.png",1.5));
            Inspect(owner.Settings,w=>{
                Render((FrameworkElement)w.Content,"settings.png",1.5);
                Walk<Button>(w).First(b=>System.Windows.Automation.AutomationProperties.GetName(b)=="图标间距")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var spacing=Walk<SpacingPage>(w).Single();
                var checks=Walk<CheckBox>(spacing).ToArray();
                var numbers=Walk<TextBox>(spacing).ToArray();
                Check(spacing.IsVisible && checks.Length==2 && checks.All(c=>c.IsChecked==true) &&
                      numbers.Length==2 && numbers.All(n=>!n.IsEnabled),"auto spacing page");
                checks[0].IsChecked=false;numbers[0].Text="125";
                Render((FrameworkElement)w.Content,"spacing-settings.png",1.5);
                Check(spacing.Read().Horizontal==125 && spacing.Read().Vertical==0 && owner.Data.Spacing.Horizontal==0,"staged spacing");
                checks[1].IsChecked=false;numbers[1].Text="abc";
                Check(spacing.Read()==null,"invalid vertical input accepted");
                Walk<Button>(spacing).Single(b=>System.Windows.Automation.AutomationProperties.GetName(b)=="恢复默认")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(spacing.Read().Vertical==0 && spacing.Read().Horizontal==0 && checks.All(c=>c.IsChecked==true),"reset spacing");
                Walk<Button>(w).First(b=>System.Windows.Automation.AutomationProperties.GetName(b)=="任务栏监控")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var page=Walk<MonitorPage>(w).Single();
                var slots=Walk<ComboBox>(page).ToArray();
                Check(page.IsVisible && slots.Length==5,"taskbar settings page");
                Render((FrameworkElement)w.Content,"monitor-settings.png",1.5);
                slots[1].SelectedIndex=3;
                Check(page.Draft.Cells[0]==Metric.Cpu && page.Draft.Cells[3]==Metric.Upload,"settings swap");
                Walk<CheckBox>(page).Single().IsChecked=false;
                Check(!page.Draft.Enabled && owner.Data.Monitor.Enabled,"settings should be staged until save");
            });
            // Exercise the real Save/Cancel paths with the test profile and scratch registry.
            var beforeSettings=Json(owner.Data.Current);
            owner.Demo=false;
            try
            {
                void Arrows(Window w,bool hidden,string action)
                {
                    var check=Walk<CheckBox>(w).Single(c=>(c.Content as string)?.Trim()=="隐藏快捷方式小箭头");
                    Check(check.IsEnabled && check.IsVisible && check.IsChecked==hidden && owner.HideShortcutArrows==hidden,
                        "initial shortcut checkbox state");
                    if(!hidden && action=="取消")Render((FrameworkElement)w.Content,"shortcut-settings.png",1.5);
                    check.IsChecked=!hidden;
                    Check(owner.HideShortcutArrows!=hidden && owner.Data.HideShortcutArrows==hidden,
                        "arrow preview must immediately apply without changing the stored preference");
                    owner.Store.Write(owner.Data);
                    Check(owner.Store.Load().HideShortcutArrows==hidden,"a layout write committed the preview");
                    if(action==null){w.Close();return;}
                    Walk<Button>(w).Single(b=>System.Windows.Automation.AutomationProperties.GetName(b)==action)
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                Inspect(owner.Settings,w=>Arrows(w,false,"取消"));
                Check(!owner.HideShortcutArrows && !owner.Store.Load().HideShortcutArrows,"cancel kept the arrow preview");
                Inspect(owner.Settings,w=>Arrows(w,false,"保存"));
                Check(owner.HideShortcutArrows && owner.Store.Load().HideShortcutArrows,"checkbox preference lost");
                Inspect(owner.Settings,w=>Arrows(w,true,null));
                Check(owner.HideShortcutArrows && owner.Store.Load().HideShortcutArrows,"closing changed the saved choice");
                Inspect(owner.Settings,w=>Arrows(w,true,"保存"));
                Check(!owner.HideShortcutArrows && !owner.Store.Load().HideShortcutArrows &&
                    Json(owner.Data.Current)==beforeSettings,"restoring arrows changed the layout");
                void ChangeSpacing(Window w,string action)
                {
                    void Click(string label)=>Walk<Button>(w).First(b=>System.Windows.Automation.AutomationProperties.GetName(b)==label)
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var classic=Walk<CheckBox>(w).Single(c=>(c.Content as string)?.Contains("经典右键菜单")==true);
                    Check(classic.IsChecked==false,"classic desktop menu should be opt-in");
                    classic.IsChecked=true;
                    Click("图标间距");
                    var page=Walk<SpacingPage>(w).Single();
                    Walk<CheckBox>(page).Last().IsChecked=false;
                    Walk<TextBox>(page).Last().Text="162";
                    Click(action);
                }
                Inspect(owner.Settings,w=>ChangeSpacing(w,"取消"));
                Check(owner.Data.Spacing.Vertical==0 && !owner.Data.ClassicDesktopMenu,"cancel applied a setting");
                Inspect(owner.Settings,w=>ChangeSpacing(w,"保存"));
                var saved=owner.Store.Load();
                Check(saved.ClassicDesktopMenu && saved.Spacing.Horizontal==0 && saved.Spacing.Vertical==162 &&
                      Math.Abs(board.GridSpacing.Y*board.GridSpacing.Scale-162)<.01,"save or immediate redraw failed");
                Check(Json(saved.Current)==beforeSettings,"saving spacing edited the layout");
            }
            finally{owner.Demo=true;owner.Data.Spacing=new IconSpacing();owner.ApplySpacing();}
            while(owner.CanUndo)owner.Undo();
            Check(original==Json(owner.Data.Current),"undo interactions");
            Console.WriteLine("PASS  inline creation and rename, focus loss, cancel, undo, multi-item drag in/out, save, history and settings dialogs");
        }

        static void MeterTest()
        {
            var sampler=new Sampler();
            var config=new MonitorSettings();
            config.Select(0,Metric.Cpu);config.Validate();
            Check(config.Cells[3]==Metric.Upload,"metric swap");
            config.Select(0,Metric.Upload);config.Validate();
            var simulated=new MeterReading();
            var prev=new Sampler.Link{Id=13,Tx=1000,Rx=4000,Hardware=true};
            var vpn=new Sampler.Link{Id=21,Tx=2500,Rx=8000,Hardware=false};
            sampler.UpdateNetwork(new List<Sampler.Link>{prev,vpn},Stopwatch.Frequency,ref simulated);
            prev.Tx+=128000;prev.Rx+=48000;vpn.Tx+=128000;vpn.Rx+=48000;
            sampler.UpdateNetwork(new List<Sampler.Link>{prev,vpn},2*Stopwatch.Frequency,ref simulated);
            Check(simulated.Upload==128000 && simulated.Download==48000 && sampler.AdapterCount==1,"hardware network double count");
            sampler.UpdateNetwork(new List<Sampler.Link>{new Sampler.Link{Id=13,Hardware=true}},3*Stopwatch.Frequency,ref simulated);
            Check(simulated.Upload==0 && simulated.Download==0,"reset counters");
            Check(sampler.UpdateCpu(50,80,20)==-1 && sampler.UpdateCpu(90,130,70)==60,"cpu usage");
            Check(MeterReading.Rate(5120)=="5.00 KB/s" && MeterReading.Rate(1048576)=="1.00 MB/s","speed units");
            var bar=new Rect(0,1528,2560,72);
            var occupied=new[]{new Rect(0,1528,880,72),new Rect(1859,1540,199,48),new Rect(2056,1528,504,72)};
            Check(TaskbarMonitor.Locate(bar,occupied,236,BarSide.Tray).Right<1859,"monitor collision");
            Check(TaskbarMonitor.Locate(bar,occupied,236,BarSide.Apps).Left==884,"align by buttons");
            Check(TaskbarMonitor.Locate(bar,occupied,1120,BarSide.Tray).IsEmpty,"must not cover apps");
            double width=MeterFace.DesiredWidth(config);
            Check(width==147,"compact network column");
            var swapped=new MonitorSettings{Cells=new[]{Metric.Cpu,Metric.Upload,Metric.Memory,Metric.Download}};
            Check(MeterFace.DesiredWidth(swapped)==width,"column order changed meter width");
            swapped.Select(1,Metric.Empty);swapped.Select(3,Metric.Empty);
            Check(MeterFace.DesiredWidth(swapped)==69,"usage-only column width changed");
            var face=new MeterFace{Width=width,Height=48};
            var preview=new Border{Background=Ui.B("#20242C"),Padding=new Thickness(4,0,4,0),Child=face};
            var sampleReading=new MeterReading{Cpu=29,Memory=53,Upload=8991,Download=9759};
            Check(face.Update(config,sampleReading,true),"initial meter render");
            Check(!face.Update(config,sampleReading,true),"identical meter reading should skip redraw");
            Check(face.Update(config,sampleReading,false),"theme change should redraw");
            Check(face.Update(config,sampleReading,true),"restore dark theme");
            config.Select(0,Metric.Cpu);
            Check(face.Update(config,sampleReading,true),"in-place cell swap should redraw");
            config.Select(0,Metric.Upload);
            Check(face.Update(config,sampleReading,true),"restore default cells");
            Check(ReferenceEquals(Ui.B("#20242C"),Ui.B("#20242c")) && Ui.B("#20242C").IsFrozen && Ui.Shadow().IsFrozen,"frozen cached UI resources");
            preview.Measure(new Size(width+8,48));preview.Arrange(new Rect(0,0,width+8,48));preview.UpdateLayout();
            Render(preview,"meter.png",3);
            var first=sampler.Read();
            Thread.Sleep(450);
            var current=sampler.Read();
            Console.WriteLine($"READ  memory={current.Memory}% CPU={current.Cpu}% up={MeterReading.Rate(current.Upload)} down={MeterReading.Rate(current.Download)} active adapters={sampler.AdapterCount}");
            Check(current.Memory>=0 && current.Memory<=100 && current.Cpu>=0 && current.Cpu<=100,"actual cpu/memory");
            if(Environment.GetEnvironmentVariable("QIGE_BAR_SMOKE")!="1")return;
            using(var monitor=new TaskbarMonitor())
            {
                monitor.Configure(config);
                var time=Stopwatch.StartNew();int readings=0;
                monitor.Sampled+=sample=>readings++;
                while(time.ElapsedMilliseconds<7500 && (!monitor.Attached || readings<3)){Pump();Thread.Sleep(30);}
                Check(monitor.Attached && readings>=2 && monitor.Failures==0,"live monitor did not mount cleanly");
                Pump();Thread.Sleep(180);Pump();
                Native.GetWindowRect(monitor.Handle,out var bounds);
                Console.WriteLine($"LIVE  taskbar observer parent={Native.GetParent(monitor.Handle)} hwnd={monitor.Handle} pos={bounds.L},{bounds.T} size={bounds.R-bounds.L}x{bounds.B-bounds.T}");
                using(var bmp=new System.Drawing.Bitmap(bounds.R-bounds.L,bounds.B-bounds.T))
                using(var g=System.Drawing.Graphics.FromImage(bmp))
                {
                    g.CopyFromScreen(bounds.L,bounds.T,0,0,bmp.Size);
                    bmp.Save(@"build\bar-live.png",System.Drawing.Imaging.ImageFormat.Png);
                }
                config.Enabled=false;monitor.Configure(config);Pump();
                Check(!monitor.Attached,"toggle should unmount");
            }
        }
        static void SpacingViewTest(string dir,MonitorArea area)
        {
            var layout=SpacingLayout();
            var items=layout.Slots.Where(s=>s.Key!="tool7").Select(s=>new Entry{
                Key=s.Key,Label=s.Key,Kind=Kind.App,Path=Integration.Exe}).ToArray();
            using(var manager=new Manager(new Storage(dir),area,items))
            {
                manager.Data.Current=layout;
                manager.SystemSpacing=new IconSpacing{Horizontal=115,Vertical=147};
                string original=Json(layout);
                var board=new Board(manager);
                var canvas=(Canvas)Walk<Viewbox>(board).First().Child;
                void Arrange()
                {
                    var size=new Size(area.Width,area.Height);
                    board.Measure(size);board.Arrange(new Rect(size));board.UpdateLayout();
                }
                Point Center(string key)
                {
                    var tile=Walk<Border>(board).Single(t=>(t.ToolTip as string)==key+"\n"+Integration.Exe);
                    var icon=Walk<Image>(tile).Single();
                    return icon.TranslatePoint(new Point(icon.ActualWidth/2,icon.ActualHeight/2),board);
                }
                bool Near(double n,double expected)=>Math.Abs(n-expected)<.1;
                Arrange();
                Check(Walk<Image>(board).Count()==104,"missing or collapsed slots should stay empty");
                Check(Near(Center("loose10").X-Center("loose0").X,115) && Near(Center("loose1").Y-Center("loose0").Y,147),
                      "rendered desktop pitch");
                Check(Near(Center("tool1").X-Center("tool0").X,115) && Near(Center("tool5").Y-Center("tool0").Y,147) &&
                      Near(Center("tool8").X-Center("tool6").X,230),"five-column pitch and missing shortcut");
                Check(Near(Center("file1").X-Center("file0").X,115) && Near(Center("file4").Y-Center("file0").Y,147),
                      "four-column pitch");
                var frames=Walk<Board.BoxFrame>(board).Select(f=>f.TranslatePoint(new Point(),board)).ToArray();
                manager.Data.Spacing=new IconSpacing{Horizontal=140,Vertical=135};
                board.Draw();Arrange();
                Check(Near(Center("tool1").X-Center("tool0").X,140) && Near(Center("tool4").Y-Center("tool0").Y,135),
                      "custom pitch and wrapping");
                Check(frames.SequenceEqual(Walk<Board.BoxFrame>(board).Select(f=>f.TranslatePoint(new Point(),board))) &&
                      original==Json(layout),"settings moved a locked box or mutated the layout");
                board.MoveAt(new[]{"tool5"},board.TranslatePoint(Center("tool5"),canvas));
                Check(!manager.CanUndo && original==Json(layout),"box drop hit the wrong tile");
                board.MoveAt(new[]{"tool0"},board.TranslatePoint(Center("tool5"),canvas));
                Check(layout.Find("tool0").Index==5 && layout.Find("tool5").Index==0,"custom pitch swap");
                manager.Undo();Check(original==Json(manager.Data.Current),"custom spacing undo");
                manager.Data.Spacing=new IconSpacing{Horizontal=230,Vertical=250};
                board.Draw();Arrange();
                Check(board.GridSpacing.PageCount>1 && frames.SequenceEqual(Walk<Board.BoxFrame>(board)
                    .Select(f=>f.TranslatePoint(new Point(),board))),"paging moved a locked box");
            }
            Console.WriteLine("PASS  rendered desktop, 5 and 4 column fences, retained gap, custom reflow, drop and undo");
        }
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool PostMessage(IntPtr handle,int id,IntPtr key,IntPtr flags);
        static void DesktopFilesTest(string dir)
        {
            var area=new MonitorArea{Width=1440,Height=900,Dpi=96};
            var scratch=Path.Combine(dir,"files");
            Directory.CreateDirectory(scratch);
            Entry Item(string name,Kind kind=Kind.Document)
            {
                string path=Path.Combine(scratch,name);
                if(kind==Kind.Folder)Directory.CreateDirectory(path);
                else File.WriteAllText(path,"栖格测试 "+name);
                return new Entry{Key="user:"+name,Path=path,Label=name,Kind=kind};
            }
            var a=Item("移动 a.txt");var b=Item("移动 b.txt");var copy=Item("复制.txt");var edit=Item("旧名.txt");
            var folder=Item("收集",Kind.Folder);var group=Item("文件夹",Kind.Folder);
            var bin=new Entry{Key="shell:{645FF040-5081-101B-9F08-00AA002F954E}",Label="回收站",
                Path="shell:::{645FF040-5081-101B-9F08-00AA002F954E}",Kind=Kind.System};
            var entries=new[]{a,b,copy,edit,folder,group,bin};
            string In(Entry target,Entry file)=>Path.Combine(target.Path,file.Label);
            var h=new HwndSourceParameters("Qige isolated file tests"){Width=1500,Height=950,PositionX=-20000,PositionY=-20000,
                    WindowStyle=unchecked((int)0x80000000)};
            try
            {
                Check(!WindowsFiles.CanTransfer(new[]{folder.Path},folder.Path) &&
                    !WindowsFiles.CanTransfer(new[]{folder.Path},Path.Combine(folder.Path,"sub")) &&
                    WindowsFiles.CanTransfer(new[]{folder.Path},folder.Path+"2"),"self/descendant transfer");
                Check(WindowsFiles.NewName(new Entry{Path=Path.Combine(scratch,"程序.lnk"),Kind=Kind.App},"新名称")=="新名称.lnk",
                    "renaming shortcut must retain its extension");
                try{WindowsFiles.NewName(edit,"..\\other");throw new Exception("invalid filename");}catch(ArgumentException){count++;}
                try{WindowsFiles.NewName(edit,copy.Label);throw new Exception("overwrite");}catch(IOException){count++;}
                using(var parent=new HwndSource(h))
                using(var manager=new Manager(new Storage(dir),area,entries))
                {
                    manager.SystemSpacing=new IconSpacing{Horizontal=90,Vertical=110};
                    var model=manager.Data.Current=Layout.Create(1440,900);
                    var box=model.Add("分组",5,4,8,1);
                    box.Locked=true;
                    model.Place(new[]{a.Key,b.Key,folder.Key,edit.Key,bin.Key},"");
                    model.Place(new[]{group.Key,copy.Key},box.Id);
                    model.Validate();
                    var baseline=Json(model);
                    var board=new Board(manager,true);
                    Check(!board.FileKey(Key.Delete,ModifierKeys.None,false),"demo intercepted a real command");
                    manager.Demo=false;
                    using(var child=DesktopHost.CreateChild(parent.Handle,0,0,1440,900,board))
                    {
                        Pump();
                        var canvas=(Canvas)Walk<Viewbox>(board).First().Child;
                        Point Center(Entry entry)
                        {
                            var tile=Walk<Border>(board).Single(t=>t.Tag==entry);
                            return tile.TranslatePoint(new Point(tile.ActualWidth/2,tile.ActualHeight/2),canvas);
                        }
                        Check(board.FileTarget(Center(group))==group && board.FileTarget(Center(folder))==folder &&
                            board.FileTarget(Center(a))==null && board.FileTarget(Center(bin))==bin,"real folder and bin hit test");
                        Check(ShellMenus.DesktopList(child.Handle,new Native.Point())==IntPtr.Zero,"a preview must never forward a click to Explorer");
                        Check(ShellMenus.Populate(child,new[]{edit.Path},false,rename:()=>{},inspect:(menu,verb)=>{
                            var verbsByPosition=Enumerable.Range(0,NativeMenu.GetMenuItemCount(menu))
                                .Select(i=>verb(ShellMenus.GetMenuItemID(menu,i))).ToArray();
                            Check(verbsByPosition.Contains("rename",StringComparer.OrdinalIgnoreCase),"missing Windows rename verb");
                        })>0,"file menu unavailable");
                        Check(ShellMenus.Populate(child,new[]{a.Path,b.Path},false,extendedVerbs:true)>0,"multiple selection extended menu");
                        Check(ShellMenus.Populate(child,new[]{bin.Path},false)>0,"recycle bin menu unavailable");
                        Check(Json(model)==baseline && File.Exists(edit.Path),"building shell menus changed files or positions");
                        Check(board.BackgroundCommands(new Point()).Where(i=>i!=null).Select(i=>i.NativeId)
                            .SequenceEqual(Enumerable.Range(0,6)),"missing or ambiguous More options command");
                        var first=Center(a);
                        double SizeOf(Entry entry)=>Walk<Image>(Walk<Border>(board).Single(t=>t.Tag==entry)).First().Width;
                        void View(int size=48,bool align=true,bool auto=false,bool hidden=false,string[] order=null)
                        {
                            manager.ApplyExplorerView(new ExplorerLayout.ViewState{Size=size,Align=align,Auto=auto,Hidden=hidden},order);
                            board.Draw();Pump();
                        }
                        var normal=SizeOf(a);var normalGroup=SizeOf(copy);
                        View(32);
                        Check(SizeOf(a)<normal && SizeOf(copy)<normalGroup,"small icon setting ignored");
                        View(96);
                        Check(SizeOf(a)>normal && SizeOf(copy)>normalGroup,"large icon setting ignored");
                        View(hidden:true);
                        Check(!Walk<Border>(board).Any(t=>t.Tag is Entry) && !Walk<Board.BoxFrame>(board).Any(),
                            "hidden desktop leaked groups or icons");
                        View();
                        Check(SizeOf(a)==normal && Center(a)==first && Json(model)==baseline,"show and resize must keep all positions");
                        var temp=manager.Data.Current=model.Copy();
                        View(align:false);
                        var point=first+new Vector(12,16);
                        board.MoveAt(new[]{a.Key},point);board.Draw();Pump();
                        Check((Center(a)-point).Length<1 && temp.Find(a.Key).OffsetX>0 && temp.Copy().Find(a.Key).OffsetY>0,
                            "unsnapped movement did not follow the pointer");
                        View();
                        Check(Center(a)==first,"grid alignment failed to snap");
                        temp.Place(new[]{a.Key},"",7);temp.Place(new[]{"uninstalled"},"",0);
                        manager.ApplyExplorerView(new ExplorerLayout.ViewState{Auto=true},allowArrange:false);
                        Check(temp.Find(a.Key).Index==7,"restoring a desktop host must not trigger auto arrange");
                        View();
                        View(auto:true);
                        Check(temp.Find("uninstalled").Index==0 && temp.Find(a.Key).Index==5 && temp.Find(b.Key).Index==1 &&
                            temp.Find(copy.Key).BoxId==box.Id && temp.Find(copy.Key).Index==1 && Json(temp.Boxes)==Json(model.Boxes),
                            "auto arrange must preserve groups and missing shortcuts");
                        View(auto:true,order:new[]{a.Path,b.Path});
                        Check(temp.Find(a.Key).Index==1 && temp.Find(b.Key).Index==2 && temp.Find("uninstalled").Index==0,
                            "Explorer sort order lost");
                        manager.Undo();
                        Check(manager.Data.Current.Find(a.Key).Index==5,"arrange must be undoable");
                        manager.Data.Current=model;View();
                        Console.WriteLine("PASS  native view sizes, visibility, snap, auto-arrange, sort, missing slots and undo");
                        var drag=new Board.ItemDrag(board,Ui.Logo,32,new Vector(-10,-10));
                        drag.Move(Center(group));Pump();
                        Check(drag.Outline.Width<120 && Walk<TextBlock>(board).Any(t=>t.Text=="移动到 "+group.Label),
                            "folder feedback must highlight a single target");
                        drag.Remove();
                        var verbs=new List<(string verb,string[] paths,bool shift)>();
                        board.RunVerb=(hwnd,paths,verb,shift)=>verbs.Add((verb,paths,shift));
                        board.SelectItems(new[]{bin.Key});board.FileKey(Key.Delete,ModifierKeys.None,false);
                        Check(verbs.Count==0,"system icon sent to recycle");
                        board.SelectItems(new[]{a.Key,b.Key,bin.Key});
                        board.Focus();Pump();
                        Check(PostMessage(child.Handle,0x100,(IntPtr)0x2e,(IntPtr)0x01530001),"post Delete to isolated board");
                        PostMessage(child.Handle,0x101,(IntPtr)0x2e,new IntPtr(unchecked((int)0xc1530001)));
                        Pump();
                        Check(verbs.Count==1 && verbs[0].verb=="delete" && !verbs[0].shift &&
                              verbs[0].paths.SequenceEqual(new[]{a.Path,b.Path}),"Delete must directly invoke Explorer on selected files");
                        board.FileKey(Key.Delete,ModifierKeys.None,true);
                        Check(verbs.Count==1,"holding Delete must not submit the selection twice");
                        board.FileKey(Key.Delete,ModifierKeys.Shift,false);
                        Check(verbs.Count==2 && verbs[1].verb=="delete" && verbs[1].shift,"Shift+Delete was not passed to Explorer");
                        Check(Board.DropKeys(ModifierKeys.Control|ModifierKeys.Shift)==
                              (DragDropKeyStates.ControlKey|DragDropKeyStates.ShiftKey),"drag shortcuts lost their modifier keys");
                        board.MoveAt(new[]{a.Key},Center(bin));
                        Check(verbs.Count==3 && verbs[2].verb=="delete" && !verbs[2].shift &&
                              verbs[2].paths.SequenceEqual(new[]{a.Path}),"bin must use native delete");
                        board.SelectItems(new[]{copy.Key});
                        board.FileKey(Key.Delete,ModifierKeys.None,false);
                        board.FileKey(Key.C,ModifierKeys.Control,false);
                        board.FileKey(Key.X,ModifierKeys.Control,false);
                        board.SelectItems(new[]{folder.Key});
                        board.FileKey(Key.V,ModifierKeys.Control,false);
                        Check(verbs.Skip(3).Select(v=>v.verb).SequenceEqual(new[]{"delete","copy","cut","paste"}) &&
                              verbs[3].paths.Single()==copy.Path && verbs[6].paths.Single()==folder.Path,
                              "native commands in a locked group and paste into folder");
                        Check(File.Exists(a.Path) && File.Exists(b.Path) && Json(model)==baseline,"dispatch changed positions");
                        board.RunVerb=ShellMenus.InvokeVerb;
                        board.MoveAt(new[]{folder.Key},Center(folder));
                        Check(Json(model)==baseline && Directory.Exists(folder.Path),"folder dropped on itself");
                        board.SelectItems(new[]{edit.Key});
                        board.FileKey(Key.F2,ModifierKeys.None,false);Pump();
                        var field=Walk<TextBox>(board).Single();
                        Check(board.EditingTitle && field.SelectedText=="旧名" &&
                              !board.FileKey(Key.Delete,ModifierKeys.None,false),"F2 edit text or delete while typing");
                        field.Text="放弃.txt";board.EndTitleEdit(false);
                        Check(File.Exists(edit.Path) && Json(model)==baseline,"rename cancellation");
                        if(Environment.GetEnvironmentVariable("QIGE_FILE_SMOKE")=="1")
                        {
                            var incoming=Item("外部文件.txt");
                            var files=new System.Collections.Specialized.StringCollection{incoming.Path};
                            var data=new DataObject();data.SetFileDropList(files);
                            var pt=Center(group);
                            Check(board.FileTarget(pt)==group,"test drop outside scratch folder");
                            const DragDropEffects allowed=DragDropEffects.Copy|DragDropEffects.Move;
                            Check(board.ShellDrag(data,pt,DragDropKeyStates.ControlKey|DragDropKeyStates.LeftMouseButton,allowed,false)==DragDropEffects.Copy,
                                "folder did not accept an external copy");
                            board.ShellDrag(data,pt,DragDropKeyStates.ControlKey,allowed,true);
                            for(int i=0;i<40 && !File.Exists(In(group,incoming));i++){Thread.Sleep(50);Pump();}
                            Check(File.Exists(incoming.Path) && File.Exists(In(group,incoming)),"external file did not arrive");
                            board.MoveAt(new[]{a.Key,b.Key},Center(group),ModifierKeys.None);Pump();
                            for(int i=0;i<40 && !File.Exists(In(group,b));i++){Thread.Sleep(50);Pump();}
                            Check(!File.Exists(a.Path) && !File.Exists(b.Path) && File.Exists(In(group,a)) &&
                                File.ReadAllText(In(group,b))=="栖格测试 "+b.Label,"multi-file move into grouped directory");
                            board.MoveAt(new[]{copy.Key},Center(folder),ModifierKeys.Control);Pump();
                            for(int i=0;i<40 && !File.Exists(In(folder,copy));i++){Thread.Sleep(50);Pump();}
                            Check(File.Exists(copy.Path) && File.Exists(In(folder,copy)) && Json(model)==baseline,
                                "copy from group into desktop folder");
                            var index=model.Find(edit.Key).Index;
                            board.BeginFileRename(edit);Pump();Walk<TextBox>(board).Single().Text="新名.txt";
                            board.EndTitleEdit(true);Pump();
                            Check(!File.Exists(edit.Path) && File.Exists(Path.Combine(scratch,"新名.txt")) &&
                                  model.Find("user:新名.txt").Index==index,"on-disk rename kept position");
                            Check(manager.FileUndoPending && ShellMenus.FileUndo(child.Handle,false),"no Windows file undo after rename");
                            Console.WriteLine("PASS  Windows multi-file move, copy and rename in an isolated folder");
                        }
                        manager.Demo=true;
                    }
                }
            }
            finally
            {
                foreach(var path in new[]{folder.Path,group.Path,scratch})
                {
                    foreach(var file in Directory.GetFiles(path))File.Delete(file);
                    Directory.Delete(path,false);
                }
            }
            Console.WriteLine("PASS  desktop and group shell verbs, Delete, Shift+Delete, bin, clipboard, F2 and demo safety");
        }
        static void UiTest(string dir)
        {
            Check(Catalog.RunningInSession(new[]{Path.GetFileName(Integration.Exe).ToUpperInvariant()}),"process query missed current process");
            Check(!Catalog.RunningInSession(new[]{Guid.NewGuid().ToString("N")+".exe"}),"false positive process match");
            RenderOptions.ProcessRenderMode=RenderMode.SoftwareOnly;
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};Ui.Init(app);
            ShortcutArrowRegression(dir);
            RecycleBinRegression(dir);
            GroupScrollRegression(dir);
            WorkAreaViewRegression(dir);
            SelectionRegression(dir);
            MeterTest();
            var actual=Native.Main();
            var handle=Native.ShellList();
            Console.WriteLine("READ  "+actual.Label+"  work="+actual.Width+"x"+actual.Height+" view="+handle+" competing="+Catalog.TencentRunning());
            bool visible=Native.VisibleStyle(handle);
            var watch=Stopwatch.StartNew();
            var catalog=Catalog.Scan();
            Check(catalog.Select(e=>e.Key).Distinct(Layout.Keys).Count()==catalog.Count,"duplicate real desktop keys");
            Console.WriteLine("READ  desktop catalog has "+catalog.Count+" entries, "+watch.ElapsedMilliseconds+" ms");
            watch.Restart();
            var catalog2=Catalog.Scan();
            Check(catalog2.Count==catalog.Count && catalog2.Select(e=>e.Key).SequenceEqual(catalog.Select(e=>e.Key),Layout.Keys),"cached scan consistency");
            Console.WriteLine("READ  cached desktop scan elapsed="+watch.ElapsedMilliseconds+" ms");
            watch.Restart();
            int iconCount=catalog.Count(e=>Catalog.Icon(e)!=null);
            Console.WriteLine("READ  shell icons="+iconCount+" elapsed="+watch.ElapsedMilliseconds+" ms");
            Check(iconCount>0 || catalog.Count==0,"no real desktop icons");
            var bitmaps=catalog.Select(Catalog.Icon).OfType<BitmapSource>().ToList();
            Console.WriteLine("READ  icon pixels "+string.Join(", ",bitmaps.GroupBy(b=>b.PixelWidth).Select(g=>g.Key+"px x "+g.Count())));
            Check(bitmaps.All(b=>b.IsFrozen && b.PixelHeight==b.PixelWidth),"expected frozen square shell icons");
            Check(catalog.All(e=>ReferenceEquals(Catalog.Icon(e),Catalog.Icon(e))),"repeat icon requests must reuse the cache");
            var systemIcon=Catalog.Icon(Program.Samples().First()) as BitmapSource;
            Check(systemIcon!=null && systemIcon.PixelWidth>=48,"system icon used a small shell image");
            int stride=systemIcon.PixelWidth*4;
            var pixels=new byte[stride*systemIcon.PixelHeight];
            new FormatConvertedBitmap(systemIcon,PixelFormats.Bgra32,null,0).CopyPixels(pixels,stride,0);
            var alpha=Enumerable.Range(0,pixels.Length/4).Select(i=>pixels[i*4+3]);
            Check(alpha.Any(a=>a==0) && alpha.Any(a=>a>200),"shell icon lost its alpha channel");
            Catalog.RefreshIcons();
            var refreshed=Catalog.Icon(Program.Samples().First()) as BitmapSource;
            Check(refreshed!=null && !ReferenceEquals(systemIcon,refreshed) && refreshed.PixelWidth==systemIcon.PixelWidth,
                  "refresh did not reacquire a full-size icon");
            var native=ExplorerLayout.Capture(actual,catalog);
            if(native!=null)
            {
                var pitch=ExplorerLayout.ReadSpacing();
                Check(pitch!=null && pitch.Horizontal==native.StepX && pitch.Vertical==native.StepY,"Explorer pitch differs from native import");
                Console.WriteLine($"READ  native icons={native.Total} matched={native.Recognized} primary={native.Placed} grid={native.StepX}x{native.StepY}");
                Check(native.Layout.Slots.Count==catalog.Count,"native import omitted entries");
            }
            else Console.WriteLine("SKIP  Windows folder view import unavailable");
            var reference=new MonitorArea{Width=2560,Height=1528,Dpi=144,ScreenWidth=2560,ScreenHeight=1600};
            SpacingViewTest(dir,reference);
            DesktopFilesTest(dir);
            using(var owner=new Manager(new Storage(dir),reference,Program.Samples()))
            {
                owner.SystemSpacing=new IconSpacing{Horizontal=115,Vertical=147};
                var dashboard=owner.Panel=new Dashboard(owner) {WindowStartupLocation=WindowStartupLocation.Manual,Left=-24000,Top=-20000,ShowInTaskbar=false,ShowActivated=false};
                dashboard.Show();Pump();
                var hwnd=(HwndSource)PresentationSource.FromVisual(dashboard);
                string[] original=null;
                ShellMenus.Populate(hwnd,Array.Empty<string>(),false,inspect:(menu,verb)=>original=NativeMenu.Titles(menu));
                Check(ShellMenus.Populate(hwnd,Array.Empty<string>(),false,dashboard.Preview.BackgroundCommands(new Point()),(menu,verb)=>{
                    var roots=NativeMenu.Titles(menu);
                    Console.WriteLine("READ  "+string.Join(" | ",roots));
                    Check(roots.Where(n=>n!=NativeMenu.Label).SequenceEqual(original),"changed Windows or extension entries or their order");
                    Check(roots.Count(n=>n==NativeMenu.Label)==1,"expected a single Qige cascade");
                    var sub=NativeMenu.GetSubMenu(menu,Array.IndexOf(roots,NativeMenu.Label));
                    var labels=NativeMenu.Titles(sub).Where(s=>s.Length>0).ToArray();
                    Check(string.Join(",",labels)=="新建格子,一键桌面整理,备份布局,还原布局,设置中心,退出桌面整理","incorrect desktop commands");
                })>0,"native desktop menu unavailable");
                Check(ShellMenus.Populate(hwnd,new[]{Integration.Exe},false)>0,"native file menu unavailable");
                Render((FrameworkElement)dashboard.Content,"preview.png",1.2);
                Check(Walk<Image>(dashboard.Preview).Count()>10,"shell icons unavailable");
                Check(Walk<Image>(dashboard.Preview).All(i=>i.SnapsToDevicePixels &&
                    RenderOptions.GetBitmapScalingMode(i)==BitmapScalingMode.HighQuality),"desktop icons must snap to device pixels");
                DragTest(owner,dir);
                DialogTest(owner);
                var start=Json(owner.Data.Current);
                var newBtn=Walk<Button>(dashboard).First(b=>System.Windows.Automation.AutomationProperties.GetName(b)=="按类型整理桌面图标");
                newBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(owner.CanUndo,"button binding");
                owner.Undo();Check(start==Json(owner.Data.Current),"undo");
                owner.Data.SaveAs("test");owner.Change(m=>m.Boxes[0].List=true);owner.Restore(owner.Data.History.First());
                Check(start==Json(owner.Data.Current),"GUI restore");
                var first=owner.Data.Current.Boxes[0];
                first.Collapsed=true;owner.Data.Current.Boxes[1].List=true;
                owner.Data.Current.Boxes[1].Tint=1;
                dashboard.Preview.Draw();Pump();
                dashboard.Width=895;dashboard.Height=595;Pump();
                Render((FrameworkElement)dashboard.Content,"compact.png");
                var retained=Json(owner.Data.Current);
                // Parent is a private hidden test window, never Explorer. Offset changes emulate
                // a secondary display attached to the left and above the primary.
                var parameters=new HwndSourceParameters("Qige test parent"){Width=6200,Height=3700,PositionX=-21000,PositionY=-15000,WindowStyle=unchecked((int)0x80000000)};
                using(var parent=new HwndSource(parameters))
                {
                    var board=new Board(owner);
                    using(var child=DesktopHost.CreateChild(parent.Handle,1920,360,2560,1528,board))
                    {
                        Pump();Check(Native.GetParent(child.Handle)==parent.Handle,"not a desktop child");
                        Check((Native.GetWindowLong(child.Handle,-20)&0x80000)!=0,"no WS_EX_LAYERED");
                        board.BeginRename(first);Pump();
                        var input=Walk<TextBox>(board).Single();
                        Check(input.Text==first.Title && input.SelectedText==first.Title && System.Windows.Documents.AdornerLayer.GetAdornerLayer(input)!=null,
                              "desktop child needs inline keyboard input and caret");
                        input.Text="取消桌面改名";board.EndTitleEdit(false);Pump();
                        Check(!board.EditingTitle && retained==Json(owner.Data.Current),"desktop rename cancellation");
                        foreach(var g in new[]{(0,0,2560,1528),(1920,0,2560,1528),(1920,1080,2560,1528),(0,0,1366,710),(0,0,2560,1528)})
                        {
                            Check(Native.SetWindowPos(child.Handle,IntPtr.Zero,g.Item1,g.Item2,g.Item3,g.Item4,0x10),"failed to reposition");
                            Pump();Native.GetWindowRect(child.Handle,out var r);
                            var pos=new Native.Point{X=r.L,Y=r.T};Native.ScreenToClient(parent.Handle,ref pos);
                            Check(pos.X==g.Item1 && pos.Y==g.Item2 && r.R-r.L==g.Item3 && r.B-r.T==g.Item4,"wrong primary offset");
                            Check(retained==Json(owner.Data.Current),"monitor changes mutated positions");
                        }
                    }
                }
                Console.WriteLine("PASS  WPF buttons, icons, undo, layout history, layered child, five monitor offsets and sizes");
                HostTest(owner);
                // Simulate dismissing the panel with the meter enabled, without starting
                // tray services or mounting anything outside the test host.
                owner.Demo=false;
                dashboard.Close();Pump();
                Check(owner.Panel==null && !owner.Exiting,"dismissal should release the dashboard without shutting down the tray");
                owner.Demo=true;
                owner.Dispose();
            }
            Check(handle==Native.ShellList() && visible==Native.VisibleStyle(handle),"unexpected change to Windows desktop");
            app.Shutdown();
        }

        [STAThread]public static int Main(string[] args)
        {
            try
            {
                if(args.FirstOrDefault()=="--guard"){SelectFakeList(args[2]);return Rescue.Watch(args);}
                if(args.FirstOrDefault()=="--mock-explorer")return FakeExplorer(args[1]);
                if(args.FirstOrDefault()=="--abandon")
                {
                    SelectFakeList(args[1]);
                    var host=new DesktopHost(()=>new Border());
                    host.Sync(Native.Main());
                    if(!Visible(false))return 1;
                    GC.KeepAlive(host);return 0; // Intentionally do not run Dispose.
                }
                string dir=Path.GetFullPath(Path.Combine("build","test-state",Guid.NewGuid().ToString("N")));
                try
                {
                    LayoutTests();SpacingTests();RoundTrip(dir);IntegrationTest();
                    LayoutRegression();WorkAreaRegression();StorageRegression(dir);HostRegression();DropRegression(dir);DesktopRegression(dir);
                    if(args.Contains("--headless"))Console.WriteLine("SKIP  interactive Windows desktop tests (headless build)");
                    else UiTest(dir);
                }
                finally
                {
                    if(Directory.Exists(dir))
                    {
                        foreach(string name in new[]{"layouts.json","layouts.json.bak","layouts.json.damaged","layouts.json.tmp"})
                            File.Delete(Path.Combine(dir,name));
                        Directory.Delete(dir,false);
                    }
                }
                Console.WriteLine("PASS  total assertions: "+count);return 0;
            }
            catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        }
    }
}
