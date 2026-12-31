using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Qige
{
    internal static class Catalog
    {
        // Resolve again after a folder move or OneDrive redirection. DoNotVerify
        // lets us distinguish a temporarily offline folder from an empty one.
        internal static string Personal=>Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory,Environment.SpecialFolderOption.DoNotVerify);
        internal static string Shared=>Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory,Environment.SpecialFolderOption.DoNotVerify);
        internal static IEnumerable<string> Roots => new[]{Personal,Shared}.Where(Directory.Exists).Distinct(Layout.Keys);
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct ProcessEntry
        {
            public uint size,usage,id;
            public UIntPtr heap;
            public uint module,threads,parent;
            public int priority;
            public uint flags;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)]public string name;
        }
        [DllImport("kernel32.dll")]static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateToolhelp32Snapshot(uint flags,uint processId);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern bool Process32FirstW(Microsoft.Win32.SafeHandles.SafeFileHandle snapshot,ref ProcessEntry entry);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern bool Process32NextW(Microsoft.Win32.SafeHandles.SafeFileHandle snapshot,ref ProcessEntry entry);
        [DllImport("kernel32.dll")]static extern bool ProcessIdToSessionId(uint processId,out uint session);
        [DllImport("kernel32.dll")]static extern uint GetCurrentProcessId();
        static readonly string[] Competitors={"DesktopMgr64.exe","DesktopMgr.exe","DeskGo.exe"};
        internal static bool TencentRunning()=>RunningInSession(Competitors);

        // Take one process-only snapshot. Process.GetProcessesByName on .NET Framework also
        // reads every thread for each candidate name, even when none of them is running.
        internal static bool RunningInSession(string[] names)
        {
            if(!ProcessIdToSessionId(GetCurrentProcessId(),out var session))return true;
            using(var snapshot=CreateToolhelp32Snapshot(2,0))
            {
                var entry=new ProcessEntry{size=(uint)Marshal.SizeOf(typeof(ProcessEntry))};
                if(snapshot.IsInvalid || !Process32FirstW(snapshot,ref entry))return true;
                do
                {
                    foreach(string name in names)
                        if(string.Equals(entry.name,name,StringComparison.OrdinalIgnoreCase) &&
                            ProcessIdToSessionId(entry.id,out var id) && id==session)return true;
                }while(Process32NextW(snapshot,ref entry));
                return false;
            }
        }
        const string RecycleBinId="{645FF040-5081-101B-9F08-00AA002F954E}";
        internal const string RecycleBinKey="shell:"+RecycleBinId;
        static readonly string[] Special = {
            RecycleBinId, "{20D04FE0-3AEA-1069-A2D8-08002B30309D}",
            "{59031a47-3f72-44a7-89c5-5595fe6b30ee}", "{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}",
            "{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}" };
        static readonly string[] Names = {"回收站","此电脑","用户文件","网络","控制面板"};
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern uint GetDriveType(string root);
        static readonly Dictionary<string,(long ticks,string target,bool folder)> LinkTargets=
            new Dictionary<string,(long,string,bool)>(Layout.Keys);
        static readonly Dictionary<string,(long write,long created,long length)> Stamps=
            new Dictionary<string,(long,long,long)>(Layout.Keys);
        static readonly object notificationLock=new object();
        static HashSet<string> pending;
        // Watchers run on worker threads. Only the UI thread touches shell images.
        internal static void NotifyChanged(string path)
        {
            if(!string.IsNullOrEmpty(path))lock(notificationLock)
                (pending??(pending=new HashSet<string>(Layout.Keys))).Add(path);
        }
        internal static List<Entry> Scan()=>Scan(null,out _,out _);
        internal static List<Entry> Scan(IEnumerable<Entry> previous,out bool iconsChanged,out bool incomplete)
        {
            var result=new List<Entry>();
            using(var prefs=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel"))
                for(int i=0;i<Special.Length;++i)
                    if(Convert.ToInt32(prefs?.GetValue(Special[i])??(i==0?0:1))==0)
                        result.Add(new Entry {Key="shell:"+Special[i],Kind=Kind.System,Label=Names[i],Path="shell:::"+Special[i]});
            result.AddRange(ScanDirectories(Personal,Shared,previous,out iconsChanged,out incomplete));
            return result;
        }
        static bool AccessFailed(Exception ex)=>ex is IOException || ex is UnauthorizedAccessException ||
            ex is System.Security.SecurityException;
        internal static List<Entry> ScanDirectories(string personal,string shared,IEnumerable<Entry> previous,
            out bool iconsChanged,out bool incomplete)
        {
            var result=new List<Entry>();
            var seen=new HashSet<string>(Layout.Keys);
            var observed=new HashSet<string>(Layout.Keys);
            iconsChanged=false;incomplete=false;
            HashSet<string> changes;
            lock(notificationLock){changes=pending;pending=null;}
            object shellLink=null;
            System.Text.StringBuilder pathBuffer=null;
            try
            {
                foreach(string root in new[]{personal,shared}.Distinct(Layout.Keys))
                {
                    string prefix=Layout.Keys.Equals(root,personal)?"user:":"public:";
                    bool failed=false;
                    try
                    {
                        if(string.IsNullOrEmpty(root))throw new DirectoryNotFoundException();
                        foreach(var info in new DirectoryInfo(root).EnumerateFileSystemInfos())
                        {
                            try
                            {
                                var attributes=info.Attributes;
                                if((attributes&FileAttributes.Hidden)!=0)continue;
                                var folder=(attributes&FileAttributes.Directory)!=0;
                                var name=info.Name;
                                if (!folder && name.Equals("desktop.ini",StringComparison.OrdinalIgnoreCase))continue;
                                var path=info.FullName;
                                var stamp=(info.LastWriteTimeUtc.Ticks,info.CreationTimeUtc.Ticks,
                                    info is System.IO.FileInfo file?file.Length:0L);
                                if(changes?.Contains(path)==true ||
                                    (Stamps.TryGetValue(path,out var prior) && !prior.Equals(stamp)))
                                {
                                    iconsChanged=true;Icons.Remove(path);
                                    LinkTargets.Remove(path);
                                }
                                observed.Add(path);Stamps[path]=stamp;
                                if(!seen.Add(prefix+name))continue;
                                if (!folder && name.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase) &&
                                    BrokenLocalExe(path,info.LastWriteTimeUtc.Ticks,ref shellLink,ref pathBuffer)) continue;
                                var kind=Entry.Classify(path,folder);
                                string label=!folder && (name.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)||
                                    name.EndsWith(".url",StringComparison.OrdinalIgnoreCase))?Path.GetFileNameWithoutExtension(name):name;
                                result.Add(new Entry {Key=prefix+name,Label=label,Path=path,Kind=kind});
                            }
                            catch(Exception ex) when(AccessFailed(ex)){failed=true;}
                        }
                    }
                    catch(Exception ex) when(AccessFailed(ex)){failed=true;}
                    if(!failed)continue;
                    incomplete=true;
                    // Only preserve missing rows from the same root. Mixing old
                    // and redirected paths can send file operations to the wrong place.
                    if(previous!=null)
                        foreach(var entry in previous)
                            if(entry.Key.StartsWith(prefix,StringComparison.OrdinalIgnoreCase) &&
                                Layout.Keys.Equals(Path.GetDirectoryName(entry.Path),root) && seen.Add(entry.Key))
                            {
                                observed.Add(entry.Path);result.Add(entry);
                                if(changes?.Contains(entry.Path)==true)NotifyChanged(entry.Path);
                            }
                }
            }
            finally { if(shellLink!=null) Marshal.ReleaseComObject(shellLink); }
            foreach(string path in Stamps.Keys.Where(p=>!observed.Contains(p)).ToList())
            {
                Stamps.Remove(path);LinkTargets.Remove(path);Icons.Remove(path);
            }
            return result;
        }
        // Read only the raw link target without resolving, opening or saving the shortcut.
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown),Guid("000214F9-0000-0000-C000-000000000046")]
        interface IShellLinkW
        {
            [PreserveSig] int GetPath([Out,MarshalAs(UnmanagedType.LPWStr)]System.Text.StringBuilder path,
                int length,IntPtr data,uint flags);
        }
        internal static string FolderLink(Entry e)
        {
            if(e?.Path==null || !e.Path.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase))return null;
            return LinkTargets.TryGetValue(e.Path,out var link) && link.folder?link.target:null;
        }
        private static bool BrokenLocalExe(string file,long writeTicks,ref object link,ref System.Text.StringBuilder buffer)
        {
            string target;
            if(LinkTargets.TryGetValue(file,out var cached) && cached.ticks==writeTicks)
            {
                target=cached.target;
            }
            else
            {
                target=null;
                try
                {
                    if(link==null)link=new ShellLink();
                    if(buffer==null)buffer=new System.Text.StringBuilder(1024);
                    else buffer.Clear();
                    ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Load(file,0);
                    if(((IShellLinkW)link).GetPath(buffer,buffer.Capacity,IntPtr.Zero,4)==0)
                    {
                        var expanded=Environment.ExpandEnvironmentVariables(buffer.ToString());
                        // Never probe an unavailable UNC target or mapped network drive.
                        if(expanded.Length>=3 && expanded[1]==':' && expanded[2]=='\\')
                            target=Path.GetFullPath(expanded);
                    }
                }
                catch(Exception) { } // Packaged apps, shell links and protected targets remain available.
            }
            LinkTargets[file]=(writeTicks,target,false);
            if(target==null || GetDriveType(target.Substring(0,3))!=3)return false;
            try { LinkTargets[file]=(writeTicks,target,(File.GetAttributes(target)&FileAttributes.Directory)!=0); }
            catch(FileNotFoundException){return target.EndsWith(".exe",StringComparison.OrdinalIgnoreCase);}
            catch(DirectoryNotFoundException){return target.EndsWith(".exe",StringComparison.OrdinalIgnoreCase);}
            catch(Exception) { }
            return false;
        }

        internal static void Launch(string path,string args=null)
        {
            try {Process.Start(new ProcessStartInfo(path,args??""){UseShellExecute=true});}
            catch(Exception ex){ MessageBox.Show(ex.Message,"无法打开",MessageBoxButton.OK,MessageBoxImage.Information); }
        }
        internal static void Open(Entry entry)
        {
            if(entry.Kind==Kind.System) Launch("explorer.exe",entry.Path);
            else Launch(entry.Path);
        }
        internal static void Locate(Entry entry)=>Launch("explorer.exe","/select,\""+entry.Path+"\"");

        [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)]
        struct FileInfo
        {
            internal IntPtr hIcon;
            internal int iconIndex;
            internal uint attributes;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)]internal string display;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=80)]internal string typeName;
        }
        [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
        static extern IntPtr SHGetFileInfo(IntPtr path, uint attributes, out FileInfo info, uint size,uint flags);
        [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
        static extern int SHParseDisplayName(string name,IntPtr context,out IntPtr pidl,uint flags,out uint attrs);
        [DllImport("user32.dll")]static extern bool DestroyIcon(IntPtr icon);
        // SHIL_EXTRALARGE follows Windows icon scaling (72 physical pixels at 150%).
        const int Large=0, ExtraLarge=2, Jumbo=4, Transparent=1;
        const uint Pidl=0x8, AddOverlays=0x20, OverlayIndex=0x40, FileIcon=0x100, SystemIconIndex=0x4000;
        [DllImport("shell32.dll",CharSet=CharSet.Unicode)]
        static extern int SHGetIconOverlayIndex(string path,int index);
        const int LinkOverlayId=0x0FFFFFFE; // IDO_SHGIOI_LINK
        static readonly Lazy<int> LinkOverlay=new Lazy<int>(()=>SHGetIconOverlayIndex(null,LinkOverlayId));
        // The shell owns the overlay slot numbers. Leave sync, sharing and
        // other badges intact, even on files whose name ends in .lnk.
        internal static int DisplayIndex(int shellIndex,bool hideShortcutArrows)
        {
            int overlay=(int)((uint)shellIndex>>24);
            return hideShortcutArrows && overlay!=0 && overlay==LinkOverlay.Value
                ?shellIndex&0xffffff:shellIndex;
        }
        [ComImport,Guid("46EB5926-582E-4017-9FDF-E8998DAA0950"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IImageList
        {
            // Unused COM slots preceding IImageList.GetIcon.
            void Add();void ReplaceIcon();void SetOverlayImage();void Replace();void AddMasked();void Draw();void Remove();
            [PreserveSig]int GetIcon(int index,int flags,out IntPtr icon);
        }
        [DllImport("shell32.dll")]
        static extern int SHGetImageList(int scale,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out IImageList list);

        static BitmapSource CopyIcon(IntPtr handle)
        {
            var image=Imaging.CreateBitmapSourceFromHIcon(handle,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        static byte[] scratch;
        static BitmapSource JumboIcon(IntPtr handle,int size)
        {
            // Downsample before caching. Some providers put a tiny icon in a
            // mostly transparent 256px tile. Prefer the regular icon in that case.
            var image=Imaging.CreateBitmapSourceFromHIcon(handle,Int32Rect.Empty,
                BitmapSizeOptions.FromWidthAndHeight(size,size));
            if(image.PixelWidth!=size || image.PixelHeight!=size)return null;
            if(image.Format!=PixelFormats.Pbgra32)
                image=new FormatConvertedBitmap(image,PixelFormats.Pbgra32,null,0);
            int stride=size*4,bytes=stride*size;
            if(scratch==null || scratch.Length<bytes)scratch=new byte[bytes];
            image.CopyPixels(scratch,stride,0);
            int count=0;
            for(int i=3;i<bytes;i+=4)if(scratch[i]>=32)count++;
            if(count<size*size/12)return null;
            var copy=BitmapSource.Create(size,size,96,96,PixelFormats.Pbgra32,null,scratch,stride);
            copy.Freeze();return copy;
        }
        static BitmapSource StandardIcon(int index)=>ListIcon(index,ExtraLarge)??ListIcon(index,Large);
        static BitmapSource ListIcon(int index,int listId,int size=0)
        {
            var iid=typeof(IImageList).GUID;
            IImageList list=null;
            IntPtr handle=IntPtr.Zero;
            try
            {
                if(SHGetImageList(listId,ref iid,out list)<0 || list==null)return null;
                int overlay=(int)((uint)index>>24);
                if(overlay>15 || list.GetIcon(index&0xffffff,Transparent|(overlay<<8),out handle)<0 || handle==IntPtr.Zero)
                    return null;
                return size==0?CopyIcon(handle):JumboIcon(handle,size);
            }
            catch(Exception) {return null;} // Keep the standard HICON for unsupported shell providers.
            finally
            {
                if(handle!=IntPtr.Zero)DestroyIcon(handle);
                if(list!=null)Marshal.ReleaseComObject(list);
            }
        }
        sealed class IconSet
        {
            internal BitmapSource Standard,Large;
            internal int ShellIndex,Index,Requested;
            internal bool CanEnlarge;
        }
        static readonly Dictionary<string,IconSet> Icons=new Dictionary<string,IconSet>(Layout.Keys);
        // Explorer changes the bin icon without touching any desktop file. Ask
        // for its system image index only, without enumerating deleted files.
        internal static int ShellIconIndex(string path)
        {
            IntPtr pidl=IntPtr.Zero;
            try
            {
                if(SHParseDisplayName(path,IntPtr.Zero,out pidl,0,out _)<0 || pidl==IntPtr.Zero)return -1;
                return SHGetFileInfo(pidl,0,out var info,(uint)Marshal.SizeOf(typeof(FileInfo)),Pidl|SystemIconIndex)
                    ==IntPtr.Zero?-1:info.iconIndex;
            }
            catch(COMException){return -1;}
            finally{if(pidl!=IntPtr.Zero)Marshal.FreeCoTaskMem(pidl);}
        }
        internal static bool UpdateRecycleBin(Entry bin,int index)
        {
            if(index<0 || !WindowsFiles.IsRecycleBin(bin) || !Icons.TryGetValue(bin.Path,out var cached) ||
               (cached.ShellIndex&0xffffff)==index)return false;
            var image=StandardIcon(index);
            if(image==null)return false;
            Icons[bin.Path]=new IconSet{Standard=image,ShellIndex=index,Index=index,CanEnlarge=true};
            return true;
        }
        internal static void Prune(IEnumerable<Entry> entries)
        {
            var paths=new HashSet<string>(entries.Select(e=>e.Path),Layout.Keys);
            foreach(var old in Icons.Keys.Where(k=>!paths.Contains(k)).ToList()) Icons.Remove(old);
            foreach(var old in LinkTargets.Keys.Where(k=>!paths.Contains(k)).ToList()) LinkTargets.Remove(old);
        }
        internal static void RefreshIcons()
        {
            Icons.Clear();scratch=null;
            // F5 must also reload a replaced shortcut with preserved timestamps.
            // Keep the last target usable across DPI changes until the next scan.
            foreach(var file in LinkTargets.Keys.ToArray())
            {
                var link=LinkTargets[file];
                LinkTargets[file]=(-1,link.target,link.folder);
            }
        }
        internal static ImageSource DesktopIcon(Entry e,double pixels,bool hideShortcutArrows=false)
        {
            var normal=Icon(e,hideShortcutArrows);
            if(normal==null || !Icons.TryGetValue(e.Path,out var cached) || !cached.CanEnlarge)return normal;
            if(pixels<=cached.Standard.PixelWidth+1)
            {
                cached.Large=null;cached.Requested=0;
                return normal;
            }
            // Keep at most one enlarged size per path. Adjacent Ctrl+wheel
            // steps reuse the same bucket, including a failed high-res attempt.
            int size=(int)Math.Min(256,Math.Ceiling(pixels/32)*32);
            if(cached.Requested!=size)
            {
                cached.Large=ListIcon(cached.Index,Jumbo,size);
                cached.Requested=size;
            }
            return cached.Large??normal;
        }
        internal static ImageSource Icon(Entry e)=>Icon(e,false);
        static ImageSource Icon(Entry e,bool hideShortcutArrows)
        {
            if(Icons.TryGetValue(e.Path,out var cached))
            {
                int wanted=DisplayIndex(cached.ShellIndex,hideShortcutArrows);
                if(wanted==cached.Index || !cached.CanEnlarge)return cached.Standard;
                // Reuse the shell index on toggle. Keep only the active variant
                // and invalidate the enlarged image in the same operation.
                var replacement=StandardIcon(wanted);
                if(replacement!=null)
                {
                    cached.Index=wanted;cached.Standard=replacement;
                    cached.Large=null;cached.Requested=0;
                    return replacement;
                }
            }
            IntPtr pidl=IntPtr.Zero;
            FileInfo info=new FileInfo();
            try
            {
                if(SHParseDisplayName(e.Path,IntPtr.Zero,out pidl,0,out _)<0 || pidl==IntPtr.Zero)return null;
                uint bytes=(uint)Marshal.SizeOf(typeof(FileInfo));
                var result=SHGetFileInfo(pidl,0,out info,bytes,Pidl|FileIcon|SystemIconIndex|OverlayIndex|AddOverlays);
                int index=DisplayIndex(info.iconIndex,hideShortcutArrows);
                var image=result!=IntPtr.Zero?StandardIcon(index):null;
                if(image==null)
                {
                    if(info.hIcon==IntPtr.Zero)SHGetFileInfo(pidl,0,out info,bytes,Pidl|FileIcon);
                    if(info.hIcon==IntPtr.Zero)return null;
                    image=CopyIcon(info.hIcon);
                }
                Icons[e.Path]=new IconSet{Standard=image,ShellIndex=info.iconIndex,Index=index,CanEnlarge=result!=IntPtr.Zero};
                return image;
            }
            catch(Exception) {}
            finally { if(info.hIcon!=IntPtr.Zero)DestroyIcon(info.hIcon); if(pidl!=IntPtr.Zero)Marshal.FreeCoTaskMem(pidl); }
            return null;
        }
    }
}
