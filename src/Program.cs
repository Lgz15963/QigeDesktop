using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;

[assembly:AssemblyTitle("栖格桌面")]
[assembly:AssemblyProduct("栖格桌面")]
[assembly:AssemblyDescription("主屏桌面管理与布局还原")]
[assembly:AssemblyVersion("1.2.10.0")]
[assembly:System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace Qige
{
    internal static class Program
    {
        internal static List<Entry> Samples()
        {
            var samples=new List<Entry>();
            var sys=Environment.SystemDirectory;
            void Add(string label,string path,Kind type)
            {
                samples.Add(new Entry{Key="sample:"+label,Label=label,Path=path,Kind=type});
            }
            Add("此电脑","shell:::{20D04FE0-3AEA-1069-A2D8-08002B30309D}",Kind.System);
            Add("回收站","shell:::{645FF040-5081-101B-9F08-00AA002F954E}",Kind.System);
            Add("控制面板","shell:::{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}",Kind.System);
            Add("文件资源管理器",Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),Kind.App);
            Add("栖格桌面",Integration.Exe,Kind.App);
            foreach(var kv in new[]{("记事本","notepad.exe"),("计算器","calc.exe"),("远程桌面","mstsc.exe"),("任务管理器","taskmgr.exe"),
                ("画图","mspaint.exe"),("放大镜","magnify.exe"),("命令提示符","cmd.exe"),("截图工具","SnippingTool.exe"),
                ("终端","WindowsPowerShell\\v1.0\\powershell.exe"),("系统信息","msinfo32.exe")})
            {
                var app=Path.Combine(sys,kv.Item2);
                if(File.Exists(app))Add(kv.Item1,app,Kind.App);
            }
            foreach(string folder in new[]{"项目资料","工作文档","归档","设计素材","设备手册","固件","交付记录"})
                Add(folder,sys,Kind.Folder);
            foreach(string name in new[]{"项目计划.txt","会议记录.txt","操作说明.txt","现场记录.txt"})
                Add(name,Path.Combine(sys,"drivers","etc","hosts"),Kind.Document);
            foreach(string name in new[]{"山间.png","素材.png","参考图.png","壁纸.png","预览图.png"})
                Add(name,Path.Combine(sys,"@WLOGO_96x96.png"),Kind.Media);
            return samples;
        }
        [STAThread]
        internal static int Main(string[] args)
        {
            if(args.FirstOrDefault()=="--guard")return Rescue.Watch(args);
            if(args.FirstOrDefault()=="--more")return MoreMenu.Forward(args)?0:1;
            bool demo=args.Contains("--demo");
            string id=@"Local\QigeDesk_v1"+(demo?"_demo":"");
            using(var show=new EventWaitHandle(false,EventResetMode.AutoReset,id+"_show"))
            using(var add=new EventWaitHandle(false,EventResetMode.AutoReset,id+"_new"))
            using(var gate=new Mutex(true,id,out bool first))
            {
                if(!first){if(args.Contains("--new"))add.Set();else if(!args.Contains("--startup"))show.Set();return 0;}
                Manager manager=null;
                try
                {
                    var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
                    Ui.Init(app);
                    manager=new Manager(new Storage(Storage.Home),Native.Main(),demo?Samples():null);
                    // Choose before any HWND is drawn. A dual-GPU desktop can otherwise
                    // keep two 3D driver contexts alive for a mostly static surface.
                    if(!manager.Data.HardwareAcceleration)
                        System.Windows.Media.RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
                    app.SessionEnding+=(s,e)=>manager.Dispose();
                    app.DispatcherUnhandledException+=(s,e)=>{
                        e.Handled=true;Storage.Log(e.Exception);
                        manager.Dispose();
                        MessageBox.Show(e.Exception.Message+"\n错误详情已写入 "+Storage.Home,"栖格桌面已停止",MessageBoxButton.OK,MessageBoxImage.Error);
                        app.Shutdown(1);
                    };
                    manager.Start(args.Contains("--startup"),args.Contains("--new"),show,add);
                    return app.Run();
                }
                catch(Exception ex)
                {
                    Storage.Log(ex);manager?.Dispose();
                    MessageBox.Show(ex.Message+"\n"+Storage.Home,"栖格桌面启动失败",MessageBoxButton.OK,MessageBoxImage.Error);
                    return 1;
                }
                finally {manager?.Dispose();gate.ReleaseMutex();}
            }
        }
    }
}
