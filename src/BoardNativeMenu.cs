using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Qige
{
    internal sealed partial class Board
    {
        internal bool IsDesktop=>FileCommands;
        Action closeMenu;
        void CloseNativeMenu()=>closeMenu?.Invoke();
        internal void RefreshExplorerView(){if(FileCommands)owner.RefreshExplorerView();}

        [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr hwnd,StringBuilder text,int count);
        [DllImport("user32.dll")]static extern bool EnumThreadWindows(uint thread,WindowCallback callback,IntPtr data);
        [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]static extern IntPtr SetFocus(IntPtr window);
        [DllImport("user32.dll")]static extern IntPtr SendMessageTimeout(IntPtr hwnd,uint msg,IntPtr wp,IntPtr lp,uint flags,uint timeout,out IntPtr result);
        delegate bool WindowCallback(IntPtr window,IntPtr data);
        static int serial=Guid.NewGuid().GetHashCode()&0x3fffffff;

        internal static bool PopupVisible(uint thread)
        {
            var name=new StringBuilder(96);
            bool shown=false;
            EnumThreadWindows(thread,(window,_)=>{
                if(!Native.IsWindowVisible(window))return true;
                GetClassName(window,name,name.Capacity);
                string type=name.ToString();
                shown=type=="#32768" || type=="Microsoft.UI.Content.PopupWindowSiteBridge" || type=="Xaml_WindowedPopupClass";
                return !shown;
            },IntPtr.Zero);
            return shown;
        }

        // Explorer selects items by PIDL, never by the position underneath a Qige icon.
        // For a file popup the list must have focus and WS_VISIBLE while it processes
        // WM_CONTEXTMENU. Suppress redraw, and hide it again before returning to WPF.
        internal static bool ShowExplorerPopup(IntPtr list,string[] paths,Native.Point anchor)
        {
            bool file=paths.Length!=0;
            var target=file?list:Native.GetParent(list);
            if(target==IntPtr.Zero || Native.ShellList()!=list || !ExplorerLayout.SelectForMenu(paths))return false;
            if(Native.ShellList()!=list || !Native.IsWindow(target))return false;
            const uint noRedraw=0x1f; // NOSIZE | NOMOVE | NOZORDER | NOREDRAW | NOACTIVATE
            if(file && !Native.SetWindowPos(list,IntPtr.Zero,0,0,0,0,noRedraw|0x40))return false;
            try
            {
                return SendMessageTimeout(target,0x7b,target,ShellMenus.ScreenPoint(anchor),0x22,1800,out _)!=IntPtr.Zero ||
                    (Native.ShellList()==list && PopupVisible(Native.GetWindowThreadProcessId(list,out _)));
            }
            finally
            {
                if(file && Native.ShellList()==list && !Native.SetWindowPos(list,IntPtr.Zero,0,0,0,0,noRedraw|0x80))
                    Native.ShowWindowAsync(list,0);
            }
        }

        internal bool TryNativeMenu(HwndSource host,string[] paths,Native.Point point,CommandItem[] commands,Action rename)
        {
            var hwnd=host.Handle;
            var list=ShellMenus.DesktopList(hwnd,point);
            if(!FileCommands || list==IntPtr.Zero)return false;
            CloseNativeMenu();
            var thread=Native.GetWindowThreadProcessId(list,out _);
            if(thread==0)return false;
            var token=new IntPtr(++serial);
            MoreMenu registration=null;
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(120)};
            HwndSourceHook hook=null;
            bool shown=false,completed=false;
            int retired=0;
            void Complete()
            {
                if(completed)return;
                completed=true;timer.Stop();
                if(!host.IsDisposed)host.RemoveHook(hook);
                registration?.Dispose();
                closeMenu=null;
            }
            hook=(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled)=>{
                if(msg!=MoreMenu.Message || msg==0 || l!=token || completed)return IntPtr.Zero;
                handled=true;
                var item=commands.FirstOrDefault(c=>c!=null && c.NativeId>=0 && c.NativeId==w.ToInt64());
                if(item==null)return IntPtr.Zero;
                Complete();
                Dispatcher.BeginInvoke(new Action(()=>{
                    if(!FileCommands || !IsLoaded || !paths.SequenceEqual(OrderedKeys().Select(k=>owner.Live[k].Path),Layout.Keys))return;
                    if(item.Children!=null)Ui.Popup(item.Children.Select(c=>Ui.Item(c.Title,c.Click)).ToArray());
                    else item.Click();
                }));
                return IntPtr.Zero;
            };
            timer.Tick+=(s,e)=>{
                if(!FileCommands || host.IsDisposed || Native.ShellList()!=list){Complete();return;}
                if(PopupVisible(thread)){shown=true;retired=0;owner.ExpectShellAction(paths);return;}
                retired++;
                // A rename requested in a native menu must edit the visible tile.
                if(retired<=4 && rename!=null && SendMessageTimeout(list,0x1018,IntPtr.Zero,IntPtr.Zero,2,100,out var edit)!=IntPtr.Zero &&
                    edit!=IntPtr.Zero && Native.IsWindow(edit))
                {
                    SendMessageTimeout(list,0x10b3,IntPtr.Zero,IntPtr.Zero,2,100,out _);
                    Complete();rename();return;
                }
                if(retired==(shown?2:10))
                {
                    // Restore shortcuts on the board after dismissing a file menu, but
                    // never take focus away from a program the user just opened.
                    if(paths.Length!=0 && !Interacting && GetForegroundWindow()==Native.GetParent(Native.GetParent(list)))
                    {SetFocus(hwnd);Focus();}
                    RefreshExplorerView();
                    owner.QueueRefresh();
                }
                // Explorer may need a moment to launch the command helper after dismissal.
                if(retired>=(shown?10:18))Complete();
            };
            host.AddHook(hook);
            closeMenu=Complete;
            bool opened=false;
            try
            {
                registration=MoreMenu.Register(token.ToInt32(),paths,commands);
                opened=ShowExplorerPopup(list,paths,point);
                if(opened && !completed){owner.ExpectShellAction(paths);timer.Start();}
                return opened;
            }
            catch(Exception ex) when(ex is COMException || ex is InvalidCastException || ex is InvalidComObjectException || ex is ArgumentException)
            {
                return false;
            }
            finally{if(!opened)Complete();}
        }
    }
}
