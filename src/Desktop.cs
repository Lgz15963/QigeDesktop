using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace Qige
{
    internal struct MonitorArea : IEquatable<MonitorArea>
    {
        public int X,Y,Width,Height,ScreenWidth,ScreenHeight,Dpi;
        public double DipWidth => Width*96.0/Dpi;
        public double DipHeight => Height*96.0/Dpi;
        public string Label => "主屏   "+ScreenWidth+" × "+ScreenHeight+"   ·   "+Math.Round(Dpi*100.0/96)+"%";
        public bool Equals(MonitorArea other) => X==other.X && Y==other.Y && Width==other.Width && Height==other.Height &&
            ScreenWidth==other.ScreenWidth && ScreenHeight==other.ScreenHeight && Dpi==other.Dpi;
        public override bool Equals(object obj) => obj is MonitorArea other && Equals(other);
        public override int GetHashCode() => (((X*397^Y)*397^Width)*397^Height)*397^Dpi;
    }

    internal static class Native
    {
        [StructLayout(LayoutKind.Sequential)] public struct Point { public int X,Y; }
        [StructLayout(LayoutKind.Sequential)] internal struct Rect { public int L,T,R,B; }
        [StructLayout(LayoutKind.Sequential)] struct MonitorInfo {public int cb; public Rect Monitor,Work; public uint Flags;}
        [DllImport("user32")] static extern IntPtr MonitorFromPoint(Point pt,int flags);
        [DllImport("user32")] static extern bool GetMonitorInfo(IntPtr monitor,ref MonitorInfo info);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor,int type,out uint dx,out uint dy);
        [DllImport("user32")] internal static extern bool ScreenToClient(IntPtr hwnd,ref Point p);
        [DllImport("user32")] internal static extern bool GetWindowRect(IntPtr hwnd,out Rect bounds);
        [DllImport("user32")] internal static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,uint flags);
        [DllImport("user32")] internal static extern bool ShowWindowAsync(IntPtr hwnd,int show);
        [DllImport("user32")] internal static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32")] internal static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32")] internal static extern int GetWindowLong(IntPtr hwnd,int index);
        [DllImport("user32")] internal static extern IntPtr GetParent(IntPtr hwnd);
        [DllImport("user32")] internal static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
        [DllImport("user32")] public static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent,IntPtr prev,string name,string caption);
        [DllImport("user32",CharSet=CharSet.Unicode)] public static extern bool SystemParametersInfo(uint action,int param,System.Text.StringBuilder buf,int flags);
        internal static MonitorArea Main()
        {
            var h=MonitorFromPoint(new Point(),1);
            var info=new MonitorInfo{cb=Marshal.SizeOf(typeof(MonitorInfo))};
            if(h==IntPtr.Zero || !GetMonitorInfo(h,ref info) || (info.Flags&1)==0) throw new InvalidOperationException("主显示器尚未就绪");
            if(GetDpiForMonitor(h,0,out var dpi,out _)!=0 || dpi<48)dpi=96;
            var work=info.Work;
            if(work.R-work.L<100 || work.B-work.T<100)throw new InvalidOperationException("主屏工作区尚未就绪");
            return new MonitorArea { X=work.L,Y=work.T,Width=work.R-work.L,Height=work.B-work.T,Dpi=(int)dpi,
                ScreenWidth=info.Monitor.R-info.Monitor.L,ScreenHeight=info.Monitor.B-info.Monitor.T };
        }
#if QIGE_TEST
        internal static IntPtr MockList;
        internal static bool MockHideIcons;
