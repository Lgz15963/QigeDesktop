using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace Qige
{
    // Read-only import of the positions maintained by Explorer. Omitted methods are
    // placeholders for the preceding COM vtable entries in ExDisp.h and ShObjIdl_core.h.
    internal static class ExplorerLayout
    {
        [ComImport, Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39")] class ShellWindows {}
        [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"),InterfaceType(ComInterfaceType.InterfaceIsDual)]
        interface IShellWindows
        {
            void Count();void Item();void NewEnum();void Register();void RegisterPending();
            void Revoke();void OnNavigate();void OnActivated();
            [PreserveSig]int FindWindowSW([In,MarshalAs(UnmanagedType.Struct)]ref object location,
                [In,MarshalAs(UnmanagedType.Struct)]ref object root,int type,out int hwnd,int flags,
                [MarshalAs(UnmanagedType.IDispatch)]out object dispatch);
        }
        [ComImport,Guid("6D5140C1-7436-11CE-8034-00AA006009FA"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IServiceProvider
        {
            void QueryService(ref Guid service,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out IShellBrowser browser);
        }
        [ComImport,Guid("000214E2-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellBrowser
        {
            void GetWindow();void ContextSensitiveHelp();void InsertMenusSB();void SetMenuSB();void RemoveMenusSB();
            void SetStatusTextSB();void EnableModelessSB();void TranslateAcceleratorSB();void BrowseObject();void GetViewStateStream();
            void GetControlWindow();void SendControlMsg();
            void QueryActiveShellView([MarshalAs(UnmanagedType.IUnknown)]out object view);
        }
        [ComImport,Guid("CDE725B0-CCC9-4519-917E-325D72FAB4CE"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFolderView
        {
            void GetCurrentViewMode();void SetCurrentViewMode();void GetFolder();
            [PreserveSig]int Item(int index,out IntPtr child);
            void ItemCount(uint flags,out int count);
            void Items();void GetSelectionMarkedItem();void GetFocusedItem();
            [PreserveSig]int GetItemPosition(IntPtr child,out Native.Point point);
            [PreserveSig]int GetSpacing(ref Native.Point point);
        }
        [DllImport("shell32.dll")]static extern int SHGetNameFromIDList(IntPtr pidl,uint mode,out IntPtr name);
        static void Release(object instance){if(instance!=null && Marshal.IsComObject(instance))Marshal.ReleaseComObject(instance);}
        internal sealed class Result
        {
            public Layout Layout;
            public int Placed,Recognized,Total,StepX,StepY;
        }
        internal static T WithDesktopView<T>(Func<object,T> read) where T:class
        {
            object windows=null,dispatch=null,view=null;
            IShellBrowser browser=null;
            try
            {
                windows=new ShellWindows();
                object location=0,root=null;
                if(((IShellWindows)windows).FindWindowSW(ref location,ref root,8,out _,1,out dispatch)!=0)return null;
                var service=new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837");
                var iid=typeof(IShellBrowser).GUID;
                ((IServiceProvider)dispatch).QueryService(ref service,ref iid,out browser);
                browser.QueryActiveShellView(out view);
                return read(view);
            }
            finally {Release(view);Release(browser);Release(dispatch);Release(windows);}
        }
        // Read the current Explorer view, including its icon size. No item enumeration.
        internal static IconSpacing ReadSpacing()
        {
            try
            {
                return WithDesktopView<IconSpacing>(view=>{
                    var point=new Native.Point();
                    if(((IFolderView)view).GetSpacing(ref point)<0 || point.X<16 || point.Y<16)return null;
                    return new IconSpacing{Horizontal=point.X,Vertical=point.Y};
                });
            }
            catch(COMException){return null;}
            catch(InvalidCastException){return null;}
            catch(InvalidComObjectException){return null;}
        }
        internal static Result Capture(MonitorArea area,IEnumerable<Entry> live)
        {
            var origin=new Native.Point{X=area.X,Y=area.Y};
            var handle=Native.ShellList();
            if(handle==IntPtr.Zero || !Native.ScreenToClient(handle,ref origin))return null;
            return WithDesktopView<Result>(view=>{
                var folder=(IFolderView)view;
                folder.ItemCount(2,out int total);
                var step=new Native.Point();
                if(folder.GetSpacing(ref step)<0 || step.X<16 || step.Y<16)return null;
                var result=new Result{StepX=step.X,StepY=step.Y,Total=total};
                var model=result.Layout=Layout.Create((area.Width/step.X)*88,(area.Height/step.Y)*94);
                model.CellWidth=Math.Max(66,Math.Min(128,94.0*model.Rows*area.Width/model.Columns/area.Height));
                var byPath=live.GroupBy(e=>e.Path,Layout.Keys).ToDictionary(g=>g.Key,g=>g.First(),Layout.Keys);
                var occupied=new HashSet<int>();
                for(int i=0;i<total;i++)
                {
                    if(folder.Item(i,out var child)!=0 || child==IntPtr.Zero)continue;
                    var name=IntPtr.Zero;
                    try
                    {
                        if(folder.GetItemPosition(child,out var point)<0 ||
                            SHGetNameFromIDList(child,0x80028000,out name)<0 || name==IntPtr.Zero) continue;
                        string id=Marshal.PtrToStringUni(name);
                        if(id.StartsWith("::",StringComparison.Ordinal))id="shell:"+id;
                        if(!byPath.TryGetValue(id,out var match) || model.Find(match.Key)!=null)continue;
                        result.Recognized++;
                        int x=point.X-origin.X+step.X/3,y=point.Y-origin.Y+step.Y/3;
                        if(x<0 || y<0 || x>=area.Width || y>=area.Height)continue;
                        int col=Math.Min(model.Columns-1,x/step.X),row=Math.Min(model.Rows-1,y/step.Y);
                        int idx=model.At(col,row);
                        if(occupied.Add(idx))model.Slots.Add(new Slot{Key=match.Key,Index=idx});
                    }
                    finally
                    {
                        Marshal.FreeCoTaskMem(child);
                        if(name!=IntPtr.Zero)Marshal.FreeCoTaskMem(name);
                    }
                }
                result.Placed=model.Slots.Count;
                model.Reconcile(live);
                model.Validate();
                return result;
            });
        }
    }
}
