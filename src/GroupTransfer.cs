using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Qige
{
    internal static partial class WindowsFiles
    {
        // IFileOperation's per-item sink reports the *actual* destination after
        // Explorer resolves a collision. Never guess it from a directory diff.
        [ComImport,Guid("04B0F1A7-9490-44BC-96E1-4296A31252E2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        internal interface ITransferSink
        {
            void StartOperations();
            void FinishOperations(int result);
            void PreRenameItem(uint flags,IntPtr item,IntPtr name);
            void PostRenameItem(uint flags,IntPtr item,IntPtr name,int result,IntPtr created);
            void PreMoveItem(uint flags,IntPtr item,IntPtr folder,IntPtr name);
            void PostMoveItem(uint flags,IntPtr item,IntPtr folder,IntPtr name,int result,IShellItem created);
            void PreCopyItem(uint flags,IntPtr item,IntPtr folder,IntPtr name);
            void PostCopyItem(uint flags,IntPtr item,IntPtr folder,IntPtr name,int result,IShellItem created);
            void PreDeleteItem(uint flags,IntPtr item);
            void PostDeleteItem(uint flags,IntPtr item,int result,IntPtr created);
            void PreNewItem(uint flags,IntPtr folder,IntPtr name);
            void PostNewItem(uint flags,IntPtr folder,IntPtr name,IntPtr template,uint attributes,int result,IntPtr created);
            void UpdateProgress(uint total,uint done);
            void ResetTimer();
            void PauseTimer();
            void ResumeTimer();
        }

        [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
        internal sealed class GroupTransfer : ITransferSink
        {
            readonly string destination;
            readonly List<string> existing=new List<string>(),incoming=new List<string>(),created=new List<string>();
            internal bool NeedsTransfer=>incoming.Count!=0;
            internal bool Transferred=>created.Count!=0;
            internal bool CanDrop=>existing.Count+incoming.Count>0 && !string.IsNullOrEmpty(destination) &&
                CanTransfer(incoming,destination);
            internal string[] Accepted=>NeedsTransfer && !Transferred?Array.Empty<string>():
                existing.Concat(created).Distinct(Layout.Keys).ToArray();

            internal GroupTransfer(IEnumerable<string> paths,string personal,string shared)
            {
                // Reject drive-relative paths supplied by non-Explorer drag sources.
                if(paths.Any(p=>string.IsNullOrEmpty(p) || !(p.StartsWith(@"\\",StringComparison.Ordinal) ||
                    (p.Length>=3 && p[1]==':' && (p[2]=='\\' || p[2]=='/')))))return;
                destination=personal;
                foreach(string path in paths.Select(Path.GetFullPath).Distinct(Layout.Keys))
                {
                    string parent=Path.GetDirectoryName(path);
                    if(Layout.Keys.Equals(parent,personal) || Layout.Keys.Equals(parent,shared))existing.Add(path);
                    else incoming.Add(path);
                }
            }

            internal void Run(IntPtr hwnd,bool move)
            {
                if(!NeedsTransfer || !CanDrop)return;
                var operation=(IFileOperation)new FileOperation();
                IShellItem folder=null;
                try
                {
#if QIGE_TEST
                    // Only isolated scratch folders. No UI or system undo records.
                    operation.SetOperationFlags(0x614|0x8); // FOF_NO_UI | FOF_RENAMEONCOLLISION
#else
                    operation.SetOperationFlags(0x40|0x20000000); // FOF_ALLOWUNDO | FOFX_ADDUNDORECORD
#endif
                    if(hwnd!=IntPtr.Zero)operation.SetOwnerWindow(hwnd);
                    folder=ShellItem(destination);
                    foreach(string path in incoming)
                    {
                        var item=ShellItem(path);
                        try
                        {
                            if(move)operation.MoveItem(item,folder,IntPtr.Zero,this);
                            else operation.CopyItem(item,folder,IntPtr.Zero,this);
                        }
                        finally{Marshal.ReleaseComObject(item);}
                    }
                    // The operation can be cancelled after some items have
                    // succeeded. The sink, not the batch HRESULT, is authoritative.
                    operation.PerformOperations();
                }
                finally
                {
                    if(folder!=null)Marshal.ReleaseComObject(folder);
                    Marshal.ReleaseComObject(operation);
                }
            }

            internal void Completed(int result,string path)
            {
                // Fast same-volume moves report COPYENGINE_S_DONT_PROCESS_CHILDREN.
                // Other nonnegative results can be skips or pending operations.
                const int moved=0x00270008;
                if((result==0 || result==moved) && !string.IsNullOrEmpty(path) &&
                   Layout.Keys.Equals(Path.GetDirectoryName(path),destination))
                    created.Add(path);
            }
            void Report(int result,IShellItem item)
            {
                if(item==null)return;
                try
                {
                    const uint FileSystemPath=0x80058000;
                    if(item.GetDisplayName(FileSystemPath,out var path)==0)Completed(result,path);
                }
                finally{Marshal.ReleaseComObject(item);}
            }
            public void PostCopyItem(uint flags,IntPtr item,IntPtr folder,IntPtr name,int result,IShellItem created)=>Report(result,created);
            public void PostMoveItem(uint flags,IntPtr item,IntPtr folder,IntPtr name,int result,IShellItem created)=>Report(result,created);
            public void StartOperations(){}
            public void FinishOperations(int result){}
            public void PreRenameItem(uint flags,IntPtr item,IntPtr name){}
            public void PostRenameItem(uint flags,IntPtr item,IntPtr name,int result,IntPtr created){}
            public void PreMoveItem(uint flags,IntPtr item,IntPtr folder,IntPtr name){}
            public void PreCopyItem(uint flags,IntPtr item,IntPtr folder,IntPtr name){}
            public void PreDeleteItem(uint flags,IntPtr item){}
            public void PostDeleteItem(uint flags,IntPtr item,int result,IntPtr created){}
            public void PreNewItem(uint flags,IntPtr folder,IntPtr name){}
            public void PostNewItem(uint flags,IntPtr folder,IntPtr name,IntPtr template,uint attributes,int result,IntPtr created){}
            public void UpdateProgress(uint total,uint done){}
            public void ResetTimer(){}
            public void PauseTimer(){}
            public void ResumeTimer(){}
        }
    }
}
