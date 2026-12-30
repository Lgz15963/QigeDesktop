using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Qige
{
    // Only a WS_CHILD of the primary Explorer taskbar. No floating window or shell geometry changes.
    internal sealed class TaskbarMonitor:IDisposable
    {
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindow(string cls,string name);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr window,StringBuilder text,int max);
        [DllImport("user32.dll")]static extern uint GetDpiForWindow(IntPtr window);
        [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr window,uint relation);
        delegate bool EnumChild(IntPtr child,IntPtr param);
        [DllImport("user32.dll")]static extern bool EnumChildWindows(IntPtr parent,EnumChild callback,IntPtr param);
        static readonly OrCondition ButtonFilter=new OrCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button),
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Edit),
            new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.SplitButton));
        readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
        readonly Sampler sampler=new Sampler();
        readonly MeterFace face=new MeterFace();
        readonly List<Rect> occupied=new List<Rect>();
        readonly StringBuilder className=new StringBuilder(128);
        readonly EnumChild collectNative;
        MonitorSettings options;
        bool busy,disposed,reported,cachedDark=true;
        volatile bool themeDirty=true;
        HwndSource source;
        int checkIn,themeTicks;
        IntPtr lastParent,lastForeground;
        Rect lastBounds;
        List<Rect> buttons;
        internal bool Attached=>source!=null && !source.IsDisposed && Native.IsWindow(source.Handle);
        internal IntPtr Handle=>Attached?source.Handle:IntPtr.Zero;
        internal MeterReading Latest {get;private set;}
        internal event Action<MeterReading> Sampled;

        internal TaskbarMonitor()
        {
            timer.Tick+=Poll;
            collectNative=CollectNativeArea;
            SystemEvents.UserPreferenceChanged+=OnPreferenceChanged;
        }
        void OnPreferenceChanged(object sender,UserPreferenceChangedEventArgs e)=>themeDirty=true;
        internal void Configure(MonitorSettings settings)
        {
            options=settings.Copy();checkIn=0;
            if(!options.Enabled){timer.Stop();buttons=null;Detach();return;}
            // Startup precedes Application.Run. Enter the dispatcher before awaiting a sample,
            // otherwise the first continuation can run on a worker without a WPF context.
            timer.Start();face.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>Poll(null,EventArgs.Empty)));
        }

        internal static bool IsDark()
        {
            using(var k=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                return Convert.ToInt32(k?.GetValue("SystemUsesLightTheme")??0)==0 || Convert.ToInt32(k?.GetValue("ColorPrevalence")??0)==1;
        }
        bool ReadDark()
        {
            if(themeDirty || ++themeTicks>=30)
            {
                themeDirty=false;themeTicks=0;
                cachedDark=IsDark();
            }
            return cachedDark;
        }

        // Windows 11 draws app buttons in XAML. Read their bounds only, outside the WPF UI thread.
        static List<Rect> ReadButtons(IntPtr parent)
        {
            var list=new List<Rect>();
            try
            {
                var bar=AutomationElement.FromHandle(parent);
                var cache=new CacheRequest{AutomationElementMode=AutomationElementMode.None};
                cache.Add(AutomationElement.BoundingRectangleProperty);
                using(cache.Activate())
                    foreach(AutomationElement item in bar.FindAll(TreeScope.Descendants,ButtonFilter))
                    {
                        var rect=item.Cached.BoundingRectangle;
                        if(!rect.IsEmpty && rect.Width>1 && rect.Height>1)list.Add(rect);
                    }
            }
            catch(Exception){ } // Explorer may be rebuilding the taskbar.
            return list;
        }
        bool CollectNativeArea(IntPtr child,IntPtr unused)
        {
            if(!Native.IsWindowVisible(child))return true;
            className.Clear();
            GetClassName(child,className,className.Capacity);
            switch(className.ToString())
            {
                case "TrayNotifyWnd":case "#32770":case "Start":case "TrayDummySearchControl":
                case "MSTaskSwWClass":
                    if(Native.GetWindowRect(child,out var r) && r.R>r.L && r.B>r.T)
                        occupied.Add(new Rect(r.L,r.T,r.R-r.L,r.B-r.T));
                    break;
            }
            return true;
        }
        void AddNativeAreas(IntPtr parent)
        {
            EnumChildWindows(parent,collectNative,IntPtr.Zero);
        }
        internal static Rect Locate(Rect bar,IEnumerable<Rect> blocked,int width,BarSide position)
        {
            if(bar.Width<width || bar.Height<24 || bar.Height>bar.Width)return Rect.Empty;
            var gaps=new List<Rect>();
            double left=bar.Left;
            void Add(double end)
            {
                if(end-left>=width+8)gaps.Add(new Rect(left+4,bar.Y,end-left-8,bar.Height));
            }
            foreach(var a in blocked.Where(r=>r.IntersectsWith(bar)).OrderBy(r=>r.Left))
            {
                Add(a.Left);
                left=Math.Max(left,a.Right);
            }
            Add(bar.Right);
            if(gaps.Count==0)return Rect.Empty;
            double x;
            if(position==BarSide.Tray)x=gaps.Last().Right-width;
            else if(position==BarSide.Apps)
            {
                // Centred Win11 buttons leave gaps on both sides. Prefer the
                // edge beside the buttons, not the outer edge by the widgets.
                double middle=bar.Left+bar.Width/2;
                var gap=gaps.OrderBy(g=>Math.Max(0,Math.Max(g.Left-middle,middle-g.Right)))
                    .ThenByDescending(g=>g.Left).First();
                x=gap.Right<middle?gap.Right-width:gap.Left;
            }
            else
            {
                var gap=gaps.OrderByDescending(g=>g.Width).First();
                x=gap.Left+(gap.Width-width)/2;
            }
            return new Rect(Math.Round(x),bar.Y,width,bar.Height);
        }

        async void Poll(object sender,EventArgs args)
        {
            if(disposed || busy || !options.Enabled)return;
            busy=true;
            try
            {
                var parent=FindWindow("Shell_TrayWnd",null);
                if(parent==IntPtr.Zero || !Native.GetWindowRect(parent,out var r) || r.R<=r.L || r.B<=r.T)
                {Detach();return;}
                var bounds=new Rect(r.L,r.T,r.R-r.L,r.B-r.T);
                if(lastParent!=parent || !lastBounds.Equals(bounds))
                {
                    Detach();buttons=null;lastParent=parent;lastBounds=bounds;
                }
                // UI Automation crosses into Explorer. Refresh after a window switch and
                // poll less often when several extra application buttons would still fit.
                var foreground=GetForegroundWindow();
                bool changed=foreground!=lastForeground;
                lastForeground=foreground;
                bool update=buttons==null || changed || --checkIn<=0;
                var data=await Task.Run(()=>new { Reading=sampler.Read(), Dark=ReadDark(), Buttons=update?ReadButtons(parent):null });
                if(disposed || !options.Enabled || !Native.IsWindow(parent))return;
                Latest=data.Reading;Sampled?.Invoke(Latest);
                if(data.Buttons!=null)
                {
                    if(data.Buttons.Count>0 || buttons==null)buttons=data.Buttons;
                    checkIn=3;
                }
                occupied.Clear();
                if(buttons!=null)occupied.AddRange(buttons);
                AddNativeAreas(parent);
                if(occupied.Count==0){Detach();return;}
                double scale=GetDpiForWindow(parent)/96.0;
                int width=(int)Math.Ceiling(MeterFace.DesiredWidth(options)*scale);
                if(width<60){Detach();return;}
                var place=Locate(bounds,occupied,width,options.Position);
                if(place.IsEmpty){checkIn=Math.Min(checkIn,3);Detach();return;}
                if(!changed && data.Buttons?.Count>0 && place.Left-bounds.Left>240*scale)
                {
                    var room=new Rect(place.Left-240*scale,place.Top,240*scale,place.Height);
                    if(!occupied.Any(r=>r.IntersectsWith(room)))checkIn=12;
                }
                face.Update(options,Latest,data.Dark);
                Mount(parent,place);reported=false;
            }
            catch(Exception ex)
            {
                Detach();
                Failures++;
                if(!reported){Storage.Log(ex);reported=true;}
            }
            finally{busy=false;}
        }
        internal int Failures {get;private set;}

        void Mount(IntPtr parent,Rect rect)
        {
            // Keep an unchanged topmost child in place without a window move every second.
            if(Attached && Native.GetParent(source.Handle)==parent && GetWindow(source.Handle,3)==IntPtr.Zero &&
                Native.VisibleStyle(source.Handle) && Native.GetWindowRect(source.Handle,out var current) &&
                current.L==rect.Left && current.T==rect.Top && current.R==rect.Right && current.B==rect.Bottom)return;
            var pos=new Native.Point{X=(int)rect.X,Y=(int)rect.Y};
            if(!Native.ScreenToClient(parent,ref pos)){Detach();return;}
            int w=(int)rect.Width,h=(int)rect.Height;
            if(!Attached || Native.GetParent(source.Handle)!=parent)
            {
                Detach();
                var parameters=new HwndSourceParameters("Qige Taskbar")
                {
                    ParentWindow=parent,WindowStyle=0x40000000|0x10000000|0x04000000,
                    ExtendedWindowStyle=0x08000000|0x20,UsesPerPixelTransparency=true,
                    Width=w,Height=h,PositionX=pos.X,PositionY=pos.Y
                };
                source=new HwndSource(parameters);
                source.CompositionTarget.BackgroundColor=Colors.Transparent;
                source.SizeToContent=SizeToContent.Manual;
                source.RootVisual=face;
            }
            // Shell reorders XAML children as apps open or close. Keep our own child inside the chosen gap.
            if(!Native.SetWindowPos(source.Handle,IntPtr.Zero,pos.X,pos.Y,w,h,0x0010|0x0040))
                throw new InvalidOperationException("无法定位任务栏监控。");
        }
        void Detach()
        {
            var old=source;source=null;
            if(old!=null && !old.IsDisposed){old.RootVisual=null;old.Dispose();}
        }
        public void Dispose()
        {
            if(disposed)return;
            disposed=true;SystemEvents.UserPreferenceChanged-=OnPreferenceChanged;
            timer.Stop();timer.Tick-=Poll;Detach();
        }
    }
}
