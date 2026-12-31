using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Qige
{
    internal sealed class Dashboard : Window
    {
        readonly Manager owner;
        internal Board Preview;
        readonly TextBlock status,screen,count,message;
        readonly Button undo,enable,history;
        readonly Border badge;
        readonly DispatcherTimer messageTimer=new DispatcherTimer {Interval=TimeSpan.FromSeconds(4)};
        readonly Grid stage;
        readonly StackPanel footer;
        readonly DockPanel bar;

        internal Dashboard(Manager manager)
        {
            owner=manager;
            Title="栖格桌面";Icon=Ui.Logo;FontFamily=Ui.Font;FontSize=14;
            WindowStartupLocation=WindowStartupLocation.CenterScreen;
            Width=Math.Min(1210,owner.Area.DipWidth*.91);Height=Math.Min(824,owner.Area.DipHeight*.89);
            MinWidth=Math.Min(880,owner.Area.DipWidth*.94);MinHeight=Math.Min(540,owner.Area.DipHeight*.9);
            Background=Ui.B("#F4F7FC");UseLayoutRounding=true;
            var root=new DockPanel{Background=Background};
            bar=new DockPanel{LastChildFill=false,Margin=new Thickness(22,15,21,15)};
            var brand=Ui.Row();
            brand.Append(new Image {Source=Ui.Logo,Width=33,Height=33});
            brand.Append(Ui.Text("栖格桌面",19,Ui.Ink,true),10);
            status=Ui.Text("",12,Ui.Blue,true);
            badge=new Border{CornerRadius=new CornerRadius(5),Padding=new Thickness(8,4,8,4),Child=status};
            brand.Append(badge,12);
            bar.DockChild(brand,Dock.Left);

            var actions=Ui.Row();
            undo=Ui.Btn("",owner.Undo,"\uE7A7","Flat","撤销上一步  Ctrl+Z");
            actions.Append(undo);
            actions.Append(Ui.Btn("一键整理",owner.Organize,"\uE945","Primary","按类型整理桌面图标"));
            actions.Append(Ui.Btn("新建格子",()=>owner.Create(source:Preview),"\uE710"));
            actions.Append(Ui.Btn("保存布局",owner.SaveAs,"\uE74E",null,"保存布局  Ctrl+S"));
            history=Ui.Btn("布局记录",owner.History,"\uE81C");actions.Append(history);
            actions.Append(new Border{Background=Ui.B("#DDE5F1"),Width=1,Height=22},15);
            actions.Append(Ui.Btn("",owner.Settings,"\uE713","Flat","设置中心"));
            bar.DockChild(actions,Dock.Right);
            root.DockChild(new Border{Child=bar,Background=Brushes.White,BorderBrush=Ui.B("#DFE6F2"),BorderThickness=new Thickness(0,0,0,1)},Dock.Top);

            var bottom=new DockPanel{Margin=new Thickness(23,0,22,0),Height=66};
            footer=Ui.Row();footer.Append(Ui.Glyph("\uE7F4",16,Ui.Muted));
            screen=Ui.Text("",13,Ui.Muted);footer.Append(screen);
            footer.Append(new Border{Width=1,Height=14,Background=Ui.B("#CFD7E7")},15);
            count=Ui.Text("",13,Ui.Muted);footer.Append(count,15);
            bottom.DockChild(footer,Dock.Left);
            enable=Ui.Btn("",owner.Toggle,null,"Primary");enable.MinWidth=116;
            bottom.DockChild(enable,Dock.Right);
            message=Ui.Text("",13,Ui.Muted);
            message.HorizontalAlignment=HorizontalAlignment.Right;message.Margin=new Thickness(15,0,16,0);
            bottom.Children.Add(message);
            root.DockChild(bottom,Dock.Bottom);
            stage=new Grid {Background=Ui.Wallpaper(owner.Demo),ClipToBounds=true};
            Preview=new Board(owner);
            stage.Children.Add(Preview);
            var area=new Grid{Margin=new Thickness(20,16,20,0)};
            var bezel=new Border{Background=Ui.B("#182440"),CornerRadius=new CornerRadius(11),Child=stage,Effect=Ui.Shadow(13,3,.16)};
            area.Children.Add(bezel);root.Children.Add(area);
            area.SizeChanged+=(s,e)=>FitMonitor();
            stage.SizeChanged+=(s,e)=>{
                var clip=new RectangleGeometry(new Rect(0,0,stage.ActualWidth,stage.ActualHeight),10,10);
                clip.Freeze();stage.Clip=clip;
            };
            SizeChanged+=(s,e)=>{
                bool small=ActualWidth<915;
                badge.Visibility=small?Visibility.Collapsed:Visibility.Visible;
                bar.Margin=new Thickness(small?10:22,15,small?8:21,15);
                brand.Visibility=ActualWidth<795?Visibility.Collapsed:Visibility.Visible;
                count.Visibility=ActualWidth<930?Visibility.Collapsed:Visibility.Visible;
            };
            Content=root;
            messageTimer.Tick+=(s,e)=>{messageTimer.Stop();UpdateStatus();};
            Closed+=(s,e)=>{
                messageTimer.Stop();
                if(owner.Panel==this)owner.Panel=null;
                // The tray and desktop have their own lifetime. Release the wallpaper,
                // window surface and second icon tree when the dashboard is dismissed.
                if(!owner.Exiting && !owner.Active && (owner.Demo || !owner.Data.Monitor.Enabled))
                    Dispatcher.BeginInvoke(new Action(owner.Quit));
            };
            PreviewKeyDown+=(s,e)=>{
                if(Preview.EditingTitle)return;
                if(e.Key==Key.F5){owner.RefreshFiles(true);e.Handled=true;return;}
                if(Keyboard.Modifiers!=ModifierKeys.Control)return;
                if(e.Key==Key.S)owner.SaveAs();
                else if(e.Key==Key.Z)owner.Undo();
                else if(e.Key==Key.N)owner.Create(source:Preview);
                else return;
                e.Handled=true;
            };
            UpdateStatus();
        }
        internal void ShowMessage(string text)
        {
            if(string.IsNullOrEmpty(text))return;
            message.Text=text;message.Foreground=Ui.B(Ui.Blue);message.ToolTip=text;messageTimer.Stop();messageTimer.Start();
        }
        internal void UpdateStatus()
        {
            var m=owner.Data.Current;
            var active=owner.Active;
            badge.Background=Ui.B(active?"#E1F8EE":"#EAF0FF");
            status.Foreground=Ui.B(active?"#0A8055":Ui.Blue);status.Text=active?"已启用":"预览中";
            screen.Text=owner.Area.Label;
            count.Text=owner.Live.Count+" 个图标    "+m.Boxes.Count+" 个格子";
            history.ToolTip="已保存 "+owner.Data.History.Count+" 份布局";
            undo.IsEnabled=owner.CanUndo;
            enable.Content=active?"暂停桌面":"启用桌面";enable.IsEnabled=!owner.Demo;
            System.Windows.Automation.AutomationProperties.SetName(enable,(string)enable.Content);
            if(!messageTimer.IsEnabled)
            {
                message.Text=owner.Demo?"示例桌面":owner.Conflict?"请先退出腾讯桌面整理，再启用栖格。":
                    active?"仅在主屏显示":"预览中的调整会自动保存";
                message.Foreground=Ui.B(owner.Conflict?"#AF5C15":Ui.Muted);
                message.ToolTip=message.Text;
            }
        }
        internal void FitMonitor()
        {
            if(stage.Parent is Border bezel && bezel.Parent is Grid area)
            {
                double ratio=(double)owner.Area.Width/owner.Area.Height;
                bezel.Width=Math.Max(1,Math.Min(area.ActualWidth,area.ActualHeight*ratio));
                bezel.Height=Math.Max(1,bezel.Width/ratio);
            }
        }
        internal void Present()
        {
            if(!IsVisible)Show();
            if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;
            Activate(); Native.SetForegroundWindow(new WindowInteropHelper(this).Handle);
        }
    }

    internal static class Dialogs
    {
        internal static void Settings(Manager manager)
        {
            var w=Ui.Dialog("栖格桌面  ·  设置中心",manager.Panel,490);
            var root=new StackPanel{Margin=new Thickness(23,18,23,19)};
            var pages=new Grid{Margin=new Thickness(0,10,0,0)};
            var body=new StackPanel();
            var spacing=new SpacingPage(manager);
            var taskbar=new MonitorPage(manager,w);
            var tabs=Ui.Row();
            void Tab(FrameworkElement page)
            {
                foreach(Button b in tabs.Children)
                {
                    bool selected=b.Tag==page;
                    ((FrameworkElement)b.Tag).Visibility=selected?Visibility.Visible:Visibility.Hidden;
                    b.Background=selected?Ui.B("#E8EFFF"):Brushes.Transparent;
                    b.Foreground=Ui.B(selected?Ui.Blue:Ui.Muted);
                    b.FontWeight=selected?FontWeights.SemiBold:FontWeights.Normal;
                }
            }
            void AddPage(string label,string glyph,FrameworkElement page)
            {
                var button=Ui.Btn(label,()=>Tab(page),glyph,"Flat");
                button.Width=138;button.Tag=page;
                tabs.Append(button);pages.Children.Add(page);
            }
            AddPage("桌面整理","\uE80A",body);
            AddPage("图标间距","\uECA5",spacing);
            AddPage("任务栏监控","\uE9D9",taskbar);
            Tab(body);
            root.Children.Add(tabs);
            root.Children.Add(new ScrollViewer{Content=pages,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,MaxHeight=Math.Max(170,manager.Area.DipHeight-196)});
            CheckBox Option(string label,bool on,string detail)
            {
                var box=new CheckBox{IsChecked=on,Content="  "+label,IsEnabled=!manager.Demo};
                body.Children.Add(box);
                var text=Ui.Text(detail,12,Ui.Muted);text.TextWrapping=TextWrapping.Wrap;
                text.Margin=new Thickness(23,-3,0,10);body.Children.Add(text);
                return box;
            }
            var startup=Option("开机自动启动",Integration.Startup,"登录 Windows 后启动，沿用上次的启用状态。");
            var classic=Option("桌面和格子始终使用经典右键菜单",manager.Data.ClassicDesktopMenu,
                "Windows 11 默认使用短菜单。在「显示更多选项」里找到栖格桌面整理，也可按住 Shift 点右键。");
            var verb=Option("在系统桌面右键添加「新建格子」",Integration.Verb,"暂停整理时仍可使用。Windows 11 下可在「显示更多选项」中找到。");
            var apps=Option("一键整理时，将应用放入格子",manager.Data.GroupApps,"关闭时，应用和快捷方式排列在左侧。");
            var arrows=Option("隐藏快捷方式小箭头",manager.Data.HideShortcutArrows,"勾选后立即预览，桌面和格子同时生效。");
            arrows.Checked+=(s,e)=>manager.PreviewShortcutArrows(true);
            arrows.Unchecked+=(s,e)=>manager.PreviewShortcutArrows(false);
            w.Closed+=(s,e)=>manager.PreviewShortcutArrows(null);
            var accelerated=Option("硬件加速",manager.Data.HardwareAcceleration,"默认关闭以节省内存。拖动不流畅时可开启，重启栖格后生效。");
            body.Children.Add(new Separator{Margin=new Thickness(0,7,0,16)});
            var monitor=Ui.Row();monitor.Append(Ui.Glyph("\uE72E",16,Ui.Blue));monitor.Append(Ui.Text("仅使用主屏",14,Ui.Ink,true));
            monitor.Append(Ui.Text(manager.Area.Label,12,Ui.Muted),12);body.Children.Add(monitor);
            var controls=Ui.Row();controls.HorizontalAlignment=HorizontalAlignment.Right;
            var footer=new DockPanel{Margin=new Thickness(0,18,0,0)};
            footer.DockChild(Ui.Btn("布局文件夹",()=>Catalog.Launch(System.IO.Path.GetDirectoryName(manager.Store.FileName)),"\uE8B7","Flat"),Dock.Left);
            footer.Children.Add(controls);
            controls.Append(Ui.Btn("取消",()=>w.Close(),null,"Flat"));
            controls.Append(Ui.Btn("保存",()=>{
                var draft=spacing.Read();
                if(draft==null){Tab(spacing);return;}
                if(taskbar.Draft.Enabled && taskbar.Draft.Cells.All(c=>c==Metric.Empty))
                {Tab(taskbar);MessageBox.Show(w,"请至少选择一项数据，或者关闭任务栏监控。","任务栏监控");return;}
                if(!manager.Demo)
                {
                    bool beforeStartup=Integration.Startup,beforeVerb=Integration.Verb,old=manager.Data.GroupApps;
                    var prior=manager.Data.Monitor;
                    var oldSpacing=manager.Data.Spacing;
                    bool oldRenderer=manager.Data.HardwareAcceleration;
                    bool oldClassic=manager.Data.ClassicDesktopMenu;
                    bool oldArrows=manager.Data.HideShortcutArrows;
                    try
                    {
                        if((startup.IsChecked==true)!=beforeStartup)Integration.SetStartup(startup.IsChecked==true);
                        if((verb.IsChecked==true)!=beforeVerb)Integration.SetVerb(verb.IsChecked==true);
                        manager.Data.GroupApps=apps.IsChecked==true;manager.Data.Monitor=taskbar.Draft.Copy();
                        manager.Data.HardwareAcceleration=accelerated.IsChecked==true;
                        manager.Data.ClassicDesktopMenu=classic.IsChecked==true;
                        manager.Data.HideShortcutArrows=arrows.IsChecked==true;
                        manager.Data.Spacing=draft;
                        manager.Store.Write(manager.Data);
                    }
                    catch(Exception ex)
                    {
                        manager.Data.GroupApps=old;manager.Data.Monitor=prior;
                        manager.Data.HardwareAcceleration=oldRenderer;
                        manager.Data.ClassicDesktopMenu=oldClassic;
                        manager.Data.HideShortcutArrows=oldArrows;
                        manager.Data.Spacing=oldSpacing;
                        try { if(Integration.Startup!=beforeStartup)Integration.SetStartup(beforeStartup);
                            if(Integration.Verb!=beforeVerb)Integration.SetVerb(beforeVerb); }catch(Exception err){Storage.Log(err);}
                        MessageBox.Show(w,ex.Message,"保存失败");return;
                    }
                    manager.Monitor?.Configure(manager.Data.Monitor);
                    if(oldSpacing.Horizontal!=draft.Horizontal || oldSpacing.Vertical!=draft.Vertical)manager.ApplySpacing();
                }
                w.Close();manager.Note("设置已保存");
            },null,"Primary"));
            root.Children.Add(footer);
            w.Content=new Border{Background=Brushes.White,Child=root};w.ShowDialog();
        }

        internal static void History(Manager manager)
        {
            var w=Ui.Dialog("布局记录",manager.Panel,535);
            var body=new StackPanel {Margin=new Thickness(22,12,22,22)};
            var hint=Ui.Text("还原时保留缺失图标的空位，新增图标从桌面左侧排起。",13,Ui.Muted);
            hint.Margin=new Thickness(0,2,0,14);body.Children.Add(hint);
            var list=new StackPanel();
            body.Children.Add(new ScrollViewer{Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,MaxHeight=Math.Max(210,Math.Min(450,manager.Area.DipHeight-220))});
            Action fill=null;
            fill=()=>{
                list.Children.Clear();
                if(manager.Data.History.Count==0)
                {
                    var empty=Ui.Text("还没有保存过布局",15,Ui.Muted);
                    empty.Margin=new Thickness(0,30,0,30);empty.HorizontalAlignment=HorizontalAlignment.Center;
                    list.Children.Add(empty);
                }
                foreach(var shot in manager.Data.History.ToList())
                {
                    var line=new DockPanel();
                    var buttons=Ui.Row();
                    buttons.Append(Ui.Btn("还原",()=>{w.Close();manager.Restore(shot);}));
                    buttons.Append(Ui.Btn("",()=>{
                        if(MessageBox.Show(w,"删除布局记录「"+shot.Name+"」？","删除记录",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)
                        {manager.Forget(shot);fill();}
                    },"\uE74D","Flat","删除记录"),3);
                    line.DockChild(buttons,Dock.Right);
                    var desc=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,0)};
                    var name=Ui.Text(shot.Name,15,Ui.Ink,true);name.ToolTip=shot.Name;desc.Children.Add(name);
                    var sub=Ui.Text(shot.CreatedUtc.ToLocalTime().ToString("yyyy-MM-dd  HH:mm")+"    ·    "+shot.Layout.Boxes.Count+" 个格子",12,Ui.Muted);
                    sub.Margin=new Thickness(0,4,0,0);desc.Children.Add(sub);line.Children.Add(desc);
                    list.Children.Add(new Border{Child=line,Padding=new Thickness(13,11,9,11),Background=Ui.B("#F3F6FC"),CornerRadius=new CornerRadius(8),Margin=new Thickness(0,0,4,8)});
                }
            };
            fill();
            var row=Ui.Row();row.HorizontalAlignment=HorizontalAlignment.Right;row.Margin=new Thickness(0,13,0,0);
            row.Append(Ui.Btn("清理文件空位",()=>{
                manager.RefreshFiles(false);
                var gaps=manager.UnusedFileSlots();
                if(gaps.Count==0){MessageBox.Show(w,"当前没有可安全清理的文件空位。","清理文件空位");return;}
                if(MessageBox.Show(w,"清理当前布局中 "+gaps.Count+" 个已消失的普通文件空位？\n保留应用、快捷方式和已备份的位置。可撤销，不删除文件。",
                    "清理文件空位",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
                manager.RefreshFiles(false);manager.ClearFileSlots(gaps);
            },null,"Flat"));
            row.Append(Ui.Btn("关闭",()=>w.Close(),null,"Flat"));
            row.Append(Ui.Btn("保存当前布局",()=>{w.Close();manager.SaveAs();},"\uE74E","Primary"));
            body.Children.Add(row);w.Content=new Border{Background=Brushes.White,Child=body};w.ShowDialog();
        }
    }
}
