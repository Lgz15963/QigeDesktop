using System;
using System.Collections.Specialized;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Qige
{
    internal sealed partial class Board
    {
        readonly bool desktop;
        bool fileBusy;
        string[] outgoing;
        bool FileCommands=>desktop && !owner.Demo && !owner.Exiting;
        IntPtr Handle=>(PresentationSource.FromVisual(this) as HwndSource)?.Handle??IntPtr.Zero;

        // HashSet enumeration is not the visual order after Ctrl-clicks.
        string[] OrderedKeys()=>Model.Slots.Where(s=>selection.Contains(s.Key) && owner.Live.ContainsKey(s.Key))
            .OrderBy(s=>s.BoxId).ThenBy(s=>s.Index).Select(s=>s.Key).ToArray();
        string[] Paths(string[] keys)=>keys.Where(k=>owner.Live.TryGetValue(k,out var e) && e.Kind!=Kind.System)
            .Select(k=>owner.Live[k].Path).Distinct(Layout.Keys).ToArray();

        // Hit-test the actual tile. This respects scrolling, clipping, list view
        // and the centred margin in each group, even while Board owns capture.
        internal Entry FileTarget(Point p)
        {
            if(!FileCommands)return null;
            var hit=canvas.InputHitTest(p) as DependencyObject;
            while(hit!=null && hit!=canvas)
            {
                if(hit is Border tile && tile.Tag is Entry item)
                    return item.Kind==Kind.Folder || WindowsFiles.IsRecycleBin(item)?item:null;
                hit=VisualTreeHelper.GetParent(hit);
            }
            return null;
        }
        Rect TargetBounds(Entry entry)
        {
            var tile=tiles[entry.Key];
            var rect=tile.TransformToAncestor(canvas).TransformBounds(new Rect(tile.RenderSize));
            var box=Model.Group(Model.Find(entry.Key)?.BoxId);
            if(box!=null)
            {
                var viewer=((Grid)FindFrame(box).Child).Children.OfType<ScrollViewer>().First();
                rect.Intersect(viewer.TransformToAncestor(canvas).TransformBounds(new Rect(viewer.RenderSize)));
            }
            return rect;
        }

        void FileCommand(Action action,bool refresh=true)
        {
            if(fileBusy || owner.Exiting || owner.Demo)return;
            fileBusy=true;
            try{action();}
            catch(COMException ex) when(ex.ErrorCode==unchecked((int)0x800704C7) || ex.ErrorCode==unchecked((int)0x80004004)){}
            catch(Exception ex)
            {
                MessageBox.Show("文件操作未完成。\n"+ex.Message,"栖格桌面",MessageBoxButton.OK,MessageBoxImage.Warning);
            }
            finally
            {
                fileBusy=false;
                if(refresh)owner.RefreshAfterFileAction();
            }
        }

        internal Action<IntPtr,string[],string,bool> RunVerb=ShellMenus.InvokeVerb;
        void DeleteFiles(string[] paths,bool shift)
        {
            if(paths.Length==0)return;
            FileCommand(()=>{
                RunVerb(Handle,paths,"delete",shift);
                if(!shift)owner.FileUndoPending=true;
            });
        }
        static DataObject DragData(string[] paths)
        {
            var data=new DataObject();
            var files=new StringCollection();files.AddRange(paths);
            data.SetFileDropList(files);
            return data;
        }

        internal static DragDropKeyStates DropKeys(ModifierKeys modifiers)
        {
            var keys=DragDropKeyStates.None;
            if((modifiers&ModifierKeys.Shift)!=0)keys|=DragDropKeyStates.ShiftKey;
            if((modifiers&ModifierKeys.Control)!=0)keys|=DragDropKeyStates.ControlKey;
            if((modifiers&ModifierKeys.Alt)!=0)keys|=DragDropKeyStates.AltKey;
            return keys;
        }

        void DropFiles(string[] keys,Entry target,Point p,ModifierKeys modifiers)
        {
            if(!FileCommands || keys.Contains(target.Key,Layout.Keys))return;
            var paths=Paths(keys);
            if(paths.Length==0)return;
            if(WindowsFiles.IsRecycleBin(target)){DeleteFiles(paths,(modifiers&ModifierKeys.Shift)!=0);return;}
            if(!WindowsFiles.CanTransfer(paths,target.Path))return;
            FileCommand(()=>{
                const DragDropEffects allowed=DragDropEffects.Copy|DragDropEffects.Move|DragDropEffects.Link;
                try{ShellDrag(DragData(paths),p,DropKeys(modifiers),allowed,true,target);}
                finally{LeaveFolder();}
            });
        }

        internal bool FileKey(Key key,ModifierKeys modifiers,bool repeat)
        {
            if(EditingTitle || fileBusy || pressed!=null || rubber!=null || cancelTransform!=null || owner.Demo)return false;
            bool plain=modifiers==ModifierKeys.None;
            bool ctrl=modifiers==ModifierKeys.Control;
            if(FileCommands && ctrl && key==Key.Z && (owner.FileUndoPending || !owner.CanUndo))
            {
                if(!repeat)FileCommand(()=>{
                    if(!ShellMenus.FileUndo(Handle,true))owner.Note("Windows 当前没有可撤销的文件操作");
                    owner.FileUndoPending=false;
                });
                return true;
            }
            bool delete=key==Key.Delete && (plain || modifiers==ModifierKeys.Shift);
            if(!(ctrl && key==Key.C) && !(FileCommands && (delete || (plain && key==Key.F2) ||
                (ctrl && (key==Key.X || key==Key.V)))))return false;
            if(repeat)return true;
            var keys=OrderedKeys();
            var paths=Paths(keys);
            if(delete)DeleteFiles(paths,modifiers==ModifierKeys.Shift);
            else if(key==Key.F2)
            {
                if(keys.Length==1 && paths.Length==1)BeginFileRename(owner.Live[keys[0]]);
            }
            else if(key==Key.V)
            {
                string dest=keys.Length==1 && owner.Live[keys[0]].Kind==Kind.Folder?paths[0]:Catalog.Personal;
                FileCommand(()=>{RunVerb(Handle,new[]{dest},"paste",false);owner.FileUndoPending=true;});
            }
            else if(paths.Length>0)FileCommand(()=>RunVerb(Handle,paths,key==Key.C?"copy":"cut",false),false);
            return true;
        }

        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Native.Point point);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out Native.Point point);
        bool HandOffDrag()
        {
            if(owner.Demo || outgoing!=null)return false;
            bool alt=(Keyboard.Modifiers&ModifierKeys.Alt)!=0;
            if(!alt && (!desktop || !GetCursorPos(out var cursor) || WindowFromPoint(cursor)==Handle))return false;
            var keys=OrderedKeys();
            var paths=Paths(keys);
            if(paths.Length==0)return false;
            EndDrag();
            outgoing=keys;
            try
            {
                FileCommand(()=>{
                    var data=DragData(paths);
                    var effects=DragDropEffects.Copy|DragDropEffects.Link;
                    if(desktop)effects|=DragDropEffects.Move;
                    var result=DragDrop.DoDragDrop(this,data,effects);
                    if(desktop && (result&(DragDropEffects.Copy|DragDropEffects.Move))!=0)owner.FileUndoPending=true;
                });
            }
            finally{outgoing=null;}
            return true;
        }
    }
}
