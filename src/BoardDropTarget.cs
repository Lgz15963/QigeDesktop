using System;
using System.Runtime.InteropServices;
using System.Windows;
using ComData=System.Runtime.InteropServices.ComTypes.IDataObject;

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
            string folder=target?.Path??Catalog.Personal;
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
                if(result>=0 && effect!=0)owner.FileUndoPending=true;
            }
            return result<0?DragDropEffects.None:(DragDropEffects)effect;
        }
        void DesktopDrag(DragEventArgs e,bool drop)
        {
            if(!FileCommands)return;
            e.Handled=true;e.Effects=DragDropEffects.None;
            if(EditingTitle)return;
            try
            {
                var point=e.GetPosition(canvas);
                var target=FileTarget(point);
                if(outgoing!=null && target==null)
                {
                    // The pointer crossed another window, then came back to our own surface.
                    bool copy=(e.KeyStates&DragDropKeyStates.ControlKey)!=0;
                    e.Effects=e.AllowedEffects&(copy?DragDropEffects.Copy:DragDropEffects.Move);
                    var items=outgoing;
                    if(drop && e.Effects!=DragDropEffects.None)
                        Dispatcher.BeginInvoke(new Action(()=>PlaceIcons(items,point)));
                    return;
                }
                if(e.Data is ComData data && e.Data.GetDataPresent(DataFormats.FileDrop,false))
                    e.Effects=ShellDrag(data,point,e.KeyStates,e.AllowedEffects,drop,target);
            }
            catch(Exception ex){LeaveFolder();if(drop)Storage.Log(ex);}
        }
    }
}
