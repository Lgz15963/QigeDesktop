using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using ComData=System.Runtime.InteropServices.ComTypes.IDataObject;
using Com=System.Runtime.InteropServices.ComTypes;

namespace Qige
{
    [ComImport,Guid("00000122-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IDropTarget
    {
        [PreserveSig]int DragEnter(ComData data,uint keys,Native.Point screen,ref uint effect);
        [PreserveSig]int DragOver(uint keys,Native.Point screen,ref uint effect);
        [PreserveSig]int DragLeave();
        [PreserveSig]int Drop(ComData data,uint keys,Native.Point screen,ref uint effect);
    }

    internal sealed partial class Board
    {
        // WPF owns registration of the HWND. Keep the original OLE object alive so
        // Explorer can negotiate effects, handle conflicts and complete the move.
        IDropTarget shellTarget;
        string shellPath;
        bool rightDrag,returnedToBoard;
        void LeaveFolder(bool leave=true)
        {
            var old=shellTarget;shellTarget=null;shellPath=null;
            if(old==null)return;
            try{if(leave)old.DragLeave();}
            catch(COMException){}
            finally{Marshal.ReleaseComObject(old);}
        }
        static IDropTarget ForFolder(string folder)
        {
            var item=WindowsFiles.ShellItem(folder);
            try
            {
                var handler=new Guid("3981E225-F559-11D3-8E3A-00C04F6837D5");
                var iid=typeof(IDropTarget).GUID;
                item.BindToHandler(IntPtr.Zero,ref handler,ref iid,out var target);
                return target;
            }
            finally{Marshal.ReleaseComObject(item);}
        }

        internal DragDropEffects ShellDrag(ComData data,Point point,DragDropKeyStates state,DragDropEffects allowed,bool drop,Entry target=null)
        {
            var screen=canvas.PointToScreen(point);
            var pos=new Native.Point{X=(int)screen.X,Y=(int)screen.Y};
            if(target==null)target=FileTarget(point);
            string folder=target==null?Catalog.Personal:WindowsFiles.FolderPath(target);
            if(string.IsNullOrEmpty(folder)){LeaveFolder();return DragDropEffects.None;}
            uint effect=unchecked((uint)allowed),keys=(uint)state;
            bool entered=shellTarget!=null && Layout.Keys.Equals(shellPath,folder);
            if(!entered)
            {
                LeaveFolder();
                shellTarget=ForFolder(folder);shellPath=folder;
            }
            int result=entered?shellTarget.DragOver(keys,pos,ref effect):
                shellTarget.DragEnter(data,drop?keys|(uint)DragDropKeyStates.LeftMouseButton:keys,pos,ref effect);
            if(result<0 || effect==0){LeaveFolder();return DragDropEffects.None;}
            if(drop)
            {
                effect=unchecked((uint)allowed);
                try{result=shellTarget.Drop(data,keys,pos,ref effect);}
                finally{LeaveFolder(false);owner.RefreshAfterFileAction();}
                if(result>=0 && effect!=0)owner.RecordFileAction();
            }
            return result<0?DragDropEffects.None:(DragDropEffects)effect;
        }
        [DllImport("kernel32.dll")]static extern IntPtr GlobalAlloc(uint flags,UIntPtr bytes);
        [DllImport("kernel32.dll")]static extern IntPtr GlobalFree(IntPtr handle);
        static void SourceKeepsFiles(ComData data)
        {
            // The target has already performed the move. Returning MOVE could
            // make an external source delete skipped items from a partial drop.
            // CFSTR_PERFORMEDDROPEFFECT = DROPEFFECT_NONE (optimized move).
            var memory=GlobalAlloc(0x42,(UIntPtr)4); // movable zeroed DWORD
            if(memory==IntPtr.Zero)return;
            try
            {
                var format=new Com.FORMATETC{
                    cfFormat=unchecked((short)DataFormats.GetDataFormat("Performed DropEffect").Id),
                    tymed=Com.TYMED.TYMED_HGLOBAL,dwAspect=Com.DVASPECT.DVASPECT_CONTENT,lindex=-1};
                var medium=new Com.STGMEDIUM{tymed=format.tymed,unionmember=memory};
                data.SetData(ref format,ref medium,false);
            }
            catch(Exception ex) when(ex is COMException || ex is NotSupportedException || ex is NotImplementedException){}
            finally{GlobalFree(memory);}
        }
        internal static bool StandardGroupDrop(DragDropKeyStates state,DragDropEffects allowed,bool right)
        {
            const DragDropKeyStates link=DragDropKeyStates.ControlKey|DragDropKeyStates.ShiftKey;
            return !right && (state&(DragDropKeyStates.AltKey|DragDropKeyStates.RightMouseButton))==0 &&
                (state&link)!=link && (allowed&(DragDropEffects.Copy|DragDropEffects.Move))!=0;
        }
        DragDropEffects DropInGroup(DragEventArgs e,ComData data,Point point,Box box,bool drop)
        {
            // Ask the real desktop target for the effect. Only read CF_HDROP
            // at drop time, not on every pointer move or before a cloud download.
            var state=e.KeyStates|DragDropKeyStates.LeftMouseButton;
            var effect=ShellDrag(data,point,state,e.AllowedEffects,false);
            if(!drop)
            {
                // Explorer can reject a move to the same directory, although
                // regrouping a desktop item is still allowed.
                if(effect==DragDropEffects.None)
                    return (e.AllowedEffects&DragDropEffects.Move)!=0?DragDropEffects.Move:e.AllowedEffects&DragDropEffects.Copy;
                return effect;
            }
            if(!(e.Data.GetData(DataFormats.FileDrop,false) is string[] paths))
            {LeaveFolder();return DragDropEffects.None;}
            var transfer=new WindowsFiles.GroupTransfer(paths,Catalog.Personal,Catalog.Shared);
            if(transfer.CanDrop && transfer.NeedsTransfer && (effect&DragDropEffects.Link)!=0)
                return ShellDrag(data,point,e.KeyStates,e.AllowedEffects,true);
            LeaveFolder();
            if(!transfer.CanDrop)return DragDropEffects.None;
            int? index=targets.TryGetValue(box.Id,out var locate)?locate(point):null;
            bool move=(effect&DragDropEffects.Move)!=0;
            if(transfer.NeedsTransfer)
            {
                if(!move && (effect&DragDropEffects.Copy)==0)return DragDropEffects.None;
                FileCommand(()=>transfer.Run(Handle,move),false);
            }
            if(move || !transfer.NeedsTransfer)SourceKeepsFiles(data);
            string[] accepted=transfer.Accepted;
            if(accepted.Length==0)return DragDropEffects.None;
            scroll.Remove(box.Id);
            owner.AcceptDrop(accepted,box.Id,index,transfer.Transferred);
            // Never instruct the drag source to delete files after a move or
            // a layout-only drop, even if it ignores CFSTR_PERFORMEDDROPEFFECT.
            return move || !transfer.NeedsTransfer?DragDropEffects.None:DragDropEffects.Copy;
        }
        void DesktopDrag(DragEventArgs e,bool drop)
        {
            if(!FileCommands)return;
            e.Handled=true;e.Effects=DragDropEffects.None;
            // The source and the target are now this same Board. Only the
            // target knows whether a file operation occurred or just a regroup.
            if(drop && outgoing!=null)returnedToBoard=true;
            if(EditingTitle || (drop && !AreaStable())){LeaveFolder();return;}
            if(e.RoutedEvent==DragDrop.PreviewDragEnterEvent)
                rightDrag=(e.KeyStates&DragDropKeyStates.RightMouseButton)!=0;
            try
            {
                var point=e.GetPosition(canvas);
                var target=FileTarget(point);
                if(outgoing!=null && target==null)
                {
                    LeaveFolder();
                    // The pointer crossed another window, then came back to our own surface.
                    bool copy=(e.KeyStates&DragDropKeyStates.ControlKey)!=0;
                    e.Effects=e.AllowedEffects&(copy?DragDropEffects.Copy:DragDropEffects.Move);
                    var items=outgoing;
                    if(drop && e.Effects!=DragDropEffects.None)
                    {
                        var area=owner.Area;
                        Dispatcher.BeginInvoke(new Action(()=>{
                            if(owner.Area.Equals(area) && AreaStable() && IsLoaded)PlaceIcons(items,point);
                        }));
                    }
                    return;
                }
                if(!(e.Data is ComData data) || !e.Data.GetDataPresent(DataFormats.FileDrop,false))
                {LeaveFolder();return;}
                if(target!=null && outgoing!=null && outgoing.Contains(target.Key,Layout.Keys)){LeaveFolder();return;}
                if(target!=null && !WindowsFiles.IsRecycleBin(target))
                {
                    if(drop)
                    {
                        var destination=WindowsFiles.FolderPath(target);
                        if(string.IsNullOrEmpty(destination) || !(e.Data.GetData(DataFormats.FileDrop,false) is string[] sources) ||
                            sources.Length==0 || !WindowsFiles.CanTransfer(sources,destination))
                        {LeaveFolder();return;}
                    }
                }
                var group=target==null?BoxAt(point):null;
                e.Effects=group!=null && StandardGroupDrop(e.KeyStates,e.AllowedEffects,rightDrag)
                    ?DropInGroup(e,data,point,group,drop)
                    :ShellDrag(data,point,e.KeyStates,e.AllowedEffects,drop,target);
                if(drop && outgoing!=null && e.Effects==DragDropEffects.None)owner.ExpectShellAction(Paths(outgoing));
            }
            catch(Exception ex){LeaveFolder();if(drop)Storage.Log(ex);}
            finally{if(drop)rightDrag=false;}
        }
    }
}
