using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Qige
{
    // Request the active desktop view first. A namespace-only menu can lack View and Sort.
    internal static class ShellMenus
    {
        [ComImport,Guid("000214E3-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellView
        {
            void GetWindow();void ContextSensitiveHelp();void TranslateAccelerator();void EnableModeless();
            void UIActivate();void Refresh();void CreateViewWindow();void DestroyViewWindow();
            void GetCurrentInfo();void AddPropertySheetPages();void SaveViewState();void SelectItem();
            void GetItemObject(uint scope,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out IContextMenu obj);
        }
        [ComImport,Guid("000214F4-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IContextMenu2
        {
            void QueryContextMenu();void InvokeCommand();void GetCommandString();
            [PreserveSig]int HandleMenuMsg(uint msg,IntPtr wp,IntPtr lp);
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Command
        {
            public int cbSize,mask;
            public IntPtr hwnd,verb,parameters,directory;
            public int show,hotKey;
            public IntPtr icon;
        }
        [ComImport,Guid("000214E6-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellFolder
        {
            void ParseDisplayName();void EnumObjects();void BindToObject();void BindToStorage();void CompareIDs();
            void CreateViewObject(IntPtr owner,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out IContextMenu menu);
        }
        [ComImport,Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemArray
        {
            void BindToHandler(IntPtr ctx,ref Guid handler,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out IContextMenu menu);
        }
        [ComImport,Guid("000214E4-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IContextMenu
        {
            [PreserveSig]int QueryContextMenu(IntPtr menu,uint position,uint first,uint last,uint flags);
            void InvokeCommand(ref Command info);
            void GetCommandString();
        }
        [ComImport,Guid("BCFCE0A0-EC17-11D0-8D10-00A0C90F2719"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IContextMenu3
        {
            void QueryContextMenu();void InvokeCommand();void GetCommandString();void HandleMenuMsg();
            [PreserveSig]int HandleMenuMsg2(uint msg,IntPtr w,IntPtr l,out IntPtr result);
        }
        [DllImport("shell32.dll",PreserveSig=false)]static extern void SHGetDesktopFolder(out IShellFolder folder);
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,PreserveSig=false)]static extern void SHParseDisplayName(string name,IntPtr bc,out IntPtr pidl,uint flags,out uint attrs);
        [DllImport("shell32.dll",PreserveSig=false)]static extern void SHCreateShellItemArrayFromIDLists(uint count,[In]IntPtr[] pidls,out IShellItemArray items);
        [DllImport("user32.dll")]static extern IntPtr CreatePopupMenu();
        [DllImport("user32.dll")]static extern bool DestroyMenu(IntPtr menu);
        [DllImport("user32.dll")]static extern int GetMenuItemID(IntPtr menu,int index);
        [DllImport("user32.dll")]static extern uint GetMenuState(IntPtr menu,uint id,uint flags);
        [DllImport("user32.dll")]static extern bool GetCursorPos(out Native.Point point);
        [DllImport("user32.dll")]static extern int TrackPopupMenu(IntPtr menu,int flags,int x,int y,int reserved,IntPtr hwnd,IntPtr rect);

        static IContextMenu Context(IntPtr hwnd,string[] files)
        {
            var iid=typeof(IContextMenu).GUID;
            if(files.Length==0)
            {
                SHGetDesktopFolder(out var folder);
                try {folder.CreateViewObject(hwnd,ref iid,out var menu);return menu;}
                finally {Marshal.ReleaseComObject(folder);}
            }
            var pidls=new IntPtr[files.Length];
            IShellItemArray items=null;
            try
            {
                for(int i=0;i<files.Length;i++)
                    SHParseDisplayName(files[i],IntPtr.Zero,out pidls[i],0,out _);
                SHCreateShellItemArrayFromIDLists((uint)files.Length,pidls,out items);
                var handler=new Guid("3981E225-F559-11D3-8E3A-00C04F6837D5");
                items.BindToHandler(IntPtr.Zero,ref handler,ref iid,out var menu);
                return menu;
            }
            finally
            {
                if(items!=null)Marshal.ReleaseComObject(items);
                foreach(var pidl in pidls)if(pidl!=IntPtr.Zero)Marshal.FreeCoTaskMem(pidl);
            }
        }
        static IContextMenu DesktopMenu()=>ExplorerLayout.WithDesktopView<IContextMenu>(v=>{
            var iid=typeof(IContextMenu).GUID;
            ((IShellView)v).GetItemObject(0,ref iid,out var ctx);return ctx;
        });

        // Use the same enabled Ctrl+Z command shown by the Windows desktop.
        // Never substitute a layout undo when Explorer has no file undo available.
        internal static bool FileUndo(IntPtr hwnd,bool execute)
        {
            var handler=DesktopMenu();
            if(handler==null)return false;
            var menu=CreatePopupMenu();
            try
            {
                Marshal.ThrowExceptionForHR(handler.QueryContextMenu(menu,0,1,0x7fff,0));
                var labels=NativeMenu.Titles(menu);
                for(int i=0;i<labels.Length;i++)
                {
                    if(!labels[i].EndsWith("\tCtrl+Z",StringComparison.OrdinalIgnoreCase))continue;
                    int id=GetMenuItemID(menu,i);
                    if(id<=0 || id>0x7fff || (GetMenuState(menu,(uint)id,0)&3)!=0)continue;
                    if(execute)
                    {
                        var cmd=new Command{cbSize=Marshal.SizeOf(typeof(Command)),hwnd=hwnd,verb=new IntPtr(id-1),show=1};
                        handler.InvokeCommand(ref cmd);
                    }
                    return true;
                }
                return false;
            }
            finally{DestroyMenu(menu);Marshal.ReleaseComObject(handler);}
        }
        // Run Explorer's verbs on exactly these items. Do not suppress confirmation
        // or force recycling: Explorer owns the user's deletion and clipboard settings.
        internal static void InvokeVerb(IntPtr hwnd,string[] paths,string verb,bool shift=false)
        {
            if(paths.Length==0)return;
            const int ShiftDown=0x10000000; // CMIC_MASK_SHIFT_DOWN
            var handler=Context(hwnd,paths);
            IntPtr name=IntPtr.Zero;
            try
            {
                // A canonical verb does not need numeric menu IDs. Avoid creating
                // a popup and loading every third-party menu item for a keystroke.
                name=Marshal.StringToHGlobalAnsi(verb);
                var cmd=new Command{cbSize=Marshal.SizeOf(typeof(Command)),hwnd=hwnd,verb=name,show=1,mask=shift?ShiftDown:0};
                handler.InvokeCommand(ref cmd);
            }
            finally
            {
                if(name!=IntPtr.Zero)Marshal.FreeHGlobal(name);
                Marshal.ReleaseComObject(handler);
            }
        }
        internal static int Populate(HwndSource source,string[] paths,bool show,CommandItem[] commands=null,Action<IntPtr> inspect=null,bool extendedVerbs=false)
        {
            IContextMenu handler=null;
            var menu=CreatePopupMenu();
            HwndSourceHook hook=null;
            var extension=new NativeMenu(source.CompositionTarget.TransformToDevice.M11);
            try
            {
                uint flags=extendedVerbs?0x100u:0;
                int result=-1;
                if(paths.Length==0)
                {
                    try
                    {
                        handler=DesktopMenu();
                        if(handler!=null)result=handler.QueryContextMenu(menu,0,1,0x7fff,flags);
                    }
                    catch(COMException){}catch(InvalidCastException){}
                }
                if(result<0 || NativeMenu.GetMenuItemCount(menu)==0)
                {
                    if(handler!=null){Marshal.ReleaseComObject(handler);handler=null;}
                    DestroyMenu(menu);menu=CreatePopupMenu();
                    handler=Context(source.Handle,paths);
                    result=handler.QueryContextMenu(menu,0,1,0x7fff,flags);
                }
                Marshal.ThrowExceptionForHR(result);
                extension.Add(menu,commands,paths.Length==0);
                inspect?.Invoke(menu);
                if(!show)return result&0xffff;
                var extended=handler as IContextMenu3;
                var secondary=handler as IContextMenu2;
                if(extended!=null || secondary!=null)
                {
                    hook=(IntPtr hwnd,int message,IntPtr wp,IntPtr lp,ref bool handled)=>{
                        if(message==0x117 && extension.Menus.Contains(wp))return IntPtr.Zero;
                        if(message==0x117 || message==0x2b || message==0x2c || message==0x120)
                        {
                            if(extended!=null && extended.HandleMenuMsg2((uint)message,wp,lp,out var value)==0)
                            {handled=true;return value;}
                            if(extended==null && secondary.HandleMenuMsg((uint)message,wp,lp)==0)handled=true;
                        }
                        return IntPtr.Zero;
                    };
                    source.AddHook(hook);
                }
                GetCursorPos(out var pos);
                Native.SetForegroundWindow(source.Handle);
                int id=TrackPopupMenu(menu,0x102,pos.X,pos.Y,0,source.Handle,IntPtr.Zero);
                if(extension.Actions.TryGetValue(id,out var run))source.Dispatcher.BeginInvoke(run);
                else if(id>0 && id<=0x7fff)
                {
                    var cmd=new Command{cbSize=Marshal.SizeOf(typeof(Command)),hwnd=source.Handle,verb=new IntPtr(id-1),show=1};
                    handler.InvokeCommand(ref cmd);
                }
                return id;
            }
            finally
            {
                if(hook!=null && !source.IsDisposed)source.RemoveHook(hook);
                DestroyMenu(menu);extension.Dispose();
                if(handler!=null)Marshal.ReleaseComObject(handler);
            }
        }
        internal static void Show(FrameworkElement source,string[] paths,CommandItem[] options)
        {
            bool more=(System.Windows.Input.Keyboard.Modifiers&System.Windows.Input.ModifierKeys.Shift)!=0;
            source.Dispatcher.BeginInvoke(new Action(()=>{
                if(!(PresentationSource.FromVisual(source) is HwndSource host) || host.IsDisposed)return;
                try {Populate(host,paths,true,options,null,more);}
                catch(COMException ex) when(ex.ErrorCode==unchecked((int)0x800704C7)){}
                catch(Exception e){MessageBox.Show("无法打开 Windows 菜单。\n"+e.Message,"栖格桌面");}
            }));
        }
    }
}
