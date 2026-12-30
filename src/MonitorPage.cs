using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Qige
{
    internal sealed class MonitorPage:StackPanel
    {
        internal MonitorSettings Draft {get;private set;}
        readonly Button reset;
        readonly MeterFace preview=new MeterFace{Height=56,HorizontalAlignment=HorizontalAlignment.Center};
        readonly CheckBox enabled=new CheckBox{Content="  启用任务栏监控",FontWeight=FontWeights.SemiBold};
        readonly TextBlock disabled=Ui.Text("任务栏监控已关闭",13,"#CDDAF1");
        readonly StackPanel form=new StackPanel();
        readonly ComboBox position;
        readonly ComboBox[] grid=new ComboBox[4];
        MeterReading values;
        bool updating;
        static ComboBox Dropdown(string[] labels)
        {
            var result=new ComboBox{ItemsSource=labels,Height=32,FontFamily=Ui.Font,FontSize=13,Foreground=Ui.B(Ui.Ink),
                Background=Brushes.White,VerticalContentAlignment=VerticalAlignment.Center,Padding=new Thickness(9,3,6,3),
                BorderBrush=Ui.B("#D9E1ED")};
            return result;
        }
        internal MonitorPage(Manager manager,Window host)
        {
            Draft=manager.Data.Monitor.Copy();
            var line=new DockPanel{LastChildFill=false};
            line.DockChild(enabled,Dock.Left);
            reset=Ui.Btn("恢复默认",()=>{Draft=new MonitorSettings();Sync();},"\uE72C","Flat");
            reset.FontSize=12;reset.Foreground=Ui.B(Ui.Blue);
            line.DockChild(reset,Dock.Right);
            Children.Add(line);
            var visual=new Grid{Height=74};
            visual.Children.Add(preview);
            disabled.HorizontalAlignment=HorizontalAlignment.Center;visual.Children.Add(disabled);
            Children.Add(new Border{CornerRadius=new CornerRadius(9),Background=Ui.B("#202630"),Child=visual,Margin=new Thickness(0,6,0,12)});
            Children.Add(form);
            var row=new DockPanel{Margin=new Thickness(0,4,0,11)};
            var posLabel=Ui.Text("显示位置",13,Ui.Muted);posLabel.Width=76;
            row.DockChild(posLabel,Dock.Left);
            position=Dropdown(new[]{"靠近系统托盘","靠近应用图标","空白区域居中"});
            position.SelectionChanged+=(s,e)=>{if(!updating && position.SelectedIndex>=0)Draft.Position=(BarSide)position.SelectedIndex;};
            row.Children.Add(position);form.Children.Add(row);
            var table=new Grid();
            table.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(70)});
            table.ColumnDefinitions.Add(new ColumnDefinition());table.ColumnDefinitions.Add(new ColumnDefinition());
            for(int i=0;i<3;i++)table.RowDefinitions.Add(new RowDefinition{Height=new GridLength(i==0?26:41)});
            void Put(FrameworkElement item,int r,int col)
            {
                Grid.SetRow(item,r);Grid.SetColumn(item,col);table.Children.Add(item);
            }
            for(int i=0;i<2;i++)
            {
                var title=Ui.Text(i==0?"左列":"右列",12,Ui.Muted);title.Margin=new Thickness(6,0,0,0);
                Put(title,0,i+1);Put(Ui.Text(i==0?"上排":"下排",13,Ui.Muted),i+1,0);
            }
            for(int i=0;i<4;i++)
            {
                int cell=i;
                var item=grid[i]=Dropdown(new[]{"↑  上行流量","↓  下行流量","内存占用","CPU 占用","不显示"});
                item.Margin=new Thickness(6,0,0,0);
                System.Windows.Automation.AutomationProperties.SetName(item,(i<2?"上排":"下排")+(i%2==0?"左列":"右列"));
                Put(item,1+i/2,1+i%2);
                item.SelectionChanged+=(s,e)=>{
                    if(updating || item.SelectedIndex<0)return;
                    Draft.Select(cell,(Metric)item.SelectedIndex);Sync();
                };
            }
            form.Children.Add(table);
            enabled.Checked+=Toggle;enabled.Unchecked+=Toggle;
            values=manager.Monitor?.Latest??new MeterReading{Cpu=29,Memory=53,Upload=8991,Download=9759};
            Sync();
            if(manager.Monitor!=null)
            {
                manager.Monitor.Sampled+=OnSample;
                DispatcherTimer timer=null;
                if(!manager.Data.Monitor.Enabled)
                {
                    var local=new Sampler();
                    timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
                    OnSample(local.Read());
                    timer.Tick+=(s,e)=>OnSample(local.Read());timer.Start();
                }
                host.Closed+=(s,e)=>{manager.Monitor.Sampled-=OnSample;timer?.Stop();};
            }
        }
        void Toggle(object sender,RoutedEventArgs args)
        {
            if(updating)return;
            Draft.Enabled=enabled.IsChecked==true;Sync();
        }
        void OnSample(MeterReading next){values=next;if(Draft.Enabled)preview.Update(Draft,values,true);}
        void Sync()
        {
            updating=true;
            enabled.IsChecked=Draft.Enabled;form.IsEnabled=Draft.Enabled;form.Opacity=Draft.Enabled?1:.48;
            for(int i=0;i<4;i++)grid[i].SelectedIndex=(int)Draft.Cells[i];
            position.SelectedIndex=(int)Draft.Position;
            preview.Width=MeterFace.DesiredWidth(Draft)*1.12;
            preview.Visibility=Draft.Enabled?Visibility.Visible:Visibility.Hidden;
            disabled.Visibility=Draft.Enabled?Visibility.Hidden:Visibility.Visible;
            preview.Update(Draft,values,true);
            updating=false;
        }
    }
}