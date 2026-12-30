using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Qige
{
    // Explorer builds "Show more options" itself. Give it a temporary cascade
    // referring to this request only. Nothing is registered for the top-level menu.
    internal sealed class MoreMenu : IDisposable
    {
#if QIGE_TEST
        internal static readonly string BackgroundPath=Integration.Scratch+@"\DesktopBackground\shell";
        internal static readonly string ItemsPath=Integration.Scratch+@"\AllFilesystemObjects\shell";
#else
        internal const string BackgroundPath=@"Software\Classes\DesktopBackground\shell";
        internal const string ItemsPath=@"Software\Classes\AllFilesystemObjects\shell";
#endif
        internal const string Name="QigeDesk.More";
        const string Owner="QigeDesk.Request";
        internal static readonly int Message=RegisterWindowMessage("Qige.Desktop.MoreOptions.1");
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int RegisterWindowMessage(string name);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern IntPtr FindWindowEx(IntPtr parent,IntPtr prev,string name,string title);
        [DllImport("user32.dll")]static extern bool PostMessage(IntPtr hwnd,int message,IntPtr w,IntPtr l);
        [DllImport("user32.dll")]static extern bool AllowSetForegroundWindow(uint process);

        // Do not start a second board or pass file names back through the command line.
        internal static bool Forward(string[] args)
        {
            if(Message==0 || args.Length!=3 || !int.TryParse(args[1],out int token) || token==0 ||
                !int.TryParse(args[2],out int index) || index<0 || index>9)return false;
            var list=Native.ShellList();
            if(list==IntPtr.Zero)return false;
            var hwnd=FindWindowEx(Native.GetParent(list),IntPtr.Zero,null,"Qige Desktop");
            if(hwnd==IntPtr.Zero || Native.GetWindowThreadProcessId(hwnd,out uint pid)==0)return false;
            try
            {
                using(var app=Process.GetProcessById((int)pid))
                    if(!Layout.Keys.Equals(app.MainModule.FileName,Integration.Exe))return false;
                AllowSetForegroundWindow(pid);
                return PostMessage(hwnd,Message,new IntPtr(index),new IntPtr(token));
            }
            catch(Exception ex) when(ex is ArgumentException || ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
            {return false;}
        }

        readonly string parent,tag;
        static readonly int Pid=CurrentId();
        static int CurrentId(){using(var process=Process.GetCurrentProcess())return process.Id;}
        static string Prefix(int pid)=>Integration.Exe+"|"+pid+"|";
        MoreMenu(string parent,int request){this.parent=parent;tag=Prefix(Pid)+request;}
        static RegistryKey Temporary(RegistryKey parent,string name)
            =>parent.CreateSubKey(name,RegistryKeyPermissionCheck.ReadWriteSubTree,RegistryOptions.Volatile);
        static bool Unavailable(Exception ex)=>ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException;

        internal static MoreMenu Register(int request,string[] paths,CommandItem[] items)
        {
            if(items==null || items.Length==0 || Message==0)return null;
            string filter=null;
            if(paths.Length!=0)
            {
                // Never add a catch-all command to files elsewhere on the computer.
                if(paths.Any(p=>string.IsNullOrEmpty(p) || p.StartsWith("shell:",StringComparison.OrdinalIgnoreCase) ||
                    !Path.IsPathRooted(p) || p.Contains("\"")))return null;
                filter=string.Join(" OR ",paths.Select(p=>"System.ParsingPath:=\""+p+"\""));
                if(filter.Length>16000)return null;
            }
            var entry=new MoreMenu(paths.Length==0?BackgroundPath:ItemsPath,request);
            try
            {
                using(var root=Registry.CurrentUser.CreateSubKey(entry.parent))
                {
                    using(var old=root.OpenSubKey(Name))
                    {
                        if(old!=null && !(old.GetValue(Owner) is string tag &&
                            tag.StartsWith(Integration.Exe+"|",StringComparison.OrdinalIgnoreCase)))return null;
                    }
                    root.DeleteSubKeyTree(Name,false);
                    using(var menu=Temporary(root,Name))
                    {
                        menu.SetValue(Owner,entry.tag);
                        if(filter!=null)
                        {
                            menu.SetValue("AppliesTo",filter);
                            menu.SetValue("MultiSelectModel","Player");
                        }
                        menu.SetValue("Icon","\""+Integration.Exe+"\",0");
                        using(var verbs=Temporary(menu,"shell"))
                        {
                            bool divider=false;
                            foreach(var item in items)
                            {
                                if(item==null){divider=true;continue;}
                                if(item.NativeId<0 || item.NativeId>9)continue;
                                using(var verb=Temporary(verbs,"Qige"+item.NativeId))
                                {
                                    verb.SetValue("MUIVerb",item.Title.Replace("&","&&"));
                                    if(divider)verb.SetValue("CommandFlags",32,RegistryValueKind.DWord);
                                    if(filter!=null)verb.SetValue("MultiSelectModel","Player");
                                    using(var command=Temporary(verb,"command"))
                                        command.SetValue("","\""+Integration.Exe+"\" --more "+request+" "+item.NativeId);
                                }
                                divider=false;
                            }
                        }
                        menu.SetValue("MUIVerb",NativeMenu.Label);
                        menu.SetValue("SubCommands","");
                    }
                }
                return entry;
            }
            catch(Exception ex) when(Unavailable(ex))
            {
                entry.Dispose();Storage.Log(ex);
                return null;
            }
        }
        static void Remove(string parent,string marker,bool matchPrefix)
        {
            try
            {
                using(var root=Registry.CurrentUser.OpenSubKey(parent,true))
                {
                    using(var key=root?.OpenSubKey(Name))
                    {
                        if(!(key?.GetValue(Owner) is string saved))return;
                        if(matchPrefix ? !saved.StartsWith(marker,StringComparison.OrdinalIgnoreCase) : saved!=marker)return;
                    }
                    root.DeleteSubKeyTree(Name,false);
                }
            }
            catch(Exception ex) when(Unavailable(ex)){Storage.Log(ex);}
        }
        public void Dispose()=>Remove(parent,tag,false);
        internal static void ClearAbandoned(int hostProcess)
        {
            Remove(BackgroundPath,Prefix(hostProcess),true);
            Remove(ItemsPath,Prefix(hostProcess),true);
        }
    }
}