#endif
        static readonly string[] ShellClasses={"Progman","WorkerW"};
        internal static IntPtr ShellList()
        {
#if QIGE_TEST
            if(MockList!=IntPtr.Zero)return MockList;
#endif
            foreach(string cls in ShellClasses)
            {
                IntPtr root=IntPtr.Zero;
                while((root=FindWindowEx(IntPtr.Zero,root,cls,null))!=IntPtr.Zero)
                {
                    var view=FindWindowEx(root,IntPtr.Zero,"SHELLDLL_DefView",null);
                    if(view==IntPtr.Zero)continue;
                    var list=FindWindowEx(view,IntPtr.Zero,"SysListView32",null);
                    if(list!=IntPtr.Zero)return list;
                }
            }
            return IntPtr.Zero;
        }
        internal static bool VisibleStyle(IntPtr hwnd)=>(GetWindowLong(hwnd,-16)&0x10000000)!=0;
    }

    internal static class Integration
    {
        internal const string VerbTitle="新建格子   ·   栖格桌面";
        internal static string Exe => System.Reflection.Assembly.GetExecutingAssembly().Location;
#if QIGE_TEST
        internal static readonly string Scratch=@"Software\QigeTest_"+Guid.NewGuid().ToString("N");
        internal static readonly string RunPath=Scratch+@"\Run";
        internal static readonly string VerbPath=Scratch+@"\NewBox";
#else
        internal const string RunPath=@"Software\Microsoft\Windows\CurrentVersion\Run";
        internal const string VerbPath=@"Software\Classes\DesktopBackground\Shell\QigeDesk.NewBox";
#endif
        internal static bool Startup => string.Equals(Registry.GetValue(@"HKEY_CURRENT_USER\"+RunPath,"QigeDesk","") as string,Command("--startup"),StringComparison.OrdinalIgnoreCase);
        internal static bool Verb => string.Equals(Registry.GetValue(@"HKEY_CURRENT_USER\"+VerbPath+@"\command","","") as string,Command("--new"),StringComparison.OrdinalIgnoreCase);
        // Only read Explorer's 64-bit registration. A missing default value or a
        // third-party DLL is different from the explicit empty classic override.
        internal static bool ClassicOverride()
        {
            const string path=@"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32";
            try
            {
                using(var user=RegistryKey.OpenBaseKey(RegistryHive.CurrentUser,RegistryView.Registry64))
                using(var key=user.OpenSubKey(path,false))
                    return IsEmptyServer(key);
            }
            catch(Exception ex) when(ex is UnauthorizedAccessException || ex is System.Security.SecurityException || ex is IOException)
            {
                return false;
            }
        }
        internal static bool IsEmptyServer(RegistryKey key)=>
            key?.GetValue("",null,RegistryValueOptions.DoNotExpandEnvironmentNames) is string server && server.Length==0;
        static string Command(string arg) => "\""+Exe+"\" "+arg;
        internal static void SetStartup(bool on)
        {
            using(var k=Registry.CurrentUser.CreateSubKey(RunPath))
            {
                if(on)k.SetValue("QigeDesk",Command("--startup"));
                else k.DeleteValue("QigeDesk",false);
            }
        }
        internal static void SetVerb(bool on)
        {
            if(!on) {Registry.CurrentUser.DeleteSubKeyTree(VerbPath,false);return;}
            using(var key=Registry.CurrentUser.CreateSubKey(VerbPath))
            {
                key.SetValue("",VerbTitle);
                key.SetValue("Icon","\""+Exe+"\",0");
                using(var command=key.CreateSubKey("command"))command.SetValue("",Command("--new"));
            }
        }
    }

    // A second, idle process restores Explorer if the desktop host is forcibly terminated.
    // It can only show the original shell list in the same session, never hide a window.
    internal sealed class Rescue : IDisposable
    {
        sealed class HostExit : WaitHandle
        {
            // Process owns the handle for the lifetime of the enclosing using block.
            internal HostExit(Process process){SafeWaitHandle=new Microsoft.Win32.SafeHandles.SafeWaitHandle(process.Handle,false);}
        }
        EventWaitHandle stop;
        Process watcher;
        readonly IntPtr list;
        readonly uint shellPid;
        internal Rescue(IntPtr list)
        {
            this.list=list;
            string token=@"Local\QigeRescue_"+Guid.NewGuid().ToString("N");
            stop=new EventWaitHandle(false,EventResetMode.ManualReset,token);
            using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,token+"_ready"))
            {
                try
                {
                    Native.GetWindowThreadProcessId(list,out shellPid);
                    watcher=Process.Start(new ProcessStartInfo(Integration.Exe,
                        "--guard "+Process.GetCurrentProcess().Id+" "+list.ToInt64()+" "+shellPid+" "+token)
                        {UseShellExecute=false,CreateNoWindow=true});
                    if(!ready.WaitOne(4000))throw new InvalidOperationException("无法启动桌面恢复保护，保留系统桌面。");
                }
                catch {stop.Set();stop.Dispose();watcher?.Dispose();throw;}
            }
        }
        internal static int Watch(string[] args)
        {
            try
            {
                if(args.Length!=5 || !args[4].StartsWith(@"Local\QigeRescue_")) return 1;
                var list=new IntPtr(long.Parse(args[2]));
                uint shellPid=uint.Parse(args[3]);
                using(var host=Process.GetProcessById(int.Parse(args[1])))
                using(var stop=EventWaitHandle.OpenExisting(args[4]))
                using(var ready=EventWaitHandle.OpenExisting(args[4]+"_ready"))
                {
                    if(!Layout.Keys.Equals(host.MainModule.FileName,Integration.Exe))return 2;
                    using(var exited=new HostExit(host))
                    {
                        ready.Set();
                        if(WaitHandle.WaitAny(new WaitHandle[]{stop,exited})==0)return 0;
                    }
                    RestoreList(list,shellPid);
                    MoreMenu.ClearAbandoned(host.Id);
                }
                return 0;
            }
            catch {return 3;}
        }
        internal static bool IconsHiddenByChoice()
        {
#if QIGE_TEST
            return Native.MockHideIcons;
#else
            const string explorer=@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
            const string policy=@"\Software\Microsoft\Windows\CurrentVersion\Policies\Explorer";
            try
            {
                return Equals(Registry.GetValue(explorer,"HideIcons",0),1) ||
                       Equals(Registry.GetValue("HKEY_CURRENT_USER"+policy,"NoDesktop",0),1) ||
                       Equals(Registry.GetValue("HKEY_LOCAL_MACHINE"+policy,"NoDesktop",0),1);
            }
            catch(Exception ex) when(ex is UnauthorizedAccessException || ex is System.Security.SecurityException || ex is IOException)
            {
                return false;
            }
#endif
        }
        static void RestoreList(IntPtr list,uint shellPid)
        {
            if(list==IntPtr.Zero || shellPid==0 || list!=Native.ShellList())return;
            Native.GetWindowThreadProcessId(list,out var pid);
            if(pid!=shellPid || IconsHiddenByChoice())return;
            // Queue the show even if an earlier asynchronous hide is still pending.
            Native.ShowWindowAsync(list,4);
        }
        public void Dispose()
        {
            try { RestoreList(list,shellPid); }
            finally { stop.Set();stop.Dispose();watcher.Dispose(); }
        }
        internal bool Running=>!watcher.HasExited;
    }

    internal sealed class DesktopHost : IDisposable
    {
        HwndSource source;
        IntPtr list,parent;
        Rescue guard;
        MonitorArea area;
        readonly Func<FrameworkElement> makeBoard;
        internal DesktopHost(Func<FrameworkElement> makeBoard) {this.makeBoard=makeBoard;}
        internal bool Attached=>source!=null && !source.IsDisposed && Native.IsWindow(source.Handle);
        internal IntPtr Handle=>Attached?source.Handle:IntPtr.Zero;
        internal static HwndSource CreateChild(IntPtr parent, int x,int y,int width,int height,FrameworkElement root)
        {
            var options=new HwndSourceParameters("Qige Desktop")
            {
                ParentWindow=parent,WindowStyle=0x40000000|0x10000000|0x04000000,
                UsesPerPixelTransparency=true,TreatAsInputRoot=true,PositionX=x,PositionY=y,Width=width,Height=height,
                HwndSourceHook=null
            };
            var hwnd=new HwndSource(options);
            try
            {
                hwnd.CompositionTarget.BackgroundColor=Colors.Transparent;
                hwnd.SizeToContent=SizeToContent.Manual;
                hwnd.RootVisual=root;
                if(!Native.SetWindowPos(hwnd.Handle,IntPtr.Zero,x,y,width,height,0x0010|0x0040))
                    throw new InvalidOperationException("无法定位桌面图层");
                return hwnd;
            }
            catch {hwnd.Dispose();throw;}
        }
        internal void Sync(MonitorArea monitor)
        {
            var shell=Native.ShellList();
            if(shell==IntPtr.Zero){ Dispose();throw new InvalidOperationException("请等待 Windows 资源管理器启动完成。"); }
            var view=Native.GetParent(shell);
            var pt=new Native.Point{X=monitor.X,Y=monitor.Y};
            if(!Native.ScreenToClient(view,ref pt)) throw new InvalidOperationException("无法读取主屏坐标");
            if (!Attached || shell!=list || view!=parent)
            {
                Dispose();
                parent=view;list=shell;
                try
                {
                    // The previous desktop manager may have left Explorer's list hidden.
                    // Arm recovery even then, and recheck the user's preference on exit.
                    guard=new Rescue(list);
                    source=CreateChild(view,pt.X,pt.Y,monitor.Width,monitor.Height,makeBoard());
                    area=monitor;
                }
                catch {Dispose();throw;}
            }
            if(!monitor.Equals(area) || !Native.GetWindowRect(source.Handle,out var r) || r.L!=monitor.X || r.T!=monitor.Y ||
                r.R-r.L!=monitor.Width || r.B-r.T!=monitor.Height || !Native.VisibleStyle(source.Handle))
            {
                if(!Native.SetWindowPos(source.Handle,IntPtr.Zero,pt.X,pt.Y,monitor.Width,monitor.Height,0x0010|0x0040))
                    throw new InvalidOperationException("主屏工作区正在变化");
                area=monitor;
            }
            if(!guard.Running)throw new InvalidOperationException("桌面恢复保护已退出。");
            if(Native.VisibleStyle(list))Native.ShowWindowAsync(list,0);
        }
        public void Dispose()
        {
            var old=source;source=null;
            try { if(guard!=null){guard.Dispose();guard=null;} }
            finally { if(old!=null && !old.IsDisposed)old.Dispose(); }
        }
    }
}
