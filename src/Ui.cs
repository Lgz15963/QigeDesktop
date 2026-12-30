using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Markup;
using System.Windows.Shapes;

namespace Qige
{
    internal static class Ui
    {
        internal const string Ink="#172844",Muted="#61718C",Blue="#365DEA";
        internal static readonly FontFamily Font=new FontFamily("Microsoft YaHei UI");
        internal static readonly FontFamily Symbols=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        internal static ImageSource Logo;
        internal static void Init(Application app)
        {
            var asm=Assembly.GetExecutingAssembly();
            using(var theme=asm.GetManifestResourceStream("Theme.xaml"))
                app.Resources=(ResourceDictionary)XamlReader.Load(theme);
            using(var icon=asm.GetManifestResourceStream("Qige.ico"))
                Logo=new IconBitmapDecoder(icon,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames.Last();
            ToolTipService.InitialShowDelayProperty.OverrideMetadata(typeof(FrameworkElement),new FrameworkPropertyMetadata(450));
        }
        static readonly System.Collections.Generic.Dictionary<string,SolidColorBrush> BrushesCache=
            new System.Collections.Generic.Dictionary<string,SolidColorBrush>(StringComparer.OrdinalIgnoreCase);
        internal static SolidColorBrush B(string hex)
        {
            lock(BrushesCache)
            {
                if(BrushesCache.TryGetValue(hex,out var cached))return cached;
                var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
                brush.Freeze();
                BrushesCache[hex]=brush;
                return brush;
            }
        }
        internal static TextBlock Text(string text,double size=14,string color=Ink,bool bold=false)
        {
            return new TextBlock { Text=text,FontSize=size,FontFamily=Font,Foreground=B(color),
                VerticalAlignment=VerticalAlignment.Center,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
                TextTrimming=TextTrimming.CharacterEllipsis };
        }
        internal static TextBlock Glyph(string glyph,double size=16,string color=null)
        {
            var t=new TextBlock { Text=glyph,FontFamily=Symbols,FontSize=size,VerticalAlignment=VerticalAlignment.Center,
                HorizontalAlignment=HorizontalAlignment.Center };
            if(color!=null)t.Foreground=B(color);
            return t;
        }
        internal static StackPanel Row()=>new StackPanel {Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        internal static Button Btn(string title,Action action,string glyph=null,string style=null,string tip=null)
        {
            var b=new Button{FontFamily=Font,VerticalAlignment=VerticalAlignment.Center};
            if(style!=null)b.SetResourceReference(FrameworkElement.StyleProperty,style);
            var content=Row();
            if(glyph!=null)content.Children.Add(Glyph(glyph,style=="Glass"?11.5:16));
            if(!string.IsNullOrEmpty(title))content.Children.Add(new TextBlock {Text=title,VerticalAlignment=VerticalAlignment.Center,
                Margin=new Thickness(glyph==null?0:7,0,0,0)});
            b.Content=content;
            if(tip!=null)b.ToolTip=tip;
            System.Windows.Automation.AutomationProperties.SetName(b,tip??title);
            b.Click+=(s,e)=>{e.Handled=true;action();};
            return b;
        }
        internal static void Append(this Panel panel, FrameworkElement e,double gap=8)
        {
            if(panel.Children.Count>0)e.Margin=new Thickness(gap,0,0,0);
            panel.Children.Add(e);
        }
        internal static void DockChild(this DockPanel panel, FrameworkElement e,Dock dock)
        {
            DockPanel.SetDock(e,dock);panel.Children.Add(e);
        }
        internal static MenuItem Item(string title,Action action=null,bool check=false,string glyph=null)
        {
            var item=new MenuItem { Header=title.Replace("_","__"),IsChecked=check };
            if(glyph!=null)item.Icon=Glyph(glyph,14,Muted);
            if(action!=null)item.Click+=(s,e)=>{e.Handled=true;action();};
            return item;
        }
        internal static ContextMenu Popup(params object[] items)
        {
            var m=new ContextMenu();
            foreach(var item in items)m.Items.Add(item??new Separator());
            m.Placement=System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            m.IsOpen=true;return m;
        }
        internal static DropShadowEffect Shadow(double radius=4,double depth=1,double opacity=.8)
        {
            var effect=new DropShadowEffect{BlurRadius=radius,ShadowDepth=depth,Opacity=opacity,Color=Colors.Black,Direction=270};
            effect.Freeze();return effect;
        }
        internal static Window Dialog(string title,Window owner,int width=408)
        {
            var w=new Window{Title=title,Width=width,Icon=Logo,SizeToContent=SizeToContent.Height,
                WindowStartupLocation=WindowStartupLocation.CenterScreen,ResizeMode=ResizeMode.NoResize,
                Background=Brushes.White,FontFamily=Font,FontSize=14,ShowInTaskbar=false,UseLayoutRounding=true};
            if(owner?.IsVisible==true && owner.WindowState!=WindowState.Minimized)
            {w.Owner=owner;w.WindowStartupLocation=WindowStartupLocation.CenterOwner;}
            else w.ShowInTaskbar=true;
            w.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape)w.Close();};
            w.ContentRendered+=(s,e)=>w.Activate();
            return w;
        }
        internal static string Prompt(Window owner,string title,string initial,string confirm)
        {
            var win=Dialog(title,owner);
            var body=new StackPanel{Margin=new Thickness(24,21,24,22)};
            var field=new TextBox{FontFamily=Font,Text=initial,FontSize=15,Padding=new Thickness(10,8,10,8),MaxLength=48,
                BorderBrush=B("#B0C2F0"),VerticalContentAlignment=VerticalAlignment.Center};
            body.Children.Add(field);
            var row=Row();row.HorizontalAlignment=HorizontalAlignment.Right;row.Margin=new Thickness(0,22,0,0);
            row.Append(Btn("取消",()=>win.Close(),null,"Flat"));
            var ok=Btn(confirm,()=>win.DialogResult=true,null,"Primary");ok.IsDefault=true;
            field.TextChanged+=(s,e)=>ok.IsEnabled=!string.IsNullOrWhiteSpace(field.Text);
            row.Append(ok);body.Children.Add(row);win.Content=body;
            win.ContentRendered+=(s,e)=>{field.Focus();field.SelectAll();};
            return win.ShowDialog()==true?field.Text.Trim():null;
        }
        internal static Brush Wallpaper(bool sample)
        {
            if(!sample)
            {
                try
                {
                    var file=new System.Text.StringBuilder(1024);
                    Native.SystemParametersInfo(0x73,file.Capacity,file,0);
                    if(File.Exists(file.ToString()))
                    {
                        var image=new BitmapImage();
                        using(var f=File.OpenRead(file.ToString()))
                        { image.BeginInit();image.DecodePixelWidth=1920;image.CacheOption=BitmapCacheOption.OnLoad;image.StreamSource=f;image.EndInit(); }
                        image.Freeze();var brush=new ImageBrush(image){Stretch=Stretch.UniformToFill};brush.Freeze();return brush;
                    }
                }
                catch { }
            }
            // The built-in preview uses only vector shapes, even when no wallpaper is available.
            var art=new DrawingGroup();
            using(var dc=art.Open())
            {
                dc.DrawRectangle(new LinearGradientBrush(new GradientStopCollection{
                    new GradientStop(Color.FromRgb(55,111,165),0),new GradientStop(Color.FromRgb(115,184,212),.43),
                    new GradientStop(Color.FromRgb(250,213,174),.76),new GradientStop(Color.FromRgb(240,173,140),1)},90),null,new Rect(0,0,1600,950));
                dc.DrawEllipse(B("#EEFFF4D5"),null,new Point(927,485),71,71);
                dc.DrawGeometry(B("#8096ABBC"),null,Geometry.Parse("M0,544 L162,469 311,537 415,521 530,555 620,516 741,584 941,542 1070,507 1188,529 1358,422 1600,475 V950 H0Z"));
                dc.DrawGeometry(B("#647F9B"),null,Geometry.Parse("M0,640 Q144,500 289,554 L474,630 626,584 806,657 1052,591 1125,602 1354,501 1450,532 1600,501 V950 H0Z"));
                dc.DrawGeometry(B("#476786"),null,Geometry.Parse("M0,544 Q230,613 428,704 L540,682 699,747 945,694 1225,611 1379,652 1600,593 V950 H0Z"));
                dc.DrawGeometry(B("#274D6D"),null,Geometry.Parse("M0,694 L177,652 380,743 648,782 856,847 1100,736 1355,702 1600,626 V950 H0Z"));
                dc.DrawGeometry(B("#19384F"),null,Geometry.Parse("M0,765 Q407,850 636,906 T1170,836 L1600,710 V950 H0Z"));
            }
            art.Freeze();var fallback=new DrawingBrush(art){Stretch=Stretch.UniformToFill};fallback.Freeze();return fallback;
        }
    }
}
