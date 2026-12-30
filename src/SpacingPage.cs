using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Qige
{
    internal sealed class SpacingPage:StackPanel
    {
        readonly Canvas preview=new Canvas{Height=133,ClipToBounds=true};
        readonly TextBlock hint=Ui.Text("",12,Ui.Muted);
        readonly CheckBox[] automatic=new CheckBox[2];
        readonly TextBox[] inputs=new TextBox[2];
        readonly int[] system;
        readonly int[] minimum={IconSpacing.MinX,IconSpacing.MinY};
        readonly string[] labels={"横向间距","纵向间距"};

        internal SpacingPage(Manager manager)
        {
            var saved=manager.Data.Spacing;
            system=new[]{manager.SystemSpacing.Horizontal,manager.SystemSpacing.Vertical};
            var title=new DockPanel{LastChildFill=false};
            title.DockChild(Ui.Text("桌面和格子的图标间距",14,Ui.Ink,true),Dock.Left);
            var reset=Ui.Btn("恢复默认",()=>{foreach(var box in automatic)box.IsChecked=true;},"\uE72C","Flat");
            reset.FontSize=12;reset.Foreground=Ui.B(Ui.Blue);
            title.DockChild(reset,Dock.Right);
            Children.Add(title);

            var background=new LinearGradientBrush(Color.FromRgb(25,49,83),Color.FromRgb(56,93,152),22);
            Children.Add(new Border{Child=preview,Background=background,CornerRadius=new CornerRadius(9),Margin=new Thickness(0,5,0,8)});
            string[] glyphs={"\uE8B7","\uE7C3","\uEB9F","\uE8A5","\uE714","\uE756","\uE8D2","\uE8F1"};
            string[] colors={"#FFD479","#8FBBFF","#80E0CC","#CDB8FF"};
            for(int i=0;i<glyphs.Length;i++)
            {
                var tile=new StackPanel{Width=26};
                tile.Children.Add(Ui.Glyph(glyphs[i],20,colors[(i+i/4)%4]));
                tile.Children.Add(new Border{Background=Ui.B("#98FFFFFF"),Width=20,Height=2,
                    CornerRadius=new CornerRadius(1),Margin=new Thickness(0,5,0,0)});
                preview.Children.Add(tile);
            }
            BuildRow(0,saved.Horizontal);
            BuildRow(1,saved.Vertical);
            hint.Margin=new Thickness(0,8,0,0);
            Children.Add(hint);
            preview.SizeChanged+=(s,e)=>Update();
            Update();
        }

        void BuildRow(int axis,int value)
        {
            var row=new DockPanel{Margin=new Thickness(0,5,0,5)};
            var follow=automatic[axis]=new CheckBox{Content="  跟随 Windows",IsChecked=value==0,FontSize=13};
            AutomationProperties.SetName(follow,labels[axis]+"跟随 Windows");
            row.DockChild(follow,Dock.Right);
            var name=Ui.Text(labels[axis]);name.Width=88;
            row.DockChild(name,Dock.Left);
            var field=inputs[axis]=new TextBox{Height=32,Width=70,FontSize=14,Foreground=Ui.B(Ui.Ink),
                BorderBrush=Ui.B("#DAE1EE"),VerticalContentAlignment=VerticalAlignment.Center,MaxLength=3,
                TextAlignment=TextAlignment.Center,Text=(value==0?system[axis]:value).ToString()};
            AutomationProperties.SetName(field,labels[axis]+"（像素）");
            field.GotKeyboardFocus+=(s,e)=>field.SelectAll();
            var controls=Ui.Row();
            void Step(int delta)
            {
                if(!int.TryParse(field.Text,out int n))n=system[axis];
                field.Text=Math.Max(minimum[axis],Math.Min(IconSpacing.Max,n+delta)).ToString();
            }
            Button Adjust(int delta)
            {
                var button=Ui.Btn("",()=>Step(delta),delta<0?"\uE738":"\uE710",null,(delta<0?"减小":"增大")+labels[axis]);
                button.Width=button.Height=32;button.Padding=new Thickness(0);
                return button;
            }
            controls.Append(Adjust(-1));controls.Append(field,5);controls.Append(Adjust(1),5);
            controls.Append(Ui.Text("px",13,Ui.Muted));
            row.Children.Add(controls);Children.Add(row);
            controls.IsEnabled=value!=0;
            field.TextChanged+=(s,e)=>Update();
            follow.Checked+=(s,e)=>{controls.IsEnabled=false;field.Text=system[axis].ToString();Update();};
            follow.Unchecked+=(s,e)=>{controls.IsEnabled=true;field.Focus();field.SelectAll();Update();};
        }

        int Value(int axis)
        {
            if(automatic[axis].IsChecked==true)return 0;
            return int.TryParse(inputs[axis].Text,out int n) && n>=minimum[axis] && n<=IconSpacing.Max?n:-1;
        }
        internal IconSpacing Read()
        {
            int x=Value(0),y=Value(1);
            if(x<0 || y<0)return null;
            return new IconSpacing{Horizontal=x,Vertical=y};
        }
        void Update()
        {
            var draft=Read();
            if(draft==null)
            {
                int axis=Value(0)<0?0:1;
                hint.Text=labels[axis]+"请输入 "+minimum[axis]+"–"+IconSpacing.Max+" 之间的整数（像素）";
                hint.Foreground=Ui.B("#BD3C32");return;
            }
            hint.Text="间距按图标中心计算。保存后生效，格子的位置和大小保持不变。";
            hint.Foreground=Ui.B(Ui.Muted);
            double x=Math.Min(115,32+(draft.Horizontal==0?system[0]:draft.Horizontal)*.35);
            double y=Math.Min(82,24+(draft.Vertical==0?system[1]:draft.Vertical)*.22);
            for(int i=0;i<preview.Children.Count;i++)
            {
                Canvas.SetLeft(preview.Children[i],preview.ActualWidth/2+(i%4-1.5)*x-13);
                Canvas.SetTop(preview.Children[i],preview.Height/2+(i/4-.5)*y-14);
            }
        }
    }
}
