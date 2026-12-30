using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Qige
{
    // The shell owns collision prompts, elevation and undo history.
    internal static partial class WindowsFiles
    {
        [ComImport,Guid("3AD05575-8857-4850-9277-11B85BDB8E09")]class FileOperation {}
        [ComImport,Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface IShellItem
        {
            void BindToHandler(IntPtr context,ref Guid handler,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out IDropTarget target);
            void GetParent();
            [PreserveSig]int GetDisplayName(uint kind,[MarshalAs(UnmanagedType.LPWStr)]out string name);
        }
        [ComImport,Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileOperation
        {
            void Advise();void Unadvise();
            void SetOperationFlags(uint flags);
            void SetProgressMessage();void SetProgressDialog();void SetProperties();
            void SetOwnerWindow(IntPtr hwnd);
            void ApplyPropertiesToItem();void ApplyPropertiesToItems();
            void RenameItem(IShellItem item,[MarshalAs(UnmanagedType.LPWStr)]string name,IntPtr sink);
            void RenameItems();
            void MoveItem(IShellItem source,IShellItem folder,IntPtr name,ITransferSink progress);
            void MoveItems();
            void CopyItem(IShellItem source,IShellItem folder,IntPtr name,ITransferSink progress);
            void CopyItems();
            void DeleteItem();void DeleteItems();void NewItem();
            void PerformOperations();
            [return:MarshalAs(UnmanagedType.Bool)]bool GetAnyOperationsAborted();
        }
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,PreserveSig=false)]
        static extern void SHCreateItemFromParsingName(string name,IntPtr context,ref Guid iid,out IShellItem item);

        internal static IShellItem ShellItem(string path)
        {
            var id=typeof(IShellItem).GUID;
            SHCreateItemFromParsingName(path,IntPtr.Zero,ref id,out var item);
            return item;
        }
        internal static bool IsRecycleBin(Entry entry)=>entry?.Kind==Kind.System &&
            Layout.Keys.Equals(entry.Key,"shell:{645FF040-5081-101B-9F08-00AA002F954E}");

        internal static bool CanTransfer(IEnumerable<string> paths,string destination)
        {
            string folder=Path.GetFullPath(destination).TrimEnd('\\')+"\\";
            return !paths.Any(path=>folder.StartsWith(Path.GetFullPath(path).TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase));
        }

        internal static string NewName(Entry entry,string input)
        {
            string name=input.Trim();
            if(name.Length==0 || name.EndsWith(".") || name.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
                throw new ArgumentException("请使用有效的文件名。");
            string ext=Path.GetExtension(entry.Path);
            if((Layout.Keys.Equals(ext,".lnk") || Layout.Keys.Equals(ext,".url")) && entry.Kind!=Kind.Folder &&
               !name.EndsWith(ext,StringComparison.OrdinalIgnoreCase))name+=ext;
            string full=Path.Combine(Path.GetDirectoryName(entry.Path),name);
            if(!Layout.Keys.Equals(full,entry.Path) && (File.Exists(full) || Directory.Exists(full)))
                throw new IOException("已有同名文件或文件夹，请换一个名称。");
            return name;
        }

        internal static bool Rename(IntPtr hwnd,string path,string name)
        {
            if(string.IsNullOrEmpty(name) || Path.GetFileName(name)!=name || name=="." || name=="..")
                throw new ArgumentException("请使用有效的文件名。");

            const uint AllowUndo=0x40,AddUndoRecord=0x20000000;
            var operation=(IFileOperation)new FileOperation();
            IShellItem item=null;
            try
            {
                operation.SetOperationFlags(AllowUndo|AddUndoRecord);
                if(hwnd!=IntPtr.Zero)operation.SetOwnerWindow(hwnd);
                item=ShellItem(path);
                operation.RenameItem(item,name,IntPtr.Zero);
                operation.PerformOperations();
                return !operation.GetAnyOperationsAborted();
            }
            finally
            {
                if(item!=null)Marshal.ReleaseComObject(item);
                Marshal.ReleaseComObject(operation);
            }
        }
    }
}
