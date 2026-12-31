using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace Qige
{
    // Explorer owns its positions. Use the desktop view for menu selections and icon size.
    // Omitted methods are placeholders for COM entries in ExDisp.h and ShObjIdl_core.h.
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
        [StructLayout(LayoutKind.Sequential,Pack=4)]
        struct SortColumn { public Guid Format; public uint Property; public int Direction; }
        [ComImport,Guid("1AF3A467-214F-4298-908E-06B03E0B39F9"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFolderView2
        {
            void GetCurrentViewMode();void SetCurrentViewMode();void GetFolder();
            [PreserveSig]int Item(int index,out IntPtr child);
            void ItemCount(uint flags,out int count);
            void Items();void GetSelectionMarkedItem();void GetFocusedItem();
            [PreserveSig]int GetItemPosition(IntPtr child,out Native.Point point);
            [PreserveSig]int GetSpacing(ref Native.Point point);
            void GetDefaultSpacing();void GetAutoArrange();
            void SelectItem(int index,uint flags);
            void SelectAndPositionItems();void SetGroupBy();void GetGroupBy();void SetViewProperty();void GetViewProperty();
            void SetTileViewProperties();void SetExtendedTileViewProperties();void SetText();void SetCurrentFolderFlags();
            void GetCurrentFolderFlags(out uint flags);
            [PreserveSig]int GetSortColumnCount(out int count);
            void SetSortColumns();
            [PreserveSig]int GetSortColumns(out SortColumn column,int count);
            void GetItem();void GetVisibleItem();
            [PreserveSig]int GetSelectedItem(int previous,out int index);
            void GetSelection();void GetSelectionState();void InvokeVerbOnSelection();
            void SetViewModeAndIconSize(int mode,int size);
            void GetViewModeAndIconSize(out int mode,out int size);
        }
        [DllImport("shell32.dll")]static extern int SHGetNameFromIDList(IntPtr pidl,uint mode,out IntPtr name);
        static void Release(object instance){if(instance!=null && Marshal.IsComObject(instance))Marshal.ReleaseComObject(instance);}
        internal sealed class Result
        {
            public Layout Layout;
            public int Placed,Recognized,Total,StepX,StepY;
        }
        internal static T WithDesktopView<T>(Func<object,T> read)
        {
            object windows=null,dispatch=null,view=null;
            IShellBrowser browser=null;
            try
            {
                windows=new ShellWindows();
                object location=0,root=null;
                if(((IShellWindows)windows).FindWindowSW(ref location,ref root,8,out _,1,out dispatch)!=0)return default(T);
                var service=new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837");
                var iid=typeof(IShellBrowser).GUID;
                ((IServiceProvider)dispatch).QueryService(ref service,ref iid,out browser);
                browser.QueryActiveShellView(out view);
                return read(view);
            }
            finally {Release(view);Release(browser);Release(dispatch);Release(windows);}
        }
        internal sealed class ViewState
        {
            internal IconSpacing Spacing;
            internal int Size=48;
            internal bool Hidden,Auto,Align=true;
            internal string Sort;
        }
        // No file enumeration during a settings check.
        internal static IconSpacing ReadSpacing()=>ReadView()?.Spacing;
        internal static bool SetIconSize(int size)
        {
            if(size<16 || size>256)return false;
            try
            {
                return WithDesktopView(view=>{
                    var folder=(IFolderView2)view;
                    folder.GetViewModeAndIconSize(out int mode,out int previous);
                    if(size!=previous)folder.SetViewModeAndIconSize(mode,size);
                    return true;
                });
            }
            catch(COMException){return false;}
            catch(InvalidCastException){return false;}
            catch(InvalidComObjectException){return false;}
        }
        internal static ViewState ReadView()
        {
            try
            {
                return WithDesktopView<ViewState>(view=>{
                    var point=new Native.Point();
                    var folder=(IFolderView2)view;
                    if(folder.GetSpacing(ref point)<0 || point.X<16 || point.Y<16)return null;
                    folder.GetCurrentFolderFlags(out uint flags);
                    folder.GetViewModeAndIconSize(out _,out int size);
                    string sort=folder.GetSortColumnCount(out int count)>=0 && count>0 &&
                        folder.GetSortColumns(out var col,1)>=0?col.Format+"/"+col.Property+"/"+col.Direction:null;
                    return new ViewState{
                        Size=size>=16 && size<=256?size:48,Sort=sort,Hidden=(flags&0x1000)!=0 || Rescue.IconsHiddenByChoice(),
                        Auto=(flags&1)!=0,Align=(flags&4)!=0,
                        Spacing=new IconSpacing{Horizontal=point.X,Vertical=point.Y}};
                });
            }
            catch(COMException){return null;}
            catch(InvalidCastException){return null;}
            catch(InvalidComObjectException){return null;}
        }
        static string ParsingName(IFolderView2 folder,int index)
        {
            if(folder.Item(index,out var child)!=0 || child==IntPtr.Zero)return null;
            try
            {
                if(SHGetNameFromIDList(child,0x80028000,out var value)<0 || value==IntPtr.Zero)return null;
                try
                {
                    string path=Marshal.PtrToStringUni(value);
                    return path.StartsWith("::",StringComparison.Ordinal)?"shell:"+path:path;
                }
                finally {Marshal.FreeCoTaskMem(value);}
            }
            finally {Marshal.FreeCoTaskMem(child);}
        }
        internal static string[] OrderedPaths()=>WithDesktopView(view=>{
            var folder=(IFolderView2)view;
            folder.ItemCount(2,out int total);
            return Enumerable.Range(0,total).Select(i=>ParsingName(folder,i)).Where(s=>s!=null).ToArray();
        });
        internal static bool SelectForMenu(string[] paths)
        {
            const uint select=1,clear=4,focus=16,noFocus=0x40000000;
            return WithDesktopView(view=>{
                var folder=(IFolderView2)view;
                if(paths.Length==0)
                {
                    folder.ItemCount(1,out int selected);
                    if(selected!=0)folder.SelectItem(0,noFocus|clear);
                    folder.ItemCount(1,out selected);
                    return selected==0;
                }
                var wanted=new HashSet<string>(paths,Layout.Keys);
                if(wanted.Count!=paths.Length || wanted.Contains(null))return false;
                var indices=new Dictionary<string,int>(Layout.Keys);
                folder.ItemCount(2,out int count);
                for(int i=0;i<count && indices.Count<wanted.Count;i++)
                {
                    string path=ParsingName(folder,i);
                    if(path!=null && wanted.Contains(path))indices[path]=i;
                }
                if(indices.Count!=wanted.Count)return false;
                for(int i=0;i<paths.Length;i++)
                    folder.SelectItem(indices[paths[i]],select|(i==0?clear|focus:noFocus));
                // Index numbers can change during a file watcher refresh. Verify every
                // actual selected item, including public shortcuts, before dispatch.
                folder.ItemCount(1,out int actual);
                if(actual!=paths.Length)return false;
                int last=-1;
                for(int i=0;i<actual;i++)
                {
                    if(folder.GetSelectedItem(last,out var index)!=0 || index<0 ||
                        !wanted.Remove(ParsingName(folder,index)))return false;
                    last=index;
                }
                return wanted.Count==0;
            });
        }
        internal static Result Capture(MonitorArea area,IEnumerable<Entry> live,ViewState settings=null)
        {
            var origin=new Native.Point{X=area.X,Y=area.Y};
            var handle=Native.ShellList();
            if(handle==IntPtr.Zero || !Native.ScreenToClient(handle,ref origin))return null;
            return WithDesktopView<Result>(view=>{
                var folder=(IFolderView2)view;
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
                        int x=point.X-origin.X,y=point.Y-origin.Y;
                        if(x<0 || y<0 || x>=area.Width || y>=area.Height)continue;
                        int col=Math.Min(model.Columns-1,(x+step.X/3)/step.X),row=Math.Min(model.Rows-1,(y+step.Y/3)/step.Y);
                        int idx=model.At(col,row);
                        if(!occupied.Add(idx))continue;
                        var slot=new Slot{Key=match.Key,Index=idx};
                        if(settings!=null && !settings.Auto && !settings.Align)
                        {
                            slot.OffsetX=Math.Min(1,(double)x/step.X-col);
                            slot.OffsetY=Math.Min(1,(double)y/step.Y-row);
                        }
                        model.Slots.Add(slot);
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
