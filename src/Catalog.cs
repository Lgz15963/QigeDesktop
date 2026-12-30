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
        internal static readonly string Personal=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        internal static readonly string Shared=Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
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
        static readonly string[] Special = {
            "{645FF040-5081-101B-9F08-00AA002F954E}", "{20D04FE0-3AEA-1069-A2D8-08002B30309D}",
            "{59031a47-3f72-44a7-89c5-5595fe6b30ee}", "{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}",
            "{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}" };
        static readonly string[] Names = {"回收站","此电脑","用户文件","网络","控制面板"};
        internal static List<Entry> Scan()
        {
            var result=new List<Entry>();
            using(var prefs=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\HideDesktopIcons\NewStartPanel"))
                for(int i=0;i<Special.Length;++i)
                    if(Convert.ToInt32(prefs?.GetValue(Special[i])??(i==0?0:1))==0)
                        result.Add(new Entry {Key="shell:"+Special[i],Kind=Kind.System,Label=Names[i],Path="shell:::"+Special[i]});
            foreach(string root in Roots)
            {
                string prefix=Layout.Keys.Equals(root,Personal)?"user:":"public:";
                try
                {
                    foreach(string path in Directory.EnumerateFileSystemEntries(root))
                    {
                        try
                        {
                            var attributes=File.GetAttributes(path);
                            if((attributes&FileAttributes.Hidden)!=0)continue;
                            var folder=(attributes&FileAttributes.Directory)!=0;
                            var name=Path.GetFileName(path);
                            if (!folder && name.Equals("desktop.ini",StringComparison.OrdinalIgnoreCase))continue;
                            if (!folder && Path.GetExtension(name).Equals(".lnk",StringComparison.OrdinalIgnoreCase) && BrokenLocalExe(path)) continue;
                            var kind=Entry.Classify(path,folder);
                            string label=!folder && (name.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase)||
                                name.EndsWith(".url",StringComparison.OrdinalIgnoreCase))?Path.GetFileNameWithoutExtension(name):name;
                            result.Add(new Entry {Key=prefix+name,Label=label,Path=path,Kind=kind});
                        }
                        catch(IOException) {}
                        catch(UnauthorizedAccessException) {}
                    }
                }
                catch(IOException e){ Storage.Log(e); }
                catch(UnauthorizedAccessException e){ Storage.Log(e); }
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
        private static bool BrokenLocalExe(string file)
        {
            object link=null;
            try
            {
                link=new ShellLink();
                ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Load(file,0);
                var buffer=new System.Text.StringBuilder(1024);
                if(((IShellLinkW)link).GetPath(buffer,1024,IntPtr.Zero,4)!=0) return false;
                var target=Environment.ExpandEnvironmentVariables(buffer.ToString());
                if(target.Length<4 || target[1]!=':' || target[2]!='\\' ||
                    !target.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))return false;
                var drive=new DriveInfo(target.Substring(0,3));
                if(drive.DriveType!=DriveType.Fixed || !drive.IsReady)return false;
                try { File.GetAttributes(target); }
                catch(FileNotFoundException){return true;}
                catch(DirectoryNotFoundException){return true;}
            }
            catch(Exception) { } // Packaged apps, shell links and protected targets remain available.
            finally { if(link!=null) Marshal.ReleaseComObject(link); }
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
        static readonly Dictionary<string,ImageSource> Icons=new Dictionary<string,ImageSource>(Layout.Keys);
        internal static void Prune(IEnumerable<Entry> entries)
        {
            var paths=new HashSet<string>(entries.Select(e=>e.Path),Layout.Keys);
            foreach(var old in Icons.Keys.Where(k=>!paths.Contains(k)).ToList()) Icons.Remove(old);
        }
        internal static void RefreshIcons()=>Icons.Clear();
        internal static ImageSource Icon(Entry e)
        {
            if(Icons.TryGetValue(e.Path,out ImageSource cached))return cached;
            IntPtr pidl=IntPtr.Zero;
            FileInfo info=new FileInfo();
            try
            {
                if(SHParseDisplayName(e.Path,IntPtr.Zero,out pidl,0,out _)>=0 && pidl!=IntPtr.Zero)
                    SHGetFileInfo(pidl,0,out info,(uint)Marshal.SizeOf(typeof(FileInfo)),0x100|0x8);
                if(info.hIcon!=IntPtr.Zero)
                {
                    var img=Imaging.CreateBitmapSourceFromHIcon(info.hIcon,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
                    img.Freeze(); Icons[e.Path]=img; return img;
                }
            }
            catch(Exception) {}
            finally { if(info.hIcon!=IntPtr.Zero)DestroyIcon(info.hIcon); if(pidl!=IntPtr.Zero)Marshal.FreeCoTaskMem(pidl); }
            return null;
        }
    }
}
